<script lang="ts">
  // Cut CS.2 — Quest Studio (doc 34 §4, D-34-8, D-34-9):
  // Quest cards, intra-pack & cross-pack prerequisite/choice DAG visualizer,
  // Giver NPC picker with MAX_QUESTS_PER_NPC = 8 & "quest" interface check,
  // 1-8 checkpoint builder with live room & atlas:detail:<kw> dropdowns,
  // a form for each SourceObjective, and Quest LLM Assist.
  import { onDestroy } from "svelte";
  import type { JsonValue } from "$lib/proto";
  import type { ContentStudioRpc } from "$lib/content/rpc";
  import type { CatalogData } from "$lib/content/store";
  import type { StagedWorkspaceFile } from "$lib/content/workspace-pr";
  import HealButton from "./HealButton.svelte";
  import HealPreview from "./HealPreview.svelte";
  import {
    applyAssistPatchToQuest,
    applyQuestModelToDoc,
    autoWireQuestCheckpoints,
    buildQuestDagEdges,
    createQuestFromTemplate,
    duplicateQuestInDoc,
    extractQuestModels,
    moveQuestCheckpoint,
    nextUniqueCheckpointId,
    OBJECTIVE_KINDS,
    PREREQUISITE_KINDS,
    type ObjectiveKind,
    QUEST_BOUNDS,
    QUEST_TEMPLATES,
    questTemplateProblem,
    type QuestCheckpointModel,
    type QuestEditorModel,
    type QuestTemplateId,
    removeQuestFromDoc,
    utf8ByteLength,
  } from "$lib/content/quest-editor";
  import { nextUniqueEntryId } from "$lib/content/npc-editor";
  import {
    auditQuestGiverWorkload,
    buildCheckpointFlow,
    buildQuestDagLayout,
  } from "$lib/content/quest-npc-graph";
  import {
    analyzeQuestPacing,
    defaultRoomOf,
    qualifyBareQuestPrerequisites,
    simulateQuestCampaign,
  } from "$lib/content/npc-dialogue-sim";
  import {
    analyzeQuestPackCampaignReadiness,
    auditCatalogQuestCoverage,
    healQuestPackIntegrity,
    type QuestCoveragePackInput,
  } from "$lib/content/quest-integrity-audit";
  import { WORKS_RECIPES } from "$lib/tacsim/reference";

  let {
    packId,
    latchedVersion,
    documentJson,
    catalog,
    stagedFiles = [],
    rpc,
    onChange,
    onStatus,
    onError,
  }: {
    packId: string;
    latchedVersion: number | null;
    documentJson: JsonValue | null;
    catalog: CatalogData;
    stagedFiles?: readonly StagedWorkspaceFile[];
    rpc: ContentStudioRpc | null;
    onChange: (nextDoc: JsonValue) => void;
    onStatus: (msg: string) => void;
    onError: (msg: string) => void;
  } = $props();

  let selectedEntryId = $state<string>("");
  let selectedTemplateId = $state<QuestTemplateId>("port_trade_run");
  let assistBrief = $state<string>(
    "Draft a follow-up invitation for a Stickney-to-Ceres fittings delivery with Dov Akintola",
  );
  let assistingScope = $state<string | null>(null);

  const quests = $derived<QuestEditorModel[]>(extractQuestModels(documentJson));
  const dagEdges = $derived(buildQuestDagEdges(packId, quests));
  const dagLayout = $derived(buildQuestDagLayout(packId, quests, catalog));
  const activeQuest = $derived<QuestEditorModel | null>(
    quests.find((q) => q.entryId === selectedEntryId) ?? quests[0] ?? null,
  );
  const checkpointFlow = $derived(buildCheckpointFlow(activeQuest, catalog));
  const questPacing = $derived(analyzeQuestPacing(activeQuest));
  const campaignSim = $derived(simulateQuestCampaign(packId, quests));
  const campaignReadiness = $derived(
    analyzeQuestPackCampaignReadiness(quests, catalog, packId),
  );
  const integrityAudit = $derived(campaignReadiness.audit);
  let healProposal = $state.raw<{ before: JsonValue; after: JsonValue; summary: string } | null>(null);
  const giverWorkload = $derived(auditQuestGiverWorkload(quests, catalog));
  const suitePacks = $derived.by<QuestCoveragePackInput[]>(() => {
    const list: QuestCoveragePackInput[] = [];
    if (quests.length > 0 || packId) {
      list.push({ packId, quests });
    }
    for (const sf of stagedFiles) {
      if (sf.id === packId) continue;
      const otherQuests = extractQuestModels(sf.currentDoc);
      if (otherQuests.length > 0) {
        list.push({ packId: sf.id, quests: otherQuests });
      }
    }
    return list;
  });
  const catalogQuestCoverage = $derived(auditCatalogQuestCoverage(suitePacks, catalog));

  async function copySuiteCoverageMarkdown(): Promise<void> {
    if (typeof navigator !== "undefined" && navigator.clipboard?.writeText) {
      try {
        await navigator.clipboard.writeText(catalogQuestCoverage.markdownReport);
        onStatus("Copied Catalog Quest Suite Coverage Markdown to clipboard.");
        return;
      } catch {
        // fall through
      }
    }
    onStatus("Generated Catalog Quest Suite Coverage Markdown report.");
  }

  const giverMeta = $derived(
    activeQuest
      ? catalog.npcs.find((n) => n.entry_id === activeQuest.npc) ?? null
      : null,
  );

  function commitQuest(updated: QuestEditorModel): void {
    if (!documentJson) return;
    selectedEntryId = updated.entryId;
    onChange(applyQuestModelToDoc(documentJson, updated, catalog.packs));
  }

  function addNewQuest(): void {
    const { entryId } = nextUniqueEntryId(documentJson, "quest", "new_quest");
    const at = defaultRoomOf(documentJson, catalog.stations);
    const model: QuestEditorModel = {
      entryId,
      npc: activeQuest?.npc ?? "",
      npcPack: activeQuest?.npcPack ?? "",
      prerequisiteKind: "open",
      prerequisiteQuest: "",
      choiceGroup: "",
      choicePath: "",
      title: "New Optional Invitation",
      destination: "ceres",
      introduction:
        "If this piece of corridor work suits your plans, try it and bring the record back to my desk.",
      completion:
        "The captain completed the work and returned to my desk to account for it.",
      checkpoints: [
        {
          id: "step_1",
          title: "Complete the first step",
          roomPack: at.roomPack,
          roomEntry: at.room,
          detail: "",
          instructions: "Complete this step and run +quest/check here.",
          objective: {
            kind: "coop_enrolment",
            origin: "stickney",
            destination: "ceres",
            commodity: "industrial_parts",
            quantity: 1,
            npcPack: "neighborhood.ceres_freeport",
            npc: "npc.akintola",
            mode: "scan",
          },
        },
      ],
    };
    commitQuest(model);
  }

  const templateProblem = $derived(questTemplateProblem(selectedTemplateId, packId, catalog));

  function addQuestFromTemplate(chain: boolean): void {
    if (!documentJson) return;
    const res = createQuestFromTemplate(
      documentJson,
      selectedTemplateId,
      packId,
      catalog,
      chain ? activeQuest : null,
    );
    if (!res) return;
    selectedEntryId = res.entryId;
    onChange(res.doc);
    onStatus(
      chain && activeQuest
        ? `Chained ${res.model.title} (${res.entryId}) after ${activeQuest.entryId}.`
        : `Added ${res.model.title} (${res.entryId}) from template ${selectedTemplateId}.`,
    );
  }

  /** The pack with the open quest's steps wired. With nothing to wire, the pack as it is. */
  function autoWiredDoc(doc: JsonValue, quest: QuestEditorModel): JsonValue {
    const { quest: wired, changedCount } = autoWireQuestCheckpoints(quest, catalog, packId);
    return changedCount > 0 ? applyQuestModelToDoc(doc, wired, catalog.packs) : doc;
  }

  function addCheckpoint(quest: QuestEditorModel): void {
    if (quest.checkpoints.length >= QUEST_BOUNDS.maxCheckpoints) return;
    const stepId = nextUniqueCheckpointId(quest.checkpoints, "step");
    const idx = quest.checkpoints.length + 1;
    const at = defaultRoomOf(documentJson, catalog.stations);
    const cp: QuestCheckpointModel = {
      id: stepId,
      title: `Step ${idx}`,
      roomPack: at.roomPack,
      roomEntry: at.room,
      detail: "",
      instructions: "Complete this step and run +quest/check here.",
      objective: {
        kind: "coop_enrolment",
        origin: "stickney",
        destination: "ceres",
        commodity: "industrial_parts",
        quantity: 1,
        npcPack: "neighborhood.ceres_freeport",
        npc: "npc.akintola",
        mode: "scan",
      },
    };
    commitQuest({
      ...quest,
      checkpoints: [...quest.checkpoints, cp],
    });
  }

  function updateCheckpoint(
    quest: QuestEditorModel,
    index: number,
    nextCp: QuestCheckpointModel,
  ): void {
    const next = [...quest.checkpoints];
    next[index] = nextCp;
    commitQuest({ ...quest, checkpoints: next });
  }

  function removeCheckpoint(quest: QuestEditorModel, index: number): void {
    if (quest.checkpoints.length <= 1) return;
    commitQuest({
      ...quest,
      checkpoints: quest.checkpoints.filter((_, i) => i !== index),
    });
  }

  function reorderCheckpoint(quest: QuestEditorModel, index: number, delta: number): void {
    const next = moveQuestCheckpoint(quest, index, delta);
    if (next !== quest) {
      commitQuest(next);
    }
  }

  function handleDuplicateActiveQuest(): void {
    if (!documentJson || !activeQuest) return;
    const res = duplicateQuestInDoc(documentJson, activeQuest);
    selectedEntryId = res.entryId;
    onChange(res.doc);
    onStatus(`Duplicated ${activeQuest.entryId} as ${res.entryId}.`);
  }

  function handleRemoveActiveQuest(): void {
    if (!documentJson || !activeQuest) return;
    if (latchedVersion !== null) {
      onError(`Cannot remove quest ${activeQuest.entryId} from latched pack.`);
      return;
    }
    const res = removeQuestFromDoc(documentJson, activeQuest.entryId);
    if (!res.removed) return;
    selectedEntryId = "";
    onChange(res.doc);
    onStatus(`Removed quest ${activeQuest.entryId}.`);
  }

  let closed = false;
  onDestroy(() => (closed = true));

  async function runQuestAssist(scope: string): Promise<void> {
    if (!rpc || !activeQuest) return;
    assistingScope = scope;
    const askedPackId = packId;
    const askedEntryId = activeQuest.entryId;
    const res = await rpc.request({
      op: "assist",
      family: "quest",
      scope,
      brief: assistBrief,
      context: activeQuest as unknown as JsonValue,
    });
    assistingScope = null;
    if (res.status === "error") {
      onError(res.message);
      return;
    }
    if (res.status === "assisted") {
      // The author may have opened another pack or quest since, and the draft is not about that one.
      const target =
        !closed && packId === askedPackId
          ? quests.find((q) => q.entryId === askedEntryId)
          : undefined;
      if (!target || !documentJson) {
        onError(`The ${scope} draft came after ${askedEntryId} was closed, so it was dropped. Ask again.`);
        return;
      }
      onStatus(
        `Assisted ${scope} (${res.model}, prompt ${res.prompt_hash.slice(0, 8)}…)`,
      );
      // The author may be on another quest of this pack by now, and stays there.
      onChange(
        applyQuestModelToDoc(
          documentJson,
          applyAssistPatchToQuest(target, scope, res.patch),
          catalog.packs,
        ),
      );
    }
  }
</script>

{#snippet marketPort(quest: QuestEditorModel, cp: QuestCheckpointModel, idx: number)}
  <label class="field-label">
    <span>Market Port</span>
    <input
      type="text"
      value={cp.objective.market ?? "ceres"}
      oninput={(e) =>
        updateCheckpoint(quest, idx, {
          ...cp,
          objective: { ...cp.objective, market: (e.currentTarget as HTMLInputElement).value },
        })}
    />
  </label>
{/snippet}

<div class="quest-studio">
  <!-- Quest LLM Co-Authoring Bar (D-34-8) -->
  <div class="assist-bar">
    <input
      type="text"
      class="assist-input"
      placeholder="Describe a quest invitation in the giver NPC's voice…"
      bind:value={assistBrief}
    />
    <button
      type="button"
      class="primary"
      disabled={!activeQuest || assistingScope !== null}
      onclick={() => void runQuestAssist("full")}
    >
      {assistingScope === "full" ? "Drafting…" : "LLM Draft into Active Quest"}
    </button>
    <select
      class="template-select"
      aria-label="Quest template preset"
      bind:value={selectedTemplateId}
    >
      {#each QUEST_TEMPLATES as tpl (tpl.id)}
        <option value={tpl.id} disabled={questTemplateProblem(tpl.id, packId, catalog) !== null}>
          {tpl.label}{questTemplateProblem(tpl.id, packId, catalog) ? " — no traveler" : ""}
        </option>
      {/each}
    </select>
    <button
      type="button"
      disabled={templateProblem !== null}
      title={templateProblem}
      onclick={() => addQuestFromTemplate(false)}>Add From Template</button>
    {#if activeQuest}
      <button
        type="button"
        disabled={templateProblem !== null}
        title={templateProblem}
        onclick={() => addQuestFromTemplate(true)}>Chain From Template</button>
    {/if}
    <button type="button" onclick={addNewQuest}>+ New Quest</button>
  </div>

  <!-- Interactive Visual Prerequisite & Choice DAG Canvas -->
  <div class="dag-box">
    <div class="dag-head">
      <strong>Quest Chain &amp; Choice DAG ({quests.length} quests in <code>{packId}</code>)</strong>
      {#if activeQuest}
        <span class="pacing-pill" data-testid="quest-pacing-pill">
          Pacing: {questPacing.pacingScore}% (~{questPacing.estimatedMinutes} min)
        </span>
      {/if}
      {#if dagLayout.warnings.length > 0}
        <span class="dag-warn-pill">{dagLayout.warnings.length} warning(s)</span>
      {:else}
        <span class="dag-ok-pill">DAG Valid</span>
      {/if}
    </div>

    {#if quests.length > 0}
      <div class="dag-head" data-testid="quest-campaign-sim">
        <span class="pacing-pill">
          Campaign {campaignSim.campaignHealthScore}% · Effective ~{campaignSim.effectiveCampaignMinutes} min · Critical Path {campaignSim.maxChainDepth} quests ({campaignSim.criticalPathMinutes} min)
        </span>
        <span class="pacing-pill">
          Mix: Trade {campaignSim.activityMix.trade} · Explore {campaignSim.activityMix.exploration} · Ops {campaignSim.activityMix.combatOps} · Social {campaignSim.activityMix.social}
        </span>
        {#if campaignSim.unqualifiedPrereqIds.length > 0 && documentJson}
          <HealButton
            doc={documentJson}
            heal={() => qualifyBareQuestPrerequisites(documentJson!, packId).doc}
            onAccept={(next) => {
              const { qualifiedCount } = qualifyBareQuestPrerequisites(documentJson!, packId);
              onChange(next);
              onStatus(`Qualified ${qualifiedCount} bare prerequisite(s) with '${packId}/' prefix.`);
            }}
          >
            Qualify Bare Prereqs ({campaignSim.unqualifiedPrereqIds.length})
          </HealButton>
        {/if}
      </div>
    {/if}

    {#if catalogQuestCoverage.totalQuests > 0 || catalogQuestCoverage.totalPortCount > 0}
      <div class="dag-head" data-testid="catalog-quest-coverage-bar">
        <span class="pacing-pill">{catalogQuestCoverage.summary}</span>
        {#if catalogQuestCoverage.missingPillars.length > 0}
          <span class="dag-warn-pill">
            Missing pillars: {catalogQuestCoverage.missingPillars.join(", ")}
          </span>
        {/if}
        {#if catalogQuestCoverage.overCapGiverCount > 0}
          <span class="dag-warn-pill">
            {catalogQuestCoverage.overCapGiverCount} giver(s) over global cap
          </span>
        {/if}
        <button
          type="button"
          class="integrity-fix-btn"
          data-testid="copy-quest-suite-md-btn"
          onclick={() => void copySuiteCoverageMarkdown()}
        >
          Copy Suite Coverage (.md)
        </button>
      </div>
    {/if}

    {#if dagLayout.nodes.length > 0}
      <div class="dag-canvas-scroll">
        <svg
          class="dag-svg"
          width={dagLayout.width}
          height={dagLayout.height}
          viewBox={`0 0 ${dagLayout.width} ${dagLayout.height}`}
          role="img"
          aria-label="Quest prerequisite and choice graph"
        >
          <defs>
            <marker
              id="quest-arrow"
              markerWidth="8"
              markerHeight="6"
              refX="7"
              refY="3"
              orient="auto"
            >
              <polygon points="0 0, 8 3, 0 6" fill="#58a6ff" />
            </marker>
            <marker
              id="quest-arrow-ext"
              markerWidth="8"
              markerHeight="6"
              refX="7"
              refY="3"
              orient="auto"
            >
              <polygon points="0 0, 8 3, 0 6" fill="#d29922" />
            </marker>
          </defs>

          {#each dagLayout.edges as edge (edge.id)}
            <path
              d={edge.path}
              fill="none"
              stroke={edge.isCycle ? "#f85149" : edge.crossPack ? "#d29922" : "#58a6ff"}
              stroke-width="1.8"
              stroke-dasharray={edge.crossPack ? "5 3" : undefined}
              marker-end={edge.crossPack ? "url(#quest-arrow-ext)" : "url(#quest-arrow)"}
            />
          {/each}

          {#each dagLayout.nodes as node (node.id)}
            {@const isSelected = !node.external && activeQuest?.entryId === node.entryId}
            <g
              class="dag-node"
              class:clickable={!node.external}
              role="button"
              tabindex={node.external ? -1 : 0}
              aria-label={`Select quest ${node.title}`}
              onclick={() => {
                if (!node.external) selectedEntryId = node.entryId;
              }}
              onkeydown={(e) => {
                if (!node.external && (e.key === "Enter" || e.key === " ")) {
                  e.preventDefault();
                  selectedEntryId = node.entryId;
                }
              }}
            >
              <rect
                x={node.x}
                y={node.y}
                width={node.width}
                height={node.height}
                rx="6"
                fill={node.external ? "#1b1f29" : isSelected ? "#1c2d42" : "#0d1117"}
                stroke={node.warnings.length > 0
                  ? "#f85149"
                  : node.external
                    ? "#d29922"
                    : isSelected
                      ? "#79c0ff"
                      : "#30363d"}
                stroke-width={isSelected ? "2" : "1.2"}
                stroke-dasharray={node.external ? "4 2" : undefined}
              />
              <text x={node.x + 8} y={node.y + 18} fill="#e6edf3" font-size="11" font-weight="600">
                {node.title.length > 20 ? `${node.title.slice(0, 19)}…` : node.title}
              </text>
              <text x={node.x + 8} y={node.y + 33} fill="#8b949e" font-size="9.5">
                {node.external ? `Cross-pack: ${node.npc}` : `${node.npc} · ${node.checkpointCount} steps`}
              </text>
              {#if node.choiceGroup}
                <text x={node.x + 8} y={node.y + 46} fill="#d2a8ff" font-size="9">
                  choice: {node.choiceGroup}:{node.choicePath}
                </text>
              {:else if node.warnings.length > 0}
                <text x={node.x + 8} y={node.y + 46} fill="#ff7b72" font-size="9">
                  {node.warnings[0]?.slice(0, 26)}
                </text>
              {/if}
            </g>
          {/each}
        </svg>
      </div>
    {/if}

    {#if quests.length > 0}
      <div class="integrity-strip" aria-label="Quest pack integrity and choice branch audit">
        <div class="integrity-head">
          <strong>
            Quest pack advice score: {integrityAudit.packScore}% ({integrityAudit.errorCount} error{integrityAudit.errorCount === 1 ? "" : "s"}, {integrityAudit.warningCount} warning{integrityAudit.warningCount === 1 ? "" : "s"})
          </strong>
          <span class="integrity-meta" data-testid="quest-campaign-readiness">
            Campaign advice score {campaignReadiness.campaignReadinessScore}% · {campaignReadiness.rootQuestCount} root / {campaignReadiness.chainedQuestCount} chained · {campaignReadiness.objectiveKindCount} obj kind(s)
          </span>
          <span class="integrity-meta" data-testid="quest-giver-workload-bar">
            {giverWorkload.summary}
          </span>
          {#if documentJson && campaignReadiness.needsHealing}
            <button
              type="button"
              class="integrity-fix-btn"
              data-testid="quest-heal-pack-btn"
              onclick={() => {
                if (!documentJson) return;
                const res = healQuestPackIntegrity(documentJson, catalog, packId);
                healProposal = res.healed
                  ? { before: documentJson, after: res.doc, summary: res.summary }
                  : null;
              }}
            >
              Show Quest Pack Heals
            </button>
          {/if}
          {#if integrityAudit.choiceGroups.length > 0}
            <span class="integrity-meta">
              Choice Groups: {integrityAudit.choiceGroups.map((g) => `${g.group} (${g.paths.length})`).join(", ")}
            </span>
          {/if}
        </div>
        {#if healProposal && healProposal.before === documentJson}
          <HealPreview
            files={[{ id: packId, before: healProposal.before, after: healProposal.after }]}
            onAccept={() => {
              if (!healProposal) return;
              onChange(healProposal.after);
              onStatus(healProposal.summary);
              healProposal = null;
            }}
            onCancel={() => (healProposal = null)}
          />
        {/if}
        {#if integrityAudit.findings.length > 0}
          <div class="integrity-list">
            {#each integrityAudit.findings.slice(0, 8) as finding, fIdx (fIdx)}
              <button
                type="button"
                class="integrity-row"
                class:err={finding.severity === "error"}
                onclick={() => {
                  if (finding.questId) selectedEntryId = finding.questId;
                }}
              >
                <span>[{finding.code}] {finding.message}</span>
              </button>
            {/each}
          </div>
        {/if}
      </div>
    {/if}

    {#if dagLayout.warnings.length > 0}
      <div class="guardrail-alert">
        {dagLayout.warnings.slice(0, 3).join(" · ")}
      </div>
    {/if}

    {#if checkpointFlow.length > 0}
      <div class="flow-strip" aria-label="Active quest checkpoint flow">
        {#each checkpointFlow as step, idx (step.id)}
          <div class="flow-node" class:invalid={!step.roomValid}>
            <span class="flow-idx">#{step.index}</span>
            <strong>{step.title}</strong>
            <span class="flow-meta">{step.objectiveKind} @ <code>{step.roomEntry || "any"}</code></span>
          </div>
          {#if idx < checkpointFlow.length - 1}
            <span class="flow-arrow">→</span>
          {/if}
        {/each}
      </div>
    {/if}

    {#if dagEdges.some((e) => e.crossPack)}
      <div class="dag-nodes">
        {#each dagEdges.filter((e) => e.crossPack) as edge, i (i)}
          <span class="cross-pack-badge">
            Cross-pack pin: <code>{edge.from}</code> → <code>{edge.to}</code>
          </span>
        {/each}
      </div>
    {/if}
  </div>

  <div class="quest-workspace">
    <!-- Left Quest Card List -->
    <div class="card-grid">
      {#each quests as q (q.entryId)}
        <button
          type="button"
          class="quest-card"
          class:selected={activeQuest?.entryId === q.entryId}
          onclick={() => (selectedEntryId = q.entryId)}
        >
          <div class="card-top">
            <strong>{q.title}</strong>
            <span class="step-badge">{q.checkpoints.length} steps</span>
          </div>
          <div class="card-sub">
            <code>{q.entryId}</code> · Giver: <code>{q.npc}</code>
          </div>
        </button>
      {/each}
    </div>

    <!-- Right Quest Inspector -->
    <div class="inspector-pane">
      {#if activeQuest}
        <div class="inspector-head">
          <div class="section-head">
            <h4>{activeQuest.title} (<code>{activeQuest.entryId}</code>)</h4>
            <div class="head-actions">
              {#if documentJson}
                <HealButton
                  doc={documentJson}
                  heal={() => autoWiredDoc(documentJson!, activeQuest)}
                  onAccept={(next) => {
                    onChange(next);
                    onStatus("Auto-wired the checkpoints from the live catalog.");
                  }}
                >
                  Auto-Wire Rooms
                </HealButton>
              {/if}
              <button type="button" class="small-btn" onclick={handleDuplicateActiveQuest}>
                Duplicate Quest
              </button>
              <button
                type="button"
                class="small-btn"
                disabled={latchedVersion !== null}
                title={latchedVersion !== null
                  ? "Quests on a latched live-world pack cannot be removed"
                  : "Remove quest from pack"}
                onclick={handleRemoveActiveQuest}
              >
                Remove Quest
              </button>
            </div>
          </div>
          {#if giverMeta && !giverMeta.interfaces.includes("quest")}
            <div class="guardrail-alert">
              <strong>Interface Warning:</strong> Giver
              <code>{giverMeta.name}</code> ({giverMeta.entry_id}) does not declare
              <code>"quest"</code> in <code>profile.interfaces</code>.
            </div>
          {/if}
          {#if giverMeta && giverMeta.quest_count >= QUEST_BOUNDS.maxQuestsPerNpc}
            <div class="guardrail-alert">
              <strong>Capacity Warning:</strong> Giver <code>{giverMeta.name}</code> is at
              <code>{giverMeta.quest_count}/{QUEST_BOUNDS.maxQuestsPerNpc}</code> quests (`MAX_QUESTS_PER_NPC`).
            </div>
          {/if}
        </div>

        <div class="field-grid">
          <label class="field-label">
            <span>
              Giver NPC {latchedVersion !== null ? "(Locked on latched pack)" : ""}
            </span>
            <select
              value={activeQuest.npc}
              disabled={latchedVersion !== null}
              onchange={(e) => {
                const nextNpcId = (e.currentTarget as HTMLSelectElement).value;
                const found = catalog.npcs.find((n) => n.entry_id === nextNpcId);
                const nextPack = found
                  ? found.pack_id.startsWith("tacsim.cast.")
                    ? found.room_pack
                    : found.pack_id
                  : activeQuest.npcPack;
                commitQuest({
                  ...activeQuest,
                  npc: nextNpcId,
                  npcPack: nextPack,
                });
              }}
            >
              {#if !activeQuest.npc}
                <option value="">Choose a giver</option>
              {/if}
              {#each catalog.npcs as n (`${n.pack_id}:${n.entry_id}`)}
                <option value={n.entry_id}>
                  {n.name} ({n.entry_id} · {n.quest_count}/{QUEST_BOUNDS.maxQuestsPerNpc} quests{n.interfaces.includes("quest") ? " · +quest" : ""})
                </option>
              {/each}
            </select>
          </label>

          <label class="field-label">
            <span>Title ({utf8ByteLength(activeQuest.title)} / {QUEST_BOUNDS.maxTitleBytes} B)</span>
            <input
              type="text"
              value={activeQuest.title}
              oninput={(e) =>
                commitQuest({
                  ...activeQuest,
                  title: (e.currentTarget as HTMLInputElement).value,
                })}
            />
          </label>

          <label class="field-label">
            <span>
              Destination ({utf8ByteLength(activeQuest.destination)} / {QUEST_BOUNDS.maxDestinationBytes} B)
            </span>
            <input
              type="text"
              value={activeQuest.destination}
              oninput={(e) =>
                commitQuest({
                  ...activeQuest,
                  destination: (e.currentTarget as HTMLInputElement).value,
                })}
            />
          </label>

          <label class="field-label">
            <span>Prerequisite Mode</span>
            <select
              value={activeQuest.prerequisiteKind}
              onchange={(e) =>
                commitQuest({
                  ...activeQuest,
                  prerequisiteKind: (e.currentTarget as HTMLSelectElement).value,
                })}
            >
              {#each Object.entries(PREREQUISITE_KINDS) as [kind, label] (kind)}
                <option value={kind}>{label}</option>
              {/each}
              {#if activeQuest.otherPrerequisite !== undefined}
                {@const [kind] = Object.keys(activeQuest.otherPrerequisite as object)}
                <option value={kind}>{kind?.replaceAll("_", " ")} (kept as the file has it)</option>
              {/if}
            </select>
          </label>

          {#if ["completed", "any_of", "not_completed"].includes(activeQuest.prerequisiteKind)}
            <label class="field-label">
              <span>
                {activeQuest.prerequisiteKind === "any_of" ? "Quest References, with commas" : "Quest Reference"} (`&lt;pack&gt;/quest.&lt;slug&gt;`)
              </span>
              <input
                type="text"
                placeholder="tacsim.quests.first_steps/quest.qureshi_first_readings"
                value={activeQuest.prerequisiteQuest}
                oninput={(e) =>
                  commitQuest({
                    ...activeQuest,
                    prerequisiteQuest: (e.currentTarget as HTMLInputElement).value,
                  })}
              />
            </label>
          {/if}

          <label class="field-label">
            <span>Mutually Exclusive Choice Group (optional)</span>
            <input
              type="text"
              placeholder="tacsim.leila_next_work"
              value={activeQuest.choiceGroup}
              oninput={(e) =>
                commitQuest({
                  ...activeQuest,
                  choiceGroup: (e.currentTarget as HTMLInputElement).value,
                })}
            />
          </label>

          <label class="field-label">
            <span>Choice Path Slug (optional)</span>
            <input
              type="text"
              placeholder="trade"
              value={activeQuest.choicePath}
              oninput={(e) =>
                commitQuest({
                  ...activeQuest,
                  choicePath: (e.currentTarget as HTMLInputElement).value,
                })}
            />
          </label>
        </div>

        <!-- Introduction & Completion Prose -->
        <div class="prose-section">
          <div class="section-head">
            <span>
              Introduction ({utf8ByteLength(activeQuest.introduction)} / {QUEST_BOUNDS.maxIntroductionBytes} B)
            </span>
            <button
              type="button"
              class="small-btn"
              onclick={() => void runQuestAssist("introduction")}
            >
              Regenerate Introduction
            </button>
          </div>
          <textarea
            rows="3"
            value={activeQuest.introduction}
            oninput={(e) =>
              commitQuest({
                ...activeQuest,
                introduction: (e.currentTarget as HTMLTextAreaElement).value,
              })}
          ></textarea>

          <div class="section-head">
            <span>
              Completion Memory ({utf8ByteLength(activeQuest.completion)} / {QUEST_BOUNDS.maxCompletionBytes} B)
            </span>
            <button
              type="button"
              class="small-btn"
              onclick={() => void runQuestAssist("completion")}
            >
              Regenerate Completion
            </button>
          </div>
          <textarea
            rows="2"
            value={activeQuest.completion}
            oninput={(e) =>
              commitQuest({
                ...activeQuest,
                completion: (e.currentTarget as HTMLTextAreaElement).value,
              })}
          ></textarea>
        </div>

        <!-- Ordered Checkpoints (1-8) & SourceObjective Forms -->
        <div class="checkpoints-box">
          <div class="section-head">
            <strong>
              Checkpoints ({activeQuest.checkpoints.length} / {QUEST_BOUNDS.maxCheckpoints})
            </strong>
            <button
              type="button"
              disabled={activeQuest.checkpoints.length >= QUEST_BOUNDS.maxCheckpoints}
              onclick={() => addCheckpoint(activeQuest)}
            >
              + Add Checkpoint
            </button>
          </div>

          {#each activeQuest.checkpoints as cp, idx (idx)}
            {@const station = catalog.stations.find((s) => s.pack_id === cp.roomPack)}
            {@const roomObj = station?.rooms.find((r) => r.id === cp.roomEntry)}
            <div class="cp-card">
              <div class="section-head">
                <strong>#{idx + 1}: <code>{cp.id}</code> — {cp.title}</strong>
                <div class="head-actions">
                  <button
                    type="button"
                    class="small-btn"
                    disabled={idx === 0}
                    title="Move checkpoint up"
                    onclick={() => reorderCheckpoint(activeQuest, idx, -1)}
                  >
                    ↑
                  </button>
                  <button
                    type="button"
                    class="small-btn"
                    disabled={idx === activeQuest.checkpoints.length - 1}
                    title="Move checkpoint down"
                    onclick={() => reorderCheckpoint(activeQuest, idx, 1)}
                  >
                    ↓
                  </button>
                  {#if activeQuest.checkpoints.length > 1}
                    <button
                      type="button"
                      class="small-btn"
                      onclick={() => removeCheckpoint(activeQuest, idx)}
                    >
                      Remove
                    </button>
                  {/if}
                </div>
              </div>

              <div class="field-grid">
                <label class="field-label">
                  <span>Step ID (≤ {QUEST_BOUNDS.maxCheckpointIdBytes} B)</span>
                  <input
                    type="text"
                    value={cp.id}
                    oninput={(e) =>
                      updateCheckpoint(activeQuest, idx, {
                        ...cp,
                        id: (e.currentTarget as HTMLInputElement).value,
                      })}
                  />
                </label>

                <label class="field-label">
                  <span>Step Title (≤ {QUEST_BOUNDS.maxCheckpointTitleBytes} B)</span>
                  <input
                    type="text"
                    value={cp.title}
                    oninput={(e) =>
                      updateCheckpoint(activeQuest, idx, {
                        ...cp,
                        title: (e.currentTarget as HTMLInputElement).value,
                      })}
                  />
                </label>

                <label class="field-label">
                  <span>Station Pack (`room_pack`)</span>
                  <select
                    value={cp.roomPack}
                    onchange={(e) => {
                      const nextPack = (e.currentTarget as HTMLSelectElement).value;
                      const st = catalog.stations.find((s) => s.pack_id === nextPack);
                      updateCheckpoint(activeQuest, idx, {
                        ...cp,
                        roomPack: nextPack,
                        roomEntry: st?.rooms[0]?.id ?? cp.roomEntry,
                      });
                    }}
                  >
                    {#each catalog.stations as st (st.pack_id)}
                      <option value={st.pack_id}>{st.pack_id}</option>
                    {/each}
                  </select>
                </label>

                <label class="field-label">
                  <span>Room (`room_entry`)</span>
                  <select
                    value={cp.roomEntry}
                    onchange={(e) =>
                      updateCheckpoint(activeQuest, idx, {
                        ...cp,
                        roomEntry: (e.currentTarget as HTMLSelectElement).value,
                      })}
                  >
                    {#if !station || station.rooms.length === 0}
                      <option value={cp.roomEntry}>{cp.roomEntry}</option>
                    {:else}
                      {#each station.rooms as r (r.id)}
                        <option value={r.id}>{r.id} — {r.name}</option>
                      {/each}
                    {/if}
                  </select>
                </label>

                <label class="field-label">
                  <span>Objective Kind</span>
                  <select
                    value={cp.objective.kind}
                    onchange={(e) =>
                      updateCheckpoint(activeQuest, idx, {
                        ...cp,
                        objective: {
                          ...cp.objective,
                          kind: (e.currentTarget as HTMLSelectElement)
                            .value as ObjectiveKind,
                        },
                      })}
                  >
                    {#each OBJECTIVE_KINDS as kind (kind)}
                      <option value={kind}>{kind}</option>
                    {/each}
                  </select>
                </label>

                {#if cp.objective.kind === "trade" || cp.objective.kind === "paid_passage"}
                  {#each ["origin", "destination"] as const as end (end)}
                    {@const word = String(cp.objective[end] ?? "")}
                    <!-- The loader refuses a paid passage off the traveler's own route, so only that one is offered. -->
                    {@const own =
                      cp.objective.kind === "paid_passage"
                        ? catalog.npcs.find((n) => n.entry_id === String(cp.objective.npc))?.[end]
                        : undefined}
                    <label class="field-label">
                      <span>Route {end}</span>
                      <select
                        value={word}
                        onchange={(e) =>
                          updateCheckpoint(activeQuest, idx, {
                            ...cp,
                            objective: {
                              ...cp.objective,
                              [end]: (e.currentTarget as HTMLSelectElement).value,
                            },
                          })}
                      >
                        {#each new Set([word, ...(own ? [own] : catalog.ports.map((p) => p.venue))]) as venue (venue)}
                          <option value={venue}>{venue}</option>
                        {/each}
                      </select>
                    </label>
                  {/each}
                {/if}
                {#if cp.objective.kind === "observation"}
                  <label class="field-label">
                    <span>Room Detail (`atlas:detail:&lt;kw&gt;`)</span>
                    <select
                      value={cp.detail}
                      onchange={(e) =>
                        updateCheckpoint(activeQuest, idx, {
                          ...cp,
                          detail: (e.currentTarget as HTMLSelectElement).value,
                        })}
                    >
                      {#if !roomObj || roomObj.details.length === 0}
                        <option value={cp.detail}>{cp.detail || "(enter detail key)"}</option>
                      {:else}
                        {#each roomObj.details as det (det)}
                          <option value={det}>{det}</option>
                        {/each}
                      {/if}
                    </select>
                  </label>
                {:else if cp.objective.kind === "trade" || cp.objective.kind === "market_purchase" || cp.objective.kind === "market_sale" || cp.objective.kind === "surface_mine"}
                  <label class="field-label">
                    <span>Commodity (Shipped Goods)</span>
                    <select
                      value={cp.objective.commodity}
                      onchange={(e) =>
                        updateCheckpoint(activeQuest, idx, {
                          ...cp,
                          objective: {
                            ...cp.objective,
                            commodity: (e.currentTarget as HTMLSelectElement).value,
                          },
                        })}
                    >
                      {#each catalog.goods as g (g.id)}
                        <option value={g.id}>{g.id} ({g.label})</option>
                      {/each}
                    </select>
                  </label>
                  <label class="field-label">
                    <span>Quantity</span>
                    <input
                      type="number"
                      min="1"
                      value={cp.objective.quantity}
                      oninput={(e) =>
                        updateCheckpoint(activeQuest, idx, {
                          ...cp,
                          objective: {
                            ...cp.objective,
                            quantity:
                              Number((e.currentTarget as HTMLInputElement).value) || 1,
                          },
                        })}
                    />
                  </label>
                  {#if cp.objective.kind === "market_purchase" || cp.objective.kind === "market_sale"}
                    {@render marketPort(activeQuest, cp, idx)}
                  {/if}
                {:else if cp.objective.kind === "works_order"}
                  <label class="field-label">
                    <span>Recipe of the Works</span>
                    <select
                      value={cp.objective.recipe ?? "metals"}
                      onchange={(e) =>
                        updateCheckpoint(activeQuest, idx, {
                          ...cp,
                          objective: { ...cp.objective, recipe: (e.currentTarget as HTMLSelectElement).value },
                        })}
                    >
                      {#each WORKS_RECIPES as [id, recipe] (id)}
                        <option value={id}>{id} ({recipe.label})</option>
                      {/each}
                    </select>
                  </label>
                  <label class="field-label">
                    <span>Runs</span>
                    <input
                      type="number"
                      min="1"
                      value={cp.objective.runs ?? 1}
                      oninput={(e) =>
                        updateCheckpoint(activeQuest, idx, {
                          ...cp,
                          objective: { ...cp.objective, runs: Number((e.currentTarget as HTMLInputElement).value) || 1 },
                        })}
                    />
                  </label>
                  {@render marketPort(activeQuest, cp, idx)}
                {:else if cp.objective.kind === "ship_refit"}
                  <label class="field-label">
                    <span>Refit Target Unit</span>
                    <input
                      type="text"
                      value={cp.objective.unit ?? "tacsim.unit.dray_p"}
                      oninput={(e) =>
                        updateCheckpoint(activeQuest, idx, {
                          ...cp,
                          objective: {
                            ...cp.objective,
                            unit: (e.currentTarget as HTMLInputElement).value,
                          },
                        })}
                    />
                  </label>
                {:else if cp.objective.kind === "survey"}
                  <label class="field-label">
                    <span>Survey Mode</span>
                    <select
                      value={cp.objective.mode}
                      onchange={(e) =>
                        updateCheckpoint(activeQuest, idx, {
                          ...cp,
                          objective: {
                            ...cp.objective,
                            mode: (e.currentTarget as HTMLSelectElement).value as
                              | "scan"
                              | "sound",
                          },
                        })}
                    >
                      <option value="scan">scan (+tv/1 scan)</option>
                      <option value="sound">sound (+tv/1 sound)</option>
                    </select>
                  </label>
                {:else if cp.objective.kind === "passenger" || cp.objective.kind === "contact" || cp.objective.kind === "paid_passage"}
                  <label class="field-label">
                    <span>Target NPC</span>
                    <select
                      value={cp.objective.npc}
                      onchange={(e) => {
                        const targetNpc = (e.currentTarget as HTMLSelectElement).value;
                        const meta = catalog.npcs.find((n) => n.entry_id === targetNpc);
                        updateCheckpoint(activeQuest, idx, {
                          ...cp,
                          objective: {
                            ...cp.objective,
                            npc: targetNpc,
                            npcPack: meta
                              ? meta.pack_id.startsWith("tacsim.cast.")
                                ? meta.room_pack
                                : meta.pack_id
                              : cp.objective.npcPack,
                            origin: meta?.origin ?? cp.objective.origin,
                            destination: meta?.destination ?? cp.objective.destination,
                          },
                        });
                      }}
                    >
                      {#each catalog.npcs as n (`${n.pack_id}:${n.entry_id}`)}
                        <option value={n.entry_id}>{n.name} ({n.entry_id})</option>
                      {/each}
                    </select>
                  </label>
                {/if}
              </div>

              <label class="field-label">
                <span>
                  Instructions ({utf8ByteLength(cp.instructions)} / {QUEST_BOUNDS.maxInstructionsBytes} B)
                </span>
                <textarea
                  rows="2"
                  value={cp.instructions}
                  oninput={(e) =>
                    updateCheckpoint(activeQuest, idx, {
                      ...cp,
                      instructions: (e.currentTarget as HTMLTextAreaElement).value,
                    })}
                ></textarea>
              </label>
            </div>
          {/each}
          <div class="pacing-box" aria-label="Quest pacing and duration estimator">
            <div class="pacing-head">
              <strong>
                Quest Pacing Score: {questPacing.pacingScore}% · Est. Duration ~{questPacing.estimatedMinutes} min · {questPacing.distinctStations} station(s) · {questPacing.distinctRooms} room(s)
              </strong>
            </div>
            <div class="pacing-mix">
              {#each Object.entries(questPacing.objectiveMix) as [k, count] (k)}
                <span class="flow-node">{k}: {count}</span>
              {/each}
            </div>
            {#if questPacing.warnings.length > 0}
              <div class="pacing-warns">
                {#each questPacing.warnings as w, idx (idx)}
                  <span class="pacing-warn">{w}</span>
                {/each}
              </div>
            {/if}
          </div>
        </div>
      {/if}
    </div>
  </div>
</div>

<style>
  .quest-studio {
    display: flex;
    flex-direction: column;
    gap: 8px;
  }
  .assist-bar {
    display: flex;
    flex-wrap: wrap;
    gap: 8px;
    align-items: center;
  }
  .assist-input {
    flex: 1;
    min-width: 240px;
    background: #161b22;
    color: #c9d1d9;
    border: 1px solid #30363d;
    border-radius: 4px;
    padding: 5px 8px;
    font-size: 12px;
  }
  .dag-box {
    background: #161b22;
    border: 1px solid #30363d;
    border-radius: 6px;
    padding: 8px;
    display: flex;
    flex-direction: column;
    gap: 6px;
  }
  .dag-nodes {
    display: flex;
    flex-wrap: wrap;
    gap: 6px;
  }
  .cross-pack-badge {
    color: #58a6ff;
    font-size: 10px;
  }
  .quest-workspace {
    display: grid;
    grid-template-columns: 260px minmax(0, 1fr);
    gap: 10px;
    min-height: 420px;
  }
  .card-grid {
    display: flex;
    flex-direction: column;
    gap: 6px;
  }
  .quest-card {
    text-align: left;
    background: #161b22;
    border: 1px solid #30363d;
    border-radius: 6px;
    padding: 8px;
    color: #c9d1d9;
    cursor: pointer;
  }
  .quest-card.selected {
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
    margin-top: 3px;
  }
  .step-badge {
    font-size: 10px;
    padding: 1px 6px;
    border-radius: 999px;
    background: #21262d;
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
  .prose-section textarea {
    width: 100%;
  }
  .field-label input,
  .field-label select,
  .prose-section textarea,
  .cp-card textarea {
    background: #0d1117;
    color: #c9d1d9;
    border: 1px solid #30363d;
    border-radius: 4px;
    padding: 4px 6px;
    font-size: 12px;
  }
  .cp-card {
    background: #0d1117;
    border: 1px solid #30363d;
    border-radius: 4px;
    padding: 8px;
    display: flex;
    flex-direction: column;
    gap: 6px;
    margin-top: 6px;
  }
  .section-head {
    display: flex;
    justify-content: space-between;
    align-items: center;
    font-size: 11px;
    color: #8b949e;
  }
  .guardrail-alert {
    font-size: 11px;
    padding: 6px;
    border-radius: 4px;
    background: rgba(210, 153, 34, 0.15);
    border: 1px solid rgba(210, 153, 34, 0.4);
    color: #e3b341;
  }
  button {
    background: #21262d;
    color: #c9d1d9;
    border: 1px solid #30363d;
    border-radius: 4px;
    padding: 3px 8px;
    font-size: 11px;
    cursor: pointer;
  }
  button.primary {
    background: #238636;
    border-color: #2ea043;
    color: #ffffff;
  }
  .dag-canvas-scroll {
    overflow-x: auto;
    background: #090d13;
    border: 1px solid #21262d;
    border-radius: 5px;
    padding: 4px;
  }
  .dag-svg {
    display: block;
  }
  .dag-node.clickable {
    cursor: pointer;
  }
  .dag-warn-pill {
    font-size: 10px;
    padding: 2px 7px;
    border-radius: 999px;
    background: rgba(248, 81, 73, 0.2);
    color: #ff7b72;
  }
  .dag-ok-pill {
    font-size: 10px;
    padding: 2px 7px;
    border-radius: 999px;
    background: rgba(63, 185, 80, 0.18);
    color: #56d364;
  }
  .flow-strip {
    display: flex;
    align-items: center;
    gap: 6px;
    flex-wrap: wrap;
    padding-top: 4px;
  }
  .flow-node {
    display: flex;
    align-items: center;
    gap: 5px;
    padding: 4px 7px;
    border-radius: 4px;
    background: #161b22;
    border: 1px solid #30363d;
    font-size: 11px;
  }
  .flow-node.invalid {
    border-color: #f85149;
  }
  .flow-idx {
    color: #79c0ff;
    font-weight: 700;
  }
  .flow-meta {
    color: #8b949e;
    font-size: 10px;
  }
  .flow-arrow {
    color: #58a6ff;
    font-weight: 700;
  }
  .pacing-box {
    display: flex;
    flex-direction: column;
    gap: 5px;
    padding: 7px 9px;
    background: #0d1117;
    border: 1px solid #30363d;
    border-radius: 5px;
    font-size: 11px;
  }
  .pacing-head,
  .pacing-mix {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 6px;
  }
  .pacing-warns {
    display: flex;
    flex-direction: column;
    gap: 2px;
  }
  .pacing-warn {
    color: #ff7b72;
    font-size: 10.5px;
  }
  .integrity-strip {
    display: flex;
    flex-direction: column;
    gap: 5px;
    padding: 7px 9px;
    background: #0d1117;
    border: 1px solid #30363d;
    border-radius: 5px;
    font-size: 11px;
  }
  .integrity-head {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 8px;
  }
  .integrity-meta {
    color: #8b949e;
  }
  .integrity-fix-btn {
    margin-left: auto;
    background: rgba(245, 158, 11, 0.22);
    border: 1px solid #f59e0b;
    color: #fde68a;
    border-radius: 4px;
    padding: 2px 8px;
    font-size: 11px;
    cursor: pointer;
  }
  .integrity-list {
    display: flex;
    flex-direction: column;
    gap: 3px;
  }
  .integrity-row {
    text-align: left;
    background: rgba(30, 41, 59, 0.65);
    border: 1px solid rgba(148, 163, 184, 0.25);
    color: #fde68a;
    border-radius: 4px;
    padding: 3px 6px;
    font-size: 10.5px;
    cursor: pointer;
  }
  .integrity-row.err {
    border-color: rgba(248, 113, 113, 0.45);
    color: #fca5a5;
  }
  .head-actions {
    display: flex;
    gap: 0.35rem;
    align-items: center;
  }
  .template-select {
    background: #161b22;
    color: #c9d1d9;
    border: 1px solid #30363d;
    border-radius: 4px;
    padding: 4px 6px;
    font-size: 11.5px;
  }
  .pacing-pill {
    font-size: 11px;
    padding: 2px 7px;
    border-radius: 999px;
    background: #132336;
    color: #79c0ff;
    border: 1px solid #1f6feb;
  }
</style>
