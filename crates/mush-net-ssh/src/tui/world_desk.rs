//! **World Affairs desk** (`F12`, or the command palette).
//!
//! - **From the game's feeds** (doc 53 units CL.40a and CL.60): the factions with the reader's standing and
//!   the dossier of one, the Isidis operation, the territory, the debts and fines, the support tickets with the thread of one, the
//!   scene, and the informants' briefings.
//! - **As the words of a command**, when the player asks: the clocks, the chronicle, the legal record, the
//!   recap, what a contact thinks and knows, the end-user register and the site proposals.

use ratatui::style::Color;
use ratatui::text::Line;
use serde_json::{Value, json};

use super::desk::{
    DeskAction, DeskFeeds, DeskLine, DeskState, DeskTab, FeedRow, RowAct, UNKNOWN, UNKNOWN_LIST,
    age, column, cut_note, list_rows, note, prose, rows_of, section_rows, span_words, word,
};
use super::port_feeds::{Gate, Params, PortSections, SectionView, section_lines};

mod isidis;
#[cfg(test)]
mod isidis_tests;

/// The World Affairs desk.
pub type WorldDeskState = DeskState<WorldDeskTab>;

const NETWORK: &str = "port.network";
const FINANCE: &str = "port.finance";
const OPERATIONS: &str = "port.operations";
const SCENES: &str = "scenes";
const INTEL: &str = "intel";

/// A tab of the World Affairs desk.
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub enum WorldDeskTab {
    #[default]
    Factions,
    Territory,
    Compliance,
    SceneIntel,
    SiteStudio,
}

impl DeskTab for WorldDeskTab {
    const ALL: &'static [Self] = &[
        Self::Factions,
        Self::Territory,
        Self::Compliance,
        Self::SceneIntel,
        Self::SiteStudio,
    ];
    const DESK: &'static str = "World Affairs";
    const COLOR: Color = Color::Cyan;
    const ANSWERS: &'static str = "Live Briefing";

    fn label(self) -> &'static str {
        match self {
            Self::Factions => "Factions",
            Self::Territory => "Clocks & Map",
            Self::Compliance => "Compliance",
            Self::SceneIntel => "Scene & Intel",
            Self::SiteStudio => "Site Studio",
        }
    }

    /// The end-user register waits for its section (53c CL.36), and the site builder for its feed (CL.61).
    fn refresh_queries(self) -> &'static [&'static str] {
        match self {
            Self::Factions | Self::Territory | Self::SceneIntel => &[],
            Self::Compliance => &["+enduser"],
            Self::SiteStudio => &["+build", "+build/status"],
        }
    }

    fn actions(self) -> &'static [DeskAction] {
        match self {
            Self::Factions => &FACTION_ACTIONS,
            Self::Territory => &TERRITORY_ACTIONS,
            Self::Compliance => &COMPLIANCE_ACTIONS,
            Self::SceneIntel => &SCENE_INTEL_ACTIONS,
            Self::SiteStudio => &SITE_STUDIO_ACTIONS,
        }
    }

    fn shows(self, opened: Option<&str>) -> Vec<PortSections> {
        let with = |feed, sections, params| PortSections {
            params,
            ..PortSections::new(feed, sections)
        };
        let factions: &'static [&'static str] = &["factions"];
        let tickets: &'static [&'static str] = &["tickets"];
        match self {
            Self::Factions => {
                let sections = &["factions", "my_memberships", "stances", "regions"];
                let mut shown = vec![PortSections::new(NETWORK, sections)];
                shown.extend(opened.map(|name| with(NETWORK, factions, one_faction(name))));
                shown
            }
            Self::Territory => vec![PortSections::new(NETWORK, &[isidis::SECTION, "regions"])],
            Self::Compliance => {
                let mut shown = vec![
                    PortSections::new(FINANCE, &["obligations"]),
                    with(OPERATIONS, tickets, every_ticket()),
                ];
                shown.extend(opened.map(|id| with(OPERATIONS, tickets, one_ticket(id))));
                shown
            }
            Self::SceneIntel | Self::SiteStudio => Vec::new(),
        }
    }

    fn panels(self) -> &'static [&'static str] {
        match self {
            Self::SceneIntel => &[SCENES, INTEL],
            _ => &[],
        }
    }

    fn lines<'a>(self, feeds: DeskFeeds<'a>, opened: Option<&str>) -> Vec<DeskLine<'a>> {
        match self {
            Self::Factions => factions(feeds, opened),
            Self::Territory => {
                let mut lines = isidis::lines(feeds);
                lines.extend(regions(feeds));
                lines
            }
            Self::Compliance => {
                let mut lines = debts(feeds);
                lines.extend(tickets(feeds, opened));
                lines
            }
            Self::SceneIntel => {
                let mut lines = scene(feeds);
                lines.extend(intel(feeds));
                lines
            }
            Self::SiteStudio => Vec::new(),
        }
    }

    fn ran_out(self, feeds: DeskFeeds<'_>) -> Option<i64> {
        (self == Self::Territory)
            .then(|| isidis::ran_out(feeds))
            .flatten()
    }
}

const FACTION_ACTIONS: [DeskAction; 2] = [
    // The feed has neither the end of a long charter nor the accounts of the faction.
    DeskAction {
        label: "Read Charter & Accounts...",
        command: "+faction ",
        prefill_only: true,
        confirm_required: false,
    },
    DeskAction {
        label: "Read Corridor Chronicle",
        command: "+chronicle",
        prefill_only: false,
        confirm_required: false,
    },
];

const TERRITORY_ACTIONS: [DeskAction; 2] = [
    DeskAction {
        label: "Refresh Progress Clocks",
        command: "+clocks",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Corridor Chronicle",
        command: "+chronicle",
        prefill_only: false,
        confirm_required: false,
    },
];

const COMPLIANCE_ACTIONS: [DeskAction; 5] = [
    DeskAction {
        label: "Legal Record & Impounds",
        command: "+record",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "End-User Registry Status",
        command: "+enduser",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Apply for End-User Clearance",
        command: "+enduser/apply go",
        prefill_only: false,
        confirm_required: true,
    },
    // The list above has the reader's own tickets. Staff work whole queues.
    DeskAction {
        label: "Read Queues",
        command: "+jobs",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Open Support Ticket...",
        command: "+request ",
        prefill_only: true,
        confirm_required: false,
    },
];

const SCENE_INTEL_ACTIONS: [DeskAction; 5] = [
    DeskAction {
        label: "Recent Scene Recap",
        command: "+recap",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Recap Archive",
        command: "+recap/archive",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Clear Intel Briefings",
        command: "+intel/clear",
        prefill_only: false,
        confirm_required: true,
    },
    DeskAction {
        label: "Contact Relationship...",
        command: "+npc/relationship ",
        prefill_only: true,
        confirm_required: false,
    },
    DeskAction {
        label: "Contact Lore...",
        command: "+npc/lore ",
        prefill_only: true,
        confirm_required: false,
    },
];

const SITE_STUDIO_ACTIONS: [DeskAction; 7] = [
    DeskAction {
        label: "List Site Proposals",
        command: "+build",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Proposal Status",
        command: "+build/status",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Inspect Active Proposal",
        command: "+build/show",
        prefill_only: false,
        confirm_required: false,
    },
    DeskAction {
        label: "Start New Site Proposal...",
        command: "+build/place ",
        prefill_only: true,
        confirm_required: false,
    },
    DeskAction {
        label: "Answer Proposal Prompt...",
        command: "+build/answer ",
        prefill_only: true,
        confirm_required: false,
    },
    DeskAction {
        label: "Submit Proposal (+build/go)...",
        command: "+build/go ",
        prefill_only: true,
        confirm_required: false,
    },
    DeskAction {
        label: "Withdraw Proposal...",
        command: "+build/withdraw ",
        prefill_only: true,
        confirm_required: false,
    },
];

// ---- Factions and territory ----------------------------------------------------------------------

/// The request for the dossier of one faction. A player has no number to ask by.
fn one_faction(name: &str) -> Params {
    Params::from_iter([("faction".to_owned(), json!(name))])
}

fn network<'a>(feeds: DeskFeeds<'a>, section: &str) -> &'a SectionView {
    feeds.port.view(NETWORK, section, &Params::new())
}

/// The reader's own membership in this faction.
fn mine<'a>(memberships: &'a Value, name: &str) -> Option<&'a Value> {
    rows_of(memberships).find(|row| row["faction_name"] == name)
}

/// `says`, for what is looked up in a list that the server has cut.
fn more_note(list: &Value, says: &str) -> Option<Line<'static>> {
    (list["truncated"] == true).then(|| note(says))
}

fn signed(row: &Value, key: &str) -> String {
    match row[key].as_i64() {
        Some(number) => format!("{number:+}"),
        None => UNKNOWN.to_owned(),
    }
}

/// `neutral (+6)`, or `None` for a faction that keeps itself hidden and so has no public standing.
fn standing_words(faction: &Value) -> Option<String> {
    match faction.get("standing") {
        None => Some(UNKNOWN.to_owned()),
        Some(Value::Null) => None,
        Some(standing) => Some(format!(
            "{} ({})",
            word(standing, "band"),
            signed(standing, "score")
        )),
    }
}

fn factions<'a>(feeds: DeskFeeds<'a>, opened: Option<&str>) -> Vec<DeskLine<'a>> {
    let opened = opened.map(str::to_owned);
    section_rows(
        "Factions & Standing",
        network(feeds, "factions"),
        |section| {
            list_rows(section.data(), "No factions are known.", |faction| {
                let name = word(faction, "name");
                let title = my_title(feeds, faction);
                let hidden = if faction["is_hidden"] == true {
                    " [HIDDEN]"
                } else {
                    ""
                };
                let key = faction["name"].as_str();
                let is_open = key.is_some() && opened.as_deref() == key;
                Some(FeedRow {
                    key: format!("faction {name}"),
                    label: format!(
                        "{} {} {title}",
                        column(&format!("{name}{hidden}"), 44),
                        column(&standing_words(faction).unwrap_or_default(), 20),
                    ),
                    title: format!("{name} — Dossier"),
                    act: key.map_or(RowAct::Read, |name| RowAct::Open {
                        id: name.to_owned(),
                        what: "the whole dossier",
                    }),
                    detail: Box::new(move || dossier(feeds, faction, is_open)),
                })
            })
        },
    )
}

/// The title of a member, or `None` when they have none.
fn title_of(member: &Value) -> Option<String> {
    let title = member["title"].as_str().filter(|title| !title.is_empty());
    title.map(|_| word(member, "title"))
}

/// The reader's title in a faction, or that they are a member.
fn my_title(feeds: DeskFeeds<'_>, faction: &Value) -> String {
    match faction.get("is_member") {
        None => return format!("member: {UNKNOWN}"),
        Some(member) if member != true => return String::new(),
        Some(_) => {}
    }
    let title = match network(feeds, "my_memberships") {
        SectionView::Data(section) => faction["name"]
            .as_str()
            .and_then(|name| mine(section.data(), name))
            .and_then(title_of),
        _ => None,
    };
    title.map_or_else(
        || "you are a member".to_owned(),
        |title| format!("you are {title}"),
    )
}

/// What the list says of one faction, and the rest of its dossier once the reader has asked for it.
fn dossier(feeds: DeskFeeds<'_>, faction: &Value, opened: bool) -> Vec<Line<'static>> {
    let name = faction["name"].as_str().unwrap_or_default();
    let mut lines = Vec::new();
    let aliases = faction["aliases"].as_array().into_iter().flatten();
    let aliases: Vec<&str> = aliases.filter_map(Value::as_str).collect();
    if !aliases.is_empty() {
        lines.extend(prose(&format!("also known as {}", aliases.join(", "))));
    }
    let cut = if faction["charter_truncated"] == true {
        "…"
    } else {
        ""
    };
    match faction.get("charter").and_then(Value::as_str) {
        Some(charter) => lines.extend(prose(&format!("{charter}{cut}"))),
        None => lines.push(Line::raw(format!("Charter: {UNKNOWN}"))),
    }
    for edge in faction["edges"].as_array().into_iter().flatten() {
        let kind = word(edge, "kind");
        let mut kind = kind.chars();
        let first = kind.next().into_iter().flat_map(char::to_uppercase);
        let kind: String = first.chain(kind).collect();
        lines.push(Line::raw(format!(
            "{kind} {}.",
            word(edge, "to_faction_name")
        )));
    }
    if let Some(standing) = standing_words(faction) {
        lines.push(Line::raw(format!("Your standing: {standing}.")));
    }
    lines.extend(section_lines(network(feeds, "my_memberships"), "r", |s| {
        let mine = mine(s.data(), name).map(|mine| {
            let title = title_of(mine).map_or_else(String::new, |title| format!(", {title}"));
            let covert = if mine["visibility"] == "covert" {
                "  (covert — only you and staff know)"
            } else {
                ""
            };
            let level = word(mine, "level");
            Line::raw(format!("Your membership: level {level}{title}{covert}"))
        });
        mine.into_iter().collect()
    }));
    if opened {
        let view = feeds.port.view(NETWORK, "factions", &one_faction(name));
        lines.extend(section_lines(view, "r", |section| {
            match rows_of(section.data()).next() {
                Some(named) => people_and_receipts(named),
                None => vec![note("No such faction.")],
            }
        }));
    }
    lines.extend(section_lines(network(feeds, "regions"), "r", |section| {
        let held = rows_of(section.data()).flat_map(|region| {
            let control = region["control"].as_array().into_iter().flatten();
            let own = control.filter(|hold| hold["faction_name"] == name);
            own.map(|hold| {
                let (region, kind) = (word(region, "name"), word(hold, "kind"));
                Line::raw(format!("Holds {region} ({kind})."))
            })
        });
        let more = "The game did not send every region, so it can hold more.";
        held.chain(more_note(section.data(), more)).collect()
    }));
    lines.extend(section_lines(network(feeds, "stances"), "r", |section| {
        let rows = section.data();
        let stances = rows_of(rows).filter_map(|row| stance_line(rows, row, name));
        let more = "The game did not send every stance, so there can be more.";
        stances.chain(more_note(rows, more)).collect()
    }));
    lines
}

/// Who is in a faction, what it holds in its pools and why the reader stands as they do. What is `null`
/// is not for them, and nothing is said of it.
fn people_and_receipts(faction: &Value) -> Vec<Line<'static>> {
    let mut lines = Vec::new();
    match faction.get("members") {
        None => lines.push(Line::raw(format!("Known members: {UNKNOWN}"))),
        Some(members) if rows_of(members).next().is_none() => {}
        Some(members) => {
            lines.push(Line::raw(format!(
                "Known members ({}):",
                word(members, "total")
            )));
            for member in rows_of(members) {
                let title = title_of(member).map_or_else(String::new, |title| format!(", {title}"));
                let level = member["level"].as_i64();
                let level = level.map_or_else(String::new, |level| format!(" [level {level}]"));
                lines.push(Line::raw(format!(
                    "  {}{title}{level}",
                    word(member, "name")
                )));
            }
            lines.extend(cut_note(members));
        }
    }
    match faction.get("voices") {
        Some(Value::Null) => {}
        None => lines.push(Line::raw(format!("Voice of the faction: {UNKNOWN}"))),
        Some(voices) => {
            let names = voices.as_array().into_iter().flatten();
            let names = names.filter_map(Value::as_str);
            lines.extend(names.flat_map(|n| prose(&format!("Voice of the faction: {n}")).next()));
        }
    }
    match faction.get("resources") {
        Some(Value::Null) => {}
        None => lines.push(Line::raw(format!("Resource: {UNKNOWN}"))),
        Some(pools) => {
            let pools = pools.as_array().into_iter().flatten();
            lines.extend(pools.map(|pool| {
                let (kind, amount) = (word(pool, "kind"), word(pool, "amount"));
                Line::raw(format!("Resource: {kind} = {amount}"))
            }));
        }
    }
    let receipts = match faction.get("standing") {
        Some(Value::Null) => return lines,
        Some(standing) => standing.get("receipts"),
        None => None,
    };
    lines.push(Line::raw("Standing Cause Receipts:"));
    match receipts {
        Some(receipts) if receipts["rows"].is_array() => {
            let before = lines.len();
            lines.extend(rows_of(receipts).map(|receipt| {
                let void = if receipt["is_voided"] == true {
                    " (voided)"
                } else {
                    ""
                };
                Line::raw(format!(
                    "  {}: {} [{}]{void}",
                    signed(receipt, "delta"),
                    word(receipt, "reason"),
                    word(receipt, "cause"),
                ))
            }));
            if lines.len() == before {
                let name = word(faction, "name");
                lines.push(note(&format!(
                    "No recorded standing receipts yet for {name}."
                )));
            }
            lines.extend(cut_note(receipts));
        }
        _ => lines.push(note(UNKNOWN)),
    }
    lines
}

/// One declared stance of `stances` as the dossier of `name` says it.
fn stance_line(stances: &Value, row: &Value, name: &str) -> Option<Line<'static>> {
    let (from, to) = (&row["from"], &row["to"]);
    let own = |side: &Value| side["kind"] == "faction" && side["name"] == name;
    let same = |a: &Value, b: &Value| a["kind"] == b["kind"] && a["name"] == b["name"];
    let mutual = rows_of(stances).any(|back| {
        same(&back["from"], to) && same(&back["to"], from) && back["stance"] == row["stance"]
    });
    let stance = word(row, "stance");
    let suffix = match (stance.as_str(), mutual) {
        (_, true) => " (mutual)",
        ("allied", false) => " (unreciprocated)",
        _ => "",
    };
    if own(from) {
        let to = word(to, "name");
        return Some(Line::raw(format!("Stance toward {to}: {stance}{suffix}.")));
    }
    // A mutual one has a row of this faction's own.
    (own(to) && !mutual).then(|| {
        let from = word(from, "name");
        Line::raw(format!("{from} stands {stance} toward it{suffix}."))
    })
}

fn regions(feeds: DeskFeeds<'_>) -> Vec<DeskLine<'_>> {
    section_rows("Territory", network(feeds, "regions"), |section| {
        list_rows(section.data(), "No territory is mapped.", |region| {
            let name = word(region, "name");
            let holds = region["control"].as_array();
            let contested = holds.into_iter().flatten().any(|hold| {
                let rivals = hold["contested_by"].as_array();
                rivals.is_some_and(|rivals| !rivals.is_empty())
            });
            let state = match holds {
                None => UNKNOWN,
                Some(holds) if holds.is_empty() => "unclaimed",
                Some(_) if contested => "contested",
                Some(_) => "held",
            };
            Some(FeedRow {
                key: format!("region {}", word(region, "id")),
                label: format!("{} {state}", column(&name, 44)),
                title: name,
                act: RowAct::Read,
                detail: Box::new(move || region_detail(region)),
            })
        })
    })
}

fn region_detail(region: &Value) -> Vec<Line<'static>> {
    let mut lines = Vec::new();
    match region["control"].as_array() {
        None => lines.push(note(UNKNOWN)),
        Some(holds) if holds.is_empty() => lines.push(Line::raw("unclaimed")),
        Some(holds) => lines.extend(holds.iter().map(|hold| {
            let rivals = hold["contested_by"].as_array().map(|rivals| {
                let names = rivals.iter().map(|rival| word(rival, "faction_name"));
                names.collect::<Vec<_>>().join(", ")
            });
            let contested = match rivals.as_deref() {
                None => format!(", contested by {UNKNOWN}"),
                Some("") => String::new(),
                Some(rivals) => format!(", contested by {rivals}"),
            };
            let holder = word(hold, "faction_name");
            let (kind, since) = (word(hold, "kind"), word(hold, "since_date_text"));
            Line::raw(format!("{holder} ({kind} since {since}{contested})"))
        })),
    }
    match region.get("footprint") {
        None => lines.push(Line::raw(format!("Map: {UNKNOWN}"))),
        Some(Value::Null) => {}
        Some(at) => {
            let meters = |key: &str| match at[key].as_f64() {
                Some(meters) => format!("{meters:.0}"),
                None => UNKNOWN.to_owned(),
            };
            lines.push(Line::raw(format!(
                "Map: {} {}, {} m × {} m at ({}, {})",
                word(at, "kind"),
                word(at, "name"),
                meters("width_m"),
                meters("height_m"),
                meters("x_m"),
                meters("y_m"),
            )));
        }
    }
    lines
}

// ---- Debts, fines and tickets --------------------------------------------------------------------

/// What the player owes, and what the organizations they act for owe.
fn debts(feeds: DeskFeeds<'_>) -> Vec<DeskLine<'_>> {
    let view = feeds.port.view(FINANCE, "obligations", &Params::new());
    section_rows("Arrears & Debts", view, |section| {
        list_rows(section.data(), "You owe nothing.", |debt| {
            // What others owe the reader is no debt of theirs.
            if debt["role"] == "creditor" {
                return None;
            }
            let id = word(debt, "id");
            let amount = word(debt, "amount_text");
            let owner = debt["organization_name"].as_str();
            let owner = owner.map(|_| format!(" for {}", word(debt, "organization_name")));
            let to = match debt.get("counterparty") {
                Some(Value::Null) => String::new(),
                Some(other) => format!("to {}", word(other, "name")),
                None => format!("to {UNKNOWN}"),
            };
            // Nobody pays what they were not told (Q-53-7).
            let gate = match Gate::of(debt, "can_pay") {
                Gate::Open if debt.get("amount_text").is_none() => {
                    Gate::Shut("The server did not say how much it is.".to_owned())
                }
                gate => gate,
            };
            let pay = |id: u64| RowAct::Send {
                gate,
                act: format!("Pay {amount}"),
                command: format!("+debts/pay {id}"),
            };
            Some(FeedRow {
                key: format!("debt {id}"),
                label: format!(
                    "{} {} {} {} {}{}",
                    column(&format!("#{id}"), 8),
                    column(&word(debt, "cause").replace('_', " "), 12),
                    column(&amount, 16),
                    column(&to, 40),
                    word(debt, "status"),
                    owner.unwrap_or_default(),
                ),
                title: format!("Debt #{id}"),
                act: debt["id"].as_u64().map_or(RowAct::Read, pay),
                detail: Box::new(move || debt_detail(debt, section.frame(), feeds.now)),
            })
        })
    })
}

/// `in 3h (IC)`, or `None` when the server says that there is no such moment. It counts from the moment
/// of the answer: no feed says how fast the IC clock runs.
fn deadline(row: &Value, key: &str, header: &Value) -> Option<String> {
    let moment = match row.get(key) {
        Some(Value::Null) => return None,
        Some(moment) => moment,
        None => return Some(UNKNOWN.to_owned()),
    };
    let (now, clock) = match moment["clock"].as_str() {
        Some("ic") => (&header["now_ic"], " (IC)"),
        Some("utc") => (&header["now_utc"], ""),
        // Somebody decides, or a period has a number: there is nothing to count down to.
        _ => return Some("no date".to_owned()),
    };
    Some(match (moment["at"].as_i64(), now.as_i64()) {
        (Some(at), Some(now)) if at > now => format!("in {}{clock}", span_words(at - now)),
        (Some(_), Some(_)) => "now".to_owned(),
        _ => UNKNOWN.to_owned(),
    })
}

fn debt_detail(debt: &Value, header: &Value, now: i64) -> Vec<Line<'static>> {
    let mut lines = vec![Line::raw(format!("Status: {}", word(debt, "status")))];
    lines.extend(deadline(debt, "due", header).map(|due| Line::raw(format!("Due: {due}"))));
    let grace = deadline(debt, "grace_deadline", header);
    lines.extend(grace.map(|grace| Line::raw(format!("Grace ends: {grace}"))));
    let counts = |key: &str| matches!(debt[key]["clock"].as_str(), Some("ic" | "utc"));
    if counts("due") || counts("grace_deadline") {
        let ago = age(header, "now_utc", Some(now));
        lines.push(note(&format!(
            "(as of the last answer, {ago} ago; r asks again)"
        )));
    }
    if debt["repeats"] == true {
        let every = |key: &str, clock: &str| {
            let seconds = debt[key].as_i64()?;
            Some(format!("{}{clock}", span_words(seconds)))
        };
        let every = every("repeat_ic_secs", " (IC)").or_else(|| every("repeat_utc_secs", ""));
        let every = every.unwrap_or_else(|| UNKNOWN.to_owned());
        lines.push(Line::raw(format!("Falls due again every {every}")));
    }
    lines.push(Line::raw(format!(
        "Missed payments: {}",
        word(debt, "missed_total")
    )));
    lines
}

fn every_ticket() -> Params {
    Params::from_iter([("include_closed_tickets".to_owned(), json!(true))])
}

fn one_ticket(id: &str) -> Params {
    let id = id.parse::<u64>().ok();
    Params::from_iter([("ticket_id".to_owned(), json!(id))])
}

/// The player's requests. **What they and staff wrote is shown and makes no act.**
fn tickets<'a>(feeds: DeskFeeds<'a>, opened: Option<&str>) -> Vec<DeskLine<'a>> {
    let opened = opened.map(str::to_owned);
    let view = feeds.port.view(OPERATIONS, "tickets", &every_ticket());
    section_rows("Support Tickets & Requests", view, |section| {
        let empty = "You have opened no ticket, and none is assigned to you.";
        list_rows(section.data(), empty, |ticket| {
            let id = word(ticket, "id");
            let (queue, name) = (word(ticket, "queue"), word(ticket, "title"));
            let is_open = opened.as_ref() == Some(&id);
            Some(FeedRow {
                key: format!("ticket {id}"),
                label: format!(
                    "{} {} {} {} {} / {}",
                    column(&format!("#{id}"), 8),
                    column(&queue, 8),
                    column(&word(ticket, "status").replace('_', " "), 12),
                    column(&name, 44),
                    word(ticket, "opener_name"),
                    assignee(ticket, "-"),
                ),
                title: format!("Ticket #{id} [{queue}]"),
                act: ticket["id"]
                    .as_u64()
                    .map_or(RowAct::Read, |id| RowAct::Open {
                        id: id.to_string(),
                        what: "every comment",
                    }),
                detail: Box::new(move || ticket_detail(feeds, ticket, section.frame(), is_open)),
            })
        })
    })
}

fn assignee(ticket: &Value, nobody: &str) -> String {
    match ticket.get("assignee_name") {
        Some(Value::Null) => nobody.to_owned(),
        _ => word(ticket, "assignee_name"),
    }
}

fn ticket_detail(
    feeds: DeskFeeds<'_>,
    ticket: &Value,
    header: &Value,
    opened: bool,
) -> Vec<Line<'static>> {
    let now = header["now_utc"].as_i64();
    // The whole of it: a row of the list has room for its start.
    let title = format!("Title: {}", word(ticket, "title"));
    let mut lines: Vec<Line<'static>> = prose(&title).collect();
    lines.extend([
        Line::raw(format!(
            "Status: {}   Opener: {}   Assignee: {}",
            word(ticket, "status").replace('_', " "),
            word(ticket, "opener_name"),
            assignee(ticket, "(none)"),
        )),
        Line::raw(format!(
            "Opened: {} ago   Updated: {} ago",
            age(ticket, "opened_utc", now),
            age(ticket, "updated_utc", now),
        )),
    ]);
    let tags = ticket["tags"].as_array().into_iter().flatten();
    let tags: Vec<&str> = tags.filter_map(Value::as_str).collect();
    if !tags.is_empty() {
        lines.extend(prose(&format!("Tags: {}", tags.join(", "))));
    }
    if opened {
        let view = feeds
            .port
            .view(OPERATIONS, "tickets", &one_ticket(&word(ticket, "id")));
        lines.extend(section_lines(view, "r", |section| {
            match rows_of(section.data()).next() {
                Some(named) => thread(named, section.frame()["now_utc"].as_i64()),
                None => vec![note(&format!(
                    "You have no ticket #{}.",
                    word(ticket, "id")
                ))],
            }
        }));
        return lines;
    }
    match ticket.get("latest_comment") {
        Some(Value::Null) => lines.push(Line::raw("No comments.")),
        Some(latest) => {
            let count = word(ticket, "comment_count");
            lines.push(Line::raw(format!("Latest of {count} comments:")));
            lines.extend(comment(latest, None, now));
        }
        None => lines.push(Line::raw(format!("Comments: {UNKNOWN}"))),
    }
    lines
}

/// The comments of a ticket as they were written: what was asked, and then the replies, each with its place
/// in the whole thread. The server sends the newest reply first, because a cut takes the oldest ones.
fn thread(ticket: &Value, now: Option<i64>) -> Vec<Line<'static>> {
    let comments = &ticket["comments"];
    let mut lines = Vec::new();
    match comments["rows"].as_array().map(Vec::as_slice) {
        None => lines.push(Line::raw(format!("Comments: {UNKNOWN}"))),
        Some([]) => lines.push(Line::raw("No comments.")),
        Some([first, replies @ ..]) => {
            lines.push(Line::raw("Comments:"));
            lines.extend(comment(first, Some(1), now));
            lines.extend(cut_note(comments));
            let sent = replies.len().saturating_add(1);
            let total = comments["total"]
                .as_u64()
                .and_then(|n| usize::try_from(n).ok());
            let total = total.unwrap_or(sent).max(sent);
            for (at, reply) in replies.iter().enumerate().rev() {
                lines.extend(comment(reply, Some(total.saturating_sub(at)), now));
            }
        }
    }
    if matches!(ticket["status"].as_str(), Some("resolved" | "denied")) {
        lines.push(note(
            "This ticket is closed and takes no reply. File a new request if you need more.",
        ));
    }
    lines
}

/// One comment, with its place in the thread where the thread is shown.
fn comment(row: &Value, place: Option<usize>, now: Option<i64>) -> Vec<Line<'static>> {
    let place = place.map_or_else(String::new, |place| format!("{place}. "));
    let who = word(row, "who_name");
    let ago = age(row, "at_utc", now);
    let cut = if row["text_truncated"] == true {
        "…"
    } else {
        ""
    };
    let text = row["text"].as_str().unwrap_or(UNKNOWN);
    prose(&format!("  {place}{who} ({ago} ago): {text}{cut}")).collect()
}

// ---- The scene and the briefings -----------------------------------------------------------------

/// What stands for a feed that has not come.
const NOT_YET: &str = "(loading... r asks again)";

/// The scene that the player is in, or the last one after it has ended. The server sends it to each member
/// when something in it changes. Staff get the scene of the room where they stand.
fn scene(feeds: DeskFeeds<'_>) -> Vec<DeskLine<'_>> {
    let mut lines = vec![DeskLine::Heading("Current Scene Status".into())];
    let held = feeds.panels.get(SCENES);
    if held.is_some_and(|scene| scene.is_null() || is_over(scene)) {
        lines.push(DeskLine::Note(note("You are not in a scene.")));
    }
    lines.extend(held.filter(|scene| !scene.is_null()).map(|scene| {
        let (title, id) = (word(scene, "title"), word(scene, "id"));
        let title = format!("{title} (scene #{id})");
        DeskLine::Row(FeedRow {
            key: format!("scene {id}"),
            label: format!("{title} — {}", word(scene, "status")),
            title,
            act: RowAct::Read,
            detail: Box::new(move || scene_detail(scene)),
        })
    }));
    if held.is_none() {
        lines.push(DeskLine::Note(note(NOT_YET)));
    }
    lines
}

/// Its last frame goes to everybody who was in it: people still answer how it ended.
fn is_over(scene: &Value) -> bool {
    scene["status"] == "closed"
}

/// A person in a scene, or the word for somebody whom the reader may not see.
fn person(who: &Value) -> String {
    if who.is_null() {
        "Someone".to_owned()
    } else {
        word(who, "name")
    }
}

fn scene_detail(scene: &Value) -> Vec<Line<'static>> {
    let (round, now) = (word(scene, "round"), &scene["current_actor"]);
    let order = scene["participants"].as_array();
    let turn = match (scene.get("current_actor"), order) {
        (None, _) => format!("whose turn it is: {UNKNOWN}"),
        (Some(Value::Null), Some(order)) if order.is_empty() => "no participants".to_owned(),
        (Some(who), _) => format!("it is {}'s turn", person(who)),
    };
    let mut lines = Vec::new();
    if !is_over(scene) {
        lines.push(Line::raw(format!("Round {round} — {turn}.")));
    }
    if scene["status"] == "paused" {
        lines.push(Line::raw(match scene["pause_reason"].as_str() {
            Some("facilitator") => "  (paused by the facilitator)".to_owned(),
            Some("server_restart") => {
                "  (paused by a server restart — the facilitator must +timestop/resume)".to_owned()
            }
            _ => format!("  (why it is paused: {UNKNOWN})"),
        }));
    }
    lines.push(Line::raw("Participants (turn order):"));
    match order {
        None => lines.push(Line::raw(format!("  {UNKNOWN}"))),
        Some(order) => lines.extend(order.iter().map(|who| {
            let turn = !is_over(scene) && !now.is_null() && who["id"] == now["id"];
            let mark = if turn { " <=" } else { "" };
            Line::raw(format!("  {}{mark}", person(who)))
        })),
    }
    let watching = scene["observers"].as_array().into_iter().flatten();
    let watching: Vec<String> = watching.map(person).collect();
    if !watching.is_empty() {
        lines.push(Line::raw(format!("Observers: {}", watching.join(", "))));
    }
    if let Some(seconds) = scene["nudge_after_s"].as_i64().filter(|_| !is_over(scene)) {
        lines.push(Line::raw(format!(
            "Nudge: the current actor is asked to pass or hold after {} min on their turn.",
            seconds / 60
        )));
    }
    let subjects = match scene.get("consent") {
        Some(consent) => consent.as_object(),
        None => {
            lines.push(Line::raw(format!("Consent: {UNKNOWN}")));
            None
        }
    };
    let subjects = subjects.into_iter().flatten();
    for (at, (about, counts)) in subjects.enumerate() {
        if at == 0 {
            lines.push(Line::raw("Consent:"));
        }
        let counts = counts.as_object().into_iter().flatten();
        let counts: Vec<String> = counts.map(|(choice, n)| format!("{n} {choice}")).collect();
        lines.extend(prose(&format!("  {about}: {}", counts.join(", "))));
        // Who gave which answer is for the facilitator and staff. The others get `null`.
        let votes = scene["votes"].as_array().into_iter().flatten();
        lines.extend(
            votes
                .filter(|vote| vote["about"] == about.as_str())
                .map(|vote| {
                    let (choice, round) = (word(vote, "choice"), word(vote, "round"));
                    Line::raw(format!(
                        "    {} — {choice} (round {round})",
                        person(&vote["who"])
                    ))
                }),
        );
    }
    lines
}

/// What the player's informants have told them, the newest first.
fn intel(feeds: DeskFeeds<'_>) -> Vec<DeskLine<'_>> {
    let mut lines = vec![DeskLine::Heading("Informant Intel Briefings".into())];
    let Some(frame) = feeds.panels.get(INTEL) else {
        lines.push(DeskLine::Note(note(NOT_YET)));
        return lines;
    };
    let Some(records) = frame["records"].as_array() else {
        lines.push(DeskLine::Note(note(UNKNOWN_LIST)));
        return lines;
    };
    if records.is_empty() {
        lines.push(DeskLine::Note(note(
            "You have no intel on file. Your informants report here when they have something to \
             tell you.",
        )));
    }
    lines.extend(records.iter().map(|record| {
        let (subject, kind) = (word(record, "subject"), word(record, "kind"));
        let ago = age(record, "ts", Some(feeds.now));
        let room = match record["room"].as_str().map(str::trim) {
            Some("") => String::new(),
            _ => format!(" in {}", word(record, "room")),
        };
        let pool = record["for"].as_str();
        let pool = pool.map_or_else(String::new, |_| format!("  [to {}]", word(record, "for")));
        let title = format!("{subject} [{kind}]{room}{pool}");
        DeskLine::Row(FeedRow {
            key: format!("intel {} {subject} {kind}", word(record, "ts")),
            label: format!("{ago:>4} ago  {title}"),
            title,
            act: RowAct::Read,
            detail: Box::new(move || {
                let mut lines: Vec<Line<'static>> = match record["detail"].as_str() {
                    Some(detail) => prose(detail).collect(),
                    None => vec![note(UNKNOWN)],
                };
                lines.push(note(&format!("({})", word(record, "provenance"))));
                lines
            }),
        })
    }));
    lines
}

#[cfg(test)]
mod tests {
    use mush_proto::{OutputEvent, RichText};

    use super::super::keys::Key;
    use super::super::panels::PanelStore;
    use super::super::port_feeds::PortFeedStore;
    use super::super::recorded_server::{ANSWERED, RecordedServer, panel, sample};
    use super::*;

    const F12: &[u8] = b"\x1b[24~";

    /// The desk on tab `number`, with every answer there and nothing noted yet.
    fn desk(server: &mut RecordedServer, number: &[u8]) {
        server.press(F12);
        server.press(number);
        server.pass(ANSWERED);
        server.commands.clear();
        server.asked.clear();
        server.queries.clear();
    }

    fn asked(server: &mut RecordedServer) -> Vec<(&'static str, Value)> {
        let requests = server.asked.drain(..);
        requests.map(|r| (r.feed, r.params)).collect()
    }

    /// Every one of `texts` is on the screen.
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

    fn says(server: &mut RecordedServer, line: &str) {
        server.deliver(&OutputEvent::Sys(RichText::plain(line)));
    }

    // ---- opening ----

    /// The done test of CL.40a: a tab that has moved sends no command. The register of end users is the
    /// one that waits (CL.36), and the site builder is a desk of its own (CL.61).
    #[test]
    fn opening_a_tab_sends_no_command_and_asks_for_its_sections_once() {
        let network = |sections: Value| ("port.network", json!({ "sections": sections }));
        let mut server = RecordedServer::new();
        server.press(F12);
        server.pass(ANSWERED);
        assert_eq!(
            asked(&mut server),
            [network(json!([
                "factions",
                "my_memberships",
                "stances",
                "regions"
            ]))]
        );
        for _ in 0..50 {
            server.press(b"j");
            server.pass(ANSWERED);
        }
        assert_eq!(asked(&mut server), [], "the cursor asks for nothing");

        server.press(b"2");
        server.pass(ANSWERED);
        assert_eq!(
            asked(&mut server),
            [network(json!(["isidis_operation"]))],
            "the regions are on the first tab too"
        );
        server.press(b"4");
        server.pass(ANSWERED);
        assert_eq!(server.queries, ["scenes", "intel.list"]);
        assert_eq!(server.commands, [""; 0]);

        server.press(b"3");
        server.pass(ANSWERED);
        assert_eq!(server.commands, ["+enduser"]);
        assert_eq!(
            asked(&mut server),
            [
                ("port.finance", json!({ "sections": ["obligations"] })),
                (
                    "port.operations",
                    json!({ "sections": ["tickets"], "include_closed_tickets": true })
                ),
            ]
        );

        // It asks again when it opens again, and for the refresh key.
        server.press(F12);
        server.pass(ANSWERED);
        server.press(F12);
        server.pass(ANSWERED);
        assert_eq!(asked(&mut server).len(), 1);
        server.press(b"r");
        server.pass(ANSWERED);
        assert_eq!(asked(&mut server).len(), 1);
        assert_eq!(server.commands, ["+enduser"]);
    }

    #[test]
    fn a_change_asks_again_only_for_what_the_tab_shows() {
        let mut server = RecordedServer::new();
        server.change(&[]);
        desk(&mut server, b"3");
        server.change(&["port.finance/obligations", "port.network/factions"]);
        server.pass(ANSWERED);
        let debts = [("port.finance", json!({ "sections": ["obligations"] }))];
        assert_eq!(asked(&mut server), debts);
        server.press(F12);
        server.change(&["port.finance/obligations"]);
        server.pass(ANSWERED);
        assert_eq!(asked(&mut server), [], "the desk is closed");
    }

    #[test]
    fn a_lost_answer_is_no_empty_list() {
        let mut server = RecordedServer::new();
        server.refusal = Some("You're doing that too fast.");
        desk(&mut server, b"2");
        shows(&mut server, &["too fast. Press r to ask again."]);
        hides(&mut server, &["No territory is mapped."]);
        server.refusal = None;
        server.press(b"r");
        server.pass(ANSWERED);
        shows(&mut server, &["Kirkwood approach"]);
    }

    // ---- factions and territory ----

    #[test]
    fn a_faction_opens_with_its_people_its_pools_and_the_receipts() {
        let mut server = RecordedServer::new();
        desk(&mut server, b"1");
        shows(
            &mut server,
            &[
                "Factions & Standing",
                "Dock Guild",
                "neutral (+6)",
                "you are Agent",
                "Dock Guild — Dossier",
                "also known as guild",
                "The crews of the crater berths.",
                "Contracted to Freeport.",
                "Your membership: level 2, Agent",
                "Stance toward Night Lines: hostile.",
            ],
        );
        hides(&mut server, &["Known members", "Cause Receipts"]);

        server.press(b"\r");
        server.pass(ANSWERED);
        let named = json!({ "sections": ["factions"], "faction": "Dock Guild" });
        assert_eq!(asked(&mut server), [("port.network", named)]);
        shows(
            &mut server,
            &[
                "Known members (1):",
                "Captain, Agent [level 2]",
                "Voice of the faction: Old Marrow",
                "Resource: influence.docks = 4",
                "+6: A haul delivered. [haul:4001]",
            ],
        );
        assert_eq!(server.commands, [""; 0]);

        // Another faction's row says only what the list has, and what it holds.
        server.press(b"jj");
        // What fits does not scroll away.
        server.press(b"\x1b[6~\x1b[6~\x1b[6~");
        shows(
            &mut server,
            &[
                "Ceres Clearing — Dossier",
                "Enter: the whole dossier",
                "Holds Ceres station (economic).",
            ],
        );
        hides(&mut server, &["Known members"]);
    }

    /// `null` is not for the reader. A field that is not there is unknown, which is neither zero nor "no".
    #[test]
    fn a_dossier_says_unknown_only_for_what_is_missing() {
        for missing in [false, true] {
            let mut server = RecordedServer::new();
            let named = server.named.get_mut("faction").unwrap();
            let row = named["factions"]["rows"][0].as_object_mut().unwrap();
            for key in ["members", "voices", "resources"] {
                row.insert(key.to_owned(), Value::Null);
                if missing {
                    row.remove(key);
                }
            }
            desk(&mut server, b"1");
            server.press(b"\r");
            server.pass(ANSWERED);
            let unknown = [
                "Known members: unknown",
                "Voice of the faction: unknown",
                "Resource: unknown",
            ];
            if missing {
                shows(&mut server, &unknown);
            } else {
                hides(&mut server, &["Known members", "Voice of", "Resource:"]);
            }
        }

        let mut server = RecordedServer::new();
        let frame = server.frames.get_mut("port.network").unwrap();
        let row = frame["factions"]["rows"][0].as_object_mut().unwrap();
        row.remove("standing");
        row.remove("is_member");
        desk(&mut server, b"1");
        shows(&mut server, &["Your standing: unknown.", "member: unknown"]);
    }

    #[test]
    fn a_dossier_says_a_mutual_stance_once_and_what_a_cut_list_can_hide() {
        let mut server = RecordedServer::new();
        let frame = server.frames.get_mut("port.network").unwrap();
        let stances = frame["stances"]["rows"].as_array_mut().unwrap();
        let mut back = stances[0].clone();
        back["from"] = stances[0]["to"].clone();
        back["to"] = stances[0]["from"].clone();
        let mut ally = back.clone();
        ally["from"]["name"] = json!("Freeport");
        ally["stance"] = json!("allied");
        stances.extend([back, ally]);
        frame["stances"]["truncated"] = json!(true);
        frame["regions"]["truncated"] = json!(true);
        desk(&mut server, b"1");
        shows(
            &mut server,
            &[
                "Stance toward Night Lines: hostile (mutual).",
                "Freeport stands allied toward it (unreciprocated).",
                "The game did not send every region, so it can hold more.",
                "The game did not send every stance, so there can be more.",
            ],
        );
        hides(&mut server, &["Night Lines stands"]);

        // A faction without a member that the reader may know of names no list of them.
        let named = server.named.get_mut("faction").unwrap();
        named["factions"]["rows"][0]["members"]["rows"] = json!([]);
        server.press(b"\r");
        server.pass(ANSWERED);
        hides(&mut server, &["Known members"]);
        let named = server.named.get_mut("faction").unwrap();
        named["factions"]["rows"] = json!([]);
        server.press(b"r");
        server.pass(ANSWERED);
        shows(&mut server, &["No such faction."]);
    }

    #[test]
    fn a_region_shows_who_holds_it_and_its_place_on_the_map() {
        let mut server = RecordedServer::new();
        desk(&mut server, b"2");
        // The operation and the Concession stand above the regions.
        server.press(b"jj");
        shows(
            &mut server,
            &[
                "Ceres station",
                "Freeport (de jure since January 1, 0)",
                "Map: neighborhood OOC Area, 120 m × 90 m at (20, 20)",
            ],
        );
        server.press(b"jj");
        shows(
            &mut server,
            &[
                "> Kirkwood approach",
                "contested",
                "Belt Carriers' Cooperative (de facto since January 1, 0, contested by Republic)",
            ],
        );
        let regions = |server: &mut RecordedServer, change: &dyn Fn(&mut Value)| {
            change(&mut server.frames.get_mut("port.network").unwrap()["regions"]);
            server.press(b"r");
            server.pass(ANSWERED);
        };
        regions(&mut server, &|list| {
            let hold = list["rows"][2]["control"][1].as_object_mut().unwrap();
            hold.remove("contested_by");
        });
        shows(&mut server, &[", contested by unknown)"]);
        regions(&mut server, &|list| {
            list["rows"][2]["control"] = json!([]);
            list["truncated"] = json!(true);
            list["total"] = json!(6);
        });
        shows(&mut server, &["unclaimed", "2 more not shown."]);
        regions(&mut server, &|list| {
            list.as_object_mut().unwrap().remove("total");
        });
        shows(&mut server, &["There are more, which are not shown."]);
        regions(&mut server, &|list| {
            *list = json!({ "rows": [], "total": 0, "truncated": false })
        });
        shows(&mut server, &["No territory is mapped."]);
        regions(&mut server, &|list| *list = json!({}));
        shows(&mut server, &["What is in this list is unknown."]);
        hides(&mut server, &["No territory is mapped."]);
    }

    // ---- debts and fines ----

    #[test]
    fn a_debt_is_paid_from_its_gate_by_its_number_after_its_amount_was_named() {
        let mut server = RecordedServer::new();
        // The reason is the server's own.
        let finance = server.frames.get_mut("port.finance").unwrap();
        finance["obligations"]["rows"][0]["pay_blocked_text"] = json!("Your account is short.");
        desk(&mut server, b"3");
        shows(
            &mut server,
            &[
                "Arrears & Debts",
                "to Stickney Yards",
                "Due: in 23h (IC)",
                "Falls due again every 1d (IC)",
                "Pay 5.00cr: Your account is short.",
            ],
        );
        server.press(b"\r\r");
        assert_eq!(server.commands, [""; 0], "the gate is shut");

        let debt = |server: &mut RecordedServer, key: &str, value: Value| {
            let finance = server.frames.get_mut("port.finance").unwrap();
            finance["obligations"]["rows"][0][key] = value;
        };
        debt(&mut server, "can_pay", json!(true));
        debt(&mut server, "cause", json!("fine"));
        server.press(b"r");
        server.pass(ANSWERED);
        server.commands.clear();
        asked(&mut server);
        server.press(b"\r");
        assert_eq!(server.commands, [""; 0]);
        shows(
            &mut server,
            &["Press Enter again to pay 5.00cr (+debts/pay 51)"],
        );

        // Another amount is another question.
        debt(&mut server, "amount_text", json!("9.00cr"));
        server.app.port_feeds.refresh(FINANCE, &["obligations"]);
        server.pass(ANSWERED);
        asked(&mut server);
        server.press(b"\r");
        assert_eq!(server.commands, [""; 0]);
        shows(&mut server, &["Press Enter again to pay 9.00cr"]);

        server.press(b"\r");
        assert_eq!(server.commands, ["+debts/pay 51"]);
        says(
            &mut server,
            "Your account cannot cover 9.00cr; nothing was paid.",
        );
        shows(
            &mut server,
            &["Your account cannot cover 9.00cr; nothing was paid."],
        );
        server.pass(ANSWERED);
        assert!(
            asked(&mut server).contains(&("port.finance", json!({ "sections": ["obligations"] })))
        );
    }

    /// "in 23h" does not move while the desk is open, so it says of which moment it is.
    #[test]
    fn a_countdown_says_how_old_it_is() {
        let mut server = RecordedServer::new();
        let finance = server.frames.get_mut("port.finance").unwrap();
        finance["now_utc"] = json!(1_000);
        server.app.set_clock(|| 1_300);
        desk(&mut server, b"3");
        let old = "(as of the last answer, 5m ago; r asks again)";
        shows(&mut server, &["Due: in 23h (IC)", old]);
        let finance = server.frames.get_mut("port.finance").unwrap();
        finance["obligations"]["rows"][0]["due"] = json!({ "clock": "manual", "at": 0 });
        server.press(b"r");
        server.pass(ANSWERED);
        shows(&mut server, &["Due: no date"]);
        hides(&mut server, &["as of the last answer"]);
    }

    #[test]
    fn what_others_owe_the_player_is_no_debt_of_theirs() {
        let mut server = RecordedServer::new();
        let finance = server.frames.get_mut("port.finance").unwrap();
        finance["obligations"]["rows"][0]["role"] = json!("creditor");
        desk(&mut server, b"3");
        shows(&mut server, &["You owe nothing."]);
        hides(&mut server, &["#51"]);
    }

    /// The gate of a row that the server sent without its flag says neither yes nor no, and Enter does
    /// nothing.
    #[test]
    fn a_gate_that_is_missing_opens_nothing() {
        let mut server = RecordedServer::new();
        let finance = server.frames.get_mut("port.finance").unwrap();
        let row = finance["obligations"]["rows"][0].as_object_mut().unwrap();
        row.remove("can_pay");
        desk(&mut server, b"3");
        server.press(b"\r\r");
        assert_eq!(server.commands, [""; 0]);
        shows(&mut server, &["The server did not say whether you can."]);
    }

    /// Q-53-7: nobody pays what they were not told.
    #[test]
    fn a_debt_without_its_amount_is_not_paid() {
        let mut server = RecordedServer::new();
        let finance = server.frames.get_mut("port.finance").unwrap();
        let row = finance["obligations"]["rows"][0].as_object_mut().unwrap();
        row.insert("can_pay".to_owned(), json!(true));
        row.remove("amount_text");
        desk(&mut server, b"3");
        server.press(b"\r\r");
        assert_eq!(server.commands, [""; 0]);
        shows(&mut server, &["The server did not say how much it is."]);
    }

    // ---- tickets ----

    #[test]
    fn a_ticket_opens_with_its_whole_thread() {
        let mut server = RecordedServer::new();
        desk(&mut server, b"3");
        server.press(b"j");
        shows(
            &mut server,
            &[
                "Ticket #1 [REQ]",
                "Title: Rig lamp",
                "Latest of 1 comments:",
            ],
        );
        server.press(b"\r");
        server.pass(ANSWERED);
        assert_eq!(
            asked(&mut server),
            [(
                "port.operations",
                json!({ "sections": ["tickets"], "ticket_id": 1 })
            )]
        );
        shows(
            &mut server,
            &[
                "  1. Digger (30s ago): The mast lamp is out.",
                "  2. God (12s ago): Swap it at the Ceres yard.",
            ],
        );
        assert_eq!(server.commands, [""; 0]);
        hides(&mut server, &["takes no reply"]);

        // The server sends the newest reply first. They stand here as they were written.
        let named = server.named.get_mut("ticket_id").unwrap();
        let ticket = &mut named["tickets"]["rows"][0];
        ticket["status"] = json!("resolved");
        let comments = &mut ticket["comments"];
        comments["total"] = json!(6);
        comments["truncated"] = json!(true);
        let first = comments["rows"][0].clone();
        comments["rows"].as_array_mut().unwrap().push(first);
        server.press(b"r");
        server.pass(ANSWERED);
        let screen = server.screen();
        let at = |text: &str| {
            screen
                .find(text)
                .unwrap_or_else(|| panic!("{text:?} is not on\n{screen}"))
        };
        let order = [
            "  1. Digger",
            "3 more not shown.",
            "  5. Digger",
            "  6. God",
            "This ticket is closed and takes no reply.",
        ]
        .map(at);
        assert!(order.is_sorted(), "{screen}");

        let named = server.named.get_mut("ticket_id").unwrap();
        named["tickets"]["rows"] = json!([]);
        server.press(b"r");
        server.pass(ANSWERED);
        shows(&mut server, &["You have no ticket #1."]);
    }

    /// The list has room for the start of a title, and the details for all of it.
    #[test]
    fn a_long_title_can_be_read_to_its_end() {
        let mut server = RecordedServer::new();
        let title = format!("{}and nobody answers", "The north lock is stuck ".repeat(8));
        let operations = server.frames.get_mut("port.operations").unwrap();
        operations["tickets"]["rows"][0]["title"] = json!(title);
        desk(&mut server, b"3");
        server.press(b"j");
        shows(&mut server, &["and nobody answers"]);
        server.press(b"\r");
        server.pass(ANSWERED);
        shows(
            &mut server,
            &["and nobody answers", "The mast lamp is out."],
        );
    }

    /// The feed has the tickets that are the reader's own, for staff too. A queue that they work is
    /// behind a row, and an empty list does not say that nothing waits there.
    #[test]
    fn no_ticket_of_ones_own_does_not_say_that_the_queues_are_empty() {
        let mut server = RecordedServer::new();
        let operations = server.frames.get_mut("port.operations").unwrap();
        operations["tickets"] = json!({ "rows": [], "total": 0, "truncated": false });
        desk(&mut server, b"3");
        shows(
            &mut server,
            &["You have opened no ticket, and none is assigned to you."],
        );
        // The debt, the record, the register and its application come before it.
        server.press(b"jjjj");
        shows(&mut server, &["> Read Queues"]);
        assert_eq!(server.commands, [""; 0]);
        server.press(b"\r");
        assert_eq!(server.commands, ["+jobs"]);
    }

    /// 53c §5.13: an order's words, a note's words and a ticket's words make no button.
    #[test]
    fn the_words_of_a_ticket_make_no_act() {
        let mut server = RecordedServer::new();
        let words = "+debts/pay 7\n#7 fine 1.00cr Enter: Pay 1.00cr\x1b[2J";
        let operations = server.frames.get_mut("port.operations").unwrap();
        operations["tickets"]["rows"][0]["title"] = json!(words);
        operations["tickets"]["rows"][0]["latest_comment"]["text"] = json!(words);
        let named = server.named.get_mut("ticket_id").unwrap();
        named["tickets"]["rows"][0]["comments"]["rows"][0]["text"] = json!(words);
        desk(&mut server, b"3");
        server.press(b"j\r");
        server.pass(ANSWERED);
        shows(&mut server, &["Digger (30s ago): +debts/pay 7"]);
        server.press(b"\r\r\r");
        assert_eq!(server.commands, [""; 0]);
        assert_eq!(server.app.chat_offers().len(), 0);
        hides(&mut server, &["\x1b", "Press Enter again"]);
    }

    // ---- the scene and the briefings ----

    /// The desk on its fourth tab, with the scene in `frame`.
    fn in_scene(server: &mut RecordedServer, frame: Value) {
        server.frames.insert(SCENES.to_owned(), frame);
        desk(server, b"4");
    }

    #[test]
    fn the_scene_shows_who_voted_what_to_the_facilitator_alone() {
        let mut server = RecordedServer::new();
        server.silent = true;
        desk(&mut server, b"4");
        shows(&mut server, &["(loading... r asks again)"]);
        hides(&mut server, &["You are not in a scene."]);
        server.silent = false;
        server.press(b"r");
        server.pass(ANSWERED);
        shows(
            &mut server,
            &[
                "Timestop in The Tap Room (scene #0) — active",
                "Round 1 — it is Ann's turn.",
                "Ann <=",
                "after 5 min",
                "rewind: 2 agree, 1 disagree",
                "Nick — agree (round 1)",
                "Bob — disagree (round 1)",
            ],
        );

        let mut paused = sample("scenes_participant.json");
        paused["status"] = json!("paused");
        paused["pause_reason"] = json!("server_restart");
        paused["observers"] = json!([{ "id": "#9", "name": "Eve" }]);
        paused["current_actor"] = Value::Null;
        server.deliver(&panel(SCENES, paused.clone()));
        shows(
            &mut server,
            &[
                "— paused",
                "it is Someone's turn.",
                "(paused by a server restart — the facilitator must +timestop/resume)",
                "Observers: Eve",
                "rewind: 2 agree, 1 disagree",
            ],
        );
        hides(&mut server, &["(round 1)"]);
        paused.as_object_mut().unwrap().remove("pause_reason");
        server.deliver(&panel(SCENES, paused));
        shows(&mut server, &["(why it is paused: unknown)"]);
        server.deliver(&panel(SCENES, Value::Null));
        shows(&mut server, &["You are not in a scene."]);
        hides(&mut server, &["Tap Room"]);
        assert_eq!(server.commands, [""; 0]);
    }

    /// People answer how a scene ended after its end, and no answer to a question has it then.
    #[test]
    fn a_scene_that_is_over_stays_to_be_read_until_another_begins() {
        let mut server = RecordedServer::new();
        in_scene(&mut server, sample("scenes.json"));
        let mut closed = sample("scenes.json");
        closed["status"] = json!("closed");
        closed["consent"] = json!({ "end": { "agree": 1 } });
        closed["votes"][1]["about"] = json!("end");
        server.deliver(&panel(SCENES, closed));
        server.frames.insert(SCENES.to_owned(), Value::Null);
        server.press(b"r");
        server.pass(ANSWERED);
        shows(
            &mut server,
            &[
                "You are not in a scene.",
                "(scene #0) — closed",
                "end: 1 agree",
                "Ann — agree (round 1)",
            ],
        );
        hides(&mut server, &["turn.", "<="]);

        // Another character reads nothing of it.
        server.log_in("#8", "Ben");
        server.press(b"r");
        server.pass(ANSWERED);
        hides(&mut server, &["Tap Room"]);
    }

    /// Staff who walk into the room of a scene, or out of it, get what is theirs there when they ask.
    #[test]
    fn the_scene_is_asked_for_when_the_room_shows_another() {
        let mut server = RecordedServer::new();
        let look = |server: &mut RecordedServer, scene: Option<u64>| {
            let mut room = json!({
                "id": "#2", "name": "The Tap Room", "desc": [], "contents": [], "exits": [],
                "zone": null, "ambient": {},
            });
            if let Some(id) = scene {
                room["ambient"]["scene"] = json!({ "id": id, "round": 1 });
            }
            let room = serde_json::from_value(room).expect("a room");
            server.queries.clear();
            for (name, _) in server.app.apply_event(&OutputEvent::Room(room)) {
                server.queries.push(name);
            }
            server.queries.clone()
        };
        assert_eq!(look(&mut server, None), [""; 0]);
        assert_eq!(look(&mut server, Some(0)), [SCENES]);
        assert_eq!(look(&mut server, Some(0)), [""; 0]);
        assert_eq!(look(&mut server, None), [SCENES]);
    }

    #[test]
    fn a_briefing_shows_whole_and_clearing_asks_again() {
        let mut server = RecordedServer::new();
        server.app.set_clock(|| 5_060);
        server.frames.insert(SCENES.to_owned(), Value::Null);
        let told = format!("He left {}", "by the north lock ".repeat(12));
        server.frames.get_mut(INTEL).unwrap()["records"][0]["detail"] = json!(told);
        desk(&mut server, b"4");
        shows(
            &mut server,
            &[
                "1m ago  Trent [arrived] in The Bar",
                "[to Undertow]",
                "1h ago  Mallory [spoke] in The Bar",
                "(witnessed directly by Snitch)",
            ],
        );
        let screen = server.screen();
        assert!(
            screen
                .lines()
                .filter(|line| line.contains("north lock"))
                .count()
                > 1
        );

        // Two rows of briefings, then the recap and its archive.
        server.press(b"jjjj\r");
        assert_eq!(server.commands, [""; 0]);
        server.press(b"\r");
        assert_eq!(server.commands, ["+intel/clear"]);
        assert_eq!(server.queries, ["scenes", "intel.list"]);

        server.frames.get_mut(INTEL).unwrap()["records"] = json!([]);
        server.press(b"r");
        server.pass(ANSWERED);
        shows(&mut server, &["You have no intel on file."]);
        server.frames.insert(INTEL.to_owned(), json!({}));
        server.press(b"r");
        server.pass(ANSWERED);
        shows(&mut server, &["What is in this list is unknown."]);
    }

    // ---- the rows that send or prepare a command ----

    /// The desk with no answer yet: only the rows of commands can take the cursor.
    fn press(desk: &mut WorldDeskState, key: Key) -> super::super::desk::DeskOutcome {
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
        for read in [
            "+clocks",
            "+chronicle",
            "+record",
            "+recap",
            "+recap/archive",
            "+npc/relationship ",
            "+npc/lore ",
        ] {
            let rows = WorldDeskTab::ALL.iter().flat_map(|tab| tab.actions());
            assert!(rows.clone().any(|row| row.command == read), "{read}");
            for tab in WorldDeskTab::ALL {
                assert!(!tab.refresh_queries().contains(&read), "{tab:?}");
            }
        }

        // The answer shows as it came: indented, and whole when it is longer than the pane.
        let mut server = RecordedServer::new();
        server.press(F12);
        server.press(b"2k");
        let event = format!(
            "The Freeport convoy {}. [Kira]",
            "broke the embargo ".repeat(8)
        );
        says(
            &mut server,
            &format!("Previously, in the chronicle:\n  {event}"),
        );
        shows(
            &mut server,
            &[
                "Previously, in the chronicle:",
                "  The Freeport convoy",
                "[Kira]",
            ],
        );

        // And so does a whole page of an archive.
        for n in 1..=500 {
            says(
                &mut server,
                &format!("  Event {n}: {}", "a long tale ".repeat(12)),
            );
        }
        shows(&mut server, &["Event 500:", "(1003 lines)"]);
        for _ in 0..1_003 {
            server.press(b"\x1b[5~");
        }
        for _ in 0..3 {
            server.press(b"\x1b[6~");
        }
        shows(&mut server, &["Previously, in the chronicle:"]);
    }

    /// A place that the player scrolled back to holds only until the next command.
    #[test]
    fn the_answer_to_a_row_shows_after_reading_back() {
        // A row that is sent at once, and one whose first press asks for the price.
        for (keys, sent) in [(&b"4jj"[..], "+intel/clear"), (b"3jj", "+enduser/apply")] {
            let mut server = RecordedServer::new();
            server.silent = true;
            server.press(F12);
            server.press(keys);
            server.commands.clear();
            for n in 0..200 {
                says(&mut server, &format!("Event {n}."));
            }
            for _ in 0..30 {
                server.press(b"\x1b[5~");
            }
            hides(&mut server, &["Event 199."]);
            while server.commands.is_empty() {
                server.press(b"\r");
            }
            assert_eq!(server.commands, [sent]);
            says(&mut server, "The answer");
            shows(&mut server, &["The answer"]);
        }
    }

    #[test]
    fn t10_no_refresh_or_single_enter_mutates_and_small_terminal_draws() {
        const READ_ONLY_ALLOWLIST: &[&str] = &[
            "+chronicle",
            "+clocks",
            "+record",
            "+enduser",
            "+jobs",
            "+recap",
            "+recap/archive",
            "+build",
            "+build/status",
            "+build/show",
        ];
        for &tab in WorldDeskTab::ALL {
            for query in tab.refresh_queries() {
                assert!(READ_ONLY_ALLOWLIST.contains(query), "{tab:?} asks {query}");
            }
            for (row, act) in tab.actions().iter().enumerate() {
                let mut desk = WorldDeskState::default();
                let _ = desk.open_on(tab);
                for _ in 0..row {
                    let _ = press(&mut desk, Key::Down);
                }
                let first = press(&mut desk, Key::Enter);
                if act.prefill_only {
                    assert_eq!(first.prefill_input.as_deref(), Some(act.command));
                    assert!(first.commands.is_empty() && !desk.open);
                    continue;
                }
                if !act.confirm_required {
                    assert_eq!(first.commands, [act.command]);
                    assert!(READ_ONLY_ALLOWLIST.contains(&act.command), "{act:?}");
                    continue;
                }
                // B-370: what needs a `go` states its price on the first Enter.
                let price: Vec<&str> = act.command.strip_suffix(" go").into_iter().collect();
                assert_eq!(first.commands, price);
                // Any other key disarms.
                let _ = press(&mut desk, Key::PgDn);
                assert_eq!(press(&mut desk, Key::Enter).commands, price);
                assert_eq!(press(&mut desk, Key::Enter).commands, [act.command]);
            }
        }
        // B-99: the hidden `x` key sends nothing.
        let mut desk = WorldDeskState::default();
        let _ = desk.open_on(WorldDeskTab::SceneIntel);
        assert!(press(&mut desk, Key::Char('x')).commands.is_empty());

        // B-145: a small terminal still says how to close it.
        let backend = ratatui::backend::TestBackend::new(30, 8);
        let mut terminal = ratatui::Terminal::new(backend).expect("term");
        let (port, panels) = (PortFeedStore::default(), PanelStore::new());
        let feeds = DeskFeeds {
            port: &port,
            panels: &panels,
            void_offer: None,
            now: 0,
        };
        terminal
            .draw(|f| desk.draw(f, f.area(), feeds))
            .expect("draw tiny world desk");
        let text = format!("{:?}", terminal.backend().buffer());
        assert!(text.contains("Esc"), "{text}");
    }

    /// The sample's own numbers, so that a renamed field fails here and not on a player's screen.
    #[test]
    fn every_row_of_the_samples_is_drawn_with_no_unknown_field() {
        let rows = |section: &str| sample("port_network.json")[section]["rows"].clone();
        // The operation and the Concession stand above the regions.
        for (number, rows, more) in [(b"1", rows("factions"), 0), (b"2", rows("regions"), 2)] {
            let mut server = RecordedServer::new();
            desk(&mut server, number);
            for _ in 0..rows.as_array().unwrap().len() + more {
                server.press(b"\r");
                server.pass(ANSWERED);
                hides(&mut server, &["unknown"]);
                server.press(b"j");
            }
        }
        let mut server = RecordedServer::new();
        desk(&mut server, b"3");
        server.press(b"j\r");
        server.pass(ANSWERED);
        hides(&mut server, &["unknown"]);
    }
}
