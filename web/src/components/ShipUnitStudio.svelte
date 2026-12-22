<script lang="ts">
  // Visual Ship & Combat Unit Designer inside Content Studio (PR 5):
  // Orthographic silhouettes, armor heatmap paper-doll, hardpoint component rack,
  // ground mobility, ship drive/Tsiolkovsky delta-v calculator, and visual interior graph.
  import { untrack } from "svelte";
  import type { JsonValue } from "$lib/proto";
  import type { ContentStudioRpc } from "$lib/content/rpc";
  import type { CatalogData } from "$lib/content/store";
  import type { StagedWorkspaceFile } from "$lib/content/workspace-pr";
  import {
    ARMOR_DISTRIBUTION_PROFILES,
    KNOWN_CORES,
    KNOWN_ECCM_FILTERS,
    KNOWN_ECM_PODS,
    KNOWN_PLANTS,
    KNOWN_SENSORS,
    KNOWN_WEAPONS,
    MAX_BERTHS,
    type UnitComponentRoleKind,
    UNIT_CLASSES,
    UNIT_LOADOUT_PRESETS,
    type ShipPerformanceMetrics,
    type UnitSectionModel,
    type UnitShipModel,
    type UnitShipValidationIssue,
    addShipInteriorRoom,
    addUnitComponent,
    applyArmorDistributionProfile,
    applyUnitLoadoutPreset,
    computeShipPerformance,
    extractUnitShipModel,
    mirrorSymmetricArmor,
    nextUniqueComponentId,
    removeShipInteriorRoom,
    removeUnitComponent,
    scaleUnitArmor,
    takesGroundLoadout,
    updateSectionArmor,
    updateSectionInternals,
    updateShipLogistics,
    updateShipStowageBay,
    updateUnitIdentity,
    updateUnitMobility,
    validateUnitShipModel,
  } from "$lib/content/unit-ship-editor";
  import { SUITE_SCOPE_NOTE, gunFigures, studioGunCatalog } from "$lib/content/shipped-guns";
  import {
    CATALOG_DUEL_TARGET_PREFIX,
    DUEL_TARGET_PRESETS,
    buildUnitCounterPickMatrix,
    evaluateUnitAgainstBenchmarks,
    resolveCatalogDuelTarget,
    simulateSpaceTorpedoScreen,
    simulateUnitDuel,
    sweepDuelAcrossRanges,
  } from "$lib/content/combat-duel-sim";
  import {
    auditFleetClassTiers,
    auditFleetRosterCoverage,
    type BalanceAxisPreset,
    buildFleetBalanceReport,
    exportFleetBalanceMarkdown,
    normalizeUnitToClassBudget,
  } from "$lib/content/fleet-balance";
  import {
    analyzeShipInteriorResilience,
    connectShipCompartments,
    healShipInterior,
    healShipInteriorFull,
    repairShipReturnHatch,
    syncShipBerthSlotCapacity,
  } from "$lib/content/ship-interior-audit";
  import {
    analyzeUnitLoadoutReadiness,
    autoTuneUnitThermalSink,
    healUnitHardpointLoadout,
    syncUnitManifestRequires,
  } from "$lib/content/unit-hardpoint-audit";
  import {
    SHIP_CONVOY_ROUTE_PRESETS,
    SHIP_MISSION_PROFILES,
    analyzeShipFlightReadiness,
    autoSizeShipForMission,
    healShipFlightLogistics,
    planMultiLegShipMission,
    repairShipLogisticsRail,
    type ShipConvoyRouteId,
    type ShipMissionProfileId,
  } from "$lib/content/ship-logistics-rail-audit";
  import {
    analyzeUnitMatchupParity,
    autoTuneUnitDocForMatchup,
    compareUnits,
    formatUnitComparisonMarkdown,
    resolveComparisonOpponent,
    type UnitMatchupGoalMode,
  } from "$lib/content/unit-compare";
  import {
    analyzeUnitReleaseGate,
    auditCatalogUnitFleetMatrix,
    healUnitReleaseGateFull,
    isUnitPackDoc,
    type UnitCatalogPackInput,
    type UnitReleaseGateReport,
  } from "$lib/content/unit-release-gate";
  import UnitVulnerabilityPanel from "./UnitVulnerabilityPanel.svelte";

  type EditorSection =
    | "armor"
    | "hardpoints"
    | "logistics"
    | "interior"
    | "duel"
    | "compare"
    | "balance"
    | "vulnerability";

  let {
    documentJson,
    catalog = null,
    stagedFiles = [],
    rpc = null,
    onChange,
    onStatus,
  }: {
    documentJson: JsonValue | null;
    catalog?: CatalogData | null;
    stagedFiles?: readonly StagedWorkspaceFile[];
    rpc?: ContentStudioRpc | null;
    onChange: (nextDoc: JsonValue) => void;
    onStatus?: (msg: string) => void;
  } = $props();

  let activeSectionTab = $state<EditorSection>("armor");
  let selectedSectionId = $state<string>("");

  // Add component form state
  let newCompRole = $state<UnitComponentRoleKind>("weapon");
  let newCompRef = $state<string>(KNOWN_WEAPONS[0]);
  let newCompId = $state<string>("");
  let newCompSection = $state<string>("");
  let newCompCoaxial = $state<boolean>(false);
  let loadoutPresetId = $state<string>("line_brawler");

  // Add ship interior room form state
  let newRoomName = $state<string>("");
  let newRoomConnectFrom = $state<string>("");
  let hatchFromId = $state<string>("");
  let hatchToId = $state<string>("");

  // Combat Duel & TTK simulator controls
  let duelTargetId = $state<string>("line_tank");
  let duelRangeM = $state<number>(1000);
  let duelFacet = $state<"front" | "side" | "rear">("front");
  let compareTargetId = $state<string>("line_tank");
  let compareRangeM = $state<number>(1000);
  let compareFacet = $state<"front" | "side" | "rear">("front");
  let compareGoalMode = $state<UnitMatchupGoalMode>("parity");
  let loadedTargetUnits = $state<Record<string, UnitShipModel>>({});
  let loadingTargetId = $state<string>("");
  let targetLoadError = $state<string>("");
  let screenLasers = $state<number>(1);
  let screenRotaries = $state<number>(2);
  let screenSalvo = $state<number>(2);
  let balanceAxis = $state<BalanceAxisPreset>("armor_vs_internals");

  const model = $derived<UnitShipModel | null>(extractUnitShipModel(documentJson));

  // The duel and compare tabs score each gun from its own pack.
  const gunCatalog = $derived(studioGunCatalog(catalog, stagedFiles.map((f) => f.currentDoc)));

  function gunList(refs: readonly string[]): string {
    return (
      refs.map((r) => (gunFigures(r, gunCatalog) ? r : `${r} (not simulated)`)).join(", ") || "none"
    );
  }

  const perf = $derived<ShipPerformanceMetrics | null>(model ? computeShipPerformance(model) : null);
  const issues = $derived<UnitShipValidationIssue[]>(model ? validateUnitShipModel(model) : []);
  const fleetBalance = $derived(
    buildFleetBalanceReport(catalog?.units ?? [], model, balanceAxis),
  );
  const classTierAudit = $derived(auditFleetClassTiers(fleetBalance));
  const fleetCoverage = $derived(auditFleetRosterCoverage(fleetBalance));
  const interiorResilience = $derived(
    documentJson ? analyzeShipInteriorResilience(documentJson) : null,
  );
  const interiorAudit = $derived(interiorResilience?.audit ?? null);
  const loadoutReadiness = $derived(
    documentJson ? analyzeUnitLoadoutReadiness(documentJson) : null,
  );
  const hardpointAudit = $derived(loadoutReadiness?.audit ?? null);
  let missionProfileId = $state<ShipMissionProfileId>("inner_corridor");
  let convoyRouteId = $state<ShipConvoyRouteId>("inner_belt_milk_run");
  let convoyCargoLoadPct = $state<number>(100);
  let convoyAllowPortRefuel = $state<boolean>(true);
  let showUnitReleaseGate = $state<boolean>(false);
  let unitFleetCopyNote = $state<string>("");
  const unitReleaseGate = $derived<UnitReleaseGateReport | null>(
    documentJson ? analyzeUnitReleaseGate(documentJson, missionProfileId) : null,
  );
  const catalogUnitFleetMatrix = $derived.by(() => {
    const packs: UnitCatalogPackInput[] = [];
    let activeManifestId = "";
    if (documentJson && isUnitPackDoc(documentJson)) {
      const m = (documentJson as Record<string, unknown>).manifest;
      if (m && typeof m === "object" && !Array.isArray(m)) {
        activeManifestId = String((m as Record<string, unknown>).id ?? "").trim();
      }
      packs.push({ packId: activeManifestId || "active_unit", doc: documentJson });
    }
    let skippedSelf = false;
    for (const sf of stagedFiles) {
      if (!sf.currentDoc || !isUnitPackDoc(sf.currentDoc)) continue;
      if (sf.currentDoc === documentJson) continue;
      if (!skippedSelf && activeManifestId && sf.id === activeManifestId) {
        skippedSelf = true;
        continue;
      }
      packs.push({ packId: sf.repoPath || sf.id, doc: sf.currentDoc });
    }
    return packs.length > 0 ? auditCatalogUnitFleetMatrix(packs, missionProfileId) : null;
  });

  async function copyUnitFleetMatrixMarkdown(): Promise<void> {
    if (!catalogUnitFleetMatrix) return;
    if (typeof navigator !== "undefined" && navigator.clipboard?.writeText) {
      try {
        await navigator.clipboard.writeText(`${catalogUnitFleetMatrix.markdownReport}\n\n${SUITE_SCOPE_NOTE}`);
        unitFleetCopyNote = "Copied Fleet Matrix (.md)";
        return;
      } catch {
        // fall through
      }
    }
    unitFleetCopyNote = "Generated Fleet Matrix (.md)";
  }
  const flightReadiness = $derived(
    documentJson ? analyzeShipFlightReadiness(documentJson, missionProfileId) : null,
  );
  const logisticsRail = $derived(flightReadiness?.rail ?? null);
  const missionEnvelope = $derived(flightReadiness?.envelope ?? null);
  const multiLegMission = $derived(
    documentJson && logisticsRail?.hasLogistics
      ? planMultiLegShipMission(documentJson, {
          routeId: convoyRouteId,
          cargoLoadPct: convoyCargoLoadPct,
          allowPortRefuel: convoyAllowPortRefuel,
        })
      : null,
  );
  const resolvedCatalogTarget = $derived(
    resolveCatalogDuelTarget(duelTargetId, catalog?.units ?? [], loadedTargetUnits),
  );
  const duelSim = $derived(
    model
      ? simulateUnitDuel(model, {
          targetPresetId: duelTargetId,
          rangeM: duelRangeM,
          targetFacet: duelFacet,
          targetUnit: resolvedCatalogTarget.targetUnit,
          guns: gunCatalog,
        })
      : null,
  );
  const duelSweep = $derived(
    model
      ? sweepDuelAcrossRanges(model, {
          targetPresetId: duelTargetId,
          targetFacet: duelFacet,
          targetUnit: resolvedCatalogTarget.targetUnit,
          guns: gunCatalog,
        })
      : null,
  );
  const benchmarkMatrix = $derived(
    model
      ? evaluateUnitAgainstBenchmarks(model, {
          rangeM: duelRangeM,
          targetFacet: duelFacet,
          guns: gunCatalog,
        })
      : null,
  );
  const counterPickMatrix = $derived(
    model
      ? buildUnitCounterPickMatrix(model, {
          targetFacet: duelFacet,
          guns: gunCatalog,
        })
      : null,
  );
  const resolvedCompareOpponent = $derived(
    resolveComparisonOpponent(compareTargetId, catalog?.units ?? [], loadedTargetUnits),
  );
  const unitComparison = $derived(
    model
      ? compareUnits(model, resolvedCompareOpponent.unit, {
          rangeM: compareRangeM,
          facet: compareFacet,
          rightIsExact: resolvedCompareOpponent.isExact,
          guns: gunCatalog,
        })
      : null,
  );
  const matchupParity = $derived(
    model
      ? analyzeUnitMatchupParity(model, resolvedCompareOpponent.unit, {
          rangeM: compareRangeM,
          facet: compareFacet,
          goalMode: compareGoalMode,
          rightIsExact: resolvedCompareOpponent.isExact,
          guns: gunCatalog,
        })
      : null,
  );

  const activeCatalogRef = $derived(
    activeSectionTab === "compare" && compareTargetId.startsWith(CATALOG_DUEL_TARGET_PREFIX)
      ? compareTargetId
      : duelTargetId.startsWith(CATALOG_DUEL_TARGET_PREFIX)
        ? duelTargetId
        : "",
  );
  // One read for each choice of opponent. A failed read is shown, and is tried again only when the
  // choice changes: a read that ends, well or badly, must not run this again.
  $effect(() => {
    targetLoadError = "";
    if (!rpc || !activeCatalogRef) return;
    const uid = activeCatalogRef.slice(CATALOG_DUEL_TARGET_PREFIX.length);
    if (!uid || untrack(() => loadedTargetUnits[uid] || loadingTargetId === uid)) return;
    const entry = (catalog?.units ?? []).find((u) => u.unit_id === uid);
    if (!entry?.pack_id) return;
    loadingTargetId = uid;
    void rpc
      .request({ op: "read", id: entry.pack_id })
      .then((res) => {
        const parsed = res.status === "document" ? extractUnitShipModel(res.content) : null;
        if (parsed) {
          loadedTargetUnits = { ...loadedTargetUnits, [uid]: parsed };
        } else if (activeCatalogRef.slice(CATALOG_DUEL_TARGET_PREFIX.length) === uid) {
          targetLoadError = `Could not read ${uid}: ${res.status === "error" ? res.message : "the pack holds no unit"}. The figures here are an estimate from the catalog row. Choose another opponent and then this one to try again.`;
        }
      })
      .finally(() => {
        if (loadingTargetId === uid) loadingTargetId = "";
      });
  });
  const screenSim = $derived(
    simulateSpaceTorpedoScreen({
      defenceLasers: screenLasers,
      rotaryPds: screenRotaries,
      salvoSize: screenSalvo,
    }),
  );

  $effect(() => {
    if (!model) return;
    if (activeSectionTab === "logistics" && !model.hasLogistics) {
      activeSectionTab = "armor";
    } else if (activeSectionTab === "interior" && !model.hasInterior) {
      activeSectionTab = "armor";
    }
    if (!model.sections.some((s) => s.id === selectedSectionId)) {
      selectedSectionId = model.sections[0]?.id ?? "";
    }
    if (!model.sections.some((s) => s.id === newCompSection)) {
      newCompSection = model.sections[0]?.id ?? "hull";
    }
    if (model.interiorRooms.length > 0 && !model.interiorRooms.some((r) => r.id === newRoomConnectFrom)) {
      newRoomConnectFrom = model.interiorRooms[0]!.id;
    }
  });

  const selectedSection = $derived<UnitSectionModel | null>(
    model?.sections.find((s) => s.id === selectedSectionId) ?? model?.sections[0] ?? null,
  );

  function armorHeatColor(armor: number, maxArmor: number): string {
    const ratio = maxArmor > 0 ? Math.min(1, armor / maxArmor) : 0;
    if (ratio >= 0.75) return "rgba(16, 185, 129, 0.34)";
    if (ratio >= 0.45) return "rgba(245, 158, 11, 0.30)";
    if (ratio > 0) return "rgba(56, 189, 248, 0.24)";
    return "rgba(148, 163, 184, 0.14)";
  }

  function armorStrokeColor(secId: string): string {
    return secId === selectedSection?.id ? "#fbbf24" : "#38bdf8";
  }

  function refOptionsForRole(role: UnitComponentRoleKind): readonly string[] {
    if (role === "weapon") return KNOWN_WEAPONS;
    if (role === "sensor") return KNOWN_SENSORS;
    if (role === "ecm") return KNOWN_ECM_PODS;
    if (role === "eccm") return KNOWN_ECCM_FILTERS;
    if (role === "core") return KNOWN_CORES;
    return KNOWN_PLANTS;
  }

  function handleRoleSelect(role: UnitComponentRoleKind): void {
    newCompRole = role;
    const opts = refOptionsForRole(role);
    newCompRef = opts[0] ?? "";
  }

  function handleAddComponent(): void {
    if (!documentJson || !model) return;
    const compId = newCompId.trim() || nextUniqueComponentId(documentJson, newCompRole);
    const next = addUnitComponent(documentJson, {
      id: compId,
      section: newCompSection || model.sections[0]?.id || "hull",
      roleKind: newCompRole,
      refId: newCompRef,
      coaxial: newCompCoaxial,
    });
    onChange(next);
    onStatus?.(`Mounted ${newCompRef} (${compId}) on ${newCompSection}.`);
    newCompId = "";
  }

  function handleApplyLoadoutPreset(): void {
    if (!documentJson || !model || !takesGroundLoadout(model)) return;
    const preset = UNIT_LOADOUT_PRESETS.find((p) => p.id === loadoutPresetId);
    if (!preset) return;
    let next = applyUnitLoadoutPreset(documentJson, preset.id);
    next = autoTuneUnitThermalSink(next).updated;
    next = syncUnitManifestRequires(next).updated;
    onChange(next);
    onStatus?.(`Applied loadout preset "${preset.label}" and synced the pack's pins.`);
  }

  function handleScaleHullArmor(factor: number, label: string): void {
    if (!documentJson) return;
    const next = scaleUnitArmor(documentJson, factor);
    if (next !== documentJson) {
      onChange(next);
      onStatus?.(`Scaled hull armor by ${label}.`);
    }
  }

  function handleMirrorSymmetricArmor(): void {
    if (!documentJson) return;
    const next = mirrorSymmetricArmor(documentJson);
    if (next !== documentJson) {
      onChange(next);
      onStatus?.("Balanced left/right facet & twin-section armor symmetrically.");
    } else {
      onStatus?.("Left/right armor is already symmetric.");
    }
  }

  function handleAddInteriorRoom(): void {
    if (!documentJson || !newRoomName.trim()) return;
    const res = addShipInteriorRoom(documentJson, {
      name: newRoomName,
      connectFrom: newRoomConnectFrom || undefined,
    });
    onChange(res.doc);
    onStatus?.(`Added ship compartment ${res.roomId}.`);
    newRoomName = "";
  }

  // Deterministic circular/grid node layout for interior compartment SVG graph
  const interiorGraphNodes = $derived.by(() => {
    if (!model || model.interiorRooms.length === 0) return [];
    const n = model.interiorRooms.length;
    return model.interiorRooms.map((room, i) => {
      const col = i % 3;
      const row = Math.floor(i / 3);
      return {
        room,
        x: 56 + col * 104,
        y: 36 + row * 68,
      };
    });
  });

  const interiorNodeById = $derived(
    new Map(interiorGraphNodes.map((n) => [n.room.id, n])),
  );

  const frontSil = $derived(model?.silhouettes.find((s) => s.band === "front") ?? null);
  const sideSil = $derived(model?.silhouettes.find((s) => s.band === "left") ?? null);
  const topSil = $derived(model?.silhouettes.find((s) => s.band === "top") ?? null);
</script>

{#if !model}
  <div class="empty-state">
    Select a ship or combat unit pack (<code>units/*.json</code>) to open the visual unit designer.
  </div>
{:else}
  <div class="ship-studio">
    <!-- Top Identity & Telemetry Strip -->
    <div class="identity-bar">
      <div class="id-fields">
        <label class="field">
          <span>Unit / Ship Label</span>
          <input
            type="text"
            value={model.label}
            oninput={(e) =>
              documentJson &&
              onChange(
                updateUnitIdentity(documentJson, {
                  label: (e.currentTarget as HTMLInputElement).value,
                }),
              )}
          />
        </label>
        <label class="field compact">
          <span>Class</span>
          <select
            value={model.unitClass}
            onchange={(e) =>
              documentJson &&
              onChange(
                updateUnitIdentity(documentJson, {
                  unitClass: (e.currentTarget as HTMLSelectElement).value,
                }),
              )}
          >
            {#each UNIT_CLASSES as cls (cls)}
              <option value={cls}>{cls}</option>
            {/each}
          </select>
        </label>
        <span class="role-badge" class:ship={model.isShip}>
          {model.isShip ? "Spacecraft" : "Combat Unit"}
        </span>
      </div>
      <div class="metric-chips">
        <span class="chip">Armor: <strong>{model.totalArmor}</strong></span>
        <span class="chip">Internals: <strong>{model.totalInternals}</strong></span>
        <span class="chip">Sections: <strong>{model.sections.length}</strong></span>
        <span class="chip">Hardpoints: <strong>{model.components.length}</strong></span>
        {#if perf?.hasDrive}
          <span class="chip accent">
            Delta-V: <strong>{Math.round(perf.loadedDeltaVKms)} km/s</strong>
          </span>
          {#if perf.ceresStickneyDays !== null}
            <span class="chip accent">
              Ceres-Phobos: <strong>{perf.ceresStickneyDays.toFixed(1)}d</strong>
            </span>
          {/if}
        {/if}
        {#if unitReleaseGate && unitReleaseGate.hasUnit}
          <button
            type="button"
            class="chip"
            data-testid="unit-release-gate-pill"
            onclick={() => (showUnitReleaseGate = !showUnitReleaseGate)}
          >
            Unit advice ({unitReleaseGate.readinessScore}% · {unitReleaseGate.errorCount} err · {unitReleaseGate.warningCount} warn)
          </button>
          {#if unitReleaseGate.autoFixableCount > 0 && documentJson}
            <button
              type="button"
              class="chip accent"
              data-testid="unit-heal-full-btn"
              onclick={() => {
                if (!documentJson) return;
                const res = healUnitReleaseGateFull(documentJson, missionProfileId);
                if (res.healed) {
                  onChange(res.doc);
                  onStatus?.(res.summary);
                }
              }}
            >
              Heal Unit Full ({unitReleaseGate.autoFixableCount})
            </button>
          {/if}
        {/if}
      </div>
    </div>

    {#if showUnitReleaseGate && unitReleaseGate && unitReleaseGate.hasUnit}
      <div class="diag-bar" data-testid="unit-release-gate-drawer" role="region" aria-label="Unified unit and ship release gate scorecard">
        <strong>
          Unit advice: {unitReleaseGate.readinessScore}% · {unitReleaseGate.errorCount === 0 ? "no error found here" : "errors found"} · Loadout {unitReleaseGate.loadoutScore}% · Survivability {unitReleaseGate.survivabilityScore}%{unitReleaseGate.hasInterior ? ` · Interior ${unitReleaseGate.interiorScore}%` : ""}{unitReleaseGate.hasLogistics ? ` · Flight ${unitReleaseGate.flightScore}%` : ""}
        </strong>
        <span>Next: {unitReleaseGate.nextPriorityAction}</span>
        {#each unitReleaseGate.findings as f (`${f.code}-${f.pillar}`)}
          <span class="diag-tag" class:err={f.severity === "error"}>
            [{f.pillar}] {f.message}
          </span>
        {/each}
      </div>
    {/if}

    {#if catalogUnitFleetMatrix}
      <div class="diag-bar" data-testid="catalog-unit-fleet-matrix-bar" role="region" aria-label="Multi-pack unit fleet release matrix">
        <span>
          <strong>
            Multi-Pack Fleet Matrix: Grade {catalogUnitFleetMatrix.grade} ({catalogUnitFleetMatrix.fleetScore}%)
          </strong>
          · {catalogUnitFleetMatrix.readyPackCount}/{catalogUnitFleetMatrix.totalPacks} ready ({catalogUnitFleetMatrix.shipCount} ship / {catalogUnitFleetMatrix.groundCount} ground) · Classes {catalogUnitFleetMatrix.coveredClasses.length}/6 · Avg {catalogUnitFleetMatrix.averageReadinessScore}% · {SUITE_SCOPE_NOTE}
        </span>
        <button
          type="button"
          class="chip"
          data-testid="copy-unit-fleet-matrix-md-btn"
          onclick={copyUnitFleetMatrixMarkdown}
        >
          Copy Fleet Matrix (.md)
        </button>
        {#if unitFleetCopyNote}
          <span data-testid="unit-fleet-matrix-copy-note">{unitFleetCopyNote}</span>
        {/if}
      </div>
    {/if}

    {#if issues.length > 0}
      <div class="diag-bar" role="status">
        <strong>Unit Checks ({issues.length}):</strong>
        {#each issues as iss, i (i)}
          <span class="diag-tag" class:err={iss.severity === "error"}>
            [{iss.code}] {iss.message}
          </span>
        {/each}
      </div>
    {/if}

    <div class="studio-grid">
      <!-- Left Visual Pane: Armor Heatmap Paper-Doll + Orthographic Silhouettes -->
      <div class="visual-pane">
        <h4>Section Armor Heatmap (Click section to edit)</h4>
        <svg class="paperdoll-svg" viewBox="0 0 320 200" role="img" aria-label="Armor heatmap for {model.label}">
          {#each model.sections as sec, idx (sec.id)}
            {@const col = idx % 3}
            {@const row = Math.floor(idx / 3)}
            {@const x = 14 + col * 100}
            {@const y = 14 + row * 84}
            <!-- svelte-ignore a11y_click_events_have_key_events -->
            <!-- svelte-ignore a11y_no_static_element_interactions -->
            <g class="sec-node" onclick={() => (selectedSectionId = sec.id)}>
              <rect
                {x}
                {y}
                width="90"
                height="72"
                rx="6"
                fill={armorHeatColor(sec.totalArmor, model.maxSectionArmor)}
                stroke={armorStrokeColor(sec.id)}
                stroke-width={sec.id === selectedSection?.id ? 2.2 : 1.1}
              />
              <text x={x + 8} y={y + 18} class="svg-title">{sec.id}</text>
              <text x={x + 8} y={y + 34} class="svg-sub">Armor: {sec.totalArmor}</text>
              <text x={x + 8} y={y + 48} class="svg-sub">Int: {sec.internals}</text>
              <text x={x + 8} y={y + 62} class="svg-dim">
                {sec.struckThrough ? `Thru ${sec.struckThrough.section}` : `${sec.facets.length} facets`}
              </text>
            </g>
          {/each}
        </svg>

        <h4>Orthographic Silhouettes</h4>
        <div class="sil-row">
          {#each [
            { label: "Front", band: frontSil },
            { label: "Side", band: sideSil },
            { label: "Top", band: topSil },
          ] as view (view.label)}
            {#if view.band}
              {@const maxDim = Math.max(view.band.widthCm, view.band.heightCm, 100)}
              {@const bw = Math.max(18, (view.band.widthCm / maxDim) * 76)}
              {@const bh = Math.max(14, (view.band.heightCm / maxDim) * 44)}
              <div class="sil-card">
                <svg width="90" height="54" viewBox="0 0 90 54">
                  <rect
                    x={(90 - bw) / 2}
                    y={(54 - bh) / 2}
                    width={bw}
                    height={bh}
                    rx="3"
                    fill="rgba(56,189,248,0.2)"
                    stroke="#38bdf8"
                    stroke-width="1.2"
                  />
                </svg>
                <span class="muted">
                  {view.label}: {(view.band.widthCm / 100).toFixed(1)}m x {(view.band.heightCm / 100).toFixed(1)}m
                </span>
              </div>
            {/if}
          {/each}
        </div>
      </div>

      <!-- Right Contextual Sub-Editor -->
      <div class="editor-col">
        <div class="sub-tabs" role="tablist">
          <button
            type="button"
            class:active={activeSectionTab === "armor"}
            onclick={() => (activeSectionTab = "armor")}
          >
            Armor &amp; Sections
          </button>
          <button
            type="button"
            class:active={activeSectionTab === "hardpoints"}
            onclick={() => (activeSectionTab = "hardpoints")}
          >
            Hardpoints &amp; Mobility ({model.components.length})
          </button>
          {#if model.hasLogistics}
            <button
              type="button"
              class:active={activeSectionTab === "logistics"}
              onclick={() => (activeSectionTab = "logistics")}
            >
              Drive &amp; Stowage
            </button>
          {/if}
          {#if model.hasInterior}
            <button
              type="button"
              class:active={activeSectionTab === "interior"}
              onclick={() => (activeSectionTab = "interior")}
            >
              Ship Interior ({model.interiorRooms.length})
            </button>
          {/if}
          <button
            type="button"
            class:active={activeSectionTab === "duel"}
            onclick={() => (activeSectionTab = "duel")}
          >
            Combat Duel &amp; TTK
          </button>
          <button
            type="button"
            class:active={activeSectionTab === "compare"}
            onclick={() => (activeSectionTab = "compare")}
          >
            Side-by-Side Compare
          </button>
          <button
            type="button"
            class:active={activeSectionTab === "balance"}
            onclick={() => (activeSectionTab = "balance")}
          >
            Fleet Balance ({fleetBalance.rows.length})
          </button>
          <button
            type="button"
            class:active={activeSectionTab === "vulnerability"}
            onclick={() => (activeSectionTab = "vulnerability")}
          >
            Vulnerability &amp; Consequences
          </button>
        </div>

        {#if activeSectionTab === "armor"}
          {#if selectedSection}
            <div class="sub-card">
              <div class="card-head">
                <strong>Section: {selectedSection.id}</strong>
                <div class="macro-btns" aria-label="Hull armor balance macros">
                  <button type="button" onclick={() => handleScaleHullArmor(0.9, "-10%")}>Armor -10%</button>
                  <button type="button" onclick={() => handleScaleHullArmor(1.1, "+10%")}>Armor +10%</button>
                  <button type="button" onclick={handleMirrorSymmetricArmor}>Mirror L/R Armor</button>
                </div>
              </div>
              <span class="muted">Consequences: {selectedSection.consequences.join(", ") || "none"}</span>
              <div class="macro-btns" data-testid="armor-profile-presets" aria-label="Budget-conserving armor distribution profiles">
                <span class="muted">Armor Profile (conserves total):</span>
                {#each ARMOR_DISTRIBUTION_PROFILES as prof (prof.id)}
                  <button
                    type="button"
                    title={prof.summary}
                    onclick={() => {
                      if (!documentJson) return;
                      const next = applyArmorDistributionProfile(documentJson, prof.id);
                      if (next !== documentJson) {
                        onChange(next);
                        onStatus?.(`Applied ${prof.shortLabel} armor distribution profile.`);
                      }
                    }}
                  >
                    {prof.shortLabel}
                  </button>
                {/each}
              </div>
              <label class="field">
                <span>Internal Structure Points</span>
                <input
                  type="number"
                  min="1"
                  value={selectedSection.internals}
                  onchange={(e) =>
                    documentJson &&
                    onChange(
                      updateSectionInternals(
                        documentJson,
                        selectedSection.id,
                        Number((e.currentTarget as HTMLInputElement).value) || 1,
                      ),
                    )}
                />
              </label>

              {#if selectedSection.facets.length > 0}
                <div class="facet-grid">
                  {#each selectedSection.facets as facet (facet.id)}
                    <label class="field">
                      <span>{facet.id} armor</span>
                      <input
                        type="number"
                        min="1"
                        value={facet.armor}
                        onchange={(e) =>
                          documentJson &&
                          onChange(
                            updateSectionArmor(
                              documentJson,
                              selectedSection.id,
                              facet.id,
                              Number((e.currentTarget as HTMLInputElement).value) || 1,
                            ),
                          )}
                      />
                    </label>
                  {/each}
                </div>
              {:else}
                <p class="muted">
                  Internal-only section (struck through {selectedSection.struckThrough?.section ?? "hull"} / {selectedSection.struckThrough?.facet ?? "rear"}).
                </p>
              {/if}

              <h4>Hit-Attribution Table</h4>
              {#each model.facetBands as fb (fb.band)}
                <div class="list-row">
                  <span><strong>{fb.band}</strong> ({fb.totalWeight}%)</span>
                  <span class="muted">
                    {fb.weights.map((w) => `${w.section}:${w.weight}%`).join(", ")}
                  </span>
                </div>
              {/each}
            </div>
          {/if}
        {:else if activeSectionTab === "hardpoints"}
          <div class="sub-card">
            {#if takesGroundLoadout(model)}
              <div class="card-head" data-testid="unit-loadout-preset-bar">
                <strong>Tactical Loadout Presets</strong>
                <div class="field-row">
                  <select aria-label="Tactical loadout preset" bind:value={loadoutPresetId}>
                    {#each UNIT_LOADOUT_PRESETS as lp (lp.id)}
                      <option value={lp.id}>{lp.label}</option>
                    {/each}
                  </select>
                  <button type="button" class="primary-btn" onclick={handleApplyLoadoutPreset}>
                    Apply Loadout Preset
                  </button>
                </div>
              </div>
            {/if}
            <h4>Mounted Components</h4>
            {#each model.components as comp (comp.index)}
              <div class="list-row">
                <span>
                  <strong>{comp.id}</strong> [{comp.roleKind}] on <code>{comp.section}</code> -> <code>{comp.refId}</code>
                  {comp.coaxial ? " (coax)" : ""}
                </span>
                <button
                  type="button"
                  class="danger-btn"
                  onclick={() => documentJson && onChange(removeUnitComponent(documentJson, comp.index))}
                >
                  Remove
                </button>
              </div>
            {/each}

            <h4>Mount Hardpoint</h4>
            <div class="field-row">
              <label class="field">
                <span>Role</span>
                <select
                  value={newCompRole}
                  onchange={(e) =>
                    handleRoleSelect(
                      (e.currentTarget as HTMLSelectElement).value as UnitComponentRoleKind,
                    )}
                >
                  <option value="weapon">weapon</option>
                  <option value="sensor">sight sensor</option>
                  <option value="ecm">ECM jamming pod</option>
                  <option value="eccm">ECCM filter pod</option>
                  <option value="core">core</option>
                  <option value="power">power plant</option>
                </select>
              </label>
              <label class="field">
                <span>Component Ref</span>
                <select bind:value={newCompRef}>
                  {#each refOptionsForRole(newCompRole) as opt (opt)}
                    <option value={opt}>{opt}</option>
                  {/each}
                </select>
              </label>
            </div>
            <div class="field-row">
              <label class="field">
                <span>Section</span>
                <select bind:value={newCompSection}>
                  {#each model.sections as sec (sec.id)}
                    <option value={sec.id}>{sec.id}</option>
                  {/each}
                </select>
              </label>
              <label class="field">
                <span>Slot ID</span>
                <input type="text" placeholder="e.g. main_gun" bind:value={newCompId} />
              </label>
              <button type="button" class="primary-btn align-end" onclick={handleAddComponent}>
                Mount Component
              </button>
            </div>

            <h4>Mobility &amp; Thermal Sink</h4>
            <div class="field-row">
              <label class="field">
                <span>Max Speed (cm/s)</span>
                <input
                  type="number"
                  min="0"
                  value={model.maxSpeedCms}
                  onchange={(e) =>
                    documentJson &&
                    onChange(
                      updateUnitMobility(documentJson, {
                        maxSpeedCms: Number((e.currentTarget as HTMLInputElement).value) || 0,
                      }),
                    )}
                />
              </label>
              <label class="field">
                <span>Heat Max</span>
                <input
                  type="number"
                  min="0"
                  value={model.heatMax ?? 0}
                  onchange={(e) =>
                    documentJson &&
                    onChange(
                      updateUnitIdentity(documentJson, {
                        heatMax: Number((e.currentTarget as HTMLInputElement).value) || null,
                      }),
                    )}
                />
              </label>
              <label class="field">
                <span>Heat Diss/s</span>
                <input
                  type="number"
                  min="0"
                  value={model.heatDissipationPerS ?? 0}
                  onchange={(e) =>
                    documentJson &&
                    onChange(
                      updateUnitIdentity(documentJson, {
                        heatDissipationPerS: Number((e.currentTarget as HTMLInputElement).value) || null,
                      }),
                    )}
                />
              </label>
            </div>

            {#if hardpointAudit && loadoutReadiness}
              <div class="hp-audit-box" aria-label="Hardpoint thermal and manifest audit" data-testid="unit-loadout-readiness-bar">
                <div class="hp-audit-head">
                  <strong>
                    Hardpoint Readiness: {hardpointAudit.readinessScore}% (Loadout {loadoutReadiness.loadoutReadinessGrade} · {loadoutReadiness.loadoutReadinessScore}%) · Heat {hardpointAudit.totalHeatPerS}/s vs {hardpointAudit.heatDissipationPerS}/s cooling ({hardpointAudit.sustainableDutyPct}% duty)
                  </strong>
                  <div class="hp-audit-btns">
                    {#if loadoutReadiness.needsHealing && documentJson}
                      <button
                        type="button"
                        class="hp-fix-btn"
                        data-testid="unit-heal-loadout-btn"
                        onclick={() => {
                          if (!documentJson) return;
                          const res = healUnitHardpointLoadout(documentJson);
                          if (res.healed) {
                            onChange(res.doc);
                            onStatus?.(res.summary);
                          }
                        }}
                      >
                        Optimize &amp; Heal Loadout
                      </button>
                    {/if}
                    {#if hardpointAudit.findings.some((f) => f.code === "MISSING_THERMAL_SINK" || f.code === "THERMAL_LOCKOUT_RISK") && documentJson}
                      <button
                        type="button"
                        class="hp-fix-btn"
                        onclick={() => {
                          if (!documentJson) return;
                          const res = autoTuneUnitThermalSink(documentJson);
                          onChange(res.updated);
                          onStatus?.(
                            `Tuned thermal sink to heat_max=${res.heatMax}, dissipation=${res.dissipationPerS}/s.`,
                          );
                        }}
                      >
                        Auto-Tune Thermal Sink
                      </button>
                    {/if}
                    {#if (hardpointAudit.missingRequires.length > 0 || hardpointAudit.unusedRequires.length > 0) && documentJson}
                      <button
                        type="button"
                        class="hp-fix-btn"
                        onclick={() => {
                          if (!documentJson) return;
                          const res = syncUnitManifestRequires(documentJson);
                          if (res.addedCount > 0 || res.removedCount > 0) {
                            onChange(res.updated);
                            onStatus?.(
                              res.removedCount > 0
                                ? `Synced manifest.requires (+${res.addedCount}/-${res.removedCount}).`
                                : `Added ${res.addedCount} missing component pack(s) to manifest.requires.`,
                            );
                          }
                        }}
                      >
                        Sync Manifest Requires ({hardpointAudit.missingRequires.length + hardpointAudit.unusedRequires.length})
                      </button>
                    {/if}
                  </div>
                </div>
                <div class="hp-meta">
                  Max Weapon Reach: {hardpointAudit.maxWeaponRangeM} m · Primary Sight: {hardpointAudit.maxSightRangeM} m ({loadoutReadiness.sensorSightCoveragePct}%) · EW: {loadoutReadiness.ewProtectionTier} · Overheat: {hardpointAudit.secondsToOverheat === null ? "Sustainable" : `${hardpointAudit.secondsToOverheat}s`}
                </div>
                {#if hardpointAudit.findings.length > 0}
                  <div class="hp-findings">
                    {#each hardpointAudit.findings as f, idx (idx)}
                      <div class="hp-finding-row" class:err={f.severity === "error"}>
                        [{f.code}] {f.message}
                      </div>
                    {/each}
                  </div>
                {/if}
              </div>
            {/if}
          </div>
        {:else if activeSectionTab === "logistics" && model.hasLogistics}
          <div class="sub-card">
            <h4>Ship Mass, Berths &amp; Flip-Burn Drive</h4>
            <div class="field-row">
              <label class="field">
                <span>Dry Mass (t)</span>
                <input
                  type="number"
                  min="1"
                  value={model.dryMassT}
                  onchange={(e) =>
                    documentJson &&
                    onChange(
                      updateShipLogistics(documentJson, {
                        dryMassT: Number((e.currentTarget as HTMLInputElement).value) || 1,
                      }),
                    )}
                />
              </label>
              <label class="field">
                <span>Berths</span>
                <input
                  type="number"
                  min="1"
                  max={MAX_BERTHS}
                  value={model.berths}
                  onchange={(e) =>
                    documentJson &&
                    onChange(
                      updateShipLogistics(documentJson, {
                        berths: Number((e.currentTarget as HTMLInputElement).value) || 1,
                      }),
                    )}
                />
              </label>
              <label class="field">
                <span>Payload Ceiling (kg)</span>
                <input
                  type="number"
                  min="0"
                  value={model.payloadCeilingKg}
                  onchange={(e) =>
                    documentJson &&
                    onChange(
                      updateShipLogistics(documentJson, {
                        payloadCeilingKg: Number((e.currentTarget as HTMLInputElement).value) || 0,
                      }),
                    )}
                />
              </label>
            </div>
            <div class="field-row">
              <label class="field">
                <span>Flip Accel (mg)</span>
                <input
                  type="number"
                  min="0"
                  value={model.accelMg}
                  onchange={(e) =>
                    documentJson &&
                    onChange(
                      updateShipLogistics(documentJson, {
                        accelMg: Number((e.currentTarget as HTMLInputElement).value) || 1,
                      }),
                    )}
                />
              </label>
              <label class="field">
                <span>Exhaust Vel (km/s)</span>
                <input
                  type="number"
                  min="0"
                  value={model.exhaustKms}
                  onchange={(e) =>
                    documentJson &&
                    onChange(
                      updateShipLogistics(documentJson, {
                        exhaustKms: Number((e.currentTarget as HTMLInputElement).value) || 100,
                      }),
                    )}
                />
              </label>
              <label class="field">
                <span>Landing Accel (mg)</span>
                <input
                  type="number"
                  min="0"
                  value={model.landingAccelMg}
                  onchange={(e) =>
                    documentJson &&
                    onChange(
                      updateShipLogistics(documentJson, {
                        landingAccelMg: Number((e.currentTarget as HTMLInputElement).value) || 1,
                      }),
                    )}
                />
              </label>
            </div>

            {#if perf?.hasDrive}
              <div class="perf-box">
                <div>
                  Wet Mass: <strong>{perf.wetMassT.toFixed(1)} t</strong> (Wet/Dry {perf.wetDryRatio.toFixed(2)}x) |
                  Propellant: <strong>{perf.propellantMassT.toFixed(1)} t</strong>
                </div>
                <div>
                  Loaded Delta-V: <strong>{Math.round(perf.loadedDeltaVKms)} km/s</strong> |
                  Empty Delta-V: <strong>{Math.round(perf.emptyDeltaVKms)} km/s</strong> |
                  Accel: <strong>{perf.effectiveAccelG.toFixed(2)} g</strong>
                </div>
              </div>
            {/if}

            {#if logisticsRail?.hasLogistics}
              <div class="perf-box" data-testid="ship-logistics-rail-audit">
                {#if flightReadiness}
                  <div class="hp-head" data-testid="ship-flight-readiness-bar">
                    <strong>
                      Flight Readiness Grade {flightReadiness.grade} ({flightReadiness.readinessScore}%) · {flightReadiness.nextPriorityAction}
                    </strong>
                    {#if flightReadiness.autoFixableCount > 0 && documentJson}
                      <button
                        type="button"
                        class="hp-fix-btn"
                        data-testid="ship-heal-flight-btn"
                        onclick={() => {
                          if (!documentJson) return;
                          const res = healShipFlightLogistics(documentJson, missionProfileId);
                          if (res.changed) {
                            onChange(res.doc);
                            onStatus?.(res.summary);
                          }
                        }}
                      >
                        Heal Flight &amp; Rail ({flightReadiness.autoFixableCount})
                      </button>
                    {/if}
                  </div>
                {/if}
                <div class="hp-head">
                  <strong>
                    Payload Rail &amp; Landing Clearance: {logisticsRail.railHealthScore}% · Floor {logisticsRail.payloadFloorKg.toLocaleString()} kg / Ceiling {logisticsRail.payloadCeilingKg.toLocaleString()} kg ({logisticsRail.payloadHeadroomKg >= 0 ? "+" : ""}{logisticsRail.payloadHeadroomKg.toLocaleString()} kg){#if logisticsRail.provisionsCrewDays !== null} · Provisions {logisticsRail.provisionsCrewDays}d{/if}
                  </strong>
                  {#if logisticsRail.errorCount > 0 && documentJson}
                    <button
                      type="button"
                      class="hp-fix-btn"
                      onclick={() => {
                        if (!documentJson) return;
                        const { doc: fixed, fixedCount } = repairShipLogisticsRail(documentJson);
                        if (fixedCount > 0) {
                          onChange(fixed);
                          onStatus?.(`Repaired ${fixedCount} ship logistics rail / drive bound(s).`);
                        }
                      }}
                    >
                      Sync Payload Ceiling to Rail
                    </button>
                  {/if}
                </div>
                {#if logisticsRail.landingMatrix.length > 0}
                  <div class="hp-meta">
                    Surface Landing ({logisticsRail.effectiveLandingMg} mg — {logisticsRail.clearedBodyCount}/{logisticsRail.landingMatrix.length} bodies):
                    {#each logisticsRail.landingMatrix as body (body.bodyId)}
                      <span class="muted"> {body.label} {body.canLand ? `OK (${body.twr}x)` : "orbital"} ·</span>
                    {/each}
                  </div>
                {/if}
                {#if logisticsRail.crossings.length > 0}
                  <div class="hp-meta">
                    Corridor Crossings:
                    {#each logisticsRail.crossings as leg (leg.legId)}
                      <span class="muted">
                        {leg.label}: {leg.durationDays}d / {leg.burnTonnes}t{#if leg.burnPctOfTank !== null} ({leg.burnPctOfTank}% tank){/if} ·
                      </span>
                    {/each}
                  </div>
                {/if}
                {#if logisticsRail.findings.length > 0}
                  <div class="hp-findings">
                    {#each logisticsRail.findings as lf, lIdx (`${lf.code}-${lIdx}`)}
                      <div class="hp-finding-row" class:err={lf.severity === "error"}>
                        [{lf.code}] {lf.message}
                      </div>
                    {/each}
                  </div>
                {/if}
              </div>
            {/if}

            {#if missionEnvelope?.hasMissionProfile}
              <div class="perf-box" data-testid="ship-mission-envelope">
                <div class="hp-head">
                  <strong>
                    Mission Endurance &amp; Delta-V Envelope: Grade {missionEnvelope.enduranceGrade} ({missionEnvelope.enduranceScore}%) · Full-Load {missionEnvelope.fullLoadDeltaVKms} km/s ({missionEnvelope.fullLoadMaxRangeAu} AU 1-way / {missionEnvelope.fullLoadRoundTripAu} AU RT) · Unladen {missionEnvelope.unladenMaxRangeAu} AU
                  </strong>
                  <div class="inline-nums">
                    <select aria-label="Target mission profile" bind:value={missionProfileId}>
                      {#each SHIP_MISSION_PROFILES as mp (mp.id)}
                        <option value={mp.id}>{mp.label}</option>
                      {/each}
                    </select>
                    {#if !missionEnvelope.meetsTargetMission && documentJson}
                      <button
                        type="button"
                        class="hp-fix-btn"
                        data-testid="ship-autosize-mission-btn"
                        onclick={() => {
                          if (!documentJson) return;
                          const res = autoSizeShipForMission(documentJson, missionProfileId);
                          if (res.resized) {
                            onChange(res.doc);
                            onStatus?.(
                              `Auto-sized ship for ${missionEnvelope.targetLabel}: propellant ${res.previousPropellantT}t -> ${res.nextPropellantT}t, provisions ${res.previousProvisionsKg} -> ${res.nextProvisionsKg} kg.`,
                            );
                          }
                        }}
                      >
                        Auto-Size Tank &amp; Provisions
                      </button>
                    {/if}
                  </div>
                </div>
                <div class="hp-meta">
                  Tank: {missionEnvelope.propellantTankT} / {missionEnvelope.requiredPropellantT} t ({missionEnvelope.propellantMassFractionPct}% mass fraction, {missionEnvelope.wetToDryMassRatio}x wet/dry) ·
                  Provisions: {missionEnvelope.provisionsKg.toLocaleString()} / {missionEnvelope.requiredProvisionsKg.toLocaleString()} kg ·
                  Legs Cleared: {missionEnvelope.oneWayClearedCount}/4 one-way, {missionEnvelope.roundTripClearedCount}/4 round-trip
                </div>
                <div class="hp-meta">
                  Payload-Range Curve:
                  {#each missionEnvelope.loadCurve as pt (pt.loadPct)}
                    <span class="muted"> {pt.loadPct}% ({pt.cargoTonnes}t): {pt.deltaVKms} km/s / {pt.maxOneWayAu} AU ·</span>
                  {/each}
                </div>
              </div>
            {/if}

            {#if multiLegMission?.hasMissionPlan}
              <div class="perf-box" data-testid="ship-multileg-planner">
                <div class="hp-head">
                  <strong>{multiLegMission.summary}</strong>
                  <div class="inline-nums">
                    <select aria-label="Convoy voyage route" bind:value={convoyRouteId}>
                      {#each SHIP_CONVOY_ROUTE_PRESETS as r (r.id)}
                        <option value={r.id}>{r.label}</option>
                      {/each}
                    </select>
                    <select
                      aria-label="Convoy cargo load percent"
                      value={String(convoyCargoLoadPct)}
                      onchange={(e) =>
                        (convoyCargoLoadPct = Number((e.currentTarget as HTMLSelectElement).value) || 0)}
                    >
                      <option value="100">100% Cargo</option>
                      <option value="50">50% Cargo</option>
                      <option value="0">0% Unladen</option>
                    </select>
                    <label class="muted">
                      <input type="checkbox" bind:checked={convoyAllowPortRefuel} />
                      Port Refuel
                    </label>
                    <button
                      type="button"
                      class="hp-fix-btn"
                      data-testid="copy-ship-mission-md-btn"
                      onclick={async () => {
                        if (typeof navigator !== "undefined" && navigator.clipboard?.writeText) {
                          try {
                            await navigator.clipboard.writeText(multiLegMission.markdownItinerary);
                            onStatus?.("Copied Multi-Leg Convoy Mission Plan Markdown to clipboard.");
                            return;
                          } catch {
                            // fall through
                          }
                        }
                        onStatus?.("Generated Multi-Leg Convoy Mission Plan Markdown.");
                      }}
                    >
                      Copy Plan (.md)
                    </button>
                  </div>
                </div>
                <div class="hp-meta">
                  Provisions: {multiLegMission.provisionsKg.toLocaleString()} kg vs {multiLegMission.provisionsRequiredKg.toLocaleString()} kg needed ({multiLegMission.provisionsSurplusKg >= 0 ? "+" : ""}{multiLegMission.provisionsSurplusKg.toLocaleString()} kg) ·
                  Min Reserve {multiLegMission.minFuelReservePct}% · Min TWR {multiLegMission.minTwr}x · Refueled {multiLegMission.totalRefuelTonnes}t
                </div>
                <div class="hp-meta">
                  Legs:
                  {#each multiLegMission.legs as lg (lg.legId)}
                    <span class="muted">
                      {lg.label} ({lg.distanceAu} AU / {lg.durationDays}d / {lg.burnTonnes}t / {lg.shortfallTonnes > 0 ? `Dry -${lg.shortfallTonnes}t` : `${lg.fuelReservePct}% res`}{#if lg.refuelAddedTonnes > 0} +{lg.refuelAddedTonnes}t refuel{/if} · {lg.canLand ? `land ${lg.twr}x` : `orbital ${lg.twr}x`}) ·
                    </span>
                  {/each}
                </div>
                {#if multiLegMission.findings.length > 0}
                  <div class="hp-findings">
                    {#each multiLegMission.findings as mf, mIdx (`${mf.code}-${mIdx}`)}
                      <div class="hp-finding-row" class:err={mf.severity === "error"}>
                        [{mf.code}] {mf.message}
                      </div>
                    {/each}
                  </div>
                {/if}
              </div>
            {/if}

            <h4>Stowage Bays ({model.stowage.length})</h4>
            {#each model.stowage as bay (bay.id)}
              <div class="list-row">
                <span><strong>{bay.id}</strong> ({bay.accepts.join(", ")})</span>
                <div class="inline-nums">
                  {#if bay.maxMassKg !== null}
                    <input
                      type="number"
                      aria-label="{bay.id} mass kg"
                      value={bay.maxMassKg}
                      onchange={(e) =>
                        documentJson &&
                        onChange(
                          updateShipStowageBay(documentJson, bay.id, {
                            maxMassKg: Number((e.currentTarget as HTMLInputElement).value) || 0,
                          }),
                        )}
                    />
                    <span class="muted">kg</span>
                  {/if}
                  {#if bay.maxVolumeL !== null}
                    <input
                      type="number"
                      aria-label="{bay.id} volume L"
                      value={bay.maxVolumeL}
                      onchange={(e) =>
                        documentJson &&
                        onChange(
                          updateShipStowageBay(documentJson, bay.id, {
                            maxVolumeL: Number((e.currentTarget as HTMLInputElement).value) || 0,
                          }),
                        )}
                    />
                    <span class="muted">L</span>
                  {/if}
                </div>
              </div>
            {/each}
          </div>
        {:else if activeSectionTab === "duel" && duelSim}
          <div class="sub-card" aria-label="Combat duel and time-to-kill simulator">
            <h4>Combat Duel &amp; Armor Breach Simulator</h4>
            <div class="field-row">
              <label class="field">
                <span>
                  Target Archetype
                  {#if duelTargetId.startsWith(CATALOG_DUEL_TARGET_PREFIX)}
                    <em class="muted">
                      ({resolvedCatalogTarget.exactLoaded ? "Exact facets" : "Catalog estimate"})
                    </em>
                  {/if}
                </span>
                {#if targetLoadError}
                  <span class="diag-tag err" role="alert" data-testid="opponent-load-error">{targetLoadError}</span>
                {/if}
                <select aria-label="Target Archetype" bind:value={duelTargetId}>
                  <option value="mirror">Mirror Self ({model.label || model.unitId})</option>
                  <optgroup label="Standard Presets">
                    {#each DUEL_TARGET_PRESETS as preset (preset.id)}
                      <option value={preset.id}>{preset.label}</option>
                    {/each}
                  </optgroup>
                  {#if (catalog?.units?.length ?? 0) > 0}
                    <optgroup label={`Live Catalog Units (${catalog!.units.length})`}>
                      {#each catalog!.units as unit (unit.unit_id)}
                        <option value={`${CATALOG_DUEL_TARGET_PREFIX}${unit.unit_id}`}>
                          {unit.label} ({unit.unit_id})
                        </option>
                      {/each}
                    </optgroup>
                  {/if}
                </select>
              </label>
              <label class="field">
                <span>Target Facet</span>
                <select bind:value={duelFacet}>
                  <option value="front">front</option>
                  <option value="side">side</option>
                  <option value="rear">rear</option>
                </select>
              </label>
              <label class="field">
                <span>Engagement Range: {duelRangeM} m</span>
                <input type="range" min="100" max="3000" step="100" bind:value={duelRangeM} />
              </label>
            </div>

            <div class="duel-kpis">
              <div class="kpi-box">
                <span class="muted">Armor / Internal DPS</span>
                <strong>{duelSim.totalArmorEffectiveDps} / {duelSim.totalEffectiveDps}</strong>
              </div>
              <div class="kpi-box">
                <span class="muted">Armor Breach ({duelSim.targetArmor})</span>
                <strong>{duelSim.timeToBreachS !== null ? `${duelSim.timeToBreachS} s` : "Out of range"}</strong>
              </div>
              <div class="kpi-box">
                <span class="muted">Est. Time to Kill</span>
                <strong>
                  {duelSim.timeToKillS !== null ? `${duelSim.timeToKillS} s` : "—"}{duelSim.runsDryBeforeKill ? " (runs dry!)" : ""}
                </strong>
              </div>
              <div class="kpi-box">
                <span class="muted">Thermal Sink</span>
                <strong>{duelSim.thermalStatus}</strong>
              </div>
            </div>

            <h4>Mounted Weapon Performance @ {duelSim.rangeM} m</h4>
            {#each duelSim.weapons as wp (wp.slotId)}
              <div class="list-row">
                <span>
                  <strong>{wp.label}</strong> (<code>{wp.slotId}</code>) — {!wp.simulated ? "not simulated: no pack gives its figures" : wp.inRange ? `${wp.hitProbPct}% hit` : "out of range"}{wp.delivery === "beam" ? " · 1/5 vs armor" : ""}
                </span>
                {#if wp.simulated}
                  <span>
                    {wp.armorEffectiveDps} arm / {wp.effectiveDps} int DPS · {wp.ammoEnduranceS}s load{wp.runsDryBeforeKill ? " (dry)" : ""}
                  </span>
                {/if}
              </div>
            {/each}

            <h4>Incoming Survivability vs. Standard Threats</h4>
            {#each duelSim.incomingThreats as th, thIdx (thIdx)}
              <div class="list-row">
                <span>{th.weaponLabel} ({th.hitProbPct}% hit, {th.effectiveDps} DPS)</span>
                <span class="muted">
                  Front breach: {th.breachFrontS !== null ? `${th.breachFrontS}s` : "—"} · Side: {th.breachSideS !== null ? `${th.breachSideS}s` : "—"}
                </span>
              </div>
            {/each}

            {#if duelSweep}
              <div data-testid="duel-range-sweep">
                <h4>
                  Multi-Range Engagement Curve ({duelSweep.envelopeVerdict.replace(/_/g, " ")} · Optimal {duelSweep.optimalStandOffRangeM}m · Favorable {duelSweep.favorableRangeCount}/{duelSweep.rows.length})
                </h4>
                {#each duelSweep.rows as row (row.rangeM)}
                  <div class="list-row">
                    <button
                      type="button"
                      onclick={() => (duelRangeM = row.rangeM)}
                    >
                      {row.rangeM} m
                    </button>
                    <span>
                      {row.maxWeaponHitPct}% hit · {row.totalEffectiveDps} DPS · TTK {row.timeToKillS !== null ? `${row.timeToKillS}s` : "out of range"}
                    </span>
                    <span class="muted">
                      Incoming breach: {row.bestIncomingBreachS !== null ? `${row.bestIncomingBreachS}s` : "—"} · Margin: {row.survivabilityMarginS !== null ? `${row.survivabilityMarginS >= 0 ? "+" : ""}${row.survivabilityMarginS}s` : "—"} ({row.favorable ? "Favorable" : "Disadvantaged"})
                    </span>
                  </div>
                {/each}
              </div>
            {/if}

            {#if benchmarkMatrix}
              <div data-testid="unit-benchmark-matrix">
                <h4>
                  6-Hull Benchmark Matchup Matrix ({benchmarkMatrix.winRatePct}% Win Rate · {benchmarkMatrix.winCount}W-{benchmarkMatrix.drawCount}D-{benchmarkMatrix.lossCount}L · {benchmarkMatrix.metaVerdict})
                </h4>
                {#each benchmarkMatrix.rows as row (row.opponentId)}
                  <div class="list-row">
                    <button
                      type="button"
                      onclick={() => (duelTargetId = row.opponentId)}
                    >
                      {row.opponentLabel}
                    </button>
                    <span>
                      {row.outcome.toUpperCase()} · Out {row.attackerTtkS !== null ? `${row.attackerTtkS}s` : "—"} vs In {row.opponentTtkS !== null ? `${row.opponentTtkS}s` : "—"}
                    </span>
                    <span class="muted">
                      Delta: {row.ttkDeltaS !== null ? `${row.ttkDeltaS >= 0 ? "+" : ""}${row.ttkDeltaS}s` : "n/a"}
                    </span>
                  </div>
                {/each}
              </div>
            {/if}

            {#if counterPickMatrix}
              <div data-testid="unit-counter-pick-matrix">
                <h4>
                  Multi-Range Counter-Pick Matrix ({counterPickMatrix.tacticalProfile} · Best Band {counterPickMatrix.preferredRangeM}m · {counterPickMatrix.bandWinRatePct}% cell win)
                </h4>
                {#each counterPickMatrix.rows as row (row.opponentId)}
                  <div class="list-row">
                    <button
                      type="button"
                      data-testid={`counter-pick-band-${row.opponentId}`}
                      onclick={() => {
                        duelTargetId = row.opponentId;
                        duelRangeM = row.bestRangeM;
                      }}
                    >
                      {row.opponentLabel} @ {row.bestRangeM}m
                    </button>
                    <span>
                      {row.counterVerdict} · {row.winRangesCount}/{counterPickMatrix.rangesTested.length} bands
                    </span>
                    <span class="muted">{row.tacticalAdvice}</span>
                  </div>
                {/each}
              </div>
            {/if}

            {#if model.isShip}
              <h4>Space Torpedo Screen Saturation (Doc 49 CC.8)</h4>
              <div class="field-row">
                <label class="field">
                  <span>Defense Lasers</span>
                  <input type="number" min="0" max="6" bind:value={screenLasers} />
                </label>
                <label class="field">
                  <span>Rotary PDs</span>
                  <input type="number" min="0" max="8" bind:value={screenRotaries} />
                </label>
                <label class="field">
                  <span>Incoming Salvo</span>
                  <input type="number" min="1" max="8" bind:value={screenSalvo} />
                </label>
              </div>
              <div class="list-row">
                <strong>{screenSim.screenRating}</strong>
                <span>
                  Intercepted {screenSim.interceptedCount}/{screenSim.salvoSize} · Leakers: {screenSim.leakerCount} ({screenSim.expectedHullDamage} dmg)
                </span>
              </div>
            {/if}
          </div>
        {:else if activeSectionTab === "interior" && model.hasInterior}
          <div class="sub-card">
            <h4>Ship Interior Compartment Graph</h4>
            {#if interiorAudit}
              <div class="metric-chips">
                <span class="chip" class:accent={interiorAudit.readinessScore === 100}>
                  Readiness: <strong>{interiorAudit.readinessScore}%</strong> ({interiorAudit.reachableWalkableCount}/{interiorAudit.walkableRoomCount} reachable)
                </span>
                {#if interiorAudit.crewEnduranceDays !== null}
                  <span class="chip">
                    Crew Endurance: <strong>{interiorAudit.crewEnduranceDays}d</strong> ({interiorAudit.berths} berths)
                  </span>
                {/if}
                {#if interiorAudit.payloadCeilingKg > 0}
                  <span class="chip">
                    Payload Margin: <strong>{interiorAudit.payloadMarginKg >= 0 ? "+" : ""}{Math.round(interiorAudit.payloadMarginKg)} kg</strong>
                  </span>
                {/if}
                {#if interiorAudit.asymmetricHatches.length > 0 && documentJson}
                  {@const asym = interiorAudit.asymmetricHatches[0]!}
                  <button
                    type="button"
                    class="primary-btn"
                    onclick={() => {
                      if (!documentJson) return;
                      onChange(repairShipReturnHatch(documentJson, asym.fromRoomId, asym.toRoomId));
                      onStatus?.(`Added return hatch ${asym.toRoomId} -> ${asym.fromRoomId}.`);
                    }}
                  >
                    Fix 1-Way Hatch ({asym.toRoomId} -&gt; {asym.fromRoomId})
                  </button>
                {/if}
                {#if !interiorAudit.berthsInSync && documentJson}
                  <button
                    type="button"
                    class="primary-btn"
                    onclick={() => {
                      if (!documentJson) return;
                      onChange(syncShipBerthSlotCapacity(documentJson));
                      onStatus?.(`Synchronized interior berths_slot to ${interiorAudit.berths} berths.`);
                    }}
                  >
                    Sync Berths Slot ({interiorAudit.berths})
                  </button>
                {/if}
                {#if interiorResilience?.needsHealing && documentJson}
                  <button
                    type="button"
                    class="primary-btn"
                    data-testid="ship-heal-interior-full-btn"
                    onclick={() => {
                      if (!documentJson) return;
                      const res = healShipInteriorFull(documentJson);
                      if (res.healed) {
                        onChange(res.doc);
                        onStatus?.(res.summary);
                      }
                    }}
                  >
                    Full Heal Interior &amp; Bays
                  </button>
                {/if}
                {#if interiorAudit.findings.length > 0 && documentJson}
                  <button
                    type="button"
                    class="primary-btn"
                    onclick={() => {
                      if (!documentJson) return;
                      const res = healShipInterior(documentJson);
                      if (res.fixedCount > 0) {
                        onChange(res.doc);
                        onStatus?.(`Healed ${res.fixedCount} ship interior issue(s).`);
                      }
                    }}
                  >
                    Heal Ship Interior
                  </button>
                {/if}
              </div>
              {#if interiorResilience}
                <div class="hint" data-testid="ship-interior-resilience-bar">
                  Resilience {interiorResilience.resilienceGrade} ({interiorResilience.resilienceScore}%) ·
                  Airlock Hops: max {interiorResilience.maxHopsFromAirlock} (avg {interiorResilience.avgHopsFromAirlock})
                  {#if interiorResilience.farthestRoomId}
                    · Farthest: {interiorResilience.farthestRoomId}
                  {/if}
                  {#if interiorResilience.chokePointRoomIds.length > 0}
                    · Choke Bulkheads: {interiorResilience.chokePointRoomIds.join(", ")}
                  {/if}
                  {#if interiorResilience.deadEndRoomIds.length > 0}
                    · Dead-Ends: {interiorResilience.deadEndRoomIds.length}
                  {/if}
                </div>
              {/if}
              {#if interiorAudit.findings.length > 0}
                <div class="diag-bar" role="status">
                  {#each interiorAudit.findings as f, fIdx (fIdx)}
                    <span class="diag-tag" class:err={f.severity === "error"}>
                      [{f.code}] {f.message}
                    </span>
                  {/each}
                </div>
              {/if}
            {/if}
            {#if interiorGraphNodes.length > 0}
              <svg class="interior-svg" viewBox="0 0 340 210" role="img" aria-label="Ship interior graph">
                {#each model.interiorExits as ex (ex.index)}
                  {@const a = interiorNodeById.get(ex.from)}
                  {@const b = interiorNodeById.get(ex.to)}
                  {@const isOneWay =
                    interiorAudit?.asymmetricHatches.some(
                      (h) => h.fromRoomId === ex.from && h.toRoomId === ex.to,
                    ) ?? false}
                  {#if a && b}
                    <line
                      x1={a.x}
                      y1={a.y}
                      x2={b.x}
                      y2={b.y}
                      stroke={isOneWay ? "#fbbf24" : "#38bdf8"}
                      stroke-width={isOneWay ? "1.8" : "1.4"}
                      stroke-dasharray={isOneWay ? "4 2" : undefined}
                    />
                  {/if}
                {/each}
                {#each interiorGraphNodes as node (node.room.id)}
                  {@const unreachable =
                    interiorAudit?.unreachableRoomIds.includes(node.room.id) ?? false}
                  <g>
                    <rect
                      x={node.x - 42}
                      y={node.y - 18}
                      width="84"
                      height="36"
                      rx="5"
                      fill={unreachable
                        ? "rgba(244,63,94,0.32)"
                        : node.room.kind === "store"
                          ? "rgba(245,158,11,0.22)"
                          : "rgba(14,165,233,0.24)"}
                      stroke={unreachable
                        ? "#fb7185"
                        : node.room.id === model.interiorSpace
                          ? "#2dd4bf"
                          : "#94a3b8"}
                      stroke-width="1.2"
                    />
                    <text x={node.x} y={node.y - 2} text-anchor="middle" class="svg-room-name">{node.room.name}</text>
                    <text x={node.x} y={node.y + 11} text-anchor="middle" class="svg-dim">{node.room.id}</text>
                  </g>
                {/each}
              </svg>
            {:else}
              <p class="muted">No ship interior compartments authored on this chassis yet.</p>
            {/if}

            {#if model.interiorRooms.length >= 2}
              <div class="field-row">
                <label class="field">
                  <span>Hatch From</span>
                  <select bind:value={hatchFromId}>
                    <option value="">Select…</option>
                    {#each model.interiorRooms as rm (rm.id)}
                      <option value={rm.id}>{rm.name}</option>
                    {/each}
                  </select>
                </label>
                <label class="field">
                  <span>Hatch To</span>
                  <select bind:value={hatchToId}>
                    <option value="">Select…</option>
                    {#each model.interiorRooms as rm (rm.id)}
                      <option value={rm.id}>{rm.name}</option>
                    {/each}
                  </select>
                </label>
                <button
                  type="button"
                  class="primary-btn align-end"
                  disabled={!hatchFromId || !hatchToId || hatchFromId === hatchToId}
                  onclick={() => {
                    if (!documentJson || !hatchFromId || !hatchToId) return;
                    onChange(connectShipCompartments(documentJson, hatchFromId, hatchToId));
                    onStatus?.(`Connected bidirectional hatch ${hatchFromId} <-> ${hatchToId}.`);
                  }}
                >
                  Connect Hatch
                </button>
              </div>
            {/if}

            <div class="field-row">
              <label class="field">
                <span>New Compartment Name</span>
                <input type="text" placeholder="e.g. Medbay" bind:value={newRoomName} />
              </label>
              <label class="field">
                <span>Connect From</span>
                <select bind:value={newRoomConnectFrom}>
                  <option value="">(standalone)</option>
                  {#each model.interiorRooms as rm (rm.id)}
                    <option value={rm.id}>{rm.name} ({rm.id})</option>
                  {/each}
                </select>
              </label>
              <button type="button" class="primary-btn align-end" onclick={handleAddInteriorRoom}>
                Add Compartment
              </button>
            </div>

            {#each model.interiorRooms as rm (rm.id)}
              <div class="list-row">
                <span><strong>{rm.name}</strong> (<code>{rm.id}</code>, {rm.kind})</span>
                <button
                  type="button"
                  class="danger-btn"
                  onclick={() => documentJson && onChange(removeShipInteriorRoom(documentJson, rm.id))}
                >
                  Remove
                </button>
              </div>
            {/each}
          </div>
        {:else if activeSectionTab === "balance"}
          <div class="sub-card">
            <div class="card-head">
              <strong>Cross-Fleet Balance Matrix &amp; Scatter Plot</strong>
              <div class="field-row">
                <select bind:value={balanceAxis} aria-label="Fleet scatter plot axes">
                  <option value="armor_vs_internals">Armor vs Internals</option>
                  <option value="armor_vs_mass">Armor vs Dry Mass (t)</option>
                  <option value="weapons_vs_armor">Armor vs Weapon Count</option>
                </select>
                <button
                  type="button"
                  class="primary-btn"
                  onclick={() => {
                    const md = exportFleetBalanceMarkdown(fleetBalance);
                    void navigator.clipboard?.writeText(md);
                    onStatus?.(`Copied Markdown balance table (${fleetBalance.rows.length} designs).`);
                  }}
                >
                  Copy Markdown Table
                </button>
              </div>
            </div>

            {#if fleetBalance.activeRow}
              <div class="metric-chips">
                <span class="chip accent">
                  Class Percentile: <strong>{fleetBalance.activeArmorPercentile}th</strong>
                </span>
                <span class="chip">
                  Class Median Armor: <strong>{fleetBalance.classMedianArmor}</strong>
                  ({fleetBalance.activeVsClassMedianPct >= 0 ? "+" : ""}{fleetBalance.activeVsClassMedianPct}%)
                </span>
                <span class="chip">
                  Fleet Anomalies: <strong>{fleetBalance.anomalyCount}</strong>
                </span>
              </div>
              <div class="metric-chips" data-testid="fleet-class-tier-budget">
                <span class="chip accent">
                  Fleet Tier Score: <strong>{classTierAudit.fleetBalanceScore}%</strong>
                </span>
                <span class="chip">
                  Tier Verdict: <strong>{classTierAudit.activeVerdict}</strong>
                  ({classTierAudit.activeEhpDeltaPct >= 0 ? "+" : ""}{classTierAudit.activeEhpDeltaPct}% vs peer EHP {classTierAudit.peerMedianEhp})
                </span>
                {#if (classTierAudit.activeVerdict === "overtuned" || classTierAudit.activeVerdict === "undertuned") && documentJson}
                  <button
                    type="button"
                    class="mini-btn"
                    onclick={() => {
                      if (!documentJson) return;
                      const res = normalizeUnitToClassBudget(
                        documentJson,
                        classTierAudit.peerMedianArmor,
                        classTierAudit.peerMedianInternals,
                      );
                      if (res.changedFields > 0) {
                        onChange(res.doc);
                        onStatus?.(
                          `Normalized unit to class median (${res.newTotalArmor} armor / ${res.newTotalInternals} internals).`,
                        );
                      }
                    }}
                  >
                    Normalize to Class Median
                  </button>
                {/if}
              </div>
            {/if}

            <div class="metric-chips" data-testid="fleet-roster-coverage">
              <span class="chip accent">
                <strong>{fleetCoverage.summary}</strong>
              </span>
              {#each fleetCoverage.roles as role (role.roleId)}
                <span class="chip" title={role.covered ? role.unitIds.join(", ") : `Missing: use '${role.recommendedWizardArchetype}' wizard preset`}>
                  {role.label}: <strong>{role.unitCount}</strong>
                </span>
              {/each}
              {#if fleetCoverage.missingWizardArchetypes.length > 0}
                <span class="chip">
                  Gap Presets: <strong>{fleetCoverage.missingWizardArchetypes.join(", ")}</strong>
                </span>
              {/if}
            </div>

            <svg
              viewBox="0 0 320 180"
              class="scatter-svg"
              role="img"
              aria-label="Fleet balance scatter plot"
            >
              <line x1="36" y1="156" x2="306" y2="156" stroke="#475569" stroke-width="1" />
              <line x1="36" y1="14" x2="36" y2="156" stroke="#475569" stroke-width="1" />
              <text x="170" y="173" text-anchor="middle" fill="#94a3b8" font-size="9">
                {fleetBalance.xLabel} (max {fleetBalance.maxX})
              </text>
              <text x="12" y="88" text-anchor="middle" fill="#94a3b8" font-size="9" transform="rotate(-90 12 88)">
                {fleetBalance.yLabel} (max {fleetBalance.maxY})
              </text>
              {#each fleetBalance.rows as row (row.unitId)}
                <g>
                  {#if row.isActiveDraft}
                    <circle
                      cx={row.plotX}
                      cy={row.plotY}
                      r="6.5"
                      fill="rgba(251, 191, 36, 0.28)"
                      stroke="#fbbf24"
                      stroke-width="1.6"
                    />
                  {/if}
                  <circle
                    cx={row.plotX}
                    cy={row.plotY}
                    r={row.isActiveDraft ? 3.5 : 2.8}
                    fill={row.isActiveDraft ? "#fbbf24" : row.isShip ? "#38bdf8" : "#f59e0b"}
                  >
                    <title>
                      {row.label} ({row.unitClass}): Armor {row.totalArmor}, Internals {row.totalInternals}, Weapons {row.weaponCount}
                    </title>
                  </circle>
                </g>
              {/each}
            </svg>

            <div class="balance-table-wrap">
              <table class="balance-table">
                <thead>
                  <tr>
                    <th>Design</th>
                    <th>Class</th>
                    <th>Armor</th>
                    <th>Int</th>
                    <th>EHP</th>
                    <th>Wpns</th>
                    <th>Status</th>
                  </tr>
                </thead>
                <tbody>
                  {#each fleetBalance.rows as row (row.unitId)}
                    <tr class:active-row={row.isActiveDraft}>
                      <td>{row.label}{row.isActiveDraft ? " *" : ""}</td>
                      <td>{row.unitClass}</td>
                      <td>{row.totalArmor}</td>
                      <td>{row.totalInternals}</td>
                      <td>{row.totalEhp}</td>
                      <td>{row.weaponCount}</td>
                      <td class:anom-cell={row.anomalies.length > 0}>
                        {row.anomalies.length > 0 ? row.anomalies[0] : "Balanced"}
                      </td>
                    </tr>
                  {/each}
                </tbody>
              </table>
            </div>
          </div>
        {:else if activeSectionTab === "vulnerability" && documentJson}
          <UnitVulnerabilityPanel
            doc={documentJson}
            onChange={(nextDoc, note) => {
              onChange(nextDoc);
              onStatus?.(note);
            }}
          />
        {:else if activeSectionTab === "compare" && unitComparison}
          <div class="sub-card">
            <div class="card-head">
              <strong>Side-by-Side Unit &amp; Ship Comparison Workbench</strong>
              <button
                type="button"
                class="primary-btn"
                onclick={() => {
                  const md = formatUnitComparisonMarkdown(unitComparison);
                  void navigator.clipboard?.writeText(md);
                  onStatus?.(`Copied side-by-side comparison Markdown (${unitComparison.leftLabel} vs ${unitComparison.rightLabel}).`);
                }}
              >
                Copy Comparison Markdown
              </button>
            </div>
            <div class="field-row">
              <label class="field">
                <span>Compare Against</span>
                {#if targetLoadError}
                  <span class="diag-tag err" role="alert" data-testid="opponent-load-error">{targetLoadError}</span>
                {/if}
                <select aria-label="Compare against unit" bind:value={compareTargetId}>
                  {#if (catalog?.units ?? []).length > 0}
                    <optgroup label={`Live Catalog Units (${(catalog?.units ?? []).length})`}>
                      {#each catalog?.units ?? [] as cu (cu.unit_id)}
                        <option value={`${CATALOG_DUEL_TARGET_PREFIX}${cu.unit_id}`}>
                          {cu.label} ({cu.class}, {cu.total_armor} armor)
                        </option>
                      {/each}
                    </optgroup>
                  {/if}
                  <optgroup label="Benchmark Archetypes">
                    {#each DUEL_TARGET_PRESETS as preset (preset.id)}
                      <option value={preset.id}>{preset.label}</option>
                    {/each}
                  </optgroup>
                </select>
              </label>
              <label class="field compact">
                <span>Facet</span>
                <select aria-label="Comparison target facet" bind:value={compareFacet}>
                  <option value="front">front</option>
                  <option value="side">side</option>
                  <option value="rear">rear</option>
                </select>
              </label>
              <label class="field">
                <span>Engagement Range: {compareRangeM} m</span>
                <input
                  type="range"
                  aria-label="Comparison range"
                  min="100"
                  max="3500"
                  step="50"
                  bind:value={compareRangeM}
                />
              </label>
            </div>

            <div
              class="compare-verdict"
              class:win-left={unitComparison.verdict === "left_advantage"}
              class:win-right={unitComparison.verdict === "right_advantage"}
              data-testid="unit-compare-verdict"
            >
              <div>
                <strong>{unitComparison.verdictSummary}</strong>
                <span class="chip">
                  {unitComparison.rightIsExact ? "Exact specs" : "Catalog estimate"}
                </span>
              </div>
              <div class="metric-chips">
                <span class="chip accent">
                  {unitComparison.leftLabel} TTK:
                  <strong>{unitComparison.leftDuel.timeToKillS !== null ? `${unitComparison.leftDuel.timeToKillS.toFixed(1)}s` : "n/a"}</strong>
                </span>
                <span class="chip">
                  {unitComparison.rightLabel} TTK:
                  <strong>{unitComparison.rightDuel.timeToKillS !== null ? `${unitComparison.rightDuel.timeToKillS.toFixed(1)}s` : "n/a"}</strong>
                </span>
              </div>
            </div>

            {#if matchupParity}
              <div
                class="matchup-parity-card"
                class:is-blocked={!matchupParity.meetsGoal}
                data-testid="unit-matchup-parity"
              >
                <div class="matchup-parity-head">
                  <span class="chip accent">
                    Matchup Grade {matchupParity.grade} ({matchupParity.matchupScore}%)
                  </span>
                  <label class="field compact">
                    <span>Goal</span>
                    <select aria-label="Matchup goal mode" bind:value={compareGoalMode}>
                      <option value="parity">Parity (even duel)</option>
                      <option value="counter">Counter (win >=15% faster)</option>
                      <option value="survivor">Survivor (>=25s)</option>
                    </select>
                  </label>
                  <span class="matchup-summary">{matchupParity.summary}</span>
                  {#if matchupParity.autoFixableCount > 0 && documentJson}
                    <button
                      type="button"
                      class="primary-btn"
                      data-testid="unit-matchup-autotune-btn"
                      onclick={() => {
                        if (!documentJson) return;
                        const res = autoTuneUnitDocForMatchup(
                          documentJson,
                          resolvedCompareOpponent.unit,
                          {
                            rangeM: compareRangeM,
                            facet: compareFacet,
                            goalMode: compareGoalMode,
                            rightIsExact: resolvedCompareOpponent.isExact,
                            guns: gunCatalog,
                          },
                        );
                        if (res.changed) {
                          onChange(res.doc);
                          onStatus?.(
                            `Auto-tuned unit for ${compareGoalMode} vs ${resolvedCompareOpponent.unit.label} (${res.fixesApplied} fix(es), Grade ${res.afterReport.grade} ${res.afterReport.matchupScore}%).`,
                          );
                        }
                      }}
                    >
                      Auto-Tune Matchup ({matchupParity.autoFixableCount})
                    </button>
                  {/if}
                </div>
                <div class="matchup-bands">
                  {#each matchupParity.rangeBands as band (band.rangeM)}
                    <span class="chip">
                      {band.bandLabel}: <strong>{band.verdict}</strong>
                      ({band.leftTtkS !== null ? `${band.leftTtkS.toFixed(1)}s` : "n/a"} vs {band.rightTtkS !== null ? `${band.rightTtkS.toFixed(1)}s` : "n/a"})
                    </span>
                  {/each}
                </div>
                {#if matchupParity.findings.length > 0}
                  <ul class="matchup-findings">
                    {#each matchupParity.findings as mf (mf.code)}
                      <li class:is-err={mf.severity === "error"}>
                        <strong>{mf.code}</strong>: {mf.message}
                      </li>
                    {/each}
                  </ul>
                {/if}
              </div>
            {/if}

            <table class="compare-table" data-testid="unit-compare-table">
              <thead>
                <tr>
                  <th>Metric</th>
                  <th>{unitComparison.leftLabel}</th>
                  <th>Visual Ratio</th>
                  <th>{unitComparison.rightLabel}</th>
                  <th>Delta</th>
                </tr>
              </thead>
              <tbody>
                {#each unitComparison.metrics as row (row.key)}
                  {@const lv = row.leftValue ?? 0}
                  {@const rv = row.rightValue ?? 0}
                  {@const maxVal = Math.max(Math.abs(lv), Math.abs(rv), 0.001)}
                  {@const lPct = Math.min(100, Math.round((Math.abs(lv) / maxVal) * 100))}
                  {@const rPct = Math.min(100, Math.round((Math.abs(rv) / maxVal) * 100))}
                  <tr>
                    <td>{row.label}</td>
                    <td class:metric-win={row.winner === "left"}>
                      {row.leftValue !== null ? `${row.leftValue}${row.unit ? ` ${row.unit}` : ""}` : "n/a"}
                    </td>
                    <td>
                      <div class="compare-bars">
                        <div class="bar-track"><div class="bar-fill left" style={`width:${lPct}%`}></div></div>
                        <div class="bar-track"><div class="bar-fill right" style={`width:${rPct}%`}></div></div>
                      </div>
                    </td>
                    <td class:metric-win={row.winner === "right"}>
                      {row.rightValue !== null ? `${row.rightValue}${row.unit ? ` ${row.unit}` : ""}` : "n/a"}
                    </td>
                    <td class:metric-win={row.winner === "left"} class:metric-loss={row.winner === "right"}>
                      {#if row.delta !== null}
                        {row.delta > 0 ? "+" : ""}{row.delta}{row.unit ? ` ${row.unit}` : ""}
                        {#if row.deltaPct !== null}
                          <span class="muted">({row.deltaPct > 0 ? "+" : ""}{row.deltaPct}%)</span>
                        {/if}
                      {:else}
                        n/a
                      {/if}
                    </td>
                  </tr>
                {/each}
              </tbody>
            </table>

            <div class="compare-loadouts">
              <div class="loadout-box">
                <strong>{unitComparison.leftLabel} Loadout</strong>
                <div class="muted">Weapons: {gunList(unitComparison.leftWeapons)}</div>
                <div class="muted">Sensors / EW: {unitComparison.leftSensors.join(", ") || "none"}</div>
              </div>
              <div class="loadout-box">
                <strong>{unitComparison.rightLabel} Loadout</strong>
                <div class="muted">Weapons: {gunList(unitComparison.rightWeapons)}</div>
                <div class="muted">Sensors / EW: {unitComparison.rightSensors.join(", ") || "none"}</div>
              </div>
            </div>
          </div>
        {/if}
      </div>
    </div>
  </div>
{/if}

<style>
  .ship-studio {
    display: flex;
    flex-direction: column;
    gap: 8px;
  }
  .identity-bar {
    display: flex;
    flex-wrap: wrap;
    justify-content: space-between;
    align-items: flex-end;
    gap: 8px;
    padding: 8px;
    background: rgba(15, 23, 42, 0.78);
    border: 1px solid rgba(148, 163, 184, 0.24);
    border-radius: 6px;
  }
  .id-fields,
  .metric-chips,
  .field-row,
  .inline-nums,
  .sub-tabs {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 6px;
  }
  .role-badge {
    padding: 3px 8px;
    border-radius: 4px;
    font-size: 11px;
    font-weight: 700;
    background: rgba(245, 158, 11, 0.22);
    color: #fde68a;
  }
  .role-badge.ship {
    background: rgba(14, 165, 233, 0.24);
    color: #7dd3fc;
  }
  .chip {
    background: rgba(30, 41, 59, 0.8);
    border: 1px solid rgba(148, 163, 184, 0.22);
    border-radius: 4px;
    padding: 3px 7px;
    font-size: 12px;
    color: #e2e8f0;
  }
  .chip.accent {
    border-color: rgba(45, 212, 191, 0.45);
    color: #99f6e4;
  }
  .diag-bar {
    display: flex;
    flex-wrap: wrap;
    gap: 6px;
    padding: 6px 8px;
    background: rgba(120, 53, 15, 0.35);
    border: 1px solid rgba(245, 158, 11, 0.45);
    border-radius: 6px;
    font-size: 12px;
  }
  .diag-tag {
    background: rgba(245, 158, 11, 0.2);
    color: #fde68a;
    border-radius: 4px;
    padding: 2px 6px;
    font-size: 11px;
  }
  .diag-tag.err {
    background: rgba(244, 63, 94, 0.25);
    color: #fecdd3;
  }
  .studio-grid {
    display: grid;
    grid-template-columns: minmax(290px, 1fr) minmax(320px, 1.35fr);
    gap: 10px;
    align-items: start;
  }
  .visual-pane,
  .sub-card {
    background: rgba(15, 23, 42, 0.72);
    border: 1px solid rgba(148, 163, 184, 0.22);
    border-radius: 6px;
    padding: 8px;
    display: flex;
    flex-direction: column;
    gap: 8px;
  }
  .editor-col {
    display: flex;
    flex-direction: column;
    gap: 6px;
  }
  .paperdoll-svg,
  .interior-svg {
    width: 100%;
    background: #070d18;
    border-radius: 5px;
    border: 1px solid rgba(56, 189, 248, 0.2);
  }
  .sec-node {
    cursor: pointer;
  }
  .svg-title {
    fill: #f8fafc;
    font-size: 12px;
    font-weight: 700;
  }
  .svg-sub {
    fill: #cbd5e1;
    font-size: 10px;
  }
  .svg-dim {
    fill: #94a3b8;
    font-size: 9px;
  }
  .svg-room-name {
    fill: #f8fafc;
    font-size: 9.5px;
    font-weight: 600;
  }
  .sil-row {
    display: flex;
    gap: 8px;
    justify-content: space-between;
  }
  .sil-card {
    flex: 1;
    background: #070d18;
    border: 1px solid rgba(148, 163, 184, 0.2);
    border-radius: 5px;
    padding: 4px;
    display: flex;
    flex-direction: column;
    align-items: center;
    gap: 2px;
  }
  .sub-tabs button {
    background: rgba(30, 41, 59, 0.9);
    color: #e2e8f0;
    border: 1px solid rgba(148, 163, 184, 0.3);
    border-radius: 4px;
    padding: 4px 8px;
    font-size: 12px;
    cursor: pointer;
  }
  .sub-tabs button.active {
    background: rgba(14, 165, 233, 0.28);
    border-color: #38bdf8;
    color: #f8fafc;
  }
  .facet-grid {
    display: grid;
    grid-template-columns: repeat(auto-fill, minmax(110px, 1fr));
    gap: 6px;
  }
  .field {
    display: flex;
    flex-direction: column;
    gap: 2px;
    font-size: 12px;
    flex: 1;
  }
  .field.compact {
    max-width: 130px;
  }
  .field input,
  .field select,
  .inline-nums input {
    background: #0f172a;
    color: #f8fafc;
    border: 1px solid rgba(148, 163, 184, 0.3);
    border-radius: 4px;
    padding: 4px 6px;
    font-size: 12px;
  }
  .inline-nums input {
    width: 84px;
  }
  .card-head,
  .list-row {
    display: flex;
    justify-content: space-between;
    align-items: center;
    gap: 6px;
    font-size: 12px;
  }
  .list-row {
    padding: 4px 6px;
    background: rgba(30, 41, 59, 0.55);
    border-radius: 4px;
  }
  .perf-box {
    padding: 6px 8px;
    background: rgba(13, 148, 136, 0.16);
    border: 1px solid rgba(45, 212, 191, 0.35);
    border-radius: 5px;
    font-size: 12px;
    color: #ccfbf1;
    display: flex;
    flex-direction: column;
    gap: 3px;
  }
  .primary-btn {
    background: #0284c7;
    color: #f8fafc;
    border: 1px solid #38bdf8;
    border-radius: 4px;
    padding: 4px 10px;
    font-size: 12px;
    cursor: pointer;
  }
  .align-end {
    align-self: flex-end;
  }
  .danger-btn {
    background: rgba(225, 29, 72, 0.22);
    color: #fecdd3;
    border: 1px solid rgba(244, 63, 94, 0.45);
    border-radius: 4px;
    padding: 2px 6px;
    font-size: 11px;
    cursor: pointer;
  }
  .muted {
    color: #94a3b8;
    font-size: 11px;
  }
  .empty-state {
    padding: 16px;
    color: #94a3b8;
    font-size: 13px;
  }
  .duel-kpis {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(120px, 1fr));
    gap: 6px;
  }
  .kpi-box {
    background: rgba(15, 23, 42, 0.75);
    border: 1px solid #334155;
    border-radius: 5px;
    padding: 6px 8px;
    display: flex;
    flex-direction: column;
    gap: 2px;
    font-size: 11px;
  }
  .scatter-svg {
    width: 100%;
    max-height: 190px;
    background: #090d16;
    border: 1px solid #1e293b;
    border-radius: 5px;
    display: block;
  }
  .balance-table-wrap {
    max-height: 190px;
    overflow-y: auto;
    border: 1px solid #1e293b;
    border-radius: 4px;
  }
  .balance-table {
    width: 100%;
    border-collapse: collapse;
    font-size: 11px;
  }
  .balance-table th,
  .balance-table td {
    padding: 3px 6px;
    border-bottom: 1px solid #1e293b;
    text-align: left;
  }
  .balance-table tr.active-row {
    background: rgba(251, 191, 36, 0.14);
    font-weight: 600;
  }
  .anom-cell {
    color: #fda4af;
  }
  .hp-audit-box {
    margin-top: 8px;
    padding: 8px;
    background: rgba(15, 23, 42, 0.85);
    border: 1px solid #334155;
    border-radius: 5px;
    display: flex;
    flex-direction: column;
    gap: 5px;
    font-size: 11px;
  }
  .hp-audit-head {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: 6px;
  }
  .hp-audit-btns {
    display: flex;
    flex-wrap: wrap;
    gap: 5px;
  }
  .hp-fix-btn {
    background: #15803d;
    color: #ffffff;
    border: 1px solid #22c55e;
    border-radius: 4px;
    padding: 2px 7px;
    font-size: 10.5px;
    cursor: pointer;
  }
  .hp-meta {
    color: #94a3b8;
    font-size: 10.5px;
  }
  .hp-findings {
    display: flex;
    flex-direction: column;
    gap: 3px;
  }
  .hp-finding-row {
    color: #fde68a;
    font-size: 10.5px;
  }
  .hp-finding-row.err {
    color: #fca5a5;
  }
  .macro-btns {
    display: flex;
    flex-wrap: wrap;
    gap: 5px;
  }
  .compare-verdict {
    display: flex;
    flex-wrap: wrap;
    justify-content: space-between;
    align-items: center;
    gap: 8px;
    padding: 7px 9px;
    background: rgba(30, 41, 59, 0.72);
    border: 1px solid rgba(148, 163, 184, 0.35);
    border-radius: 5px;
    font-size: 12px;
  }
  .compare-verdict.win-left {
    background: rgba(6, 78, 59, 0.3);
    border-color: rgba(52, 211, 153, 0.55);
  }
  .compare-verdict.win-right {
    background: rgba(120, 53, 15, 0.32);
    border-color: rgba(245, 158, 11, 0.55);
  }
  .compare-table {
    width: 100%;
    border-collapse: collapse;
    font-size: 11.5px;
  }
  .compare-table th,
  .compare-table td {
    padding: 4px 6px;
    border-bottom: 1px solid rgba(148, 163, 184, 0.16);
    text-align: left;
  }
  .compare-bars {
    display: flex;
    flex-direction: column;
    gap: 2px;
    min-width: 90px;
  }
  .bar-track {
    height: 4px;
    background: rgba(15, 23, 42, 0.85);
    border-radius: 2px;
    overflow: hidden;
  }
  .bar-fill.left {
    height: 100%;
    background: #38bdf8;
  }
  .bar-fill.right {
    height: 100%;
    background: #f59e0b;
  }
  .metric-win {
    color: #6ee7b7;
    font-weight: 600;
  }
  .metric-loss {
    color: #fda4af;
  }
  .compare-loadouts {
    display: grid;
    grid-template-columns: 1fr 1fr;
    gap: 8px;
  }
  .loadout-box {
    padding: 6px 8px;
    background: rgba(15, 23, 42, 0.65);
    border: 1px solid rgba(148, 163, 184, 0.22);
    border-radius: 4px;
    font-size: 11.5px;
    display: flex;
    flex-direction: column;
    gap: 3px;
  }
  .matchup-parity-card {
    margin: 8px 0;
    padding: 8px 10px;
    border-radius: 6px;
    background: rgba(16, 185, 129, 0.08);
    border: 1px solid rgba(16, 185, 129, 0.35);
    display: flex;
    flex-direction: column;
    gap: 6px;
  }
  .matchup-parity-card.is-blocked {
    background: rgba(244, 63, 94, 0.08);
    border-color: rgba(244, 63, 94, 0.4);
  }
  .matchup-parity-head {
    display: flex;
    align-items: center;
    gap: 8px;
    flex-wrap: wrap;
  }
  .matchup-summary {
    font-size: 11.5px;
    color: #cbd5e1;
    flex: 1;
  }
  .matchup-bands {
    display: flex;
    gap: 6px;
    flex-wrap: wrap;
  }
  .matchup-findings {
    margin: 0;
    padding-left: 18px;
    font-size: 11px;
    color: #fbbf24;
  }
  .matchup-findings li.is-err {
    color: #fda4af;
  }
</style>
