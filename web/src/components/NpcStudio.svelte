<script lang="ts">
  // Cut CS.1 — NPC Studio (Station Cast, Crew, Passengers, and Lore Pools)
  // (doc 34 §3, D-34-3, D-34-4, D-34-8, D-34-9).
  import { onDestroy } from "svelte";
  import type { JsonValue } from "$lib/proto";
  import type { ContentStudioRpc } from "$lib/content/rpc";
  import type { CatalogData } from "$lib/content/store";
  import type { StagedWorkspaceFile } from "$lib/content/workspace-pr";
  import {
    applyAssistPatchToNpc,
    applyLorePoolToDoc,
    applyNpcModelToDoc,
    CREW_DUTIES,
    type CrewDuty,
    duplicateNpcInDoc,
    extractLorePools,
    extractNpcModels,
    type LorePoolEditorModel,
    nextUniqueEntryId,
    NPC_BOUNDS,
    type NpcEditorModel,
    type NpcRoleFilter,
    relocateNpcToPort,
    removeLorePoolFromDoc,
    removeNpcFromDoc,
    utf8ByteLength,
  } from "$lib/content/npc-editor";
  import {
    buildNpcNetworkGraph,
    computeNpcByteBudgets,
  } from "$lib/content/quest-npc-graph";
  import {
    assembleNpcPromptPreview,
    autoGroundCastPackDialogue,
    createNpcFromRolePreset,
    NPC_ROLE_PRESETS,
    type NpcRolePresetId,
    probeNpcDialogue,
    runCastPackDialogueQa,
    runNpcDialogueBattery,
    syncRecommendedCommands,
  } from "$lib/content/npc-dialogue-sim";
  import {
    DEFAULT_CAST_DAILY_TOKEN_CAP,
    analyzeCastPackReleaseGate,
    analyzeCastTokenAndLoreBudget,
    auditCastPack,
    auditCatalogCastCoverage,
    healCastPackFull,
    healCastPackHygieneAndBudget,
    syncAllPackCommands,
  } from "$lib/content/cast-pack-audit";
  import {
    type CharterPortfolioPackInput,
    analyzeCharterPackReadiness,
    auditCatalogCharterPortfolio,
    healCharterPackFull,
    isCharterPortfolioPackDoc,
    repairCharterContracts,
    seedMissingCharterCoverage,
  } from "$lib/content/charter-contract-audit";

  let {
    documentJson,
    catalog,
    stagedFiles = [],
    rpc,
    relocateNpcs = $bindable<string[]>([]),
    onChange,
    onStatus,
    onError,
  }: {
    documentJson: JsonValue | null;
    catalog: CatalogData;
    stagedFiles?: readonly StagedWorkspaceFile[];
    rpc: ContentStudioRpc | null;
    relocateNpcs?: string[];
    onChange: (nextDoc: JsonValue) => void;
    onStatus: (msg: string) => void;
    onError: (msg: string) => void;
  } = $props();

  let roleFilter = $state<NpcRoleFilter>("all");
  let selectedEntryId = $state<string>("");
  let selectedPresetId = $state<NpcRolePresetId>("storefront_merchant");
  let showRosterGraph = $state<boolean>(true);
  let probeQuery = $state<string>("What schedules or berths do you know?");
  let showAssembledPrompt = $state<boolean>(false);
  let assistBrief = $state<string>(
    "Create a new crew member who specializes in maintenance/repair, based on ceres, heavily experienced",
  );
  let assistingScope = $state<string | null>(null);

  const npcs = $derived<NpcEditorModel[]>(extractNpcModels(documentJson));
  const lorePools = $derived<LorePoolEditorModel[]>(extractLorePools(documentJson));
  const networkGraph = $derived(buildNpcNetworkGraph(npcs, lorePools, catalog));
  const castAudit = $derived(auditCastPack(npcs, lorePools, catalog));
  let castTokenCap = $state<number>(DEFAULT_CAST_DAILY_TOKEN_CAP);
  const castReleaseGate = $derived(
    analyzeCastPackReleaseGate(documentJson, catalog, castTokenCap),
  );
  const catalogCastCoverage = $derived(auditCatalogCastCoverage(catalog));
  const castBudget = $derived(castReleaseGate.budget);
  const charterReadiness = $derived(
    analyzeCharterPackReadiness(documentJson, catalog.ports),
  );
  const charterAudit = $derived(charterReadiness.audit);
  const charterCoverage = $derived(charterReadiness.coverage);
  let charterPortfolioCopyNote = $state<string>("");
  const catalogCharterPortfolio = $derived.by(() => {
    const packs: CharterPortfolioPackInput[] = [];
    let activeManifestId = "";
    if (documentJson && isCharterPortfolioPackDoc(documentJson)) {
      const m = (documentJson as Record<string, unknown>).manifest;
      if (m && typeof m === "object" && !Array.isArray(m)) {
        activeManifestId = String((m as Record<string, unknown>).id ?? "").trim();
      }
      packs.push({ packId: activeManifestId || "active_charter", doc: documentJson });
    }
    let skippedSelf = false;
    for (const sf of stagedFiles) {
      if (!sf.currentDoc) continue;
      if (sf.currentDoc === documentJson) continue;
      if (!skippedSelf && activeManifestId && sf.id === activeManifestId && isCharterPortfolioPackDoc(sf.currentDoc)) {
        skippedSelf = true;
        continue;
      }
      packs.push({ packId: sf.repoPath || sf.id, doc: sf.currentDoc });
    }
    return packs.length > 0 ? auditCatalogCharterPortfolio(packs, catalog.ports) : null;
  });

  async function copyCharterPortfolioMarkdown(): Promise<void> {
    if (!catalogCharterPortfolio) return;
    if (typeof navigator !== "undefined" && navigator.clipboard?.writeText) {
      try {
        await navigator.clipboard.writeText(catalogCharterPortfolio.markdownReport);
        charterPortfolioCopyNote = "Copied Charter Portfolio (.md)";
        return;
      } catch {
        // fall through
      }
    }
    charterPortfolioCopyNote = "Generated Charter Portfolio (.md)";
  }

  const filteredNpcs = $derived<NpcEditorModel[]>(
    npcs.filter((n) => {
      if (roleFilter === "all") return true;
      if (roleFilter === "lore") return false;
      return n.role === roleFilter;
    }),
  );

  const activeNpc = $derived<NpcEditorModel | null>(
    npcs.find((n) => n.entryId === selectedEntryId) ?? npcs[0] ?? null,
  );
  const activeNpcBudgets = $derived(computeNpcByteBudgets(activeNpc));
  const activePromptPreview = $derived(
    activeNpc ? assembleNpcPromptPreview(activeNpc, lorePools) : null,
  );
  const activeProbeResult = $derived(
    activeNpc && probeQuery.trim()
      ? probeNpcDialogue(activeNpc, lorePools, probeQuery)
      : null,
  );
  const activeDialogueBattery = $derived(
    activeNpc ? runNpcDialogueBattery(activeNpc, lorePools) : null,
  );
  const castPackDialogueQa = $derived(
    documentJson ? runCastPackDialogueQa(documentJson) : null,
  );

  function triggerAutoGroundCastDialogue(): void {
    if (!documentJson) return;
    const res = autoGroundCastPackDialogue(documentJson);
    if (res.changed) {
      onChange(res.doc);
    }
    onStatus?.(res.summary);
  }

  const activeLorePool = $derived<LorePoolEditorModel | null>(
    lorePools.find((l) => l.entryId === selectedEntryId) ??
      (roleFilter === "lore" ? (lorePools[0] ?? null) : null),
  );

  const activeCatalogMeta = $derived(
    activeNpc
      ? catalog.npcs.find((c) => c.entry_id === activeNpc.entryId) ?? null
      : null,
  );

  const availableRooms = $derived(
    activeNpc
      ? (catalog.stations.find((s) => s.pack_id === activeNpc.roomPack)?.rooms ?? [])
      : [],
  );

  function commitNpc(updated: NpcEditorModel): void {
    if (!documentJson) return;
    selectedEntryId = updated.entryId;
    onChange(applyNpcModelToDoc(documentJson, updated));
  }

  function commitLorePool(updated: LorePoolEditorModel): void {
    if (!documentJson) return;
    selectedEntryId = updated.entryId;
    onChange(applyLorePoolToDoc(documentJson, updated));
  }

  function addNewNpc(role: "station" | "crew" | "passenger" = "crew"): void {
    const { slug, entryId } = nextUniqueEntryId(documentJson, "npc", "new_npc");
    const model: NpcEditorModel = {
      slug,
      entryId,
      name: "New Corridor Specialist",
      tier: "minor",
      roomPack: "neighborhood.ceres_freeport",
      room: "room.c10_slack_line",
      enabled: true,
      cooldownS: null,
      dailyTokens: null,
      persona: "Practical corridor hand with steady nerves and clean logbooks.",
      background: "Worked Freeport drydocks and Belt hauler maintenance watches.",
      speechStyle: "Clipped, direct, and unhurried.",
      goals: ["Keep the hull sealed and the watch bill square."],
      knows: ["Ceres Freeport berth routines and repair procedures."],
      doesNotKnow: ["Classified fleet cipher keys."],
      fallback: [
        "The log's open on the bench; give me a moment to check the seal.",
        "Ask me again once the watch bell clears.",
      ],
      watch: ["hull", "repair"],
      interfaces:
        role === "crew"
          ? ["hire"]
          : role === "passenger"
            ? ["passenger"]
            : ["npc.lore"],
      commandRefs:
        role === "crew"
          ? ["+crew"]
          : role === "passenger"
            ? ["+passage", "+ship"]
            : [],
      tags: ["corridor_trade", "port_ceres"],
      lore: [],
      role,
      crewTerms:
        role === "crew"
          ? {
              schema: 1,
              npc: entryId,
              port: "ceres_port",
              duties: ["recovery"],
              fee_minor: 50_000,
              daily_wage_minor: 2_500,
            }
          : null,
      passengerTerms:
        role === "passenger"
          ? {
              npc: entryId,
              origin: "ceres_port",
              destination: "stickney_port",
              fare_minor: 45_000,
              deadline_days: 14,
              opening: "Looking for a berth to Stickney Yards before the next shift.",
              settled: "Obliged for the lift, Captain.",
            }
          : null,
    };
    commitNpc(model);
  }

  function addNpcFromPreset(): void {
    if (!documentJson) return;
    const res = createNpcFromRolePreset(
      documentJson,
      selectedPresetId,
      activeNpc?.roomPack,
      activeNpc?.room,
    );
    roleFilter = "all";
    selectedEntryId = res.entryId;
    onChange(res.doc);
    onStatus(`Added ${res.model.name} (${res.entryId}) from preset ${selectedPresetId}.`);
  }

  function addNewLorePool(): void {
    const { slug: tag, entryId } = nextUniqueEntryId(documentJson, "lore", "pool");
    const pool: LorePoolEditorModel = {
      entryId,
      tag,
      entries: [
        {
          tier: "public",
          subject: "Corridor trade",
          fact: "Every Dray on the Ceres-Stickney lane logs its mass at the berth.",
          source: "",
        },
      ],
    };
    roleFilter = "lore";
    commitLorePool(pool);
  }

  function handleDuplicateActiveNpc(): void {
    if (!documentJson || !activeNpc) return;
    const res = duplicateNpcInDoc(documentJson, activeNpc);
    selectedEntryId = res.entryId;
    onChange(res.doc);
    onStatus(`Duplicated ${activeNpc.entryId} as ${res.entryId}.`);
  }

  function handleRemoveActiveNpc(): void {
    if (!documentJson || !activeNpc) return;
    if (activeCatalogMeta?.latched) {
      onError(`Cannot remove latched NPC ${activeNpc.entryId} (D-34-9).`);
      return;
    }
    const codeBoundIds = catalog.npcs.filter((n) => n.code_bound).map((n) => n.entry_id);
    const res = removeNpcFromDoc(documentJson, activeNpc.entryId, codeBoundIds);
    if (!res.removed) {
      onError(res.reason ?? `Could not remove ${activeNpc.entryId}.`);
      return;
    }
    selectedEntryId = "";
    onChange(res.doc);
    onStatus(`Removed NPC ${activeNpc.entryId}.`);
  }

  function handleRemoveActiveLorePool(): void {
    if (!documentJson || !activeLorePool) return;
    const res = removeLorePoolFromDoc(documentJson, activeLorePool.entryId);
    if (!res.removed) return;
    selectedEntryId = "";
    onChange(res.doc);
    onStatus(`Removed lore pool ${activeLorePool.entryId}.`);
  }

  function switchNpcRole(
    npc: NpcEditorModel,
    nextRole: "station" | "crew" | "passenger",
  ): void {
    const next: NpcEditorModel = { ...npc, role: nextRole };
    if (nextRole === "crew") {
      next.crewTerms = next.crewTerms ?? {
        schema: 1,
        npc: next.entryId,
        port: "ceres_port",
        duties: ["recovery"],
        fee_minor: 50_000,
        daily_wage_minor: 2_500,
      };
      if (!next.interfaces.includes("hire")) {
        next.interfaces = [...next.interfaces.filter((i) => i !== "passenger"), "hire"];
      }
      if (!next.commandRefs.includes("+crew")) {
        next.commandRefs = ["+crew"];
      }
    } else if (nextRole === "passenger") {
      next.passengerTerms = next.passengerTerms ?? {
        npc: next.entryId,
        origin: "ceres_port",
        destination: "stickney_port",
        fare_minor: 45_000,
        deadline_days: 14,
        opening: "Looking for passage down the corridor.",
        settled: "Safe berth and fair accounts, Captain.",
      };
      if (!next.interfaces.includes("passenger")) {
        next.interfaces = [...next.interfaces.filter((i) => i !== "hire"), "passenger"];
      }
      if (!next.commandRefs.includes("+passage")) {
        next.commandRefs = ["+passage", "+ship"];
      }
    } else {
      next.interfaces = next.interfaces.filter((i) => i !== "hire" && i !== "passenger");
    }
    commitNpc(next);
  }

  function toggleCrewDuty(npc: NpcEditorModel, duty: CrewDuty): void {
    if (!npc.crewTerms) return;
    const has = npc.crewTerms.duties.includes(duty);
    const nextDuties = has
      ? npc.crewTerms.duties.filter((d) => d !== duty)
      : [...npc.crewTerms.duties, duty];
    if (nextDuties.length === 0) return;
    commitNpc({
      ...npc,
      crewTerms: {
        ...npc.crewTerms,
        duties: nextDuties,
      },
    });
  }

  function toggleChip(list: string[], item: string): string[] {
    return list.includes(item) ? list.filter((x) => x !== item) : [...list, item];
  }

  function toggleRelocateLive(entryId: string, checked: boolean): void {
    if (checked) {
      if (!relocateNpcs.includes(entryId)) {
        relocateNpcs = [...relocateNpcs, entryId];
      }
    } else {
      relocateNpcs = relocateNpcs.filter((id) => id !== entryId);
    }
  }

  let closed = false;
  onDestroy(() => (closed = true));

  /** The pack open here, or null once this tab is closed. */
  function openPackId(): string | null {
    if (closed) return null;
    const doc = documentJson as { manifest?: { id?: unknown } } | null;
    return typeof doc?.manifest?.id === "string" ? doc.manifest.id : "";
  }

  function npcOf(entryId: string | undefined): NpcEditorModel | undefined {
    return closed ? undefined : npcs.find((n) => n.entryId === entryId);
  }

  async function runAssist(scope: string, createNew = false): Promise<void> {
    if (!rpc) return;
    assistingScope = scope;
    const askedPackId = openPackId();
    const askedEntryId = createNew ? undefined : activeNpc?.entryId;
    const res = await rpc.request({
      op: "assist",
      family: "npc",
      scope,
      brief: assistBrief,
      context: (activeNpc ?? {}) as unknown as JsonValue,
    });
    assistingScope = null;
    if (res.status === "error") {
      onError(res.message);
      return;
    }
    if (res.status === "assisted") {
      // The author may have opened another pack or NPC since, and the draft is not about that one.
      const target = npcOf(askedEntryId);
      if (openPackId() !== askedPackId || (askedEntryId !== undefined && !target)) {
        onError(`The ${scope} draft came after ${askedEntryId ?? "its pack"} was closed, so it was dropped. Ask again.`);
        return;
      }
      onStatus(
        `Assisted ${scope} (${res.model}, prompt ${res.prompt_hash.slice(0, 8)}…)`,
      );
      if (!target) {
        const patchObj = res.patch as Record<string, unknown>;
        const slug =
          typeof patchObj.slug === "string"
            ? patchObj.slug
            : `assisted_${npcs.length + 1}`;
        const base: NpcEditorModel = {
          slug,
          entryId: `npc.${slug}`,
          name: slug,
          tier: "minor",
          roomPack: "neighborhood.ceres_freeport",
          room: "room.c10_slack_line",
          enabled: true,
          cooldownS: null,
          dailyTokens: null,
          persona: "",
          background: "",
          speechStyle: "",
          goals: [],
          knows: [],
          doesNotKnow: [],
          fallback: [],
          watch: [],
          interfaces: ["hire"],
          commandRefs: ["+crew"],
          tags: ["corridor_trade"],
          lore: [],
          role: "crew",
          crewTerms: null,
          passengerTerms: null,
        };
        commitNpc(applyAssistPatchToNpc(base, "full", res.patch));
      } else {
        // The author may be on another NPC of this pack by now, and stays there.
        onChange(applyNpcModelToDoc(documentJson!, applyAssistPatchToNpc(target, scope, res.patch)));
      }
    }
  }
</script>

<div class="npc-studio">
  <!-- LLM Co-Authoring Bar (D-34-8) -->
  <div class="assist-bar">
    <input
      type="text"
      class="assist-input"
      placeholder="Describe an NPC (e.g. 'create a new crew member who specializes in maintenance/repair, based on ceres, heavily experienced')…"
      bind:value={assistBrief}
    />
    <button
      type="button"
      class="primary"
      disabled={assistingScope !== null}
      onclick={() => void runAssist("full", true)}
    >
      {assistingScope === "full" ? "Synthesizing…" : "LLM Draft New NPC"}
    </button>
    {#if activeNpc}
      <button
        type="button"
        disabled={assistingScope !== null}
        onclick={() => void runAssist("full", false)}
      >
        Apply Brief to {activeNpc.name}
      </button>
    {/if}
  </div>

  <!-- Filter & Action Bar -->
  <div class="filter-bar">
    <div class="role-pills">
      <button
        type="button"
        class="chip"
        class:active={roleFilter === "all"}
        onclick={() => (roleFilter = "all")}
      >
        All NPCs ({npcs.length})
      </button>
      <button
        type="button"
        class="chip"
        class:active={roleFilter === "station"}
        onclick={() => (roleFilter = "station")}
      >
        Station Cast ({npcs.filter((n) => n.role === "station").length})
      </button>
      <button
        type="button"
        class="chip"
        class:active={roleFilter === "crew"}
        onclick={() => (roleFilter = "crew")}
      >
        Crew ({npcs.filter((n) => n.role === "crew").length})
      </button>
      <button
        type="button"
        class="chip"
        class:active={roleFilter === "passenger"}
        onclick={() => (roleFilter = "passenger")}
      >
        Passengers ({npcs.filter((n) => n.role === "passenger").length})
      </button>
      <button
        type="button"
        class="chip"
        class:active={roleFilter === "lore"}
        onclick={() => (roleFilter = "lore")}
      >
        Lore Pools ({lorePools.length})
      </button>
    </div>
    <div class="add-buttons">
      <button type="button" onclick={() => (showRosterGraph = !showRosterGraph)}>
        {showRosterGraph ? "Hide Roster Network" : "Show Roster Network"}
      </button>
      <select
        class="preset-select"
        aria-label="Character role archetype preset"
        bind:value={selectedPresetId}
      >
        {#each NPC_ROLE_PRESETS as preset (preset.id)}
          <option value={preset.id}>{preset.label}</option>
        {/each}
      </select>
      <button type="button" onclick={addNpcFromPreset}>Add From Preset</button>
      <button type="button" onclick={() => addNewNpc("crew")}>+ New Crew</button>
      <button type="button" onclick={() => addNewNpc("passenger")}>+ New Passenger</button>
      <button type="button" onclick={() => addNewNpc("station")}>+ New Station NPC</button>
      <button type="button" onclick={addNewLorePool}>+ New Lore Pool</button>
    </div>
  </div>

  {#if npcs.length > 0 || lorePools.length > 0}
    <div class="cast-audit-box" aria-label="Cast pack audit and lore coverage">
      <div class="cast-audit-head">
        <strong>
          Cast Pack Health: {castAudit.packScore}% ({castAudit.errorCount} error{castAudit.errorCount === 1 ? "" : "s"}, {castAudit.warningCount} warning{castAudit.warningCount === 1 ? "" : "s"})
        </strong>
        <span class="cast-audit-meta">
          Tiers: {castAudit.tierCounts.major} major · {castAudit.tierCounts.minor} minor · {castAudit.tierCounts.extra} extra · ~{castAudit.totalDailyTokens} tok/day
        </span>
        {#if castAudit.driftedCommandCount > 0 && documentJson}
          <button
            type="button"
            class="sync-cmd-btn"
            onclick={() => {
              if (!documentJson) return;
              const { updated, updatedNpcCount, addedCommandCount } = syncAllPackCommands(
                documentJson,
                npcs,
              );
              if (updatedNpcCount > 0) {
                onChange(updated);
                onStatus(
                  `Synced ${addedCommandCount} command ref(s) across ${updatedNpcCount} cast member(s).`,
                );
              }
            }}
          >
            Sync All Pack Commands ({castAudit.driftedCommandCount})
          </button>
        {/if}
      </div>

      <div class="cast-audit-head" data-testid="cast-release-gate-bar">
        <strong>
          Cast Release Gate: Grade {castReleaseGate.grade} ({castReleaseGate.readinessScore}% · {castReleaseGate.readyForRelease ? "Ready" : "Blocked"})
        </strong>
        <span class="cast-audit-meta">
          {#each castReleaseGate.pillars as pillar (pillar.id)}
            {pillar.label}: {pillar.score}%{" · "}
          {/each}
          {castReleaseGate.errorCount}e/{castReleaseGate.warningCount}w
        </span>
        {#if castReleaseGate.autoFixableCount > 0 && documentJson}
          <button
            type="button"
            class="sync-cmd-btn"
            data-testid="cast-release-gate-heal-btn"
            onclick={() => {
              if (!documentJson) return;
              const res = healCastPackFull(documentJson, catalog, castTokenCap);
              if (res.changed) {
                onChange(res.doc);
                onStatus(res.summary);
              }
            }}
          >
            Heal Cast Pack ({castReleaseGate.autoFixableCount})
          </button>
        {/if}
      </div>

      <div class="cast-audit-head" data-testid="cast-ops-budget-bar">
        <strong>
          Ops Readiness: Grade {castBudget.opsReadinessGrade} ({castBudget.opsReadinessScore}%) · Tokens {castBudget.totalDailyTokens.toLocaleString()}/{castBudget.dailyTokenCap.toLocaleString()} ({castBudget.budgetUtilizationPct}%) · Fallbacks {castBudget.fallbackCoveragePct}% · Lore {castBudget.loreCoveragePct}%
        </strong>
        {#if castBudget.needsHealing && documentJson}
          <button
            type="button"
            class="sync-cmd-btn"
            data-testid="cast-heal-hygiene-btn"
            onclick={() => {
              if (!documentJson) return;
              const res = healCastPackHygieneAndBudget(
                documentJson,
                npcs,
                lorePools,
                catalog,
                castTokenCap,
              );
              if (res.healed) {
                onChange(res.doc);
                onStatus(
                  `Healed cast hygiene & budget (cmds ${res.commandsFixed}, fallbacks +${res.fallbacksAdded}, lore +${res.orphanPoolsBound}/-${res.danglingTagsPruned}, budgets scaled ${res.tokenBudgetsScaled}).`,
                );
              }
            }}
          >
            Auto-Heal Cast Hygiene &amp; Budget
          </button>
        {/if}
      </div>

      {#if catalogCastCoverage.totalStations > 0 || catalogCastCoverage.totalNpcs > 0}
        <div class="cast-audit-head" data-testid="catalog-cast-coverage-bar">
          <strong>
            Catalog Cast Coverage: Grade {catalogCastCoverage.grade} ({catalogCastCoverage.coverageScore}%)
          </strong>
          <span class="cast-audit-meta">
            {catalogCastCoverage.staffedStationCount}/{catalogCastCoverage.totalStations} stations staffed ·
            {catalogCastCoverage.stationRoleNpcs} station / {catalogCastCoverage.crewNpcs} crew / {catalogCastCoverage.passengerNpcs} pax
            {#if catalogCastCoverage.unstaffedPortHubCount > 0}
              · {catalogCastCoverage.unstaffedPortHubCount} unstaffed port(s)
            {/if}
            · {catalogCastCoverage.errorCount}e/{catalogCastCoverage.warningCount}w
          </span>
        </div>
      {/if}

      {#if castAudit.loreCoverage.length > 0}
        <div class="lore-matrix">
          {#each castAudit.loreCoverage as row (row.entryId)}
            <button
              type="button"
              class="lore-cov-pill"
              class:orphan={row.orphan}
              onclick={() => {
                roleFilter = "lore";
                selectedEntryId = row.entryId;
              }}
            >
              #{row.tag}: {row.factCount} fact(s) · {row.subscribers.length} cast
            </button>
          {/each}
        </div>
      {/if}

      {#if castAudit.findings.length > 0}
        <div class="cast-findings-list">
          {#each castAudit.findings.slice(0, 8) as finding, fIdx (fIdx)}
            <button
              type="button"
              class="cast-finding-row"
              class:err={finding.severity === "error"}
              onclick={() => {
                roleFilter = finding.targetKind === "lore" ? "lore" : "all";
                selectedEntryId = finding.entryId;
              }}
            >
              [{finding.code}] {finding.message}
            </button>
          {/each}
        </div>
      {/if}
    </div>
  {/if}

  {#if charterAudit.crewCount > 0 || charterAudit.passengerCount > 0}
    <div class="cast-audit-box" data-testid="charter-contract-audit">
      <div class="cast-audit-head">
        <strong>
          Crew &amp; Passenger Contracts: {charterAudit.contractScore}% ({charterAudit.crewCount} crew · {charterAudit.passengerCount} passenger{charterAudit.passengerCount === 1 ? "" : "s"})
        </strong>
        <span class="cast-audit-meta">
          Duties: {charterAudit.dutyCounts.mining ?? 0} mining · {charterAudit.dutyCounts.combat ?? 0} combat · {charterAudit.dutyCounts.recovery ?? 0} recovery
          {#if charterAudit.passengerCount > 0}
            · Passenger Funding: {charterAudit.totalPassengerFundingCr.toLocaleString()} cr
          {/if}
        </span>
        {#if documentJson && charterAudit.findings.length > 0}
          <button
            type="button"
            class="sync-cmd-btn"
            onclick={() => {
              if (!documentJson) return;
              const { doc: fixed, fixedCount } = repairCharterContracts(documentJson);
              if (fixedCount > 0) {
                onChange(fixed);
                onStatus(`Repaired ${fixedCount} crew/passenger contract issue(s).`);
              }
            }}
          >
            Repair Charter Contracts
          </button>
        {/if}
        {#if documentJson && ((charterCoverage.crewCount > 0 && charterCoverage.missingDuties.length > 0) || charterCoverage.outboundOnlyRoutes.length > 0)}
          <button
            type="button"
            class="sync-cmd-btn"
            onclick={() => {
              if (!documentJson) return;
              const res = seedMissingCharterCoverage(documentJson, {
                defaultPort: catalog.ports[0]?.id ?? "ceres",
              });
              if (res.totalSeeded > 0) {
                onChange(res.doc);
                onStatus(
                  `Seeded ${res.seededCrewDuties.length} crew duty(ies) and ${res.seededReturnRoutes.length} return charter(s).`,
                );
              }
            }}
          >
            Seed Missing Duties &amp; Returns
          </button>
        {/if}
      </div>
      <div class="cast-audit-meta" data-testid="charter-readiness-bar">
        Charter Readiness: <strong>Grade {charterReadiness.grade} ({charterReadiness.readinessScore}%)</strong> ·
        {charterReadiness.totalErrors} err / {charterReadiness.totalWarnings} warn ·
        {charterReadiness.nextPriorityAction}
        {#if documentJson && charterReadiness.autoFixableCount > 0}
          <button
            type="button"
            class="sync-cmd-btn"
            data-testid="charter-heal-full-btn"
            onclick={() => {
              if (!documentJson) return;
              const res = healCharterPackFull(documentJson, catalog.ports);
              if (res.changed) {
                onChange(res.doc);
                onStatus(
                  `Healed charter pack (${res.totalActions} action(s): Grade ${res.beforeGrade} ${res.beforeScore}% -> Grade ${res.afterGrade} ${res.afterScore}%).`,
                );
              }
            }}
          >
            Heal Charter Pack ({charterReadiness.autoFixableCount})
          </button>
        {/if}
      </div>
      <div class="cast-audit-meta" data-testid="charter-coverage-yield">
        Readiness: <strong>{charterCoverage.charterReadinessScore}% (Grade {charterCoverage.readinessGrade})</strong> ·
        Duty Coverage {charterCoverage.coveredDutyCount}/4 ({charterCoverage.dutyCoveragePct}%)
        {#if charterCoverage.missingDuties.length > 0 && charterCoverage.crewCount > 0}
          · Missing: {charterCoverage.missingDuties.join(", ")}
        {/if}
        {#if charterCoverage.passengerCount > 0}
          · Return Symmetry {charterCoverage.returnCoveragePct}% · Avg Fare {charterCoverage.avgOpeningFareCr}–{charterCoverage.avgMaxFareCr} cr (+{charterCoverage.avgHeadroomPct}% headroom)
        {/if}
      </div>
      {#if catalogCharterPortfolio && catalogCharterPortfolio.totalCharterPacks > 0}
        <div class="cast-audit-meta" data-testid="catalog-charter-portfolio-bar">
          Charter Portfolio Matrix:
          <strong>Grade {catalogCharterPortfolio.grade} ({catalogCharterPortfolio.portfolioScore}%)</strong> ·
          {catalogCharterPortfolio.readyPackCount}/{catalogCharterPortfolio.totalCharterPacks} packs ·
          {catalogCharterPortfolio.activeCrewCount} crew ({catalogCharterPortfolio.coveredDuties.length}/4 duties) ·
          {catalogCharterPortfolio.activePassengerCount} passengers ({catalogCharterPortfolio.returnSymmetryPct}% return, {catalogCharterPortfolio.totalActiveFundingCr} cr)
          <button
            type="button"
            class="sync-cmd-btn"
            data-testid="copy-charter-portfolio-md-btn"
            onclick={copyCharterPortfolioMarkdown}
          >
            Copy Charter Portfolio (.md)
          </button>
          {#if charterPortfolioCopyNote}
            <span data-testid="charter-portfolio-copy-note">{charterPortfolioCopyNote}</span>
          {/if}
        </div>
      {/if}
      {#if charterReadiness.findings.length > 0}
        <div class="cast-findings-list">
          {#each charterReadiness.findings as f, idx (`${f.code}-${f.entryId}-${idx}`)}
            <div class="cast-finding-row" class:err={f.severity === "error"}>
              [{f.code}] {f.message}
            </div>
          {/each}
        </div>
      {/if}
    </div>
  {/if}

  {#if showRosterGraph && npcs.length > 0}
    <div class="network-box">
      <div class="section-head">
        <strong>Station Roster &amp; Shared Lore-Pool Network ({npcs.length} NPCs · {networkGraph.edges.length} links)</strong>
        {#if networkGraph.warnings.length > 0}
          <span class="warn-badge">{networkGraph.warnings.length} unresolved room(s)</span>
        {/if}
      </div>
      <div class="network-scroll">
        <svg
          class="network-svg"
          width={networkGraph.width}
          height={networkGraph.height}
          viewBox={`0 0 ${networkGraph.width} ${networkGraph.height}`}
          role="img"
          aria-label="Station roster and lore-pool network"
        >
          {#each networkGraph.edges as edge (edge.id)}
            <line
              x1={edge.x1}
              y1={edge.y1}
              x2={edge.x2}
              y2={edge.y2}
              stroke={edge.kind === "room" ? "#388bfd" : "#a371f7"}
              stroke-opacity="0.6"
              stroke-width="1.5"
            />
          {/each}

          {#each networkGraph.nodes as node (node.id)}
            {@const isSelected = node.kind === "npc" && activeNpc?.entryId === node.id}
            <g
              class:clickable={node.kind === "npc"}
              role="button"
              tabindex={node.kind === "npc" ? 0 : -1}
              onclick={() => {
                if (node.kind === "npc") {
                  roleFilter = "all";
                  selectedEntryId = node.id;
                }
              }}
              onkeydown={(e) => {
                if (node.kind === "npc" && (e.key === "Enter" || e.key === " ")) {
                  e.preventDefault();
                  roleFilter = "all";
                  selectedEntryId = node.id;
                }
              }}
            >
              <rect
                x={node.x}
                y={node.y}
                width={node.width}
                height={node.height}
                rx="5"
                fill={isSelected
                  ? "#1c2d42"
                  : node.kind === "room"
                    ? "#0d1522"
                    : node.kind === "lore"
                      ? "#1a1326"
                      : "#0d1117"}
                stroke={node.roomMissing
                  ? "#f85149"
                  : isSelected
                    ? "#79c0ff"
                    : node.codeBound
                      ? "#d29922"
                      : node.kind === "lore"
                        ? "#8957e5"
                        : "#30363d"}
                stroke-width={isSelected ? "2" : "1.2"}
              />
              <text x={node.x + 8} y={node.y + 15} fill="#e6edf3" font-size="10.5" font-weight="600">
                {node.label.length > 21 ? `${node.label.slice(0, 20)}…` : node.label}
              </text>
              <text x={node.x + 8} y={node.y + 29} fill="#8b949e" font-size="9">
                {node.sublabel}{node.codeBound ? " · code-bound" : ""}
              </text>
            </g>
          {/each}
        </svg>
      </div>
    </div>
  {/if}

  <div class="npc-workspace">
    <!-- Left Card Grid -->
    <div class="card-grid">
      {#if roleFilter === "lore"}
        {#each lorePools as pool (pool.entryId)}
          <button
            type="button"
            class="npc-card"
            class:selected={activeLorePool?.entryId === pool.entryId}
            onclick={() => (selectedEntryId = pool.entryId)}
          >
            <div class="card-top">
              <strong>#{pool.tag}</strong>
              <span class="tag-pill">lore ({pool.entries.length})</span>
            </div>
            <div class="card-sub">
              <code>{pool.entryId}</code>
            </div>
          </button>
        {/each}
      {:else}
        {#each filteredNpcs as npc (npc.entryId)}
          {@const meta = catalog.npcs.find((c) => c.entry_id === npc.entryId)}
          <button
            type="button"
            class="npc-card"
            class:selected={activeNpc?.entryId === npc.entryId}
            onclick={() => (selectedEntryId = npc.entryId)}
          >
            <div class="card-top">
              <strong>{npc.name}</strong>
              <span class="tier-badge {npc.tier}">{npc.tier}</span>
            </div>
            <div class="card-sub">
              <code>{npc.entryId}</code> · <span>{npc.room}</span>
            </div>
            <div class="card-badges">
              <span class="role-badge">{npc.role}</span>
              {#if !npc.enabled}
                <span class="warn-badge" title="Principal NPC — never wakes on LLM stimulus">
                  PRINCIPAL (OFF)
                </span>
              {/if}
              {#if meta?.code_bound}
                <span
                  class="code-bound-badge"
                  title={`Code-bound: ${meta.code_bindings.join("; ")}`}
                >
                  CODE-BOUND
                </span>
              {/if}
              {#if meta?.latched}
                <span class="latched-badge" title="Latched on live world (slug locked)">
                  LATCHED
                </span>
              {/if}
            </div>
          </button>
        {/each}
      {/if}
    </div>

    <!-- Right Inspector -->
    <div class="inspector-pane">
      {#if roleFilter === "lore" && activeLorePool}
        <div class="section-head">
          <h4>Shared Lore Pool: <code>{activeLorePool.entryId}</code></h4>
          <button type="button" class="small-btn" onclick={handleRemoveActiveLorePool}>
            Remove Lore Pool
          </button>
        </div>
        <label class="field-label">
          <span>Pool Tag</span>
          <input
            type="text"
            value={activeLorePool.tag}
            oninput={(e) =>
              commitLorePool({
                ...activeLorePool,
                tag: (e.currentTarget as HTMLInputElement).value,
              })}
          />
        </label>
        <div class="list-section">
          <div class="section-head">
            <span>Lore Facts ({activeLorePool.entries.length})</span>
            <button
              type="button"
              onclick={() =>
                commitLorePool({
                  ...activeLorePool,
                  entries: [
                    ...activeLorePool.entries,
                    { tier: "public", subject: "", fact: "", source: "" },
                  ],
                })}
            >
              + Add Fact
            </button>
          </div>
          {#each activeLorePool.entries as item, idx (idx)}
            <div class="lore-row">
              <select
                value={item.tier}
                onchange={(e) => {
                  const next = [...activeLorePool.entries];
                  next[idx] = {
                    ...item,
                    tier: (e.currentTarget as HTMLSelectElement).value as
                      | "public"
                      | "guarded"
                      | "secret",
                  };
                  commitLorePool({ ...activeLorePool, entries: next });
                }}
              >
                <option value="public">public</option>
                <option value="guarded">guarded</option>
                <option value="secret">secret</option>
              </select>
              <input
                type="text"
                placeholder="Subject…"
                value={item.subject}
                oninput={(e) => {
                  const next = [...activeLorePool.entries];
                  next[idx] = {
                    ...item,
                    subject: (e.currentTarget as HTMLInputElement).value,
                  };
                  commitLorePool({ ...activeLorePool, entries: next });
                }}
              />
              <input
                type="text"
                placeholder="Fact…"
                value={item.fact}
                oninput={(e) => {
                  const next = [...activeLorePool.entries];
                  next[idx] = {
                    ...item,
                    fact: (e.currentTarget as HTMLInputElement).value,
                  };
                  commitLorePool({ ...activeLorePool, entries: next });
                }}
              />
            </div>
          {/each}
        </div>
      {:else if activeNpc}
        <div class="inspector-head">
          <div class="section-head">
            <h4>{activeNpc.name} (<code>{activeNpc.entryId}</code>)</h4>
            <div class="head-actions">
              <button type="button" class="small-btn" onclick={handleDuplicateActiveNpc}>
                Duplicate NPC
              </button>
              <button
                type="button"
                class="small-btn"
                disabled={Boolean(activeCatalogMeta?.code_bound || activeCatalogMeta?.latched)}
                title={activeCatalogMeta?.code_bound
                  ? "Code-bound NPC cannot be removed (D-34-9)"
                  : activeCatalogMeta?.latched
                    ? "Latched live-world NPC cannot be removed (D-34-9)"
                    : "Remove NPC and companion contract entry"}
                onclick={handleRemoveActiveNpc}
              >
                Remove NPC
              </button>
            </div>
          </div>
          {#if activeCatalogMeta?.code_bound}
            <div class="guardrail-alert">
              <strong>Code-Bound Entry (D-34-9):</strong> Referenced by
              <code>{activeCatalogMeta.code_bindings.join(", ")}</code>. Entry ID cannot be renamed or retired.
            </div>
          {/if}
        </div>

        <div class="budget-grid" aria-label="Character profile byte budget gauges">
          {#each activeNpcBudgets as b (b.label)}
            <div class="budget-item">
              <div class="budget-top">
                <span>{b.label}</span>
                <span class:over-budget={b.over}>{b.bytes} / {b.maxBytes} B</span>
              </div>
              <div class="budget-track">
                <div
                  class="budget-fill"
                  class:over-fill={b.over}
                  style={`width: ${b.pct}%`}
                ></div>
              </div>
            </div>
          {/each}
        </div>

        <div class="field-grid">
          <label class="field-label">
            <span>Display Name (≤ {NPC_BOUNDS.maxNameBytes} B, no `/=;` )</span>
            <input
              type="text"
              value={activeNpc.name}
              oninput={(e) =>
                commitNpc({
                  ...activeNpc,
                  name: (e.currentTarget as HTMLInputElement).value,
                })}
            />
          </label>

          <label class="field-label">
            <span>Tier</span>
            <select
              value={activeNpc.tier}
              onchange={(e) =>
                commitNpc({
                  ...activeNpc,
                  tier: (e.currentTarget as HTMLSelectElement).value as
                    | "major"
                    | "minor"
                    | "extra",
                })}
            >
              <option value="major">major (30s cooldown / 24k tokens)</option>
              <option value="minor">minor (120s cooldown / 8k tokens)</option>
              <option value="extra">extra (300s cooldown / 2k tokens)</option>
            </select>
          </label>

          <label class="field-label">
            <span>Role Pairing</span>
            <select
              value={activeNpc.role}
              disabled={Boolean(activeCatalogMeta?.latched)}
              onchange={(e) =>
                switchNpcRole(
                  activeNpc,
                  (e.currentTarget as HTMLSelectElement).value as
                    | "station"
                    | "crew"
                    | "passenger",
                )}
            >
              <option value="station">Station Cast (npc only)</option>
              <option value="crew">Crew for Hire (npc + crew_for_hire, schema 1)</option>
              <option value="passenger">Passenger (npc + passenger)</option>
            </select>
          </label>

          <label class="checkbox-field">
            <input
              type="checkbox"
              checked={activeNpc.enabled}
              onchange={(e) =>
                commitNpc({
                  ...activeNpc,
                  enabled: (e.currentTarget as HTMLInputElement).checked,
                })}
            />
            <span>Agent Enabled (uncheck for non-waking Principals)</span>
          </label>
        </div>

        <!-- 11-Port Relocation Cascade & Room Selector (D-34-9) -->
        <div class="location-box">
          <div class="field-grid">
            <label class="field-label">
              <span>Quick Move to Corridor Port (11 Ports)</span>
              <select
                value={
                  catalog.ports.find((p) => p.area === activeNpc.roomPack)?.id ?? ""
                }
                onchange={(e) =>
                  commitNpc(
                    relocateNpcToPort(
                      activeNpc,
                      (e.currentTarget as HTMLSelectElement).value,
                      catalog,
                    ),
                  )}
              >
                {#each catalog.ports as port (port.id)}
                  <option value={port.id}>{port.venue} ({port.id} → {port.area})</option>
                {/each}
              </select>
            </label>

            <label class="field-label">
              <span>Authored Room (<code>{activeNpc.roomPack}</code>)</span>
              <select
                value={activeNpc.room}
                onchange={(e) =>
                  commitNpc({
                    ...activeNpc,
                    room: (e.currentTarget as HTMLSelectElement).value,
                  })}
              >
                {#if availableRooms.length === 0}
                  <option value={activeNpc.room}>{activeNpc.room}</option>
                {:else}
                  {#each availableRooms as room (room.id)}
                    <option value={room.id}>{room.id} — {room.name}</option>
                  {/each}
                {/if}
              </select>
            </label>
          </div>
          <label class="checkbox-field">
            <input
              type="checkbox"
              checked={relocateNpcs.includes(activeNpc.entryId)}
              onchange={(e) =>
                toggleRelocateLive(
                  activeNpc.entryId,
                  (e.currentTarget as HTMLInputElement).checked,
                )}
            />
            <span>
              Also relocate live NPC object in running world on Publish (D-34-9:
              <code>NpcApplier::update</code> preserves live location unless checked)
            </span>
          </label>
        </div>

        <!-- Crew Terms (D-34-4: schema 1, fixed duties enum) -->
        {#if activeNpc.role === "crew" && activeNpc.crewTerms}
          {@const terms = activeNpc.crewTerms}
          <div class="terms-box">
            <h5>Crew Hire Terms (<code>crew_for_hire.{activeNpc.slug}</code>, schema: 1)</h5>
            <div class="duty-row">
              <span>Duties (D-34-4 fixed enum):</span>
              {#each CREW_DUTIES as duty (duty)}
                <label class="checkbox-field">
                  <input
                    type="checkbox"
                    checked={terms.duties.includes(duty)}
                    onchange={() => toggleCrewDuty(activeNpc, duty)}
                  />
                  <code>{duty}</code>
                </label>
              {/each}
            </div>
            <div class="field-grid">
              <label class="field-label">
                <span>Sign-On Fee Minor ({(terms.fee_minor / 100).toFixed(0)} cr)</span>
                <input
                  type="number"
                  min="1"
                  max="1000000000"
                  value={terms.fee_minor}
                  oninput={(e) =>
                    commitNpc({
                      ...activeNpc,
                      crewTerms: {
                        ...terms,
                        fee_minor: Number((e.currentTarget as HTMLInputElement).value) || 1,
                      },
                    })}
                />
              </label>
              <label class="field-label">
                <span>Daily Wage Minor ({(terms.daily_wage_minor / 100).toFixed(0)} cr/day)</span>
                <input
                  type="number"
                  min="1"
                  max="100000000"
                  value={terms.daily_wage_minor}
                  oninput={(e) =>
                    commitNpc({
                      ...activeNpc,
                      crewTerms: {
                        ...terms,
                        daily_wage_minor:
                          Number((e.currentTarget as HTMLInputElement).value) || 1,
                      },
                    })}
                />
              </label>
            </div>
          </div>
        {/if}

        <!-- Passenger Terms -->
        {#if activeNpc.role === "passenger" && activeNpc.passengerTerms}
          {@const pterms = activeNpc.passengerTerms}
          <div class="terms-box">
            <h5>Passenger Terms (<code>passenger.{activeNpc.slug}</code>)</h5>
            <div class="field-grid">
              <label class="field-label">
                <span>Origin Port</span>
                <select
                  value={pterms.origin}
                  onchange={(e) =>
                    commitNpc({
                      ...activeNpc,
                      passengerTerms: {
                        ...pterms,
                        origin: (e.currentTarget as HTMLSelectElement).value,
                      },
                    })}
                >
                  {#each catalog.ports as port (port.id)}
                    <option value={port.id}>{port.venue} ({port.id})</option>
                  {/each}
                </select>
              </label>
              <label class="field-label">
                <span>Destination Port (≠ Origin)</span>
                <select
                  value={pterms.destination}
                  onchange={(e) =>
                    commitNpc({
                      ...activeNpc,
                      passengerTerms: {
                        ...pterms,
                        destination: (e.currentTarget as HTMLSelectElement).value,
                      },
                    })}
                >
                  {#each catalog.ports as port (port.id)}
                    <option value={port.id}>{port.venue} ({port.id})</option>
                  {/each}
                </select>
              </label>
              <label class="field-label">
                <span>Fare Minor ({(pterms.fare_minor / 100).toFixed(0)} cr)</span>
                <input
                  type="number"
                  min="1"
                  value={pterms.fare_minor}
                  oninput={(e) =>
                    commitNpc({
                      ...activeNpc,
                      passengerTerms: {
                        ...pterms,
                        fare_minor:
                          Number((e.currentTarget as HTMLInputElement).value) || 1,
                      },
                    })}
                />
              </label>
              <label class="field-label">
                <span>Deadline Days (1–365)</span>
                <input
                  type="number"
                  min="1"
                  max="365"
                  value={pterms.deadline_days}
                  oninput={(e) =>
                    commitNpc({
                      ...activeNpc,
                      passengerTerms: {
                        ...pterms,
                        deadline_days:
                          Number((e.currentTarget as HTMLInputElement).value) || 14,
                      },
                    })}
                />
              </label>
            </div>
          </div>
        {/if}

        <!-- Profile Prose Fields with Live Byte Counters & Per-Field Regenerate -->
        <div class="prose-section">
          <div class="section-head">
            <span>
              Persona ({utf8ByteLength(activeNpc.persona)} / {NPC_BOUNDS.maxPersonaBytes} B)
            </span>
            <button
              type="button"
              class="small-btn"
              onclick={() => void runAssist("persona")}
            >
              Regenerate Persona
            </button>
          </div>
          <textarea
            rows="3"
            value={activeNpc.persona}
            oninput={(e) =>
              commitNpc({
                ...activeNpc,
                persona: (e.currentTarget as HTMLTextAreaElement).value,
              })}
          ></textarea>

          <div class="section-head">
            <span>
              Background ({utf8ByteLength(activeNpc.background)} / {NPC_BOUNDS.maxBackgroundBytes} B)
            </span>
            <button
              type="button"
              class="small-btn"
              onclick={() => void runAssist("background")}
            >
              Regenerate Background
            </button>
          </div>
          <textarea
            rows="3"
            value={activeNpc.background}
            oninput={(e) =>
              commitNpc({
                ...activeNpc,
                background: (e.currentTarget as HTMLTextAreaElement).value,
              })}
          ></textarea>

          <div class="section-head">
            <span>
              Speech Style ({utf8ByteLength(activeNpc.speechStyle)} / {NPC_BOUNDS.maxSpeechBytes} B)
            </span>
            <button
              type="button"
              class="small-btn"
              onclick={() => void runAssist("speech_style")}
            >
              Regenerate Speech
            </button>
          </div>
          <textarea
            rows="2"
            value={activeNpc.speechStyle}
            oninput={(e) =>
              commitNpc({
                ...activeNpc,
                speechStyle: (e.currentTarget as HTMLTextAreaElement).value,
              })}
          ></textarea>

          <div class="section-head">
            <span>
              Goals ({activeNpc.goals.length} / {NPC_BOUNDS.maxListItems}, one per line)
            </span>
            <button
              type="button"
              class="small-btn"
              onclick={() => void runAssist("goals")}
            >
              Regenerate Goals
            </button>
          </div>
          <textarea
            rows="3"
            value={activeNpc.goals.join("\n")}
            oninput={(e) =>
              commitNpc({
                ...activeNpc,
                goals: (e.currentTarget as HTMLTextAreaElement).value
                  .split("\n")
                  .map((s) => s.trim())
                  .filter(Boolean),
              })}
          ></textarea>

          <div class="section-head">
            <span>
              Knows ({activeNpc.knows.length} / {NPC_BOUNDS.maxListItems}, one per line)
            </span>
            <button
              type="button"
              class="small-btn"
              onclick={() => void runAssist("knows")}
            >
              Regenerate Knows
            </button>
          </div>
          <textarea
            rows="3"
            value={activeNpc.knows.join("\n")}
            oninput={(e) =>
              commitNpc({
                ...activeNpc,
                knows: (e.currentTarget as HTMLTextAreaElement).value
                  .split("\n")
                  .map((s) => s.trim())
                  .filter(Boolean),
              })}
          ></textarea>

          <div class="section-head">
            <span>
              Fallback Lines ({activeNpc.fallback.length} / {NPC_BOUNDS.maxFallbackItems}, one per line)
            </span>
            <button
              type="button"
              class="small-btn"
              onclick={() => void runAssist("fallback")}
            >
              Regenerate Fallback
            </button>
          </div>
          <textarea
            rows="3"
            value={activeNpc.fallback.join("\n")}
            oninput={(e) =>
              commitNpc({
                ...activeNpc,
                fallback: (e.currentTarget as HTMLTextAreaElement).value
                  .split("\n")
                  .map((s) => s.trim())
                  .filter(Boolean),
              })}
          ></textarea>
        </div>

        <!-- Registered Interfaces, Command Refs, and Lore Pool Tags -->
        <div class="chip-section">
          <span>Interfaces:</span>
          {#each catalog.interfaces as iface (iface)}
            <button
              type="button"
              class="chip"
              class:active={activeNpc.interfaces.includes(iface)}
              onclick={() =>
                commitNpc({
                  ...activeNpc,
                  interfaces: toggleChip(activeNpc.interfaces, iface),
                })}
            >
              {iface}
            </button>
          {/each}
        </div>

        <div class="chip-section">
          <span>Command Guidance Refs:</span>
          {#each catalog.command_refs as cmd (cmd)}
            <button
              type="button"
              class="chip"
              class:active={activeNpc.commandRefs.includes(cmd)}
              onclick={() =>
                commitNpc({
                  ...activeNpc,
                  commandRefs: toggleChip(activeNpc.commandRefs, cmd),
                })}
            >
              {cmd}
            </button>
          {/each}
        </div>

        {#if activePromptPreview}
          <div class="sim-box" aria-label="Character dialogue prompt and probe simulator">
            <div class="sim-head">
              <strong>
                Prompt &amp; Dialogue Simulator (~{activePromptPreview.estimatedTokens} / {activePromptPreview.tierTokenCap} tokens · {activePromptPreview.attachedLoreCount} lore lines)
              </strong>
              <div class="sim-actions">
                {#if activePromptPreview.missingCommands.length > 0}
                  <button
                    type="button"
                    class="small-btn"
                    onclick={() =>
                      commitNpc({
                        ...activeNpc,
                        commandRefs: syncRecommendedCommands(activeNpc),
                      })}
                  >
                    Sync Commands ({activePromptPreview.missingCommands.join(", ")})
                  </button>
                {/if}
                <button
                  type="button"
                  class="small-btn"
                  onclick={() => (showAssembledPrompt = !showAssembledPrompt)}
                >
                  {showAssembledPrompt ? "Hide Prompt" : "Inspect System Prompt"}
                </button>
              </div>
            </div>
            {#if activePromptPreview.warnings.length > 0}
              <div class="sim-warns">
                {#each activePromptPreview.warnings as w, idx (idx)}
                  <span class="over-budget">{w}</span>
                {/each}
              </div>
            {/if}
            <div class="probe-row">
              <input
                type="text"
                class="assist-input"
                aria-label="Dialogue probe question"
                placeholder="Type a player question to probe knows, lore, guardrails, and fallback..."
                bind:value={probeQuery}
              />
            </div>
            {#if activeProbeResult}
              <div class="probe-out">
                <span class="probe-badge">{activeProbeResult.verdict}</span>
                <span>{activeProbeResult.simulatedReply}</span>
              </div>
            {/if}
            {#if castPackDialogueQa && castPackDialogueQa.npcCount > 0}
              <div class="battery-box" data-testid="cast-pack-dialogue-qa">
                <span class="battery-summary">{castPackDialogueQa.summary}</span>
                {#if castPackDialogueQa.autoFixableCount > 0}
                  <button
                    type="button"
                    class="battery-pill"
                    data-testid="cast-auto-ground-btn"
                    onclick={triggerAutoGroundCastDialogue}
                  >
                    Auto-Ground Cast Dialogue ({castPackDialogueQa.autoFixableCount})
                  </button>
                {/if}
              </div>
            {/if}
            {#if activeDialogueBattery}
              <div class="battery-box" data-testid="npc-dialogue-battery">
                <span class="battery-summary">
                  QA Battery: {activeDialogueBattery.passedCount}/{activeDialogueBattery.totalCount} ({activeDialogueBattery.groundingScorePct}%)
                </span>
                <div class="battery-cases">
                  {#each activeDialogueBattery.cases as item (item.id)}
                    <button
                      type="button"
                      class="battery-pill"
                      class:pass={item.passed}
                      class:fail={!item.passed}
                      title={`Query: ${item.query} -> ${item.actualVerdict} (expected ${item.expectedVerdict})`}
                      onclick={() => (probeQuery = item.query)}
                    >
                      {item.passed ? "Pass" : "Fail"} · {item.label} ({item.actualVerdict})
                    </button>
                  {/each}
                </div>
              </div>
            {/if}
            {#if showAssembledPrompt}
              <pre class="prompt-pre">{activePromptPreview.assembledPrompt}</pre>
            {/if}
          </div>
        {/if}
      {/if}
    </div>
  </div>
</div>

<style>
  .npc-studio {
    display: flex;
    flex-direction: column;
    gap: 8px;
  }
  .assist-bar,
  .filter-bar {
    display: flex;
    flex-wrap: wrap;
    gap: 8px;
    align-items: center;
    justify-content: space-between;
  }
  .assist-input {
    flex: 1;
    min-width: 260px;
    background: #161b22;
    color: #c9d1d9;
    border: 1px solid #30363d;
    border-radius: 4px;
    padding: 5px 8px;
    font-size: 12px;
  }
  .role-pills,
  .add-buttons,
  .chip-section,
  .duty-row {
    display: flex;
    flex-wrap: wrap;
    gap: 6px;
    align-items: center;
  }
  .npc-workspace {
    display: grid;
    grid-template-columns: 270px 1fr;
    gap: 10px;
    min-height: 420px;
  }
  .card-grid {
    display: flex;
    flex-direction: column;
    gap: 6px;
    max-height: 520px;
    overflow-y: auto;
  }
  .npc-card {
    text-align: left;
    background: #161b22;
    border: 1px solid #30363d;
    border-radius: 6px;
    padding: 8px;
    color: #c9d1d9;
    cursor: pointer;
  }
  .npc-card.selected {
    border-color: #58a6ff;
    background: #1c2433;
  }
  .card-top {
    display: flex;
    justify-content: space-between;
    align-items: center;
  }
  .card-sub {
    font-size: 11px;
    color: #8b949e;
    margin-top: 2px;
  }
  .card-badges {
    display: flex;
    flex-wrap: wrap;
    gap: 4px;
    margin-top: 4px;
  }
  .tier-badge,
  .role-badge,
  .warn-badge,
  .code-bound-badge,
  .latched-badge,
  .tag-pill {
    font-size: 10px;
    padding: 1px 5px;
    border-radius: 999px;
    background: #21262d;
  }
  .code-bound-badge {
    background: rgba(210, 153, 34, 0.25);
    color: #e3b341;
  }
  .latched-badge {
    background: rgba(56, 139, 253, 0.2);
    color: #58a6ff;
  }
  .warn-badge {
    background: rgba(248, 81, 73, 0.2);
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
    max-height: 520px;
    overflow-y: auto;
  }
  .field-grid {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(200px, 1fr));
    gap: 8px;
  }
  .field-label {
    display: flex;
    flex-direction: column;
    gap: 3px;
    font-size: 11px;
    color: #8b949e;
  }
  .field-label input,
  .field-label select,
  .prose-section textarea,
  .lore-row input,
  .lore-row select {
    background: #0d1117;
    color: #c9d1d9;
    border: 1px solid #30363d;
    border-radius: 4px;
    padding: 4px 6px;
    font-size: 12px;
  }
  .location-box,
  .terms-box {
    border: 1px solid #30363d;
    border-radius: 4px;
    padding: 8px;
    background: #0d1117;
    display: flex;
    flex-direction: column;
    gap: 6px;
  }
  .terms-box h5,
  .inspector-head h4 {
    margin: 0;
  }
  .section-head {
    display: flex;
    justify-content: space-between;
    align-items: center;
    font-size: 11px;
    color: #8b949e;
    margin-top: 4px;
  }
  .chip,
  button {
    background: #21262d;
    color: #c9d1d9;
    border: 1px solid #30363d;
    border-radius: 4px;
    padding: 3px 8px;
    font-size: 11px;
    cursor: pointer;
  }
  .chip.active,
  button.primary {
    background: #238636;
    border-color: #2ea043;
    color: #ffffff;
  }
  .guardrail-alert {
    font-size: 11px;
    padding: 6px;
    border-radius: 4px;
    background: rgba(210, 153, 34, 0.15);
    border: 1px solid rgba(210, 153, 34, 0.4);
    color: #e3b341;
  }
  .lore-row {
    display: grid;
    grid-template-columns: 90px 140px 1fr;
    gap: 6px;
    margin-top: 4px;
  }
  .network-box {
    background: #161b22;
    border: 1px solid #30363d;
    border-radius: 6px;
    padding: 8px;
    display: flex;
    flex-direction: column;
    gap: 6px;
  }
  .network-scroll {
    overflow: auto;
    max-height: 220px;
    background: #090d13;
    border: 1px solid #21262d;
    border-radius: 4px;
  }
  .network-svg {
    display: block;
  }
  .clickable {
    cursor: pointer;
  }
  .budget-grid {
    display: grid;
    grid-template-columns: repeat(3, 1fr);
    gap: 8px;
    padding: 6px;
    background: #0d1117;
    border: 1px solid #30363d;
    border-radius: 5px;
  }
  .budget-item {
    display: flex;
    flex-direction: column;
    gap: 3px;
    font-size: 10px;
  }
  .budget-top {
    display: flex;
    justify-content: space-between;
    color: #8b949e;
  }
  .over-budget {
    color: #ff7b72;
    font-weight: 700;
  }
  .budget-track {
    height: 6px;
    background: #161b22;
    border-radius: 999px;
    overflow: hidden;
  }
  .budget-fill {
    height: 100%;
    background: #3fb950;
  }
  .budget-fill.over-fill {
    background: #f85149;
  }
  .sim-box {
    display: flex;
    flex-direction: column;
    gap: 6px;
    padding: 8px;
    background: #0d1117;
    border: 1px solid #30363d;
    border-radius: 5px;
    font-size: 11px;
  }
  .sim-head,
  .sim-actions,
  .probe-row,
  .probe-out {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 6px;
    flex-wrap: wrap;
  }
  .probe-out {
    justify-content: flex-start;
    padding: 5px 7px;
    background: #161b22;
    border-radius: 4px;
    color: #c9d1d9;
  }
  .probe-badge {
    padding: 1px 6px;
    border-radius: 999px;
    background: rgba(88, 166, 255, 0.2);
    color: #79c0ff;
    font-weight: 600;
    font-size: 10px;
  }
  .sim-warns {
    display: flex;
    flex-direction: column;
    gap: 2px;
  }
  .prompt-pre {
    margin: 0;
    padding: 6px;
    background: #090c10;
    border: 1px solid #21262d;
    border-radius: 4px;
    white-space: pre-wrap;
    max-height: 150px;
    overflow-y: auto;
    font-size: 10.5px;
    color: #9fb3c8;
  }
  .cast-audit-box {
    display: flex;
    flex-direction: column;
    gap: 6px;
    padding: 8px 10px;
    background: #0d1117;
    border: 1px solid #30363d;
    border-radius: 6px;
    font-size: 11px;
  }
  .cast-audit-head {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
  }
  .cast-audit-meta {
    color: #8b949e;
    font-size: 10.5px;
  }
  .sync-cmd-btn {
    background: #238636;
    color: #ffffff;
    border: 1px solid #2ea043;
    border-radius: 4px;
    padding: 3px 8px;
    font-size: 11px;
    cursor: pointer;
  }
  .lore-matrix {
    display: flex;
    flex-wrap: wrap;
    gap: 5px;
  }
  .lore-cov-pill {
    background: #1a1326;
    color: #d2a8ff;
    border: 1px solid #8957e5;
    border-radius: 999px;
    padding: 2px 8px;
    font-size: 10.5px;
    cursor: pointer;
  }
  .lore-cov-pill.orphan {
    background: #3d2c12;
    color: #f0b72f;
    border-color: #d29922;
  }
  .cast-findings-list {
    display: flex;
    flex-direction: column;
    gap: 3px;
  }
  .cast-finding-row {
    text-align: left;
    background: #161b22;
    border: 1px solid #30363d;
    border-radius: 4px;
    padding: 4px 7px;
    color: #f0b72f;
    font-size: 10.5px;
    cursor: pointer;
  }
  .cast-finding-row.err {
    color: #ff7b72;
    border-color: #6e2d2d;
  }
  .head-actions {
    display: flex;
    gap: 0.35rem;
    align-items: center;
  }
  .preset-select {
    background: #161b22;
    color: #c9d1d9;
    border: 1px solid #30363d;
    border-radius: 4px;
    padding: 3px 6px;
    font-size: 11px;
  }
  .battery-box {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 6px;
    padding-top: 4px;
    border-top: 1px solid #21262d;
  }
  .battery-summary {
    font-size: 11px;
    font-weight: 600;
    color: #c9d1d9;
  }
  .battery-cases {
    display: flex;
    flex-wrap: wrap;
    gap: 4px;
  }
  .battery-pill {
    font-size: 10px;
    padding: 2px 6px;
    border-radius: 999px;
    border: 1px solid #30363d;
    cursor: pointer;
  }
  .battery-pill.pass {
    background: #12281c;
    color: #7ee787;
    border-color: #2ea043;
  }
  .battery-pill.fail {
    background: #301417;
    color: #ff7b72;
    border-color: #f85149;
  }
</style>
