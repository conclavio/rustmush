//! **The staff content studio's server seam** (doc 34 cut CS.0a, D-34-2,
//! D-34-5, D-34-6, D-34-7, D-34-8, D-34-9).
//!
//! Answers [`mush_proto::ContentStudioRequest`] (`service: "content_studio"`):
//! - `Catalog` — live reference catalog of all 11 corridor ports, station/site
//!   rooms with authored and live `atlas:detail:<kw>` keys, NPCs with code-bound
//!   flags (`port/relationships.rs`, `lane/ceres_phobos.json` vendor signatories),
//!   lore pools, 16 goods, registered interface providers and command refs, and
//!   shipped/published pack summaries.
//! - `Read` — loads the full JSON document for a requested pack id or standalone
//!   table (`market/goods.json`, `resources.json`, `tools/*.json`).
//! - `Check` — reconciles `manifest.requires`, computes the canonical SHA-256
//!   `manifest.digest` under [`crate::pack::PACK_DIGEST_DOMAIN`] (or standalone
//!   table digest), runs strict schema/bound validators, and when `live_check`
//!   is true runs [`mush_content::check_pack`] against the attached live world.
//! - `Publish` — a trial on the running world; the repository is the only lasting
//!   copy. The summary opens with one of four outcomes (Q-53-22): a world pack is
//!   applied via [`mush_content::apply_pack`] + [`mush_atlas::stage_pack`] (with
//!   optional live NPC relocation per D-34-9) at a raised version; the goods table
//!   is live until a restart; every other table and every `rules_definition` pack
//!   is stored for the next build; and what the game cannot load is refused.
//! - `Assist` — `BUILDER_LLM`-gated co-authoring (`LlmFeature::ContentAssist`).

use std::collections::{BTreeMap, BTreeSet};
use std::sync::{Arc, LazyLock};

use mush_core::module::{InvokeHandler, ModError, Registrar};
use mush_core::{AttrFlags, CanonicalId, ConnId, Ctx, Flags, GOD, ObjKind, Powers, perm};
use mush_proto::{
    ContentStudioRequest, ContentStudioResponse, InvokeRequest, InvokeResult, REPOSITORY_ID_PREFIX,
};
use serde_json::{Value, json};

use crate::definitions::Catalog;
use crate::definitions::content::{
    AUTOCANNON_30_JSON, BALL_762_JSON, BATTERY_MK1_JSON, BIPED_MK1_JSON, BIPED_MK2_JSON,
    CANNON_105_JSON, CAST_SOURCES, CORES_JSON, CORVETTE_JSON, DRAY_JSON, DRAY_P_JSON,
    DRILL_CORE_MK1_JSON, DRONE_MK1_JSON, ECCM_MK1_JSON, ECM_MK1_JSON, HE_105_JSON, HEAVY_MK1_JSON,
    INDUSTRY_HULLS_JSON, INDUSTRY_RECIPES_JSON, INDUSTRY_RECIPES_PACK, LANE_JSON, LANE_PACK,
    LASER_CHARGE_JSON, LASER_MK1_JSON, LINE_TANK_ECCM_JSON, LINE_TANK_ECM_JSON, LINE_TANK_JSON,
    LINE_TANK_LASER_JSON, LINE_TANK_THERMAL_JSON, MG_COAX_JSON, MISSILE_LR_JSON,
    MISSILE_ROUND_JSON, RAIDER_HEAVY_JSON, RESOLUTION_JSON, RESOURCES_JSON, SCANNER_MK1_JSON,
    SCOUT_MK1_JSON, SITE_SOURCES, SPACE_FITS_JSON, SPACE_FITS_PACK, SPACE_MOUNTS_JSON,
    SPACE_MOUNTS_PACK, STATION_SOURCES, TARGET_MK1_JSON, THERMAL_MK1_JSON, TV_ESCORT_JSON,
    TV_PROSPECTOR_JSON, TV_TENDER_JSON, TV_WRECKER_JSON, TYCHO_CRAWLER_JSON, TYCHO_LIFTER_JSON,
    VISUAL_MK1_JSON, WIDE_SITE_SOURCES, fielded_sources,
};
use crate::definitions::goods::{GOODS_JSON, GoodsTable, goods_digest, goods_table};
use crate::definitions::resources::ResourceTable;
use crate::definitions::templates::{
    self, CAB_TEMPLATES_JSON, cab_templates_digest, parse_templates,
};
use crate::definitions::tools::{ToolDef, tool_digest};
use crate::definitions::workshop::{
    WORKSHOP_TARIFF_JSON, WorkshopTariffDoc, workshop_tariff_digest,
};
use crate::detachment::crew::wages::{DUTIES, duty_word, parse_duty};
use crate::pack::PackKind;
use crate::{LoadedPack, TacsimStore};

/// Compiled-in unit packs not re-exported as named constants in `definitions::content`.
const CONDUCT_CARRIER_JSON: &str = include_str!("../content/units/conduct_carrier.json");
const HALCYON_JSON: &str = include_str!("../content/units/halcyon.json");
const RELAY_STATION_JSON: &str = include_str!("../content/units/relay_station.json");
const INDUSTRY_HULLS_PACK: &str = "tacsim.industry.hulls";

/// The invoke service name in [`mush_core::module::MODULE_INVOKE_FAMILIES`].
pub const SERVICE: &str = "content_studio";

/// Register the `content_studio` invoke handler on [`crate::TacsimRuleset`].
///
/// # Errors
///
/// [`ModError`] if the service is already registered.
pub fn register(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    reg.invoke_handler(SERVICE, Arc::new(ContentStudioService))
}

struct ContentStudioService;

impl InvokeHandler for ContentStudioService {
    fn invoke(
        &self,
        ctx: &mut Ctx<'_>,
        _conn: ConnId,
        _id: u64,
        request: &InvokeRequest,
    ) -> InvokeResult {
        dispatch(ctx, request).bounded()
    }
}

fn check_studio_id(id: &str) -> Result<(), &'static str> {
    if id.is_empty()
        || id.trim() != id
        || id.contains("..")
        || id.starts_with('/')
        || id.ends_with('/')
        || id.contains("//")
        || id.contains('\\')
    {
        return Err(
            "Content studio document id must not contain path traversal or empty segments.",
        );
    }
    Ok(())
}

fn validate_assist_context(family: &str, scope: &str, context: &Value) -> Result<(), &'static str> {
    if family == "npc"
        && scope == "relocate"
        && let Some(from_val) = context.get("from_station")
        && from_val.as_str().is_none_or(|s| s.trim().is_empty())
    {
        return Err("scope `relocate` requires a non-empty `from_station` string.");
    }
    Ok(())
}

fn dispatch(ctx: &mut Ctx<'_>, request: &InvokeRequest) -> InvokeResult {
    let InvokeRequest::ContentStudio(request) = request else {
        return error("wrong_service", "That request is not for content_studio.");
    };
    if !crate::commands::is_staff(ctx.w, ctx.actor) {
        return error("not_staff", "Permission denied.");
    }
    if let Err(detail) = request.validate() {
        return error("invalid", detail);
    }
    match request {
        ContentStudioRequest::Catalog {} => build_catalog(ctx),
        ContentStudioRequest::Read { id } => {
            if let Err(detail) = check_studio_id(id) {
                return error("invalid", detail);
            }
            read_document(ctx, id)
        }
        ContentStudioRequest::Check {
            id,
            content,
            live_check,
        } => {
            if let Err(detail) = check_studio_id(id) {
                return error("invalid", detail);
            }
            check_document(ctx, id, content.clone(), *live_check)
        }
        ContentStudioRequest::Publish {
            id,
            content,
            relocate_npcs,
        } => {
            if let Err(detail) = check_studio_id(id) {
                return error("invalid", detail);
            }
            publish_document(ctx, id, content.clone(), relocate_npcs)
        }
        ContentStudioRequest::Assist {
            family,
            scope,
            brief,
            context,
        } => assist_document(ctx, family, scope, brief, context),
    }
}

fn error(code: &str, message: impl Into<String>) -> InvokeResult {
    InvokeResult::ContentStudio(ContentStudioResponse::Error {
        code: code.to_string(),
        message: message.into(),
    })
}

/// Metadata describing one shipped or studio-editable document.
struct DocSpec {
    id: &'static str,
    repo_path: &'static str,
    family: &'static str,
    bytes: &'static str,
}

fn shipped_docs() -> Vec<DocSpec> {
    let mut docs = vec![
        // Crew & Passengers
        DocSpec {
            id: crate::detachment::crew::content::PACK,
            repo_path: "crew/ceres.json",
            family: "npc",
            bytes: crate::detachment::crew::content::JSON,
        },
        DocSpec {
            id: crate::quest::packs::PASSENGER_PACK,
            repo_path: "passengers/ceres.json",
            family: "npc",
            bytes: crate::quest::packs::PASSENGER_JSON,
        },
        DocSpec {
            id: crate::port::passenger::content::PACK,
            repo_path: "passengers/stickney.json",
            family: "npc",
            bytes: crate::port::passenger::content::JSON,
        },
        // Quests
        DocSpec {
            id: crate::quest::packs::PACK,
            repo_path: "quests/first_steps.json",
            family: "quest",
            bytes: crate::quest::packs::JSON,
        },
        DocSpec {
            id: crate::quest::packs::LEILA_PACK,
            repo_path: "quests/leila_followup.json",
            family: "quest",
            bytes: crate::quest::packs::LEILA_JSON,
        },
        DocSpec {
            id: crate::quest::packs::CONTACT_PACK,
            repo_path: "quests/port_connections.json",
            family: "quest",
            bytes: crate::quest::packs::CONTACT_JSON,
        },
        DocSpec {
            id: crate::quest::packs::SAFE_PASSAGE_PACK,
            repo_path: "quests/safe_passage.json",
            family: "quest",
            bytes: crate::quest::packs::SAFE_PASSAGE_JSON,
        },
        DocSpec {
            id: crate::quest::packs::SURVEY_WORK_PACK,
            repo_path: "quests/survey_work.json",
            family: "quest",
            bytes: crate::quest::packs::SURVEY_WORK_JSON,
        },
        DocSpec {
            id: crate::quest::packs::GUIDED_ONBOARDING_PACK,
            repo_path: "quests/guided_onboarding.json",
            family: "quest",
            bytes: crate::quest::packs::GUIDED_ONBOARDING_JSON,
        },
        // Components & Rules Definitions
        DocSpec {
            id: "tacsim.pack.cannon_105",
            repo_path: "weapons/cannon_105.json",
            family: "component",
            bytes: CANNON_105_JSON,
        },
        DocSpec {
            id: "tacsim.pack.mg_coax",
            repo_path: "weapons/mg_coax.json",
            family: "component",
            bytes: MG_COAX_JSON,
        },
        DocSpec {
            id: "tacsim.pack.laser_mk1",
            repo_path: "weapons/laser_mk1.json",
            family: "component",
            bytes: LASER_MK1_JSON,
        },
        DocSpec {
            id: "tacsim.pack.autocannon_30",
            repo_path: "weapons/autocannon_30.json",
            family: "component",
            bytes: AUTOCANNON_30_JSON,
        },
        DocSpec {
            id: "tacsim.pack.missile_lr",
            repo_path: "weapons/missile_lr.json",
            family: "component",
            bytes: MISSILE_LR_JSON,
        },
        DocSpec {
            id: "tacsim.pack.he_105",
            repo_path: "ammunition/he_105.json",
            family: "component",
            bytes: HE_105_JSON,
        },
        DocSpec {
            id: "tacsim.pack.ball_762",
            repo_path: "ammunition/ball_762.json",
            family: "component",
            bytes: BALL_762_JSON,
        },
        DocSpec {
            id: "tacsim.pack.laser_charge",
            repo_path: "ammunition/laser_charge.json",
            family: "component",
            bytes: LASER_CHARGE_JSON,
        },
        DocSpec {
            id: "tacsim.pack.ap_30",
            repo_path: "ammunition/ap_30.json",
            family: "component",
            bytes: crate::definitions::content::AP_30_JSON,
        },
        DocSpec {
            id: "tacsim.pack.missile_round",
            repo_path: "ammunition/missile_round.json",
            family: "component",
            bytes: MISSILE_ROUND_JSON,
        },
        DocSpec {
            id: "tacsim.pack.visual_mk1",
            repo_path: "sensors/visual_mk1.json",
            family: "component",
            bytes: VISUAL_MK1_JSON,
        },
        DocSpec {
            id: "tacsim.pack.thermal_mk1",
            repo_path: "sensors/thermal_mk1.json",
            family: "component",
            bytes: THERMAL_MK1_JSON,
        },
        DocSpec {
            id: "tacsim.pack.ecm_mk1",
            repo_path: "sensors/ecm_mk1.json",
            family: "component",
            bytes: ECM_MK1_JSON,
        },
        DocSpec {
            id: "tacsim.pack.eccm_mk1",
            repo_path: "sensors/eccm_mk1.json",
            family: "component",
            bytes: ECCM_MK1_JSON,
        },
        DocSpec {
            id: "tacsim.pack.cores",
            repo_path: "cores/cores.json",
            family: "component",
            bytes: CORES_JSON,
        },
        DocSpec {
            id: "tacsim.pack.plants",
            repo_path: "plants/plants.json",
            family: "component",
            bytes: crate::definitions::content::PLANTS_JSON,
        },
        DocSpec {
            id: crate::hardware::PACK,
            repo_path: "hardware/governed_hardware.json",
            family: "component",
            bytes: include_str!("../content/hardware/governed_hardware.json"),
        },
        DocSpec {
            id: "tacsim.pack.resolution",
            repo_path: "resolution.json",
            family: "component",
            bytes: RESOLUTION_JSON,
        },
        // Standalone typed tables
        DocSpec {
            id: "market/goods.json",
            repo_path: "market/goods.json",
            family: "component",
            bytes: GOODS_JSON,
        },
        DocSpec {
            id: "resources.json",
            repo_path: "resources.json",
            family: "component",
            bytes: RESOURCES_JSON,
        },
        DocSpec {
            id: "tools/drill_core_mk1.json",
            repo_path: "tools/drill_core_mk1.json",
            family: "component",
            bytes: DRILL_CORE_MK1_JSON,
        },
        DocSpec {
            id: "tools/scanner_mk1.json",
            repo_path: "tools/scanner_mk1.json",
            family: "component",
            bytes: SCANNER_MK1_JSON,
        },
        DocSpec {
            id: "tools/battery_mk1.json",
            repo_path: "tools/battery_mk1.json",
            family: "component",
            bytes: BATTERY_MK1_JSON,
        },
        // Space mounts/fits and industry/workshop tables
        DocSpec {
            id: SPACE_MOUNTS_PACK,
            repo_path: "space/mounts.json",
            family: "component",
            bytes: SPACE_MOUNTS_JSON,
        },
        DocSpec {
            id: SPACE_FITS_PACK,
            repo_path: "space/fits.json",
            family: "component",
            bytes: SPACE_FITS_JSON,
        },
        DocSpec {
            id: INDUSTRY_RECIPES_PACK,
            repo_path: "industry/recipes-v2.json",
            family: "component",
            bytes: INDUSTRY_RECIPES_JSON,
        },
        DocSpec {
            id: INDUSTRY_HULLS_PACK,
            repo_path: "industry/hulls-v2.json",
            family: "component",
            bytes: INDUSTRY_HULLS_JSON,
        },
        DocSpec {
            id: "industry/cab_templates.json",
            repo_path: "industry/cab_templates.json",
            family: "component",
            bytes: CAB_TEMPLATES_JSON,
        },
        DocSpec {
            id: "market/workshop_tariff.json",
            repo_path: "market/workshop_tariff.json",
            family: "component",
            bytes: WORKSHOP_TARIFF_JSON,
        },
        // Ship & Combat Unit Designs (all 24 shipped chassis, vehicles, and spacecraft)
        DocSpec {
            id: "tacsim.pack.line_tank",
            repo_path: "units/line_tank.json",
            family: "unit",
            bytes: LINE_TANK_JSON,
        },
        DocSpec {
            id: "tacsim.pack.line_tank_laser",
            repo_path: "units/line_tank_laser.json",
            family: "unit",
            bytes: LINE_TANK_LASER_JSON,
        },
        DocSpec {
            id: "tacsim.pack.line_tank_thermal",
            repo_path: "units/line_tank_thermal.json",
            family: "unit",
            bytes: LINE_TANK_THERMAL_JSON,
        },
        DocSpec {
            id: "tacsim.pack.line_tank_ecm",
            repo_path: "units/line_tank_ecm.json",
            family: "unit",
            bytes: LINE_TANK_ECM_JSON,
        },
        DocSpec {
            id: "tacsim.pack.line_tank_eccm",
            repo_path: "units/line_tank_eccm.json",
            family: "unit",
            bytes: LINE_TANK_ECCM_JSON,
        },
        DocSpec {
            id: "tacsim.pack.heavy_mk1",
            repo_path: "units/heavy_mk1.json",
            family: "unit",
            bytes: HEAVY_MK1_JSON,
        },
        DocSpec {
            id: "tacsim.pack.scout_mk1",
            repo_path: "units/scout_mk1.json",
            family: "unit",
            bytes: SCOUT_MK1_JSON,
        },
        DocSpec {
            id: "tacsim.pack.biped_mk1",
            repo_path: "units/biped_mk1.json",
            family: "unit",
            bytes: BIPED_MK1_JSON,
        },
        DocSpec {
            id: "tacsim.pack.biped_mk2",
            repo_path: "units/biped_mk2.json",
            family: "unit",
            bytes: BIPED_MK2_JSON,
        },
        DocSpec {
            id: "tacsim.pack.drone_mk1",
            repo_path: "units/drone_mk1.json",
            family: "unit",
            bytes: DRONE_MK1_JSON,
        },
        DocSpec {
            id: "tacsim.pack.target_mk1",
            repo_path: "units/target_mk1.json",
            family: "unit",
            bytes: TARGET_MK1_JSON,
        },
        DocSpec {
            id: "tacsim.pack.tv_prospector",
            repo_path: "units/tv_prospector.json",
            family: "unit",
            bytes: TV_PROSPECTOR_JSON,
        },
        DocSpec {
            id: "tacsim.pack.tv_escort",
            repo_path: "units/tv_escort.json",
            family: "unit",
            bytes: TV_ESCORT_JSON,
        },
        DocSpec {
            id: "tacsim.pack.tv_tender",
            repo_path: "units/tv_tender.json",
            family: "unit",
            bytes: TV_TENDER_JSON,
        },
        DocSpec {
            id: "tacsim.pack.tv_wrecker",
            repo_path: "units/tv_wrecker.json",
            family: "unit",
            bytes: TV_WRECKER_JSON,
        },
        DocSpec {
            id: "tacsim.pack.tycho_crawler",
            repo_path: "units/tycho_crawler.json",
            family: "unit",
            bytes: TYCHO_CRAWLER_JSON,
        },
        DocSpec {
            id: "tacsim.pack.dray",
            repo_path: "units/dray.json",
            family: "unit",
            bytes: DRAY_JSON,
        },
        DocSpec {
            id: "tacsim.pack.dray_p",
            repo_path: "units/dray_p.json",
            family: "unit",
            bytes: DRAY_P_JSON,
        },
        DocSpec {
            id: "tacsim.pack.tycho_lifter",
            repo_path: "units/tycho_lifter.json",
            family: "unit",
            bytes: TYCHO_LIFTER_JSON,
        },
        DocSpec {
            id: "tacsim.pack.corvette",
            repo_path: "units/corvette.json",
            family: "unit",
            bytes: CORVETTE_JSON,
        },
        DocSpec {
            id: "tacsim.pack.raider_heavy",
            repo_path: "units/raider_heavy.json",
            family: "unit",
            bytes: RAIDER_HEAVY_JSON,
        },
        DocSpec {
            id: "tacsim.pack.halcyon",
            repo_path: "units/halcyon.json",
            family: "unit",
            bytes: HALCYON_JSON,
        },
        DocSpec {
            id: "tacsim.pack.conduct_carrier",
            repo_path: "units/conduct_carrier.json",
            family: "unit",
            bytes: CONDUCT_CARRIER_JSON,
        },
        DocSpec {
            id: "tacsim.pack.relay_station",
            repo_path: "units/relay_station.json",
            family: "unit",
            bytes: RELAY_STATION_JSON,
        },
        // Corridor & Relays
        DocSpec {
            id: LANE_PACK,
            repo_path: "lane/ceres_phobos.json",
            family: "corridor",
            bytes: LANE_JSON,
        },
        DocSpec {
            id: "tacsim.relay.luna_ceres",
            repo_path: "relays/luna_ceres.json",
            family: "corridor",
            bytes: crate::relay_content::JSON,
        },
        DocSpec {
            id: "tacsim.relay.manufacture",
            repo_path: "relays/manufacture-v1.json",
            family: "corridor",
            bytes: include_str!("../content/relays/manufacture-v1.json"),
        },
        DocSpec {
            id: crate::sky::OUTER_BODIES_PACK,
            repo_path: "sky/outer_bodies.json",
            family: "corridor",
            bytes: crate::sky::OUTER_BODIES_JSON,
        },
        // Space & Mining Doctrines (`SF.R14`, `D-35-17`)
        DocSpec {
            id: "minds/kirkwood_picket.rhai",
            repo_path: "minds/kirkwood_picket.rhai",
            family: "component",
            bytes: crate::minds::content::kirkwood_picket_source(),
        },
        DocSpec {
            id: "minds/kirkwood_picket.json",
            repo_path: "minds/kirkwood_picket.json",
            family: "component",
            bytes: crate::minds::content::kirkwood_picket_manifest_json(),
        },
        DocSpec {
            id: "minds/belt_raider.rhai",
            repo_path: "minds/belt_raider.rhai",
            family: "component",
            bytes: crate::minds::content::belt_raider_source(),
        },
        DocSpec {
            id: "minds/belt_raider.json",
            repo_path: "minds/belt_raider.json",
            family: "component",
            bytes: crate::minds::content::belt_raider_manifest_json(),
        },
        DocSpec {
            id: "minds/interdictor_patrol.rhai",
            repo_path: "minds/interdictor_patrol.rhai",
            family: "component",
            bytes: crate::minds::content::interdictor_patrol_source(),
        },
        DocSpec {
            id: "minds/interdictor_patrol.json",
            repo_path: "minds/interdictor_patrol.json",
            family: "component",
            bytes: crate::minds::content::interdictor_patrol_manifest_json(),
        },
        DocSpec {
            id: "minds/drone_mining.rhai",
            repo_path: "minds/drone_mining.rhai",
            family: "component",
            bytes: crate::minds::content::drone_mining_source(),
        },
        DocSpec {
            id: "minds/drone_mining.json",
            repo_path: "minds/drone_mining.json",
            family: "component",
            bytes: crate::minds::content::drone_mining_manifest_json(),
        },
        DocSpec {
            id: "minds/linkdead_return.rhai",
            repo_path: "minds/linkdead_return.rhai",
            family: "component",
            bytes: crate::minds::content::linkdead_return_source(),
        },
        DocSpec {
            id: "minds/linkdead_return.json",
            repo_path: "minds/linkdead_return.json",
            family: "component",
            bytes: crate::minds::content::linkdead_return_manifest_json(),
        },
        DocSpec {
            id: "minds/standard.rhai",
            repo_path: "minds/standard.rhai",
            family: "component",
            bytes: crate::minds::STANDARD_RHAI,
        },
        DocSpec {
            id: "minds/standard.json",
            repo_path: "minds/standard.json",
            family: "component",
            bytes: crate::minds::STANDARD_MANIFEST_JSON,
        },
        // House & Acceptance Combat Doctrines (Rhai, Envelope UI Schemas, Manifests — PR 38)
        DocSpec {
            id: "minds/house/coprates_drill.rhai",
            repo_path: "minds/house/coprates_drill.rhai",
            family: "component",
            bytes: include_str!("../content/minds/house/coprates_drill.rhai"),
        },
        DocSpec {
            id: "minds/house/coprates_drill.envelope.json",
            repo_path: "minds/house/coprates_drill.envelope.json",
            family: "component",
            bytes: include_str!("../content/minds/house/coprates_drill.envelope.json"),
        },
        DocSpec {
            id: "minds/house/coprates_drill.manifest.json",
            repo_path: "minds/house/coprates_drill.manifest.json",
            family: "component",
            bytes: include_str!("../content/minds/house/coprates_drill.manifest.json"),
        },
        DocSpec {
            id: "minds/house/meridiani_field.rhai",
            repo_path: "minds/house/meridiani_field.rhai",
            family: "component",
            bytes: include_str!("../content/minds/house/meridiani_field.rhai"),
        },
        DocSpec {
            id: "minds/house/meridiani_field.envelope.json",
            repo_path: "minds/house/meridiani_field.envelope.json",
            family: "component",
            bytes: include_str!("../content/minds/house/meridiani_field.envelope.json"),
        },
        DocSpec {
            id: "minds/house/meridiani_field.manifest.json",
            repo_path: "minds/house/meridiani_field.manifest.json",
            family: "component",
            bytes: include_str!("../content/minds/house/meridiani_field.manifest.json"),
        },
        DocSpec {
            id: "minds/house/safe_conduct.rhai",
            repo_path: "minds/house/safe_conduct.rhai",
            family: "component",
            bytes: include_str!("../content/minds/house/safe_conduct.rhai"),
        },
        DocSpec {
            id: "minds/house/safe_conduct.envelope.json",
            repo_path: "minds/house/safe_conduct.envelope.json",
            family: "component",
            bytes: include_str!("../content/minds/house/safe_conduct.envelope.json"),
        },
        DocSpec {
            id: "minds/house/safe_conduct.manifest.json",
            repo_path: "minds/house/safe_conduct.manifest.json",
            family: "component",
            bytes: include_str!("../content/minds/house/safe_conduct.manifest.json"),
        },
        DocSpec {
            id: "minds/acceptance/field_pilot.rhai",
            repo_path: "minds/acceptance/field_pilot.rhai",
            family: "component",
            bytes: include_str!("../content/minds/acceptance/field_pilot.rhai"),
        },
        DocSpec {
            id: "minds/acceptance/field_pilot.envelope.json",
            repo_path: "minds/acceptance/field_pilot.envelope.json",
            family: "component",
            bytes: include_str!("../content/minds/acceptance/field_pilot.envelope.json"),
        },
        DocSpec {
            id: "minds/acceptance/field_pilot.manifest.json",
            repo_path: "minds/acceptance/field_pilot.manifest.json",
            family: "component",
            bytes: include_str!("../content/minds/acceptance/field_pilot.manifest.json"),
        },
        // Frontier Raiders, Proving Ground Scenarios, Conduct Matrix, Relay Service & Space Picket Cast
        DocSpec {
            id: "field/raiders.json",
            repo_path: "field/raiders.json",
            family: "component",
            bytes: crate::field::raiders::RAIDERS_JSON,
        },
        DocSpec {
            id: "proving/scenarios.json",
            repo_path: "proving/scenarios.json",
            family: "component",
            bytes: include_str!("../content/proving/scenarios.json"),
        },
        DocSpec {
            id: "proving/conduct.json",
            repo_path: "proving/conduct.json",
            family: "component",
            bytes: include_str!("../content/proving/conduct.json"),
        },
        DocSpec {
            id: "relays/service-v1.json",
            repo_path: "relays/service-v1.json",
            family: "component",
            bytes: crate::relay_service::JSON,
        },
        DocSpec {
            id: "space/picket_cast.json",
            repo_path: "space/picket_cast.json",
            family: "component",
            bytes: include_str!("../content/space/picket_cast.json"),
        },
        // Tactical Combat Arena Maps & Waypoint Graphs (PR 29)
        DocSpec {
            id: "tacsim.pack.proving_ground",
            repo_path: "arenas/proving_ground.json",
            family: "component",
            bytes: include_str!("../content/arenas/proving_ground.json"),
        },
        DocSpec {
            id: "tacsim.pack.mars_canyon",
            repo_path: "arenas/mars_canyon.json",
            family: "component",
            bytes: include_str!("../content/arenas/mars_canyon.json"),
        },
        DocSpec {
            id: "tacsim.pack.winter_valley",
            repo_path: "arenas/winter_valley.json",
            family: "component",
            bytes: include_str!("../content/arenas/winter_valley.json"),
        },
    ];
    // Station cast packs (52 station NPCs and 20 lore pools split from `atlas/neighborhood.*.json`, D-34-3).
    for (pack_id, bytes) in CAST_SOURCES {
        let repo_path = match pack_id {
            "tacsim.cast.ceres_freeport" => "cast/ceres_freeport.json",
            "tacsim.cast.stickney_yards" => "cast/stickney_yards.json",
            "tacsim.cast.aitken_highport" => "cast/aitken_highport.json",
            "tacsim.cast.voltaire_anchorage" => "cast/voltaire_anchorage.json",
            "tacsim.cast.ligeia_terminal" => "cast/ligeia_terminal.json",
            "tacsim.cast.isidis_concession" => "cast/isidis_concession.json",
            _ => "cast/station.json",
        };
        docs.push(DocSpec {
            id: pack_id,
            repo_path,
            family: "npc",
            bytes,
        });
    }
    // Station, relay compound, and surface-site neighborhood & region packs (`atlas/*.json`).
    for (pack_id, bytes) in STATION_SOURCES
        .iter()
        .chain(SITE_SOURCES.iter())
        .chain(WIDE_SITE_SOURCES.iter())
        .chain(crate::relay_content::RELAY_STATION_SOURCES.iter())
        .chain(crate::relay_content::RELAY_REGION_SOURCES.iter())
    {
        if !pack_id.starts_with("neighborhood.") && !pack_id.starts_with("region.") {
            continue;
        }
        let repo_path = match *pack_id {
            "neighborhood.ceres_freeport" => "atlas/neighborhood.ceres_freeport.json",
            "neighborhood.stickney_yards" => "atlas/neighborhood.stickney_yards.json",
            "neighborhood.aitken_highport" => "atlas/neighborhood.aitken_highport.json",
            "neighborhood.voltaire_anchorage" => "atlas/neighborhood.voltaire_anchorage.json",
            "neighborhood.ligeia_terminal" => "atlas/neighborhood.ligeia_terminal.json",
            "neighborhood.isidis_concession" => "atlas/neighborhood.isidis_concession.json",
            "neighborhood.freeport_commons" => "atlas/neighborhood.freeport_commons.json",
            "neighborhood.kerwan_floor" => "atlas/neighborhood.kerwan_floor.json",
            "neighborhood.ahuna_flank" => "atlas/neighborhood.ahuna_flank.json",
            "neighborhood.juling_shadow" => "atlas/neighborhood.juling_shadow.json",
            "neighborhood.occator_rim" => "atlas/neighborhood.occator_rim.json",
            "neighborhood.rheasilvia_commons" => "atlas/neighborhood.rheasilvia_commons.json",
            "neighborhood.urvara_reach" => "atlas/neighborhood.urvara_reach.json",
            "neighborhood.malapert_exchange" => "atlas/neighborhood.malapert_exchange.json",
            "neighborhood.phobos_exchange" => "atlas/neighborhood.phobos_exchange.json",
            "neighborhood.kirkwood_depot" => "atlas/neighborhood.kirkwood_depot.json",
            "neighborhood.mercury_relay" => "atlas/neighborhood.mercury_relay.json",
            "region.ceres_freeport" => "atlas/region.ceres_freeport.json",
            "region.stickney_yards" => "atlas/region.stickney_yards.json",
            "region.aitken_highport" => "atlas/region.aitken_highport.json",
            "region.voltaire_anchorage" => "atlas/region.voltaire_anchorage.json",
            "region.ligeia_terminal" => "atlas/region.ligeia_terminal.json",
            "region.isidis_concession" => "atlas/region.isidis_concession.json",
            "region.freeport_commons" => "atlas/region.freeport_commons.json",
            "region.kerwan_floor" => "atlas/region.kerwan_floor.json",
            "region.ahuna_flank" => "atlas/region.ahuna_flank.json",
            "region.juling_shadow" => "atlas/region.juling_shadow.json",
            "region.occator_rim" => "atlas/region.occator_rim.json",
            "region.rheasilvia_commons" => "atlas/region.rheasilvia_commons.json",
            "region.urvara_reach" => "atlas/region.urvara_reach.json",
            "region.kirkwood_depot" => "atlas/region.kirkwood_depot.json",
            "region.mercury_relay" => "atlas/region.mercury_relay.json",
            _ if pack_id.starts_with("region.") => "atlas/region.json",
            _ => "atlas/neighborhood.json",
        };
        docs.push(DocSpec {
            id: pack_id,
            repo_path,
            family: "corridor",
            bytes,
        });
    }
    // Shipped unit visual looks (`crates/mush-pixel/looks/*.json`).
    for (file_name, bytes) in mush_pixel::look::shipped_sources() {
        let repo_path = match *file_name {
            "tracked_tank.json" => "crates/mush-pixel/looks/tracked_tank.json",
            "wheeled_scout.json" => "crates/mush-pixel/looks/wheeled_scout.json",
            "heavy.json" => "crates/mush-pixel/looks/heavy.json",
            "biped.json" => "crates/mush-pixel/looks/biped.json",
            "drone.json" => "crates/mush-pixel/looks/drone.json",
            "unknown.json" => "crates/mush-pixel/looks/unknown.json",
            "wrecker.json" => "crates/mush-pixel/looks/wrecker.json",
            _ => continue,
        };
        docs.push(DocSpec {
            id: repo_path,
            repo_path,
            family: "look",
            bytes,
        });
    }
    docs
}

fn infer_repo_path(id: &str) -> String {
    if let Some(doc) = shipped_docs()
        .into_iter()
        .find(|d| d.id == id || d.repo_path == id)
    {
        return doc.repo_path.to_string();
    }
    if id.starts_with("crates/mush-pixel/looks/") {
        return id.to_string();
    }
    if let Some(slug) = id.strip_prefix("looks/") {
        return format!("crates/mush-pixel/looks/{slug}");
    }
    if let Some(slug) = id.strip_prefix("neighborhood.") {
        return format!("atlas/neighborhood.{slug}.json");
    }
    if let Some(slug) = id.strip_prefix("region.") {
        return format!("atlas/region.{slug}.json");
    }
    if let Some(slug) = id.strip_prefix("tacsim.cast.") {
        return format!("cast/{slug}.json");
    }
    if let Some(slug) = id.strip_prefix("tacsim.crew.") {
        return format!("crew/{slug}.json");
    }
    if let Some(slug) = id.strip_prefix("tacsim.passengers.") {
        return format!("passengers/{slug}.json");
    }
    if let Some(slug) = id.strip_prefix("tacsim.quests.") {
        return format!("quests/{slug}.json");
    }
    if let Some(slug) = id.strip_prefix("tacsim.unit.") {
        return format!("units/{slug}.json");
    }
    if let Some(slug) = id.strip_prefix("tacsim.industry.") {
        return format!("industry/{slug}.json");
    }
    if let Some(slug) = id.strip_prefix("tacsim.pack.") {
        return format!("packs/{slug}.json");
    }
    if id.ends_with(".json") || id.ends_with(".rhai") {
        return id.to_string();
    }
    format!("{id}.json")
}

/// The repository path of `doc`. A new pack's id does not name its folder (`tacsim.pack.foo` may be
/// a unit or an arena), so its entries do.
fn repo_path_of(id: &str, doc: &Value) -> String {
    let inferred = infer_repo_path(id);
    let Some(manifest) = doc.get("manifest") else {
        return inferred;
    };
    if !inferred.starts_with("packs/") && inferred != format!("{id}.json") {
        return inferred;
    }
    if let Some("neighborhood" | "region" | "site") = manifest.get("kind").and_then(Value::as_str) {
        return format!("atlas/{id}.json");
    }
    let kinds: BTreeSet<&str> = doc
        .get("entries")
        .and_then(Value::as_object)
        .map(|entries| {
            entries
                .values()
                .filter_map(|entry| entry.get("kind").and_then(Value::as_str))
                .collect()
        })
        .unwrap_or_default();
    let folder = [
        ("unit", "units"),
        ("arena", "arenas"),
        ("weapon", "weapons"),
        ("ammunition", "ammunition"),
        ("sensor", "sensors"),
        ("core", "cores"),
        ("plant", "plants"),
        ("recipe", "industry"),
        ("port", "lane"),
        ("crew_offer", "crew"),
        ("passenger", "passengers"),
        ("quest", "quests"),
        ("npc", "cast"),
        ("lore", "cast"),
    ]
    .into_iter()
    .find_map(|(kind, folder)| kinds.contains(kind).then_some(folder));
    match folder {
        Some(folder) => {
            let slug = id.rsplit('.').next().unwrap_or(id);
            format!("{folder}/{slug}.json")
        }
        None => inferred,
    }
}

/// One document of the catalog: a shipped one as this world has it, or a pack that only the live
/// shelf holds, because somebody published it since the build.
struct CatalogDoc {
    id: String,
    repo_path: String,
    family: &'static str,
    doc: Value,
    shipped: bool,
}

fn catalog_docs(
    atlas_state: Option<&mush_atlas::AtlasState>,
    tacsim_store: Option<&TacsimStore>,
) -> Vec<CatalogDoc> {
    let mut docs: Vec<CatalogDoc> = shipped_docs()
        .iter()
        .map(|spec| CatalogDoc {
            id: spec.id.to_owned(),
            repo_path: spec.repo_path.to_owned(),
            family: spec.family,
            doc: shelf_or_shipped_value(atlas_state, tacsim_store, spec),
            shipped: true,
        })
        .collect();
    // The starter area ships with the atlas, outside the folders that the studio writes to.
    let known: BTreeSet<String> = docs
        .iter()
        .map(|doc| doc.id.clone())
        .chain(mush_atlas::starter::SOURCES.map(|(id, _)| id.to_owned()))
        .collect();
    for (id, pack) in atlas_state.into_iter().flat_map(|atlas| &atlas.shelf) {
        if known.contains(id.as_str()) {
            continue;
        }
        let Ok(doc) = serde_json::to_value(pack) else {
            continue;
        };
        let repo_path = repo_path_of(id.as_str(), &doc);
        let family = match repo_path.split('/').next() {
            Some("units") => "unit",
            Some("quests") => "quest",
            Some("crew" | "passengers" | "cast") => "npc",
            Some("atlas" | "lane") => "corridor",
            _ => "component",
        };
        docs.push(CatalogDoc {
            id: id.to_string(),
            repo_path,
            family,
            doc,
            shipped: shipped_text(id.as_str()).is_some(),
        });
    }
    docs
}

/// Code-bound NPC bindings from `port/relationships.rs` and `lane/ceres_phobos.json`.
fn code_bound_npcs() -> BTreeMap<(String, String), Vec<String>> {
    let mut bound: BTreeMap<(String, String), Vec<String>> = BTreeMap::new();
    for (pack_id, npc_id, reason) in [
        (
            "neighborhood.ceres_freeport",
            "npc.oduya",
            "crates/tacsim/src/port/relationships.rs (Freeport Harbormaster desk)",
        ),
        (
            "tacsim.cast.ceres_freeport",
            "npc.oduya",
            "crates/tacsim/src/port/relationships.rs (Freeport Harbormaster desk)",
        ),
        (
            "neighborhood.ceres_freeport",
            "npc.qureshi",
            "crates/tacsim/src/port/relationships.rs (Belt Transit Cooperative desk)",
        ),
        (
            "tacsim.cast.ceres_freeport",
            "npc.qureshi",
            "crates/tacsim/src/port/relationships.rs (Belt Transit Cooperative desk)",
        ),
    ] {
        bound
            .entry((pack_id.to_string(), npc_id.to_string()))
            .or_default()
            .push(reason.to_string());
    }
    if let Ok(lane_val) = serde_json::from_str::<Value>(LANE_JSON)
        && let Some(entries) = lane_val.get("entries").and_then(Value::as_object)
    {
        for (port_id, entry) in entries {
            if entry.get("kind").and_then(Value::as_str) != Some("port") {
                continue;
            }
            let Some(def) = entry.get("def") else {
                continue;
            };
            let area = def
                .get("area")
                .and_then(Value::as_str)
                .unwrap_or_default()
                .to_string();
            if let Some(vendors) = def.get("vendors").and_then(Value::as_array) {
                for vendor in vendors {
                    let v_id = vendor
                        .get("id")
                        .or_else(|| vendor.get("org"))
                        .and_then(Value::as_str)
                        .unwrap_or("vendor");
                    if let Some(sig) = vendor.get("signatory").and_then(Value::as_str) {
                        let npc_id = sig
                            .strip_prefix(&format!("{area}."))
                            .unwrap_or(sig)
                            .to_string();
                        let reason =
                            format!("lane/ceres_phobos.json ({port_id} vendor `{v_id}` signatory)");
                        bound
                            .entry((area.clone(), npc_id.clone()))
                            .or_default()
                            .push(reason.clone());
                        if let Some(station) = area.strip_prefix("neighborhood.") {
                            bound
                                .entry((format!("tacsim.cast.{station}"), npc_id))
                                .or_default()
                                .push(reason);
                        }
                    }
                }
            }
        }
    }
    bound
}

fn build_catalog(ctx: &Ctx<'_>) -> InvokeResult {
    InvokeResult::ContentStudio(ContentStudioResponse::Catalog {
        catalog: build_catalog_from_world(ctx.w),
    })
}

/// Build the live reference catalog JSON from `w` without mutating world state.
#[must_use]
pub fn build_catalog_from_world(w: &mush_core::World) -> Value {
    let content_state = w.module_state::<mush_content::ContentState>();
    let atlas_state = w.module_state::<mush_atlas::AtlasState>();
    let tacsim_store = w.module_state::<TacsimStore>();

    // 1. Ports from lane pack (check live shelf first)
    let mut ports = Vec::new();
    let lane_doc = if let Some(atlas) = atlas_state
        && let Ok(cid) = CanonicalId::new(LANE_PACK)
        && let Some(pack) = atlas.shelf.get(&cid)
        && let Ok(val) = serde_json::to_value(pack)
    {
        Some(val)
    } else {
        serde_json::from_str::<Value>(LANE_JSON).ok()
    };
    if let Some(lane_val) = lane_doc
        && let Some(entries) = lane_val.get("entries").and_then(Value::as_object)
    {
        for (id, entry) in entries {
            if entry.get("kind").and_then(Value::as_str) != Some("port") {
                continue;
            }
            if let Some(def) = entry.get("def") {
                let org_ids: Vec<String> = def
                    .get("orgs")
                    .and_then(Value::as_array)
                    .map(|arr| {
                        arr.iter()
                            .filter_map(|o| o.get("id").and_then(Value::as_str).map(String::from))
                            .collect()
                    })
                    .unwrap_or_default();
                let vendor_ids: Vec<String> = def
                    .get("vendors")
                    .and_then(Value::as_array)
                    .map(|arr| {
                        arr.iter()
                            .filter_map(|v| {
                                v.get("id")
                                    .or_else(|| v.get("org"))
                                    .and_then(Value::as_str)
                                    .map(String::from)
                            })
                            .collect()
                    })
                    .unwrap_or_default();
                ports.push(json!({
                    "id": id,
                    "venue": def.get("venue").and_then(Value::as_str).unwrap_or(id),
                    "location": def.get("location").and_then(Value::as_str).unwrap_or(""),
                    "area": def.get("area").and_then(Value::as_str).unwrap_or(""),
                    "gallery": def.get("gallery").and_then(Value::as_str).unwrap_or(""),
                    "rooms": def.get("rooms").cloned().unwrap_or_else(|| json!({})),
                    "orgs": org_ids,
                    "vendors": vendor_ids,
                }));
            }
        }
    }

    // 2. Stations, Relay Compounds & Surface Sites (rooms + authored details + live details)
    let mut stations = Vec::new();
    let docs = catalog_docs(atlas_state, tacsim_store);
    for CatalogDoc {
        id: pack_id, doc, ..
    } in &docs
    {
        if !pack_id.starts_with("neighborhood.") {
            continue;
        }
        let version = doc
            .get("manifest")
            .and_then(|m| m.get("version"))
            .and_then(Value::as_u64)
            .unwrap_or(1);
        let latched_latch = CanonicalId::new(pack_id)
            .ok()
            .and_then(|cid| content_state.and_then(|cs| cs.latches.applied(&cid)));
        let nb_def = doc
            .get("entries")
            .and_then(|e| e.get("neighborhood"))
            .and_then(|n| n.get("def"));
        let station_name = nb_def
            .and_then(|d| d.get("name"))
            .and_then(Value::as_str)
            .unwrap_or(pack_id);
        let setting = nb_def
            .and_then(|d| d.get("setting"))
            .and_then(Value::as_str)
            .unwrap_or("station");
        let mut is_relay_compound = false;
        let mut rooms = Vec::new();
        let mut floors = Vec::new();
        let mut items = Vec::new();
        let mut exit_count = 0_usize;
        let mut feature_count = 0_usize;
        if let Some(entries) = doc.get("entries").and_then(Value::as_object) {
            for (entry_id, entry) in entries {
                match entry.get("kind").and_then(Value::as_str) {
                    Some("site") => {
                        if entry
                            .get("def")
                            .and_then(|d| d.get("site_kind"))
                            .and_then(Value::as_str)
                            == Some("relay_compound")
                        {
                            is_relay_compound = true;
                        }
                    }
                    Some("structure") => {
                        if let Some(floor_arr) = entry
                            .get("def")
                            .and_then(|d| d.get("floors"))
                            .and_then(Value::as_array)
                        {
                            for fl in floor_arr {
                                floors.push(json!({
                                    "structure": entry_id,
                                    "index": fl.get("index").and_then(Value::as_i64).unwrap_or(0),
                                    "name": fl.get("name").and_then(Value::as_str).unwrap_or("Deck"),
                                    "z_offset_m": fl.get("z_offset_m").and_then(Value::as_f64).unwrap_or(0.0),
                                    "height_m": fl.get("height_m").and_then(Value::as_f64).unwrap_or(4.0),
                                }));
                            }
                        }
                    }
                    Some("item") => {
                        if let Some(def) = entry.get("def") {
                            items.push(json!({
                                "id": entry_id,
                                "name": def.get("name").and_then(Value::as_str).unwrap_or(entry_id),
                                "room": def.get("room").and_then(Value::as_str).unwrap_or(""),
                            }));
                        }
                    }
                    Some("exit") => {
                        exit_count = exit_count.saturating_add(1);
                    }
                    Some("feature") => {
                        feature_count = feature_count.saturating_add(1);
                    }
                    Some("room") => {
                        let Some(def) = entry.get("def") else {
                            continue;
                        };
                        let mut detail_keys: BTreeSet<String> = def
                            .get("details")
                            .and_then(Value::as_object)
                            .map(|m| m.keys().cloned().collect())
                            .unwrap_or_default();
                        // Also inspect live room object if latched
                        if let Some(latch) = latched_latch
                            && let Ok(room_cid) = CanonicalId::new(entry_id)
                            && let Some(room_obj) = latch
                                .entries()
                                .get(&room_cid)
                                .and_then(mush_content::AppliedEntry::object)
                            && let Some(obj) = w.get(room_obj)
                        {
                            detail_keys.clear();
                            for (attr_name, attr) in obj.attrs.iter() {
                                if let Some(kw) = attr_name.as_str().strip_prefix("atlas:detail:")
                                    && attr.owner == GOD
                                    && !attr.flags.intersects(
                                        AttrFlags::WIZARD_ONLY
                                            | AttrFlags::SELF_ONLY
                                            | AttrFlags::HIDDEN,
                                    )
                                    && attr.as_text().is_some_and(|t| !t.trim().is_empty())
                                {
                                    detail_keys.insert(kw.to_string());
                                }
                            }
                        }
                        let floor_idx = def
                            .get("surface")
                            .and_then(|s| s.get("floor"))
                            .and_then(Value::as_array)
                            .and_then(|arr| arr.get(1))
                            .and_then(Value::as_i64)
                            .unwrap_or(0);
                        let rect_val = extract_room_rect(def);
                        let mut room_obj = serde_json::Map::new();
                        room_obj.insert("id".to_string(), json!(entry_id));
                        room_obj.insert(
                            "name".to_string(),
                            json!(def.get("name").and_then(Value::as_str).unwrap_or(entry_id)),
                        );
                        room_obj.insert(
                            "zone".to_string(),
                            json!(def.get("zone").and_then(Value::as_str).unwrap_or("")),
                        );
                        room_obj.insert(
                            "kind".to_string(),
                            json!(def.get("kind").and_then(Value::as_str).unwrap_or("indoor")),
                        );
                        if let Some(access) = def.get("access").and_then(Value::as_str) {
                            room_obj.insert("access".to_string(), json!(access));
                        }
                        room_obj.insert("floor".to_string(), json!(floor_idx));
                        if let Some(rect) = rect_val {
                            room_obj.insert("rect".to_string(), rect);
                        }
                        room_obj.insert(
                            "tags".to_string(),
                            def.get("tags").cloned().unwrap_or_else(|| json!([])),
                        );
                        if let Some(markers) = def
                            .get("markers")
                            .filter(|m| m.as_array().is_some_and(|a| !a.is_empty()))
                        {
                            room_obj.insert("markers".to_string(), markers.clone());
                        }
                        room_obj.insert(
                            "details".to_string(),
                            json!(detail_keys.into_iter().collect::<Vec<_>>()),
                        );
                        rooms.push(Value::Object(room_obj));
                    }
                    _ => {}
                }
            }
        }
        let category = if is_relay_compound {
            "relay_compound"
        } else if setting == "surface" {
            "surface_site"
        } else {
            "station"
        };
        stations.push(json!({
            "pack_id": pack_id,
            "name": station_name,
            "category": category,
            "repo_path": format!("atlas/{pack_id}.json"),
            "version": version,
            "latched_version": latched_latch.map(mush_content::Applied::version),
            "floors": floors,
            "items": items,
            "exit_count": exit_count,
            "feature_count": feature_count,
            "rooms": rooms,
        }));
    }

    // 3. Collect all packs (shipped + shelf overrides) to index NPCs, lore pools, quests, units
    let code_bounds = code_bound_npcs();
    let mut npcs = Vec::new();
    let mut lore_pools = Vec::new();
    let mut units = Vec::new();
    let mut looks = Vec::new();
    let mut quest_counts: BTreeMap<(String, String), usize> = BTreeMap::new();
    let mut pack_summaries = Vec::new();

    // First pass over all documents to count quests per NPC
    for spec in &docs {
        let doc_val = &spec.doc;
        if let Some(entries) = doc_val.get("entries").and_then(Value::as_object) {
            for entry in entries.values() {
                if entry.get("kind").and_then(Value::as_str) == Some("quest")
                    && let Some(def) = entry.get("def")
                    && let Some(npc) = def.get("npc").and_then(Value::as_str)
                {
                    let npc_pack = def
                        .get("npc_pack")
                        .and_then(Value::as_str)
                        .unwrap_or(&spec.id)
                        .to_string();
                    *quest_counts.entry((npc_pack, npc.to_string())).or_insert(0) += 1;
                }
            }
        }
    }

    for spec in &docs {
        let doc_val = &spec.doc;
        let version = doc_val
            .get("manifest")
            .and_then(|m| m.get("version"))
            .and_then(Value::as_u64)
            .or_else(|| doc_val.get("version").and_then(Value::as_u64))
            .unwrap_or(1);
        let kind = doc_val
            .get("manifest")
            .and_then(|m| m.get("kind"))
            .and_then(Value::as_str)
            .unwrap_or(if spec.family == "look" {
                "unit_look"
            } else {
                "standalone_table"
            });
        let entry_count = doc_val
            .get("entries")
            .and_then(Value::as_object)
            .map(serde_json::Map::len)
            .or_else(|| doc_val.get("goods").and_then(Value::as_array).map(Vec::len))
            .or_else(|| {
                doc_val
                    .get("resources")
                    .and_then(Value::as_array)
                    .map(Vec::len)
            })
            .or_else(|| {
                (spec.family == "look")
                    .then(|| doc_val.get("units").and_then(Value::as_array).map(Vec::len))
                    .flatten()
            })
            .unwrap_or(1);
        let latch = CanonicalId::new(spec.id.as_str())
            .ok()
            .and_then(|cid| content_state.and_then(|cs| cs.latches.applied(&cid)));

        let mut summary = json!({
            "id": spec.id,
            "repo_path": spec.repo_path,
            "family": spec.family,
            "kind": kind,
            "version": repository_version(content_state, &spec.id).map_or(version, u64::from),
            "entry_count": entry_count,
            "latched_version": latch.map(mush_content::Applied::version),
            "retired": latch.is_some_and(mush_content::Applied::is_retired),
        });
        if !spec.shipped {
            // The version is then this world's, and says nothing of the repository.
            summary["live_only"] = json!(true);
        }
        pack_summaries.push(summary);

        if spec.family == "look" {
            let doll = doc_val.get("doll");
            let doll_rows = doll.and_then(|d| d.get("rows")).and_then(Value::as_array);
            let doll_h = doll_rows.map_or(0, Vec::len);
            let doll_w = doll_rows
                .and_then(|r| r.first())
                .and_then(Value::as_str)
                .map_or(0, |s| s.chars().count());
            looks.push(json!({
                "id": spec.id,
                "repo_path": spec.repo_path,
                "label": doc_val.get("label").and_then(Value::as_str).unwrap_or(&spec.id),
                "short": doc_val.get("short").and_then(Value::as_str).unwrap_or("??"),
                "model": doc_val.get("model").and_then(Value::as_str),
                "size_cm": doc_val.get("size_cm").cloned().unwrap_or_else(|| json!([0, 0])),
                "units": doc_val.get("units").cloned().unwrap_or_else(|| json!([])),
                "has_doll": doll.is_some_and(Value::is_object),
                "doll_view": doll.and_then(|d| d.get("view")).and_then(Value::as_str),
                "doll_size": [doll_w, doll_h],
                "has_sprites": doc_val.get("sprites").is_some_and(Value::is_object),
            }));
            continue;
        }

        let Some(entries) = doc_val.get("entries").and_then(Value::as_object) else {
            continue;
        };

        // Map crew offers and passenger roles inside this pack
        let mut crew_npcs = BTreeSet::new();
        let mut passengers = BTreeMap::new();
        for entry in entries.values() {
            match entry.get("kind").and_then(Value::as_str) {
                Some("crew_offer" | "crew_for_hire") => {
                    if let Some(npc) = entry
                        .get("def")
                        .and_then(|d| d.get("npc"))
                        .and_then(Value::as_str)
                    {
                        crew_npcs.insert(npc.to_string());
                    }
                }
                Some("passenger") => {
                    if let Some(def) = entry.get("def")
                        && let Some(npc) = def.get("npc").and_then(Value::as_str)
                    {
                        passengers.insert(npc, def);
                    }
                }
                _ => {}
            }
        }

        for (entry_id, entry) in entries {
            match entry.get("kind").and_then(Value::as_str) {
                Some("npc") => {
                    let Some(def) = entry.get("def") else {
                        continue;
                    };
                    let role = if crew_npcs.contains(entry_id) {
                        "crew"
                    } else if passengers.contains_key(entry_id.as_str()) {
                        "passenger"
                    } else {
                        "station"
                    };
                    let room_pack = def
                        .get("room_pack")
                        .and_then(Value::as_str)
                        .unwrap_or(&spec.id);
                    let bindings = code_bounds
                        .get(&(spec.id.to_string(), entry_id.clone()))
                        .cloned()
                        .unwrap_or_default();
                    let q_count = quest_counts
                        .get(&(spec.id.to_string(), entry_id.clone()))
                        .copied()
                        .unwrap_or(0);
                    let latched_entry = latch.and_then(|l| {
                        CanonicalId::new(entry_id)
                            .ok()
                            .and_then(|cid| l.entries().get(&cid))
                    });
                    let mut row = json!({
                        "pack_id": spec.id,
                        "entry_id": entry_id,
                        "name": def.get("name").and_then(Value::as_str).unwrap_or(entry_id),
                        "room_pack": room_pack,
                        "room": def.get("room").and_then(Value::as_str).unwrap_or(""),
                        "tier": def.get("tier").and_then(Value::as_str).unwrap_or("minor"),
                        "role": role,
                        "interfaces": def.get("profile").and_then(|p| p.get("interfaces")).cloned().unwrap_or_else(|| json!([])),
                        "command_refs": def.get("profile").and_then(|p| p.get("command_refs")).cloned().unwrap_or_else(|| json!([])),
                        "tags": def.get("tags").cloned().unwrap_or_else(|| json!([])),
                        "quest_count": q_count,
                        "code_bound": !bindings.is_empty(),
                        "code_bindings": bindings,
                        "latched": latched_entry.is_some(),
                    });
                    // The studio offers a paid passage only on a traveler's authored route.
                    if let Some(passenger) = passengers.get(entry_id.as_str()) {
                        for port in ["origin", "destination"] {
                            if let Some(venue) = passenger.get(port) {
                                row[port] = venue.clone();
                            }
                        }
                    }
                    npcs.push(row);
                }
                Some("lore") => {
                    if let Some(def) = entry.get("def") {
                        let count = def
                            .get("entries")
                            .and_then(Value::as_array)
                            .map_or(0, Vec::len);
                        lore_pools.push(json!({
                            "pack_id": spec.id,
                            "entry_id": entry_id,
                            "tag": def.get("tag").and_then(Value::as_str).unwrap_or(""),
                            "entry_count": count,
                        }));
                    }
                }
                Some("unit") => {
                    if let Some(def) = entry.get("def") {
                        units.push(summarize_unit_entry(
                            &spec.id,
                            &spec.repo_path,
                            entry_id,
                            def,
                        ));
                    }
                }
                _ => {}
            }
        }
    }

    // 4. Goods summary (prefer live hot-reloaded `TacsimStore::goods` over compiled-in default)
    let live_goods = tacsim_store
        .and_then(|s| s.goods.as_deref().cloned())
        .or_else(|| goods_table().ok());
    let goods: Vec<Value> = live_goods
        .map(|t| {
            t.goods
                .into_iter()
                .map(|g| {
                    json!({
                        "id": g.id.as_str(),
                        "label": g.label,
                        "family": g.family.as_ref().map(CanonicalId::as_str),
                        "class": g.class.as_str(),
                        "ledger_unit": g.ledger_unit,
                        "quote_unit": g.quote_unit,
                        "stowage": g.stowage.as_str(),
                        "measures": g.measures,
                        "reference_major": g.reference_major,
                    })
                })
                .collect()
        })
        .unwrap_or_default();

    let interfaces = vec!["hire", "passenger", "quest", "help", "coop"];
    let command_refs = vec![
        "+sortie", "+passage", "+ship", "+quest", "+market", "+coop", "+survey", "+tv", "+chart",
        "+credit", "look",
    ];
    let space_clusters: Vec<Value> = [
        ("ceres_halo", "Ceres Halo Cluster", "Regulated"),
        ("kirkwood_gap_3_1", "Kirkwood 3:1 Gap Cluster", "Frontier"),
        (
            "pallas_inclined_belt",
            "Pallas Inclined Belt Cluster",
            "Frontier",
        ),
        (
            "saturn_b_ring_edge",
            "Saturn B-Ring Edge Cluster",
            "Frontier",
        ),
    ]
    .iter()
    .map(|(cid, title, jurisdiction)| {
        json!({
            "id": cid,
            "title": title,
            "jurisdiction": jurisdiction,
            "rock_count": 3,
        })
    })
    .collect();
    let outer_bodies = vec![
        "saturn", "uranus", "neptune", "triton", "io", "europa", "ganymede", "callisto",
    ];

    let models: Vec<Value> = mush_pixel::model::index()
        .iter()
        .map(|m| {
            json!({
                "id": m.id,
                "size_cm": [m.size_cm.0, m.size_cm.1],
                "asset_pack": m.asset_pack,
                "bytes": m.bytes,
                "has_sheet": m.sheet.is_some(),
            })
        })
        .collect();

    let audit = build_project_audit(
        atlas_state,
        tacsim_store,
        &AuditInputs {
            ports: &ports,
            stations: &stations,
            npcs: &npcs,
            units: &units,
            looks: &looks,
            goods: &goods,
            packs: &pack_summaries,
        },
    );

    json!({
        "ports": ports,
        "stations": stations,
        "npcs": npcs,
        "lore_pools": lore_pools,
        "goods": goods,
        "units": units,
        "looks": looks,
        "models": models,
        "interfaces": interfaces,
        "command_refs": command_refs,
        "space_clusters": space_clusters,
        "outer_bodies": outer_bodies,
        "packs": pack_summaries,
        "audit": audit,
    })
}

/// Borrowed catalog collections evaluated by [`build_project_audit`].
struct AuditInputs<'a> {
    ports: &'a [Value],
    stations: &'a [Value],
    npcs: &'a [Value],
    units: &'a [Value],
    looks: &'a [Value],
    goods: &'a [Value],
    packs: &'a [Value],
}

/// Maximum number of cross-pack audit findings embedded in the catalog payload.
const MAX_AUDIT_FINDINGS: usize = 64;
/// Maximum number of live-world vs. shipped drift rows embedded in the catalog payload.
const MAX_AUDIT_DRIFT: usize = 64;

fn push_audit_finding(
    findings: &mut Vec<Value>,
    severity: &str,
    category: &str,
    pack_id: &str,
    entry_id: &str,
    message: String,
    suggestion: &str,
) {
    if findings.len() >= MAX_AUDIT_FINDINGS {
        return;
    }
    findings.push(json!({
        "severity": severity,
        "category": category,
        "pack_id": pack_id,
        "entry_id": entry_id,
        "message": message,
        "suggestion": suggestion,
    }));
}

fn load_shelf_or_fallback(
    atlas_state: Option<&mush_atlas::AtlasState>,
    pack_id: &str,
    fallback_json: &str,
) -> Option<Value> {
    if let Some(atlas) = atlas_state
        && let Ok(cid) = CanonicalId::new(pack_id)
        && let Some(pack) = atlas.shelf.get(&cid)
        && let Ok(val) = serde_json::to_value(pack)
    {
        return Some(val);
    }
    serde_json::from_str::<Value>(fallback_json).ok()
}

/// Evaluate whole-project cross-pack referential integrity and live-world vs.
/// shipped source drift for the Content Studio Auditor.
fn build_project_audit(
    atlas_state: Option<&mush_atlas::AtlasState>,
    tacsim_store: Option<&TacsimStore>,
    inputs: &AuditInputs<'_>,
) -> Value {
    let mut findings = Vec::new();
    let mut drift = Vec::new();

    // Index station rooms, known units, and known goods
    let mut station_rooms: BTreeMap<String, BTreeSet<String>> = BTreeMap::new();
    for st in inputs.stations {
        let Some(pack_id) = st.get("pack_id").and_then(Value::as_str) else {
            continue;
        };
        let rooms_set = station_rooms.entry(pack_id.to_string()).or_default();
        if let Some(rooms) = st.get("rooms").and_then(Value::as_array) {
            for r in rooms {
                if let Some(rid) = r.get("id").and_then(Value::as_str) {
                    rooms_set.insert(rid.to_string());
                }
            }
        }
    }

    let known_units: BTreeSet<String> = inputs
        .units
        .iter()
        .filter_map(|u| u.get("unit_id").and_then(Value::as_str).map(String::from))
        .collect();
    let known_goods: BTreeSet<String> = inputs
        .goods
        .iter()
        .filter_map(|g| g.get("id").and_then(Value::as_str).map(String::from))
        .collect();

    // 1. Live-world vs. shipped pack drift
    audit_live_drift(atlas_state, tacsim_store, inputs.packs, &mut drift);

    // 2. Port <-> Station room bindings
    audit_ports_and_npcs(inputs.ports, inputs.npcs, &station_rooms, &mut findings);

    // 3. Unit structural sanity + Space fits <-> Units & Mounts
    audit_units_and_space_fits(atlas_state, inputs.units, &known_units, &mut findings);

    // 3b. Ship interiors (duplicate opposite exits & gauge stowage/room refs)
    audit_unit_interiors(atlas_state, &mut findings);

    // 4. Industry recipes & hull kits <-> Goods & Units
    audit_industry_recipes(atlas_state, &known_goods, &known_units, &mut findings);

    // 5. Unit looks <-> Baked models & ground unit coverage
    audit_unit_looks(inputs.looks, inputs.units, &mut findings);

    let error_count = findings
        .iter()
        .filter(|f| f.get("severity").and_then(Value::as_str) == Some("error"))
        .count();
    let warning_count = findings.len().saturating_sub(error_count);

    json!({
        "checked_packs": inputs.packs.len(),
        "error_count": error_count,
        "warning_count": warning_count,
        "drift_count": drift.len(),
        "findings": findings,
        "drift": drift,
    })
}

fn audit_live_drift(
    atlas_state: Option<&mush_atlas::AtlasState>,
    tacsim_store: Option<&TacsimStore>,
    packs: &[Value],
    drift: &mut Vec<Value>,
) {
    let specs = shipped_docs();
    let shipped_digests: BTreeMap<&str, String> = specs
        .iter()
        .filter_map(|s| {
            let v: Value = serde_json::from_str(s.bytes).ok()?;
            let d = v.get("manifest")?.get("digest")?.as_str()?;
            Some((s.id, d.to_string()))
        })
        .collect();

    for p in packs {
        if drift.len() >= MAX_AUDIT_DRIFT {
            break;
        }
        let id = p.get("id").and_then(Value::as_str).unwrap_or_default();
        let repo_path = p
            .get("repo_path")
            .and_then(Value::as_str)
            .unwrap_or_default();
        let version = p.get("version").and_then(Value::as_u64).unwrap_or(1);
        let latched = p.get("latched_version").and_then(Value::as_u64);
        let retired = p.get("retired").and_then(Value::as_bool).unwrap_or(false);

        if retired {
            drift.push(json!({
                "pack_id": id,
                "repo_path": repo_path,
                "status": "retired",
                "shipped_version": version,
                "live_version": latched,
                "detail": "Pack is retired on the live world.",
            }));
            continue;
        }
        if let Some(lv) = latched
            && lv != version
        {
            drift.push(json!({
                "pack_id": id,
                "repo_path": repo_path,
                "status": "version_drift",
                "shipped_version": version,
                "live_version": lv,
                "detail": format!("Live world latched v{lv} differs from shipped v{version}."),
            }));
            continue;
        }
        if let Some(store) = tacsim_store
            && (store.studio_tables.contains_key(repo_path) || store.studio_tables.contains_key(id))
        {
            drift.push(json!({
                "pack_id": id,
                "repo_path": repo_path,
                "status": "table_override",
                "shipped_version": version,
                "live_version": latched,
                "detail": "Standalone table carries a live studio override not yet committed to source.",
            }));
            continue;
        }
        if let Some(atlas) = atlas_state
            && let Some(shipped_dig) = shipped_digests.get(id)
            && let Ok(cid) = CanonicalId::new(id)
            && let Some(live_pack) = atlas.shelf.get(&cid)
            && let Ok(live_val) = serde_json::to_value(live_pack)
            && let Some(live_dig) = live_val
                .get("manifest")
                .and_then(|m| m.get("digest"))
                .and_then(Value::as_str)
            && live_dig != shipped_dig
        {
            drift.push(json!({
                "pack_id": id,
                "repo_path": repo_path,
                "status": "digest_drift",
                "shipped_version": version,
                "live_version": latched,
                "detail": "Live shelf manifest digest differs from compiled-in source pack.",
            }));
        }
    }
}

fn audit_ports_and_npcs(
    ports: &[Value],
    npcs: &[Value],
    station_rooms: &BTreeMap<String, BTreeSet<String>>,
    findings: &mut Vec<Value>,
) {
    for port in ports {
        let port_id = port.get("id").and_then(Value::as_str).unwrap_or_default();
        let area = port.get("area").and_then(Value::as_str).unwrap_or_default();
        if area.is_empty() {
            continue;
        }
        let Some(rooms_in_area) = station_rooms.get(area) else {
            push_audit_finding(
                findings,
                "error",
                "station",
                LANE_PACK,
                port_id,
                format!("Port `{port_id}` references unknown neighborhood `{area}`."),
                "Update port.area or register the station neighborhood pack.",
            );
            continue;
        };
        if let Some(role_rooms) = port.get("rooms").and_then(Value::as_object) {
            let prefix = format!("{area}.");
            for (role, raw_ref) in role_rooms {
                let Some(room_ref) = raw_ref.as_str() else {
                    continue;
                };
                let room_id = room_ref.strip_prefix(&prefix).unwrap_or(room_ref);
                if !rooms_in_area.contains(room_id) {
                    push_audit_finding(
                        findings,
                        "error",
                        "station",
                        LANE_PACK,
                        port_id,
                        format!(
                            "Port `{port_id}` role `{role}` points to missing room `{room_id}` in `{area}`."
                        ),
                        "Add the room in the Station Blueprint editor or update port.rooms.",
                    );
                }
            }
        }
    }

    for npc in npcs {
        let pack_id = npc
            .get("pack_id")
            .and_then(Value::as_str)
            .unwrap_or_default();
        let entry_id = npc
            .get("entry_id")
            .and_then(Value::as_str)
            .unwrap_or_default();
        let room_pack = npc
            .get("room_pack")
            .and_then(Value::as_str)
            .unwrap_or_default();
        let room = npc.get("room").and_then(Value::as_str).unwrap_or_default();
        if room_pack.is_empty() || room.is_empty() {
            continue;
        }
        let valid = station_rooms
            .get(room_pack)
            .is_some_and(|set| set.contains(room));
        if !valid {
            push_audit_finding(
                findings,
                "error",
                "npc",
                pack_id,
                entry_id,
                format!("NPC `{entry_id}` assigned to missing room `{room_pack}::{room}`."),
                "Relocate the NPC to an existing station room in NPC Studio.",
            );
        }
    }
}

fn audit_units_and_space_fits(
    atlas_state: Option<&mush_atlas::AtlasState>,
    units: &[Value],
    known_units: &BTreeSet<String>,
    findings: &mut Vec<Value>,
) {
    for u in units {
        let pack_id = u.get("pack_id").and_then(Value::as_str).unwrap_or_default();
        let unit_id = u.get("unit_id").and_then(Value::as_str).unwrap_or_default();
        let sections = u.get("section_count").and_then(Value::as_u64).unwrap_or(0);
        let internals = u
            .get("total_internals")
            .and_then(Value::as_u64)
            .unwrap_or(0);
        if sections == 0 || internals == 0 {
            push_audit_finding(
                findings,
                "error",
                "unit",
                pack_id,
                unit_id,
                format!("Unit `{unit_id}` has empty sections ({sections}) or zero internals."),
                "Add armor sections and internals in the Ship & Unit Designer.",
            );
        }
    }

    let known_mounts: BTreeSet<String> =
        load_shelf_or_fallback(atlas_state, SPACE_MOUNTS_PACK, SPACE_MOUNTS_JSON)
            .and_then(|v| {
                v.get("entries")
                    .and_then(Value::as_object)
                    .map(|m| m.keys().cloned().collect())
            })
            .unwrap_or_default();

    if let Some(fits_val) = load_shelf_or_fallback(atlas_state, SPACE_FITS_PACK, SPACE_FITS_JSON)
        && let Some(entries) = fits_val.get("entries").and_then(Value::as_object)
    {
        for (fit_id, entry) in entries {
            let Some(def) = entry.get("def") else {
                continue;
            };
            if let Some(unit_ref) = def.get("unit").and_then(Value::as_str)
                && !known_units.contains(unit_ref)
            {
                push_audit_finding(
                    findings,
                    "error",
                    "unit",
                    SPACE_FITS_PACK,
                    fit_id,
                    format!("Space fit `{fit_id}` targets unknown unit `{unit_ref}`."),
                    "Point space_fit.unit to a valid hull unit in units/*.json.",
                );
            }
            if let Some(mounts) = def.get("mounts").and_then(Value::as_array) {
                let mut seen_mount_ids: BTreeSet<&str> = BTreeSet::new();
                for m in mounts {
                    if let Some(mid) = m.get("id").and_then(Value::as_str)
                        && !mid.is_empty()
                        && !seen_mount_ids.insert(mid)
                    {
                        push_audit_finding(
                            findings,
                            "error",
                            "component",
                            SPACE_FITS_PACK,
                            fit_id,
                            format!("Space fit `{fit_id}` declares duplicate mount id `{mid}`."),
                            "Give each hardpoint mount a unique id.",
                        );
                    }
                    if let Some(m_ref) = m.get("mount").and_then(Value::as_str) {
                        if !known_mounts.contains(m_ref) {
                            push_audit_finding(
                                findings,
                                "error",
                                "component",
                                SPACE_FITS_PACK,
                                fit_id,
                                format!(
                                    "Space fit `{fit_id}` references missing space mount `{m_ref}`."
                                ),
                                "Select a defined mount from space/mounts.json.",
                            );
                        }
                        if m_ref.contains("laser") {
                            let mode = m.get("mode").and_then(Value::as_str).unwrap_or("offence");
                            let declared_ok =
                                m.get("modes")
                                    .and_then(Value::as_array)
                                    .is_none_or(|modes| {
                                        modes.is_empty()
                                            || modes.iter().any(|x| x.as_str() == Some(mode))
                                    });
                            if (mode != "offence" && mode != "defence") || !declared_ok {
                                push_audit_finding(
                                    findings,
                                    "error",
                                    "component",
                                    SPACE_FITS_PACK,
                                    fit_id,
                                    format!(
                                        "Space fit `{fit_id}` laser mount has invalid mode `{mode}`."
                                    ),
                                    "Use `offence` or `defence` matching the mount's declared modes.",
                                );
                            }
                        } else if (m_ref.contains("rotary_pd")
                            || m_ref.contains("tubes")
                            || m_ref.contains("spinal"))
                            && m.get("magazine").and_then(Value::as_u64).unwrap_or(0) == 0
                        {
                            push_audit_finding(
                                findings,
                                "error",
                                "component",
                                SPACE_FITS_PACK,
                                fit_id,
                                format!(
                                    "Space fit `{fit_id}` kinetic mount `{m_ref}` has an empty magazine."
                                ),
                                "Assign a positive magazine count in Component Studio.",
                            );
                        }
                    }
                }
            }
        }
    }
}

/// Audit canonical ship interior invariants across shipped and staged unit packs
/// (duplicate opposite exit pairs, exits touching non-walkable rooms, and invalid
/// `interior.gauges` stowage/room bindings).
fn audit_unit_interiors(atlas_state: Option<&mush_atlas::AtlasState>, findings: &mut Vec<Value>) {
    for spec in shipped_docs() {
        if spec.family != "unit" {
            continue;
        }
        let Some(doc) = load_shelf_or_fallback(atlas_state, spec.id, spec.bytes) else {
            continue;
        };
        let Some(entries) = doc.get("entries").and_then(Value::as_object) else {
            continue;
        };
        for (unit_id, entry) in entries {
            if entry.get("kind").and_then(Value::as_str) != Some("unit") {
                continue;
            }
            let Some(def) = entry.get("def") else {
                continue;
            };
            let Some(interior) = def.get("interior").and_then(Value::as_object) else {
                continue;
            };
            audit_single_unit_interior(spec.id, unit_id, def, interior, findings);
        }
    }
}

fn audit_single_unit_interior(
    pack_id: &str,
    unit_id: &str,
    def: &Value,
    interior: &serde_json::Map<String, Value>,
    findings: &mut Vec<Value>,
) {
    let mut room_kind: BTreeMap<&str, &str> = BTreeMap::new();
    if let Some(rooms) = interior.get("rooms").and_then(Value::as_array) {
        for r in rooms {
            if let Some(id) = r.get("id").and_then(Value::as_str) {
                let kind = r.get("kind").and_then(Value::as_str).unwrap_or("walkable");
                room_kind.insert(id, kind);
            }
        }
    }

    if let Some(exits) = interior.get("exits").and_then(Value::as_array) {
        let mut pairs: BTreeSet<(&str, &str)> = BTreeSet::new();
        for ex in exits {
            let from = ex.get("from").and_then(Value::as_str).unwrap_or_default();
            let to = ex.get("to").and_then(Value::as_str).unwrap_or_default();
            if from.is_empty() || to.is_empty() {
                continue;
            }
            if from == to {
                push_audit_finding(
                    findings,
                    "error",
                    "unit",
                    pack_id,
                    unit_id,
                    format!("Unit `{unit_id}` interior exit `{from}` -> `{to}` is a self-loop."),
                    "Connect two distinct walkable compartments.",
                );
                continue;
            }
            if room_kind.get(from).copied() != Some("walkable")
                || room_kind.get(to).copied() != Some("walkable")
            {
                push_audit_finding(
                    findings,
                    "error",
                    "unit",
                    pack_id,
                    unit_id,
                    format!(
                        "Unit `{unit_id}` interior exit `{from}` -> `{to}` touches a non-walkable room."
                    ),
                    "Stores and vehicle bays cannot have walkable exits.",
                );
            }
            let pair = if from < to { (from, to) } else { (to, from) };
            if !pairs.insert(pair) {
                push_audit_finding(
                    findings,
                    "error",
                    "unit",
                    pack_id,
                    unit_id,
                    format!(
                        "Unit `{unit_id}` declares multiple interior exits joining `{from}` and `{to}`."
                    ),
                    "Encode both directions in one exit with two `names` entries.",
                );
            }
        }
    }

    let stowage = def
        .get("logistics")
        .and_then(|l| l.get("stowage"))
        .and_then(Value::as_object);
    if let Some(gauges) = interior.get("gauges").and_then(Value::as_object) {
        for (gauge_key, rooms_val) in gauges {
            if stowage.is_none_or(|s| !s.contains_key(gauge_key)) {
                push_audit_finding(
                    findings,
                    "error",
                    "unit",
                    pack_id,
                    unit_id,
                    format!(
                        "Unit `{unit_id}` interior gauge `{gauge_key}` names no logistics.stowage compartment."
                    ),
                    "Bind each gauge key to an existing stowage compartment.",
                );
            }
            if let Some(room_list) = rooms_val.as_array() {
                for raw_r in room_list {
                    let r_id = raw_r.as_str().unwrap_or_default();
                    if room_kind.get(r_id).copied() != Some("walkable") {
                        push_audit_finding(
                            findings,
                            "error",
                            "unit",
                            pack_id,
                            unit_id,
                            format!(
                                "Unit `{unit_id}` interior gauge `{gauge_key}` mounts in non-walkable room `{r_id}`."
                            ),
                            "Mount gauges only in walkable ship compartments.",
                        );
                    }
                }
            }
        }
    }
}

fn audit_industry_recipes(
    atlas_state: Option<&mush_atlas::AtlasState>,
    known_goods: &BTreeSet<String>,
    known_units: &BTreeSet<String>,
    findings: &mut Vec<Value>,
) {
    for (pack_id, fallback_json) in [
        (INDUSTRY_RECIPES_PACK, INDUSTRY_RECIPES_JSON),
        (INDUSTRY_HULLS_PACK, INDUSTRY_HULLS_JSON),
    ] {
        let Some(doc) = load_shelf_or_fallback(atlas_state, pack_id, fallback_json) else {
            continue;
        };
        let Some(entries) = doc.get("entries").and_then(Value::as_object) else {
            continue;
        };
        for (recipe_id, entry) in entries {
            let Some(def) = entry.get("def") else {
                continue;
            };
            for side in ["inputs", "outputs"] {
                let Some(lines) = def.get(side).and_then(Value::as_array) else {
                    continue;
                };
                for line in lines {
                    let Some(cid) = line.get("commodity").and_then(Value::as_str) else {
                        continue;
                    };
                    if let Some(unit_slug) = cid.strip_prefix("tacsim.hull_kit.") {
                        let unit_id = format!("tacsim.unit.{unit_slug}");
                        if !known_units.contains(&unit_id) {
                            push_audit_finding(
                                findings,
                                "error",
                                "industry",
                                pack_id,
                                recipe_id,
                                format!(
                                    "Hull recipe `{recipe_id}` produces kit `{cid}` with no matching `{unit_id}`."
                                ),
                                "Create the unit pack or correct the hull_kit slug.",
                            );
                        }
                    } else if !cid.starts_with("tacsim.") && !known_goods.contains(cid) {
                        push_audit_finding(
                            findings,
                            "warning",
                            "industry",
                            pack_id,
                            recipe_id,
                            format!(
                                "Recipe `{recipe_id}` {side} commodity `{cid}` has no row in market/goods.json."
                            ),
                            "Add a commodity definition in market/goods.json or check the id.",
                        );
                    }
                }
            }
        }
    }
}

fn audit_unit_looks(looks: &[Value], units: &[Value], findings: &mut Vec<Value>) {
    let mut covered_units: BTreeSet<String> = BTreeSet::new();
    for lk in looks {
        let look_id = lk.get("id").and_then(Value::as_str).unwrap_or_default();
        if let Some(model_id) = lk.get("model").and_then(Value::as_str)
            && !model_id.is_empty()
            && mush_pixel::model::entry(model_id).is_none()
        {
            push_audit_finding(
                findings,
                "error",
                "look",
                look_id,
                model_id,
                format!("Unit look `{look_id}` references missing baked model `{model_id}`."),
                "Select a valid model from the baked model catalog in the Looks & Dolls Studio.",
            );
        }
        if let Some(unit_list) = lk.get("units").and_then(Value::as_array) {
            for u in unit_list {
                if let Some(uid) = u.as_str() {
                    covered_units.insert(uid.to_string());
                }
            }
        }
    }
    for u in units {
        if u.get("is_ship").and_then(Value::as_bool).unwrap_or(false) {
            continue;
        }
        let unit_class = u.get("class").and_then(Value::as_str).unwrap_or_default();
        let weapon_count = u.get("weapon_count").and_then(Value::as_u64).unwrap_or(0);
        // B-135: fixed stations and unarmed utility/proving rigs do not require a combat pixel look.
        if unit_class == "station" || weapon_count == 0 {
            continue;
        }
        let Some(unit_id) = u.get("unit_id").and_then(Value::as_str) else {
            continue;
        };
        let pack_id = u.get("pack_id").and_then(Value::as_str).unwrap_or_default();
        if !covered_units.contains(unit_id) {
            push_audit_finding(
                findings,
                "warning",
                "look",
                pack_id,
                unit_id,
                format!("Ground unit `{unit_id}` is not assigned to any unit look."),
                "Bind this unit in a crates/mush-pixel/looks/*.json file via the Looks & Dolls Studio.",
            );
        }
    }
}

/// Extract a flat `[x0, y0, x1, y1]` footprint rectangle from a room `def` if authored.
fn extract_room_rect(def: &Value) -> Option<Value> {
    let rect = def
        .get("footprint")
        .and_then(|fp| fp.get("rect"))
        .and_then(Value::as_array)?;
    let p0 = rect.first().and_then(Value::as_array)?;
    let p1 = rect.get(1).and_then(Value::as_array)?;
    let x0 = p0.first().and_then(Value::as_f64)?;
    let y0 = p0.get(1).and_then(Value::as_f64)?;
    let x1 = p1.first().and_then(Value::as_f64)?;
    let y1 = p1.get(1).and_then(Value::as_f64)?;
    Some(json!([x0, y0, x1, y1]))
}

/// Build a compact catalog summary row for one unit or spacecraft entry.
fn summarize_unit_entry(pack_id: &str, repo_path: &str, unit_id: &str, def: &Value) -> Value {
    let label = def.get("label").and_then(Value::as_str).unwrap_or(unit_id);
    let has_legged_mobility = def.get("mobility").and_then(|m| m.get("legged")).is_some();
    let unit_class = def
        .get("class")
        .and_then(Value::as_str)
        .unwrap_or(if has_legged_mobility {
            "walker"
        } else {
            "armour"
        });
    let mut total_armor = 0_u64;
    let mut total_internals = 0_u64;
    let mut section_count = 0_usize;
    let mut weapon_count = 0_usize;
    let mut section_ids: Vec<String> = Vec::new();
    let mut section_facets: BTreeMap<String, Vec<String>> = BTreeMap::new();
    let mut weapon_slots: Vec<String> = Vec::new();

    if let Some(sections) = def.get("sections").and_then(Value::as_array) {
        section_count = sections.len();
        for sec in sections {
            let sid = sec
                .get("id")
                .and_then(Value::as_str)
                .unwrap_or_default()
                .to_owned();
            let mut facet_ids: Vec<String> = Vec::new();
            total_internals = total_internals
                .saturating_add(sec.get("internals").and_then(Value::as_u64).unwrap_or(0));
            if let Some(facets) = sec.get("facets").and_then(Value::as_array) {
                for facet in facets {
                    total_armor = total_armor
                        .saturating_add(facet.get("armor").and_then(Value::as_u64).unwrap_or(0));
                    if let Some(fid) = facet.get("id").and_then(Value::as_str)
                        && !fid.is_empty()
                    {
                        facet_ids.push(fid.to_owned());
                    }
                }
            }
            if !sid.is_empty() {
                section_facets.insert(sid.clone(), facet_ids);
                section_ids.push(sid);
            }
        }
    }
    if let Some(comps) = def.get("components").and_then(Value::as_array) {
        for comp in comps {
            let role_kind = comp
                .get("role")
                .and_then(|r| r.get("kind").and_then(Value::as_str).or_else(|| r.as_str()));
            if role_kind == Some("weapon") {
                weapon_count = weapon_count.saturating_add(1);
                if let Some(cid) = comp.get("id").and_then(Value::as_str)
                    && !cid.is_empty()
                {
                    weapon_slots.push(cid.to_owned());
                }
            }
        }
    }

    let logistics = def.get("logistics");
    let has_drive = logistics
        .and_then(|l| l.get("drive"))
        .is_some_and(Value::is_object);
    let dry_mass_t = logistics
        .and_then(|l| l.get("dry_mass_t"))
        .and_then(Value::as_f64)
        .unwrap_or(0.0);
    let interior_room_count = def
        .get("interior")
        .and_then(|i| i.get("rooms"))
        .and_then(Value::as_array)
        .map_or(0, Vec::len);
    let is_ship = has_drive || matches!(unit_class, "hauler" | "capital");

    json!({
        "pack_id": pack_id,
        "repo_path": repo_path,
        "unit_id": unit_id,
        "label": label,
        "class": unit_class,
        "is_ship": is_ship,
        "total_armor": total_armor,
        "total_internals": total_internals,
        "section_count": section_count,
        "sections": section_ids,
        "section_facets": section_facets,
        "weapon_count": weapon_count,
        "weapon_slots": weapon_slots,
        "interior_room_count": interior_room_count,
        "dry_mass_t": dry_mass_t,
    })
}

fn shelf_or_shipped_value(
    atlas_state: Option<&mush_atlas::AtlasState>,
    tacsim_store: Option<&TacsimStore>,
    spec: &DocSpec,
) -> Value {
    if let Some(atlas) = atlas_state
        && let Ok(cid) = CanonicalId::new(spec.id)
        && let Some(pack) = atlas.shelf.get(&cid)
        && let Ok(val) = serde_json::to_value(pack)
    {
        return val;
    }
    if let Some(store) = tacsim_store
        && let Some(val) = store
            .studio_tables
            .get(spec.repo_path)
            .or_else(|| store.studio_tables.get(spec.id))
    {
        return val.clone();
    }
    shipped_value(spec).unwrap_or_else(|| json!({}))
}

/// The document as the repository has it, or `None` when it does not parse.
fn shipped_value(spec: &DocSpec) -> Option<Value> {
    if spec.repo_path.ends_with(".rhai") {
        use sha2::{Digest as _, Sha256};
        let digest: [u8; 32] = Sha256::digest(spec.bytes.as_bytes()).into();
        let sha256: String = digest.iter().map(|b| format!("{b:02x}")).collect();
        return Some(json!({
            "kind": "mind_script",
            "repo_path": spec.repo_path,
            "sha256": sha256,
            "source": spec.bytes,
        }));
    }
    serde_json::from_str(spec.bytes).ok()
}

/// The repository's text of a document whose live text is `live`, when the two differ.
fn shipped_unless_same(id: &str, live: &Value) -> Option<Value> {
    shipped_docs()
        .into_iter()
        .find(|d| d.id == id || d.repo_path == id)
        .and_then(|spec| shipped_value(&spec))
        .filter(|shipped| shipped != live)
}

/// The repository's text of a document whose live text differs from it, which is what a pull request
/// is compared with: a live publish was never merged. It has a reply of its own because the two texts
/// of a large pack do not fit in one.
fn read_repository_document(ctx: &Ctx<'_>, id: &str) -> InvokeResult {
    match read_document(ctx, id) {
        InvokeResult::ContentStudio(ContentStudioResponse::Document {
            id,
            repo_path,
            latched_version,
            retired,
            content,
        }) => match shipped_unless_same(&id, &content) {
            Some(shipped) => InvokeResult::ContentStudio(ContentStudioResponse::Document {
                id,
                repo_path,
                latched_version,
                retired,
                content: shipped,
            }),
            None => error(
                "not_found",
                format!("The repository holds no other text of `{id}`."),
            ),
        },
        refused => refused,
    }
}

fn read_document(ctx: &Ctx<'_>, id: &str) -> InvokeResult {
    if let Err(detail) = check_studio_id(id) {
        return error("invalid", detail);
    }
    if let Some(id) = id.strip_prefix(REPOSITORY_ID_PREFIX) {
        return read_repository_document(ctx, id);
    }
    let content_state = ctx.w.module_state::<mush_content::ContentState>();
    let atlas_state = ctx.w.module_state::<mush_atlas::AtlasState>();
    let tacsim_store = ctx.w.module_state::<TacsimStore>();

    // Check shelf first for live-published packs
    if let Some(atlas) = atlas_state
        && let Ok(cid) = CanonicalId::new(id)
        && let Some(pack) = atlas.shelf.get(&cid)
        && let Ok(content) = serde_json::to_value(pack)
    {
        let latch = content_state.and_then(|cs| cs.latches.applied(&cid));
        return InvokeResult::ContentStudio(ContentStudioResponse::Document {
            id: id.to_string(),
            repo_path: repo_path_of(id, &content),
            latched_version: latch.map(mush_content::Applied::version),
            retired: latch.is_some_and(mush_content::Applied::is_retired),
            content,
        });
    }

    // Check live hot-reloaded standalone tables on `TacsimStore`
    let repo_path = infer_repo_path(id);
    if let Some(store) = tacsim_store
        && let Some(content) = store
            .studio_tables
            .get(&repo_path)
            .or_else(|| store.studio_tables.get(id))
            .cloned()
    {
        return InvokeResult::ContentStudio(ContentStudioResponse::Document {
            id: id.to_string(),
            repo_path,
            latched_version: None,
            retired: false,
            content,
        });
    }

    // Check shipped documents by pack id or repo_path
    if let Some(spec) = shipped_docs()
        .into_iter()
        .find(|d| d.id == id || d.repo_path == id)
    {
        let Some(content) = shipped_value(&spec) else {
            return error(
                "corrupt_shipped",
                "Shipped content document failed to parse.",
            );
        };
        let latch = CanonicalId::new(spec.id)
            .ok()
            .and_then(|cid| content_state.and_then(|cs| cs.latches.applied(&cid)));
        return InvokeResult::ContentStudio(ContentStudioResponse::Document {
            id: spec.id.to_string(),
            repo_path: spec.repo_path.to_string(),
            latched_version: latch.map(mush_content::Applied::version),
            retired: latch.is_some_and(mush_content::Applied::is_retired),
            content,
        });
    }

    error(
        "not_found",
        format!("Unknown content studio document `{id}`."),
    )
}

struct CheckedDocument {
    pack: Option<mush_content::Pack>,
    signed_doc: Value,
    digest: Option<String>,
    cascade: Vec<Value>,
}

fn validate_arena_entry(
    entry_id: &str,
    def: &serde_json::Map<String, Value>,
) -> Result<(), String> {
    let cols = def.get("cols").and_then(Value::as_i64).unwrap_or(0);
    let rows = def.get("rows").and_then(Value::as_i64).unwrap_or(0);
    let cell_cm = def.get("cell_cm").and_then(Value::as_i64).unwrap_or(0);
    if cols <= 0 || rows <= 0 || cell_cm <= 0 {
        return Err(format!(
            "{entry_id}: arena requires positive `cols`, `rows`, and `cell_cm`"
        ));
    }
    let in_bounds = |x: i64, y: i64| x >= 0 && x < cols && y >= 0 && y < rows;

    if let Some(zones) = def.get("entry_zones").and_then(Value::as_array) {
        for (idx, z) in zones.iter().enumerate() {
            let Some(zo) = z.as_object() else {
                return Err(format!("{entry_id}: entry_zones[{idx}] must be an object"));
            };
            let team = zo.get("team").and_then(Value::as_str).unwrap_or("");
            if team != "red" && team != "blue" {
                return Err(format!(
                    "{entry_id}: entry_zones[{idx}].team must be `red` or `blue`"
                ));
            }
            let x0 = zo.get("x0").and_then(Value::as_i64).unwrap_or(-1);
            let y0 = zo.get("y0").and_then(Value::as_i64).unwrap_or(-1);
            let x1 = zo.get("x1").and_then(Value::as_i64).unwrap_or(-1);
            let y1 = zo.get("y1").and_then(Value::as_i64).unwrap_or(-1);
            if x0 > x1 || y0 > y1 || !in_bounds(x0, y0) || !in_bounds(x1, y1) {
                return Err(format!(
                    "{entry_id}: entry_zones[{idx}] rect lies outside {cols}x{rows} grid"
                ));
            }
        }
    }

    let mut spot_names = BTreeSet::new();
    if let Some(spots) = def.get("key_spots").and_then(Value::as_array) {
        for (idx, sp) in spots.iter().enumerate() {
            let Some(so) = sp.as_object() else {
                return Err(format!("{entry_id}: key_spots[{idx}] must be an object"));
            };
            let Some(name) = so
                .get("name")
                .and_then(Value::as_str)
                .filter(|s| !s.trim().is_empty())
            else {
                return Err(format!(
                    "{entry_id}: key_spots[{idx}] needs a non-empty `name`"
                ));
            };
            let x = so.get("x").and_then(Value::as_i64).unwrap_or(-1);
            let y = so.get("y").and_then(Value::as_i64).unwrap_or(-1);
            if !in_bounds(x, y) {
                return Err(format!(
                    "{entry_id}: key spot `{name}` ({x}, {y}) lies outside {cols}x{rows} grid"
                ));
            }
            spot_names.insert(name.to_owned());
        }
    }

    if let Some(modes) = def.get("modes").and_then(Value::as_array) {
        for (idx, m) in modes.iter().enumerate() {
            if let Some(spot) = m.get("spot").and_then(Value::as_str)
                && !spot_names.contains(spot)
            {
                return Err(format!(
                    "{entry_id}: modes[{idx}] references unknown key spot `{spot}`"
                ));
            }
        }
    }

    if let Some(wp) = def.get("waypoints").and_then(Value::as_object) {
        let mut node_ids = BTreeSet::new();
        if let Some(nodes) = wp.get("nodes").and_then(Value::as_array) {
            for (idx, n) in nodes.iter().enumerate() {
                let Some(no) = n.as_object() else {
                    return Err(format!(
                        "{entry_id}: waypoints.nodes[{idx}] must be an object"
                    ));
                };
                let Some(id) = no
                    .get("id")
                    .and_then(Value::as_str)
                    .filter(|s| !s.trim().is_empty())
                else {
                    return Err(format!(
                        "{entry_id}: waypoints.nodes[{idx}] needs a non-empty `id`"
                    ));
                };
                let x = no.get("x").and_then(Value::as_i64).unwrap_or(-1);
                let y = no.get("y").and_then(Value::as_i64).unwrap_or(-1);
                if !in_bounds(x, y) {
                    return Err(format!(
                        "{entry_id}: waypoint `{id}` ({x}, {y}) lies outside {cols}x{rows} grid"
                    ));
                }
                if !node_ids.insert(id.to_owned()) {
                    return Err(format!("{entry_id}: duplicate waypoint id `{id}`"));
                }
            }
        }
        if let Some(edges) = wp.get("edges").and_then(Value::as_array) {
            for (idx, e) in edges.iter().enumerate() {
                let Some(pair) = e.as_array().filter(|a| a.len() == 2) else {
                    return Err(format!(
                        "{entry_id}: waypoints.edges[{idx}] must be a [from, to] pair"
                    ));
                };
                let a = pair[0].as_str().unwrap_or("");
                let b = pair[1].as_str().unwrap_or("");
                if !node_ids.contains(a) || !node_ids.contains(b) {
                    return Err(format!(
                        "{entry_id}: waypoints.edges[{idx}] references unknown node (`{a}`, `{b}`)"
                    ));
                }
            }
        }
    }

    if let Some(tanks) = def.get("tanks").and_then(Value::as_array) {
        for (idx, t) in tanks.iter().enumerate() {
            let Some(to) = t.as_object() else {
                return Err(format!("{entry_id}: tanks[{idx}] must be an object"));
            };
            let team = to.get("team").and_then(Value::as_str).unwrap_or("");
            if team != "red" && team != "blue" {
                return Err(format!(
                    "{entry_id}: tanks[{idx}].team must be `red` or `blue`"
                ));
            }
            if to
                .get("unit")
                .and_then(Value::as_str)
                .is_none_or(|s| s.trim().is_empty())
            {
                return Err(format!(
                    "{entry_id}: tanks[{idx}] needs a non-empty `unit` id"
                ));
            }
            let x = to.get("x").and_then(Value::as_i64).unwrap_or(-1);
            let y = to.get("y").and_then(Value::as_i64).unwrap_or(-1);
            if !in_bounds(x, y) {
                return Err(format!(
                    "{entry_id}: tanks[{idx}] ({x}, {y}) lies outside {cols}x{rows} grid"
                ));
            }
        }
    }

    Ok(())
}

fn validate_mind_envelope(id: &str, content: &Value) -> Result<(), String> {
    // B-77: enforce the runtime `mush_roll::Envelope` schema (including
    // `deny_unknown_fields`, required `rules`/`declared_class`/`mind_abi`, and
    // allocation bounds) before checking widget-specific ranges.
    let runtime_env: mush_roll::Envelope = serde_json::from_value(content.clone())
        .map_err(|e| format!("{id}: failed runtime Envelope decode: {e}"))?;
    runtime_env
        .validate()
        .map_err(|e| format!("{id}: failed runtime Envelope::validate: {e}"))?;

    let Some(obj) = content.as_object() else {
        return Err(format!("{id}: envelope must be a JSON object"));
    };
    let Some(sections) = obj
        .get("schema")
        .and_then(|s| s.get("sections"))
        .and_then(Value::as_array)
    else {
        return Err(format!("{id}: `schema.sections` must be an array"));
    };
    if sections.is_empty() {
        return Err(format!("{id}: `schema.sections` must not be empty"));
    }

    enum FieldSpec {
        Slider { min: f64, max: f64 },
        Choice { choices: BTreeSet<String> },
        Toggle,
    }
    let mut specs: BTreeMap<String, FieldSpec> = BTreeMap::new();

    for (s_idx, sec) in sections.iter().enumerate() {
        let Some(sec_obj) = sec.as_object() else {
            return Err(format!("{id}: section #{s_idx} must be an object"));
        };
        if sec_obj
            .get("id")
            .and_then(Value::as_str)
            .is_none_or(|s| s.trim().is_empty())
        {
            return Err(format!("{id}: section #{s_idx} requires non-empty `id`"));
        }
        let Some(fields) = sec_obj.get("fields").and_then(Value::as_array) else {
            return Err(format!("{id}: section #{s_idx} requires `fields` array"));
        };
        for field in fields {
            let Some(f_obj) = field.as_object() else {
                return Err(format!("{id}: field entry must be an object"));
            };
            let Some(fid) = f_obj
                .get("id")
                .and_then(Value::as_str)
                .filter(|s| !s.trim().is_empty())
            else {
                return Err(format!("{id}: every field requires a non-empty `id`"));
            };
            let Some(widget) = f_obj.get("widget").and_then(Value::as_object) else {
                return Err(format!("{id}: field `{fid}` requires a `widget` object"));
            };
            let kind = widget.get("kind").and_then(Value::as_str).unwrap_or("");
            let spec = match kind {
                "slider" => {
                    let Some(min) = widget.get("min").and_then(Value::as_f64) else {
                        return Err(format!("{id}: slider `{fid}` requires numeric `min`"));
                    };
                    let Some(max) = widget.get("max").and_then(Value::as_f64) else {
                        return Err(format!("{id}: slider `{fid}` requires numeric `max`"));
                    };
                    if min > max {
                        return Err(format!(
                            "{id}: slider `{fid}` has `min` ({min}) > `max` ({max})"
                        ));
                    }
                    let step = widget.get("step").and_then(Value::as_f64).unwrap_or(1.0);
                    if step <= 0.0 {
                        return Err(format!("{id}: slider `{fid}` `step` must be > 0"));
                    }
                    let Some(def_v) = widget.get("default").and_then(Value::as_f64) else {
                        return Err(format!("{id}: slider `{fid}` requires numeric `default`"));
                    };
                    if def_v < min || def_v > max {
                        return Err(format!(
                            "{id}: slider `{fid}` default {def_v} outside [{min}, {max}]"
                        ));
                    }
                    FieldSpec::Slider { min, max }
                }
                "choice" => {
                    let Some(arr) = widget.get("choices").and_then(Value::as_array) else {
                        return Err(format!("{id}: choice `{fid}` requires `choices` array"));
                    };
                    let choices: BTreeSet<String> = arr
                        .iter()
                        .filter_map(Value::as_str)
                        .map(str::to_owned)
                        .collect();
                    if choices.is_empty() {
                        return Err(format!("{id}: choice `{fid}` `choices` must not be empty"));
                    }
                    let Some(def_s) = widget.get("default").and_then(Value::as_str) else {
                        return Err(format!("{id}: choice `{fid}` requires string `default`"));
                    };
                    if !choices.contains(def_s) {
                        return Err(format!(
                            "{id}: choice `{fid}` default `{def_s}` not in `choices`"
                        ));
                    }
                    FieldSpec::Choice { choices }
                }
                "toggle" => {
                    if !widget.get("default").is_some_and(Value::is_boolean) {
                        return Err(format!("{id}: toggle `{fid}` requires boolean `default`"));
                    }
                    FieldSpec::Toggle
                }
                other => {
                    return Err(format!(
                        "{id}: field `{fid}` has unsupported widget kind `{other}`"
                    ));
                }
            };
            if specs.insert(fid.to_owned(), spec).is_some() {
                return Err(format!("{id}: duplicate schema field `{fid}`"));
            }
        }
    }

    for bucket in ["presets", "profiles"] {
        let Some(map) = obj.get(bucket).and_then(Value::as_object) else {
            continue;
        };
        for (preset_name, preset_val) in map {
            let Some(p_obj) = preset_val.as_object() else {
                return Err(format!(
                    "{id}: `{bucket}.{preset_name}` must be a JSON object"
                ));
            };
            for (key, val) in p_obj {
                let Some(spec) = specs.get(key) else {
                    return Err(format!(
                        "{id}: `{bucket}.{preset_name}` sets unknown field `{key}`"
                    ));
                };
                match spec {
                    FieldSpec::Slider { min, max } => {
                        let Some(num) = val.as_f64() else {
                            return Err(format!(
                                "{id}: `{bucket}.{preset_name}.{key}` must be numeric"
                            ));
                        };
                        if num < *min || num > *max {
                            return Err(format!(
                                "{id}: `{bucket}.{preset_name}.{key}` value {num} outside [{min}, {max}]"
                            ));
                        }
                    }
                    FieldSpec::Choice { choices } => {
                        let Some(s) = val.as_str() else {
                            return Err(format!(
                                "{id}: `{bucket}.{preset_name}.{key}` must be a string"
                            ));
                        };
                        if !choices.contains(s) {
                            return Err(format!(
                                "{id}: `{bucket}.{preset_name}.{key}` value `{s}` not in allowed choices"
                            ));
                        }
                    }
                    FieldSpec::Toggle => {
                        if !val.is_boolean() {
                            return Err(format!(
                                "{id}: `{bucket}.{preset_name}.{key}` must be boolean"
                            ));
                        }
                    }
                }
            }
        }
    }

    Ok(())
}

/// The text a pull request writes for this document: the script itself, or its JSON, each ending in
/// one newline. The digests that one file holds of another are over these bytes.
fn committed_text(doc: &Value) -> Option<String> {
    let mut text = match doc.get("source").and_then(Value::as_str) {
        Some(source) => source.replace("\r\n", "\n"),
        None => serde_json::to_string_pretty(doc).ok()?,
    };
    if !text.ends_with('\n') {
        text.push('\n');
    }
    Some(text)
}

/// The text of the file beside this one: the copy that Publish stored, or the shipped one.
fn resolve_sibling_bytes(tacsim_store: Option<&TacsimStore>, sibling_path: &str) -> Option<String> {
    let shipped = shipped_docs()
        .into_iter()
        .find(|d| d.repo_path == sibling_path);
    // A stored copy equal to the shipped file changes nothing in a pull request.
    if let Some(stored) = tacsim_store.and_then(|store| store.studio_tables.get(sibling_path))
        && shipped.as_ref().and_then(shipped_value).as_ref() != Some(stored)
    {
        return committed_text(stored);
    }
    shipped.map(|d| d.bytes.to_owned())
}

/// Give each design that `table` names its cab, as the next build does with the file.
fn check_templates_apply(
    table: &BTreeMap<String, templates::CabTemplate>,
    store: &TacsimStore,
) -> Result<(), Vec<String>> {
    let mut designs = store
        .next_build_units()
        .map_err(|err| vec![err.to_string()])?;
    let mut refusals = Vec::new();
    for (template, cab) in table {
        for design in &cab.applies {
            let Some(spec) = designs.get_mut(design) else {
                refusals.push(format!(
                    "`{template}` was not compared with `{design}`, because the server has no such design: publish its unit pack first"
                ));
                continue;
            };
            if let Err(err) = templates::apply(table, design, spec) {
                refusals.push(err.to_string());
            }
        }
    }
    if refusals.is_empty() {
        Ok(())
    } else {
        Err(refusals)
    }
}

/// The doctrines whose script the server stores when it starts. An actor of the space cast with any other
/// one does not sail.
fn doctrines_stored_at_boot() -> Vec<&'static str> {
    let stored = crate::minds::content::shipped_space_sources();
    shipped_docs()
        .into_iter()
        .filter(|doc| doc.bytes == crate::minds::STANDARD_RHAI || stored.contains(&doc.bytes))
        .filter_map(|doc| doc.repo_path.strip_prefix("minds/")?.strip_suffix(".rhai"))
        .collect()
}

fn not_compared(id: &str, pin: &str, sibling_path: &str) -> String {
    format!(
        "{id}: `{pin}` was not compared, because the server has no `{sibling_path}`: publish that file first"
    )
}

fn validate_doctrine_manifest(
    ctx: &Ctx<'_>,
    id: &str,
    repo_path: &str,
    content: &Value,
) -> Result<(), String> {
    let Some(obj) = content.as_object() else {
        return Err(format!("{id}: doctrine manifest must be a JSON object"));
    };
    if obj
        .get("name")
        .and_then(Value::as_str)
        .is_none_or(|s| s.trim().is_empty())
    {
        return Err(format!("{id}: `name` must be a non-empty string"));
    }
    let class_str = obj
        .get("declared_class")
        .or_else(|| obj.get("core"))
        .and_then(Value::as_str)
        .unwrap_or("");
    if !matches!(class_str, "I" | "II" | "III") {
        return Err(format!(
            "{id}: `declared_class` or `core` must be `I`, `II`, or `III`"
        ));
    }
    let ops = obj
        .get("ops_ceiling")
        .and_then(Value::as_u64)
        .or_else(|| {
            obj.get("limits")
                .and_then(|l| l.get("ops"))
                .and_then(Value::as_u64)
        })
        .unwrap_or(0);
    if ops == 0 {
        return Err(format!("{id}: `ops_ceiling` or `limits.ops` must be > 0"));
    }
    let sha = obj
        .get("source_sha256")
        .and_then(Value::as_str)
        .unwrap_or("");
    if sha.len() != 64 || !sha.bytes().all(|b| matches!(b, b'0'..=b'9' | b'a'..=b'f')) {
        return Err(format!(
            "{id}: `source_sha256` must be 64 lowercase hex characters"
        ));
    }
    if obj
        .get("functions")
        .and_then(Value::as_array)
        .is_none_or(Vec::is_empty)
    {
        return Err(format!("{id}: `functions` must be a non-empty array"));
    }

    // B-77: cross-check pinned sibling digests and byte counts against the actual
    // sibling `.rhai` and `.envelope.json` documents (matching `launch::content`).
    let store = ctx.w.module_state::<TacsimStore>();
    if let Some(stem) = repo_path.strip_suffix(".manifest.json") {
        let is_house_recipe = repo_path.starts_with("minds/house/");
        let rhai_path = format!("{stem}.rhai");
        if let Some(rhai_bytes) = resolve_sibling_bytes(store, &rhai_path) {
            let actual_sha = mush_roll::source_digest(&rhai_bytes).to_hex();
            if sha != actual_sha {
                return Err(format!(
                    "{id}: `source_sha256` ({sha}) does not match sibling `{rhai_path}` ({actual_sha}). \
                     If the script is edited, publish it first"
                ));
            }
            let actual_len = u64::try_from(rhai_bytes.len()).unwrap_or(u64::MAX);
            match obj.get("source_bytes").and_then(Value::as_u64) {
                Some(expected_len) if expected_len != actual_len => {
                    return Err(format!(
                        "{id}: `source_bytes` ({expected_len}) does not match sibling `{rhai_path}` ({actual_len} bytes)"
                    ));
                }
                None if is_house_recipe => {
                    return Err(format!(
                        "{id}: house launch recipe manifest requires `source_bytes`, which is {actual_len}"
                    ));
                }
                _ => {}
            }
        } else {
            return Err(not_compared(id, "source_sha256", &rhai_path));
        }
        if is_house_recipe && obj.get("content_version").and_then(Value::as_u64) != Some(3) {
            return Err(format!(
                "{id}: house launch recipe manifest requires `content_version: 3`"
            ));
        }
        if let Some(env_sha) = obj.get("envelope_sha256").and_then(Value::as_str) {
            if env_sha.len() != 64
                || !env_sha
                    .bytes()
                    .all(|b| matches!(b, b'0'..=b'9' | b'a'..=b'f'))
            {
                return Err(format!(
                    "{id}: `envelope_sha256` must be 64 lowercase hex characters"
                ));
            }
            let env_path = format!("{stem}.envelope.json");
            if let Some(env_bytes) = resolve_sibling_bytes(store, &env_path) {
                let actual_env_sha = mush_roll::source_digest(&env_bytes).to_hex();
                if env_sha != actual_env_sha {
                    return Err(format!(
                        "{id}: `envelope_sha256` ({env_sha}) does not match sibling `{env_path}` ({actual_env_sha}). \
                         If the envelope is edited, publish it first"
                    ));
                }
            } else {
                return Err(not_compared(id, "envelope_sha256", &env_path));
            }
        } else if is_house_recipe {
            return Err(format!(
                "{id}: house launch recipe manifest requires `envelope_sha256`"
            ));
        }
    }
    Ok(())
}

fn try_validate_encounter_table(
    ctx: &Ctx<'_>,
    id: &str,
    repo_path: &str,
    content: &Value,
    encoded: &str,
) -> Option<Result<CheckedDocument, Vec<String>>> {
    use sha2::{Digest as _, Sha256};
    let digest_hex = || -> String {
        let bytes: [u8; 32] = Sha256::digest(encoded.as_bytes()).into();
        bytes.iter().map(|b| format!("{b:02x}")).collect()
    };
    if id == "field/raiders.json" || repo_path == "field/raiders.json" {
        return Some(
            crate::field::raiders::parse(encoded)
                .map_err(|e| vec![e])
                .map(|_| CheckedDocument {
                    pack: None,
                    signed_doc: content.clone(),
                    digest: Some(digest_hex()),
                    cascade: Vec::new(),
                }),
        );
    }
    if id == "space/picket_cast.json" || repo_path == "space/picket_cast.json" {
        let book: crate::space::picket::PicketCastBook = match serde_json::from_str(encoded) {
            Ok(b) => b,
            Err(e) => return Some(Err(vec![format!("{id}: {e}")])),
        };
        let store = ctx.w.module_state::<TacsimStore>();
        let check_doctrine = |actor: &str,
                              doctrine: &str,
                              sha: &str,
                              ok_hex: bool|
         -> Result<(), String> {
            if !ok_hex {
                return Err(format!(
                    "{id}: `{actor}.doctrine_sha256` must be 64 lowercase hex characters"
                ));
            }
            let rhai_path = format!("minds/{doctrine}.rhai");
            let stored = doctrines_stored_at_boot();
            let src = stored
                .contains(&doctrine)
                .then(|| resolve_sibling_bytes(store, &rhai_path))
                .flatten();
            let Some(src) = src else {
                return Err(format!(
                    "{id}: `{actor}.doctrine` is `{doctrine}`, and the server does not store `{rhai_path}` when it starts, so the {actor} would not sail. Use one of: {}. To use another script, first add it to `shipped_space_sources` in `crates/tacsim/src/minds/content.rs`",
                    stored.join(", ")
                ));
            };
            let bytes: [u8; 32] = Sha256::digest(src.as_bytes()).into();
            let actual: String = bytes.iter().map(|b| format!("{b:02x}")).collect();
            if sha != actual {
                return Err(format!(
                    "{id}: `{actor}.doctrine_sha256` ({sha}) does not match `{rhai_path}` ({actual})"
                ));
            }
            Ok(())
        };
        for (actor, entry) in [
            ("corvette", &book.corvette),
            ("raider", &book.raider),
            ("interdictor", &book.interdictor),
        ] {
            if let Err(err) = check_doctrine(
                actor,
                &entry.doctrine,
                &entry.doctrine_sha256,
                entry.doctrine_digest().is_some(),
            ) {
                return Some(Err(vec![err]));
            }
        }
        if let Err(err) = check_doctrine(
            "drone",
            &book.drone.doctrine,
            &book.drone.doctrine_sha256,
            book.drone.doctrine_digest().is_some(),
        ) {
            return Some(Err(vec![err]));
        }
        return Some(Ok(CheckedDocument {
            pack: None,
            signed_doc: content.clone(),
            digest: Some(digest_hex()),
            cascade: Vec::new(),
        }));
    }
    if id == "proving/scenarios.json" || repo_path == "proving/scenarios.json" {
        return Some(
            crate::minds::bulk::scenarios::validate_scenarios_json(encoded)
                .map_err(|e| vec![e])
                .map(|()| CheckedDocument {
                    pack: None,
                    signed_doc: content.clone(),
                    digest: Some(digest_hex()),
                    cascade: Vec::new(),
                }),
        );
    }
    if id == "proving/conduct.json" || repo_path == "proving/conduct.json" {
        return Some(
            crate::minds::registry::conduct::manifest::validate_conduct_json(encoded)
                .map_err(|e| vec![e])
                .map(|()| CheckedDocument {
                    pack: None,
                    signed_doc: content.clone(),
                    digest: Some(digest_hex()),
                    cascade: Vec::new(),
                }),
        );
    }
    if id == "relays/service-v1.json" || repo_path == "relays/service-v1.json" {
        return Some(
            crate::relay_service::validate_json(encoded)
                .map_err(|e| vec![e])
                .map(|()| CheckedDocument {
                    pack: None,
                    signed_doc: content.clone(),
                    digest: Some(digest_hex()),
                    cascade: Vec::new(),
                }),
        );
    }
    None
}

/// Run one validator, and answer a panic inside it as a refusal. The release build traps arithmetic
/// overflow and unwinds, so without this one odd number in a staff document stops the world.
fn guarded<T>(
    id: &str,
    validator: impl FnOnce() -> Result<T, Vec<String>>,
) -> Result<T, Vec<String>> {
    // A validator only reads the world, so a caught panic leaves nothing half written.
    std::panic::catch_unwind(std::panic::AssertUnwindSafe(validator)).unwrap_or_else(|_| {
        Err(vec![format!(
            "{id}: the validator failed on a value in this document; look for a number far out of range"
        )])
    })
}

/// The venue words of the loaded ports (`ceres`), which a crew offer and a passenger name, and not
/// the ports' entry ids (`ceres_port`). A world with no lane pack answers from the shipped one.
fn port_venues(ctx: &Ctx<'_>) -> BTreeSet<String> {
    let loaded: BTreeSet<String> = crate::port::market::ports(ctx.w)
        .iter()
        .map(|(_, def, _)| def.venue.to_string())
        .collect();
    if !loaded.is_empty() {
        return loaded;
    }
    crate::pack::load_pack(LANE_JSON)
        .map(|lane| {
            lane.entries()
                .values()
                .filter_map(|entry| match entry {
                    crate::pack::PackEntry::Port(def) => Some(def.venue.to_string()),
                    _ => None,
                })
                .collect()
        })
        .unwrap_or_default()
}

/// Core validation + signing logic shared by `Check` and `Publish`.
fn validate_and_sign(
    ctx: &Ctx<'_>,
    id: &str,
    content: Value,
    live_check: bool,
) -> Result<CheckedDocument, Vec<String>> {
    guarded(id, || validate_document(ctx, id, content, live_check))
}

fn validate_document(
    ctx: &Ctx<'_>,
    id: &str,
    mut content: Value,
    live_check: bool,
) -> Result<CheckedDocument, Vec<String>> {
    if let Err(detail) = check_studio_id(id) {
        return Err(vec![detail.to_string()]);
    }
    let repo_path = infer_repo_path(id);

    // 1. Standalone tables (`market/goods.json`, `resources.json`, `tools/*.json`)
    if content.get("manifest").is_none() {
        let encoded = serde_json::to_string_pretty(&content).map_err(|e| vec![e.to_string()])?;
        if id == "market/goods.json" || repo_path == "market/goods.json" {
            let table =
                GoodsTable::load("goods.json", &encoded).map_err(|e| vec![e.to_string()])?;
            if let Some(store) = ctx.w.module_state::<TacsimStore>() {
                store.validate_goods_table(&table).map_err(|e| vec![e])?;
            }
            let digest = goods_digest(&encoded)
                .map_err(|e| vec![e.to_string()])?
                .to_hex();
            return Ok(CheckedDocument {
                pack: None,
                signed_doc: content,
                digest: Some(digest),
                cascade: Vec::new(),
            });
        }
        if id == "market/workshop_tariff.json" || repo_path == "market/workshop_tariff.json" {
            WorkshopTariffDoc::load("workshop_tariff.json", &encoded)
                .map_err(|e| vec![e.to_string()])?;
            let digest = workshop_tariff_digest(&encoded)
                .map_err(|e| vec![e.to_string()])?
                .to_hex();
            return Ok(CheckedDocument {
                pack: None,
                signed_doc: content,
                digest: Some(digest),
                cascade: Vec::new(),
            });
        }
        if id == "industry/cab_templates.json" || repo_path == "industry/cab_templates.json" {
            let table = parse_templates(&encoded).map_err(|e| vec![e.to_string()])?;
            if let Some(store) = ctx.w.module_state::<TacsimStore>() {
                check_templates_apply(&table, store)?;
            }
            let digest = cab_templates_digest(&encoded)
                .map_err(|e| vec![e.to_string()])?
                .to_hex();
            return Ok(CheckedDocument {
                pack: None,
                signed_doc: content,
                digest: Some(digest),
                cascade: Vec::new(),
            });
        }
        if id == "resources.json" || repo_path == "resources.json" {
            ResourceTable::load("resources.json", &encoded).map_err(|e| vec![e.to_string()])?;
            return Ok(CheckedDocument {
                pack: None,
                signed_doc: content,
                digest: None,
                cascade: Vec::new(),
            });
        }
        if id.starts_with("tools/") || repo_path.starts_with("tools/") {
            ToolDef::load(&repo_path, &encoded).map_err(|e| vec![e.to_string()])?;
            let digest = tool_digest(&encoded)
                .map_err(|e| vec![e.to_string()])?
                .to_hex();
            return Ok(CheckedDocument {
                pack: None,
                signed_doc: content,
                digest: Some(digest),
                cascade: Vec::new(),
            });
        }
        if id.starts_with("minds/") || repo_path.starts_with("minds/") {
            use sha2::{Digest as _, Sha256};
            if repo_path.ends_with(".rhai") {
                let source = content
                    .as_str()
                    .or_else(|| content.get("source").and_then(Value::as_str))
                    .ok_or_else(|| {
                        vec![format!(
                            "{id}: mind script document must provide `source` text"
                        )]
                    })?
                    .to_owned();
                let committed = committed_text(&json!({ "source": source })).unwrap_or_default();
                let digest_bytes: [u8; 32] = Sha256::digest(committed.as_bytes()).into();
                let sha256: String = digest_bytes.iter().map(|b| format!("{b:02x}")).collect();
                crate::minds::standard_sandbox()
                    .compile(
                        &source,
                        mush_mind::Digest(digest_bytes),
                        crate::minds::MIND_ABI,
                    )
                    .map_err(|e| vec![format!("{id}: Rhai compile error: {e}")])?;
                let signed_doc = json!({
                    "kind": "mind_script",
                    "repo_path": repo_path,
                    "sha256": sha256,
                    "source": source,
                });
                return Ok(CheckedDocument {
                    pack: None,
                    signed_doc,
                    digest: Some(sha256),
                    cascade: Vec::new(),
                });
            }
            if repo_path.ends_with(".envelope.json") {
                validate_mind_envelope(id, &content).map_err(|e| vec![e])?;
                let committed = committed_text(&content).unwrap_or_default();
                let digest_bytes: [u8; 32] = Sha256::digest(committed.as_bytes()).into();
                let sha256: String = digest_bytes.iter().map(|b| format!("{b:02x}")).collect();
                return Ok(CheckedDocument {
                    pack: None,
                    signed_doc: content,
                    digest: Some(sha256),
                    cascade: Vec::new(),
                });
            }
            if repo_path.ends_with(".manifest.json") {
                validate_doctrine_manifest(ctx, id, &repo_path, &content).map_err(|e| vec![e])?;
                let digest_bytes: [u8; 32] = Sha256::digest(encoded.as_bytes()).into();
                let sha256: String = digest_bytes.iter().map(|b| format!("{b:02x}")).collect();
                return Ok(CheckedDocument {
                    pack: None,
                    signed_doc: content,
                    digest: Some(sha256),
                    cascade: Vec::new(),
                });
            }
            if repo_path.ends_with(".json") {
                let _manifest: crate::minds::MindManifest = serde_json::from_value(content.clone())
                    .map_err(|e| vec![format!("{id}: invalid MindManifest: {e}")])?;
                let digest_bytes: [u8; 32] = Sha256::digest(encoded.as_bytes()).into();
                let sha256: String = digest_bytes.iter().map(|b| format!("{b:02x}")).collect();
                return Ok(CheckedDocument {
                    pack: None,
                    signed_doc: content,
                    digest: Some(sha256),
                    cascade: Vec::new(),
                });
            }
        }
        if let Some(res) = try_validate_encounter_table(ctx, id, &repo_path, &content, &encoded) {
            return res;
        }
        if id.starts_with("crates/mush-pixel/looks/")
            || repo_path.starts_with("crates/mush-pixel/looks/")
        {
            use sha2::{Digest as _, Sha256};
            let parsed_look =
                mush_pixel::look::Look::parse(&encoded).map_err(|e| vec![format!("{id}: {e}")])?;
            if let Some(ref model_id) = parsed_look.model
                && mush_pixel::model::entry(model_id).is_none()
            {
                return Err(vec![format!(
                    "{id}: unknown baked model `{model_id}` (not listed in mush-pixel/models/index.json)"
                )]);
            }
            let digest_bytes: [u8; 32] = Sha256::digest(encoded.as_bytes()).into();
            let sha256: String = digest_bytes.iter().map(|b| format!("{b:02x}")).collect();
            return Ok(CheckedDocument {
                pack: None,
                signed_doc: content,
                digest: Some(sha256),
                cascade: Vec::new(),
            });
        }
        return Err(vec![format!(
            "{id}: document has no `manifest` and is not a recognized standalone table"
        )]);
    }

    // 2. Signed Pack (`mush_content::Pack` / `crate::pack::RulesPack`)
    reconcile_requires(ctx, &mut content);

    // Set a placeholder 64-hex digest so `mush_content::Pack` can parse and compute its canonical digest
    if let Some(manifest) = content.get_mut("manifest").and_then(Value::as_object_mut) {
        manifest.insert("digest".to_string(), Value::String("0".repeat(64)));
    }
    let unsigned_pack: mush_content::Pack =
        serde_json::from_value(content.clone()).map_err(|e| vec![e.to_string()])?;
    let digest = unsigned_pack
        .computed_digest()
        .map_err(|e| vec![e.to_string()])?;
    let digest_hex = digest.to_hex();
    if let Some(manifest) = content.get_mut("manifest").and_then(Value::as_object_mut) {
        manifest.insert("digest".to_string(), Value::String(digest_hex.clone()));
    }
    let signed_bytes = serde_json::to_string_pretty(&content).map_err(|e| vec![e.to_string()])?;
    let pack = mush_content::load_pack(&signed_bytes).map_err(|e| vec![e.to_string()])?;

    let mut refusals = Vec::new();
    // One version has one text (doc 31 D-31-8): once the file ships, a boot loads the file and leaves
    // out a registry copy that differs.
    let published = ctx.w.module_state::<TacsimStore>().and_then(|store| {
        store.designs().find(|design| {
            design.version == pack.manifest().version()
                && pack.entries().keys().any(|id| id.as_str() == design.id)
        })
    });
    if let Some(design) = published
        && design.pack["manifest"]["digest"].as_str() != Some(&digest_hex)
    {
        refusals.push(format!(
            "{}@{} is published in this world and this text differs from it; a published version never \
             changes, so raise the design's version",
            design.id, design.version
        ));
    }
    let venues = port_venues(ctx);

    // Entry-level offline checks
    for (entry_id, entry) in pack.entries() {
        match entry.kind().as_str() {
            "npc" | "lore" => {
                if let Err(err) = mush_npc::content::validate_entry(entry_id, entry) {
                    refusals.push(err);
                }
            }
            "arena" => {
                if let Err(err) = validate_arena_entry(entry_id.as_str(), entry.def()) {
                    refusals.push(err);
                }
            }
            "crew_offer" | "passenger" => {
                let def = entry.def();
                let named = [
                    def.get("terms").and_then(|terms| terms.get("port")),
                    def.get("origin"),
                    def.get("destination"),
                ];
                for venue in named.into_iter().flatten().filter_map(Value::as_str) {
                    if !venues.contains(venue) {
                        refusals.push(format!(
                            "{entry_id}: no port has the venue `{venue}`; the venues are {}",
                            venues.iter().cloned().collect::<Vec<_>>().join(", ")
                        ));
                    }
                }
            }
            _ => {}
        }
    }

    // If this is a `rules_definition` pack or contains owned tacsim entry kinds, validate via `crate::pack::load_pack`
    let has_owned_kind = pack
        .entries()
        .values()
        .any(|e| crate::pack::OWNED_KINDS.contains(&e.kind().as_str()));
    if pack.manifest().kind() == PackKind::RulesDefinition || has_owned_kind {
        match crate::pack::load_pack(&signed_bytes) {
            Ok(rules_pack) => {
                if pack.manifest().id().as_str() == crate::sky::OUTER_BODIES_PACK {
                    if let Err(err) = crate::sky::outer_catalog_from_pack(&rules_pack) {
                        refusals.push(err);
                    }
                } else if pack.manifest().id().as_str() == crate::hardware::PACK {
                    // P2-TSW-44: validate governed hardware pack schema/recipes before publish.
                    if let Err(err) = crate::hardware::PublishedHardware::from_source(&signed_bytes)
                    {
                        refusals.push(err.to_string());
                    }
                } else if pack.manifest().kind() == PackKind::RulesDefinition
                    || rules_pack.holds_catalog_kinds()
                {
                    let incoming = LoadedPack {
                        source: repo_path.clone(),
                        pack: rules_pack.clone(),
                    };
                    if let Some(store) = ctx.w.module_state::<TacsimStore>() {
                        if let Err(err) = store.check_studio_pack(&incoming) {
                            refusals.push(err.to_string());
                        }
                    } else {
                        let mut by_id: BTreeMap<CanonicalId, LoadedPack> = BTreeMap::new();
                        for src in fielded_sources() {
                            if let Ok(p) = crate::pack::load_pack(&src.bytes) {
                                by_id.insert(
                                    p.manifest().id().clone(),
                                    LoadedPack {
                                        source: src.name,
                                        pack: p,
                                    },
                                );
                            }
                        }
                        by_id.insert(incoming.pack.manifest().id().clone(), incoming);
                        let merged: Vec<LoadedPack> = by_id.into_values().collect();
                        if let Err(err) = Catalog::build(&merged, crate::NS) {
                            refusals.push(err.to_string());
                        }
                    }
                }
            }
            Err(err) => refusals.push(err.to_string()),
        }
    }

    // Live world checks when requested and world has ContentState: the validator that
    // `@atlas/pack apply` runs first, then the appliers' own.
    if live_check
        && matches!(
            pack.manifest().kind(),
            PackKind::CampaignSeed | PackKind::Neighborhood | PackKind::Region | PackKind::Site
        )
        && let Some(content_state) = ctx.w.module_state::<mush_content::ContentState>()
    {
        let live = live_form(ctx, &pack).map_err(|err| vec![err.to_string()])?;
        if let Some(atlas) = ctx.w.module_state::<mush_atlas::AtlasState>() {
            let faults = |pack: &mush_content::Pack| -> Vec<String> {
                let cx = mush_atlas::validate::ValidateContext::for_pack(
                    ctx.w,
                    atlas,
                    content_state,
                    pack,
                );
                mush_atlas::validate::validate(pack, &cx)
                    .iter()
                    .filter(|finding| finding.blocks())
                    .map(mush_atlas::validate::Finding::line)
                    .collect()
            };
            // The boot applies what ships without this validator, and three relay compounds have
            // rooms that no public way reaches. Only a fault that this document adds is refused.
            let held = atlas
                .shelf
                .get(pack.manifest().id())
                .map_or_else(Vec::new, faults);
            refusals.extend(
                faults(&live)
                    .into_iter()
                    .filter(|line| !held.contains(line)),
            );
        }
        if let Err(err) = mush_content::check_pack(ctx, &live) {
            refusals.push(err.to_string());
        }
    }

    if !refusals.is_empty() {
        return Err(refusals);
    }

    let cascade = compute_cascade(&pack);
    Ok(CheckedDocument {
        pack: Some(pack),
        signed_doc: content,
        digest: Some(digest_hex),
        cascade,
    })
}

/// Automatically ensure `manifest.requires` includes any `room_pack` or `npc_pack`
/// referenced by `entries`, and that no pin is older than what the repository holds. A newer pin is
/// the author's own: it may name a pack that is staged and not published yet.
///
/// A design has the list that the registry's own check gives it (`crate::design::requires_of`), in that
/// order, because the pack's digest covers it and both copies must have one digest (doc 31 D-31-8).
fn reconcile_requires(ctx: &Ctx<'_>, content: &mut Value) {
    let mut needed: BTreeSet<String> = BTreeSet::new();
    let self_id = content
        .get("manifest")
        .and_then(|m| m.get("id"))
        .and_then(Value::as_str)
        .unwrap_or_default()
        .to_string();

    if let Some(entries) = content.get("entries").and_then(Value::as_object) {
        for entry in entries.values() {
            let Some(def) = entry.get("def") else {
                continue;
            };
            for field in ["room_pack", "npc_pack", "turn_in_npc_pack"] {
                if let Some(dep) = def.get(field).and_then(Value::as_str)
                    && !dep.is_empty()
                    && dep != self_id
                {
                    needed.insert(dep.to_string());
                }
            }
            if let Some(prereq) = def.get("prerequisite").and_then(Value::as_object) {
                let prereq_quest = prereq
                    .get("completed")
                    .and_then(Value::as_object)
                    .and_then(|c| c.get("quest"))
                    .and_then(Value::as_str)
                    .or_else(|| prereq.get("quest").and_then(Value::as_str));
                if let Some(q) = prereq_quest
                    && let Some((dep_pack, _)) = q.split_once('/')
                    && !dep_pack.is_empty()
                    && dep_pack != self_id
                {
                    needed.insert(dep_pack.to_string());
                }
            }
            if let Some(cps) = def.get("checkpoints").and_then(Value::as_array) {
                for cp in cps {
                    if let Some(rp) = cp.get("room_pack").and_then(Value::as_str)
                        && !rp.is_empty()
                        && rp != self_id
                    {
                        needed.insert(rp.to_string());
                    }
                    if let Some(obj) = cp.get("objective").and_then(Value::as_object)
                        && let Some(np) = obj.get("npc_pack").and_then(Value::as_str)
                        && !np.is_empty()
                        && np != self_id
                    {
                        needed.insert(np.to_string());
                    }
                }
            }
            if matches!(
                entry.get("kind").and_then(Value::as_str),
                Some("unit" | "weapon" | "space_fit")
            ) {
                for (dep_pack, _) in crate::design::requires_of(def) {
                    if !dep_pack.is_empty() && dep_pack != self_id {
                        needed.insert(dep_pack);
                    }
                }
            }
        }
    }

    let design = content["entries"].as_object().and_then(|entries| {
        let (_, unit) = entries
            .iter()
            .find(|(id, _)| id.starts_with(crate::design::DESIGN_UNIT_PREFIX))?;
        Some(crate::design::requires_of(&unit["def"]))
    });

    let content_state = ctx.w.module_state::<mush_content::ContentState>();
    let Some(manifest) = content.get_mut("manifest").and_then(Value::as_object_mut) else {
        return;
    };
    if needed.is_empty() && !manifest.contains_key("requires") {
        return;
    }
    let req_arr = manifest
        .entry("requires")
        .or_insert_with(|| Value::Array(Vec::new()));
    let Some(reqs) = req_arr.as_array_mut() else {
        return;
    };

    for pin in reqs.iter_mut().filter_map(Value::as_object_mut) {
        let (Some(id), Some(version)) = (
            pin.get("id").and_then(Value::as_str),
            pin.get("version").and_then(Value::as_u64),
        ) else {
            continue;
        };
        needed.remove(id);
        let held = repository_version(content_state, id).unwrap_or(1);
        if version < u64::from(held) {
            pin.insert("version".to_owned(), json!(held));
        }
    }

    for dep_id in needed {
        let version = repository_version(content_state, &dep_id).unwrap_or(1);
        reqs.push(json!({
            "id": dep_id,
            "version": version,
        }));
    }
    if let Some(order) = design {
        let place = |pin: &Value| order.iter().position(|(id, _)| pin["id"] == id.as_str());
        reqs.retain(|pin| place(pin).is_some());
        reqs.sort_by_key(place);
    }
}

/// The version and the digest of a pack in the repository that this server was built from.
fn shipped_text(pack_id: &str) -> Option<(u32, &'static str)> {
    static SHIPPED: LazyLock<BTreeMap<String, (u32, String)>> = LazyLock::new(|| {
        // The studio lists the arenas' grounds from the live shelf only.
        let grounds = [
            crate::definitions::content::PROVING_GROUND_ATLAS_JSON,
            crate::definitions::content::WINTER_VALLEY_ATLAS_JSON,
            crate::definitions::content::MARS_CANYON_ATLAS_JSON,
        ];
        shipped_docs()
            .into_iter()
            .map(|spec| spec.bytes)
            .chain(grounds)
            .filter_map(|bytes| {
                let doc: Value = serde_json::from_str(bytes).ok()?;
                let manifest = doc.get("manifest")?;
                let id = manifest.get("id")?.as_str()?.to_owned();
                let version = u32::try_from(manifest.get("version")?.as_u64()?).ok()?;
                let digest = manifest.get("digest")?.as_str()?.to_owned();
                Some((id, (version, digest)))
            })
            .collect()
    });
    let (version, digest) = SHIPPED.get(pack_id)?;
    Some((*version, digest))
}

/// The version that the repository holds of a pack, or else the version of a pack that only this
/// world has. A trial of a shipped pack does not count: its version is in no file.
fn repository_version(
    content_state: Option<&mush_content::ContentState>,
    pack_id: &str,
) -> Option<u32> {
    let shipped = shipped_text(pack_id).map(|(version, _)| version);
    shipped.or_else(|| {
        content_state?
            .latches
            .applied(&CanonicalId::new(pack_id).ok()?)
            .filter(|latch| !latch.is_retired())
            .map(mush_content::Applied::version)
    })
}

/// Every shipped pack that must change with `pack`'s new version: those that pin it at another
/// version (e.g. `lane` -> `luna_ceres`), those that pin one of these, and so on. Raising a
/// dependent makes the pins of its own dependents wrong, so one level alone would leave a set that
/// does not load. Each pack is raised once and carries all its new pins.
fn compute_cascade(pack: &mush_content::Pack) -> Vec<Value> {
    struct Dependent {
        id: &'static str,
        repo_path: &'static str,
        baseline: Value,
        doc: Value,
        raised: bool,
    }
    let target_id = pack.manifest().id().as_str();
    let mut dependents: Vec<Dependent> = shipped_docs()
        .into_iter()
        .filter(|spec| spec.id != target_id)
        .filter_map(|spec| {
            let doc = serde_json::from_str::<Value>(spec.bytes).ok()?;
            doc.get("manifest")?.get("requires")?.as_array()?;
            Some(Dependent {
                id: spec.id,
                repo_path: spec.repo_path,
                baseline: doc.clone(),
                doc,
                raised: false,
            })
        })
        .collect();

    let mut versions: BTreeMap<String, u64> = BTreeMap::new();
    versions.insert(target_id.to_owned(), u64::from(pack.manifest().version()));
    let mut changed = true;
    while changed {
        changed = false;
        for dep in &mut dependents {
            let Some(manifest) = dep.doc.get_mut("manifest").and_then(Value::as_object_mut) else {
                continue;
            };
            let Some(reqs) = manifest.get_mut("requires").and_then(Value::as_array_mut) else {
                continue;
            };
            let mut repinned = false;
            for req in reqs.iter_mut().filter_map(Value::as_object_mut) {
                let new_version = req
                    .get("id")
                    .and_then(Value::as_str)
                    .and_then(|id| versions.get(id))
                    .copied();
                let pinned = req.get("version").and_then(Value::as_u64);
                if let (Some(new_version), Some(pinned)) = (new_version, pinned)
                    && new_version != pinned
                {
                    req.insert("version".to_owned(), json!(new_version));
                    repinned = true;
                }
            }
            if repinned && !dep.raised {
                dep.raised = true;
                changed = true;
                let next = manifest
                    .get("version")
                    .and_then(Value::as_u64)
                    .unwrap_or(1)
                    .saturating_add(1);
                manifest.insert("version".to_owned(), json!(next));
                versions.entry(dep.id.to_owned()).or_insert(next);
            }
        }
    }

    let mut cascade = Vec::new();
    for mut dep in dependents.into_iter().filter(|dep| dep.raised) {
        if let Some(manifest) = dep.doc.get_mut("manifest").and_then(Value::as_object_mut) {
            manifest.insert("digest".to_owned(), Value::String("0".repeat(64)));
        }
        if let Ok(unsigned) = serde_json::from_value::<mush_content::Pack>(dep.doc.clone())
            && let Ok(digest) = unsigned.computed_digest()
        {
            let hex = digest.to_hex();
            if let Some(manifest) = dep.doc.get_mut("manifest").and_then(Value::as_object_mut) {
                manifest.insert("digest".to_owned(), Value::String(hex.clone()));
            }
            cascade.push(json!({
                "id": dep.id,
                "repo_path": dep.repo_path,
                "version": unsigned.manifest().version(),
                "digest": hex,
                "pack": dep.doc,
                "baseline": dep.baseline,
            }));
        }
    }
    cascade
}

fn check_document(ctx: &Ctx<'_>, id: &str, content: Value, live_check: bool) -> InvokeResult {
    let repo_path = repo_path_of(id, &content);
    let checked = validate_and_sign(ctx, id, content, live_check)
        .and_then(|checked| above_the_trial(ctx, id, checked, live_check));
    match checked {
        Ok(CheckedDocument {
            signed_doc,
            digest,
            cascade,
            ..
        }) => InvokeResult::ContentStudio(ContentStudioResponse::Checked {
            id: id.to_string(),
            repo_path,
            refusals: Vec::new(),
            pack: Some(signed_doc),
            digest,
            cascade,
        }),
        Err(refusals) => InvokeResult::ContentStudio(ContentStudioResponse::Checked {
            id: id.to_string(),
            repo_path,
            refusals,
            pack: None,
            digest: None,
            cascade: Vec::new(),
        }),
    }
}

/// Changed text moves above a trial. The author would otherwise commit it under a version that is not
/// newer than the world's, and the world would never take it. After a restart the studio opens the
/// shipped text, so changed text may also be at a version below the trial's.
fn above_the_trial(
    ctx: &Ctx<'_>,
    id: &str,
    checked: CheckedDocument,
    live_check: bool,
) -> Result<CheckedDocument, Vec<String>> {
    let Some(pack) = &checked.pack else {
        return Ok(checked);
    };
    let manifest = pack.manifest();
    let live = live_form(ctx, pack).map_err(|err| vec![err.to_string()])?;
    let raised = live.manifest().version();
    // The live form is one above what the world holds. Where that is what ships, there is no trial.
    let stays = shipped_text(manifest.id().as_str()).is_some_and(|(version, digest)| {
        raised <= version.saturating_add(1) || digest == manifest.digest().to_hex()
    });
    if raised == manifest.version() || stays {
        return Ok(checked);
    }
    validate_and_sign(ctx, id, at_version(checked.signed_doc, raised), live_check)
}

fn at_version(mut doc: Value, version: u32) -> Value {
    if let Some(manifest) = doc.get_mut("manifest").and_then(Value::as_object_mut) {
        manifest.insert("version".to_owned(), json!(version));
    }
    doc
}

// The four outcomes of a publish (doc 53, Q-53-22). A summary opens with one of them.
const APPLIED: &str = "Applied to the world";
const LIVE_UNTIL_RESTART: &str = "Live until restart";
const STORED_FOR_BUILD: &str = "Stored for the next build";
const REFUSED: &str = "Refused: the game cannot load this document, and nothing was published.";

fn published(
    id: &str,
    version: u32,
    refusals: Vec<String>,
    summary: String,
    pack: Option<Value>,
) -> InvokeResult {
    InvokeResult::ContentStudio(ContentStudioResponse::Published {
        id: id.to_string(),
        version,
        refusals,
        summary,
        pack,
    })
}

fn publish_refused(id: &str, refusals: Vec<String>) -> InvokeResult {
    published(id, 0, refusals, REFUSED.to_owned(), None)
}

fn publish_document(
    ctx: &mut Ctx<'_>,
    id: &str,
    content: Value,
    relocate_npcs: &[String],
) -> InvokeResult {
    let checked = match validate_and_sign(ctx, id, content, true) {
        Ok(checked) => checked,
        Err(refusals) => return publish_refused(id, refusals),
    };
    let Some(pack) = &checked.pack else {
        return publish_table(ctx, id, checked.signed_doc);
    };
    if pack.manifest().kind() == PackKind::RulesDefinition {
        return publish_rules_pack(ctx, checked);
    }
    let live = match live_form(ctx, pack) {
        Ok(live) => live,
        Err(err) => return publish_refused(id, vec![err.to_string()]),
    };
    let version = live.manifest().version();
    if version == pack.manifest().version() {
        return publish_world_pack(ctx, checked, &live, "", relocate_npcs);
    }
    match validate_and_sign(ctx, id, at_version(checked.signed_doc, version), true) {
        Ok(checked) => publish_world_pack(
            ctx,
            checked,
            &live,
            " The version was raised, so check the document again before you commit it.",
            relocate_npcs,
        ),
        Err(refusals) => publish_refused(id, refusals),
    }
}

/// `pack` as this world can apply it. Its pins name the versions that are live, because somebody may
/// be trying a required pack out. Its own version is one more than the live one when the world holds
/// another text at that version or a newer one, so that one version never names two texts. Only the
/// apply uses this form: a pull request must pin what the repository holds.
fn live_form(
    ctx: &Ctx<'_>,
    pack: &mush_content::Pack,
) -> Result<mush_content::Pack, mush_content::PackError> {
    let Some(content) = ctx.w.module_state::<mush_content::ContentState>() else {
        return Ok(pack.clone());
    };
    let (id, version) = (pack.manifest().id(), pack.manifest().version());
    let live = pack.raised(version, |pin| {
        content.latches.newer_than(&pin.id, pin.version)
    })?;
    match content.latches.applied(id) {
        Some(latch)
            if !latch.is_retired()
                && latch.version() >= version
                && (latch.version(), latch.digest()) != (version, live.manifest().digest()) =>
        {
            live.raised(latch.version().saturating_add(1), |_| None)
        }
        _ => Ok(live),
    }
}

/// Keep a standalone table. The running game reads one of them again, the goods table; it holds the
/// others as they were compiled in.
fn publish_table(ctx: &mut Ctx<'_>, id: &str, doc: Value) -> InvokeResult {
    let version = doc
        .get("version")
        .and_then(Value::as_u64)
        .and_then(|v| u32::try_from(v).ok())
        .unwrap_or(1);
    let repo_path = infer_repo_path(id);
    let is_goods = repo_path == "market/goods.json";
    if let Some(store) = ctx.state_mut::<TacsimStore>() {
        // P2-TSW-44: check studio_tables capacity BEFORE mutating store.goods or studio_tables.
        if !store.can_insert_studio_table(&repo_path) {
            return publish_refused(
                id,
                vec![format!(
                    "studio table shelf is full ({} tables); reuse an existing table path",
                    crate::store::MAX_STUDIO_TABLES
                )],
            );
        }
        if is_goods {
            let encoded = serde_json::to_string_pretty(&doc).unwrap_or_default();
            let swapped = GoodsTable::load("goods.json", &encoded)
                .map_err(|err| err.to_string())
                .and_then(|table| store.swap_goods_table(table));
            if let Err(err) = swapped {
                return publish_refused(id, vec![err]);
            }
        }
        if let Err(err) = store.insert_studio_table(repo_path.clone(), doc.clone()) {
            return publish_refused(id, vec![err]);
        }
    }
    let summary = if is_goods {
        format!(
            "{LIVE_UNTIL_RESTART}: the running game reads this goods table now. Hold and locker \
             limits and the market's list of goods still follow the build. Commit `{repo_path}` to \
             keep it."
        )
    } else {
        format!(
            "{STORED_FOR_BUILD}: the running game does not read `{repo_path}` again, so nothing in \
             it has changed. Commit the file; the studio's copy is lost at a restart."
        )
    };
    published(id, version, Vec::new(), summary, Some(doc))
}

/// Keep a rules pack for the next build. Its definitions are frozen into the registry at boot:
/// swapped into a running game, a changed unit could no longer be fielded, and a changed hardware
/// price would leave the refit counter without its recipe.
fn publish_rules_pack(ctx: &mut Ctx<'_>, checked: CheckedDocument) -> InvokeResult {
    let CheckedDocument {
        pack: Some(pack),
        signed_doc,
        ..
    } = checked
    else {
        return error("invalid", "A rules pack was expected.");
    };
    let id = pack.manifest().id().clone();
    let version = pack.manifest().version();
    let signed_bytes = serde_json::to_string(&signed_doc).unwrap_or_default();
    let rules_pack = match crate::pack::load_pack(&signed_bytes) {
        Ok(rules_pack) => rules_pack,
        Err(err) => return publish_refused(id.as_str(), vec![err.to_string()]),
    };
    if ctx.w.module_state::<mush_atlas::AtlasState>().is_some()
        && let Err(err) = mush_atlas::stage_pack(ctx, pack)
    {
        return publish_refused(id.as_str(), vec![err]);
    }
    if let Some(store) = ctx.state_mut::<TacsimStore>() {
        store.studio_rules.insert(
            id.clone(),
            LoadedPack {
                source: format!("<studio {id}>"),
                pack: rules_pack,
            },
        );
    }
    let summary = format!(
        "{STORED_FOR_BUILD}: {id}@{version}. The running game keeps the definitions that it booted \
         with. Commit the file; the studio's copy is lost at a restart."
    );
    published(id.as_str(), version, Vec::new(), summary, Some(signed_doc))
}

fn publish_world_pack(
    ctx: &mut Ctx<'_>,
    checked: CheckedDocument,
    live: &mush_content::Pack,
    note: &str,
    relocate_npcs: &[String],
) -> InvokeResult {
    let CheckedDocument {
        pack: Some(pack),
        signed_doc,
        ..
    } = checked
    else {
        return error("invalid", "A world pack was expected.");
    };
    let id = pack.manifest().id().clone();
    let version = pack.manifest().version();
    let has_owned_kind = pack
        .entries()
        .values()
        .any(|e| crate::pack::OWNED_KINDS.contains(&e.kind().as_str()));
    let rules_pack = if has_owned_kind {
        let signed_bytes = serde_json::to_string(&signed_doc).unwrap_or_default();
        match crate::pack::load_pack(&signed_bytes) {
            Ok(rules_pack) => Some(rules_pack),
            Err(err) => return publish_refused(id.as_str(), vec![err.to_string()]),
        }
    } else {
        None
    };
    // P2-TSW-44: apply first and mutate AtlasState / TacsimStore ONLY after `apply_pack`
    // succeeds with no anomaly.
    let (applied, report) = match mush_content::apply_pack(ctx, live) {
        Ok(done) => done,
        Err(err) => return publish_refused(id.as_str(), vec![err.to_string()]),
    };
    // From here the world has changed, so a fault is not one of the four outcomes: it says so.
    let part_way = |err: String, doc: Option<Value>| {
        let summary = format!("Stopped part way, and the world is changed in part: {err}");
        published(id.as_str(), version, vec![err], summary, doc)
    };
    if let Some(anomaly) = report.anomaly {
        return part_way(anomaly, Some(signed_doc));
    }
    if ctx.w.module_state::<mush_atlas::AtlasState>().is_some()
        && let Err(err) = mush_atlas::stage_pack(ctx, pack.clone())
    {
        return part_way(err, Some(signed_doc));
    }
    if let Some(rules_pack) = rules_pack
        && let Some(store) = ctx.state_mut::<TacsimStore>()
        && let Err(err) = store.install_studio_pack(LoadedPack {
            source: format!("<studio {id}>"),
            pack: rules_pack,
        })
    {
        return part_way(err.to_string(), Some(signed_doc));
    }
    let relocated = relocate_live_npcs(ctx, &pack, &applied, relocate_npcs);
    let mut summary = format!(
        "{APPLIED}: {id}@{version}, {} created, {} updated, {} retired, {} unchanged",
        report.created, report.updated, report.retired, report.unchanged,
    );
    if relocated > 0 {
        summary.push_str(&format!(", {relocated} relocated"));
    }
    summary.push('.');
    summary.push_str(note);
    if has_owned_kind {
        summary.push_str(
            " After a restart the game reads these definitions from its own build, so commit this \
             version before the next one.",
        );
    }
    published(id.as_str(), version, Vec::new(), summary, Some(signed_doc))
}

/// Move requested live NPC objects (`npc.<slug>`) to their newly authored `room`
/// on the running world (D-34-9).
fn relocate_live_npcs(
    ctx: &mut Ctx<'_>,
    pack: &mush_content::Pack,
    applied: &mush_content::Applied,
    relocate_npcs: &[String],
) -> usize {
    let mut moved = 0_usize;
    for entry_name in relocate_npcs {
        let Ok(entry_id) = CanonicalId::new(entry_name) else {
            continue;
        };
        let Some(npc_obj) = applied
            .entries()
            .get(&entry_id)
            .and_then(mush_content::AppliedEntry::object)
        else {
            continue;
        };
        let Some(raw_entry) = pack.entry(&entry_id) else {
            continue;
        };
        let Ok(def) = raw_entry.decode::<mush_npc::content::NpcDef>() else {
            continue;
        };
        let Ok(room_cid) = CanonicalId::new(def.room.trim()) else {
            continue;
        };
        let target_room = match &def.room_pack {
            None => applied
                .entries()
                .get(&room_cid)
                .and_then(mush_content::AppliedEntry::object),
            Some(rp) => CanonicalId::new(rp.trim()).ok().and_then(|rp_cid| {
                ctx.w
                    .module_state::<mush_content::ContentState>()
                    .and_then(|cs| cs.latches.applied(&rp_cid))
                    .and_then(|l| l.entries().get(&room_cid))
                    .and_then(mush_content::AppliedEntry::object)
            }),
        };
        if let Some(room_obj) = target_room
            && ctx
                .w
                .get(room_obj)
                .is_some_and(|o| o.kind == ObjKind::Room && !o.flags.contains(Flags::GOING))
            && ctx.w.move_to(npc_obj, room_obj).is_ok()
        {
            moved = moved.saturating_add(1);
        }
    }
    moved
}

/// Snapshot of a `ContentStudioRequest::Assist` request validated on the world
/// loop and ready to run off-loop against [`mush_llm::LlmService`] (cut CS.5a).
#[derive(Clone, Debug)]
pub struct ContentAssistSnapshot {
    pub actor: Option<mush_core::ObjId>,
    pub family: String,
    pub scope: String,
    pub brief: String,
    pub context: Value,
    pub catalog: Value,
}

/// Validate an incoming `ContentStudioRequest::Assist` on the world loop and
/// snapshot the live catalog for off-loop execution.
///
/// Returns `None` if `actor` does not exist or is not bound to `conn` (matching
/// `Engine::handle_invoke`), `Some(Err(InvokeResult))` on permission or schema
/// refusal, or `Some(Ok(ContentAssistSnapshot))` when ready to dispatch.
#[must_use]
#[allow(clippy::too_many_arguments)]
pub fn prepare_assist_snapshot(
    w: &mush_core::World,
    conn: ConnId,
    actor: mush_core::ObjId,
    family: &str,
    scope: &str,
    brief: &str,
    context: &Value,
) -> Option<Result<ContentAssistSnapshot, InvokeResult>> {
    if w.get(actor).is_none()
        || !w
            .connection_binding(conn)
            .is_some_and(|(bound, _)| bound == actor)
    {
        return None;
    }
    if !crate::commands::is_staff(w, actor) {
        return Some(Err(error("not_staff", "Permission denied.")));
    }
    let req = ContentStudioRequest::Assist {
        family: family.to_string(),
        scope: scope.to_string(),
        brief: brief.to_string(),
        context: context.clone(),
    };
    if let Err(detail) = req.validate() {
        return Some(Err(error("invalid", detail)));
    }
    if !perm::has_power(w, actor, Powers::BUILDER_LLM) {
        return Some(Err(error(
            "missing_power",
            "You need the BUILDER_LLM power to use Content Assist.",
        )));
    }
    if let Err(detail) = validate_assist_context(family, scope, context) {
        return Some(Err(error("invalid", detail)));
    }
    let catalog = build_catalog_from_world(w);
    Some(Ok(ContentAssistSnapshot {
        actor: Some(actor),
        family: family.to_string(),
        scope: scope.to_string(),
        brief: brief.to_string(),
        context: context.clone(),
        catalog,
    }))
}

const CONTENT_ASSIST_TOOL_NAME: &str = "emit_content_patch";
const CONTENT_ASSIST_MAX_TOKENS: u32 = 2048;

/// The venue words of the catalog's ports, which `terms.port` names.
fn catalog_venues(catalog: &Value) -> Vec<&str> {
    catalog
        .get("ports")
        .and_then(Value::as_array)
        .map(|ports| {
            ports
                .iter()
                .filter_map(|port| port.get("venue").and_then(Value::as_str))
                .collect()
        })
        .unwrap_or_default()
}

/// Build the [`mush_llm::StructuredSpec`] for a Content Studio co-authoring call
/// (`LlmFeature::ContentAssist`, D-34-8, cut CS.5a).
#[must_use]
pub fn build_content_assist_spec(snap: &ContentAssistSnapshot) -> mush_llm::StructuredSpec {
    let ports = catalog_venues(&snap.catalog);
    let mut station_rooms = Vec::new();
    if let Some(stations) = snap.catalog.get("stations").and_then(Value::as_array) {
        for st in stations {
            let Some(pack_id) = st.get("pack_id").and_then(Value::as_str) else {
                continue;
            };
            let room_ids: Vec<&str> = st
                .get("rooms")
                .and_then(Value::as_array)
                .map(|arr| {
                    arr.iter()
                        .filter_map(|r| r.get("id").and_then(Value::as_str))
                        .collect()
                })
                .unwrap_or_default();
            station_rooms.push(format!("  - {pack_id}: {}", room_ids.join(", ")));
        }
    }
    let interfaces: Vec<&str> = snap
        .catalog
        .get("interfaces")
        .and_then(Value::as_array)
        .map(|arr| arr.iter().filter_map(Value::as_str).collect())
        .unwrap_or_default();
    let command_refs: Vec<&str> = snap
        .catalog
        .get("command_refs")
        .and_then(Value::as_array)
        .map(|arr| arr.iter().filter_map(Value::as_str).collect())
        .unwrap_or_default();

    let system = format!(
        "You are the TacSim Content Studio co-authoring assistant (`content_assist`).\n\
         Emit a JSON patch object via the `{CONTENT_ASSIST_TOOL_NAME}` tool matching the requested \
         `family` (`{family}`) and `scope` (`{scope}`).\n\
         Never invent station packs, rooms, ports, interfaces, or command_refs outside this catalog:\n\
         Valid values of `terms.port`: {ports}\n\
         Valid stations and rooms:\n{stations}\n\
         Valid interfaces: {interfaces}\n\
         Valid command_refs: {command_refs}\n\
         Valid crew duties: {duties}\n\
         Caps: persona <= 8192 bytes, background <= 32768 bytes, speech_style <= 4096 bytes, \
         goals/knows/does_not_know <= 64 items (each <= 2048 bytes), fallback <= 32 lines.\n\
         Preserve any pinned fields provided in <pinned_context>.",
        family = snap.family,
        scope = snap.scope,
        ports = ports.join(", "),
        stations = station_rooms.join("\n"),
        interfaces = interfaces.join(", "),
        command_refs = command_refs.join(", "),
        duties = DUTIES.map(duty_word).join(", "),
    );

    let user = format!(
        "<family>{}</family>\n<scope>{}</scope>\n<brief>{}</brief>\n<pinned_context>{}</pinned_context>",
        snap.family,
        snap.scope,
        snap.brief.trim(),
        serde_json::to_string(&snap.context).unwrap_or_else(|_| "{}".to_string()),
    );

    let repair_hint = format!(
        "Return a JSON object for family `{}` and scope `{}` using only catalog-known `room_pack`, \
         `room`, `terms.port`, `interfaces`, and `command_refs`.",
        snap.family, snap.scope
    );

    mush_llm::StructuredSpec {
        feature: mush_llm::LlmFeature::ContentAssist,
        priority: mush_llm::Priority::Interactive,
        actor: snap.actor,
        system,
        user,
        tool: mush_llm::ToolDef {
            name: CONTENT_ASSIST_TOOL_NAME.to_string(),
            description:
                "Emit the structured Content Studio JSON patch for the requested family and scope."
                    .to_string(),
            input_schema: json!({
                "type": "object",
                "additionalProperties": true
            }),
            strict: false,
        },
        max_tokens: CONTENT_ASSIST_MAX_TOKENS,
        repair_hint,
    }
}

fn truncate_utf8(s: &str, max_bytes: usize) -> String {
    if s.len() <= max_bytes {
        return s.to_string();
    }
    let mut end = max_bytes;
    while end > 0 && !s.is_char_boundary(end) {
        end -= 1;
    }
    s[..end].to_string()
}

fn clamp_string_field(obj: &mut serde_json::Map<String, Value>, key: &str, max_bytes: usize) {
    if let Some(val) = obj.get_mut(key)
        && let Some(s) = val.as_str()
    {
        *val = Value::String(truncate_utf8(s, max_bytes));
    }
}

fn clamp_string_list_field(
    obj: &mut serde_json::Map<String, Value>,
    key: &str,
    max_items: usize,
    max_item_bytes: usize,
) {
    if let Some(val) = obj.get_mut(key)
        && let Some(arr) = val.as_array()
    {
        let clamped: Vec<Value> = arr
            .iter()
            .filter_map(Value::as_str)
            .map(str::trim)
            .filter(|s| !s.is_empty())
            .take(max_items)
            .map(|s| Value::String(truncate_utf8(s, max_item_bytes)))
            .collect();
        *val = Value::Array(clamped);
    }
}

fn clamp_profile_map(
    profile: &mut serde_json::Map<String, Value>,
    valid_interfaces: &BTreeSet<&str>,
    valid_commands: &BTreeSet<&str>,
) {
    clamp_string_field(profile, "persona", 8 * 1024);
    clamp_string_field(profile, "background", 32 * 1024);
    clamp_string_field(profile, "speech_style", 4 * 1024);
    clamp_string_list_field(profile, "goals", 64, 2 * 1024);
    clamp_string_list_field(profile, "knows", 64, 2 * 1024);
    clamp_string_list_field(profile, "does_not_know", 64, 2 * 1024);
    clamp_string_list_field(profile, "fallback", 32, 2 * 1024);
    clamp_string_list_field(profile, "watch", 128, 256);

    if let Some(ifaces) = profile.get_mut("interfaces")
        && let Some(arr) = ifaces.as_array()
    {
        let filtered: Vec<Value> = arr
            .iter()
            .filter_map(Value::as_str)
            .filter(|i| valid_interfaces.is_empty() || valid_interfaces.contains(i))
            .map(|i| Value::String(i.to_string()))
            .collect();
        *ifaces = Value::Array(filtered);
    }
    if let Some(cmds) = profile.get_mut("command_refs")
        && let Some(arr) = cmds.as_array()
    {
        let filtered: Vec<Value> = arr
            .iter()
            .filter_map(Value::as_str)
            .filter(|c| valid_commands.is_empty() || valid_commands.contains(c))
            .map(|c| Value::String(c.to_string()))
            .collect();
        *cmds = Value::Array(filtered);
    }
}

/// Validate and clamp a candidate `Assist` patch against `mush_npc::AgentProfile` byte/count
/// caps and the live reference catalog (`stations`, `ports`, `interfaces`,
/// `command_refs`).
///
/// # Errors
///
/// Returns a human-readable error message suitable for `mush_llm::call_structured`'s
/// repair turn when required scope keys are missing or when `room_pack`, `room`, or
/// `terms.port` names a non-existent catalog entry.
pub fn validate_and_clamp_assist_patch(
    catalog: &Value,
    family: &str,
    scope: &str,
    mut patch: Value,
) -> Result<Value, String> {
    let Some(obj) = patch.as_object_mut() else {
        return Err("patch must be a JSON object".to_string());
    };

    let valid_interfaces: BTreeSet<&str> = catalog
        .get("interfaces")
        .and_then(Value::as_array)
        .map(|arr| arr.iter().filter_map(Value::as_str).collect())
        .unwrap_or_default();
    let valid_commands: BTreeSet<&str> = catalog
        .get("command_refs")
        .and_then(Value::as_array)
        .map(|arr| arr.iter().filter_map(Value::as_str).collect())
        .unwrap_or_default();
    let valid_ports = catalog_venues(catalog);
    let mut station_rooms: BTreeMap<&str, BTreeSet<&str>> = BTreeMap::new();
    if let Some(stations) = catalog.get("stations").and_then(Value::as_array) {
        for st in stations {
            if let Some(pack_id) = st.get("pack_id").and_then(Value::as_str) {
                let rooms: BTreeSet<&str> = st
                    .get("rooms")
                    .and_then(Value::as_array)
                    .map(|arr| {
                        arr.iter()
                            .filter_map(|r| r.get("id").and_then(Value::as_str))
                            .collect()
                    })
                    .unwrap_or_default();
                station_rooms.insert(pack_id, rooms);
            }
        }
    }

    // Clamp top-level profile fields (used by single-field scopes) and nested `profile`
    clamp_profile_map(obj, &valid_interfaces, &valid_commands);
    if let Some(profile) = obj.get_mut("profile").and_then(Value::as_object_mut) {
        clamp_profile_map(profile, &valid_interfaces, &valid_commands);
    }

    if family == "npc" {
        if let Some(rp) = obj.get("room_pack").and_then(Value::as_str)
            && !station_rooms.is_empty()
        {
            let Some(rooms) = station_rooms.get(rp) else {
                return Err(format!(
                    "unknown `room_pack` `{rp}`; must be one of the catalog station packs"
                ));
            };
            if let Some(room) = obj.get("room").and_then(Value::as_str)
                && !rooms.is_empty()
                && !rooms.contains(room)
            {
                return Err(format!(
                    "unknown `room` `{room}` in `{rp}`; must be a valid room in that station"
                ));
            }
        }
        if let Some(terms) = obj.get_mut("terms").and_then(Value::as_object_mut) {
            if let Some(port) = terms.get("port").and_then(Value::as_str)
                && !valid_ports.is_empty()
                && !valid_ports.contains(&port)
            {
                return Err(format!(
                    "unknown `terms.port` `{port}`; must be one of {}",
                    valid_ports.join(", ")
                ));
            }
            if let Some(duties_val) = terms.get_mut("duties")
                && let Some(arr) = duties_val.as_array()
            {
                let mut valid_duties: Vec<Value> = arr
                    .iter()
                    .filter_map(Value::as_str)
                    .filter(|d| parse_duty(d).is_some())
                    .map(|d| Value::String(d.to_string()))
                    .collect();
                if valid_duties.is_empty() {
                    valid_duties.push(Value::String("recovery".to_string()));
                }
                *duties_val = Value::Array(valid_duties);
            }
        }

        // Verify required scope fields
        match scope {
            "persona" | "background" | "speech_style" => {
                if obj
                    .get(scope)
                    .and_then(Value::as_str)
                    .is_none_or(|s| s.trim().is_empty())
                {
                    return Err(format!(
                        "scope `{scope}` requires non-empty `{scope}` string"
                    ));
                }
            }
            "goals" | "knows" | "does_not_know" | "fallback" => {
                if obj
                    .get(scope)
                    .and_then(Value::as_array)
                    .is_none_or(Vec::is_empty)
                {
                    return Err(format!(
                        "scope `{scope}` requires non-empty `{scope}` array"
                    ));
                }
            }
            "relocate" => {
                if obj
                    .get("persona")
                    .and_then(Value::as_str)
                    .is_none_or(|s| s.trim().is_empty())
                {
                    return Err("scope `relocate` requires non-empty `persona`".to_string());
                }
            }
            _ => {
                if obj
                    .get("name")
                    .and_then(Value::as_str)
                    .is_none_or(|s| s.trim().is_empty())
                {
                    return Err("full NPC patch requires non-empty `name`".to_string());
                }
                if !obj.get("profile").is_some_and(Value::is_object) {
                    return Err("full NPC patch requires a `profile` object".to_string());
                }
            }
        }
    } else if family == "quest" {
        clamp_string_field(obj, "title", 256);
        clamp_string_field(obj, "destination", 256);
        clamp_string_field(obj, "introduction", 4 * 1024);
        clamp_string_field(obj, "completion", 4 * 1024);
        clamp_string_field(obj, "instructions", 4 * 1024);

        match scope {
            "introduction" | "completion" => {
                if obj
                    .get(scope)
                    .and_then(Value::as_str)
                    .is_none_or(|s| s.trim().is_empty())
                {
                    return Err(format!(
                        "quest scope `{scope}` requires non-empty `{scope}`"
                    ));
                }
            }
            "checkpoint_instructions" => {
                if obj
                    .get("instructions")
                    .and_then(Value::as_str)
                    .is_none_or(|s| s.trim().is_empty())
                {
                    return Err(
                        "quest scope `checkpoint_instructions` requires non-empty `instructions`"
                            .to_string(),
                    );
                }
            }
            _ => {
                if obj
                    .get("title")
                    .and_then(Value::as_str)
                    .is_none_or(|s| s.trim().is_empty())
                {
                    return Err("full quest patch requires non-empty `title`".to_string());
                }
            }
        }
    }

    Ok(patch)
}

/// Run a Content Studio `Assist` request off the world loop via [`mush_llm::call_structured`]
/// on [`mush_llm::LlmFeature::ContentAssist`], falling back to deterministic synthesis when
/// no route is configured for `content_assist`.
pub async fn run_content_assist_async(
    llm: &mush_llm::LlmService,
    snap: ContentAssistSnapshot,
) -> ContentStudioResponse {
    if llm.caps_for(mush_llm::LlmFeature::ContentAssist).is_none() {
        return deterministic_assist_response(
            &snap.catalog,
            &snap.family,
            &snap.scope,
            &snap.brief,
            &snap.context,
        );
    }
    let spec = build_content_assist_spec(&snap);
    let catalog = snap.catalog.clone();
    let family = snap.family.clone();
    let scope = snap.scope.clone();
    match mush_llm::call_structured::<Value, _>(llm, &spec, move |candidate| {
        validate_and_clamp_assist_patch(&catalog, &family, &scope, candidate)
    })
    .await
    {
        Ok(ok) => ContentStudioResponse::Assisted {
            patch: ok.value,
            model: ok.model,
            prompt_hash: ok.prompt_hash,
        },
        Err(err) => {
            let (code, message) = match &err {
                mush_llm::StructuredError::Disabled { prompt_hash } => (
                    "llm_disabled",
                    format!(
                        "Content Assist LLM is currently disabled (prompt_hash={prompt_hash})."
                    ),
                ),
                mush_llm::StructuredError::Refused {
                    category,
                    prompt_hash,
                } => (
                    "llm_refused",
                    format!(
                        "Provider refused Content Assist request ({}, prompt_hash={prompt_hash}).",
                        category.as_deref().unwrap_or("unspecified")
                    ),
                ),
                mush_llm::StructuredError::Malformed { last, prompt_hash } => (
                    "llm_malformed",
                    format!(
                        "Content Assist output failed schema validation after repair: {last} (prompt_hash={prompt_hash})."
                    ),
                ),
                mush_llm::StructuredError::Call {
                    err: call_err,
                    prompt_hash,
                } => {
                    if err.is_budget() {
                        (
                            "budget_exceeded",
                            format!(
                                "Content Assist budget exceeded: {call_err} (prompt_hash={prompt_hash})."
                            ),
                        )
                    } else {
                        (
                            "llm_error",
                            format!(
                                "Content Assist provider error: {call_err} (prompt_hash={prompt_hash})."
                            ),
                        )
                    }
                }
            };
            ContentStudioResponse::Error {
                code: code.to_string(),
                message,
            }
        }
    }
}

fn deterministic_assist_response(
    catalog: &Value,
    family: &str,
    scope: &str,
    brief: &str,
    context: &Value,
) -> ContentStudioResponse {
    let feature = mush_llm::LlmFeature::ContentAssist;
    let prompt_hash = mush_core::DefinitionDigest::for_canonical_value_with_limit(
        feature.route_key(),
        &json!({
            "family": family,
            "scope": scope,
            "brief": brief,
            "context": context,
        }),
        256 * 1024,
    )
    .map(|d| d.to_hex())
    .unwrap_or_default();

    let raw = synthesize_assist_patch(family, scope, brief, context);
    let patch = validate_and_clamp_assist_patch(catalog, family, scope, raw.clone()).unwrap_or(raw);
    ContentStudioResponse::Assisted {
        patch,
        model: format!("{}:studio-v1", feature.route_key()),
        prompt_hash,
    }
}

/// Structured co-authoring assistant (`LlmFeature::ContentAssist`, D-34-8).
/// Deterministic, bounded synthesis that respects the `BUILDER_LLM` gate and
/// pinned context fields when no external provider is attached, and expands in
/// CS.1/CS.2/CS.5a for NPC and Quest scopes.
fn assist_document(
    ctx: &Ctx<'_>,
    family: &str,
    scope: &str,
    brief: &str,
    context: &Value,
) -> InvokeResult {
    if !perm::has_power(ctx.w, ctx.actor, Powers::BUILDER_LLM) {
        return error(
            "missing_power",
            "You need the BUILDER_LLM power to use Content Assist.",
        );
    }
    if let Err(detail) = validate_assist_context(family, scope, context) {
        return error("invalid", detail);
    }
    let catalog = build_catalog_from_world(ctx.w);
    InvokeResult::ContentStudio(deterministic_assist_response(
        &catalog, family, scope, brief, context,
    ))
}

fn synthesize_assist_patch(family: &str, scope: &str, brief: &str, context: &Value) -> Value {
    let lower = brief.to_ascii_lowercase();
    match family {
        "npc" => synthesize_npc_patch(scope, brief, &lower, context),
        "quest" => synthesize_quest_patch(scope, brief, &lower, context),
        _ => json!({ "note": brief.trim() }),
    }
}

fn slice_utf8(s: &str, max_bytes: usize) -> &str {
    if s.len() <= max_bytes {
        return s;
    }
    let mut end = max_bytes;
    while end > 0 && !s.is_char_boundary(end) {
        end -= 1;
    }
    &s[..end]
}

/// Replace non-empty `from` with `to` in `text`, capping the output length at
/// `max_bytes` so adversarial `from`/`to` pairs cannot trigger gigabyte
/// allocations (`L1`).
fn bounded_replace(text: &str, from: &str, to: &str, max_bytes: usize) -> String {
    if from.trim().is_empty() {
        return slice_utf8(text, max_bytes).to_owned();
    }
    let mut out = String::with_capacity(text.len().min(max_bytes));
    let mut rest = text;
    while let Some(idx) = rest.find(from) {
        let prefix = &rest[..idx];
        let remaining = max_bytes.saturating_sub(out.len());
        if prefix.len() >= remaining {
            out.push_str(slice_utf8(prefix, remaining));
            return out;
        }
        out.push_str(prefix);
        let remaining = max_bytes.saturating_sub(out.len());
        if to.len() >= remaining {
            out.push_str(slice_utf8(to, remaining));
            return out;
        }
        out.push_str(to);
        rest = &rest[idx + from.len()..];
    }
    let remaining = max_bytes.saturating_sub(out.len());
    out.push_str(slice_utf8(rest, remaining));
    out
}

fn synthesize_npc_patch(scope: &str, brief: &str, lower: &str, context: &Value) -> Value {
    let (venue, room_pack, default_room, station_label) =
        if lower.contains("stickney") || lower.contains("phobos") {
            (
                "stickney",
                "neighborhood.stickney_yards",
                "room.p10_shift_board",
                "Stickney Yards",
            )
        } else if lower.contains("aitken") || lower.contains("luna") {
            (
                "luna",
                "neighborhood.aitken_highport",
                "room.l08_receiving",
                "Aitken Highport",
            )
        } else if lower.contains("voltaire") || lower.contains("deimos") {
            (
                "deimos",
                "neighborhood.voltaire_anchorage",
                "room.d07_receiving",
                "Voltaire Anchorage",
            )
        } else if lower.contains("ligeia") || lower.contains("titan") {
            (
                "titan",
                "neighborhood.ligeia_terminal",
                "room.t03_arrivals",
                "Ligeia Terminal",
            )
        } else {
            (
                "ceres",
                "neighborhood.ceres_freeport",
                "room.c10_slack_line",
                "Ceres Freeport",
            )
        };

    let mut duties = Vec::new();
    if lower.contains("repair")
        || lower.contains("maint")
        || lower.contains("salvage")
        || lower.contains("recover")
    {
        duties.push("recovery");
    }
    if lower.contains("min") || lower.contains("drill") || lower.contains("excavat") {
        duties.push("mining");
    }
    if lower.contains("combat") || lower.contains("gun") || lower.contains("escort") {
        duties.push("combat");
    }
    if duties.is_empty() {
        duties.push("recovery");
    }

    let persona = format!(
        "Seasoned {station_label} specialist ({}). Methodical, direct, and attentive to hull wear, seal tolerances, and practical berth routines.",
        brief.trim()
    );
    let background = format!(
        "Worked the docks and repair gantries around {station_label} for years before taking independent contracts. Known along the corridor for keeping aging drives and frames running under tight turnaround schedules."
    );
    let speech_style =
        "Clipped, practical dock-register; cites pressures, seals, and shift hours without wasted words."
            .to_string();
    let goals = vec![
        format!("Sign onto a well-maintained hull operating out of {station_label}."),
        "Keep every frame, seal, and recovery rig within tolerance before undocking.".to_string(),
    ];
    let knows = vec![
        format!("{station_label} berth procedures, maintenance schedules, and shift rosters."),
        "Practical field recovery, hull patching, and telemetry diagnostics.".to_string(),
    ];
    let does_not_know = vec![
        "Classified House Registry seal-mark internals.".to_string(),
        "Off-corridor fleet movements beyond public berth postings.".to_string(),
    ];
    let fallback = vec![
        "Check the pressure seals first; the rest of the job waits on the gauge.".to_string(),
        format!("If you have a berth at {station_label}, bring the maintenance log to the desk."),
    ];

    match scope {
        "persona" => json!({ "persona": persona }),
        "background" => json!({ "background": background }),
        "speech_style" => json!({ "speech_style": speech_style }),
        "goals" => json!({ "goals": goals }),
        "knows" => json!({ "knows": knows }),
        "does_not_know" => json!({ "does_not_know": does_not_know }),
        "fallback" => json!({ "fallback": fallback }),
        "relocate" => {
            const MAX_LABEL_BYTES: usize = 128;
            const MAX_PERSONA_BYTES: usize = 8 * 1024;
            const MAX_BACKGROUND_BYTES: usize = 32 * 1024;
            let from_label = slice_utf8(
                context
                    .get("from_station")
                    .and_then(Value::as_str)
                    .unwrap_or("Ceres Freeport"),
                MAX_LABEL_BYTES,
            );
            let to_label = slice_utf8(
                context
                    .get("to_station")
                    .and_then(Value::as_str)
                    .unwrap_or(station_label),
                MAX_LABEL_BYTES,
            );
            let old_persona = slice_utf8(
                context
                    .get("persona")
                    .and_then(Value::as_str)
                    .unwrap_or(&persona),
                MAX_PERSONA_BYTES,
            );
            let old_bg = slice_utf8(
                context
                    .get("background")
                    .and_then(Value::as_str)
                    .unwrap_or(&background),
                MAX_BACKGROUND_BYTES,
            );
            json!({
                "persona": bounded_replace(old_persona, from_label, to_label, MAX_PERSONA_BYTES),
                "background": bounded_replace(old_bg, from_label, to_label, MAX_BACKGROUND_BYTES),
            })
        }
        _ => json!({
            "slug": "hana_vos",
            "name": "Hana Vos",
            "room_pack": room_pack,
            "room": default_room,
            "tier": "supporting",
            "profile": {
                "persona": persona,
                "background": background,
                "speech_style": speech_style,
                "goals": goals,
                "knows": knows,
                "does_not_know": does_not_know,
                "fallback": fallback,
                "watch": ["maintenance", "hull", "berth"],
                "interfaces": ["hire"],
                "command_refs": ["+sortie"],
            },
            "terms": {
                "schema": 1,
                "port": venue,
                "mission_scope": "subordinate_operator",
                "duties": duties,
            }
        }),
    }
}

fn synthesize_quest_patch(scope: &str, brief: &str, _lower: &str, _context: &Value) -> Value {
    let intro = format!(
        "\"We need a reliable captain to handle this run ({}) and bring back a clean reading.\"",
        brief.trim()
    );
    let completion =
        "\"That matches the ledger. Your account is credited and the berth desk has your receipt.\""
            .to_string();
    let instructions =
        "Inspect the posted board in the room (`look <detail>`) to record the checkpoint."
            .to_string();
    match scope {
        "introduction" => json!({ "introduction": intro }),
        "completion" => json!({ "completion": completion }),
        "checkpoint_instructions" => json!({ "instructions": instructions }),
        _ => json!({
            "title": "Station Verification Run",
            "destination": "Ceres Freeport",
            "introduction": intro,
            "completion": completion,
        }),
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    /// 53a, B-024: a panic in a validator must not reach the world task.
    #[test]
    fn a_panic_in_a_validator_is_a_refusal() -> Result<(), Box<dyn std::error::Error>> {
        let cell = std::hint::black_box(i64::MAX);
        let answer = guarded("field/raiders.json", || {
            Ok(cell.checked_add(1).expect("the sum fits"))
        });
        check!(answer.is_err_and(|refusals| {
            refusals.len() == 1 && refusals[0].starts_with("field/raiders.json: ")
        }));

        with_staff_studio_ctx(|ctx| {
            let mut raiders: Value =
                serde_json::from_str(include_str!("../content/field/raiders.json"))?;
            let carrier = raiders
                .pointer_mut("/raiders/0/carrier")
                .and_then(Value::as_object_mut)
                .ok_or("a raider's carrier")?;
            carrier.insert("cell".to_owned(), json!([i64::MAX, 0]));
            carrier.insert("ramp".to_owned(), json!([i64::MIN, 0]));
            let request = InvokeRequest::ContentStudio(ContentStudioRequest::Check {
                id: "field/raiders.json".to_owned(),
                content: raiders,
                live_check: true,
            });
            let InvokeResult::ContentStudio(ContentStudioResponse::Checked { refusals, .. }) =
                dispatch(ctx, &request)
            else {
                return Err("expected Checked".into());
            };
            check_eq!(refusals.len(), 1);
            Ok(())
        })
    }

    #[test]
    fn shipped_documents_parse_and_roundtrip_through_studio_check()
    -> Result<(), Box<dyn std::error::Error>> {
        let (mut w, reg) = mush_testkit::boot_world();
        let staff = w.create(ObjKind::Player, "Staff", GOD, None)?;
        if let Some(obj) = w.get_mut(staff) {
            obj.flags.insert(Flags::WIZARD);
            obj.powers.insert(Powers::BUILDER_LLM);
        }
        let mut out = mush_core::Outbox::new();
        let ctx = Ctx {
            w: &mut w,
            actor: staff,
            switches: Default::default(),
            args: Default::default(),
            out: &mut out,
            reg: &reg,
            module: Some(crate::NS.into()),
            typed_state: mush_core::ModuleActionState::unavailable(),
        };

        // Catalog builds cleanly and stays within the 272 KiB wire cap
        let cat_res = build_catalog(&ctx).bounded();
        let InvokeResult::ContentStudio(ContentStudioResponse::Catalog { catalog }) = cat_res
        else {
            return Err("expected Catalog response".into());
        };
        check!(
            catalog
                .get("ports")
                .and_then(Value::as_array)
                // Doc 32 cut S.1: twelve with Urvara Reach; doc 50 cut OP.1: thirteen with Isidis.
                .is_some_and(|a| a.len() == 13)
        );
        check!(
            catalog
                .get("npcs")
                .and_then(Value::as_array)
                // Doc 50 cut OP.1: fifty-nine with the Isidis Concession's two;
                // sixty with Maren Halvorsen in `tacsim.quests.guided_onboarding`.
                .is_some_and(|a| a.len() == 60)
        );
        check!(
            catalog
                .get("goods")
                .and_then(Value::as_array)
                // Doc 36 cut GC.7: sixteen with the four munitions goods; doc 39 cut IN.1:
                // twenty-nine with the thirteen parts; doc 39 cut IN.9: thirty-four with the
                // five hull kits; doc 41 cut RS.6a: thirty-six with Tycho's two; doc 47 unit
                // CO.10b: and the wrecker's kit; doc 48 unit PL.7: forty-nine with the three core
                // modules; doc 48 unit PL.3: fifty-two with the three space munitions; doc 48
                // unit PL.2b: fifty-three with the relay blank; doc 53 unit CL.13b: fifty-four
                // with the decoy canister.
                .is_some_and(|a| a.len() == 54)
        );

        // Read + Check a shipped campaign_seed pack (`tacsim.crew.ceres`) and a standalone table (`market/goods.json`)
        for doc_id in [
            "neighborhood.ceres_freeport",
            "tacsim.cast.ceres_freeport",
            "tacsim.crew.ceres",
            "tacsim.quests.guided_onboarding",
            "market/goods.json",
            "tacsim.pack.cannon_105",
        ] {
            let read_res = read_document(&ctx, doc_id);
            let InvokeResult::ContentStudio(ContentStudioResponse::Document { content, .. }) =
                read_res
            else {
                return Err(format!("expected Document for {doc_id}").into());
            };
            let check_res = check_document(&ctx, doc_id, content, false);
            let InvokeResult::ContentStudio(ContentStudioResponse::Checked {
                refusals, pack, ..
            }) = check_res
            else {
                return Err(format!("expected Checked for {doc_id}").into());
            };
            check!(refusals.is_empty(), "{doc_id} refusals: {refusals:?}");
            check!(pack.is_some(), "{doc_id} signed pack missing");
        }

        // Assist synthesizes a valid NPC draft when actor holds BUILDER_LLM
        let assist_res = assist_document(
            &ctx,
            "npc",
            "full",
            "maintenance/repair specialist based on ceres, heavily experienced",
            &json!({}),
        );
        let InvokeResult::ContentStudio(ContentStudioResponse::Assisted { patch, .. }) = assist_res
        else {
            return Err("expected Assisted response".into());
        };
        check_eq!(
            patch
                .get("terms")
                .and_then(|t| t.get("port"))
                .and_then(Value::as_str),
            Some("ceres")
        );
        Ok(())
    }

    #[tokio::test]
    async fn content_assist_structured_llm_repairs_invalid_room_and_clamps_fences()
    -> Result<(), Box<dyn std::error::Error>> {
        let (mut w, _reg) = mush_testkit::boot_world();
        let staff = w.create(ObjKind::Player, "Staff", GOD, None)?;
        if let Some(obj) = w.get_mut(staff) {
            obj.flags.insert(Flags::WIZARD);
            obj.powers.insert(Powers::BUILDER_LLM);
        }
        let catalog = build_catalog_from_world(&w);

        let mock = Arc::new(mush_llm::MockProvider::new("anthropic").with_caps(
            mush_llm::ProviderCaps {
                tool_calling: true,
                forced_tool_choice: true,
                ..Default::default()
            },
        ));
        // Attempt 1: provider emits a hallucinated `room` ("room.nonexistent_deck")
        mock.push_response(mush_llm::CompletionResponse {
            content: vec![mush_llm::ContentBlock::ToolUse {
                id: "t1".to_string(),
                name: CONTENT_ASSIST_TOOL_NAME.to_string(),
                input: json!({
                    "slug": "hana_vos",
                    "name": "Hana Vos",
                    "room_pack": "neighborhood.ceres_freeport",
                    "room": "room.nonexistent_deck",
                    "tier": "supporting",
                    "profile": {
                        "persona": "Seasoned hull technician.",
                        "interfaces": ["hire", "hallucinated_iface"],
                        "command_refs": ["+sortie", "+fake_cmd"]
                    },
                    "terms": {
                        "schema": 1,
                        "port": "ceres",
                        "mission_scope": "subordinate_operator",
                        "duties": ["recovery"]
                    }
                }),
            }],
            stop_reason: mush_llm::StopReason::ToolUse,
            usage: mush_llm::Usage {
                input_tokens: 120,
                output_tokens: 80,
                cache_read_tokens: 0,
                reasoning_tokens: 0,
                cost_usd: Some(0.001),
            },
            model: "claude-sonnet-4-5".to_string(),
        });
        // Attempt 2 (repair turn): provider fixes `room` to `room.c10_slack_line`; fence strips unknown interface/command_ref
        mock.push_response(mush_llm::CompletionResponse {
            content: vec![mush_llm::ContentBlock::ToolUse {
                id: "t2".to_string(),
                name: CONTENT_ASSIST_TOOL_NAME.to_string(),
                input: json!({
                    "slug": "hana_vos",
                    "name": "Hana Vos",
                    "room_pack": "neighborhood.ceres_freeport",
                    "room": "room.c10_slack_line",
                    "tier": "supporting",
                    "profile": {
                        "persona": "Seasoned hull technician.",
                        "interfaces": ["hire", "hallucinated_iface"],
                        "command_refs": ["+sortie", "+fake_cmd"]
                    },
                    "terms": {
                        "schema": 1,
                        "port": "ceres",
                        "mission_scope": "subordinate_operator",
                        "duties": ["recovery", "bogus_duty"]
                    }
                }),
            }],
            stop_reason: mush_llm::StopReason::ToolUse,
            usage: mush_llm::Usage {
                input_tokens: 180,
                output_tokens: 85,
                cache_read_tokens: 0,
                reasoning_tokens: 0,
                cost_usd: Some(0.0015),
            },
            model: "claude-sonnet-4-5".to_string(),
        });

        let llm = mush_llm::LlmService::builder()
            .global_enabled(true)
            .provider("anthropic", mock.clone())
            .route(
                mush_llm::LlmFeature::ContentAssist.route_key(),
                mush_llm::RouteConfig {
                    model: "anthropic/claude-sonnet-4-5".to_string(),
                    max_tokens: 2048,
                    timeout_s: 5,
                    reasoning: None,
                    reasoning_max_tokens: None,
                },
            )
            .build();

        let snap = ContentAssistSnapshot {
            actor: Some(staff),
            family: "npc".to_string(),
            scope: "full".to_string(),
            brief: "Ceres hull repair specialist".to_string(),
            context: json!({}),
            catalog,
        };

        let resp = run_content_assist_async(&llm, snap).await;
        let ContentStudioResponse::Assisted {
            patch,
            model,
            prompt_hash,
        } = resp
        else {
            return Err(format!("expected Assisted response, got {resp:?}").into());
        };
        check_eq!(
            mock.call_count(),
            2,
            "expected 1 initial call + 1 repair turn"
        );
        check_eq!(model, "claude-sonnet-4-5");
        check!(!prompt_hash.is_empty());
        check_eq!(
            patch.get("room").and_then(Value::as_str),
            Some("room.c10_slack_line")
        );
        check_eq!(
            patch
                .get("profile")
                .and_then(|p| p.get("interfaces"))
                .and_then(Value::as_array),
            Some(&vec![json!("hire")])
        );
        check_eq!(
            patch
                .get("profile")
                .and_then(|p| p.get("command_refs"))
                .and_then(Value::as_array),
            Some(&vec![json!("+sortie")])
        );
        check_eq!(
            patch
                .get("terms")
                .and_then(|t| t.get("duties"))
                .and_then(Value::as_array),
            Some(&vec![json!("recovery")])
        );
        Ok(())
    }

    fn with_staff_studio_ctx<F>(f: F) -> Result<(), Box<dyn std::error::Error>>
    where
        F: FnOnce(&mut Ctx<'_>) -> Result<(), Box<dyn std::error::Error>>,
    {
        let engine = mush_core::Engine::with_modules(
            mush_core::World::new_minimal(),
            mush_core::Registry::new(),
            vec![crate::composition::tacsim_module_with(
                crate::TacsimConfig::default(),
                false,
            )],
        )?;
        let mut w = engine.world;
        let reg = engine.registry;
        let staff = w.create(ObjKind::Player, "Staff", GOD, None)?;
        if let Some(obj) = w.get_mut(staff) {
            obj.flags.insert(Flags::WIZARD);
            obj.powers.insert(Powers::BUILDER_LLM);
        }
        let mut out = mush_core::Outbox::new();
        let mut ctx = Ctx {
            w: &mut w,
            actor: staff,
            switches: Default::default(),
            args: Default::default(),
            out: &mut out,
            reg: &reg,
            module: Some(crate::NS.into()),
            typed_state: mush_core::ModuleActionState::unavailable(),
        };
        f(&mut ctx)
    }

    #[test]
    fn publish_says_what_the_running_game_does_with_a_table_and_a_rules_pack()
    -> Result<(), Box<dyn std::error::Error>> {
        with_staff_studio_ctx(|ctx| {
            // 1. Read `market/goods.json`, update `metals` reference_major to 1950, and Publish
            let InvokeResult::ContentStudio(ContentStudioResponse::Document {
                content: mut goods_doc,
                ..
            }) = read_document(ctx, "market/goods.json")
            else {
                return Err("expected goods Document".into());
            };
            if let Some(arr) = goods_doc.get_mut("goods").and_then(Value::as_array_mut) {
                for item in arr {
                    if item.get("id").and_then(Value::as_str) == Some("metals")
                        && let Some(obj) = item.as_object_mut()
                    {
                        obj.insert("reference_major".to_string(), json!(1950));
                    }
                }
            }
            let pub_res = publish_document(ctx, "market/goods.json", goods_doc, &[]);
            let InvokeResult::ContentStudio(ContentStudioResponse::Published {
                refusals,
                summary,
                ..
            }) = pub_res
            else {
                return Err("expected Published for market/goods.json".into());
            };
            check!(refusals.is_empty(), "goods publish refusals: {refusals:?}");
            check!(summary.starts_with(LIVE_UNTIL_RESTART), "{summary}");

            // Verify live `TacsimStore::goods` and `build_catalog_from_world` immediately reflect 1950
            let metals_ref = ctx
                .w
                .module_state::<TacsimStore>()
                .and_then(|s| s.goods.as_ref())
                .and_then(|g| g.goods.iter().find(|d| d.id.as_str() == "metals"))
                .map(|d| d.reference_major);
            check_eq!(metals_ref, Some(1950));

            let cat = build_catalog_from_world(ctx.w);
            let cat_metals_ref = cat
                .get("goods")
                .and_then(Value::as_array)
                .and_then(|arr| {
                    arr.iter()
                        .find(|g| g.get("id").and_then(Value::as_str) == Some("metals"))
                })
                .and_then(|g| g.get("reference_major"))
                .and_then(Value::as_u64);
            check_eq!(cat_metals_ref, Some(1950));

            // 2. Read `tacsim.pack.he_105`, update `count_per_load` to 25, and Publish
            let InvokeResult::ContentStudio(ContentStudioResponse::Document {
                content: mut ammo_doc,
                ..
            }) = read_document(ctx, "tacsim.pack.he_105")
            else {
                return Err("expected he_105 Document".into());
            };
            if let Some(def) = ammo_doc
                .get_mut("entries")
                .and_then(|e| e.get_mut("tacsim.ammunition.he_105"))
                .and_then(|e| e.get_mut("def"))
                .and_then(Value::as_object_mut)
            {
                def.insert("count_per_load".to_string(), json!(25));
            }
            let pub_ammo = publish_document(ctx, "tacsim.pack.he_105", ammo_doc, &[]);
            let InvokeResult::ContentStudio(ContentStudioResponse::Published {
                refusals: ammo_refusals,
                summary: ammo_summary,
                ..
            }) = pub_ammo
            else {
                return Err("expected Published for he_105".into());
            };
            check!(
                ammo_refusals.is_empty(),
                "ammo publish refusals: {ammo_refusals:?}"
            );
            // The registry of definitions froze at boot, so the running game keeps its own table.
            check!(ammo_summary.starts_with(STORED_FOR_BUILD), "{ammo_summary}");
            let round = CanonicalId::new("tacsim.ammunition.he_105")?;
            let pack = CanonicalId::new("tacsim.pack.he_105")?;
            let store = ctx.w.module_state::<TacsimStore>().ok_or("the store")?;
            check!(
                store
                    .definitions
                    .ammunition
                    .get(&round)
                    .is_some_and(|a| a.count_per_load != 25)
            );
            check!(store.studio_rules.contains_key(&pack));

            Ok(())
        })
    }

    /// 53a, B-217: a manifest holds the digest of the file that a pull request writes for its envelope,
    /// which is sorted JSON and one newline.
    #[test]
    fn an_edited_mind_envelope_and_its_manifest_both_pass_check()
    -> Result<(), Box<dyn std::error::Error>> {
        with_staff_studio_ctx(|ctx| {
            let read = |ctx: &mut Ctx<'_>, id: &str| match read_document(ctx, id) {
                InvokeResult::ContentStudio(ContentStudioResponse::Document {
                    content, ..
                }) => Ok(content),
                other => Err(format!("{id}: {other:?}")),
            };
            let envelope_id = "minds/house/safe_conduct.envelope.json";
            let manifest_id = "minds/house/safe_conduct.manifest.json";
            let mut envelope = read(ctx, envelope_id)?;
            let mut manifest = read(ctx, manifest_id)?;
            let refusals_of = |ctx: &mut Ctx<'_>, id: &str, doc: &Value| {
                validate_and_sign(ctx, id, doc.clone(), true).err()
            };

            // A publish that changes nothing leaves the shipped manifest right.
            publish_document(ctx, envelope_id, envelope.clone(), &[]);
            check_eq!(refusals_of(ctx, manifest_id, &manifest), None);

            envelope["schema"]["sections"][0]["label"] = json!("Conduct");
            publish_document(ctx, envelope_id, envelope.clone(), &[]);
            let stale = refusals_of(ctx, manifest_id, &manifest).ok_or("a stale digest passed")?;
            check!(
                stale.iter().any(|line| line.contains("envelope_sha256")),
                "{stale:?}"
            );
            let file = format!("{}\n", serde_json::to_string_pretty(&envelope)?);
            let digest: [u8; 32] = <sha2::Sha256 as sha2::Digest>::digest(file.as_bytes()).into();
            let digest: String = digest.iter().map(|b| format!("{b:02x}")).collect();
            manifest["envelope_sha256"] = json!(digest);
            check_eq!(refusals_of(ctx, manifest_id, &manifest), None);
            Ok(())
        })
    }

    /// A digest that nothing was compared with is not a good one, so Check says which file it needs.
    #[test]
    fn a_manifest_waits_for_the_files_that_it_pins() -> Result<(), Box<dyn std::error::Error>> {
        with_staff_studio_ctx(|ctx| {
            let read = |ctx: &mut Ctx<'_>, id: &str| match read_document(ctx, id) {
                InvokeResult::ContentStudio(ContentStudioResponse::Document {
                    content, ..
                }) => Ok(content),
                other => Err(format!("{id}: {other:?}")),
            };
            let shipped = "minds/house/safe_conduct";
            let new = "minds/house/new_conduct";
            let manifest = read(ctx, &format!("{shipped}.manifest.json"))?;
            for file in ["rhai", "envelope.json"] {
                let refusals =
                    validate_and_sign(ctx, &format!("{new}.manifest.json"), manifest.clone(), true)
                        .err()
                        .ok_or("a digest that was not compared passed")?;
                check!(
                    refusals
                        .iter()
                        .any(|line| line.contains(&format!("the server has no `{new}.{file}`"))),
                    "{refusals:?}"
                );
                let doc = if file == "rhai" {
                    // An editor on Windows may send its own line ends, which no file here has.
                    let doc = read(ctx, &format!("{shipped}.rhai"))?;
                    let source = doc["source"].as_str().ok_or("a source")?;
                    json!({ "source": source.trim_end().replace('\n', "\r\n") })
                } else {
                    read(ctx, &format!("{shipped}.envelope.json"))?
                };
                publish_document(ctx, &format!("{new}.{file}"), doc, &[]);
            }
            // The shipped envelope is not in the order that a pull request writes, so its digest is
            // of another text; the script's own digest was compared and is right.
            let refusals =
                validate_and_sign(ctx, &format!("{new}.manifest.json"), manifest, true).err();
            check!(
                refusals.as_deref().is_none_or(|lines| lines
                    .iter()
                    .all(|line| line.contains("does not match sibling")
                        && line.contains("envelope_sha256"))),
                "{refusals:?}"
            );
            Ok(())
        })
    }

    /// 53a, B-044: a live publish is not in the repository, so a pull request needs the repository's
    /// text to be compared with. Two texts of the lane pack do not fit in one reply, and an older
    /// gateway refuses a reply with a field that it does not know.
    #[test]
    fn the_repository_text_of_a_live_publish_has_a_reply_of_its_own()
    -> Result<(), Box<dyn std::error::Error>> {
        with_staff_studio_ctx(|ctx| {
            let read = |ctx: &mut Ctx<'_>, id: &str| {
                dispatch(
                    ctx,
                    &InvokeRequest::ContentStudio(ContentStudioRequest::Read { id: id.to_owned() }),
                )
                .bounded()
            };
            let content_of = |answer: &InvokeResult| -> Result<Value, String> {
                let wire = serde_json::to_value(answer).map_err(|e| e.to_string())?;
                let result = wire.get("result").ok_or("result")?;
                let keys: BTreeSet<&str> = result
                    .as_object()
                    .ok_or("object")?
                    .keys()
                    .map(String::as_str)
                    .collect();
                let known = "content id latched_version repo_path retired status";
                if keys != known.split(' ').collect() {
                    return Err(format!("an older gateway cannot read {result:.400}"));
                }
                Ok(result.get("content").ok_or("content")?.clone())
            };
            let code_of = |answer: InvokeResult| match answer {
                InvokeResult::ContentStudio(ContentStudioResponse::Error { code, .. }) => code,
                _ => "answered".to_owned(),
            };
            for id in ["market/goods.json", LANE_PACK] {
                let repository = content_of(&read(ctx, id))?;
                let repository_id = format!("{REPOSITORY_ID_PREFIX}{id}");
                check_eq!(code_of(read(ctx, &repository_id)), "not_found", "{id}");

                let mut edited = repository.clone();
                if id == LANE_PACK {
                    let version = edited["manifest"]["version"].as_u64().ok_or("version")?;
                    edited["manifest"]["version"] = json!(version + 1);
                    // Kept as a live text by hand: the applier needs a world with the whole corridor in it.
                    ctx.state_mut::<TacsimStore>()
                        .ok_or("the store")?
                        .studio_tables
                        .insert(id.to_owned(), edited.clone());
                } else {
                    edited["goods"][0]["reference_major"] = json!(1951);
                    publish_document(ctx, id, edited.clone(), &[]);
                }
                check_eq!(content_of(&read(ctx, id))?, edited, "{id}");
                check_eq!(content_of(&read(ctx, &repository_id))?, repository, "{id}");
            }
            check_eq!(code_of(read(ctx, "repository/no.such.pack")), "not_found");

            // A pack goes through the shelf, which must not make an untouched one look changed.
            for spec in shipped_docs() {
                let Ok(pack) = mush_content::load_pack(spec.bytes) else {
                    continue;
                };
                let on_shelf = serde_json::to_value(&pack)?;
                check_eq!(shipped_unless_same(spec.id, &on_shelf), None, "{}", spec.id);
            }
            Ok(())
        })
    }

    #[test]
    fn content_studio_catalog_advertises_space_clusters_and_outer_bodies()
    -> Result<(), Box<dyn std::error::Error>> {
        let (w, _reg) = mush_testkit::boot_world();
        let catalog = build_catalog_from_world(&w);

        let clusters = catalog
            .get("space_clusters")
            .and_then(Value::as_array)
            .ok_or("missing space_clusters array")?;
        check_eq!(clusters.len(), 4);

        let outer = catalog
            .get("outer_bodies")
            .and_then(Value::as_array)
            .ok_or("missing outer_bodies array")?;
        check_eq!(outer.len(), 8);

        // Hiring is under `+sortie` (B-350); a reference to no command helps nobody.
        let refs = catalog.get("command_refs").and_then(Value::as_array);
        check!(refs.is_some_and(|r| r.contains(&json!("+sortie")) && !r.contains(&json!("+crew"))));

        Ok(())
    }

    #[test]
    fn relocate_patch_rejects_empty_from_station_and_bounds_expansion() {
        // Empty `from_station` must not expand `text` via `"".replace(...)`.
        let huge_to = "B".repeat(50_000);
        let persona = "A".repeat(10_000);
        let patch = synthesize_npc_patch(
            "relocate",
            "relocate npc",
            "relocate npc",
            &json!({
                "from_station": "",
                "to_station": huge_to,
                "persona": persona,
                "background": persona,
            }),
        );
        let out_persona = patch["persona"].as_str().unwrap_or("");
        assert!(out_persona.len() <= 8 * 1024);
        assert!(out_persona.chars().all(|c| c == 'A'));

        // Single-byte `from_station` with huge `to_station` stays strictly bounded.
        let patch2 = synthesize_npc_patch(
            "relocate",
            "relocate npc",
            "relocate npc",
            &json!({
                "from_station": "A",
                "to_station": huge_to,
                "persona": "A".repeat(8_000),
                "background": "A".repeat(8_000),
            }),
        );
        assert!(patch2["persona"].as_str().unwrap_or("").len() <= 8 * 1024);
        assert!(patch2["background"].as_str().unwrap_or("").len() <= 32 * 1024);
    }

    #[test]
    fn p2_tsw_44_studio_id_traversal_assist_guard_goods_and_rules_preservation()
    -> Result<(), Box<dyn std::error::Error>> {
        // 1. Path traversal / malformed studio IDs rejected.
        check!(check_studio_id("../secret.json").is_err());
        check!(check_studio_id("tools/../goods.json").is_err());
        check!(check_studio_id("/etc/passwd").is_err());
        check!(check_studio_id("market//goods.json").is_err());
        check!(check_studio_id("market/goods.json").is_ok());

        with_staff_studio_ctx(|ctx| {
            // 2. Synchronous fallback `assist_document` enforces PR #742 `from_station` guard.
            let bad_assist = assist_document(
                ctx,
                "npc",
                "relocate",
                "Move NPC",
                &json!({"from_station": "   ", "to_station": "Stickney"}),
            );
            check!(matches!(
                bad_assist,
                InvokeResult::ContentStudio(ContentStudioResponse::Error { ref code, .. })
                if code == "invalid"
            ));
            let non_string_assist = assist_document(
                ctx,
                "npc",
                "relocate",
                "Move NPC",
                &json!({"from_station": 42, "to_station": "Stickney"}),
            );
            check!(matches!(
                non_string_assist,
                InvokeResult::ContentStudio(ContentStudioResponse::Error { ref code, .. })
                if code == "invalid"
            ));

            // 3. Invalid `market/goods.json` (missing required propellant) fails closed without
            // mutating `store.goods` or `store.studio_tables`.
            let InvokeResult::ContentStudio(ContentStudioResponse::Document {
                content: mut bad_goods,
                ..
            }) = read_document(ctx, "market/goods.json")
            else {
                return Err("expected goods Document".into());
            };
            if let Some(arr) = bad_goods.get_mut("goods").and_then(Value::as_array_mut) {
                arr.retain(|g| g.get("consumable").and_then(Value::as_str) != Some("propellant"));
            }
            let bad_goods_res = publish_document(ctx, "market/goods.json", bad_goods, &[]);
            let InvokeResult::ContentStudio(ContentStudioResponse::Published {
                refusals,
                pack,
                ..
            }) = bad_goods_res
            else {
                return Err("expected Published refusal for bad goods".into());
            };
            check!(!refusals.is_empty());
            check!(pack.is_none());
            let has_staged_goods = ctx
                .w
                .module_state::<TacsimStore>()
                .is_some_and(|s| s.studio_tables.contains_key("market/goods.json"));
            check!(!has_staged_goods);

            // 4. Publishing an unrelated RulesDefinition preserves cored hull roots in
            // `fitted_definitions` AND preserves other previously published studio rules packs.
            let fitted_before = ctx
                .w
                .module_state::<TacsimStore>()
                .map(|s| s.fitted_definitions().specs.len())
                .unwrap_or(0);
            let fielded_before = ctx
                .w
                .module_state::<TacsimStore>()
                .map(|s| s.definitions().specs.len())
                .unwrap_or(0);
            check!(fitted_before > fielded_before);

            let InvokeResult::ContentStudio(ContentStudioResponse::Document {
                content: mut missile_doc,
                ..
            }) = read_document(ctx, "tacsim.pack.missile_round")
            else {
                return Err("expected missile_round Document".into());
            };
            if let Some(def) = missile_doc
                .get_mut("entries")
                .and_then(|e| e.get_mut("tacsim.ammunition.missile_round"))
                .and_then(|e| e.get_mut("def"))
                .and_then(Value::as_object_mut)
            {
                def.insert("count_per_load".to_string(), json!(6));
            }
            let pub_missile = publish_document(ctx, "tacsim.pack.missile_round", missile_doc, &[]);
            let InvokeResult::ContentStudio(ContentStudioResponse::Published {
                refusals: missile_refusals,
                ..
            }) = pub_missile
            else {
                return Err("expected Published for missile_round".into());
            };
            check!(
                missile_refusals.is_empty(),
                "missile_round refusals: {missile_refusals:?}"
            );

            // Now publish a second RulesDefinition (`tacsim.pack.ap_30`) and confirm BOTH the
            // earlier `missile_round` studio edit AND all 17 cored hull roots remain intact.
            let InvokeResult::ContentStudio(ContentStudioResponse::Document {
                content: mut ap_doc,
                ..
            }) = read_document(ctx, "tacsim.pack.ap_30")
            else {
                return Err("expected ap_30 Document".into());
            };
            if let Some(def) = ap_doc
                .get_mut("entries")
                .and_then(|e| e.get_mut("tacsim.ammunition.ap_30"))
                .and_then(|e| e.get_mut("def"))
                .and_then(Value::as_object_mut)
            {
                def.insert("count_per_load".to_string(), json!(40));
            }
            let pub_ap = publish_document(ctx, "tacsim.pack.ap_30", ap_doc, &[]);
            let InvokeResult::ContentStudio(ContentStudioResponse::Published {
                refusals: ap_refusals,
                ..
            }) = pub_ap
            else {
                return Err("expected Published for ap_30".into());
            };
            check!(ap_refusals.is_empty(), "ap_30 refusals: {ap_refusals:?}");

            let store = ctx
                .w
                .module_state::<TacsimStore>()
                .ok_or("missing TacsimStore")?;
            check_eq!(store.fitted_definitions().specs.len(), fitted_before);
            let missile_id = CanonicalId::new("tacsim.ammunition.missile_round")?;
            check!(
                store
                    .definitions()
                    .ammunition
                    .get(&missile_id)
                    .is_some_and(|a| a.count_per_load != 6)
            );
            for pack in ["tacsim.pack.missile_round", "tacsim.pack.ap_30"] {
                check!(store.studio_rules.contains_key(&CanonicalId::new(pack)?));
            }

            // 5. `studio_tables` cap is enforced cleanly.
            let mut capped = TacsimStore::default();
            for idx in 0..crate::store::MAX_STUDIO_TABLES {
                check!(
                    capped
                        .insert_studio_table(format!("tools/t_{idx}.json"), json!({}))
                        .is_ok()
                );
            }
            check!(
                capped
                    .insert_studio_table("tools/t_0.json".to_owned(), json!({}))
                    .is_ok()
            );
            check!(
                capped
                    .insert_studio_table("tools/overflow.json".to_owned(), json!({}))
                    .is_err()
            );

            Ok(())
        })
    }

    #[test]
    fn expanded_catalog_exposes_all_units_station_geometry_and_industry_docs_under_wire_cap()
    -> Result<(), Box<dyn std::error::Error>> {
        with_staff_studio_ctx(|ctx| {
            let cat_res = build_catalog(ctx).bounded();
            let InvokeResult::ContentStudio(ContentStudioResponse::Catalog { catalog }) = cat_res
            else {
                return Err("expected Catalog response".into());
            };
            let encoded_len = serde_json::to_vec(&catalog)?.len();
            check!(
                encoded_len < 240_000,
                "catalog JSON ({encoded_len} bytes) should stay well under 272 KiB invoke limit"
            );

            // All 24 shipped units & spacecraft appear with accurate armor/internals/weapon/ship flags
            let units = catalog
                .get("units")
                .and_then(Value::as_array)
                .ok_or("missing units array")?;
            check_eq!(units.len(), 24);
            let line_tank = units
                .iter()
                .find(|u| u.get("unit_id").and_then(Value::as_str) == Some("tacsim.unit.line_tank"))
                .ok_or("missing line_tank in catalog.units")?;
            check_eq!(
                line_tank.get("total_armor").and_then(Value::as_u64),
                Some(2320)
            );
            check_eq!(
                line_tank.get("total_internals").and_then(Value::as_u64),
                Some(670)
            );
            check_eq!(
                line_tank.get("section_count").and_then(Value::as_u64),
                Some(5)
            );
            check_eq!(
                line_tank.get("weapon_count").and_then(Value::as_u64),
                Some(2)
            );
            check_eq!(
                line_tank
                    .get("sections")
                    .and_then(Value::as_array)
                    .map(Vec::len),
                Some(5)
            );
            check_eq!(
                line_tank
                    .get("weapon_slots")
                    .and_then(Value::as_array)
                    .map(Vec::len),
                Some(2)
            );
            check_eq!(
                line_tank.get("is_ship").and_then(Value::as_bool),
                Some(false)
            );

            let dray = units
                .iter()
                .find(|u| u.get("unit_id").and_then(Value::as_str) == Some("tacsim.unit.dray"))
                .ok_or("missing dray in catalog.units")?;
            check_eq!(dray.get("is_ship").and_then(Value::as_bool), Some(true));
            check_eq!(
                dray.get("interior_room_count").and_then(Value::as_u64),
                Some(7)
            );
            check_eq!(dray.get("dry_mass_t").and_then(Value::as_f64), Some(240.0));

            let biped = units
                .iter()
                .find(|u| u.get("unit_id").and_then(Value::as_str) == Some("tacsim.unit.biped_mk1"))
                .ok_or("missing biped_mk1 in catalog.units")?;
            check_eq!(biped.get("class").and_then(Value::as_str), Some("walker"));

            // Enriched station geometry, floors, relay compounds, and storefront items
            let stations = catalog
                .get("stations")
                .and_then(Value::as_array)
                .ok_or("missing stations array")?;
            check_eq!(stations.len(), 17);
            let ceres = stations
                .iter()
                .find(|s| {
                    s.get("pack_id").and_then(Value::as_str) == Some("neighborhood.ceres_freeport")
                })
                .ok_or("missing ceres_freeport station")?;
            check_eq!(
                ceres.get("floors").and_then(Value::as_array).map(Vec::len),
                Some(3)
            );
            check_eq!(
                ceres.get("items").and_then(Value::as_array).map(Vec::len),
                Some(3)
            );
            let berth_room = ceres
                .get("rooms")
                .and_then(Value::as_array)
                .and_then(|arr| {
                    arr.iter().find(|r| {
                        r.get("id").and_then(Value::as_str) == Some("room.c01_berth_gallery")
                    })
                })
                .ok_or("missing room.c01_berth_gallery")?;
            check_eq!(berth_room.get("floor").and_then(Value::as_i64), Some(1));
            check_eq!(
                berth_room.get("rect"),
                Some(&json!([110.0, 110.0, 210.0, 125.0]))
            );

            // Round-trip Read + Check across every newly exposed document family
            for doc_id in [
                "tacsim.pack.line_tank",
                "tacsim.pack.dray",
                "tacsim.pack.dray_p",
                "tacsim.pack.corvette",
                "tacsim.pack.halcyon",
                "tacsim.pack.conduct_carrier",
                "tacsim.pack.space_mounts",
                "tacsim.pack.space_fits",
                "tacsim.industry.recipes",
                "tacsim.industry.hulls",
                "industry/cab_templates.json",
                "market/workshop_tariff.json",
                "neighborhood.occator_rim",
                "neighborhood.urvara_reach",
            ] {
                let InvokeResult::ContentStudio(ContentStudioResponse::Document {
                    content, ..
                }) = read_document(ctx, doc_id)
                else {
                    return Err(format!("expected Document for {doc_id}").into());
                };
                let InvokeResult::ContentStudio(ContentStudioResponse::Checked {
                    refusals,
                    pack,
                    digest,
                    ..
                }) = check_document(ctx, doc_id, content, false)
                else {
                    return Err(format!("expected Checked for {doc_id}").into());
                };
                check!(refusals.is_empty(), "{doc_id} refusals: {refusals:?}");
                check!(pack.is_some(), "{doc_id} signed pack missing");
                check!(digest.is_some(), "{doc_id} digest missing");
            }

            // Editing line_tank to mount laser_mk1 (with thermal sink) reconciles manifest.requires automatically
            let InvokeResult::ContentStudio(ContentStudioResponse::Document {
                content: mut tank_doc,
                ..
            }) = read_document(ctx, "tacsim.pack.line_tank")
            else {
                return Err("expected line_tank Document".into());
            };
            if let Some(def) = tank_doc
                .get_mut("entries")
                .and_then(|e| e.get_mut("tacsim.unit.line_tank"))
                .and_then(|e| e.get_mut("def"))
                .and_then(Value::as_object_mut)
            {
                def.insert("heat_max".to_string(), json!(100));
                def.insert("heat_dissipation_per_s".to_string(), json!(10));
                if let Some(comps) = def.get_mut("components").and_then(Value::as_array_mut) {
                    for comp in comps {
                        if comp.get("id").and_then(Value::as_str) == Some("cannon")
                            && let Some(role) = comp.get_mut("role").and_then(Value::as_object_mut)
                        {
                            role.insert("weapon".to_string(), json!("tacsim.weapon.laser_mk1"));
                        }
                    }
                }
            }
            let InvokeResult::ContentStudio(ContentStudioResponse::Checked {
                refusals, pack, ..
            }) = check_document(ctx, "tacsim.pack.line_tank", tank_doc, false)
            else {
                return Err("expected Checked response for modified line_tank".into());
            };
            check!(
                refusals.is_empty(),
                "modified line_tank refusals: {refusals:?}"
            );
            let signed_tank = pack.ok_or("expected signed pack for modified line_tank")?;
            let has_laser_req = signed_tank
                .get("manifest")
                .and_then(|m| m.get("requires"))
                .and_then(Value::as_array)
                .is_some_and(|arr| {
                    arr.iter().any(|r| {
                        r.get("id").and_then(Value::as_str) == Some("tacsim.pack.laser_mk1")
                    })
                });
            check!(
                has_laser_req,
                "expected reconciled requires to include tacsim.pack.laser_mk1"
            );

            // Standalone publish for workshop_tariff and cab_templates
            for table_id in ["market/workshop_tariff.json", "industry/cab_templates.json"] {
                let InvokeResult::ContentStudio(ContentStudioResponse::Document {
                    content, ..
                }) = read_document(ctx, table_id)
                else {
                    return Err(format!("expected Document for {table_id}").into());
                };
                let InvokeResult::ContentStudio(ContentStudioResponse::Published {
                    refusals, ..
                }) = publish_document(ctx, table_id, content, &[])
                else {
                    return Err(format!("expected Published for {table_id}").into());
                };
                check!(
                    refusals.is_empty(),
                    "{table_id} publish refusals: {refusals:?}"
                );
            }

            // Whole-project integrity audit sees the live studio table overrides as drift
            // and reports zero cross-pack referential errors on shipped content.
            let post_catalog = build_catalog_from_world(ctx.w);
            let audit = post_catalog
                .get("audit")
                .ok_or("expected audit section in catalog")?;
            let err_count = audit
                .get("error_count")
                .and_then(Value::as_u64)
                .unwrap_or(99);
            check!(
                err_count == 0,
                "expected 0 cross-pack integrity errors on shipped content, got {err_count}: {audit}"
            );
            let drift_arr = audit
                .get("drift")
                .and_then(Value::as_array)
                .ok_or("expected drift array")?;
            let has_tariff_drift = drift_arr.iter().any(|d| {
                d.get("repo_path").and_then(Value::as_str) == Some("market/workshop_tariff.json")
                    && d.get("status").and_then(Value::as_str) == Some("table_override")
            });
            check!(
                has_tariff_drift,
                "expected table_override drift for market/workshop_tariff.json: {drift_arr:?}"
            );

            Ok(())
        })
    }

    #[test]
    fn unit_looks_and_model_catalog_round_trip_and_validate()
    -> Result<(), Box<dyn std::error::Error>> {
        with_staff_studio_ctx(|ctx| {
            let catalog = build_catalog_from_world(ctx.w);
            let looks = catalog
                .get("looks")
                .and_then(Value::as_array)
                .ok_or("expected looks array in catalog")?;
            check!(
                looks.len() >= 7,
                "expected all shipped looks, got {}",
                looks.len()
            );
            let models = catalog
                .get("models")
                .and_then(Value::as_array)
                .ok_or("expected models array in catalog")?;
            check!(
                models.len() >= 20,
                "expected baked model catalog, got {}",
                models.len()
            );

            // Read & Check shipped tracked_tank look
            let look_id = "crates/mush-pixel/looks/tracked_tank.json";
            let InvokeResult::ContentStudio(ContentStudioResponse::Document {
                repo_path,
                content,
                ..
            }) = read_document(ctx, look_id)
            else {
                return Err("expected Document for tracked_tank look".into());
            };
            check_eq!(repo_path, look_id);
            let InvokeResult::ContentStudio(ContentStudioResponse::Checked {
                refusals,
                pack,
                digest,
                ..
            }) = check_document(ctx, look_id, content.clone(), false)
            else {
                return Err("expected Checked for tracked_tank look".into());
            };
            check!(refusals.is_empty(), "tracked_tank refusals: {refusals:?}");
            check!(pack.is_some());
            check!(digest.is_some());

            // Unknown baked model is refused cleanly
            let mut bad_model = content.clone();
            if let Some(obj) = bad_model.as_object_mut() {
                obj.insert("model".to_string(), json!("nonexistent.model.id"));
            }
            let InvokeResult::ContentStudio(ContentStudioResponse::Checked {
                refusals: bad_refusals,
                pack: bad_pack,
                ..
            }) = check_document(ctx, look_id, bad_model, false)
            else {
                return Err("expected Checked refusal for unknown model".into());
            };
            check!(!bad_refusals.is_empty());
            check!(bad_pack.is_none());

            // Invalid doll row width is refused by `mush_pixel::look::Look::parse`
            let mut bad_doll = content;
            if let Some(rows) = bad_doll
                .get_mut("doll")
                .and_then(|d| d.get_mut("rows"))
                .and_then(Value::as_array_mut)
                && let Some(first) = rows.first_mut()
            {
                *first = json!("SHORT");
            }
            let InvokeResult::ContentStudio(ContentStudioResponse::Checked {
                refusals: doll_refusals,
                ..
            }) = check_document(ctx, look_id, bad_doll, false)
            else {
                return Err("expected Checked refusal for uneven doll rows".into());
            };
            check!(!doll_refusals.is_empty());

            Ok(())
        })
    }

    #[test]
    fn combat_scenarios_raiders_and_picket_cast_load_and_validate()
    -> Result<(), Box<dyn std::error::Error>> {
        with_staff_studio_ctx(|ctx| {
            for doc_id in [
                "field/raiders.json",
                "proving/scenarios.json",
                "space/picket_cast.json",
            ] {
                let InvokeResult::ContentStudio(ContentStudioResponse::Document {
                    repo_path,
                    content,
                    ..
                }) = read_document(ctx, doc_id)
                else {
                    return Err(format!("expected Document for {doc_id}").into());
                };
                check_eq!(repo_path, doc_id);
                let InvokeResult::ContentStudio(ContentStudioResponse::Checked {
                    refusals,
                    digest,
                    ..
                }) = check_document(ctx, doc_id, content, false)
                else {
                    return Err(format!("expected Checked for {doc_id}").into());
                };
                check!(refusals.is_empty(), "{doc_id} refusals: {refusals:?}");
                check!(digest.is_some());
            }

            // Bad picket doctrine sha is refused
            let bad_picket = json!({
                "corvette": {
                    "commander": "C",
                    "organization": "Org",
                    "hull_name": "H",
                    "unit": "tacsim.unit.corvette",
                    "overlay": "tacsim.unit.corvette",
                    "doctrine": "kirkwood_picket",
                    "doctrine_sha256": "not-a-hex-digest",
                    "pos_m": [0, 0, 0],
                    "vel_mmps": [0, 0, 0]
                },
                "raider": {
                    "commander": "R",
                    "organization": "Org",
                    "hull_name": "H",
                    "unit": "tacsim.unit.raider_heavy",
                    "overlay": "tacsim.unit.raider_heavy",
                    "doctrine": "belt_raider",
                    "doctrine_sha256": "47ca72c7efdaabd92c741850138258314966394fa9ee501309ce7140f05ccbe4",
                    "pos_m": [0, 0, 0],
                    "vel_mmps": [0, 0, 0]
                },
                "interdictor": {
                    "commander": "I",
                    "organization": null,
                    "hull_name": "H",
                    "unit": "tacsim.unit.corvette",
                    "overlay": "tacsim.unit.corvette",
                    "doctrine": "interdictor_patrol",
                    "doctrine_sha256": "dce6882f4a92a7f69aab1cee83a314e9bcbb458a46e43d94eb0d87d052256eda",
                    "pos_m": [0, 0, 0],
                    "vel_mmps": [0, 0, 0]
                },
                "drone": {
                    "doctrine": "drone_mining",
                    "doctrine_sha256": "f4dc7cde619e84175685b66d228a19c2c66001d114b6d94f70e8d026627eda04"
                }
            });
            let InvokeResult::ContentStudio(ContentStudioResponse::Checked { refusals, .. }) =
                check_document(ctx, "space/picket_cast.json", bad_picket, false)
            else {
                return Err("expected Checked refusal for bad picket digest".into());
            };
            check!(!refusals.is_empty());

            Ok(())
        })
    }

    /// 53a, B-438: the game refuses each of these files when it loads them, so Check refuses them too.
    #[test]
    fn check_refuses_the_cab_templates_that_the_catalog_refuses()
    -> Result<(), Box<dyn std::error::Error>> {
        with_staff_studio_ctx(|ctx| {
            let id = "industry/cab_templates.json";
            let shipped: Value = serde_json::from_str(CAB_TEMPLATES_JSON)?;
            check_eq!(
                validate_and_sign(ctx, id, shipped.clone(), true).err(),
                None
            );
            for (design, reason) in [
                (
                    "tacsim.unit.biped_mk1",
                    "is not of the armour_cab template's class",
                ),
                (
                    "tacsim.unit.dray",
                    "authors its own logistics or interior and is named by the armour_cab template",
                ),
            ] {
                let mut table = shipped.clone();
                table["templates"]["walker_cab"]["applies"] = json!([]);
                table["templates"]["armour_cab"]["applies"] = json!([design]);
                let refusals = validate_and_sign(ctx, id, table, true)
                    .err()
                    .ok_or_else(|| format!("a cab for {design} passed"))?;
                check!(
                    refusals.len() == 1
                        && refusals[0].contains(design)
                        && refusals[0].contains(reason),
                    "{refusals:?}"
                );
            }
            Ok(())
        })
    }

    /// 53a, B-438: a published unit pack waits for the next build, which is where the table counts.
    #[test]
    fn check_compares_the_cab_templates_with_a_design_that_waits_for_the_next_build()
    -> Result<(), Box<dyn std::error::Error>> {
        with_staff_studio_ctx(|ctx| {
            let id = "industry/cab_templates.json";
            let design = "tacsim.unit.strider";
            let refusals_of = |ctx: &Ctx<'_>, template: &str| {
                let mut table: Value = serde_json::from_str(CAB_TEMPLATES_JSON).unwrap_or_default();
                if let Some(applies) = table["templates"][template]["applies"].as_array_mut() {
                    applies.push(json!(design));
                }
                validate_and_sign(ctx, id, table, true)
                    .err()
                    .unwrap_or_default()
            };
            let before = refusals_of(ctx, "walker_cab");
            check!(
                before.len() == 1
                    && before[0].contains(design)
                    && before[0].contains("publish its unit pack first"),
                "{before:?}"
            );

            let mut pack: Value = serde_json::from_str(BIPED_MK1_JSON)?;
            pack["manifest"]["id"] = json!("tacsim.pack.strider");
            let walker = pack["entries"]["tacsim.unit.biped_mk1"].take();
            pack["entries"] = json!({ design: walker });
            let InvokeResult::ContentStudio(ContentStudioResponse::Published { refusals, .. }) =
                publish_document(ctx, "tacsim.pack.strider", pack, &[])
            else {
                return Err("expected Published for the new walker".into());
            };
            check_eq!(refusals, Vec::<String>::new());

            check_eq!(refusals_of(ctx, "walker_cab"), Vec::<String>::new());
            let armour = refusals_of(ctx, "armour_cab");
            check!(
                armour.len() == 1
                    && armour[0].contains(design)
                    && armour[0].contains("is not of the armour_cab template's class"),
                "{armour:?}"
            );
            Ok(())
        })
    }

    #[test]
    fn check_refuses_a_house_manifest_without_the_length_of_its_script()
    -> Result<(), Box<dyn std::error::Error>> {
        with_staff_studio_ctx(|ctx| {
            let id = "minds/house/safe_conduct.manifest.json";
            let mut manifest: Value = serde_json::from_str(include_str!(
                "../content/minds/house/safe_conduct.manifest.json"
            ))?;
            check_eq!(
                validate_and_sign(ctx, id, manifest.clone(), true).err(),
                None
            );
            manifest
                .as_object_mut()
                .and_then(|fields| fields.remove("source_bytes"))
                .ok_or("a length")?;
            let refusals = validate_and_sign(ctx, id, manifest, true)
                .err()
                .ok_or("a manifest without `source_bytes` passed")?;
            check!(
                refusals
                    .iter()
                    .any(|line| line.contains("requires `source_bytes`")),
                "{refusals:?}"
            );
            Ok(())
        })
    }

    /// 53a, B-438: the boot stores only the scripts of its own list, so an actor with another one does not
    /// sail, also when the studio has the script and its digest is right.
    #[test]
    fn check_refuses_a_picket_doctrine_that_the_boot_does_not_store()
    -> Result<(), Box<dyn std::error::Error>> {
        with_staff_studio_ctx(|ctx| {
            let publish = |ctx: &mut Ctx<'_>, id: &str, text: &str| {
                let result = publish_document(ctx, id, json!({ "source": text }), &[]);
                match result {
                    InvokeResult::ContentStudio(ContentStudioResponse::Published {
                        refusals,
                        ..
                    }) if refusals.is_empty() => Ok(mush_roll::source_digest(text).to_hex()),
                    other => Err(format!("{id}: {other:?}")),
                }
            };
            let hunter = crate::minds::content::belt_raider_source();
            let hunter = ("new_hunter", publish(ctx, "minds/new_hunter.rhai", hunter)?);
            let house = include_str!("../content/minds/house/safe_conduct.rhai");
            let house = (
                "house/safe_conduct",
                mush_roll::source_digest(house).to_hex(),
            );
            let id = "space/picket_cast.json";
            let shipped: Value =
                serde_json::from_str(include_str!("../content/space/picket_cast.json"))?;
            let refusals_of = |ctx: &Ctx<'_>, actor: &str, (doctrine, sha): &(&str, String)| {
                let mut cast = shipped.clone();
                cast[actor]["doctrine"] = json!(doctrine);
                cast[actor]["doctrine_sha256"] = json!(sha);
                validate_and_sign(ctx, id, cast, true)
                    .err()
                    .unwrap_or_default()
            };
            for actor in ["corvette", "drone"] {
                for doctrine in [&hunter, &house] {
                    let refusals = refusals_of(ctx, actor, doctrine);
                    check!(
                        refusals.len() == 1
                            && refusals[0].contains(&format!("the {actor} would not sail"))
                            && refusals[0].contains("kirkwood_picket, belt_raider"),
                        "{doctrine:?}: {refusals:?}"
                    );
                }
            }

            // An edit of a script on the list is in the next build, and so is its new digest.
            let edited = format!(
                "{}\n// Edited.\n",
                crate::minds::content::belt_raider_source()
            );
            let edited = (
                "belt_raider",
                publish(ctx, "minds/belt_raider.rhai", &edited)?,
            );
            check_eq!(refusals_of(ctx, "raider", &edited), Vec::<String>::new());
            Ok(())
        })
    }

    #[test]
    fn tactical_arena_packs_load_and_validate() -> Result<(), Box<dyn std::error::Error>> {
        with_staff_studio_ctx(|ctx| {
            for (pack_id, expected_path) in [
                ("tacsim.pack.proving_ground", "arenas/proving_ground.json"),
                ("tacsim.pack.mars_canyon", "arenas/mars_canyon.json"),
                ("tacsim.pack.winter_valley", "arenas/winter_valley.json"),
            ] {
                let InvokeResult::ContentStudio(ContentStudioResponse::Document {
                    repo_path,
                    content,
                    ..
                }) = read_document(ctx, pack_id)
                else {
                    return Err(format!("expected Document for {pack_id}").into());
                };
                check_eq!(repo_path, expected_path);
                let InvokeResult::ContentStudio(ContentStudioResponse::Checked {
                    refusals,
                    digest,
                    ..
                }) = check_document(ctx, pack_id, content.clone(), false)
                else {
                    return Err(format!("expected Checked for {pack_id}").into());
                };
                check!(refusals.is_empty(), "{pack_id} refusals: {refusals:?}");
                check!(digest.is_some());

                // Injecting a dangling waypoint edge must be refused
                if pack_id == "tacsim.pack.proving_ground" {
                    let mut broken = content;
                    if let Some(edges) = broken
                        .pointer_mut("/entries/tacsim.arena.proving_ground/def/waypoints/edges")
                        .and_then(Value::as_array_mut)
                    {
                        edges.push(json!(["xroads", "ghost_node"]));
                    }
                    let InvokeResult::ContentStudio(ContentStudioResponse::Checked {
                        refusals: bad_refusals,
                        ..
                    }) = check_document(ctx, pack_id, broken, false)
                    else {
                        return Err("expected Checked refusal for dangling waypoint edge".into());
                    };
                    check!(!bad_refusals.is_empty());
                }
            }

            Ok(())
        })
    }

    #[test]
    fn relay_service_conduct_and_standard_mind_load_and_validate()
    -> Result<(), Box<dyn std::error::Error>> {
        with_staff_studio_ctx(|ctx| {
            for doc_id in [
                "relays/service-v1.json",
                "proving/conduct.json",
                "minds/standard.rhai",
                "minds/standard.json",
            ] {
                let InvokeResult::ContentStudio(ContentStudioResponse::Document {
                    repo_path,
                    content,
                    ..
                }) = read_document(ctx, doc_id)
                else {
                    return Err(format!("expected Document for {doc_id}").into());
                };
                check_eq!(repo_path, doc_id);
                let InvokeResult::ContentStudio(ContentStudioResponse::Checked {
                    refusals,
                    digest,
                    ..
                }) = check_document(ctx, doc_id, content.clone(), false)
                else {
                    return Err(format!("expected Checked for {doc_id}").into());
                };
                check!(refusals.is_empty(), "{doc_id} refusals: {refusals:?}");
                check!(digest.is_some());

                // Inverted retail tariff must be refused on relays/service-v1.json
                if doc_id == "relays/service-v1.json" {
                    let mut broken = content;
                    if let Some(retail) = broken.get_mut("retail").and_then(Value::as_object_mut) {
                        retail.insert("standard_minor".into(), json!(900));
                        retail.insert("priority_minor".into(), json!(100));
                    }
                    let InvokeResult::ContentStudio(ContentStudioResponse::Checked {
                        refusals: bad_refusals,
                        ..
                    }) = check_document(ctx, doc_id, broken, false)
                    else {
                        return Err("expected Checked refusal for inverted relay tariff".into());
                    };
                    check!(!bad_refusals.is_empty());
                }
            }
            Ok(())
        })
    }

    #[test]
    fn house_doctrine_envelopes_manifests_and_scripts_load_and_validate()
    -> Result<(), Box<dyn std::error::Error>> {
        with_staff_studio_ctx(|ctx| {
            let docs = [
                "minds/house/coprates_drill.rhai",
                "minds/house/coprates_drill.envelope.json",
                "minds/house/coprates_drill.manifest.json",
                "minds/house/meridiani_field.rhai",
                "minds/house/meridiani_field.envelope.json",
                "minds/house/meridiani_field.manifest.json",
                "minds/house/safe_conduct.rhai",
                "minds/house/safe_conduct.envelope.json",
                "minds/house/safe_conduct.manifest.json",
                "minds/acceptance/field_pilot.rhai",
                "minds/acceptance/field_pilot.envelope.json",
                "minds/acceptance/field_pilot.manifest.json",
            ];
            for doc_id in docs {
                let InvokeResult::ContentStudio(ContentStudioResponse::Document {
                    repo_path,
                    content,
                    ..
                }) = read_document(ctx, doc_id)
                else {
                    return Err(format!("expected Document for {doc_id}").into());
                };
                check_eq!(repo_path, doc_id);
                let InvokeResult::ContentStudio(ContentStudioResponse::Checked {
                    refusals,
                    digest,
                    ..
                }) = check_document(ctx, doc_id, content.clone(), false)
                else {
                    return Err(format!("expected Checked for {doc_id}").into());
                };
                check!(refusals.is_empty(), "{doc_id} refusals: {refusals:?}");
                check!(digest.is_some());

                // Out-of-range preset slider value must be refused on envelope validation
                if doc_id == "minds/house/coprates_drill.envelope.json" {
                    let mut broken = content;
                    if let Some(drill) = broken
                        .pointer_mut("/presets/Drill")
                        .and_then(Value::as_object_mut)
                    {
                        drill.insert("band_permille".into(), json!(9999));
                    }
                    let InvokeResult::ContentStudio(ContentStudioResponse::Checked {
                        refusals: bad_refusals,
                        ..
                    }) = check_document(ctx, doc_id, broken, false)
                    else {
                        return Err("expected Checked refusal for out-of-range preset".into());
                    };
                    check!(!bad_refusals.is_empty());
                }
            }
            Ok(())
        })
    }

    #[test]
    fn catalog_ports_expose_gallery_and_vendor_org_ids() -> Result<(), Box<dyn std::error::Error>> {
        with_staff_studio_ctx(|ctx| {
            let catalog = build_catalog_from_world(ctx.w);
            let ports = catalog
                .get("ports")
                .and_then(Value::as_array)
                .ok_or("catalog missing ports array")?;
            let ceres = ports
                .iter()
                .find(|p| p.get("id").and_then(Value::as_str) == Some("ceres_port"))
                .ok_or("ceres_port missing from catalog.ports")?;
            check_eq!(
                ceres.get("gallery").and_then(Value::as_str),
                Some("neighborhood.ceres_freeport.room.c01_berth_gallery")
            );
            let vendors: Vec<&str> = ceres
                .get("vendors")
                .and_then(Value::as_array)
                .map(|arr| arr.iter().filter_map(Value::as_str).collect())
                .unwrap_or_default();
            check!(
                vendors.contains(&"freeport_exchange"),
                "expected freeport_exchange in vendors: {vendors:?}"
            );
            check!(
                vendors.contains(&"occator"),
                "expected occator in vendors: {vendors:?}"
            );
            Ok(())
        })
    }

    #[test]
    fn catalog_gives_each_shipped_traveler_the_authored_route()
    -> Result<(), Box<dyn std::error::Error>> {
        with_staff_studio_ctx(|ctx| {
            let catalog = build_catalog_from_world(ctx.w);
            let npcs = catalog
                .get("npcs")
                .and_then(Value::as_array)
                .ok_or("catalog missing npcs array")?;
            let travelers: Vec<Value> = npcs
                .iter()
                .filter(|n| n["role"] == "passenger" || n.get("origin").is_some())
                .map(|n| json!([n["entry_id"], n["pack_id"], n["origin"], n["destination"]]))
                .collect();
            check_eq!(
                travelers,
                vec![
                    json!([
                        "npc.nadia_okafor_sato",
                        "tacsim.passengers.ceres",
                        "ceres",
                        "stickney"
                    ]),
                    json!([
                        "npc.leila_mensah_kovacs",
                        "tacsim.passengers.stickney",
                        "stickney",
                        "ceres"
                    ]),
                ]
            );
            Ok(())
        })
    }

    #[test]
    fn assist_keeps_every_duty_of_the_game() -> Result<(), Box<dyn std::error::Error>> {
        let draft = |duties: Value| {
            validate_and_clamp_assist_patch(
                &json!({}),
                "npc",
                "full",
                json!({ "name": "Ito", "profile": {}, "terms": { "duties": duties } }),
            )
        };
        let all = json!(DUTIES.map(duty_word));
        check_eq!(draft(all.clone())?["terms"]["duties"], all);
        check_eq!(
            draft(json!(["technician", "bogus_duty"]))?["terms"]["duties"],
            json!(["technician"])
        );
        let spec = build_content_assist_spec(&ContentAssistSnapshot {
            actor: None,
            family: "npc".to_string(),
            scope: "full".to_string(),
            brief: "Rig technician".to_string(),
            context: json!({}),
            catalog: json!({}),
        });
        check!(
            spec.system
                .contains("Valid crew duties: mining, combat, recovery, technician\n")
        );
        Ok(())
    }

    #[test]
    fn relay_compound_stations_expose_in_catalog_read_and_check()
    -> Result<(), Box<dyn std::error::Error>> {
        with_staff_studio_ctx(|ctx| {
            let catalog = build_catalog_from_world(ctx.w);
            let stations = catalog
                .get("stations")
                .and_then(Value::as_array)
                .ok_or("catalog missing stations array")?;
            check_eq!(stations.len(), 17);

            let mut hub_count = 0_usize;
            let mut relay_count = 0_usize;
            let mut surface_count = 0_usize;
            for st in stations {
                match st.get("category").and_then(Value::as_str) {
                    Some("station") => hub_count += 1,
                    Some("relay_compound") => relay_count += 1,
                    Some("surface_site") => surface_count += 1,
                    other => {
                        return Err(format!("unexpected station category {other:?}").into());
                    }
                }
            }
            check_eq!(hub_count, 6);
            check_eq!(relay_count, 4);
            check_eq!(surface_count, 7);

            for (pack_id, expected_rooms) in [
                ("neighborhood.malapert_exchange", 3_usize),
                ("neighborhood.phobos_exchange", 2_usize),
                ("neighborhood.kirkwood_depot", 2_usize),
                ("neighborhood.mercury_relay", 2_usize),
            ] {
                let entry = stations
                    .iter()
                    .find(|s| s.get("pack_id").and_then(Value::as_str) == Some(pack_id))
                    .ok_or_else(|| format!("missing relay compound {pack_id} in catalog"))?;
                check_eq!(
                    entry.get("category").and_then(Value::as_str),
                    Some("relay_compound")
                );
                check_eq!(
                    entry.get("rooms").and_then(Value::as_array).map(Vec::len),
                    Some(expected_rooms)
                );

                let InvokeResult::ContentStudio(ContentStudioResponse::Document {
                    repo_path,
                    content,
                    ..
                }) = read_document(ctx, pack_id)
                else {
                    return Err(format!("expected Document for {pack_id}").into());
                };
                check_eq!(repo_path, format!("atlas/{pack_id}.json"));
                let InvokeResult::ContentStudio(ContentStudioResponse::Checked {
                    refusals,
                    pack,
                    digest,
                    ..
                }) = check_document(ctx, pack_id, content, false)
                else {
                    return Err(format!("expected Checked for {pack_id}").into());
                };
                check!(refusals.is_empty(), "{pack_id} refusals: {refusals:?}");
                check!(pack.is_some(), "{pack_id} signed pack missing");
                check!(digest.is_some(), "{pack_id} digest missing");
            }
            Ok(())
        })
    }

    #[test]
    fn atlas_region_biome_packs_expose_load_and_validate_cleanly()
    -> Result<(), Box<dyn std::error::Error>> {
        with_staff_studio_ctx(|ctx| {
            let catalog = build_catalog_from_world(ctx.w);
            let packs = catalog
                .get("packs")
                .and_then(Value::as_array)
                .ok_or("catalog missing packs array")?;
            let region_packs: Vec<&str> = packs
                .iter()
                .filter_map(|p| p.get("id").and_then(Value::as_str))
                .filter(|id| id.starts_with("region."))
                .collect();
            check_eq!(region_packs.len(), 15);

            for pack_id in [
                "region.ceres_freeport",
                "region.stickney_yards",
                "region.aitken_highport",
                "region.voltaire_anchorage",
                "region.ligeia_terminal",
                "region.isidis_concession",
                "region.freeport_commons",
                "region.kerwan_floor",
                "region.ahuna_flank",
                "region.juling_shadow",
                "region.occator_rim",
                "region.rheasilvia_commons",
                "region.urvara_reach",
                "region.kirkwood_depot",
                "region.mercury_relay",
            ] {
                check!(
                    region_packs.contains(&pack_id),
                    "expected {pack_id} in catalog.packs"
                );
                let InvokeResult::ContentStudio(ContentStudioResponse::Document {
                    repo_path,
                    content,
                    ..
                }) = read_document(ctx, pack_id)
                else {
                    return Err(format!("expected Document for {pack_id}").into());
                };
                check_eq!(repo_path, format!("atlas/{pack_id}.json"));
                let InvokeResult::ContentStudio(ContentStudioResponse::Checked {
                    refusals,
                    pack,
                    digest,
                    ..
                }) = check_document(ctx, pack_id, content, false)
                else {
                    return Err(format!("expected Checked for {pack_id}").into());
                };
                check!(refusals.is_empty(), "{pack_id} refusals: {refusals:?}");
                check!(pack.is_some(), "{pack_id} signed pack missing");
                check!(digest.is_some(), "{pack_id} digest missing");
            }
            Ok(())
        })
    }

    #[test]
    fn unit_interior_audit_catches_duplicate_exits_and_bad_gauges()
    -> Result<(), Box<dyn std::error::Error>> {
        let broken_def = json!({
            "logistics": {
                "stowage": { "cargo": { "limits": { "si.mass_kg": 1000 } } }
            },
            "interior": {
                "space": "airlock",
                "store": "stowage",
                "rooms": [
                    { "id": "airlock", "name": "Airlock", "kind": "walkable" },
                    { "id": "bridge", "name": "Bridge", "kind": "walkable" },
                    { "id": "stowage", "name": "Stowage", "kind": "store" }
                ],
                "exits": [
                    { "from": "airlock", "to": "bridge", "names": ["Bridge", "Airlock"] },
                    { "from": "bridge", "to": "airlock", "names": ["Airlock", "Bridge"] },
                    { "from": "bridge", "to": "stowage", "names": ["Stow", "Back"] }
                ],
                "gauges": {
                    "cargo": ["bridge", "stowage"],
                    "missing_bay": ["bridge"]
                }
            }
        });
        let interior = broken_def
            .get("interior")
            .and_then(Value::as_object)
            .ok_or("missing interior object")?;
        let mut findings = Vec::new();
        audit_single_unit_interior(
            "tacsim.pack.test_hull",
            "tacsim.unit.test_hull",
            &broken_def,
            interior,
            &mut findings,
        );
        check_eq!(findings.len(), 4);
        Ok(())
    }

    #[test]
    fn studio_hardening_covers_new_rhai_paths_nested_quest_requires_vendor_org_and_conduct_cases()
    -> Result<(), Box<dyn std::error::Error>> {
        // 1. New (non-shipped) .rhai mind script keeps .rhai extension and compiles/signs cleanly
        check_eq!(
            infer_repo_path("minds/custom_escort.rhai"),
            "minds/custom_escort.rhai"
        );
        with_staff_studio_ctx(|ctx| {
            let rhai_doc = json!({
                "kind": "mind_script",
                "repo_path": "minds/custom_escort.rhai",
                "source": "fn think(view, card) { hold(); }\n"
            });
            let InvokeResult::ContentStudio(ContentStudioResponse::Checked {
                repo_path,
                refusals,
                pack,
                digest,
                ..
            }) = check_document(ctx, "minds/custom_escort.rhai", rhai_doc, false)
            else {
                return Err("expected Checked for new .rhai script".into());
            };
            check_eq!(repo_path, "minds/custom_escort.rhai");
            check!(refusals.is_empty(), "unexpected refusals: {refusals:?}");
            check!(pack.is_some());
            check!(digest.is_some());

            // 2. reconcile_requires captures nested prerequisite.completed.quest & turn_in_npc_pack
            let mut quest_doc = json!({
                "manifest": {
                    "id": "tacsim.quests.custom_chain",
                    "version": 1,
                    "kind": "campaign_seed",
                    "requires": []
                },
                "entries": {
                    "quest.chain_step": {
                        "kind": "quest",
                        "def": {
                            "npc": "npc.oduya",
                            "npc_pack": "tacsim.cast.ceres_freeport",
                            "turn_in_npc": "npc.achterberg",
                            "turn_in_npc_pack": "neighborhood.stickney_yards",
                            "prerequisite": {
                                "completed": {
                                    "quest": "tacsim.passengers.stickney/quest.leila_second_reading"
                                }
                            },
                            "title": "Chain Step",
                            "destination": "ceres",
                            "introduction": "Intro.",
                            "completion": "Done.",
                            "checkpoints": []
                        }
                    }
                }
            });
            reconcile_requires(ctx, &mut quest_doc);
            let reqs = quest_doc
                .get("manifest")
                .and_then(|m| m.get("requires"))
                .and_then(Value::as_array)
                .ok_or("missing reconciled requires")?;
            check!(
                reqs.iter()
                    .any(|r| r.get("id").and_then(Value::as_str)
                        == Some("tacsim.passengers.stickney")),
                "expected nested prerequisite.completed.quest pack in requires: {reqs:?}"
            );
            check!(
                reqs.iter().any(|r| r.get("id").and_then(Value::as_str)
                    == Some("neighborhood.stickney_yards")
                    && r.get("version").and_then(Value::as_u64) == Some(5)),
                "expected turn_in_npc_pack in requires: {reqs:?}"
            );
            Ok(())
        })?;

        // 3. code_bound_npcs reports actual vendor org id rather than literal `vendor`
        let bounds = code_bound_npcs();
        let any_generic_vendor = bounds
            .values()
            .flatten()
            .any(|r| r.contains("vendor `vendor` signatory"));
        check!(
            !any_generic_vendor,
            "shipped vendor signatories should cite their vendor org id, not `vendor`"
        );

        // 4. summarize_unit_entry treats explicit `"drive": null` as non-ship
        let ground_null_drive = summarize_unit_entry(
            "tacsim.pack.ground_null",
            "units/ground_null.json",
            "tacsim.unit.ground_null",
            &json!({
                "label": "Ground Null Drive",
                "class": "armour",
                "logistics": { "drive": null, "dry_mass_t": 20 }
            }),
        );
        check_eq!(
            ground_null_drive.get("is_ship").and_then(Value::as_bool),
            Some(false)
        );

        // 5. runtime conduct validator rejects blank or non-string entries in `cases`
        let bad_conduct = json!({
            "format": 1,
            "name": "test",
            "escort": "a",
            "carrier": "b",
            "core": "I",
            "ground": "g",
            "maximum_ms": 1000,
            "seeds": [1],
            "cases": ["valid", ""],
            "escort_cases": ["valid"],
            "transit_cases": ["valid"]
        });
        check!(
            crate::minds::registry::conduct::manifest::validate_conduct_json(
                &bad_conduct.to_string()
            )
            .is_err()
        );

        Ok(())
    }

    #[test]
    fn studio_validators_match_runtime_bounds_and_audit_has_zero_false_unit_look_warnings()
    -> Result<(), Box<dyn std::error::Error>> {
        with_staff_studio_ctx(|ctx| {
            // B-77: relays/service-v1.json rejects priority == standard, bytes_per_unit != 128, burst_units < 8
            let InvokeResult::ContentStudio(ContentStudioResponse::Document {
                content: relay_doc,
                ..
            }) = read_document(ctx, "relays/service-v1.json")
            else {
                return Err("expected relays/service-v1.json".into());
            };
            let mut eq_priority = relay_doc.clone();
            if let Some(retail) = eq_priority.get_mut("retail").and_then(Value::as_object_mut) {
                let std_minor = retail
                    .get("standard_minor")
                    .cloned()
                    .unwrap_or_else(|| json!(100));
                retail.insert("priority_minor".into(), std_minor);
            }
            if let InvokeResult::ContentStudio(ContentStudioResponse::Checked {
                refusals, ..
            }) = check_document(ctx, "relays/service-v1.json", eq_priority, false)
            {
                check!(
                    !refusals.is_empty(),
                    "priority_minor == standard_minor must be refused"
                );
            }
            let mut bad_unit_bytes = relay_doc.clone();
            if let Some(policy) = bad_unit_bytes
                .get_mut("policy")
                .and_then(Value::as_object_mut)
            {
                policy.insert("bytes_per_unit".into(), json!(256));
            }
            if let InvokeResult::ContentStudio(ContentStudioResponse::Checked {
                refusals, ..
            }) = check_document(ctx, "relays/service-v1.json", bad_unit_bytes, false)
            {
                check!(
                    !refusals.is_empty(),
                    "bytes_per_unit != 128 must be refused"
                );
            }
            let mut bad_burst = relay_doc;
            if let Some(policy) = bad_burst.get_mut("policy").and_then(Value::as_object_mut) {
                policy.insert("burst_units".into(), json!(4));
            }
            if let InvokeResult::ContentStudio(ContentStudioResponse::Checked {
                refusals, ..
            }) = check_document(ctx, "relays/service-v1.json", bad_burst, false)
            {
                check!(!refusals.is_empty(), "burst_units < 8 must be refused");
            }

            // B-77: mind envelope rejects unknown keys denied by mush_roll::Envelope
            let InvokeResult::ContentStudio(ContentStudioResponse::Document {
                content: env_doc,
                ..
            }) = read_document(ctx, "minds/house/meridiani_field.envelope.json")
            else {
                return Err("expected meridiani_field.envelope.json".into());
            };
            let mut bad_env = env_doc;
            if let Some(obj) = bad_env.as_object_mut() {
                obj.insert("unexpected_extra_field".into(), json!(true));
            }
            if let InvokeResult::ContentStudio(ContentStudioResponse::Checked {
                refusals, ..
            }) = check_document(
                ctx,
                "minds/house/meridiani_field.envelope.json",
                bad_env,
                false,
            ) {
                check!(
                    !refusals.is_empty(),
                    "unknown key on mind envelope must be refused"
                );
            }

            // B-77: doctrine manifest rejects stale source_sha256 that disagrees with sibling .rhai
            let InvokeResult::ContentStudio(ContentStudioResponse::Document {
                content: man_doc,
                ..
            }) = read_document(ctx, "minds/house/meridiani_field.manifest.json")
            else {
                return Err("expected meridiani_field.manifest.json".into());
            };
            let mut stale_man = man_doc;
            if let Some(obj) = stale_man.as_object_mut() {
                obj.insert("source_sha256".into(), json!("0".repeat(64)));
            }
            if let InvokeResult::ContentStudio(ContentStudioResponse::Checked {
                refusals, ..
            }) = check_document(
                ctx,
                "minds/house/meridiani_field.manifest.json",
                stale_man,
                false,
            ) {
                check!(
                    !refusals.is_empty(),
                    "manifest with mismatched sibling source_sha256 must be refused"
                );
            }

            // B-77 / B-127: proving/scenarios.json refuses deployments with != 6 cells
            let InvokeResult::ContentStudio(ContentStudioResponse::Document {
                content: scen_doc,
                ..
            }) = read_document(ctx, "proving/scenarios.json")
            else {
                return Err("expected proving/scenarios.json".into());
            };
            let mut bad_scen = scen_doc;
            if let Some(arr) = bad_scen
                .pointer_mut("/scenarios/0/red")
                .and_then(Value::as_array_mut)
            {
                arr.push(json!([1, 1]));
            }
            if let InvokeResult::ContentStudio(ContentStudioResponse::Checked {
                refusals, ..
            }) = check_document(ctx, "proving/scenarios.json", bad_scen, false)
            {
                check!(
                    !refusals.is_empty(),
                    "proving scenario with 7 red spawns must be refused"
                );
            }

            // B-135: shipped catalog audit produces zero false ground-unit look warnings
            let InvokeResult::ContentStudio(ContentStudioResponse::Catalog { catalog }) =
                build_catalog(ctx)
            else {
                return Err("expected Catalog".into());
            };
            let look_warnings: Vec<&Value> = catalog
                .pointer("/audit/findings")
                .and_then(Value::as_array)
                .ok_or("the catalog has no /audit/findings")?
                .iter()
                .filter(|f| f.get("category").and_then(Value::as_str) == Some("look"))
                .collect();
            check!(
                look_warnings.is_empty(),
                "shipped catalog should produce zero false look warnings: {look_warnings:?}"
            );

            Ok(())
        })
    }

    #[test]
    fn t7_studio_outputs_pass_real_rust_loaders() -> Result<(), Box<dyn std::error::Error>> {
        with_staff_studio_ctx(|ctx| {
            let fixtures_dir = std::path::Path::new(env!("CARGO_MANIFEST_DIR"))
                .join("tests/support/studio_outputs");

            let json_cases: &[(&str, &str)] = &[
                (
                    "atlas/region.vesta_depot.json",
                    "wizard_station_region.json",
                ),
                ("atlas/neighborhood.vesta_depot.json", "wizard_station.json"),
                ("cast/vesta_depot.json", "wizard_station_cast.json"),
                (
                    "atlas/neighborhood.vesta_depot.json",
                    "editor_station_stamped_wing.json",
                ),
                ("units/test_tank.json", "wizard_unit_tank.json"),
                ("units/test_hauler.json", "wizard_unit_hauler.json"),
                ("weapons/test_railgun.json", "wizard_component_weapon.json"),
                ("sensors/test_jammer.json", "wizard_component_sensor.json"),
                (
                    "space/test_laser_mount.json",
                    "wizard_component_space_mount.json",
                ),
                (
                    "industry/test_alloy_recipe.json",
                    "wizard_component_recipe.json",
                ),
                (
                    "crates/mush-pixel/looks/test_tank_look.json",
                    "wizard_look_centered.json",
                ),
                ("cast/ceres_freeport.json", "editor_cast_npc_terms.json"),
                ("quests/first_steps.json", "editor_quest_updated.json"),
                ("arenas/proving_ground.json", "editor_arena_mirrored.json"),
                ("relays/service-v1.json", "repair_relay_service.json"),
                ("units/line_tank.json", "batch_unit_armor_scaled.json"),
                ("weapons/cannon_105.json", "batch_weapon_scaled.json"),
            ];

            for (doc_id, fixture_file) in json_cases {
                let raw = std::fs::read_to_string(fixtures_dir.join(fixture_file))
                    .map_err(|e| format!("read {fixture_file}: {e}"))?;
                let content: Value =
                    serde_json::from_str(&raw).map_err(|e| format!("parse {fixture_file}: {e}"))?;
                let InvokeResult::ContentStudio(ContentStudioResponse::Checked {
                    refusals, ..
                }) = check_document(ctx, doc_id, content, false)
                else {
                    return Err(format!("expected Checked response for {fixture_file}").into());
                };
                check!(
                    refusals.is_empty(),
                    "T-7 real Rust loader refused {fixture_file} ({doc_id}): {refusals:?}"
                );
            }

            // Starter Rhai mind templates must compile through the real Rhai mind sandbox
            let rhai_cases: &[(&str, &str)] = &[
                ("minds/test_picket.rhai", "mind_starter_picket.rhai"),
                ("minds/test_miner.rhai", "mind_starter_miner.rhai"),
                ("minds/test_escort.rhai", "mind_starter_escort.rhai"),
            ];
            for (doc_id, fixture_file) in rhai_cases {
                let source = std::fs::read_to_string(fixtures_dir.join(fixture_file))
                    .map_err(|e| format!("read {fixture_file}: {e}"))?;
                let content = json!({ "source": source });
                let InvokeResult::ContentStudio(ContentStudioResponse::Checked {
                    refusals, ..
                }) = check_document(ctx, doc_id, content, false)
                else {
                    return Err(format!("expected Checked response for {fixture_file}").into());
                };
                check!(
                    refusals.is_empty(),
                    "T-7 real Rhai compiler refused {fixture_file} ({doc_id}): {refusals:?}"
                );
            }

            Ok(())
        })
    }

    #[test]
    fn t8_pin_engine_formulas_used_by_studio_simulators() -> Result<(), Box<dyn std::error::Error>>
    {
        // Pin resolution.json hit curve (B-131, B-136)
        let res_val: Value = serde_json::from_str(crate::definitions::content::RESOLUTION_JSON)?;
        let raw_def = res_val
            .pointer("/entries/tacsim.resolution.stock/def")
            .ok_or("missing stock resolution entry")?;
        let def: crate::definitions::resolution::ResolutionDef =
            serde_json::from_value(raw_def.clone())?;
        check_eq!(def.p_min, 10);
        check_eq!(def.p_max, 950);
        check_eq!(def.hit_permille(0), 10);
        check_eq!(def.hit_permille(875), 300);
        check_eq!(def.hit_permille(16_000), 950);

        // Pin beam-vs-armor permille (B-131)
        check_eq!(crate::arena::damage::BEAM_ARMOR_PERMILLE, 200);

        // Pin two-pod ECM stacking + ECCM recovery order (B-136)
        let two_pod_sig = (150_u32 * 150_u32) / 1000;
        check_eq!(two_pod_sig, 22);
        let stacked = crate::arena::perception::Jamming {
            attenuation_cost: 50,
            signature_permille: two_pod_sig,
        };
        let recovered = stacked.recovered(Some(crate::arena::perception::Eccm {
            attenuation_recovery: 25,
            signature_recovery_permille: 75,
        }));
        check_eq!(recovered.budget(40), 15);
        check!(
            recovered.budget(40) < 25,
            "2 pods + Mk1 filter must not pierce light woods (25)"
        );
        check_eq!(recovered.scale(540_000), 52_380);

        // Pin shipped market/goods.json provisions ration & hull kit count (B-135, B-136)
        let goods = goods_table()?;
        let prov = goods
            .goods
            .iter()
            .find(|g| g.id.as_str() == "provisions")
            .ok_or("missing provisions good")?;
        let prov_mass = prov
            .measures
            .iter()
            .find(|(k, _)| k.as_str() == "si.mass_kg")
            .map(|(_, v)| *v);
        let prov_vol = prov
            .measures
            .iter()
            .find(|(k, _)| k.as_str() == "si.volume_l")
            .map(|(_, v)| *v);
        check_eq!(prov_mass, Some(4));
        check_eq!(prov_vol, Some(10));
        let kit_count = goods
            .goods
            .iter()
            .filter(|g| g.stowage.as_str() == "stow.kit")
            .count();
        check!(
            kit_count >= 17,
            "expected at least 17 hull kits, got {kit_count}"
        );

        Ok(())
    }

    /// 53a, B-047: raising the region raises the station that pins it, so the packs that pin the
    /// station must follow in the same answer; the set would not load without them.
    #[test]
    fn a_cascade_reaches_every_dependent_and_leaves_no_old_pin()
    -> Result<(), Box<dyn std::error::Error>> {
        let target = "region.ceres_freeport";
        let shipped: BTreeMap<&str, Value> = shipped_docs()
            .into_iter()
            .filter_map(|spec| Some((spec.id, serde_json::from_str(spec.bytes).ok()?)))
            .collect();
        let mut doc = shipped.get(target).ok_or("the region ships")?.clone();
        let version = doc
            .pointer("/manifest/version")
            .and_then(Value::as_u64)
            .ok_or("the region has a version")?;
        *doc.pointer_mut("/manifest/version").ok_or("version")? = json!(version + 1);
        let pack: mush_content::Pack = serde_json::from_value(doc.clone())?;
        let cascade = compute_cascade(&pack);

        let mut after = shipped.clone();
        after.insert(target, doc);
        let mut changed = BTreeSet::from([target.to_owned()]);
        for dep in &cascade {
            let id = dep.get("id").and_then(Value::as_str).ok_or("id")?;
            let (key, before) = shipped.get_key_value(id).ok_or("a shipped pack")?;
            check!(changed.insert(id.to_owned()), "{id} is in the answer once");
            check_eq!(dep.get("baseline"), Some(before));
            let signed = dep.get("pack").ok_or("pack")?.clone();
            mush_content::load_pack(&signed.to_string())?;
            after.insert(*key, signed);
        }
        let pins = |docs: &BTreeMap<&str, Value>, id: &str| -> Vec<(String, u64)> {
            docs.get(id)
                .and_then(|doc| doc.pointer("/manifest/requires")?.as_array().cloned())
                .unwrap_or_default()
                .iter()
                .filter_map(|req| {
                    Some((
                        req.get("id")?.as_str()?.to_owned(),
                        req.get("version")?.as_u64()?,
                    ))
                })
                .collect()
        };
        for id in shipped.keys() {
            for (needs, pinned) in pins(&after, id) {
                if changed.contains(&needs) {
                    let now = after
                        .get(needs.as_str())
                        .and_then(|doc| doc.pointer("/manifest/version")?.as_u64());
                    check_eq!(Some(pinned), now, "{id} pins {needs}");
                }
            }
        }
        // At least one of them does not pin the region itself.
        check!(
            changed
                .iter()
                .any(|id| id != target && pins(&shipped, id).iter().all(|(n, _)| n != target)),
            "no second level in {changed:?}"
        );
        Ok(())
    }
}
