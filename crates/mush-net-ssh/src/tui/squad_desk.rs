//! **Squad & Operations desk** (`Ctrl+B`, or the command palette).
//!
//! - **From the game's feeds** (doc 53 unit CL.40a): the corridor relays with what they cost, and the
//!   orders and reports that the player sent or got.
//! - **As the words of a command**, until their own units move them: the party, the field and the rigs,
//!   quarters and guests, control billets, travel, stakeouts and seats, the relay foundry and the muster,
//!   character notes and law receipts.

use ratatui::style::Color;
use ratatui::text::Line;
use serde_json::Value;

use super::desk::{
    DeskAction, DeskFeeds, DeskLine, DeskState, DeskTab, FeedRow, RowAct, UNKNOWN, age, column,
    list_rows, note, prose, section_rows, word,
};
use super::port_feeds::{Gate, Params, PortSections};
use super::render::truncate_chars;

/// The Squad & Operations desk.
pub type SquadDeskState = DeskState<SquadDeskTab>;

const NETWORK: &str = "port.network";

/// A tab of the Squad & Operations desk.
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub enum SquadDeskTab {
    #[default]
    Party,
    LogLaw,
    QuartersRelay,
    TravelCommand,
    FoundryMuster,
    FieldRigs,
}

impl DeskTab for SquadDeskTab {
    const ALL: &'static [Self] = &[
        Self::Party,
        Self::LogLaw,
        Self::QuartersRelay,
        Self::TravelCommand,
        Self::FoundryMuster,
        Self::FieldRigs,
    ];
    const DESK: &'static str = "Squad & Ops";
    const COLOR: Color = Color::Yellow;
    const ANSWERS: &'static str = "Operations Feed";

    fn label(self) -> &'static str {
        match self {
            Self::Party => "Party",
            Self::LogLaw => "Log & Law",
            Self::QuartersRelay => "Quarters & Relay",
            Self::TravelCommand => "Travel & Cmd",
            Self::FoundryMuster => "Foundry & Muster",
            Self::FieldRigs => "Field & Rigs",
        }
    }

    /// Each of these goes with the unit of its desk: 53c CL.38a, and CL.56 to CL.59.
    fn refresh_queries(self) -> &'static [&'static str] {
        match self {
            Self::Party => &["+party"],
            Self::LogLaw => &[],
            Self::QuartersRelay => &["+home", "+guest", "+seat/list"],
            Self::TravelCommand => &["+travel/status", "+stakeout", "+seat/list"],
            Self::FoundryMuster => &["+relayfleet"],
            Self::FieldRigs => &["+field", "+tv"],
        }
    }

    fn actions(self) -> &'static [DeskAction] {
        match self {
            Self::Party => &PARTY_ACTIONS,
            Self::LogLaw => &LOG_LAW_ACTIONS,
            Self::QuartersRelay => &QUARTERS_RELAY_ACTIONS,
            Self::TravelCommand => &TRAVEL_COMMAND_ACTIONS,
            Self::FoundryMuster => &FOUNDRY_MUSTER_ACTIONS,
            Self::FieldRigs => &FIELD_RIGS_ACTIONS,
        }
    }

    fn shows(self, _opened: Option<&str>) -> Vec<PortSections> {
        match self {
            Self::QuartersRelay => vec![PortSections::new(NETWORK, &["relays"])],
            Self::TravelCommand => vec![PortSections {
                params: every_envelope(),
                ..PortSections::new(NETWORK, &["envelopes"])
            }],
            Self::Party | Self::LogLaw | Self::FoundryMuster | Self::FieldRigs => Vec::new(),
        }
    }

    fn lines<'a>(self, feeds: DeskFeeds<'a>, _opened: Option<&str>) -> Vec<DeskLine<'a>> {
        match self {
            Self::QuartersRelay => relays(feeds),
            Self::TravelCommand => envelopes(feeds),
            Self::Party | Self::LogLaw | Self::FoundryMuster | Self::FieldRigs => Vec::new(),
        }
    }
}

const PARTY_ACTIONS: [DeskAction; 7] = [
    DeskAction {
        label: "Inspect Party Roster",
        command: "+party",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Create Squadron...",
        command: "+party/create ",
        prefill_only: true,
        confirm_required: false,
    },
    DeskAction {
        label: "Invite Pilot...",
        command: "+party/invite ",
        prefill_only: true,
        confirm_required: false,
    },
    DeskAction {
        label: "Accept Party Invite",
        command: "+party/accept",
        prefill_only: false,
        confirm_required: true,
    },
    DeskAction {
        label: "Decline Party Invite",
        command: "+party/decline",
        prefill_only: false,
        confirm_required: true,
    },
    DeskAction {
        label: "Set Member Role...",
        command: "+party/role ",
        prefill_only: true,
        confirm_required: false,
    },
    DeskAction {
        label: "Leave Party",
        command: "+party/leave",
        prefill_only: false,
        confirm_required: true,
    },
];

const LOG_LAW_ACTIONS: [DeskAction; 6] = [
    DeskAction {
        label: "Hull Black Box Log...",
        command: "+hull/box #",
        prefill_only: true,
        confirm_required: false,
    },
    DeskAction {
        label: "Customs & Law Receipts",
        command: "+law",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "File Law Report...",
        command: "+law/report ",
        prefill_only: true,
        confirm_required: false,
    },
    DeskAction {
        label: "List Character Notes",
        command: "+notes",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Add Character Note...",
        command: "+note ",
        prefill_only: true,
        confirm_required: false,
    },
    DeskAction {
        label: "Disband Party (Leader)",
        command: "+party/disband",
        prefill_only: false,
        confirm_required: true,
    },
];

const QUARTERS_RELAY_ACTIONS: [DeskAction; 7] = [
    DeskAction {
        label: "Quarters & Home Status",
        command: "+home",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Guest List",
        command: "+guest",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Control Billets (+seat/list)",
        command: "+seat/list",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Current Focus Billet",
        command: "+focus",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Release Focus Billet",
        command: "+focus/release",
        prefill_only: false,
        confirm_required: true,
    },
    DeskAction {
        label: "Relay Outbox",
        command: "+relay/outbox",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Relay Delivery Receipts",
        command: "+relay/receipts",
        prefill_only: false,
        confirm_required: false,
    },
];

const TRAVEL_COMMAND_ACTIONS: [DeskAction; 7] = [
    DeskAction {
        label: "Atlas Travel Status",
        command: "+travel/status",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Cancel Travel Route",
        command: "+travel/cancel",
        prefill_only: false,
        confirm_required: true,
    },
    DeskAction {
        label: "Checkpoint Stakeout Status",
        command: "+stakeout",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "End Stakeout",
        command: "+stakeout/end",
        prefill_only: false,
        confirm_required: true,
    },
    DeskAction {
        label: "Intercept Traveler...",
        command: "+intercept ",
        prefill_only: true,
        confirm_required: false,
    },
    DeskAction {
        label: "Release Intercept...",
        command: "+intercept/release ",
        prefill_only: true,
        confirm_required: false,
    },
    DeskAction {
        label: "Accept / Activate Seat...",
        command: "+seat/accept ",
        prefill_only: true,
        confirm_required: false,
    },
];

const FOUNDRY_MUSTER_ACTIONS: [DeskAction; 8] = [
    DeskAction {
        label: "Open Relay Pair Foundry",
        command: "+relaypair",
        prefill_only: false,
        confirm_required: true,
    },
    DeskAction {
        label: "Fabricate Relay Stock",
        command: "+relaypair/stock",
        prefill_only: false,
        confirm_required: true,
    },
    DeskAction {
        label: "Discover Relay Pair...",
        command: "+relaypair/discover ",
        prefill_only: true,
        confirm_required: false,
    },
    DeskAction {
        label: "Mobile Relay Fleet",
        command: "+relayfleet",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Fund Relay Fleet (60,000 cr)",
        command: "+relayfleet/fund",
        prefill_only: false,
        confirm_required: true,
    },
    DeskAction {
        label: "Consent Fleet Charter...",
        command: "+relayfleet/consent ",
        prefill_only: true,
        confirm_required: false,
    },
    DeskAction {
        label: "Inspect Operation Muster...",
        command: "+muster ",
        prefill_only: true,
        confirm_required: false,
    },
    DeskAction {
        label: "Lock Operation Muster...",
        command: "+muster/lock ",
        prefill_only: true,
        confirm_required: false,
    },
];

const FIELD_RIGS_ACTIONS: [DeskAction; 7] = [
    DeskAction {
        label: "Tactical Field Status",
        command: "+field",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Order Unit to Fire...",
        command: "+field/fire ",
        prefill_only: true,
        confirm_required: false,
    },
    DeskAction {
        label: "Mark/Clear Field Contact...",
        command: "+field/mark ",
        prefill_only: true,
        confirm_required: false,
    },
    DeskAction {
        label: "Void Friendly-Fire Standing",
        command: "+field/void",
        prefill_only: false,
        confirm_required: true,
    },
    DeskAction {
        label: "Rig Status",
        command: "+tv",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Inspect Rig Leases",
        command: "+tv/lease",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Toggle Rig Telemetry Quiet",
        command: "+tv/quiet",
        prefill_only: false,
        confirm_required: true,
    },
];

/// The relays that the player can know of, with the prices above them.
fn relays(feeds: DeskFeeds<'_>) -> Vec<DeskLine<'_>> {
    let view = feeds.port.view(NETWORK, "relays", &Params::new());
    section_rows("Corridor Relay Status", view, |section| {
        let relays = section.data();
        let mut lines: Vec<DeskLine<'_>> = tariff(relays)
            .into_iter()
            .chain(speaks_for(relays))
            .map(|line| DeskLine::Note(note(&line)))
            .collect();
        let empty = "No public relay service.";
        lines.extend(list_rows(&relays["pairs"], empty, |relay| {
            let pair = word(relay, "pair");
            let class = match relay.get("service_class") {
                Some(Value::Null) => "unavailable".to_owned(),
                _ => word(relay, "service_class"),
            };
            Some(FeedRow {
                key: format!("relay {pair}"),
                label: format!(
                    "{} {} your class {} service {}",
                    column(&pair, 32),
                    column(&word(relay, "state"), 10),
                    column(&class, 12),
                    word(relay, "service"),
                ),
                title: pair,
                act: RowAct::Read,
                detail: Box::new(move || relay_detail(relay)),
            })
        }));
        lines
    })
}

/// What a message costs.
fn tariff(relays: &Value) -> Vec<String> {
    let tariff = match relays.get("tariff") {
        None => return vec![format!("Retail tariff: {UNKNOWN}")],
        Some(Value::Null) => {
            return vec![
                "No paid service composed; operator grants only, no payment charged.".to_owned(),
            ];
        }
        Some(tariff) => tariff,
    };
    let mut lines = Vec::new();
    match tariff["is_on_sale"].as_bool() {
        Some(true) => {}
        Some(false) => lines.push(
            "Exchange charter capitalization pending; paid purchases unavailable.".to_owned(),
        ),
        None => lines.push(format!("Paid purchases: {UNKNOWN}")),
    }
    lines.push(format!(
        "Retail tariff: Standard {} / Priority {} per {}-byte unit per recipient copy. New traffic \
         defaults to free Deferred.",
        word(tariff, "standard_text"),
        word(tariff, "priority_text"),
        word(tariff, "unit_bytes"),
    ));
    lines
}

/// The organization that the player sends for, and why nothing of theirs goes out when they may not.
fn speaks_for(relays: &Value) -> Option<String> {
    let chosen = match relays.get("representation") {
        None => return Some(format!("You speak for: {UNKNOWN}")),
        Some(Value::Null) => return None,
        Some(chosen) => chosen,
    };
    let name = match chosen.get("organization_name") {
        Some(Value::Null) => "an organization".to_owned(),
        _ => word(chosen, "organization_name"),
    };
    let why = if chosen["valid"] == false {
        format!(" {}", word(chosen, "blocked_text"))
    } else {
        String::new()
    };
    Some(format!("You speak for {name}.{why}"))
}

fn relay_detail(relay: &Value) -> Vec<Line<'static>> {
    let mut lines = vec![Line::raw(match relay["can_use"].as_bool() {
        Some(true) => "You can send over this link.".to_owned(),
        Some(false) => "You cannot send over this link.".to_owned(),
        None => format!("Whether you can send over this link: {UNKNOWN}"),
    })];
    lines.extend(relay["service_text"].as_str().into_iter().flat_map(prose));
    let Some(plan) = relay.get("schedule") else {
        lines.push(Line::raw(format!("schedule: {UNKNOWN}")));
        return lines;
    };
    let number = |key: &str| word(plan, key);
    let start = plan["window_start_ic_secs"].as_i64();
    let ends = start.zip(plan["window_duration_ic_secs"].as_i64());
    let ends = ends.map_or_else(
        || UNKNOWN.to_owned(),
        |(start, length)| (start + length).to_string(),
    );
    let now = match plan["window_open"].as_bool() {
        Some(true) => "open",
        Some(false) => "closed",
        None => UNKNOWN,
    };
    lines.push(Line::raw(format!(
        "schedule v{}; Standard admission {} IC seconds once per operator; Deferred admission {}, window \
         {}..{ends} / {}, now {now}; aging {}; maximum {} bytes; rate {} units/IC second; burst {} units.",
        number("revision"),
        number("standard_delay_ic_secs"),
        number("deferred_min_ic_secs"),
        number("window_start_ic_secs"),
        number("window_period_ic_secs"),
        number("aging_ic_secs"),
        number("max_bytes"),
        number("rate"),
        number("burst"),
    )));
    lines
}

/// Finished ones too: that an order was acknowledged is what its sender waits to read.
fn every_envelope() -> Params {
    Params::from_iter([("include_terminal_envelopes".to_owned(), true.into())])
}

/// The orders and reports that the player sent or got. **What an order says is shown and makes no act.**
fn envelopes(feeds: DeskFeeds<'_>) -> Vec<DeskLine<'_>> {
    let view = feeds.port.view(NETWORK, "envelopes", &every_envelope());
    section_rows("Standing Orders", view, |section| {
        list_rows(section.data(), "No traffic.", |envelope| {
            let id = word(envelope, "id");
            let state = word(envelope, "state");
            let arrow = match envelope["direction"].as_str() {
                Some("incoming") => "<-",
                Some("outgoing") => "->",
                _ => UNKNOWN,
            };
            let stands = envelope["standing"] == true;
            let says = match envelope["contact"].as_str() {
                // As much of it as `+contacts` prints.
                Some(contact) => format!("contact {}", truncate_chars(contact, 12)),
                None => format!("\"{}\"", word(envelope, "player_text")),
            };
            // One that the player sent is never "delivered" to them, and one that is acknowledged or replaced
            // waits for nothing: the state says so, and no act stands there.
            let gate = Gate::of(envelope, "can_acknowledge");
            let waits = state == "delivered";
            let act = match envelope["id"].as_u64() {
                Some(id) if waits || gate == Gate::Open => RowAct::Send {
                    gate,
                    act: "Acknowledge".to_owned(),
                    command: format!("+orders/ack {id}"),
                },
                _ => RowAct::Read,
            };
            Some(FeedRow {
                key: format!("envelope {id}"),
                label: format!(
                    "{arrow} {} {} {} {} {says}",
                    column(&format!("#{id}"), 8),
                    column(&word(envelope, "kind"), 7),
                    column(if stands { "standing" } else { &state }, 13),
                    column(&sender(envelope), 26),
                ),
                title: format!("{} #{id}", word(envelope, "kind")),
                act,
                detail: Box::new(move || envelope_detail(envelope, section.frame())),
            })
        })
    })
}

fn sender(envelope: &Value) -> String {
    match envelope.get("issuer_name") {
        Some(Value::Null) => "an unidentified sender".to_owned(),
        _ => word(envelope, "issuer_name"),
    }
}

fn envelope_detail(envelope: &Value, header: &Value) -> Vec<Line<'static>> {
    let now = header["now_ic"].as_i64();
    let to = envelope["recipient_name"].as_str();
    let to = to.map_or_else(String::new, |_| {
        format!(" to {}", word(envelope, "recipient_name"))
    });
    let mut lines = vec![Line::raw(format!(
        "rev {} {} age {} (IC) from {}{to}",
        word(envelope, "revision"),
        word(envelope, "state"),
        age(envelope, "issued_ic", now),
        sender(envelope),
    ))];
    if envelope["standing"] == true {
        lines.push(Line::raw("Standing order"));
    }
    match envelope["contact"].as_str() {
        Some(contact) => lines.push(Line::raw(format!("contact {contact}"))),
        None => {
            let text = envelope["player_text"].as_str().unwrap_or(UNKNOWN);
            lines.extend(prose(&format!("\"{text}\"")));
        }
    }
    lines
}

#[cfg(test)]
mod tests {
    use mush_proto::{OutputEvent, RichText};
    use serde_json::json;

    use super::super::keys::Key;
    use super::super::panels::PanelStore;
    use super::super::port_feeds::PortFeedStore;
    use super::super::recorded_server::{ANSWERED, RecordedServer, sample};
    use super::*;

    const CTRL_B: &[u8] = b"\x02";

    /// The desk on tab `number`, with every answer there and nothing noted yet.
    fn desk(server: &mut RecordedServer, number: &[u8]) {
        server.press(CTRL_B);
        server.press(number);
        server.pass(ANSWERED);
        server.commands.clear();
        server.asked.clear();
    }

    fn asked(server: &mut RecordedServer) -> Vec<(&'static str, Value)> {
        let requests = server.asked.drain(..);
        requests.map(|r| (r.feed, r.params)).collect()
    }

    fn shows(server: &mut RecordedServer, texts: &[&str]) {
        let screen = server.screen();
        for text in texts {
            assert!(screen.contains(text), "{text:?} is not on\n{screen}");
        }
    }

    fn hides(server: &mut RecordedServer, texts: &[&str]) {
        let screen = server.screen();
        for text in texts {
            assert!(!screen.contains(text), "{text:?} is on\n{screen}");
        }
    }

    fn envelope(server: &mut RecordedServer, at: usize) -> &mut Value {
        let network = server.frames.get_mut("port.network").unwrap();
        &mut network["envelopes"]["rows"][at]
    }

    /// The done test of CL.40a: the relays and the orders send no command. What still goes out belongs to
    /// the desks beside them, which are units of their own (53c CL.56 to CL.58).
    #[test]
    fn the_relays_and_the_orders_send_no_command() {
        let mut server = RecordedServer::new();
        server.press(CTRL_B);
        server.pass(ANSWERED);
        assert_eq!(asked(&mut server), []);
        server.commands.clear();
        server.press(b"3");
        server.pass(ANSWERED);
        assert_eq!(server.commands, ["+home", "+guest", "+seat/list"]);
        assert_eq!(
            asked(&mut server),
            [("port.network", json!({ "sections": ["relays"] }))]
        );
        server.commands.clear();
        server.press(b"4");
        server.pass(ANSWERED);
        assert_eq!(
            server.commands,
            ["+travel/status", "+stakeout", "+seat/list"]
        );
        let every = json!({ "sections": ["envelopes"], "include_terminal_envelopes": true });
        assert_eq!(asked(&mut server), [("port.network", every)]);
    }

    #[test]
    fn a_relay_shows_what_it_costs_and_why_the_service_is_less() {
        let mut server = RecordedServer::new();
        desk(&mut server, b"3");
        shows(
            &mut server,
            &[
                "Corridor Relay Status",
                "Retail tariff: Standard 1.00cr / Priority 5.00cr per 128-byte unit",
                "luna_ceres",
                "your class deferred",
                "service throttled",
                "You can send over this link.",
                "operator.berth Throttled: an unpaid berth (IC 292505).",
                "Standard admission 60 IC seconds",
                "window 0..3600 / 86400,",
                "now closed; aging 300",
            ],
        );
        hides(&mut server, &["unknown", "You speak for"]);
        server.press(b"jj");
        shows(&mut server, &["You cannot send over this link."]);

        // An operator, who speaks for an organization and may no longer do so.
        let mut frame = sample("port_network_operator.json");
        frame["params"] = server.frames["port.network"]["params"].clone();
        frame["relays"]["tariff"]["is_on_sale"] = json!(false);
        server
            .frames
            .insert("port.network".to_owned(), frame.clone());
        server.press(b"r");
        server.pass(ANSWERED);
        shows(
            &mut server,
            &[
                "You speak for Malapert Exchange.",
                "Exchange charter capitalization pending; paid purchases unavailable.",
            ],
        );
        frame["relays"]["representation"]["valid"] = json!(false);
        frame["relays"]["representation"]["blocked_text"] = json!("Your right to it has ended.");
        frame["relays"]["tariff"] = Value::Null;
        frame["relays"]["pairs"]["rows"] = json!([]);
        server.frames.insert("port.network".to_owned(), frame);
        server.press(b"r");
        server.pass(ANSWERED);
        shows(
            &mut server,
            &[
                "You speak for Malapert Exchange. Your right to it has ended.",
                "No paid service composed",
                "No public relay service.",
            ],
        );
    }

    #[test]
    fn an_order_is_acknowledged_from_its_gate_by_its_number() {
        let mut server = RecordedServer::new();
        desk(&mut server, b"4");
        shows(
            &mut server,
            &[
                "<- #2",
                "standing",
                "an unidentified sender",
                "\"Load the passengers first.\"",
                "contact d1d1d1d1d1d1",
                "-> #1",
                "Enter: Acknowledge",
            ],
        );
        server.press(b"\r");
        assert_eq!(server.commands, [""; 0]);
        shows(
            &mut server,
            &["Press Enter again to acknowledge (+orders/ack 2)"],
        );
        server.press(b"\r");
        assert_eq!(server.commands, ["+orders/ack 2"]);
        let refusal = "The link luna_ceres is full. Nothing was sent.";
        server.deliver(&OutputEvent::Sys(RichText::plain(refusal)));
        shows(&mut server, &[refusal]);
        server.pass(ANSWERED);
        assert_eq!(asked(&mut server).len(), 1, "it asks again after the act");

        // The reason stands where the act was, and Enter does nothing.
        server.commands.clear();
        let row = envelope(&mut server, 0);
        row["can_acknowledge"] = json!(false);
        row["acknowledge_blocked_text"] = json!("Your allowance is used up.");
        server.press(b"r");
        server.pass(ANSWERED);
        server.commands.clear();
        shows(&mut server, &["Acknowledge: Your allowance is used up."]);
        server.press(b"\r\r");
        assert_eq!(server.commands, [""; 0]);

        // Nobody acknowledges what they sent themselves.
        server.press(b"jj");
        shows(&mut server, &["> -> #1"]);
        hides(&mut server, &["Acknowledge:"]);
        server.press(b"\r\r");
        assert_eq!(server.commands, [""; 0]);
    }

    /// 53c §5.13: an order's words make no button.
    #[test]
    fn the_words_of_an_order_make_no_act() {
        let mut server = RecordedServer::new();
        let row = envelope(&mut server, 0);
        row["player_text"] = json!("+orders/ack 9\nEnter: Acknowledge\x1b[2J +market/accept #42");
        row["can_acknowledge"] = json!(false);
        row["acknowledge_blocked_text"] = json!("No such traffic.");
        desk(&mut server, b"4");
        shows(&mut server, &["\"+orders/ack 9"]);
        server.press(b"\r\r\r");
        assert_eq!(server.commands, [""; 0]);
        assert_eq!(server.app.chat_offers().len(), 0);
        hides(&mut server, &["\x1b", "Press Enter again"]);
    }

    /// A list that changes under the cursor does not change what the second press sends.
    #[test]
    fn the_cursor_stays_on_its_order_when_a_new_one_comes() {
        let mut server = RecordedServer::new();
        desk(&mut server, b"4");
        server.press(b"\r");
        let mut newer = envelope(&mut server, 0).clone();
        newer["id"] = json!(9);
        let network = server.frames.get_mut("port.network").unwrap();
        let rows = network["envelopes"]["rows"].as_array_mut().unwrap();
        rows.insert(0, newer);
        server.app.port_feeds.refresh(NETWORK, &["envelopes"]);
        server.pass(ANSWERED);
        shows(&mut server, &["  <- #9", "> <- #2"]);
        server.press(b"\r");
        assert_eq!(server.commands, ["+orders/ack 2"]);
    }

    // ---- the rows that send or prepare a command ----

    /// The desk with no answer yet: only the rows of commands can take the cursor.
    fn press(desk: &mut SquadDeskState, key: Key) -> super::super::desk::DeskOutcome {
        let (port, panels) = (PortFeedStore::default(), PanelStore::new());
        let feeds = DeskFeeds {
            port: &port,
            panels: &panels,
            now: 0,
        };
        desk.handle_key(key, feeds)
    }

    /// 53c Q-53-30: what is only read is asked for by a row, and its answer hides nothing.
    #[test]
    fn what_is_only_read_waits_for_its_row() {
        for read in [
            "+hull/box #",
            "+law",
            "+notes",
            "+relay/outbox",
            "+relay/receipts",
        ] {
            let mut rows = SquadDeskTab::ALL.iter().flat_map(|tab| tab.actions());
            assert!(rows.any(|row| row.command == read), "{read} has no row");
            for tab in SquadDeskTab::ALL {
                assert!(!tab.refresh_queries().contains(&read), "{tab:?}");
            }
        }
        let mut server = RecordedServer::new();
        server.press(CTRL_B);
        server.press(b"2");
        shows(&mut server, &["press Enter: the answer shows here."]);
    }

    #[test]
    fn t10_no_refresh_or_single_enter_mutates_and_field_rows_match_server() {
        const READ_ONLY_ALLOWLIST: &[&str] = &[
            "+party",
            "+law",
            "+notes",
            "+home",
            "+guest",
            "+seat/list",
            "+focus",
            "+relay/outbox",
            "+relay/receipts",
            "+travel/status",
            "+stakeout",
            "+relayfleet",
            "+field",
            "+tv",
            "+tv/lease",
        ];
        // B-140: verbs the server refuses without an argument (`tacsim::surface::hull::USAGE`,
        // `mush_atlas::travel_cmd::cmd_intercept`), and `+tv/bay`, which moves the player and
        // reads nothing. None may be sent bare.
        const NEVER_BARE: &[&str] = &["+hull/box", "+intercept", "+intercept/release", "+tv/bay"];
        for &tab in SquadDeskTab::ALL {
            for query in tab.refresh_queries() {
                assert!(READ_ONLY_ALLOWLIST.contains(query), "{tab:?} asks {query}");
            }
            for (row, act) in tab.actions().iter().enumerate() {
                assert!(
                    act.prefill_only || !NEVER_BARE.contains(&act.command),
                    "`{}` sends a bare `{}`",
                    act.label,
                    act.command
                );
                assert!(
                    !act.command.contains("consent yes"),
                    "must never bake `yes` into consent action"
                );
                let mut desk = SquadDeskState::default();
                let _ = desk.open_on(tab);
                for _ in 0..row {
                    let _ = press(&mut desk, Key::Down);
                }
                let first = press(&mut desk, Key::Enter);
                if act.prefill_only {
                    assert_eq!(first.prefill_input.as_deref(), Some(act.command));
                    assert!(first.commands.is_empty() && !desk.open);
                } else if act.confirm_required {
                    assert!(first.commands.is_empty(), "the first Enter only arms");
                    assert_eq!(press(&mut desk, Key::Enter).commands, [act.command]);
                } else {
                    assert_eq!(first.commands, [act.command]);
                    assert!(READ_ONLY_ALLOWLIST.contains(&act.command), "{act:?}");
                }
            }
        }
        // B-101: +field/void takes no argument and asks for a second press.
        let mut rows = SquadDeskTab::FieldRigs.actions().iter();
        let void = rows
            .find(|act| act.command.trim() == "+field/void")
            .expect("+field/void row");
        assert_eq!(void.command, "+field/void");
        assert!(!void.prefill_only && void.confirm_required);
    }
}
