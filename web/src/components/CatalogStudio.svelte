<script lang="ts">
  // Components, Ballistics, Space Mounts/Fits, Industry BOM, Workshop Tariff,
  // Cab Templates, Mining Tools, Goods & Resources Studio.
  import type { JsonValue } from "$lib/proto";
  import type { CatalogData } from "$lib/content/store";
  import type { StagedWorkspaceFile } from "$lib/content/workspace-pr";
  import {
    addRecipeLine,
    addSpaceFitMount,
    addWeaponBand,
    computeDispersionConeGeometry,
    computeHoldStowage,
    computeRecipeEconomics,
    computeSensorProfile,
    computeToolRoleSummary,
    computeWeaponBallistics,
    computeWorkshopTariffPreview,
    detectComponentDocShape,
    duplicateCabTemplate,
    duplicateGoodRow,
    duplicateRulesPackEntry,
    isLaserSpaceMountId,
    nextUniqueMountId,
    parseSpaceMountSummary,
    removeCabTemplate,
    removeGoodRow,
    removeRecipeLine,
    removeRulesPackEntry,
    removeSpaceFitMount,
    removeWeaponBand,
    spaceMountMagazineCap,
    toggleCabTemplateUnit,
    updateCabTemplateLogistics,
    updateGoodRow,
    updateRecipeLine,
    updateRulesPackEntryDef,
    updateSpaceFitMount,
    updateSpaceMountFamily,
    updateToolRoleParams,
    updateWeaponBand,
    updateWorkshopTariff,
  } from "$lib/content/catalog-editor";
  import {
    type EconomyNetworkPackInput,
    auditCatalogEconomyNetwork,
    auditSupplyChainResilience,
    buildSupplyChainGraph,
    expandSupplyChainBom,
    isGoodsTableDoc,
    isRecipePackDoc,
    rebalanceUnderwaterRecipes,
  } from "$lib/content/supply-chain-graph";
  import {
    INDUSTRY_RECIPE_PRESETS,
    analyzeIndustryPackReadiness,
    autoBalanceAllRecipeWorkUnits,
    healIndustryPackFull,
    rebalanceRecipeWorkUnits,
    repairIndustryPack,
    stampIndustryRecipePreset,
  } from "$lib/content/industry-facility-audit";
  import {
    HULL_LAYUP_PRESETS,
    analyzeHullLayupReadiness,
    healHullLayupFleetPack,
    repairHullLayupPack,
    stampHullLayupPreset,
  } from "$lib/content/hull-layup-audit";
  import {
    SPACE_FIT_PRESETS,
    type SpaceOrdnanceCatalogPackInput,
    analyzeSpaceFit,
    analyzeSpaceFitPackReadiness,
    applySpaceFitPreset,
    auditCatalogSpaceOrdnanceSuite,
    balanceSpaceFitRcsDamping,
    flipDualModeLaserPosture,
    healSpaceFitPack,
    isSpaceFitPackDoc,
    isSpaceMountPackDoc,
    repairSpaceFit,
    simulateSalvoInterception,
  } from "$lib/content/space-fit-audit";
  import {
    GOOD_ARCHETYPE_PRESETS,
    analyzeGoodsCatalogReadiness,
    analyzeGoodsValueChain,
    auditGoodsCatalog,
    benchmarkGoodsEconomyDensity,
    healGoodsCatalogFull,
    normalizeGoodsPriceTiers,
    planMixedHoldCargo,
    repairInvalidGoodMeasures,
    stampGoodPreset,
    type CargoPlannerHullId,
  } from "$lib/content/goods-catalog-audit";
  import {
    WORKSHOP_TARIFF_PRESETS,
    analyzeCabTemplatesReadiness,
    analyzeWorkshopTariffReadiness,
    applyWorkshopTariffPreset,
    autoAssignUncoveredCabUnits,
    clampTariffToBayCeiling,
    estimateFleetRefitBill,
    healCabTemplatesFull,
    healWorkshopTariffCompliance,
    repairCabTemplateConflicts,
  } from "$lib/content/workshop-cab-audit";
  import {
    MINING_TOOL_PRESETS,
    RESOURCE_ROW_PRESETS,
    type FieldOpsSuitePackInput,
    analyzeMiningToolReadiness,
    analyzeResourceTableReadiness,
    applyMiningToolPreset,
    applyOptimalMiningPreset,
    auditCatalogFieldOpsSuite,
    healMiningTool,
    healResourceTable,
    isFieldOpsSuitePackDoc,
    normalizeResourceCodes,
    normalizeToolSortieParams,
    simulateMiningShift,
    stampResourcePreset,
    type MiningRichness,
  } from "$lib/content/resource-tool-audit";
  import {
    SPACE_MOUNT_PRESETS,
    analyzeSpaceMountBallistics,
    analyzeSpaceMountPackReadiness,
    applySpaceMountPreset,
    healSpaceMountPack,
    normalizeSpaceMountBounds,
  } from "$lib/content/space-mount-ballistics";
  import {
    SENSOR_EW_PRESETS,
    type SensorEwCatalogPackInput,
    analyzeSensorEwMatrix,
    analyzeSensorEwPackReadiness,
    applySensorEwPreset,
    auditCatalogSensorEwSuite,
    healSensorEwPack,
    isSensorEwPackDoc,
    normalizeSensorCounterBounds,
    simulateSensorDetectionEnvelope,
  } from "$lib/content/sensor-ew-matrix";
  import {
    type GroundWeaponCatalogPackInput,
    analyzeGroundWeaponPackReadiness,
    auditCatalogWeaponArsenal,
    auditGroundWeaponDef,
    healGroundWeaponPack,
    isGroundWeaponPackDoc,
    normalizeGroundWeaponBounds,
  } from "$lib/content/ground-weapon-audit";
  import {
    SHIPPED_WEAPON_BENCHMARKS,
    WEAPON_ROLE_PRESETS,
    analyzeWeaponThermalEnvelope,
    applyWeaponRolePreset,
    autoTuneWeaponThermalEnvelope,
    compareWeaponDefs,
  } from "$lib/content/weapon-compare";
  import {
    analyzeMindScript,
    auditMindCallGraph,
    buildMindStarterTemplate,
    pruneDeadMindFunctions,
  } from "$lib/content/mind-script-editor";
  import {
    analyzeMindSuiteReadiness,
    healMindSuite,
    isHouseMindPath,
  } from "$lib/content/mind-envelope-studio";
  import {
    GOVERNED_HARDWARE_PRESETS,
    HARDWARE_RECIPE_PRESETS,
    type RelayHardwareEcosystemPackInput,
    analyzeGovernedHardware,
    analyzeGovernedHardwarePackReadiness,
    analyzeHardwareRecipe,
    applyGovernedHardwarePreset,
    applyHardwareRecipePreset,
    auditCatalogRelayHardwareEcosystem,
    healGovernedHardwarePack,
    isRelayHardwareEcosystemPackDoc,
    mutateDieChainLine,
    repairGovernedHardware,
    simulateGovernedFabMonth,
    updateHardwareClassTuple,
  } from "$lib/content/hardware-relay-studio";
  import EncounterStudio from "./EncounterStudio.svelte";
  import ResolutionAmmoCorePlantStudio from "./ResolutionAmmoCorePlantStudio.svelte";
  import ArenaStudio from "./ArenaStudio.svelte";
  import RelayServiceAndConductStudio from "./RelayServiceAndConductStudio.svelte";
  import HealPreview from "./HealPreview.svelte";
  import MindEnvelopeStudio from "./MindEnvelopeStudio.svelte";

  let {
    documentJson,
    catalog = null,
    stagedFiles = [],
    onChange,
  }: {
    documentJson: JsonValue | null;
    catalog?: CatalogData | null;
    stagedFiles?: readonly StagedWorkspaceFile[];
    onChange: (nextDoc: JsonValue) => void;
  } = $props();

  let selectedId = $state<string>("");
  let searchQuery = $state<string>("");
  let showMindHeal = $state<boolean>(false);
  let weaponRolePresetId = $state<string>("tank_cannon");
  let weaponCompareTargetId = $state<string>("tacsim.weapon.cannon_105");
  let weaponCompareTargetWidthM = $state<number>(3.5);
  let refitFleetSize = $state<number>(4);
  let refitBerthCount = $state<number>(2);
  let refitOperatorMult = $state<number>(1200);
  let refitStructuralPts = $state<number>(150);
  let refitReplacedParts = $state<number>(1);
  let sensorEnvJamPods = $state<number>(1);
  let sensorEnvHasFilter = $state<boolean>(false);
  let salvoSimIncoming = $state<number>(2);
  let salvoSimUseDecoy = $state<boolean>(false);
  let shiftHours = $state<number>(8);
  let shiftDistanceKm = $state<number>(2);
  let shiftRichness = $state<MiningRichness>("fair");
  let cargoPlannerHull = $state<CargoPlannerHullId>("dray");
  let shipyardStdSlipways = $state<number>(2);
  let shipyardHeavySlipways = $state<number>(1);
  let hardwareFabUtilPct = $state<number>(100);
  let weaponArsenalCopyNote = $state<string>("");
  let sensorEwSuiteCopyNote = $state<string>("");
  let spaceOrdnanceCopyNote = $state<string>("");
  let economyNetworkCopyNote = $state<string>("");

  const catalogWeaponArsenal = $derived.by(() => {
    const packs: GroundWeaponCatalogPackInput[] = [];
    let activeManifestId = "";
    if (documentJson && isGroundWeaponPackDoc(documentJson)) {
      const m = (documentJson as Record<string, unknown>).manifest;
      if (m && typeof m === "object" && !Array.isArray(m)) {
        activeManifestId = String((m as Record<string, unknown>).id ?? "").trim();
      }
      packs.push({ packId: activeManifestId || "active_weapons", doc: documentJson });
    }
    let skippedSelf = false;
    for (const sf of stagedFiles) {
      if (!sf.currentDoc || !isGroundWeaponPackDoc(sf.currentDoc)) continue;
      if (sf.currentDoc === documentJson) continue;
      if (!skippedSelf && activeManifestId && sf.id === activeManifestId) {
        skippedSelf = true;
        continue;
      }
      packs.push({ packId: sf.repoPath || sf.id, doc: sf.currentDoc });
    }
    return packs.length > 0 ? auditCatalogWeaponArsenal(packs) : null;
  });

  async function copyWeaponArsenalMarkdown(): Promise<void> {
    if (!catalogWeaponArsenal) return;
    if (typeof navigator !== "undefined" && navigator.clipboard?.writeText) {
      try {
        await navigator.clipboard.writeText(catalogWeaponArsenal.markdownReport);
        weaponArsenalCopyNote = "Copied Arsenal Matrix (.md)";
        return;
      } catch {
        // fall through
      }
    }
    weaponArsenalCopyNote = "Generated Arsenal Matrix (.md)";
  }

  const catalogSensorEwSuite = $derived.by(() => {
    const packs: SensorEwCatalogPackInput[] = [];
    let activeManifestId = "";
    if (documentJson && isSensorEwPackDoc(documentJson)) {
      const m = (documentJson as Record<string, unknown>).manifest;
      if (m && typeof m === "object" && !Array.isArray(m)) {
        activeManifestId = String((m as Record<string, unknown>).id ?? "").trim();
      }
      packs.push({ packId: activeManifestId || "active_sensors", doc: documentJson });
    }
    let skippedSelf = false;
    for (const sf of stagedFiles) {
      if (!sf.currentDoc || !isSensorEwPackDoc(sf.currentDoc)) continue;
      if (sf.currentDoc === documentJson) continue;
      if (!skippedSelf && activeManifestId && sf.id === activeManifestId) {
        skippedSelf = true;
        continue;
      }
      packs.push({ packId: sf.repoPath || sf.id, doc: sf.currentDoc });
    }
    return packs.length > 0 ? auditCatalogSensorEwSuite(packs) : null;
  });

  async function copySensorEwSuiteMarkdown(): Promise<void> {
    if (!catalogSensorEwSuite) return;
    if (typeof navigator !== "undefined" && navigator.clipboard?.writeText) {
      try {
        await navigator.clipboard.writeText(catalogSensorEwSuite.markdownReport);
        sensorEwSuiteCopyNote = "Copied EW Suite Matrix (.md)";
        return;
      } catch {
        // fall through
      }
    }
    sensorEwSuiteCopyNote = "Generated EW Suite Matrix (.md)";
  }

  const catalogSpaceOrdnanceSuite = $derived.by(() => {
    const packs: SpaceOrdnanceCatalogPackInput[] = [];
    let activeManifestId = "";
    if (documentJson && (isSpaceFitPackDoc(documentJson) || isSpaceMountPackDoc(documentJson))) {
      const m = (documentJson as Record<string, unknown>).manifest;
      if (m && typeof m === "object" && !Array.isArray(m)) {
        activeManifestId = String((m as Record<string, unknown>).id ?? "").trim();
      }
      packs.push({ packId: activeManifestId || "active_space_ordnance", doc: documentJson });
    }
    let skippedSelf = false;
    for (const sf of stagedFiles) {
      if (!sf.currentDoc || (!isSpaceFitPackDoc(sf.currentDoc) && !isSpaceMountPackDoc(sf.currentDoc))) continue;
      if (sf.currentDoc === documentJson) continue;
      if (!skippedSelf && activeManifestId && sf.id === activeManifestId) {
        skippedSelf = true;
        continue;
      }
      packs.push({ packId: sf.repoPath || sf.id, doc: sf.currentDoc });
    }
    return packs.length > 0 ? auditCatalogSpaceOrdnanceSuite(packs) : null;
  });

  async function copySpaceOrdnanceMarkdown(): Promise<void> {
    if (!catalogSpaceOrdnanceSuite) return;
    if (typeof navigator !== "undefined" && navigator.clipboard?.writeText) {
      try {
        await navigator.clipboard.writeText(catalogSpaceOrdnanceSuite.markdownReport);
        spaceOrdnanceCopyNote = "Copied Space Ordnance Matrix (.md)";
        return;
      } catch {
        // fall through
      }
    }
    spaceOrdnanceCopyNote = "Generated Space Ordnance Matrix (.md)";
  }

  function commitBoundedInt(
    raw: string,
    min: number,
    max: number,
    fallback: number,
    clampOnCommit: boolean,
    apply: (v: number) => void,
  ): void {
    const trimmed = raw.trim();
    if (!trimmed) {
      if (clampOnCommit) apply(Math.max(min, Math.min(max, fallback)));
      return;
    }
    const parsed = Number(trimmed);
    if (!Number.isFinite(parsed)) {
      if (clampOnCommit) apply(Math.max(min, Math.min(max, fallback)));
      return;
    }
    const rounded = Math.round(parsed);
    if (clampOnCommit) {
      apply(Math.max(min, Math.min(max, rounded)));
    } else if (rounded >= min && rounded <= max) {
      apply(rounded);
    }
  }

  const shape = $derived(detectComponentDocShape(documentJson));
  const goodsCatalog = $derived(catalog?.goods ?? []);
  const unitsCatalog = $derived(catalog?.units ?? []);

  const rulesEntries = $derived.by(() => {
    if (shape !== "rules_pack" || !documentJson || typeof documentJson !== "object") {
      return [];
    }
    const entries =
      ((documentJson as Record<string, unknown>).entries as Record<
        string,
        Record<string, unknown>
      >) ?? {};
    const q = searchQuery.trim().toLowerCase();
    return Object.entries(entries)
      .map(([id, raw]) => ({
        id,
        kind: String(raw.kind ?? "entry"),
        def: (raw.def ?? {}) as Record<string, unknown>,
      }))
      .filter((e) => {
        if (!q) return true;
        return (
          e.id.toLowerCase().includes(q) ||
          e.kind.toLowerCase().includes(q) ||
          String(e.def.label ?? "").toLowerCase().includes(q)
        );
      });
  });

  const totalRuleEntryCount = $derived.by(() => {
    if (shape !== "rules_pack" || !documentJson || typeof documentJson !== "object") return 0;
    const entries = (documentJson as Record<string, unknown>).entries;
    return entries && typeof entries === "object" && !Array.isArray(entries)
      ? Object.keys(entries as Record<string, unknown>).length
      : 0;
  });

  const totalGoodCount = $derived.by(() => {
    if (shape !== "goods_table" || !documentJson || typeof documentJson !== "object") return 0;
    const list = (documentJson as Record<string, unknown>).goods;
    return Array.isArray(list) ? list.length : 0;
  });

  const activeRuleEntry = $derived(
    rulesEntries.find((e) => e.id === selectedId) ?? rulesEntries[0] ?? null,
  );
  const supplyGraph = $derived(
    activeRuleEntry?.kind === "recipe"
      ? buildSupplyChainGraph(documentJson, goodsCatalog)
      : null,
  );
  const supplyResilience = $derived(
    supplyGraph ? auditSupplyChainResilience(supplyGraph) : null,
  );
  const catalogEconomyNetwork = $derived.by(() => {
    const packs: EconomyNetworkPackInput[] = [];
    let activeManifestId = "";
    if (documentJson && (isGoodsTableDoc(documentJson) || isRecipePackDoc(documentJson))) {
      const m = (documentJson as Record<string, unknown>).manifest;
      if (m && typeof m === "object" && !Array.isArray(m)) {
        activeManifestId = String((m as Record<string, unknown>).id ?? "").trim();
      }
      packs.push({ packId: activeManifestId || "active_economy", doc: documentJson });
    }
    let skippedSelf = false;
    for (const sf of stagedFiles) {
      if (!sf.currentDoc || (!isGoodsTableDoc(sf.currentDoc) && !isRecipePackDoc(sf.currentDoc))) continue;
      if (sf.currentDoc === documentJson) continue;
      if (!skippedSelf && activeManifestId && sf.id === activeManifestId) {
        skippedSelf = true;
        continue;
      }
      packs.push({ packId: sf.repoPath || sf.id, doc: sf.currentDoc });
    }
    return packs.length > 0 ? auditCatalogEconomyNetwork(packs, goodsCatalog) : null;
  });

  async function copyEconomyNetworkMarkdown(): Promise<void> {
    if (!catalogEconomyNetwork) return;
    if (typeof navigator !== "undefined" && navigator.clipboard?.writeText) {
      try {
        await navigator.clipboard.writeText(catalogEconomyNetwork.markdownReport);
        economyNetworkCopyNote = "Copied Economy Network (.md)";
        return;
      } catch {
        // fall through
      }
    }
    economyNetworkCopyNote = "Generated Economy Network (.md)";
  }

  let relayHardwareEcoCopyNote = $state<string>("");
  const catalogRelayHardwareEcosystem = $derived.by(() => {
    const packs: RelayHardwareEcosystemPackInput[] = [];
    let activeManifestId = "";
    if (documentJson && isRelayHardwareEcosystemPackDoc(documentJson)) {
      const m = (documentJson as Record<string, unknown>).manifest;
      if (m && typeof m === "object" && !Array.isArray(m)) {
        activeManifestId = String((m as Record<string, unknown>).id ?? "").trim();
      }
      packs.push({ packId: activeManifestId || "active_infra", doc: documentJson });
    }
    let skippedSelf = false;
    for (const sf of stagedFiles) {
      if (!sf.currentDoc) continue;
      if (sf.currentDoc === documentJson) continue;
      if (!skippedSelf && activeManifestId && sf.id === activeManifestId && isRelayHardwareEcosystemPackDoc(sf.currentDoc)) {
        skippedSelf = true;
        continue;
      }
      packs.push({ packId: sf.repoPath || sf.id, doc: sf.currentDoc });
    }
    return packs.length > 0 ? auditCatalogRelayHardwareEcosystem(packs, goodsCatalog) : null;
  });

  async function copyRelayHardwareEcoMarkdown(): Promise<void> {
    if (!catalogRelayHardwareEcosystem) return;
    if (typeof navigator !== "undefined" && navigator.clipboard?.writeText) {
      try {
        await navigator.clipboard.writeText(catalogRelayHardwareEcosystem.markdownReport);
        relayHardwareEcoCopyNote = "Copied Ecosystem Matrix (.md)";
        return;
      } catch {
        // fall through
      }
    }
    relayHardwareEcoCopyNote = "Generated Ecosystem Matrix (.md)";
  }

  let fieldOpsSuiteCopyNote = $state<string>("");
  const catalogFieldOpsSuite = $derived.by(() => {
    const packs: FieldOpsSuitePackInput[] = [];
    let activeId = "";
    if (documentJson && isFieldOpsSuitePackDoc(documentJson)) {
      const r = documentJson as Record<string, unknown>;
      activeId = typeof r.id === "string" ? r.id.trim() : "";
      packs.push({ packId: activeId || "active_fieldops", doc: documentJson });
    }
    let skippedSelf = false;
    for (const sf of stagedFiles) {
      if (!sf.currentDoc || !isFieldOpsSuitePackDoc(sf.currentDoc)) continue;
      if (sf.currentDoc === documentJson) continue;
      if (!skippedSelf && activeId && sf.id === activeId) {
        skippedSelf = true;
        continue;
      }
      packs.push({ packId: sf.repoPath || sf.id, doc: sf.currentDoc });
    }
    return packs.length > 0 ? auditCatalogFieldOpsSuite(packs, goodsCatalog, unitsCatalog) : null;
  });

  async function copyFieldOpsSuiteMarkdown(): Promise<void> {
    if (!catalogFieldOpsSuite) return;
    if (typeof navigator !== "undefined" && navigator.clipboard?.writeText) {
      try {
        await navigator.clipboard.writeText(catalogFieldOpsSuite.markdownReport);
        fieldOpsSuiteCopyNote = "Copied Field-Ops Suite (.md)";
        return;
      } catch {
        // fall through
      }
    }
    fieldOpsSuiteCopyNote = "Generated Field-Ops Suite (.md)";
  }

  const goodsRows = $derived.by(() => {
    if (shape !== "goods_table" || !documentJson || typeof documentJson !== "object") {
      return [];
    }
    const list = (documentJson as Record<string, unknown>).goods;
    const rows = Array.isArray(list) ? (list as Array<Record<string, unknown>>) : [];
    const q = searchQuery.trim().toLowerCase();
    if (!q) return rows;
    return rows.filter(
      (g) =>
        String(g.id ?? "").toLowerCase().includes(q) ||
        String(g.label ?? "").toLowerCase().includes(q) ||
        String(g.stowage ?? "").toLowerCase().includes(q),
    );
  });

  const activeGood = $derived(
    goodsRows.find((g) => String(g.id) === selectedId) ?? goodsRows[0] ?? null,
  );

  const resourceRows = $derived.by(() => {
    if (
      shape !== "resource_table" ||
      !documentJson ||
      typeof documentJson !== "object"
    ) {
      return [];
    }
    const list = (documentJson as Record<string, unknown>).resources;
    return Array.isArray(list) ? (list as Array<Record<string, unknown>>) : [];
  });

  const cabTemplateEntries = $derived.by(() => {
    if (shape !== "cab_templates" || !documentJson || typeof documentJson !== "object") {
      return [];
    }
    const templates =
      ((documentJson as Record<string, unknown>).templates as Record<
        string,
        Record<string, unknown>
      >) ?? {};
    return Object.entries(templates).map(([key, tmpl]) => ({ key, tmpl }));
  });

  const activeCabTemplate = $derived(
    cabTemplateEntries.find((c) => c.key === selectedId) ?? cabTemplateEntries[0] ?? null,
  );

  function patchRuleDef(entryId: string, patch: Record<string, unknown>): void {
    if (!documentJson || !activeRuleEntry) return;
    onChange(
      updateRulesPackEntryDef(documentJson, entryId, {
        ...activeRuleEntry.def,
        ...patch,
      } as JsonValue),
    );
  }
</script>

<div class="catalog-studio">
  {#if shape === "rules_pack"}
    <div class="catalog-workspace">
      <div class="sidebar-col">
        <input
          type="text"
          class="filter-input"
          placeholder="Filter entries by id, label, or kind..."
          bind:value={searchQuery}
        />
        <div class="card-grid">
          {#each rulesEntries as entry (entry.id)}
            <button
              type="button"
              class="item-card"
              class:selected={activeRuleEntry?.id === entry.id}
              onclick={() => (selectedId = entry.id)}
            >
              <div class="card-top">
                <strong>{String(entry.def.label ?? entry.id)}</strong>
                <span class="kind-pill">{entry.kind}</span>
              </div>
              <div class="card-sub">
                <code>{entry.id}</code>
              </div>
            </button>
          {/each}
        </div>
      </div>

      <div class="inspector-pane">
        {#if activeRuleEntry}
          {@const def = activeRuleEntry.def}
          <div class="inspector-head">
            <h4>{String(def.label ?? activeRuleEntry.id)} (<code>{activeRuleEntry.id}</code>)</h4>
            <div class="head-actions">
              <span class="kind-pill accent">{activeRuleEntry.kind}</span>
              <button
                type="button"
                class="mini-btn"
                onclick={() => {
                  if (!documentJson) return;
                  const res = duplicateRulesPackEntry(documentJson, activeRuleEntry.id);
                  if (res.entryId) {
                    selectedId = res.entryId;
                    onChange(res.doc);
                  }
                }}
              >
                Duplicate Entry
              </button>
              <button
                type="button"
                class="mini-btn danger"
                disabled={totalRuleEntryCount <= 1}
                title={totalRuleEntryCount <= 1 ? "Rules packs require at least one entry" : "Remove this entry from the pack"}
                onclick={() => {
                  if (!documentJson) return;
                  const res = removeRulesPackEntry(documentJson, activeRuleEntry.id);
                  if (res.removed) {
                    selectedId = res.nextEntryId;
                    onChange(res.doc);
                  }
                }}
              >
                Remove Entry
              </button>
            </div>
          </div>

          {#if activeRuleEntry.kind === "weapon"}
            {@const ballistics = computeWeaponBallistics(def as JsonValue)}
            {@const cone = computeDispersionConeGeometry(ballistics, 460, 136)}
            {@const rawBands = Array.isArray(def.bands) ? (def.bands as Array<Record<string, unknown>>) : []}
            {@const weaponAudit = auditGroundWeaponDef(def as JsonValue)}
            {@const weaponPackReadiness = documentJson ? analyzeGroundWeaponPackReadiness(documentJson) : null}
            {@const weaponCompare = compareWeaponDefs(
              def as JsonValue,
              String(def.label ?? activeRuleEntry.id),
              weaponCompareTargetId,
              documentJson,
              weaponCompareTargetWidthM,
            )}
            {@const thermalEnv = analyzeWeaponThermalEnvelope(
              def as JsonValue,
              weaponCompareTargetWidthM,
            )}
            <div class="preset-bar" data-testid="weapon-preset-bar">
              <label class="inline-num">
                <span>Role Preset</span>
                <select aria-label="Weapon role preset" bind:value={weaponRolePresetId}>
                  {#each WEAPON_ROLE_PRESETS as pr (pr.id)}
                    <option value={pr.id}>{pr.label}</option>
                  {/each}
                </select>
              </label>
              <button
                type="button"
                class="mini-btn"
                onclick={() => {
                  if (!documentJson) return;
                  onChange(applyWeaponRolePreset(documentJson, activeRuleEntry.id, weaponRolePresetId));
                }}
              >
                Apply Weapon Preset
              </button>
            </div>
            <div class="field-grid">
              <label class="field-label">
                <span>Label</span>
                <input
                  type="text"
                  value={String(def.label ?? "")}
                  oninput={(e) =>
                    patchRuleDef(activeRuleEntry.id, {
                      label: (e.currentTarget as HTMLInputElement).value,
                    })}
                />
              </label>
              <label class="field-label">
                <span>Delivery (`direct` | `beam`)</span>
                <select
                  value={String(def.delivery ?? "direct")}
                  onchange={(e) => {
                    const nextDelivery = (e.currentTarget as HTMLSelectElement).value;
                    const curMuzzle = Number(def.muzzle_speed_cms ?? 0);
                    patchRuleDef(activeRuleEntry.id, {
                      delivery: nextDelivery,
                      muzzle_speed_cms:
                        nextDelivery === "beam"
                          ? 0
                          : curMuzzle > 0
                            ? curMuzzle
                            : 100000,
                    });
                  }}
                >
                  <option value="direct">direct (ballistic/missile)</option>
                  <option value="beam">beam (instantaneous)</option>
                </select>
              </label>
              <label class="field-label">
                <span>Cycle ms (5000..3600000 ms CC.2 floor)</span>
                <input
                  type="number"
                  min="5000"
                  max="3600000"
                  step="500"
                  value={Number(def.cycle_ms ?? 6000)}
                  oninput={(e) =>
                    commitBoundedInt(
                      (e.currentTarget as HTMLInputElement).value,
                      5000,
                      3600000,
                      5000,
                      false,
                      (cycle_ms) => patchRuleDef(activeRuleEntry.id, { cycle_ms }),
                    )}
                  onchange={(e) =>
                    commitBoundedInt(
                      (e.currentTarget as HTMLInputElement).value,
                      5000,
                      3600000,
                      5000,
                      true,
                      (cycle_ms) => patchRuleDef(activeRuleEntry.id, { cycle_ms }),
                    )}
                />
              </label>
              <label class="field-label">
                <span>Burst Rounds (1..1000)</span>
                <input
                  type="number"
                  min="1"
                  max="1000"
                  value={Number(def.burst_rounds ?? 1)}
                  oninput={(e) =>
                    commitBoundedInt(
                      (e.currentTarget as HTMLInputElement).value,
                      1,
                      1000,
                      1,
                      false,
                      (burst_rounds) => patchRuleDef(activeRuleEntry.id, { burst_rounds }),
                    )}
                  onchange={(e) =>
                    commitBoundedInt(
                      (e.currentTarget as HTMLInputElement).value,
                      1,
                      1000,
                      1,
                      true,
                      (burst_rounds) => patchRuleDef(activeRuleEntry.id, { burst_rounds }),
                    )}
                />
              </label>
              <label class="field-label">
                <span>Muzzle Speed (cm/s)</span>
                <input
                  type="number"
                  min={String(def.delivery ?? "direct") === "beam" ? "0" : "1"}
                  max={String(def.delivery ?? "direct") === "beam" ? "0" : "3000000000"}
                  step="5000"
                  disabled={String(def.delivery ?? "direct") === "beam"}
                  value={String(def.delivery ?? "direct") === "beam" ? 0 : Number(def.muzzle_speed_cms ?? 0)}
                  oninput={(e) => {
                    const isBeam = String(def.delivery ?? "direct") === "beam";
                    commitBoundedInt(
                      (e.currentTarget as HTMLInputElement).value,
                      isBeam ? 0 : 1,
                      isBeam ? 0 : 3_000_000_000,
                      isBeam ? 0 : 100000,
                      false,
                      (muzzle_speed_cms) => patchRuleDef(activeRuleEntry.id, { muzzle_speed_cms }),
                    );
                  }}
                  onchange={(e) => {
                    const isBeam = String(def.delivery ?? "direct") === "beam";
                    commitBoundedInt(
                      (e.currentTarget as HTMLInputElement).value,
                      isBeam ? 0 : 1,
                      isBeam ? 0 : 3_000_000_000,
                      isBeam ? 0 : 100000,
                      true,
                      (muzzle_speed_cms) => patchRuleDef(activeRuleEntry.id, { muzzle_speed_cms }),
                    );
                  }}
                />
              </label>
              <label class="field-label">
                <span>Heat per Shot (0..100000)</span>
                <input
                  type="number"
                  min="0"
                  max="100000"
                  value={Number(def.heat_per_shot ?? 0)}
                  oninput={(e) =>
                    commitBoundedInt(
                      (e.currentTarget as HTMLInputElement).value,
                      0,
                      100000,
                      0,
                      false,
                      (heat_per_shot) => patchRuleDef(activeRuleEntry.id, { heat_per_shot }),
                    )}
                  onchange={(e) =>
                    commitBoundedInt(
                      (e.currentTarget as HTMLInputElement).value,
                      0,
                      100000,
                      0,
                      true,
                      (heat_per_shot) => patchRuleDef(activeRuleEntry.id, { heat_per_shot }),
                    )}
                />
              </label>
              <label class="field-label">
                <span>Ammunition ID</span>
                <input
                  type="text"
                  value={String(def.ammunition ?? "")}
                  oninput={(e) =>
                    patchRuleDef(activeRuleEntry.id, {
                      ammunition: (e.currentTarget as HTMLInputElement).value,
                    })}
                />
              </label>
            </div>

            <div class="calc-box">
              <div class="calc-head">
                <strong>
                  Ballistics Dispersion Cone: Max {ballistics.maxRangeM} m · {ballistics.roundsPerMinute} rds/min · {ballistics.heatPerMinute} heat/min
                </strong>
                <button
                  type="button"
                  class="mini-btn"
                  onclick={() =>
                    documentJson && onChange(addWeaponBand(documentJson, activeRuleEntry.id))}
                >
                  Add Band
                </button>
              </div>

              {#if cone.ticks.length > 0}
                <svg
                  class="visual-chart"
                  viewBox="0 0 460 136"
                  role="img"
                  aria-label="Weapon 1-sigma dispersion cone chart"
                >
                  <line x1="34" y1="68" x2="436" y2="68" stroke="#30363d" stroke-dasharray="4 3" />
                  <polygon points={cone.conePolygon} fill="rgba(88, 166, 255, 0.18)" />
                  <polyline points={cone.upperPath} fill="none" stroke="#58a6ff" stroke-width="2" />
                  <polyline points={cone.lowerPath} fill="none" stroke="#58a6ff" stroke-width="2" />
                  <circle cx="34" cy="68" r="3.5" fill="#79c0ff" />
                  <text x="6" y="71" fill="#8b949e" font-size="9">0m</text>
                  {#each cone.ticks as tick (tick.bandIndex)}
                    <line
                      x1={tick.x}
                      y1={tick.upperY}
                      x2={tick.x}
                      y2={tick.lowerY}
                      stroke="#d29922"
                      stroke-width="1.5"
                      stroke-dasharray="2 2"
                    />
                    <circle cx={tick.x} cy={tick.upperY} r="3" fill="#f0883e" />
                    <text
                      x={Math.min(410, tick.x - 16)}
                      y={Math.max(12, tick.upperY - 4)}
                      fill="#e6edf3"
                      font-size="9"
                    >
                      ±{tick.dispersionRadiusM}m ({tick.hitProbPct}%)
                    </text>
                    <text
                      x={Math.min(418, tick.x - 14)}
                      y="130"
                      fill="#8b949e"
                      font-size="9"
                    >
                      {tick.maxRangeM}m
                    </text>
                  {/each}
                </svg>
              {/if}

              <div class="band-editor-list">
                {#each rawBands as band, idx (idx)}
                  {@const preview = ballistics.bands[idx]}
                  <div class="band-row">
                    <span class="band-tag">Band #{idx + 1}</span>
                    <label class="inline-num">
                      <span>Range (m)</span>
                      <input
                        type="number"
                        min="1"
                        max="100000"
                        step="50"
                        value={Math.round(Number(band.max_range_cm ?? 0) / 100)}
                        oninput={(e) =>
                          documentJson &&
                          commitBoundedInt(
                            (e.currentTarget as HTMLInputElement).value,
                            1,
                            100000,
                            10,
                            false,
                            (rangeM) =>
                              onChange(
                                updateWeaponBand(documentJson, activeRuleEntry.id, idx, {
                                  max_range_cm: rangeM * 100,
                                }),
                              ),
                          )}
                        onchange={(e) =>
                          documentJson &&
                          commitBoundedInt(
                            (e.currentTarget as HTMLInputElement).value,
                            1,
                            100000,
                            10,
                            true,
                            (rangeM) =>
                              onChange(
                                updateWeaponBand(documentJson, activeRuleEntry.id, idx, {
                                  max_range_cm: rangeM * 100,
                                }),
                              ),
                          )}
                      />
                    </label>
                    <label class="inline-num">
                      <span>mrad (1..10000)</span>
                      <input
                        type="number"
                        min="1"
                        max="10000"
                        step="1"
                        value={Number(band.dispersion_mrad ?? 1)}
                        oninput={(e) =>
                          documentJson &&
                          commitBoundedInt(
                            (e.currentTarget as HTMLInputElement).value,
                            1,
                            10000,
                            1,
                            false,
                            (dispersion_mrad) =>
                              onChange(
                                updateWeaponBand(documentJson, activeRuleEntry.id, idx, {
                                  dispersion_mrad,
                                }),
                              ),
                          )}
                        onchange={(e) =>
                          documentJson &&
                          commitBoundedInt(
                            (e.currentTarget as HTMLInputElement).value,
                            1,
                            10000,
                            1,
                            true,
                            (dispersion_mrad) =>
                              onChange(
                                updateWeaponBand(documentJson, activeRuleEntry.id, idx, {
                                  dispersion_mrad,
                                }),
                              ),
                          )}
                      />
                    </label>
                    {#if preview}
                      <span class="band-meta">
                        1σ {preview.dispersionRadiusM}m · Flight {preview.flightTimeS}s
                      </span>
                    {/if}
                    <button
                      type="button"
                      class="mini-btn danger"
                      disabled={rawBands.length <= 1}
                      onclick={() =>
                        documentJson &&
                        onChange(removeWeaponBand(documentJson, activeRuleEntry.id, idx))}
                    >
                      Remove
                    </button>
                  </div>
                {/each}
              </div>
            </div>

            <div class="calc-box" data-testid="ground-weapon-audit">
              {#if weaponPackReadiness && weaponPackReadiness.isWeaponPack}
                <div class="calc-head" data-testid="weapon-arsenal-readiness-bar">
                  <span>
                    <strong>
                      Arsenal Readiness Grade {weaponPackReadiness.grade} ({weaponPackReadiness.readinessScore}%)
                    </strong>
                    · {weaponPackReadiness.weaponCount} weapon(s) ({weaponPackReadiness.directCount} direct / {weaponPackReadiness.beamCount} beam) · Max reach {weaponPackReadiness.maxArsenalRangeM}m
                    {#if weaponPackReadiness.missingAmmoPackRequires.length > 0}
                      · Missing requires: {weaponPackReadiness.missingAmmoPackRequires.join(", ")}
                    {/if}
                    {#if weaponPackReadiness.overheatingWeaponIds.length > 0}
                      · {weaponPackReadiness.overheatingWeaponIds.length} pull-overheat
                    {/if}
                  </span>
                  {#if documentJson && weaponPackReadiness.autoFixableCount > 0}
                    <button
                      type="button"
                      class="mini-btn"
                      data-testid="weapon-heal-arsenal-btn"
                      onclick={() => {
                        if (!documentJson) return;
                        const res = healGroundWeaponPack(documentJson);
                        if (res.changed) onChange(res.doc);
                      }}
                    >
                      Heal Weapon Arsenal ({weaponPackReadiness.autoFixableCount})
                    </button>
                  {/if}
                </div>
              {/if}
              {#if catalogWeaponArsenal}
                <div class="calc-head" data-testid="catalog-weapon-arsenal-bar">
                  <span>
                    <strong>
                      Multi-Pack Weapon Matrix: Grade {catalogWeaponArsenal.grade} ({catalogWeaponArsenal.arsenalScore}%)
                    </strong>
                    · {catalogWeaponArsenal.totalWeapons} weapon(s) in {catalogWeaponArsenal.totalPacks} pack(s) · {catalogWeaponArsenal.directCount} direct / {catalogWeaponArsenal.beamCount} beam · Ranges {catalogWeaponArsenal.coveredRangeBrackets.length}/3 · {catalogWeaponArsenal.distinctAmmunitionIds.length} ammo
                  </span>
                  <button
                    type="button"
                    class="mini-btn"
                    data-testid="copy-weapon-arsenal-md-btn"
                    onclick={copyWeaponArsenalMarkdown}
                  >
                    Copy Arsenal Matrix (.md)
                  </button>
                  {#if weaponArsenalCopyNote}
                    <span data-testid="weapon-arsenal-copy-note">{weaponArsenalCopyNote}</span>
                  {/if}
                </div>
              {/if}
              <div class="calc-head">
                <strong>
                  Combat Cadence &amp; Loader Audit: {weaponAudit.healthScore}% · {weaponAudit.engagedPulsesPerCycle} pulses/cycle · {weaponAudit.arenaDiagonalPct}% arena reach{#if weaponAudit.sustainedFireMin !== null} · {weaponAudit.sustainedFireMin} min load ({weaponAudit.standardLoadRounds} rds){/if}
                </strong>
                {#if documentJson && weaponAudit.errorCount > 0}
                  <button
                    type="button"
                    class="mini-btn"
                    onclick={() => {
                      if (!documentJson) return;
                      const { doc: fixed, fixedCount } = normalizeGroundWeaponBounds(
                        documentJson,
                        activeRuleEntry.id,
                      );
                      if (fixedCount > 0) onChange(fixed);
                    }}
                  >
                    Normalize Weapon Bounds
                  </button>
                {/if}
              </div>
              <div class="band-list">
                <span class="band-pill">Pulls/min: {weaponAudit.pullsPerMinute} ({weaponAudit.roundsPerMinute} rds/min)</span>
                <span class="band-pill">
                  Flight @ 600m: {weaponAudit.flightTime600mS !== null ? `${weaponAudit.flightTime600mS}s` : "n/a"}
                </span>
                <span class="band-pill">
                  Thermal: {weaponAudit.heatPerPull} heat/pull · {weaponAudit.shotsToLockout !== null ? `${weaponAudit.shotsToLockout} shots to 60 ceiling` : "cold"}
                </span>
              </div>
              {#each weaponAudit.findings as wf, wIdx (`${wf.code}-${wIdx}`)}
                <div class="warn-line">[{wf.code}] {wf.message}</div>
              {/each}
            </div>

            <div class="calc-box" data-testid="weapon-compare-panel">
              <div class="calc-head">
                <strong>Hit-Curve Comparison vs {weaponCompare.rightLabel}</strong>
                <div class="head-actions">
                  <select aria-label="Compare weapon against" bind:value={weaponCompareTargetId}>
                    {#if rulesEntries.filter((e) => e.kind === "weapon" && e.id !== activeRuleEntry.id).length > 0}
                      <optgroup label="Pack Sibling Weapons">
                        {#each rulesEntries.filter((e) => e.kind === "weapon" && e.id !== activeRuleEntry.id) as sib (sib.id)}
                          <option value={sib.id}>{String(sib.def.label ?? sib.id)}</option>
                        {/each}
                      </optgroup>
                    {/if}
                    <optgroup label="Doc 49 Benchmarks">
                      {#each SHIPPED_WEAPON_BENCHMARKS as bm (bm.id)}
                        <option value={bm.id}>{bm.label}</option>
                      {/each}
                    </optgroup>
                  </select>
                  <select aria-label="Comparison target width" bind:value={weaponCompareTargetWidthM}>
                    <option value={2.4}>2.4 m Scout</option>
                    <option value={3.5}>3.5 m Tank</option>
                    <option value={5.2}>5.2 m Walker</option>
                    <option value={18.0}>18.0 m Ship</option>
                  </select>
                </div>
              </div>
              <svg
                class="visual-chart"
                viewBox="0 0 460 120"
                role="img"
                aria-label="Weapon hit probability comparison chart"
              >
                <line x1="36" y1="14" x2="438" y2="14" stroke="#21262d" stroke-dasharray="3 3" />
                <line x1="36" y1="54" x2="438" y2="54" stroke="#21262d" stroke-dasharray="3 3" />
                <line x1="36" y1="94" x2="438" y2="94" stroke="#30363d" />
                <text x="4" y="18" fill="#8b949e" font-size="9">100%</text>
                <text x="10" y="58" fill="#8b949e" font-size="9">50%</text>
                <text x="16" y="98" fill="#8b949e" font-size="9">0%</text>
                <polyline
                  fill="none"
                  stroke="#58a6ff"
                  stroke-width="2"
                  points={weaponCompare.samples
                    .map((s) => {
                      const x = 36 + (s.rangeM / Math.max(1, weaponCompare.maxChartRangeM)) * 402;
                      const y = 94 - (s.leftHitPct / 100) * 80;
                      return `${x.toFixed(1)},${y.toFixed(1)}`;
                    })
                    .join(" ")}
                />
                <polyline
                  fill="none"
                  stroke="#f0883e"
                  stroke-width="1.8"
                  stroke-dasharray="4 3"
                  points={weaponCompare.samples
                    .map((s) => {
                      const x = 36 + (s.rangeM / Math.max(1, weaponCompare.maxChartRangeM)) * 402;
                      const y = 94 - (s.rightHitPct / 100) * 80;
                      return `${x.toFixed(1)},${y.toFixed(1)}`;
                    })
                    .join(" ")}
                />
                {#each [0, Math.floor(weaponCompare.samples.length / 2), weaponCompare.samples.length - 1] as si (si)}
                  {@const pt = weaponCompare.samples[si]}
                  {#if pt}
                    {@const tx = 36 + (pt.rangeM / Math.max(1, weaponCompare.maxChartRangeM)) * 402}
                    <text x={Math.min(416, tx - 12)} y="112" fill="#8b949e" font-size="9">{pt.rangeM}m</text>
                  {/if}
                {/each}
              </svg>
              <div class="band-list" data-testid="weapon-compare-metrics">
                <span class="band-pill">
                  Max Range: {weaponCompare.leftMaxRangeM}m vs {weaponCompare.rightMaxRangeM}m ({weaponCompare.leftMaxRangeM - weaponCompare.rightMaxRangeM >= 0 ? "+" : ""}{weaponCompare.leftMaxRangeM - weaponCompare.rightMaxRangeM}m)
                </span>
                <span class="band-pill">
                  RoF: {weaponCompare.leftRpm} vs {weaponCompare.rightRpm} rds/min
                </span>
                <span class="band-pill">
                  Heat/min: {weaponCompare.leftHeatPerMin} vs {weaponCompare.rightHeatPerMin}
                </span>
                <span class="band-pill">
                  Hit @ 500/1000/1500m: {weaponCompare.leftHit500}/{weaponCompare.leftHit1000}/{weaponCompare.leftHit1500}% vs {weaponCompare.rightHit500}/{weaponCompare.rightHit1000}/{weaponCompare.rightHit1500}%
                </span>
              </div>
            </div>

            <div class="calc-box" data-testid="weapon-thermal-envelope">
              <div class="calc-head">
                <strong>
                  Thermal Duty-Cycle &amp; Role Envelope — Grade {thermalEnv.balanceGrade} ({thermalEnv.balanceScore}%) · {thermalEnv.thermalStatus}
                </strong>
                {#if thermalEnv.needsThermalTuning && documentJson}
                  <div class="head-actions">
                    <button
                      type="button"
                      class="small-btn"
                      data-testid="weapon-tune-heat-btn"
                      onclick={() => {
                        if (!documentJson) return;
                        const res = autoTuneWeaponThermalEnvelope(
                          documentJson,
                          activeRuleEntry.id,
                          "preserve_cadence",
                        );
                        if (res.tuned) onChange(res.doc);
                      }}
                    >
                      Auto-Tune Heat
                    </button>
                    <button
                      type="button"
                      class="small-btn"
                      data-testid="weapon-tune-cadence-btn"
                      onclick={() => {
                        if (!documentJson) return;
                        const res = autoTuneWeaponThermalEnvelope(
                          documentJson,
                          activeRuleEntry.id,
                          "preserve_heat_per_shot",
                        );
                        if (res.tuned) onChange(res.doc);
                      }}
                    >
                      Auto-Tune Cycle
                    </button>
                  </div>
                {/if}
              </div>
              <div class="band-list">
                <span class="band-pill">
                  Duty Cycle: {thermalEnv.thermalDutyCyclePct}% ({thermalEnv.sustainedRoundsPerMin}/{thermalEnv.theoreticalRoundsPerMin} rds/min · {thermalEnv.overheatLockoutsPerMin} lockout{thermalEnv.overheatLockoutsPerMin === 1 ? "" : "s"}/min)
                </span>
                <span class="band-pill">
                  Peak Heat: {thermalEnv.peakHeat}/60
                </span>
                <span class="band-pill">
                  Sustained Throughput: {thermalEnv.compositeEffectiveHitsPerMin} hits/min (opt {thermalEnv.optimalRangeM}m)
                </span>
                <span class="band-pill">
                  Closest Peer: {thermalEnv.closestBenchmarkLabel} ({thermalEnv.throughputRatioVsPeerPct}%)
                </span>
              </div>
            </div>
          {:else if activeRuleEntry.kind === "ammunition"}
            <div class="field-grid">
              <label class="field-label">
                <span>Label</span>
                <input
                  type="text"
                  value={String(def.label ?? "")}
                  oninput={(e) =>
                    patchRuleDef(activeRuleEntry.id, {
                      label: (e.currentTarget as HTMLInputElement).value,
                    })}
                />
              </label>
              <label class="field-label">
                <span>Damage per Hit</span>
                <input
                  type="number"
                  min="1"
                  value={Number(def.damage ?? 20)}
                  oninput={(e) =>
                    patchRuleDef(activeRuleEntry.id, {
                      damage: Number((e.currentTarget as HTMLInputElement).value) || 1,
                    })}
                />
              </label>
              <label class="field-label">
                <span>Penetration Class (`he` | `ap` | `beam`)</span>
                <select
                  value={String(def.penetration_class ?? "he")}
                  onchange={(e) =>
                    patchRuleDef(activeRuleEntry.id, {
                      penetration_class: (e.currentTarget as HTMLSelectElement).value,
                    })}
                >
                  <option value="he">he</option>
                  <option value="ap">ap</option>
                  <option value="beam">beam</option>
                </select>
              </label>
              <label class="field-label">
                <span>Count per Load</span>
                <input
                  type="number"
                  min="1"
                  value={Number(def.count_per_load ?? 40)}
                  oninput={(e) =>
                    patchRuleDef(activeRuleEntry.id, {
                      count_per_load:
                        Number((e.currentTarget as HTMLInputElement).value) || 1,
                    })}
                />
              </label>
            </div>
            <ResolutionAmmoCorePlantStudio
              kind="ammunition"
              {def}
              {documentJson}
              {stagedFiles}
              onPatch={(patch) => patchRuleDef(activeRuleEntry.id, patch)}
              onChangeDoc={onChange}
            />
          {:else if activeRuleEntry.kind === "sensor"}
            {@const profile = computeSensorProfile(def as JsonValue)}
            {@const ewReport = analyzeSensorEwMatrix(def as JsonValue)}
            <div class="field-grid">
              <label class="field-label">
                <span>Label</span>
                <input
                  type="text"
                  value={String(def.label ?? "")}
                  oninput={(e) =>
                    patchRuleDef(activeRuleEntry.id, {
                      label: (e.currentTarget as HTMLInputElement).value,
                    })}
                />
              </label>
              <label class="field-label">
                <span>Max Range Cells (×10 m)</span>
                <input
                  type="number"
                  min="1"
                  value={Number(def.max_range_cells ?? 60)}
                  oninput={(e) =>
                    patchRuleDef(activeRuleEntry.id, {
                      max_range_cells:
                        Number((e.currentTarget as HTMLInputElement).value) || 1,
                    })}
                />
              </label>
              <label class="field-label">
                <span>Max Attenuation</span>
                <input
                  type="number"
                  min="0"
                  value={Number(def.max_attenuation ?? 40)}
                  oninput={(e) =>
                    patchRuleDef(activeRuleEntry.id, {
                      max_attenuation:
                        Number((e.currentTarget as HTMLInputElement).value) || 0,
                    })}
                />
              </label>
              <label class="field-label">
                <span>Classify After (ms)</span>
                <input
                  type="number"
                  min="0"
                  value={Number(def.classify_after_ms ?? 3000)}
                  oninput={(e) =>
                    patchRuleDef(activeRuleEntry.id, {
                      classify_after_ms:
                        Number((e.currentTarget as HTMLInputElement).value) || 0,
                    })}
                />
              </label>
              <label class="field-label">
                <span>Share Range Cells</span>
                <input
                  type="number"
                  min="0"
                  value={Number(def.share_range_cells ?? 0)}
                  oninput={(e) =>
                    patchRuleDef(activeRuleEntry.id, {
                      share_range_cells:
                        Number((e.currentTarget as HTMLInputElement).value) || 0,
                    })}
                />
              </label>
              <label class="checkbox-field">
                <input
                  type="checkbox"
                  checked={Boolean(def.sees_wrecks)}
                  onchange={(e) =>
                    patchRuleDef(activeRuleEntry.id, {
                      sees_wrecks: (e.currentTarget as HTMLInputElement).checked,
                    })}
                />
                <span>Detects Wrecks</span>
              </label>
            </div>

            <div class="calc-box">
              {#if profile.isJammer}
                {@const jam = (def.jamming ?? {}) as Record<string, number>}
                <strong>
                  ECM Jamming Bubble: {profile.jammingRadiusM} m radius · Attenuation +{profile.jammingAttenuation} · Signature {profile.jammingSignaturePct}%
                </strong>
                <div class="field-grid">
                  <label class="field-label">
                    <span>Bubble Radius (cells)</span>
                    <input
                      type="number"
                      min="1"
                      value={Number(jam.radius_cells ?? 6)}
                      oninput={(e) =>
                        patchRuleDef(activeRuleEntry.id, {
                          jamming: {
                            ...jam,
                            radius_cells: Math.max(
                              1,
                              Number((e.currentTarget as HTMLInputElement).value) || 1,
                            ),
                          },
                        })}
                    />
                  </label>
                  <label class="field-label">
                    <span>Attenuation Cost</span>
                    <input
                      type="number"
                      min="0"
                      value={Number(jam.attenuation_cost ?? 25)}
                      oninput={(e) =>
                        patchRuleDef(activeRuleEntry.id, {
                          jamming: {
                            ...jam,
                            attenuation_cost: Math.max(
                              0,
                              Number((e.currentTarget as HTMLInputElement).value) || 0,
                            ),
                          },
                        })}
                    />
                  </label>
                  <label class="field-label">
                    <span>Signature Permille</span>
                    <input
                      type="number"
                      min="50"
                      max="1000"
                      value={Number(jam.signature_permille ?? 150)}
                      oninput={(e) =>
                        patchRuleDef(activeRuleEntry.id, {
                          jamming: {
                            ...jam,
                            signature_permille: Math.max(
                              50,
                              Number((e.currentTarget as HTMLInputElement).value) || 50,
                            ),
                          },
                        })}
                    />
                  </label>
                </div>
              {:else if ewReport.role === "filter"}
                {@const em = (def.emission ?? {}) as Record<string, number>}
                <strong>
                  Counter-Filter Recovery: +{Number(em.attenuation_recovery ?? 25)} attenuation · +{Number(em.signature_recovery_permille ?? 75)} permille signature burn-through
                </strong>
                <div class="field-grid">
                  <label class="field-label">
                    <span>Attenuation Recovery</span>
                    <input
                      type="number"
                      min="0"
                      value={Number(em.attenuation_recovery ?? 25)}
                      oninput={(e) =>
                        patchRuleDef(activeRuleEntry.id, {
                          emission: {
                            ...em,
                            attenuation_recovery: Math.max(
                              0,
                              Number((e.currentTarget as HTMLInputElement).value) || 0,
                            ),
                          },
                        })}
                    />
                  </label>
                  <label class="field-label">
                    <span>Signature Recovery (permille)</span>
                    <input
                      type="number"
                      min="0"
                      max="1000"
                      value={Number(em.signature_recovery_permille ?? 75)}
                      oninput={(e) =>
                        patchRuleDef(activeRuleEntry.id, {
                          emission: {
                            ...em,
                            signature_recovery_permille: Math.max(
                              0,
                              Number((e.currentTarget as HTMLInputElement).value) || 0,
                            ),
                          },
                        })}
                    />
                  </label>
                </div>
              {:else}
                <strong>
                  Detection Envelope: {profile.maxRangeM} m max · Share {profile.shareRangeM} m · Classify {profile.classifyAfterS} s
                </strong>
                {#if profile.terrainPoints.length > 0}
                  <div class="bar-list">
                    {#each profile.terrainPoints as tp (tp.terrain)}
                      {@const movePct = Math.min(100, Math.round((tp.movingRangeM / Math.max(1, profile.maxRangeM)) * 100))}
                      {@const stopPct = Math.min(100, Math.round((tp.stoppedRangeM / Math.max(1, profile.maxRangeM)) * 100))}
                      <div class="bar-row">
                        <span class="bar-label">{tp.terrain}</span>
                        <div class="bar-track">
                          <div class="bar-fill primary" style={`width: ${movePct}%`}></div>
                          <div class="bar-fill secondary" style={`width: ${stopPct}%`}></div>
                        </div>
                        <span class="bar-val">{tp.movingRangeM}m / {tp.stoppedRangeM}m</span>
                      </div>
                    {/each}
                  </div>
                {/if}
              {/if}
            </div>
            {@const sensorEnv = simulateSensorDetectionEnvelope(
              def as JsonValue,
              sensorEnvJamPods,
              sensorEnvHasFilter,
            )}
            {@const sensorPackReadiness = analyzeSensorEwPackReadiness(documentJson)}
            <div class="calc-box" data-testid="sensor-ew-matrix">
              {#if sensorPackReadiness.isSensorPack}
                <div class="calc-head" data-testid="sensor-ew-pack-readiness-bar">
                  <span>
                    <strong>
                      EW Suite Readiness Grade {sensorPackReadiness.grade} ({sensorPackReadiness.readinessScore}%)
                    </strong>
                    · {sensorPackReadiness.sensorCount} entry(s) ({sensorPackReadiness.sightCount} sight / {sensorPackReadiness.jammerCount} jammer / {sensorPackReadiness.filterCount} filter) · Triad {sensorPackReadiness.triadClearRangeM}m → {sensorPackReadiness.triadJammedRangeM}m → {sensorPackReadiness.triadBurnThroughRangeM}m
                    {#if sensorPackReadiness.dualRoleConflictIds.length > 0}
                      · {sensorPackReadiness.dualRoleConflictIds.length} dual-role conflict(s)
                    {/if}
                    {#if sensorPackReadiness.overCancellingFilterIds.length > 0}
                      · {sensorPackReadiness.overCancellingFilterIds.length} over-cancelling filter(s)
                    {/if}
                  </span>
                  {#if documentJson && sensorPackReadiness.autoFixableCount > 0}
                    <button
                      type="button"
                      class="mini-btn"
                      data-testid="sensor-ew-heal-pack-btn"
                      onclick={() => {
                        if (!documentJson) return;
                        const res = healSensorEwPack(documentJson);
                        if (res.changed) onChange(res.doc);
                      }}
                    >
                      Heal Sensor/EW Pack ({sensorPackReadiness.autoFixableCount})
                    </button>
                  {/if}
                </div>
              {/if}
              {#if catalogSensorEwSuite}
                <div class="calc-head" data-testid="catalog-sensor-ew-suite-bar">
                  <span>
                    <strong>
                      Multi-Pack EW Suite: Grade {catalogSensorEwSuite.grade} ({catalogSensorEwSuite.suiteScore}%)
                    </strong>
                    · {catalogSensorEwSuite.totalEntries} entry(s) in {catalogSensorEwSuite.totalPacks} pack(s) · {catalogSensorEwSuite.sightCount} sight / {catalogSensorEwSuite.jammerCount} jammer / {catalogSensorEwSuite.filterCount} filter · Triad {catalogSensorEwSuite.triadClearRangeM}m → {catalogSensorEwSuite.triadJammedOnePodRangeM}m → {catalogSensorEwSuite.triadBurnThroughOnePodRangeM}m (+{catalogSensorEwSuite.filterNetRecoveryPct}%)
                  </span>
                  <button
                    type="button"
                    class="mini-btn"
                    data-testid="copy-sensor-ew-suite-md-btn"
                    onclick={copySensorEwSuiteMarkdown}
                  >
                    Copy EW Suite Matrix (.md)
                  </button>
                  {#if sensorEwSuiteCopyNote}
                    <span data-testid="sensor-ew-suite-copy-note">{sensorEwSuiteCopyNote}</span>
                  {/if}
                </div>
              {/if}
              <div class="calc-head">
                <strong>
                  Doc 16 Counter-Detection Matrix ({ewReport.clearRangeM}m clear → {ewReport.jammedOnePodRangeM}m jammed → {ewReport.burnThroughOnePodRangeM}m filtered)
                </strong>
                {#if documentJson && ewReport.findings.length > 0}
                  <button
                    type="button"
                    class="mini-btn"
                    onclick={() => {
                      if (!documentJson) return;
                      const { doc: fixed, fixedCount } = normalizeSensorCounterBounds(
                        documentJson,
                        activeRuleEntry.id,
                      );
                      if (fixedCount > 0) onChange(fixed);
                    }}
                  >
                    Normalize Sensor Bounds
                  </button>
                {/if}
              </div>
              <div class="mind-chip-row" aria-label="Sensor and counter-detection presets">
                {#each SENSOR_EW_PRESETS as preset (preset.id)}
                  <button
                    type="button"
                    class="mini-btn"
                    onclick={() => {
                      if (!documentJson) return;
                      onChange(applySensorEwPreset(documentJson, activeRuleEntry.id, preset.id));
                    }}
                  >
                    {preset.shortLabel}
                  </button>
                {/each}
              </div>
              <div class="band-list">
                {#each ewReport.scenarios as sc (sc.id)}
                  <span class="band-pill">
                    <strong>{sc.label}:</strong> {sc.rangeM} m ({sc.lightWoodsPierced ? "pierces light woods" : "blocked by woods"})
                  </span>
                {/each}
              </div>
              <div class="mind-chip-row" aria-label="Terrain jamming envelope controls">
                <span>Jam Pods:</span>
                {#each [0, 1, 2] as podCount (podCount)}
                  <button
                    type="button"
                    class="mini-btn"
                    onclick={() => (sensorEnvJamPods = podCount)}
                  >
                    {podCount}x Jam{sensorEnvJamPods === podCount ? " ✓" : ""}
                  </button>
                {/each}
                <button
                  type="button"
                  class="mini-btn"
                  onclick={() => (sensorEnvHasFilter = !sensorEnvHasFilter)}
                >
                  Filter: {sensorEnvHasFilter ? "On" : "Off"}
                </button>
                <span class="band-pill" data-testid="sensor-envelope-summary">
                  Budget {sensorEnv.attenuationBudget} · Sig {sensorEnv.effectiveSigPermille}‰ · {sensorEnv.piercedCoverCount}/6 cover
                </span>
              </div>
              <div class="band-list" aria-label="Terrain detection envelope">
                {#each sensorEnv.rows as row (row.terrain)}
                  <span class="band-pill">
                    {row.terrain}: {row.movingRangeM}m / {row.stoppedRangeM}m ({row.piercesCover ? "pierce" : "blocked"})
                  </span>
                {/each}
              </div>
              {#each ewReport.findings as f, idx (`${f.code}-${idx}`)}
                <div class="warn-line">[{f.code}] {f.message}</div>
              {/each}
            </div>
          {:else if activeRuleEntry.kind === "core"}
            <div class="field-grid">
              <label class="field-label">
                <span>Label</span>
                <input
                  type="text"
                  value={String(def.label ?? "")}
                  oninput={(e) =>
                    patchRuleDef(activeRuleEntry.id, {
                      label: (e.currentTarget as HTMLInputElement).value,
                    })}
                />
              </label>
              <label class="field-label">
                <span>Core Class (`I` | `II` | `III`)</span>
                <select
                  value={String(def.class ?? "I")}
                  onchange={(e) =>
                    patchRuleDef(activeRuleEntry.id, {
                      class: (e.currentTarget as HTMLSelectElement).value,
                    })}
                >
                  <option value="I">Class I (Doctrine — 1,500 ops / 1.0s)</option>
                  <option value="II">Class II (Line — 3,000 ops / 0.5s)</option>
                  <option value="III">Class III (Command — 4,500 ops / 0.25s)</option>
                </select>
              </label>
              <label class="checkbox-field">
                <input
                  type="checkbox"
                  checked={Boolean(def.governed)}
                  onchange={(e) =>
                    patchRuleDef(activeRuleEntry.id, {
                      governed: (e.currentTarget as HTMLInputElement).checked,
                    })}
                />
                <span>Governed Core (`governed: true`)</span>
              </label>
            </div>
            <ResolutionAmmoCorePlantStudio
              kind="core"
              {def}
              {documentJson}
              {stagedFiles}
              onPatch={(patch) => patchRuleDef(activeRuleEntry.id, patch)}
              onChangeDoc={onChange}
            />
          {:else if activeRuleEntry.kind === "plant"}
            <div class="field-grid">
              <label class="field-label">
                <span>Label</span>
                <input
                  type="text"
                  value={String(def.label ?? "")}
                  oninput={(e) =>
                    patchRuleDef(activeRuleEntry.id, {
                      label: (e.currentTarget as HTMLInputElement).value,
                    })}
                />
              </label>
              <label class="field-label">
                <span>Plant Dry Mass (kg)</span>
                <input
                  type="number"
                  min="50"
                  step="100"
                  value={Number(def.mass_kg ?? 1000)}
                  oninput={(e) =>
                    patchRuleDef(activeRuleEntry.id, {
                      mass_kg: Math.max(
                        50,
                        Number((e.currentTarget as HTMLInputElement).value) || 50,
                      ),
                    })}
                />
              </label>
            </div>
            <div class="calc-box">
              <strong>
                Mass: {(Number(def.mass_kg ?? 0) / 1000).toFixed(2)} t · Operating States: {Array.isArray(def.states) ? (def.states as string[]).join(" → ") : "off → starting → online"}
              </strong>
            </div>
            <ResolutionAmmoCorePlantStudio
              kind="plant"
              {def}
              {documentJson}
              {stagedFiles}
              onPatch={(patch) => patchRuleDef(activeRuleEntry.id, patch)}
              onChangeDoc={onChange}
            />
          {:else if activeRuleEntry.kind === "space_mount"}
            {@const mountSummary = parseSpaceMountSummary(def as JsonValue)}
            {@const mountBallistics = analyzeSpaceMountBallistics(def as JsonValue)}
            {@const mountPackReadiness = analyzeSpaceMountPackReadiness(documentJson)}
            {@const p = mountSummary.params}
            <div class="calc-box">
              <strong>{mountSummary.headline}</strong>
              <span class="band-pill">{mountSummary.secondary}</span>
            </div>
            <div class="calc-box" data-testid="space-mount-ballistics">
              {#if mountPackReadiness.isSpaceMountPack}
                <div class="calc-head" data-testid="space-mount-pack-readiness-bar">
                  <span>
                    <strong>
                      Ordnance Readiness Grade {mountPackReadiness.grade} ({mountPackReadiness.readinessScore}%)
                    </strong>
                    · {mountPackReadiness.mountCount} mount(s) ({mountPackReadiness.tubesCount} tubes / {mountPackReadiness.laserCount} laser / {mountPackReadiness.spinalCount} spinal / {mountPackReadiness.pointDefenceCount} rotary) · {mountPackReadiness.familyCoveragePct}% family coverage
                    {#if mountPackReadiness.overheatingLaserIds.length > 0}
                      · {mountPackReadiness.overheatingLaserIds.length} overheating laser(s)
                    {/if}
                    {#if mountPackReadiness.missingFamilies.length > 0}
                      · Missing: {mountPackReadiness.missingFamilies.join(", ")}
                    {/if}
                  </span>
                  {#if documentJson && mountPackReadiness.autoFixableCount > 0}
                    <button
                      type="button"
                      class="mini-btn"
                      data-testid="space-mount-heal-pack-btn"
                      onclick={() => {
                        if (!documentJson) return;
                        const res = healSpaceMountPack(documentJson);
                        if (res.changed) onChange(res.doc);
                      }}
                    >
                      Heal Ordnance Pack ({mountPackReadiness.autoFixableCount})
                    </button>
                  {/if}
                </div>
              {/if}
              {#if catalogSpaceOrdnanceSuite}
                <div class="calc-head" data-testid="catalog-space-ordnance-bar">
                  <span>
                    <strong>
                      Space Ordnance Matrix: Grade {catalogSpaceOrdnanceSuite.grade} ({catalogSpaceOrdnanceSuite.suiteScore}%)
                    </strong>
                    · {catalogSpaceOrdnanceSuite.totalFits} fit(s) × {catalogSpaceOrdnanceSuite.totalMounts} mount(s) ({catalogSpaceOrdnanceSuite.coveredFamilies.length}/4 families) · {catalogSpaceOrdnanceSuite.resolvedSlotCount}/{catalogSpaceOrdnanceSuite.totalSlotCount} slots linked
                  </span>
                  <button
                    type="button"
                    class="mini-btn"
                    data-testid="copy-space-ordnance-md-btn"
                    onclick={copySpaceOrdnanceMarkdown}
                  >
                    Copy Ordnance Matrix (.md)
                  </button>
                  {#if spaceOrdnanceCopyNote}
                    <span data-testid="space-ordnance-copy-note">{spaceOrdnanceCopyNote}</span>
                  {/if}
                </div>
              {/if}
              <div class="calc-head">
                <strong>
                  Doc 49 Engagement Envelope ({mountBallistics.sustainedDpm} sustained dmg/min · Max {mountBallistics.maxRangeKm} km)
                </strong>
                {#if documentJson && mountBallistics.errorCount > 0}
                  <button
                    type="button"
                    class="mini-btn"
                    onclick={() => {
                      if (!documentJson) return;
                      const { doc: fixed, fixedCount } = normalizeSpaceMountBounds(
                        documentJson,
                        activeRuleEntry.id,
                      );
                      if (fixedCount > 0) onChange(fixed);
                    }}
                  >
                    Normalize Mount Bounds
                  </button>
                {/if}
              </div>
              <div class="mind-chip-row" aria-label="Space mount archetype presets">
                {#each SPACE_MOUNT_PRESETS as preset (preset.id)}
                  <button
                    type="button"
                    class="mini-btn"
                    onclick={() => {
                      if (!documentJson) return;
                      onChange(applySpaceMountPreset(documentJson, activeRuleEntry.id, preset.id));
                    }}
                  >
                    {preset.shortLabel}
                  </button>
                {/each}
              </div>
              <div class="band-list">
                {#each mountBallistics.envelope as pt, idx (`${pt.label}-${idx}`)}
                  <span class="band-pill"><strong>{pt.label}:</strong> {pt.metricValue}</span>
                {/each}
              </div>
              {#each mountBallistics.findings as f, idx (`${f.code}-${idx}`)}
                <div class="warn-line">[{f.code}] {f.message}</div>
              {/each}
            </div>
            <div class="field-grid">
              <label class="field-label">
                <span>Mount Label</span>
                <input
                  type="text"
                  value={String(def.label ?? "")}
                  oninput={(e) =>
                    patchRuleDef(activeRuleEntry.id, {
                      label: (e.currentTarget as HTMLInputElement).value,
                    })}
                />
              </label>
              {#if mountSummary.familyKind === "tubes"}
                <label class="field-label">
                  <span>Salvo Size (1..8)</span>
                  <input
                    type="number"
                    min="1"
                    max="8"
                    value={Number(p.salvo ?? 2)}
                    oninput={(e) =>
                      documentJson &&
                      commitBoundedInt((e.currentTarget as HTMLInputElement).value, 1, 8, 1, false, (salvo) =>
                        onChange(updateSpaceMountFamily(documentJson, activeRuleEntry.id, "tubes", { salvo })),
                      )}
                    onchange={(e) =>
                      documentJson &&
                      commitBoundedInt((e.currentTarget as HTMLInputElement).value, 1, 8, 1, true, (salvo) =>
                        onChange(updateSpaceMountFamily(documentJson, activeRuleEntry.id, "tubes", { salvo })),
                      )}
                  />
                </label>
                <label class="field-label">
                  <span>Reload (5000..3600000 ms)</span>
                  <input
                    type="number"
                    min="5000"
                    max="3600000"
                    step="500"
                    value={Number(p.reload_ms ?? 8000)}
                    oninput={(e) =>
                      documentJson &&
                      commitBoundedInt((e.currentTarget as HTMLInputElement).value, 5000, 3600000, 5000, false, (reload_ms) =>
                        onChange(updateSpaceMountFamily(documentJson, activeRuleEntry.id, "tubes", { reload_ms })),
                      )}
                    onchange={(e) =>
                      documentJson &&
                      commitBoundedInt((e.currentTarget as HTMLInputElement).value, 5000, 3600000, 5000, true, (reload_ms) =>
                        onChange(updateSpaceMountFamily(documentJson, activeRuleEntry.id, "tubes", { reload_ms })),
                      )}
                  />
                </label>
                <label class="field-label">
                  <span>Warhead Damage (1..100000)</span>
                  <input
                    type="number"
                    min="1"
                    max="100000"
                    value={Number(p.warhead_damage ?? 180)}
                    oninput={(e) =>
                      documentJson &&
                      commitBoundedInt((e.currentTarget as HTMLInputElement).value, 1, 100000, 1, false, (warhead_damage) =>
                        onChange(updateSpaceMountFamily(documentJson, activeRuleEntry.id, "tubes", { warhead_damage })),
                      )}
                    onchange={(e) =>
                      documentJson &&
                      commitBoundedInt((e.currentTarget as HTMLInputElement).value, 1, 100000, 1, true, (warhead_damage) =>
                        onChange(updateSpaceMountFamily(documentJson, activeRuleEntry.id, "tubes", { warhead_damage })),
                      )}
                  />
                </label>
                <label class="field-label">
                  <span>Torpedo Delta-V (1..100000 m/s)</span>
                  <input
                    type="number"
                    min="1"
                    max="100000"
                    step="500"
                    value={Number(p.dv_mps ?? 12000)}
                    oninput={(e) =>
                      documentJson &&
                      commitBoundedInt((e.currentTarget as HTMLInputElement).value, 1, 100000, 500, false, (dv_mps) =>
                        onChange(updateSpaceMountFamily(documentJson, activeRuleEntry.id, "tubes", { dv_mps })),
                      )}
                    onchange={(e) =>
                      documentJson &&
                      commitBoundedInt((e.currentTarget as HTMLInputElement).value, 1, 100000, 500, true, (dv_mps) =>
                        onChange(updateSpaceMountFamily(documentJson, activeRuleEntry.id, "tubes", { dv_mps })),
                      )}
                  />
                </label>
              {:else if mountSummary.familyKind === "laser"}
                <label class="field-label">
                  <span>Base Damage (1..100000)</span>
                  <input
                    type="number"
                    min="1"
                    max="100000"
                    value={Number(p.base_damage ?? 30)}
                    oninput={(e) =>
                      documentJson &&
                      commitBoundedInt((e.currentTarget as HTMLInputElement).value, 1, 100000, 1, false, (base_damage) =>
                        onChange(updateSpaceMountFamily(documentJson, activeRuleEntry.id, "laser", { base_damage })),
                      )}
                    onchange={(e) =>
                      documentJson &&
                      commitBoundedInt((e.currentTarget as HTMLInputElement).value, 1, 100000, 1, true, (base_damage) =>
                        onChange(updateSpaceMountFamily(documentJson, activeRuleEntry.id, "laser", { base_damage })),
                      )}
                  />
                </label>
                <label class="field-label">
                  <span>Half-Damage Falloff (1000..2000000 m)</span>
                  <input
                    type="number"
                    min="1000"
                    max="2000000"
                    step="1000"
                    value={Number(p.falloff_half_m ?? 25000)}
                    oninput={(e) =>
                      documentJson &&
                      commitBoundedInt((e.currentTarget as HTMLInputElement).value, 1000, 2000000, 1000, false, (falloff_half_m) =>
                        onChange(updateSpaceMountFamily(documentJson, activeRuleEntry.id, "laser", { falloff_half_m })),
                      )}
                    onchange={(e) =>
                      documentJson &&
                      commitBoundedInt((e.currentTarget as HTMLInputElement).value, 1000, 2000000, 1000, true, (falloff_half_m) =>
                        onChange(updateSpaceMountFamily(documentJson, activeRuleEntry.id, "laser", { falloff_half_m })),
                      )}
                  />
                </label>
                <label class="field-label">
                  <span>Max Range (1..2000000 m)</span>
                  <input
                    type="number"
                    min="1"
                    max="2000000"
                    step="5000"
                    value={Number(p.max_range_m ?? 150000)}
                    oninput={(e) =>
                      documentJson &&
                      commitBoundedInt((e.currentTarget as HTMLInputElement).value, 1, 2000000, 5000, false, (max_range_m) =>
                        onChange(updateSpaceMountFamily(documentJson, activeRuleEntry.id, "laser", { max_range_m })),
                      )}
                    onchange={(e) =>
                      documentJson &&
                      commitBoundedInt((e.currentTarget as HTMLInputElement).value, 1, 2000000, 5000, true, (max_range_m) =>
                        onChange(updateSpaceMountFamily(documentJson, activeRuleEntry.id, "laser", { max_range_m })),
                      )}
                  />
                </label>
                <label class="field-label">
                  <span>Missile Defense Range (1..2000000 m)</span>
                  <input
                    type="number"
                    min="1"
                    max="2000000"
                    step="1000"
                    value={Number(p.defence_range_m ?? 45000)}
                    oninput={(e) =>
                      documentJson &&
                      commitBoundedInt((e.currentTarget as HTMLInputElement).value, 1, 2000000, 1000, false, (defence_range_m) =>
                        onChange(updateSpaceMountFamily(documentJson, activeRuleEntry.id, "laser", { defence_range_m })),
                      )}
                    onchange={(e) =>
                      documentJson &&
                      commitBoundedInt((e.currentTarget as HTMLInputElement).value, 1, 2000000, 1000, true, (defence_range_m) =>
                        onChange(updateSpaceMountFamily(documentJson, activeRuleEntry.id, "laser", { defence_range_m })),
                      )}
                  />
                </label>
              {:else if mountSummary.familyKind === "spinal"}
                <label class="field-label">
                  <span>Muzzle Velocity (1000..1000000 m/s)</span>
                  <input
                    type="number"
                    min="1000"
                    max="1000000"
                    step="1000"
                    value={Number(p.muzzle_mps ?? 20000)}
                    oninput={(e) =>
                      documentJson &&
                      commitBoundedInt((e.currentTarget as HTMLInputElement).value, 1000, 1000000, 1000, false, (muzzle_mps) =>
                        onChange(updateSpaceMountFamily(documentJson, activeRuleEntry.id, "spinal", { muzzle_mps })),
                      )}
                    onchange={(e) =>
                      documentJson &&
                      commitBoundedInt((e.currentTarget as HTMLInputElement).value, 1000, 1000000, 1000, true, (muzzle_mps) =>
                        onChange(updateSpaceMountFamily(documentJson, activeRuleEntry.id, "spinal", { muzzle_mps })),
                      )}
                  />
                </label>
                <label class="field-label">
                  <span>Round Damage (1..100000)</span>
                  <input
                    type="number"
                    min="1"
                    max="100000"
                    value={Number(p.round_damage ?? 145)}
                    oninput={(e) =>
                      documentJson &&
                      commitBoundedInt((e.currentTarget as HTMLInputElement).value, 1, 100000, 1, false, (round_damage) =>
                        onChange(updateSpaceMountFamily(documentJson, activeRuleEntry.id, "spinal", { round_damage })),
                      )}
                    onchange={(e) =>
                      documentJson &&
                      commitBoundedInt((e.currentTarget as HTMLInputElement).value, 1, 100000, 1, true, (round_damage) =>
                        onChange(updateSpaceMountFamily(documentJson, activeRuleEntry.id, "spinal", { round_damage })),
                      )}
                  />
                </label>
                <label class="field-label">
                  <span>Max Range (1..2000000 m)</span>
                  <input
                    type="number"
                    min="1"
                    max="2000000"
                    step="10000"
                    value={Number(p.max_range_m ?? 250000)}
                    oninput={(e) =>
                      documentJson &&
                      commitBoundedInt((e.currentTarget as HTMLInputElement).value, 1, 2000000, 10000, false, (max_range_m) =>
                        onChange(updateSpaceMountFamily(documentJson, activeRuleEntry.id, "spinal", { max_range_m })),
                      )}
                    onchange={(e) =>
                      documentJson &&
                      commitBoundedInt((e.currentTarget as HTMLInputElement).value, 1, 2000000, 10000, true, (max_range_m) =>
                        onChange(updateSpaceMountFamily(documentJson, activeRuleEntry.id, "spinal", { max_range_m })),
                      )}
                  />
                </label>
                <label class="field-label">
                  <span>Cycle (5000..3600000 ms)</span>
                  <input
                    type="number"
                    min="5000"
                    max="3600000"
                    step="500"
                    value={Number(p.cycle_ms ?? 6000)}
                    oninput={(e) =>
                      documentJson &&
                      commitBoundedInt((e.currentTarget as HTMLInputElement).value, 5000, 3600000, 5000, false, (cycle_ms) =>
                        onChange(updateSpaceMountFamily(documentJson, activeRuleEntry.id, "spinal", { cycle_ms })),
                      )}
                    onchange={(e) =>
                      documentJson &&
                      commitBoundedInt((e.currentTarget as HTMLInputElement).value, 5000, 3600000, 5000, true, (cycle_ms) =>
                        onChange(updateSpaceMountFamily(documentJson, activeRuleEntry.id, "spinal", { cycle_ms })),
                      )}
                  />
                </label>
              {:else if mountSummary.familyKind === "point_defence"}
                <label class="field-label">
                  <span>Envelope (1..2000000 m)</span>
                  <input
                    type="number"
                    min="1"
                    max="2000000"
                    step="500"
                    value={Number(p.envelope_m ?? 4000)}
                    oninput={(e) =>
                      documentJson &&
                      commitBoundedInt((e.currentTarget as HTMLInputElement).value, 1, 2000000, 500, false, (envelope_m) =>
                        onChange(updateSpaceMountFamily(documentJson, activeRuleEntry.id, "point_defence", { envelope_m })),
                      )}
                    onchange={(e) =>
                      documentJson &&
                      commitBoundedInt((e.currentTarget as HTMLInputElement).value, 1, 2000000, 500, true, (envelope_m) =>
                        onChange(updateSpaceMountFamily(documentJson, activeRuleEntry.id, "point_defence", { envelope_m })),
                      )}
                  />
                </label>
                <label class="field-label">
                  <span>Damage per Burst (1..1000)</span>
                  <input
                    type="number"
                    min="1"
                    max="1000"
                    value={Number(p.damage_per_burst ?? 50)}
                    oninput={(e) =>
                      documentJson &&
                      commitBoundedInt((e.currentTarget as HTMLInputElement).value, 1, 1000, 1, false, (damage_per_burst) =>
                        onChange(updateSpaceMountFamily(documentJson, activeRuleEntry.id, "point_defence", { damage_per_burst })),
                      )}
                    onchange={(e) =>
                      documentJson &&
                      commitBoundedInt((e.currentTarget as HTMLInputElement).value, 1, 1000, 1, true, (damage_per_burst) =>
                        onChange(updateSpaceMountFamily(documentJson, activeRuleEntry.id, "point_defence", { damage_per_burst })),
                      )}
                  />
                </label>
                <label class="field-label">
                  <span>Cycle (250..3600000 ms)</span>
                  <input
                    type="number"
                    min="250"
                    max="3600000"
                    step="50"
                    value={Number(p.cycle_ms ?? 500)}
                    oninput={(e) =>
                      documentJson &&
                      commitBoundedInt((e.currentTarget as HTMLInputElement).value, 250, 3600000, 250, false, (cycle_ms) =>
                        onChange(updateSpaceMountFamily(documentJson, activeRuleEntry.id, "point_defence", { cycle_ms })),
                      )}
                    onchange={(e) =>
                      documentJson &&
                      commitBoundedInt((e.currentTarget as HTMLInputElement).value, 250, 3600000, 250, true, (cycle_ms) =>
                        onChange(updateSpaceMountFamily(documentJson, activeRuleEntry.id, "point_defence", { cycle_ms })),
                      )}
                  />
                </label>
                <label class="field-label">
                  <span>Burst Rounds (1..10000)</span>
                  <input
                    type="number"
                    min="1"
                    max="10000"
                    value={Number(p.burst_rounds ?? 50)}
                    oninput={(e) =>
                      documentJson &&
                      commitBoundedInt((e.currentTarget as HTMLInputElement).value, 1, 10000, 1, false, (burst_rounds) =>
                        onChange(updateSpaceMountFamily(documentJson, activeRuleEntry.id, "point_defence", { burst_rounds })),
                      )}
                    onchange={(e) =>
                      documentJson &&
                      commitBoundedInt((e.currentTarget as HTMLInputElement).value, 1, 10000, 1, true, (burst_rounds) =>
                        onChange(updateSpaceMountFamily(documentJson, activeRuleEntry.id, "point_defence", { burst_rounds })),
                      )}
                  />
                </label>
              {/if}
            </div>
          {:else if activeRuleEntry.kind === "space_fit"}
            {@const mounts = Array.isArray(def.mounts) ? (def.mounts as Array<Record<string, unknown>>) : []}
            {@const rcs = (def.rcs ?? {}) as Record<string, number>}
            <div class="field-grid">
              <label class="field-label">
                <span>Fit Label</span>
                <input
                  type="text"
                  value={String(def.label ?? "")}
                  oninput={(e) =>
                    patchRuleDef(activeRuleEntry.id, {
                      label: (e.currentTarget as HTMLInputElement).value,
                    })}
                />
              </label>
              <label class="field-label">
                <span>Hull Unit ID</span>
                <input
                  type="text"
                  value={String(def.unit ?? "")}
                  oninput={(e) =>
                    patchRuleDef(activeRuleEntry.id, {
                      unit: (e.currentTarget as HTMLInputElement).value,
                    })}
                />
              </label>
              <label class="field-label">
                <span>Decoy Countermeasures (0..64)</span>
                <input
                  type="number"
                  min="0"
                  max="64"
                  value={Number(def.decoys ?? 0)}
                  oninput={(e) =>
                    commitBoundedInt((e.currentTarget as HTMLInputElement).value, 0, 64, 0, false, (decoys) =>
                      patchRuleDef(activeRuleEntry.id, { decoys }),
                    )}
                  onchange={(e) =>
                    commitBoundedInt((e.currentTarget as HTMLInputElement).value, 0, 64, 0, true, (decoys) =>
                      patchRuleDef(activeRuleEntry.id, { decoys }),
                    )}
                />
              </label>
              <label class="field-label">
                <span>RCS Attitude (1..10000 mdeg/s/frame)</span>
                <input
                  type="number"
                  min="1"
                  max="10000"
                  value={Number(rcs.attitude_rate_mdeg_s_per_frame ?? 180)}
                  oninput={(e) =>
                    commitBoundedInt((e.currentTarget as HTMLInputElement).value, 1, 10000, 10, false, (attitude_rate_mdeg_s_per_frame) =>
                      patchRuleDef(activeRuleEntry.id, { rcs: { ...rcs, attitude_rate_mdeg_s_per_frame } }),
                    )}
                  onchange={(e) =>
                    commitBoundedInt((e.currentTarget as HTMLInputElement).value, 1, 10000, 10, true, (attitude_rate_mdeg_s_per_frame) =>
                      patchRuleDef(activeRuleEntry.id, { rcs: { ...rcs, attitude_rate_mdeg_s_per_frame } }),
                    )}
                />
              </label>
            </div>

            <div class="calc-box">
              <div class="calc-head">
                <strong>Space Combat Hardpoint Loadout ({mounts.length}/16 mounts)</strong>
                <button
                  type="button"
                  class="mini-btn"
                  disabled={mounts.length >= 16}
                  onclick={() =>
                    documentJson &&
                    onChange(
                      addSpaceFitMount(documentJson, activeRuleEntry.id, {
                        id: nextUniqueMountId(
                          mounts.map((m) => String(m.id ?? "")),
                          "mount",
                        ),
                        mount: "tacsim.space_mount.rotary_pd",
                        magazine: 2000,
                      }),
                    )}
                >
                  Add Mount
                </button>
              </div>
              <div class="band-editor-list">
                {#each mounts as m, idx (idx)}
                  {@const mountIdStr = String(m.mount ?? "")}
                  {@const isLaserMount = isLaserSpaceMountId(mountIdStr)}
                  {@const magCap = spaceMountMagazineCap(mountIdStr) ?? 60000}
                  <div class="band-row">
                    <input
                      class="compact-text"
                      type="text"
                      value={String(m.id ?? "")}
                      onchange={(e) =>
                        documentJson &&
                        onChange(
                          updateSpaceFitMount(documentJson, activeRuleEntry.id, idx, {
                            id: (e.currentTarget as HTMLInputElement).value,
                          }),
                        )}
                    />
                    <select
                      class="compact-select"
                      value={mountIdStr}
                      onchange={(e) =>
                        documentJson &&
                        onChange(
                          updateSpaceFitMount(documentJson, activeRuleEntry.id, idx, {
                            mount: (e.currentTarget as HTMLSelectElement).value,
                          }),
                        )}
                    >
                      <option value="tacsim.space_mount.turret_laser">turret_laser</option>
                      <option value="tacsim.space_mount.turret_laser_short">turret_laser_short</option>
                      <option value="tacsim.space_mount.rotary_pd">rotary_pd</option>
                      <option value="tacsim.space_mount.twin_tubes">twin_tubes</option>
                      <option value="tacsim.space_mount.spinal_gun">spinal_gun</option>
                      <option value="tacsim.space_mount.spinal_gun_slow">spinal_gun_slow</option>
                    </select>
                    {#if isLaserMount}
                      {@const laserModes = Array.isArray(m.modes) ? (m.modes as string[]) : ["offence", "defence"]}
                      <label class="inline-num">
                        <span>Start Mode</span>
                        <select
                          class="compact-select"
                          value={String(m.mode ?? laserModes[0] ?? "offence")}
                          onchange={(e) => {
                            const nextMode = (e.currentTarget as HTMLSelectElement).value;
                            const nextModes = laserModes.includes(nextMode)
                              ? laserModes
                              : [...laserModes, nextMode];
                            if (documentJson) {
                              onChange(
                                updateSpaceFitMount(documentJson, activeRuleEntry.id, idx, {
                                  modes: nextModes,
                                  mode: nextMode,
                                }),
                              );
                            }
                          }}
                        >
                          <option value="offence">offence</option>
                          <option value="defence">defence</option>
                        </select>
                      </label>
                    {:else}
                      <label class="inline-num">
                        <span>Mag</span>
                        <input
                          type="number"
                          min="0"
                          max={magCap}
                          value={Number(m.magazine ?? 0)}
                          oninput={(e) =>
                            documentJson &&
                            commitBoundedInt((e.currentTarget as HTMLInputElement).value, 0, magCap, 0, false, (magazine) =>
                              onChange(updateSpaceFitMount(documentJson, activeRuleEntry.id, idx, { magazine })),
                            )}
                          onchange={(e) =>
                            documentJson &&
                            commitBoundedInt((e.currentTarget as HTMLInputElement).value, 0, magCap, 0, true, (magazine) =>
                              onChange(updateSpaceFitMount(documentJson, activeRuleEntry.id, idx, { magazine })),
                            )}
                        />
                      </label>
                    {/if}
                    <button
                      type="button"
                      class="mini-btn danger"
                      onclick={() =>
                        documentJson &&
                        onChange(removeSpaceFitMount(documentJson, activeRuleEntry.id, idx))}
                    >
                      Remove
                    </button>
                  </div>
                {/each}
              </div>
            </div>

            {#if documentJson}
              {@const spaceFitPackReadiness = analyzeSpaceFitPackReadiness(
                documentJson,
                unitsCatalog,
              )}
              {@const fitAudit = analyzeSpaceFit(def as JsonValue)}
              {@const salvoSim = simulateSalvoInterception(
                def as JsonValue,
                salvoSimIncoming,
                salvoSimUseDecoy,
              )}
              <div class="calc-box" aria-label="Space fit salvo screen and RCS damping audit">
                {#if spaceFitPackReadiness.isSpaceFitPack}
                  <div class="calc-head" data-testid="space-fit-pack-readiness-bar">
                    <span>
                      <strong>
                        Fleet Readiness Grade {spaceFitPackReadiness.grade} ({spaceFitPackReadiness.readinessScore}%)
                      </strong>
                      · {spaceFitPackReadiness.fitCount} fit(s) ({spaceFitPackReadiness.warshipCount} warship / {spaceFitPackReadiness.haulerCount} hauler{#if spaceFitPackReadiness.unscreenedCount > 0} / {spaceFitPackReadiness.unscreenedCount} unscreened{/if}) · Fleet coverage {spaceFitPackReadiness.fleetCoveragePct}%
                      {#if spaceFitPackReadiness.unknownMountRefCount > 0}
                        · {spaceFitPackReadiness.unknownMountRefCount} dangling mount(s)
                      {/if}
                      {#if spaceFitPackReadiness.missingSpaceMountsRequire}
                        · Missing requires: tacsim.pack.space_mounts
                      {/if}
                    </span>
                    {#if spaceFitPackReadiness.autoFixableCount > 0}
                      <button
                        type="button"
                        class="mini-btn"
                        data-testid="space-fit-heal-pack-btn"
                        onclick={() => {
                          if (!documentJson) return;
                          const res = healSpaceFitPack(documentJson, unitsCatalog);
                          if (res.changed) onChange(res.doc);
                        }}
                      >
                        Heal Fleet Fits ({spaceFitPackReadiness.autoFixableCount})
                      </button>
                    {/if}
                  </div>
                {/if}
                {#if catalogSpaceOrdnanceSuite}
                  <div class="calc-head" data-testid="catalog-space-ordnance-bar">
                    <span>
                      <strong>
                        Space Ordnance Matrix: Grade {catalogSpaceOrdnanceSuite.grade} ({catalogSpaceOrdnanceSuite.suiteScore}%)
                      </strong>
                      · {catalogSpaceOrdnanceSuite.totalFits} fit(s) × {catalogSpaceOrdnanceSuite.totalMounts} mount(s) ({catalogSpaceOrdnanceSuite.coveredFamilies.length}/4 families) · {catalogSpaceOrdnanceSuite.resolvedSlotCount}/{catalogSpaceOrdnanceSuite.totalSlotCount} slots linked
                    </span>
                    <button
                      type="button"
                      class="mini-btn"
                      data-testid="copy-space-ordnance-md-btn"
                      onclick={copySpaceOrdnanceMarkdown}
                    >
                      Copy Ordnance Matrix (.md)
                    </button>
                    {#if spaceOrdnanceCopyNote}
                      <span data-testid="space-ordnance-copy-note">{spaceOrdnanceCopyNote}</span>
                    {/if}
                  </div>
                {/if}
                <div class="calc-head">
                  <strong>
                    Salvo Screen: {fitAudit.screenRating === "warship" ? "Warship Screen" : fitAudit.screenRating === "hauler" ? "Hauler Screen" : "Unscreened"} ({fitAudit.screenCapacity} torp/salvo) · Readiness {fitAudit.readinessScore}%
                  </strong>
                  <div class="mind-template-btns">
                    {#if !fitAudit.rcsBalanced}
                      <button
                        type="button"
                        class="mini-btn"
                        onclick={() =>
                          documentJson &&
                          onChange(balanceSpaceFitRcsDamping(documentJson, activeRuleEntry.id))}
                      >
                        Balance RCS Damping (50%)
                      </button>
                    {/if}
                    {#if fitAudit.offenseLasers > 0 && fitAudit.screenRating !== "warship"}
                      <button
                        type="button"
                        class="mini-btn"
                        onclick={() =>
                          documentJson &&
                          onChange(
                            flipDualModeLaserPosture(documentJson, activeRuleEntry.id, "defence"),
                          )}
                      >
                        Flip Laser to Defense
                      </button>
                    {/if}
                    {#if fitAudit.findings.length > 0}
                      <button
                        type="button"
                        class="mini-btn"
                        onclick={() => {
                          if (!documentJson) return;
                          const res = repairSpaceFit(documentJson, activeRuleEntry.id);
                          if (res.fixedCount > 0) {
                            onChange(res.doc);
                          }
                        }}
                      >
                        Heal Space Fit
                      </button>
                    {/if}
                  </div>
                </div>
                <div class="mind-chip-row" aria-label="Space fit loadout presets">
                  {#each SPACE_FIT_PRESETS as preset (preset.id)}
                    <button
                      type="button"
                      class="mini-btn"
                      onclick={() => {
                        if (!documentJson) return;
                        onChange(applySpaceFitPreset(documentJson, activeRuleEntry.id, preset.id));
                      }}
                    >
                      {preset.shortLabel}
                    </button>
                  {/each}
                </div>
                <div class="mind-chip-row" aria-label="Torpedo salvo intercept simulator">
                  <span>Incoming Salvo:</span>
                  {#each [2, 4, 6] as cnt (cnt)}
                    <button
                      type="button"
                      class="mini-btn"
                      onclick={() => (salvoSimIncoming = cnt)}
                    >
                      {cnt} Torps{salvoSimIncoming === cnt ? " ✓" : ""}
                    </button>
                  {/each}
                  <button
                    type="button"
                    class="mini-btn"
                    onclick={() => (salvoSimUseDecoy = !salvoSimUseDecoy)}
                  >
                    Decoy: {salvoSimUseDecoy ? "On" : "Off"}
                  </button>
                  <span class="band-pill" data-testid="salvo-intercept-summary">
                    {salvoSim.interceptPct}% stopped ({salvoSim.decoyDiverted} decoy + {salvoSim.laserIntercepted} laser + {salvoSim.pdcIntercepted} rotary) · {salvoSim.leakers} leaker(s) ({salvoSim.leakerDamage} dmg)
                  </span>
                </div>
                <div class="card-sub">
                  6-DOF Damping: {fitAudit.transDampPct}% trans / {fitAudit.attitudeDampPct}% attitude / {fitAudit.rollDampPct}% roll · Rotary Endurance: {fitAudit.pdcBurstEnduranceS}s · Torpedoes: {fitAudit.torpedoSalvos} salvo(s) · Spinal: {fitAudit.spinalEnduranceS}s
                </div>
                {#if fitAudit.findings.length > 0}
                  <div class="mind-warns">
                    {#each fitAudit.findings as f, fIdx (fIdx)}
                      <span class="hw-warn">[{f.code}] {f.message}</span>
                    {/each}
                  </div>
                {/if}
              </div>
            {/if}
          {:else if activeRuleEntry.kind === "recipe"}
            {@const econ = computeRecipeEconomics(def as JsonValue, goodsCatalog)}
            {@const maxBar = Math.max(1, econ.inputCostCr, econ.outputValueCr)}
            {#if supplyGraph && supplyGraph.recipes.length > 0}
              <div class="calc-box">
                <div class="calc-head">
                  <strong>
                    Commodity Supply-Chain Flow ({supplyGraph.recipes.length} recipes · {supplyGraph.commodities.length} commodities · Avg Margin {supplyGraph.averageMarginPct}%)
                  </strong>
                  {#if supplyGraph.underwaterRecipeIds.length > 0}
                    <span class="supply-warn">
                      {supplyGraph.underwaterRecipeIds.length} underwater recipe(s)
                    </span>
                  {/if}
                </div>
                <div class="supply-svg-wrap">
                  <svg
                    viewBox={`0 0 ${supplyGraph.width} ${supplyGraph.height}`}
                    class="supply-svg"
                    aria-label="Commodity supply-chain flow diagram"
                  >
                    <text x="95" y="16" text-anchor="middle" fill="#8b949e" font-size="10">
                      Inputs &amp; Ores
                    </text>
                    <text x="380" y="16" text-anchor="middle" fill="#8b949e" font-size="10">
                      Recipes &amp; Margin
                    </text>
                    <text x="665" y="16" text-anchor="middle" fill="#8b949e" font-size="10">
                      Finished Goods &amp; Kits
                    </text>
                    {#each supplyGraph.edges as edge, eIdx (`${edge.fromId}-${edge.toId}-${eIdx}`)}
                      {@const focused =
                        edge.fromId === activeRuleEntry.id || edge.toId === activeRuleEntry.id}
                      <path
                        d={edge.path}
                        fill="none"
                        stroke={focused ? "#58a6ff" : "#30363d"}
                        stroke-width={focused ? 2.2 : 1.1}
                        opacity={focused ? 0.95 : 0.48}
                      />
                    {/each}
                    {#each supplyGraph.commodities as c (c.id)}
                      {@const rel =
                        c.consumedBy.includes(activeRuleEntry.id) ||
                        c.producedBy.includes(activeRuleEntry.id)}
                      <g transform={`translate(${c.x}, ${c.y})`}>
                        <rect
                          x="-74"
                          y="-14"
                          width="148"
                          height="28"
                          rx="4"
                          fill={c.tier === "finished" ? "#12261e" : "#151d28"}
                          stroke={rel ? "#79c0ff" : "#30363d"}
                          stroke-width={rel ? 1.6 : 1}
                        />
                        <text x="0" y="-1" text-anchor="middle" fill="#e6edf3" font-size="9.5">
                          {c.label.slice(0, 21)}
                        </text>
                        <text x="0" y="10" text-anchor="middle" fill="#8b949e" font-size="8">
                          {c.referenceCr !== null ? `${c.referenceCr} cr` : c.tier}
                        </text>
                      </g>
                    {/each}
                    {#each supplyGraph.recipes as rec (rec.id)}
                      {@const active = rec.id === activeRuleEntry.id}
                      <g
                        transform={`translate(${rec.x}, ${rec.y})`}
                        class="supply-recipe-node"
                        role="button"
                        tabindex="0"
                        onclick={() => (selectedId = rec.id)}
                        onkeydown={(e) => {
                          if (e.key === "Enter" || e.key === " ") selectedId = rec.id;
                        }}
                      >
                        <rect
                          x="-86"
                          y="-15"
                          width="172"
                          height="30"
                          rx="5"
                          fill={rec.underwater ? "#2b161b" : active ? "#172b42" : "#161b22"}
                          stroke={active ? "#58a6ff" : rec.underwater ? "#f85149" : "#3fb950"}
                          stroke-width={active ? 2 : 1.2}
                        />
                        <text x="0" y="-1" text-anchor="middle" fill="#e6edf3" font-size="9.5">
                          {rec.label.slice(0, 24)}
                        </text>
                        <text
                          x="0"
                          y="10"
                          text-anchor="middle"
                          fill={rec.underwater ? "#ff7b72" : "#7ee787"}
                          font-size="8"
                        >
                          {rec.workUnits}h · {rec.marginPct >= 0 ? "+" : ""}{rec.marginPct}%
                        </text>
                      </g>
                    {/each}
                  </svg>
                </div>
              </div>
            {/if}
            <div class="field-grid">
              <label class="field-label">
                <span>Recipe Label</span>
                <input
                  type="text"
                  value={String(def.label ?? "")}
                  oninput={(e) =>
                    patchRuleDef(activeRuleEntry.id, {
                      label: (e.currentTarget as HTMLInputElement).value,
                    })}
                />
              </label>
              <label class="field-label">
                <span>Work Units (IC hours)</span>
                <input
                  type="number"
                  min="1"
                  value={Number(def.work_units ?? 1)}
                  oninput={(e) =>
                    patchRuleDef(activeRuleEntry.id, {
                      work_units: Math.max(1, Number((e.currentTarget as HTMLInputElement).value) || 1),
                    })}
                />
              </label>
              <label class="field-label">
                <span>Output Lots</span>
                <select
                  value={String(def.output_lots ?? "pooled")}
                  onchange={(e) =>
                    patchRuleDef(activeRuleEntry.id, {
                      output_lots: (e.currentTarget as HTMLSelectElement).value,
                    })}
                >
                  <option value="pooled">pooled</option>
                  <option value="each">each</option>
                </select>
              </label>
            </div>

            <div class="calc-box">
              <strong>
                Bill of Materials Economics: Input {econ.inputCostCr.toLocaleString()} cr → Output {econ.outputValueCr.toLocaleString()} cr · Margin {econ.grossMarginCr >= 0 ? "+" : ""}{econ.grossMarginCr.toLocaleString()} cr ({econ.marginPct}%) · {econ.valuePerWorkUnitCr} cr/work-unit
              </strong>
              <div class="bar-list">
                <div class="bar-row">
                  <span class="bar-label">Input Cost</span>
                  <div class="bar-track">
                    <div
                      class="bar-fill warn"
                      style={`width: ${Math.round((econ.inputCostCr / maxBar) * 100)}%`}
                    ></div>
                  </div>
                  <span class="bar-val">{econ.inputCostCr.toLocaleString()} cr</span>
                </div>
                <div class="bar-row">
                  <span class="bar-label">Output Value</span>
                  <div class="bar-track">
                    <div
                      class="bar-fill good"
                      style={`width: ${Math.round((econ.outputValueCr / maxBar) * 100)}%`}
                    ></div>
                  </div>
                  <span class="bar-val">{econ.outputValueCr.toLocaleString()} cr</span>
                </div>
              </div>
              {#if econ.unknownCommodities.length > 0}
                <span class="band-pill">
                  Unpriced commodities (not in reference table): {econ.unknownCommodities.join(", ")}
                </span>
              {/if}

              <div class="bom-columns">
                <div class="bom-col">
                  <div class="calc-head">
                    <strong>Inputs ({econ.inputs.length})</strong>
                    <button
                      type="button"
                      class="mini-btn"
                      onclick={() =>
                        documentJson &&
                        onChange(
                          addRecipeLine(
                            documentJson,
                            activeRuleEntry.id,
                            "inputs",
                            goodsCatalog[0]?.id ?? "structural_alloys",
                            1,
                          ),
                        )}
                    >
                      Add Input
                    </button>
                  </div>
                  {#each econ.inputs as line, idx (idx)}
                    <div class="band-row">
                      <input
                        class="compact-text"
                        type="text"
                        value={line.commodity}
                        oninput={(e) =>
                          documentJson &&
                          onChange(
                            updateRecipeLine(documentJson, activeRuleEntry.id, "inputs", idx, {
                              commodity: (e.currentTarget as HTMLInputElement).value,
                            }),
                          )}
                      />
                      <input
                        class="compact-num"
                        type="number"
                        min="1"
                        value={line.units}
                        oninput={(e) =>
                          documentJson &&
                          onChange(
                            updateRecipeLine(documentJson, activeRuleEntry.id, "inputs", idx, {
                              units: Math.max(1, Number((e.currentTarget as HTMLInputElement).value) || 1),
                            }),
                          )}
                      />
                      <span class="band-meta">{line.lineTotalCr} cr</span>
                      <button
                        type="button"
                        class="mini-btn danger"
                        onclick={() =>
                          documentJson &&
                          onChange(removeRecipeLine(documentJson, activeRuleEntry.id, "inputs", idx))}
                      >
                        ×
                      </button>
                    </div>
                  {/each}
                </div>

                <div class="bom-col">
                  <div class="calc-head">
                    <strong>Outputs ({econ.outputs.length})</strong>
                    <button
                      type="button"
                      class="mini-btn"
                      onclick={() =>
                        documentJson &&
                        onChange(
                          addRecipeLine(
                            documentJson,
                            activeRuleEntry.id,
                            "outputs",
                            goodsCatalog[0]?.id ?? "industrial_parts",
                            1,
                          ),
                        )}
                    >
                      Add Output
                    </button>
                  </div>
                  {#each econ.outputs as line, idx (idx)}
                    <div class="band-row">
                      <input
                        class="compact-text"
                        type="text"
                        value={line.commodity}
                        oninput={(e) =>
                          documentJson &&
                          onChange(
                            updateRecipeLine(documentJson, activeRuleEntry.id, "outputs", idx, {
                              commodity: (e.currentTarget as HTMLInputElement).value,
                            }),
                          )}
                      />
                      <input
                        class="compact-num"
                        type="number"
                        min="1"
                        value={line.units}
                        oninput={(e) =>
                          documentJson &&
                          onChange(
                            updateRecipeLine(documentJson, activeRuleEntry.id, "outputs", idx, {
                              units: Math.max(1, Number((e.currentTarget as HTMLInputElement).value) || 1),
                            }),
                          )}
                      />
                      <span class="band-meta">{line.lineTotalCr} cr</span>
                      <button
                        type="button"
                        class="mini-btn danger"
                        onclick={() =>
                          documentJson &&
                          onChange(removeRecipeLine(documentJson, activeRuleEntry.id, "outputs", idx))}
                      >
                        ×
                      </button>
                    </div>
                  {/each}
                </div>
              </div>
            </div>

            {#if documentJson}
              {@const hullReadiness = analyzeHullLayupReadiness(
                documentJson,
                unitsCatalog,
                goodsCatalog,
                shipyardStdSlipways,
                shipyardHeavySlipways,
              )}
              {@const hullAudit = hullReadiness.audit}
              {#if hullAudit.isHullPack}
                {@const activeHullRow = hullAudit.rows.find((r) => r.entryId === activeRuleEntry.id) ?? null}
                {@const yardQueue = hullReadiness.queue}
                <div class="calc-box" data-testid="hull-layup-audit">
                  <div class="calc-head" data-testid="hull-layup-readiness-bar">
                    <span>
                      <strong>
                        Shipyard Fleet Readiness Grade {hullReadiness.grade} ({hullReadiness.readinessScore}%)
                      </strong>
                      · Fleet Coverage {hullReadiness.fleetCoveragePct}%
                      {#if hullReadiness.uncoveredUnitIds.length > 0}
                        · {hullReadiness.uncoveredUnitIds.length} uncovered unit(s)
                      {/if}
                      {#if hullReadiness.orphanHullEntryIds.length > 0}
                        · {hullReadiness.orphanHullEntryIds.length} orphan hull(s)
                      {/if}
                      · Slipway Util {hullReadiness.stdSlipwayUtilizationPct}% std / {hullReadiness.heavySlipwayUtilizationPct}% hvy
                    </span>
                    {#if hullReadiness.autoFixableCount > 0}
                      <button
                        type="button"
                        class="mini-btn"
                        data-testid="hull-heal-fleet-btn"
                        onclick={() => {
                          if (!documentJson) return;
                          const res = healHullLayupFleetPack(
                            documentJson,
                            unitsCatalog,
                            goodsCatalog,
                          );
                          if (res.changed) onChange(res.doc);
                        }}
                      >
                        Heal Shipyard Fleet ({hullReadiness.autoFixableCount})
                      </button>
                    {/if}
                  </div>
                  <div class="calc-head">
                    <strong>
                      Shipyard Hull Layup Parity: {hullAudit.healthScore}% · {hullAudit.hullCount} hulls ({hullAudit.lightHullCount} light / {hullAudit.heavyHullCount} heavy) · {hullAudit.totalSlipwayHours}h slipway
                    </strong>
                    {#if hullAudit.findings.length > 0}
                      <button
                        type="button"
                        class="mini-btn"
                        onclick={() => {
                          if (!documentJson) return;
                          const { doc: fixed, fixedCount } = repairHullLayupPack(
                            documentJson,
                            unitsCatalog,
                          );
                          if (fixedCount > 0) onChange(fixed);
                        }}
                      >
                        Sync Hull Layup BOM
                      </button>
                    {/if}
                  </div>
                  <div class="mind-chip-row" data-testid="hull-layup-presets" aria-label="Shipyard hull layup presets">
                    <span class="card-sub">Stamp Hull:</span>
                    {#each HULL_LAYUP_PRESETS as hp (hp.id)}
                      <button
                        type="button"
                        class="mini-btn"
                        onclick={() => {
                          if (!documentJson) return;
                          const res = stampHullLayupPreset(documentJson, hp.id);
                          if (res.createdId) {
                            selectedId = res.createdId;
                            onChange(res.doc);
                          }
                        }}
                      >
                        {hp.buttonLabel}
                      </button>
                    {/each}
                  </div>
                  <div class="mind-chip-row" data-testid="shipyard-queue-sim">
                    <span class="card-sub">Std Slipways:</span>
                    {#each [1, 2, 3] as sc (sc)}
                      <button
                        type="button"
                        class="mini-btn"
                        onclick={() => (shipyardStdSlipways = sc)}
                      >
                        Std {sc}
                      </button>
                    {/each}
                    <span class="card-sub">Heavy Slipways:</span>
                    {#each [1, 2, 3] as hc (hc)}
                      <button
                        type="button"
                        class="mini-btn"
                        onclick={() => (shipyardHeavySlipways = hc)}
                      >
                        Hvy {hc}
                      </button>
                    {/each}
                  </div>
                  <div class="card-sub" data-testid="shipyard-queue-summary">
                    Fleet Queue ({yardQueue.standardSlipways} std / {yardQueue.heavySlipways} hvy): {yardQueue.fleetMakespanDays}d makespan ({yardQueue.fleetMakespanHours}h · Std {yardQueue.standardMakespanDays}d / Hvy {yardQueue.heavyMakespanDays}d · Bottleneck: {yardQueue.bottleneckTier}) · Total BOM: {yardQueue.totalAlloysT}t alloys + {yardQueue.totalFittingsT}t parts ({yardQueue.totalFleetBillCr.toLocaleString()} cr)
                  </div>
                  {#if activeHullRow}
                    <div class="card-sub">
                      Dry Mass: {activeHullRow.dryMassT > 0 ? `${activeHullRow.dryMassT}t` : "unmatched"} · Bulk: {activeHullRow.alloysT}t alloys / {activeHullRow.fittingsT}t parts ({activeHullRow.alloySharePct}% vs {activeHullRow.expectedSharePct}% target) · Build: {activeHullRow.buildDays}d{activeHullRow.expectedDays !== null ? ` (target ${activeHullRow.expectedDays}d)` : ""} · Yard: {activeHullRow.yardTier} · Bill: {activeHullRow.totalHullBillCr.toLocaleString()} cr ({activeHullRow.materialsCr.toLocaleString()} mat + {activeHullRow.laborAndMarginCr.toLocaleString()} yard)
                    </div>
                  {/if}
                  {#if hullAudit.findings.length > 0}
                    <div class="ind-findings">
                      {#each hullAudit.findings.slice(0, 8) as hf, hIdx (`${hf.code}-${hf.entryId}-${hIdx}`)}
                        <button
                          type="button"
                          class="ind-find-btn"
                          class:err={hf.severity === "error"}
                          onclick={() => (selectedId = hf.entryId)}
                        >
                          [{hf.code}] {hf.message}
                        </button>
                      {/each}
                    </div>
                  {/if}
                </div>
              {/if}
              {@const indReadiness = analyzeIndustryPackReadiness(documentJson, goodsCatalog)}
              {@const indAudit = indReadiness.audit}
              {@const chainFlow = indReadiness.bottlenecks}
              {@const activeRecNode = supplyGraph?.recipes.find((r) => r.id === activeRuleEntry.id) ?? null}
              {@const activePrimaryOut = activeRecNode?.outputs[0]?.commodity ?? ""}
              {@const activeBom = supplyGraph && activePrimaryOut ? expandSupplyChainBom(supplyGraph, activePrimaryOut, 1) : null}
              <div class="readiness-strip" data-testid="industry-readiness-bar">
                <span>
                  Industry Readiness:
                  <strong>Grade {indReadiness.grade} ({indReadiness.readinessScore}%)</strong>
                  · {indReadiness.recipeCount} recipes · {indReadiness.facilityCount} facilities · depth {indReadiness.maxChainDepth} · {indReadiness.totalErrors} err / {indReadiness.totalWarnings} warn
                </span>
                {#if documentJson && indReadiness.autoFixableCount > 0}
                  <button
                    type="button"
                    class="mini-btn"
                    data-testid="industry-heal-full-btn"
                    onclick={() => {
                      if (!documentJson) return;
                      const res = healIndustryPackFull(documentJson, goodsCatalog, 120, 25);
                      if (res.changed) onChange(res.doc);
                    }}
                  >
                    Heal Industry Pack ({indReadiness.autoFixableCount})
                  </button>
                {/if}
              </div>
              <div class="calc-box" aria-label="Industry facility and margin balance audit">
                <div class="calc-head">
                  <strong>
                    Industry Balance: {indAudit.balanceScore}% · Median {indAudit.medianCrPerHour} cr/hr · {indAudit.underwaterCount} underwater · {indAudit.outlierCount} outlier(s) · Chain Flow {chainFlow.balancedChainScore}%
                  </strong>
                  {#if supplyResilience}
                    <span class="badge" data-testid="supply-chain-resilience-bar">
                      {supplyResilience.summary}
                    </span>
                  {/if}
                  {#if catalogEconomyNetwork}
                    <div class="calc-head" data-testid="catalog-economy-network-bar">
                      <span>
                        <strong>
                          Multi-Pack Economy Network: Grade {catalogEconomyNetwork.grade} ({catalogEconomyNetwork.networkScore}%)
                        </strong>
                        · {catalogEconomyNetwork.totalGoods} goods × {catalogEconomyNetwork.totalRecipes} recipes ({catalogEconomyNetwork.standardRecipeCount} mfg / {catalogEconomyNetwork.hullKitRecipeCount} hull) · Depth {catalogEconomyNetwork.maxChainDepth} · {catalogEconomyNetwork.chokepointCount} chokepoint(s)
                      </span>
                      <button
                        type="button"
                        class="mini-btn"
                        data-testid="copy-economy-network-md-btn"
                        onclick={copyEconomyNetworkMarkdown}
                      >
                        Copy Economy Matrix (.md)
                      </button>
                      {#if economyNetworkCopyNote}
                        <span data-testid="economy-network-copy-note">{economyNetworkCopyNote}</span>
                      {/if}
                    </div>
                  {/if}
                  {#if supplyGraph && supplyGraph.underwaterRecipeIds.length > 0}
                    <button
                      type="button"
                      class="mini-btn"
                      data-testid="fix-underwater-recipes-btn"
                      onclick={() => {
                        if (!documentJson) return;
                        const res = rebalanceUnderwaterRecipes(documentJson, goodsCatalog, 25);
                        if (res.fixedRecipeCount > 0) onChange(res.doc);
                      }}
                    >
                      Fix Underwater Recipes ({supplyGraph.underwaterRecipeIds.length})
                    </button>
                  {/if}
                  <button
                    type="button"
                    class="mini-btn"
                    onclick={() => {
                      if (!documentJson) return;
                      const res = autoBalanceAllRecipeWorkUnits(
                        documentJson,
                        goodsCatalog,
                        120,
                      );
                      if (res.adjustedCount > 0) onChange(res.doc);
                    }}
                  >
                    Balance All (120 cr/hr)
                  </button>
                  {#if indAudit.findings.some((f) => f.recipeId === activeRuleEntry.id && f.code === "CR_PER_HOUR_OUTLIER")}
                    <button
                      type="button"
                      class="mini-btn"
                      onclick={() => {
                        if (!documentJson) return;
                        const { updated } = rebalanceRecipeWorkUnits(
                          documentJson,
                          activeRuleEntry.id,
                          goodsCatalog,
                          120,
                        );
                        onChange(updated);
                      }}
                    >
                      Rebalance Work Units (120 cr/hr)
                    </button>
                  {/if}
                  {#if indAudit.findings.some((f) => f.code === "NON_POSITIVE_WORK_UNITS" || f.code === "DUPLICATE_RECIPE_IO" || f.code === "INVALID_OUTPUT_LOTS" || f.code === "MISSING_FACILITY_REQ" || f.code === "CR_PER_HOUR_OUTLIER")}
                    <button
                      type="button"
                      class="mini-btn"
                      onclick={() => {
                        if (!documentJson) return;
                        const { doc: healed, fixedCount } = repairIndustryPack(
                          documentJson,
                          goodsCatalog,
                          120,
                        );
                        if (fixedCount > 0) onChange(healed);
                      }}
                    >
                      Heal Industry Pack
                    </button>
                  {/if}
                </div>
                <div class="mind-chip-row" aria-label="Industry recipe archetype presets">
                  {#each INDUSTRY_RECIPE_PRESETS as preset (preset.id)}
                    <button
                      type="button"
                      class="mini-btn"
                      onclick={() => {
                        if (!documentJson) return;
                        const { doc: stamped, createdRecipeId } = stampIndustryRecipePreset(
                          documentJson,
                          preset.id,
                        );
                        onChange(stamped);
                        selectedId = createdRecipeId;
                      }}
                    >
                      {preset.shortLabel}
                    </button>
                  {/each}
                </div>
                <div class="mind-chip-row">
                  {#each indAudit.facilities as fac (fac.facility)}
                    <span class="band-pill">
                      {fac.facility}: {fac.recipeCount} recipe(s) · {fac.totalWorkUnits}h · avg {fac.avgCrPerHour} cr/hr
                    </span>
                  {/each}
                </div>
                {#if activeBom && activeBom.chainDepth > 0}
                  <div class="mind-chip-row" data-testid="supply-chain-bom">
                    <span class="band-pill">
                      End-to-End BOM ({activeBom.targetCommodity}, depth {activeBom.chainDepth}): Raw {activeBom.totalRawCostCr} cr · Margin {activeBom.endToEndMarginCr} cr ({activeBom.endToEndMarginPct}%) · {activeBom.totalChainWorkUnits}h ({activeBom.endToEndCrPerHour} cr/hr)
                    </span>
                    {#each activeBom.rawFeedstock as rf (rf.commodity)}
                      <span class="band-pill">Raw: {rf.units}x {rf.commodity} ({rf.totalCostCr} cr)</span>
                    {/each}
                  </div>
                {/if}
                {#if chainFlow.intermediates.length > 0}
                  <div class="mind-chip-row" aria-label="Supply-chain intermediate bottlenecks">
                    {#each chainFlow.intermediates as row (row.commodity)}
                      <span class="band-pill">
                        {row.commodity}: {row.producedPerHour} prod / {row.consumedPerHour} cons ({row.coveragePct}%{row.bottlenecked ? " bottleneck" : ""})
                      </span>
                    {/each}
                  </div>
                {/if}
                {#if indReadiness.findings.length > 0}
                  <div class="ind-findings">
                    {#each indReadiness.findings.slice(0, 8) as finding, idx (idx)}
                      <button
                        type="button"
                        class="ind-find-btn"
                        class:err={finding.severity === "error"}
                        onclick={() => {
                          if (finding.recipeId) selectedId = finding.recipeId;
                        }}
                      >
                        [{finding.code}] {finding.message}
                      </button>
                    {/each}
                  </div>
                {/if}
              </div>
            {/if}
          {:else if activeRuleEntry.kind === "hardware_catalogue"}
            {@const hw = analyzeGovernedHardware(def, goodsCatalog)}
            {@const fabSim = simulateGovernedFabMonth(def, goodsCatalog, hardwareFabUtilPct)}
            {@const hwReadiness = documentJson ? analyzeGovernedHardwarePackReadiness(documentJson, goodsCatalog) : null}
            {#if hwReadiness}
              <div class="readiness-strip" data-testid="governed-hardware-readiness-bar">
                <span>
                  Governed Hardware Readiness:
                  <strong>Grade {hwReadiness.grade} ({hwReadiness.readinessScore}%)</strong>
                  · {hwReadiness.coveredProcesses.length}/3 governance processes · {hwReadiness.totalMonthlyDies} dies/mo
                  · {hwReadiness.totalErrors} err / {hwReadiness.totalWarnings} warn
                </span>
                {#if documentJson && hwReadiness.autoFixableCount > 0}
                  <button
                    type="button"
                    class="mini-btn"
                    data-testid="governed-hardware-heal-btn"
                    onclick={() => {
                      if (!documentJson) return;
                      const healed = healGovernedHardwarePack(documentJson, goodsCatalog);
                      if (healed.changed) onChange(healed.doc);
                    }}
                  >
                    Heal Hardware Pack ({hwReadiness.autoFixableCount})
                  </button>
                {/if}
              </div>
            {/if}
            {#if catalogRelayHardwareEcosystem && catalogRelayHardwareEcosystem.totalEcosystemPacks > 0}
              <div class="readiness-strip" data-testid="catalog-relay-hardware-ecosystem-bar">
                <span>
                  Relay &amp; Hardware Ecosystem:
                  <strong>Grade {catalogRelayHardwareEcosystem.grade} ({catalogRelayHardwareEcosystem.ecosystemScore}%)</strong>
                  · {catalogRelayHardwareEcosystem.readyPackCount}/{catalogRelayHardwareEcosystem.totalEcosystemPacks} packs
                  · {catalogRelayHardwareEcosystem.activeRelayNodeCount} nodes / {catalogRelayHardwareEcosystem.activeRelayPairCount} pairs ({catalogRelayHardwareEcosystem.activeTotalBandwidth} u/s)
                  · {catalogRelayHardwareEcosystem.billingGovernmentCount} govs · {catalogRelayHardwareEcosystem.totalMonthlyHardwareDies} dies/mo
                </span>
                <button
                  type="button"
                  class="mini-btn"
                  data-testid="copy-relay-hardware-ecosystem-md-btn"
                  onclick={copyRelayHardwareEcoMarkdown}
                >
                  Copy Ecosystem Matrix (.md)
                </button>
                {#if relayHardwareEcoCopyNote}
                  <span data-testid="relay-hardware-ecosystem-copy-note">{relayHardwareEcoCopyNote}</span>
                {/if}
              </div>
            {/if}
            <div class="mind-chip-row" data-testid="governed-hardware-presets" aria-label="Governed hardware catalogue presets">
              <span class="card-sub">Core Schedule Presets:</span>
              {#each GOVERNED_HARDWARE_PRESETS as preset (preset.id)}
                <button
                  type="button"
                  class="mini-btn"
                  title={preset.summary}
                  onclick={() =>
                    documentJson &&
                    onChange(applyGovernedHardwarePreset(documentJson, activeRuleEntry.id, preset.id))}
                >
                  {preset.shortLabel}
                </button>
              {/each}
            </div>
            <div class="field-grid">
              <label class="field-label">
                <span>Reference Tank Unit</span>
                <input
                  type="text"
                  value={hw.tankUnitId}
                  oninput={(e) =>
                    patchRuleDef(activeRuleEntry.id, {
                      tank: (e.currentTarget as HTMLInputElement).value,
                    })}
                />
              </label>
              <label class="field-label">
                <span>Tank Reference Price (centicredits)</span>
                <input
                  type="number"
                  min="100"
                  step="10000"
                  value={Number(def.tank_minor ?? 10000000)}
                  oninput={(e) =>
                    patchRuleDef(activeRuleEntry.id, {
                      tank_minor: Math.max(100, Number((e.currentTarget as HTMLInputElement).value) || 100),
                    })}
                />
              </label>
              <label class="field-label">
                <span>Fitting Fee (centicredits)</span>
                <input
                  type="number"
                  min="0"
                  step="500"
                  value={Number(def.fitting_minor ?? 10000)}
                  oninput={(e) =>
                    patchRuleDef(activeRuleEntry.id, {
                      fitting_minor: Math.max(0, Number((e.currentTarget as HTMLInputElement).value) || 0),
                    })}
                />
              </label>
              <label class="field-label">
                <span>Ungovern Refit Fee (centicredits)</span>
                <input
                  type="number"
                  min="0"
                  step="500"
                  value={Number(def.ungovern_minor ?? 10000)}
                  oninput={(e) =>
                    patchRuleDef(activeRuleEntry.id, {
                      ungovern_minor: Math.max(0, Number((e.currentTarget as HTMLInputElement).value) || 0),
                    })}
                />
              </label>
              <label class="field-label">
                <span>Integration Markup (permille)</span>
                <input
                  type="number"
                  min="0"
                  value={Number(def.integration_permille ?? 100)}
                  oninput={(e) =>
                    patchRuleDef(activeRuleEntry.id, {
                      integration_permille: Math.max(0, Number((e.currentTarget as HTMLInputElement).value) || 0),
                    })}
                />
              </label>
            </div>

            <div class="calc-box">
              <div class="calc-head">
                <strong>Governed Core Class Economics (Classes I–III)</strong>
                <span class="band-meta">
                  Tank: {hw.tankPriceCr.toLocaleString()} cr · Fit: {hw.fittingFeeCr.toLocaleString()} cr · Ungovern: {hw.ungovernFeeCr.toLocaleString()} cr
                </span>
              </div>
              {#if hw.warnings.length > 0}
                <div class="mind-warns">
                  {#each hw.warnings as w, idx (idx)}
                    <span class="hw-warn">Warning: {w}</span>
                  {/each}
                  <button
                    type="button"
                    class="mini-btn"
                    onclick={() => {
                      if (!documentJson) return;
                      const { doc: repaired, fixedCount } = repairGovernedHardware(
                        documentJson,
                        activeRuleEntry.id,
                        goodsCatalog,
                      );
                      if (fixedCount > 0) onChange(repaired);
                    }}
                  >
                    Normalize Hardware
                  </button>
                </div>
              {/if}
              <div class="calc-box" data-testid="governed-fab-sim">
                <div class="calc-head">
                  <strong>Monthly Fab Supply &amp; Profit Simulator ({fabSim.utilizationPct}% Quota)</strong>
                  <div class="mind-chip-row">
                    {#each [50, 75, 100] as pct (pct)}
                      <button
                        type="button"
                        class="mini-btn"
                        onclick={() => (hardwareFabUtilPct = pct)}
                      >
                        {pct}%
                      </button>
                    {/each}
                  </div>
                </div>
                <div class="card-sub" data-testid="governed-fab-summary">
                  Output: {fabSim.totalDiesProduced} dies ({fabSim.fullLancesOutfitted} lances) · Gross: {fabSim.grossRevenueCr.toLocaleString()} cr · Mat: {fabSim.materialSpendCr.toLocaleString()} cr · Net Profit: {fabSim.netFabProfitCr.toLocaleString()} cr ({fabSim.blendedMarginPct}% margin) · Integration Fees: {fabSim.integrationFeesCr.toLocaleString()} cr
                </div>
                {#if fabSim.feedstock.length > 0}
                  <div class="mind-chip-row">
                    <span class="card-sub">Monthly Feedstock:</span>
                    {#each fabSim.feedstock as row (row.good)}
                      <span class="band-pill">{row.good}: {row.totalUnits} u</span>
                    {/each}
                  </div>
                {/if}
              </div>
              <div class="hw-tier-grid">
                {#each hw.tiers as tier (tier.classIndex)}
                  <div class="hw-tier-card">
                    <div class="calc-head">
                      <strong>{tier.classLabel}</strong>
                      <span class="band-meta">{tier.corePctOfTank}% of tank</span>
                    </div>
                    <div class="field-grid">
                      <label class="field-label">
                        <span>Core Price (minor)</span>
                        <input
                          type="number"
                          min="100"
                          step="10000"
                          value={tier.coreMinor}
                          oninput={(e) =>
                            documentJson &&
                            onChange(
                              updateHardwareClassTuple(
                                documentJson,
                                activeRuleEntry.id,
                                "core_minor",
                                tier.classIndex,
                                Number((e.currentTarget as HTMLInputElement).value) || 100,
                              ),
                            )}
                        />
                      </label>
                      <label class="field-label">
                        <span>Monthly Dies</span>
                        <input
                          type="number"
                          min="0"
                          value={tier.monthlyDies}
                          oninput={(e) =>
                            documentJson &&
                            onChange(
                              updateHardwareClassTuple(
                                documentJson,
                                activeRuleEntry.id,
                                "monthly_dies",
                                tier.classIndex,
                                Number((e.currentTarget as HTMLInputElement).value) || 0,
                              ),
                            )}
                        />
                      </label>
                    </div>
                    <div class="hw-metrics">
                      <span>Price: <strong>{tier.corePriceCr.toLocaleString()} cr</strong></span>
                      <span>Mat Cost: <strong>{tier.materialCostCr.toLocaleString()} cr</strong></span>
                      <span class:hw-neg={tier.grossMarginCr < 0}>
                        Margin: <strong>{tier.grossMarginCr.toLocaleString()} cr ({tier.marginPct}%)</strong>
                      </span>
                      <span>Monthly Vol: <strong>{tier.monthlyCapValueCr.toLocaleString()} cr</strong></span>
                    </div>
                    <div class="hw-chain-block">
                      <div class="calc-head">
                        <span>Die Chain ({tier.dieChain.length})</span>
                        <button
                          type="button"
                          class="mini-btn"
                          disabled={tier.dieChain.length >= 4}
                          onclick={() => {
                            if (!documentJson) return;
                            const used = new Set(tier.dieChain.map((l) => l.good));
                            const nextGood =
                              goodsCatalog.find(
                                (g) => g.id !== "tacsim.electronics" && !used.has(g.id),
                              )?.id ??
                              (!used.has("strategic_ore") ? "strategic_ore" : `material_${tier.dieChain.length + 1}`);
                            onChange(
                              mutateDieChainLine(documentJson, activeRuleEntry.id, tier.classIndex, {
                                type: "add",
                                good: nextGood,
                                units: 1,
                              }),
                            );
                          }}
                        >
                          Add Material
                        </button>
                      </div>
                      {#each tier.dieChain as line, lIdx (lIdx)}
                        <div class="band-row">
                          <input
                            class="compact-text"
                            type="text"
                            value={line.good}
                            oninput={(e) =>
                              documentJson &&
                              onChange(
                                mutateDieChainLine(documentJson, activeRuleEntry.id, tier.classIndex, {
                                  type: "update",
                                  lineIndex: lIdx,
                                  good: (e.currentTarget as HTMLInputElement).value,
                                }),
                              )}
                          />
                          <input
                            class="compact-num"
                            type="number"
                            min="1"
                            value={line.units}
                            oninput={(e) =>
                              documentJson &&
                              onChange(
                                mutateDieChainLine(documentJson, activeRuleEntry.id, tier.classIndex, {
                                  type: "update",
                                  lineIndex: lIdx,
                                  units: Number((e.currentTarget as HTMLInputElement).value) || 1,
                                }),
                              )}
                          />
                          <span class="band-meta">{line.lineTotalCr} cr</span>
                          <button
                            type="button"
                            class="mini-btn danger"
                            onclick={() =>
                              documentJson &&
                              onChange(
                                mutateDieChainLine(documentJson, activeRuleEntry.id, tier.classIndex, {
                                  type: "remove",
                                  lineIndex: lIdx,
                                }),
                              )}
                          >
                            ×
                          </button>
                        </div>
                      {/each}
                    </div>
                  </div>
                {/each}
              </div>
            </div>
          {:else if activeRuleEntry.kind === "hardware_recipe"}
            {@const hr = analyzeHardwareRecipe(def)}
            {@const hwReadiness = documentJson ? analyzeGovernedHardwarePackReadiness(documentJson, goodsCatalog) : null}
            {#if hwReadiness}
              <div class="readiness-strip" data-testid="governed-hardware-readiness-bar">
                <span>
                  Governed Hardware Readiness:
                  <strong>Grade {hwReadiness.grade} ({hwReadiness.readinessScore}%)</strong>
                  · {hwReadiness.coveredProcesses.length}/3 governance processes · {hwReadiness.totalErrors} err / {hwReadiness.totalWarnings} warn
                </span>
                {#if documentJson && hwReadiness.autoFixableCount > 0}
                  <button
                    type="button"
                    class="mini-btn"
                    data-testid="governed-hardware-heal-btn"
                    onclick={() => {
                      if (!documentJson) return;
                      const healed = healGovernedHardwarePack(documentJson, goodsCatalog);
                      if (healed.changed) onChange(healed.doc);
                    }}
                  >
                    Heal Hardware Pack ({hwReadiness.autoFixableCount})
                  </button>
                {/if}
              </div>
            {/if}
            {#if catalogRelayHardwareEcosystem && catalogRelayHardwareEcosystem.totalEcosystemPacks > 0}
              <div class="readiness-strip" data-testid="catalog-relay-hardware-ecosystem-bar">
                <span>
                  Relay &amp; Hardware Ecosystem:
                  <strong>Grade {catalogRelayHardwareEcosystem.grade} ({catalogRelayHardwareEcosystem.ecosystemScore}%)</strong>
                  · {catalogRelayHardwareEcosystem.readyPackCount}/{catalogRelayHardwareEcosystem.totalEcosystemPacks} packs
                  · {catalogRelayHardwareEcosystem.activeRelayNodeCount} nodes / {catalogRelayHardwareEcosystem.activeRelayPairCount} pairs ({catalogRelayHardwareEcosystem.activeTotalBandwidth} u/s)
                  · {catalogRelayHardwareEcosystem.billingGovernmentCount} govs · {catalogRelayHardwareEcosystem.totalMonthlyHardwareDies} dies/mo
                </span>
                <button
                  type="button"
                  class="mini-btn"
                  data-testid="copy-relay-hardware-ecosystem-md-btn"
                  onclick={copyRelayHardwareEcoMarkdown}
                >
                  Copy Ecosystem Matrix (.md)
                </button>
                {#if relayHardwareEcoCopyNote}
                  <span data-testid="relay-hardware-ecosystem-copy-note">{relayHardwareEcoCopyNote}</span>
                {/if}
              </div>
            {/if}
            <div class="mind-chip-row" data-testid="hardware-recipe-presets" aria-label="Hardware recipe presets">
              <span class="card-sub">Process Presets:</span>
              {#each HARDWARE_RECIPE_PRESETS as preset (preset.id)}
                <button
                  type="button"
                  class="mini-btn"
                  onclick={() =>
                    documentJson &&
                    onChange(applyHardwareRecipePreset(documentJson, activeRuleEntry.id, preset.id))}
                >
                  {preset.shortLabel}
                </button>
              {/each}
            </div>
            <div class="field-grid">
              <label class="field-label">
                <span>Recipe Label</span>
                <input
                  type="text"
                  value={hr.label}
                  oninput={(e) =>
                    patchRuleDef(activeRuleEntry.id, {
                      label: (e.currentTarget as HTMLInputElement).value,
                    })}
                />
              </label>
              <label class="field-label">
                <span>Governance Process</span>
                <select
                  value={hr.process}
                  onchange={(e) =>
                    patchRuleDef(activeRuleEntry.id, {
                      process: (e.currentTarget as HTMLSelectElement).value,
                    })}
                >
                  <option value="integrate">integrate</option>
                  <option value="refit">refit</option>
                  <option value="ungovern">ungovern</option>
                </select>
              </label>
            </div>
            <div class="calc-box">
              <div class="calc-head">
                <strong>Class I / II / III Work-Unit Schedule</strong>
                <span class="band-meta">
                  Scaling: 1.0x / {hr.scaleClass2}x / {hr.scaleClass3}x
                </span>
              </div>
              <div class="field-grid">
                {#each [0, 1, 2] as clsIdx (clsIdx)}
                  <label class="field-label">
                    <span>Class {clsIdx + 1} Work Units</span>
                    <input
                      type="number"
                      min="1"
                      value={hr.workUnits[clsIdx]}
                      oninput={(e) =>
                        documentJson &&
                        onChange(
                          updateHardwareClassTuple(
                            documentJson,
                            activeRuleEntry.id,
                            "work_units",
                            clsIdx,
                            Number((e.currentTarget as HTMLInputElement).value) || 1,
                          ),
                        )}
                    />
                  </label>
                {/each}
              </div>
              {#if hr.warnings.length > 0}
                <div class="mind-warns">
                  {#each hr.warnings as w, idx (idx)}
                    <span class="hw-warn">Warning: {w}</span>
                  {/each}
                  <button
                    type="button"
                    class="mini-btn"
                    onclick={() => {
                      if (!documentJson) return;
                      const { doc: repaired, fixedCount } = repairGovernedHardware(
                        documentJson,
                        activeRuleEntry.id,
                        goodsCatalog,
                      );
                      if (fixedCount > 0) onChange(repaired);
                    }}
                  >
                    Normalize Hardware
                  </button>
                </div>
              {/if}
            </div>
          {:else if activeRuleEntry.kind === "resolution"}
            <ResolutionAmmoCorePlantStudio
              kind="resolution"
              {def}
              {documentJson}
              {stagedFiles}
              onPatch={(patch) => patchRuleDef(activeRuleEntry.id, patch)}
              onChangeDoc={onChange}
            />
          {:else if activeRuleEntry.kind === "arena" && documentJson}
            <ArenaStudio
              doc={documentJson}
              {catalog}
              {stagedFiles}
              onChange={(nextDoc) => onChange(nextDoc)}
            />
          {/if}

          {#if typeof def.note === "string"}
            <label class="field-label">
              <span>Designer Note</span>
              <textarea
                rows="3"
                value={String(def.note)}
                oninput={(e) =>
                  patchRuleDef(activeRuleEntry.id, {
                    note: (e.currentTarget as HTMLTextAreaElement).value,
                  })}
              ></textarea>
            </label>
          {/if}
        {/if}
      </div>
    </div>
  {:else if shape === "goods_table"}
    <div class="catalog-workspace">
      <div class="sidebar-col">
        <input
          type="text"
          class="filter-input"
          placeholder="Filter goods..."
          bind:value={searchQuery}
        />
        <div class="card-grid">
          {#each goodsRows as g (g.id)}
            <button
              type="button"
              class="item-card"
              class:selected={activeGood?.id === g.id}
              onclick={() => (selectedId = String(g.id))}
            >
              <div class="card-top">
                <strong>{String(g.label)}</strong>
                <span class="kind-pill">{String(g.stowage)}</span>
              </div>
              <div class="card-sub">
                <code>{String(g.id)}</code> · {String(g.reference_major)} cr/{String(g.quote_unit)}
              </div>
            </button>
          {/each}
        </div>
      </div>

      <div class="inspector-pane">
        {#if activeGood}
          {@const measures = (activeGood.measures ?? {}) as Record<string, number>}
          {@const massKg = Number(measures["si.mass_kg"] ?? 1000)}
          {@const volL = Number(measures["si.volume_l"] ?? 1000)}
          {@const stowSummary = computeHoldStowage(
            massKg,
            volL,
            String(activeGood.stowage ?? "stow.bulk"),
          )}
          {@const drayMassPct = Math.min(100, Math.round(((stowSummary.drayMaxUnits * massKg) / 100_000) * 100))}
          {@const drayVolPct = Math.min(100, Math.round(((stowSummary.drayMaxUnits * volL) / 120_000) * 100))}
          <div class="inspector-head">
            <h4>{String(activeGood.label)} (<code>{String(activeGood.id)}</code>)</h4>
            <div class="head-actions">
              <button
                type="button"
                class="mini-btn"
                onclick={() => {
                  if (!documentJson) return;
                  const res = duplicateGoodRow(documentJson, String(activeGood.id));
                  if (res.goodId) {
                    selectedId = res.goodId;
                    onChange(res.doc);
                  }
                }}
              >
                Duplicate Good
              </button>
              <button
                type="button"
                class="mini-btn danger"
                disabled={totalGoodCount <= 1}
                title={totalGoodCount <= 1 ? "Goods tables require at least one commodity" : "Remove this commodity row"}
                onclick={() => {
                  if (!documentJson) return;
                  const res = removeGoodRow(documentJson, String(activeGood.id));
                  if (res.removed) {
                    selectedId = res.nextGoodId;
                    onChange(res.doc);
                  }
                }}
              >
                Remove Good
              </button>
            </div>
          </div>

          <div class="field-grid">
            <label class="field-label">
              <span>Label</span>
              <input
                type="text"
                value={String(activeGood.label ?? "")}
                oninput={(e) =>
                  documentJson &&
                  onChange(
                    updateGoodRow(documentJson, String(activeGood.id), {
                      label: (e.currentTarget as HTMLInputElement).value,
                    }),
                  )}
              />
            </label>

            <label class="field-label">
              <span>Reference Price Major (cr)</span>
              <input
                type="number"
                min="1"
                value={Number(activeGood.reference_major ?? 100)}
                oninput={(e) =>
                  documentJson &&
                  onChange(
                    updateGoodRow(documentJson, String(activeGood.id), {
                      reference_major:
                        Number((e.currentTarget as HTMLInputElement).value) || 1,
                    }),
                  )}
              />
            </label>

            <label class="field-label">
              <span>Unit Mass (`si.mass_kg`)</span>
              <input
                type="number"
                min="1"
                value={massKg}
                oninput={(e) =>
                  documentJson &&
                  onChange(
                    updateGoodRow(documentJson, String(activeGood.id), {
                      measures: {
                        ...measures,
                        "si.mass_kg":
                          Number((e.currentTarget as HTMLInputElement).value) || 1,
                      },
                    }),
                  )}
              />
            </label>

            <label class="field-label">
              <span>Packed Volume (`si.volume_l`)</span>
              <input
                type="number"
                min="1"
                value={volL}
                oninput={(e) =>
                  documentJson &&
                  onChange(
                    updateGoodRow(documentJson, String(activeGood.id), {
                      measures: {
                        ...measures,
                        "si.volume_l":
                          Number((e.currentTarget as HTMLInputElement).value) || 1,
                      },
                    }),
                  )}
              />
            </label>
          </div>

          <div class="calc-box">
            <strong>Dray &amp; Dray-P Stowage Density Calculator</strong>
            <div class="band-list">
              <div class="band-pill">
                Standard Dray (100 t / 120 m³, <code>stow.bulk</code>):
                <strong>{stowSummary.drayMaxUnits} {String(activeGood.ledger_unit)}</strong>
                ({stowSummary.drayLimitingFactor}) · Full load value {(stowSummary.drayMaxUnits * Number(activeGood.reference_major ?? 0)).toLocaleString()} cr
              </div>
              <div class="band-pill">
                Dray-P (86 t / 103.2 m³, <code>stow.bulk</code> + <code>stow.ore</code>):
                <strong>{stowSummary.drayPMaxUnits} {String(activeGood.ledger_unit)}</strong>
                ({stowSummary.drayPLimitingFactor}) · Full load value {(stowSummary.drayPMaxUnits * Number(activeGood.reference_major ?? 0)).toLocaleString()} cr
              </div>
            </div>
            <div class="bar-list">
              <div class="bar-row">
                <span class="bar-label">Dray Mass</span>
                <div class="bar-track">
                  <div class="bar-fill primary" style={`width: ${drayMassPct}%`}></div>
                </div>
                <span class="bar-val">{drayMassPct}%</span>
              </div>
              <div class="bar-row">
                <span class="bar-label">Dray Volume</span>
                <div class="bar-track">
                  <div class="bar-fill warn" style={`width: ${drayVolPct}%`}></div>
                </div>
                <span class="bar-val">{drayVolPct}%</span>
              </div>
            </div>
          </div>

          {#if documentJson}
            {@const goodsAudit = auditGoodsCatalog(documentJson)}
            {@const holdPlan = planMixedHoldCargo(documentJson, cargoPlannerHull)}
            {@const valueChain = analyzeGoodsValueChain(documentJson)}
            {@const goodsReadiness = analyzeGoodsCatalogReadiness(documentJson)}
            {@const economyDensity = benchmarkGoodsEconomyDensity(documentJson)}
            <div class="calc-box" data-testid="goods-catalog-readiness-bar">
              <div class="calc-head">
                <strong>
                  Goods Catalog Readiness: Grade {goodsReadiness.grade} ({goodsReadiness.readinessScore}%) · {goodsReadiness.totalGoods} goods · {goodsReadiness.totalErrors} err / {goodsReadiness.totalWarnings} warn
                </strong>
                {#if goodsReadiness.autoFixableCount > 0}
                  <button
                    type="button"
                    class="mini-btn"
                    data-testid="goods-heal-full-btn"
                    onclick={() => {
                      if (!documentJson) return;
                      const res = healGoodsCatalogFull(documentJson);
                      if (res.changed) onChange(res.doc);
                    }}
                  >
                    Heal Goods Catalog ({goodsReadiness.autoFixableCount})
                  </button>
                {/if}
              </div>
              {#if economyDensity.totalBenchmarkedGoods > 0}
                <div class="card-sub" data-testid="goods-economy-density-bar">
                  {economyDensity.summary} · Top cr/t: {economyDensity.topCrPerTonneGoodId} ({economyDensity.topCrPerTonne}) · Top cr/m3: {economyDensity.topCrPerM3GoodId} ({economyDensity.topCrPerM3})
                </div>
              {/if}
              {#if catalogEconomyNetwork}
                <div class="calc-head" data-testid="catalog-economy-network-bar">
                  <span>
                    <strong>
                      Multi-Pack Economy Network: Grade {catalogEconomyNetwork.grade} ({catalogEconomyNetwork.networkScore}%)
                    </strong>
                    · {catalogEconomyNetwork.totalGoods} goods × {catalogEconomyNetwork.totalRecipes} recipes ({catalogEconomyNetwork.standardRecipeCount} mfg / {catalogEconomyNetwork.hullKitRecipeCount} hull) · Depth {catalogEconomyNetwork.maxChainDepth}
                  </span>
                  <button
                    type="button"
                    class="mini-btn"
                    data-testid="copy-economy-network-md-btn"
                    onclick={copyEconomyNetworkMarkdown}
                  >
                    Copy Economy Matrix (.md)
                  </button>
                  {#if economyNetworkCopyNote}
                    <span data-testid="economy-network-copy-note">{economyNetworkCopyNote}</span>
                  {/if}
                </div>
              {/if}
            </div>
            <div class="calc-box" data-testid="goods-hold-planner">
              <div class="calc-head">
                <strong>
                  Mixed-Hold Cube-Out vs Weigh-Out Cargo Planner ({holdPlan.hullLabel})
                </strong>
                <div class="mind-chip-row">
                  <button
                    type="button"
                    class="mini-btn"
                    onclick={() => (cargoPlannerHull = "dray")}
                  >
                    Dray 100t
                  </button>
                  <button
                    type="button"
                    class="mini-btn"
                    onclick={() => (cargoPlannerHull = "dray_p")}
                  >
                    Dray-P 86t
                  </button>
                </div>
              </div>
              <div class="band-list" data-testid="goods-hold-plan-summary">
                <span class="band-pill">
                  Eligible: <strong>{holdPlan.eligibleCount}</strong> ({holdPlan.weighOutCount} weigh-out / {holdPlan.cubeOutCount} cube-out)
                </span>
                {#if holdPlan.bestSingle}
                  <span class="band-pill">
                    Best Single: <strong>{holdPlan.bestSingle.units}× {holdPlan.bestSingle.goodId}</strong> = {holdPlan.bestSingle.holdValueCr.toLocaleString()} cr ({holdPlan.bestSingle.massFillPct}% mass / {holdPlan.bestSingle.volumeFillPct}% vol)
                  </span>
                {/if}
                {#if holdPlan.bestCoLoad}
                  <span class="band-pill">
                    Optimal Co-Load: <strong>{holdPlan.bestCoLoad.denseUnits}× {holdPlan.bestCoLoad.denseGoodId} + {holdPlan.bestCoLoad.bulkyUnits}× {holdPlan.bestCoLoad.bulkyGoodId}</strong> = {holdPlan.bestCoLoad.totalValueCr.toLocaleString()} cr ({holdPlan.bestCoLoad.valueLiftPct >= 0 ? "+" : ""}{holdPlan.bestCoLoad.valueLiftPct}% lift · {holdPlan.bestCoLoad.massFillPct}% mass / {holdPlan.bestCoLoad.volumeFillPct}% vol)
                  </span>
                {/if}
              </div>
              <div class="mind-chip-row" data-testid="good-archetype-presets" aria-label="Good archetype presets">
                <span class="card-sub">Stamp Archetype:</span>
                {#each GOOD_ARCHETYPE_PRESETS as gp (gp.id)}
                  <button
                    type="button"
                    class="mini-btn"
                    title={gp.note}
                    onclick={() => {
                      if (!documentJson) return;
                      const res = stampGoodPreset(documentJson, gp.id);
                      if (res.createdId) {
                        selectedId = res.createdId;
                        onChange(res.doc);
                      }
                    }}
                  >
                    {gp.buttonLabel}
                  </button>
                {/each}
              </div>
            </div>
            <div class="calc-box" data-testid="goods-value-chain-panel" aria-label="Goods value-chain price tier audit">
              <div class="calc-head">
                <strong>
                  Value-Chain Price Tiers: Grade {valueChain.valueChainGrade} ({valueChain.valueChainScore}%) · Ore avg {valueChain.oreAvgCrPerTonne} cr/t -&gt; Refined avg {valueChain.refinedAvgCrPerTonne} cr/t ({valueChain.overallRefinedToOreRatio}x)
                </strong>
                {#if valueChain.needsNormalization}
                  <button
                    type="button"
                    class="mini-btn"
                    data-testid="goods-normalize-tiers-btn"
                    onclick={() => {
                      if (!documentJson) return;
                      const res = normalizeGoodsPriceTiers(documentJson);
                      if (res.adjustedCount > 0) onChange(res.doc);
                    }}
                  >
                    Normalize Price Tiers
                  </button>
                {/if}
              </div>
              <div class="band-list">
                <span class="band-pill">
                  Links: {valueChain.healthyLinkCount} healthy / {valueChain.underBreakEvenCount} under 2.5x / {valueChain.invertedLinkCount} inverted · Hold Outliers: {valueChain.holdOutlierCount}
                </span>
                {#each valueChain.links as link (`${link.family}-${link.oreId}-${link.refinedId}`)}
                  <span class="band-pill">
                    {link.family}: {link.oreId} ({link.oreCrPerTonne}) -&gt; {link.refinedId} ({link.refinedCrPerTonne}) · {link.millRatio}x ({link.status})
                  </span>
                {/each}
                {#each valueChain.holdOutliers as outlier (outlier.goodId)}
                  <span class="band-pill">
                    Outlier {outlier.goodId}: {outlier.drayHoldValueCr.toLocaleString()} cr (cap &lt;= {outlier.maxSafeRefMajor} cr/u)
                  </span>
                {/each}
              </div>
            </div>
            <div class="calc-box" aria-label="Goods catalog density and economy audit">
              <div class="calc-head">
                <strong>
                  Catalog Economy Score: {goodsAudit.economyScore}% · {goodsAudit.totalGoods} goods · {goodsAudit.stowageBuckets.length} stowage class(es)
                </strong>
                {#if goodsAudit.errorCount > 0}
                  <button
                    type="button"
                    class="mini-btn"
                    onclick={() => {
                      if (!documentJson) return;
                      const { updated, fixedCount } = repairInvalidGoodMeasures(documentJson);
                      if (fixedCount > 0) onChange(updated);
                    }}
                  >
                    Repair Invalid Measures
                  </button>
                {/if}
              </div>
              <div class="mind-chip-row">
                {#each goodsAudit.stowageBuckets as bucket (bucket.stowage)}
                  <span class="band-pill">
                    {bucket.stowage}: {bucket.count} · avg {bucket.avgCrPerTonne} cr/t
                  </span>
                {/each}
              </div>
              {#if goodsAudit.topHoldValueGoods.length > 0}
                <div class="mind-chip-row">
                  <span class="card-sub">Top Dray Holds:</span>
                  {#each goodsAudit.topHoldValueGoods.slice(0, 4) as row (row.id)}
                    <button
                      type="button"
                      class="mini-btn"
                      onclick={() => (selectedId = row.id)}
                    >
                      {row.label}: {row.drayHoldValueCr.toLocaleString()} cr ({row.bulkDensityKgPerL} kg/L)
                    </button>
                  {/each}
                </div>
              {/if}
              {#if goodsAudit.findings.length > 0}
                <div class="ind-findings">
                  {#each goodsAudit.findings.slice(0, 6) as f, fIdx (fIdx)}
                    <button
                      type="button"
                      class="ind-find-btn"
                      class:err={f.severity === "error"}
                      onclick={() => {
                        if (f.goodId) selectedId = f.goodId;
                      }}
                    >
                      [{f.code}] {f.message}
                    </button>
                  {/each}
                </div>
              {/if}
            </div>
          {/if}
        {/if}
      </div>
    </div>
  {:else if shape === "workshop_tariff" && documentJson}
    {@const preview = computeWorkshopTariffPreview(documentJson)}
    {@const tariff = ((documentJson as Record<string, unknown>).tariff ?? {}) as Record<string, number>}
    <div class="inspector-pane">
      <div class="inspector-head">
        <h4>Workshop Repair &amp; Refit Tariff Schedule</h4>
        <span class="kind-pill" class:danger-pill={preview.exceedsBayCeiling}>
          {preview.exceedsBayCeiling ? "Exceeds 1,000 cr Bay Ceiling" : "Within 1,000 cr Bay Ceiling"}
        </span>
      </div>
      {#if catalogFieldOpsSuite && catalogFieldOpsSuite.totalFieldOpsPacks > 0}
        <div class="readiness-strip" data-testid="catalog-field-ops-suite-bar">
          <span>
            Field-Ops Suite Matrix:
            <strong>Grade {catalogFieldOpsSuite.grade} ({catalogFieldOpsSuite.suiteScore}%)</strong>
            · {catalogFieldOpsSuite.readyPackCount}/{catalogFieldOpsSuite.totalFieldOpsPacks} packs
            · Tools {catalogFieldOpsSuite.coveredToolRoles.length}/3
            {#if catalogFieldOpsSuite.pairedDrillCycles > 0}
              · Paired {catalogFieldOpsSuite.pairedDrillCycles} cycles / {catalogFieldOpsSuite.pairedRichOrePerSortieT}t ({catalogFieldOpsSuite.pairedSortieHours}h)
            {/if}
            · {catalogFieldOpsSuite.totalResourcesDefined} resources · {catalogFieldOpsSuite.templatedGroundUnits} cabs
          </span>
          <button
            type="button"
            class="mini-btn"
            data-testid="copy-field-ops-suite-md-btn"
            onclick={copyFieldOpsSuiteMarkdown}
          >
            Copy Field-Ops Suite (.md)
          </button>
          {#if fieldOpsSuiteCopyNote}
            <span data-testid="field-ops-suite-copy-note">{fieldOpsSuiteCopyNote}</span>
          {/if}
        </div>
      {/if}
      <div class="calc-box">
        <strong>
          Refit Labor: {preview.replaceComponentCr} cr ({preview.replaceComponentHours} IC hr) · Operator Band: {preview.refitMinCr} cr ({preview.minMult}×) to {preview.refitMaxCr} cr ({preview.maxMult}×)
        </strong>
        <span class="band-pill">
          Structural repair: {preview.repairPointCr} cr/pt ({preview.repairPointSec} s/pt) · Rebuild section: {preview.reconstructSectionCr} cr ({preview.reconstructSectionHours} IC hr) · Component repair: {preview.repairComponentCr} cr ({preview.repairComponentHours} IC hr) · Rearm: {preview.ammoRoundCr} cr/rd ({preview.rearmHours} IC hr)
        </span>
      </div>
      <div class="field-grid">
        <label class="field-label">
          <span>Repair / Structural Point (centicredits)</span>
          <input
            type="number"
            min="1"
            value={Number(tariff.cost_per_structural_point_repair ?? 100)}
            oninput={(e) =>
              onChange(
                updateWorkshopTariff(documentJson, {
                  cost_per_structural_point_repair: Math.max(
                    1,
                    Number((e.currentTarget as HTMLInputElement).value) || 1,
                  ),
                }),
              )}
          />
        </label>
        <label class="field-label">
          <span>Rebuild Section Base (centicredits)</span>
          <input
            type="number"
            min="100"
            step="1000"
            value={Number(tariff.base_cost_reconstruct_section ?? 80000)}
            oninput={(e) =>
              onChange(
                updateWorkshopTariff(documentJson, {
                  base_cost_reconstruct_section: Math.max(
                    100,
                    Number((e.currentTarget as HTMLInputElement).value) || 100,
                  ),
                }),
              )}
          />
        </label>
        <label class="field-label">
          <span>Repair Component (centicredits)</span>
          <input
            type="number"
            min="100"
            step="1000"
            value={Number(tariff.cost_repair_component ?? 20000)}
            oninput={(e) =>
              onChange(
                updateWorkshopTariff(documentJson, {
                  cost_repair_component: Math.max(
                    100,
                    Number((e.currentTarget as HTMLInputElement).value) || 100,
                  ),
                }),
              )}
          />
        </label>
        <label class="field-label">
          <span>Replace Component Labor (centicredits)</span>
          <input
            type="number"
            min="100"
            step="1000"
            value={Number(tariff.labor_cost_replace_component ?? 40000)}
            oninput={(e) =>
              onChange(
                updateWorkshopTariff(documentJson, {
                  labor_cost_replace_component: Math.max(
                    100,
                    Number((e.currentTarget as HTMLInputElement).value) || 100,
                  ),
                }),
              )}
          />
        </label>
        <label class="field-label">
          <span>Min Operator Multiplier (permille)</span>
          <input
            type="number"
            min="100"
            max="1000"
            step="50"
            value={Number(tariff.min_multiplier_permille ?? 500)}
            oninput={(e) =>
              onChange(
                updateWorkshopTariff(documentJson, {
                  min_multiplier_permille: Math.max(
                    100,
                    Number((e.currentTarget as HTMLInputElement).value) || 100,
                  ),
                }),
              )}
          />
        </label>
        <label class="field-label">
          <span>Max Operator Multiplier (permille)</span>
          <input
            type="number"
            min="1000"
            max="5000"
            step="50"
            value={Number(tariff.max_multiplier_permille ?? 2000)}
            oninput={(e) =>
              onChange(
                updateWorkshopTariff(documentJson, {
                  max_multiplier_permille: Math.max(
                    1000,
                    Number((e.currentTarget as HTMLInputElement).value) || 1000,
                  ),
                }),
              )}
          />
        </label>
      </div>
      {#if documentJson}
        {@const tariffReadiness = analyzeWorkshopTariffReadiness(documentJson)}
        {@const tariffAudit = tariffReadiness.audit}
        {@const lanceEst = estimateFleetRefitBill(documentJson, {
          structuralPoints: refitStructuralPts,
          rebuiltSections: 1,
          repairedComponents: 1,
          replacedComponents: refitReplacedParts,
          ammoRounds: 40,
          rearmOps: 1,
          operatorMultiplierPermille: refitOperatorMult,
          fleetSize: refitFleetSize,
          berthCount: refitBerthCount,
        })}
        <div class="calc-box" data-testid="workshop-tariff-audit">
          <div class="calc-head" data-testid="workshop-tariff-readiness-bar">
            <span>
              <strong>
                Tariff Readiness Grade {tariffReadiness.grade} ({tariffReadiness.readinessScore}%)
              </strong>
              · Headroom {tariffReadiness.bayCeilingHeadroomCr} cr ({tariffReadiness.bayCeilingUtilizationPct}% of ceiling)
              · {tariffReadiness.readyForRelease ? "Release Ready" : tariffReadiness.nextPriorityAction}
            </span>
            {#if tariffReadiness.autoFixableCount > 0}
              <button
                type="button"
                class="mini-btn"
                data-testid="workshop-heal-tariff-btn"
                onclick={() => {
                  if (!documentJson) return;
                  const res = healWorkshopTariffCompliance(documentJson);
                  if (res.changed) onChange(res.doc);
                }}
              >
                Heal Tariff Compliance ({tariffReadiness.autoFixableCount})
              </button>
            {/if}
          </div>
          <div class="calc-head">
            <strong>
              Fleet Battle-Damage Turnaround Simulator ({tariffAudit.errorCount} errors · Bay ceiling {tariffAudit.bayCeilingCr} cr)
            </strong>
            {#if tariffAudit.errorCount > 0}
              <button
                type="button"
                class="mini-btn"
                onclick={() => {
                  if (!documentJson) return;
                  const { doc: clamped, fixedCount } = clampTariffToBayCeiling(documentJson);
                  if (fixedCount > 0) onChange(clamped);
                }}
              >
                Clamp to Bay Ceiling
              </button>
            {/if}
          </div>
          <div class="mind-chip-row" aria-label="Workshop tariff schedule presets">
            {#each WORKSHOP_TARIFF_PRESETS as preset (preset.id)}
              <button
                type="button"
                class="mini-btn"
                onclick={() => {
                  if (!documentJson) return;
                  onChange(applyWorkshopTariffPreset(documentJson, preset.id));
                }}
              >
                {preset.shortLabel}
              </button>
            {/each}
          </div>
          <div class="field-grid" aria-label="Fleet refit turnaround estimator">
            <label class="field-label">
              <span>Fleet Size (hulls)</span>
              <input type="number" min="1" max="20" bind:value={refitFleetSize} />
            </label>
            <label class="field-label">
              <span>Workshop Berths</span>
              <input type="number" min="1" max="16" bind:value={refitBerthCount} />
            </label>
            <label class="field-label">
              <span>Operator Mult (‰)</span>
              <input type="number" min="250" max="5000" step="50" bind:value={refitOperatorMult} />
            </label>
            <label class="field-label">
              <span>Structural Pts</span>
              <input type="number" min="0" max="2000" step="10" bind:value={refitStructuralPts} />
            </label>
            <label class="field-label">
              <span>Replaced Parts</span>
              <input type="number" min="0" max="10" bind:value={refitReplacedParts} />
            </label>
          </div>
          <div class="band-pill" data-testid="fleet-refit-bill-summary">
            <strong>Lance Estimate ({lanceEst.fleetSize} hulls / {lanceEst.berthCount} berths @ {(lanceEst.clampedMultiplierPermille / 1000).toFixed(2)}x{lanceEst.wasClamped ? " clamped" : ""}):</strong>
            {lanceEst.scaledUnitBillCr.toLocaleString()} cr/hull · {lanceEst.fleetTotalBillCr.toLocaleString()} cr total · {lanceEst.fleetWallHours} hr wall ({lanceEst.unitDurationHours} hr/hull)
          </div>
          <div class="band-list">
            {#each tariffAudit.estimates as est (est.archetypeId)}
              <div class="band-pill">
                <strong>{est.label}:</strong> {est.baseBillCr.toLocaleString()} cr ({est.minBillCr.toLocaleString()}–{est.maxBillCr.toLocaleString()} cr) · {est.baseDurationHours} hr · {est.damageSummary}
              </div>
            {/each}
          </div>
          {#each tariffAudit.findings as f, idx (`${f.code}-${idx}`)}
            <div class="warn-line">[{f.code}] {f.message}</div>
          {/each}
        </div>
      {/if}
    </div>
  {:else if shape === "cab_templates" && documentJson}
    {@const cabReadiness = analyzeCabTemplatesReadiness(documentJson, unitsCatalog)}
    {@const cabAudit = cabReadiness.audit}
    {#if catalogFieldOpsSuite && catalogFieldOpsSuite.totalFieldOpsPacks > 0}
      <div class="readiness-strip" data-testid="catalog-field-ops-suite-bar">
        <span>
          Field-Ops Suite Matrix:
          <strong>Grade {catalogFieldOpsSuite.grade} ({catalogFieldOpsSuite.suiteScore}%)</strong>
          · {catalogFieldOpsSuite.readyPackCount}/{catalogFieldOpsSuite.totalFieldOpsPacks} packs
          · Tools {catalogFieldOpsSuite.coveredToolRoles.length}/3
          {#if catalogFieldOpsSuite.pairedDrillCycles > 0}
            · Paired {catalogFieldOpsSuite.pairedDrillCycles} cycles / {catalogFieldOpsSuite.pairedRichOrePerSortieT}t ({catalogFieldOpsSuite.pairedSortieHours}h)
          {/if}
          · {catalogFieldOpsSuite.totalResourcesDefined} resources · {catalogFieldOpsSuite.templatedGroundUnits} cabs
        </span>
        <button
          type="button"
          class="mini-btn"
          data-testid="copy-field-ops-suite-md-btn"
          onclick={copyFieldOpsSuiteMarkdown}
        >
          Copy Field-Ops Suite (.md)
        </button>
        {#if fieldOpsSuiteCopyNote}
          <span data-testid="field-ops-suite-copy-note">{fieldOpsSuiteCopyNote}</span>
        {/if}
      </div>
    {/if}
    <div class="calc-box" data-testid="cab-templates-audit">
      <div class="calc-head" data-testid="cab-templates-readiness-bar">
        <span>
          <strong>
            Cab Fleet Readiness Grade {cabReadiness.grade} ({cabReadiness.readinessScore}%)
          </strong>
          · Coverage {cabReadiness.fleetCoveragePct}% · Min margin {cabReadiness.minCargoMarginKg} kg
          {#if cabReadiness.misclassifiedUnits.length > 0}
            · {cabReadiness.misclassifiedUnits.length} misclassified
          {/if}
          · {cabReadiness.readyForRelease ? "Release Ready" : cabReadiness.nextPriorityAction}
        </span>
        {#if cabReadiness.autoFixableCount > 0}
          <button
            type="button"
            class="mini-btn"
            data-testid="cab-heal-full-btn"
            onclick={() => {
              if (!documentJson) return;
              const res = healCabTemplatesFull(documentJson, unitsCatalog);
              if (res.changed) onChange(res.doc);
            }}
          >
            Heal Cab Fleet ({cabReadiness.autoFixableCount})
          </button>
        {/if}
      </div>
      <div class="calc-head">
        <strong>
          Cab Template Fleet Coverage Audit ({cabAudit.templateCount} templates · {cabAudit.coveredUnitCount} units covered · {cabAudit.errorCount} errors, {cabAudit.warnCount} warnings)
        </strong>
        {#if cabAudit.uncoveredGroundUnits.length > 0}
          <button
            type="button"
            class="mini-btn"
            onclick={() => {
              if (!documentJson) return;
              const { doc: assigned, assignedCount } = autoAssignUncoveredCabUnits(
                documentJson,
                unitsCatalog,
              );
              if (assignedCount > 0) onChange(assigned);
            }}
          >
            Assign {cabAudit.uncoveredGroundUnits.length} Uncovered Unit(s)
          </button>
        {/if}
        {#if cabAudit.errorCount > 0}
          <button
            type="button"
            class="mini-btn"
            onclick={() => {
              if (!documentJson) return;
              const { doc: fixed, fixedCount } = repairCabTemplateConflicts(documentJson);
              if (fixedCount > 0) onChange(fixed);
            }}
          >
            Repair Conflicts &amp; Payload
          </button>
        {/if}
      </div>
      <div class="band-list">
        {#each cabAudit.rows as row (row.templateKey)}
          <span class="band-pill">
            {row.templateKey}: {row.unitCount} units · {row.berths} berth · cargo margin {row.cargoMarginKg} kg
          </span>
        {/each}
      </div>
      {#each cabAudit.findings as f, idx (`${f.code}-${f.templateKey}-${idx}`)}
        <div class="warn-line">[{f.code}] {f.message}</div>
      {/each}
    </div>
    <div class="catalog-workspace">
      <div class="card-grid">
        {#each cabTemplateEntries as item (item.key)}
          {@const applies = Array.isArray(item.tmpl.applies) ? item.tmpl.applies : []}
          <button
            type="button"
            class="item-card"
            class:selected={activeCabTemplate?.key === item.key}
            onclick={() => (selectedId = item.key)}
          >
            <div class="card-top">
              <strong>{item.key}</strong>
              <span class="kind-pill">{applies.length} units</span>
            </div>
            <div class="card-sub">Cab &amp; locker template</div>
          </button>
        {/each}
      </div>

      <div class="inspector-pane">
        {#if activeCabTemplate}
          {@const logi = (activeCabTemplate.tmpl.logistics ?? {}) as Record<string, number>}
          {@const applies = Array.isArray(activeCabTemplate.tmpl.applies) ? (activeCabTemplate.tmpl.applies as string[]) : []}
          <div class="inspector-head">
            <h4>Cab Template: <code>{activeCabTemplate.key}</code></h4>
            <div class="head-actions">
              <button
                type="button"
                class="mini-btn"
                onclick={() => {
                  if (!documentJson) return;
                  const res = duplicateCabTemplate(documentJson, activeCabTemplate.key);
                  if (res.templateKey) {
                    selectedId = res.templateKey;
                    onChange(res.doc);
                  }
                }}
              >
                Duplicate Template
              </button>
              <button
                type="button"
                class="mini-btn danger"
                disabled={cabTemplateEntries.length <= 1}
                title={cabTemplateEntries.length <= 1 ? "Cab templates require at least one template" : "Remove this cab template"}
                onclick={() => {
                  if (!documentJson) return;
                  const res = removeCabTemplate(documentJson, activeCabTemplate.key);
                  if (res.removed) {
                    selectedId = res.nextTemplateKey;
                    onChange(res.doc);
                  }
                }}
              >
                Remove Template
              </button>
            </div>
          </div>
          <div class="field-grid">
            <label class="field-label">
              <span>Berths</span>
              <input
                type="number"
                min="1"
                value={Number(logi.berths ?? 1)}
                oninput={(e) =>
                  onChange(
                    updateCabTemplateLogistics(documentJson, activeCabTemplate.key, {
                      berths: Math.max(1, Number((e.currentTarget as HTMLInputElement).value) || 1),
                    }),
                  )}
              />
            </label>
            <label class="field-label">
              <span>Occupant Allowance (kg)</span>
              <input
                type="number"
                min="50"
                value={Number(logi.occupant_allowance_kg ?? 100)}
                oninput={(e) =>
                  onChange(
                    updateCabTemplateLogistics(documentJson, activeCabTemplate.key, {
                      occupant_allowance_kg: Math.max(
                        50,
                        Number((e.currentTarget as HTMLInputElement).value) || 50,
                      ),
                    }),
                  )}
              />
            </label>
            <label class="field-label">
              <span>Payload Ceiling (kg)</span>
              <input
                type="number"
                min="50"
                value={Number(logi.payload_ceiling_kg ?? 220)}
                oninput={(e) =>
                  onChange(
                    updateCabTemplateLogistics(documentJson, activeCabTemplate.key, {
                      payload_ceiling_kg: Math.max(
                        50,
                        Number((e.currentTarget as HTMLInputElement).value) || 50,
                      ),
                    }),
                  )}
              />
            </label>
          </div>
          <div class="calc-box">
            <strong>Applied Chassis Units ({applies.length})</strong>
            <div class="unit-toggle-grid">
              {#each unitsCatalog.length > 0 ? unitsCatalog.map((u) => u.unit_id) : applies as uid (uid)}
                <label class="checkbox-field">
                  <input
                    type="checkbox"
                    checked={applies.includes(uid)}
                    onchange={() =>
                      onChange(toggleCabTemplateUnit(documentJson, activeCabTemplate.key, uid))}
                  />
                  <code>{uid}</code>
                </label>
              {/each}
            </div>
          </div>
        {/if}
      </div>
    </div>
  {:else if shape === "resource_table"}
    {@const resReadiness = analyzeResourceTableReadiness(documentJson, goodsCatalog)}
    {@const resAudit = resReadiness.audit}
    {#if catalogFieldOpsSuite && catalogFieldOpsSuite.totalFieldOpsPacks > 0}
      <div class="readiness-strip" data-testid="catalog-field-ops-suite-bar">
        <span>
          Field-Ops Suite Matrix:
          <strong>Grade {catalogFieldOpsSuite.grade} ({catalogFieldOpsSuite.suiteScore}%)</strong>
          · {catalogFieldOpsSuite.readyPackCount}/{catalogFieldOpsSuite.totalFieldOpsPacks} packs
          · Tools {catalogFieldOpsSuite.coveredToolRoles.length}/3
          {#if catalogFieldOpsSuite.pairedDrillCycles > 0}
            · Paired {catalogFieldOpsSuite.pairedDrillCycles} cycles / {catalogFieldOpsSuite.pairedRichOrePerSortieT}t ({catalogFieldOpsSuite.pairedSortieHours}h)
          {/if}
          · {catalogFieldOpsSuite.totalResourcesDefined} resources · {catalogFieldOpsSuite.templatedGroundUnits} cabs
        </span>
        <button
          type="button"
          class="mini-btn"
          data-testid="copy-field-ops-suite-md-btn"
          onclick={copyFieldOpsSuiteMarkdown}
        >
          Copy Field-Ops Suite (.md)
        </button>
        {#if fieldOpsSuiteCopyNote}
          <span data-testid="field-ops-suite-copy-note">{fieldOpsSuiteCopyNote}</span>
        {/if}
      </div>
    {/if}
    <div class="calc-box" data-testid="resource-table-audit">
      <div class="calc-head" data-testid="resource-table-readiness-bar">
        <span>
          <strong>
            Resource Table Readiness Grade {resReadiness.grade} ({resReadiness.readinessScore}%)
          </strong>
          · {resReadiness.resourceCount} resource(s) · {resReadiness.goodsFamilyCoveragePct}% market family coverage
          {#if resReadiness.missingGoodsFamilies.length > 0}
            · Missing families: {resReadiness.missingGoodsFamilies.join(", ")}
          {/if}
        </span>
        {#if documentJson && resReadiness.autoFixableCount > 0}
          <button
            type="button"
            class="mini-btn"
            data-testid="resource-table-heal-btn"
            onclick={() => {
              if (!documentJson) return;
              const res = healResourceTable(documentJson, goodsCatalog);
              if (res.changed) onChange(res.doc);
            }}
          >
            Heal Resource Table ({resReadiness.autoFixableCount})
          </button>
        {/if}
      </div>
      <div class="calc-head">
        <strong>
          Mineral Resource Cross-Reference ({resAudit.resourceCount} resources · {resAudit.coveredFamilyCount} linked to goods · {resAudit.errorCount} errors, {resAudit.warnCount} warnings)
        </strong>
        {#if documentJson && resAudit.findings.some((f) => f.code === "DUPLICATE_RESOURCE_CODE" || f.code === "INVALID_RESOURCE_CODE")}
          <button
            type="button"
            class="mini-btn"
            onclick={() => {
              if (!documentJson) return;
              const { doc: fixed, fixedCount } = normalizeResourceCodes(documentJson);
              if (fixedCount > 0) onChange(fixed);
            }}
          >
            Normalize Resource Codes
          </button>
        {/if}
      </div>
      {#if documentJson}
        <div class="mind-chip-row" data-testid="resource-row-presets" aria-label="Resource row presets">
          {#each RESOURCE_ROW_PRESETS as rp (rp.id)}
            <button
              type="button"
              class="mini-btn"
              title={rp.note}
              onclick={() => {
                if (!documentJson) return;
                const { doc: stamped, createdId } = stampResourcePreset(documentJson, rp.id);
                if (createdId) onChange(stamped);
              }}
            >
              {rp.label}
            </button>
          {/each}
        </div>
      {/if}
      {#each resAudit.findings as f, idx (`${f.code}-${f.resourceId}-${idx}`)}
        <div class="warn-line">[{f.code}] {f.message}</div>
      {/each}
    </div>
    <div class="resource-grid">
      {#each resourceRows as r, rIdx (`${String(r.id ?? "")}-${rIdx}`)}
        {@const xref = resAudit.rows.find((row) => row.id === String(r.id))}
        <div class="item-card">
          <div class="card-top">
            <strong>{String(r.code)} — {String(r.label)}</strong>
            <span class="kind-pill">{String(r.family)}</span>
          </div>
          <div class="card-sub">
            <code>{String(r.id)}</code> · {xref && xref.linkedGoods.length > 0 ? `Goods: ${xref.linkedGoods.join(", ")}` : "No market goods linked"} · {String(r.note ?? "")}
          </div>
        </div>
      {/each}
    </div>
  {:else if shape === "tool_def" && documentJson && typeof documentJson === "object"}
    {@const tool = documentJson as Record<string, unknown>}
    {@const toolSummary = computeToolRoleSummary(documentJson)}
    {@const toolReadiness = analyzeMiningToolReadiness(documentJson, shiftHours)}
    {@const sortie = toolReadiness.sortie}
    {@const shiftSim = simulateMiningShift(documentJson, {
      shiftHours,
      siteDistanceKm: shiftDistanceKm,
      richness: shiftRichness,
    })}
    {@const toolBench = toolReadiness.benchmark}
    {@const rolePresets = MINING_TOOL_PRESETS.filter((p) => p.roleKind === sortie.roleKind)}
    <div class="inspector-pane">
      <div class="inspector-head">
        <h4>Mining Tool: {String(tool.label ?? tool.id)} (<code>{String(tool.id)}</code>)</h4>
        <span class="kind-pill accent">{toolSummary.roleKind}</span>
      </div>
      {#if catalogFieldOpsSuite && catalogFieldOpsSuite.totalFieldOpsPacks > 0}
        <div class="readiness-strip" data-testid="catalog-field-ops-suite-bar">
          <span>
            Field-Ops Suite Matrix:
            <strong>Grade {catalogFieldOpsSuite.grade} ({catalogFieldOpsSuite.suiteScore}%)</strong>
            · {catalogFieldOpsSuite.readyPackCount}/{catalogFieldOpsSuite.totalFieldOpsPacks} packs
            · Tools {catalogFieldOpsSuite.coveredToolRoles.length}/3
            {#if catalogFieldOpsSuite.pairedDrillCycles > 0}
              · Paired {catalogFieldOpsSuite.pairedDrillCycles} cycles / {catalogFieldOpsSuite.pairedRichOrePerSortieT}t ({catalogFieldOpsSuite.pairedSortieHours}h)
            {/if}
            · {catalogFieldOpsSuite.totalResourcesDefined} resources · {catalogFieldOpsSuite.templatedGroundUnits} cabs
          </span>
          <button
            type="button"
            class="mini-btn"
            data-testid="copy-field-ops-suite-md-btn"
            onclick={copyFieldOpsSuiteMarkdown}
          >
            Copy Field-Ops Suite (.md)
          </button>
          {#if fieldOpsSuiteCopyNote}
            <span data-testid="field-ops-suite-copy-note">{fieldOpsSuiteCopyNote}</span>
          {/if}
        </div>
      {/if}
      {#if rolePresets.length > 0}
        <div class="mind-chip-row" data-testid="mining-tool-presets" aria-label="Mining tool role presets">
          <span class="card-sub">Role Presets:</span>
          {#each rolePresets as tp (tp.id)}
            <button
              type="button"
              class="mini-btn"
              title={tp.summary}
              onclick={() => onChange(applyMiningToolPreset(documentJson, tp.id))}
            >
              {tp.label}
            </button>
          {/each}
        </div>
      {/if}
      <div class="calc-box" data-testid="tool-sortie-audit">
        <div class="calc-head" data-testid="mining-tool-readiness-bar">
          <span>
            <strong>
              Tool Compliance Grade {toolReadiness.grade} ({toolReadiness.readinessScore}%)
            </strong>
            · {toolReadiness.nextPriorityAction}
          </span>
          {#if toolReadiness.autoFixableCount > 0}
            <button
              type="button"
              class="mini-btn"
              data-testid="mining-tool-heal-btn"
              onclick={() => {
                if (!documentJson) return;
                const res = healMiningTool(documentJson, shiftHours);
                if (res.changed) onChange(res.doc);
              }}
            >
              Heal Mining Tool ({toolReadiness.autoFixableCount})
            </button>
          {/if}
        </div>
        <div class="calc-head">
          <strong>
            Doc 20 Sortie Endurance &amp; Coverage ({sortie.errorCount} errors, {sortie.warnCount} warnings)
          </strong>
          {#if sortie.findings.length > 0}
            <button
              type="button"
              class="mini-btn"
              onclick={() => {
                if (!documentJson) return;
                const { doc: fixed, fixedCount } = normalizeToolSortieParams(documentJson);
                if (fixedCount > 0) onChange(fixed);
              }}
            >
              Normalize Tool Bounds
            </button>
          {/if}
        </div>
        <div class="band-list">
          {#each sortie.headlineMetrics as m, idx (idx)}
            <span class="band-pill"><strong>{m.label}:</strong> {m.value}</span>
          {/each}
        </div>
        {#each sortie.findings as f, idx (`${f.code}-${idx}`)}
          <div class="warn-line">[{f.code}] {f.message}</div>
        {/each}
      </div>
      <div class="calc-box" data-testid="mining-shift-sim">
        <div class="calc-head">
          <strong>Doc 20 Full-Shift Sortie Yield &amp; Battery-Swap Optimizer</strong>
          <span class="band-pill" data-testid="mining-shift-summary">
            {#if shiftSim.reachable}
              {shiftSim.totalTonnes} t / {shiftSim.shiftHours}h ({shiftSim.tonnesPerHour} t/hr) · {shiftSim.sortiesPerShift} sorties × {shiftSim.tonnesPerSortie} t · Cycle {shiftSim.sortieCycleMin}m (bay {shiftSim.bayTurnaroundMin}m) · Limit: {shiftSim.limitingFactor} · Est. {shiftSim.grossRevenueCr.toLocaleString()} cr
            {:else}
              Out of battery range at {shiftSim.siteDistanceKm} km ({shiftSim.transitCu.toLocaleString()} cu needed &gt; {shiftSim.usableCu.toLocaleString()} cu usable)
            {/if}
          </span>
        </div>
        <div class="mind-chip-row">
          <span class="card-sub">Richness:</span>
          {#each ["lean", "fair", "rich"] as rich (rich)}
            <button
              type="button"
              class="mini-btn"
              onclick={() => (shiftRichness = rich as MiningRichness)}
            >
              {rich}
            </button>
          {/each}
          <span class="card-sub">Site Dist:</span>
          {#each [1, 2, 6] as km (km)}
            <button
              type="button"
              class="mini-btn"
              onclick={() => (shiftDistanceKm = km)}
            >
              {km} km
            </button>
          {/each}
          <span class="card-sub">Shift:</span>
          {#each [4, 8, 12] as hrs (hrs)}
            <button
              type="button"
              class="mini-btn"
              onclick={() => (shiftHours = hrs)}
            >
              {hrs}h
            </button>
          {/each}
        </div>
      </div>
      {#if toolBench.presetBenchmarks.length > 0}
        <div class="calc-box" data-testid="mining-tool-benchmark">
          <div class="calc-head">
            <strong>
              9-Cell Field Envelope Benchmark: {toolBench.benchmarkScore}% (Grade {toolBench.efficiencyGrade} · Rank #{toolBench.currentRank})
            </strong>
            <span class="band-pill">
              Avg {toolBench.avgShiftRevenueCr.toLocaleString()} cr/shift ({toolBench.avgTonnesPerHour} t/hr) · Reach {toolBench.reachableCellCount}/9 · Bottleneck: {toolBench.dominantBottleneck}
            </span>
            {#if toolBench.revenueDeltaVsBestPresetCr < 0 && toolBench.bestPresetId}
              <button
                type="button"
                class="mini-btn"
                onclick={() => {
                  if (!documentJson) return;
                  const res = applyOptimalMiningPreset(documentJson, { shiftHours });
                  if (res.appliedPresetId) onChange(res.doc);
                }}
              >
                Apply Optimal Preset (+{Math.abs(toolBench.revenueDeltaVsBestPresetCr).toLocaleString()} cr)
              </button>
            {/if}
          </div>
          <div class="band-list">
            {#each toolBench.presetBenchmarks as pb (pb.presetId)}
              <span class="band-pill">
                <strong>{pb.label}:</strong> {pb.avgShiftRevenueCr.toLocaleString()} cr avg ({pb.avgTonnesPerHour} t/hr, {pb.reachableCellCount}/9 reach)
              </span>
            {/each}
          </div>
        </div>
      {/if}
      {#if toolSummary.highlights.length > 0}
        <div class="calc-box">
          {#each toolSummary.highlights as line, idx (idx)}
            <div class="band-pill">{line}</div>
          {/each}
        </div>
      {/if}
      <div class="field-grid">
        {#if toolSummary.roleKind === "drill"}
          <label class="field-label">
            <span>Drill Cycle (s)</span>
            <input
              type="number"
              min="60"
              step="60"
              value={Number(toolSummary.params.cycle_s ?? 1800)}
              oninput={(e) =>
                onChange(
                  updateToolRoleParams(documentJson, "drill", {
                    cycle_s: Math.max(60, Number((e.currentTarget as HTMLInputElement).value) || 60),
                  }),
                )}
            />
          </label>
          <label class="field-label">
            <span>Energy per Cycle (cu)</span>
            <input
              type="number"
              min="100"
              step="100"
              value={Number(toolSummary.params.energy_cu ?? 2000)}
              oninput={(e) =>
                onChange(
                  updateToolRoleParams(documentJson, "drill", {
                    energy_cu: Math.max(100, Number((e.currentTarget as HTMLInputElement).value) || 100),
                  }),
                )}
            />
          </label>
          <label class="field-label">
            <span>Rock Factor</span>
            <input
              type="number"
              min="1"
              value={Number(toolSummary.params.rock_factor ?? 2)}
              oninput={(e) =>
                onChange(
                  updateToolRoleParams(documentJson, "drill", {
                    rock_factor: Math.max(1, Number((e.currentTarget as HTMLInputElement).value) || 1),
                  }),
                )}
            />
          </label>
        {:else if toolSummary.roleKind === "battery"}
          <label class="field-label">
            <span>Capacity (cu)</span>
            <input
              type="number"
              min="1000"
              step="5000"
              value={Number(toolSummary.params.capacity_cu ?? 100000)}
              oninput={(e) =>
                onChange(
                  updateToolRoleParams(documentJson, "battery", {
                    capacity_cu: Math.max(1000, Number((e.currentTarget as HTMLInputElement).value) || 1000),
                  }),
                )}
            />
          </label>
          <label class="field-label">
            <span>Bay Recharge (cu / IC hr)</span>
            <input
              type="number"
              min="1000"
              step="2500"
              value={Number(toolSummary.params.bay_recharge_cu_per_ic_hour ?? 50000)}
              oninput={(e) =>
                onChange(
                  updateToolRoleParams(documentJson, "battery", {
                    bay_recharge_cu_per_ic_hour: Math.max(
                      1000,
                      Number((e.currentTarget as HTMLInputElement).value) || 1000,
                    ),
                  }),
                )}
            />
          </label>
          <label class="field-label">
            <span>Drive Cost (cu / nominal cell)</span>
            <input
              type="number"
              min="1"
              value={Number(toolSummary.params.drive_cu_per_nominal_cell ?? 15)}
              oninput={(e) =>
                onChange(
                  updateToolRoleParams(documentJson, "battery", {
                    drive_cu_per_nominal_cell: Math.max(
                      1,
                      Number((e.currentTarget as HTMLInputElement).value) || 1,
                    ),
                  }),
                )}
            />
          </label>
          <label class="field-label">
            <span>Reserve Floor (permille)</span>
            <input
              type="number"
              min="0"
              max="500"
              value={Number(toolSummary.params.reserve_permille ?? 50)}
              oninput={(e) =>
                onChange(
                  updateToolRoleParams(documentJson, "battery", {
                    reserve_permille: Math.max(0, Number((e.currentTarget as HTMLInputElement).value) || 0),
                  }),
                )}
            />
          </label>
        {:else if toolSummary.roleKind === "scanner"}
          <label class="field-label">
            <span>Scan Radius (cells)</span>
            <input
              type="number"
              min="1"
              value={Number(toolSummary.params.scan_radius_cells ?? 48)}
              oninput={(e) =>
                onChange(
                  updateToolRoleParams(documentJson, "scanner", {
                    scan_radius_cells: Math.max(1, Number((e.currentTarget as HTMLInputElement).value) || 1),
                  }),
                )}
            />
          </label>
          <label class="field-label">
            <span>Sounding Radius (cells)</span>
            <input
              type="number"
              min="1"
              value={Number(toolSummary.params.sound_radius_cells ?? 16)}
              oninput={(e) =>
                onChange(
                  updateToolRoleParams(documentJson, "scanner", {
                    sound_radius_cells: Math.max(1, Number((e.currentTarget as HTMLInputElement).value) || 1),
                  }),
                )}
            />
          </label>
          <label class="field-label">
            <span>Mast Height (cm)</span>
            <input
              type="number"
              min="50"
              step="25"
              value={Number(toolSummary.params.mast_cm ?? 250)}
              oninput={(e) =>
                onChange(
                  updateToolRoleParams(documentJson, "scanner", {
                    mast_cm: Math.max(50, Number((e.currentTarget as HTMLInputElement).value) || 50),
                  }),
                )}
            />
          </label>
        {/if}
      </div>
      <p class="card-sub">{String(tool.note ?? "")}</p>
    </div>
  {:else if shape === "mind_script" && documentJson && typeof documentJson === "object"}
    {@const mindDoc = documentJson as Record<string, unknown>}
    {@const sourceText = String(mindDoc.source ?? "")}
    {@const analysis = analyzeMindScript(sourceText)}
    {@const callGraph = auditMindCallGraph(sourceText)}
    {@const mindSuiteReady = analyzeMindSuiteReadiness(documentJson, "mind_script")}
    {@const houseMind = isHouseMindPath(String(mindDoc.repo_path ?? ""))}
    <div class="inspector-pane">
      <div class="inspector-head">
        <h4>
          Tactical Mind Script (<code>{String(mindDoc.repo_path ?? "minds/custom.rhai")}</code>)
        </h4>
        <span class="kind-pill accent">
          Recommended: {analysis.recommendedClass === "exceeds" ? "Exceeds Class III" : `Class ${analysis.recommendedClass}`}
        </span>
      </div>

      <div class="calc-box" data-testid="mind-suite-readiness-bar">
        <div class="calc-head">
          <strong>
            Advice score: {mindSuiteReady.readinessScore}% · {mindSuiteReady.itemCount} fn(s) · {mindSuiteReady.totalErrors} err / {mindSuiteReady.totalWarnings} warn
          </strong>
          {#if !houseMind && mindSuiteReady.autoFixableCount > 0}
            <button
              type="button"
              class="mini-btn"
              data-testid="mind-suite-heal-btn"
              onclick={() => (showMindHeal = true)}
            >
              Heal Mind Suite ({mindSuiteReady.autoFixableCount})
            </button>
          {/if}
        </div>
        {#if showMindHeal && mindSuiteReady.autoFixableCount > 0}
          {@const healed = healMindSuite(mindDoc as JsonValue, "mind_script").doc}
          <HealPreview
            files={[{ id: String(mindDoc.repo_path ?? "mind"), before: mindDoc as JsonValue, after: healed }]}
            onAccept={() => {
              showMindHeal = false;
              onChange(healed);
            }}
            onCancel={() => (showMindHeal = false)}
          />
        {/if}
      </div>

      <div class="calc-box">
        <div class="calc-head">
          <strong>
            Static Analysis: {analysis.lineCount} lines · {analysis.byteCount} B · ~{analysis.estimatedOps} ops/think · {analysis.loopCount} loop(s) · {analysis.branchCount} branch(es)
          </strong>
          {#if !houseMind}
          <div class="mind-template-btns">
            <button
              type="button"
              class="mini-btn"
              onclick={() =>
                onChange({ ...mindDoc, source: buildMindStarterTemplate("picket") } as JsonValue)}
            >
              Picket Template
            </button>
            <button
              type="button"
              class="mini-btn"
              onclick={() =>
                onChange({ ...mindDoc, source: buildMindStarterTemplate("escort") } as JsonValue)}
            >
              Escort Template
            </button>
            <button
              type="button"
              class="mini-btn"
              onclick={() =>
                onChange({ ...mindDoc, source: buildMindStarterTemplate("miner") } as JsonValue)}
            >
              Miner Template
            </button>
            <button
              type="button"
              class="mini-btn"
              onclick={() =>
                onChange({ ...mindDoc, source: buildMindStarterTemplate("flanker") } as JsonValue)}
            >
              Flanker Template
            </button>
            <button
              type="button"
              class="mini-btn"
              onclick={() =>
                onChange({ ...mindDoc, source: buildMindStarterTemplate("heavy_anchor") } as JsonValue)}
            >
              Anchor Template
            </button>
            <button
              type="button"
              class="mini-btn"
              onclick={() =>
                onChange({ ...mindDoc, source: buildMindStarterTemplate("brawler_kiter") } as JsonValue)}
            >
              Kiter Template
            </button>
          </div>
          {/if}
        </div>

        <div class="bar-list">
          {#each analysis.coreFits as tier (tier.coreClass)}
            <div class="bar-row">
              <span class="bar-label">{tier.label}</span>
              <div class="bar-track">
                <div
                  class="bar-fill"
                  class:good={tier.fits && tier.utilizationPct <= 75}
                  class:warn={!tier.fits || tier.utilizationPct > 75}
                  style={`width: ${Math.min(100, Math.round(tier.utilizationPct))}%`}
                ></div>
              </div>
              <span class="bar-val">
                {tier.utilizationPct}% of {tier.opsCeiling} ops ({tier.tickIntervalS}s)
              </span>
            </div>
          {/each}
        </div>

        {#if analysis.functions.length > 0}
          <div class="mind-chip-row">
            <span class="card-sub">Functions ({analysis.functions.length}/32):</span>
            {#each analysis.functions as fn (fn)}
              <span class="band-pill">{fn}()</span>
            {/each}
          </div>
        {/if}
        {#if analysis.cardParams.length > 0}
          <div class="mind-chip-row">
            <span class="card-sub">Card params:</span>
            {#each analysis.cardParams as param (param)}
              <span class="band-pill">{param}</span>
            {/each}
          </div>
        {/if}

        <div class="calc-box" data-testid="mind-callgraph-audit">
          <div class="calc-head">
            <strong>
              Call-Graph &amp; Memory Hygiene: {callGraph.qualityScore}% ·
              Reachable {callGraph.reachableFunctions.length}/{callGraph.definedFunctions.length} fns ·
              Depth {callGraph.maxCallDepth} · Complexity {callGraph.cyclomaticComplexity}
            </strong>
            {#if !houseMind && callGraph.deadFunctions.length > 0 && callGraph.reachableFunctions.includes("think")}
              <button
                type="button"
                class="mini-btn"
                onclick={() => {
                  const res = pruneDeadMindFunctions(sourceText);
                  if (res.prunedFunctions.length > 0) {
                    onChange({ ...mindDoc, source: res.source } as JsonValue);
                  }
                }}
              >
                Prune Dead Functions ({callGraph.deadFunctions.length})
              </button>
            {/if}
          </div>
          {#each callGraph.findings as f, idx (`${f.code}-${f.symbol}-${idx}`)}
            <div class="warn-line">[{f.code}] {f.message}</div>
          {/each}
        </div>
        {#if analysis.memoryKeys.length > 0}
          <div class="mind-chip-row">
            <span class="card-sub">Memory keys ({analysis.memoryKeys.length}):</span>
            {#each analysis.memoryKeys as key (key)}
              <span class="band-pill">this.{key}</span>
            {/each}
          </div>
        {/if}
        {#if analysis.apiCalls.length > 0}
          <div class="mind-chip-row">
            <span class="card-sub">Host calls:</span>
            {#each analysis.apiCalls as api (api)}
              <span class="band-pill">{api}()</span>
            {/each}
          </div>
        {/if}
        {#if analysis.traceTags.length > 0}
          <div class="mind-chip-row">
            <span class="card-sub">Trace tags:</span>
            {#each analysis.traceTags as tag (tag)}
              <span class="band-pill">{tag}</span>
            {/each}
          </div>
        {/if}
        {#if analysis.warnings.length > 0}
          <div class="mind-warns">
            {#each analysis.warnings as w, idx (idx)}
              <div class="supply-warn">{w}</div>
            {/each}
          </div>
        {/if}
      </div>

      <label class="field-label">
        <span>
          {#if houseMind}
            Rhai Source. A house mind is read only here: its script, controls and manifest pin each other by digest, so edit the three files together in the repository.
          {:else}
            Rhai Source (server compiles via standard sandbox on Check &amp; Sign)
          {/if}
        </span>
        <textarea
          class="rhai-editor"
          rows="16"
          spellcheck="false"
          aria-label="Rhai tactical mind script editor"
          readonly={houseMind}
          value={sourceText}
          oninput={(e) =>
            onChange({
              ...mindDoc,
              source: (e.currentTarget as HTMLTextAreaElement).value,
            } as JsonValue)}
        ></textarea>
      </label>
    </div>
  {:else if (shape === "mind_envelope" || shape === "mind_manifest") && documentJson && typeof documentJson === "object"}
    <MindEnvelopeStudio {documentJson} {shape} {stagedFiles} {onChange} />
  {:else if (shape === "raiders_table" || shape === "proving_scenarios" || shape === "picket_cast") && documentJson}
    <EncounterStudio {documentJson} {shape} {catalog} {stagedFiles} {onChange} />
  {:else if (shape === "relay_service" || shape === "proving_conduct") && documentJson}
    {#if shape === "relay_service" && catalogRelayHardwareEcosystem && catalogRelayHardwareEcosystem.totalEcosystemPacks > 0}
      <div class="readiness-strip" data-testid="catalog-relay-hardware-ecosystem-bar">
        <span>
          Relay &amp; Hardware Ecosystem:
          <strong>Grade {catalogRelayHardwareEcosystem.grade} ({catalogRelayHardwareEcosystem.ecosystemScore}%)</strong>
          · {catalogRelayHardwareEcosystem.readyPackCount}/{catalogRelayHardwareEcosystem.totalEcosystemPacks} packs
          · {catalogRelayHardwareEcosystem.activeRelayNodeCount} nodes / {catalogRelayHardwareEcosystem.activeRelayPairCount} pairs ({catalogRelayHardwareEcosystem.activeTotalBandwidth} u/s)
          · {catalogRelayHardwareEcosystem.billingGovernmentCount} govs · {catalogRelayHardwareEcosystem.totalMonthlyHardwareDies} dies/mo
        </span>
        <button
          type="button"
          class="mini-btn"
          data-testid="copy-relay-hardware-ecosystem-md-btn"
          onclick={copyRelayHardwareEcoMarkdown}
        >
          Copy Ecosystem Matrix (.md)
        </button>
        {#if relayHardwareEcoCopyNote}
          <span data-testid="relay-hardware-ecosystem-copy-note">{relayHardwareEcoCopyNote}</span>
        {/if}
      </div>
    {/if}
    <RelayServiceAndConductStudio {documentJson} {shape} {catalog} {onChange} />
  {/if}
</div>

<style>
  .catalog-studio {
    display: flex;
    flex-direction: column;
    gap: 8px;
  }
  .catalog-workspace {
    display: grid;
    grid-template-columns: 260px 1fr;
    gap: 10px;
    min-height: 360px;
  }
  .sidebar-col {
    display: flex;
    flex-direction: column;
    gap: 6px;
  }
  .filter-input {
    background: #0d1117;
    color: #c9d1d9;
    border: 1px solid #30363d;
    border-radius: 5px;
    padding: 5px 8px;
    font-size: 11px;
  }
  .card-grid,
  .resource-grid {
    display: flex;
    flex-direction: column;
    gap: 6px;
    max-height: 480px;
    overflow-y: auto;
  }
  .item-card {
    text-align: left;
    background: #161b22;
    border: 1px solid #30363d;
    border-radius: 6px;
    padding: 8px;
    color: #c9d1d9;
    cursor: pointer;
  }
  .item-card.selected {
    border-color: #58a6ff;
    background: #1c2433;
  }
  .card-top,
  .inspector-head,
  .calc-head {
    display: flex;
    justify-content: space-between;
    align-items: center;
    gap: 8px;
  }
  .head-actions {
    display: flex;
    align-items: center;
    gap: 6px;
    flex-wrap: wrap;
  }
  .card-sub {
    font-size: 11px;
    color: #8b949e;
    margin-top: 3px;
  }
  .kind-pill {
    font-size: 10px;
    padding: 2px 7px;
    border-radius: 999px;
    background: #21262d;
  }
  .kind-pill.accent {
    background: #1f3349;
    color: #79c0ff;
  }
  .kind-pill.danger-pill {
    background: #491f22;
    color: #ff7b72;
  }
  .inspector-pane {
    background: #161b22;
    border: 1px solid #30363d;
    border-radius: 6px;
    padding: 10px;
    display: flex;
    flex-direction: column;
    gap: 10px;
  }
  .field-grid {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(175px, 1fr));
    gap: 8px;
  }
  .field-label {
    display: flex;
    flex-direction: column;
    gap: 3px;
    font-size: 11px;
    color: #8b949e;
  }
  .checkbox-field {
    display: flex;
    align-items: center;
    gap: 6px;
    font-size: 11px;
    color: #c9d1d9;
  }
  .field-label input,
  .field-label select,
  .field-label textarea,
  .compact-text,
  .compact-select,
  .compact-num,
  .inline-num input {
    background: #0d1117;
    color: #c9d1d9;
    border: 1px solid #30363d;
    border-radius: 4px;
    padding: 4px 6px;
    font-size: 12px;
  }
  .calc-box {
    background: #0d1117;
    border: 1px solid #30363d;
    border-radius: 5px;
    padding: 8px;
    display: flex;
    flex-direction: column;
    gap: 8px;
  }
  .visual-chart {
    width: 100%;
    max-height: 145px;
    background: #090d13;
    border: 1px solid #21262d;
    border-radius: 4px;
  }
  .band-list,
  .band-editor-list,
  .bar-list {
    display: flex;
    flex-direction: column;
    gap: 5px;
  }
  .band-row {
    display: flex;
    align-items: center;
    gap: 6px;
    flex-wrap: wrap;
    font-size: 11px;
  }
  .band-tag {
    font-weight: 600;
    color: #79c0ff;
    min-width: 52px;
  }
  .inline-num {
    display: flex;
    align-items: center;
    gap: 4px;
    color: #8b949e;
  }
  .inline-num input,
  .compact-num {
    width: 68px;
  }
  .compact-text {
    flex: 1;
    min-width: 110px;
  }
  .compact-select {
    min-width: 130px;
  }
  .band-meta,
  .band-pill {
    font-size: 11px;
    color: #8b949e;
  }
  .bar-row {
    display: grid;
    grid-template-columns: 95px 1fr 90px;
    align-items: center;
    gap: 8px;
    font-size: 11px;
  }
  .bar-label {
    color: #8b949e;
  }
  .bar-track {
    position: relative;
    height: 10px;
    background: #161b22;
    border-radius: 999px;
    overflow: hidden;
  }
  .bar-fill {
    position: absolute;
    left: 0;
    top: 0;
    bottom: 0;
    border-radius: 999px;
  }
  .bar-fill.primary {
    background: #58a6ff;
  }
  .bar-fill.secondary {
    background: rgba(240, 136, 62, 0.72);
    height: 5px;
    top: 2.5px;
  }
  .bar-fill.good {
    background: #3fb950;
  }
  .bar-fill.warn {
    background: #d29922;
  }
  .bar-val {
    text-align: right;
    color: #c9d1d9;
    font-variant-numeric: tabular-nums;
  }
  .bom-columns {
    display: grid;
    grid-template-columns: 1fr 1fr;
    gap: 10px;
  }
  .bom-col {
    display: flex;
    flex-direction: column;
    gap: 6px;
    padding: 6px;
    background: #11161e;
    border: 1px solid #21262d;
    border-radius: 4px;
  }
  .unit-toggle-grid {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(175px, 1fr));
    gap: 6px;
  }
  .mini-btn {
    background: #21262d;
    border: 1px solid #30363d;
    color: #c9d1d9;
    border-radius: 4px;
    padding: 3px 8px;
    font-size: 11px;
    cursor: pointer;
  }
  .mini-btn:hover:not(:disabled) {
    border-color: #58a6ff;
  }
  .mini-btn.danger {
    border-color: #6e2b2b;
    color: #ff7b72;
  }
  .mini-btn:disabled {
    opacity: 0.45;
    cursor: not-allowed;
  }
  .supply-warn {
    color: #ff7b72;
    font-size: 11px;
    font-weight: 600;
  }
  .supply-svg-wrap {
    overflow-x: auto;
    background: #090c10;
    border: 1px solid #21262d;
    border-radius: 5px;
    padding: 4px;
  }
  .supply-svg {
    width: 100%;
    min-width: 560px;
    max-height: 280px;
    display: block;
  }
  .supply-recipe-node {
    cursor: pointer;
  }
  .mind-template-btns,
  .mind-chip-row {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 5px;
  }
  .mind-warns {
    display: flex;
    flex-direction: column;
    gap: 2px;
  }
  .rhai-editor {
    width: 100%;
    box-sizing: border-box;
    background: #090c10;
    color: #e6edf3;
    border: 1px solid #30363d;
    border-radius: 5px;
    padding: 8px;
    font-family: ui-monospace, SFMono-Regular, Menlo, Consolas, monospace;
    font-size: 11.5px;
    line-height: 1.45;
    resize: vertical;
  }
  .hw-tier-grid {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(220px, 1fr));
    gap: 8px;
    margin-top: 6px;
  }
  .hw-tier-card {
    background: rgba(255, 255, 255, 0.02);
    border: 1px solid #2b3240;
    border-radius: 5px;
    padding: 8px;
    display: flex;
    flex-direction: column;
    gap: 6px;
  }
  .hw-metrics {
    display: flex;
    flex-wrap: wrap;
    gap: 8px;
    font-size: 11px;
    color: #c9d1d9;
  }
  .hw-neg,
  .hw-warn {
    color: #ff7b72;
    font-size: 11px;
  }
  .hw-chain-block {
    display: flex;
    flex-direction: column;
    gap: 4px;
    border-top: 1px solid #21262d;
    padding-top: 5px;
  }
  .ind-findings {
    display: flex;
    flex-direction: column;
    gap: 3px;
    margin-top: 5px;
  }
  .ind-find-btn {
    text-align: left;
    background: #161b22;
    border: 1px solid #30363d;
    border-radius: 4px;
    padding: 3px 6px;
    color: #f0b72f;
    font-size: 10.5px;
    cursor: pointer;
  }
  .ind-find-btn.err {
    color: #ff7b72;
    border-color: #6e2d2d;
  }
  .preset-bar {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 8px;
    padding: 5px 8px;
    background: rgba(56, 189, 248, 0.08);
    border: 1px solid rgba(56, 189, 248, 0.25);
    border-radius: 5px;
    margin-bottom: 6px;
  }
</style>
