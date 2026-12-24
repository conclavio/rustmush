//! **The jobs, the facility classes and the quote** (doc 36 cut GC.8; Q-36-35, Q-36-40, §4a).
//!
//! Pure: a hull's assessment becomes a list of jobs, each priced from the workshop tariff and
//! naming the least facility class that may do it, and an accepted list becomes the hull's
//! post-image through `mush_tactics`' workshop engine. Nothing here reads or writes the world.

use std::collections::BTreeMap;

use mush_core::{CanonicalId, ObjId};
use mush_tactics::TacticalUnit;
use mush_tactics::field_ops::{
    ComponentCondition, CustodyTitleStatus, ReplacementPartSpec, SectionCondition,
    UnitAnatomyProfile, WorkshopBook, WorkshopFacilityTariff, assess_tactical_unit,
};
use mush_tactics::unit::{CellAddr, CellId, ComponentId, SectionId};
use serde::{Deserialize, Serialize};

use crate::definitions::unit::{ComponentRole, UnitSpec};
use crate::definitions::{Catalog, GoodsTable};
use crate::space::bubble::SubsystemCrit;

/// **Where the work is done** (Q-36-35 as ruled 2026-11-02).
#[derive(Clone, Copy, Debug, PartialEq, Eq, PartialOrd, Ord, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum FacilityClass {
    /// A carrier's vehicle bay: minor work only, at [`CARRIER_TIME_FACTOR`] times the time.
    CarrierBay,
    /// A port workshop room (GC.7's `bay_refit` facilities): everything.
    Workshop,
}

impl FacilityClass {
    /// The word a quote prints.
    #[must_use]
    pub const fn word(self) -> &'static str {
        match self {
            Self::CarrierBay => "carrier bay",
            Self::Workshop => "workshop",
        }
    }
}

/// A carrier bay takes this many times the workshop's time for the same job, at the same cost
/// (Q-36-35, §4a: "doubles the time, not the cost"). Provisional.
pub const CARRIER_TIME_FACTOR: i64 = 2;

/// **One job on one hull** (Q-36-40): a change to cells and conditions only.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(tag = "job", rename_all = "snake_case", deny_unknown_fields)]
pub enum BayJob {
    /// Patch a standing section's armour and internals back to full.
    Armor {
        /// The section.
        section: SectionId,
    },
    /// Rebuild a destroyed section's shell.
    Rebuild {
        /// The section.
        section: SectionId,
    },
    /// Repair a damaged part in place.
    Mend {
        /// The part.
        component: ComponentId,
    },
    /// Repair a point-defense or sensor crit on a space hull's record, which no part of hers
    /// stands for ([`crate::space::custody::partless_crits`]; Q-53-12).
    Crit {
        /// The subsystem.
        crit: SubsystemCrit,
    },
    /// Clear a jammed part.
    Unjam {
        /// The part.
        component: ComponentId,
    },
    /// Fit a part of the slot's own definition where one is destroyed or missing: a part from
    /// the workshop's stores (doc 39 cut IN.6, `lot` named when the order is taken), or a
    /// traced part from a lot in the carrier's hold (GC.8b).
    Replace {
        /// The slot.
        component: ComponentId,
        /// The lot the part comes from: the store's, once an order takes it, or the hold's.
        #[serde(default, skip_serializing_if = "Option::is_none")]
        lot: Option<mush_inventory::LotId>,
    },
    /// Load rounds into a weapon's magazine, drawn from munitions goods (Q-36-36).
    Rearm {
        /// The weapon.
        component: ComponentId,
        /// Rounds the magazine is short.
        rounds: i64,
        /// The munitions good that loads it, or `None` for beam charge (a cell, not a good).
        good: Option<CanonicalId>,
        /// Units of `good` the rounds take (`ceil(rounds / rounds_per_unit)`), 0 without one.
        units: u64,
    },
    /// **Load a space hull's magazine** (doc 49 unit CC.7 part 2; Q-49-12): whole units of a
    /// space munitions good, drawn from her hold or bought from the workshop's stores
    /// ([`super::magazines`]); or decoy canisters, which are no good yet (doc 53 Q-53-13).
    Magazine {
        /// The mount, by its id on her hull, or [`crate::definitions::space_mount::DECOY_RACK`].
        mount: ComponentId,
        /// The rounds it loads: `units` times the good's rounds a unit, never past her fit.
        rounds: i64,
        /// The munitions good that loads it, or `None` for decoy canisters.
        good: Option<CanonicalId>,
        /// Whole units of `good`, 0 without one.
        units: u64,
    },
}

impl BayJob {
    /// The least facility class that may do this job (Q-36-35): armour, mending, unjamming and
    /// rearming in a carrier bay; rebuilding, replacing and loading what no good stands for in a
    /// workshop only, whose own the canisters are.
    #[must_use]
    pub const fn needs(&self) -> FacilityClass {
        match self {
            Self::Armor { .. }
            | Self::Mend { .. }
            | Self::Crit { .. }
            | Self::Unjam { .. }
            | Self::Rearm { .. }
            | Self::Magazine { good: Some(_), .. } => FacilityClass::CarrierBay,
            Self::Rebuild { .. } | Self::Replace { .. } | Self::Magazine { good: None, .. } => {
                FacilityClass::Workshop
            }
        }
    }

    /// Whether this job is a repair (Q-36-33's "repair": everything but loading rounds).
    #[must_use]
    pub const fn is_repair(&self) -> bool {
        !matches!(self, Self::Rearm { .. } | Self::Magazine { .. })
    }

    /// The selector word that picks this job in `+bay/order` (`armor`, `rebuild`, `mend`,
    /// `unjam`, `replace`, `rearm`).
    #[must_use]
    pub const fn kind_word(&self) -> &'static str {
        match self {
            Self::Armor { .. } => "armor",
            Self::Rebuild { .. } => "rebuild",
            Self::Mend { .. } | Self::Crit { .. } => "mend",
            Self::Unjam { .. } => "unjam",
            Self::Replace { .. } => "replace",
            Self::Rearm { .. } | Self::Magazine { .. } => "rearm",
        }
    }

    /// Which kind of job this is, as its record and the panel feed name it. Unlike
    /// [`Self::kind_word`] it tells every kind from the rest.
    const fn kind(&self) -> &'static str {
        match self {
            Self::Armor { .. } => "armor",
            Self::Rebuild { .. } => "rebuild",
            Self::Mend { .. } => "mend",
            Self::Crit { .. } => "crit",
            Self::Unjam { .. } => "unjam",
            Self::Replace { .. } => "replace",
            Self::Rearm { .. } => "rearm",
            Self::Magazine { .. } => "magazine",
        }
    }

    /// **The word that picks this job alone** in `+bay/order`: its kind and what it is on, as
    /// `unjam:turret.cannon`. A jammed mount that is short of rounds has two jobs, and its name
    /// alone picks both.
    #[must_use]
    pub fn selector(&self) -> String {
        format!("{}:{}", self.kind(), self.target())
    }

    /// Whether `word` picks this job: a kind, a section or part, or the two with a colon between.
    /// Either word for the kind will do, so that what `+bay` prints can be typed.
    #[must_use]
    pub fn answers_to(&self, word: &str) -> bool {
        let is_kind = |word: &str| {
            word.eq_ignore_ascii_case(self.kind()) || word.eq_ignore_ascii_case(self.kind_word())
        };
        let is_target = |word: &str| word.eq_ignore_ascii_case(self.target());
        match word.split_once(':') {
            Some((kind, target)) => is_kind(kind) && is_target(target),
            None => word.eq_ignore_ascii_case(self.kind_word()) || is_target(word),
        }
    }

    /// The section or part the job names.
    #[must_use]
    pub fn target(&self) -> &str {
        match self {
            Self::Armor { section } | Self::Rebuild { section } => section.as_str(),
            Self::Mend { component }
            | Self::Unjam { component }
            | Self::Replace { component, .. }
            | Self::Rearm { component, .. }
            | Self::Magazine {
                mount: component, ..
            } => component.as_str(),
            Self::Crit { crit } => crit.slug(),
        }
    }

    /// One line for the quote: `unjam turret.cannon`, `rearm hull.cannon (10 rounds, 10 ammo_he_105)`.
    #[must_use]
    pub fn describe(&self) -> String {
        match self {
            Self::Rearm {
                rounds,
                good: Some(good),
                units,
                ..
            } => format!("rearm {} ({rounds} rounds, {units} {good})", self.target()),
            Self::Rearm { rounds, .. } => {
                format!("recharge {} ({rounds} rounds)", self.target())
            }
            Self::Magazine {
                rounds,
                good: Some(good),
                units,
                ..
            } => format!("rearm {} ({rounds} rounds, {units} {good})", self.target()),
            Self::Magazine { rounds, .. } => {
                format!("rearm {} ({rounds} canisters)", self.target())
            }
            Self::Replace { lot: Some(lot), .. } => format!("fit {} from {lot}", self.target()),
            _ => format!("{} {}", self.kind_word(), self.target()),
        }
    }
}

/// A job with its price (doc 36 Q-36-31's tariff at the operator's multiplier).
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct QuotedJob {
    /// The job.
    pub job: BayJob,
    /// Labour, minor units.
    pub cost_minor: u64,
    /// Workshop time, IC seconds (before a carrier bay's factor).
    pub secs: i64,
    /// Structural points the job restores.
    pub points: u64,
    /// **The part's price** (doc 39 cut IN.6, Q-39-11): a replaced part from the workshop's
    /// stores, at its catalogue price, minor units, beside the labour; nought for a part fitted
    /// from the hold and for every other job.
    #[serde(default, skip_serializing_if = "is_zero")]
    pub part_minor: u64,
}

#[allow(clippy::trivially_copy_pass_by_ref)] // serde's `skip_serializing_if` passes a reference
const fn is_zero(n: &u64) -> bool {
    *n == 0
}

/// **A quote for one hull at one facility class** (D-31-13: every action produces a quote first).
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct BayQuote {
    /// The hull.
    pub hull: ObjId,
    /// Where it stands.
    pub class: FacilityClass,
    /// The jobs this facility may do.
    pub jobs: Vec<QuotedJob>,
    /// The jobs that need a better facility than this one (a carrier bay's destroyed parts).
    pub elsewhere: Vec<QuotedJob>,
}

impl BayQuote {
    /// Labour over `jobs`, minor units.
    #[must_use]
    pub fn cost_minor(jobs: &[QuotedJob]) -> u64 {
        jobs.iter()
            .fold(0u64, |sum, job| sum.saturating_add(job.cost_minor))
    }

    /// **The fee over `jobs`** (doc 39 cut IN.6): the labour and the price of every part from
    /// the workshop's stores, minor units.
    #[must_use]
    pub fn fee_minor(jobs: &[QuotedJob]) -> u64 {
        jobs.iter().fold(0u64, |sum, job| {
            sum.saturating_add(job.cost_minor)
                .saturating_add(job.part_minor)
        })
    }

    /// Time over `jobs` at `class`, IC seconds: the workshop's, doubled in a carrier bay.
    #[must_use]
    pub fn secs(jobs: &[QuotedJob], class: FacilityClass) -> i64 {
        let base = jobs
            .iter()
            .fold(0i64, |sum, job| sum.saturating_add(job.secs.max(1)));
        match class {
            FacilityClass::Workshop => base,
            FacilityClass::CarrierBay => base.saturating_mul(CARRIER_TIME_FACTOR),
        }
    }

    /// **The kilograms the jobs' points consume** (Q-36-31; doc 39 cut IN.8, §4.8): the design's
    /// own figures — its structure's alloys and its fittings a structural point, rounded up —
    /// drawn through the hull's bale ([`super::Bale::draw`]). A design with no budget draws none.
    #[must_use]
    pub fn bale_need(
        jobs: &[QuotedJob],
        budget: Option<&crate::definitions::mass::MassBudget>,
    ) -> super::Bale {
        let points = jobs
            .iter()
            .fold(0u64, |sum, job| sum.saturating_add(job.points));
        budget.map_or_else(super::Bale::default, |budget| super::Bale {
            alloys_kg: budget.structure_kg_for(points),
            fittings_kg: budget.fittings_kg_for(points),
        })
    }

    /// The jobs a selector picks: `all`, or what [`BayJob::answers_to`] takes: a kind word
    /// (`armor`, `unjam`, `rearm`, …), a section or part id, or one job's own
    /// [`BayJob::selector`], which picks no other; several, comma-separated. `None` when a word
    /// picks nothing.
    #[must_use]
    pub fn select(&self, selector: &str) -> Option<Vec<QuotedJob>> {
        let mut picked: Vec<QuotedJob> = Vec::new();
        for word in selector
            .split(',')
            .map(str::trim)
            .filter(|word| !word.is_empty())
        {
            let before = picked.len();
            let names = |job: &QuotedJob| word.eq_ignore_ascii_case(&job.job.selector());
            let named = self.jobs.iter().any(names);
            for job in &self.jobs {
                let hit = if named {
                    names(job)
                } else {
                    word.eq_ignore_ascii_case("all") || job.job.answers_to(word)
                };
                if hit && !picked.contains(job) {
                    picked.push(job.clone());
                }
            }
            if picked.len() == before {
                return None;
            }
        }
        (!picked.is_empty()).then_some(picked)
    }
}

fn section_points(unit: &TacticalUnit, section: &SectionId) -> u64 {
    unit.cells()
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
        .fold(0u64, |sum, (_, cell)| {
            sum.saturating_add(u64::try_from(cell.max.saturating_sub(cell.current)).unwrap_or(0))
        })
}

/// **The munitions good that loads `component`'s rounds** (doc 36 cut GC.7), or `None` for a
/// part whose ammunition no good loads: beam charge, which is a cell and not a magazine
/// (Q-39-36), recharged by the bay's own charge.
#[must_use]
pub(crate) fn munitions_good_of<'a>(
    spec: &UnitSpec,
    catalog: &Catalog,
    goods: &'a GoodsTable,
    component: &ComponentId,
) -> Option<&'a CanonicalId> {
    ammunition_of(spec, catalog, component)
        .and_then(|ammunition| goods.munitions_for(ammunition.as_str()))
        .map(|good| &good.id)
}

/// The ammunition a weapon part loads, through its spec row and the catalog's weapon table.
fn ammunition_of<'a>(
    spec: &UnitSpec,
    catalog: &'a Catalog,
    component: &ComponentId,
) -> Option<&'a CanonicalId> {
    let local = component.as_str().rsplit('.').next()?;
    spec.components
        .iter()
        .find(|c| c.id.as_str() == local || c.id.as_str() == component.as_str())
        .and_then(|c| match &c.role {
            ComponentRole::Weapon { weapon, .. } => catalog.weapons.get(weapon),
            _ => None,
        })
        .map(|w| &w.ammunition)
}

/// **Every job `unit` needs, priced** (Q-36-31, Q-36-35, Q-36-40), split between what `class`
/// may do and what needs a workshop. A section that stands but is down points is `armor`; a
/// destroyed or wrecked one `rebuild`. A damaged part is `mend`, a jammed one `unjam`, a
/// destroyed or missing one `replace` (GC.2's `Missing`). A space hull's point-defense or
/// sensor crit is a `mend` of its own (Q-53-12). A weapon short of rounds whose part
/// is not being replaced is `rearm`, its rounds taken from the munitions good that loads its
/// ammunition (GC.7), or from the bay's own charge for beam charge.
///
/// # Errors
///
/// A hull past saving (irrecoverable): nothing to quote.
pub fn quote(
    unit: &TacticalUnit,
    spec: &UnitSpec,
    anatomy: &UnitAnatomyProfile,
    catalog: &Catalog,
    goods: &GoodsTable,
    tariff: &WorkshopFacilityTariff,
    class: FacilityClass,
) -> Result<BayQuote, String> {
    let assessment = assess_tactical_unit(unit, anatomy);
    if !assessment.state.retains_salvageable_hull() {
        return Err("That hull is past repair; only scrap is left of it.".to_owned());
    }
    let mut all: Vec<QuotedJob> = Vec::new();
    for (section, condition) in &assessment.section_conditions {
        let points = section_points(unit, section);
        let cost = points.saturating_mul(tariff.cost_per_structural_point_repair);
        let secs = i64::try_from(points)
            .unwrap_or(i64::MAX)
            .saturating_mul(tariff.duration_ic_per_structural_point_repair);
        match condition {
            SectionCondition::Intact | SectionCondition::Damaged if points > 0 => {
                all.push(QuotedJob {
                    job: BayJob::Armor {
                        section: section.clone(),
                    },
                    cost_minor: cost,
                    secs,
                    points,
                    part_minor: 0,
                });
            }
            SectionCondition::Destroyed | SectionCondition::Wreck => all.push(QuotedJob {
                job: BayJob::Rebuild {
                    section: section.clone(),
                },
                cost_minor: tariff.base_cost_reconstruct_section.saturating_add(cost),
                secs: tariff.base_duration_ic_reconstruct_section,
                points,
                part_minor: 0,
            }),
            _ => {}
        }
    }
    let mut replaced = Vec::new();
    for (component, condition) in &assessment.component_conditions {
        let job = match condition {
            ComponentCondition::Damaged => BayJob::Mend {
                component: component.clone(),
            },
            ComponentCondition::Jammed => BayJob::Unjam {
                component: component.clone(),
            },
            ComponentCondition::Destroyed | ComponentCondition::Missing => {
                replaced.push(component.clone());
                BayJob::Replace {
                    component: component.clone(),
                    lot: None,
                }
            }
            ComponentCondition::Intact => continue,
        };
        let (cost_minor, secs) = if matches!(job, BayJob::Replace { .. }) {
            (
                tariff.labor_cost_replace_component,
                tariff.duration_ic_replace_component,
            )
        } else {
            (
                tariff.cost_repair_component,
                tariff.duration_ic_repair_component,
            )
        };
        all.push(QuotedJob {
            job,
            cost_minor,
            secs,
            points: 0,
            part_minor: 0,
        });
    }
    // Q-53-12: a point-defense or sensor crit has no part to mend, and costs what one does.
    for crit in crate::space::custody::partless_crits(unit) {
        all.push(QuotedJob {
            job: BayJob::Crit { crit },
            cost_minor: tariff.cost_repair_component,
            secs: tariff.duration_ic_repair_component,
            points: 0,
            part_minor: 0,
        });
    }
    if let Some(ammo) = &anatomy.weapon_ammo_cell {
        for weapon in &anatomy.weapon_components {
            if replaced.contains(weapon) {
                continue;
            }
            let addr = CellAddr::Component {
                component: weapon.clone(),
                cell: ammo.clone(),
            };
            let Some(cell) = unit.cell(&addr) else {
                continue;
            };
            let rounds = cell.max.saturating_sub(cell.current);
            if rounds <= 0 {
                continue;
            }
            let link = ammunition_of(spec, catalog, weapon)
                .and_then(|ammunition| goods.munitions_for(ammunition.as_str()))
                .and_then(|good| {
                    good.munitions
                        .as_ref()
                        .map(|m| (good.id.clone(), u64::from(m.rounds_per_unit.max(1))))
                });
            // 48e review rounds:G3 (A-14: a reload conserves rounds): whole units of the good
            // only, and the rounds they hold, so a mount short by less than one unit waits
            // rather than opening a box and losing the rest. A beam's charge is no good and
            // fills whole.
            let (good, units, rounds) = match link {
                Some((good, per)) => {
                    let units = u64::try_from(rounds).unwrap_or(0) / per;
                    if units == 0 {
                        continue;
                    }
                    let whole = i64::try_from(units.saturating_mul(per)).unwrap_or(rounds);
                    (Some(good), units, whole)
                }
                None => (None, 0, rounds),
            };
            all.push(QuotedJob {
                job: BayJob::Rearm {
                    component: weapon.clone(),
                    rounds,
                    good,
                    units,
                },
                cost_minor: u64::try_from(rounds)
                    .unwrap_or(0)
                    .saturating_mul(tariff.cost_per_ammo_round),
                secs: tariff.duration_ic_rearm_component,
                points: 0,
                part_minor: 0,
            });
        }
    }
    // Doc 49 unit CC.7 part 2: a space hull's magazines short of her fit.
    all.extend(super::magazines::quote_jobs(unit, goods, tariff));
    let (jobs, elsewhere) = all.into_iter().partition(|job| job.job.needs() <= class);
    Ok(BayQuote {
        hull: unit.object(),
        class,
        jobs,
        elsewhere,
    })
}

/// **Whether the bay would repair `unit`** (48e review rounds:G2): a section down points,
/// destroyed or wrecked, a part not intact, its heat sink below its maximum (a space hull's
/// radiator), or a space crit on record ([`crate::space::custody::SPACE_SUBSYSTEMS_CAPABILITY`]).
/// Rounds short are not repair. A hull past saving needs repair too.
#[must_use]
pub fn needs_repair(unit: &TacticalUnit, anatomy: &UnitAnatomyProfile) -> bool {
    let assessment = assess_tactical_unit(unit, anatomy);
    if !assessment.state.retains_salvageable_hull() {
        return true;
    }
    let sections =
        assessment
            .section_conditions
            .iter()
            .any(|(section, condition)| match condition {
                SectionCondition::Intact | SectionCondition::Damaged => {
                    section_points(unit, section) > 0
                }
                SectionCondition::Destroyed | SectionCondition::Wreck => true,
                _ => false,
            });
    let parts = assessment
        .component_conditions
        .iter()
        .any(|(_, condition)| *condition != ComponentCondition::Intact);
    let sink = SectionId::new("hull")
        .ok()
        .zip(CellId::new(crate::definitions::unit::HEAT_SINK_CELL).ok())
        .and_then(|(section, cell)| unit.cell(&CellAddr::Section { section, cell }))
        .is_some_and(|cell| cell.current < cell.max);
    let crits = mush_tactics::CapabilityId::new(crate::space::custody::SPACE_SUBSYSTEMS_CAPABILITY)
        .ok()
        .is_some_and(|id| {
            unit.capability(&mush_tactics::CapabilityKey { id, source: None })
                .is_some()
        });
    sections || parts || sink || crits
}

/// The order the work runs in: shells before the parts they hold, parts before their rounds.
const fn rank(job: &BayJob) -> u8 {
    match job {
        BayJob::Rebuild { .. } => 0,
        BayJob::Armor { .. } => 1,
        BayJob::Replace { .. } => 2,
        BayJob::Mend { .. } | BayJob::Crit { .. } | BayJob::Unjam { .. } => 3,
        BayJob::Rearm { .. } | BayJob::Magazine { .. } => 4,
    }
}

/// **The hull after the work** (Q-36-40): each job through `mush_tactics`' workshop engine on a
/// throwaway book, in rank order, so the engine's own refusals hold (a part in a section
/// that does not stand is refused). A replaced part is fitted intact with its cells full, but a
/// weapon's magazine empty: rounds are goods (Q-36-36). `loaded` caps each rearm at the rounds
/// actually drawn. A part fitted from a lot (GC.8b) comes in the condition its provenance
/// records (`fitted`), its cells full but a weapon's magazine empty. `custody` is the salvor's
/// pending claim when one does the work at their own risk (Q-S14), else the title.
///
/// # Errors
///
/// The engine's refusal, as a sentence.
#[allow(clippy::too_many_arguments)]
pub fn work(
    unit: &TacticalUnit,
    anatomy: &UnitAnatomyProfile,
    jobs: &[QuotedJob],
    loaded: &BTreeMap<ComponentId, i64>,
    fitted: &BTreeMap<ComponentId, ComponentCondition>,
    actor: ObjId,
    custody: &CustodyTitleStatus,
    at_ic: i64,
) -> Result<TacticalUnit, String> {
    let mut book = WorkshopBook::new();
    let mut ordered: Vec<&QuotedJob> = jobs.iter().collect();
    ordered.sort_by_key(|job| rank(&job.job));
    let mut now = unit.clone();
    let say = |e: mush_tactics::field_ops::WorkshopError| e.to_string();
    for quoted in ordered {
        let cost = quoted.cost_minor;
        let secs = quoted.secs.max(1);
        now = match &quoted.job {
            BayJob::Armor { section } => {
                book.repair_section(
                    &now, anatomy, section, actor, custody, false, cost, secs, None, at_ic,
                )
                .map_err(say)?
                .0
            }
            BayJob::Rebuild { section } => {
                book.reconstruct_section(
                    &now, anatomy, section, actor, custody, false, cost, secs, None, at_ic,
                )
                .map_err(say)?
                .0
            }
            BayJob::Mend { component } | BayJob::Unjam { component } => {
                book.repair_component(
                    &now, anatomy, component, actor, custody, false, cost, secs, None, at_ic,
                )
                .map_err(say)?
                .0
            }
            // Off her record below, with the rest of what a repair clears there.
            BayJob::Crit { .. } => continue,
            BayJob::Replace { component, lot } => {
                let installed = now
                    .component(component)
                    .ok_or_else(|| format!("{component} is not on this hull"))?;
                // 48e review rounds:G12 (A-14: salvage conserves rounds): the new part comes in
                // with the rounds (or the beam's charge) the old one held, never refilled and
                // never thrown away.
                let mut cell_values = BTreeMap::new();
                if anatomy.weapon_components.contains(component)
                    && let Some(ammo) = &anatomy.weapon_ammo_cell
                {
                    let held = now
                        .cell(&CellAddr::Component {
                            component: component.clone(),
                            cell: ammo.clone(),
                        })
                        .map_or(0, |cell| cell.current.max(0));
                    cell_values.insert(ammo.clone(), held);
                }
                let condition = match lot {
                    Some(_) => fitted
                        .get(component)
                        .copied()
                        .ok_or_else(|| format!("{component}'s fitted part is not traced"))?,
                    None => ComponentCondition::Intact,
                };
                let part = ReplacementPartSpec {
                    source_stripped_record_id: None,
                    definition: installed.definition.clone(),
                    condition,
                    cell_values,
                    asset: None,
                };
                book.replace_component_in_slot(
                    &now, anatomy, component, &part, actor, custody, false, cost, secs, None, at_ic,
                )
                .map_err(say)?
                .0
            }
            BayJob::Magazine { mount, rounds, .. } => {
                let rounds = loaded.get(mount).copied().unwrap_or(*rounds);
                super::magazines::load(&now, mount, rounds, at_ic)?
            }
            BayJob::Rearm {
                component, rounds, ..
            } => {
                let rounds = loaded.get(component).copied().unwrap_or(*rounds);
                if rounds <= 0 {
                    continue;
                }
                let cell: CellId = anatomy
                    .weapon_ammo_cell
                    .clone()
                    .ok_or_else(|| "this hull's weapons carry no magazine".to_owned())?;
                book.rearm_component(
                    &now, anatomy, component, &cell, rounds, actor, custody, false, cost, secs,
                    None, at_ic,
                )
                .map_err(say)?
                .0
            }
        };
    }

    // 48e review rounds:G5: the hull's radiator and its space crits are repairs, healed only by
    // an order that holds a repair job; a rearm-only order (`Rearm`/`Magazine`) loads rounds and
    // leaves them as they were. Q-53-12: a crit with a job of its own waits for that job.
    if jobs.iter().any(|job| job.job.is_repair()) {
        let mut cleanup_ops = Vec::new();
        if let Ok(hull_sec) = SectionId::new("hull")
            && let Ok(sink_cell) = CellId::new(crate::definitions::unit::HEAT_SINK_CELL)
        {
            let sink_addr = CellAddr::Section {
                section: hull_sec,
                cell: sink_cell,
            };
            if let Some(cell) = now.cell(&sink_addr)
                && cell.current < cell.max
            {
                cleanup_ops.push(mush_tactics::UnitMutationOp::SetCell {
                    addr: sink_addr,
                    value: cell.max,
                });
            }
        }
        let mended: Vec<SubsystemCrit> = jobs
            .iter()
            .filter_map(|job| match job.job {
                BayJob::Crit { crit } => Some(crit),
                _ => None,
            })
            .collect();
        cleanup_ops.extend(
            crate::space::custody::mended_crits_op(&now, &mended).map_err(|e| e.to_string())?,
        );
        if !cleanup_ops.is_empty()
            && let Ok(plan) =
                mush_tactics::UnitMutationPlan::new(cleanup_ops, Some(now.revision()), None)
            && let Ok((updated, _)) = mush_tactics::apply(&now, &plan, at_ic)
        {
            now = updated;
        }
    }

    Ok(now)
}

#[cfg(test)]
mod tests {
    use super::*;

    type TestResult = Result<(), Box<dyn std::error::Error>>;

    /// A quote with one job of each kind, all on the same mount where a job is on one.
    fn one_of_each() -> Result<BayQuote, Box<dyn std::error::Error>> {
        let mount = || ComponentId::new("turret.cannon");
        let section = || SectionId::new("bow");
        let good = CanonicalId::new("ammo_he_105")?;
        let jobs = [
            BayJob::Armor {
                section: section()?,
            },
            BayJob::Rebuild {
                section: section()?,
            },
            BayJob::Mend {
                component: mount()?,
            },
            BayJob::Crit {
                crit: SubsystemCrit::PdcOffline,
            },
            BayJob::Unjam {
                component: mount()?,
            },
            BayJob::Replace {
                component: mount()?,
                lot: None,
            },
            BayJob::Rearm {
                component: mount()?,
                rounds: 10,
                good: Some(good.clone()),
                units: 10,
            },
            BayJob::Magazine {
                mount: mount()?,
                rounds: 10,
                good: Some(good),
                units: 10,
            },
        ];
        let quoted = |job| QuotedJob {
            job,
            cost_minor: 0,
            secs: 0,
            points: 0,
            part_minor: 0,
        };
        Ok(BayQuote {
            hull: ObjId(1),
            class: FacilityClass::Workshop,
            jobs: jobs.into_iter().map(quoted).collect(),
            elsewhere: Vec::new(),
        })
    }

    /// A job's selector begins with the kind that its record and the panel feed give it, and picks
    /// that job and no other.
    #[test]
    fn a_selector_picks_one_job() -> TestResult {
        let quote = one_of_each()?;
        for job in &quote.jobs {
            let record = serde_json::to_value(&job.job)?;
            check_eq!(record["job"], serde_json::json!(job.job.kind()));
            check_eq!(quote.select(&job.job.selector()), Some(vec![job.clone()]));
        }
        Ok(())
    }

    /// Q-53-13: decoy canisters are the workshop's own, so a carrier's bay under way makes none.
    /// Rounds that a good stands for load in either.
    #[test]
    fn only_a_workshop_loads_decoy_canisters() -> TestResult {
        let good = Some(CanonicalId::new("pd_box")?);
        for (good, class) in [
            (good, FacilityClass::CarrierBay),
            (None, FacilityClass::Workshop),
        ] {
            let job = BayJob::Magazine {
                mount: ComponentId::new("decoys")?,
                rounds: 3,
                units: u64::from(good.is_some()),
                good,
            };
            check_eq!(job.needs(), class);
        }
        Ok(())
    }

    /// The words that `+bay` prints pick as they did, alone and with a colon between them.
    #[test]
    fn a_kind_or_a_part_picks_every_job_of_it() -> TestResult {
        let quote = one_of_each()?;
        for (word, picked) in [
            ("mend", 2),
            ("rearm", 2),
            ("TURRET.CANNON", 5),
            ("bow", 2),
            ("pdc", 1),
            ("mend:pdc", 1),
            ("rearm:turret.cannon,pdc", 2),
            ("unjam:Turret.Cannon", 1),
            ("unjam:bow", 0),
            ("crit", 0),
            ("cannon", 0),
        ] {
            let count = quote.select(word).map_or(0, |jobs| jobs.len());
            check_eq!((word, count), (word, picked));
        }
        Ok(())
    }
}
