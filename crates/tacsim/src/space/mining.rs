//! **Asteroid Field Mining on the Doc 20 Engine (`SF.R5`, `D-35-13`, `Q-35-3`)**
//! (`docs/design/35-ship-free-flight-combat-and-mining.md` §7, §10.2,
//! `docs/design/35a-space-flight-review.md` §1, §3, §4, §5 #11–#13, §8.3).
//!
//! Connects orbital cluster mining (`+mine`, `+helm/cluster`, `+helm/approach`, `+helm/match`)
//! directly to the Doc 20 / Doc 18 industry and inventory engines:
//! 1. **Real `mush_industry::OreDeposit` pools & `tacsim.pockets` cursors (`D-35-13`)**:
//!    Each orbital cluster (`ceres_halo`, `kirkwood_gap_3_1`, `pallas_inclined_belt`,
//!    `saturn_b_ring_edge`) lays up real `DARK` block place `Thing`s (`A`, `B`, `C`), block
//!    `Vault`s owned by `System(tacsim.sites)` ([`crate::port::site::SITES_PRINCIPAL`]), and a
//!    cluster clerk `Thing`. On `space_tick`, the cluster clerk opens each rock's
//!    `mush_industry::OreDeposit` via `industry_deposit_open` ([`next_cluster_opening`] in
//!    [`crate::composition::industry_seams::SiteOpener`]), crediting conserved ore into the rock's
//!    deposit vault.
//! 2. **Freeport Registry prospecting licence & `tacsim.claims` tenure (`D-35-13`, `35a` §5 #12)**:
//!    Extraction and claim actions require a live 2,500 cr / 168 IC-day Freeport Registry
//!    prospecting licence via [`crate::port::licence::licence_gate`]. Staking (`+mine/stake`) and
//!    contesting (`+mine/contest`) submit `industry_claim_tenure` through
//!    [`crate::composition::industry_seams::SurfaceTenure`] ([`next_cluster_tenure`]), staging
//!    real [`crate::surface::claims::BlockTenure`] records in `tacsim.claims` with [`CLAIM_TERM_IC_SECS`] (`168` IC days)
//!    and [`CONTEST_WINDOW_IC_SECS`] (`30` IC days, `35a` §5 #12). `pallas_inclined_belt` blocks
//!    `A` and `B` are seeded with `pallas_syndicate` claims; unleased or Syndicate-held frontier
//!    extraction raises a thermal bloom (`+18` engineering heat) and records a claim-jump flag
//!    without conjuring any scripted rival inside `+mine/laser` (`35a` §3 #9).
//! 3. **Exact 3D Euclidean velocity-match gate (`35a` §4, §5 #11)**:
//!    `+helm/match <rock>` never teleports the ship. It requires 3D Euclidean range `<= 2,000 m`
//!    and 3D Euclidean relative speed `dvx² + dvy² + dvz² < 5,000²` in `(mm/s)²` (`|Δv| < 5.000 m/s`).
//! 4. **Timed laser & 4 collector drones under [`ExcursionId`] into `stow.ore` (`35a` §3 #6, §5 #13)**:
//!    `+mine/laser` starts a timed cycle progressed by `space_tick` on `WorldTimeline`. Up to
//!    [`crate::surface::excursion::MAX_EXCURSIONS_PER_OPERATOR`] (`4`) collector drones per
//!    `Dray-P` run under real [`ExcursionId`]s; each is a sortie its mind flies
//!    ([`super::sortie`], doc 44 unit MW.12), and it brings back what it lifted and carried
//!    home. A completed cycle and a landed drone each submit `tacsim_site_work`
//!    ([`next_space_mine_work_row`]) to transfer conserved ore (`metal_ore`, `ice_ore`,
//!    `carbon_ore`, `strategic_ore`) from the rock's deposit vault into the hull's hold vault
//!    (`stow.ore`), respecting `dray_p.json`'s `86,000 kg` (`86 t`) hold capacity and updating
//!    [`PocketCursor`] in `tacsim.pockets`. A sortie's record leaves the excursion book when
//!    the drone is back aboard ([`super::sortie::SortieClose`]).

use std::collections::BTreeMap;

use mush_core::{CanonicalId, ClockStamp, Ctx, Engine, Flags, ObjId, ObjKind, StateFamilyHandle};
use mush_economy::{CustodyRef, Vault, VaultId, VaultStatus};
use mush_industry::{
    ClaimRecord, ClaimRev, CurvePoint, OreDeposit, OreDepositId, SystemOpening, TenureAct,
    TenureKind,
};
use mush_org::{PrincipalId, SystemPrincipalId};
use serde::{Deserialize, Serialize};
use serde_json::{Value, json};
use smol_str::SmolStr;

use crate::port::claims::TenureGame;
use crate::port::def::Tenure;
use crate::port::site::{SITES_PRINCIPAL, org_principal};
use crate::surface::claims::BlockKey;
use crate::surface::cursor::{
    CursorRow, MAX_CURSOR_ROWS, MAX_POCKET_NUMBER, MAX_POCKET_TONNES, POCKET_CURSOR_SCHEMA,
    PocketCursor, cursor_key_text,
};
use crate::surface::excursion::ExcursionId;
use crate::surface::geology::OreFamily;
use crate::surface::opening::{
    ORE_DEPOSIT_ACCESSIBILITY, ORE_DEPOSIT_GRADE, SURFACE_BAND, SURFACE_PROVIDER, ore_good, receipt,
};
use crate::surface::tenure::{CLAIM_TERM_IC_SECS, CONTEST_WINDOW_IC_SECS, contest_open};

/// Maximum 3D Euclidean range in metres for velocity matching and mining (`2,000 m`, `doc 35` §7.3).
pub const MAX_MINING_MATCH_RANGE_M: i64 = 2_000;

/// Maximum 3D Euclidean relative speed in millimetres per second for velocity matching (`5,000 mm/s = 5.000 m/s`, `35a` §5 #11).
pub const MAX_VELOCITY_MATCH_SPEED_MMPS: i64 = 5_000;

/// Read the unreserved bulk/ore hold capacity in kilograms directly from `unit_entry_id`'s
/// authored [`crate::definitions::unit::UnitSpec`] (`dray_p.json` $\to 86{,}000\text{ kg}$,
/// `dray.json` $\to 100{,}000\text{ kg}$, `35a` §5 #13, `SF.R20`).
#[must_use]
pub fn unit_hold_capacity_kg(unit_entry_id: &str) -> u64 {
    let cargo_key = CanonicalId::new("cargo").ok();
    let mass_key = CanonicalId::new("si.mass_kg").ok();
    if let (Some(spec), Some(cargo_key), Some(mass_key)) = (
        super::custody::unit_spec_for_id(unit_entry_id),
        cargo_key,
        mass_key,
    ) && let Some(logistics) = &spec.logistics
        && let Some(cargo_stow) = logistics.stowage.get(&cargo_key)
        && let Some(&mass_kg) = cargo_stow.limits.get(&mass_key)
    {
        return mass_kg;
    }
    0
}

/// Read the unreserved bulk/ore hold capacity in whole tonnes directly from `unit_entry_id`'s
/// authored [`crate::definitions::unit::UnitSpec`] (`SF.R20`).
#[must_use]
pub fn unit_hold_capacity_tonnes(unit_entry_id: &str) -> u64 {
    unit_hold_capacity_kg(unit_entry_id) / 1_000
}

/// Read `hull`'s unreserved bulk/ore hold capacity in kilograms from its bound
/// [`crate::definitions::unit::UnitSpec`] (`SF.R20`).
#[must_use]
pub fn hull_hold_capacity_kg(w: &mush_core::World, hull: ObjId) -> u64 {
    if crate::port::ship::hull_view(w, hull).is_some_and(|v| v.is_prospector()) {
        return unit_hold_capacity_kg("tacsim.unit.dray_p");
    }
    if let Some(unit) = mush_tactics::module::unit_of(w, hull) {
        let cap = unit_hold_capacity_kg(unit.schema().key().id.as_str());
        if cap > 0 {
            return cap;
        }
    }
    unit_hold_capacity_kg("tacsim.unit.dray_p")
}

/// Read `hull`'s unreserved bulk/ore hold capacity in whole tonnes from its bound
/// [`crate::definitions::unit::UnitSpec`] (`SF.R20`).
#[must_use]
pub fn hull_hold_capacity_tonnes(w: &mush_core::World, hull: ObjId) -> u64 {
    hull_hold_capacity_kg(w, hull) / 1_000
}

/// Timed mining-laser cycle duration in IC seconds (`60 s`).
pub const LASER_CYCLE_IC_SECS: i64 = 60;

/// Tonnes of ore cut per completed mining-laser cycle (`4 t`).
pub const LASER_CYCLE_YIELD_T: u64 = 4;

/// Engineering heat added per normal mining-laser cycle (`+6` heat).
pub const LASER_BASE_HEAT: u16 = 6;

/// Additional thermal bloom heat added when mining unleased or Syndicate-held frontier ground (`+18` heat).
pub const FRONTIER_LASER_BLOOM_HEAT: u16 = 18;

/// Specific volume in litres per tonne (`L/t`, equal to `mL/kg`) for each [`OreFamily`],
/// matching `goods.json` (`35a` §5 #13).
#[must_use]
pub const fn ore_specific_volume_l_per_t(family: OreFamily) -> u32 {
    match family {
        OreFamily::Volatiles => 1_000,       // ice_ore: 1,000 L/t
        OreFamily::CarbonFeedstock => 1_200, // carbon_ore: 1,200 L/t
        OreFamily::Metals => 500,            // metal_ore: 500 L/t
        OreFamily::StrategicElements => 600, // strategic_ore: 600 L/t
    }
}

/// Security and tenure zone of an authored orbital cluster (`doc 35` §7.1, `D-35-13`, `D-35-17`).
#[derive(Copy, Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
pub enum ClusterZone {
    /// Core patrolled commons (`ceres_halo`).
    Core,
    /// Frontier claims and contested space (`kirkwood_gap_3_1`, `pallas_inclined_belt`, `saturn_b_ring_edge`).
    Frontier,
}

impl ClusterZone {
    /// Parse a cluster zone token (`"Core"`, `"Frontier"`).
    #[must_use]
    pub fn parse(token: &str) -> Option<Self> {
        match token.trim() {
            "Core" => Some(Self::Core),
            "Frontier" => Some(Self::Frontier),
            _ => None,
        }
    }
}

/// Asteroid spectral class (`doc 35` §7.2, `D-35-13`).
#[derive(Copy, Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
pub enum SpectralClass {
    /// Carbonaceous (`C-TYPE`): `ice_ore` (`Volatiles`) + `carbon_ore` (`CarbonFeedstock`).
    CType,
    /// Silicaceous (`S-TYPE`): `metal_ore` (`Metals`).
    SType,
    /// Metallic (`M-TYPE`): `metal_ore` (`Metals`) + `strategic_ore` (`StrategicElements`).
    MType,
}

impl SpectralClass {
    /// Short code (`"C-TYPE"`, `"S-TYPE"`, `"M-TYPE"`).
    #[must_use]
    pub const fn code(self) -> &'static str {
        match self {
            Self::CType => "C-TYPE",
            Self::SType => "S-TYPE",
            Self::MType => "M-TYPE",
        }
    }

    /// Ore families yielded by this spectral class (`doc 35` §7.2).
    #[must_use]
    pub const fn families(self) -> &'static [OreFamily] {
        match self {
            Self::CType => &[OreFamily::Volatiles, OreFamily::CarbonFeedstock],
            Self::SType => &[OreFamily::Metals],
            Self::MType => &[OreFamily::Metals, OreFamily::StrategicElements],
        }
    }

    /// Primary default [`OreFamily`] for this spectral class when none is specified.
    #[must_use]
    pub const fn primary_family(self) -> OreFamily {
        match self {
            Self::CType => OreFamily::Volatiles,
            Self::SType | Self::MType => OreFamily::Metals,
        }
    }

    /// Parse a spectral class token (`"C"`, `"C-TYPE"`, `"S"`, `"S-TYPE"`, `"M"`, `"M-TYPE"`).
    #[must_use]
    pub fn parse(token: &str) -> Option<Self> {
        match token.trim().to_ascii_uppercase().as_str() {
            "C" | "C-TYPE" => Some(Self::CType),
            "S" | "S-TYPE" => Some(Self::SType),
            "M" | "M-TYPE" => Some(Self::MType),
            _ => None,
        }
    }
}

/// Authored specification of one asteroid pocket (`A`, `B`, `C`) inside a [`ResolvedOrbitalCluster`].
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
pub struct ClusterRockSpec {
    /// Block letter (`'A'`, `'B'`, `'C'`).
    pub letter: char,
    /// Alias token (`"rock_1"`, `"rock_2"`, `"rock_3"`).
    pub alias: String,
    /// Spectral class (`C`, `S`, `M`).
    pub spectral: SpectralClass,
    /// Position in cluster bubble coordinates (`[x_m, y_m, z_m]`).
    pub pos_m: [i64; 3],
    /// Drift velocity in cluster bubble coordinates (`[vx_mmps, vy_mmps, vz_mmps]`).
    pub vel_mmps: [i64; 3],
    /// Initial conserved `OreDeposit` reserve per ore family in tonnes.
    pub gross_t: u64,
    /// Authored default tenure (`Commons`, `Open`, `Held`).
    pub tenure: Tenure,
    /// Authored holder org id (`Some("pallas_syndicate")` on Pallas blocks `A` and `B`).
    pub holder_org: Option<CanonicalId>,
}

/// Authored orbital asteroid cluster resolved from the applied lane pack (`SF.R22`, `D-35-17`).
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
pub struct ResolvedOrbitalCluster {
    /// Canonical cluster identifier (`ceres_halo`, `kirkwood_gap_3_1`, `pallas_inclined_belt`, `saturn_b_ring_edge`, or any pack-authored cluster).
    pub id: CanonicalId,
    /// Display label of the cluster from content.
    pub label: String,
    /// Security/tenure zone (`Core` vs `Frontier`) from content.
    pub zone: ClusterZone,
    /// Anchor ephemeris body id (`ceres`, `pallas`, `titan`, etc.) from content.
    pub anchor_body: CanonicalId,
    /// Authored asteroid pockets (`A`, `B`, `C`, ...) from content.
    pub rocks: Vec<ClusterRockSpec>,
}

impl ResolvedOrbitalCluster {
    /// Construct a [`ResolvedOrbitalCluster`] from an authored [`crate::pack::OrbitalClusterDef`].
    #[must_use]
    pub fn from_def(cdef: &crate::pack::OrbitalClusterDef) -> Self {
        let zone = ClusterZone::parse(&cdef.zone).unwrap_or(ClusterZone::Frontier);
        let rocks = cdef
            .rocks
            .iter()
            .map(|r| ClusterRockSpec {
                letter: r.letter,
                alias: r.alias.clone(),
                spectral: SpectralClass::parse(&r.spectral).unwrap_or(SpectralClass::CType),
                pos_m: r.pos_m,
                vel_mmps: r.vel_mmps,
                gross_t: r.gross_t,
                tenure: r.tenure,
                holder_org: r.holder_org.clone(),
            })
            .collect();
        Self {
            id: cdef.id.clone(),
            label: cdef.label.clone(),
            zone,
            anchor_body: cdef.anchor_body.clone(),
            rocks,
        }
    }

    /// Canonical identifier string (`"ceres_halo"`, etc.).
    #[must_use]
    pub fn as_str(&self) -> &str {
        self.id.as_str()
    }

    /// Display name of the orbital cluster from content.
    #[must_use]
    pub fn display_name(&self) -> &str {
        &self.label
    }

    /// Security/tenure zone (`Core` vs `Frontier`).
    #[must_use]
    pub const fn zone(&self) -> ClusterZone {
        self.zone
    }

    /// Anchor ephemeris body id (`ceres`, `pallas`, `titan`, etc.).
    #[must_use]
    pub fn anchor_body(&self) -> &str {
        self.anchor_body.as_str()
    }

    /// Convert to a [`CanonicalId`].
    #[must_use]
    pub fn canonical_id(&self) -> Option<CanonicalId> {
        Some(self.id.clone())
    }

    /// Authored asteroid pockets (`A`, `B`, `C`, ...) in this cluster.
    #[must_use]
    pub fn rocks(&self) -> &[ClusterRockSpec] {
        &self.rocks
    }

    /// Look up a rock in this cluster by block letter (`'A'`..`'Z'`) or alias (`"rock_1"`, etc.).
    #[must_use]
    pub fn rock(&self, token: &str) -> Option<&ClusterRockSpec> {
        let trimmed = token.trim();
        self.rocks.iter().find(|spec| {
            spec.letter
                .eq_ignore_ascii_case(&trimmed.chars().next().unwrap_or('\0'))
                && trimmed.len() == 1
                || spec.alias.eq_ignore_ascii_case(trimmed)
        })
    }
}

/// Resolve all orbital clusters authored in `w`'s applied / loaded campaign-seed packs (`SF.R22`, `D-35-17`).
#[must_use]
pub fn all_orbital_clusters(w: &mush_core::World) -> Vec<ResolvedOrbitalCluster> {
    let mut map: BTreeMap<CanonicalId, ResolvedOrbitalCluster> = BTreeMap::new();
    if let Some(store) = w.module_state::<crate::store::TacsimStore>() {
        // First collect from any loaded campaign-seed packs, then let applied versions override.
        for loaded in store.packs() {
            if loaded.pack.manifest().kind() != mush_content::PackKind::CampaignSeed {
                continue;
            }
            for entry in loaded.pack.entries().values() {
                let crate::pack::PackEntry::Location(loc) = entry else {
                    continue;
                };
                for cdef in &loc.clusters {
                    map.insert(cdef.id.clone(), ResolvedOrbitalCluster::from_def(cdef));
                }
            }
        }
        for loaded in store.packs() {
            let id = loaded.pack.manifest().id();
            let ver = loaded.pack.manifest().version();
            if !store.is_applied(id, ver) && store.applied_version(id) != Some(ver) {
                continue;
            }
            for entry in loaded.pack.entries().values() {
                let crate::pack::PackEntry::Location(loc) = entry else {
                    continue;
                };
                for cdef in &loc.clusters {
                    map.insert(cdef.id.clone(), ResolvedOrbitalCluster::from_def(cdef));
                }
            }
        }
    }
    // `SF.R30` (doc 35d §6.6, `D-35-17`): a world whose packs author no clusters has none. This
    // used to fall back to the lane compiled into the binary, re-verifying and re-parsing it on
    // every call (once a hull a tick), so a world could not author its clusters away.
    map.into_values().collect()
}

/// Look up an authored [`ResolvedOrbitalCluster`] by its canonical id in `w`.
#[must_use]
pub fn cluster_by_id(w: &mush_core::World, id: &CanonicalId) -> Option<ResolvedOrbitalCluster> {
    all_orbital_clusters(w).into_iter().find(|c| &c.id == id)
}

/// Look up an authored [`ResolvedOrbitalCluster`] by canonical id, label, short alias, or prefix in `w`.
#[must_use]
pub fn lookup_orbital_cluster(w: &mush_core::World, token: &str) -> Option<ResolvedOrbitalCluster> {
    let q = token.trim();
    if q.is_empty() {
        return None;
    }
    let clusters = all_orbital_clusters(w);
    if let Some(exact) = clusters
        .iter()
        .find(|c| c.id.as_str().eq_ignore_ascii_case(q) || c.label.eq_ignore_ascii_case(q))
    {
        return Some(exact.clone());
    }
    let q_lower = q.to_ascii_lowercase();
    let canonical_alias = match q_lower.as_str() {
        "ceres" | "halo" => Some("ceres_halo"),
        "kirkwood" | "kirkwood_gap" => Some("kirkwood_gap_3_1"),
        "pallas" | "pallas_belt" => Some("pallas_inclined_belt"),
        "saturn" | "saturn_b_ring" | "b_ring" => Some("saturn_b_ring_edge"),
        _ => None,
    };
    if let Some(alias_id) = canonical_alias
        && let Some(found) = clusters.iter().find(|c| c.id.as_str() == alias_id)
    {
        return Some(found.clone());
    }
    clusters.into_iter().find(|c| {
        c.id.as_str().to_ascii_lowercase().starts_with(&q_lower)
            || c.label.to_ascii_lowercase().contains(&q_lower)
            || c.anchor_body.as_str().eq_ignore_ascii_case(q)
    })
}

/// Parse an [`OreFamily`] from a player token (`metals`/`metal_ore`, `volatiles`/`ice_ore`,
/// `carbon`/`carbon_ore`, `strategic`/`strategic_ore`).
#[must_use]
pub fn parse_ore_family(token: &str) -> Option<OreFamily> {
    match token.trim().to_ascii_lowercase().as_str() {
        "metals" | "metal" | "metal_ore" => Some(OreFamily::Metals),
        "volatiles" | "volatile" | "ice" | "ice_ore" => Some(OreFamily::Volatiles),
        "carbon_feedstock" | "carbon" | "carbon_ore" => Some(OreFamily::CarbonFeedstock),
        "strategic_elements" | "strategic" | "strategic_ore" => Some(OreFamily::StrategicElements),
        _ => None,
    }
}

/// Evaluate the exact 3D Euclidean range (`<= 2,000 m`) and 3D Euclidean relative velocity
/// (`|Δv| < 5,000 mm/s = 5.000 m/s`) required for `+helm/match` and mining operations
/// (`35a` §4, §5 #11).
///
/// Returns `Ok((dist_m, rel_speed_mmps))` when both gates hold, or an `Err` refusal string.
pub fn check_velocity_match_gate(
    ship_pos_m: [i64; 3],
    ship_vel_mmps: [i64; 3],
    rock_pos_m: [i64; 3],
    rock_vel_mmps: [i64; 3],
) -> Result<(i64, i64), &'static str> {
    let dx = i128::from(ship_pos_m[0]) - i128::from(rock_pos_m[0]);
    let dy = i128::from(ship_pos_m[1]) - i128::from(rock_pos_m[1]);
    let dz = i128::from(ship_pos_m[2]) - i128::from(rock_pos_m[2]);
    let dist_sq_m2 = dx * dx + dy * dy + dz * dz;
    let max_range_sq = i128::from(MAX_MINING_MATCH_RANGE_M) * i128::from(MAX_MINING_MATCH_RANGE_M);
    let dist_m = libm::sqrt(dist_sq_m2 as f64).round() as i64;
    if dist_sq_m2 > max_range_sq {
        return Err(
            "Target rock is outside the 2,000 m velocity-match envelope; close range first.",
        );
    }

    let dvx = i128::from(ship_vel_mmps[0]) - i128::from(rock_vel_mmps[0]);
    let dvy = i128::from(ship_vel_mmps[1]) - i128::from(rock_vel_mmps[1]);
    let dvz = i128::from(ship_vel_mmps[2]) - i128::from(rock_vel_mmps[2]);
    let dv_sq_mmps2 = dvx * dvx + dvy * dvy + dvz * dvz;
    let max_speed_sq =
        i128::from(MAX_VELOCITY_MATCH_SPEED_MMPS) * i128::from(MAX_VELOCITY_MATCH_SPEED_MMPS);
    let rel_speed_mmps = libm::sqrt(dv_sq_mmps2 as f64).round() as i64;
    if dv_sq_mmps2 >= max_speed_sq {
        return Err(
            "Relative velocity exceeds the 5.0 m/s match gate; brake relative speed first.",
        );
    }
    Ok((dist_m, rel_speed_mmps))
}

/// Laid-up world objects and vaults for an authored orbital cluster (`SF.R22`, `D-35-17`).
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
pub struct ClusterSiteState {
    /// Canonical cluster identifier.
    pub cluster: CanonicalId,
    /// Host room holding the `DARK` block place `Thing`s and cluster clerk.
    pub host_room: ObjId,
    /// `DARK` clerk `Thing` that submits `DepositOpen`, `ClaimTenure` seeds, and `tacsim_site_work`.
    pub clerk: ObjId,
    /// Block letter (`'A'`..`'C'`) -> `DARK` block place `Thing`.
    #[serde(default, with = "super::bubble::vec_tuple_map")]
    pub blocks: BTreeMap<char, ObjId>,
    /// `(letter, family)` -> `DARK` deposit-opening clerk `Thing`.
    #[serde(default, with = "super::bubble::vec_tuple_map")]
    pub deposit_clerks: BTreeMap<(char, OreFamily), ObjId>,
    /// Block letter (`'A'`..`'C'`) -> deposit endpoint `VaultId` owned by `System(tacsim.sites)`.
    #[serde(default, with = "super::bubble::vec_tuple_map")]
    pub vaults: BTreeMap<char, VaultId>,
}

/// Timed mining-laser cycle in flight on a hull (`+mine/laser`).
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
pub struct LaserExtractionCycle {
    /// Target rock block letter (`'A'`, `'B'`, `'C'`).
    pub rock_letter: char,
    /// Target [`OreFamily`].
    pub family: OreFamily,
    /// W-clock IC timestamp when the laser cycle started.
    pub started_ic: i64,
    /// W-clock IC timestamp when the laser cycle completes.
    pub due_ic: i64,
    /// Tonnes of ore to extract on completion.
    pub yield_t: u64,
    /// Operator who started the cycle.
    pub operator: ObjId,
}

/// Active collector-drone sortie in flight on a `Dray-P` (`+mine/drones`, `D-35-13`).
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
pub struct DroneSortieState {
    /// Drone bay slot (`1..=4`).
    pub slot: u8,
    /// Canonical [`ExcursionId`] (`(drone_obj_id, launch_ic)` from `crate::surface::excursion`).
    pub excursion_id: ExcursionId,
    /// Target rock block letter (`'A'`, `'B'`, `'C'`).
    pub rock_letter: char,
    /// Target [`OreFamily`].
    pub family: OreFamily,
    /// Operator who launched the sortie.
    pub operator: ObjId,
    /// **The sortie in flight** (doc 44 unit MW.12; Q-44-27): the drone's own bubble, which
    /// its mind flies. `None` only on a record written while a drone was a timer; such a
    /// drone is reeled in with nothing at the next step.
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub flight: Option<super::sortie::DroneFlight>,
    /// The drone's own contact numbers (doc 44 unit MW.9): the rock and the ship it left.
    #[serde(default, skip_serializing_if = "super::view::ContactBook::is_empty")]
    pub contacts: super::view::ContactBook,
    /// Whether the batch of thinks its hull's drones have out asked this drone (doc 44
    /// units MW.11 and MW.12): a session read back collects that batch again from the
    /// drones it asked, and from no drone launched since.
    #[serde(default, skip_serializing_if = "std::ops::Not::not")]
    pub think_out: bool,
    /// Sealed mind attached to the collector drone (`drone_mining.rhai`, `SF.R14`, `D-35-13`, `D-35-17`).
    #[serde(default, with = "super::picket::compact_mind_seal")]
    pub mind_seal: Option<crate::arena::mind::MindSeal>,
    /// Persistent Rhai memory bytes for the collector drone (`SF.R14`).
    #[serde(default)]
    pub mind_memory: Vec<u8>,
    /// Monotonic Rhai think sequence counter (`SF.R14`).
    #[serde(default)]
    pub mind_think_seq: u64,
    /// Last trace lines emitted by `drone_mining.rhai` (`SF.R14`).
    #[serde(default)]
    pub mind_last_trace: Vec<String>,
}

/// Idle timeout (`7` IC days = `604,800` IC seconds) after which an inactive cluster mining
/// session with no active laser, drones, or approach maneuver expires into free flight (`SF.R23`). It does
/// not while nobody of her crew has a link, and begins anew when somebody is back.
pub const CLUSTER_SESSION_IDLE_TIMEOUT_IC_SECS: i64 = 7 * 86_400;

/// **The idle time of `hull`'s visit to a belt begins anew** now that `player`, of her crew, is linked, unless
/// another of them was linked already: then she was never left alone (doc 55 repair R4).
pub(super) fn begin_visit_anew(ctx: &mut Ctx<'_>, hull: ObjId, player: ObjId) {
    let crew = super::commands::helm_crew_aboard(ctx.w, hull);
    let others = |who: &ObjId| *who != player && ctx.w.has_live_conns(*who);
    if !crew.contains(&player) || crew.iter().any(others) {
        return;
    }
    let now_ic = ctx.w.world_ic_now().at;
    if let Some(session) = ctx
        .w
        .module_state_mut::<super::tick::SpaceBubbleBook>()
        .and_then(|book| book.cluster_sessions.get_mut(&hull))
    {
        session.last_activity_ic_s = now_ic;
    }
}

/// Active orbital cluster session for a carrier hull (`+helm/autopilot <cluster_id>`).
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
pub struct ActiveClusterMiningSession {
    /// Carrier hull [`ObjId`].
    pub hull: ObjId,
    /// Active orbital cluster canonical id.
    pub cluster: CanonicalId,
    /// Ship's position in cluster coordinates (`[x_m, y_m, z_m]`).
    pub ship_pos_m: [i64; 3],
    /// Ship's velocity in cluster coordinates (`[vx_mmps, vy_mmps, vz_mmps]`).
    pub ship_vel_mmps: [i64; 3],
    /// Rock currently targeted for approach braking (`+helm/approach <rock>`), if any.
    pub approaching_rock: Option<char>,
    /// Rock currently locked in RCS velocity match (`+helm/match <rock>`), if any.
    pub matched_rock: Option<char>,
    /// Hand ping timestamps (`rock_letter -> first_ping_ic`) recorded by `(actor, rock_letter)`.
    #[serde(default, with = "super::bubble::vec_tuple_map")]
    pub pings: BTreeMap<(ObjId, char), i64>,
    /// Active timed mining-laser cycle, if any.
    pub active_laser: Option<LaserExtractionCycle>,
    /// Active collector-drone sorties (at most [`crate::surface::excursion::MAX_EXCURSIONS_PER_OPERATOR`] = 4).
    pub active_drones: Vec<DroneSortieState>,
    /// Allocated `DARK` collector-drone `Thing`s per bay slot (`1..=4`) for [`ExcursionId`].
    #[serde(default, with = "super::bubble::vec_tuple_map")]
    pub drone_things: BTreeMap<u8, ObjId>,
    /// Cumulative thermal bloom heat (`MW-s` / heat units) generated by unleased frontier mining.
    pub frontier_bloom_heat: u16,
    /// Whether this hull has been flagged for unleased / claim-jumped extraction in this cluster.
    pub claim_jump_flagged: bool,
    /// Last W-clock IC timestamp stepped.
    pub last_ic_s: i64,
    /// Last W-clock IC timestamp of mining/helm activity in this cluster session (`SF.R23`).
    #[serde(default)]
    pub last_activity_ic_s: i64,
    /// The steps this hull's drones have flown in this session (doc 44 unit MW.12): the
    /// mark of the thinks each step collects.
    #[serde(default, skip_serializing_if = "is_zero_u32")]
    pub drone_steps: u32,
    /// The world's wall second at the drones' last step.
    #[serde(default, skip_serializing_if = "is_zero_i64")]
    pub drones_stepped_wall_s: i64,
    /// **The thinks this hull's drones owe their next step** (doc 44 units MW.11 and
    /// MW.12): set when a step collects them, cleared when their answers land at the head
    /// of the next. The batch is in RAM ([`super::thinks::ThinkHost`]); a session read back
    /// with this set and no batch in flight collects the thinks again.
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub drone_thinks_owed: Option<super::tick::ThinksOwed>,
}

const fn is_zero_u32(n: &u32) -> bool {
    *n == 0
}

const fn is_zero_i64(n: &i64) -> bool {
    *n == 0
}

impl ActiveClusterMiningSession {
    /// Construct a fresh [`ActiveClusterMiningSession`] for `hull` arriving at `cluster` (`SF.R9`, `D-35-5`).
    #[must_use]
    pub fn new(hull: ObjId, cluster: CanonicalId, now_ic: i64) -> Self {
        Self {
            hull,
            cluster,
            ship_pos_m: [3_800, 0, 0],
            ship_vel_mmps: [12_000, 0, 0],
            approaching_rock: None,
            matched_rock: None,
            pings: BTreeMap::new(),
            active_laser: None,
            active_drones: Vec::new(),
            drone_things: BTreeMap::new(),
            frontier_bloom_heat: 0,
            claim_jump_flagged: false,
            last_ic_s: now_ic,
            last_activity_ic_s: now_ic,
            drone_steps: 0,
            drones_stepped_wall_s: 0,
            drone_thinks_owed: None,
        }
    }

    /// The bay slots, lowest first, that no drone of this session is out of (doc 44 unit
    /// MW.12): a slot's drone is one object, so a slot is launched again only once its
    /// drone is back.
    #[must_use]
    pub fn free_drone_slots(&self) -> Vec<u8> {
        let cap = u8::try_from(crate::surface::excursion::MAX_EXCURSIONS_PER_OPERATOR).unwrap_or(4);
        (1..=cap)
            .filter(|slot| !self.active_drones.iter().any(|drone| drone.slot == *slot))
            .collect()
    }
}

/// Server-authenticated ore transfer queued for `tacsim_site_work` when a laser cycle or
/// collector-drone sortie finishes on `space_tick`.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
pub struct PendingSpaceMineDraw {
    /// Unique receipt (`"{cluster}/{letter}/{family}/draw/{seq}"`).
    pub receipt: String,
    /// Cluster whose clerk submits the transfer.
    pub cluster: CanonicalId,
    ///Cluster clerk [`ObjId`].
    pub clerk: ObjId,
    /// Carrier hull receiving the ore.
    pub hull: ObjId,
    /// Operator notified on completion.
    pub operator: ObjId,
    /// Deposit id (`derive_system_deposit_id("{cluster}/{letter}/{family}")`).
    pub deposit: OreDepositId,
    /// Ore commodity (`"metal_ore"`, `"ice_ore"`, `"carbon_ore"`, `"strategic_ore"`).
    pub commodity: CanonicalId,
    /// Source rock deposit `VaultId`.
    pub from_vault: VaultId,
    /// Destination hull hold `VaultId` (`stow.ore`).
    pub to_vault: VaultId,
    /// Whole tonnes to transfer.
    pub worked_t: u64,
    /// Expected cumulative drawn tonnes in `tacsim.pockets` once this draw lands.
    pub expected_total_t: u64,
    /// Optional [`ExcursionId`] when the draw came from a collector-drone sortie.
    pub excursion: Option<ExcursionId>,
}

/// Pending player claim stake or contest order in an orbital cluster (`+mine/stake`, `+mine/contest`).
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
pub struct ClusterTenureOrder {
    /// Acting licensed pilot.
    pub actor: ObjId,
    /// Target orbital cluster canonical id.
    pub cluster: CanonicalId,
    /// Target rock block letter (`'A'`, `'B'`, `'C'`).
    pub letter: char,
    /// Whether this is a contest (`true`) or a fresh stake (`false`).
    pub is_contest: bool,
    /// Declared [`OreFamily`].
    pub declared: Option<OreFamily>,
    /// Pilot's hand ping timestamp (`discovered_at`).
    pub discovered_ic: i64,
    /// W-clock IC timestamp when the order was created.
    pub made_ic: i64,
    /// Receipt for `industry_claim_tenure`.
    pub receipt: String,
}

/// Build an updated [`PocketCursor`] by adding `added_t` tonnes to `prior`, filling rows of at
/// most [`MAX_POCKET_TONNES`] (`24 t`) across strictly increasing pocket numbers `1..=64` so
/// [`PocketCursor::check`] and `SurfaceDraws::drawn` (`initial_reserve - pool == Σ drawn`) hold.
/// **Doc 48 unit PL.10**: the rows pack what the rock has given since its last re-roll, and the
/// prior's re-roll ledger is kept.
#[must_use]
pub fn build_updated_pocket_cursor(
    deposit: OreDepositId,
    prior: Option<&PocketCursor>,
    added_t: u64,
) -> Option<PocketCursor> {
    let prior_total = match prior {
        Some(cursor) => cursor.rows_drawn()?,
        None => 0,
    };
    let target_total = prior_total.checked_add(added_t)?;
    if target_total == 0 {
        return None;
    }
    let max_per_row = u64::from(MAX_POCKET_TONNES);
    let mut remaining = target_total;
    let mut rows = Vec::new();
    let mut pocket: u16 = 1;
    while remaining > 0 {
        if rows.len() >= MAX_CURSOR_ROWS || pocket > MAX_POCKET_NUMBER {
            return None;
        }
        let chunk = remaining.min(max_per_row);
        let drawn_t = u32::try_from(chunk).ok()?;
        rows.push(CursorRow {
            pocket,
            drawn_t,
            lock: None,
        });
        remaining -= chunk;
        pocket = pocket.saturating_add(1);
    }
    let cursor = PocketCursor {
        schema: POCKET_CURSOR_SCHEMA,
        deposit,
        rows,
        reroll: prior.and_then(|prior| prior.reroll.clone()),
    };
    cursor.check().ok()?;
    Some(cursor)
}

/// **A cluster clerk's deposit receipts** (doc 48 unit PL.10), in the order its openings run
/// (the authored rocks, then each rock's spectral families): `None` when `clerk` is no laid-up
/// cluster's clerk or its cluster no longer resolves.
#[must_use]
pub fn cluster_receipts_of_clerk(w: &mush_core::World, clerk: ObjId) -> Option<Vec<String>> {
    let book = w.module_state::<super::tick::SpaceBubbleBook>()?;
    let site = book
        .cluster_sites
        .values()
        .find(|site| site.clerk == clerk)?;
    let resolved = cluster_by_id(w, &site.cluster)?;
    Some(cluster_receipts(&resolved))
}

/// **A cluster's deposit receipts**, rock by rock and family by family (doc 48 unit PL.10).
#[must_use]
pub fn cluster_receipts(cluster: &ResolvedOrbitalCluster) -> Vec<String> {
    cluster
        .rocks()
        .iter()
        .flat_map(|spec| {
            spec.spectral
                .families()
                .iter()
                .map(move |family| receipt(&cluster.id, spec.letter, *family))
        })
        .collect()
}

/// Resolve the canonical host room for an orbital cluster's clerk, block places, and deposit openers
/// (`SF.R23`, `35b` §5 #15) — anchored at the cluster's `anchor_body` / port host in `TacsimStore`,
/// never inside an arriving carrier hull.
#[must_use]
pub fn resolve_cluster_host_room(w: &mush_core::World, cluster: &ResolvedOrbitalCluster) -> ObjId {
    if let Some(store) = w.module_state::<crate::store::TacsimStore>() {
        for loaded in store.packs() {
            let manifest = loaded.pack.manifest();
            if store.applied_in(w, manifest.id()) != Some(manifest.version()) {
                continue;
            }
            let Some(placed) = store.placed_in(w, manifest.id(), manifest.version()) else {
                continue;
            };
            if let Some(obj) = placed.iter().find_map(|(cid, obj)| {
                (*cid == cluster.id || *cid == cluster.anchor_body).then_some(*obj)
            }) {
                return obj;
            }
            if let Some(obj) = placed.iter().find_map(|(cid, obj)| {
                cid.as_str()
                    .starts_with(cluster.anchor_body.as_str())
                    .then_some(*obj)
            }) {
                return obj;
            }
            if let Some((_, obj)) = placed.first_key_value() {
                return *obj;
            }
        }
    }
    ObjId(0)
}

/// Ensure the `DARK` block place `Thing`s (`A`, `B`, `C`), deposit `Vault`s (`SITES_PRINCIPAL`),
/// and cluster clerk `Thing` exist for `cluster`.
pub fn ensure_cluster_laid_up(
    ctx: &mut Ctx<'_>,
    cluster: &ResolvedOrbitalCluster,
    _fallback_room: ObjId,
) -> Result<ClusterSiteState, String> {
    if let Some(existing) = ctx
        .w
        .module_state::<super::tick::SpaceBubbleBook>()
        .and_then(|book| book.cluster_sites.get(&cluster.id).cloned())
    {
        return Ok(existing);
    }

    let host_room = resolve_cluster_host_room(ctx.w, cluster);
    let cluster_cid = cluster.id.clone();
    let saved_actor = ctx.actor;
    ctx.actor = mush_core::GOD;
    let clerk_res = crate::port::site::dark_thing(
        ctx,
        &cluster_cid,
        &format!("{} cluster clerk", cluster.display_name()),
        host_room,
    );
    ctx.actor = saved_actor;
    let clerk = ObjId(clerk_res?);

    let owner = SystemPrincipalId::new(SITES_PRINCIPAL)
        .map(PrincipalId::System)
        .ok_or_else(|| format!("{SITES_PRINCIPAL} is not a valid system principal"))?;

    let mut blocks = BTreeMap::new();
    let mut deposit_clerks = BTreeMap::new();
    let mut vaults = BTreeMap::new();
    for spec in cluster.rocks() {
        let saved = ctx.actor;
        ctx.actor = mush_core::GOD;
        let place_res = crate::port::site::dark_thing(
            ctx,
            &cluster_cid,
            &format!("{} block {}", cluster.display_name(), spec.letter),
            host_room,
        );
        ctx.actor = saved;
        let place = ObjId(place_res?);
        let vault_id = crate::port::apply::alloc_vault_id(ctx)
            .map_err(|e| format!("{cluster_cid}: block {} vault: {e}", spec.letter))?;
        mush_economy::create_vault(
            ctx,
            Vault {
                id: vault_id,
                owner: owner.clone(),
                scope: None,
                name: SmolStr::new(format!(
                    "{} block {} ground",
                    cluster.display_name(),
                    spec.letter
                )),
                backing: CustodyRef::Container(place),
                status: VaultStatus::Active,
                revision: 1,
            },
        );
        for &family in spec.spectral.families() {
            let saved_dep = ctx.actor;
            ctx.actor = mush_core::GOD;
            let dep_clerk_res = crate::port::site::dark_thing(
                ctx,
                &cluster_cid,
                &format!(
                    "{} block {} {} opener",
                    cluster.display_name(),
                    spec.letter,
                    family.id()
                ),
                host_room,
            );
            ctx.actor = saved_dep;
            deposit_clerks.insert((spec.letter, family), ObjId(dep_clerk_res?));
        }
        blocks.insert(spec.letter, place);
        vaults.insert(spec.letter, vault_id);
    }

    let state = ClusterSiteState {
        cluster: cluster_cid.clone(),
        host_room,
        clerk,
        blocks,
        deposit_clerks,
        vaults,
    };
    if let Some(book) = ctx.w.module_state_mut::<super::tick::SpaceBubbleBook>() {
        book.cluster_sites.insert(cluster_cid, state.clone());
    }

    Ok(state)
}

/// Ensure a `DARK` collector-drone `Thing` exists for `(hull, slot)` so [`ExcursionId`] carries
/// a real `ObjId`, reusing an existing server-owned drone `Thing` inside `hull` across cluster
/// visits so repeated visits never leak permanent `World` objects (`M10`).
pub fn ensure_drone_thing(ctx: &mut Ctx<'_>, hull: ObjId, slot: u8) -> Result<ObjId, String> {
    if let Some(existing) = ctx
        .w
        .module_state::<super::tick::SpaceBubbleBook>()
        .and_then(|book| book.cluster_sessions.get(&hull))
        .and_then(|s| s.drone_things.get(&slot).copied())
        .filter(|&id| {
            ctx.w
                .get(id)
                .is_some_and(|o| o.kind == ObjKind::Thing && !o.flags.contains(Flags::GOING))
        })
    {
        return Ok(existing);
    }
    let expected_name = format!("Hull #{} Collector Drone {}", hull.0, slot);
    if let Some(existing) = ctx.w.contents_of(hull).iter().copied().find(|&id| {
        ctx.w.get(id).is_some_and(|o| {
            o.kind == ObjKind::Thing
                && o.owner == mush_core::GOD
                && o.flags.contains(Flags::DARK)
                && !o.flags.contains(Flags::GOING)
                && o.name == expected_name
        })
    }) {
        if let Some(session) = ctx
            .w
            .module_state_mut::<super::tick::SpaceBubbleBook>()
            .and_then(|book| book.cluster_sessions.get_mut(&hull))
        {
            session.drone_things.insert(slot, existing);
        }
        return Ok(existing);
    }
    let saved = ctx.actor;
    ctx.actor = mush_core::GOD;
    let created = ctx
        .w
        .create(ObjKind::Thing, &expected_name, mush_core::GOD, Some(hull))
        .map_err(|e| e.to_string());
    if let Ok(thing) = created {
        let _ = ctx.w.set_flag(thing, Flags::DARK, true);
    }
    ctx.actor = saved;
    let thing = created?;
    if let Some(session) = ctx
        .w
        .module_state_mut::<super::tick::SpaceBubbleBook>()
        .and_then(|book| book.cluster_sessions.get_mut(&hull))
    {
        session.drone_things.insert(slot, thing);
    }
    Ok(thing)
}

/// Compute the next unopened [`SystemOpening`] for an orbital cluster clerk (`SiteOpener::next_opening`).
#[must_use]
pub fn next_cluster_opening(
    engine: &Engine,
    deposits: &StateFamilyHandle<OreDepositId, OreDeposit>,
    actor: ObjId,
) -> Option<SystemOpening> {
    let w = &engine.world;
    let book = w.module_state::<super::tick::SpaceBubbleBook>()?;
    let issuer_cid = CanonicalId::new("freeport_registry").ok()?;
    let jurisdiction = org_principal(w, &issuer_cid)?;
    let state = engine.action_state();

    for site_state in book.cluster_sites.values() {
        if let Some((&(letter, family), _)) = site_state
            .deposit_clerks
            .iter()
            .find(|(_, id)| **id == actor)
        {
            let cluster_cid = &site_state.cluster;
            let resolved = cluster_by_id(w, cluster_cid)?;
            let spec = resolved.rocks().iter().find(|r| r.letter == letter)?;
            let place = *site_state.blocks.get(&letter)?;
            let vault = *site_state.vaults.get(&letter)?;
            let rec = receipt(cluster_cid, letter, family);
            let deposit_id = mush_industry::derive_system_deposit_id(&rec).ok()?;
            if matches!(state.get(deposits, &deposit_id), Ok(None)) {
                let good = CanonicalId::new(ore_good(family)).ok()?;
                return Some(SystemOpening {
                    receipt: SmolStr::new(&rec),
                    place,
                    commodity: good,
                    grade: ORE_DEPOSIT_GRADE,
                    accessibility: ORE_DEPOSIT_ACCESSIBILITY,
                    grade_class: SURFACE_BAND.to_owned(),
                    reserve_class: SURFACE_BAND.to_owned(),
                    curve: vec![CurvePoint {
                        cumulative: 0,
                        per_cycle: 1,
                    }],
                    endpoint: mush_inventory::EndpointRef(vault),
                    reserve: spec.gross_t,
                    external: SmolStr::new_static(SURFACE_PROVIDER),
                    jurisdiction: Some(jurisdiction),
                });
            }
            return None;
        }
    }

    let site_state = book.cluster_sites.values().find(|s| s.clerk == actor)?;
    let cluster_cid = &site_state.cluster;
    let resolved = cluster_by_id(w, cluster_cid)?;

    for spec in resolved.rocks() {
        let place = *site_state.blocks.get(&spec.letter)?;
        let vault = *site_state.vaults.get(&spec.letter)?;
        for &family in spec.spectral.families() {
            let rec = receipt(cluster_cid, spec.letter, family);
            let deposit_id = mush_industry::derive_system_deposit_id(&rec).ok()?;
            if matches!(state.get(deposits, &deposit_id), Ok(None)) {
                let good = CanonicalId::new(ore_good(family)).ok()?;
                return Some(SystemOpening {
                    receipt: SmolStr::new(&rec),
                    place,
                    commodity: good,
                    grade: ORE_DEPOSIT_GRADE,
                    accessibility: ORE_DEPOSIT_ACCESSIBILITY,
                    grade_class: SURFACE_BAND.to_owned(),
                    reserve_class: SURFACE_BAND.to_owned(),
                    curve: vec![CurvePoint {
                        cumulative: 0,
                        per_cycle: 1,
                    }],
                    endpoint: mush_inventory::EndpointRef(vault),
                    reserve: spec.gross_t,
                    external: SmolStr::new_static(SURFACE_PROVIDER),
                    jurisdiction: Some(jurisdiction),
                });
            }
        }
    }
    None
}

/// Compute the next [`TenureAct`] for an orbital cluster clerk (seeding `pallas_syndicate` claims)
/// or a licensed pilot with a pending [`ClusterTenureOrder`] (`+mine/stake`, `+mine/contest`).
#[must_use]
pub fn next_cluster_tenure(engine: &Engine, actor: ObjId) -> Option<TenureAct> {
    let w = &engine.world;
    let now = w.world_ic_now().at;
    let book = w.module_state::<super::tick::SpaceBubbleBook>()?;
    let handles = w.module_state::<crate::port::families::PortHandles>()?;
    let industry = w.module_state::<mush_industry::IndustryHandles>()?;
    let state = engine.action_state();
    let issuer_cid = CanonicalId::new("freeport_registry").ok()?;
    let issuer = org_principal(w, &issuer_cid)?;

    // 1. Cluster block place or cluster clerk seeding authored held blocks (`pallas_syndicate`).
    for site_state in book.cluster_sites.values() {
        let matched_letter = site_state
            .blocks
            .iter()
            .find(|(_, id)| **id == actor)
            .map(|(&l, _)| l);
        if matched_letter.is_none() && site_state.clerk != actor {
            continue;
        }
        let cluster_cid = &site_state.cluster;
        let resolved = cluster_by_id(w, cluster_cid)?;
        let term_at = now.checked_add(crate::surface::tenure::SEEDED_TERM_IC_SECS)?;
        for spec in resolved.rocks() {
            if let Some(only_letter) = matched_letter
                && spec.letter != only_letter
            {
                continue;
            }
            let (Tenure::Held, Some(holder_cid)) = (spec.tenure, spec.holder_org.as_ref()) else {
                continue;
            };
            let place = *site_state.blocks.get(&spec.letter)?;
            // Ensure all deposits on this rock are open before seeding tenure.
            let mut opened = Vec::new();
            for &family in spec.spectral.families() {
                let rec = receipt(cluster_cid, spec.letter, family);
                let dep_id = mush_industry::derive_system_deposit_id(&rec).ok()?;
                let dep = state.get(&industry.0.deposits, &dep_id).ok()??;
                opened.push(dep.id());
            }
            let key = BlockKey {
                site: cluster_cid.clone(),
                letter: spec.letter,
            };
            let existing = state.get(&handles.families.claims, &key).ok()?.cloned();
            if existing.as_ref().is_some_and(|r| r.claim.is_some()) {
                continue;
            }
            let holder = org_principal(w, holder_cid).unwrap_or_else(|| issuer.clone());
            let game = TenureGame::new(cluster_cid, spec.letter, "seed_held");
            return Some(TenureAct {
                receipt: SmolStr::new(format!(
                    "{}{cluster_cid}/{}/{}",
                    crate::port::site::CLAIM_SEED_KEY_PREFIX,
                    spec.letter.to_ascii_lowercase(),
                    issuer_cid
                )),
                actor,
                place,
                kind: TenureKind::Seed {
                    issuer,
                    holder,
                    term_at,
                    deposits: opened,
                    contest: None,
                },
                summary: crate::port::claims::TENURE_SUMMARY.to_owned(),
                game: serde_json::to_value(&game).ok()?,
            });
        }
        return None;
    }

    // 2. Licensed player's pending stake or contest order (`+mine/stake`, `+mine/contest`).
    let order = book.cluster_tenure_orders.get(&actor)?;
    let site_state = book.cluster_sites.get(&order.cluster)?;
    let cluster_cid = &order.cluster;
    let resolved = cluster_by_id(w, cluster_cid)?;
    let place = *site_state.blocks.get(&order.letter)?;
    let spec = resolved.rocks().iter().find(|r| r.letter == order.letter)?;
    let mut deposits = Vec::new();
    for &family in spec.spectral.families() {
        let rec = receipt(cluster_cid, order.letter, family);
        let dep_id = mush_industry::derive_system_deposit_id(&rec).ok()?;
        if state.get(&industry.0.deposits, &dep_id).ok()?.is_some() {
            deposits.push(dep_id);
        }
    }
    let key = BlockKey {
        site: cluster_cid.clone(),
        letter: order.letter,
    };
    let existing = state.get(&handles.families.claims, &key).ok()?.cloned();
    let reads = crate::port::site_map::EngineReads(engine);
    let mut existing_claims: Vec<(OreDepositId, ClaimRecord)> = Vec::new();
    for &dep_id in &deposits {
        if let Ok(list) = crate::port::site_map::SurfaceReads::claims(&reads, dep_id) {
            for c in list {
                if c.issuer() == &issuer {
                    existing_claims.push((dep_id, c));
                }
            }
        }
    }

    let holder = PrincipalId::Object(actor);
    let account = crate::port::licence::gateway_account(w, actor);
    let term_at = now.checked_add(CLAIM_TERM_IC_SECS)?;

    let (kind, kind_word) = if order.is_contest {
        let record = existing?;
        let old_claim = record.claim?;
        if !old_claim.live(now) || !old_claim.player_held() || old_claim.holder == holder {
            return None;
        }
        if !contest_open(old_claim.registered_ic, now) {
            return None;
        }
        let revs: Vec<ClaimRev> = existing_claims
            .iter()
            .map(|(_, c)| ClaimRev {
                claim: c.id(),
                revision: c.revision(),
            })
            .collect();
        (
            TenureKind::Contest {
                claims: revs,
                to: holder,
                discovered_at: order.discovered_ic,
                term_at,
            },
            "contest",
        )
    } else {
        let reopen = existing
            .as_ref()
            .and_then(|r| r.claim.as_ref())
            .is_some_and(|c| c.lapsed_ic.is_some());
        if existing
            .as_ref()
            .and_then(|r| r.claim.as_ref())
            .is_some_and(|c| c.lapsed_ic.is_none())
        {
            return None;
        }
        let mut file = Vec::new();
        let mut take_over = Vec::new();
        for &dep_id in &deposits {
            if let Some((_, c)) = existing_claims.iter().find(|(d, _)| *d == dep_id) {
                take_over.push(ClaimRev {
                    claim: c.id(),
                    revision: c.revision(),
                });
            } else {
                file.push(dep_id);
            }
        }
        (
            TenureKind::Stake {
                issuer,
                holder,
                term_at,
                discovered_at: order.discovered_ic,
                reopen,
                file,
                take_over,
            },
            "stake",
        )
    };

    let mut game = TenureGame::new(cluster_cid, order.letter, kind_word);
    game.declared = order.declared;
    game.account = account;
    Some(TenureAct {
        receipt: SmolStr::new(&order.receipt),
        actor,
        place,
        kind,
        summary: crate::port::claims::TENURE_SUMMARY.to_owned(),
        game: serde_json::to_value(&game).ok()?,
    })
}

/// Build the next `SiteWorkProvider` offer row for a completed space mining extraction cycle
/// (`tacsim_site_work`).
#[must_use]
pub fn next_space_mine_work_row(
    engine: &Engine,
    pockets: &StateFamilyHandle<OreDepositId, PocketCursor>,
    clerk: ObjId,
) -> Option<(String, Value)> {
    let w = &engine.world;
    let book = w.module_state::<super::tick::SpaceBubbleBook>()?;
    let inventory = w
        .module_state::<crate::port::families::PortHandles>()
        .and_then(|h| h.inventory.as_ref());
    let state = engine.action_state();
    let draw = book.pending_space_mine_draws.iter().find(|d| {
        if d.clerk != clerk {
            return false;
        }
        let prior_drawn = state
            .get(pockets, &d.deposit)
            .ok()
            .flatten()
            .and_then(PocketCursor::drawn_total)
            .unwrap_or(0);
        if prior_drawn >= d.expected_total_t {
            return false;
        }
        if let Some(inv) = inventory
            && let Ok(key) = mush_inventory::pool_key(
                mush_inventory::record::EndpointRef(d.from_vault),
                &d.commodity,
            )
        {
            let avail = state
                .get(&inv.pools, &key)
                .ok()
                .flatten()
                .and_then(|s| u64::try_from(s.current()).ok())
                .unwrap_or(0);
            if avail == 0 {
                return false;
            }
        }
        true
    })?;
    let prior = state.get(pockets, &draw.deposit).ok()?.cloned();
    let prior_drawn = prior
        .as_ref()
        .and_then(PocketCursor::drawn_total)
        .unwrap_or(0);
    let avail_in_rock = inventory
        .and_then(|inv| {
            let key = mush_inventory::pool_key(
                mush_inventory::record::EndpointRef(draw.from_vault),
                &draw.commodity,
            )
            .ok()?;
            state
                .get(&inv.pools, &key)
                .ok()
                .flatten()
                .and_then(|s| u64::try_from(s.current()).ok())
        })
        .unwrap_or(draw.worked_t);
    let needed_t = draw.expected_total_t.saturating_sub(prior_drawn);
    let effective_worked_t = draw.worked_t.min(needed_t).min(avail_in_rock);
    if effective_worked_t == 0 {
        return None;
    }
    let updated = build_updated_pocket_cursor(draw.deposit, prior.as_ref(), effective_worked_t)?;
    let value = json!({
        "deposit": cursor_key_text(&draw.deposit),
        "commodity": draw.commodity.as_str(),
        "from": draw.from_vault.0,
        "to": draw.to_vault.0,
        "worked_t": effective_worked_t,
        "cursor": updated.rows,
        "clerk": draw.clerk.0,
        "space_mine": true,
        // Doc 48 unit PL.10: the instant a draw that empties its rock records it worked out.
        "at_ic": w.world_ic_now().at,
    });
    Some((draw.receipt.clone(), value))
}

/// Read the tonnes `hull`'s ore hold is filled with, through the one cargo reading
/// ([`crate::port::ship::hold_reading`], doc 50 unit CR): ore held as a lot fills the hold as
/// pooled ore does. **Doc 50b** (doc 50 §7's cargo reading): every good a compartment that takes
/// ore also takes counts, by its mass a unit, so bulk trade goods beside the ore leave less room
/// for it. The total rounds up to the next tonne.
#[must_use]
pub fn hull_hold_used_tonnes(ctx: &Ctx<'_>, hull: ObjId) -> u64 {
    let Some(goods) = ctx
        .w
        .module_state::<crate::store::TacsimStore>()
        .and_then(crate::store::TacsimStore::goods)
    else {
        return 0;
    };
    let Some(ore_tag) = CanonicalId::new(ore_good(OreFamily::Metals))
        .ok()
        .and_then(|ore| goods.good(&ore))
        .map(|g| g.stowage.clone())
    else {
        return 0;
    };
    // Every stowage tag the hull's ore compartments take (a Dray-P's hold takes ore and bulk).
    let Some(view) = crate::port::ship::hull_view(ctx.w, hull) else {
        return 0;
    };
    let mut tags: std::collections::BTreeSet<CanonicalId> = crate::port::ship::compartments(&view)
        .into_iter()
        .filter(|(_, comp)| comp.accepts.contains(&ore_tag))
        .flat_map(|(_, comp)| comp.accepts.into_iter())
        .collect();
    tags.insert(ore_tag);
    let mass = CanonicalId::new(crate::definitions::logistics::MASS_KG).ok();
    let mut kg = 0_u64;
    for good in goods.goods.iter().filter(|g| tags.contains(&g.stowage)) {
        let per_unit = mass
            .as_ref()
            .and_then(|m| good.measures.get(m))
            .copied()
            .unwrap_or(1_000);
        if let Ok(qty) = crate::port::ship::hold_reading(ctx, hull, &good.id) {
            kg = kg.saturating_add(qty.saturating_mul(per_unit));
        }
    }
    kg.div_ceil(1_000)
}

/// Read the remaining `OreDeposit` pool tonnes in `rock_vault` for `family`.
#[must_use]
pub fn rock_pool_tonnes(ctx: &Ctx<'_>, rock_vault: VaultId, family: OreFamily) -> u64 {
    let Ok(good) = CanonicalId::new(ore_good(family)) else {
        return 0;
    };
    crate::port_tick::read_pool(ctx, mush_inventory::record::EndpointRef(rock_vault), &good)
        .unwrap_or(0)
}

/// **What every drone that is out carries of `family` from `rock_vault`**, kilograms (doc 44
/// unit MW.12), leaving out the drones of `except`. A drone's load is held against the
/// deposit while it is carried, and is drawn from it when the drone lands.
#[must_use]
pub fn drones_carried_kg(
    book: &super::tick::SpaceBubbleBook,
    rock_vault: VaultId,
    family: OreFamily,
    except: Option<ObjId>,
) -> u64 {
    book.cluster_sessions
        .iter()
        .filter(|(hull, _)| Some(**hull) != except)
        .map(|(_, session)| {
            let Some(site) = book.cluster_sites.get(&session.cluster) else {
                return 0;
            };
            session
                .active_drones
                .iter()
                .filter(|drone| {
                    drone.family == family
                        && site.vaults.get(&drone.rock_letter) == Some(&rock_vault)
                })
                .filter_map(|drone| drone.flight.as_ref())
                .map(super::sortie::DroneFlight::hold_kg)
                .sum::<u64>()
        })
        .sum()
}

/// Read the remaining uncommitted `OreDeposit` pool tonnes in `rock_vault` for `family`,
/// subtracting any unlanded draws already queued in `pending_space_mine_draws` (`SF.R23`, `35b` §5 #15)
/// and what collector drones that are out carry from it (doc 44 unit MW.12).
#[must_use]
pub fn rock_uncommitted_pool_tonnes(ctx: &Ctx<'_>, rock_vault: VaultId, family: OreFamily) -> u64 {
    let pool_t = rock_pool_tonnes(ctx, rock_vault, family);
    let good_str = ore_good(family);
    let Some(pockets) = ctx
        .w
        .module_state::<crate::port::families::PortHandles>()
        .map(|h| h.families.pockets.clone())
    else {
        return pool_t;
    };
    let Some(book) = ctx.w.module_state::<super::tick::SpaceBubbleBook>() else {
        return pool_t;
    };
    let mut committed_t = 0_u64;
    for d in &book.pending_space_mine_draws {
        if d.from_vault != rock_vault || d.commodity.as_str() != good_str {
            continue;
        }
        let landed = ctx
            .action_state(&pockets, &d.deposit)
            .ok()
            .flatten()
            .and_then(PocketCursor::drawn_total)
            .unwrap_or(0);
        if d.expected_total_t > landed {
            let unlanded = d.expected_total_t.saturating_sub(landed).min(d.worked_t);
            committed_t = committed_t.saturating_add(unlanded);
        }
    }
    let carried_t = drones_carried_kg(book, rock_vault, family, None).div_ceil(1_000);
    pool_t.saturating_sub(committed_t).saturating_sub(carried_t)
}

/// The tonnes of ore on their way into `hold_vault` by draws that are filed and have not
/// landed (doc 44 unit MW.12): room a later landing must not count as free.
fn hold_incoming_tonnes(ctx: &Ctx<'_>, hold_vault: VaultId) -> u64 {
    let Some(pockets) = ctx
        .w
        .module_state::<crate::port::families::PortHandles>()
        .map(|h| h.families.pockets.clone())
    else {
        return 0;
    };
    let Some(book) = ctx.w.module_state::<super::tick::SpaceBubbleBook>() else {
        return 0;
    };
    book.pending_space_mine_draws
        .iter()
        .filter(|draw| draw.to_vault == hold_vault)
        .map(|draw| {
            let landed = ctx
                .action_state(&pockets, &draw.deposit)
                .ok()
                .flatten()
                .and_then(PocketCursor::drawn_total)
                .unwrap_or(0);
            draw.expected_total_t
                .saturating_sub(landed)
                .min(draw.worked_t)
        })
        .sum()
}

/// What the operator is told when a drone is back aboard with ore.
fn drone_back_line(slot: u8, stowed_t: u64, left_t: u64, good: &str, letter: char) -> String {
    match (stowed_t, left_t) {
        (0, 0) => format!("[SPACE] Collector drone {slot} is back aboard with an empty hold."),
        (stowed_t, 0) => format!(
            "[SPACE] Collector drone {slot} is back aboard with {stowed_t} t of `{good}` from Block {letter}."
        ),
        (stowed_t, left_t) => format!(
            "[SPACE] Collector drone {slot} is back: {stowed_t} t of `{good}` stowed; {left_t} t the hold had no room \
             for stays at Block {letter}."
        ),
    }
}

/// What the operator is told when a drone did not make its bay.
fn drone_reeled_line(slot: u8) -> String {
    format!(
        "[SPACE] Collector drone {slot} did not make its bay before its endurance ran down; it was reeled in with \
         an empty hold."
    )
}

/// Return whether `actor` holds a live registered claim on `(cluster, letter)` in
/// `PortHandles::families.claims` (`SF.R23`, `35b` §5 #15).
#[must_use]
pub fn actor_holds_cluster_block_claim(
    ctx: &Ctx<'_>,
    cluster: &CanonicalId,
    letter: char,
    actor: ObjId,
    now_ic: i64,
) -> bool {
    let Some(handles) = ctx.w.module_state::<crate::port::families::PortHandles>() else {
        return false;
    };
    let key = BlockKey {
        site: cluster.clone(),
        letter,
    };
    let Ok(Some(record)) = ctx.action_state(&handles.families.claims, &key) else {
        return false;
    };
    record
        .claim
        .as_ref()
        .is_some_and(|claim| claim_covers(ctx.w, claim, actor, now_ic))
}

/// **Whether a block claim covers `actor`** (doc 50 unit LW.1; Q-50-65's one test): a live claim
/// held by `actor`, by `actor`'s gateway account, or by an organization `actor` is an active
/// member of. The picket's live read and the board's mirror both ask it.
#[must_use]
pub fn claim_covers(
    w: &mush_core::World,
    claim: &crate::surface::claims::BlockClaim,
    actor: ObjId,
    now_ic: i64,
) -> bool {
    if !claim.live(now_ic) {
        return false;
    }
    if claim.holder == PrincipalId::Object(actor) {
        return true;
    }
    let account_hash =
        crate::port::licence::gateway_account(w, actor).map(mush_core::AccountId::canonical_hash);
    if let (Some(acc), Some(acc_hash)) = (claim.account, account_hash)
        && acc.canonical_hash() == acc_hash
    {
        return true;
    }
    if let PrincipalId::Organization(org_id) = claim.holder
        && let Some(orgs) = w.module_state::<mush_org::OrgStore>()
        && orgs
            .state()
            .membership(org_id, actor)
            .is_some_and(|m| m.status == mush_org::MembershipStatus::Active)
    {
        return true;
    }
    false
}

/// Format the live tenure description of `(cluster, letter)` for `viewer`.
#[must_use]
pub fn cluster_rock_tenure_word(
    ctx: &Ctx<'_>,
    cluster: &CanonicalId,
    spec: &ClusterRockSpec,
    viewer: ObjId,
    now_ic: i64,
) -> String {
    if spec.tenure == Tenure::Commons {
        return "commons (Freeport Registry)".to_owned();
    }
    if let Some(handles) = ctx.w.module_state::<crate::port::families::PortHandles>() {
        let key = BlockKey {
            site: cluster.clone(),
            letter: spec.letter,
        };
        if let Ok(Some(record)) = ctx.action_state(&handles.families.claims, &key)
            && let Some(claim) = record.claim.as_ref()
            && claim.live(now_ic)
        {
            if claim.holder == PrincipalId::Object(viewer) {
                return format!(
                    "your claim (until {}, contest window {}d)",
                    crate::port::licence::ic_stamp(claim.term_end_ic),
                    CONTEST_WINDOW_IC_SECS / 86_400
                );
            }
            return format!(
                "held by {}",
                crate::port::claims::holder_name(ctx.w, &claim.holder)
            );
        }
    }
    if let (Tenure::Held, Some(org)) = (spec.tenure, spec.holder_org.as_ref()) {
        return format!("held by {org}");
    }
    "open".to_owned()
}

/// **Take the records of sorties that are over out of the excursion book** (doc 44 unit
/// MW.12; Q-44-27). Each entry of the book's [`super::sortie::SortieClose`] list is tried
/// until the excursion book no longer holds that sortie: the drone itself files the close
/// (`tacsim_space_bubble_input`, switch `drones_land`), one at a time, and the entry is
/// dropped once the record is gone or names another launch. So a sortie that ended just
/// before a restart is closed after it, and one that is closed is never closed again.
///
/// A record the book does not hold yet may still be on its way: the launch stages it, and
/// a ship can fly on before that lands. Such an entry is kept for
/// [`super::sortie::SORTIE_CLOSE_WAIT_TICKS`] ticks. A close that was filed and has not
/// taken the record out is filed again after twice as long each time, so a close the book
/// refuses does not fill the queue of bubble inputs.
fn close_landed_sorties(
    ctx: &mut Ctx<'_>,
    excursions: &StateFamilyHandle<
        crate::surface::excursion::RigKey,
        crate::surface::excursion::RigRecord,
    >,
) {
    use super::sortie::{SORTIE_CLOSE_RETRY_MAX_S, SORTIE_CLOSE_WAIT_TICKS};

    let closes = ctx
        .w
        .module_state::<super::tick::SpaceBubbleBook>()
        .map(|book| book.sorties_to_close.clone())
        .unwrap_or_default();
    if closes.is_empty() {
        return;
    }
    let wall_now_s = ctx.w.now();
    let mut kept = Vec::with_capacity(closes.len());
    let mut fire = crate::port_tick::Fire::new(BTreeMap::new());
    for mut close in closes.iter().copied() {
        let drone = close.id.tv;
        let held = match ctx.action_state(excursions, &crate::surface::excursion::RigKey(drone)) {
            Ok(Some(record)) => Some(
                record
                    .excursion
                    .as_ref()
                    .is_some_and(|open| open.id == close.id),
            ),
            Ok(None) => None,
            // A book that will not read is tried again at the next tick.
            Err(_) => {
                kept.push(close);
                continue;
            }
        };
        match held {
            // The book holds the drone's record, and it is not this sortie's: closed.
            Some(false) => continue,
            // The book holds nothing for the drone: closed, unless the launch that stages
            // the record has not landed yet.
            None => {
                close.absent_ticks = close.absent_ticks.saturating_add(1);
                if close.filed == 0 && close.absent_ticks < SORTIE_CLOSE_WAIT_TICKS {
                    kept.push(close);
                }
                continue;
            }
            Some(true) => {}
        }
        if ctx.w.get(drone).is_none() {
            // The drone's object is gone, so nothing can file its close. Said once, and
            // not tried again.
            tracing::warn!(
                drone = drone.0,
                launch_ic = close.id.launch_ic,
                "tacsim: a collector drone is gone with its sortie's record still in the excursion book"
            );
            continue;
        }
        if wall_now_s >= close.retry_at_wall_s {
            let hull = ctx
                .w
                .get(drone)
                .and_then(|thing| thing.location)
                .unwrap_or(drone);
            // The drone files its own close, one at a time: a close that is still on its
            // way is not filed again.
            let filed = fire
                .as_principal(ctx, drone, drone, |ctx| {
                    super::tick::submit_drone_landing(ctx, hull, close.id)
                })
                .is_ok_and(|seq| seq.is_some());
            if filed {
                let wait_s = 1_i64
                    .checked_shl(close.filed.min(16))
                    .unwrap_or(SORTIE_CLOSE_RETRY_MAX_S)
                    .min(SORTIE_CLOSE_RETRY_MAX_S);
                close.filed = close.filed.saturating_add(1);
                close.retry_at_wall_s = wall_now_s.saturating_add(wait_s);
            }
        }
        kept.push(close);
    }
    if kept != closes
        && let Some(book) = ctx.w.module_state_mut::<super::tick::SpaceBubbleBook>()
    {
        // What the tick's own pass added since the list was read stays on it.
        let added: Vec<_> = book
            .sorties_to_close
            .iter()
            .filter(|close| !closes.iter().any(|read| read.id == close.id))
            .copied()
            .collect();
        kept.extend(added);
        book.sorties_to_close = kept;
    }
}

/// Step all laid-up orbital clusters and active cluster mining sessions on `space_tick`.
pub fn step_clusters_on_tick(ctx: &mut Ctx<'_>, now: ClockStamp) {
    let Some(industry) = ctx
        .w
        .module_state::<mush_industry::IndustryHandles>()
        .map(|h| h.0.clone())
    else {
        return;
    };
    let Some(handles) = ctx
        .w
        .module_state::<crate::port::families::PortHandles>()
        .cloned()
    else {
        return;
    };
    let Some(pockets) = Some(handles.families.pockets.clone()) else {
        return;
    };

    // 1. Advance active cluster sessions (approach braking, timed laser cycles, and drone sorties)
    //    so any draws finishing on this tick are queued before the cluster clerks submit work.
    let hulls: Vec<ObjId> = ctx
        .w
        .module_state::<super::tick::SpaceBubbleBook>()
        .map(|b| b.cluster_sessions.keys().copied().collect())
        .unwrap_or_default();
    // Doc 44 unit MW.11: the drones think on the server's pool, through the store's host.
    let think_host = super::thinks::host_of(ctx.w);
    if let Some(host) = think_host.as_deref() {
        // A hull whose cluster session has ended leaves no drone's think behind.
        host.keep_hulls(|owner| match owner {
            super::thinks::Owner::Cluster(hull) => hulls.contains(&hull),
            super::thinks::Owner::Bubble(_) | super::thinks::Owner::Adrift(_) => true,
        });
    }
    let wall_now_s = ctx.w.now();
    let frozen = ctx.w.world_timeline().is_frozen();

    for hull in hulls {
        let mut in_tick_committed: BTreeMap<(VaultId, OreFamily), u64> = BTreeMap::new();
        if ctx
            .w
            .module_state::<super::tick::SpaceBubbleBook>()
            .is_some_and(|b| b.is_hull_paused_for_docking(hull))
        {
            if let Some(book) = ctx.w.module_state_mut::<super::tick::SpaceBubbleBook>()
                && let Some(s) = book.cluster_sessions.get_mut(&hull)
            {
                let dt_paused = now.at.saturating_sub(s.last_ic_s).max(0);
                s.last_ic_s = s.last_ic_s.max(now.at);
                s.last_activity_ic_s = s.last_activity_ic_s.max(now.at);
                if let Some(laser) = &mut s.active_laser {
                    laser.due_ic = laser.due_ic.saturating_add(dt_paused);
                }
                // Her drones stand where they are while she docks. Their step is a second
                // however long they stood, so nothing is owed back to them.
            }
            continue;
        }

        let Some((session_snapshot, site_snapshot)) = ctx
            .w
            .module_state::<super::tick::SpaceBubbleBook>()
            .and_then(|b| {
                let s = b.cluster_sessions.get(&hull)?.clone();
                let site = b.cluster_sites.get(&s.cluster)?.clone();
                Some((s, site))
            })
        else {
            continue;
        };
        let Some(resolved_cluster) = cluster_by_id(ctx.w, &session_snapshot.cluster) else {
            continue;
        };

        let dt_ic_s = now.at.saturating_sub(session_snapshot.last_ic_s).max(1);
        let mut next_pos = session_snapshot.ship_pos_m;
        let mut next_vel = session_snapshot.ship_vel_mmps;
        let mut reached_approach_standoff = false;

        // If approaching a rock (`+helm/approach <rock>`), fly toward the 600 m standoff point
        // at 1,200 m per tick step (requiring multiple ticks to cross from 3,800 m into the 2,000 m
        // velocity-match envelope, `SF.R9` §8) and brake relative velocity to `< 2,000 mm/s`.
        if let Some(letter) = session_snapshot.approaching_rock
            && let Some(spec) = resolved_cluster.rocks().iter().find(|r| r.letter == letter)
        {
            let target_pos = [spec.pos_m[0] - 600, spec.pos_m[1], spec.pos_m[2]];
            let target_vel = spec.vel_mmps;
            let dx = i128::from(target_pos[0]) - i128::from(next_pos[0]);
            let dy = i128::from(target_pos[1]) - i128::from(next_pos[1]);
            let dz = i128::from(target_pos[2]) - i128::from(next_pos[2]);
            let dist_m = super::weapons::isqrt_i128(dx * dx + dy * dy + dz * dz) as i64;
            let step_m = 1_900_i64;
            if dist_m <= step_m {
                next_pos = target_pos;
                next_vel = [target_vel[0] + 1_200, target_vel[1], target_vel[2]];
                reached_approach_standoff = true;
                let _ = super::commands::debit_hull_propellant_for_dv(ctx, hull, 2, true);
            } else {
                let d = i128::from(dist_m.max(1));
                next_pos = [
                    next_pos[0] + ((dx * i128::from(step_m)) / d) as i64,
                    next_pos[1] + ((dy * i128::from(step_m)) / d) as i64,
                    next_pos[2] + ((dz * i128::from(step_m)) / d) as i64,
                ];
                next_vel = [target_vel[0] + 8_000, target_vel[1], target_vel[2]];
            }
        } else if let Some(letter) = session_snapshot.matched_rock
            && let Some(spec) = resolved_cluster.rocks().iter().find(|r| r.letter == letter)
        {
            next_vel = spec.vel_mmps;
        } else {
            for axis in 0..3 {
                let dpos = (i128::from(next_vel[axis]) * i128::from(dt_ic_s.min(10))) / 1_000;
                next_pos[axis] = next_pos[axis].saturating_add(dpos as i64);
            }
        }

        let hold_used_t = hull_hold_used_tonnes(ctx, hull);
        let hold_cap_t = hull_hold_capacity_tonnes(ctx.w, hull);
        let mut hold_room_t = hold_cap_t.saturating_sub(hold_used_t);
        let hold_vault = crate::port::ship::hull_view(ctx.w, hull)
            .and_then(|v| crate::port::ship::hold_vault(ctx.w, &v));
        let cluster_cid = Some(session_snapshot.cluster.clone());

        let mut completed_draws: Vec<(char, OreFamily, u64, ObjId, Option<ExcursionId>)> =
            Vec::new();

        // Check active laser cycle completion.
        let mut remaining_laser = session_snapshot.active_laser.clone();
        if let Some(laser) = &session_snapshot.active_laser
            && now.at >= laser.due_ic
        {
            remaining_laser = None;
            if let Some(rock_vault) = site_snapshot.vaults.get(&laser.rock_letter).copied() {
                let uncommitted = rock_uncommitted_pool_tonnes(ctx, rock_vault, laser.family);
                let taken_this_tick = in_tick_committed
                    .get(&(rock_vault, laser.family))
                    .copied()
                    .unwrap_or(0);
                let avail_t = uncommitted.saturating_sub(taken_this_tick);
                let take_t = laser.yield_t.min(hold_room_t).min(avail_t);
                if take_t > 0 {
                    hold_room_t = hold_room_t.saturating_sub(take_t);
                    *in_tick_committed
                        .entry((rock_vault, laser.family))
                        .or_insert(0) += take_t;
                    completed_draws.push((
                        laser.rock_letter,
                        laser.family,
                        take_t,
                        laser.operator,
                        None,
                    ));
                }
            }
        }

        // The collector drones' sorties (doc 44 unit MW.12; Q-44-27; `super::sortie`): each
        // drone's mind flies its own bubble, one step for each wall second, its thinks on
        // the server's pool (doc 44 unit MW.11). A drone that lands brings what its hold
        // holds; one that is reeled in brings nothing. Nothing waits for a worker: while a
        // step's thinks are still out on a server's host, the drones stand where they are.
        let mut flown = session_snapshot.clone();
        flown.ship_pos_m = next_pos;
        flown.ship_vel_mmps = next_vel;
        let mut sorties_over: Vec<super::sortie::SortieClose> = Vec::new();
        // While the world's timeline is frozen the drones stand where they are. Their step
        // is a second however long they stood, so frozen time is not owed back to them.
        if let Some(host) = think_host.as_deref().filter(|_| !frozen) {
            // What each rock these drones work bears that they may lift or carry: the
            // deposit, less every draw filed on it, less what this tick's laser took, less
            // what other hulls' drones carry.
            let mut free_t: BTreeMap<(char, OreFamily), u64> = BTreeMap::new();
            for drone in &flown.active_drones {
                let key = (drone.rock_letter, drone.family);
                if free_t.contains_key(&key) {
                    continue;
                }
                let Some(rock_vault) = site_snapshot.vaults.get(&drone.rock_letter).copied() else {
                    continue;
                };
                let own_t = super::sortie::carried_kg(&flown, key).div_ceil(1_000);
                let taken_this_tick = in_tick_committed
                    .get(&(rock_vault, drone.family))
                    .copied()
                    .unwrap_or(0);
                free_t.insert(
                    key,
                    rock_uncommitted_pool_tonnes(ctx, rock_vault, drone.family)
                        .saturating_add(own_t)
                        .saturating_sub(taken_this_tick),
                );
            }
            let free_kg: BTreeMap<(char, OreFamily), u64> = free_t
                .iter()
                .map(|(key, tonnes)| (*key, tonnes.saturating_mul(1_000)))
                .collect();
            let rocks: BTreeMap<char, [i64; 3]> = resolved_cluster
                .rocks()
                .iter()
                .map(|spec| (spec.letter, spec.vel_mmps))
                .collect();
            // The absent player's rule (doc 44 unit MW.7, `crate::arena::absent`): no mind
            // mines for a crew that is away. Her drones keep their helm and come home.
            let crew_away = ctx
                .w
                .module_state::<super::tick::SpaceBubbleBook>()
                .and_then(|b| b.linkdead_state(hull))
                .is_some_and(super::tick::SpaceLinkdeadState::backup_has_helm);
            let ended = super::sortie::fly_drones(
                &mut flown,
                &super::sortie::DroneTick {
                    host,
                    store: ctx.w.module_state::<crate::store::TacsimStore>(),
                    hull,
                    wall_now_s,
                    ic_now_s: now.at,
                    seat: super::sortie::drone_seat(crew_away),
                    rocks: &rocks,
                    free_kg: &free_kg,
                },
            );
            if let Some(hold_vault) = hold_vault {
                hold_room_t = hold_room_t.saturating_sub(hold_incoming_tonnes(ctx, hold_vault));
            }
            let mut landed_t: BTreeMap<(char, OreFamily), u64> = BTreeMap::new();
            for (drone, end) in ended {
                sorties_over.push(super::sortie::SortieClose::of(drone.excursion_id));
                let line = match end {
                    super::sortie::Ended::Reeled => drone_reeled_line(drone.slot),
                    super::sortie::Ended::Landed { hold_kg } => {
                        let key = (drone.rock_letter, drone.family);
                        let hold_t = hold_kg / 1_000;
                        // What the deposit still has for this drone: what was free, less
                        // what its sisters still carry and what landed before it this tick.
                        let avail_t = free_t
                            .get(&key)
                            .copied()
                            .unwrap_or(0)
                            .saturating_sub(super::sortie::carried_kg(&flown, key).div_ceil(1_000))
                            .saturating_sub(landed_t.get(&key).copied().unwrap_or(0));
                        let take_t = hold_t.min(hold_room_t).min(avail_t);
                        if take_t > 0 {
                            hold_room_t = hold_room_t.saturating_sub(take_t);
                            *landed_t.entry(key).or_insert(0) += take_t;
                            completed_draws.push((
                                drone.rock_letter,
                                drone.family,
                                take_t,
                                drone.operator,
                                Some(drone.excursion_id),
                            ));
                        }
                        drone_back_line(
                            drone.slot,
                            take_t,
                            hold_t.saturating_sub(take_t),
                            ore_good(drone.family),
                            drone.rock_letter,
                        )
                    }
                };
                ctx.out.sys_to_actor(drone.operator, "tacsim.space", line);
            }
        }
        if !sorties_over.is_empty()
            && let Some(book) = ctx.w.module_state_mut::<super::tick::SpaceBubbleBook>()
        {
            book.sorties_to_close.extend(sorties_over);
        }
        let remaining_drones = flown.active_drones;

        let had_mining_activity = !completed_draws.is_empty()
            || remaining_laser.is_some()
            || !remaining_drones.is_empty()
            || session_snapshot.approaching_rock.is_some();

        // Coalesce completed draws per `(rock_letter, family)` so one `tacsim_site_work` bundle
        // moves the combined tonnes cleanly!
        let mut coalesced: BTreeMap<(char, OreFamily), (u64, ObjId, Option<ExcursionId>)> =
            BTreeMap::new();
        for (letter, family, tonnes, op, exc) in completed_draws {
            let entry = coalesced.entry((letter, family)).or_insert((0, op, exc));
            entry.0 = entry.0.saturating_add(tonnes);
            if entry.2.is_none() && exc.is_some() {
                entry.2 = exc;
            }
        }

        if let (Some(hold_vault), Some(cluster_cid)) = (hold_vault, cluster_cid) {
            let mut new_draws = Vec::new();
            for ((letter, family), (worked_t, operator, excursion)) in coalesced {
                if worked_t == 0 {
                    continue;
                }
                let Some(&from_vault) = site_snapshot.vaults.get(&letter) else {
                    continue;
                };
                let rec_base = receipt(&cluster_cid, letter, family);
                let Ok(deposit) = mush_industry::derive_system_deposit_id(&rec_base) else {
                    continue;
                };
                let Ok(commodity) = CanonicalId::new(ore_good(family)) else {
                    continue;
                };
                let landed_drawn = ctx
                    .action_state(&pockets, &deposit)
                    .ok()
                    .flatten()
                    .and_then(PocketCursor::drawn_total)
                    .unwrap_or(0);
                let queued_drawn: u64 = ctx
                    .w
                    .module_state::<super::tick::SpaceBubbleBook>()
                    .map_or(0, |b| {
                        b.pending_space_mine_draws
                            .iter()
                            .filter(|d| d.deposit == deposit && d.expected_total_t > landed_drawn)
                            .map(|d| d.worked_t)
                            .sum()
                    });
                let expected_total_t = landed_drawn
                    .saturating_add(queued_drawn)
                    .saturating_add(worked_t);
                new_draws.push((
                    letter,
                    family,
                    rec_base,
                    deposit,
                    commodity,
                    from_vault,
                    worked_t,
                    expected_total_t,
                    operator,
                    excursion,
                ));
            }
            if let Some(book) = ctx.w.module_state_mut::<super::tick::SpaceBubbleBook>() {
                for (
                    letter,
                    family,
                    rec_base,
                    deposit,
                    commodity,
                    from_vault,
                    worked_t,
                    expected_total_t,
                    operator,
                    excursion,
                ) in new_draws
                {
                    if family == OreFamily::StrategicElements {
                        book.mined_strategic_blocks
                            .entry(hull)
                            .or_default()
                            .insert((session_snapshot.cluster.clone(), letter));
                    }
                    book.next_space_mine_draw_seq = book.next_space_mine_draw_seq.saturating_add(1);
                    let seq = book.next_space_mine_draw_seq;
                    let draw_receipt = format!("{rec_base}/draw/{seq}");
                    book.pending_space_mine_draws.push(PendingSpaceMineDraw {
                        receipt: draw_receipt,
                        cluster: session_snapshot.cluster.clone(),
                        clerk: site_snapshot.clerk,
                        hull,
                        operator,
                        deposit,
                        commodity,
                        from_vault,
                        to_vault: hold_vault,
                        worked_t,
                        expected_total_t,
                        excursion,
                    });
                }
            }
        }

        let last_act = if had_mining_activity {
            now.at
        } else if session_snapshot.last_activity_ic_s > 0 {
            session_snapshot.last_activity_ic_s
        } else {
            now.at
        };
        // Doc 55 repair R4: a ship whose crew is gone waits, so her visit does not close.
        if !had_mining_activity
            && now.at.saturating_sub(last_act) >= CLUSTER_SESSION_IDLE_TIMEOUT_IC_SECS
            && super::tick::has_live_crew(ctx.w, hull)
        {
            let anchor_body = resolved_cluster.anchor_body.clone();
            let (pos_km, vel_mps) = if let Some(store) =
                ctx.w.module_state::<crate::store::TacsimStore>()
                && let Ok(lane) =
                    mush_core::CanonicalId::new(crate::definitions::content::LANE_PACK)
                && let Some(version) = store.applied_in(ctx.w, &lane)
                && let Ok((sky, _pack)) = crate::port::voyage::lane_sky_of(ctx.w, version)
            {
                let p = sky
                    .position_km(&anchor_body, now.at)
                    .unwrap_or(crate::sky::PosKm {
                        x: 414_000_000,
                        y: 0,
                        z: 0,
                    });
                let [vx, vy, vz] = sky
                    .velocity_mps(&anchor_body, now.at)
                    .unwrap_or([0, 17_900, 0]);
                (
                    [p.x, p.y, p.z],
                    [i64::from(vx), i64::from(vy), i64::from(vz)],
                )
            } else {
                ([414_000_000, 0, 0], [0, 17_900, 0])
            };
            if let Some(book) = ctx.w.module_state_mut::<super::tick::SpaceBubbleBook>() {
                book.end_cluster_session(hull);
            }
            let record = super::tick::SpaceFreeFlightRecord {
                hull,
                origin_place: anchor_body.clone(),
                target_place: anchor_body,
                pos_km,
                vel_mps,
                thrust_mmps2: [0, 0, 0],
                burn_remaining_ic_s: None,
                held_throttle: None,
                fuel_credit_g: 0,
                guidance: super::tick::FreeFlightGuidanceMode::Manual,
                braking_flipped: false,
                roll_deg: 0,
                decoupled_at_ic_s: now.at,
                last_ic_s: now.at,
                cluster_arrival_ic_s: None,
                prepaid_unflown_t: 0,
                // She is held at the body that the cluster goes with (doc 55 repair R4).
                is_at_body: true,
            };
            super::tick::set_free_flight(ctx.w, hull, Some(record));
            super::commands::push_space_panels(ctx, hull);
            continue;
        }

        if let Some(book) = ctx.w.module_state_mut::<super::tick::SpaceBubbleBook>()
            && let Some(session) = book.cluster_sessions.get_mut(&hull)
        {
            // `SF.R27` (doc 35d §6.1): a session in which nothing moved keeps its stamp, so an
            // idle hull at a cluster does not rewrite the shared document every tick. The
            // drift step caps its interval, so a stale stamp costs nothing when she moves again.
            let moved = session.ship_pos_m != next_pos
                || session.ship_vel_mmps != next_vel
                || reached_approach_standoff
                || session.active_laser != remaining_laser
                || session.active_drones != remaining_drones
                || session.drone_steps != flown.drone_steps
                || session.drones_stepped_wall_s != flown.drones_stepped_wall_s
                || session.drone_thinks_owed != flown.drone_thinks_owed
                || session.last_activity_ic_s != last_act;
            if moved {
                session.ship_pos_m = next_pos;
                session.ship_vel_mmps = next_vel;
                if reached_approach_standoff {
                    session.approaching_rock = None;
                }
                session.active_laser = remaining_laser;
                session.active_drones = remaining_drones;
                session.drone_steps = flown.drone_steps;
                session.drones_stepped_wall_s = flown.drones_stepped_wall_s;
                session.drone_thinks_owed = flown.drone_thinks_owed;
                session.last_ic_s = now.at;
                session.last_activity_ic_s = last_act;
            }
        }
        super::commands::push_space_panels(ctx, hull);
    }

    // 1b. The sorties that are over leave the excursion book (doc 44 unit MW.12).
    close_landed_sorties(ctx, &handles.families.excursions);

    // 2. For each laid-up cluster, let its dedicated deposit openers open any unopened
    //    `OreDeposit`, let its block places seed authored held tenure (`pallas_syndicate`),
    //    and let its cluster clerk submit any pending `tacsim_site_work` draw.
    let sites: Vec<ClusterSiteState> = ctx
        .w
        .module_state::<super::tick::SpaceBubbleBook>()
        .map(|b| b.cluster_sites.values().cloned().collect())
        .unwrap_or_default();

    let mut fire = crate::port_tick::Fire::new(BTreeMap::new());
    for site in &sites {
        let cluster_cid = site.cluster.clone();
        let Some(resolved_cluster) = cluster_by_id(ctx.w, &cluster_cid) else {
            continue;
        };

        // 2a. Open any unopened deposits via their dedicated `deposit_clerks`.
        let mut opened_all = true;
        for (&(letter, family), &dep_clerk) in &site.deposit_clerks {
            let rec = receipt(&cluster_cid, letter, family);
            let Ok(dep_id) = mush_industry::derive_system_deposit_id(&rec) else {
                continue;
            };
            if matches!(ctx.action_state(&industry.deposits, &dep_id), Ok(None)) {
                opened_all = false;
                if !ctx.authoritative_pending(dep_clerk)
                    && let Some(action) =
                        mush_industry::action_ref(ctx.reg, mush_industry::IndustryVerb::DepositOpen)
                    && let Ok(key) = mush_core::IdempotencyKeyText::parse_canonical(format!(
                        "{}{rec}",
                        crate::port::site::SITE_OPEN_KEY_PREFIX
                    ))
                {
                    let _ = fire.as_principal(ctx, dep_clerk, dep_clerk, |ctx| {
                        ctx.submit_authoritative(
                            action,
                            mush_core::PerceivedRef::SelfActor,
                            Vec::new(),
                            json!({ "receipt": rec }),
                            key,
                        );
                    });
                }
            }
        }

        // 2b. Once deposits are open, seed authored held claims (`pallas_syndicate`) via each
        //     block's own `place` `Thing` (`site.blocks[&spec.letter]`).
        if opened_all {
            let issuer_cid = CanonicalId::new("freeport_registry").ok();
            for spec in resolved_cluster.rocks() {
                if !matches!(
                    (spec.tenure, spec.holder_org.as_ref()),
                    (Tenure::Held, Some(_))
                ) {
                    continue;
                }
                let Some(&block_place) = site.blocks.get(&spec.letter) else {
                    continue;
                };
                if ctx.authoritative_pending(block_place) {
                    continue;
                }
                let key = BlockKey {
                    site: cluster_cid.clone(),
                    letter: spec.letter,
                };
                if matches!(
                    ctx.action_state(&handles.families.claims, &key),
                    Ok(Some(record)) if record.claim.is_some()
                ) {
                    continue;
                }
                if let Some(issuer_cid) = &issuer_cid
                    && let Some(action) =
                        mush_industry::action_ref(ctx.reg, mush_industry::IndustryVerb::ClaimTenure)
                {
                    let seed_receipt = format!(
                        "{}{cluster_cid}/{}/{}",
                        crate::port::site::CLAIM_SEED_KEY_PREFIX,
                        spec.letter.to_ascii_lowercase(),
                        issuer_cid
                    );
                    if let Ok(idem_key) =
                        mush_core::IdempotencyKeyText::parse_canonical(seed_receipt.clone())
                    {
                        let _ = fire.as_principal(ctx, block_place, block_place, |ctx| {
                            ctx.submit_authoritative(
                                action,
                                mush_core::PerceivedRef::SelfActor,
                                Vec::new(),
                                json!({ "receipt": seed_receipt }),
                                idem_key,
                            );
                        });
                    }
                }
            }
        }

        // 2c. Prune any `pending_space_mine_draws` whose `PocketCursor` has already landed or
        //     whose source rock deposit is exhausted, and submit the next pending `tacsim_site_work`
        //     draw via `site.clerk`.
        let clerk = site.clerk;
        let pending_for_clerk: Vec<PendingSpaceMineDraw> = ctx
            .w
            .module_state::<super::tick::SpaceBubbleBook>()
            .map(|b| {
                b.pending_space_mine_draws
                    .iter()
                    .filter(|d| d.clerk == clerk)
                    .cloned()
                    .collect()
            })
            .unwrap_or_default();
        let mut landed_receipts = Vec::new();
        let mut next_draw = None;
        for d in pending_for_clerk {
            let drawn = ctx
                .action_state(&pockets, &d.deposit)
                .ok()
                .flatten()
                .and_then(PocketCursor::drawn_total)
                .unwrap_or(0);
            let avail_in_rock = crate::port_tick::read_pool(
                ctx,
                mush_inventory::record::EndpointRef(d.from_vault),
                &d.commodity,
            )
            .unwrap_or(0);
            if drawn >= d.expected_total_t || avail_in_rock == 0 || d.worked_t == 0 {
                landed_receipts.push(d.receipt);
            } else if next_draw.is_none() {
                next_draw = Some(d);
            }
        }
        if !landed_receipts.is_empty()
            && let Some(book) = ctx.w.module_state_mut::<super::tick::SpaceBubbleBook>()
        {
            book.pending_space_mine_draws
                .retain(|d| !landed_receipts.contains(&d.receipt));
            book.completed_space_mine_draws.clear();
        }
        if ctx.authoritative_pending(clerk) {
            continue;
        }
        // Doc 48 unit PL.10 (Q-48-61): with no draw to land, a worked-out rock's mark or
        // re-roll, as the cluster clerk.
        if next_draw.is_none() {
            let receipts = cluster_receipts(&resolved_cluster);
            let _ = crate::surface::opening::reroll_step(
                ctx,
                &mut fire,
                clerk,
                &cluster_cid,
                &receipts,
            );
        }
        if let Some(draw) = next_draw
            && let Some(action) = handles.site_work.clone()
            && let Ok(key) = mush_core::IdempotencyKeyText::parse_canonical(format!(
                "{}{}",
                crate::port::site::SITE_WORK_KEY_PREFIX,
                draw.receipt
            ))
        {
            let receipt_str = draw.receipt.clone();
            let _ = fire.as_principal(ctx, clerk, clerk, |ctx| {
                ctx.submit_authoritative(
                    action,
                    mush_core::PerceivedRef::SelfActor,
                    Vec::new(),
                    json!({ "receipt": receipt_str }),
                    key,
                );
            });
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn velocity_match_gate_uses_3d_euclidean_mmps_and_rejects_per_axis_truncation_exploit() {
        let rock_pos = [1_000, 0, 0];
        let rock_vel = [0, 0, 0];

        // 4.4 m/s per axis (`[4_400, 4_400, 4_400] mm/s`) has 3D speed ~7.62 m/s;
        // per-axis integer truncation to 4 m/s used to pass (`35a` §5 #11), must fail!
        let exploit_vel = [4_400, 4_400, 4_400];
        assert!(
            check_velocity_match_gate([500, 0, 0], exploit_vel, rock_pos, rock_vel).is_err(),
            "3D speed ~7.62 m/s must be rejected by the 5.0 m/s Euclidean gate"
        );

        // Outside 2,000 m range must fail.
        assert!(
            check_velocity_match_gate([3_500, 0, 0], [1_000, 0, 0], rock_pos, rock_vel).is_err(),
            "range > 2,000 m must be rejected"
        );

        // Within 2,000 m and 3D relative speed < 5,000 mm/s passes.
        let (dist_m, speed_mmps) =
            check_velocity_match_gate([400, 0, 0], [2_000, 2_000, 1_000], rock_pos, rock_vel)
                .unwrap();
        assert_eq!(dist_m, 600);
        assert_eq!(speed_mmps, 3_000);
    }

    #[test]
    fn ore_specific_volumes_and_dray_p_hold_match_goods_and_unit_spec() {
        assert_eq!(ore_specific_volume_l_per_t(OreFamily::Volatiles), 1_000);
        assert_eq!(
            ore_specific_volume_l_per_t(OreFamily::CarbonFeedstock),
            1_200
        );
        assert_eq!(ore_specific_volume_l_per_t(OreFamily::Metals), 500);
        assert_eq!(
            ore_specific_volume_l_per_t(OreFamily::StrategicElements),
            600
        );
        assert_eq!(unit_hold_capacity_kg("tacsim.unit.dray_p"), 86_000);
        assert_eq!(unit_hold_capacity_tonnes("tacsim.unit.dray_p"), 86);
    }

    #[test]
    fn pocket_cursor_builder_packs_24t_rows_and_passes_check() {
        let dep = OreDepositId(0x1234_5678_9abc_def0);
        let c1 = build_updated_pocket_cursor(dep, None, 20).unwrap();
        assert_eq!(c1.drawn_total(), Some(20));
        assert_eq!(c1.rows.len(), 1);
        c1.check().unwrap();

        let c2 = build_updated_pocket_cursor(dep, Some(&c1), 15).unwrap();
        assert_eq!(c2.drawn_total(), Some(35));
        assert_eq!(c2.rows.len(), 2);
        assert_eq!(c2.rows[0].drawn_t, 24);
        assert_eq!(c2.rows[1].drawn_t, 11);
        c2.check().unwrap();
    }

    #[test]
    fn ensure_drone_thing_reuses_dark_drone_things_across_cluster_visits() {
        struct SpaceOwner;
        impl mush_core::GameModule for SpaceOwner {
            fn name(&self) -> &'static str {
                crate::store::NS
            }
            fn register(
                &mut self,
                reg: &mut mush_core::Registrar<'_>,
            ) -> Result<(), mush_core::ModError> {
                reg.state(super::super::tick::SpaceBubbleBook::default());
                Ok(())
            }
        }

        let mut engine = mush_core::Engine::with_modules(
            mush_core::World::new_minimal(),
            mush_core::Registry::new(),
            vec![Box::new(SpaceOwner)],
        )
        .unwrap();
        let hull = engine
            .world
            .create(
                ObjKind::Thing,
                "Salt Moth",
                mush_core::GOD,
                Some(mush_core::LIMBO),
            )
            .unwrap();
        let cluster = CanonicalId::new("cluster.test").unwrap();
        let mut out = mush_core::Outbox::new();

        let mut first_ids = Vec::new();
        {
            engine
                .world
                .module_state_mut::<super::super::tick::SpaceBubbleBook>()
                .unwrap()
                .cluster_sessions
                .insert(
                    hull,
                    ActiveClusterMiningSession::new(hull, cluster.clone(), 100),
                );
            let mut ctx = Ctx {
                w: &mut engine.world,
                actor: mush_core::GOD,
                switches: mush_core::SwitchSet::default(),
                args: mush_core::ParsedArgs::default(),
                out: &mut out,
                reg: &engine.registry,
                module: Some(crate::store::NS.into()),
                typed_state: mush_core::ModuleActionState::unavailable(),
            };
            for slot in 1..=4_u8 {
                first_ids.push(ensure_drone_thing(&mut ctx, hull, slot).unwrap());
            }
        }
        assert_eq!(engine.world.contents_of(hull).len(), 4);

        // Depart cluster (ends cluster session), then return 3 more times.
        for visit in 0..3 {
            engine
                .world
                .module_state_mut::<super::super::tick::SpaceBubbleBook>()
                .unwrap()
                .end_cluster_session(hull);
            engine
                .world
                .module_state_mut::<super::super::tick::SpaceBubbleBook>()
                .unwrap()
                .cluster_sessions
                .insert(
                    hull,
                    ActiveClusterMiningSession::new(hull, cluster.clone(), 200 + visit),
                );
            let mut ctx = Ctx {
                w: &mut engine.world,
                actor: mush_core::GOD,
                switches: mush_core::SwitchSet::default(),
                args: mush_core::ParsedArgs::default(),
                out: &mut out,
                reg: &engine.registry,
                module: Some(crate::store::NS.into()),
                typed_state: mush_core::ModuleActionState::unavailable(),
            };
            let reused: Vec<ObjId> = (1..=4_u8)
                .map(|slot| ensure_drone_thing(&mut ctx, hull, slot).unwrap())
                .collect();
            assert_eq!(reused, first_ids, "visit {visit} must reuse drone Things");
            assert_eq!(
                engine.world.contents_of(hull).len(),
                4,
                "repeated cluster visits must not leak DARK Things"
            );
        }
    }
}
