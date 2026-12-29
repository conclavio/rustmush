//! **A sailing plan filed whole** (doc 53 Q-53-8, doc 53c §3.4): `+ship/order file` puts up to
//! 16 orders on the plan, or none. `+ship/order check` says what it would do and writes
//! nothing.
//!
//! Each order is one that `+ship/order` takes by itself, read by the same function. A plan is
//! checked for more, because it is there whole: that a listed route joins the port where each
//! departure runs to the one it names, that she has a place for what is bought, that a `fill` has its
//! departure, and that there is room for all of it.
//!
//! **Two guards** keep a plan from being filed for another state of things than the one it was made
//! for: `rev=` is the revision that its author saw, so the same plan is not filed twice, and `from=`
//! is the port where its first order is meant to run, so it is not filed for a ship that has left.
//!
//! The player reads lines. The connection that sent the command also gets one frame on `port.plan`,
//! with every order by its number, its refusal, and what the buys can spend, so that a client can ask
//! once more before it spends or departs (Q-53-7). It is no query: 16 orders do not fit in one.

use std::collections::BTreeMap;

use mush_core::{Audience, CanonicalId, CmdError, Ctx, DeliveryClass, ObjId, World};
use mush_economy::Amount;
use mush_proto::{OutputEvent, PanelFrameKind};
use serde_json::{Value, json};
use smol_str::SmolStr;

use crate::definitions::GoodsTable;
use crate::port::apply::{credit_scale, minor_of};
use crate::port::board::{label_of, money, unit_of};
use crate::port::capacity::{self, Compartment};
use crate::port::coop::{helm_of, name_of};
use crate::port::executor::{self, DepartShort, HELD_NO_DEPART, Trade};
use crate::port::orders::{
    self, MAX_ORDERS, ORDER_FIRES_NEXT, ORDERS_DARK, Orders, Qty, RunsAt, What,
};
use crate::port::ship::{HullView, compartments, hull_view, no_charter};
use crate::port::voyage::{self, NOTHING_WRITTEN};
use crate::port_feed_wire::{merged, port_of_venue_word};
use crate::port_fleet_feed::hulls::{admit_forecast, build_forecast_json, build_step_what_json};

/// The frame that answers `+ship/order file` and `+ship/order check`. It is pushed to the connection
/// that sent the command, and no query asks for it.
pub const PLAN_FEED: &str = "port.plan";
/// Its schema version.
pub const PLAN_SCHEMA_VERSION: u32 = 1;

/// The usage of both.
pub const DRAFT_USAGE: &str = "Usage: +ship/order file [rev=<n>] [from=<port>] <order>; <order>; … files the orders together, or none of them. +ship/order check takes the same and files nothing. An order is a sell, a buy, a depart, an await tv or a stop, as +ship/order takes it.";
/// More orders than a plan holds: `{m}`.
pub const DRAFT_LONG: &str = "A sailing plan holds 16 orders; this is {m}.";
/// No room for all of them: `{n}`, `{m}`.
pub const DRAFT_FULL: &str =
    "The sailing plan has room for {n} more orders, and this is {m}; strike some first.";
/// Filed or changed since its author looked: `{rev}`, `{asked}`.
pub const DRAFT_STALE: &str = "The sailing plan is at revision {rev}, and these orders were made for revision {asked}. See +ship/orders first: they may be filed already.";
/// The ship is not where its author thought: `{port}`, `{asked}`.
pub const DRAFT_ELSEWHERE: &str =
    "The first of these orders would run at {port}, and they were made for {asked}.";
/// The ship may dock anywhere: `{asked}`.
pub const DRAFT_ADRIFT: &str = "Nobody can say at which port the first of these orders would run, and they were made for {asked}.";
/// One order that is refused: `{n}`, `{why}`.
pub const DRAFT_REFUSED: &str = "Order {n} of these: {why}";
/// What follows them.
pub const DRAFT_NONE_FILED: &str = "None of them is filed.";
/// A good that no compartment takes: `{name}`, `{label}`.
pub const DRAFT_NO_PLACE: &str = "the {name} has no place for {label}.";
/// No listed route by that place: `{via}`, `{list}`.
pub const DRAFT_NO_VIA: &str = "no route there calls at {via}{list}.";
/// All of them filed: `{ids}`, `{rev}`.
pub const DRAFT_FILED: &str = "Filed together: {ids}. The sailing plan is at revision {rev}.";
/// None refused: `{m}`.
pub const DRAFT_GOOD: &str = "These can be filed together ({m}):";
/// What the buys can spend, all with a limit: `{most}`.
pub const DRAFT_SPENDS: &str = "The buys spend {most} at most.";
/// Some have a limit: `{most}`, `{n}`.
pub const DRAFT_SPENDS_MORE: &str =
    "The buys with a max= spend {most} at most. {n} without one pay what the board asks.";
/// None has.
pub const DRAFT_SPENDS_OPEN: &str = "The buys have no max=, so they pay what the board asks.";

/// The first departure cannot leave as things stand: `{port}`, `{lacks}`.
pub const DRAFT_SHORT: &str = "As things stand she cannot leave for {port}: she lacks {lacks}. The plan waits there until she has it.";
/// It never can, at this load: `{port}`, `{why}`.
pub const DRAFT_NEVER: &str =
    "As things stand she cannot leave for {port}: {why} +ship/plan says what would do.";
/// The same orders with the stores bought first: `{line}`.
pub const DRAFT_WITH_FILL: &str = "This buys it first: +ship/order file {line}";
/// The same, once the orders are filed: `{line}`.
pub const DRAFT_WITH_FILL_AGAIN: &str =
    "To buy it first: +ship/order clear, then +ship/order file {line}";

/// A plan as it was typed.
pub(crate) struct Asked<'a> {
    /// Whether it is to be filed, or only checked.
    files: bool,
    /// What follows the word.
    text: &'a str,
}

/// The plan in the arguments of `+ship/order`, when they are one.
pub(crate) fn asked(raw: &str) -> Option<Asked<'_>> {
    let raw = raw.trim();
    let (word, text) = raw.split_once(char::is_whitespace).unwrap_or((raw, ""));
    let files = word.eq_ignore_ascii_case("file");
    (files || word.eq_ignore_ascii_case("check")).then_some(Asked { files, text })
}

/// Why a plan is refused.
enum Refused {
    /// All of it, before its orders are looked at, or for want of room.
    Whole(String),
    /// For these orders.
    Orders,
}

impl From<CmdError> for Refused {
    fn from(refusal: CmdError) -> Self {
        Refused::Whole(refusal.to_string())
    }
}

/// One order of a plan, as far as it was read.
struct Row<'a> {
    text: &'a str,
    what: Result<What, String>,
    /// The number it has, or would have, in the sailing plan.
    id: Option<u32>,
}

impl Row<'_> {
    /// Whether it is a departure that was not read, so that it is missing between the others.
    fn is_lost_departure(&self) -> bool {
        let word = self.text.split_whitespace().next();
        self.id.is_none() && word.is_some_and(|word| word.eq_ignore_ascii_case("depart"))
    }
}

/// What was made of a plan.
struct Draft<'a> {
    hull: Option<ObjId>,
    /// The revision that the sailing plan was found at.
    rev: Option<u64>,
    rows: Vec<Row<'a>>,
    /// The sailing plan with the orders on it.
    plan: Option<Orders>,
    /// Where the first of them runs.
    first_at: Option<RunsAt>,
}

/// `rev=` and `from=` before the first order.
#[derive(Default)]
struct Guards {
    rev: Option<u64>,
    from: Option<CanonicalId>,
}

/// The guards of a plan, and its orders.
fn read_text<'a>(w: &World, mut text: &'a str) -> Result<(Guards, Vec<&'a str>), Refused> {
    let usage = || Refused::Whole(DRAFT_USAGE.to_owned());
    let mut guards = Guards::default();
    loop {
        text = text.trim_start();
        let (word, rest) = text.split_once(char::is_whitespace).unwrap_or((text, ""));
        let lower = word.to_ascii_lowercase();
        if let Some(rev) = lower.strip_prefix("rev=") {
            let rev = rev.parse().map_err(|_| usage())?;
            if guards.rev.replace(rev).is_some() {
                return Err(usage());
            }
        } else if let Some(port) = lower.strip_prefix("from=") {
            let port = orders::match_port(w, port).map_err(Refused::Whole)?;
            if guards.from.replace(port).is_some() {
                return Err(usage());
            }
        } else {
            break;
        }
        text = rest;
    }
    let text = text.trim_end();
    let text = text.strip_suffix(';').unwrap_or(text);
    let texts: Vec<&str> = text.split(';').map(str::trim).collect();
    if text.is_empty() {
        return Err(usage());
    }
    if texts.len() > MAX_ORDERS {
        let line = DRAFT_LONG.replace("{m}", &texts.len().to_string());
        return Err(Refused::Whole(line));
    }
    Ok((guards, texts))
}

/// Why `via` is no place on the way, when it is none.
fn via_refused(w: &World, routes: &[CanonicalId], via: Option<&CanonicalId>) -> Option<String> {
    let via = via?;
    let places = voyage::via_options(w, routes);
    if places.contains(via) {
        return None;
    }
    let label = |place: &CanonicalId| voyage::waypoint_label(w, place);
    let list: Vec<String> = places.iter().map(label).collect();
    let list = if list.is_empty() {
        String::new()
    } else {
        format!("; one calls at {}", list.join(", "))
    };
    Some(
        DRAFT_NO_VIA
            .replace("{via}", &label(via))
            .replace("{list}", &list),
    )
}

/// **What only a whole plan can be asked**: why the order at queue place `index` of `plan`, which runs
/// at `at`, cannot be carried out in it, whatever the boards, the tank and the sky are then. `all` is
/// whether every departure of the draft is on it.
fn misfit(
    w: &World,
    goods: &GoodsTable,
    comps: &[Compartment],
    plan: &Orders,
    index: usize,
    (at, all): (Option<&RunsAt>, bool),
) -> Option<String> {
    match &plan.orders.get(index)?.what {
        What::Buy { good, qty, .. } => {
            if capacity::compartment_for(goods, comps, good).is_none() {
                return Some(
                    DRAFT_NO_PLACE
                        .replace("{name}", &name_of(w, plan.hull))
                        .replace("{label}", &label_of(goods, good)),
                );
            }
            let mut after = plan.orders.iter().skip(index);
            let sails = after.any(|order| matches!(order.what, What::Depart { .. }));
            (*qty == Qty::Fill && all && !sails).then(|| HELD_NO_DEPART.to_owned())
        }
        What::Depart { to, via, .. } => {
            let venue = at?.venue.as_ref()?;
            let ports = voyage::lane_ports(w);
            let (def, _) = ports.iter().find(|(def, _)| def.venue == *venue)?;
            match def.routes.get(to).filter(|routes| !routes.is_empty()) {
                None => Some(executor::no_route_line(w, def)),
                Some(routes) => via_refused(w, routes, via.as_ref()),
            }
        }
        What::Sell { .. } | What::Stop | What::AwaitTv { .. } => None,
    }
}

/// Read `asked` and put its orders on the plan of the actor's ship, in `draft`. Nothing is written.
fn work_out<'a>(ctx: &Ctx<'_>, asked: &Asked<'a>, draft: &mut Draft<'a>) -> Result<(), Refused> {
    let (w, actor): (&World, ObjId) = (ctx.w, ctx.actor);
    if let Some(line) = crate::field::crew::refusal(w, actor, crate::field::crew::Gate::Operate) {
        return Err(Refused::Whole(line));
    }
    let helm = helm_of(w, actor).ok_or_else(|| no_charter(w, actor))?;
    let hull = helm.hull;
    draft.hull = Some(hull);
    let existing = orders::filing_open(w, actor, hull)?.cloned();
    let dark = || Refused::Whole(ORDERS_DARK.replace("{name}", &name_of(w, hull)));
    let (goods, view) = (orders::goods_of(w), hull_view(w, hull));
    let (goods, view) = goods.zip(view).ok_or_else(dark)?;
    let (guards, texts) = read_text(w, asked.text)?;

    draft.rows = texts
        .into_iter()
        .map(|text| Row {
            text,
            what: orders::parse_order(w, goods, (hull, actor), text).map_err(|e| e.to_string()),
            id: None,
        })
        .collect();
    let mut plan =
        existing.unwrap_or_else(|| Orders::fresh(hull, actor, orders::seed_next_id(ctx, hull)));
    draft.rev = Some(plan.rev);
    if let Some(rev) = guards.rev.filter(|rev| *rev != plan.rev) {
        let line = DRAFT_STALE
            .replace("{rev}", &plan.rev.to_string())
            .replace("{asked}", &rev.to_string());
        return Err(Refused::Whole(line));
    }
    let queued = plan.orders.iter().filter(|o| orders::unfinished(o.state));
    let room = MAX_ORDERS.saturating_sub(queued.count());
    if draft.rows.len() > room {
        let line = DRAFT_FULL
            .replace("{n}", &room.to_string())
            .replace("{m}", &draft.rows.len().to_string());
        return Err(Refused::Whole(line));
    }
    for row in &mut draft.rows {
        if let Ok(what) = &row.what {
            row.id = Some(orders::append(w, &mut plan, what.clone())?);
        }
    }
    // Where each runs. Behind a departure that was not read nobody knows it.
    let ports = orders::ports_of_orders(w, &plan);
    let port_of = |id: u32| {
        let at = plan.position(id)?;
        Some((at, ports.get(at)?.as_ref()))
    };
    let first = draft.rows.first().and_then(|row| row.id);
    draft.first_at = first.and_then(port_of).and_then(|(_, at)| at.cloned());
    if let Some(from) = guards.from.filter(|_| first.is_some()) {
        let made_for = voyage::venue_name(w, &from);
        let line = match &draft.first_at {
            Some(at) if at.venue.as_ref() == Some(&from) => None,
            Some(at) => Some(DRAFT_ELSEWHERE.replace("{port}", &at.name)),
            None => Some(DRAFT_ADRIFT.to_owned()),
        };
        if let Some(line) = line {
            return Err(Refused::Whole(line.replace("{asked}", &made_for)));
        }
    }
    let comps: Vec<Compartment> = compartments(&view).into_iter().map(|(_, c)| c).collect();
    let all = !draft.rows.iter().any(Row::is_lost_departure);
    let mut known = true;
    for row in &mut draft.rows {
        let Some((index, at)) = row.id.and_then(port_of) else {
            known = known && !row.is_lost_departure();
            continue;
        };
        let at = at.filter(|_| known);
        if let Some(why) = misfit(w, goods, &comps, &plan, index, (at, all)) {
            row.what = Err(why);
        }
    }
    if draft.rows.iter().any(|row| row.what.is_err()) {
        return Err(Refused::Orders);
    }
    draft.plan = Some(plan);
    Ok(())
}

/// The most that a buy can pay, in minor units: its price limit for all that it asks for, and a full
/// tank or locker for a `fill`. `None` for a buy with no limit.
fn most_of(w: &World, goods: &GoodsTable, view: &HullView<'_>, what: &What) -> Option<i64> {
    let What::Buy {
        good,
        qty,
        max_major,
        ..
    } = what
    else {
        return None;
    };
    let limit = minor_of((*max_major)?, credit_scale(w))?;
    let units = match qty {
        Qty::Units(n) => *n,
        Qty::Fill | Qty::All => {
            let comps: Vec<Compartment> = compartments(view).into_iter().map(|(_, c)| c).collect();
            let comp = capacity::compartment_for(goods, &comps, good)?;
            capacity::max_more(goods, &comp, &BTreeMap::new(), good)
                .ok()?
                .0
        }
    };
    limit.checked_mul(i64::try_from(units).ok()?)
}

/// What the buys of a plan can spend.
#[derive(Default)]
struct Spend {
    buys: usize,
    /// The buys with no price limit.
    open: usize,
    /// What the others can pay, all together.
    most: i64,
}

impl Spend {
    fn line(&self, w: &World) -> Option<String> {
        if self.buys == 0 {
            return None;
        }
        if self.open == self.buys {
            return Some(DRAFT_SPENDS_OPEN.to_owned());
        }
        let line = if self.open == 0 {
            DRAFT_SPENDS
        } else {
            DRAFT_SPENDS_MORE
        };
        Some(
            line.replace("{most}", &money(w, Amount::from_minor(self.most)))
                .replace("{n}", &self.open.to_string()),
        )
    }
}

/// An amount and its text, under `{name}_minor` and `{name}_text`.
fn amount(w: &World, name: &str, minor: Option<i64>) -> Value {
    json!({
        format!("{name}_minor"): minor,
        format!("{name}_text"): minor.map(|minor| money(w, Amount::from_minor(minor))),
    })
}

/// What the frame says of the plan as a whole.
struct Answer<'a> {
    files: bool,
    filed: bool,
    refused: Option<&'a str>,
}

/// The frame, and what the buys can spend. The forecasts are of what is only checked: once it is filed,
/// `port.fleet` has them.
fn answer_json(ctx: &Ctx<'_>, draft: &Draft<'_>, answer: &Answer<'_>) -> (Value, Spend) {
    let w: &World = ctx.w;
    let goods = orders::goods_of(w);
    let view = draft.hull.and_then(|hull| hull_view(w, hull));
    let mut forecasts_from_utc = None;
    let mut forecasts: BTreeMap<u32, Result<Trade, String>> = match (&draft.plan, &view) {
        (Some(plan), Some(view)) if !answer.files => executor::forecasts(ctx, view, plan, || {
            admit_forecast(w, ctx.actor)
                .map_err(|from| forecasts_from_utc = from)
                .is_ok()
        }),
        _ => BTreeMap::new(),
    };
    let mut spend = Spend::default();
    let rows: Vec<Value> = (1..)
        .zip(&draft.rows)
        .map(|(number, row)| {
            let what = row.what.as_ref().ok();
            let most = match (goods, &view, what) {
                (Some(goods), Some(view), Some(what)) => most_of(w, goods, view, what),
                _ => None,
            };
            if let Some(What::Buy { .. }) = what {
                spend.buys = spend.buys.saturating_add(1);
                match most {
                    Some(most) => spend.most = spend.most.saturating_add(most),
                    None => spend.open = spend.open.saturating_add(1),
                }
            }
            let forecast = row.id.and_then(|id| forecasts.remove(&id));
            let sent = json!({
                "number": number,
                "typed_text": row.text,
                "id": row.id.filter(|_| answer.filed),
                "summary": what.zip(goods).map(|(what, goods)| orders::order_summary(w, goods, what)),
                "what": what.map(|what| build_step_what_json(w, what)),
                "forecast": forecast.map(|trade| build_forecast_json(w, trade)),
                "refused_text": row.what.as_ref().err(),
            });
            merged(sent, amount(w, "most", most))
        })
        .collect();
    let first_at = draft.first_at.as_ref();
    let venue = first_at.and_then(|at| at.venue.as_ref());
    let limited = spend.buys > spend.open;
    let departs = draft
        .rows
        .iter()
        .any(|row| matches!(row.what, Ok(What::Depart { .. })));
    let kind = if spend.buys > 0 {
        "spending"
    } else if departs {
        "ending"
    } else {
        "plain"
    };
    let frame = json!({
        "schema": { "id": PLAN_FEED, "version": PLAN_SCHEMA_VERSION },
        "enabled": true,
        "now_ic": w.world_ic_now().at,
        "now_utc": w.now(),
        "ic_rate": w.world_timeline().current().rate,
        "act": if answer.files { "file" } else { "check" },
        "act_kind": kind,
        "filed": answer.filed,
        "refused_text": answer.refused,
        "refused_count": draft.rows.iter().filter(|row| row.what.is_err()).count(),
        "hull_id": draft.hull.map(|hull| hull.to_string()),
        "hull_name": draft.hull.map(|hull| name_of(w, hull)),
        "from": port_of_venue_word(w, venue.map(CanonicalId::as_str)),
        "rev": draft.plan.as_ref().map(|plan| plan.rev).or(draft.rev),
        "unlimited_buy_count": spend.open,
        "forecasts_from_utc": forecasts_from_utc,
        "orders": rows,
    });
    let total = amount(w, "most", limited.then_some(spend.most));
    (merged(frame, total), spend)
}

/// Send `data` to the connection that sent the command. A refusal passes as its error line does: what a
/// refused command says of a success is dropped.
fn send(ctx: &mut Ctx<'_>, data: Value, refused: bool) {
    let Some(conn) = ctx.w.dispatching_conn() else {
        return;
    };
    let class = if refused {
        DeliveryClass::OnAbort
    } else {
        DeliveryClass::OnCommit
    };
    ctx.out.push_classified(
        class,
        Audience::Conn(conn),
        OutputEvent::Panel {
            feed: SmolStr::new_static(PLAN_FEED),
            kind: PanelFrameKind::Keyframe,
            data,
        },
    );
}

/// **What the player is told when the plan's first departure is among `rows` and cannot leave as things
/// stand**: what she lacks, and the same orders with it bought first. That line is left out where the
/// port does not sell it, and for `filed` orders that others stand before.
fn short_lines(
    w: &World,
    short: &DepartShort,
    (rows, plan): (&[Row<'_>], &Orders),
    filed: bool,
) -> Vec<String> {
    let of_port = |line: &str| line.replace("{port}", &short.port);
    let lacks = match &short.lacks {
        Ok(lacks) => lacks,
        Err(why) => return vec![of_port(DRAFT_NEVER).replace("{why}", why)],
    };
    let (Some(goods), Some(depart)) = (
        orders::goods_of(w),
        rows.iter().position(|row| row.id == Some(short.id)),
    ) else {
        return Vec::new();
    };
    let told: Vec<String> = lacks
        .iter()
        .map(|(good, n)| format!("{n} {} of {}", unit_of(goods, good), label_of(goods, good)))
        .collect();
    let mut lines = vec![of_port(DRAFT_SHORT).replace("{lacks}", &told.join(" and "))];
    let open = plan.orders.iter().filter(|o| orders::unfinished(o.state));
    if !short.sold_here || filed && open.count() > rows.len() {
        return lines;
    }
    // Before the first cargo, so that the port keeps the money back for it, and in the place of any buy
    // that is too small.
    let is_lacked = |good: &CanonicalId| lacks.iter().any(|(lacked, _)| lacked == good);
    let mut line: Vec<String> = Vec::new();
    let mut filled = false;
    for (at, row) in rows.iter().enumerate() {
        let bought = match &row.what {
            Ok(What::Buy { good, .. }) => Some(good),
            _ => None,
        };
        if !filled && (bought.is_some() || at == depart) {
            line.extend(lacks.iter().map(|(good, _)| format!("buy {good} fill")));
            filled = true;
        }
        if at > depart || !bought.is_some_and(is_lacked) {
            line.push(row.text.to_owned());
        }
    }
    let with_fill = if filed {
        DRAFT_WITH_FILL_AGAIN
    } else {
        DRAFT_WITH_FILL
    };
    lines.push(with_fill.replace("{line}", &line.join("; ")));
    lines
}

/// `order 4`, or `orders 4 to 9`: they are numbered without a gap.
fn ids_text(rows: &[Row<'_>]) -> String {
    let id = |row: Option<&Row<'_>>| row.and_then(|row| row.id).unwrap_or_default();
    let (first, last) = (id(rows.first()), id(rows.last()));
    if first == last {
        format!("order {first}")
    } else {
        format!("orders {first} to {last}")
    }
}

/// **`+ship/order file` and `+ship/order check`.** Everything is checked before the one write, so a plan
/// with one bad order leaves the sailing plan as it was.
///
/// # Errors
///
/// The refusal: one line for the plan, or one for each order that is wrong.
pub(crate) fn draft_cmd(ctx: &mut Ctx<'_>, asked: &Asked<'_>) -> Result<(), CmdError> {
    let mut draft = Draft {
        hull: None,
        rev: None,
        rows: Vec::new(),
        plan: None,
        first_at: None,
    };
    let mut done = work_out(ctx, asked, &mut draft);
    if done.is_ok()
        && asked.files
        && let Some(plan) = &mut draft.plan
    {
        done = orders::write_edit(ctx, plan).map_err(Refused::from);
        if done.is_err() {
            draft.plan = None;
        }
    }
    let (whole, lines) = match done {
        Ok(()) => (None, None),
        Err(Refused::Whole(line)) => (Some(line.clone()), Some(line)),
        Err(Refused::Orders) => {
            let mut lines: Vec<String> = (1..)
                .zip(&draft.rows)
                .filter_map(|(n, row): (u32, _)| {
                    let why = row.what.as_ref().err()?;
                    let line = DRAFT_REFUSED.replace("{n}", &n.to_string());
                    Some(line.replace("{why}", why))
                })
                .collect();
            lines.push(DRAFT_NONE_FILED.to_owned());
            (None, Some(lines.join("\n")))
        }
    };
    let answer = Answer {
        files: asked.files,
        filed: asked.files && lines.is_none(),
        refused: whole.as_deref(),
    };
    let (frame, spend) = answer_json(ctx, &draft, &answer);
    let mut said: Vec<String> = Vec::new();
    if let Some(plan) = draft.plan.as_ref().filter(|_| lines.is_none()) {
        if asked.files {
            said.push(
                DRAFT_FILED
                    .replace("{ids}", &ids_text(&draft.rows))
                    .replace("{rev}", &plan.rev.to_string()),
            );
            said.extend(draft.rows.iter().filter_map(|row| {
                let late = row
                    .id
                    .and_then(|id| executor::hour_out_of_reach(ctx, plan, id));
                late.or_else(|| orders::hour_may_cost(row.what.as_ref().ok()?))
            }));
        } else {
            said.push(DRAFT_GOOD.replace("{m}", &draft.rows.len().to_string()));
            for (n, row) in (1..).zip(&draft.rows) {
                let n: u32 = n;
                if let (Ok(what), Some(goods)) = (&row.what, orders::goods_of(ctx.w)) {
                    said.push(format!(
                        "  {n}. {}",
                        orders::order_summary(ctx.w, goods, what)
                    ));
                }
            }
        }
        said.extend(spend.line(ctx.w));
        let short = hull_view(ctx.w, plan.hull)
            .and_then(|view| executor::first_departure_short(ctx, &view, plan))
            .filter(|short| draft.rows.iter().any(|row| row.id == Some(short.id)));
        if let Some(short) = &short {
            said.extend(short_lines(ctx.w, short, (&draft.rows, plan), asked.files));
        }
        let fires = |id: &u32| {
            short.as_ref().is_none_or(|short| short.id != *id)
                && orders::fires_next(ctx.w, plan, *id)
        };
        let first = draft.rows.first().and_then(|row| row.id);
        if !asked.files {
            said.push(NOTHING_WRITTEN.to_owned());
        } else if let Some(id) = first.filter(fires) {
            said.push(ORDER_FIRES_NEXT.replace("{n}", &id.to_string()));
        }
    }
    send(ctx, frame, lines.is_some());
    match lines {
        Some(refused) => Err(CmdError::msg(refused)),
        None => {
            for line in said {
                orders::say(ctx, line);
            }
            Ok(())
        }
    }
}
