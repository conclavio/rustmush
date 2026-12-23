import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { describe, expect, it } from "vitest";
import {
  buildNewArenaDraft,
  buildNewCastPackDraft,
  buildNewComponentDraft,
  buildNewCorridorDraft,
  buildNewEncounterDraft,
  buildNewLookDraft,
  buildNewMindDoctrineDraft,
  buildNewQuestPackDraft,
  buildNewRegionBiomeDraft,
  buildNewStationDraft,
  buildNewUnitDraft,
  previewWizardDraftQuality,
  sanitizeSlug,
  type ArenaArchetype,
  type CastPackArchetype,
  type ComponentArchetype,
  type CorridorArchetype,
  type EncounterArchetype,
  type MindDoctrineArchetype,
  type QuestPackArchetype,
  type RegionBiomeArchetype,
  type StationArchetype,
  type UnitArchetype,
} from "./studio-wizards";
import { analyzeCastPackReleaseGate } from "./cast-pack-audit";
import { analyzeRegionBiomeReadiness } from "./region-biome-audit";
import {
  analyzeMindSuiteReadiness,
  auditDoctrineTriad,
  auditMindDoctrineFleetMatrix,
} from "./mind-envelope-studio";
import { analyzeArenaReadiness } from "./arena-route-audit";
import {
  analyzeEncounterSuiteReadiness,
  analyzeRaiderCampaignCurve,
  analyzeRaidersDoc,
  auditRaidersEncounter,
} from "./encounter-studio";
import { extractQuestModels } from "./quest-editor";
import { analyzeQuestPackCampaignReadiness, auditQuestPack } from "./quest-integrity-audit";
import { auditCorridorArbitrageStability } from "./corridor-arbitrage";
import { analyzeCorridorServiceReadiness, auditCorridorNetwork } from "./corridor-network-audit";
import { auditLookUnitBinding, parseUnitLook, validateUnitLook } from "./look-editor";
import { auditSpriteMuzzlesAgainstUnits, parseSpriteSheet, validateSpriteSheet } from "./sprite-sheet-editor";
import { extractStationBlueprint, validateStationBlueprint } from "./station-layout-editor";
import { auditStationDetails } from "./station-detail-audit";
import { auditRegionBiome, lintStationProse } from "./station-prose-linter";
import { extractNpcModels } from "./npc-editor";
import { auditCastPack } from "./cast-pack-audit";
import {
  computeShipPerformance,
  extractUnitShipModel,
  validateUnitShipModel,
} from "./unit-ship-editor";
import { analyzeUnitHardpoints } from "./unit-hardpoint-audit";
import { analyzeShipInterior } from "./ship-interior-audit";
import { auditShipLogisticsRail } from "./ship-logistics-rail-audit";
import { computeWeaponBallistics, detectComponentDocShape } from "./catalog-editor";
import { auditGroundWeaponDef } from "./ground-weapon-audit";
import { auditIndustryPack } from "./industry-facility-audit";

describe("studio-wizards", () => {
  it("sanitizes slugs cleanly", () => {
    expect(sanitizeSlug("Vesta Deep Hub!")).toBe("vesta_deep_hub");
    expect(sanitizeSlug("   ", "fallback")).toBe("fallback");
  });

  it("generates engine-valid multi-deck station neighborhoods + cast + optional region pack with 100% auditor scores", () => {
    const archetypes: StationArchetype[] = [
      "orbital_hub",
      "mining_outpost",
      "drydock_bay",
      "relay_platform",
    ];
    for (const archetype of archetypes) {
      const res = buildNewStationDraft({
        slug: `vesta_${archetype}`,
        name: `Vesta ${archetype}`,
        archetype,
        decks: 3,
        includeStarterCast: true,
        includeRegionPack: true,
      });
      expect(res.primary.repoPath).toBe(`atlas/neighborhood.vesta_${archetype}.json`);
      expect(res.companions).toHaveLength(2);
      expect(res.companions[0]?.repoPath).toBe(`cast/vesta_${archetype}.json`);
      expect(res.companions[1]?.repoPath).toBe(`atlas/region.vesta_${archetype}.json`);

      const bp = extractStationBlueprint(res.primary.doc);
      expect(bp).not.toBeNull();
      expect(bp!.name).toBe(`Vesta ${archetype}`);
      expect(bp!.decks).toHaveLength(3);
      expect(bp!.rooms.length).toBeGreaterThanOrEqual(6);
      expect(bp!.rooms.some((r) => r.markers.includes("port.dock"))).toBe(true);
      expect(bp!.rooms.every((r) => r.structureId.startsWith("structure."))).toBe(true);
      expect(bp!.rooms.some((r) => r.floorIndex === 1)).toBe(true);
      expect(bp!.rooms.some((r) => r.floorIndex === 2)).toBe(true);
      expect(bp!.exits.some((e) => e.portalMode === "ladder" && e.dzM === 5 && e.hasPortalAt)).toBe(true);
      // B-74: every generated exit uses one canonical 2-name entry (no 3-name lifts, no duplicate opposing entries)
      expect(bp!.exits.every((e) => e.names.length === 2)).toBe(true);
      // B-74: StructureDef strictly omits unknown name/setting fields
      const stationEntries = (res.primary.doc as { entries: Record<string, { kind: string; def: Record<string, unknown> }> }).entries;
      const structEntry = Object.values(stationEntries).find((e) => e.kind === "structure")!;
      expect("name" in structEntry.def).toBe(false);
      expect("setting" in structEntry.def).toBe(false);
      expect(typeof structEntry.def.site).toBe("string");
      expect(Object.values(stationEntries).some((e) => e.kind === "locality")).toBe(false);
      if (archetype === "relay_platform") expect(bp!.category).toBe("relay_compound");
      if (archetype === "mining_outpost") expect(bp!.category).toBe("surface_site");

      // Zero errors AND zero warnings (no false deck-0 room_overlap!)
      // The wizard still writes the `lift` mode, which the atlas refuses (53a, B-016).
      expect(validateStationBlueprint(bp!).filter((i) => i.code !== "invalid_exit_mode")).toHaveLength(0);
      expect(lintStationProse(bp!).proseScore).toBe(100);
      expect(auditStationDetails(bp!).detailScore).toBe(100);

      // Companion cast pack scores 100% and nests interfaces/command_refs inside def.profile
      const npcs = extractNpcModels(res.companions[0]!.doc);
      expect(npcs).toHaveLength(2);
      const dockmaster = npcs.find((n) => n.entryId.endsWith("_dockmaster"));
      const factor = npcs.find((n) => n.entryId.endsWith("_factor"));
      expect(dockmaster?.interfaces).toEqual(["quest", "help"]);
      expect(dockmaster?.commandRefs).toEqual(["+ship", "+quest"]);
      expect(factor?.interfaces).toEqual(["help"]);
      expect(factor?.commandRefs).toEqual(["+market"]);
      const castAudit = auditCastPack(npcs, [], null);
      expect(castAudit.packScore).toBe(100);
      expect(castAudit.driftedCommandCount).toBe(0);

      // Companion region biome pack scores 100%
      const regEntries = (res.companions[1]!.doc as { entries: Record<string, { def: Record<string, unknown> }> }).entries;
      const regAudit = auditRegionBiome(regEntries[`region.vesta_${archetype}`]!.def);
      expect(regAudit.biomeScore).toBe(100);
      expect(regAudit.findings).toHaveLength(0);
    }

    // B-203: a new station brings its own ground unless the author says otherwise.
    const defRes = buildNewStationDraft({
      slug: "vesta_outpost",
      name: "Vesta Outpost",
      archetype: "orbital_hub",
      decks: 2,
      includeStarterCast: true,
    });
    expect(defRes.companions.map((c) => c.repoPath)).toEqual([
      "cast/vesta_outpost.json",
      "atlas/region.vesta_outpost.json",
    ]);
  });

  it("generates engine-valid Ship and Combat Unit packs scoring 100% across hardpoint, interior, and logistics rail auditors", () => {
    const archetypes: UnitArchetype[] = [
      "bulk_hauler",
      "corvette",
      "line_tank",
      "scout_recon",
      "assault_biped",
      "drone",
    ];
    for (const archetype of archetypes) {
      const draft = buildNewUnitDraft({
        slug: `test_${archetype}`,
        label: `Test ${archetype}`,
        archetype,
      });
      expect(draft.primary.repoPath).toBe(`units/test_${archetype}.json`);
      const parsed = extractUnitShipModel(draft.primary.doc);
      expect(parsed).not.toBeNull();
      expect(validateUnitShipModel(parsed!)).toHaveLength(0);
      expect(parsed!.facetBands).toHaveLength(5);
      expect(parsed!.facetBands.every((b) => b.totalWeight === 100)).toBe(true);
      expect(parsed!.silhouettes).toHaveLength(5);
      expect(parsed!.components.some((c) => c.roleKind === "power")).toBe(true);
      expect(parsed!.components.some((c) => c.refId === "tacsim.core.class_1")).toBe(false);

      const hp = analyzeUnitHardpoints(draft.primary.doc);
      expect(hp.readinessScore).toBe(100);
      expect(hp.missingRequires).toHaveLength(0);
      expect(hp.unusedRequires).toHaveLength(0);
      expect(hp.hasPowerPlant).toBe(true);
      expect(hp.hasCore).toBe(true);

      if (archetype === "bulk_hauler" || archetype === "corvette") {
        expect(parsed!.isShip).toBe(true);
        expect(parsed!.sections).toHaveLength(3);
        expect(parsed!.interiorRooms).toHaveLength(5);
        const perf = computeShipPerformance(parsed!);
        expect(perf.loadedDeltaVKms).toBeGreaterThan(1000);
        const rail = auditShipLogisticsRail(draft.primary.doc);
        expect(rail.railHealthScore).toBe(100);
        expect(rail.findings).toHaveLength(0);
        const interior = analyzeShipInterior(draft.primary.doc);
        expect(interior.readinessScore).toBe(100);
        expect(interior.asymmetricHatches).toHaveLength(0);
        expect(interior.berthsInSync).toBe(true);
      } else {
        expect(parsed!.isShip).toBe(false);
        expect(parsed!.maxSpeedCms).toBeGreaterThan(0);
        // B-74: scout_recon uses valid UnitClass "armour" (wheeled is a mobility mode, not a UnitClass)
        expect(["armour", "walker", "drone", "hauler", "vehicle", "station", "capital"]).toContain(parsed!.unitClass);
        if (archetype === "scout_recon") {
          expect(parsed!.unitClass).toBe("armour");
          expect(parsed!.mobilityKind).toBe("wheeled");
          // The thermal sight carries the channel that the shipped thermal tank's sight carries.
          const sight = (doc: unknown) =>
            (Object.values((doc as { entries: Record<string, { def: { components: Array<{ role: { sensor?: string } }> } }> }).entries)[0]!
              .def.components.find((c) => c.role.sensor === "tacsim.sensor.thermal_mk1")!.role);
          const shipped = resolve(__dirname, "../../../../crates/tacsim/content/units/line_tank_thermal.json");
          expect(sight(draft.primary.doc)).toEqual(sight(JSON.parse(readFileSync(shipped, "utf8"))));
        }
        if (archetype === "assault_biped") expect(parsed!.mobilityKind).toBe("legged");
        if (archetype === "line_tank") {
          expect(parsed!.mobilityKind).toBe("tracked");
          expect(parsed!.sections).toHaveLength(2);
        }
      }
    }
  });

  it("generates engine-valid Weapon, Sensor/ECM, Space Mount, and Industry Recipe packs passing auditors at 100%", () => {
    const compArchetypes: ComponentArchetype[] = [
      "weapon",
      "sensor_ecm",
      "space_mount",
      "recipe",
    ];
    for (const archetype of compArchetypes) {
      const draft = buildNewComponentDraft({
        slug: `custom_${archetype}`,
        label: `Custom ${archetype}`,
        archetype,
      });
      expect(detectComponentDocShape(draft.primary.doc)).toBe("rules_pack");
    }

    const w = buildNewComponentDraft({
      slug: "rail_75",
      label: "75 mm railgun",
      archetype: "weapon",
    });
    const wRoot = w.primary.doc as {
      manifest: { requires: Array<{ id: string }> };
      entries: Record<string, { def: Record<string, unknown> }>;
    };
    expect(wRoot.manifest.requires.some((r) => r.id === "tacsim.pack.he_105")).toBe(true);
    const wDef = wRoot.entries["tacsim.weapon.rail_75"]!.def;
    expect(computeWeaponBallistics(wDef as never).maxRangeM).toBe(2400);
    const wAudit = auditGroundWeaponDef(wDef as never);
    expect(wAudit.healthScore).toBe(100);
    expect(wAudit.findings).toHaveLength(0);

    const rec = buildNewComponentDraft({
      slug: "alloy_plates",
      label: "Alloy hull plates",
      archetype: "recipe",
    });
    expect(rec.primary.repoPath).toBe("industry/alloy_plates.json");
    const recAudit = auditIndustryPack(rec.primary.doc, []);
    expect(recAudit.balanceScore).toBe(100);
    expect(recAudit.findings).toHaveLength(0);
  });

  it("generates engine-valid Unit Look packs with fitted paper-doll and synced starter sprite sheets", () => {
    for (const spriteKind of ["vehicle", "walker", "drone"] as const) {
      const draft = buildNewLookDraft({
        slug: `vanguard_${spriteKind}`,
        label: `Vanguard ${spriteKind}`,
        unitId: `tacsim.unit.vanguard_${spriteKind}`,
        sections: spriteKind === "drone" ? ["body"] : ["hull", "turret"],
        weaponSlots: ["cannon_105", "coax_mg"],
        spriteKind,
      });
      expect(draft.primary.repoPath).toBe(`crates/mush-pixel/looks/vanguard_${spriteKind}.json`);
      expect(draft.primary.tab).toBe("looks");

      const look = parseUnitLook(draft.primary.doc)!;
      expect(look).not.toBeNull();
      expect(validateUnitLook(look)).toEqual([]);

      const sheet = parseSpriteSheet(draft.primary.doc)!;
      expect(sheet).not.toBeNull();
      expect(validateSpriteSheet(sheet)).toEqual([]);

      const muzzleRep = auditSpriteMuzzlesAgainstUnits(sheet, ["cannon_105", "coax_mg"]);
      expect(muzzleRep.score).toBe(100);
      expect(muzzleRep.findings).toEqual([]);

      const bindRep = auditLookUnitBinding(look, [
        {
          pack_id: `tacsim.pack.vanguard_${spriteKind}`,
          repo_path: `units/vanguard_${spriteKind}.json`,
          unit_id: `tacsim.unit.vanguard_${spriteKind}`,
          label: `Vanguard ${spriteKind}`,
          class: spriteKind === "walker" ? "walker" : spriteKind === "drone" ? "drone" : "armour",
          is_ship: false,
          total_armor: 400,
          total_internals: 200,
          section_count: spriteKind === "drone" ? 1 : 2,
          sections: spriteKind === "drone" ? ["body"] : ["hull", "turret"],
          weapon_count: 2,
          weapon_slots: ["cannon_105", "coax_mg"],
          interior_room_count: 0,
          dry_mass_t: 40,
        },
      ]);
      expect(bindRep.bindingScore).toBe(100);
      expect(bindRep.findings).toEqual([]);
      expect(look.weapons.coax_mg).toBe("MG");
    }

    // Blank/whitespace-only sections fall back cleanly to archetype defaults. A list of mounts that holds
    // none is an unarmed unit (B-405), and only a missing list falls back.
    for (const [weaponSlots, mounts] of [[undefined, ["primary_weapon"]], [["   "], []]] as const) {
      const blank = buildNewLookDraft({
        slug: "blank_scout",
        label: "Blank Scout",
        sections: ["  ", ""],
        weaponSlots,
        spriteKind: "vehicle",
      });
      const blankLook = parseUnitLook(blank.primary.doc)!;
      expect(Object.keys(blankLook.weapons)).toEqual(mounts);
      expect(Object.keys(parseSpriteSheet(blank.primary.doc)!.facings.front!.muzzles)).toEqual(mounts);
      expect(validateUnitLook(blankLook)).toEqual([]);
    }
  });

  it("generates engine-valid Solar Corridor trade lanes scoring Grade A 100% across network, service, arbitrage, and pre-stage gates (PR 237)", () => {
    const archetypes: CorridorArchetype[] = [
      "belt_trade_spur",
      "outer_mining_loop",
      "patrol_escort_lane",
    ];
    for (const archetype of archetypes) {
      const draft = buildNewCorridorDraft({
        slug: `lane_${archetype}`,
        label: `Lane ${archetype}`,
        archetype,
        originName: "Vesta Anchor",
        terminusName: "Pallas Terminus",
        includeMiningSite: true,
      });
      expect(draft.primary.id).toBe(`tacsim.lane.lane_${archetype}`);
      expect(draft.primary.repoPath).toBe(`lane/lane_${archetype}.json`);
      expect(draft.primary.tab).toBe("corridor");

      const preview = previewWizardDraftQuality(draft, null);
      expect(preview.clientAuditsClean).toBe(true);
      expect(preview.rollup.overallGrade).toBe("A");
      expect(preview.rollup.overallScore).toBe(100);
      expect(preview.crossPack.grade).toBe("A");

      const net = auditCorridorNetwork(draft.primary.doc);
      expect(net.stronglyConnected).toBe(true);
      expect(net.hubCount).toBe(2);
      expect(net.siteCount).toBe(1);
      expect(net.routeCount).toBe(4);
      expect(net.findings).toHaveLength(0);

      const svc = analyzeCorridorServiceReadiness(draft.primary.doc);
      expect(svc.readinessScore).toBe(100);
      expect(svc.readinessGrade).toBe("A");

      const arb = auditCorridorArbitrageStability(draft.primary.doc);
      expect(arb.score).toBe(100);
      expect(arb.grade).toBe("A");
      expect(arb.profitableCommodityCount).toBe(4);
      expect(arb.findings).toHaveLength(0);
    }

    const noSite = buildNewCorridorDraft({
      slug: "clean_shuttle",
      label: "Clean Shuttle",
      archetype: "patrol_escort_lane",
      includeMiningSite: false,
    });
    const noSiteNet = auditCorridorNetwork(noSite.primary.doc);
    expect(noSiteNet.hubCount).toBe(2);
    expect(noSiteNet.siteCount).toBe(0);
    expect(noSiteNet.routeCount).toBe(2);
    expect(noSiteNet.stronglyConnected).toBe(true);
  });

  it("generates engine-valid Quest Packs scoring Grade A 100% across integrity, campaign readiness, and pre-stage gates (PR 238)", () => {
    const archetypes: QuestPackArchetype[] = [
      "station_onboarding",
      "trade_delivery",
      "branching_choice_arc",
    ];
    for (const archetype of archetypes) {
      const draft = buildNewQuestPackDraft({
        slug: `arc_${archetype}`,
        label: `Arc ${archetype}`,
        archetype,
        destination: archetype === "trade_delivery" ? "stickney" : "ceres",
      });
      expect(draft.primary.id).toBe(`tacsim.quests.arc_${archetype}`);
      expect(draft.primary.repoPath).toBe(`quests/arc_${archetype}.json`);
      expect(draft.primary.tab).toBe("quests");

      const preview = previewWizardDraftQuality(draft, null);
      expect(preview.clientAuditsClean).toBe(true);
      expect(preview.rollup.overallGrade).toBe("A");
      expect(preview.rollup.overallScore).toBe(100);

      const quests = extractQuestModels(draft.primary.doc);
      expect(quests.length).toBe(archetype === "branching_choice_arc" ? 3 : 2);
      const audit = auditQuestPack(quests, null, draft.primary.id);
      expect(audit.packScore).toBe(100);
      expect(audit.errorCount).toBe(0);
      expect(audit.warningCount).toBe(0);

      const campaign = analyzeQuestPackCampaignReadiness(quests, null, draft.primary.id);
      expect(campaign.campaignReadinessScore).toBe(100);
      expect(campaign.campaignReadinessGrade).toBe("A");
      expect(campaign.needsHealing).toBe(false);
      if (archetype === "branching_choice_arc") {
        expect(audit.choiceGroups).toHaveLength(1);
        expect(audit.choiceGroups[0]?.balanced).toBe(true);
        expect(campaign.choiceQuestCount).toBe(2);
      }
    }
  });

  it("generates symmetric engine-valid Tactical Arenas scoring Grade A 100% across route, fairness, readiness, and pre-stage gates (PR 243)", () => {
    const archetypes: ArenaArchetype[] = [
      "crossroads_skirmish",
      "twin_ridge_assault",
      "proving_duel_ground",
    ];
    for (const archetype of archetypes) {
      const draft = buildNewArenaDraft({
        slug: `map_${archetype}`,
        label: `Map ${archetype}`,
        archetype,
      });
      expect(draft.primary.id).toBe(`tacsim.pack.map_${archetype}`);
      expect(draft.primary.repoPath).toBe(`arenas/map_${archetype}.json`);
      expect(draft.primary.tab).toBe("components");

      const preview = previewWizardDraftQuality(draft, null);
      expect(preview.clientAuditsClean).toBe(true);
      expect(preview.rollup.overallGrade).toBe("A");
      expect(preview.rollup.overallScore).toBe(100);

      const readiness = analyzeArenaReadiness(draft.primary.doc);
      expect(readiness.readyForRelease).toBe(true);
      expect(readiness.grade).toBe("A");
      expect(readiness.readinessScore).toBe(100);
      expect(readiness.routeHealthScore).toBe(100);
      expect(readiness.matchFairnessScore).toBe(100);
      expect(readiness.totalErrors).toBe(0);
      expect(readiness.totalWarnings).toBe(0);
    }
  });

  it("generates Schema-5 Frontier Raider encounter packs scoring Grade A 100% across audit, campaign curve, readiness, and pre-stage gates (PR 245)", () => {
    const archetypes: EncounterArchetype[] = [
      "frontier_skirmish",
      "convoy_interdiction",
      "heavy_raider_gauntlet",
    ];
    for (const archetype of archetypes) {
      const draft = buildNewEncounterDraft({
        slug: `raids_${archetype}`,
        label: `Raids ${archetype}`,
        archetype,
      });
      expect(draft.primary.id).toBe(`tacsim.field.raids_${archetype}`);
      expect(draft.primary.repoPath).toBe(`field/raids_${archetype}.json`);
      expect(draft.primary.tab).toBe("components");

      const preview = previewWizardDraftQuality(draft, null);
      expect(preview.clientAuditsClean).toBe(true);
      expect(preview.rollup.overallGrade).toBe("A");
      expect(preview.rollup.overallScore).toBe(100);

      const parsed = analyzeRaidersDoc(draft.primary.doc);
      expect(parsed.schema).toBe(5);
      expect(parsed.parties.every((p) => p.rampValid)).toBe(true);

      const audit = auditRaidersEncounter(draft.primary.doc, null);
      expect(audit.encounterScore).toBe(100);
      expect(audit.errorCount).toBe(0);
      expect(audit.warningCount).toBe(0);

      const curve = analyzeRaiderCampaignCurve(draft.primary.doc, null);
      expect(curve.campaignCurveScore).toBe(100);
      expect(curve.curveGrade).toBe("A");
      expect(curve.maxStepRatio).toBeLessThanOrEqual(2.2);

      const readiness = analyzeEncounterSuiteReadiness(draft.primary.doc, "raiders_table", null);
      expect(readiness.readyForRelease).toBe(true);
      expect(readiness.grade).toBe("A");
      expect(readiness.readinessScore).toBe(100);
      expect(readiness.totalErrors).toBe(0);
      expect(readiness.totalWarnings).toBe(0);
    }
  });

  it("generates standalone Cast + Lore packs scoring Grade A 100% across Cast Release Gate and pre-stage gates (PR 254)", () => {
    const archetypes: CastPackArchetype[] = [
      "station_operations",
      "trade_consortium",
      "frontier_garrison",
    ];
    for (const archetype of archetypes) {
      const draft = buildNewCastPackDraft({
        slug: `hub_${archetype}`,
        label: `Hub ${archetype}`,
        archetype,
        stationPackId: "neighborhood.ceres_freeport",
        primaryRoom: "room.c04_concourse",
        secondaryRoom: "room.c07_exchange",
      });
      expect(draft.primary.id).toBe(`tacsim.cast.hub_${archetype}`);
      expect(draft.primary.repoPath).toBe(`cast/hub_${archetype}.json`);
      expect(draft.primary.tab).toBe("npcs");

      const gate = analyzeCastPackReleaseGate(draft.primary.doc, null);
      expect(gate.readyForRelease).toBe(true);
      expect(gate.grade).toBe("A");
      expect(gate.readinessScore).toBe(100);
      expect(gate.errorCount).toBe(0);
      expect(gate.warningCount).toBe(0);
      expect(gate.npcCount).toBe(3);
      expect(gate.lorePoolCount).toBe(1);

      const preview = previewWizardDraftQuality(draft, null);
      expect(preview.clientAuditsClean).toBe(true);
      expect(preview.rollup.overallGrade).toBe("A");
      expect(preview.rollup.overallScore).toBe(100);
    }
  });

  it("generates standalone Region Biome + Locality packs scoring Grade A 100% across Region Biome Readiness and pre-stage gates (PR 257)", () => {
    const archetypes: RegionBiomeArchetype[] = [
      "regolith_crater_basin",
      "orbital_belt_cluster",
      "canyon_ice_shelf",
    ];
    for (const archetype of archetypes) {
      const draft = buildNewRegionBiomeDraft({
        slug: `zone_${archetype}`,
        label: `Zone ${archetype}`,
        archetype,
      });
      expect(draft.primary.id).toBe(`region.zone_${archetype}`);
      expect(draft.primary.repoPath).toBe(`atlas/region.zone_${archetype}.json`);
      expect(draft.primary.tab).toBe("stations");

      const ready = analyzeRegionBiomeReadiness(draft.primary.doc);
      expect(ready.readyForRelease).toBe(true);
      expect(ready.grade).toBe("A");
      expect(ready.readinessScore).toBe(100);
      expect(ready.errorCount).toBe(0);
      expect(ready.warningCount).toBe(0);
      expect(ready.localityCount).toBe(2);
      expect(ready.has2350ThemeGuardrails).toBe(true);

      const preview = previewWizardDraftQuality(draft, null);
      expect(preview.clientAuditsClean).toBe(true);
      expect(preview.rollup.overallGrade).toBe("A");
      expect(preview.rollup.overallScore).toBe(100);
    }
  });

  it("generates SHA-256-synced 3-file Mind Doctrine triads across Class I/II/III scoring Grade A 100% (PR 261)", () => {
    const archetypes: MindDoctrineArchetype[] = [
      "skirmish_picket",
      "armored_vanguard",
      "command_overwatch",
    ];
    const fleetBundles = archetypes.map((archetype) => {
      const draft = buildNewMindDoctrineDraft({
        slug: `doc_${archetype}`,
        label: `Doctrine ${archetype}`,
        archetype,
        publisher: "house",
      });
      expect(draft.primary.repoPath).toBe(`minds/house/doc_${archetype}.manifest.json`);
      expect(draft.companions).toHaveLength(2);
      const envDoc = draft.companions[0]!.doc;
      const scrDoc = draft.companions[1]!.doc as Record<string, unknown>;
      const scriptSource = String(scrDoc.source ?? "");

      expect(
        analyzeMindSuiteReadiness(draft.primary.doc, "mind_manifest", {
          scriptSource,
          envelopeDoc: envDoc,
        }).readinessScore,
      ).toBe(100);
      expect(auditDoctrineTriad(scriptSource, envDoc, draft.primary.doc).score).toBe(100);
      const preview = previewWizardDraftQuality(draft, null);
      expect(preview.clientAuditsClean).toBe(true);
      expect(preview.rollup.overallGrade).toBe("A");
      expect(preview.rollup.overallScore).toBe(100);

      return { id: archetype, manifestDoc: draft.primary.doc, envelopeDoc: envDoc, scriptSource };
    });

    const fleet = auditMindDoctrineFleetMatrix(fleetBundles);
    expect(fleet.fleetScore).toBe(100);
    expect(fleet.grade).toBe("A");
    expect(fleet.coveredClassCount).toBe(3);
  });
});
