//! **The lode test** (one site, off by default: `[tacsim.surface].trial_site`): what a rig brings
//! up when it takes a pocket one core at a time.
//!
//! At the trial site a sounding tells an **echo** and not the pocket's class, a core is sorted into
//! named minerals, and the drill says something true about the next core before the pilot decides
//! whether to go deeper. Everything here is a pure keyed function of the ground, as
//! [`crate::surface::geology`] is: HMAC-SHA256 under the geology key over the pocket, the family,
//! the kind of draw and the depth in tonnes. So a restart, a retry or another rig changes nothing.
//! What is drawn is never stored and never serialized but in the server-only facts of a finish.
//!
//! The numbers and texts are one file, `content/surface/lode_ahuna.json`, or the operator's own
//! copy of it. [`Lode::load`] holds it to the goods table once at boot; a table that fails leaves
//! the site as every other one.

use std::collections::{BTreeMap, BTreeSet};

use mush_core::{CanonicalId, GeologyMac};
use serde::{Deserialize, Serialize};

use crate::definitions::GoodsTable;
use crate::surface::geology::{BodyGeology, OreFamily, words_of};

/// The HMAC domain of every draw here (version 1 of the message layout).
const LODE_DOMAIN: &[u8] = b"rustmush.lode.v1\0";
/// The shipped table.
pub const LODE_JSON: &str = include_str!("../../content/surface/lode_ahuna.json");

/// The kinds of draw, a byte of the message.
const DRAW_ODD: u8 = 0;
const DRAW_ECHO: u8 = 1;
const DRAW_CORE: u8 = 2;
const DRAW_FATE: u8 = 3;
const DRAW_SIGN: u8 = 4;
const DRAW_MIX: u8 = 5;

/// The most stories of one find, and the most cores and holes that a rig's notes keep.
const MAX_STORIES: usize = 32;
const MAX_HEARD: usize = 12;
const MAX_LEFT: usize = 64;

/// `[tacsim.surface].trial_site` and `trial_table`, as the host read them.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct LodeTrial {
    /// The site's port entry (`ahuna_port`).
    pub site: String,
    /// The operator's own table; `None` is the shipped one.
    pub table: Option<String>,
}

// ---- the table --------------------------------------------------------------------------------

#[derive(Clone, Debug, Deserialize)]
#[serde(deny_unknown_fields)]
struct Table {
    version: u32,
    site: String,
    core: CoreRule,
    echo: EchoRule,
    odd: OddRule,
    quality_pm: QualityRows,
    grade_pm: ByQuality<[u16; 4]>,
    one_grade_better_pm: BTreeMap<String, u16>,
    cases_by_rank: ByGrade,
    best_case_pm: BestCase,
    heat: Vec<HeatRow>,
    find_pm: BTreeMap<String, u16>,
    sign: SignRule,
    groups: ByGroup,
    texts: Texts,
    finds: Vec<Find>,
}

#[derive(Clone, Debug, Deserialize)]
#[serde(deny_unknown_fields)]
struct CoreRule {
    secs: u32,
    tonnes: [u8; 2],
    room_t: u8,
    cases: u8,
}

#[derive(Clone, Debug, Deserialize)]
#[serde(deny_unknown_fields)]
struct EchoRule {
    strong_pm: u16,
    heavy_pm: u16,
    odd_pm: u16,
    shallow_max_t: u8,
    deep_min_t: u8,
}

#[derive(Clone, Debug, Deserialize)]
#[serde(deny_unknown_fields)]
struct OddRule {
    find_pm: u16,
    nest_pm: u16,
    slab_pm: u16,
    depth_t: [u8; 2],
}

/// One value for each quality of ground, poorest first.
#[derive(Clone, Copy, Debug, Deserialize)]
#[serde(deny_unknown_fields)]
struct ByQuality<T> {
    plain: T,
    mixed: T,
    veined: T,
    lode: T,
}

#[derive(Clone, Debug, Deserialize)]
#[serde(deny_unknown_fields)]
struct QualityRows {
    faint: ByQuality<u16>,
    strong: ByQuality<u16>,
}

/// The mixes of each grade: the cases of each rank, the cheapest first. A core has one of them.
#[derive(Clone, Debug, Deserialize)]
#[serde(deny_unknown_fields)]
struct ByGrade {
    dull: Vec<[u8; 5]>,
    fair: Vec<[u8; 5]>,
    good: Vec<[u8; 5]>,
    rich: Vec<[u8; 5]>,
}

/// How often the cases of a group's best mineral are in a core whose grade has them, in 1000. In the
/// others they are cases of the mineral below it.
#[derive(Clone, Copy, Debug, Deserialize)]
#[serde(deny_unknown_fields)]
struct BestCase {
    metallic: u16,
    heavy: u16,
    briny: u16,
    dark: u16,
}

#[derive(Clone, Debug, Deserialize)]
#[serde(deny_unknown_fields)]
struct HeatRow {
    from_t: u8,
    word: String,
    crush_pm: u16,
}

#[derive(Clone, Debug, Deserialize)]
#[serde(deny_unknown_fields)]
struct SignRule {
    tell_pm: u16,
    ring_find_pm: u16,
    ring_other_pm: u16,
}

#[derive(Clone, Debug, Deserialize)]
#[serde(deny_unknown_fields)]
struct ByGroup {
    metallic: [CanonicalId; 5],
    heavy: [CanonicalId; 5],
    briny: [CanonicalId; 5],
    dark: [CanonicalId; 5],
}

#[derive(Clone, Debug, Deserialize)]
#[serde(deny_unknown_fields)]
struct Texts {
    richer: String,
    same: String,
    leaner: String,
    none: String,
    ring: String,
    odd_below: String,
    slab: String,
    nest: String,
    crushed: String,
    first: String,
}

/// **Something in a core that is no ore.**
#[derive(Clone, Debug, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Find {
    /// Its good.
    pub id: CanonicalId,
    /// Its name as a headline.
    pub title: String,
    share_pm: u16,
    /// One of the dear ones.
    pub great: bool,
    /// What may be told of it, each in some lines.
    pub stories: Vec<Vec<String>>,
}

impl Find {
    /// **Which story a pilot hears**, by the ground's own `draw`: none that was among the last ones
    /// `told` to them (the newest last), until they have heard all the others.
    #[must_use]
    pub fn story(&self, draw: u64, told: &[u8]) -> u8 {
        let recent = told.iter().rev().take(self.stories.len().saturating_sub(1));
        let recent: BTreeSet<u8> = recent.copied().collect();
        let fresh: Vec<u8> = (0_u8..)
            .take(self.stories.len())
            .filter(|story| !recent.contains(story))
            .collect();
        u64::try_from(fresh.len())
            .ok()
            .and_then(|len| usize::try_from(draw.checked_rem(len)?).ok())
            .and_then(|index| fresh.get(index).copied())
            .unwrap_or(0)
    }
}

/// **A core that a pilot took**: where it began and ended. What the drill said after it is read again
/// from the ground.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Heard {
    pocket: [i64; 2],
    family: OreFamily,
    from_t: u32,
    depth_t: u32,
}

/// A hole (pocket and family) and the depth that it was left at, tonnes.
type Left = (i64, i64, OreFamily, u32);

/// **What the operator of a rig has heard and found with it at the trial site**, kept in the rig's
/// projection: so a sign is told again where it still holds, and a story is not told twice running.
#[derive(Clone, Debug, Default, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct CoreNotes {
    /// The last cores, the newest last.
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    heard: Vec<Heard>,
    /// The depth that each hole was left at, by a core or by a plan, the newest last. It outlives the
    /// signs, so that a spent odd echo is not told again far from the site.
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    left: Vec<Left>,
    /// By find: when each came up and which story it told, the newest last.
    #[serde(default, skip_serializing_if = "BTreeMap::is_empty")]
    finds: BTreeMap<CanonicalId, Vec<(i64, u8)>>,
}

impl CoreNotes {
    /// The hole that was worked last stands as it is now. When there are too many, the oldest one that
    /// is not `odd` goes first: an odd echo that comes back would take the first place on a chart.
    fn leave(&mut self, hole: Left, odd: impl Fn(&Left) -> bool) {
        self.left
            .retain(|(x, y, family, _)| (*x, *y, *family) != (hole.0, hole.1, hole.2));
        self.left.push(hole);
        if self.left.len() > MAX_LEFT {
            let oldest = self.left.iter().position(|hole| !odd(hole)).unwrap_or(0);
            self.left.remove(oldest);
        }
    }
}

// ---- what a player reads ----------------------------------------------------------------------

/// The four groups of minerals.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Group {
    /// Metal ore.
    Metallic,
    /// Some metal pockets (`echo.heavy_pm`), and strategic ore.
    Heavy,
    /// Ice ore.
    Briny,
    /// Carbon ore.
    Dark,
}

impl Group {
    /// The group as a player reads it.
    #[must_use]
    pub const fn word(self) -> &'static str {
        match self {
            Group::Metallic => "metallic",
            Group::Heavy => "heavy",
            Group::Briny => "briny",
            Group::Dark => "dark",
        }
    }
}

/// How the pocket answers a sounding, the best last.
#[derive(Clone, Copy, Debug, PartialEq, Eq, PartialOrd, Ord)]
pub enum Strength {
    /// Quiet.
    Faint,
    /// Loud.
    Strong,
    /// Something down there is not this ore.
    Odd,
}

impl Strength {
    /// The word of a `hint`.
    #[must_use]
    pub const fn word(self) -> &'static str {
        match self {
            Strength::Faint => "faint",
            Strength::Strong => "strong",
            Strength::Odd => "odd",
        }
    }

    /// The map's glyph.
    #[must_use]
    pub const fn glyph(self) -> char {
        match self {
            Strength::Faint => ';',
            Strength::Strong => '!',
            Strength::Odd => '*',
        }
    }
}

/// **What a sounding tells of one family of a pocket**: never its class and never its tonnes.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Echo {
    /// The group.
    pub group: Group,
    /// The strength.
    pub strength: Strength,
    /// How deep the pocket goes: `shallow`, `middle` or `deep`.
    pub depth: &'static str,
    /// The tonnes that were drilled out of it, which every map shows as a pit.
    pub drawn_t: u32,
}

impl Echo {
    /// `strong metallic echo, deep`, or `odd echo, no match`; of a drilled hole also `, drilled to 7 t`.
    #[must_use]
    pub fn text(self) -> String {
        let mut text = if self.strength == Strength::Odd {
            "odd echo, no match".to_owned()
        } else {
            format!("{} {} echo", self.strength.word(), self.group.word())
        };
        if self.strength != Strength::Odd && self.depth != "middle" {
            text.push_str(&format!(", {}", self.depth));
        }
        if self.drawn_t > 0 {
            text.push_str(&format!(", drilled to {} t", self.drawn_t));
        }
        text
    }
}

/// How good one core's ground is.
#[derive(Clone, Copy, Debug, PartialEq, Eq, PartialOrd, Ord)]
pub enum Grade {
    /// Dull.
    Dull,
    /// Fair.
    Fair,
    /// Good.
    Good,
    /// Rich.
    Rich,
}

impl Grade {
    const ALL: [Grade; 4] = [Grade::Dull, Grade::Fair, Grade::Good, Grade::Rich];

    /// The grade as a player reads it.
    #[must_use]
    pub const fn word(self) -> &'static str {
        match self {
            Grade::Dull => "dull",
            Grade::Fair => "fair",
            Grade::Good => "good",
            Grade::Rich => "rich",
        }
    }

    const fn better(self) -> Grade {
        match self {
            Grade::Dull => Grade::Fair,
            Grade::Fair => Grade::Good,
            Grade::Good | Grade::Rich => Grade::Rich,
        }
    }
}

/// **What the drill says of the next core**: always true, or nothing.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Sign {
    /// The next core's ground is better than this one's.
    Richer,
    /// The same.
    Same,
    /// Poorer.
    Leaner,
    /// The drill does not say.
    None,
    /// Something hard: a find about one time in two.
    Ring,
}

impl Sign {
    /// The word of an `ask`.
    #[must_use]
    pub const fn word(self) -> &'static str {
        match self {
            Sign::Richer => "richer",
            Sign::Same => "same",
            Sign::Leaner => "leaner",
            Sign::None => "none",
            Sign::Ring => "ring",
        }
    }

    /// The short form, which ends a core's first line.
    #[must_use]
    pub const fn short(self) -> &'static str {
        match self {
            Sign::Richer => "Richer below.",
            Sign::Same => "About the same below.",
            Sign::Leaner => "Leaner below.",
            Sign::None => "No clear sign from below.",
            Sign::Ring => "Something hard rings on the bit.",
        }
    }
}

/// What made an odd echo, when this core brought it up and it was no find.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Odd {
    /// The best ground, from here down.
    Nest,
    /// Black rock.
    Slab,
}

/// **One core of a pocket**, in order from the top.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Core {
    /// The tonnes drawn before it.
    pub from_t: u32,
    /// The tonnes it lifts.
    pub tonnes: u32,
    /// Its ground.
    pub grade: Grade,
    /// The drill crushed its cases.
    pub crushed: bool,
    /// Its rich ground has the group's best mineral.
    best: bool,
    /// The draw that picks one of its grade's mixes.
    mix: u64,
    /// What lay in it that is no ore: an index of the table's finds.
    find: Option<usize>,
    /// The draw that picks the find's story.
    pub story: u64,
    /// What made the echo came up with it.
    pub odd: Option<Odd>,
    /// What made the echo is still further down.
    pub odd_below: bool,
    /// What the drill says of the next core; `None` when this is the last one.
    pub sign: Option<Sign>,
}

/// **The ground of one family of a pocket**, as the draws key it.
#[derive(Clone, Copy, Debug)]
pub struct Hole<'a> {
    /// The live key.
    pub mac: &'a GeologyMac,
    /// The body.
    pub body: &'a BodyGeology,
    /// The pocket on the body's lattice, x normalised.
    pub pocket: (i64, i64),
    /// The family.
    pub family: OreFamily,
    /// The pocket's tonnes of it.
    pub tonnes: u8,
}

impl Hole<'_> {
    /// One HMAC per (pocket, family, kind of draw, depth), as four `u64`s.
    fn draw(&self, kind: u8, depth_t: u32) -> [u64; 4] {
        let mut message = LODE_DOMAIN.to_vec();
        message.extend_from_slice(self.body.body.as_str().as_bytes());
        message.push(0);
        message.extend_from_slice(&self.pocket.0.to_le_bytes());
        message.extend_from_slice(&self.pocket.1.to_le_bytes());
        message.push(self.family.code());
        message.push(kind);
        message.extend_from_slice(&depth_t.to_le_bytes());
        words_of(self.mac.draw(&message))
    }
}

/// Whether a draw falls inside `pm` in a thousand.
fn hit(draw: u64, pm: u16) -> bool {
    draw % 1_000 < u64::from(pm)
}

/// The index of a per-mille row that a draw falls on.
fn pick(row: &[u16], draw: u64) -> usize {
    let roll = draw % 1_000;
    let mut acc = 0_u64;
    for (index, weight) in row.iter().enumerate() {
        acc = acc.saturating_add(u64::from(*weight));
        if roll < acc {
            return index;
        }
    }
    row.len().saturating_sub(1)
}

/// A value of `lo..=hi`.
fn uniform([lo, hi]: [u8; 2], draw: u64) -> u32 {
    let span = u64::from(hi.saturating_sub(lo)).saturating_add(1);
    u32::from(lo).saturating_add(u32::try_from(draw % span).unwrap_or(0))
}

/// The last step at or above `depth_t`; steps never add up.
fn step(steps: &[(u32, u16)], depth_t: u32) -> u16 {
    steps
        .iter()
        .rev()
        .find(|(from, _)| *from <= depth_t)
        .map_or(0, |(_, pm)| *pm)
}

/// `{"from_2t": 950, …}` as steps, shallowest first.
fn steps_of(rows: &BTreeMap<String, u16>) -> Result<Vec<(u32, u16)>, String> {
    let mut steps = rows
        .iter()
        .map(|(key, pm)| {
            key.strip_prefix("from_")
                .and_then(|rest| rest.strip_suffix('t'))
                .and_then(|depth| depth.parse().ok())
                .map(|depth: u32| (depth, *pm))
                .ok_or_else(|| format!("`{key}` is not a depth such as from_5t"))
        })
        .collect::<Result<Vec<_>, _>>()?;
    steps.sort_unstable();
    Ok(steps)
}

/// **What one core puts into the hopper**, and the mass on both sides of it.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub(crate) struct Sorted {
    /// The depth it is the core of.
    pub(crate) from_t: u32,
    /// The ore it takes out of the ground, tonnes.
    pub(crate) tonnes: u32,
    /// The part of it that stays plain ore, tonnes.
    pub(crate) plain_t: u32,
    /// What the hopper gains: the plain ore and the cases.
    pub(crate) goods: BTreeMap<CanonicalId, u64>,
    /// The mass that leaves the ground.
    pub(crate) debit_kg: u64,
    /// The mass that the hopper gains.
    pub(crate) credit_kg: u64,
}

/// **The checked table of the trial site.**
#[derive(Clone, Debug)]
pub struct Lode {
    table: Table,
    site: CanonicalId,
    better: Vec<(u32, u16)>,
    find: Vec<(u32, u16)>,
    find_shares: Vec<u16>,
}

impl Lode {
    /// **The operator's trial, checked whole against the goods table**: every row of odds is a
    /// whole thousand, the cases of a sorted tonne weigh a tonne, every good stands in the goods
    /// table, stows as ore and packs no looser than the ore it comes out of, and a core never
    /// needs more room than the `blind_room_t` that an unread pocket asks for today.
    ///
    /// # Errors
    ///
    /// The first thing wrong, as a sentence.
    pub fn load(trial: &LodeTrial, goods: &GoodsTable, blind_room_t: u32) -> Result<Lode, String> {
        let text = trial.table.as_deref().unwrap_or(LODE_JSON);
        let table: Table = serde_json::from_str(text).map_err(|error| error.to_string())?;
        if table.version != 1 {
            return Err(format!("version {} is not 1", table.version));
        }
        if table.site != trial.site {
            return Err(format!(
                "the table is for {}, not {}",
                table.site, trial.site
            ));
        }
        let site = CanonicalId::new(&trial.site).map_err(|error| error.to_string())?;
        let lode = Lode {
            better: steps_of(&table.one_grade_better_pm)?,
            find: steps_of(&table.find_pm)?,
            find_shares: table.finds.iter().map(|find| find.share_pm).collect(),
            site,
            table,
        };
        lode.check_odds()?;
        lode.check_goods(goods, blind_room_t)?;
        lode.check_texts()?;
        Ok(lode)
    }

    fn check_odds(&self) -> Result<(), String> {
        let table = &self.table;
        let sums = |name: &str, row: &[u16]| {
            let sum: u32 = row.iter().map(|pm| u32::from(*pm)).sum();
            if sum == 1_000 {
                Ok(())
            } else {
                Err(format!("{name} adds up to {sum}, not 1000"))
            }
        };
        sums(
            "odd",
            &[table.odd.find_pm, table.odd.nest_pm, table.odd.slab_pm],
        )?;
        sums("finds", &self.find_shares)?;
        for (name, row) in [
            ("quality_pm.faint", table.quality_pm.faint),
            ("quality_pm.strong", table.quality_pm.strong),
        ] {
            sums(name, &[row.plain, row.mixed, row.veined, row.lode])?;
        }
        let grades = table.grade_pm;
        for row in [grades.plain, grades.mixed, grades.veined, grades.lode] {
            sums("a row of grade_pm", &row)?;
        }
        let singles = [
            table.echo.strong_pm,
            table.echo.heavy_pm,
            table.echo.odd_pm,
            table.best_case_pm.metallic,
            table.best_case_pm.heavy,
            table.best_case_pm.briny,
            table.best_case_pm.dark,
            table.sign.tell_pm,
            table.sign.ring_find_pm,
            table.sign.ring_other_pm,
        ];
        if singles
            .into_iter()
            .chain(self.better.iter().map(|(_, pm)| *pm))
            .chain(self.find.iter().map(|(_, pm)| *pm))
            .chain(table.heat.iter().map(|row| row.crush_pm))
            .any(|pm| pm > 1_000)
        {
            return Err("odds are at most 1000".to_owned());
        }
        // The number is told in a hundred, so it is a whole one.
        if table.heat.first().map(|row| row.from_t) != Some(0)
            || !table.heat.is_sorted_by(|a, b| a.from_t < b.from_t)
            || table.heat.iter().any(|row| row.crush_pm % 10 != 0)
        {
            return Err("heat begins at 0 t, goes down, and crushes a whole number in 100".into());
        }
        let ([low, high], [odd_low, odd_high]) = (table.core.tonnes, table.odd.depth_t);
        if low == 0 || low > high || high > table.core.room_t || odd_low > odd_high {
            return Err("a core lifts 1 t up to its room, the smaller number first".to_owned());
        }
        if !(1..=86_400).contains(&table.core.secs) {
            return Err("a core takes 1 to 86400 IC seconds".to_owned());
        }
        Ok(())
    }

    fn check_goods(&self, goods: &GoodsTable, blind_room_t: u32) -> Result<(), String> {
        let table = &self.table;
        if u32::from(table.core.room_t) > blind_room_t {
            return Err(format!(
                "a core needs {} t of room, more than the {blind_room_t} t of a blind one",
                table.core.room_t
            ));
        }
        let cases = u64::from(table.core.cases);
        for grade in Grade::ALL {
            let mixes = self.of_grade(grade);
            let whole = |mix: &[u8; 5]| mix.iter().map(|n| u64::from(*n)).sum::<u64>() == cases;
            if mixes.is_empty() || !mixes.iter().all(whole) || cases == 0 {
                return Err(format!("{} ground is not {cases} cases", grade.word()));
            }
        }
        let volume = CanonicalId::new("si.volume_l").map_err(|error| error.to_string())?;
        let check = |id: &CanonicalId, ores: &[&str], prize: bool, is_find: bool| {
            let good = goods
                .good(id)
                .ok_or_else(|| format!("{id} is not in the goods table"))?;
            if good.stowage.as_str() != "stow.ore" {
                return Err(format!("{id} does not stow as ore"));
            }
            if good.mass_kg_per_unit().and_then(|kg| kg.checked_mul(cases)) != Some(1_000) {
                return Err(format!("{cases} cases of {id} are not a tonne"));
            }
            if (good.prize, good.is_find) != (prize, is_find) {
                return Err(format!("{id} is marked wrongly as a prize or a find"));
            }
            for ore in ores {
                let packs = |good: Option<&crate::definitions::GoodDef>| {
                    good.and_then(|good| good.per_unit(&volume))
                };
                let ore = CanonicalId::new(ore)
                    .ok()
                    .and_then(|ore| packs(goods.good(&ore)));
                let packed = packs(Some(good)).and_then(|l| l.checked_mul(cases));
                if packed.zip(ore).is_none_or(|(case, ore)| case > ore) {
                    return Err(format!("{id} packs looser than its ore"));
                }
            }
            Ok(())
        };
        let metal = crate::surface::opening::ore_good(OreFamily::Metals);
        let ice = crate::surface::opening::ore_good(OreFamily::Volatiles);
        let carbon = crate::surface::opening::ore_good(OreFamily::CarbonFeedstock);
        let strategic = crate::surface::opening::ore_good(OreFamily::StrategicElements);
        for (ids, ores) in [
            (&table.groups.metallic, vec![metal]),
            (&table.groups.heavy, vec![metal, strategic]),
            (&table.groups.briny, vec![ice]),
            (&table.groups.dark, vec![carbon]),
        ] {
            if ids.iter().collect::<BTreeSet<_>>().len() != ids.len() {
                return Err("a group names five different minerals".to_owned());
            }
            for (rank, id) in ids.iter().enumerate() {
                check(id, &ores, rank == ids.len() - 1, false)?;
            }
        }
        for find in &table.finds {
            check(&find.id, &[metal, strategic, ice, carbon], false, true)?;
        }
        Ok(())
    }

    fn check_texts(&self) -> Result<(), String> {
        let texts = &self.table.texts;
        let signs = [
            &texts.richer,
            &texts.same,
            &texts.leaner,
            &texts.none,
            &texts.ring,
        ];
        if signs.into_iter().any(|text| !text.contains("{n}"))
            || ["{grade}", "{lost}", "{cheapest}"]
                .iter()
                .any(|slot| !texts.crushed.contains(slot))
        {
            return Err("a text lacks its {n}, {grade}, {lost} or {cheapest}".to_owned());
        }
        if self.table.finds.iter().any(|find| {
            find.title.is_empty()
                || !(1..=MAX_STORIES).contains(&find.stories.len())
                || find.stories.iter().any(Vec::is_empty)
        }) {
            return Err(format!(
                "every find has a title and 1 to {MAX_STORIES} stories"
            ));
        }
        Ok(())
    }

    /// The trial site's port entry.
    #[must_use]
    pub fn site(&self) -> &CanonicalId {
        &self.site
    }

    /// The IC seconds of a core, on any ground.
    #[must_use]
    pub fn core_secs(&self) -> u32 {
        self.table.core.secs
    }

    /// The free room a core asks for, always: so the room tells nothing.
    #[must_use]
    pub fn room_t(&self) -> u32 {
        u32::from(self.table.core.room_t)
    }

    /// How hot the drill is with `depth_t` drawn, and how many cores in 100 it crushes there. Both
    /// go by the depth alone.
    #[must_use]
    pub fn heat(&self, depth_t: u32) -> (&str, u16) {
        self.table
            .heat
            .iter()
            .rev()
            .find(|row| u32::from(row.from_t) <= depth_t)
            .map_or(("cool", 0), |row| (row.word.as_str(), row.crush_pm / 10))
    }

    /// The heat as a sentence, with its number. A last core of 1 t is never crushed.
    #[must_use]
    pub fn heat_text(&self, depth_t: u32) -> String {
        match self.heat(depth_t) {
            (word, 0) => format!("The drill is {word}."),
            (word, n) => {
                format!("The drill is {word}: {n} in 100 full cores come up crushed.")
            }
        }
    }

    /// The mixes of `grade`: the cases of each rank, cheapest first.
    fn of_grade(&self, grade: Grade) -> &[[u8; 5]] {
        let rows = &self.table.cases_by_rank;
        match grade {
            Grade::Dull => &rows.dull,
            Grade::Fair => &rows.fair,
            Grade::Good => &rows.good,
            Grade::Rich => &rows.rich,
        }
    }

    /// The cases of each rank in the ground of `core`, cheapest first, before any crushing.
    fn ranks(&self, core: &Core) -> [u8; 5] {
        let mixes = self.of_grade(core.grade);
        let [first, second, third, fourth, best] = u64::try_from(mixes.len())
            .ok()
            .and_then(|len| usize::try_from(core.mix.checked_rem(len)?).ok())
            .and_then(|index| mixes.get(index).copied())
            .unwrap_or_default();
        if core.best {
            [first, second, third, fourth, best]
        } else {
            [first, second, third, fourth.saturating_add(best), 0]
        }
    }

    /// A group's minerals, cheapest first.
    fn minerals(&self, group: Group) -> &[CanonicalId; 5] {
        let groups = &self.table.groups;
        match group {
            Group::Metallic => &groups.metallic,
            Group::Heavy => &groups.heavy,
            Group::Briny => &groups.briny,
            Group::Dark => &groups.dark,
        }
    }

    /// The group of a pocket, by its family and the draw that makes some metal ore heavy.
    fn group(&self, family: OreFamily, heavy: u64) -> Group {
        match family {
            OreFamily::Metals if hit(heavy, self.table.echo.heavy_pm) => Group::Heavy,
            OreFamily::Metals => Group::Metallic,
            OreFamily::StrategicElements => Group::Heavy,
            OreFamily::Volatiles => Group::Briny,
            OreFamily::CarbonFeedstock => Group::Dark,
        }
    }

    /// The tonne that the thing behind an odd echo lies in, never the last one: so its core is 2 t or
    /// more. `None` for a pocket that has no such thing.
    fn odd_at(&self, hole: &Hole<'_>) -> Option<u32> {
        let [odd, _, depth, _] = hole.draw(DRAW_ODD, 0);
        hit(odd, self.table.echo.odd_pm).then(|| {
            uniform(self.table.odd.depth_t, depth).min(u32::from(hole.tonnes).saturating_sub(2))
        })
    }

    /// **The echo of one family of a pocket that is drilled to `drawn_t`**; `None` when it holds none.
    /// An echo is odd only while its cause is down there. The hole and its depth are on every map, so
    /// this tells nobody more than a sounding of the hole would.
    #[must_use]
    pub fn echo(&self, hole: &Hole<'_>, drawn_t: u32) -> Option<Echo> {
        if hole.tonnes == 0 {
            return None;
        }
        let rule = &self.table.echo;
        let [strong, heavy, ..] = hole.draw(DRAW_ECHO, 0);
        Some(Echo {
            drawn_t,
            group: self.group(hole.family, heavy),
            strength: if self.odd_at(hole).is_some_and(|at| drawn_t <= at) {
                Strength::Odd
            } else if hit(strong, rule.strong_pm) {
                Strength::Strong
            } else {
                Strength::Faint
            },
            depth: if hole.tonnes <= rule.shallow_max_t {
                "shallow"
            } else if hole.tonnes >= rule.deep_min_t {
                "deep"
            } else {
                "middle"
            },
        })
    }

    /// **Every core of a pocket**, from the top down; none when it holds no ore of the family.
    #[must_use]
    pub fn cores(&self, hole: &Hole<'_>) -> Vec<Core> {
        self.cores_from(hole, 0)
    }

    /// The cores from `from_t` down. A core is drawn by the depth it begins at, whatever drew the
    /// tonnes above it: a plan, a crew or a run from before the trial may stop at any tonne.
    fn cores_from(&self, hole: &Hole<'_>, mut from_t: u32) -> Vec<Core> {
        let table = &self.table;
        let tonnes = u32::from(hole.tonnes);
        let [_, odd_kind, ..] = hole.draw(DRAW_ODD, 0);
        let [strong, heavy, quality, _] = hole.draw(DRAW_ECHO, 0);
        let best_pm = match self.group(hole.family, heavy) {
            Group::Metallic => table.best_case_pm.metallic,
            Group::Heavy => table.best_case_pm.heavy,
            Group::Briny => table.best_case_pm.briny,
            Group::Dark => table.best_case_pm.dark,
        };
        let odd_at = self.odd_at(hole);
        let kind = pick(
            &[table.odd.find_pm, table.odd.nest_pm, table.odd.slab_pm],
            odd_kind,
        );
        let row = if hit(strong, table.echo.strong_pm) {
            table.quality_pm.strong
        } else {
            table.quality_pm.faint
        };
        let ground = pick(&[row.plain, row.mixed, row.veined, row.lode], quality);
        let mut cores: Vec<Core> = Vec::new();
        while from_t < tonnes {
            let [size, grade, better, find] = hole.draw(DRAW_CORE, from_t);
            let [which, crush, story, best] = hole.draw(DRAW_FATE, from_t);
            let lifts = uniform(table.core.tonnes, size).min(tonnes.saturating_sub(from_t));
            let [mix, ..] = hole.draw(DRAW_MIX, from_t);
            let end = from_t.saturating_add(lifts);
            let here = odd_at.is_some_and(|at| from_t <= at && at < end);
            let nest = kind == 1 && odd_at.is_some_and(|at| at < end);
            let grades = match if nest { 3 } else { ground } {
                0 => table.grade_pm.plain,
                1 => table.grade_pm.mixed,
                2 => table.grade_pm.veined,
                _ => table.grade_pm.lode,
            };
            let mut found = Grade::ALL
                .into_iter()
                .nth(pick(&grades, grade))
                .unwrap_or(Grade::Dull);
            if hit(better, step(&self.better, from_t)) {
                found = found.better();
            }
            let slab = here && kind == 2;
            if slab {
                found = Grade::Dull;
            }
            let is_find = lifts >= 2
                && match odd_at {
                    Some(_) => here && kind == 0,
                    None => hit(find, step(&self.find, from_t)),
                };
            let (_, hot) = self.heat(from_t);
            cores.push(Core {
                from_t,
                tonnes: lifts,
                grade: found,
                crushed: lifts >= 2 && !is_find && !slab && hit(crush, hot.saturating_mul(10)),
                best: hit(best, best_pm),
                mix,
                find: is_find.then(|| pick(&self.find_shares, which)),
                story,
                odd: match kind {
                    1 if here => Some(Odd::Nest),
                    2 if here => Some(Odd::Slab),
                    _ => None,
                },
                odd_below: odd_at.is_some_and(|at| end <= at),
                sign: None,
            });
            from_t = end;
        }
        // The sign speaks of the next core's ground before any crushing.
        let nexts: Vec<Core> = cores.iter().skip(1).cloned().collect();
        for (core, next) in cores.iter_mut().zip(&nexts) {
            let [ring, tell, ..] = hole.draw(DRAW_SIGN, next.from_t);
            let ring_pm = if next.find.is_some() {
                table.sign.ring_find_pm
            } else {
                table.sign.ring_other_pm
            };
            core.sign = Some(if next.tonnes < 2 {
                Sign::None
            } else if hit(ring, ring_pm) {
                Sign::Ring
            } else if !hit(tell, table.sign.tell_pm) {
                Sign::None
            } else {
                match next.grade.cmp(&core.grade) {
                    std::cmp::Ordering::Greater => Sign::Richer,
                    std::cmp::Ordering::Equal => Sign::Same,
                    std::cmp::Ordering::Less => Sign::Leaner,
                }
            });
        }
        cores
    }

    /// The core that begins with `from_t` drawn. `None` for a barren or worked-out pocket.
    #[must_use]
    pub fn core_at(&self, hole: &Hole<'_>, from_t: u32) -> Option<Core> {
        self.cores_from(hole, from_t).into_iter().next()
    }

    /// **The cases of a core**: a last core of 1 t is plain ore and has none. A crushed core is all
    /// the group's cheapest mineral. A find takes the place of one case of the cheapest rank there.
    #[must_use]
    pub fn cases(&self, core: &Core, group: Group) -> Vec<(CanonicalId, u64)> {
        if core.tonnes < 2 {
            return Vec::new();
        }
        let mut ranks = if core.crushed {
            [self.table.core.cases, 0, 0, 0, 0]
        } else {
            self.ranks(core)
        };
        let find = core.find.and_then(|index| self.table.finds.get(index));
        if find.is_some()
            && let Some(cheapest) = ranks.iter_mut().find(|n| **n > 0)
        {
            *cheapest -= 1;
        }
        self.minerals(group)
            .iter()
            .cloned()
            .zip(ranks.map(u64::from))
            .chain(find.map(|find| (find.id.clone(), 1)))
            .filter(|(_, qty)| *qty > 0)
            .collect()
    }

    /// **What a core puts into the hopper**, weighed by the goods table: one tonne of it sorted
    /// into cases and the rest plain `ore`.
    pub(crate) fn sorted(
        &self,
        core: &Core,
        group: Group,
        ore: &CanonicalId,
        goods: &GoodsTable,
    ) -> Option<Sorted> {
        let cases = self.cases(core, group);
        let plain_t = core.tonnes.saturating_sub(u32::from(!cases.is_empty()));
        let mut credit: BTreeMap<CanonicalId, u64> = cases.into_iter().collect();
        credit.insert(ore.clone(), u64::from(plain_t));
        let kg =
            |good: &CanonicalId, qty: u64| goods.good(good)?.mass_kg_per_unit()?.checked_mul(qty);
        Some(Sorted {
            from_t: core.from_t,
            tonnes: core.tonnes,
            plain_t,
            debit_kg: kg(ore, u64::from(core.tonnes))?,
            credit_kg: credit
                .iter()
                .try_fold(0_u64, |sum, (good, qty)| sum.checked_add(kg(good, *qty)?))?,
            goods: credit,
        })
    }

    /// **The question's sentence**: the sign with the heat's number, and whether what made the echo
    /// is still below. `depth_t` is the depth the next core begins at.
    #[must_use]
    pub fn question(&self, sign: Sign, odd_below: bool, depth_t: u32) -> String {
        let texts = &self.table.texts;
        let text = match sign {
            Sign::Richer => &texts.richer,
            Sign::Same => &texts.same,
            Sign::Leaner => &texts.leaner,
            Sign::None => &texts.none,
            Sign::Ring => &texts.ring,
        }
        .replace("{n}", &self.heat(depth_t).1.to_string());
        if odd_below {
            format!("{text} {}", texts.odd_below)
        } else {
            text
        }
    }

    /// The line of what made the echo, when this core brought it up and it was no find.
    #[must_use]
    pub fn odd_text(&self, core: &Core) -> Option<&str> {
        core.odd.map(|odd| match odd {
            Odd::Nest => self.table.texts.nest.as_str(),
            Odd::Slab => self.table.texts.slab.as_str(),
        })
    }

    /// `crushed. It was good ground: cobalt bloom and star iron, ground to rust cake.`
    #[must_use]
    pub fn crushed_text(
        &self,
        core: &Core,
        group: Group,
        label: &dyn Fn(&CanonicalId) -> String,
    ) -> String {
        let minerals = self.minerals(group);
        let lost: Vec<String> = minerals
            .iter()
            .zip(self.ranks(core))
            .skip(1)
            .filter(|(_, qty)| *qty > 0)
            .map(|(id, _)| label(id))
            .rev()
            .collect();
        self.table
            .texts
            .crushed
            .replace("{grade}", core.grade.word())
            .replace("{lost}", &crate::surface::act::and_list(&lost))
            .replace(
                "{cheapest}",
                &minerals.first().map_or_else(String::new, label),
            )
    }

    /// **The find of a core.**
    #[must_use]
    pub fn find_of(&self, core: &Core) -> Option<&Find> {
        self.table.finds.get(core.find?)
    }

    /// The sentence that a pilot's first question ends with: they may leave, and who buys the cases.
    #[must_use]
    pub fn first_text(&self) -> &str {
        &self.table.texts.first
    }
}

pub(crate) mod words;

#[cfg(test)]
mod tests;
