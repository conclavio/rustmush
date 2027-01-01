//! **What a player reads of the lode test**: a hopper's list, the lines of a finished core, the
//! question whether to go deeper, and the find. All of it is worked out when it is asked for, from
//! the rig's last act and the keyed ground, and only for the pilot whose act it was. What is stored is
//! which holes a pilot has heard and which stories they were told ([`CoreNotes`]).

use std::collections::BTreeMap;

use mush_core::{CanonicalId, ObjId, World};
use mush_inventory::record::EndpointRef;
use serde_json::{Value, json};

use super::{Core, CoreNotes, Echo, Find, Heard, Lode, MAX_HEARD, Sign, Strength};
use crate::port::site_map::{SurfaceReads, drawn_of, family_param};
use crate::port::tv;
use crate::store::TacsimStore;
use crate::surface::act::{Where, load_words, runs_on, site_of_domain, where_is, world_rigs};
use crate::surface::address::Scheme;
use crate::surface::chart::{self, SiteContext};
use crate::surface::excursion::{
    ActResult, Mined, Outcome, RigRecord, RunEnd, TvRecState, site_cell,
};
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

/// The notes of every rig that `actor` works, for a rule that goes by the pilot.
fn notes_of(w: &World, actor: ObjId) -> impl Iterator<Item = &CoreNotes> {
    w.module_state::<TacsimStore>()
        .into_iter()
        .flat_map(|store| store.tv_recs.values())
        .filter_map(move |state| match state {
            TvRecState::Present(rec) if rec.operator == Some(actor) => rec.core_notes.as_deref(),
            TvRecState::Present(_) | TvRecState::Unreadable => None,
        })
}

/// **What the drill said of a hole**, by the `notes` of a pilot's rigs, while its depth is still the one
/// they left: the family and the depth that their core began at. With no `family` it is the hole's last one.
fn heard_at<'a>(
    mut notes: impl Iterator<Item = &'a CoreNotes>,
    pocket: (i64, i64),
    family: Option<OreFamily>,
    drawn: &dyn Fn(OreFamily) -> u32,
) -> Option<(OreFamily, u32)> {
    notes
        .find_map(|notes| {
            notes.heard.iter().rev().find(|heard| {
                heard.pocket == [pocket.0, pocket.1]
                    && family.is_none_or(|family| family == heard.family)
                    && drawn(heard.family) == heard.depth_t
            })
        })
        .map(|heard| (heard.family, heard.from_t))
}

/// The depth at which `actor` left a hole, as far as their notes go; 0 of one that they never drilled.
pub(crate) fn left_at(w: &World, actor: ObjId, pocket: (i64, i64), family: OreFamily) -> u32 {
    notes_of(w, actor)
        .flat_map(|notes| &notes.left)
        .filter(|(x, y, of, _)| (*x, *y) == pocket && *of == family)
        .map(|(.., depth_t)| *depth_t)
        .max()
        .unwrap_or(0)
}

/// **What a core's preview says of the drill**: the sign that this pilot heard here, with the number
/// of the heat, or the heat alone.
pub(crate) fn risk(
    w: &World,
    reads: &dyn SurfaceReads,
    actor: ObjId,
    site: &SiteContext,
    pocket: (i64, i64),
    family: OreFamily,
) -> Option<String> {
    let drawn = |family| drawn_of(reads, &site.entry, site.scheme(), pocket, family);
    let depth_t = drawn(family);
    let heard =
        heard_at(notes_of(w, actor), pocket, Some(family), &drawn).and_then(|(_, from_t)| {
            let (lode, core, _) = site.core_at(pocket, family, from_t)?;
            Some(lode.question(core.sign?, core.odd_below, depth_t))
        });
    heard.or_else(|| Some(site.lode.as_ref()?.heat_text(depth_t)))
}

/// **Whether to go deeper**, as a pilot is asked.
pub(crate) struct Ask {
    addr: String,
    sign: Sign,
    odd_below: bool,
    heat: String,
    crush_pct: u16,
    /// What the drill says of the next core, or that another pilot has been here.
    question: String,
    /// What the first question of all says too.
    advice: Option<String>,
    /// Why the hopper takes no more.
    full: Option<String>,
    /// The tonnes drawn here.
    depth_t: u32,
    yes: Option<String>,
    /// The hole is as this pilot left it, so there is something to answer.
    open: bool,
}

impl Ask {
    /// The question with what belongs to it, as one text.
    fn text(&self) -> String {
        let mut text = self.question.clone();
        for more in [&self.advice, &self.full].into_iter().flatten() {
            text.push(' ');
            text.push_str(more);
        }
        text
    }

    /// The `ask` of a frame: `text`, and its parts for a client that sets each in a place of its own.
    pub(crate) fn value(&self) -> Value {
        json!({
            "addr": self.addr,
            "sign": self.sign.word(),
            "odd_below": self.odd_below,
            "heat": self.heat,
            "crush_pct": self.crush_pct,
            "text": self.text(),
            "question": self.question,
            "advice": self.advice,
            "full": self.full,
            "depth_t": self.depth_t,
            "yes": self.yes,
        })
    }

    /// The question as a line, with the order that answers it.
    fn line(&self) -> String {
        match &self.yes {
            Some(yes) => format!("{} Go deeper? {yes}", self.text()),
            None => self.text(),
        }
    }

    /// The line for a pilot who drives back to the hole.
    pub(crate) fn open_line(&self) -> Option<String> {
        self.open.then(|| self.line())
    }

    /// The line for a pilot who logs in while it waits.
    pub(crate) fn waits(&self, slot: u8) -> Option<String> {
        self.open.then(|| {
            WAITS
                .replace("{n}", &slot.to_string())
                .replace("{addr}", &self.addr)
                .replace("{ask}", &self.line())
        })
    }
}

/// A question that waits at a login: `{n}`, `{addr}`, `{ask}`.
const WAITS: &str = "Rig {n} waits for your answer at {addr}. {ask}";

/// **`ask`: whether to go deeper**, for the pilot of the rig's last act. There is a question when the
/// rig is idle and stands in a pocket with ore left where that act was a core, or where this rig took
/// a core before and nobody has drilled since. Another rig of the same pilot at that hole has none. Its
/// `yes` names the hole and the depth, so an old answer starts nothing; it is `null` with too little
/// room in the hopper, or when somebody else drills there or has drilled there since that core.
pub(crate) fn ask(
    w: &World,
    reads: &dyn SurfaceReads,
    actor: ObjId,
    tv: ObjId,
    record: &RigRecord,
) -> Option<Ask> {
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
    let scheme = site.scheme();
    let (px, py) = stands_in(w, tv, &last.site, scheme)?;
    let drawn_of = |family| drawn_of(reads, &last.site, scheme, (px, py), family);
    let just = last
        .mined
        .as_ref()
        .filter(|mined| last.result == ActResult::Done && mined.pocket == [px, py])
        .and_then(|mined| Some((family_of(&mined.good)?, mined.core_from_t?)));
    let (family, from_t) = just.or_else(|| {
        let of_this_rig = notes_on(w, tv, actor).into_iter();
        heard_at(of_this_rig, (px, py), None, &drawn_of)
    })?;
    let (lode, core, _) = site.core_at((px, py), family, from_t)?;
    let sign = core.sign?;
    let drawn = drawn_of(family);
    let due = core.from_t.saturating_add(core.tonnes);
    // The ground came back since: there is nothing left of this hole to ask about.
    if drawn < due {
        return None;
    }
    let drillers: Vec<ObjId> = world_rigs(w)
        .into_iter()
        .filter(|other| *other != tv)
        .filter(|other| runs_on(reads, *other, &last.site, [px, py]) != Ok(false))
        .collect();
    let is_own = |other: &ObjId| {
        let lease = crate::port::yard::rig_lease(w, *other);
        lease.is_some_and(|lease| lease.live() && lease.pilot == actor)
    };
    // The pilot's other rig works this hole, or took its last core: the question is that rig's.
    let is_deeper = drawn > due && left_at(w, actor, (px, py), family) == drawn;
    if is_deeper || drillers.iter().any(is_own) {
        return None;
    }
    let taken = !drillers.is_empty();
    let addr = scheme.pocket_address(px, py)?;
    let (heat, crush_pct) = lode.heat(drawn);
    let slot = last.slot;
    let open = drawn == due && !taken;
    let (mut advice, mut full) = (None, None);
    let (sign, odd_below, question, yes) = if open {
        let question = lode.question(sign, core.odd_below, drawn);
        // The first question of all also says that a pilot may leave.
        let before = notes_of(w, actor)
            .flat_map(|notes| &notes.heard)
            .filter(|heard| {
                (heard.pocket, heard.family, heard.from_t) != ([px, py], family, from_t)
            })
            // The last core of a hole asked nothing.
            .any(|heard| {
                let pocket = (heard.pocket[0], heard.pocket[1]);
                site.core_at(pocket, heard.family, heard.from_t)
                    .is_some_and(|(_, core, _)| core.sign.is_some())
            });
        advice = (!before).then(|| lode.first_text().to_owned());
        let ore = CanonicalId::new(ore_good(family)).ok()?;
        if has_room(w, reads, tv, &ore, lode.room_t()) {
            let yes = format!(
                "+tv/{slot} mine {} at={addr}:{drawn} go",
                family_param(family)
            );
            (sign, core.odd_below, question, Some(yes))
        } else {
            full = Some(
                HOPPER_FULL
                    .replace("{n}", &slot.to_string())
                    .replace("{room}", &lode.room_t().to_string()),
            );
            (sign, core.odd_below, question, None)
        }
    } else {
        (Sign::None, false, DRILLED_SINCE.to_owned(), None)
    };
    Some(Ask {
        addr,
        sign,
        odd_below,
        heat: heat.to_owned(),
        crush_pct,
        question,
        advice,
        full,
        depth_t: drawn,
        yes,
        open,
    })
}

/// The pocket of `site` that `tv` stands in.
fn stands_in(w: &World, tv: ObjId, site: &CanonicalId, scheme: Scheme) -> Option<(i64, i64)> {
    let Where::Ground {
        domain, x_cm, y_cm, ..
    } = where_is(w, tv)
    else {
        return None;
    };
    if site_of_domain(w, domain).as_ref() != Some(site) {
        return None;
    }
    scheme.pocket_of_cell(site_cell(x_cm, y_cm))
}

/// **Whether the pilot of this rig is asked whether to go deeper**, so that the rig waits for them as long
/// as a player may be away. It is the question of [`ask`] while there is something to answer, whatever
/// the rig did last: a scan or a sounding at the hole does not answer it. With the ground layer off
/// (no key, for one), which lasts for the whole boot, nobody can be told the question, and the rig's
/// notes alone say whether there was one ([`is_heard_here`]).
pub(crate) fn is_asked(w: &World, reads: &dyn SurfaceReads, record: &RigRecord) -> bool {
    // The cheap test first: everywhere else nothing is asked.
    let Some(last) = record.last.as_ref().filter(|last| is_trial(w, &last.site)) else {
        return false;
    };
    let lease = crate::port::yard::rig_lease(w, record.tv).filter(|lease| lease.live());
    let Some(pilot) = lease
        .map(|lease| lease.pilot)
        .filter(|pilot| *pilot == last.operator)
    else {
        return false;
    };
    if chart::site_context(w, &last.site).is_err() {
        return is_heard_here(w, reads, pilot, record.tv, &last.site);
    }
    ask(w, reads, pilot, record.tv, record).is_some_and(|ask| ask.open)
}

/// **Whether `tv` stands in a hole that it cored for `actor`, as deep as it left it**, by its notes and the
/// hole's cursor, which need no key. The notes do not say which core was the last one of its hole, and
/// that one asked nothing: the rig waits there too, since a rig sent home on a doubt cannot be called back.
fn is_heard_here(
    w: &World,
    reads: &dyn SurfaceReads,
    actor: ObjId,
    tv: ObjId,
    site: &CanonicalId,
) -> bool {
    let scheme = chart::site_scheme(w, site);
    stands_in(w, tv, site, scheme).is_some_and(|pocket| {
        let drawn = |family| drawn_of(reads, site, scheme, pocket, family);
        heard_at(notes_on(w, tv, actor).into_iter(), pocket, None, &drawn).is_some()
    })
}

/// **The questions that wait for a pilot who comes back**, one line for each of their rigs.
pub(crate) fn waiting(w: &World, reads: &dyn SurfaceReads, actor: ObjId) -> Vec<String> {
    let Some(store) = w
        .module_state::<TacsimStore>()
        .filter(|it| it.lode.is_some())
    else {
        return Vec::new();
    };
    store
        .tv_recs
        .values()
        .filter_map(|state| match state {
            TvRecState::Present(rec) if rec.operator == Some(actor) => Some(rec),
            TvRecState::Present(_) | TvRecState::Unreadable => None,
        })
        .filter_map(|rec| {
            let lease = crate::port::yard::rig_lease(w, rec.tv)?;
            let record = reads.rig(rec.tv).ok()??;
            Some(lease.live() && lease.pilot == actor)
                .filter(|theirs| *theirs)
                .and_then(|_| ask(w, reads, actor, rec.tv, &record))?
                .waits(rec.slot)
        })
        .collect()
}

/// The rig of another pilot is at that hole, or it is deeper than this pilot left it.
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

/// **The find that `last` brought up**, with the story that its pilot was told.
fn found<'a>(
    w: &World,
    lode: &'a Lode,
    core: &Core,
    last: &Outcome,
    notes: Option<&CoreNotes>,
) -> Option<(&'a Find, &'a [String])> {
    let find = lode
        .find_of(core)
        .filter(|find| last.moved.contains_key(&find.id))?;
    let told = notes
        .and_then(|notes| notes.finds.get(&find.id))
        .and_then(|told| told.iter().rev().find(|(at_ic, _)| *at_ic == last.at_ic))
        .map(|(_, story)| *story);
    let story = told.unwrap_or_else(|| {
        // Every rig of this pilot, in the order of the finds.
        let mut told: Vec<(i64, u8)> = notes_of(w, last.operator)
            .filter_map(|notes| notes.finds.get(&find.id))
            .flatten()
            .copied()
            .collect();
        told.sort_unstable();
        let told: Vec<u8> = told.into_iter().map(|(_, story)| story).collect();
        find.story(core.story, &told)
    });
    let lines = find
        .stories
        .get(usize::from(story))
        .or_else(|| find.stories.first())?;
    Some((find, lines))
}

/// **`notes` with what `last` brings**: the core, and the story of a find.
fn noted(
    w: &World,
    lode: &Lode,
    core: &Core,
    family: OreFamily,
    last: &Outcome,
    mined: &Mined,
    notes: &mut CoreNotes,
) {
    let heard = Heard {
        pocket: mined.pocket,
        family,
        from_t: core.from_t,
        depth_t: core.from_t.saturating_add(core.tonnes),
    };
    if notes.heard.last() != Some(&heard) {
        notes.heard.push(heard);
        let over = notes.heard.len().saturating_sub(MAX_HEARD);
        notes.heard.drain(..over);
    }
    if let Some((find, lines)) = found(w, lode, core, last, Some(notes)) {
        let story = find.stories.iter().position(|story| story == lines);
        let story = story
            .and_then(|index| u8::try_from(index).ok())
            .unwrap_or(0);
        let told = notes.finds.entry(find.id.clone()).or_default();
        if told.last() != Some(&(last.at_ic, story)) {
            told.push((last.at_ic, story));
            let over = told.len().saturating_sub(find.stories.len());
            told.drain(..over);
        }
    }
}

/// The notes of `tv`, for the pilot of its last act.
fn notes_on(w: &World, tv: ObjId, actor: ObjId) -> Option<&CoreNotes> {
    match w.module_state::<TacsimStore>()?.tv_rec(tv)? {
        TvRecState::Present(rec) if rec.operator == Some(actor) => rec.core_notes.as_deref(),
        TvRecState::Present(_) | TvRecState::Unreadable => None,
    }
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
    let (find, lines) = found(w, lode, &core, last, notes_on(w, tv, actor))?;
    Some(json!({
        "id": format!("{}-{}", tv.0, last.ordinal),
        "good": find.id.as_str(),
        "title": find.title,
        "lines": lines,
    }))
}

/// **`core`: what the rig's last core told**, for the pilot of that act and until the rig's next one:
/// the hole, the line with what came up, and what made an odd echo.
pub(crate) fn core(
    w: &World,
    reads: &dyn SurfaceReads,
    actor: ObjId,
    tv: ObjId,
    record: &RigRecord,
) -> Option<Value> {
    let last = record
        .last
        .as_ref()
        .filter(|last| last.operator == actor && !last.moved.is_empty())?;
    if record.act.is_some() || record.run.is_some() || !is_trial(w, &last.site) {
        return None;
    }
    let told = lines_of(w, reads, record, last, notes_on(w, tv, actor))?;
    Some(json!({
        "addr": told.addr,
        "line": told.lines.first(),
        "echo": told.echo,
    }))
}

/// A finished core in words.
pub(crate) struct Told {
    /// The hole.
    addr: String,
    /// What made an odd echo, which stands in `lines` too.
    echo: Option<String>,
    /// What came up, the story of a find, and what made an odd echo.
    pub(crate) lines: Vec<String>,
    /// The question.
    ask: Option<String>,
    /// The one line of the rig's log.
    pub(crate) log: String,
    /// It brought up a find: the words wait for a pilot who is offline.
    pub(crate) found: bool,
}

impl Told {
    /// All of it.
    pub(crate) fn text(&self) -> String {
        let lines: Vec<&str> = self
            .lines
            .iter()
            .chain(&self.ask)
            .map(String::as_str)
            .collect();
        lines.join("\n")
    }
}

/// **What the pilot is told of a finished core.** `None` for any other cycle, and for a core that
/// lifted nothing. `notes` are the rig's: what this core brings is added to them, and of any cycle
/// the depth of its hole.
pub(crate) fn told(
    w: &World,
    reads: &dyn SurfaceReads,
    record: &RigRecord,
    last: &Outcome,
    notes: &mut Option<Box<CoreNotes>>,
) -> Option<Told> {
    let mined = last
        .mined
        .as_ref()
        .filter(|_| last.result == ActResult::Done && is_trial(w, &last.site))?;
    let site = chart::site_context(w, &last.site).ok()?;
    if let Some(family) = family_of(&mined.good) {
        let [px, py] = mined.pocket;
        let depth_t = drawn_of(reads, &last.site, site.scheme(), (px, py), family);
        let notes = notes.get_or_insert_default();
        notes.leave((px, py, family, depth_t), |(x, y, family, _)| {
            site.core_at((*x, *y), *family, 0)
                .is_some_and(|(_, _, echo)| echo.strength == Strength::Odd)
        });
    }
    if last.moved.is_empty() {
        return None;
    }
    let (lode, core, echo, family, mined) = core_of(&site, last)?;
    noted(
        w,
        lode,
        &core,
        family,
        last,
        mined,
        notes.get_or_insert_default(),
    );
    let told = lines_of(w, reads, record, last, notes.as_deref())?;
    let find = lode.find_of(&core);
    let (heat, _) = lode.heat(core.from_t);
    tracing::info!(
        site = %last.site,
        tv = record.tv.0,
        pocket = %site
            .scheme()
            .pocket_address(mined.pocket[0], mined.pocket[1])
            .unwrap_or_default(),
        from_t = core.from_t,
        deeper = core.from_t > 0,
        tonnes = core.tonnes,
        sign = core.sign.map_or("last", Sign::word),
        odd = echo.strength == Strength::Odd,
        heat,
        grade = core.grade.word(),
        crushed = core.crushed,
        find = find.map_or("", |find| find.id.as_str()),
        great = find.is_some_and(|find| find.great),
        goods = %items(&rows(w, &last.moved), None).join(", "),
        worth_cr = worth(&rows(w, &last.moved)),
        "tacsim: a core of the lode test"
    );
    Some(told)
}

/// The worth of all of `rows`, credits.
fn worth(rows: &[Row]) -> u64 {
    rows.iter()
        .fold(0_u64, |sum, row| sum.saturating_add(row.worth_cr()))
}

/// `FLIGHT RECORDER, 3 cases star iron, 6 rust cake, 1 t metal ore`: the find's title first, then the
/// dearest.
fn items(rows: &[Row], title: Option<&str>) -> Vec<String> {
    let mut items: Vec<String> = title.map(str::to_owned).into_iter().collect();
    let mut cases = false;
    let mut order: Vec<&Row> = rows.iter().filter(|row| !row.is_find).collect();
    order.sort_by_key(|row| (row.ore, std::cmp::Reverse(row.unit_cr)));
    for row in order {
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
    items
}

/// The words of the core that `last` finished, read again from the ground.
fn lines_of(
    w: &World,
    reads: &dyn SurfaceReads,
    record: &RigRecord,
    last: &Outcome,
    notes: Option<&CoreNotes>,
) -> Option<Told> {
    let site = chart::site_context(w, &last.site).ok()?;
    let (lode, core, echo, _, mined) = core_of(&site, last)?;
    let addr = site
        .scheme()
        .pocket_address(mined.pocket[0], mined.pocket[1])?;
    let find = found(w, lode, &core, last, notes);
    let rows = rows(w, &last.moved);
    let lifted = format!(
        "{}, about {} cr.",
        items(&rows, find.map(|(find, _)| find.title.as_str())).join(", "),
        worth(&rows)
    );
    let head = format!("Rig {} cored {addr}: ", last.slot);
    let (mut first, mut log) = (format!("{head}{lifted}"), format!("{head}{lifted}"));
    if core.crushed {
        let table = w.module_state::<TacsimStore>().and_then(TacsimStore::goods);
        let label = |id: &CanonicalId| {
            table
                .and_then(|table| table.good(id))
                .map_or_else(|| id.to_string(), |def| def.label.clone())
        };
        let lost = lode.crushed_text(&core, echo.group, &label);
        first = format!("{head}{lost} {lifted}");
        log = format!("{head}crushed. {lifted}");
    }
    let ask = ask(w, reads, last.operator, record.tv, record);
    match core.sign.filter(|_| mined.end != Some(RunEnd::WorkedOut)) {
        Some(sign) => {
            let sign = format!(" {}", sign.short());
            log.push_str(&sign);
            // The question says the sign with its odds, so it is not said twice.
            if !ask.as_ref().is_some_and(|ask| ask.open) {
                first.push_str(&sign);
            }
        }
        None => {
            let worked_out = tv::RUN_WORKED_OUT
                .replace("{addr}", &addr)
                .replace("{ore}", &tv::ore_words(mined.good.as_str()));
            first.push_str(&worked_out);
            log.push_str(&worked_out);
        }
    }
    let mut lines = vec![first];
    if let Some((_, story)) = find {
        lines.extend(story.iter().cloned());
    }
    let echo = lode.odd_text(&core).map(str::to_owned);
    lines.extend(echo.clone());
    Some(Told {
        addr,
        echo,
        lines,
        ask: ask.map(|ask| ask.line()),
        log,
        found: find.is_some(),
    })
}

/// **What `+tv/<n>` ends with at the trial site**: the rig's last core, the question that is open, and
/// what is in the hopper. Only for the pilot of the rig's last act.
pub(crate) fn status(
    w: &World,
    reads: &dyn SurfaceReads,
    actor: ObjId,
    tv: ObjId,
    record: &RigRecord,
) -> Vec<String> {
    let Some(last) = record
        .last
        .as_ref()
        .filter(|last| last.operator == actor && is_trial(w, &last.site))
    else {
        return Vec::new();
    };
    let core = Some(last)
        .filter(|last| !last.moved.is_empty() && record.act.is_none() && record.run.is_none())
        .and_then(|last| lines_of(w, reads, record, last, notes_on(w, tv, actor)));
    let mut lines: Vec<String> = match core {
        Some(core) => core.text().lines().map(str::to_owned).collect(),
        None => ask(w, reads, actor, tv, record)
            .map(|ask| ask.line())
            .into_iter()
            .collect(),
    };
    let unit = tv::pool_unit(w);
    let read = |endpoint: EndpointRef, good: &CanonicalId| reads.pool(endpoint, good);
    let held = tv::hopper_contents_with(w, tv, unit.as_ref(), &read).unwrap_or_default();
    if !held.is_empty() {
        lines.push(IN_THE_HOPPER.replace("{load}", &load_words(w, &held)));
    }
    lines
}

/// `{load}`.
const IN_THE_HOPPER: &str = "In the hopper: {load}.";
