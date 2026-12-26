//! **The filed sailing plan** (doc 53 unit CL.33), from `port.fleet` `hulls`: the plan of the ship that the
//! player commands. The server says where each step runs, what the plan waits for and what a player may
//! do, and this only puts it into words. The twins are `sailingPlan.ts` and Unity's `TacSimSailingPlan`,
//! and `fixtures/sailing_plan.json` has the same words for all three.
//!
//! The Exchange desk has it as a list, and the Sailing tab of the port drawer its first lines.

use ratatui::text::Line;
use serde_json::Value;

use super::desk::{DeskLine, FeedRow, RowAct, UNKNOWN, note, rows_of, section_rows};
use super::port_feeds::{Gate, SectionView};
use super::render::clean;

pub const FLEET_FEED: &str = "port.fleet";
pub const HULLS: &[&str] = &["hulls"];
/// The most steps of a plan, for a ship that has none yet. A plan says it itself. The server holds the
/// same number as `MAX_ORDERS`, and `reference.json` as `max_sailing_orders`.
const MAX_STEPS: u64 = 16;

/// Something to do about the plan or a step of it.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct PlanAct {
    pub label: &'static str,
    pub gate: Gate,
    /// None where there is nothing to do, as for Up on the first step.
    pub command: Option<String>,
    /// What it does, for the second press.
    pub does: String,
}

impl PlanAct {
    fn of(label: &'static str, gate: Gate, command: Option<String>, does: String) -> PlanAct {
        PlanAct {
            label,
            gate,
            command,
            does,
        }
    }

    /// Its command, while the gate is open.
    #[must_use]
    pub fn open(&self) -> Option<&str> {
        let open = self.gate == Gate::Open;
        self.command.as_deref().filter(|_| open)
    }
}

#[derive(Clone, Debug, PartialEq, Eq)]
pub struct SailingStep {
    pub id: String,
    /// `4. depart for Ceres Freeport now`.
    pub head: String,
    /// The word of `+ship/orders`, such as "next" or "at the counter".
    pub state: String,
    pub place: String,
    /// Why it has not run yet.
    pub why: String,
    /// What a buy or a sale would do as things stand, or "".
    pub forecast: String,
    /// Up, Down, Skip and Strike.
    pub acts: Vec<PlanAct>,
}

#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct SailingPlan {
    /// Empty before there is an answer.
    pub title: String,
    /// `running`, `paused`, `held`, or "" without a plan.
    pub state: String,
    pub next_due: String,
    pub steps: Vec<SailingStep>,
    /// Pause or Resume, and Clear. None without a plan.
    pub acts: Vec<PlanAct>,
    /// Whether a departure is on it, so that a new step runs at another port.
    pub departs: bool,
    /// Whether a new step can be filed.
    file: Option<Gate>,
    /// How many steps still fit, or none when the server did not say.
    free: Option<u64>,
    /// The second from which the forecasts can be asked for again.
    pub forecasts_from: Option<i64>,
}

impl SailingPlan {
    /// What the section says of the plan. Before there is an answer, nothing can be filed.
    #[must_use]
    pub fn read(view: &SectionView) -> SailingPlan {
        match view {
            SectionView::Data(section) => SailingPlan::of(section.data(), section.frame()),
            _ => SailingPlan::default(),
        }
    }

    fn of(hulls: &Value, frame: &Value) -> SailingPlan {
        let mut plan = SailingPlan::default();
        let Some(ship) = rows_of(hulls).find(|row| row["is_commanded"] == true) else {
            plan.title = if hulls["rows"].is_array() {
                said(frame, "no_ship_text", "You command no ship.")
            } else {
                "Your ships are unknown.".to_owned()
            };
            return plan;
        };
        let name = said(ship, "hull_name", "");
        plan.file = Some(Gate::of(ship, "can_order"));
        match ship.get("orders_plan") {
            None => {
                plan.title =
                    format!("Whether a sailing plan is filed for the {name} is {UNKNOWN}.");
            }
            Some(Value::Null) => {
                plan.title = format!("You have filed no sailing plan for the {name}.");
                plan.free = Some(MAX_STEPS);
            }
            Some(filed) if filed["record_unreadable"] == true => {
                plan.title = format!("The sailing plan of the {name} cannot be read.");
            }
            Some(filed) => plan.read_filed(filed, &name, frame["now_utc"].as_i64()),
        }
        plan
    }

    fn read_filed(&mut self, filed: &Value, name: &str, now: Option<i64>) {
        self.state = said(filed, "state", "");
        let count = |key: &str| filed[key].as_u64();
        let (most, left) = (count("max_step_count"), count("unfinished_step_count"));
        let in_words = |n: Option<u64>| n.map_or_else(|| UNKNOWN.to_owned(), |n| n.to_string());
        let over = count("total_step_count")
            .zip(left)
            .map(|(all, left)| all.saturating_sub(left))
            .filter(|over| *over > 0);
        let over = over.map_or_else(String::new, |over| format!(", {over} finished"));
        let steps = format!("{} of {} steps{over}", in_words(left), in_words(most));
        let rev = said(filed, "rev", "");
        self.title = format!(
            "Sailing plan of the {name}, revision {rev}: {}. {steps}.",
            self.state
        );
        self.next_due = format!("Next due: {}", said(&filed["next_due"], "text", ""));
        let order = |word: &str| Some(format!("+ship/order {word}"));
        self.acts.push(if self.state == "running" {
            let gate = Gate::of(filed, "can_pause");
            PlanAct::of("Pause", gate, order("pause"), "Pause the plan".to_owned())
        } else {
            let gate = Gate::of(filed, "can_resume");
            PlanAct::of(
                "Resume",
                gate,
                order("resume"),
                "Resume the plan".to_owned(),
            )
        });
        self.acts.push(PlanAct::of(
            "Clear",
            self.file.clone().unwrap_or(Gate::NotOffered),
            order("clear"),
            format!("Strike the whole sailing plan ({steps}, revision {rev})"),
        ));
        self.free = most.zip(left).map(|(most, left)| most.saturating_sub(left));
        self.forecasts_from = filed["forecasts_from_utc"].as_i64();
        let rows: Vec<&Value> = rows_of(&filed["steps"]).collect();
        self.departs = rows.iter().any(|row| row["what"]["kind"] == "depart");
        let beside = |at: Option<usize>| at.and_then(|at| rows.get(at)).copied();
        self.steps = rows
            .iter()
            .enumerate()
            .map(|(at, row)| {
                let (before, after) = (beside(at.checked_sub(1)), beside(at.checked_add(1)));
                step(filed, row, before, after, now)
            })
            .collect();
    }

    /// Whether a new departure on it would leave this berth at once. False when the plan stands still or has another
    /// order first, and none when it would begin at another berth or when nobody can say.
    #[must_use]
    pub fn leaves_at_once(&self) -> Option<bool> {
        self.free.filter(|_| !self.departs)?;
        Some(self.steps.is_empty() && ["", "running"].contains(&self.state.as_str()))
    }

    /// Why `count` more steps cannot be filed now, or none when they can.
    #[must_use]
    pub fn why_not_filed(&self, count: u64) -> Option<String> {
        let Some(free) = self.free else {
            return Some(if !self.state.is_empty() {
                "How many more steps fit into the sailing plan is unknown.".to_owned()
            } else if self.title.is_empty() {
                "The sailing plan was not read yet.".to_owned()
            } else {
                self.title.clone()
            });
        };
        match &self.file {
            Some(Gate::Open) if free < count => Some(format!(
                "The sailing plan has room for {free} more, and this needs {count}."
            )),
            Some(Gate::Open) => None,
            Some(Gate::Shut(why)) => Some(why.clone()),
            Some(Gate::NotOffered) | None => Some(UNKNOWN.to_owned()),
        }
    }

    /// Why acts are not open, each reason once, after the names of its acts.
    #[must_use]
    pub fn why_off(&self) -> Vec<String> {
        let mut same: Vec<(&str, Vec<&str>)> = Vec::new();
        let steps = self.steps.iter().flat_map(|step| &step.acts);
        for act in self.acts.iter().chain(steps) {
            let Gate::Shut(why) = &act.gate else {
                continue;
            };
            match same.iter_mut().find(|(reason, _)| reason == why) {
                Some((_, labels)) if labels.contains(&act.label) => {}
                Some((_, labels)) => labels.push(act.label),
                None => same.push((why, vec![act.label])),
            }
        }
        let line = |(why, labels): (&str, Vec<&str>)| format!("{}: {why}", labels.join(", "));
        same.into_iter().map(line).collect()
    }
}

fn step(
    filed: &Value,
    row: &Value,
    before: Option<&Value>,
    after: Option<&Value>,
    now: Option<i64>,
) -> SailingStep {
    let next = &filed["next_due"];
    let is_next = row["id"].is_number() && row["id"] == next["step_id"];
    let id = said(row, "id", "");
    let summary = said(row, "summary", UNKNOWN);
    let state = match said(row, "state", "").as_str() {
        "pending" if is_next => "next".to_owned(),
        "inflight" => "at the counter".to_owned(),
        state => state.to_owned(),
    };
    let waits = || match before {
        Some(before) => said(before, "id", UNKNOWN),
        None => said(next, "step_id", UNKNOWN),
    };
    let act = |label: &'static str, gate: &str, command: Option<String>, does: &str| {
        let does = format!("{does} order {id}");
        PlanAct::of(label, Gate::of(row, gate), command, does)
    };
    let acts = vec![
        act("Up", "can_move", move_to(row, before), "Move up"),
        act("Down", "can_move", move_to(row, after), "Move down"),
        act(
            "Skip",
            "can_skip",
            Some(format!("+ship/order skip {id}")),
            "Skip",
        ),
        act(
            "Strike",
            "can_strike",
            Some(format!("+ship/order del {id}")),
            "Strike",
        ),
    ];
    SailingStep {
        head: format!("{id}. {summary}"),
        state,
        place: match row.get("port_name") {
            None => "its port is unknown".to_owned(),
            // Before she docks nobody knows.
            Some(_) => format!(
                "at {}",
                said(row, "port_name", "a port that nobody can name yet")
            ),
        },
        why: if is_next {
            why_next(&filed["hold"], next, now)
        } else {
            format!("waits for order {}", waits())
        },
        forecast: forecast(row),
        acts,
        id,
    }
}

/// To the place of the step beside it. A finished step between the two is not on the list.
fn move_to(row: &Value, beside: Option<&Value>) -> Option<String> {
    let place = beside?["position"].as_u64()?;
    let places = row["move_min"].as_u64()?..=row["move_max"].as_u64()?;
    let id = said(row, "id", "");
    places
        .contains(&place)
        .then(|| format!("+ship/order move {id}={place}"))
}

/// What the step waits for that the plan does next.
fn why_next(hold: &Value, next: &Value, now: Option<i64>) -> String {
    let due = next["due_utc"].as_i64();
    let state = next["state"].as_str().unwrap_or_default();
    match (state, next["waits_for"].as_str()) {
        ("held", _) => format!("held: {}", said(hold, "reason", "")),
        ("paused", _) => "waits while the plan is paused".to_owned(),
        ("inflight", _) => "is being carried out".to_owned(),
        _ if hold["retry"] == true => {
            format!("tries again by itself: {}", said(hold, "reason", ""))
        }
        ("next_tick", _) => "runs on the next tick".to_owned(),
        ("scheduled", _) if due.zip(now).is_some_and(|(due, now)| due <= now) => {
            "leaves on the next tick".to_owned()
        }
        ("scheduled", _) => "waits for its hour of departure".to_owned(),
        ("waiting", Some("parking")) => "waits until her rigs are parked".to_owned(),
        ("waiting", Some("docking")) if due.is_some() => {
            "waits until she docks, and for its hour of departure".to_owned()
        }
        ("waiting", Some("docking")) => "waits until she docks".to_owned(),
        _ => format!("waits for: {UNKNOWN}"),
    }
}

/// What `+ship/plan` says that a buy or a sale would do now.
fn forecast(row: &Value) -> String {
    let it = &row["forecast"];
    if row.get("forecast").is_some_and(Value::is_null) {
        return String::new();
    }
    if it.get("units").is_none() {
        return format!("As things stand: {UNKNOWN}");
    }
    let cut = said(it, "cut_by_text", "");
    // Why the step is not carried out. Otherwise it names what runs short.
    if cut.starts_with("it would ") {
        return format!("As things stand, {cut}");
    }
    let (verb, side) = match row["what"]["kind"].as_str() {
        Some("sell") => ("sell", "to"),
        _ => ("buy", "from"),
    };
    let cut = if cut.is_empty() {
        String::new()
    } else {
        format!(", cut by {cut}")
    };
    let traded = if it.get("unit_price_text").is_some_and(Value::is_null) {
        "nothing".to_owned()
    } else {
        format!(
            "{} at {} each {side} {}",
            said(it, "units", UNKNOWN),
            said(it, "unit_price_text", UNKNOWN),
            said(it, "vendor_name", UNKNOWN),
        )
    };
    format!("As things stand, it would {verb} {traded}{cut}.")
}

/// A value in words: `none` for null and for an empty text, and [`UNKNOWN`] for a field that is not
/// there.
fn said(row: &Value, key: &str, none: &str) -> String {
    match row.get(key) {
        None => UNKNOWN.to_owned(),
        Some(Value::Null) => none.to_owned(),
        Some(Value::String(text)) if text.is_empty() => none.to_owned(),
        Some(Value::String(text)) => clean(text),
        Some(other) => other.to_string(),
    }
}

// ---- The list ------------------------------------------------------------------------------------

/// The plan, with a row for each step. Enter opens a step, and what can be done with it stands below it.
pub(super) fn lines<'a>(view: &'a SectionView, opened: Option<&str>) -> Vec<DeskLine<'a>> {
    section_rows("Filed sailing plan", view, |_| {
        let plan = SailingPlan::read(view);
        let mut lines = vec![DeskLine::Note(Line::raw(plan.title.clone()))];
        if !plan.next_due.is_empty() {
            lines.push(DeskLine::Note(Line::raw(plan.next_due.clone())));
        }
        for why in plan.why_off() {
            lines.push(DeskLine::Note(note(&why)));
        }
        for step in plan.steps {
            let below = (opened == Some(&step.id)).then(|| step.acts.clone());
            let key = format!("step {}", step.id);
            lines.push(row_of(step));
            lines.extend(below.into_iter().flatten().filter_map(|it| act(&key, it)));
        }
        lines.extend(plan.acts.into_iter().filter_map(|it| act("plan", it)));
        lines
    })
}

fn row_of<'a>(step: SailingStep) -> DeskLine<'a> {
    DeskLine::Row(FeedRow {
        key: format!("step {}", step.id),
        label: format!("{} [{}] {}", step.head, step.state, step.place),
        title: format!("Order {}", step.id),
        act: RowAct::Open {
            id: step.id,
            what: "Move, skip or strike it",
        },
        detail: Box::new(move || {
            let words = [&step.head, &step.place, &step.why, &step.forecast];
            let words = words.into_iter().filter(|line| !line.is_empty());
            words.cloned().map(Line::raw).collect()
        }),
    })
}

/// The line of an act, and none where there is nothing to do.
fn act<'a>(of: &str, it: PlanAct) -> Option<DeskLine<'a>> {
    if it.gate == Gate::NotOffered {
        return None;
    }
    Some(DeskLine::Row(FeedRow {
        key: format!("{of} {}", it.label),
        label: format!("    {}", it.label),
        title: it.label.to_owned(),
        act: RowAct::Send {
            gate: it.gate,
            act: it.does,
            command: it.command?,
            terms: String::new(),
        },
        detail: Box::new(Vec::new),
    }))
}

#[cfg(test)]
pub mod tests;
