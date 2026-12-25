//! **What is offered to the player now** (`panel.offers`, doc 53 unit CL.10b, Q-53-6), as
//! `docs/interface/08-panel-feeds.md` describes it. A button comes from this feed alone, and never from a line of the
//! game. The twins are `offers.svelte.ts` on the web and Unity's `TacSimOffers`. All three make the same buttons with
//! the same words, and `web/src/lib/fixtures/offer_buttons.json` holds them to that.

use std::collections::{HashMap, HashSet};
use std::sync::Arc;

use mush_proto::acts::act_of;

use super::super::quests::QUESTS_FEED;
use super::bay::{deed, is_null, list_of, price, priced, said};
use super::jobs::wage_of;
use super::*;

pub(crate) const OFFERS_FEED: &str = "panel.offers";

/// The sections that an offer can point at. One that leads anywhere else gives no button.
const READS: [(&str, &[&str]); 6] = [
    ("port.finance", &["my_orders"]),
    ("port.jobs", &["crew_for_hire"]),
    ("port.jobs", &["board"]),
    ("port.industry", &["core_shop"]),
    ("party", &["invitations"]),
    ("campaign", &["seats"]),
];

/// One button near the chat.
#[derive(Clone, Debug, PartialEq)]
pub(in super::super) struct OfferButton {
    pub id: String,
    /// The words of the button.
    pub label: String,
    /// What it does and what it costs, for the second press.
    pub names: String,
    /// The server's own line.
    pub command: String,
    /// Whether it asks again: the offer costs money, or the list of the acts has it (Q-53-7).
    pub twice: bool,
    pub gate: Gate,
}

/// What a dotted path leads to: `person.id` is `id` in `person`.
fn at<'a>(row: &'a Value, path: &str) -> &'a Value {
    path.split('.').fold(row, |value, key| &value[key])
}

/// The row that an offer points at in `answer`, when it is there.
fn row_of<'a>(points: &Value, answer: &'a Value) -> Option<&'a Value> {
    let wanted = points["match"].as_object().filter(|it| !it.is_empty())?;
    let list = at(answer, points["list"].as_str()?);
    let rows = list.as_array().or_else(|| list_of(list))?;
    let fits = |row: &&Value| wanted.iter().all(|(path, value)| at(row, path) == value);
    rows.iter().find(fits)
}

/// The button of `offer`, or none when it cannot be taken now. `answer` is the frame that its `row` leads to, when
/// there is one.
fn offer_button(offer: &Value, answer: Option<&Value>) -> Option<OfferButton> {
    let points = &offer["row"];
    let row = if points.is_null() {
        offer
    } else {
        row_of(points, answer?)?
    };
    let command = offer["command"].as_str().filter(|line| !line.is_empty())?;
    let (label, does, figures, gate) = words_of(offer["verb"].as_str()?, row)?;
    (gate != Gate::NotOffered).then(|| OfferButton {
        id: said(offer, "id", ""),
        names: deed(&does, &figures, &gate),
        label,
        command: command.to_owned(),
        twice: offer["act"] != "plain" || act_of(command).is_some(),
        gate,
    })
}

/// The words of one offer: the button, what it does, its figures, and its gate.
fn words_of(verb: &str, row: &Value) -> Option<(String, String, String, Gate)> {
    let word = |key: &str| said(row, key, "");
    let name = |key: &str| said(&row[key], "name", UNKNOWN);
    Some(match verb {
        "accept_quote" => {
            let cost = price(row, "total", false);
            let what = format!("{} {}", word("quantity"), word("good_label"));
            // The section has no gate: an open order can be taken.
            let gate = if row["state"] == "open" {
                priced(Gate::Open, &cost)
            } else {
                Gate::NotOffered
            };
            (
                format!("Accept Quote: {what} ({cost})"),
                format!("Buy {what} at {}", word("port_name")),
                format!(" for {cost}"),
                gate,
            )
        }
        "accept_fare" => {
            let terms = &row["terms"];
            let (who, fare) = (name("from"), price(terms, "fare", false));
            let to = said(&terms["to"], "port_name", "");
            (
                format!("Accept Passage: {who} ({fare})"),
                format!(
                    "Carry {who} to {to} aboard {}",
                    said(terms, "hull_name", "")
                ),
                format!(" for {fare}"),
                priced(Gate::of(row, "can_accept"), &fare),
            )
        }
        "hire_crew" => {
            let (does, gate) = (
                format!("Hire {}", name("person")),
                Gate::of(row, "can_hire"),
            );
            let (wage, gate) = match wage_of(row) {
                None => ("no wage".to_owned(), gate),
                Some(wage) => (wage, priced(gate, &price(row, "daily_wage", false))),
            };
            (
                format!("{does} ({wage})"),
                does,
                format!(" for {wage}"),
                gate,
            )
        }
        "accept_survey" => {
            let (job, pay) = (word("job"), price(row, "pay", false));
            (
                format!("Take Survey {job} ({pay})"),
                format!("Take survey {job}"),
                format!(" for {pay}"),
                priced(Gate::of(row, "can_take"), &pay),
            )
        }
        "buy_core" => {
            let (core, hull) = (word("core_id"), word("hull_name"));
            let cost = price(row, "price", false);
            let (label, what) = if is_null(row, "hull_id") {
                (format!("Buy Core {core}"), format!("core {core}"))
            } else {
                let id = word("hull_id");
                (
                    format!("Buy {hull}"),
                    format!("{hull} ({id}) with core {core}"),
                )
            };
            (
                format!("{label} ({cost})"),
                format!("Buy {what} from {}", name("counterparty")),
                format!(" for {cost}"),
                priced(Gate::of(row, "can_accept"), &cost),
            )
        }
        "accept_quest" => {
            let title = word("title");
            let does = format!("Take on the quest {title} from {}", word("giver_name"));
            // A quest is in the list only while it can be taken.
            (
                format!("Accept Quest: {title}"),
                does,
                String::new(),
                Gate::Open,
            )
        }
        "join_party" => {
            let (party, from) = (name("party"), name("from"));
            (
                format!("Join {party}"),
                format!("Join the party {party}, by invitation of {from}"),
                String::new(),
                Gate::of(row, "can_accept"),
            )
        }
        "accept_seat" => {
            let unit = said(row, "unit_name", "a unit that is gone");
            let (station, operation) = (word("station"), word("operation_id"));
            (
                format!("Accept Seat: {station} of {unit}"),
                format!("Accept the seat of {station} in {unit}, for operation #{operation}"),
                String::new(),
                Gate::of(row, "can_accept"),
            )
        }
        _ => return None,
    })
}

/// Where an offer's row is, when it is in a section of a feed.
fn section_of(offer: &Value) -> Option<PortSections> {
    let row = &offer["row"];
    let fits = |(feed, sections): &&(&str, &[&str])| {
        row["feed"] == *feed && sections.iter().any(|name| row["section"] == *name)
    };
    let (feed, sections) = READS.iter().find(fits)?;
    Some(PortSections {
        feed,
        sections,
        params: row["params"].as_object().cloned().unwrap_or_default(),
    })
}

/// The offers of the newest frame. A server that never sends one offers nothing.
#[derive(Debug, Default)]
pub(in super::super) struct Offers {
    offers: Vec<Value>,
    /// The last frame of the quests, which the server pushes too.
    quests: Option<Value>,
    /// What the player dismissed. It stays in the list while it stands, and can come back.
    dismissed: HashSet<String>,
    /// What was held of its row when an offer came, by its id. It can have the terms of the offer before.
    before: HashMap<String, Arc<Value>>,
    /// The offer whose line Ctrl+Y put in the box last, when it asks again.
    filled: Option<OfferButton>,
    /// Who plays, and whether the server has said so on this connection.
    player: Option<String>,
    is_told: bool,
}

/// The answer that is held for the row of `offer`.
fn held<'a>(offer: &Value, feeds: &'a PortFeedStore) -> Option<&'a Arc<Value>> {
    let shown = section_of(offer)?;
    match feeds.view(shown.feed, shown.sections.first()?, &shown.params) {
        SectionView::Data(section) => Some(section.answer()),
        _ => None,
    }
}

fn id_of(offer: &Value) -> &str {
    offer["id"].as_str().unwrap_or_default()
}

impl Offers {
    /// A new list. It asks for the rows again, since the one who made an offer can have come just now.
    pub fn observe(&mut self, frame: &Value, feeds: &mut PortFeedStore) {
        let schema = &frame["schema"];
        let is_known = schema["id"] == OFFERS_FEED && schema["version"] == 1;
        let rows = list_of(&frame["offers"]).filter(|_| is_known);
        let offers = rows.cloned().unwrap_or_default();
        let before = offers.iter().filter_map(|offer| {
            let id = id_of(offer);
            let was_here = self.offers.iter().any(|old| id_of(old) == id);
            let answer = if was_here {
                self.before.get(id)
            } else {
                held(offer, feeds)
            };
            Some((id.to_owned(), Arc::clone(answer?)))
        });
        self.before = before.collect();
        self.offers = offers;
        for shown in self.shown() {
            feeds.refresh(shown.feed, shown.sections);
        }
    }

    pub fn observe_quests(&mut self, frame: &Value) {
        self.quests = Some(frame.clone());
    }

    fn standing(&self) -> impl Iterator<Item = &Value> {
        let stands = |offer: &&Value| !self.dismissed.contains(id_of(offer));
        self.offers.iter().filter(stands)
    }

    pub fn shown(&self) -> Vec<PortSections> {
        self.standing().filter_map(section_of).collect()
    }

    /// The newest first.
    pub fn buttons(&self, feeds: &PortFeedStore) -> Vec<OfferButton> {
        let button = |offer: &Value| {
            if offer["row"]["feed"] == QUESTS_FEED {
                return offer_button(offer, self.quests.as_ref());
            }
            let answer = held(offer, feeds);
            let before = self.before.get(id_of(offer));
            let is_read = |answer: &&Arc<Value>| before.is_none_or(|old| !Arc::ptr_eq(old, answer));
            offer_button(offer, answer.filter(is_read).map(|answer| &**answer))
        };
        self.standing().filter_map(button).collect()
    }

    /// Takes these buttons away, each until its offer has another id.
    pub fn dismiss(&mut self, ids: impl IntoIterator<Item = String>) {
        self.dismissed.extend(ids);
    }

    /// The line of `offer` is in the box now.
    pub fn filled(&mut self, offer: OfferButton) {
        self.filled = Some(offer).filter(|offer| offer.twice);
    }

    /// The offer whose line was put in the box, once the server's list has it no more. A button that is gone says
    /// nothing of that: the player can have dismissed it.
    pub fn take_ended_fill(&mut self) -> Option<OfferButton> {
        let offers = &self.offers;
        self.filled
            .take_if(|filled| offers.iter().all(|offer| id_of(offer) != filled.id))
    }

    /// A new login: the first frame of the connection says what stands.
    pub fn connected(&mut self) {
        self.offers.clear();
        self.quests = None;
        self.is_told = false;
    }

    /// The server says who plays. The first list of a connection can come before that, and it stays. Without a new
    /// login, the list of another character goes.
    pub fn plays(&mut self, player: &str) {
        if self.player.as_deref() != Some(player) {
            if self.is_told {
                self.connected();
            }
            self.dismissed.clear();
        }
        self.player = Some(player.to_owned());
        self.is_told = true;
    }
}

#[cfg(test)]
mod tests {
    use serde_json::json;

    use super::*;

    #[test]
    fn the_buttons_have_the_words_of_the_table() {
        let table = include_str!("../../../../../web/src/lib/fixtures/offer_buttons.json");
        let table: Value = serde_json::from_str(table).unwrap();
        let cases = table["cases"].as_array().unwrap();
        assert!(cases.len() > 15);
        for case in cases {
            let answer = Some(&case["answer"]).filter(|answer| !answer.is_null());
            let made = offer_button(&case["offer"], answer);
            let made = made.map_or(Value::Null, |button| {
                assert_eq!(button.command, case["offer"]["command"], "{}", case["name"]);
                let reason = match &button.gate {
                    Gate::Shut(reason) => Some(reason),
                    _ => None,
                };
                json!({
                    "label": button.label, "names": button.names, "twice": button.twice,
                    "disabled": button.gate != Gate::Open, "reason": reason,
                })
            });
            assert_eq!(made, case["button"], "{}", case["name"]);
        }
    }
}
