<script lang="ts">
  // Multi-file Content Studio Source-Tree Workspace, Unified Diff Viewer, and
  // GitHub PR Coordinator panel (Content Studio PR 4).
  import type {
    PreflightContentPrRequest,
    PreflightContentPrResponse,
    PreflightFileReport,
    RepoStatusResponse,
    StagedStatusFilter,
    StagedWorkspaceFile,
    SubmitContentPrResponse,
    UnifiedDiffSummary,
  } from "$lib/content/workspace-pr";
  import {
    buildCombinedUnifiedDiff,
    buildNewPackRegistrationSummary,
    buildOfflinePrBundle,
    buildPreflightPrFilesAsync,
    buildStagedPrFiles,
    computeUnifiedDiff,
    fetchContentRepoStatus,
    filterStagedFiles,
    filterUnifiedDiffLines,
    formatStagedFileContent,
    fullRepoPath,
    runContentPrPreflight,
    submitContentPr,
    verifyPrFilePayloads,
  } from "$lib/content/workspace-pr";
  import {
    buildPrMarkdownSummary,
    classifyWorkspaceBreakingChanges,
    computeSemanticDiff,
    formatWorkspaceMigrationMarkdown,
    type SemanticDiffReport,
  } from "$lib/content/semantic-diff";
  import {
    analyzePrReleaseImpact,
    analyzeWorkspaceReleasePrep,
    buildWorkspacePrWaveStackExport,
    composeStructuredPrBody,
    planWorkspacePrWaves,
    prepareWorkspaceForPr,
    suggestPrMetadata,
  } from "$lib/content/pr-readiness";
  import { syncStagedRequiresVersions } from "$lib/content/pack-dependency-dag";
  import {
    analyzeWorkspaceQualityDelta,
    analyzeWorkspaceQualityRollup,
    auditWorkspaceCatalogExecutiveMatrix,
    auditWorkspaceExecutiveMatrixDelta,
    buildPrQualitySectionMarkdown,
    healWorkspaceStagedPacks,
    runWorkspaceReleasePipeline,
  } from "$lib/content/workspace-quality-rollup";
  import {
    buildWorkspaceReleaseDossier,
    compareReleaseDossiers,
    toReleaseDossierSnapshot,
    type ReleaseDossierSnapshot,
  } from "$lib/content/release-dossier";
  import {
    auditWorkspaceCrossPackRefs,
    crossPackFindingKey,
    syncWorkspaceCrossPackRefs,
  } from "$lib/content/staged-catalog-overlay";
  import {
    applyBatchWithRegressionHeal,
    BATCH_BUNDLE_PRESETS,
    BATCH_DELTA_PRESETS,
    BATCH_MACRO_OPTIONS,
    type BatchBundlePresetId,
    type BatchMacroKind,
    evaluateBatchSafetyGuard,
    formatBatchPreviewSummary,
    previewBatchBundle,
    previewBatchMacro,
  } from "$lib/content/batch-rebalance";
  import type { CatalogData, PackSummary } from "$lib/content/store";
  import PackDependencyDagPanel from "./PackDependencyDagPanel.svelte";
  import type { JsonValue } from "$lib/proto";

  let {
    stagedFiles,
    catalog = null,
    preferredSelectedId = "",
    catalogPacks = [],
    codeBoundIds = [],
    checkingAll = false,
    onCheckAll,
    onSelectFile,
    onRevertFile,
    refusePrune,
    onRevertAll,
    onToggleHistorical,
    onApplyBatchEdits,
    onExportSnapshot,
    onImportSnapshot,
    onAdoptBase,
    preflightFn = runContentPrPreflight,
    submitPrFn = submitContentPr,
    onStatus,
    onError,
  }: {
    stagedFiles: StagedWorkspaceFile[];
    catalog?: CatalogData | null;
    preferredSelectedId?: string;
    catalogPacks?: ReadonlyArray<Pick<PackSummary, "id" | "repo_path" | "version">>;
    codeBoundIds?: ReadonlyArray<string>;
    checkingAll?: boolean;
    onCheckAll: () => Promise<void>;
    onSelectFile: (packId: string) => void;
    onRevertFile: (packId: string) => void;
    /** Whether one of these packs holds typed text that a prune would lose. It tells the author so. */
    refusePrune?: (packIds: readonly string[]) => boolean;
    onRevertAll?: () => void;
    onToggleHistorical: (packId: string, preserve: boolean) => void;
    onApplyBatchEdits?: (
      updates: Array<{ id: string; nextDoc: JsonValue }>,
      summary: string,
    ) => boolean | void;
    onExportSnapshot?: () => void;
    onImportSnapshot?: (rawJson?: string) => void;
    /** Compare the staged files with what the base branch holds now. Returns what to tell the author. */
    onAdoptBase?: (drifted: PreflightFileReport[]) => string;
    preflightFn?: (
      token: string,
      payload: PreflightContentPrRequest,
    ) => Promise<{ ok: true; data: PreflightContentPrResponse } | { ok: false; error: string }>;
    submitPrFn?: typeof submitContentPr;
    onStatus?: (msg: string) => void;
    onError?: (msg: string) => void;
  } = $props();

  let showBatchTools = $state<boolean>(false);
  let showDependencyDag = $state<boolean>(false);
  let showQualityRollup = $state<boolean>(false);
  let showCrossPackRefs = $state<boolean>(false);
  let showReleaseDossier = $state<boolean>(false);
  let showPrWavePlanner = $state<boolean>(false);
  let waveMaxFiles = $state<number>(4);
  let waveSplitByDomain = $state<boolean>(true);
  let waveCopyNote = $state<string>("");
  let pinnedBaselineDossier = $state<ReleaseDossierSnapshot | null>(null);
  const qualityRollup = $derived(analyzeWorkspaceQualityRollup(stagedFiles, catalog));
  const qualityDelta = $derived(analyzeWorkspaceQualityDelta(stagedFiles, catalog));
  const qualityDeltaById = $derived(new Map(qualityDelta.rows.map((r) => [r.id, r])));
  const prQualityMarkdown = $derived(buildPrQualitySectionMarkdown(qualityRollup, qualityDelta));
  const crossPackAudit = $derived(auditWorkspaceCrossPackRefs(stagedFiles, catalog));
  /** What the author chose for the broken references that no known rename explains. */
  let crossPackChoices = $state<Record<string, string>>({});
  const crossPackSyncCount = $derived(
    crossPackAudit.autoSyncableCount +
      crossPackAudit.findings.filter((f) => f.candidates.includes(crossPackChoices[crossPackFindingKey(f)] ?? ""))
        .length,
  );
  const executiveCatalogMatrix = $derived(auditWorkspaceCatalogExecutiveMatrix(stagedFiles, catalog));
  const executiveMatrixDelta = $derived(auditWorkspaceExecutiveMatrixDelta(stagedFiles, catalog));
  let executiveDossierCopyNote = $state<string>("");

  async function copyExecutiveDossierMarkdown(): Promise<void> {
    if (executiveCatalogMatrix.evaluatedDomainCount === 0) return;
    if (typeof navigator !== "undefined" && navigator.clipboard?.writeText) {
      try {
        await navigator.clipboard.writeText(executiveCatalogMatrix.markdownDossier);
        executiveDossierCopyNote = "Copied Executive Dossier (.md)";
        return;
      } catch {
        // fall through
      }
    }
    executiveDossierCopyNote = "Generated Executive Dossier (.md)";
  }

  async function copyExecutiveDeltaMarkdown(): Promise<void> {
    if (executiveMatrixDelta.gateVerdict === "NO_COMPARISON") return;
    if (typeof navigator !== "undefined" && navigator.clipboard?.writeText) {
      try {
        await navigator.clipboard.writeText(executiveMatrixDelta.markdownDeltaReport);
        executiveDossierCopyNote = "Copied Executive Delta (.md)";
        return;
      } catch {
        // fall through
      }
    }
    executiveDossierCopyNote = "Generated Executive Delta (.md)";
  }

  function applyCrossPackRefSync(): void {
    if (!onApplyBatchEdits || stagedFiles.length === 0) return;
    const res = syncWorkspaceCrossPackRefs(stagedFiles, catalog, crossPackChoices);
    if (!res.synced) {
      localNotice = res.summary;
      return;
    }
    if (onApplyBatchEdits(
      res.updatedDocs.map((u) => ({ id: u.id, nextDoc: u.nextDoc })),
      res.summary,
    ) === false) return;
    crossPackChoices = {};
    localNotice = res.summary;
    onStatus?.(res.summary);
  }

  function applyWorkspaceQualityHeal(): void {
    if (!onApplyBatchEdits || stagedFiles.length === 0) return;
    const res = healWorkspaceStagedPacks(stagedFiles, catalog);
    if (!res.healed) {
      localNotice = res.summary;
      return;
    }
    if (onApplyBatchEdits(
      res.healedFiles.map((f) => ({ id: f.id, nextDoc: f.nextDoc })),
      res.summary,
    ) === false) return;
    localNotice = res.summary;
    onStatus?.(res.summary);
  }

  function applyFullReleasePipeline(): void {
    if (!onApplyBatchEdits || stagedFiles.length === 0) return;
    const res = runWorkspaceReleasePipeline(
      stagedFiles,
      catalog,
      catalogPacks,
      codeBoundIds,
      preflightResult,
    );
    if (refusePrune?.(res.prunedIds)) return;
    for (const id of res.prunedIds) {
      onRevertFile(id);
    }
    if (res.updatedDocs.length > 0) {
      if (onApplyBatchEdits(
        res.updatedDocs.map((u) => ({ id: u.id, nextDoc: u.nextDoc })),
        res.summary,
      ) === false) return;
    }
    for (const id of res.snapshotsEnabledIds) {
      onToggleHistorical(id, true);
    }
    branchSlug = res.suggestedBranchSlug;
    prTitle = res.suggestedTitle;
    prBody = res.composedPrBody;
    localNotice = res.summary;
    onStatus?.(res.summary);
  }
  let batchMacroKind = $state<BatchMacroKind>("scale_goods_prices");
  let batchDeltaPct = $state<number>(10);
  let batchFilterText = $state<string>("");
  let selectedBundleId = $state<BatchBundlePresetId | null>(null);

  const activeMacroOption = $derived(
    BATCH_MACRO_OPTIONS.find((o) => o.kind === batchMacroKind) ?? BATCH_MACRO_OPTIONS[0]!,
  );
  const batchPreview = $derived(
    showBatchTools
      ? previewBatchMacro(stagedFiles, {
          kind: batchMacroKind,
          deltaPct: batchDeltaPct,
          filterText: batchFilterText,
        })
      : null,
  );
  const bundlePreview = $derived(
    showBatchTools && selectedBundleId
      ? previewBatchBundle(stagedFiles, selectedBundleId, batchFilterText)
      : null,
  );
  const batchSafetyGuard = $derived(
    batchPreview && batchPreview.affectedFiles.length > 0
      ? evaluateBatchSafetyGuard(stagedFiles, batchPreview.affectedFiles, catalog)
      : null,
  );
  const bundleSafetyGuard = $derived(
    bundlePreview && bundlePreview.affectedFiles.length > 0
      ? evaluateBatchSafetyGuard(stagedFiles, bundlePreview.affectedFiles, catalog)
      : null,
  );

  function applyBatchBundle(): void {
    if (!bundlePreview || bundlePreview.affectedFiles.length === 0 || !onApplyBatchEdits) return;
    if (onApplyBatchEdits(
      bundlePreview.affectedFiles.map((f) => ({ id: f.id, nextDoc: f.nextDoc })),
      bundlePreview.summary,
    ) === false) return;
    localNotice = `Applied balance bundle: ${bundlePreview.summary}`;
  }

  function applyBatchBundleWithHeal(): void {
    if (!bundlePreview || bundlePreview.affectedFiles.length === 0 || !onApplyBatchEdits) return;
    const res = applyBatchWithRegressionHeal(stagedFiles, bundlePreview.affectedFiles, catalog);
    if (onApplyBatchEdits(
      res.finalUpdates.map((f) => ({ id: f.id, nextDoc: f.nextDoc })),
      res.summary,
    ) === false) return;
    localNotice = res.summary;
    onStatus?.(res.summary);
  }

  function applyBatchPreview(): void {
    if (!batchPreview || batchPreview.affectedFiles.length === 0 || !onApplyBatchEdits) return;
    if (onApplyBatchEdits(
      batchPreview.affectedFiles.map((f) => ({ id: f.id, nextDoc: f.nextDoc })),
      batchPreview.summary,
    ) === false) return;
    localNotice = `Applied batch macro: ${batchPreview.summary}`;
  }

  function applyBatchPreviewWithHeal(): void {
    if (!batchPreview || batchPreview.affectedFiles.length === 0 || !onApplyBatchEdits) return;
    const res = applyBatchWithRegressionHeal(stagedFiles, batchPreview.affectedFiles, catalog);
    if (onApplyBatchEdits(
      res.finalUpdates.map((f) => ({ id: f.id, nextDoc: f.nextDoc })),
      res.summary,
    ) === false) return;
    localNotice = res.summary;
    onStatus?.(res.summary);
  }

  async function copyBatchPreview(): Promise<void> {
    if (!batchPreview) return;
    const text = formatBatchPreviewSummary(batchPreview);
    try {
      await navigator.clipboard?.writeText(text);
      localNotice = "Copied batch rebalance preview to clipboard.";
    } catch {
      localNotice = "Clipboard unavailable for batch preview.";
    }
  }

  let selectedId = $state<string>("");
  let stagedFilterQuery = $state<string>("");
  let stagedStatusFilter = $state<StagedStatusFilter>("all");
  let diffChangesOnly = $state<boolean>(false);
  let diffSearchQuery = $state<string>("");
  let branchSlug = $state<string>("content-update");
  let prTitle = $state<string>("feat(content): Content Studio update");
  let prBody = $state<string>("Authored and digest-signed via RustMUSH Content Studio.");
  let baseBranch = $state<string>("main");
  let prToken = $state<string>("");

  const prWavePlan = $derived(
    planWorkspacePrWaves(stagedFiles, {
      maxFilesPerWave: waveMaxFiles,
      splitByDomain: waveSplitByDomain,
      baseBranch,
    }),
  );
  const prWaveStackExport = $derived(
    buildWorkspacePrWaveStackExport(stagedFiles, {
      maxFilesPerWave: waveMaxFiles,
      splitByDomain: waveSplitByDomain,
      baseBranch,
    }),
  );

  async function copyPrWaveArtifact(content: string, label: string): Promise<void> {
    if (typeof navigator !== "undefined" && navigator.clipboard?.writeText) {
      try {
        await navigator.clipboard.writeText(content);
        waveCopyNote = `Copied ${label}`;
        return;
      } catch {
        // fall through
      }
    }
    waveCopyNote = `Generated ${label}`;
  }

  async function copyPrWavePlanMarkdown(): Promise<void> {
    await copyPrWaveArtifact(prWavePlan.markdownPlan, "PR Wave Plan (.md)");
  }

  let repoStatus = $state<RepoStatusResponse | null>(null);
  let preflightResult = $state<PreflightContentPrResponse | null>(null);
  let prResponse = $state<SubmitContentPrResponse | null>(null);
  // The files that the last answer refused because the base branch has moved on from their baseline.
  let driftedFiles = $state<PreflightFileReport[]>([]);
  let busy = $state<boolean>(false);
  let confirmPrArmed = $state<boolean>(false);
  let localNotice = $state<string>("");
  let localError = $state<string>("");
  let snapshotFileInput = $state<HTMLInputElement | null>(null);

  const workspacePreflightKey = $derived(
    `${baseBranch}|${stagedFiles
      .map(
        (f) =>
          `${f.id}:${f.repoPath}:${f.checked}:${f.digest ?? ""}:${f.preserveHistorical}:${formatStagedFileContent(f.repoPath, f.currentDoc)}`,
      )
      .join("|")}`,
  );
  let lastPreflightKey = "";

  $effect(() => {
    const key = workspacePreflightKey;
    if (key !== lastPreflightKey) {
      lastPreflightKey = key;
      preflightResult = null;
      driftedFiles = [];
      confirmPrArmed = false;
    }
  });

  let lastAppliedPreferredId = "";
  $effect(() => {
    if (
      preferredSelectedId &&
      preferredSelectedId !== lastAppliedPreferredId &&
      stagedFiles.some((f) => f.id === preferredSelectedId)
    ) {
      lastAppliedPreferredId = preferredSelectedId;
      selectedId = preferredSelectedId;
    }
  });

  $effect(() => {
    if (stagedFiles.length === 0) {
      selectedId = "";
    } else if (!stagedFiles.some((f) => f.id === selectedId)) {
      selectedId = stagedFiles[0]!.id;
    }
  });

  const activeFile = $derived<StagedWorkspaceFile | null>(
    stagedFiles.find((f) => f.id === selectedId) ?? stagedFiles[0] ?? null,
  );

  const activeDiff = $derived<UnifiedDiffSummary | null>(
    activeFile
      ? computeUnifiedDiff(
          activeFile.baselineDoc
            ? formatStagedFileContent(activeFile.repoPath, activeFile.baselineDoc)
            : "",
          formatStagedFileContent(activeFile.repoPath, activeFile.currentDoc),
          activeFile.repoPath,
        )
      : null,
  );

  const visibleDiffLines = $derived(
    activeDiff
      ? filterUnifiedDiffLines(activeDiff.lines, {
          changesOnly: diffChangesOnly,
          searchQuery: diffSearchQuery,
        })
      : [],
  );

  const activeSemantic = $derived<SemanticDiffReport | null>(
    activeFile ? computeSemanticDiff(activeFile.baselineDoc, activeFile.currentDoc, 40) : null,
  );
  const breakingChangeAudit = $derived(
    stagedFiles.length > 0 ? classifyWorkspaceBreakingChanges(stagedFiles) : null,
  );

  const releaseImpact = $derived(
    analyzePrReleaseImpact(stagedFiles, catalogPacks, codeBoundIds, preflightResult),
  );
  const releaseDossier = $derived(
    showReleaseDossier && stagedFiles.length > 0
      ? buildWorkspaceReleaseDossier(stagedFiles, catalog, {
          catalogPacks,
          codeBoundIds,
          preflight: preflightResult,
          title: prTitle,
          branchSlug,
        })
      : null,
  );
  const dossierDiff = $derived(
    pinnedBaselineDossier && releaseDossier
      ? compareReleaseDossiers(pinnedBaselineDossier, releaseDossier)
      : null,
  );
  const releasePrep = $derived(
    analyzeWorkspaceReleasePrep(stagedFiles, catalogPacks),
  );
  const readinessReport = $derived(releaseImpact.readiness);
  const riskById = $derived(
    new Map(readinessReport.fileRisks.map((fr) => [fr.id, fr])),
  );

  function autoFillPrSummary(): void {
    prBody = buildPrMarkdownSummary(stagedFiles);
    localNotice = "Populated PR description with semantic change summary.";
  }

  function composeReadinessBody(): void {
    prBody = composeStructuredPrBody(
      stagedFiles,
      readinessReport,
      releaseImpact,
      prQualityMarkdown,
    );
    localNotice = "Composed structured PR release notes with domain impact, verification plan, 30-domain quality gate, and readiness checklist.";
  }

  function applySuggestedMetadata(): void {
    const suggested = suggestPrMetadata(stagedFiles);
    branchSlug = suggested.branchSlug;
    prTitle = suggested.title;
    if (prBody === "Authored and digest-signed via RustMUSH Content Studio.") {
      prBody = composeStructuredPrBody(
        stagedFiles,
        readinessReport,
        releaseImpact,
        prQualityMarkdown,
      );
    }
    localNotice = `Suggested branch content-studio/${suggested.branchSlug} and title.`;
  }

  function pruneUnchangedFiles(): void {
    const ids = [...readinessReport.unchangedFileIds];
    if (ids.length === 0 || refusePrune?.(ids)) return;
    for (const id of ids) {
      onRevertFile(id);
    }
    localNotice = `Pruned ${ids.length} unchanged file(s) from Workspace.`;
  }

  function runReleasePrepCascade(): void {
    const res = prepareWorkspaceForPr(stagedFiles, catalogPacks);
    if (!res.prepared) {
      localNotice = res.summary;
      return;
    }
    if (refusePrune?.(res.prunedIds)) return;
    for (const id of res.prunedIds) {
      onRevertFile(id);
    }
    if (res.updatedDocs.length > 0 && onApplyBatchEdits) {
      if (onApplyBatchEdits(
        res.updatedDocs.map((u) => ({ id: u.id, nextDoc: u.nextDoc })),
        res.summary,
      ) === false) return;
    }
    for (const id of res.snapshotsEnabledIds) {
      onToggleHistorical(id, true);
    }
    localNotice = res.summary;
    onStatus?.(res.summary);
  }

  function autoFixReadyIssues(): void {
    if (refusePrune?.(readinessReport.unchangedFileIds)) return;
    const parts: string[] = [];
    if (releaseImpact.latchedMissingSnapshotIds.length > 0) {
      for (const id of releaseImpact.latchedMissingSnapshotIds) {
        onToggleHistorical(id, true);
      }
      parts.push(`enabled Keep -vN on ${releaseImpact.latchedMissingSnapshotIds.length} latched pack(s)`);
    }
    if (readinessReport.unchangedFileIds.length > 0) {
      for (const id of readinessReport.unchangedFileIds) {
        onRevertFile(id);
      }
      parts.push(`pruned ${readinessReport.unchangedFileIds.length} unchanged file(s)`);
    }
    if (onApplyBatchEdits) {
      const synced = syncStagedRequiresVersions(stagedFiles, catalogPacks);
      if (synced.syncedPins > 0 && synced.updates.length > 0) {
        if (onApplyBatchEdits(
          synced.updates.map((u) => ({ id: u.id, nextDoc: u.nextDoc })),
          synced.summary,
        ) === false) return;
        parts.push(`synced ${synced.syncedPins} requires pin(s)`);
      }
    }
    if (parts.length > 0) {
      localNotice = `Auto-remediated workspace: ${parts.join(", ")}.`;
    } else {
      localNotice = "No safe workspace auto-fixes remaining.";
    }
  }

  const unsignedCount = $derived(stagedFiles.filter((f) => !f.checked || f.refusals.length > 0).length);
  const refusedCount = $derived(stagedFiles.filter((f) => f.refusals.length > 0).length);
  const newFileCount = $derived(stagedFiles.filter((f) => f.baselineDoc === null).length);
  const cascadeCount = $derived(stagedFiles.filter((f) => f.cascade).length);
  const prBlockReason = $derived.by<string | null>(() => {
    if (stagedFiles.length === 0) return "Stage at least one edited content file first.";
    if (refusedCount > 0) return `Resolve ${refusedCount} refused file(s) before opening a PR.`;
    if (unsignedCount > 0) return `Run Check & Sign All on ${unsignedCount} unsigned file(s) before opening a PR.`;
    if (readinessReport.blockCount > 0) {
      const blocked = readinessReport.gates.find((g) => g.status === "block");
      return blocked ? `${blocked.label}: ${blocked.detail}` : "Resolve blocked readiness gates before opening a PR.";
    }
    return null;
  });
  const canOpenPr = $derived(!busy && prBlockReason === null);
  const newPackSnippets = $derived(buildNewPackRegistrationSummary(stagedFiles));
  const prPayloadAudit = $derived.by(() =>
    stagedFiles.length > 0
      ? verifyPrFilePayloads(buildStagedPrFiles(stagedFiles), {
          allowlist: repoStatus?.allowlist,
          maxFileBytes: repoStatus?.max_file_bytes,
          maxPrFiles: repoStatus?.max_pr_files,
        })
      : null,
  );
  const filteredStagedFiles = $derived.by(() =>
    filterStagedFiles(stagedFiles, stagedFilterQuery, stagedStatusFilter),
  );

  function classifyServerDiffLine(line: string): "add" | "del" | "meta" | "context" {
    if (line.startsWith("+++") || line.startsWith("---") || line.startsWith("@@") || line.startsWith("diff ")) {
      return "meta";
    }
    if (line.startsWith("+")) return "add";
    if (line.startsWith("-")) return "del";
    return "context";
  }

  async function copyTextToClipboard(text: string, successMessage: string): Promise<void> {
    if (!text) return;
    if (typeof navigator !== "undefined" && navigator.clipboard?.writeText) {
      try {
        await navigator.clipboard.writeText(text);
        localError = "";
        localNotice = successMessage;
      } catch (err) {
        localError =
          err instanceof Error
            ? `Clipboard write failed: ${err.message}`
            : "Clipboard write failed.";
      }
    } else {
      localError = "Clipboard API unavailable in this browser.";
    }
  }

  const preflightByPath = $derived.by(() => {
    const map = new Map<string, PreflightFileReport>();
    if (preflightResult) {
      for (const f of preflightResult.files) map.set(f.path, f);
    }
    return map;
  });

  async function runPreflightCheck(): Promise<void> {
    if (busy) return;
    busy = true;
    localError = "";
    localNotice = "";
    const runKey = workspacePreflightKey;
    const files = await buildPreflightPrFilesAsync(stagedFiles);
    const res = await preflightFn(prToken, {
      base_branch: baseBranch,
      files,
    });
    busy = false;
    if (!res.ok) {
      localError = res.error;
      onError?.(res.error);
      return;
    }
    if (runKey !== workspacePreflightKey) {
      return;
    }
    preflightResult = res.data;
    driftedFiles = res.data.files.filter((f) => f.status === "upstream_drift");
    if (res.data.has_conflicts) {
      localError = `Upstream drift detected against ${res.data.base_branch} @ ${res.data.base_sha}. Reload or reconcile drifted files before opening PR.`;
    } else if (res.data.has_errors) {
      const refused = res.data.files.find((f) => f.status === "invalid");
      localError = `Preflight refused ${refused?.path}: ${refused?.detail}`;
    } else {
      localNotice = `Preflight clean against ${res.data.base_branch} @ ${res.data.base_sha} (${res.data.studio_branches.length} open studio branch(es)).`;
    }
    onStatus?.(localNotice || localError);
  }

  function adoptBase(): void {
    if (!onAdoptBase) return;
    localNotice = onAdoptBase(driftedFiles);
    localError = "";
    driftedFiles = [];
    preflightResult = null;
    confirmPrArmed = false;
  }

  function buildPayloadFiles(): Array<{ path: string; content: string }> {
    return buildStagedPrFiles(stagedFiles);
  }

  async function refreshRepoStatus(): Promise<void> {
    busy = true;
    localError = "";
    const res = await fetchContentRepoStatus(prToken);
    busy = false;
    if (!res.ok) {
      localError = res.error;
      onError?.(res.error);
      return;
    }
    repoStatus = res.data;
    if (res.data.base_branch) baseBranch = res.data.base_branch;
    localNotice = res.data.enabled
      ? `Source tree connected (${res.data.base_branch} @ ${res.data.head_sha ?? "HEAD"}, push=${res.data.push_enabled ? "on" : "local-branch"}).`
      : "Server source-tree PR coordinator is disabled; use Offline PR Bundle below.";
  }

  async function runPrSubmission(dryRun: boolean): Promise<void> {
    if (busy) return;
    if (stagedFiles.length === 0) {
      localError = "Stage at least one edited content file first.";
      return;
    }
    if (!dryRun && prBlockReason !== null) {
      confirmPrArmed = false;
      localError = prBlockReason;
      onError?.(prBlockReason);
      return;
    }
    if (!dryRun && !confirmPrArmed) {
      confirmPrArmed = true;
      localError = "";
      localNotice = `Ready to commit ${stagedFiles.length} signed file(s) to content-studio/${branchSlug} against ${baseBranch}. Click Confirm Create Branch & Open PR to proceed.`;
      return;
    }
    confirmPrArmed = false;
    busy = true;
    localError = "";
    localNotice = "";
    driftedFiles = [];
    const runKey = workspacePreflightKey;
    const res = await submitPrFn(prToken, {
      branch_slug: branchSlug,
      title: prTitle,
      body: prBody,
      base_branch: baseBranch,
      dry_run: dryRun,
      files: await buildPreflightPrFilesAsync(stagedFiles),
    });
    busy = false;
    if (!res.ok) {
      localError = res.error;
      if (runKey === workspacePreflightKey) driftedFiles = res.files ?? [];
      onError?.(res.error);
      return;
    }
    prResponse = res.data;
    localNotice = dryRun
      ? `Dry-run diff generated (${res.data.files_changed.length} file(s) changed on ${res.data.base_branch}).`
      : res.data.pr_url
        ? `Opened PR on ${res.data.branch}: ${res.data.pr_url}`
        : `Committed ${res.data.files_changed.length} file(s) to branch ${res.data.branch} (${res.data.commit_sha?.slice(0, 8)}).`;
    onStatus?.(localNotice);
  }

  function downloadOfflineBundle(): void {
    const files = buildPayloadFiles();
    if (files.length === 0 || typeof document === "undefined") return;
    const { bundleJson } = buildOfflinePrBundle(files, {
      branchSlug,
      title: prTitle,
      body: prBody,
      baseBranch,
    });
    const blob = new Blob([bundleJson], { type: "application/json" });
    const url = URL.createObjectURL(blob);
    const a = document.createElement("a");
    a.href = url;
    a.download = "content-studio-pr-bundle.json";
    a.click();
    URL.revokeObjectURL(url);
    localNotice = `Downloaded content-studio-pr-bundle.json (${files.length} file(s)).`;
  }

  async function copyApplyCommands(): Promise<void> {
    const files = buildPayloadFiles();
    if (files.length === 0) return;
    const { applyScript } = buildOfflinePrBundle(files, {
      branchSlug,
      title: prTitle,
      body: prBody,
      baseBranch,
    });
    if (typeof navigator !== "undefined" && navigator.clipboard?.writeText) {
      try {
        await navigator.clipboard.writeText(applyScript);
        localError = "";
        localNotice = "Copied git branch + gh pr create commands to clipboard.";
      } catch (err) {
        localError =
          err instanceof Error
            ? `Clipboard write failed: ${err.message}`
            : "Clipboard write failed; use Download PR Bundle instead.";
      }
    } else {
      localError = "Clipboard API unavailable in this browser; use Download PR Bundle instead.";
    }
  }

  async function handleSnapshotFileSelected(e: Event): Promise<void> {
    const input = e.currentTarget as HTMLInputElement;
    const file = input.files?.[0];
    if (!file || !onImportSnapshot) return;
    try {
      const text = await file.text();
      onImportSnapshot(text);
      localError = "";
      localNotice = `Loaded workspace snapshot file ${file.name}.`;
    } catch (err) {
      localError =
        err instanceof Error
          ? `Failed to read snapshot file: ${err.message}`
          : "Failed to read snapshot file.";
    } finally {
      input.value = "";
    }
  }
</script>

<div class="workspace-pr">
  <div class="ws-toolbar">
    <div>
      <strong>Source-Tree Workspace ({stagedFiles.length} staged file{stagedFiles.length === 1 ? "" : "s"})</strong>
      {#if unsignedCount > 0}
        <span class="badge warn">{unsignedCount} unchecked</span>
      {:else if stagedFiles.length > 0}
        <span class="badge ok">All Signed</span>
      {/if}
    </div>
    <div class="ws-actions">
      <button
        type="button"
        class="primary-btn"
        disabled={checkingAll || stagedFiles.length === 0}
        onclick={() => void onCheckAll()}
      >
        {checkingAll ? "Checking All..." : "Check & Sign All"}
      </button>
      <button type="button" disabled={busy} onclick={() => void refreshRepoStatus()}>
        Check Repo Connection
      </button>
      <button type="button" disabled={busy} onclick={() => void runPreflightCheck()}>
        Preflight Drift Check
      </button>
      <button type="button" disabled={stagedFiles.length === 0} onclick={downloadOfflineBundle}>
        Download PR Bundle
      </button>
      <button type="button" disabled={stagedFiles.length === 0} onclick={() => void copyApplyCommands()}>
        Copy PR Commands
      </button>
      <button
        type="button"
        disabled={stagedFiles.length === 0}
        onclick={() =>
          void copyTextToClipboard(
            buildCombinedUnifiedDiff(stagedFiles),
            `Copied combined unified diff for ${stagedFiles.length} staged file(s).`,
          )}
      >
        Copy Combined Diff
      </button>
      {#if onRevertAll}
        <button
          type="button"
          class="danger-btn"
          disabled={stagedFiles.length === 0}
          onclick={() => {
            onRevertAll();
            preflightResult = null;
            prResponse = null;
            localNotice = "Cleared all staged files from Workspace.";
          }}
        >
          Revert All
        </button>
      {/if}
      {#if onApplyBatchEdits}
        <button
          type="button"
          disabled={stagedFiles.length === 0}
          onclick={() => (showBatchTools = !showBatchTools)}
        >
          {showBatchTools ? "Hide Batch Macros" : "Batch Macros"}
        </button>
      {/if}
      <button
        type="button"
        disabled={stagedFiles.length === 0}
        onclick={() => (showDependencyDag = !showDependencyDag)}
      >
        {showDependencyDag ? "Hide Dependency Graph" : "Dependency Graph"}
      </button>
      {#if stagedFiles.length > 0}
        <button
          type="button"
          data-testid="workspace-quality-pill"
          onclick={() => (showQualityRollup = !showQualityRollup)}
        >
          Quality {qualityRollup.overallGrade} ({qualityRollup.overallScore}% · {qualityRollup.passingFiles}/{qualityRollup.auditedFiles} ready{#if qualityDelta.hasRegressions} · {qualityDelta.regressedCount} regr{:else if qualityDelta.comparedFiles > 0} · {qualityDelta.netScoreDelta >= 0 ? `+${qualityDelta.netScoreDelta}` : qualityDelta.netScoreDelta}Δ{/if})
        </button>
        {#if qualityRollup.healableFiles > 0 && onApplyBatchEdits}
          <button
            type="button"
            class="primary-btn"
            data-testid="workspace-heal-all-btn"
            onclick={applyWorkspaceQualityHeal}
          >
            Heal All Packs ({qualityRollup.healableFiles})
          </button>
        {/if}
        {#if (qualityRollup.healableFiles > 0 || releasePrep.needsAutoPrep) && onApplyBatchEdits}
          <button
            type="button"
            class="primary-btn"
            data-testid="workspace-release-pipeline-btn"
            onclick={applyFullReleasePipeline}
          >
            Heal &amp; Prepare PR
          </button>
        {/if}
        {#if crossPackAudit.totalLinksChecked > 0}
          <button
            type="button"
            data-testid="workspace-cross-pack-pill"
            onclick={() => (showCrossPackRefs = !showCrossPackRefs)}
          >
            Refs {crossPackAudit.grade} ({crossPackAudit.clean ? `${crossPackAudit.totalLinksChecked} ok` : `${crossPackAudit.brokenLinksCount} broken`})
          </button>
          {#if crossPackSyncCount > 0 && onApplyBatchEdits}
            <button
              type="button"
              class="primary-btn"
              data-testid="workspace-cross-pack-sync-btn"
              onclick={applyCrossPackRefSync}
            >
              Sync Cross-Pack Refs ({crossPackSyncCount})
            </button>
          {/if}
        {/if}
        <button
          type="button"
          data-testid="workspace-dossier-btn"
          onclick={() => (showReleaseDossier = !showReleaseDossier)}
        >
          {showReleaseDossier ? "Hide Dossier" : "Release Dossier"}
        </button>
        <button
          type="button"
          data-testid="workspace-pr-waves-btn"
          onclick={() => (showPrWavePlanner = !showPrWavePlanner)}
        >
          {showPrWavePlanner ? "Hide PR Waves" : `PR Waves (${prWavePlan.totalWaves})`}
        </button>
      {/if}
      {#if onExportSnapshot}
        <button type="button" disabled={stagedFiles.length === 0} onclick={onExportSnapshot}>
          Save Snapshot
        </button>
      {/if}
      {#if onImportSnapshot}
        <button type="button" onclick={() => onImportSnapshot()}>
          Restore Snapshot
        </button>
        <button type="button" onclick={() => snapshotFileInput?.click()}>
          Import Snapshot File
        </button>
        <input
          bind:this={snapshotFileInput}
          type="file"
          accept=".json,application/json"
          aria-label="Import workspace snapshot file"
          class="sr-file-input"
          onchange={(e) => void handleSnapshotFileSelected(e)}
        />
      {/if}
    </div>
  </div>

  {#if localError}
    <div class="ws-banner err" role="alert">{localError}</div>
  {/if}
  {#if driftedFiles.length > 0 && onAdoptBase}
    <div class="ws-banner">
      The base branch has another text of {driftedFiles.length} file(s) than the one you started from. This also happens
      after your own pull request is merged.
      <button type="button" onclick={adoptBase}>Compare With Base Branch</button>
    </div>
  {/if}
  {#if localNotice}
    <div class="ws-banner ok">{localNotice}</div>
  {/if}

  {#if executiveCatalogMatrix.evaluatedDomainCount > 0}
    <div class="batch-box" data-testid="workspace-executive-matrix-bar" aria-label="Executive multi-domain catalog matrix">
      <div class="ws-toolbar">
        <strong>
          Executive Catalog Matrix: Grade {executiveCatalogMatrix.grade} ({executiveCatalogMatrix.executiveScore}%)
        </strong>
        <span>
          {executiveCatalogMatrix.evaluatedDomainCount}/{executiveCatalogMatrix.totalSupportedDomains} domains · {executiveCatalogMatrix.passingDomainCount} ready · {executiveCatalogMatrix.warningDomainCount} warn · {executiveCatalogMatrix.blockedDomainCount} blocked · {executiveCatalogMatrix.totalErrors}e/{executiveCatalogMatrix.totalWarnings}w
        </span>
        <div class="ws-actions">
          <button
            type="button"
            class="mini-auto-btn"
            data-testid="copy-executive-dossier-md-btn"
            onclick={() => void copyExecutiveDossierMarkdown()}
          >
            Copy Executive Dossier (.md)
          </button>
          <button
            type="button"
            class="mini-auto-btn"
            data-testid="append-executive-dossier-btn"
            onclick={() => {
              const md = executiveCatalogMatrix.markdownDossier;
              prBody = prBody ? `${prBody}\n\n${md}` : md;
              localNotice = "Appended Executive Catalog Matrix Dossier to PR description.";
            }}
          >
            Append Dossier to PR Body
          </button>
          {#if executiveDossierCopyNote}
            <span data-testid="executive-dossier-copy-note">{executiveDossierCopyNote}</span>
          {/if}
        </div>
      </div>
      <div class="stage-filter-pills">
        {#each executiveCatalogMatrix.domains as dom (dom.domainId)}
          <span
            class="badge"
            class:ok={dom.status === "ready"}
            class:warn={dom.status !== "ready"}
            data-testid="executive-domain-chip"
          >
            {dom.label}: {dom.grade} ({dom.score}% · {dom.errorCount}e/{dom.warningCount}w)
          </span>
        {/each}
      </div>
      {#if executiveMatrixDelta.gateVerdict !== "NO_COMPARISON"}
        <div class="ws-toolbar" data-testid="executive-matrix-delta-bar">
          <span>{executiveMatrixDelta.summary}</span>
          <div class="ws-actions">
            <button
              type="button"
              class="mini-auto-btn"
              data-testid="copy-executive-delta-md-btn"
              onclick={() => void copyExecutiveDeltaMarkdown()}
            >
              Copy Executive Delta (.md)
            </button>
            <button
              type="button"
              class="mini-auto-btn"
              data-testid="append-executive-delta-btn"
              onclick={() => {
                const md = executiveMatrixDelta.markdownDeltaReport;
                prBody = prBody ? `${prBody}\n\n${md}` : md;
                localNotice = "Appended Cross-Domain Executive Matrix Regression Gate to PR description.";
              }}
            >
              Append Delta to PR Body
            </button>
          </div>
        </div>
      {/if}
      {#if executiveCatalogMatrix.remediationPlan.length > 0}
        <div class="batch-preview-list" data-testid="executive-remediation-plan">
          <div class="ws-toolbar">
            <span>
              <strong>Remediation Plan ({executiveCatalogMatrix.remediationPlan.length}):</strong>
              {executiveCatalogMatrix.autoHealableActionCount} auto-healable · {executiveCatalogMatrix.manualActionCount} manual
            </span>
            {#if executiveCatalogMatrix.autoHealableActionCount > 0 && onApplyBatchEdits}
              <button
                type="button"
                class="mini-auto-btn"
                data-testid="executive-remediation-heal-btn"
                onclick={applyWorkspaceQualityHeal}
              >
                Run Auto-Heal ({executiveCatalogMatrix.autoHealableActionCount})
              </button>
            {/if}
          </div>
          {#each executiveCatalogMatrix.remediationPlan.slice(0, 5) as act, idx (`${act.domainId}-${act.targetId}-${act.code}-${idx}`)}
            <div class="batch-preview-row" data-testid="executive-remediation-row">
              <span class="badge" class:warn={act.priority === "critical"}>{act.priority}</span>
              <span class="badge" class:ok={act.autoHealable}>{act.autoHealable ? "auto-heal" : "manual"}</span>
              <span>[{act.domainLabel}]</span>
              <span>{act.recommendedStep}</span>
            </div>
          {/each}
        </div>
      {/if}
    </div>
  {/if}

  {#if breakingChangeAudit}
    <div class="batch-box" data-testid="workspace-breaking-change-audit">
      <div class="ws-toolbar">
        <strong>Migration Risk &amp; SemVer:</strong>
        <span>{breakingChangeAudit.summary}</span>
        <button
          type="button"
          data-testid="copy-reviewer-checklist-btn"
          onclick={() =>
            void copyTextToClipboard(
              formatWorkspaceMigrationMarkdown(breakingChangeAudit),
              "Copied Migration Risk & Reviewer Checklist Markdown to clipboard.",
            )}
        >
          Copy Reviewer Checklist
        </button>
        <button
          type="button"
          data-testid="append-checklist-btn"
          onclick={() => {
            const md = formatWorkspaceMigrationMarkdown(breakingChangeAudit);
            prBody = prBody ? `${prBody}\n\n${md}` : md;
            localNotice = "Appended Migration Risk & Reviewer Checklist to PR description.";
          }}
        >
          Append to PR Body
        </button>
      </div>
      {#if breakingChangeAudit.hazards.length > 0}
        <ul class="sem-hazard-list">
          {#each breakingChangeAudit.hazards.slice(0, 5) as hz, idx (`${hz.code}-${hz.fileId}-${hz.path}-${idx}`)}
            <li>
              <strong>[{hz.severity}] {hz.code}</strong>: {hz.message}
            </li>
          {/each}
        </ul>
      {/if}
    </div>
  {/if}

  {#if prPayloadAudit}
    <div class="batch-box" data-testid="pr-payload-verifier">
      <div class="ws-toolbar">
        <strong>Source-Tree PR Payload Gate:</strong>
        <span>{prPayloadAudit.summary}</span>
      </div>
      {#if prPayloadAudit.findings.length > 0}
        <ul class="sem-hazard-list">
          {#each prPayloadAudit.findings.slice(0, 5) as pf, idx (`${pf.code}-${pf.path}-${idx}`)}
            <li>
              <strong>[{pf.severity}] {pf.code}</strong>: {pf.message}
            </li>
          {/each}
        </ul>
      {/if}
    </div>
  {/if}

  {#if showReleaseDossier && releaseDossier}
    <div class="batch-box" data-testid="workspace-dossier-drawer" aria-label="Unified Content Studio Release Dossier">
      <div class="ws-toolbar">
        <strong>{releaseDossier.summary}</strong>
        <button
          type="button"
          data-testid="dossier-copy-md-btn"
          onclick={() =>
            void copyTextToClipboard(
              releaseDossier.releaseNotesMarkdown,
              "Copied Release Dossier Markdown to clipboard.",
            )}
        >
          Copy Release Notes (.md)
        </button>
        <button
          type="button"
          data-testid="dossier-copy-json-btn"
          onclick={() =>
            void copyTextToClipboard(
              releaseDossier.auditManifestJson,
              "Copied Release Audit Manifest JSON to clipboard.",
            )}
        >
          Copy Audit Manifest (.json)
        </button>
        <button
          type="button"
          data-testid="dossier-copy-script-btn"
          onclick={() =>
            void copyTextToClipboard(
              releaseDossier.offlineApplyScript,
              "Copied Offline Apply Script (.mjs) to clipboard.",
            )}
        >
          Copy Offline Apply Script (.mjs)
        </button>
        <button
          type="button"
          data-testid="dossier-pin-baseline-btn"
          onclick={() => {
            pinnedBaselineDossier = toReleaseDossierSnapshot(releaseDossier);
            localNotice = `Pinned Release Dossier baseline (Grade ${releaseDossier.releaseGrade} ${releaseDossier.releaseScore}%).`;
          }}
        >
          {pinnedBaselineDossier ? "Update Baseline" : "Pin Baseline"}
        </button>
        {#if dossierDiff}
          <button
            type="button"
            data-testid="dossier-copy-diff-btn"
            onclick={() =>
              void copyTextToClipboard(
                dossierDiff.markdownChangelog,
                "Copied Release Dossier Revision Diff to clipboard.",
              )}
          >
            Copy Revision Diff (.md)
          </button>
        {/if}
      </div>
      {#if dossierDiff}
        <div class="batch-preview-row" data-testid="dossier-revision-diff-panel">
          <span class="badge" class:warn={dossierDiff.revisionVerdict === "regressed"}>
            {dossierDiff.revisionVerdict}
          </span>
          <span>{dossierDiff.summary}</span>
        </div>
      {/if}
      {#if releaseDossier.blockerReasons.length > 0}
        <div class="batch-preview-list">
          {#each releaseDossier.blockerReasons as br, idx (idx)}
            <div class="batch-preview-row">
              <span class="badge warn">blocker</span>
              <span>{br}</span>
            </div>
          {/each}
        </div>
      {/if}
      <div class="batch-preview-list">
        {#each releaseDossier.files as df (df.path)}
          <div class="batch-preview-row">
            <code>{df.path}</code>
            <span>{df.bytes} B</span>
            <span>fnv1a32={df.fnv1a32}</span>
            {#if df.isHistoricalSnapshot}
              <span class="badge">snapshot</span>
            {/if}
          </div>
        {/each}
      </div>
    </div>
  {/if}

  {#if showCrossPackRefs && stagedFiles.length > 0}
    <div class="batch-box" data-testid="workspace-cross-pack-drawer" aria-label="Cross-pack staged reference consistency">
      <div class="ws-toolbar">
        <strong>
          Cross-Pack Reference Consistency: Grade {crossPackAudit.grade} ({crossPackAudit.consistencyScore}% · {crossPackAudit.totalLinksChecked} link(s) checked · {crossPackAudit.brokenLinksCount} broken{#if crossPackAudit.causedByStagedEditCount > 0} · {crossPackAudit.causedByStagedEditCount} from staged edits{/if})
        </strong>
        {#if crossPackSyncCount > 0 && onApplyBatchEdits}
          <button
            type="button"
            class="primary-btn"
            data-testid="workspace-drawer-cross-pack-sync-btn"
            onclick={applyCrossPackRefSync}
          >
            Sync Cross-Pack Refs ({crossPackSyncCount})
          </button>
        {/if}
      </div>
      {#if crossPackAudit.findings.length === 0}
        <p class="ws-muted">{crossPackAudit.summary}</p>
      {:else}
        <div class="batch-preview-list">
          {#each crossPackAudit.findings as f, idx (idx)}
            <div class="batch-preview-row" data-testid={`workspace-cross-pack-finding-${idx}`}>
              <button type="button" onclick={() => onSelectFile(f.sourceFileId)}>
                {f.sourceFileId}
              </button>
              <span>[{f.code}]</span>
              {#if f.causedByStagedEdit}
                <span class="badge warn">staged rename/delete</span>
              {/if}
              <span>{f.message}</span>
              {#if f.suggestedTarget}
                <span>-&gt; {f.suggestedTarget}</span>
              {:else if f.candidates.length > 0 && onApplyBatchEdits}
                <select
                  aria-label={`Choose a target for ${f.sourceEntryId}`}
                  value={crossPackChoices[crossPackFindingKey(f)] ?? ""}
                  onchange={(e) => (crossPackChoices[crossPackFindingKey(f)] = e.currentTarget.value)}
                >
                  <option value="">Choose a target…</option>
                  {#each f.candidates as c (c)}
                    <option value={c}>{c}</option>
                  {/each}
                </select>
              {/if}
            </div>
          {/each}
        </div>
      {/if}
    </div>
  {/if}

  {#if showQualityRollup && stagedFiles.length > 0}
    <div class="batch-box" data-testid="workspace-quality-drawer" aria-label="Cross-workspace multi-pack content quality rollup">
      <div class="ws-toolbar">
        <strong>
          Content Quality Rollup: Grade {qualityRollup.overallGrade} ({qualityRollup.overallScore}% · {qualityRollup.readyForRelease ? "Ready for PR" : `${qualityRollup.blockedFiles} Blocked`}) · {qualityRollup.auditedFiles} audited · {qualityRollup.totalErrors} err · {qualityRollup.totalWarnings} warn{#if qualityDelta.comparedFiles > 0} · Delta {qualityDelta.netScoreDelta >= 0 ? `+${qualityDelta.netScoreDelta}` : qualityDelta.netScoreDelta} ({qualityDelta.improvedCount} improved, {qualityDelta.regressedCount} regressed){/if}
        </strong>
        <div class="ws-actions">
          {#if (qualityRollup.healableFiles > 0 || releasePrep.needsAutoPrep) && onApplyBatchEdits}
            <button
              type="button"
              class="primary-btn"
              data-testid="workspace-drawer-release-pipeline-btn"
              onclick={applyFullReleasePipeline}
            >
              Heal &amp; Prepare PR
            </button>
          {/if}
          {#if qualityRollup.healableFiles > 0 && onApplyBatchEdits}
            <button
              type="button"
              class="primary-btn"
              data-testid="workspace-drawer-heal-all-btn"
              onclick={applyWorkspaceQualityHeal}
            >
              Heal All Staged Packs ({qualityRollup.healableFiles})
            </button>
          {/if}
          <button
            type="button"
            onclick={() =>
              void copyTextToClipboard(
                prQualityMarkdown,
                "Copied Workspace Content Quality Rollup & Delta markdown to clipboard.",
              )}
          >
            Copy Quality Summary
          </button>
        </div>
      </div>
      <div class="batch-preview-list">
        {#each qualityRollup.rows as row (row.id)}
          {@const deltaRow = qualityDeltaById.get(row.id)}
          <div class="batch-preview-row" data-testid={`workspace-quality-row-${row.id}`}>
            <button type="button" onclick={() => onSelectFile(row.id)}>
              {row.id}
            </button>
            <span>[{row.domain}]</span>
            <strong>Grade {row.grade} ({row.readinessScore}%)</strong>
            {#if deltaRow && deltaRow.supported && deltaRow.hasBaseline}
              <span data-testid={`workspace-delta-${row.id}`}>
                {deltaRow.baselineScore}% -&gt; {deltaRow.currentScore}% ({deltaRow.scoreDelta >= 0 ? `+${deltaRow.scoreDelta}` : deltaRow.scoreDelta} {deltaRow.trend})
              </span>
            {:else if deltaRow && deltaRow.supported && !deltaRow.hasBaseline}
              <span data-testid={`workspace-delta-${row.id}`}>New ({deltaRow.currentScore}%)</span>
            {/if}
            <span>{row.supported ? (row.readyForRelease ? "Ready" : "Blocked") : "Generic"}</span>
            <span>{row.errorCount}e / {row.warningCount}w</span>
            <span>{row.nextAction}</span>
          </div>
        {/each}
      </div>
    </div>
  {/if}

  {#if showPrWavePlanner && stagedFiles.length > 0}
    <div class="batch-box" data-testid="workspace-pr-waves-panel">
      <div class="batch-controls">
        <strong>
          PR Wave Planner: Grade {prWavePlan.grade} ({prWavePlan.planScore}%)
        </strong>
        <span>
          {prWavePlan.totalFiles} file(s) -> {prWavePlan.totalWaves} wave(s) ({prWavePlan.independentWaveCount} parallel, {prWavePlan.stackedWaveCount} stacked · {prWavePlan.readyWaveCount}/{prWavePlan.totalWaves} ready)
        </span>
        <label class="batch-field pct-field">
          <span>Max/Wave</span>
          <input
            type="number"
            min="1"
            max="32"
            aria-label="Max files per PR wave"
            bind:value={waveMaxFiles}
          />
        </label>
        <label class="batch-field">
          <input type="checkbox" bind:checked={waveSplitByDomain} />
          <span>Split by domain</span>
        </label>
        <button
          type="button"
          class="mini-auto-btn"
          data-testid="copy-pr-wave-plan-btn"
          onclick={copyPrWavePlanMarkdown}
        >
          Copy PR Wave Plan (.md)
        </button>
        <button
          type="button"
          class="mini-auto-btn"
          data-testid="copy-pr-wave-bash-btn"
          onclick={() => copyPrWaveArtifact(prWaveStackExport.bashScript, "PR Wave Stack (.sh)")}
        >
          Copy Bash Stack (.sh)
        </button>
        <button
          type="button"
          class="mini-auto-btn"
          data-testid="copy-pr-wave-ps1-btn"
          onclick={() => copyPrWaveArtifact(prWaveStackExport.powershellScript, "PR Wave Stack (.ps1)")}
        >
          Copy PowerShell Stack (.ps1)
        </button>
        <button
          type="button"
          class="mini-auto-btn"
          data-testid="copy-pr-wave-manifest-btn"
          onclick={() => copyPrWaveArtifact(prWaveStackExport.manifestJson, "PR Wave Manifest (.json)")}
        >
          Copy Stack Manifest (.json)
        </button>
        {#if waveCopyNote}
          <span data-testid="pr-wave-copy-note">{waveCopyNote}</span>
        {/if}
      </div>
      <div class="batch-controls" data-testid="pr-wave-stack-summary">
        <span>
          Stack Export: Grade {prWaveStackExport.grade} ({prWaveStackExport.exportScore}%) · {prWaveStackExport.executableWaveCount}/{prWaveStackExport.totalWaves} executable · {prWaveStackExport.unsignedTotalCount} unsigned · {prWaveStackExport.readyToExecute ? "Ready to run" : "Review blockers"}
        </span>
      </div>
      <div class="batch-presets">
        {#each prWavePlan.waves as wave (wave.waveId)}
          <div class="stage-filter-pills" data-testid="pr-wave-row">
            <strong>Wave {wave.waveIndex}</strong>
            <code>{wave.suggestedBranch}</code>
            <span>base <code>{wave.baseBranch}</code></span>
            <span>{wave.domains.join(", ")} · {wave.fileCount} file(s)</span>
            <span>{wave.readyToOpen ? "Ready" : "Blocked"}</span>
            <button
              type="button"
              class="mini-auto-btn"
              onclick={() => {
                branchSlug = wave.suggestedBranch.replace(/^content\//, "");
                prTitle = wave.suggestedTitle;
                localNotice = `Loaded Wave ${wave.waveIndex} metadata (${wave.suggestedBranch}).`;
              }}
            >
              Use Wave Meta
            </button>
          </div>
        {/each}
      </div>
    </div>
  {/if}

  {#if showDependencyDag && stagedFiles.length > 0}
    <PackDependencyDagPanel
      {stagedFiles}
      {catalogPacks}
      {onSelectFile}
      onApplyUpdates={(updates, summary) => {
        onApplyBatchEdits?.(updates, summary);
        localNotice = summary;
      }}
    />
  {/if}

  {#if showBatchTools && onApplyBatchEdits}
    <div class="batch-box" aria-label="Batch rebalance macros">
      <div class="batch-controls">
        <label class="batch-field">
          <span>Macro</span>
          <select bind:value={batchMacroKind}>
            {#each BATCH_MACRO_OPTIONS as opt (opt.kind)}
              <option value={opt.kind}>{opt.label}</option>
            {/each}
          </select>
        </label>
        <label class="batch-field pct-field">
          <span>Delta %</span>
          <input type="number" min="-90" max="500" step="5" bind:value={batchDeltaPct} />
        </label>
        <label class="batch-field filter-field">
          <span>Filter</span>
          <input
            type="text"
            placeholder={activeMacroOption.filterPlaceholder}
            bind:value={batchFilterText}
          />
        </label>
        <button
          type="button"
          class="primary-btn"
          disabled={!batchPreview || batchPreview.affectedFiles.length === 0}
          onclick={applyBatchPreview}
        >
          Apply Batch to Workspace
        </button>
      </div>
      <div class="batch-presets">
        <span class="batch-desc">{activeMacroOption.description}</span>
        <div class="stage-filter-pills">
          {#each BATCH_DELTA_PRESETS as pct (pct)}
            <button
              type="button"
              class="mini-auto-btn"
              class:active-pill={batchDeltaPct === pct}
              onclick={() => (batchDeltaPct = pct)}
            >
              {pct > 0 ? `+${pct}%` : `${pct}%`}
            </button>
          {/each}
          <button type="button" class="mini-auto-btn" onclick={copyBatchPreview}>
            Copy Preview
          </button>
        </div>
      </div>
      {#if batchPreview}
        <div class="batch-preview">
          <div class="batch-summary">{batchPreview.summary}</div>
          {#if batchSafetyGuard}
            <div class="ws-toolbar" data-testid="batch-safety-guard-banner">
              <span>
                <strong>Safety Guard [{batchSafetyGuard.safetyVerdict}]:</strong> {batchSafetyGuard.summary}
              </span>
              {#if batchSafetyGuard.autoHealAvailable && batchSafetyGuard.safetyVerdict !== "safe"}
                <button
                  type="button"
                  class="primary-btn"
                  data-testid="batch-apply-heal-btn"
                  onclick={applyBatchPreviewWithHeal}
                >
                  Apply &amp; Auto-Heal Regressions
                </button>
              {/if}
            </div>
          {/if}
          {#if batchPreview.affectedFiles.length > 0}
            <ul class="semantic-list">
              {#each batchPreview.affectedFiles as af (af.id)}
                <li class="sem-row changed">
                  <strong>{af.repoPath}</strong> ({af.changesCount} change{af.changesCount === 1 ? "" : "s"}): {af.sampleChanges.slice(0, 3).join("; ")}
                </li>
              {/each}
            </ul>
          {/if}
        </div>
      {/if}
      <div class="batch-presets" data-testid="batch-bundle-presets">
        <span class="batch-desc">Coordinated Multi-Macro Bundles:</span>
        <div class="stage-filter-pills">
          {#each BATCH_BUNDLE_PRESETS as bp (bp.id)}
            <button
              type="button"
              class="mini-auto-btn"
              class:active-pill={selectedBundleId === bp.id}
              title={bp.description}
              onclick={() => (selectedBundleId = selectedBundleId === bp.id ? null : bp.id)}
            >
              {bp.label}
            </button>
          {/each}
        </div>
      </div>
      {#if bundlePreview}
        <div class="batch-preview" data-testid="batch-bundle-preview">
          <div class="batch-controls">
            <div class="batch-summary">
              {bundlePreview.summary}
            </div>
            <button
              type="button"
              class="primary-btn"
              disabled={bundlePreview.affectedFiles.length === 0}
              onclick={applyBatchBundle}
            >
              Apply Bundle to Workspace
            </button>
            {#if bundleSafetyGuard && bundleSafetyGuard.autoHealAvailable && bundleSafetyGuard.safetyVerdict !== "safe"}
              <button
                type="button"
                class="primary-btn"
                data-testid="bundle-apply-heal-btn"
                onclick={applyBatchBundleWithHeal}
              >
                Apply Bundle &amp; Auto-Heal
              </button>
            {/if}
          </div>
          {#if bundleSafetyGuard}
            <div class="batch-summary" data-testid="bundle-safety-guard-banner">
              <strong>Bundle Safety Guard [{bundleSafetyGuard.safetyVerdict}]:</strong> {bundleSafetyGuard.summary}
            </div>
          {/if}
          {#if bundlePreview.guardrails.length > 0}
            <ul class="semantic-list">
              {#each bundlePreview.guardrails as g (g.code)}
                <li class="sem-row changed">
                  <strong>{g.code}:</strong> {g.message}
                </li>
              {/each}
            </ul>
          {/if}
        </div>
      {/if}
    </div>
  {/if}

  <div class="ws-grid">
    <div class="staged-list">
      <h4>Staged Changes ({filteredStagedFiles.length}/{stagedFiles.length})</h4>
      {#if stagedFiles.length > 0}
        <input
          type="text"
          class="stage-filter-in"
          placeholder="Filter staged files by path or pack id..."
          aria-label="Filter staged files"
          bind:value={stagedFilterQuery}
        />
        <div class="stage-filter-pills">
          <button
            type="button"
            class="mini-auto-btn"
            class:active-pill={stagedStatusFilter === "all"}
            onclick={() => (stagedStatusFilter = "all")}
          >
            All ({stagedFiles.length})
          </button>
          <button
            type="button"
            class="mini-auto-btn"
            class:active-pill={stagedStatusFilter === "unsigned"}
            onclick={() => (stagedStatusFilter = "unsigned")}
          >
            Unsigned ({unsignedCount})
          </button>
          <button
            type="button"
            class="mini-auto-btn"
            class:active-pill={stagedStatusFilter === "refused"}
            onclick={() => (stagedStatusFilter = "refused")}
          >
            Refused ({refusedCount})
          </button>
          <button
            type="button"
            class="mini-auto-btn"
            class:active-pill={stagedStatusFilter === "new"}
            onclick={() => (stagedStatusFilter = "new")}
          >
            New ({newFileCount})
          </button>
          <button
            type="button"
            class="mini-auto-btn"
            class:active-pill={stagedStatusFilter === "cascade"}
            onclick={() => (stagedStatusFilter = "cascade")}
          >
            Cascade ({cascadeCount})
          </button>
        </div>
      {/if}
      {#if stagedFiles.length === 0}
        <p class="muted">
          Edit any station layout, NPC cast, quest, ship/unit, component, or corridor pack to stage files for a multi-file source-tree PR.
        </p>
      {:else if filteredStagedFiles.length === 0}
        <p class="muted">No staged files match the current filter.</p>
      {:else}
        {#each filteredStagedFiles as file (file.id)}
          {@const pf = preflightByPath.get(fullRepoPath(file.repoPath))}
          {@const fr = riskById.get(file.id)}
          <div class="file-card" class:selected={file.id === activeFile?.id}>
            <button type="button" class="file-pick" onclick={() => (selectedId = file.id)}>
              <span class="file-path">{fullRepoPath(file.repoPath)}</span>
              <span class="file-meta">
                {#if fr}
                  <em class="risk-pill risk-{fr.risk}">{fr.risk}</em>
                {/if}
                {#if file.refusals.length > 0}
                  <em class="err-txt">Refused ({file.refusals.length})</em>
                {:else if file.checked}
                  <em class="ok-txt">Signed {file.digest ? file.digest.slice(0, 10) : ""}</em>
                {:else}
                  <em class="warn-txt">Modified</em>
                {/if}
                {#if file.cascade}
                  <span>(cascade)</span>
                {/if}
                {#if pf}
                  <em
                    class={pf.status === "upstream_drift" || pf.status === "invalid"
                      ? "err-txt"
                      : pf.status === "clean" || pf.status === "new_file"
                        ? "ok-txt"
                        : "warn-txt"}
                    title={pf.detail}
                  >
                    · {pf.status}
                  </em>
                {/if}
              </span>
            </button>
            <div class="file-row-btns">
              {#if file.latchedVersion !== null}
                <label class="hist-check">
                  <input
                    type="checkbox"
                    checked={file.preserveHistorical}
                    onchange={(e) =>
                      onToggleHistorical(file.id, (e.currentTarget as HTMLInputElement).checked)}
                  />
                  <span>Keep v{file.latchedVersion}</span>
                </label>
              {/if}
              <button type="button" onclick={() => onSelectFile(file.id)}>Open</button>
              <button type="button" class="danger-btn" onclick={() => onRevertFile(file.id)}>
                Revert
              </button>
            </div>
          </div>
        {/each}
      {/if}
    </div>

    <div class="diff-pane">
      {#if activeSemantic && activeSemantic.changes.length > 0}
        <div class="semantic-box" aria-label="Semantic JSON changes">
          <div class="semantic-head">
            <strong>
              Semantic Changes (+{activeSemantic.addedCount} / ~{activeSemantic.changedCount} / -{activeSemantic.removedCount})
            </strong>
          </div>
          <ul class="semantic-list">
            {#each activeSemantic.changes.slice(0, 12) as ch, idx (idx)}
              <li class="sem-row {ch.kind}">{ch.summary}</li>
            {/each}
          </ul>
        </div>
      {/if}
      <div class="diff-head-bar">
        <h4>
          Unified Diff
          {#if activeDiff}
            <span class="muted">
              ({activeDiff.path}: +{activeDiff.added} / -{activeDiff.removed})
            </span>
          {/if}
        </h4>
        {#if activeDiff && activeDiff.lines.length > 0}
          <div class="diff-controls">
            <label class="hist-check">
              <input
                type="checkbox"
                aria-label="Show diff changes only"
                bind:checked={diffChangesOnly}
              />
              <span>Changes only</span>
            </label>
            <input
              type="text"
              class="diff-search-in"
              placeholder="Filter diff lines..."
              aria-label="Filter diff lines"
              bind:value={diffSearchQuery}
            />
            <button
              type="button"
              class="mini-auto-btn"
              onclick={() =>
                void copyTextToClipboard(
                  visibleDiffLines.map((l) => l.text).join("\n"),
                  `Copied unified diff for ${activeDiff.path}.`,
                )}
            >
              Copy File Diff
            </button>
          </div>
        {/if}
      </div>
      {#if activeDiff && visibleDiffLines.length > 0}
        <pre class="diff-view" data-testid="active-unified-diff">{#each visibleDiffLines as line, idx (idx)}<span class="diff-line {line.kind}">{line.text}
</span>{/each}</pre>
      {:else if activeDiff && activeDiff.lines.length > 0}
        <p class="muted">No diff lines match the current filter.</p>
      {:else if activeFile}
        <p class="muted">No diff lines relative to loaded baseline for {activeFile.repoPath}.</p>
      {:else}
        <p class="muted">Select a staged file to inspect its unified JSON diff.</p>
      {/if}
    </div>
  </div>

  {#if stagedFiles.length > 0}
    <div class="readiness-box" aria-label="Pull request readiness and risk gate">
      <div class="readiness-head">
        <strong>
          Readiness Gate: {readinessReport.verdict === "ready" ? "Ready" : readinessReport.verdict === "blocked" ? "Blocked" : "Needs Review"} ({readinessReport.score}%)
        </strong>
        <span class="risk-pill risk-{readinessReport.highestRisk}">
          Risk: {readinessReport.highestRisk} · {(readinessReport.totalBytes / 1024).toFixed(1)} KiB · {readinessReport.payloadFileCount} file{readinessReport.payloadFileCount === 1 ? "" : "s"}{readinessReport.historicalSnapshotCount > 0 ? ` (+${readinessReport.historicalSnapshotCount} v-snap)` : ""}
        </span>
        <button
          type="button"
          class="mini-auto-btn"
          onclick={applySuggestedMetadata}
        >
          Suggest Title &amp; Branch
        </button>
        <button
          type="button"
          class="mini-auto-btn"
          onclick={composeReadinessBody}
        >
          Compose Readiness Notes
        </button>
        {#if readinessReport.unchangedFileIds.length > 0}
          <button
            type="button"
            class="mini-auto-btn"
            onclick={pruneUnchangedFiles}
          >
            Prune Unchanged ({readinessReport.unchangedFileIds.length})
          </button>
        {/if}
      </div>
      <div class="gate-pills">
        {#each readinessReport.gates as gate (gate.id)}
          <span class="gate-pill gate-{gate.status}" title={gate.detail}>
            {gate.label}: {gate.status}
          </span>
        {/each}
      </div>
      {#if releaseImpact.domains.length > 0}
        <div class="impact-strip" data-testid="pr-domain-impact">
          <div class="gate-pills">
            {#each releaseImpact.domains as dom (dom.domain)}
              <span
                class="gate-pill {dom.highRiskCount > 0 ? 'gate-warn' : 'gate-pass'}"
                title={`+${dom.addedCount} / ~${dom.changedCount} / -${dom.removedCount} semantic delta(s)`}
              >
                {dom.domain} ({dom.fileCount}{dom.highRiskCount > 0 ? ` · ${dom.highRiskCount} high` : ""})
              </span>
            {/each}
          </div>
          {#if releaseImpact.recommendedCommands.length > 0}
            <button
              type="button"
              class="mini-auto-btn"
              onclick={() =>
                void copyTextToClipboard(
                  releaseImpact.recommendedCommands.join("\n"),
                  `Copied ${releaseImpact.recommendedCommands.length} recommended verification command(s).`,
                )}
            >
              Copy Verify Commands ({releaseImpact.recommendedCommands.length})
            </button>
          {/if}
        </div>
      {/if}
      {#if releaseImpact.companionWarnings.length > 0}
        <ul class="remediation-list" data-testid="pr-companion-warnings">
          {#each releaseImpact.companionWarnings as warn (warn.code)}
            <li class="rem-row rem-advisory">
              <strong>{warn.code}:</strong> {warn.message}
            </li>
          {/each}
        </ul>
      {/if}
      {#if stagedFiles.length > 0}
        <div class="remediation-box" data-testid="pr-release-prep-bar">
          <div class="readiness-head">
            <strong>
              Release Prep {releasePrep.prepGrade} ({releasePrep.prepScore}%) ·
              Bump Needed: {releasePrep.latchedNeedsBumpIds.length} ·
              Snapshots Needed: {releasePrep.latchedNeedsSnapshotIds.length} ·
              Pin Drift: {releasePrep.projectedDriftedPinCount}
              {#if releasePrep.breakingRemovedEntriesCount > 0}
                · Breaking Removals: {releasePrep.breakingRemovedEntriesCount}
              {/if}
            </strong>
            {#if releasePrep.needsAutoPrep}
              <button
                type="button"
                class="mini-auto-btn"
                data-testid="pr-auto-prep-btn"
                onclick={runReleasePrepCascade}
              >
                Prepare PR Workspace (Bump &amp; Cascade)
              </button>
            {/if}
          </div>
        </div>
      {/if}
      {#if releaseImpact.remediationSteps.length > 0}
        <div class="remediation-box" data-testid="pr-remediation-plan">
          <div class="readiness-head">
            <strong>
              Remediation Plan ({releaseImpact.remediationSteps.length} step{releaseImpact.remediationSteps.length === 1 ? "" : "s"}{releaseImpact.blockerStepCount > 0 ? ` · ${releaseImpact.blockerStepCount} blocker` : ""})
            </strong>
            {#if releaseImpact.autoFixableStepCount > 0}
              <button
                type="button"
                class="mini-auto-btn"
                onclick={autoFixReadyIssues}
              >
                Auto-Fix Ready Issues ({releaseImpact.autoFixableStepCount})
              </button>
            {/if}
          </div>
          <ul class="remediation-list">
            {#each releaseImpact.remediationSteps as step (step.actionId)}
              <li class="rem-row rem-{step.priority}">
                <strong>{step.label}:</strong> {step.detail}
              </li>
            {/each}
          </ul>
        </div>
      {/if}
    </div>
  {/if}

  {#if newPackSnippets.length > 0}
    <div class="reg-box" aria-label="New pack source-tree registration snippets">
      <div class="readiness-head">
        <strong>New Pack Registration Snippets ({newPackSnippets.length})</strong>
        <button
          type="button"
          class="mini-auto-btn"
          onclick={() =>
            void copyTextToClipboard(
              newPackSnippets.map((s) => s.snippet).join("\n"),
              `Copied ${newPackSnippets.length} Rust content registration snippet(s).`,
            )}
        >
          Copy Snippets
        </button>
      </div>
      <pre class="diff-view">{newPackSnippets.map((s) => s.snippet).join("\n")}</pre>
    </div>
  {/if}

  <div class="pr-form">
    <h4>Coordinate Source-Tree Branch &amp; GitHub PR</h4>
    <div class="form-row">
      <label class="field">
        <span>Branch Slug (content-studio/...)</span>
        <input type="text" bind:value={branchSlug} placeholder="ceres-bay-expansion" />
      </label>
      <label class="field">
        <span>Base Branch</span>
        <input type="text" bind:value={baseBranch} placeholder="main" />
      </label>
      <label class="field">
        <span>Operator PR Token (Bearer)</span>
        <input
          type="password"
          bind:value={prToken}
          placeholder="RUSTMUSH_CONTENT_PR_TOKEN"
          autocomplete="off"
        />
      </label>
    </div>
    <label class="field">
      <span>PR Title</span>
      <input type="text" bind:value={prTitle} />
    </label>
    <div class="field">
      <div class="pr-desc-head">
        <label for="ws-pr-desc">PR Description</label>
        <button
          type="button"
          class="mini-auto-btn"
          disabled={stagedFiles.length === 0}
          onclick={autoFillPrSummary}
        >
          Auto-Fill Semantic Summary
        </button>
      </div>
      <textarea id="ws-pr-desc" rows="3" bind:value={prBody}></textarea>
    </div>
    <div class="ws-actions">
      <button
        type="button"
        disabled={busy || stagedFiles.length === 0}
        onclick={() => void runPrSubmission(true)}
      >
        Preview Server Diff (Dry Run)
      </button>
      <button
        type="button"
        class="primary-btn"
        disabled={!canOpenPr}
        title={prBlockReason ?? "Arm and confirm branch + PR creation"}
        onclick={() => void runPrSubmission(false)}
      >
        {busy
          ? "Submitting..."
          : confirmPrArmed
            ? "Confirm Create Branch & Open PR"
            : "Create Branch & Open PR"}
      </button>
      {#if confirmPrArmed && !busy}
        <button type="button" onclick={() => (confirmPrArmed = false)}>
          Cancel
        </button>
      {/if}
      {#if prBlockReason && stagedFiles.length > 0}
        <span class="warn-txt">{prBlockReason}</span>
      {/if}
      {#if repoStatus}
        <span class="muted">
          Repo: {repoStatus.enabled ? `${repoStatus.base_branch} @ ${repoStatus.head_sha ?? "?"}` : "Offline mode"}
        </span>
      {/if}
    </div>
    {#if preflightResult && preflightResult.studio_branches.length > 0}
      <div class="branch-monitor" aria-label="Open studio branches">
        <strong>Open Studio Branches ({preflightResult.studio_branches.length})</strong>
        <ul class="semantic-list">
          {#each preflightResult.studio_branches as br (br.branch)}
            <li class="sem-row added">
              <code>{br.branch}</code> ({br.short_sha}, +{br.ahead_of_base} ahead) — {br.subject}
            </li>
          {/each}
        </ul>
      </div>
    {/if}

    {#if prResponse}
      <div class="pr-result" aria-label="Pull request submission result">
        <div>
          <strong>Branch:</strong> <code>{prResponse.branch}</code>
          {#if prResponse.commit_sha}
            | <strong>Commit:</strong> <code>{prResponse.commit_sha.slice(0, 10)}</code>
          {/if}
          {#if prResponse.pr_url}
            | <a href={prResponse.pr_url} target="_blank" rel="noreferrer">Open PR on GitHub</a>
          {/if}
        </div>
        {#if prResponse.files_changed.length > 0}
          <div class="muted">
            Changed ({prResponse.files_changed.length}): {prResponse.files_changed.join(", ")}
          </div>
        {/if}
        <div class="muted">Next command: <code>{prResponse.next_command}</code></div>
        {#if prResponse.diff}
          <div class="readiness-head">
            <strong>
              Server {prResponse.dry_run ? "Dry-Run " : ""}Diff{prResponse.diff_truncated ? " (truncated)" : ""}
            </strong>
            <button
              type="button"
              class="mini-auto-btn"
              onclick={() => void copyTextToClipboard(prResponse!.diff, "Copied server diff to clipboard.")}
            >
              Copy Server Diff
            </button>
          </div>
          <pre class="diff-view">{#each prResponse.diff.split("\n") as line, idx (idx)}<span class="diff-line {classifyServerDiffLine(line)}">{line}
</span>{/each}</pre>
        {/if}
      </div>
    {/if}
  </div>
</div>

<style>
  .workspace-pr {
    display: flex;
    flex-direction: column;
    gap: 10px;
  }
  .ws-toolbar {
    display: flex;
    flex-wrap: wrap;
    justify-content: space-between;
    align-items: center;
    gap: 8px;
    padding: 8px;
    background: rgba(15, 23, 42, 0.78);
    border: 1px solid rgba(148, 163, 184, 0.24);
    border-radius: 6px;
  }
  .ws-actions {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 6px;
  }
  .ws-actions button,
  .file-row-btns button {
    background: rgba(30, 41, 59, 0.9);
    color: #e2e8f0;
    border: 1px solid rgba(148, 163, 184, 0.3);
    border-radius: 4px;
    padding: 4px 8px;
    font-size: 12px;
    cursor: pointer;
  }
  .ws-actions button.primary-btn {
    background: #0284c7;
    border-color: #38bdf8;
    color: #f8fafc;
  }
  .sr-file-input {
    display: none;
  }
  .ws-actions button.danger-btn,
  .file-row-btns button.danger-btn {
    background: rgba(225, 29, 72, 0.22);
    border-color: rgba(244, 63, 94, 0.45);
    color: #fecdd3;
  }
  .stage-filter-in {
    background: #0f172a;
    color: #f8fafc;
    border: 1px solid rgba(148, 163, 184, 0.3);
    border-radius: 4px;
    padding: 4px 6px;
    font-size: 11.5px;
  }
  .stage-filter-pills {
    display: flex;
    flex-wrap: wrap;
    gap: 4px;
  }
  .mini-auto-btn.active-pill {
    background: rgba(56, 139, 253, 0.22);
    border-color: #38bdf8;
    color: #bae6fd;
  }
  .reg-box {
    background: rgba(15, 23, 42, 0.72);
    border: 1px solid rgba(56, 189, 248, 0.35);
    border-radius: 6px;
    padding: 8px;
    display: flex;
    flex-direction: column;
    gap: 6px;
  }
  .ws-banner {
    padding: 6px 8px;
    border-radius: 5px;
    font-size: 12px;
  }
  .ws-banner.ok {
    background: rgba(16, 185, 129, 0.16);
    border: 1px solid rgba(52, 211, 153, 0.45);
    color: #a7f3d0;
  }
  .ws-banner.err {
    background: rgba(244, 63, 94, 0.16);
    border: 1px solid rgba(251, 113, 133, 0.45);
    color: #fecdd3;
  }
  .ws-grid {
    display: grid;
    grid-template-columns: minmax(260px, 0.95fr) minmax(320px, 1.4fr);
    gap: 10px;
  }
  .staged-list,
  .diff-pane,
  .pr-form {
    background: rgba(15, 23, 42, 0.72);
    border: 1px solid rgba(148, 163, 184, 0.22);
    border-radius: 6px;
    padding: 8px;
    display: flex;
    flex-direction: column;
    gap: 6px;
  }
  .file-card {
    display: flex;
    flex-direction: column;
    gap: 4px;
    padding: 6px;
    background: rgba(30, 41, 59, 0.55);
    border: 1px solid rgba(148, 163, 184, 0.2);
    border-radius: 5px;
  }
  .file-card.selected {
    border-color: #38bdf8;
  }
  .file-pick {
    background: transparent;
    border: none;
    color: #f8fafc;
    text-align: left;
    cursor: pointer;
    display: flex;
    flex-direction: column;
    gap: 2px;
    padding: 0;
  }
  .file-path {
    font-family: var(--font-mono, monospace);
    font-size: 11px;
    word-break: break-all;
  }
  .file-meta {
    font-size: 11px;
    display: flex;
    gap: 6px;
  }
  .file-row-btns {
    display: flex;
    align-items: center;
    gap: 6px;
    justify-content: flex-end;
  }
  .hist-check {
    font-size: 11px;
    color: #cbd5e1;
    display: flex;
    align-items: center;
    gap: 4px;
    margin-right: auto;
  }
  .diff-view {
    margin: 0;
    padding: 8px;
    background: #070d18;
    border-radius: 4px;
    font-family: var(--font-mono, monospace);
    font-size: 11px;
    max-height: 280px;
    overflow: auto;
    white-space: pre;
  }
  .diff-line.add {
    color: #4ade80;
    background: rgba(34, 197, 94, 0.12);
    display: block;
  }
  .diff-line.del {
    color: #fb7185;
    background: rgba(244, 63, 94, 0.12);
    display: block;
  }
  .diff-line.meta {
    color: #38bdf8;
    display: block;
  }
  .diff-line.context {
    color: #94a3b8;
    display: block;
  }
  .form-row {
    display: flex;
    flex-wrap: wrap;
    gap: 8px;
  }
  .field {
    display: flex;
    flex-direction: column;
    gap: 2px;
    font-size: 12px;
    flex: 1;
  }
  .field input,
  .field textarea {
    background: #0f172a;
    color: #f8fafc;
    border: 1px solid rgba(148, 163, 184, 0.3);
    border-radius: 4px;
    padding: 4px 6px;
    font-size: 12px;
  }
  .pr-result {
    padding: 6px 8px;
    background: rgba(14, 165, 233, 0.12);
    border: 1px solid rgba(56, 189, 248, 0.35);
    border-radius: 5px;
    font-size: 12px;
    display: flex;
    flex-direction: column;
    gap: 4px;
  }
  .badge {
    display: inline-block;
    border-radius: 4px;
    padding: 1px 6px;
    font-size: 11px;
    margin-left: 6px;
  }
  .badge.ok {
    background: rgba(16, 185, 129, 0.2);
    color: #6ee7b7;
  }
  .badge.warn {
    background: rgba(245, 158, 11, 0.22);
    color: #fde68a;
  }
  .ok-txt {
    color: #6ee7b7;
    font-style: normal;
  }
  .warn-txt {
    color: #fde68a;
    font-style: normal;
  }
  .err-txt {
    color: #fda4af;
    font-style: normal;
  }
  .muted {
    color: #94a3b8;
    font-size: 11px;
  }
  .semantic-box {
    background: rgba(15, 23, 42, 0.85);
    border: 1px solid rgba(56, 189, 248, 0.3);
    border-radius: 5px;
    padding: 6px 8px;
    margin-bottom: 6px;
  }
  .semantic-head {
    font-size: 11.5px;
    color: #7dd3fc;
    margin-bottom: 4px;
  }
  .semantic-list {
    margin: 0;
    padding-left: 16px;
    max-height: 110px;
    overflow-y: auto;
    font-size: 11px;
    font-family: ui-monospace, SFMono-Regular, Menlo, monospace;
  }
  .sem-row.added {
    color: #6ee7b7;
  }
  .sem-row.removed {
    color: #fda4af;
  }
  .sem-row.changed {
    color: #fde68a;
  }
  .pr-desc-head {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
  }
  .mini-auto-btn {
    background: rgba(56, 189, 248, 0.16);
    border: 1px solid rgba(56, 189, 248, 0.4);
    color: #bae6fd;
    border-radius: 4px;
    padding: 2px 7px;
    font-size: 10.5px;
    cursor: pointer;
  }
  .batch-box {
    background: rgba(15, 23, 42, 0.9);
    border: 1px solid rgba(245, 158, 11, 0.35);
    border-radius: 6px;
    padding: 8px 10px;
    display: flex;
    flex-direction: column;
    gap: 6px;
  }
  .batch-controls {
    display: flex;
    flex-wrap: wrap;
    align-items: flex-end;
    gap: 8px;
  }
  .batch-field {
    display: flex;
    flex-direction: column;
    gap: 2px;
    font-size: 11px;
    color: #cbd5e1;
  }
  .batch-field select,
  .batch-field input {
    background: #0b1120;
    color: #f8fafc;
    border: 1px solid #334155;
    border-radius: 4px;
    padding: 4px 6px;
    font: inherit;
  }
  .pct-field input {
    width: 72px;
  }
  .filter-field {
    flex: 1;
    min-width: 180px;
  }
  .batch-preview {
    display: flex;
    flex-direction: column;
    gap: 4px;
  }
  .batch-summary {
    font-size: 11.5px;
    color: #fde68a;
  }
  .batch-presets {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: 6px;
  }
  .batch-desc {
    font-size: 11px;
    color: #94a3b8;
  }
  .branch-monitor {
    margin-top: 6px;
    padding: 6px 8px;
    background: rgba(15, 23, 42, 0.8);
    border: 1px solid rgba(56, 189, 248, 0.28);
    border-radius: 5px;
    font-size: 11px;
    color: #bae6fd;
  }
  .readiness-box {
    display: flex;
    flex-direction: column;
    gap: 6px;
    padding: 8px 10px;
    background: rgba(15, 23, 42, 0.88);
    border: 1px solid rgba(148, 163, 184, 0.3);
    border-radius: 6px;
    font-size: 11px;
  }
  .readiness-head {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
  }
  .gate-pills {
    display: flex;
    flex-wrap: wrap;
    gap: 5px;
  }
  .gate-pill,
  .risk-pill {
    font-style: normal;
    font-size: 10px;
    padding: 1px 7px;
    border-radius: 999px;
    border: 1px solid rgba(148, 163, 184, 0.3);
  }
  .gate-pass,
  .risk-low {
    background: rgba(34, 197, 94, 0.16);
    border-color: rgba(34, 197, 94, 0.45);
    color: #86efac;
  }
  .gate-warn,
  .risk-medium {
    background: rgba(245, 158, 11, 0.16);
    border-color: rgba(245, 158, 11, 0.45);
    color: #fde68a;
  }
  .gate-block,
  .risk-high {
    background: rgba(239, 68, 68, 0.18);
    border-color: rgba(239, 68, 68, 0.5);
    color: #fca5a5;
  }
  .diff-head-bar {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
  }
  .diff-controls {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 6px;
  }
  .diff-search-in {
    background: #0f172a;
    color: #f8fafc;
    border: 1px solid rgba(148, 163, 184, 0.35);
    border-radius: 4px;
    padding: 2px 6px;
    font-size: 11px;
    min-width: 140px;
  }
  .impact-strip {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: 6px;
    margin-top: 6px;
  }
  .remediation-box {
    margin-top: 6px;
    padding-top: 6px;
    border-top: 1px solid rgba(148, 163, 184, 0.2);
  }
  .remediation-list {
    list-style: none;
    margin: 4px 0 0;
    padding: 0;
    display: flex;
    flex-direction: column;
    gap: 3px;
  }
  .rem-row {
    font-size: 11px;
    padding: 2px 6px;
    border-radius: 4px;
  }
  .rem-blocker {
    background: rgba(239, 68, 68, 0.14);
    color: #fca5a5;
  }
  .rem-recommended {
    background: rgba(245, 158, 11, 0.12);
    color: #fde68a;
  }
  .rem-advisory {
    background: rgba(56, 189, 248, 0.12);
    color: #bae6fd;
  }
  .sem-hazard-list {
    margin: 4px 0 0;
    padding-left: 18px;
    font-size: 11px;
    color: #fbbf24;
    display: flex;
    flex-direction: column;
    gap: 2px;
  }
</style>
