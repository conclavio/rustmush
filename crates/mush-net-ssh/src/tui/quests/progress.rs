//! How far a step of a quest has come, as the server counts it, what an order at the works needs next, and which
//! quests only wait to be handed in (plan PT9). The web's twin is `web/src/lib/tacsim/questProgress.ts`, and
//! `fixtures/quest_progress_words.json` there holds both to the same words.

use std::sync::OnceLock;

use super::*;
use crate::tui::full_hold::amount;
use crate::tui::rig_doing::clock_left;

/// `progress` of a step: what the server counts now, of how many, and what is on its way.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct StepProgress {
    pub have: i64,
    pub need: i64,
    /// Agreed and not settled, or runs that are ordered and not collected.
    pub pending: i64,
    /// `buy` or `sell` for a trade, and `order`, `supply`, `working` or `collect` for an order at the works.
    pub stage: String,
}

impl StepProgress {
    #[must_use]
    pub fn read(raw: &Value) -> Option<Self> {
        Some(Self {
            have: raw["have"].as_i64()?,
            need: raw["need"].as_i64()?,
            pending: raw["pending"].as_i64().unwrap_or(0),
            stage: str_field(raw, "stage"),
        })
    }

    /// What is counted, and what is on its way.
    pub(super) fn agreed(&self) -> i64 {
        self.have.saturating_add(self.pending)
    }

    /// What the player has still to do.
    pub(super) fn left(&self) -> i64 {
        self.need.saturating_sub(self.agreed()).max(0)
    }
}

/// What the works feed says of the player's orders, with the game's clock at the answer.
#[derive(Clone, Copy, Debug)]
pub struct WorksFacts<'a> {
    pub orders: &'a Value,
    /// `now_ic` of that answer.
    pub answered_ic: Option<i64>,
    pub now_ic: Option<i64>,
    /// How many seconds the clock of the game goes in a real one.
    pub rate: i64,
}

/// The recipes and goods of the server, as every client reads them.
pub(in super::super) fn reference() -> &'static Value {
    static READ: OnceLock<Value> = OnceLock::new();
    READ.get_or_init(|| {
        let text = include_str!("../../../../../web/src/lib/tacsim/reference.json");
        serde_json::from_str(text).unwrap_or_default()
    })
}

/// Goods by their ids, with how much of each.
type Goods = Vec<(String, i64)>;

/// `20 t of metals and 5 t of carbon ore`. The quests name goods so, and the board by their labels.
fn goods(rows: &Goods) -> String {
    let rows = rows.iter().filter(|(_, qty)| *qty > 0);
    let mut said: Vec<String> = rows
        .map(|(good, qty)| {
            let unit = reference()["goods"][good.as_str()]["unit"]
                .as_str()
                .unwrap_or("t");
            format!("{} of {}", amount(*qty, unit), good.replace('_', " "))
        })
        .collect();
    let last = said.pop().unwrap_or_default();
    if said.is_empty() {
        last
    } else {
        format!("{} and {last}", said.join(", "))
    }
}

/// The player's own open orders of the recipe, the newest first, no more of them than the quest waits for.
fn orders_for<'a>(orders: &'a Value, recipe: &str, runs: i64) -> Vec<&'a Value> {
    let rows = orders.as_array().or_else(|| orders["rows"].as_array());
    let mut left = runs;
    let mut out = Vec::new();
    for order in rows.into_iter().flatten() {
        let is_ours =
            order["is_requester"] != false && order["beneficiary"]["kind"] != "organization";
        if left <= 0 || !order["closed"].is_null() || order["recipe"] != recipe || !is_ours {
            continue;
        }
        out.push(order);
        left -= order["quantity"].as_i64().unwrap_or(1);
    }
    out
}

/// What the orders still lack, by the bill of each. `None` when nobody has said.
fn lacking(orders: &[&Value]) -> Option<Goods> {
    let mut out = Goods::new();
    for order in orders.iter().filter(|it| it["phase"] == "booked") {
        let bill = order["bill"]
            .as_array()
            .or_else(|| order["bill"]["rows"].as_array());
        for line in bill.into_iter().flatten() {
            if let (Some(good), Some(short)) = (line["good"].as_str(), line["shortfall"].as_i64()) {
                let good = clean(good);
                match out.iter_mut().find(|(known, _)| *known == good) {
                    Some((_, qty)) => *qty = qty.saturating_add(short),
                    None => out.push((good, short)),
                }
            }
        }
    }
    out.iter().any(|(_, qty)| *qty > 0).then_some(out)
}

/// When the first of the orders that are worked on is done, by the clock of the game: a slot does so many units in
/// a day.
fn ready_ic(orders: &[&Value], answered_ic: Option<i64>) -> Option<i64> {
    let per_day = reference()["constants"]["work_units_per_day"].as_i64()?;
    let running = orders.iter().filter(|order| order["phase"] == "running");
    let left = running.filter_map(|order| {
        let left = order["total_units"].as_i64()? - order["progress_units"].as_i64()?;
        left.checked_mul(86_400)?.checked_div(per_day)
    });
    Some(answered_ic?.saturating_add(left.min()?))
}

impl QuestCheckpoint {
    /// What the numbers of the step count, or `None` for one that is met or that the server does not count.
    fn deed(&self) -> Option<(&StepProgress, &'static str)> {
        if self.checked || self.live_ready {
            return None;
        }
        let progress = self.progress.as_ref()?;
        let deed = match self.objective.as_ref()?.kind.as_str() {
            "trade" if progress.stage != "buy" => "sold",
            "market_sale" => "sold",
            "trade" | "market_purchase" => "bought",
            "surface_mine" => "mined",
            "works_order" => "collected",
            _ => return None,
        };
        Some((progress, deed))
    }

    /// Whether the server counts sales for the step now.
    pub(super) fn counts_sales(&self) -> bool {
        self.deed().is_some_and(|(_, deed)| deed == "sold")
    }

    /// Whether a purchase or a sale for the step is agreed and not settled. There is nowhere to go meanwhile.
    pub(super) fn is_settling(&self) -> bool {
        self.deed().is_some_and(|(progress, deed)| {
            progress.pending > 0 && ["bought", "sold"].contains(&deed)
        })
    }

    /// `12/20 sold`, or `Sold, payment settling...`. `None` when the server does not count the step.
    pub(super) fn progress_words(&self) -> Option<String> {
        let (progress, deed) = self.deed()?;
        let (agreed, need) = (progress.agreed(), progress.need);
        Some(match (self.is_settling(), deed) {
            (false, _) => format!("{}/{need} {deed}", progress.have),
            (true, _) if agreed < need => format!("{agreed}/{need} {deed}, payment settling..."),
            (true, "bought") => "Bought, payment settling...".to_owned(),
            (true, _) => "Sold, payment settling...".to_owned(),
        })
    }

    /// What the player does now for an order at the works, by its stage. `None` for another step, or an older server.
    fn works_words(&self, facts: Option<WorksFacts<'_>>) -> Option<String> {
        let objective = self
            .objective
            .as_ref()
            .filter(|it| it.kind == "works_order")?;
        let (progress, _) = self.deed()?;
        let id = objective.recipe.as_str();
        let recipe = &reference()["recipes"][id];
        let pending = progress.pending;
        let orders = facts.map_or_else(Vec::new, |it| orders_for(it.orders, id, pending));
        Some(match progress.stage.as_str() {
            "order" => {
                let runs = (progress.need - progress.agreed()).max(1);
                let label = recipe["label"].as_str().map(str::to_lowercase);
                let label = label.unwrap_or_else(|| id.replace('_', " "));
                let word = if runs == 1 { "run" } else { "runs" };
                format!("Order {runs} {word} of {label}")
            }
            "supply" => {
                let bill = lacking(&orders).unwrap_or_else(|| {
                    let inputs = recipe["inputs"].as_array().into_iter().flatten();
                    let of_all = inputs.filter_map(|input| {
                        let qty = input["qty"].as_i64()?.saturating_mul(pending);
                        Some((input["good"].as_str()?.to_owned(), qty))
                    });
                    of_all.collect()
                });
                let brings = Some(goods(&bill)).filter(|text| !text.is_empty());
                let brings = brings.unwrap_or_else(|| "what the order still needs".to_owned());
                format!("Bring {brings} to the works")
            }
            "working" => {
                let left = facts.and_then(|it| {
                    let (due, now) = ready_ic(&orders, it.answered_ic).zip(it.now_ic)?;
                    Some(clock_left(due, now, it.rate))
                });
                match left {
                    Some(time) if !time.is_empty() => {
                        format!("The works is busy: ready in {time}")
                    }
                    _ => "The works is busy".to_owned(),
                }
            }
            "collect" => {
                let done = orders.iter().filter(|order| order["phase"] == "delivered");
                let runs: i64 = done
                    .map(|order| order["quantity"].as_i64().unwrap_or(1))
                    .sum();
                let runs = if runs > 0 { runs } else { pending };
                let made = recipe["output"].as_str().zip(recipe["output_qty"].as_i64());
                let made = made
                    .map(|(good, qty)| goods(&vec![(good.to_owned(), qty.saturating_mul(runs))]));
                let made = made.filter(|text| !text.is_empty());
                format!(
                    "Collect {}",
                    made.as_deref().unwrap_or("what the works made")
                )
            }
            _ => return None,
        })
    }

    /// The line that tells the player what to do now, when the progress of the step says it better than its title.
    pub(super) fn step_words(&self, facts: Option<WorksFacts<'_>>) -> Option<String> {
        if self.is_settling() {
            self.progress_words()
        } else {
            self.works_words(facts)
        }
    }
}

/// The first step that is neither recorded nor met.
pub(super) fn next_unmet(steps: &[QuestCheckpoint]) -> Option<&QuestCheckpoint> {
    steps.iter().find(|cp| !cp.checked && !cp.live_ready)
}

/// What the player does next. The server sends the title of the step to do. Where it counts that step, the count says
/// it better.
pub(super) fn next_step(said: String, steps: &[QuestCheckpoint]) -> String {
    let step = next_unmet(steps).filter(|step| step.title == said);
    step.and_then(|step| step.step_words(None)).unwrap_or(said)
}

impl ActiveQuest {
    /// Whether the next step waits for a payment to settle. Until then nothing leads the player away.
    pub(super) fn is_settling(&self) -> bool {
        next_unmet(&self.checkpoints).is_some_and(QuestCheckpoint::is_settling)
    }

    /// Whether nothing is left to do but to record the last steps and to hand it in.
    pub(super) fn is_done(&self) -> bool {
        self.ready_to_finish
            || !self.checkpoints.is_empty() && next_unmet(&self.checkpoints).is_none()
    }

    /// The next step when it is an order at the works.
    #[must_use]
    pub fn works_step(&self) -> Option<&QuestCheckpoint> {
        next_unmet(&self.checkpoints).filter(|step| StepKind::of(Some(step), "") == StepKind::Works)
    }

    /// What is still to order at the works, as the works desk names it: `metals 5`.
    #[must_use]
    pub fn works_asks(&self) -> Option<String> {
        let step = self.works_step()?;
        let progress = step.progress.as_ref()?;
        let runs = progress.need - progress.agreed();
        (runs > 0).then(|| {
            step.objective
                .as_ref()
                .map(|it| format!("{} {runs}", it.recipe))
        })?
    }

    /// The line of the works with what its feed says. `None` where the server's own line stands: what the step
    /// asks for may be done, and only wait to be recorded.
    #[must_use]
    pub fn works_line(&self, facts: WorksFacts<'_>) -> Option<String> {
        let step = self.works_step()?;
        let is_ours = step.works_words(None).as_deref() == Some(self.next_step.as_str());
        step.works_words(Some(facts)).filter(|_| is_ours)
    }
}

impl QuestsSnapshot {
    /// The key of a quest that waits for the works: its desk, or the voyage there from anywhere else.
    pub(super) fn works_action(
        q: &ActiveQuest,
        port: Option<&str>,
    ) -> Option<QuestSuggestedAction> {
        let single = Self {
            active: vec![q.clone()],
            ..Default::default()
        };
        let to = single.active_destination_port(None)?;
        let is_away = q.ship.at.is_some_and(|at| at != ShipAt::Station);
        let elsewhere = port.is_some_and(|port| !port.to_ascii_lowercase().contains(&to.port_id));
        let (label, command) = if is_away || elsewhere {
            (
                format!("Plan {}", to.port_label),
                format!("+ship/plan {}", to.port_id),
            )
        } else {
            ("Open the Works".to_owned(), WORKS_COMMAND.to_owned())
        };
        Some(QuestSuggestedAction { label, command })
    }

    /// Whether the step that the tracked quest has in the room `entry` can be done in the room `id` too.
    #[must_use]
    pub fn serves_too(&self, tracked_key: Option<&str>, entry: &str, id: &str) -> bool {
        let quest = self.ordered_active(tracked_key).into_iter().next();
        let steps = quest.into_iter().flat_map(|q| &q.checkpoints);
        steps
            .filter(|cp| !cp.checked && !cp.live_ready && cp.room_entry == entry)
            .any(|cp| cp.also_rooms.iter().any(|room| room == id))
    }

    /// The other quests that only wait to be handed in, wherever the player is: a side quest must not hide the last
    /// step of the tour. Not those that can be turned in right here, which have a line of their own.
    fn ready_to_hand_in(
        &self,
        tracked: &str,
        stowage: Option<&QuestStowageTelemetry>,
    ) -> Vec<&ActiveQuest> {
        let is_ready = |q: &&ActiveQuest| {
            q.key != tracked && !q.can_finish_now && q.is_done() && !recovers(q, stowage)
        };
        self.active.iter().filter(is_ready).collect()
    }
}

/// Whether a rig with the ore of the quest has to come home first.
pub(super) fn recovers(q: &ActiveQuest, stowage: Option<&QuestStowageTelemetry>) -> bool {
    stowage
        .and_then(|st| QuestsSnapshot::hold_readiness_line_for(q, st))
        .is_some_and(|(txt, _)| txt.starts_with("[RECOVER RIG FIRST]"))
}

/// `[?] Ready to hand in: A Return Load for Ceres (Ilse Oduya-Brandt) (F11 -> t)`: the keys track it, and the rail
/// then has its way.
pub(super) fn ready_to_hand_in_line(
    snap: &QuestsSnapshot,
    tracked_key: Option<&str>,
    stowage: Option<&QuestStowageTelemetry>,
) -> Option<Line<'static>> {
    let tracked = snap.ordered_active(tracked_key).into_iter().next();
    let ready = snap.ready_to_hand_in(tracked.map_or("", |q| &q.key), stowage);
    let (first, more) = ready.split_first()?;
    let whom = match first.turn_in_name.as_str() {
        "" => String::new(),
        name => format!(" ({name})"),
    };
    let more = match more.len() {
        0 => String::new(),
        more => format!(" and {more} more"),
    };
    let keys = match snap.opens_on(tracked_key) {
        QuestTab::Active => "F11 -> t",
        _ => "F11",
    };
    let text = format!("[?] Ready to hand in: {}{whom}{more} ({keys})", first.title);
    let bold = Style::new().add_modifier(Modifier::BOLD);
    Some(Line::styled(text, bold.fg(Color::Green)))
}

#[cfg(test)]
mod tests {
    use serde_json::json;

    use super::*;
    use crate::tui::recorded_server::sample;

    fn step(kind: &str, case: &Value, over: Value) -> QuestCheckpoint {
        let mut cp = json!({
            "id": "step", "progress": case["progress"],
            "objective": { "kind": kind, "market": "ceres", "recipe": case["recipe"] },
        });
        for (key, value) in over.as_object().into_iter().flatten() {
            cp[key] = value.clone();
        }
        parse_checkpoints(Some(&json!([cp]))).remove(0)
    }

    #[test]
    fn how_far_a_step_has_come_reads_the_same_as_on_the_web() {
        let words = sample("../quest_progress_words.json");
        let cases = |kind: &str| words[kind].as_array().expect("cases").clone();
        for case in cases("steps") {
            let kind = case["kind"].as_str().expect("kind");
            let it = step(kind, &case, json!({}));
            let name = &case["name"];
            assert_eq!(
                it.progress_words().as_deref(),
                case["counts"].as_str(),
                "{name}"
            );
            assert_eq!(
                it.step_words(None).as_deref(),
                case["now"].as_str(),
                "{name}"
            );
            // What the server has recorded or met needs no count.
            for over in [json!({ "checked": true }), json!({ "live_ready": true })] {
                assert_eq!(step(kind, &case, over).progress_words(), None, "{name}");
            }
        }
        for case in cases("works") {
            let facts = case.get("orders").map(|orders| WorksFacts {
                orders,
                answered_ic: case["answered_ic"].as_i64(),
                now_ic: case["now_ic"].as_i64(),
                rate: 24,
            });
            let said = step("works_order", &case, json!({})).step_words(facts);
            assert_eq!(said.as_deref(), case["now"].as_str(), "{}", case["name"]);
        }
    }

    #[test]
    fn a_step_that_only_sells_says_so_at_its_port() {
        let case = json!({ "recipe": "" });
        let over = json!({
            "room_entry": "room.c08_chandlery",
            "objective": { "kind": "market_sale", "commodity": "structural_alloys", "quantity": 16 },
        });
        let step = step("market_sale", &case, over);
        let aboard = QuestStowageTelemetry {
            cargo_lots: vec![("structural_alloys".into(), String::new(), 16)],
            ..Default::default()
        };
        for (port, says) in [("ceres", "[SELL HERE]"), ("stickney", "[STOWED]")] {
            let badge = QuestsSnapshot::checkpoint_live_badge(&step, &aboard, Some(port));
            assert_eq!(badge.expect("a badge").0, says);
        }
    }
}
