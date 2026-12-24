//! **Squad & Operations desk** (`Ctrl+B`, or the command palette).
//!
//! - **From the game's feeds** (doc 53 units CL.40, CL.38a, CL.56, CL.57a and CL.58): the corridor relays with
//!   what they cost, the orders and reports that the player sent or got, the receipts of their private sales,
//!   their character notes, their parties, homes, billets, fields and rigs, their journey, their watch and what
//!   they hold, the seats that are offered to them, and the muster of an operation.
//! - **As the words of a command**, until its own unit moves it: the relay foundry and the relief cruiser.

use ratatui::style::Color;
use ratatui::text::Line;
use serde_json::Value;

use super::desk::{
    DeskAction, DeskFeeds, DeskLine, DeskState, DeskTab, FeedRow, RowAct, UNKNOWN, age, column,
    grouped_rows, list_rows, note, prose, section_rows, word,
};
use super::port_feeds::{Gate, Params, PortSections};
use super::render::{clean, truncate_chars};
use crate::line::{MAX_LINE_BYTES, MAX_LINE_CHARS};

mod billets;
mod fields;
mod homes;
mod parties;
mod rigs;
mod seats;
#[cfg(test)]
mod seats_tests;
mod travel;
#[cfg(test)]
mod travel_tests;
#[cfg(test)]
mod unit_tests;

/// The Squad & Operations desk.
pub type SquadDeskState = DeskState<SquadDeskTab>;

const NETWORK: &str = "port.network";
const OPERATIONS: &str = "port.operations";
const PARTY: &str = "party";
const HOME: &str = "home";
const TRAVEL: &str = "atlas.travel";
const CAMPAIGN: &str = "campaign";
const FLEET: &str = "port.fleet";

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

    /// This goes with the unit of its desk: 53c CL.59.
    fn refresh_queries(self) -> &'static [&'static str] {
        match self {
            Self::FoundryMuster => &["+relayfleet"],
            _ => &[],
        }
    }

    fn actions(self) -> &'static [DeskAction] {
        match self {
            Self::Party | Self::FieldRigs => &[],
            Self::LogLaw => &LOG_LAW_ACTIONS,
            Self::QuartersRelay => &QUARTERS_RELAY_ACTIONS,
            Self::TravelCommand => &TRAVEL_COMMAND_ACTIONS,
            Self::FoundryMuster => &FOUNDRY_MUSTER_ACTIONS,
        }
    }

    fn shows(self, opened: Option<&str>) -> Vec<PortSections> {
        match self {
            Self::Party => vec![PortSections::new(PARTY, &["parties", "invitations"])],
            Self::FieldRigs => vec![PortSections::new(
                OPERATIONS,
                &["active_fields", "open_fields", "rigs"],
            )],
            Self::QuartersRelay => vec![
                PortSections::new(HOME, &["homes", "guest_of"]),
                PortSections::new(OPERATIONS, &["stations"]),
                PortSections::new(NETWORK, &["relays"]),
            ],
            Self::TravelCommand => vec![
                PortSections::new(TRAVEL, &["journey", "watch"]),
                PortSections::new(CAMPAIGN, &["seats"]),
                PortSections {
                    params: every_envelope(),
                    ..PortSections::new(NETWORK, &["envelopes"])
                },
            ],
            Self::LogLaw => vec![
                PortSections::new(NETWORK, &["law_receipts"]),
                PortSections::new(OPERATIONS, &["notes"]),
            ],
            Self::FoundryMuster => {
                let mut shown = vec![
                    PortSections::new(CAMPAIGN, &["operations"]),
                    PortSections::new(FLEET, &["hulls"]),
                ];
                shown.extend(opened.map(|operation| PortSections {
                    params: seats::of_operation(operation),
                    ..PortSections::new(CAMPAIGN, &["muster"])
                }));
                shown
            }
        }
    }

    fn lines<'a>(self, feeds: DeskFeeds<'a>, opened: Option<&str>) -> Vec<DeskLine<'a>> {
        match self {
            Self::Party => parties::lines(feeds),
            Self::FieldRigs => {
                let mut lines = fields::lines(feeds);
                lines.extend(rigs::lines(feeds));
                lines
            }
            Self::QuartersRelay => {
                let mut lines = relays(feeds);
                lines.extend(homes::lines(feeds));
                lines.extend(billets::lines(feeds));
                lines
            }
            Self::TravelCommand => {
                let mut lines = travel::lines(feeds);
                lines.extend(seats::lines(feeds));
                lines.extend(envelopes(feeds));
                lines
            }
            Self::LogLaw => {
                let mut lines = sales(feeds);
                lines.extend(notes(feeds));
                lines
            }
            Self::FoundryMuster => seats::muster_lines(feeds, opened),
        }
    }

    fn ran_out(self, feeds: DeskFeeds<'_>) -> Option<i64> {
        match self {
            Self::Party => parties::ran_out(feeds),
            Self::TravelCommand => seats::ran_out(feeds),
            Self::FieldRigs => rigs::ran_out(feeds),
            _ => None,
        }
    }
}

/// A row that sends `command` on the second press. `None` for one that the server's answer does not name:
/// nobody acts on it then.
fn sends(gate: Gate, act: String, command: Option<String>) -> RowAct {
    let (gate, command) = match (gate, command) {
        (Gate::NotOffered, _) => return RowAct::Read,
        (Gate::Open, None) => (
            Gate::Shut("The server did not say which one it is.".to_owned()),
            String::new(),
        ),
        (gate, command) => (gate, command.unwrap_or_default()),
    };
    RowAct::Send {
        gate,
        act,
        command,
        terms: String::new(),
    }
}

/// The same act with all that it costs, for the player to agree to.
fn costs(mut act: RowAct, costs: &str) -> RowAct {
    if let RowAct::Send { terms, .. } = &mut act {
        costs.trim().clone_into(terms);
    }
    act
}

/// A line under a row, for one act on it.
fn act_row<'a>(key: String, label: String, act: RowAct, detail: Vec<String>) -> DeskLine<'a> {
    DeskLine::Row(FeedRow {
        key,
        title: label.clone(),
        label: format!("    {label}"),
        act,
        detail: Box::new(move || detail.iter().cloned().map(Line::raw).collect()),
    })
}

const LOG_LAW_ACTIONS: [DeskAction; 2] = [
    DeskAction {
        label: "Hull Black Box Log...",
        command: "+hull/box #",
        prefill_only: true,
        confirm_required: false,
    },
    DeskAction {
        label: "Add Character Note...",
        command: "+note me/",
        prefill_only: true,
        confirm_required: false,
    },
];

const QUARTERS_RELAY_ACTIONS: [DeskAction; 2] = [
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

const TRAVEL_COMMAND_ACTIONS: [DeskAction; 1] = [DeskAction {
    label: "Intercept Traveler...",
    command: "+intercept ",
    prefill_only: true,
    confirm_required: false,
}];

const FOUNDRY_MUSTER_ACTIONS: [DeskAction; 6] = [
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

/// The receipts of the player's private sales. The first press asks for the game's own words on what a
/// report does, and the second one files it.
fn sales(feeds: DeskFeeds<'_>) -> Vec<DeskLine<'_>> {
    let view = feeds.port.view(NETWORK, "law_receipts", &Params::new());
    section_rows("Receipts of Private Sales", view, |section| {
        let empty = "You hold no receipts of private sales of restricted goods.";
        list_rows(section.data(), empty, |sale| {
            let id = word(sale, "quote_id");
            let did = match sale["role"].as_str() {
                Some("buyer") => "Bought",
                Some("seller") => "Sold",
                _ => UNKNOWN,
            };
            let good = word(sale, "good").replace('_', " ");
            let goods = format!("{did} {} {good}", word(sale, "quantity"));
            let port = match sale.get("port_name") {
                Some(Value::Null) => word(sale, "venue"),
                _ => word(sale, "port_name"),
            };
            let age = age(sale, "at_ic", section.frame()["now_ic"].as_i64());
            let reported = if sale["is_reported"] == true {
                " reported"
            } else {
                ""
            };
            let other = sale["counterparty"]["name"].as_str().map(clean);
            // Nobody gives up what they were not told of (Q-53-7).
            let gate = match Gate::of(sale, "can_report") {
                Gate::Open if other.is_none() || !sale["hands_over_goods"].is_boolean() => {
                    Gate::Shut("The server did not say what the report does.".to_owned())
                }
                gate => gate,
            };
            let hands_over = gate == Gate::Open && sale["hands_over_goods"] == true;
            let report = |quote: u64| RowAct::Send {
                act: match (&gate, &other) {
                    (Gate::Open, Some(other)) => format!("Report {other} for sale #{quote}"),
                    _ => "File Report".to_owned(),
                },
                gate: gate.clone(),
                command: format!("+law/report {quote} go"),
                terms: String::new(),
            };
            Some(FeedRow {
                key: format!("sale {id}"),
                label: format!(
                    "{} {} {} age {age} (IC){reported}",
                    column(&format!("#{id}"), 8),
                    column(&goods, 36),
                    column(&port, 32),
                ),
                title: format!("Sale #{id}"),
                act: sale["quote_id"].as_u64().map_or(RowAct::Read, report),
                detail: Box::new(move || {
                    let handover = hands_over.then_some("You hand over the goods you bought.");
                    let terms = handover.into_iter().map(Line::raw);
                    terms
                        .chain([Line::raw(format!("{goods} at {port}, age {age} (IC)"))])
                        .collect()
                }),
            })
        })
    })
}

/// The player's own notes: a row that puts one in the input box, and below it one that deletes it. **What a
/// note says can be the words of staff: it is shown, and makes no act.**
fn notes(feeds: DeskFeeds<'_>) -> Vec<DeskLine<'_>> {
    let view = feeds.port.view(OPERATIONS, "notes", &Params::new());
    section_rows("Character Notes", view, |section| {
        grouped_rows(section.data(), "You have no notes.", |note| {
            let category = word(note, "category");
            let row = FeedRow {
                key: format!("note {category}"),
                label: format!(
                    "{} {} {}",
                    column(&category, 24),
                    column(approval(note), 16),
                    column(&word(note, "text"), 66),
                ),
                title: format!("Note: {category}"),
                act: edit(note),
                detail: Box::new(move || note_detail(note)),
            };
            vec![DeskLine::Row(row), erase(note)]
        })
    })
}

fn approval(note: &Value) -> &'static str {
    match note["is_approved"].as_bool() {
        Some(true) => "approved",
        Some(false) => "unapproved",
        None => "approval unknown",
    }
}

fn note_detail(note: &Value) -> Vec<Line<'static>> {
    let mut lines = vec![Line::raw(format!(
        "{}: {}",
        word(note, "category"),
        approval(note)
    ))];
    lines.extend(prose(note["text"].as_str().unwrap_or(UNKNOWN)));
    lines
}

/// A new text takes the place of the whole old one, so nobody writes over what they cannot read or what
/// the input box cannot hold.
fn edit(note: &Value) -> RowAct {
    let mut gate = Gate::of(note, "can_edit");
    let text = note["text"].as_str();
    // The box is one line, and takes the line breaks out without a space.
    let text_line = clean(&text.unwrap_or_default().replace('\n', " "));
    let line = format!("+note me/{}={text_line}", word(note, "category"));
    if gate == Gate::Open {
        if text.is_none() {
            gate = Gate::Shut("The server did not say what is in it.".to_owned());
        } else if line.chars().count() > MAX_LINE_CHARS || line.len() > MAX_LINE_BYTES {
            gate = Gate::Shut("It is too long for the input box.".to_owned());
        }
    }
    RowAct::Fill {
        gate,
        act: "Edit it in the input box",
        line,
    }
}

fn erase(note: &Value) -> DeskLine<'_> {
    let category = word(note, "category");
    DeskLine::Row(FeedRow {
        key: format!("delete note {category}"),
        label: format!("  Delete {category}"),
        title: format!("Note: {category}"),
        act: RowAct::Send {
            gate: Gate::of(note, "can_delete"),
            act: format!("Delete your note {category} for good"),
            command: format!("+note me/{category}="),
            terms: String::new(),
        },
        detail: Box::new(move || note_detail(note)),
    })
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
                    terms: String::new(),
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

    /// The desk with the cursor on the first order. The journey, the watch and the seats stand above it.
    fn orders(server: &mut RecordedServer) {
        desk(server, b"4");
        super::unit_tests::go_to(server, "<- #2");
    }

    fn envelope(server: &mut RecordedServer, at: usize) -> &mut Value {
        let network = server.frames.get_mut("port.network").unwrap();
        &mut network["envelopes"]["rows"][at]
    }

    /// The done test of CL.40, CL.56, CL.57a and CL.58: the notes, the receipts, the relays, the homes, the journey, the
    /// watch, the seats, the orders and the muster send no command. What still goes out belongs to the relief cruiser
    /// beside the muster, a unit of its own (53c CL.59).
    #[test]
    fn the_tabs_that_read_feeds_send_no_command_for_them() {
        let mut server = RecordedServer::new();
        server.press(CTRL_B);
        server.pass(ANSWERED);
        server.asked.clear();
        server.press(b"2");
        server.pass(ANSWERED);
        assert_eq!(server.commands, [""; 0]);
        assert_eq!(asked(&mut server), [ask_sales(), ask_notes()]);
        server.press(b"3");
        server.pass(ANSWERED);
        assert_eq!(server.commands, [""; 0]);
        assert_eq!(
            asked(&mut server),
            [
                ("home", json!({ "sections": ["homes", "guest_of"] })),
                ("port.operations", json!({ "sections": ["stations"] })),
                ("port.network", json!({ "sections": ["relays"] })),
            ]
        );
        server.press(b"4");
        server.pass(ANSWERED);
        assert_eq!(server.commands, [""; 0]);
        let every = json!({ "sections": ["envelopes"], "include_terminal_envelopes": true });
        assert_eq!(
            asked(&mut server),
            [
                ("atlas.travel", json!({ "sections": ["journey", "watch"] })),
                ("campaign", json!({ "sections": ["seats"] })),
                ("port.network", every),
            ]
        );
        server.press(b"5");
        server.pass(ANSWERED);
        assert_eq!(server.commands, ["+relayfleet"]);
        assert_eq!(
            asked(&mut server),
            [
                ("campaign", json!({ "sections": ["operations"] })),
                ("port.fleet", json!({ "sections": ["hulls"] })),
            ]
        );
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
        orders(&mut server);
        shows(
            &mut server,
            &[
                "<- #2",
                "standing",
                "an unidentified sender",
                "\"Load the passengers first.\"",
                "contact d1d1d1d1d1d1",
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
        let asked = asked(&mut server);
        assert!(
            asked.iter().any(|(feed, _)| *feed == NETWORK),
            "it asks again after the act"
        );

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

    fn ask_sales() -> (&'static str, Value) {
        ("port.network", json!({ "sections": ["law_receipts"] }))
    }

    fn ask_notes() -> (&'static str, Value) {
        ("port.operations", json!({ "sections": ["notes"] }))
    }

    /// The desk on its second tab, with the sample of a buyer's receipts.
    fn log_and_law(server: &mut RecordedServer) {
        let law = sample("port_network_law.json");
        let network = server.frames.get_mut("port.network").unwrap();
        network["law_receipts"] = law["law_receipts"].clone();
        desk(server, b"2");
    }

    #[test]
    fn a_report_says_whom_it_names_and_that_the_buyer_hands_over_the_goods() {
        let mut server = RecordedServer::new();
        log_and_law(&mut server);
        shows(
            &mut server,
            &[
                "Receipts of Private Sales",
                "> #2",
                "Bought 2 strategic ore",
                "Ceres Freeport",
                "(IC) reported",
                "Enter: Report Smuggler for sale #2",
                "You hand over the goods you bought.",
            ],
        );
        server.press(b"\r");
        // The game's own preview, and no report.
        assert_eq!(server.commands, ["+law/report 2"]);
        shows(
            &mut server,
            &["Press Enter again to report Smuggler for sale #2 (+law/report 2 go)"],
        );
        server.press(b"\r");
        assert_eq!(server.commands, ["+law/report 2", "+law/report 2 go"]);
        server.pass(ANSWERED);
        assert_eq!(asked(&mut server), [ask_sales(), ask_notes()]);

        // One that is reported says so, and Enter does nothing.
        server.commands.clear();
        server.press(b"jj");
        shows(
            &mut server,
            &["File Report: That sale has already been reported."],
        );
        hides(&mut server, &["You hand over"]);
        server.press(b"\r\r");
        assert_eq!(server.commands, [""; 0]);
    }

    #[test]
    fn no_report_goes_whose_cost_is_not_known_and_a_seller_hands_over_nothing() {
        for gone in ["hands_over_goods", "counterparty"] {
            let mut server = RecordedServer::new();
            log_and_law(&mut server);
            let network = server.frames.get_mut("port.network").unwrap();
            let sale = &mut network["law_receipts"]["rows"][0];
            sale.as_object_mut().unwrap().remove(gone);
            server.press(b"r");
            server.pass(ANSWERED);
            shows(
                &mut server,
                &["File Report: The server did not say what the report does."],
            );
            server.press(b"\r\r");
            assert_eq!(server.commands, [""; 0], "{gone}");
        }
        let mut server = RecordedServer::new();
        log_and_law(&mut server);
        let network = server.frames.get_mut("port.network").unwrap();
        let sale = &mut network["law_receipts"]["rows"][0];
        sale["role"] = json!("seller");
        sale["hands_over_goods"] = json!(false);
        server.press(b"r");
        server.pass(ANSWERED);
        shows(
            &mut server,
            &["Sold 2 strategic ore", "Enter: Report Smuggler"],
        );
        hides(&mut server, &["You hand over"]);
    }

    #[test]
    fn the_receipts_are_asked_for_again_when_the_player_comes_to_another_place() {
        let mut server = RecordedServer::new();
        let room = |id: &str| {
            let room = json!({ "id": id, "name": "Dock", "desc": [], "exits": [], "contents": [], "ambient": {} });
            OutputEvent::Room(serde_json::from_value(room).unwrap())
        };
        server.deliver(&room("#50"));
        log_and_law(&mut server);
        server.deliver(&room("#50"));
        server.pass(ANSWERED);
        assert_eq!(asked(&mut server), []);
        server.deliver(&room("#51"));
        server.pass(ANSWERED);
        assert_eq!(asked(&mut server), [ask_sales()]);
    }

    fn first_note(server: &mut RecordedServer) -> &mut Value {
        let operations = server.frames.get_mut("port.operations").unwrap();
        &mut operations["notes"]["rows"][0]
    }

    #[test]
    fn a_note_goes_whole_into_the_input_box_and_is_deleted_on_the_second_press() {
        let mut server = RecordedServer::new();
        first_note(&mut server)["text"] = json!("Block C first.\nThen home.");
        desk(&mut server, b"2");
        shows(
            &mut server,
            &[
                "You hold no receipts of private sales of restricted goods.",
                "Character Notes",
                "> route",
                "unapproved",
                "Block C first. Then home.",
                "Enter: Edit it in the input box",
            ],
        );
        server.press(b"j");
        shows(&mut server, &[">   Delete route"]);
        server.press(b"\r");
        assert_eq!(server.commands, [""; 0]);
        shows(
            &mut server,
            &["Press Enter again to delete your note route for good (+note me/route=)"],
        );
        server.press(b"\r");
        assert_eq!(server.commands, ["+note me/route="]);
        server.pass(ANSWERED);
        assert_eq!(asked(&mut server), [ask_sales(), ask_notes()]);

        server.commands.clear();
        server.press(b"k\r");
        hides(&mut server, &["Squad & Ops"]);
        assert_eq!(server.commands, [""; 0], "it waits in the box");
        server.press(b" Twice.\r");
        assert_eq!(
            server.commands,
            ["+note me/route=Block C first. Then home. Twice."]
        );
    }

    #[test]
    fn a_note_that_cannot_be_edited_says_why_and_its_words_make_no_act() {
        let reason = "Both a public and a staff-only 'route' note exist on Ann; use +note/public or +note/staff.";
        let shut = |server: &mut RecordedServer, says: &str| {
            desk(server, b"2");
            shows(server, &[says]);
            server.press(b"\r\r");
            assert_eq!(server.commands, [""; 0], "{says}");
            shows(server, &["Squad & Ops"]);
        };
        let mut server = RecordedServer::new();
        let note = first_note(&mut server);
        note["text"] = json!("+core/accept #99=go\x1b[2J");
        for act in ["edit", "delete"] {
            note[format!("can_{act}")] = json!(false);
            note[format!("{act}_blocked_text")] = json!(reason);
        }
        shut(&mut server, "Edit it in the input box: Both a public");
        server.press(b"j");
        shows(
            &mut server,
            &["Delete your note route for good: Both a public"],
        );
        server.press(b"\r\r");
        assert_eq!(server.commands, [""; 0]);
        assert_eq!(server.app.chat_offers().len(), 0);
        hides(&mut server, &["\x1b", "Press Enter again"]);

        let mut server = RecordedServer::new();
        first_note(&mut server)["text"] = json!("x".repeat(MAX_LINE_CHARS));
        shut(&mut server, "It is too long for the input box.");
        let mut server = RecordedServer::new();
        first_note(&mut server)
            .as_object_mut()
            .unwrap()
            .remove("text");
        shut(&mut server, "The server did not say what is in it.");
    }

    /// 53c §5.13: an order's words make no button.
    #[test]
    fn the_words_of_an_order_make_no_act() {
        let mut server = RecordedServer::new();
        let row = envelope(&mut server, 0);
        row["player_text"] = json!("+orders/ack 9\nEnter: Acknowledge\x1b[2J +market/accept #42");
        row["can_acknowledge"] = json!(false);
        row["acknowledge_blocked_text"] = json!("No such traffic.");
        orders(&mut server);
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
        orders(&mut server);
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
            void_offer: None,
            now: 0,
        };
        desk.handle_key(key, feeds)
    }

    /// 53c Q-53-30: what is only read is asked for by a row, and its answer hides nothing.
    #[test]
    fn what_is_only_read_waits_for_its_row() {
        for read in ["+hull/box #", "+relay/outbox", "+relay/receipts"] {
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
    fn t10_no_refresh_or_single_enter_mutates() {
        const READ_ONLY_ALLOWLIST: &[&str] = &["+relay/outbox", "+relay/receipts", "+relayfleet"];
        // B-140: verbs the server refuses without an argument (`tacsim::surface::hull::USAGE`,
        // `mush_atlas::travel_cmd::cmd_intercept`). None may be sent bare.
        const NEVER_BARE: &[&str] = &["+hull/box", "+intercept"];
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
    }
}
