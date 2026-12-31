//! **`+bay`** (doc 31 UD.4c's player surface, as doc 36 cuts GC.8a and GC.8b build it): the
//! doll, the quote, the order, its cancel, berth and stow, fitting a part from the hold,
//! stripping a part and scrapping a hull.
//!
//! - `+bay <hull>` (or `/quote`): the doll (each section's condition and points, each part's
//!   condition and rounds), where the hull stands, the work there and its price with the goods
//!   it draws from the carrier's hold, the work that needs a workshop, and its open or last
//!   order.
//! - `+bay/order <hull>=<work>`: `all`, a kind (`armor`, `rebuild`, `mend`, `unjam`,
//!   `replace`, `rearm`), a section or part, or one job by both (`unjam:cannon`),
//!   comma-separated.
//! - `+bay/fit <hull>=<slot> <lot|part>`: replace a part from a lot in the carrier's hold (doc 39 cut IN.11: or the part's good, its first free lot).
//! - `+bay/strip <hull>=<part>`, `+bay/scrap <hull>`, `+bay/return <hull>` (doc 39 cut IN.8).
//! - `+bay/cancel <hull>`, `+bay/berth <hull>`, `+bay/stow <hull>`.
//!
//! A hull is named by `#<id>` or by its name in the room the actor stands in.

use mush_core::{CmdError, Ctx, ObjId};
use mush_tactics::CellAddr;
use mush_tactics::field_ops::{ComponentCondition, OperationalState, SectionCondition};
use mush_tactics::unit::{ComponentId, SectionId};

use super::{BayHullState, BayJob, BayQuote, FacilityClass, OrderStatus, quote_here};
use crate::port::coop::{money_minor, say};
use crate::port_tick::Reads;
use crate::store::TacsimStore;

/// The verb.
pub const BAY_VERB: &str = "+bay";
/// Its switches.
pub const BAY_SWITCHES: [&str; 9] = [
    "quote", "order", "cancel", "berth", "stow", "fit", "strip", "scrap", "return",
];
/// The grammar.
pub const BAY_USAGE: &str = "Usage: +bay[/quote] <hull>, +bay/order <hull>=<work>, \
                             +bay/fit <hull>=<slot> <lot>, +bay/strip <hull>=<part>, \
                             +bay/scrap <hull>, +bay/return <hull>, +bay/cancel <hull>, \
                             +bay/berth <hull>, +bay/stow <hull>[=<carrier>]";
/// The help text.
pub const BAY_HELP: &str = "+bay <hull> quotes the work on a hull where it stands: a carrier's \
    vehicle bay does armor, mending, unjamming and recharging at twice the time; a port \
    workshop does everything, rebuilt sections and new parts too. +bay/order <hull>=<work> pays \
    the fee into escrow and holds the hull until the work is done on the IC clock \
    (all, armor, rebuild, mend, unjam, replace, rearm, a section or part, or one job by both, \
    as unjam:cannon). +bay/cancel \
    releases the fee. At a port's workshop, +bay/berth <hull> takes a hull out of your docked \
    carrier's bay and +bay/stow <hull> puts it back; +bay/stow <hull>=<carrier> puts it in a     free slot of another carrier of yours docked here, as a hull the yard built for you. Munitions come from the carrier's hold \
    when the work is done; armor and rebuilds draw from the hull's bale, which the first repair \
    opens with a tonne each of structural alloys and industrial parts from the hold, topped up \
    by the tonne when it runs short. Away from port a carrier's bay works from her own hold for \
    no fee, and waits while a field is open on her site. In a workshop, or in a carrier's bay \
    away from port, +bay/fit <hull>=<slot> <lot> fits a traced part from the hold into any slot \
    of its kind (a hot part is refused). In a workshop, +bay/strip \
    <hull>=<part> takes a part \
    off into the hold, and the title holder's +bay/scrap <hull> breaks the hull up: her whole \
    tonnes of alloys and her parts go into the holder's scrap here, and the holder sells them \
    to the workshop on the market, for a fifth of what she is worth less her parts for the \
    structure and the parts' used value less their removal. Scrap is paid by the whole tonne: \
    what is under a tonne stays in the workshop's bale, and with no whole tonne nothing is paid. \
    The holder's +bay/return \
    <hull> sells her bale's unused kilograms back to the workshop at the reference, the same \
    way. A ship docked at a port with a workshop is her own bay: +bay <ship> quotes \
    her space magazines too, and +bay/order <ship>=rearm loads them with torpedoes, spinal \
    rounds, point-defense boxes and decoy canisters from her hold, buying what her hold lacks from the \
    workshop's stores at the goods' price, in whole units (a box is 500 rounds). \
    Of a hull that you only stand by, or are held aboard, +bay tells her condition, her sections \
    and her parts, and no quote.";

/// **The first free lot of the part `good` in the carrier's hold that serves `hull`** (doc 39
/// cut IN.11): held by no sale or order, in lot order.
///
/// # Errors
///
/// The bay takes no order on the hull from the actor, no hold serves them, or it carries no free lot
/// of that part.
fn part_lot_named(ctx: &Ctx<'_>, hull: ObjId, good: &str) -> Result<mush_inventory::LotId, String> {
    let bench = super::order_gate(ctx, ctx.actor, hull)?;
    let good = mush_core::CanonicalId::new(good).map_err(|_| "That is not a lot.".to_owned())?;
    let goods = [good.clone()].into();
    super::loose_parts(ctx, ctx.actor, hull, &bench, &goods)?
        .into_iter()
        .map(|(lot, ..)| lot)
        .find(|lot| !matches!(super::act::lot_hold(ctx, *lot), Ok(Some(_))))
        .ok_or_else(|| format!("The carrier's hold carries no {good} to fit."))
}

/// `#<id>`, or a thing of that name in the actor's room — never a scrapped shell by name (doc
/// 36a P1-7).
fn hull_named(ctx: &Ctx<'_>, word: &str) -> Result<ObjId, String> {
    let word = word.trim();
    if let Some(id) = word.strip_prefix('#').and_then(|n| n.parse::<u32>().ok()) {
        return Ok(ObjId(id));
    }
    let here = ctx
        .w
        .get(ctx.actor)
        .and_then(|o| o.location)
        .ok_or(super::NO_HULL)?;
    if let Some(found) = ctx.w.contents_of(here).iter().copied().find(|id| {
        ctx.w
            .get(*id)
            .is_some_and(|o| !o.kind.is_actor() && o.name.eq_ignore_ascii_case(word))
            && !super::scrapped(ctx.w, *id)
    }) {
        return Ok(found);
    }
    if let Some(helm) = crate::port::coop::helm_of(ctx.w, ctx.actor)
        .map(|h| h.hull)
        .or_else(|| crate::space::commands::hull_aboard_for_actor(ctx.w, ctx.actor))
        && !super::scrapped(ctx.w, helm)
        && (word.eq_ignore_ascii_case("ship")
            || word.eq_ignore_ascii_case("dray")
            || word.eq_ignore_ascii_case(&crate::port::coop::name_of(ctx.w, helm)))
    {
        return Ok(helm);
    }
    Err(super::NO_HULL.to_owned())
}

/// **A carrier by `#<id>`, her name or her mark** (doc 39 cut IN.9): any hull the bay's carrier
/// scan names (programme, yard and commissioned rows); the stow checks she is docked here.
fn carrier_named(ctx: &Ctx<'_>, word: &str) -> Result<ObjId, String> {
    let word = word.trim();
    if let Some(id) = word.strip_prefix('#').and_then(|n| n.parse::<u32>().ok()) {
        return Ok(ObjId(id));
    }
    super::bay_carriers(ctx.w)
        .into_iter()
        .find(|hull| {
            ctx.w.get(*hull).is_some_and(|o| {
                o.name.eq_ignore_ascii_case(word)
                    || o.aliases
                        .iter()
                        .any(|alias| alias.eq_ignore_ascii_case(word))
            })
        })
        .ok_or_else(|| "There is no such carrier.".to_owned())
}

/// **The doll** (UD.4c's damage view): a hull's state, and each section with the parts it holds.
pub(crate) struct Doll {
    pub state: OperationalState,
    pub sections: Vec<DollSection>,
}

/// One section of the doll.
pub(crate) struct DollSection {
    pub section: SectionId,
    pub condition: SectionCondition,
    /// The points it has, and the points of a whole one.
    pub points: (i64, i64),
    pub parts: Vec<DollPart>,
}

/// One part of the doll.
pub(crate) struct DollPart {
    pub component: ComponentId,
    /// None when nobody assessed it.
    pub condition: Option<ComponentCondition>,
    /// The rounds in its magazine and the most it holds, for a part that has one.
    pub rounds: Option<(i64, i64)>,
}

/// `hull`'s doll, none for what is no unit or has a design that nobody knows.
pub(crate) fn doll(w: &mush_core::World, hull: ObjId) -> Option<Doll> {
    let (unit, _, anatomy) = super::unit_parts(w, hull).ok()?;
    let assessment = mush_tactics::field_ops::assess_tactical_unit(&unit, &anatomy);
    let mut sections = Vec::new();
    for (section, condition) in &assessment.section_conditions {
        let points = unit
            .cells()
            .filter(|(addr, _)| match addr {
                CellAddr::Section { cell: cid, .. }
                    if cid.as_str() == crate::definitions::unit::HEAT_CELL
                        || cid.as_str() == crate::definitions::unit::HEAT_SINK_CELL =>
                {
                    false
                }
                CellAddr::Section { section: s, .. } | CellAddr::Facet { section: s, .. } => {
                    s == section
                }
                _ => false,
            })
            .fold((0i64, 0i64), |(c, m), (_, cell)| {
                (
                    c.saturating_add(cell.current.saturating_sub(cell.min)),
                    m.saturating_add(cell.max.saturating_sub(cell.min)),
                )
            });
        let mut parts = Vec::new();
        for (component, state) in unit.components() {
            if mush_tactics::field_ops::install_point_section(&state.install) != Some(section) {
                continue;
            }
            let rounds = anatomy
                .weapon_ammo_cell
                .as_ref()
                .filter(|_| anatomy.weapon_components.contains(component))
                .and_then(|cell| {
                    unit.cell(&CellAddr::Component {
                        component: component.clone(),
                        cell: cell.clone(),
                    })
                })
                .map(|cell| (cell.current, cell.max));
            parts.push(DollPart {
                component: component.clone(),
                condition: assessment.component_conditions.get(component).copied(),
                rounds,
            });
        }
        sections.push(DollSection {
            section: section.clone(),
            condition: *condition,
            points,
            parts,
        });
    }
    Some(Doll {
        state: assessment.state,
        sections,
    })
}

/// The doll as `+bay` prints it.
fn doll_lines(w: &mush_core::World, hull: ObjId) -> Vec<String> {
    let Some(doll) = doll(w, hull) else {
        return Vec::new();
    };
    let mut lines = vec![format!("  Condition: {}.", doll.state.as_str())];
    for section in &doll.sections {
        let (current, max) = section.points;
        lines.push(format!(
            "    {:<28} {:<10} {current:>5}/{max}",
            section.section.as_str(),
            section.condition.as_str()
        ));
        for part in &section.parts {
            let condition = part.condition.map_or("unknown", |c| c.as_str());
            let rounds = part
                .rounds
                .map(|(current, max)| format!(" {current}/{max} rounds"))
                .unwrap_or_default();
            lines.push(format!(
                "      {:<26} {condition}{rounds}",
                part.component.as_str()
            ));
        }
    }
    lines
}

fn hours(secs: i64) -> String {
    let minutes = secs.div_euclid(60);
    format!("{}h{:02}", minutes.div_euclid(60), minutes.rem_euclid(60))
}

/// **What a taken order says**: its jobs, the fee held and the IC time — no fee away from port
/// (doc 41 cut RS.2, Q-41-7).
fn taken_line(ctx: &Ctx<'_>, hull: ObjId, order: &super::BayOrder) -> String {
    let words: Vec<String> = order
        .jobs
        .iter()
        .map(|j| super::job_words(ctx.w, hull, &j.job))
        .collect();
    let fee = if order.contract.is_some() {
        format!(
            "{} is held until the work is done",
            money_minor(ctx, order.fee_minor)
        )
    } else {
        "No fee away from port: her crew does the work".to_owned()
    };
    format!(
        "Order {} taken in the {}: {}. {fee}, in {} IC time.{}",
        order.seq,
        order.class.word(),
        words.join(", "),
        hours(order.due_ic.saturating_sub(order.started_ic)),
        super::magazines::bought_words(&order.store_goods)
    )
}

/// **Whether `actor` may inspect `hull` with `+bay` / `+bay/quote`** (security hardening
/// HIGH-52): staff, anyone with a bay right on the hull, or someone who [`stands_by`] it. Prevents
/// remote tactical doll and magazine-round intelligence disclosure via `+bay #<id>`. `port.industry`
/// asks it for a hull that its reader names (B-489).
pub(crate) fn may_inspect(ctx: &impl Reads, actor: ObjId, hull: ObjId) -> bool {
    let w = ctx.world();
    crate::commands::is_staff(w, actor)
        || super::right_in(ctx, actor, hull).is_some()
        || stands_by(ctx, actor, hull)
}

/// Whether `actor` is aboard `hull`, or [`sees`] her in the room that both are in.
pub(crate) fn stands_by(ctx: &impl Reads, actor: ObjId, hull: ObjId) -> bool {
    let w = ctx.world();
    if crate::space::commands::hull_aboard_for_actor(w, actor) == Some(hull) {
        return true;
    }
    let here = w.get(actor).and_then(|o| o.location);
    here.is_some() && w.get(hull).and_then(|o| o.location) == here && sees(ctx, actor, hull)
}

/// Whether `actor` can see `hull` when both are in one room.
pub(crate) fn sees(ctx: &impl Reads, actor: ObjId, hull: ObjId) -> bool {
    let hull_row = ctx.world().get(hull);
    hull_row.is_some_and(|o| !o.flags.contains(mush_core::Flags::DARK))
        && ctx.perceives(actor, hull)
}

/// **Whether the work on a hull is `actor`'s business**: `+bay` and `port.industry` tell of the
/// quote, the hold and the bale to these alone, and to anybody else who [`may_inspect`] her of her
/// condition, her sections and her parts. An `insider` is of her crew or staff. A captive has no
/// business with a hull, whatever `right` they hold.
pub(crate) fn is_business_of(
    w: &mush_core::World,
    actor: ObjId,
    record: Option<&super::BayHull>,
    insider: bool,
    right: Option<super::Right>,
) -> bool {
    insider
        || (crate::field::crew::held(w, actor).is_none()
            && (right.is_some() || record.is_some_and(|record| held_for(w, record, actor))))
}

/// Whether `actor` answers for the one whom a vacated hull is held for.
pub(crate) fn held_for(w: &mush_core::World, record: &super::BayHull, actor: ObjId) -> bool {
    let owner = record.held_for.as_ref();
    owner.is_some_and(|owner| super::answers_for(w, actor, owner))
}

/// Whether `actor` booked the hull's open or last order.
pub(crate) fn booked_by(record: &super::BayHull, actor: ObjId) -> bool {
    let order = record.order.as_ref();
    order.is_some_and(|order| order.requester == actor)
}

/// Whether an act of the bay may answer `actor` about `hull` at all: they [`may_inspect`] her, she
/// is held for them, or they booked her order. To anybody else each refusal would tell something of
/// her, as that a mind is sealed aboard or that she is for sale (R1-02-01).
fn may_be_told(ctx: &Ctx<'_>, hull: ObjId) -> bool {
    may_inspect(ctx, ctx.actor, hull)
        || super::record_of(ctx.w, hull).is_ok_and(|record| {
            held_for(ctx.w, &record, ctx.actor) || booked_by(&record, ctx.actor)
        })
}

/// What a right lets its holder have done, as `+bay` prints it.
pub(crate) const fn right_words(right: super::Right) -> &'static str {
    use super::Right;
    match right {
        Right::Title => "title (everything)",
        Right::Grant => "a maintain/refit grant (repair, rearm, refit)",
        Right::Lessee => "lessee (repair and rearm)",
        Right::Salvor => "salvage custody (repair at your own risk)",
        Right::Retrieval => "retrieval (berth and stow, for the job's handover)",
    }
}

/// The quote and the record, as lines.
fn show(ctx: &mut Ctx<'_>, hull: ObjId) -> Result<(), String> {
    if !may_inspect(ctx, ctx.actor, hull) {
        return Err(super::NO_RIGHT.to_owned());
    }
    let name = crate::port::coop::name_of(ctx.w, hull);
    let mut lines = Vec::new();
    let right = super::right_of(ctx, hull);
    let is_business = {
        let record = super::record_of(ctx.w, hull).ok();
        let insider = crate::port::ship::may_view_stowage(ctx.w, ctx.actor, hull);
        is_business_of(ctx.w, ctx.actor, record.as_ref(), insider, right)
    };
    // Doc 41 cut RS.4 (Q-41-19): a vacated hull says whom she is held for.
    if let Some(owner) = super::held_for(ctx.w, hull).filter(|_| is_business) {
        let owner = match &owner {
            mush_org::PrincipalId::Object(who) => crate::port::coop::name_of(ctx.w, *who),
            other => mush_economy::principal_holders(ctx.w, other)
                .first()
                .map_or_else(
                    || "her owner".to_owned(),
                    |who| crate::port::coop::name_of(ctx.w, *who),
                ),
        };
        lines.push(format!(
            "{name} is held for {owner}: a carrier of theirs takes her (+bay/stow {name}=<carrier>)."
        ));
    }
    // Doc 41 Q-41-20 (Q-S14): a salvor reads the risk before anything else.
    if is_business && right == Some(super::Right::Salvor) {
        lines.push(crate::surface::claim::AT_RISK_QUOTE.to_owned());
    }
    // Ruled on R1-02-01: one who only stands by her, or is held aboard, reads what the feed tells
    // them, and no quote.
    let quoted = is_business.then(|| quote_here(ctx.w, hull));
    match quoted {
        None => {
            lines.push(match super::unit_parts(ctx.w, hull) {
                Ok(_) => format!("{name} (#{}).", hull.0),
                Err(why) => format!("{name} (#{}): {why}", hull.0),
            });
            lines.extend(doll_lines(ctx.w, hull));
        }
        Some(Ok((facility, quote))) => {
            let factor = match facility.class {
                FacilityClass::Workshop => String::new(),
                // Doc 41 cut RS.2 (Q-41-7): away from port the crew's labour is unpaid.
                FacilityClass::CarrierBay if facility.away() => format!(
                    " away from port (at {}x the workshop's time, from her hold; no fee)",
                    super::CARRIER_TIME_FACTOR
                ),
                FacilityClass::CarrierBay => {
                    format!(" (at {}x the workshop's time)", super::CARRIER_TIME_FACTOR)
                }
            };
            lines.push(format!(
                "{name} (#{}) stands in a {}{factor}.",
                hull.0,
                facility.class.word()
            ));
            let price = |ctx: &Ctx<'_>, minor: u64| {
                if facility.away() {
                    "no fee".to_owned()
                } else {
                    money_minor(ctx, i64::try_from(minor).unwrap_or(i64::MAX))
                }
            };
            lines.extend(doll_lines(ctx.w, hull));
            if quote.jobs.is_empty() && quote.elsewhere.is_empty() {
                lines.push("  Nothing needs doing.".to_owned());
            }
            for job in &quote.jobs {
                let secs = BayQuote::secs(std::slice::from_ref(job), facility.class);
                lines.push(format!(
                    "  {:<34} {:>12}  {}",
                    super::job_words(ctx.w, hull, &job.job),
                    price(ctx, job.cost_minor),
                    hours(secs)
                ));
                // Doc 39 cut IN.6 (Q-39-11): the part from the stores, at its catalogue price,
                // beside the labour — or `NO_PART` when the stores hold none.
                if let BayJob::Replace {
                    component,
                    lot: None,
                } = &job.job
                {
                    lines.push(match super::store_part(ctx, hull, &facility, component) {
                        Ok(_) => format!(
                            "    {:<32} {:>12}  from the workshop's stores",
                            "the part",
                            money_minor(ctx, i64::try_from(job.part_minor).unwrap_or(i64::MAX))
                        ),
                        Err(why) => format!("    {why}"),
                    });
                }
            }
            if !quote.jobs.is_empty() {
                // Doc 49 unit CC.7 part 2: a ship's rounds, from her hold and then the stores.
                // 48e review rounds:G13: split (and so priced) before "all", which carries
                // the rounds bought as the order's escrow does.
                let mut priced = quote.jobs.clone();
                let rounds = super::magazines::rounds(ctx, hull, &facility, &mut priced);
                lines.push(format!(
                    "  {:<34} {:>12}  {}",
                    "all",
                    price(ctx, BayQuote::fee_minor(&priced)),
                    hours(BayQuote::secs(&quote.jobs, facility.class))
                ));
                // Doc 39 cut IN.4 (Q-39-9): the workshop's berth time at its slot-hour, before
                // margin, which the operator's multiplier may not take the labour under.
                if let Some((cost, berths)) = facility.cost {
                    let secs = BayQuote::secs(&quote.jobs, FacilityClass::Workshop);
                    let floor = cost.floor_minor_for_secs(u64::try_from(secs).unwrap_or(0), berths);
                    lines.push(format!(
                        "  {:<34} {:>12}  the berth's cost, before margin",
                        "floor",
                        money_minor(ctx, i64::try_from(floor).unwrap_or(i64::MAX))
                    ));
                }
                let bale = super::record_of(ctx.w, hull).ok().and_then(|r| r.bale);
                let (goods, after) = super::order_goods(ctx.w, hull, &quote.jobs, bale);
                if !goods.is_empty() {
                    let words: Vec<String> = goods
                        .iter()
                        .map(|g| format!("{} {}", g.units, g.good))
                        .collect();
                    lines.push(format!(
                        "  From the carrier's hold, all of it: {}.",
                        words.join(", ")
                    ));
                }
                match rounds {
                    Ok(None) => {}
                    Ok(Some(rounds)) => {
                        // 48e review rounds:G13: the rounds bought, not a replaced part.
                        let bought: u64 = priced
                            .iter()
                            .filter(|job| matches!(job.job, BayJob::Magazine { .. }))
                            .map(|job| job.part_minor)
                            .sum();
                        lines.push(super::magazines::split_line(
                            &rounds.split,
                            bought,
                            &|minor| money_minor(ctx, i64::try_from(minor).unwrap_or(i64::MAX)),
                        ));
                    }
                    Err(why) => lines.push(format!("  {why}")),
                }
                // Doc 39 cut IN.1: what the hull's bale holds once the work is done.
                if let Some(after) = after {
                    lines.push(format!(
                        "  Her bale after it: {} kg of alloys and {} kg of fittings left.",
                        after.alloys_kg, after.fittings_kg
                    ));
                }
            }
            for job in &quote.elsewhere {
                // Doc 41 cut RS.2: away from port the line names the workshops, nearest first.
                lines.push(if facility.away() {
                    format!(
                        "  {}",
                        super::workshop_refusal(ctx.w, hull, &facility, &job.job)
                    )
                } else {
                    format!(
                        "  {:<34} needs a {}",
                        super::job_words(ctx.w, hull, &job.job),
                        job.job.needs().word()
                    )
                });
            }
        }
        Some(Err(why)) => {
            lines.push(format!("{name} (#{}): {why}", hull.0));
            lines.extend(doll_lines(ctx.w, hull));
        }
    }
    lines.push(match right {
        Some(right) => format!("  Your right: {}.", right_words(right)),
        None => "  You hold no right to have this hull worked on.".to_owned(),
    });
    if let Some(BayHullState::Present(row)) = ctx
        .w
        .module_state::<TacsimStore>()
        .and_then(|s| s.bay_hull(hull))
    {
        match &row.berth {
            Some(_) if !is_business => lines.push("  Berthed in this workshop.".into()),
            // Doc 39 cut IN.9: the yard's berth names no carrier.
            Some(berth) if berth.carrier.is_none() => lines.push(
                "  Built on this floor; +bay/stow <hull>=<carrier> puts her in a carrier's bay."
                    .into(),
            ),
            Some(_) => {
                lines.push(
                    "  Berthed in this workshop; +bay/stow returns her to her carrier.".into(),
                );
            }
            None => {}
        }
        if row.scrapped_ic.is_some() {
            lines.push("  Scrapped: an irrecoverable shell.".into());
        }
        if row.owed.is_some() {
            lines.push("  The bay's stores are still settling her last work.".into());
        }
        if let Some(order) = &row.order {
            let state = match order.status {
                OrderStatus::Open if order.paused.is_some() => format!(
                    "open, waiting under a field with {} left",
                    hours(order.paused.unwrap_or(0).max(0))
                ),
                OrderStatus::Open => format!(
                    "open, done in {}",
                    hours(order.due_ic.saturating_sub(ctx.w.world_ic_now().at).max(0))
                ),
                OrderStatus::Done => "done".to_owned(),
                OrderStatus::Cancelled => format!(
                    "canceled ({})",
                    order.note.as_deref().unwrap_or("no reason recorded")
                ),
            };
            let fee = if order.contract.is_some() {
                money_minor(ctx, order.fee_minor)
            } else {
                "no fee".to_owned()
            };
            lines.push(format!(
                "  Order {}: {} for {fee}, {state}.",
                order.seq,
                order.class.word(),
            ));
        }
    }
    say(ctx, lines.join("\n"));
    Ok(())
}

/// **Why `actor` may do nothing to `hull` in the bay now**, whatever the act: a captive works
/// nothing (doc 42 cut CR.0, Q-42-2), and a hull with a mind sealed aboard is held as she is (doc
/// 44 unit MW.13).
pub(crate) fn act_refusal(ctx: &impl Reads, actor: ObjId, hull: ObjId) -> Option<String> {
    use crate::field::crew::{Gate, refusal};
    let w = ctx.world();
    refusal(w, actor, Gate::Operate).or_else(|| {
        crate::port::ship_mind::holds(ctx, hull).then(|| {
            crate::port::ship_mind::MIND_HOLDS_HER
                .replace("{name}", &crate::port::coop::name_of(w, hull))
        })
    })
}

/// **`+bay`**.
///
/// # Errors
///
/// Every refusal is a [`CmdError`] line said to the actor.
pub(crate) fn bay_cmd(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    crate::commands::require_enabled(ctx)?;
    // Doc 42 cut CR.0 (Q-42-2): every bay act is the held gate's; the quote, a read, passes.
    if ctx.switches.iter().any(|switch| switch != "quote") {
        crate::field::crew::gate(ctx, crate::field::crew::Gate::Operate)?;
    }
    let raw = ctx.args.raw().trim().to_owned();
    if raw.is_empty() {
        return Err(CmdError::msg(BAY_USAGE));
    }
    let run = |ctx: &mut Ctx<'_>| -> Result<(), String> {
        // Every act of the bay asks [`may_be_told`] and [`act_refusal`] of the hull it names. The
        // quote reads.
        let acting = ctx.switches.iter().any(|switch| switch != "quote");
        let hull_named = |ctx: &Ctx<'_>, word: &str| -> Result<ObjId, String> {
            let hull = hull_named(ctx, word)?;
            if acting && !may_be_told(ctx, hull) {
                return Err(super::NO_RIGHT.to_owned());
            }
            if acting && let Some(refusal) = act_refusal(ctx, ctx.actor, hull) {
                return Err(refusal);
            }
            Ok(hull)
        };
        if ctx.switches.has("order") {
            let (hull, work) = raw.split_once('=').ok_or(BAY_USAGE)?;
            let hull = hull_named(ctx, hull)?;
            let taken = super::take_order(ctx, hull, work.trim())?;
            let line = taken_line(ctx, hull, &taken.order);
            say(ctx, line);
            return Ok(());
        }
        if ctx.switches.has("fit") || ctx.switches.has("strip") {
            let (hull, rest) = raw.split_once('=').ok_or(BAY_USAGE)?;
            let hull = hull_named(ctx, hull)?;
            if ctx.switches.has("strip") {
                let lot = super::strip::strip(ctx, hull, rest)?;
                say(
                    ctx,
                    format!(
                        "{} comes off #{} and goes to the carrier's hold as {lot}.",
                        rest.trim(),
                        hull.0
                    ),
                );
                return Ok(());
            }
            let (slot, lot) = rest.trim().split_once(' ').ok_or(BAY_USAGE)?;
            let lot = match mush_inventory::LotId::parse(lot.trim()) {
                Some(lot) => lot,
                // Doc 39 cut IN.11: or the part's good, which takes the first free lot of it in
                // the carrier's hold (a player sees the part on the hold line, not its lot id).
                None => part_lot_named(ctx, hull, lot.trim())?,
            };
            let order = super::fit_order(ctx, hull, slot, lot)?.order;
            let line = taken_line(ctx, hull, &order);
            say(ctx, line);
            return Ok(());
        }
        // Doc 39 cut IN.9 (§4.13): `+bay/stow <hull>=<carrier>`.
        if ctx.switches.has("stow")
            && let Some((hull, carrier)) = raw.split_once('=')
        {
            let hull = hull_named(ctx, hull)?;
            let carrier = carrier_named(ctx, carrier)?;
            super::stow(ctx, hull, Some(carrier))?;
            let (name, into) = (
                crate::port::coop::name_of(ctx.w, hull),
                crate::port::coop::name_of(ctx.w, carrier),
            );
            say(ctx, format!("{name} is stowed in the {into}'s bay."));
            return Ok(());
        }
        let hull = hull_named(ctx, &raw)?;
        if ctx.switches.has("scrap") {
            let scrapped = super::strip::scrap(ctx, hull)?;
            let credit = money_minor(
                ctx,
                i64::try_from(scrapped.credit_minor).unwrap_or(i64::MAX),
            );
            say(
                ctx,
                format!(
                    "#{} is broken up: {} kg of structural alloys ({} t whole) and {} part(s) \
                     go to your scrap here, which the workshop buys for {credit}.",
                    hull.0,
                    scrapped.yield_kg,
                    scrapped.alloys_t,
                    scrapped.parts.len()
                ),
            );
            return Ok(());
        }
        if ctx.switches.has("return") {
            let returned = super::strip::return_bale(ctx, hull)?;
            let credit = money_minor(
                ctx,
                i64::try_from(returned.credit_minor).unwrap_or(i64::MAX),
            );
            say(
                ctx,
                format!(
                    "#{}'s bale goes back to the workshop: {} kg of alloys and {} kg of \
                     fittings; it buys what is whole for {credit}.",
                    hull.0, returned.bale.alloys_kg, returned.bale.fittings_kg
                ),
            );
            return Ok(());
        }
        if ctx.switches.has("cancel") {
            super::cancel_order(ctx, hull)?;
            return Ok(());
        }
        if ctx.switches.has("berth") {
            super::berth(ctx, hull)?;
            let name = crate::port::coop::name_of(ctx.w, hull);
            say(
                ctx,
                format!("{name} is towed out of her carrier's bay and berthed in the workshop."),
            );
            return Ok(());
        }
        if ctx.switches.has("stow") {
            super::stow(ctx, hull, None)?;
            let name = crate::port::coop::name_of(ctx.w, hull);
            say(ctx, format!("{name} is stowed back in her carrier's bay."));
            return Ok(());
        }
        show(ctx, hull)
    };
    run(ctx).map_err(CmdError::msg)
}
