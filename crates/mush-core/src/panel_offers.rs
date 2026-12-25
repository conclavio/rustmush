//! **`panel.offers`: what the game offers a player now, as data** (doc 53, unit CL.10a, Q-53-6).
//!
//! The game makes offers in sentences: a price, a fare, a person for hire. A client must not make a
//! button of a sentence, because another player can write the same words. So the offers that stand
//! are sent beside the words, to the player whom they are made to and to nobody else.
//!
//! **An offer that is a row of a panel feed only points at it** ([`OfferBody::Row`]). The gate, the
//! terms and the names stand there, by the functions that decide who may read them, and here is no
//! second copy. An offer that is in no feed carries its own ([`OfferBody::Own`]).
//!
//! **Nobody writes down that an offer was made or is over.** A module registers a source with
//! [`Registrar::panel_offers`](crate::module::Registrar::panel_offers): a function that reads which
//! offers of its kind stand for a player. Once a second a tick asks the sources for each player who
//! is due, and pushes the whole list to those for whom it is another than before. So one that is
//! taken, withdrawn or out of time is told as over by the first list without it, whatever ended it.
//!
//! Due is who has an offer, who has a new connection, whom a mark of
//! [`panel_changes`](crate::panel_changes) concerns, and whom a module names with [`look`] because it
//! has just made them an offer that no section counts. Everybody else costs nothing, and a line of
//! chat never asks a source.
//!
//! Nothing is persisted. The rules for a client are in `docs/interface/08-panel-feeds.md`.

use std::collections::{BTreeMap, HashMap};
use std::sync::Arc;
use std::time::Duration;

use mush_proto::{OutputEvent, PanelFrameKind, SmolStr};
use serde_json::{Value, json};

use crate::action_state::TypedStateLens;
use crate::cmd::{Ctx, Registry};
use crate::module::{HookReadContext, ModError, Registrar, SceneId, TickCadence, duration_ms};
use crate::obj::ObjId;
use crate::output::{Audience, DeliveryClass, Outbox};
use crate::panel_wire::capped;
use crate::world::World;

/// The pushed feed with the offers that stand.
pub const PANEL_OFFERS_FEED: &str = "panel.offers";

/// The most offers in one frame. A longer list loses the oldest.
pub const MAX_OFFERS: usize = 16;

/// The most bytes of one offer. A larger one is left out and logged.
pub const MAX_OFFER_BYTES: usize = 2 * 1024;

/// The tick that sends the frames, and how often it runs (provisional).
const TICK: &str = "panel_offers";
const TICK_PERIOD: Duration = Duration::from_secs(1);

/// What a player does who takes an offer up. The list is closed: a client knows each word.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum OfferVerb {
    /// Buy at the price that the market quoted.
    AcceptQuote,
    /// Carry a traveler for the fare that they offered.
    AcceptFare,
    /// Hire a person on the terms that were read.
    HireCrew,
    /// Take a survey commission.
    AcceptSurvey,
    /// Buy a core, or a ship with one, that its owner offers to this player.
    BuyCore,
    /// Take on a quest.
    AcceptQuest,
    /// Join the party that invites.
    JoinParty,
    /// Accept a seat of an operation.
    AcceptSeat,
}

impl OfferVerb {
    /// Every verb, for the page that lists them.
    pub const ALL: [Self; 8] = [
        Self::AcceptQuote,
        Self::AcceptFare,
        Self::HireCrew,
        Self::AcceptSurvey,
        Self::BuyCore,
        Self::AcceptQuest,
        Self::JoinParty,
        Self::AcceptSeat,
    ];

    /// The word in the frame.
    #[must_use]
    pub const fn word(self) -> &'static str {
        match self {
            Self::AcceptQuote => "accept_quote",
            Self::AcceptFare => "accept_fare",
            Self::HireCrew => "hire_crew",
            Self::AcceptSurvey => "accept_survey",
            Self::BuyCore => "buy_core",
            Self::AcceptQuest => "accept_quest",
            Self::JoinParty => "join_party",
            Self::AcceptSeat => "accept_seat",
        }
    }

    /// How the act is marked (Q-53-7): `"spending"` when it costs the player money, now or as a
    /// wage, and `"plain"` otherwise. No offer has an act that ends something.
    #[must_use]
    pub const fn act(self) -> &'static str {
        match self {
            Self::AcceptQuote | Self::HireCrew | Self::BuyCore => "spending",
            Self::AcceptFare
            | Self::AcceptSurvey
            | Self::AcceptQuest
            | Self::JoinParty
            | Self::AcceptSeat => "plain",
        }
    }
}

/// When an offer ends, on the clock that it goes by.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum OfferEnd {
    /// A moment of the real clock, in seconds.
    Utc(i64),
    /// A moment of the game world's clock, in seconds.
    Ic(i64),
}

impl OfferEnd {
    fn has_passed(self, w: &World) -> bool {
        match self {
            Self::Utc(at) => at <= w.now(),
            Self::Ic(at) => at <= w.world_ic_now().at,
        }
    }

    fn json(self) -> Value {
        let (clock, at) = match self {
            Self::Utc(at) => ("utc", at),
            Self::Ic(at) => ("ic", at),
        };
        json!({ "clock": clock, "at": at })
    }
}

/// Where the gate and the terms of an offer are.
#[derive(Clone, Debug)]
pub enum OfferBody {
    /// In a row of a panel feed that this player can ask for.
    Row {
        /// The feed.
        feed: &'static str,
        /// The section to ask for. `None` for a feed that has none.
        section: Option<&'static str>,
        /// The other parameters to ask with: a JSON object.
        params: Value,
        /// Where the list is in the answer, by the keys that lead to it, with dots between them.
        list: &'static str,
        /// What the row has: a JSON object of its keys and their values. A key inside another object
        /// has a dot, as `person.id`. One row fits.
        row: Value,
    },
    /// In the offer itself, because no feed has it.
    Own {
        /// Who makes it: `{ "id", "name" }`, as the words named them to this player.
        from: Value,
        /// The terms, by the rules of the page for money, ports and ids.
        terms: Value,
        /// The answer of the check that the command makes now.
        gate: Result<(), String>,
    },
}

/// One offer that stands for one player.
#[derive(Clone, Debug)]
pub struct PanelOffer {
    /// What taking it up is.
    pub verb: OfferVerb,
    /// What tells this offer from every other with the same verb. New terms are a new offer, so they
    /// need another key.
    pub key: String,
    /// The whole command that takes it up.
    pub command: String,
    /// When it ends, or `None` when no clock ends it.
    pub ends: Option<OfferEnd>,
    /// Where its gate and its terms are.
    pub body: OfferBody,
}

impl PanelOffer {
    fn json(self) -> Value {
        let (mut row, mut from, mut terms) = (Value::Null, Value::Null, Value::Null);
        let (mut can_accept, mut blocked) = (Value::Null, Value::Null);
        match self.body {
            OfferBody::Row {
                feed,
                section,
                params,
                list,
                row: fits,
            } => {
                row = json!({
                    "feed": feed, "section": section, "params": params, "list": list, "match": fits,
                });
            }
            OfferBody::Own {
                from: who,
                terms: its,
                gate,
            } => {
                (from, terms) = (who, its);
                can_accept = json!(gate.is_ok());
                blocked = json!(gate.err());
            }
        }
        json!({
            "id": format!("{}:{}", self.verb.word(), self.key),
            "verb": self.verb.word(),
            "act": self.verb.act(),
            "command": self.command,
            "ends": self.ends.map(OfferEnd::json),
            "row": row,
            "from": from,
            "terms": terms,
            "can_accept": can_accept,
            "accept_blocked_text": blocked,
        })
    }
}

/// Reads which offers of one kind stand for a player. It is asked once a second while they have one,
/// so it begins with a look-up by the player, and it answers only what the words told them.
pub type OfferSource =
    Arc<dyn Fn(&HookReadContext<'_>, ObjId) -> Vec<PanelOffer> + Send + Sync + 'static>;

/// What each player who is on was last sent. The [`World`] holds it, as it holds
/// [`panel_changes`](crate::panel_changes).
#[derive(Clone, Debug, Default)]
pub(crate) struct PanelOffers {
    /// Whom [`send_due`] looks at next, and whether they get a frame in any case.
    due: BTreeMap<ObjId, bool>,
    /// The offers of those who have one, newest first.
    standing: HashMap<ObjId, Vec<Value>>,
    /// When it last looked at somebody, in Unix seconds.
    looked_utc: i64,
}

impl PanelOffers {
    /// `reader` has a new connection. It gets a frame in any case: what the client holds from before
    /// a restart, or missed while a gateway was away, is old.
    pub(crate) fn arrive(&mut self, reader: ObjId) {
        self.due.insert(reader, true);
    }

    pub(crate) fn look(&mut self, reader: ObjId) {
        self.due.entry(reader).or_default();
    }
}

/// `reader` may have another list of offers than before. For a module that has just made them one
/// that no section of [`panel_changes`](crate::panel_changes) counts.
pub fn look(w: &mut World, reader: ObjId) {
    w.panel_offers.look(reader);
}

/// Register the feed and its tick as core's own. The server's boot calls it once.
///
/// # Errors
///
/// The registrar's, for a feed name that is already taken.
pub fn register(reg: &mut Registry) -> Result<(), ModError> {
    let mut core = Registrar::new(reg, "core");
    // Push only, so the handle is dropped: a subscribe gets the engine's "subscribed" line.
    drop(core.panel_feed(PANEL_OFFERS_FEED)?);
    core.tick(
        TICK,
        TickCadence::Coarse(TICK_PERIOD),
        Arc::new(|ctx: &mut Ctx<'_>, _: &str, _: Option<SceneId>| {
            send_due(ctx.w, ctx.reg, ctx.typed_state.lens(), ctx.out);
        }),
    )
}

/// When [`Engine::send_panel_offers`](crate::Engine::send_panel_offers) is wanted next, in Unix
/// milliseconds: a second after the last time, and never while nobody is due. The world loop asks while the world's clock is frozen, as it does for
/// [`panel_changes`](crate::panel_changes::next_due_unix_ms).
#[must_use]
pub fn next_due_unix_ms(w: &World) -> Option<i64> {
    let offers = &w.panel_offers;
    (!offers.due.is_empty() || !offers.standing.is_empty()).then(|| {
        let looked_ms = offers.looked_utc.saturating_mul(1_000);
        looked_ms.saturating_add(duration_ms(TICK_PERIOD))
    })
}

/// One frame for each player whose list is another than before, and once a second at most, whoever
/// calls. With nobody due and no offer it reads two empty maps.
pub(crate) fn send_due(w: &mut World, reg: &Registry, lens: TypedStateLens<'_>, out: &mut Outbox) {
    let now = w.now();
    if next_due_unix_ms(w).is_none_or(|due| due > now.saturating_mul(1_000)) {
        return;
    }
    w.panel_offers.looked_utc = now;
    let mut due = std::mem::take(&mut w.panel_offers.due);
    for reader in w.panel_offers.standing.keys() {
        due.entry(*reader).or_default();
    }
    // Where no module makes an offer, there is nothing to say.
    if reg.offer_sources().is_empty() {
        return;
    }
    for (reader, greet) in due {
        let before = w.panel_offers.standing.remove(&reader).unwrap_or_default();
        if !w.is_connected(reader) {
            continue;
        }
        let offers = in_order(&before, read(w, reg, lens, reader));
        if greet || offers != before {
            // `BestEffort`, for the reason that `panel.changed` has.
            out.push_classified(
                DeliveryClass::BestEffort,
                Audience::Actor(reader),
                OutputEvent::Panel {
                    feed: SmolStr::new_static(PANEL_OFFERS_FEED),
                    kind: PanelFrameKind::Keyframe,
                    data: frame(&offers),
                },
            );
        }
        if !offers.is_empty() {
            w.panel_offers.standing.insert(reader, offers);
        }
    }
}

/// The offers that stand for `reader` now, from every source.
fn read(w: &World, reg: &Registry, lens: TypedStateLens<'_>, reader: ObjId) -> Vec<Value> {
    reg.offer_sources()
        .iter()
        .flat_map(|(module, source)| {
            let context = HookReadContext::for_module(w, lens, module)
                .with_registry(reg)
                .with_owner_read_caller(module, reader);
            source(&context, reader)
        })
        .filter(|offer| offer.ends.is_none_or(|ends| !ends.has_passed(w)))
        .map(PanelOffer::json)
        .filter(|offer| {
            let bytes = offer.to_string().len();
            if bytes > MAX_OFFER_BYTES {
                tracing::warn!(id = %offer["id"], bytes, "an offer is too large for its feed");
            }
            bytes <= MAX_OFFER_BYTES
        })
        .collect()
}

/// `now` with what is new in front, and the others in the order that they had.
fn in_order(before: &[Value], mut now: Vec<Value>) -> Vec<Value> {
    now.sort_by_key(|offer| before.iter().position(|old| old["id"] == offer["id"]));
    now
}

fn frame(offers: &[Value]) -> Value {
    json!({
        "schema": { "id": PANEL_OFFERS_FEED, "version": 1, "retain": "latest" },
        "offers": capped(offers.iter().collect(), MAX_OFFERS, Value::clone),
    })
}

#[cfg(test)]
mod tests {
    use std::sync::atomic::{AtomicU32, Ordering};

    use super::*;
    use crate::engine::{DisconnectKind, Effects, Engine, Inbound};
    use crate::obj::{GOD, LIMBO, ObjKind};

    /// The second at which every rig starts.
    const START: i64 = 1_000;

    /// The offers that stand in the rig, each with its reader and its number.
    #[derive(Clone, Default)]
    struct Book(Vec<(ObjId, PanelOffer)>);

    struct Rig {
        engine: Engine,
        now: i64,
        asked: Arc<AtomicU32>,
        ann: ObjId,
    }

    fn row(number: u32) -> PanelOffer {
        PanelOffer {
            verb: OfferVerb::AcceptQuote,
            key: number.to_string(),
            command: format!("+market/accept {number}"),
            ends: None,
            body: OfferBody::Row {
                feed: "port.finance",
                section: Some("my_orders"),
                params: json!({}),
                list: "my_orders",
                row: json!({ "id": number }),
            },
        }
    }

    impl Rig {
        /// Two players who are on, and the frame that greets each one gone by.
        fn new() -> Rig {
            let mut registry = Registry::new();
            crate::commands::register_core_commands(&mut registry).unwrap();
            register(&mut registry).unwrap();
            let asked = Arc::new(AtomicU32::new(0));
            let count = Arc::clone(&asked);
            Registrar::new(&mut registry, "toy").panel_offers(move |hook, reader| {
                count.fetch_add(1, Ordering::Relaxed);
                let book = hook.world().module_state::<Book>();
                let offers = book.into_iter().flat_map(|book| &book.0);
                let theirs = offers.filter(|(who, _)| *who == reader);
                theirs.map(|(_, offer)| offer.clone()).collect()
            });
            let mut world = World::new_minimal();
            world.set_now(START);
            world.module_state_insert(Book::default());
            let mut player = |name| {
                world
                    .create(ObjKind::Player, name, GOD, Some(LIMBO))
                    .unwrap()
            };
            let (ann, ben) = (player("Ann"), player("Ben"));
            let mut rig = Rig {
                engine: Engine::with_modules(world, registry, Vec::new()).unwrap(),
                now: START,
                asked,
                ann,
            };
            rig.connect(1, ann);
            rig.connect(2, ben);
            let greeted = rig.second();
            assert_eq!(greeted.len(), 2, "one greeting each: {greeted:?}");
            assert!(greeted.iter().all(|(_, offers)| offers["total"] == 0));
            rig
        }

        fn step(&mut self, msg: Inbound) -> Outbox {
            let mut out = Outbox::new();
            self.engine.step(msg, &mut out, &mut Effects::new());
            out
        }

        fn connect(&mut self, conn: u64, actor: ObjId) {
            self.step(Inbound::ConnUp {
                conn,
                actor,
                caps_structured: true,
                from_linkdead: false,
            });
        }

        fn offer(&mut self, reader: ObjId, offer: PanelOffer) {
            let world = &mut self.engine.world;
            world
                .module_state_mut::<Book>()
                .unwrap()
                .0
                .push((reader, offer));
            look(world, reader);
        }

        fn withdraw(&mut self, number: u32) {
            let book = self.engine.world.module_state_mut::<Book>().unwrap();
            book.0.retain(|(_, offer)| offer.key != number.to_string());
        }

        /// One second goes by: the `offers` of each frame that it brought, and for whom.
        fn second(&mut self) -> Vec<(ObjId, Value)> {
            self.now += 1;
            self.engine.set_now(self.now);
            let mut out = Outbox::new();
            self.engine
                .fire_due(self.now * 1_000, &mut out, &mut Effects::new());
            out.events()
                .iter()
                .filter_map(|(audience, event)| match (audience, event) {
                    (Audience::Actor(reader), OutputEvent::Panel { feed, kind, data })
                        if feed.as_str() == PANEL_OFFERS_FEED =>
                    {
                        assert_eq!(*kind, PanelFrameKind::Keyframe);
                        let schema =
                            json!({ "id": "panel.offers", "version": 1, "retain": "latest" });
                        assert_eq!(data["schema"], schema);
                        Some((*reader, data["offers"].clone()))
                    }
                    _ => None,
                })
                .collect()
        }
    }

    fn ids(offers: &Value) -> Vec<&str> {
        let rows = offers["rows"].as_array().unwrap();
        rows.iter().map(|row| row["id"].as_str().unwrap()).collect()
    }

    /// An offer goes to its reader and to nobody else, once, and the frame without it says that it is
    /// over. Nobody has to say so: the source no longer names it.
    #[test]
    fn an_offer_is_told_to_its_reader_alone_and_told_as_over() {
        let mut rig = Rig::new();
        rig.offer(rig.ann, row(7));
        let told = rig.second();
        assert_eq!(told.len(), 1, "{told:?}");
        assert_eq!(told[0].0, rig.ann);
        assert_eq!(ids(&told[0].1), ["accept_quote:7"]);
        assert_eq!(told[0].1["rows"][0]["act"], "spending");
        assert!(rig.second().is_empty(), "nothing is new");
        rig.withdraw(7);
        let told = rig.second();
        assert_eq!(told.len(), 1, "{told:?}");
        assert_eq!((told[0].0, &told[0].1["total"]), (rig.ann, &json!(0)));
        assert!(rig.second().is_empty());
    }

    /// The clock ends an offer whose source still names it.
    #[test]
    fn an_offer_ends_with_its_time() {
        let mut rig = Rig::new();
        let ends = Some(OfferEnd::Utc(START + 4));
        rig.offer(rig.ann, PanelOffer { ends, ..row(7) });
        let told = rig.second();
        let end = &told[0].1["rows"][0]["ends"];
        assert_eq!(end, &json!({ "clock": "utc", "at": START + 4 }));
        assert!(rig.second().is_empty());
        assert_eq!(rig.second()[0].1["total"], 0);
    }

    /// The newest offer comes first, and the oldest are cut.
    #[test]
    fn the_newest_offer_comes_first_and_the_oldest_are_cut() {
        let mut rig = Rig::new();
        rig.offer(rig.ann, row(1));
        rig.second();
        rig.offer(rig.ann, row(2));
        assert_eq!(
            ids(&rig.second()[0].1),
            ["accept_quote:2", "accept_quote:1"]
        );
        for number in 3..=20 {
            rig.offer(rig.ann, row(number));
        }
        let told = rig.second();
        let offers = &told[0].1;
        assert_eq!(ids(offers).len(), MAX_OFFERS);
        assert_eq!(
            (&offers["total"], &offers["truncated"]),
            (&json!(20), &json!(true))
        );
        assert!(!ids(offers).contains(&"accept_quote:1"));
    }

    /// Nobody pays for the offers of somebody else, nor for a line of chat.
    #[test]
    fn chat_asks_no_source() {
        let mut rig = Rig::new();
        rig.second();
        let before = rig.asked.load(Ordering::Relaxed);
        let actor = rig.ann;
        let line = "say +market/accept 7".into();
        rig.step(Inbound::Cmd {
            conn: 1,
            actor,
            line,
        });
        rig.second();
        assert_eq!(rig.asked.load(Ordering::Relaxed), before);
        assert_eq!(next_due_unix_ms(&rig.engine.world), None);
        rig.offer(rig.ann, row(7));
        rig.second();
        assert_eq!(rig.asked.load(Ordering::Relaxed), before + 1, "Ann alone");
    }

    /// Every new connection learns the list, also when it is empty, and who left and is back hears of
    /// what stands now.
    #[test]
    fn a_new_connection_gets_the_list() {
        let mut rig = Rig::new();
        rig.offer(rig.ann, row(7));
        rig.second();
        rig.connect(3, rig.ann);
        assert_eq!(ids(&rig.second()[0].1), ["accept_quote:7"]);
        for conn in [1, 3] {
            rig.step(Inbound::ConnDown {
                conn,
                actor: rig.ann,
                reason: DisconnectKind::Quit,
            });
        }
        rig.withdraw(7);
        assert!(rig.second().is_empty());
        rig.connect(4, rig.ann);
        assert_eq!(rig.second()[0].1["total"], 0);
    }

    /// One offer that is too large does not take the others with it, and the largest list that is left
    /// is far from the limit of a frame.
    #[test]
    fn a_list_of_offers_is_small() {
        let mut rig = Rig::new();
        rig.offer(
            rig.ann,
            PanelOffer {
                command: "x".repeat(MAX_OFFER_BYTES),
                ..row(1)
            },
        );
        rig.offer(rig.ann, row(2));
        assert_eq!(ids(&rig.second()[0].1), ["accept_quote:2"]);
        const { assert!(MAX_OFFERS * MAX_OFFER_BYTES < crate::panel_wire::MAX_FEED_FRAME_BYTES / 2) };
    }

    /// The page for client authors has each verb with its mark, and no other.
    #[test]
    fn the_page_lists_every_verb() {
        let page = include_str!("../../../docs/interface/08-panel-feeds.md");
        let table = page.split("| `verb` | `act` |").nth(1).unwrap();
        let rows: Vec<&str> = table
            .lines()
            .skip(2)
            .take_while(|l| l.starts_with('|'))
            .collect();
        assert_eq!(rows.len(), OfferVerb::ALL.len());
        for verb in OfferVerb::ALL {
            let row = format!("| `{}` | `\"{}\"` |", verb.word(), verb.act());
            assert!(rows.iter().any(|line| line.starts_with(&row)), "{row}");
        }
    }
}
