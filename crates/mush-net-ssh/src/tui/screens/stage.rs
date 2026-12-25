#![cfg(test)]
//! The client on the recorded server, at one size, with a player signed in.

use std::cell::Cell;
use std::sync::LazyLock;
use std::time::Duration;

use mush_proto::{InvokeRequest, MindRequest, OutputEvent};
use ratatui::Terminal;
use ratatui::backend::{Backend, TestBackend};
use ratatui::buffer::Buffer;
use ratatui::layout::Position;
use serde_json::{Value, json};

use super::super::app::Mode;
use super::super::pixel::picture_area;
use super::super::recorded_server::{ANSWERED, RecordedServer, panel, sample};
use super::captures::Capture;

/// When the web opens: `take.mjs` has the same time.
const OPENS: i64 = 1_797_967_200 + 60;

thread_local! {
    /// The time in the client. It stands still, so that two runs give the same picture.
    static NOW: Cell<i64> = const { Cell::new(OPENS) };
}

/// What the parts around the port windows show, which the web's pictures have too.
pub static PARTS: LazyLock<Value> = LazyLock::new(|| fixture("../../../screens/parts.json"));

/// One file of `web/src/lib/fixtures/`.
pub fn fixture(path: &str) -> Value {
    sample(&format!("../{path}"))
}

pub fn event(t: &str, d: &Value) -> OutputEvent {
    serde_json::from_value(json!({ "t": t, "d": d })).expect(t)
}

pub struct Stage {
    pub server: RecordedServer,
    size: (u16, u16),
    /// What stood on the screen before the last step.
    before: String,
}

impl Stage {
    /// The client on the screen that `capture` is of.
    pub fn open(capture: &Capture, width: u16, height: u16) -> Stage {
        let mut server = RecordedServer::new();
        server.numbers_in_header = true;
        let mut caps = server.app.caps();
        (caps.width, caps.height) = (width, height);
        caps.color = mush_proto::ColorDepth::TrueColor;
        server.app.set_caps(caps);
        let time = capture
            .time
            .map(|file| sample(file)["now_utc"].as_i64().expect(file));
        NOW.set(time.unwrap_or(OPENS));
        server.app.set_clock(|| NOW.get());
        for (feed, frame) in PARTS["feeds"].as_object().expect("feeds") {
            server.frames.insert(feed.clone(), frame.clone());
        }
        for (feed, file) in [
            ("tacsim.marks", "port/tacsim_marks.json"),
            ("sky.chart", "chart/sky_chart.json"),
            ("mind.market", "market/market_page.json"),
            ("mind.holdings", "market/owner_page.json"),
            ("site.map", "site/site_map.json"),
            ("body.ground", "site/body_ground.json"),
            ("tactics.contacts", "port/tactics_contacts.json"),
        ] {
            server.frames.insert(feed.to_owned(), fixture(file));
        }
        let size = (width, height);
        let before = String::new();
        let mut stage = Stage {
            server,
            size,
            before,
        };
        (capture.before)(&mut stage);
        stage.enter(capture.room);
        (capture.go)(&mut stage);
        stage.settle(ANSWERED);
        stage.shows(capture.says);
        stage
    }

    /// Signs in, in a room where some things were said.
    fn enter(&mut self, room: &str) {
        let hello = json!({
            "proto": 1, "server": "Recorded", "features": ["mail", "channels"], "panels": PARTS["panels"],
        });
        self.server.deliver(&event("hello", &hello));
        self.server.log_in("#7", "Ann");
        // What a client asks for by itself, it asks for when it is told that it changed.
        self.server.change(&["port.trade/ship"]);
        self.server.deliver(&event("room", &PARTS["rooms"][room]));
        for line in PARTS["log"].as_array().expect("log") {
            self.server
                .deliver(&event(line["t"].as_str().expect("t"), &line["d"]));
        }
        for (name, _) in self.server.app.entry_queries() {
            self.answer(&name);
        }
        self.settle(ANSWERED);
    }

    /// The answer to a query that is no request for a port feed.
    fn answer(&mut self, name: &str) {
        let answer = match name {
            "who" => event("who", &PARTS["who"]),
            "commands.list" => panel(name, PARTS["commands"].clone()),
            "comsys.state" => panel("comsys", PARTS["feeds"]["comsys"].clone()),
            "comsys.backlog" => event(
                "panel",
                &json!({ "feed": "comsys", "kind": "delta", "data": PARTS["backlog"] }),
            ),
            "mail.list" => panel("mail", PARTS["mail"].clone()),
            "tacsim.sheet" => panel(name, PARTS["sheet"].clone()),
            "legal.actions" => event("view", &PARTS["actions"]),
            _ => match self.server.frames.get(name) {
                Some(frame) => panel(name, frame.clone()),
                None => return,
            },
        };
        self.server.deliver(&answer);
    }

    /// Everything that was asked for comes, and `time` passes.
    fn settle(&mut self, time: Duration) {
        for name in std::mem::take(&mut self.server.queries) {
            self.answer(&name);
        }
        for (id, request) in std::mem::take(&mut self.server.invokes) {
            let InvokeRequest::Mind(request) = request else {
                continue;
            };
            let result = match request {
                MindRequest::List {} => json!({ "status": "library", "names": PARTS["minds"] }),
                MindRequest::Read { .. } => PARTS["mind"].clone(),
                MindRequest::Trace { .. } => {
                    json!({ "status": "trace", "data": super::captures::trace() })
                }
                MindRequest::Check { .. } => PARTS["check"].clone(),
                _ => continue,
            };
            let result = json!({ "id": id, "result": { "service": "mind", "result": result } });
            self.server.deliver(&event("invoke_result", &result));
        }
        // The client reads a new answer when it draws.
        let _ = self.paint();
        self.server.pass(time);
    }

    /// Presses keys, one after the other, and waits for what they bring.
    pub fn press(&mut self, keys: &[u8]) {
        self.before = self.text();
        self.key(keys);
    }

    fn key(&mut self, keys: &[u8]) {
        self.server.press(keys);
        self.settle(ANSWERED);
    }

    pub fn wait(&mut self, seconds: u64) {
        self.before = self.text();
        self.settle(Duration::from_secs(seconds));
    }

    /// Down until the cursor of the desk stands on a row that has `text`.
    pub fn go_to(&mut self, text: &str) {
        self.before = self.text();
        for _ in 0..80 {
            // Beside the desk stands what lies behind it.
            let row = |line: &str| Some(line.split_once("│> ")?.1.split('│').next()?.to_owned());
            if self
                .text()
                .lines()
                .filter_map(row)
                .any(|row| row.contains(text))
            {
                return;
            }
            self.key(b"j");
        }
        panic!("no row has {text:?}");
    }

    /// The picture is worth nothing when what it is of is not on it. Words that were there before the last step
    /// do not tell whether that step still works.
    fn shows(&mut self, text: &str) {
        let screen = self.text();
        assert!(screen.contains(text), "{text:?} is not on the screen");
        let before = self.before.contains(text);
        assert!(!before, "{text:?} was there before the last step");
    }

    /// Something that the server sends by itself.
    pub fn push(&mut self, feed: &str, frame: Value) {
        self.send(&panel(feed, frame));
    }

    pub fn send(&mut self, event: &OutputEvent) {
        self.before = self.text();
        self.server.deliver(event);
        self.settle(ANSWERED);
    }

    /// The terminal says that it can draw pictures, as kitty does.
    pub fn can_draw_pictures(&mut self) {
        self.server.app.pixel_probe_sent();
        self.press(b"\x1b_Gi=31;OK\x1b\\");
    }

    /// The server shows the staff its numbers.
    pub fn diagnostics(&mut self) {
        let config = crate::tui::pixel::PixelConfig {
            diagnostics: true,
            ..Default::default()
        };
        self.server.app.pixel_set_config(config);
    }

    /// Where a picture lies over the cells: its column, its row and its size. The cells do not hold it.
    pub fn picture(&self) -> Option<[u16; 4]> {
        let (x, y, width, height) = picture_area(self.size.0, self.size.1);
        let place = [x.saturating_sub(1), y.saturating_sub(1), width, height];
        self.server.app.pixel_active().then_some(place)
    }

    /// Puts sections of another sample into what a feed answers with.
    pub fn take(&mut self, feed: &str, file: &str, sections: &[&str]) {
        let other = sample(file);
        let frame = self.server.frames.get_mut(feed).expect(feed);
        for key in sections.iter().chain(&["now_ic", "now_utc"]) {
            if let Some(value) = other.get(key) {
                frame[key] = value.clone();
            }
        }
    }

    pub fn text(&mut self) -> String {
        let (width, height) = self.size;
        super::super::frame_text(&mut self.server.app, width, height)
    }

    /// The screen, and the place of the cursor while the player types.
    pub fn paint(&mut self) -> (Buffer, Option<Position>) {
        let backend = TestBackend::new(self.size.0, self.size.1);
        let mut terminal = Terminal::new(backend).expect("a terminal");
        let app = &mut self.server.app;
        terminal.draw(|frame| app.draw(frame)).expect("a frame");
        let cursor = terminal.backend_mut().get_cursor_position().ok();
        let cursor = cursor.filter(|_| self.server.app.mode() == Mode::Input);
        (terminal.backend().buffer().clone(), cursor)
    }
}
