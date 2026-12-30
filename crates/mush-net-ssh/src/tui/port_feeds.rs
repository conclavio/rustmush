//! [`PortFeedStore`] — the request layer of the port feeds (doc 53 unit CL.20c): it asks for the
//! sections that a window shows and keeps the answers. The server's rules are in
//! `docs/interface/08-panel-feeds.md`. The twins are `web/src/lib/stores/portFeeds.svelte.ts` and
//! Unity's `PortFeedStore.cs`.
//!
//! A window says what it shows with [`PortFeedStore::show`], reads it with [`PortFeedStore::view`]
//! and never sends the request itself. The store asks when a window opens, when `panel.changed` says
//! that a section on the screen has changed, after a new login, and when
//! [`PortFeedStore::refresh`] is called. No timer asks.
//!
//! What it holds is its own. It is not in the [`PanelStore`](super::panels::PanelStore), which keeps
//! one frame for each feed name and a limited number of names.

use std::collections::HashMap;
use std::mem;
use std::sync::Arc;
use std::sync::atomic::{AtomicU64, Ordering};
use std::time::{Duration, Instant};

use mush_proto::OutputEvent;
use ratatui::style::{Color, Style};
use ratatui::text::{Line, Span};
use serde_json::{Map, Value, json};

use super::passage::{PASSAGE_FEED, PASSAGE_GOES_BY};
use super::port_walk::PORT_TRADE_FEED;
use super::render::{clean, dim_span_owned};

/// The signal that says which sections have changed.
pub const PANEL_CHANGED_FEED: &str = "panel.changed";
/// How long the store collects sections before it asks (provisional).
pub const GATHER: Duration = Duration::from_millis(250);
/// How long it waits for an answer.
pub const ANSWER: Duration = Duration::from_secs(5);
/// Stands among the windows for what [`PortFeedStore::watch`] has asked for.
const WATCH: &str = "the client itself";
/// The most sections it holds. Past it, one that no window shows is dropped: this process serves
/// every player.
const MAX_SLOTS: usize = 64;

/// The numbers of the requests, far from those of the other queries of a connection: 0, and the
/// pages of history from `1 << 63`.
const FIRST_ASK: u64 = 1 << 50;
const LAST_ASK: u64 = (1 << 51) - 1;
/// One count for all connections, so that an answer to a TUI that was closed never meets a request
/// of the next one.
static NEXT_ASK: AtomicU64 = AtomicU64::new(FIRST_ASK);

/// Whether a reply with this number answers a [`PortFeedStore`], whichever one sent it.
#[must_use]
pub fn is_port_ask(id: u64) -> bool {
    (FIRST_ASK..=LAST_ASK).contains(&id)
}

/// The version of each feed that this client reads.
fn version_of(feed: &str) -> u64 {
    if feed == PORT_TRADE_FEED { 2 } else { 1 }
}

/// The parameters of a feed besides `sections`.
pub type Params = Map<String, Value>;

/// Sections of one feed that a window shows.
#[derive(Clone, Debug, PartialEq)]
pub struct PortSections {
    pub feed: &'static str,
    pub sections: &'static [&'static str],
    pub params: Params,
}

impl PortSections {
    /// Sections that are asked for with no other parameter.
    #[must_use]
    pub fn new(feed: &'static str, sections: &'static [&'static str]) -> PortSections {
        PortSections {
            feed,
            sections,
            params: Params::new(),
        }
    }

    pub(super) fn has(&self, feed: &str, section: &str, params: &Params) -> bool {
        self.feed == feed && self.sections.contains(&section) && self.params == *params
    }
}

/// One request for the transport to send with [`SshHooks::query`](crate::SshHooks::query).
#[derive(Clone, Debug, PartialEq)]
pub struct PortRequest {
    pub id: u64,
    pub feed: &'static str,
    pub params: Value,
}

/// Why there is no answer to show.
#[derive(Clone, Debug, PartialEq, Eq)]
pub enum Trouble {
    /// The request was sent twice, and nobody answered.
    NoAnswer,
    /// The server refused, with this line.
    Refused(String),
}

/// What a window knows about one section.
#[derive(Clone, Debug, PartialEq)]
pub enum SectionView {
    Loading,
    Failed(Trouble),
    /// The server sent `null`: it does not apply to this player, or the game is switched off.
    NotHere,
    Data(Section),
}

/// One section that the server sent.
#[derive(Clone, Debug, PartialEq)]
pub struct Section {
    name: &'static str,
    frame: Arc<Value>,
    /// It may have changed since.
    pub old: bool,
    /// Why the last try to renew it failed.
    pub trouble: Option<Trouble>,
}

impl Section {
    #[must_use]
    pub fn data(&self) -> &Value {
        &self.frame[self.name]
    }

    /// The whole answer, for its header: `now_utc`, `port` and what else the feed adds.
    #[must_use]
    pub fn frame(&self) -> &Value {
        &self.frame
    }

    /// The same, to tell one answer from the next.
    #[must_use]
    pub fn answer(&self) -> &Arc<Value> {
        &self.frame
    }
}

/// One section with one set of parameters.
#[derive(Debug)]
struct Slot {
    feed: &'static str,
    section: &'static str,
    params: Params,
    view: SectionView,
    /// It goes into the next request that is made while a window shows it.
    due: bool,
    /// The newest request for it that is still open.
    ask: Option<u64>,
    /// The section's number in `panel.changed` when the answer was made.
    revision: u64,
    /// When the server that made the answer began to count, if it said so.
    started_utc: Option<i64>,
    /// The number of the newest request that brought an answer, and 0 before the first.
    answered: u64,
    /// The newest request that brought none, and why. To be told to wait is no trouble.
    unserved: Option<(u64, Option<Trouble>)>,
    /// How long a player who asked too often waits, and when that is over.
    waits: Option<Duration>,
    asks_again_at: Option<Instant>,
}

impl Slot {
    /// What is held stays on the screen until the answer comes.
    fn want(&mut self) {
        self.due = true;
        if !matches!(self.view, SectionView::Data(_) | SectionView::NotHere) {
            self.view = SectionView::Loading;
        }
    }

    /// Nothing has been read since it was last asked for. It stays so while no window shows the section.
    fn is_unread(&self) -> bool {
        self.due || self.ask.is_some()
    }

    fn outdated(&mut self) {
        if let SectionView::Data(section) = &mut self.view {
            section.old = true;
        }
        self.want();
    }

    /// Whether the answer to request `id` is news. It is none after the answer to a newer request.
    fn takes(&mut self, id: u64) -> bool {
        if self.ask == Some(id) {
            self.ask = None;
        }
        self.answered <= id
    }

    /// The number that a section goes by when nothing counts it. Which work of the operation the player
    /// may take depends on where their ship is docked. An answer's header has only the numbers of its own
    /// feed, so that one is not there. Whether they may ask for a site depends on their standing.
    fn goes_by(&self) -> Option<&'static str> {
        match (self.feed, self.section) {
            ("port.network", "isidis_operation") => Some("port.trade/ship"),
            ("build", "places") => Some("build/standing"),
            _ => None,
        }
    }

    /// The section's number. One that is not there has not changed, and its number is 0. The header
    /// of an answer may leave out the feed's name.
    fn number_in(&self, revisions: &Value) -> u64 {
        if let Some(other) = self.goes_by() {
            return revisions[other].as_u64().unwrap_or(0);
        }
        let number = |section: &str| {
            let told = revisions.get(format!("{}/{section}", self.feed));
            let told = told.or_else(|| revisions.get(section));
            told.and_then(Value::as_u64).unwrap_or(0)
        };
        if self.feed == PASSAGE_FEED {
            let told = PASSAGE_GOES_BY
                .iter()
                .filter_map(|key| revisions[*key].as_u64());
            return told.sum();
        }
        // The balance is in the header of `port.trade` and no section of its own. A window that shows
        // the wallet shows the ship's gauges with it. Both numbers only go up, and so does their sum.
        if self.feed == PORT_TRADE_FEED && self.section == "ship" {
            number("ship") + number("balance")
        } else {
            number(self.section)
        }
    }

    /// Who asks for passages too often gets none until `ask_again_utc`. Then it is asked for once more, and what
    /// is held stays on the screen, marked old.
    /// True when something is held. An answer to an older request can still come and be shown, and one that says to
    /// wait changes nothing after a newer request.
    fn told_to_wait(&mut self, id: u64, wait: Duration) -> bool {
        let is_newest = self.unserved_since(id).is_none();
        if is_newest {
            self.unserved = Some((id, None));
            self.waits = Some(wait);
        }
        match &mut self.view {
            SectionView::Data(section) if !section.data().is_null() => {
                section.old = true;
                if is_newest {
                    section.trouble = None;
                }
                true
            }
            _ => false,
        }
    }

    /// Whether a newer request than `id` brought no answer, and its trouble.
    fn unserved_since(&self, id: u64) -> Option<Option<Trouble>> {
        let newer = self.unserved.as_ref().filter(|(newer, _)| *newer > id);
        newer.map(|(_, trouble)| trouble.clone())
    }
}

/// One request. It keeps its number when it is sent a second time.
#[derive(Debug)]
struct Ask {
    id: u64,
    feed: &'static str,
    sections: Vec<&'static str>,
    params: Params,
    /// The numbers of `panel.changed` when it was sent: the answer is at least as new.
    revisions: Arc<Value>,
    sent_twice: bool,
    gives_up_at: Instant,
}

impl Ask {
    fn request(&self) -> PortRequest {
        let mut params = self.params.clone();
        if self.feed != PASSAGE_FEED {
            params.insert("sections".to_owned(), json!(self.sections));
        }
        PortRequest {
            id: self.id,
            feed: self.feed,
            params: Value::Object(params),
        }
    }

    fn asks_for(&self, slot: &Slot) -> bool {
        self.feed == slot.feed
            && self.sections.contains(&slot.section)
            && self.params == slot.params
    }
}

/// The store.
#[derive(Debug, Default)]
pub struct PortFeedStore {
    /// What each open window shows, by the window's name.
    windows: HashMap<&'static str, Vec<PortSections>>,
    /// What [`PortFeedStore::watch`] waits for.
    watched: Vec<PortSections>,
    slots: Vec<Slot>,
    asks: Vec<Ask>,
    /// When the sections that are due are asked for.
    asks_at: Option<Instant>,
    /// The last `panel.changed`, and `None` before the first one of a connection.
    started_utc: Option<i64>,
    revisions: Arc<Value>,
}

impl PortFeedStore {
    /// Read-only snapshot of every held port-feed section and deduplicated answer headers,
    /// sanitized in a single pass against a shared byte budget to match TacSim Shot Studio's
    /// `tacsim.panels.portFeeds` / `portFeedAnswers` schema without double-cloning.
    #[must_use]
    pub(crate) fn snapshot_sanitized(
        &self,
        max_depth: usize,
        budget: &mut usize,
    ) -> (Vec<Value>, Map<String, Value>) {
        use std::collections::{HashMap as StdHashMap, HashSet as StdHashSet};

        use super::app::snapshot::{is_sensitive_key, sanitize_json_budgeted};

        let mut sections_by_feed: StdHashMap<&'static str, StdHashSet<&'static str>> =
            StdHashMap::new();
        for slot in &self.slots {
            sections_by_feed
                .entry(slot.feed)
                .or_default()
                .insert(slot.section);
        }

        let mut frame_keys: StdHashMap<usize, String> = StdHashMap::new();
        let mut answers = Map::new();
        let mut answer_index: usize = 0;
        let mut rows = Vec::with_capacity(self.slots.len());

        for slot in &self.slots {
            let shown_count: usize = self
                .windows
                .values()
                .flat_map(|list| list.iter())
                .filter(|ps| ps.has(slot.feed, slot.section, &slot.params))
                .count();

            let (state_str, old, trouble, data, answer_key) = match &slot.view {
                SectionView::Loading => ("Loading", false, None, None, None),
                SectionView::NotHere => ("NotHere", false, None, None, None),
                SectionView::Failed(t) => {
                    let (st, msg) = match t {
                        Trouble::NoAnswer => ("NoAnswer", None),
                        Trouble::Refused(m) => ("Refused", Some(m.clone())),
                    };
                    (st, false, msg, None, None)
                }
                SectionView::Data(sec) => {
                    let msg = sec.trouble.as_ref().map(|t| match t {
                        Trouble::NoAnswer => "NoAnswer".to_owned(),
                        Trouble::Refused(m) => m.clone(),
                    });
                    let ptr = Arc::as_ptr(&sec.frame) as usize;
                    let key = if let Some(existing) = frame_keys.get(&ptr) {
                        existing.clone()
                    } else {
                        answer_index += 1;
                        let k = format!("{}#{answer_index}", slot.feed);
                        if let Some(obj) = sec.frame.as_object() {
                            let skip = sections_by_feed.get(slot.feed);
                            let mut hdr = Map::new();
                            for (hk, hv) in obj {
                                if is_sensitive_key(hk) {
                                    continue;
                                }
                                if !skip.is_some_and(|set| set.contains(hk.as_str())) {
                                    hdr.insert(
                                        hk.clone(),
                                        sanitize_json_budgeted(
                                            hv,
                                            max_depth.saturating_sub(1),
                                            budget,
                                        ),
                                    );
                                }
                            }
                            answers.insert(k.clone(), Value::Object(hdr));
                        }
                        frame_keys.insert(ptr, k.clone());
                        k
                    };
                    (
                        "Data",
                        sec.old,
                        msg,
                        Some(sanitize_json_budgeted(sec.data(), max_depth, budget)),
                        Some(key),
                    )
                }
            };

            let mut row = Map::new();
            row.insert("feed".to_owned(), json!(slot.feed));
            row.insert("section".to_owned(), json!(slot.section));
            if !slot.params.is_empty() {
                row.insert(
                    "params".to_owned(),
                    sanitize_json_budgeted(&Value::Object(slot.params.clone()), 3, budget),
                );
            }
            row.insert("shown".to_owned(), json!(shown_count));
            row.insert("state".to_owned(), json!(state_str));
            row.insert("old".to_owned(), json!(old));
            if let Some(tr) = trouble {
                row.insert("trouble".to_owned(), json!(tr));
            }
            if let Some(d) = data {
                row.insert("data".to_owned(), d);
            }
            if let Some(k) = answer_key {
                row.insert("answer".to_owned(), json!(k));
            }
            rows.push(Value::Object(row));
        }

        // Put visible sections first, matching Unity/Web snapshot order
        rows.sort_by(|a, b| {
            let sa = a["shown"].as_u64().unwrap_or(0);
            let sb = b["shown"].as_u64().unwrap_or(0);
            sb.cmp(&sa)
                .then_with(|| a["feed"].as_str().cmp(&b["feed"].as_str()))
                .then_with(|| a["section"].as_str().cmp(&b["section"].as_str()))
        });

        (rows, answers)
    }

    /// **What a window shows now**, an empty list once it has closed. A window may say it as often as
    /// it likes: only a section that it did not show before is asked for.
    pub fn show(&mut self, window: &'static str, shown: Vec<PortSections>) {
        let before = self.windows.get(window).map_or(&[][..], Vec::as_slice);
        if before == shown {
            return;
        }
        let before = self.windows.insert(window, shown.clone());
        let before = before.unwrap_or_default();
        for PortSections {
            feed,
            sections,
            params,
        } in shown
        {
            for section in sections {
                if !before.iter().any(|old| old.has(feed, section, &params)) {
                    self.slot(feed, section, &params).want();
                }
            }
        }
    }

    /// Sections that the client itself goes by, whatever is on the screen. They are asked for from the first
    /// hint that names one of them, so nobody asks for what never changed.
    pub fn watch(&mut self, sections: PortSections) {
        self.watched.push(sections);
    }

    #[must_use]
    pub fn view(&self, feed: &str, section: &str, params: &Params) -> &SectionView {
        self.slots
            .iter()
            .find(|slot| slot.feed == feed && slot.section == section && slot.params == *params)
            .map_or(&SectionView::Loading, |slot| &slot.view)
    }

    /// **Whether a section has yet to be read since it was last asked for**, whatever trouble it still shows from
    /// before. A request that failed has ended too.
    #[must_use]
    pub fn is_asking(&self, feed: &str, section: &str, params: &Params) -> bool {
        self.slots
            .iter()
            .find(|slot| slot.feed == feed && slot.section == section && slot.params == *params)
            .is_none_or(Slot::is_unread)
    }

    /// Ask again, whatever the parameters: after the player's own act, once when a time on the screen
    /// has passed, and for the refresh key.
    pub fn refresh(&mut self, feed: &str, sections: &[&str]) {
        for slot in &mut self.slots {
            if slot.feed == feed && sections.contains(&slot.section) {
                slot.outdated();
            }
        }
    }

    /// The answer to request `id`: a frame, or the server's line of refusal. True for a frame that it
    /// has taken, and false after the answer to a newer request.
    pub fn answer(&mut self, id: u64, event: &OutputEvent) -> bool {
        let Some(at) = self.asks.iter().position(|ask| ask.id == id) else {
            return false;
        };
        let ask = &self.asks[at];
        let frame = match event {
            OutputEvent::Sys(text) => {
                self.fail(id, &Trouble::Refused(clean(&text.to_plain_text())));
                return false;
            }
            OutputEvent::Panel { data, .. } if data["schema"]["id"] == ask.feed => data,
            _ => return false,
        };
        if frame["schema"]["version"] != version_of(ask.feed) {
            // The TUI runs in the gateway, and a new connection gets the newest one.
            let text = "This connection is older than the game. Connect again to read this.";
            self.fail(id, &Trouble::Refused(text.to_owned()));
            return false;
        }
        let off = frame["enabled"] == false;
        if !off && frame["params"] != ask.request().params {
            return false;
        }
        let ask = self.asks.remove(at);
        let frame = Arc::new(frame.clone());
        let passage = ask.feed == PASSAGE_FEED;
        // Nothing counts a passage, so the numbers in its header are none.
        let revisions = Some(&frame["revisions"]).filter(|told| told.is_object() && !passage);
        let revisions = revisions.unwrap_or(&ask.revisions);
        let wait = wait_of(&frame).filter(|_| passage && !off);
        let mut taken = false;
        for slot in self.slots.iter_mut().filter(|slot| ask.asks_for(slot)) {
            if !slot.takes(id) {
                continue;
            }
            taken = true;
            slot.started_utc = frame["started_utc"].as_i64();
            // When a newer request brought nothing, the answer is old, and only data can be marked so. The
            // number of the newer one stays.
            let newer = slot.unserved_since(id);
            if newer.is_none() {
                let told = slot.goes_by().map_or(revisions, |_| &ask.revisions);
                slot.revision = slot.number_in(told);
            }
            match wait {
                Some(wait) if slot.told_to_wait(id, wait) => continue,
                Some(_) => {}
                None => slot.answered = id,
            }
            let view = match frame.get(slot.section) {
                _ if off => SectionView::NotHere,
                // Without a passage the header still says why, and lists the ports.
                Some(Value::Null) if !passage => SectionView::NotHere,
                // An answer without a section that was asked for does not say that it is empty.
                None => SectionView::Failed(Trouble::NoAnswer),
                Some(_) => SectionView::Data(Section {
                    name: slot.section,
                    frame: Arc::clone(&frame),
                    // With a newer request out, this answer may already be old.
                    old: slot.is_unread() || newer.is_some(),
                    trouble: newer.clone().flatten(),
                }),
            };
            if newer.is_none() || matches!(view, SectionView::Data(_)) {
                slot.view = view;
            }
        }
        taken && !off
    }

    /// A `panel.changed` frame: ask again for what is on the screen, and mark the rest old.
    pub fn changed(&mut self, frame: &Value) {
        let known = frame["schema"]["id"] == PANEL_CHANGED_FEED
            && frame["schema"]["version"] == version_of(PANEL_CHANGED_FEED);
        let (true, Some(started), Some(revisions)) = (
            known,
            frame["started_utc"].as_i64(),
            frame.get("revisions").filter(|told| told.is_object()),
        ) else {
            return;
        };
        if self.started_utc.is_some_and(|before| before != started) {
            self.clear();
        }
        self.started_utc = Some(started);
        self.revisions = Arc::new(revisions.clone());
        for slot in &mut self.slots {
            let ask = self.asks.iter().find(|ask| slot.ask == Some(ask.id));
            let held = ask.map_or(slot.revision, |ask| slot.number_in(&ask.revisions));
            // An answer from before the first hint can be of an earlier count.
            let is_of_another = slot.started_utc.is_some_and(|told| told != started);
            if is_of_another || slot.number_in(revisions) != held {
                slot.started_utc = None;
                slot.outdated();
            }
        }
        let is_named = |of: &PortSections| {
            let mut keys = of.sections.iter().map(|s| format!("{}/{s}", of.feed));
            keys.any(|key| revisions.get(key).is_some())
        };
        let watched = mem::take(&mut self.watched);
        let (named, waits): (Vec<_>, Vec<_>) = watched.into_iter().partition(is_named);
        self.watched = waits;
        if !named.is_empty() {
            let shown = self.windows.get(WATCH).into_iter().flatten().cloned();
            let shown = shown.chain(named).collect();
            self.show(WATCH, shown);
        }
    }

    /// A new login. The requests of the last one are never answered, and what is held may be old.
    pub fn connected(&mut self) {
        self.asks.clear();
        self.started_utc = None;
        self.revisions = Arc::default();
        for slot in &mut self.slots {
            slot.ask = None;
            slot.started_utc = None;
            slot.outdated();
        }
    }

    /// Another character, or a server that counts anew: nothing that is held is good.
    pub fn clear(&mut self) {
        for slot in &mut self.slots {
            slot.view = SectionView::Loading;
        }
        self.connected();
    }

    /// **The store's clock**: the requests to send now, and whether to paint because nobody answered
    /// an older one.
    #[must_use]
    pub fn tick(&mut self, now: Instant) -> (Vec<PortRequest>, bool) {
        let mut requests = Vec::new();
        for slot in &mut self.slots {
            if let Some(waits) = slot.waits.take() {
                slot.asks_again_at = Some(now + waits);
            }
            if slot.asks_again_at.is_some_and(|at| at <= now) {
                slot.asks_again_at = None;
                slot.want();
            }
        }
        let is_due = |slot: &Slot| slot.due && on_screen(&self.windows, slot);
        if !self.slots.iter().any(is_due) {
            self.asks_at = None;
        } else if *self.asks_at.get_or_insert(now + GATHER) <= now {
            self.asks_at = None;
            let asks = self.ask_for_all_due(now);
            requests.extend(asks.iter().map(Ask::request));
            self.asks.extend(asks);
        }
        let mut lost = Vec::new();
        for ask in self.asks.iter_mut().filter(|ask| ask.gives_up_at <= now) {
            let waits = |slot: &Slot| slot.ask == Some(ask.id) && on_screen(&self.windows, slot);
            if !ask.sent_twice && self.slots.iter().any(waits) {
                ask.sent_twice = true;
                ask.gives_up_at = now + ANSWER;
                requests.push(ask.request());
            } else {
                lost.push(ask.id);
            }
        }
        for id in &lost {
            self.fail(*id, &Trouble::NoAnswer);
        }
        (requests, !lost.is_empty())
    }

    /// One request for each feed. Sections with other parameters go in one of their own, because a
    /// parameter can change what another window reads.
    fn ask_for_all_due(&mut self, now: Instant) -> Vec<Ask> {
        let mut asks: Vec<Ask> = Vec::new();
        for slot in &mut self.slots {
            if !slot.due || !on_screen(&self.windows, slot) {
                continue;
            }
            slot.due = false;
            let same = |ask: &Ask| ask.feed == slot.feed && ask.params == slot.params;
            let at = asks.iter().position(same).unwrap_or(asks.len());
            if at == asks.len() {
                asks.push(Ask {
                    id: NEXT_ASK.fetch_add(1, Ordering::Relaxed),
                    feed: slot.feed,
                    sections: Vec::new(),
                    params: slot.params.clone(),
                    revisions: Arc::clone(&self.revisions),
                    sent_twice: false,
                    gives_up_at: now + ANSWER,
                });
            }
            let ask = &mut asks[at];
            ask.sections.push(slot.section);
            slot.ask = Some(ask.id);
        }
        asks
    }

    /// There is no answer. A section with a newer request waits for that one, also when it is only due.
    fn fail(&mut self, id: u64, trouble: &Trouble) {
        let Some(at) = self.asks.iter().position(|ask| ask.id == id) else {
            return;
        };
        let ask = self.asks.remove(at);
        for slot in self.slots.iter_mut().filter(|slot| slot.ask == Some(id)) {
            slot.ask = None;
            if slot.due {
                continue;
            }
            slot.unserved = Some((id, Some(trouble.clone())));
            // A refusal is the answer until the section changes. A lost answer is none.
            if matches!(trouble, Trouble::Refused(_)) {
                slot.revision = slot.number_in(&ask.revisions);
            }
            if let SectionView::Data(section) = &mut slot.view {
                section.old = true;
                section.trouble = Some(trouble.clone());
            } else {
                slot.view = SectionView::Failed(trouble.clone());
            }
        }
    }

    fn slot(&mut self, feed: &'static str, section: &'static str, params: &Params) -> &mut Slot {
        let same =
            |slot: &Slot| slot.feed == feed && slot.section == section && slot.params == *params;
        let at = self.slots.iter().position(same).unwrap_or_else(|| {
            if self.slots.len() >= MAX_SLOTS {
                let hidden = |slot: &Slot| !on_screen(&self.windows, slot);
                if let Some(at) = self.slots.iter().position(hidden) {
                    self.slots.remove(at);
                }
            }
            self.slots.push(Slot {
                feed,
                section,
                params: params.clone(),
                view: SectionView::Loading,
                due: false,
                ask: None,
                revision: 0,
                started_utc: None,
                answered: 0,
                unserved: None,
                waits: None,
                asks_again_at: None,
            });
            self.slots.len() - 1
        });
        &mut self.slots[at]
    }
}

/// How long the server says to wait before the next request, if it does.
fn wait_of(frame: &Value) -> Option<Duration> {
    let time = |key: &str| frame[key].as_i64();
    let (again, now) = time("ask_again_utc").zip(time("now_utc"))?;
    let secs = u64::try_from(again - now).unwrap_or(0).max(1);
    Some(Duration::from_secs(secs))
}

fn on_screen(windows: &HashMap<&'static str, Vec<PortSections>>, slot: &Slot) -> bool {
    let shown = |sections: &PortSections| sections.has(slot.feed, slot.section, &slot.params);
    windows.values().flatten().any(shown)
}

/// **One section in a window.** It draws the section when there is one, and otherwise says why there
/// is none, so that a lost or refused answer never looks like an empty list. `key` is the one that the
/// window binds to [`PortFeedStore::refresh`]: some of the port drawers use `r` for something else.
pub fn section_lines(
    view: &SectionView,
    key: &str,
    rows: impl FnOnce(&Section) -> Vec<Line<'static>>,
) -> Vec<Line<'static>> {
    let failed = |before: &str, trouble: &Trouble| {
        let why = match trouble {
            Trouble::NoAnswer => "No answer from the game.",
            Trouble::Refused(text) => text,
        };
        Line::styled(
            format!("{before}{why} Press {key} to ask again."),
            Style::default().fg(Color::Yellow),
        )
    };
    match view {
        SectionView::Loading => vec![Line::from(dim_span_owned("(loading...)"))],
        SectionView::NotHere => vec![Line::from(dim_span_owned("There is nothing here for you."))],
        SectionView::Failed(trouble) => vec![failed("", trouble)],
        SectionView::Data(section) => {
            let trouble = section.trouble.as_ref();
            let mut lines: Vec<_> = trouble
                .map(|trouble| failed("This may be out of date. ", trouble))
                .into_iter()
                .collect();
            lines.extend(rows(section));
            lines
        }
    }
}

/// **A key that acts is drawn from its gate** (Q-53-1): `can_cancel` of a row, with its reason in
/// `cancel_blocked_text`.
#[derive(Clone, Debug, PartialEq, Eq)]
pub enum Gate {
    /// The server sent `null`: the act is not for this player, and the key is not drawn.
    NotOffered,
    Open,
    /// The key does nothing, for this reason in the words of the command.
    Shut(String),
}

impl Gate {
    /// `gate` starts with `can_` or `may_`. One that is not there is unknown, and that is neither yes
    /// nor no.
    #[must_use]
    pub fn of(row: &Value, gate: &str) -> Gate {
        match row.get(gate) {
            None => Gate::Shut("The server did not say whether you can.".to_owned()),
            Some(Value::Null) => Gate::NotOffered,
            Some(Value::Bool(true)) => Gate::Open,
            Some(_) => {
                let act = gate.split_once('_').map_or(gate, |(_, act)| act);
                let reason = row[format!("{act}_blocked_text")].as_str();
                Gate::Shut(clean(reason.unwrap_or("You cannot do this now.")))
            }
        }
    }

    /// The key and what it does, or the reason in place of the key.
    #[must_use]
    pub fn line(&self, key: &str, act: &str) -> Option<Line<'static>> {
        match self {
            Gate::NotOffered => None,
            Gate::Open => Some(Line::from(vec![
                Span::styled(format!("{key}: "), Style::default().fg(Color::Yellow)),
                Span::raw(act.to_owned()),
            ])),
            Gate::Shut(reason) => Some(Line::from(dim_span_owned(&format!("{act}: {reason}")))),
        }
    }
}

/// The request layer against a recorded server. **Every desk that moves onto a feed gets a test
/// here**: open it by its keys, and expect no command from it.
#[cfg(test)]
mod tests {
    use mush_proto::RichText;

    use super::super::pixel::FRAME_INTERVAL;
    use super::super::recorded_server::{ANSWERED, RecordedServer, panel, sample};
    use super::*;

    const HOUR: Duration = Duration::from_secs(3600);
    const ASKED: Duration = FRAME_INTERVAL.saturating_add(GATHER);
    const HULLS: &[&str] = &["hulls"];
    const PASSENGERS: &[&str] = &["passengers"];
    const TOO_FAST: &str = "You're doing that too fast.";

    /// A window shows sections of one feed, and none when the list is empty.
    fn show(
        server: &mut RecordedServer,
        window: &'static str,
        feed: &'static str,
        of: &'static [&'static str],
    ) {
        let shown = (!of.is_empty()).then(|| PortSections::new(feed, of));
        server
            .app
            .port_feeds
            .show(window, shown.into_iter().collect());
    }

    fn view<'a>(server: &'a RecordedServer, feed: &str, section: &str) -> &'a SectionView {
        server.app.port_feeds.view(feed, section, &Params::new())
    }

    /// The section as data, or a failed test.
    fn data<'a>(server: &'a RecordedServer, feed: &str, section: &str) -> &'a Section {
        match view(server, feed, section) {
            SectionView::Data(section) => section,
            other => panic!("{feed} {section} is {other:?}"),
        }
    }

    fn asked(server: &mut RecordedServer) -> Vec<(&'static str, Value)> {
        let requests = server.asked.drain(..);
        requests
            .map(|request| (request.feed, request.params))
            .collect()
    }

    fn refused(line: &str) -> SectionView {
        SectionView::Failed(Trouble::Refused(line.to_owned()))
    }

    /// A window as text, with `u` as its refresh key: the section's own row is its data.
    fn drawn(view: &SectionView) -> Vec<String> {
        let rows = |section: &Section| vec![Line::raw(section.data().to_string())];
        section_lines(view, "u", rows)
            .iter()
            .map(Line::to_string)
            .collect()
    }

    // ---- asking ----

    #[test]
    fn it_asks_once_for_each_feed_and_sends_no_command() {
        let mut server = RecordedServer::new();
        show(&mut server, "one", "port.fleet", HULLS);
        show(&mut server, "two", "port.finance", &["credit"]);
        server.pass(ASKED - FRAME_INTERVAL);
        show(&mut server, "three", "port.fleet", PASSENGERS);
        assert_eq!(asked(&mut server), []);
        assert_eq!(*view(&server, "port.fleet", "hulls"), SectionView::Loading);

        server.pass(FRAME_INTERVAL);
        assert_eq!(
            asked(&mut server),
            [
                ("port.fleet", json!({ "sections": ["hulls", "passengers"] })),
                ("port.finance", json!({ "sections": ["credit"] })),
            ]
        );
        server.pass(server.latency);
        let fleet = sample("port_fleet.json");
        let hulls = data(&server, "port.fleet", "hulls");
        assert_eq!(*hulls.data(), fleet["hulls"]);
        assert_eq!(hulls.frame()["now_utc"], fleet["now_utc"]);
        assert_eq!((hulls.old, &hulls.trouble), (false, &None));
        assert_eq!(server.commands, [""; 0]);
    }

    #[test]
    fn it_reads_every_section_of_every_sample() {
        let mut server = RecordedServer::new();
        let of_ports =
            |(feed, _): &(String, Value)| feed.starts_with("port.") && feed != PASSAGE_FEED;
        for (feed, frame) in server.frames.clone().into_iter().filter(of_ports) {
            let names: Vec<String> =
                serde_json::from_value(frame["params"]["sections"].clone()).unwrap();
            let names: Vec<&'static str> = names.into_iter().map(|name| &*name.leak()).collect();
            let (feed, names): (&'static str, &'static [&'static str]) =
                (feed.leak(), names.leak());
            show(&mut server, "desk", feed, names);
            server.pass(ANSWERED);
            for name in names {
                let sent = &frame[name];
                match view(&server, feed, name) {
                    SectionView::Data(section) => assert_eq!(section.data(), sent, "{feed} {name}"),
                    other => assert_eq!((other, sent), (&SectionView::NotHere, &Value::Null)),
                }
            }
        }
    }

    #[test]
    fn two_windows_of_one_feed_both_stay_filled() {
        let mut server = RecordedServer::new();
        show(&mut server, "one", "port.fleet", HULLS);
        server.pass(ANSWERED);
        show(&mut server, "two", "port.fleet", PASSENGERS);
        server.pass(ANSWERED);
        assert!(!data(&server, "port.fleet", "hulls").old);
        assert!(!data(&server, "port.fleet", "passengers").old);

        // The same section, asked for in another way, goes in a request of its own.
        let fleet = sample("port_fleet.json");
        let mut held = sample("port_fleet_held.json");
        held["params"] = fleet["params"].clone();
        server.frames.insert("port.fleet".to_owned(), held.clone());
        asked(&mut server);
        let finished =
            Params::from_iter([("include_completed_passengers".to_owned(), json!(true))]);
        let of_finished = PortSections {
            params: finished.clone(),
            ..PortSections::new("port.fleet", PASSENGERS)
        };
        let shown = vec![PortSections::new("port.fleet", HULLS), of_finished];
        server.app.port_feeds.show("three", shown);
        server.pass(ANSWERED);
        assert_eq!(
            asked(&mut server),
            [
                ("port.fleet", json!({ "sections": ["hulls"] })),
                (
                    "port.fleet",
                    json!({ "sections": ["passengers"], "include_completed_passengers": true })
                ),
            ]
        );
        assert_eq!(
            *data(&server, "port.fleet", "passengers").data(),
            fleet["passengers"]
        );
        let of_finished = server
            .app
            .port_feeds
            .view("port.fleet", "passengers", &finished);
        assert!(matches!(of_finished, SectionView::Data(got) if *got.data() == held["passengers"]));
    }

    #[test]
    fn it_asks_nothing_by_itself_and_nothing_for_a_window_that_closed() {
        let mut server = RecordedServer::new();
        show(&mut server, "desk", "port.fleet", HULLS);
        server.pass(ANSWERED);
        for _ in 0..100 {
            show(&mut server, "desk", "port.fleet", HULLS);
            server.pass(FRAME_INTERVAL);
        }
        server.pass(HOUR);
        assert_eq!(asked(&mut server).len(), 1);

        show(&mut server, "desk", "port.fleet", &[]);
        server.app.port_feeds.refresh("port.fleet", HULLS);
        show(&mut server, "other", "port.fleet", PASSENGERS);
        show(&mut server, "other", "port.fleet", &[]);
        server.pass(ANSWERED);
        assert_eq!(asked(&mut server), []);
        assert!(data(&server, "port.fleet", "hulls").old);

        show(&mut server, "desk", "port.fleet", HULLS);
        server.pass(ANSWERED);
        assert_eq!(asked(&mut server).len(), 1, "it opened again");
        assert!(!data(&server, "port.fleet", "hulls").old);
    }

    #[test]
    fn a_window_that_shows_one_more_section_asks_for_that_one_alone() {
        let mut server = RecordedServer::new();
        show(&mut server, "desk", "port.fleet", HULLS);
        server.pass(ANSWERED);
        asked(&mut server);
        show(&mut server, "desk", "port.fleet", &["hulls", "passengers"]);
        server.pass(ANSWERED);
        let passengers = [("port.fleet", json!({ "sections": ["passengers"] }))];
        assert_eq!(asked(&mut server), passengers);
    }

    #[test]
    fn after_an_act_it_asks_for_that_section_and_shows_the_old_one_meanwhile() {
        let mut server = RecordedServer::new();
        show(&mut server, "desk", "port.industry", &["orders", "recipes"]);
        server.pass(ANSWERED);
        asked(&mut server);
        server.app.port_feeds.refresh("port.industry", &["orders"]);
        assert!(data(&server, "port.industry", "orders").old);
        server.pass(ANSWERED);
        assert_eq!(
            asked(&mut server),
            [("port.industry", json!({ "sections": ["orders"] }))]
        );
        assert!(!data(&server, "port.industry", "orders").old);
    }

    // ---- no answer ----

    #[test]
    fn it_gives_up_after_five_seconds_asks_once_more_and_then_says_so() {
        let mut server = RecordedServer::new();
        server.silent = true;
        show(&mut server, "desk", "port.fleet", HULLS);
        server.pass(ASKED + ANSWER - FRAME_INTERVAL);
        assert_eq!(server.asked.len(), 1);
        server.pass(FRAME_INTERVAL);
        assert_eq!(server.asked.len(), 2);
        assert_eq!(server.asked[0], server.asked[1], "with the same number");
        assert_eq!(*view(&server, "port.fleet", "hulls"), SectionView::Loading);
        server.pass(ANSWER);
        let lost = view(&server, "port.fleet", "hulls");
        assert_eq!(*lost, SectionView::Failed(Trouble::NoAnswer));
        assert_eq!(
            drawn(lost),
            ["No answer from the game. Press u to ask again."]
        );
        server.pass(HOUR);
        assert_eq!(asked(&mut server).len(), 2);

        server.silent = false;
        server.app.port_feeds.refresh("port.fleet", HULLS);
        assert_eq!(*view(&server, "port.fleet", "hulls"), SectionView::Loading);
        server.pass(ANSWERED);
        assert_eq!(data(&server, "port.fleet", "hulls").trouble, None);
    }

    #[test]
    fn only_a_lost_answer_asks_for_a_repaint() {
        let mut store = PortFeedStore::default();
        store.show("desk", vec![PortSections::new("port.fleet", HULLS)]);
        let start = Instant::now();
        let mut at = |time| {
            let (requests, repaint) = store.tick(start + time);
            (requests.len(), repaint)
        };
        assert_eq!(at(Duration::ZERO), (0, false));
        assert_eq!(at(GATHER), (1, false));
        assert_eq!(at(GATHER + ANSWER), (1, false));
        assert_eq!(at(GATHER + 2 * ANSWER), (0, true));
        assert_eq!(at(HOUR), (0, false));
    }

    #[test]
    fn a_refusal_is_shown_in_the_servers_words_and_stays_out_of_the_scrollback() {
        let mut server = RecordedServer::new();
        let screen = server.screen();
        show(&mut server, "desk", "port.fleet", &["no_such_section"]);
        server.pass(ANSWERED);
        let line = "Invalid port fleet query.";
        assert_eq!(
            *view(&server, "port.fleet", "no_such_section"),
            refused(line)
        );
        assert_eq!(server.screen(), screen);
        // The same line to a query without a number goes where it always went.
        let line = OutputEvent::Sys(RichText::plain(line));
        server.deliver(&OutputEvent::Reply {
            id: 0,
            event: Box::new(line),
        });
        assert_ne!(server.screen(), screen);
    }

    #[test]
    fn an_answer_goes_to_the_store_alone_also_when_it_comes_too_late() {
        let mut server = RecordedServer::new();
        show(&mut server, "desk", "port.trade", &["ship"]);
        server.pass(ANSWERED);
        assert!(!data(&server, "port.trade", "ship").old);
        let screen = server.screen();
        let id = server.asked[0].id;
        let mut late = server.frames["port.trade"].clone();
        late["ship"]["hull_name"] = json!("Copperfinch");
        late["ship"]["voyage"] = json!({ "status": "under_way" });
        for event in [
            panel("port.trade", late),
            OutputEvent::Sys(RichText::plain(TOO_FAST)),
        ] {
            let event = Box::new(event);
            server.deliver(&OutputEvent::Reply { id, event });
        }
        // The strip of the voyage goes by the last answer that was taken.
        assert!(!server.app.port_walk.has_voyage());
        assert_eq!(server.screen(), screen);
    }

    #[test]
    fn a_refusal_is_the_answer_until_the_section_changes() {
        let mut server = RecordedServer::new();
        server.refusal = Some("Not now.");
        server.change(&["port.fleet/hulls"]);
        show(&mut server, "desk", "port.fleet", HULLS);
        server.pass(ANSWERED);
        server.change(&["port.finance/credit"]);
        server.pass(2 * ANSWER);
        assert_eq!(asked(&mut server).len(), 1);
        server.change(&["port.fleet/hulls"]);
        server.pass(ANSWERED);
        assert_eq!(asked(&mut server).len(), 1);
    }

    #[test]
    fn no_refusal_is_shown_while_a_newer_request_is_out() {
        let mut server = RecordedServer::new();
        server.latency = 2 * ASKED;
        server.refusal = Some("Not now.");
        show(&mut server, "desk", "port.fleet", HULLS);
        server.pass(ASKED);
        server.refusal = None;
        server.app.port_feeds.refresh("port.fleet", HULLS);
        server.pass(server.latency);
        assert_eq!(asked(&mut server).len(), 2);
        assert_eq!(*view(&server, "port.fleet", "hulls"), SectionView::Loading);
        server.pass(ASKED);
        assert!(!data(&server, "port.fleet", "hulls").old);
    }

    #[test]
    fn a_read_that_went_out_before_says_nothing_of_the_one_that_is_due() {
        let mut server = RecordedServer::new();
        show(&mut server, "desk", "port.fleet", HULLS);
        server.pass(ANSWERED);
        server.latency = 2 * ASKED;
        server.refusal = Some("Not now.");
        server.app.port_feeds.refresh("port.fleet", HULLS);
        server.pass(2 * ASKED + GATHER / 2);
        server.refusal = None;
        server.app.port_feeds.refresh("port.fleet", HULLS);
        // The refusal comes while the next request still gathers its sections.
        server.pass(ASKED - GATHER / 2 + 2 * FRAME_INTERVAL);
        assert_eq!(asked(&mut server).len(), 2);
        let asks = |server: &RecordedServer| {
            let feeds = &server.app.port_feeds;
            feeds.is_asking("port.fleet", "hulls", &Params::new())
        };
        let (hulls, asking) = (data(&server, "port.fleet", "hulls"), asks(&server));
        assert_eq!(hulls.trouble, None);
        assert!(hulls.old && asking);
        server.pass(4 * ASKED);
        let (hulls, asking) = (data(&server, "port.fleet", "hulls"), asks(&server));
        assert!(!hulls.old && !asking);
    }

    // The three stores have this story and the next.
    #[test]
    fn an_older_answer_after_a_newer_refusal_is_taken_but_stays_old() {
        let mut server = RecordedServer::new();
        server.latency = 4 * ASKED;
        show(&mut server, "desk", "port.operations", &["notes"]);
        server.pass(ASKED);
        server.latency = FRAME_INTERVAL;
        server.refusal = Some(TOO_FAST);
        server.change(&["port.operations/notes"]);
        server.pass(2 * ASKED);
        assert_eq!(
            *view(&server, "port.operations", "notes"),
            refused(TOO_FAST)
        );
        server.pass(4 * ASKED);
        let notes = data(&server, "port.operations", "notes");
        assert_eq!(*notes.data(), sample("port_operations.json")["notes"]);
        let trouble = Some(Trouble::Refused(TOO_FAST.to_owned()));
        assert_eq!((notes.old, &notes.trouble), (true, &trouble));
        // It has the number of the refusal still, so a hint for something else asks nothing.
        server.change(&["port.finance/credit"]);
        server.pass(ANSWERED);
        assert_eq!(asked(&mut server).len(), 2);

        server.refusal = None;
        server.app.port_feeds.refresh("port.operations", &["notes"]);
        server.pass(ANSWERED);
        let notes = data(&server, "port.operations", "notes");
        assert_eq!((notes.old, &notes.trouble), (false, &None));
    }

    #[test]
    fn an_older_answer_after_a_newer_one_is_dropped() {
        let mut server = RecordedServer::new();
        let clock = |server: &mut RecordedServer, now: u64| {
            let trade = server.frames.get_mut("port.trade").unwrap();
            trade["now_utc"] = json!(now);
            trade["balance_minor"] = json!(now);
        };
        clock(&mut server, 1);
        server.latency = 4 * ASKED;
        show(&mut server, "desk", "port.trade", &["ship"]);
        server.pass(ASKED);
        clock(&mut server, 2);
        server.latency = FRAME_INTERVAL;
        server.app.port_feeds.refresh("port.trade", &["ship"]);
        server.pass(2 * ASKED);
        for _ in 0..2 {
            let ship = data(&server, "port.trade", "ship");
            assert_eq!(ship.frame()["now_utc"], 2);
            assert_eq!((ship.old, &ship.trouble), (false, &None));
            // The drawer goes by the last answer that was taken.
            assert_eq!(server.app.port_walk.credits_minor(), Some(2));
            server.pass(4 * ASKED);
        }
    }

    #[test]
    fn it_does_not_ask_a_second_time_for_a_window_that_closed() {
        let mut server = RecordedServer::new();
        server.silent = true;
        show(&mut server, "desk", "port.fleet", HULLS);
        server.pass(ASKED);
        show(&mut server, "desk", "port.fleet", &[]);
        server.pass(2 * ANSWER);
        assert_eq!(asked(&mut server).len(), 1);
    }

    #[test]
    fn it_keeps_what_it_holds_when_the_next_answer_is_refused_or_lost() {
        let mut server = RecordedServer::new();
        show(&mut server, "desk", "port.fleet", HULLS);
        server.pass(ANSWERED);
        let hulls = sample("port_fleet.json")["hulls"].clone();
        assert_eq!(
            drawn(view(&server, "port.fleet", "hulls")),
            [hulls.to_string()]
        );

        server.refusal = Some(TOO_FAST);
        server.app.port_feeds.refresh("port.fleet", HULLS);
        server.pass(ANSWERED);
        assert!(data(&server, "port.fleet", "hulls").old);
        assert_eq!(
            drawn(view(&server, "port.fleet", "hulls")),
            [
                "This may be out of date. You're doing that too fast. Press u to ask again."
                    .to_owned(),
                hulls.to_string(),
            ]
        );

        server.silent = true;
        server.app.port_feeds.refresh("port.fleet", HULLS);
        server.pass(ASKED + 2 * ANSWER);
        let held = data(&server, "port.fleet", "hulls");
        assert_eq!((held.data(), held.old), (&hulls, true));
        assert_eq!(held.trouble, Some(Trouble::NoAnswer));
    }

    #[test]
    fn it_takes_no_answer_to_another_question_and_no_section_that_was_left_out() {
        let mut server = RecordedServer::new();
        server.silent = true;
        let answer = |server: &mut RecordedServer, frame: Value| {
            let id = server.asked.last().unwrap().id;
            let event = Box::new(panel("port.fleet", frame));
            server.deliver(&OutputEvent::Reply { id, event });
        };
        let with = |changes: &[(&str, Value)]| {
            let mut frame = sample("port_fleet.json");
            for (key, value) in changes {
                frame[key] = value.clone();
            }
            frame
        };
        let params = json!({ "sections": ["hulls"] });
        show(&mut server, "one", "port.fleet", HULLS);
        server.pass(ASKED);
        let other_hull = json!({ "sections": ["hulls"], "hull_id": "#9" });
        answer(&mut server, with(&[("params", other_hull)]));
        assert_eq!(*view(&server, "port.fleet", "hulls"), SectionView::Loading);
        server.pass(ANSWER);
        let finance = json!({ "id": "port.finance", "version": 1 });
        answer(
            &mut server,
            with(&[("params", params.clone()), ("schema", finance)]),
        );
        server.pass(ANSWER);
        assert_eq!(
            *view(&server, "port.fleet", "hulls"),
            SectionView::Failed(Trouble::NoAnswer)
        );
        // Nobody waits for this one any more.
        answer(&mut server, with(&[("params", params)]));
        assert_eq!(
            *view(&server, "port.fleet", "hulls"),
            SectionView::Failed(Trouble::NoAnswer)
        );

        show(&mut server, "two", "port.fleet", PASSENGERS);
        server.pass(ASKED);
        answer(
            &mut server,
            with(&[("schema", json!({ "id": "port.fleet", "version": 2 }))]),
        );
        let newer = view(&server, "port.fleet", "passengers");
        assert!(
            matches!(newer, SectionView::Failed(Trouble::Refused(_))),
            "{newer:?}"
        );

        show(&mut server, "three", "port.fleet", &["crew_status"]);
        server.pass(ASKED);
        let mut without = with(&[("params", json!({ "sections": ["crew_status"] }))]);
        without.as_object_mut().unwrap().remove("crew_status");
        answer(&mut server, without);
        assert_eq!(
            *view(&server, "port.fleet", "crew_status"),
            SectionView::Failed(Trouble::NoAnswer)
        );
    }

    #[test]
    fn what_is_not_for_the_player_is_not_here() {
        let mut server = RecordedServer::new();
        // Somebody who is held reads no list of captives: the server sends null.
        server.frames.get_mut("port.fleet").unwrap()["captives"] = Value::Null;
        show(&mut server, "desk", "port.fleet", &["captives"]);
        server.pass(ANSWERED);
        let nobody = view(&server, "port.fleet", "captives");
        assert_eq!(*nobody, SectionView::NotHere);
        assert_eq!(drawn(nobody), ["There is nothing here for you."]);

        let off = json!({ "schema": { "id": "port.finance", "version": 1 }, "enabled": false });
        show(&mut server, "desk", "port.finance", &["credit"]);
        server.silent = true;
        server.pass(ASKED);
        let id = server.asked.last().unwrap().id;
        let event = Box::new(panel("port.finance", off));
        server.deliver(&OutputEvent::Reply { id, event });
        assert_eq!(
            *view(&server, "port.finance", "credit"),
            SectionView::NotHere
        );
    }

    // ---- panel.changed ----

    #[test]
    fn a_change_asks_for_what_is_on_the_screen_and_marks_the_rest_old() {
        for in_header in [true, false] {
            let mut server = RecordedServer::new();
            server.numbers_in_header = in_header;
            server.change(&[]);
            show(&mut server, "one", "port.fleet", PASSENGERS);
            show(&mut server, "two", "port.fleet", HULLS);
            show(&mut server, "three", "port.finance", &["credit"]);
            server.pass(ANSWERED);
            show(&mut server, "one", "port.fleet", &[]);
            asked(&mut server);

            server.change(&["port.fleet/hulls", "port.fleet/passengers"]);
            server.pass(ANSWERED);
            let hulls = [("port.fleet", json!({ "sections": ["hulls"] }))];
            assert_eq!(asked(&mut server), hulls);
            assert!(!data(&server, "port.fleet", "hulls").old);
            assert!(data(&server, "port.fleet", "passengers").old);

            // The same numbers again, and one of a section that nobody has opened.
            server.change(&["port.jobs/work"]);
            server.pass(ANSWERED);
            assert_eq!(asked(&mut server), []);
        }
    }

    #[test]
    fn it_does_not_ask_again_for_a_change_that_the_answer_already_had() {
        let mut server = RecordedServer::new();
        server.numbers_in_header = true;
        server.change(&[]);
        show(&mut server, "desk", "port.fleet", HULLS);
        server.pass(ANSWERED);
        server.revisions.insert("port.fleet/hulls", 1);
        server.app.port_feeds.refresh("port.fleet", HULLS);
        server.pass(ANSWERED);
        server.change(&[]);
        server.pass(ANSWERED);
        assert_eq!(asked(&mut server).len(), 2);
    }

    #[test]
    fn it_asks_again_when_a_change_comes_while_an_answer_is_on_its_way() {
        let mut server = RecordedServer::new();
        server.change(&[]);
        show(&mut server, "desk", "port.fleet", HULLS);
        server.pass(ASKED);
        server.change(&["port.fleet/hulls"]);
        server.pass(server.latency);
        assert!(data(&server, "port.fleet", "hulls").old);
        // A frame about something else is no second change.
        server.change(&["port.finance/credit"]);
        server.pass(ANSWERED);
        assert_eq!(asked(&mut server).len(), 2);
        server.change(&["port.finance/credit"]);
        server.pass(ANSWERED);
        assert_eq!(asked(&mut server), []);
        assert!(!data(&server, "port.fleet", "hulls").old);
    }

    #[test]
    fn it_does_not_ask_twice_for_one_change_when_a_frame_comes_for_something_else() {
        let mut server = RecordedServer::new();
        server.change(&["port.fleet/hulls"]);
        show(&mut server, "desk", "port.fleet", HULLS);
        server.pass(ASKED);
        server.change(&["port.finance/credit"]);
        server.pass(ANSWERED);
        assert_eq!(asked(&mut server).len(), 1);
    }

    #[test]
    fn it_drops_everything_when_the_server_counts_anew() {
        let mut server = RecordedServer::new();
        server.change(&["port.fleet/hulls", "port.fleet/passengers"]);
        show(&mut server, "one", "port.fleet", PASSENGERS);
        show(&mut server, "two", "port.fleet", HULLS);
        server.pass(ANSWERED);
        show(&mut server, "one", "port.fleet", &[]);
        asked(&mut server);

        // Even where the numbers agree.
        server.started_utc += 60;
        server.change(&[]);
        assert_eq!(*view(&server, "port.fleet", "hulls"), SectionView::Loading);
        assert_eq!(
            *view(&server, "port.fleet", "passengers"),
            SectionView::Loading
        );
        server.pass(ANSWERED);
        let hulls = [("port.fleet", json!({ "sections": ["hulls"] }))];
        assert_eq!(asked(&mut server), hulls);
        assert!(!data(&server, "port.fleet", "hulls").old);
    }

    #[test]
    fn an_answer_from_before_the_first_hint_is_compared_by_the_start_that_it_tells() {
        for restarted in [true, false] {
            let mut server = RecordedServer::new();
            server.numbers_in_header = true;
            show(&mut server, "desk", "port.operations", &["notes"]);
            server.pass(ANSWERED);
            asked(&mut server);
            // The numbers agree.
            server.started_utc += if restarted { 60 } else { 0 };
            for asks in [usize::from(restarted), 0] {
                server.change(&[]);
                assert_eq!(data(&server, "port.operations", "notes").old, asks > 0);
                server.pass(ANSWERED);
                assert_eq!(asked(&mut server).len(), asks);
                let notes = data(&server, "port.operations", "notes");
                assert!(!notes.old);
                assert_eq!(notes.frame()["started_utc"], server.started_utc);
            }
            // After a login all is asked for anyway, so the hint finds that request out and asks for no other.
            server.started_utc += 60;
            server.app.port_feeds.connected();
            server.pass(ASKED);
            server.change(&[]);
            server.pass(ANSWERED);
            assert_eq!(asked(&mut server).len(), 1);
        }
    }

    // ---- a new login ----

    #[test]
    fn after_a_hello_what_is_held_is_old_and_what_is_on_the_screen_is_asked_for() {
        let mut server = RecordedServer::new();
        server.change(&["port.fleet/hulls"]);
        show(&mut server, "one", "port.fleet", PASSENGERS);
        show(&mut server, "two", "port.fleet", HULLS);
        server.pass(ANSWERED);
        show(&mut server, "one", "port.fleet", &[]);
        asked(&mut server);
        server.deliver(&OutputEvent::Hello {
            proto: 1,
            server: "test".to_owned(),
            features: Vec::new(),
            panels: Vec::new(),
            asset_pack: None,
        });
        assert!(data(&server, "port.fleet", "hulls").old);
        assert!(data(&server, "port.fleet", "passengers").old);
        server.pass(ANSWERED);
        let hulls = [("port.fleet", json!({ "sections": ["hulls"] }))];
        assert_eq!(asked(&mut server), hulls);
        // The first count of a connection is a start: nothing has changed since the answer.
        server.started_utc += 60;
        server.revisions.clear();
        server.change(&[]);
        assert!(!data(&server, "port.fleet", "hulls").old);
    }

    #[test]
    fn another_character_sees_nothing_of_the_last_one() {
        let mut server = RecordedServer::new();
        server.log_in("#7", "Ann");
        show(&mut server, "desk", "port.finance", &["credit"]);
        server.pass(ANSWERED);
        server.app.port_feeds.refresh("port.finance", &["credit"]);
        server.pass(ASKED);
        show(&mut server, "desk", "port.finance", &[]);
        assert!(data(&server, "port.finance", "credit").old);
        server.log_in("#8", "Ben");
        assert_eq!(
            *view(&server, "port.finance", "credit"),
            SectionView::Loading
        );
        // Not even the answer that was on its way.
        server.pass(ANSWERED);
        assert_eq!(
            *view(&server, "port.finance", "credit"),
            SectionView::Loading
        );

        show(&mut server, "desk", "port.finance", &["credit"]);
        server.pass(ANSWERED);
        assert!(!data(&server, "port.finance", "credit").old);
        let manifest = super::super::TuiManifest {
            character: Some("Cat".to_owned()),
            ..Default::default()
        };
        server.app.set_manifest(manifest);
        assert_eq!(
            *view(&server, "port.finance", "credit"),
            SectionView::Loading
        );
    }

    // ---- what it holds ----

    #[test]
    fn past_the_limit_it_drops_a_section_that_no_window_shows() {
        let mut store = PortFeedStore::default();
        store.show("desk", vec![PortSections::new("port.fleet", HULLS)]);
        for hull in 0..2 * MAX_SLOTS {
            let params = Params::from_iter([("hull_id".to_owned(), json!(format!("#{hull}")))]);
            let of_one = PortSections {
                params,
                ..PortSections::new("port.fleet", HULLS)
            };
            store.show("one ship", vec![of_one]);
        }
        assert_eq!(store.slots.len(), MAX_SLOTS);
        assert!(
            store
                .slots
                .iter()
                .filter(|slot| on_screen(&store.windows, slot))
                .count()
                == 2
        );
        assert!(
            store.slots[0].params.is_empty(),
            "the one on the screen stays"
        );
    }

    #[test]
    fn the_recorded_server_notes_what_goes_out_and_no_window_sends_a_command_by_itself() {
        let mut server = RecordedServer::new();
        // World Affairs.
        server.press(b"\x1b[24~3");
        assert_eq!(server.commands, [""; 0]);
        server.press(b"q+who\r");
        assert_eq!(server.commands, ["+who"]);
    }

    // ---- a key from its gate ----

    #[test]
    fn a_key_is_drawn_from_its_gate() {
        let industry = sample("port_industry.json");
        let order = &industry["orders"]["rows"][0];
        let line = |row: &Value, gate: &str, act: &str| {
            Gate::of(row, gate)
                .line("x", act)
                .map(|line| line.to_string())
        };
        assert_eq!(
            line(order, "can_cancel", "Cancel").as_deref(),
            Some("x: Cancel")
        );
        let reason = order["collect_blocked_text"].as_str().unwrap();
        assert_eq!(
            line(order, "can_collect", "Collect"),
            Some(format!("Collect: {reason}"))
        );
        let works = &industry["facilities"]["works"];
        assert_eq!(line(works, "may_order_for_operator", "Order"), None);
        // A gate that is not there is neither yes nor no.
        let unknown = line(&json!({}), "can_cancel", "Cancel").unwrap();
        assert!(unknown.contains("did not say"), "{unknown}");
        assert_ne!(
            Gate::of(&json!({ "can_cancel": "yes" }), "can_cancel"),
            Gate::Open
        );
    }
}
