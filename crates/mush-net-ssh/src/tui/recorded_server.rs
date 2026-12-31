#![cfg(test)]
//! A server for tests of the windows that read the port feeds (doc 53 unit CL.20c), the twin of
//! `web/src/lib/fixtures/recordedServer.ts`. It answers each request from the server's own sample
//! files, as `docs/interface/08-panel-feeds.md` says, and it notes every command that goes out. A
//! window that has moved onto a feed sends none when it opens.

use std::collections::BTreeMap;
use std::time::{Duration, Instant};

use mush_proto::{
    ClientCaps, ClientKind, ColorDepth, InvokeRequest, ObjRef, OutputEvent, PanelFrameKind,
    RichText,
};
use serde_json::{Map, Value, json};

use super::desk::FIRST_REPEAT;
use super::passage::PASSAGE_FEED;
use super::pixel::FRAME_INTERVAL;
use super::port_feeds::{GATHER, PANEL_CHANGED_FEED, PortRequest};
use super::{TuiApp, frame_text};

/// How long an answer takes, unless a test makes it longer.
const LATENCY: Duration = Duration::from_millis(50);
/// How long after a window opens its sections are there: the pump sees the window at its next tick.
pub const ANSWERED: Duration = FRAME_INTERVAL
    .saturating_add(GATHER)
    .saturating_add(LATENCY);

/// One sample file, such as `port_fleet.json`.
pub fn sample(file: &str) -> Value {
    let dir = concat!(
        env!("CARGO_MANIFEST_DIR"),
        "/../../web/src/lib/fixtures/port"
    );
    let text = std::fs::read_to_string(format!("{dir}/{file}")).expect(file);
    serde_json::from_str(&text).expect(file)
}

pub struct RecordedServer {
    pub app: TuiApp,
    /// Every command that went out, typed or hidden.
    pub commands: Vec<String>,
    /// Every request for a port feed.
    pub asked: Vec<PortRequest>,
    /// The name of every query that a key sent, which is how a feed beside the port feeds is asked for.
    pub queries: Vec<String>,
    /// Every typed request that a key sent. Nothing here answers them.
    pub invokes: Vec<(u64, InvokeRequest)>,
    /// What each feed answers with: a frame with every section that a request may name. `scenes` and
    /// `intel` are no port feeds, and answer whole.
    pub frames: BTreeMap<String, Value>,
    /// What a request answers with when it has this parameter, such as `faction`.
    pub named: BTreeMap<&'static str, Value>,
    /// The listings of the board that are not on its first page, the newest first. The page after a listing has them.
    pub behind: Vec<Value>,
    pub latency: Duration,
    /// Leave requests without an answer.
    pub silent: bool,
    /// Refuse every request with this line.
    pub refusal: Option<&'static str>,
    /// Put the numbers of the feed's own sections into the header of an answer. The sample's own never go out.
    pub numbers_in_header: bool,
    pub started_utc: i64,
    /// How often each section has changed, as `panel.changed` counts it.
    pub revisions: BTreeMap<&'static str, u64>,
    now: Instant,
    on_the_way: Vec<(Instant, OutputEvent)>,
}

impl RecordedServer {
    pub fn new() -> RecordedServer {
        let mut frames: BTreeMap<_, _> = [
            "industry",
            "finance",
            "fleet",
            "operations",
            "network",
            "jobs",
        ]
        .map(|name| (format!("port.{name}"), sample(&format!("port_{name}.json"))))
        .into();
        for name in ["scenes", "intel", "party", "home", "campaign"] {
            frames.insert(name.to_owned(), sample(&format!("{name}.json")));
        }
        frames.insert(PASSAGE_FEED.to_owned(), sample("port_passage.json"));
        frames.insert("atlas.travel".to_owned(), sample("atlas_travel.json"));
        // The sample has one proposal whole. In a list the server leaves these out.
        let mut build = sample("build.json");
        for key in ["pack", "changes", "findings", "questions", "feedback"] {
            build["proposals"]["rows"][0][key] = Value::Null;
        }
        frames.insert("build".to_owned(), build);
        let mut trade = sample("port_trade.json");
        // This sample answers a request that named no section, so it does not say which it has.
        trade["params"] = json!({ "sections": [
            "listings", "open_quotes", "market_bulletins", "ship", "locker", "berth", "simulator",
            "simulator_history",
        ] });
        // The last matches come only when they are named, and have a sample of their own.
        trade["simulator_history"] = sample("port_trade_matches.json")["simulator_history"].take();
        frames.insert("port.trade".to_owned(), trade);
        let caps = ClientCaps {
            kind: ClientKind::Ssh,
            color: ColorDepth::Ansi16,
            width: 120,
            height: 34,
            utf8: true,
            structured: false,
        };
        let mut app = TuiApp::new(caps);
        app.passages_from_the_server();
        RecordedServer {
            app,
            commands: Vec::new(),
            asked: Vec::new(),
            queries: Vec::new(),
            invokes: Vec::new(),
            frames,
            named: BTreeMap::from([
                ("faction", sample("port_network_faction.json")),
                ("ticket_id", sample("port_operations_ticket.json")),
                ("proposal_id", sample("build.json")),
            ]),
            behind: Vec::new(),
            latency: LATENCY,
            silent: false,
            refusal: None,
            numbers_in_header: false,
            started_utc: 1_797_967_200,
            revisions: BTreeMap::new(),
            now: Instant::now(),
            on_the_way: Vec::new(),
        }
    }

    /// Keys of the player, who lets go of each Enter.
    pub fn press(&mut self, keys: &[u8]) {
        for keys in keys.split_inclusive(|key| *key == b'\r') {
            self.app.let_go();
            self.hold(keys);
        }
    }

    /// Keys that come faster than anybody presses them.
    pub fn hold(&mut self, keys: &[u8]) {
        let result = self.app.feed_input(keys);
        self.commands.extend(result.submit);
        self.invokes.extend(result.invokes);
        let names = result.queries.into_iter().map(|(name, _)| name);
        for name in names {
            let feed = if name == "intel.list" { "intel" } else { &name };
            if let Some(frame) = self.frames.get(feed).filter(|_| !self.silent) {
                let answer = panel(feed, frame.clone());
                self.on_the_way.push((self.now + self.latency, answer));
            }
            self.queries.push(name);
        }
    }

    pub fn screen(&mut self) -> String {
        frame_text(&mut self.app, 120, 34)
    }

    pub fn deliver(&mut self, event: &OutputEvent) {
        let _ = self.app.apply_event(event);
    }

    pub fn log_in(&mut self, id: &str, name: &str) {
        self.deliver(&OutputEvent::SessionInfo {
            character: ObjRef::new(id, name),
            account: "ann".to_owned(),
            connections: 1,
        });
    }

    /// Something changed these sections for the player, and `panel.changed` says so.
    pub fn change(&mut self, sections: &[&'static str]) {
        for key in sections {
            *self.revisions.entry(key).or_default() += 1;
        }
        let data = json!({
            "schema": { "id": PANEL_CHANGED_FEED, "version": 1, "retain": "latest" },
            "started_utc": self.started_utc,
            "revisions": self.revisions,
        });
        self.deliver(&panel(PANEL_CHANGED_FEED, data));
    }

    /// Time passes, at the rate of the pump's clock.
    pub fn pass(&mut self, time: Duration) {
        if time >= FIRST_REPEAT {
            self.app.let_go();
        }
        let end = self.now + time;
        while self.now + FRAME_INTERVAL <= end {
            self.now += FRAME_INTERVAL;
            let now = self.now;
            let (come, on_the_way) = std::mem::take(&mut self.on_the_way)
                .into_iter()
                .partition(|(at, _)| *at <= now);
            self.on_the_way = on_the_way;
            for (_, event) in come {
                self.deliver(&event);
            }
            let (requests, _) = self.app.port_feeds_tick(now);
            for request in requests {
                if !self.silent {
                    let reply = OutputEvent::Reply {
                        id: request.id,
                        event: Box::new(self.answer(&request)),
                    };
                    self.on_the_way.push((now + self.latency, reply));
                }
                self.asked.push(request);
            }
            self.commands.extend(self.app.pixel_take_orders());
        }
    }

    fn answer(&self, request: &PortRequest) -> OutputEvent {
        let feed = request.feed;
        let named = self.named.iter();
        let mut named = named.filter(|(key, _)| request.params.get(**key).is_some());
        let frame = named.next().map_or(&self.frames[feed], |(_, frame)| frame);
        let Value::Object(frame) = frame else {
            panic!("{feed} has no frame");
        };
        if feed == PASSAGE_FEED {
            if let Some(line) = self.refusal {
                return OutputEvent::Sys(RichText::plain(line));
            }
            let mut frame = frame.clone();
            frame.insert("params".to_owned(), request.params.clone());
            frame.insert("started_utc".to_owned(), json!(self.started_utc));
            if request.params.get("to").is_none() {
                frame.insert("passage".to_owned(), Value::Null);
            }
            return panel(feed, Value::Object(frame));
        }
        let names = |params: &Value| -> Vec<String> {
            serde_json::from_value(params["sections"].clone()).expect(feed)
        };
        let (known, asked) = (names(&frame["params"]), names(&request.params));
        let unknown = asked.iter().any(|name| !known.contains(name));
        let invalid = unknown.then(|| format!("Invalid {} query.", feed.replace('.', " ")));
        if let Some(line) = self.refusal.map(str::to_owned).or(invalid) {
            return OutputEvent::Sys(RichText::plain(line));
        }
        let mut data: Map<String, Value> = frame
            .iter()
            .filter(|(key, _)| !known.contains(key) || asked.contains(key))
            .map(|(key, value)| (key.clone(), value.clone()))
            .collect();
        if let Some(after) = request.params["after"].as_i64() {
            let rows = self
                .behind
                .iter()
                .filter(|row| row["id"].as_i64() < Some(after));
            let rows: Vec<_> = rows.collect();
            let page = rows.get(..20).unwrap_or(&rows);
            let more = page.last().filter(|_| rows.len() > 20);
            data.insert(
                "next_after".to_owned(),
                more.map_or(Value::Null, |row| row["id"].clone()),
            );
            data.insert("listings".to_owned(), json!(page));
        }
        data.insert("params".to_owned(), request.params.clone());
        data.remove("revisions");
        data.remove("started_utc");
        if self.numbers_in_header {
            data.insert("started_utc".to_owned(), json!(self.started_utc));
            let mut own = self.revisions.clone();
            own.retain(|key, _| key.split_once('/').is_some_and(|(of, _)| of == feed));
            data.insert("revisions".to_owned(), json!(own));
        }
        panel(feed, Value::Object(data))
    }
}

pub fn panel(feed: &str, data: Value) -> OutputEvent {
    OutputEvent::Panel {
        feed: feed.into(),
        kind: PanelFrameKind::Keyframe,
        data,
    }
}
