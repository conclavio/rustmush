//! **What a player reads of the lode test**: a hopper's list, the lines of a finished core, the
//! question whether to go deeper, and the find. All of it is worked out when it is asked for, from
//! the rig's last act and the keyed ground, and only for the pilot whose act it was. Nothing here is
//! stored.

use std::collections::BTreeMap;

use mush_core::{CanonicalId, ObjId, World};
use mush_inventory::record::EndpointRef;
use serde_json::{Value, json};

use super::{Core, Echo, Lode, Sign, Strength};
use crate::port::site_map::{SurfaceReads, family_param};
use crate::port::tv;
use crate::store::TacsimStore;
use crate::surface::act::{Where, runs_on, site_of_domain, where_is, world_rigs};
use crate::surface::chart::{self, SiteContext};
use crate::surface::excursion::{ActResult, Mined, Outcome, RigRecord, RunEnd, site_cell};
use crate::surface::geology::OreFamily;
use crate::surface::opening::ore_good;

/// One kind of good in a hopper, as a client lists it.
pub(crate) struct Row {
    good: CanonicalId,
    label: String,
    unit: String,
    qty: u64,
    unit_cr: u64,
    prize: bool,
    is_find: bool,
    ore: bool,
}

impl Row {
    fn worth_cr(&self) -> u64 {
        self.qty.saturating_mul(self.unit_cr)
    }
}

/// `goods` as rows, valued at the goods table's reference, which is what Ceres bids.
pub(crate) fn rows(w: &World, goods: &BTreeMap<CanonicalId, u64>) -> Vec<Row> {
    let table = w.module_state::<TacsimStore>().and_then(TacsimStore::goods);
    goods
        .iter()
        .filter_map(|(good, qty)| {
            let def = table?.good(good)?;
            let ore = OreFamily::ALL
                .into_iter()
                .any(|family| ore_good(family) == good.as_str());
            Some(Row {
                good: good.clone(),
                label: if ore {
                    tv::ore_words(good.as_str())
                } else {
                    def.label.clone()
                },
                unit: def.ledger_unit.to_string(),
                qty: *qty,
                unit_cr: def.reference_major,
                prize: def.prize,
                is_find: def.is_find,
                ore,
            })
        })
        .collect()
}

/// **`contents` and `hopper_worth_cr`**, the most valuable first. Sent at the trial site, and
/// wherever else a hopper holds more than one kind or something that is no ore; `None` otherwise.
pub(crate) fn contents(
    w: &World,
    site: &CanonicalId,
    goods: &BTreeMap<CanonicalId, u64>,
) -> Option<(Value, u64)> {
    let mut rows = rows(w, goods);
    if !is_trial(w, site) && rows.len() < 2 && rows.iter().all(|row| row.ore) {
        return None;
    }
    rows.sort_by_key(|row| std::cmp::Reverse(row.worth_cr()));
    let worth = rows
        .iter()
        .fold(0_u64, |sum, row| sum.saturating_add(row.worth_cr()));
    let list = rows
        .iter()
        .map(|row| {
            json!({
                "good": row.good.as_str(),
                "label": row.label,
                "unit": row.unit,
                "qty": row.qty,
                "worth_cr": row.worth_cr(),
                "prize": row.prize,
                "is_find": row.is_find,
            })
        })
        .collect();
    Some((Value::Array(list), worth))
}

/// Whether `site` is the trial site.
pub(crate) fn is_trial(w: &World, site: &CanonicalId) -> bool {
    w.module_state::<TacsimStore>()
        .and_then(|store| store.lode.as_deref())
        .is_some_and(|lode| lode.site() == site)
}

/// The family whose ore `good` is.
fn family_of(good: &CanonicalId) -> Option<OreFamily> {
    OreFamily::ALL
        .into_iter()
        .find(|family| ore_good(*family) == good.as_str())
}

/// **The core that `last` finished**, read again from the keyed ground.
fn core_of<'a>(
    site: &'a SiteContext,
    last: &'a Outcome,
) -> Option<(&'a Lode, Core, Echo, OreFamily, &'a Mined)> {
    let mined = last
        .mined
        .as_ref()
        .filter(|_| last.result == ActResult::Done)?;
    let family = family_of(&mined.good)?;
    let [px, py] = mined.pocket;
    let (lode, core, echo) = site.core_at((px, py), family, mined.core_from_t?)?;
    Some((lode, core, echo, family, mined))
}

/// **`ask`: whether to go deeper**, for the pilot of the rig's last act. There is a question when
/// that act was a core with ore left below it, the rig is idle and still stands in that pocket. Its
/// `yes` names the hole and the depth, so an old answer starts nothing; it is `null` with too little
/// room in the hopper, or when somebody else drills there or has drilled there since.
pub(crate) fn ask(
    w: &World,
    reads: &dyn SurfaceReads,
    actor: ObjId,
    tv: ObjId,
    record: &RigRecord,
) -> Option<Value> {
    let last = record.last.as_ref().filter(|last| last.operator == actor)?;
    if record.act.is_some()
        || record.run.is_some()
        || record.queued.is_some()
        || record.live_plan_for(actor).is_some()
        || !is_trial(w, &last.site)
    {
        return None;
    }
    let site = chart::site_context(w, &last.site).ok()?;
    let (lode, core, _, family, mined) = core_of(&site, last)?;
    let sign = core.sign.filter(|_| mined.end != Some(RunEnd::WorkedOut))?;
    let (scheme, [px, py]) = (site.scheme(), mined.pocket);
    let Where::Ground {
        domain, x_cm, y_cm, ..
    } = where_is(w, tv)
    else {
        return None;
    };
    if site_of_domain(w, domain).as_ref() != Some(&last.site)
        || scheme.pocket_of_cell(site_cell(x_cm, y_cm)) != Some((px, py))
    {
        return None;
    }
    let letter = scheme.block_letter(px, py)?;
    let receipt = crate::surface::opening::receipt(&last.site, letter, family);
    let deposit = mush_industry::derive_system_deposit_id(&receipt).ok()?;
    let drawn = reads
        .cursor(deposit)
        .ok()?
        .and_then(|cursor| Some(cursor.row(scheme.pocket_number(px, py)?)?.drawn_t))
        .unwrap_or(0);
    let due = core.from_t.saturating_add(core.tonnes);
    // The ground came back since: there is nothing left of this hole to ask about.
    if drawn < due {
        return None;
    }
    let taken = world_rigs(w)
        .into_iter()
        .filter(|other| *other != tv)
        .any(|other| runs_on(reads, other, &last.site, mined.pocket) != Ok(false));
    let addr = scheme.pocket_address(px, py)?;
    let (heat, crush_pct) = lode.heat(drawn);
    let (heat, slot) = (heat.to_owned(), last.slot);
    let (sign, odd_below, text, yes) = if drawn > due || taken {
        (Sign::None, false, DRILLED_SINCE.to_owned(), None)
    } else {
        let question = lode.question(sign, core.odd_below, drawn);
        if has_room(w, reads, tv, &mined.good, lode.room_t()) {
            let yes = format!(
                "+tv/{slot} mine {} at={addr}:{drawn} go",
                family_param(family)
            );
            (sign, core.odd_below, question, Some(yes))
        } else {
            let full = HOPPER_FULL
                .replace("{n}", &slot.to_string())
                .replace("{room}", &lode.room_t().to_string());
            (sign, core.odd_below, format!("{question} {full}"), None)
        }
    };
    Some(json!({
        "addr": addr,
        "sign": sign.word(),
        "odd_below": odd_below,
        "heat": heat,
        "crush_pct": crush_pct,
        "text": text,
        "yes": yes,
    }))
}

/// Another rig is at that hole, or it is deeper than this pilot left it.
const DRILLED_SINCE: &str = "Someone else has drilled here since.";
/// The hopper has no room for one more core: `{n}`, `{room}`.
const HOPPER_FULL: &str =
    "The hopper has less than {room} t of room: bring the rig in first (+tv/{n} recover go).";

/// Whether the rig's hopper takes `tonnes` more of `ore`.
fn has_room(
    w: &World,
    reads: &dyn SurfaceReads,
    tv: ObjId,
    ore: &CanonicalId,
    tonnes: u32,
) -> bool {
    let unit = tv::pool_unit(w);
    let read = |endpoint: EndpointRef, good: &CanonicalId| reads.pool(endpoint, good);
    let room = || {
        let goods = w.module_state::<TacsimStore>()?.goods()?;
        let held = tv::hopper_contents_with(w, tv, unit.as_ref(), &read).ok()?;
        let room = crate::surface::act::hopper_room(w, tv, goods, &held)?;
        let def = goods.good(ore)?;
        Some(room.iter().all(|(measure, left)| {
            def.per_unit(measure)
                .and_then(|unit| unit.checked_mul(u64::from(tonnes)))
                .is_some_and(|needs| needs <= *left)
        }))
    };
    room().unwrap_or(false)
}

/// **`find`: what the rig's last core brought up that is no ore**, for the pilot of that act and
/// until the rig's next one.
pub(crate) fn find(w: &World, actor: ObjId, tv: ObjId, record: &RigRecord) -> Option<Value> {
    let last = record.last.as_ref().filter(|last| last.operator == actor)?;
    if record.act.is_some() || record.run.is_some() || !is_trial(w, &last.site) {
        return None;
    }
    let site = chart::site_context(w, &last.site).ok()?;
    let (lode, core, ..) = core_of(&site, last)?;
    let (good, title, lines, _) = lode
        .find_of(&core)
        .filter(|(good, ..)| last.moved.contains_key(*good))?;
    Some(json!({
        "id": format!("{}-{}", tv.0, last.ordinal),
        "good": good.as_str(),
        "title": title,
        "lines": lines,
    }))
}

/// A finished core in words.
pub(crate) struct Told {
    /// The lines, the first of them for the rig's log.
    pub(crate) text: String,
    /// It brought up a find: the words wait for a pilot who is offline.
    pub(crate) found: bool,
}

/// **What the pilot is told of a finished core**: what came up, the story of a find, what made an
/// odd echo, and the question. `None` for any other cycle, and for a core that lifted nothing.
pub(crate) fn told(
    w: &World,
    reads: &dyn SurfaceReads,
    record: &RigRecord,
    last: &Outcome,
) -> Option<Told> {
    if last.moved.is_empty() || !is_trial(w, &last.site) {
        return None;
    }
    let site = chart::site_context(w, &last.site).ok()?;
    let (lode, core, echo, _, mined) = core_of(&site, last)?;
    let addr = site
        .scheme()
        .pocket_address(mined.pocket[0], mined.pocket[1])?;
    let find = lode
        .find_of(&core)
        .filter(|(good, ..)| last.moved.contains_key(*good));
    let mut rows = rows(w, &last.moved);
    rows.sort_by_key(|row| (row.ore, std::cmp::Reverse(row.unit_cr)));
    let worth = rows
        .iter()
        .fold(0_u64, |sum, row| sum.saturating_add(row.worth_cr()));
    let mut items: Vec<String> = find
        .iter()
        .map(|(_, title, ..)| (*title).to_owned())
        .collect();
    let mut cases = false;
    for row in rows.iter().filter(|row| !row.is_find) {
        let unit = if row.ore {
            "t "
        } else if cases {
            ""
        } else if row.qty == 1 {
            "case "
        } else {
            "cases "
        };
        cases |= !row.ore;
        items.push(format!("{} {unit}{}", row.qty, row.label));
    }
    let crushed = if core.crushed {
        let table = w.module_state::<TacsimStore>().and_then(TacsimStore::goods);
        let label = |id: &CanonicalId| {
            table
                .and_then(|table| table.good(id))
                .map_or_else(|| id.to_string(), |def| def.label.clone())
        };
        format!("{} ", lode.crushed_text(&core, echo.group, &label))
    } else {
        String::new()
    };
    let mut first = format!(
        "Rig {} cored {addr}: {crushed}{}, about {worth} cr.",
        last.slot,
        items.join(", ")
    );
    match core.sign.filter(|_| mined.end != Some(RunEnd::WorkedOut)) {
        Some(sign) => {
            first.push(' ');
            first.push_str(sign.short());
        }
        None => first.push_str(
            &tv::RUN_WORKED_OUT
                .replace("{addr}", &addr)
                .replace("{ore}", &tv::ore_words(mined.good.as_str())),
        ),
    }
    let (heat, _) = lode.heat(core.from_t);
    tracing::info!(
        site = %last.site,
        tv = record.tv.0,
        pocket = %addr,
        from_t = core.from_t,
        deeper = core.from_t > 0,
        tonnes = core.tonnes,
        sign = core.sign.map_or("last", Sign::word),
        odd = echo.strength == Strength::Odd,
        heat,
        grade = core.grade.word(),
        crushed = core.crushed,
        find = find.map_or("", |(good, ..)| good.as_str()),
        great = find.is_some_and(|(.., great)| great),
        goods = %items.join(", "),
        worth_cr = worth,
        "tacsim: a core of the lode test"
    );
    let mut lines = vec![first];
    if let Some((_, _, story, _)) = find {
        lines.extend(story.iter().cloned());
    }
    lines.extend(lode.odd_text(&core).map(str::to_owned));
    if let Some(ask) = ask(w, reads, last.operator, record.tv, record) {
        let text = |key: &str| ask.get(key).and_then(Value::as_str);
        let question = text("text").unwrap_or_default();
        lines.push(match text("yes") {
            Some(yes) => format!("{question} Go deeper? {yes}"),
            None => question.to_owned(),
        });
    }
    Some(Told {
        text: lines.join("\n"),
        found: find.is_some(),
    })
}
