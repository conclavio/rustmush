<script lang="ts">
  // Staff Content Studio shell (doc 34 cut CS.0a, D-34-1 .. D-34-9):
  // Sub-tabs for NPCs & Cast, Quests, Components & Goods, and Corridor & Relays;
  // live catalog hydration, server-authoritative Check & Sign, Publish to Running
  // World, and Download for Repo (with historical `-vN` preservation and new-pack
  // Rust registration snippet). An arena opens in the Terrain & Arena Studio, mounted here on the staged
  // file, so that every kind of file has one editor (doc 53, Q-53-24).
  import { onMount } from "svelte";
  import type { GameApp } from "$lib/game.svelte";
  import type { JsonValue } from "$lib/proto";
  import { ContentStudioRpc, readForEdit } from "$lib/content/rpc";
  import { readServerGunPacks } from "$lib/content/shipped-guns";
  import { UnitDesignRpc } from "$lib/designer/rpc";
  import {
    designOf,
    drawsUnit,
    filesOfOldDraft,
    newDesignFrom,
    OLD_DRAFT_KEY,
    type UnitDesign,
  } from "$lib/designer/unit-design";
  import { checkLookAgainstUnits } from "$lib/content/look-editor";
  import { localCapable, pixelModule } from "$lib/pixel/local";
  import { unitEntryOf } from "$lib/content/unit-ship-editor";
  import { packKinds } from "$lib/content/arena-studio";
  import { hullUnitsCatalog } from "$lib/content/staged-catalog-overlay";
  import LazyPanel from "./LazyPanel.svelte";
  import CatalogStudio from "./CatalogStudio.svelte";
  import CorridorStudio from "./CorridorStudio.svelte";
  import NpcStudio from "./NpcStudio.svelte";
  import QuestStudio from "./QuestStudio.svelte";
  import ShipUnitStudio from "./ShipUnitStudio.svelte";
  import LookStudio from "./LookStudio.svelte";
  import StationLayoutStudio from "./StationLayoutStudio.svelte";
  import WorkspacePrDrawer from "./WorkspacePrDrawer.svelte";
  import IntegrityAuditPanel from "./IntegrityAuditPanel.svelte";
  import StudioWizardModal, { type WizardDomain } from "./StudioWizardModal.svelte";
  import GlobalSearchModal from "./GlobalSearchModal.svelte";
  import { sanitizeSlug, type WizardResult } from "$lib/content/studio-wizards";
  import {
    buildStorefrontBundleDraft,
    type StorefrontBundleSpec,
  } from "$lib/content/storefront-bundle";
  import {
    cloneWithFreshEntryIds,
    cloneVariantFamilyBatch,
    parseVariantFamilySpecs,
    previewCloneTarget,
  } from "$lib/content/pack-cloner";
  import {
    ContentWorkspace,
    formatStagedFileContent,
    fullRepoPath,
    historicalVersionOf,
    textApartFromSigning,
    type PreflightFileReport,
    type StagedWorkspaceFile,
  } from "$lib/content/workspace-pr";
  import { buildPackDependencyDag } from "$lib/content/pack-dependency-dag";
  import {
    buildTabDocumentPickerList,
    type CatalogData,
    DocumentHistory,
    emptyCatalog,
    historicalSnapshotPath,
    inferStudioTabForPack,
    newPackRegistrationSnippet,
    parseCatalog,
    type StudioPickerDocument,
    type StudioSubTab,
  } from "$lib/content/store";
  import {
    resolveInworldEditContext,
    type InworldEditContext,
    type InworldQuickCreateAction,
    type StudioJumpTarget,
  } from "$lib/content/inworld-shortcuts";

  let { app }: { app: GameApp } = $props();

  let subTab = $state<StudioSubTab>("npcs");
  let catalog = $state<CatalogData>(emptyCatalog());
  let selectedPackId = $state<string>("tacsim.crew.ceres");
  let repoPath = $state<string>("crew/ceres.json");
  let latchedVersion = $state<number | null>(null);
  let retired = $state<boolean>(false);
  let baselineJson = $state<JsonValue | null>(null);
  let documentJson = $state<JsonValue | null>(null);
  let rawEditorText = $state<string>("");
  // Set while the raw editor holds text that does not parse, and so is not in the document.
  const rawSyntaxError = $derived.by(() => {
    if (documentJson === null) return "";
    try {
      JSON.parse(rawEditorText);
      return "";
    } catch (err) {
      return err instanceof Error ? err.message : "Invalid JSON";
    }
  });

  const workspace = new ContentWorkspace();
  let stagedFiles = $state<StagedWorkspaceFile[]>([]);
  let checkingAll = $state<boolean>(false);

  let loading = $state<boolean>(false);
  let checking = $state<boolean>(false);
  let publishing = $state<boolean>(false);
  let statusMessage = $state<string>("");
  let errorMessage = $state<string>("");
  let autosaveError = $state<string>("");
  // Saved work that is not in the workspace: why, and the browser storage key that holds it.
  let keptAutosave = $state<{ key: string; reason: string } | null>(null);
  let refusals = $state<string[]>([]);
  let computedDigest = $state<string | null>(null);
  let cascadePacks = $state<JsonValue[]>([]);
  let workspaceFocusPackId = $state<string>("");
  let liveIncrementExport = $state<boolean>(false);
  let relocateNpcs = $state<string[]>([]);
  let showRawJson = $state<boolean>(false);
  let showWizard = $state<boolean>(false);
  /** What the wizard starts from. A new value starts an open wizard again. */
  let wizardStart = $state.raw<{ domain: WizardDomain | null; place: InworldQuickCreateAction | null }>({
    domain: null,
    place: null,
  });
  let showGlobalSearch = $state<boolean>(false);
  let showCloneBar = $state<boolean>(false);
  let cloneSlug = $state<string>("");
  let cloneLabel = $state<string>("");
  const cloneFamilySpecs = $derived(
    showCloneBar && cloneSlug.includes(",") ? parseVariantFamilySpecs(cloneSlug) : [],
  );
  const cloneFamilyBatch = $derived.by(() => {
    if (!showCloneBar || !documentJson || !selectedPackId || cloneFamilySpecs.length < 2) {
      return null;
    }
    try {
      return cloneVariantFamilyBatch(
        documentJson,
        selectedPackId,
        repoPath,
        cloneFamilySpecs,
        catalog,
        stagedFiles,
      );
    } catch {
      return null;
    }
  });
  const clonePreview = $derived(
    showCloneBar && !cloneFamilyBatch && cloneSlug.trim().length > 0 && selectedPackId
      ? previewCloneTarget(selectedPackId, repoPath, cloneSlug)
      : null,
  );
  const cloneVerification = $derived.by(() => {
    if (cloneFamilyBatch || !showCloneBar || !documentJson || !selectedPackId || !cloneSlug.trim()) return null;
    try {
      return cloneWithFreshEntryIds(
        documentJson,
        selectedPackId,
        repoPath,
        cloneSlug,
        cloneLabel,
        catalog,
        stagedFiles,
      ).verification;
    } catch {
      return null;
    }
  });

  const WORKSPACE_AUTOSAVE_KEY = "rustmush.content_studio.workspace_autosave.v1";
  // Work set aside under these keys stays, and is offered on every visit, until it is discarded.
  const UNREADABLE_PREFIX = `${WORKSPACE_AUTOSAVE_KEY}.unreadable.`;
  const OTHER_WINDOW_PREFIX = `${WORKSPACE_AUTOSAVE_KEY}.other_window.`;
  // The autosave text that this window last wrote or read. Any other text there is another window's.
  let lastAutosave: string | null = null;
  const WORKSPACE_SNAPSHOT_KEY = "rustmush.content_studio.workspace_snapshot.v1";
  let loadRequestSeq = 0;

  const activeStagedFile = $derived(
    stagedFiles.find((f) => f.id === selectedPackId) ?? null,
  );
  const uncheckedStagedCount = $derived(
    stagedFiles.filter((f) => !f.checked || f.refusals.length > 0).length,
  );
  const activeCheckStatus = $derived.by(() => {
    if (checking) {
      return { kind: "checking" as const, label: "Checking…", title: "Running server-side schema & loader checks" };
    }
    const refusalCount = refusals.length > 0 ? refusals.length : (activeStagedFile?.refusals.length ?? 0);
    if (refusalCount > 0) {
      return {
        kind: "refused" as const,
        label: `Refusals (${refusalCount})`,
        title: "Server check reported refusals; resolve and re-run Check & Sign",
      };
    }
    if (activeStagedFile && !activeStagedFile.checked) {
      return {
        kind: "unchecked" as const,
        label: "Modified · Unchecked",
        title: "Staged edits have not been server-checked yet — click to run Check & Sign",
      };
    }
    const digest = computedDigest || activeStagedFile?.digest || null;
    if ((activeStagedFile && activeStagedFile.checked) || digest) {
      return {
        kind: "checked" as const,
        label: digest ? `Server Checked (${digest.slice(0, 8)})` : "Server Checked",
        title: digest ? `Verified by server loader (digest ${digest})` : "Verified by server loader",
      };
    }
    return { kind: "clean" as const, label: "Clean", title: "Matches repository baseline" };
  });

  function isEditableTarget(target: EventTarget | null): boolean {
    if (!target || typeof (target as HTMLElement).tagName !== "string") return false;
    const el = target as HTMLElement;
    const tag = el.tagName.toUpperCase();
    return tag === "INPUT" || tag === "TEXTAREA" || tag === "SELECT" || el.isContentEditable;
  }

  function handleWindowKeydown(e: KeyboardEvent): void {
    const mod = e.ctrlKey || e.metaKey;
    const key = e.key.toLowerCase();
    if (mod && key === "k") {
      e.preventDefault();
      showGlobalSearch = !showGlobalSearch;
      return;
    }
    if (mod && key === "s") {
      e.preventDefault();
      if (documentJson && !checking && !loading) {
        void checkAndSign();
      }
      return;
    }
    if (key === "escape" && (showGlobalSearch || showWizard || showCloneBar)) {
      e.preventDefault();
      showGlobalSearch = false;
      showWizard = false;
      showCloneBar = false;
      return;
    }
    if (mod && !isEditableTarget(e.target)) {
      if (key === "z" && !e.shiftKey) {
        if (canUndo || rawSyntaxError) {
          e.preventDefault();
          undoEdit();
        }
      } else if ((key === "z" && e.shiftKey) || key === "y") {
        if (canRedo) {
          e.preventDefault();
          redoEdit();
        }
      }
    }
  }

  function exportWorkspaceSnapshot(): void {
    const snap = workspace.exportSnapshotJson();
    try {
      globalThis.localStorage?.setItem(WORKSPACE_SNAPSHOT_KEY, snap);
    } catch {
      // ignore storage quota failures
    }
    downloadFile("content-studio-workspace.snapshot.json", snap);
    statusMessage = `Saved portable snapshot for ${workspace.size} staged file(s).`;
  }

  function restoreWorkspaceSnapshot(rawJson?: string): void {
    let payload = rawJson;
    if (!payload) {
      try {
        payload =
          globalThis.localStorage?.getItem(WORKSPACE_SNAPSHOT_KEY) ??
          globalThis.localStorage?.getItem(WORKSPACE_AUTOSAVE_KEY) ??
          "";
      } catch {
        payload = "";
      }
    }
    if (!payload) {
      errorMessage = "No saved browser workspace snapshot found.";
      return;
    }
    const res = workspace.importSnapshotJson(payload);
    if (!res.ok) {
      errorMessage = res.error;
      return;
    }
    syncWorkspaceSnapshot();
    const restoredSelected = selectedPackId ? workspace.get(selectedPackId) : null;
    if (restoredSelected) {
      baselineJson = restoredSelected.baselineDoc;
      documentJson = JSON.parse(JSON.stringify(restoredSelected.currentDoc)) as JsonValue;
      rawEditorText =
        workspace.rawDraftOf(selectedPackId) ?? JSON.stringify(restoredSelected.currentDoc, null, 2);
      latchedVersion = restoredSelected.latchedVersion;
      liveIncrementExport = restoredSelected.preserveHistorical;
      computedDigest = restoredSelected.digest;
      refusals = [...restoredSelected.refusals];
    }
    statusMessage = `Restored ${res.count} staged file(s) from workspace snapshot.`;
    errorMessage = "";
  }

  function openWizard(domain: WizardDomain | null, place: InworldQuickCreateAction | null = null): void {
    wizardStart = { domain, place };
    showWizard = true;
  }

  /** The open document has another text now, so what the last check said of the old one goes. */
  function forgetCheck(): void {
    forgetSignature();
    refusals = [];
  }

  /** After an edit the refusals stay, because the author works through them. */
  function forgetSignature(): void {
    computedDigest = null;
    cascadePacks = [];
  }

  function applyBatchWorkspaceEdits(
    updates: Array<{ id: string; nextDoc: JsonValue; preserveHistorical?: boolean }>,
    summary: string,
  ): boolean {
    if (refuseOverRawDraft(updates.map((u) => u.id))) return false;
    const files: BatchStep["files"] = [];
    for (const u of updates) {
      const existing = workspace.get(u.id);
      if (!existing) continue;
      files.push({
        id: u.id,
        before: JSON.stringify(existing.currentDoc),
        after: JSON.stringify(u.nextDoc),
        hadCopy: u.preserveHistorical === undefined ? undefined : existing.preserveHistorical,
      });
      workspace.stageEdit(
        existing.id,
        existing.repoPath,
        existing.baselineDoc,
        u.nextDoc,
        existing.latchedVersion,
      );
      if (u.preserveHistorical !== undefined) keepHistoricalCopy(u.id, u.preserveHistorical);
    }
    if (files.length > 0) {
      batchSteps.push({ files });
      // The open document gets a step also when the batch did not touch it: Undo goes back in order.
      if (documentJson !== null) history.record(documentJson, true);
      const open = updates.find((u) => u.id === selectedPackId && workspace.get(u.id));
      if (open) {
        documentJson = JSON.parse(JSON.stringify(open.nextDoc)) as JsonValue;
        rawEditorText = `${JSON.stringify(open.nextDoc, null, 2)}\n`;
        forgetCheck();
      }
    }
    syncWorkspaceSnapshot();
    syncHistoryFlags();
    statusMessage = `Batch rebalance staged: ${summary}`;
    return true;
  }

  /** The last batch edit, unless the open document has newer edits: Undo takes those back first. */
  function nextBatch(): BatchStep | null {
    return history.atBatch || !history.canUndo ? (batchSteps.at(-1) ?? null) : null;
  }

  /** The packs of a batch edit that something other than a check has changed since. */
  function changedSinceBatch(step: BatchStep): string[] {
    return step.files
      .filter((f) => {
        const now = workspace.get(f.id)?.currentDoc;
        return now === undefined || textApartFromSigning(now) !== textApartFromSigning(JSON.parse(f.after));
      })
      .map((f) => f.id);
  }

  /** Forget the last batch edit together with its step in the history. */
  function dropBatchStep(): void {
    batchSteps.pop();
    if (!history.atBatch) return;
    history.undo(documentJson);
    history.dropRedo();
  }

  /** Take a batch edit back in all of its packs: half of a rename would break the references. */
  function undoBatch(step: BatchStep): void {
    if (refuseOverRawDraft(step.files.map((f) => f.id))) return;
    dropBatchStep();
    for (const f of step.files) {
      const existing = workspace.get(f.id);
      if (!existing) continue;
      const before = JSON.parse(f.before) as JsonValue;
      workspace.stageEdit(f.id, existing.repoPath, existing.baselineDoc, before, existing.latchedVersion);
      if (f.hadCopy !== undefined) keepHistoricalCopy(f.id, f.hadCopy);
      if (f.id === selectedPackId) {
        history.dropRedo();
        documentJson = before;
        rawEditorText = JSON.stringify(before, null, 2);
        forgetCheck();
      }
    }
    syncWorkspaceSnapshot();
    syncHistoryFlags();
    statusMessage = `Took back the batch edit in ${step.files.length} pack(s).`;
    errorMessage = "";
  }

  function submitCloneActive(): void {
    if (!documentJson || !selectedPackId) return;
    if (cloneFamilyBatch) {
      if (!cloneFamilyBatch.combinedWizardResult) {
        errorMessage = "All requested variant targets collide or failed validation.";
        return;
      }
      if (handleWizardGenerate(cloneFamilyBatch.combinedWizardResult)) {
        showCloneBar = false;
        cloneSlug = "";
        cloneLabel = "";
      }
      return;
    }
    const slug = cloneSlug.trim();
    if (!slug) {
      errorMessage = "Enter a target slug to clone this document.";
      return;
    }
    const res = cloneWithFreshEntryIds(
      documentJson,
      selectedPackId,
      repoPath,
      slug,
      cloneLabel,
      catalog,
      stagedFiles,
    ).result;
    if (handleWizardGenerate(res)) {
      showCloneBar = false;
      cloneSlug = "";
      cloneLabel = "";
    }
  }

  const history = new DocumentHistory<JsonValue>();
  /** One batch edit, with the text of each pack before and after it, and its mark for a kept copy if the edit set that. */
  type BatchStep = { files: Array<{ id: string; before: string; after: string; hadCopy?: boolean }> };
  let batchSteps: BatchStep[] = [];
  let canUndo = $state<boolean>(false);
  let canRedo = $state<boolean>(false);

  let rpc = $state<ContentStudioRpc | null>(null);
  let designRpc: UnitDesignRpc | null = null;

  // The registry takes no design that the server ships: once merged, a design is a unit like any other.
  const openDesign = $derived(
    catalog.packs.some((p) => p.id === selectedPackId && !p.live_only) ? null : designOf(documentJson),
  );
  const openKinds = $derived(packKinds(documentJson));
  // A look is judged against the units that it draws, also those that are only staged.
  const lookCatalog = $derived(
    subTab === "looks" ? { ...catalog, units: hullUnitsCatalog(stagedFiles, catalog) } : catalog,
  );

  const pickerDocuments = $derived<StudioPickerDocument[]>(
    buildTabDocumentPickerList(catalog.packs, stagedFiles, subTab),
  );
  const liveContext = $derived<InworldEditContext>(
    resolveInworldEditContext(app.roomView, catalog, {
      stagedPackIds: stagedFiles.map((f) => f.id),
      maxNpcs: 4,
    }),
  );
  const liveRoomShortcut = $derived<StudioJumpTarget | null>(liveContext.roomTarget);
  const liveNpcShortcuts = $derived<StudioJumpTarget[]>(liveContext.npcTargets);

  function openPackInEditor(packId: string): void {
    const staged = workspace.get(packId);
    const catPack = catalog.packs.find((p) => p.id === packId);
    const targetTab = inferStudioTabForPack(
      packId,
      staged?.repoPath ?? catPack?.repo_path ?? "",
      catPack?.family ?? "",
      catalog.packs,
    );
    subTab = targetTab;
    void loadPack(packId);
  }

  function jumpToLiveTarget(target: StudioJumpTarget): void {
    subTab = target.tab;
    void loadPack(target.packId);
    statusMessage = `Jumped from live world to ${target.label} (${target.subtitle}).`;
  }

  type ExistingDoc = {
    currentDoc: JsonValue | null;
    baselineDoc: JsonValue | null;
    latchedVersion: number | null;
    /** Set when the pack may exist but was not read. */
    failure?: string;
  };

  async function resolveExistingDocForPatch(packId: string): Promise<ExistingDoc> {
    const staged = workspace.get(packId);
    if (staged) {
      return {
        currentDoc: staged.currentDoc,
        baselineDoc: staged.baselineDoc,
        latchedVersion: staged.latchedVersion,
      };
    }
    if (selectedPackId === packId && documentJson) {
      return {
        currentDoc: documentJson,
        baselineDoc: baselineJson,
        latchedVersion,
      };
    }
    // The catalog lists the shipped packs only, so the server is asked about every one: a pack that
    // was published live and never merged is not in the catalog.
    const absent = { currentDoc: null, baselineDoc: null, latchedVersion: null };
    if (!rpc) return { ...absent, failure: "not connected to the server" };
    const res = await readForEdit(rpc, packId);
    if (res.status === "document") {
      return {
        currentDoc: res.content,
        baselineDoc: res.baselineDoc,
        latchedVersion: res.latched_version,
      };
    }
    if (res.status === "error" && res.code === "not_found") return absent;
    return { ...absent, failure: res.status === "error" ? res.message : "the server sent no document" };
  }

  /** The look that draws a unit: the author's staged text, else the server's. `null` when none does. */
  async function lookDrawing(
    unitId: string,
  ): Promise<{ look: { id: string; doc: JsonValue } | null } | { failure: string }> {
    const staged = workspace.list().find((f) => drawsUnit(f.currentDoc, unitId));
    if (staged) return { look: { id: staged.id, doc: staged.currentDoc } };
    const row = catalog.looks.find((l) => l.units.includes(unitId) && !workspace.get(l.id));
    if (!row) return { look: null };
    const read = await resolveExistingDocForPatch(row.id);
    return read.currentDoc === null
      ? { failure: `The look ${row.id} could not be read (${read.failure ?? "the server has no such look"}).` }
      : { look: { id: row.id, doc: read.currentDoc } };
  }

  /** Start a design from the open unit and the look that draws it. */
  async function startDesign(name: string): Promise<void> {
    const source = documentJson;
    const unitId = unitEntryOf(source)?.unitId;
    if (!source || !unitId || refuseUnparsedRawText()) return;
    const found = await lookDrawing(unitId);
    if ("failure" in found) {
      errorMessage = found.failure;
      return;
    }
    const files = newDesignFrom(source, found.look?.doc ?? null, name);
    if (files) handleWizardGenerate(files);
  }

  async function handleStorefrontBundleSubmit(spec: StorefrontBundleSpec): Promise<void> {
    const st = sanitizeSlug(spec.stationSlug, "ceres_freeport");
    const stationPackId = `neighborhood.${st}`;
    const castPackId = `tacsim.cast.${st}`;
    const lanePackId = "tacsim.lane.ceres_phobos";
    const ids = [stationPackId, castPackId, lanePackId] as const;
    const read = await Promise.all(ids.map((id) => resolveExistingDocForPatch(id)));
    // An edit staged while the slower reads were on their way is the text to patch.
    const [stationRef, castRef, laneRef] = ids.map((id, i) => workspace.get(id) ?? read[i]!) as [
      ExistingDoc,
      ExistingDoc,
      ExistingDoc,
    ];
    // B-68: never scaffold a 1-entry stub over a live catalog pack if reading it failed.
    const existingCatalogIds = new Set(catalog.packs.map((p) => p.id));
    for (const [pid, resolved] of [
      [stationPackId, stationRef],
      [castPackId, castRef],
      [lanePackId, laneRef],
    ] as const) {
      if (resolved.currentDoc === null && (resolved.failure || existingCatalogIds.has(pid))) {
        errorMessage = `Refused: live catalog pack "${pid}" could not be loaded${
          resolved.failure ? ` (${resolved.failure})` : ""
        }; cannot patch storefront without its baseline document.`;
        return;
      }
    }
    const res = buildStorefrontBundleDraft(
      spec,
      stationRef.currentDoc,
      castRef.currentDoc,
      laneRef.currentDoc,
    );
    const baselines = new Map<
      string,
      { baselineDoc: JsonValue | null; latchedVersion: number | null }
    >([
      [stationPackId, { baselineDoc: stationRef.baselineDoc, latchedVersion: stationRef.latchedVersion }],
      [castPackId, { baselineDoc: castRef.baselineDoc, latchedVersion: castRef.latchedVersion }],
      [lanePackId, { baselineDoc: laneRef.baselineDoc, latchedVersion: laneRef.latchedVersion }],
    ]);
    handleWizardGenerate(res, baselines);
  }

  function handleWizardGenerate(
    res: WizardResult,
    baselines?: Map<string, { baselineDoc: JsonValue | null; latchedVersion: number | null }>,
  ): boolean {
    // B-68: refuse overwriting an existing catalog pack or staged workspace file unless an explicit baseline was loaded.
    const allItems = [res.primary, ...res.companions];
    const catalogIds = new Set(catalog.packs.map((p) => p.id));
    const catalogPaths = new Set(catalog.packs.map((p) => fullRepoPath(p.repo_path)));
    const stagedList = workspace.list();
    const stagedIds = new Set(stagedList.map((f) => f.id));
    const stagedPaths = new Set(stagedList.map((f) => fullRepoPath(f.repoPath)));
    for (const item of allItems) {
      if (baselines?.has(item.id)) continue;
      const itemFullPath = fullRepoPath(item.repoPath);
      if (
        catalogIds.has(item.id) ||
        catalogPaths.has(itemFullPath) ||
        stagedIds.has(item.id) ||
        stagedPaths.has(itemFullPath)
      ) {
        errorMessage = `Refused: "${item.id}" (${itemFullPath}) already exists in the catalog or workspace. Choose a unique slug or open the existing pack to edit it.`;
        return false;
      }
    }

    if (refuseOverRawDraft(allItems.map((item) => item.id))) return false;

    const stageOne = (item: WizardResult["primary"]): {
      baselineDoc: JsonValue | null;
      latchedVersion: number | null;
    } => {
      const explicit = baselines?.get(item.id);
      const prev = workspace.get(item.id);
      const base =
        explicit !== undefined
          ? explicit.baselineDoc
          : prev !== undefined
            ? prev.baselineDoc
            : selectedPackId === item.id
              ? baselineJson
              : null;
      const latch =
        explicit !== undefined
          ? explicit.latchedVersion
          : prev !== undefined
            ? prev.latchedVersion
            : selectedPackId === item.id
              ? latchedVersion
              : null;
      workspace.stageEdit(item.id, item.repoPath, base, item.doc, latch);
      return { baselineDoc: base, latchedVersion: latch };
    };
    const primaryMeta = stageOne(res.primary);
    for (const comp of res.companions) {
      stageOne(comp);
    }
    syncWorkspaceSnapshot();
    subTab = res.primary.tab;
    selectedPackId = res.primary.id;
    repoPath = res.primary.repoPath;
    latchedVersion = primaryMeta.latchedVersion;
    retired = catalog.packs.find((p) => p.id === res.primary.id)?.retired ?? false;
    baselineJson = primaryMeta.baselineDoc;
    documentJson = res.primary.doc;
    rawEditorText = JSON.stringify(res.primary.doc, null, 2);
    forgetCheck();
    history.clear();
    syncHistoryFlags();
    showWizard = false;
    statusMessage = res.summary;
    errorMessage = "";
    return true;
  }

  function readStorage(key: string): string | null {
    try {
      return globalThis.localStorage?.getItem(key) ?? null;
    } catch {
      return null; // no storage in this browser: the first edit reports that it cannot be saved
    }
  }

  /** B-116: take up the workspace that the last session saved, before the first document loads. */
  function restoreAutosavedWorkspace(): void {
    const autosaved = readStorage(WORKSPACE_AUTOSAVE_KEY);
    if (!autosaved) return;
    const restored = workspace.importSnapshotJson(autosaved);
    if (restored.ok) {
      lastAutosave = autosaved;
      if (restored.count > 0) {
        stagedFiles = workspace.list();
        statusMessage = `Restored ${restored.count} autosaved staged file(s) from previous session.`;
      }
      return;
    }
    // The next edit saves over the autosave key, so the text that could not be read moves away
    // first. When it cannot be moved it stays, and `syncWorkspaceSnapshot` leaves it alone.
    try {
      globalThis.localStorage?.setItem(`${UNREADABLE_PREFIX}${Date.now()}`, autosaved);
      globalThis.localStorage?.removeItem(WORKSPACE_AUTOSAVE_KEY);
    } catch {
      keptAutosave = {
        key: WORKSPACE_AUTOSAVE_KEY,
        reason: `The workspace saved in this browser could not be restored: ${restored.error}`,
      };
    }
  }

  /** Take over the design that the old Unit Designer kept in this browser. */
  function takeOldDraft(): void {
    const files = filesOfOldDraft(readStorage(OLD_DRAFT_KEY) ?? "");
    // Without the catalog nobody can say whether the files are new.
    if (!files || catalog.packs.length === 0) return;
    const before = errorMessage;
    if (!handleWizardGenerate(files)) {
      // The design is staged or merged already, so the old text just stays where it is.
      errorMessage = before;
      return;
    }
    if (!readStorage(WORKSPACE_AUTOSAVE_KEY)?.includes(files.primary.id)) return;
    globalThis.localStorage?.removeItem(OLD_DRAFT_KEY);
    globalThis.localStorage?.removeItem("mush.unitDesigner.submissions");
  }

  /** Offer saved work that was set aside, in this visit or an earlier one, until it is discarded. */
  function offerKeptAutosave(): void {
    if (keptAutosave) return;
    let keys: string[] = [];
    try {
      keys = Object.keys(globalThis.localStorage ?? {}).sort();
    } catch {
      return;
    }
    const key = keys.find((k) => k.startsWith(UNREADABLE_PREFIX) || k.startsWith(OTHER_WINDOW_PREFIX));
    if (key === undefined) return;
    if (key.startsWith(OTHER_WINDOW_PREFIX)) {
      const reason =
        "Another studio window changed the same files as this one. This window kept its own text, and the other text is saved.";
      keptAutosave = { key, reason };
      return;
    }
    const read = new ContentWorkspace().importSnapshotJson(readStorage(key) ?? "");
    const why = read.ok ? "it was set aside earlier" : read.error;
    keptAutosave = { key, reason: `The workspace saved in this browser could not be restored: ${why}` };
  }

  function downloadKeptAutosave(): void {
    if (!keptAutosave) return;
    const text = readStorage(keptAutosave.key);
    if (text) downloadFile("content-studio-workspace.kept.json", text);
    else errorMessage = "Browser storage cannot be read.";
  }

  function discardKeptAutosave(): void {
    if (!keptAutosave) return;
    try {
      globalThis.localStorage?.removeItem(keptAutosave.key);
    } catch {
      // nothing is left to discard in a browser without storage
    }
    keptAutosave = null;
    syncWorkspaceSnapshot();
    offerKeptAutosave();
  }

  /** Take in `theirs`, which another studio window saved over what this one last wrote or read. */
  function mergeOtherWindow(theirs: string): void {
    const merged = workspace.mergeSaved(lastAutosave, theirs);
    if (merged === null) {
      globalThis.localStorage?.setItem(`${UNREADABLE_PREFIX}${Date.now()}`, theirs);
      offerKeptAutosave();
      return;
    }
    if (!merged.aside.isEmpty) {
      globalThis.localStorage?.setItem(
        `${OTHER_WINDOW_PREFIX}${Date.now()}`,
        merged.aside.exportSnapshotJson(),
      );
      offerKeptAutosave();
    }
    stagedFiles = workspace.list();
    if (merged.taken.length === 0) return;
    if (merged.taken.includes(selectedPackId) && documentJson !== null) {
      // Undo leads back to what this window showed.
      history.record(documentJson);
      syncHistoryFlags();
      const staged = workspace.get(selectedPackId);
      const now = staged?.currentDoc ?? baselineJson;
      if (now !== null) documentJson = JSON.parse(JSON.stringify(now)) as JsonValue;
      if (staged) baselineJson = staged.baselineDoc;
      computedDigest = staged?.digest ?? null;
      refusals = [...(staged?.refusals ?? [])];
      rawEditorText = workspace.rawDraftOf(selectedPackId) ?? JSON.stringify(documentJson, null, 2);
    }
    statusMessage = `Another studio window changed ${merged.taken.join(", ")}: the new text is shown here too.`;
  }

  /** Another window wrote to the browser storage that this one saves its workspace in. */
  function handleStorageChange(e: StorageEvent): void {
    if (e.key !== WORKSPACE_AUTOSAVE_KEY) return;
    const stored = readStorage(WORKSPACE_AUTOSAVE_KEY);
    if (stored === lastAutosave) return;
    try {
      // The key goes when the other window's workspace is empty.
      mergeOtherWindow(stored ?? new ContentWorkspace().exportSnapshotJson());
      lastAutosave = stored;
    } catch (err) {
      reportAutosaveFailure(err);
    }
  }

  onMount(() => {
    restoreAutosavedWorkspace();
    offerKeptAutosave();
    rpc = new ContentStudioRpc(app.client);
    designRpc = new UnitDesignRpc(app.client);
    void refreshCatalogAndLoad("tacsim.crew.ceres").then(takeOldDraft);
    return () => {
      rpc?.close();
      rpc = null;
      designRpc?.close();
      designRpc = null;
    };
  });

  let gunPackReads = 0;
  let gunPacksFailed = $state(false);

  function takeCatalog(raw: JsonValue): void {
    const docs = catalog.server_packs?.docs ?? [];
    catalog = { ...parseCatalog(raw), server_packs: { docs, unread: true } };
    void readGunPacks();
  }

  async function readGunPacks(): Promise<void> {
    if (!rpc) return;
    const turn = ++gunPackReads;
    gunPacksFailed = false;
    const read = await readServerGunPacks(rpc, catalog.packs);
    if (turn !== gunPackReads) return;
    catalog = { ...catalog, server_packs: read };
    gunPacksFailed = read.unread;
  }

  async function refreshCatalogAndLoad(initialPackId?: string): Promise<void> {
    if (!rpc) return;
    loading = true;
    errorMessage = "";
    const res = await rpc.request({ op: "catalog" });
    loading = false;
    if (res.status === "error") {
      errorMessage = res.message;
      return;
    }
    if (res.status === "catalog") {
      takeCatalog(res.catalog);
      const target = initialPackId ?? selectedPackId;
      if (target) {
        await loadPack(target);
      }
    }
  }

  async function loadPack(id: string): Promise<void> {
    if (!rpc) return;
    const reqSeq = ++loadRequestSeq;
    const staged = workspace.get(id);
    if (staged) {
      if (staged.id !== selectedPackId) {
        forgetCheck();
        statusMessage = "";
      }
      selectedPackId = staged.id;
      repoPath = staged.repoPath;
      const catPack = catalog.packs.find((p) => p.id === staged.id);
      latchedVersion = staged.latchedVersion ?? catPack?.latched_version ?? null;
      retired = catPack?.retired ?? false;
      baselineJson = staged.baselineDoc;
      documentJson = JSON.parse(JSON.stringify(staged.currentDoc)) as JsonValue;
      showRawTextOf(id);
      computedDigest = staged.digest;
      refusals = [...staged.refusals];
      liveIncrementExport = staged.preserveHistorical;
      // This also takes over from a read still on its way, which would have cleared these.
      loading = false;
      errorMessage = "";
      history.clear();
      syncHistoryFlags();
      return;
    }
    loading = true;
    errorMessage = "";
    statusMessage = "";
    refusals = [];
    const res = await readForEdit(rpc, id);
    if (reqSeq !== loadRequestSeq) return;
    if (workspace.get(id)) {
      // Staged from another tab while the read was on its way: the server's text is older.
      await loadPack(id);
      return;
    }
    loading = false;
    if (res.status === "error") {
      errorMessage = res.message;
      return;
    }
    if (res.status === "document") {
      selectedPackId = res.id;
      repoPath = res.repo_path;
      latchedVersion = res.latched_version;
      retired = res.retired;
      baselineJson = res.baselineDoc;
      documentJson = res.content;
      if (res.liveOnly) {
        statusMessage =
          "This is the text published to the running world. It was never merged, so a pull request compares it with the repository's text.";
      }
      showRawTextOf(res.id);
      computedDigest = null;
      cascadePacks = [];
      liveIncrementExport = false;
      history.clear();
      syncHistoryFlags();
    }
  }

  /** Fill the raw editor for the document just loaded, with its half-typed text if there is one. */
  function showRawTextOf(id: string): void {
    const draft = workspace.rawDraftOf(id);
    rawEditorText = draft ?? JSON.stringify(documentJson, null, 2);
    if (draft === undefined) return;
    showRawJson = true;
    statusMessage =
      "The raw JSON typed here earlier is back. It does not parse yet: correct it, or press Undo to drop it.";
  }

  function reportAutosaveFailure(err: unknown): void {
    const reason = err instanceof Error ? err.message : "storage refused the write";
    autosaveError = `This browser could not save the workspace (${reason}). A reload would lose ${workspace.size} staged file(s): save a snapshot file from Workspace & PR.`;
  }

  function syncWorkspaceSnapshot(): void {
    stagedFiles = workspace.list();
    if (keptAutosave?.key === WORKSPACE_AUTOSAVE_KEY) {
      autosaveError = "";
      return;
    }
    try {
      autosaveError = "";
      // A window whose storage event has not come yet still must not write over the other's work.
      const stored = globalThis.localStorage?.getItem(WORKSPACE_AUTOSAVE_KEY) ?? null;
      if (stored !== null && stored !== lastAutosave) {
        mergeOtherWindow(stored);
        // Merged also when the write below fails: a second merge would keep a second copy.
        lastAutosave = stored;
      }
      const next = workspace.isEmpty ? null : workspace.exportSnapshotJson();
      if (next !== null) {
        globalThis.localStorage?.setItem(WORKSPACE_AUTOSAVE_KEY, next);
      } else {
        globalThis.localStorage?.removeItem(WORKSPACE_AUTOSAVE_KEY);
      }
      lastAutosave = next;
    } catch (err) {
      reportAutosaveFailure(err);
    }
  }

  /** Why an edit from outside the raw editor may not change a pack now, or an empty text. */
  function rawDraftRefusal(packId: string): string {
    // The half-typed text knows nothing of the edit, and would undo it once it parses.
    return workspace.rawDraftOf(packId) === undefined
      ? ""
      : `${packId} holds raw JSON that does not parse yet, so nothing else may change it. Open it and correct the text, or press Undo to drop it.`;
  }

  function refuseOverRawDraft(packIds: readonly string[]): boolean {
    const refusal = packIds.map(rawDraftRefusal).find((r) => r !== "");
    if (refusal !== undefined) errorMessage = refusal;
    return refusal !== undefined;
  }

  function adoptBaseTexts(drifted: PreflightFileReport[]): string {
    const missed: string[] = [];
    const adopted: string[] = [];
    for (const file of drifted) {
      const id = workspace.rebase(file.path, file.base_content ?? null);
      (id === null ? missed : adopted).push(file.path);
      if (id !== null && id === selectedPackId) baselineJson = workspace.get(id)?.baselineDoc ?? null;
    }
    syncWorkspaceSnapshot();
    const parts: string[] = [];
    if (adopted.length > 0) {
      parts.push(
        `Now compared with the base branch: ${adopted.join(", ")}. Your text is unchanged. The diff shows as removed what the base branch has and your text has not, so put back what should stay, then download the set again.`,
      );
    }
    if (missed.length > 0) {
      parts.push(`Not a staged document: ${missed.join(", ")}. If it is a kept -vN copy, switch that off.`);
    }
    return parts.join(" ");
  }

  function stageCompanionEdit(
    packId: string,
    path: string,
    nextDoc: JsonValue,
    loaded: { baselineDoc: JsonValue | null; latchedVersion: number | null },
  ): void {
    workspace.stageEdit(packId, path, loaded.baselineDoc, nextDoc, loaded.latchedVersion);
    syncWorkspaceSnapshot();
  }

  /** Take the reply to a publish from the Stations tab. False when the pack was edited meanwhile. */
  function applyCompanionPublish(
    packId: string,
    path: string,
    signed: JsonValue,
    digest: string | null,
    cascade: JsonValue[],
    sentRevision: number,
    published: JsonValue,
  ): boolean {
    if (!workspace.markChecked(packId, path, signed, digest, [], cascade, sentRevision)) return false;
    workspace.markPublished(packId, published, workspace.revisionOf(packId));
    syncWorkspaceSnapshot();
    if (selectedPackId === packId) showActiveStagedCopy();
    return true;
  }

  /** Show the staged copy of the open document after something other than its editor changed it. */
  function showActiveStagedCopy(): void {
    const staged = workspace.get(selectedPackId);
    if (!staged) return;
    documentJson = JSON.parse(JSON.stringify(staged.currentDoc)) as JsonValue;
    computedDigest = staged.digest;
    // Half-typed raw text is in no staged copy, so it must not be written over.
    if (!rawSyntaxError) rawEditorText = JSON.stringify(staged.currentDoc, null, 2);
  }

  /** The raw editor's text is what the author sees, so no other text is signed or published. */
  function refuseUnparsedRawText(): boolean {
    if (!rawSyntaxError) return false;
    errorMessage = `JSON syntax: ${rawSyntaxError}. Correct the raw JSON first: it is not part of the document yet.`;
    return true;
  }

  function syncHistoryFlags(): void {
    const step = nextBatch();
    canUndo = history.canUndo || (step !== null && changedSinceBatch(step).length === 0);
    canRedo = history.canRedo;
  }

  function selectSubTab(next: StudioSubTab): void {
    subTab = next;
    const docs = buildTabDocumentPickerList(catalog.packs, stagedFiles, next);
    if (docs.length > 0 && !docs.some((d) => d.id === selectedPackId)) {
      void loadPack(docs[0]!.id);
    }
  }

  function applyStructuredEdit(nextDoc: JsonValue): void {
    // The raw editor would lose its half-typed text to this edit, or undo the edit once it parses.
    if (refuseUnparsedRawText()) return;
    if (documentJson !== null) {
      history.record(documentJson);
    }
    documentJson = nextDoc;
    forgetSignature();
    rawEditorText = JSON.stringify(nextDoc, null, 2);
    errorMessage = "";
    if (selectedPackId) {
      workspace.stageEdit(selectedPackId, repoPath, baselineJson, nextDoc, latchedVersion);
      syncWorkspaceSnapshot();
    }
    syncHistoryFlags();
  }

  function applyRawJsonEdit(nextText: string): void {
    rawEditorText = nextText;
    try {
      const parsed = JSON.parse(nextText) as JsonValue;
      if (documentJson !== null) {
        history.record(documentJson);
      }
      documentJson = parsed;
      forgetSignature();
      errorMessage = "";
      if (selectedPackId) {
        workspace.setRawDraft(selectedPackId, null);
        workspace.stageEdit(selectedPackId, repoPath, baselineJson, parsed, latchedVersion);
        syncWorkspaceSnapshot();
      }
      syncHistoryFlags();
    } catch (err) {
      if (selectedPackId) {
        workspace.setRawDraft(selectedPackId, nextText);
        syncWorkspaceSnapshot();
      }
      errorMessage = err instanceof Error ? `JSON syntax: ${err.message}` : "Invalid JSON";
    }
  }

  function syncActiveDocWithWorkspace(nextDoc: JsonValue): void {
    if (!selectedPackId) return;
    if (
      baselineJson !== null &&
      formatStagedFileContent(repoPath, nextDoc) === formatStagedFileContent(repoPath, baselineJson)
    ) {
      workspace.revert(selectedPackId);
    } else {
      workspace.stageEdit(selectedPackId, repoPath, baselineJson, nextDoc, latchedVersion);
    }
    syncWorkspaceSnapshot();
  }

  function undoEdit(): void {
    if (!documentJson) return;
    if (rawSyntaxError) {
      // The half-typed text is the last edit, and it is in no document of the history.
      workspace.setRawDraft(selectedPackId, null);
      rawEditorText = JSON.stringify(documentJson, null, 2);
      errorMessage = "";
      syncWorkspaceSnapshot();
      return;
    }
    const batch = nextBatch();
    const changed = batch ? changedSinceBatch(batch) : [];
    if (batch && changed.length === 0) {
      undoBatch(batch);
      return;
    }
    if (batch && history.atBatch) {
      if (batch.files.some((f) => f.id === selectedPackId)) {
        errorMessage = `Undo cannot take the batch edit back: ${changed.join(", ")} changed after it, and the other packs of the batch must go back together with it.`;
        return;
      }
      // The batch did not touch the open document, whose own older edits can still go back.
      // The step before it can be another batch, so Undo starts over.
      dropBatchStep();
      statusMessage = `Left the last batch edit in place: ${changed.join(", ")} changed after it.`;
      syncHistoryFlags();
      undoEdit();
      return;
    }
    const prev = history.undo(documentJson);
    if (prev !== null) {
      documentJson = prev;
      rawEditorText = JSON.stringify(prev, null, 2);
      forgetCheck();
      syncActiveDocWithWorkspace(prev);
      syncHistoryFlags();
    }
  }

  function redoEdit(): void {
    if (!documentJson || refuseUnparsedRawText()) return;
    const next = history.redo(documentJson);
    if (next !== null) {
      documentJson = next;
      rawEditorText = JSON.stringify(next, null, 2);
      forgetCheck();
      syncActiveDocWithWorkspace(next);
      syncHistoryFlags();
    }
  }

  /** Check and sign the open document. Returns whether it is now signed as it stands. */
  async function checkAndSign(): Promise<boolean> {
    if (!rpc || !documentJson || refuseUnparsedRawText()) return false;
    const targetId = selectedPackId;
    const sentRevision = workspace.revisionOf(targetId);
    checking = true;
    errorMessage = "";
    statusMessage = "";
    refusals = [];
    const res = await rpc.request({
      op: "check",
      id: targetId,
      content: documentJson,
      live_check: true,
    });
    checking = false;
    if (res.status === "error") {
      if (selectedPackId === targetId) {
        errorMessage = res.message;
      }
      return false;
    }
    if (res.status !== "checked") return false;
    const applied = workspace.markChecked(
      targetId,
      res.repo_path,
      res.pack,
      res.digest,
      res.refusals,
      res.cascade,
      sentRevision,
    );
    if (!applied) {
      statusMessage = `${targetId} changed while it was checked, so it is not signed. Check it again.`;
      return false;
    }
    syncWorkspaceSnapshot();
    // B-72: only mutate the active editor when the reply matches the currently selected document.
    if (selectedPackId !== targetId) {
      // The open document may still be one that this check's cascade changed.
      showActiveStagedCopy();
      return false;
    }
    refusals = res.refusals;
    computedDigest = res.digest;
    cascadePacks = res.cascade;
    if (res.pack !== null) {
      documentJson = res.pack;
      rawEditorText = JSON.stringify(res.pack, null, 2);
      const path = workspace.get(targetId)?.repoPath ?? res.repo_path;
      statusMessage = res.digest ? `Signed ${path} (digest ${res.digest.slice(0, 12)}…)` : `Validated ${path}`;
    }
    showActiveStagedCopy();
    const staged = workspace.get(targetId);
    if (staged && !staged.checked && res.refusals.length === 0) {
      statusMessage = `${targetId} now pins the staged version of a pack it requires. Check it again to sign it.`;
      return false;
    }
    return res.refusals.length === 0;
  }

  /** Every staged pack that `want` picks, each after the staged packs it requires. */
  function stagedCheckOrder(want: (file: StagedWorkspaceFile) => boolean): string[] {
    const files = workspace.list();
    // B-69: check in topological dependency order so upstream bumps update dependent requires pins before dependents are signed.
    const dag = buildPackDependencyDag(files, catalog.packs);
    const ordered = new Set([...dag.publishOrder, ...files.map((f) => f.id)]);
    return [...ordered].filter((id) => {
      const file = workspace.get(id);
      return file !== undefined && want(file);
    });
  }

  async function checkAllStaged(): Promise<void> {
    if (!rpc || workspace.size === 0 || refuseUnparsedRawText()) return;
    checkingAll = true;
    errorMessage = "";
    const outcomes = new Map<string, "signed" | "refused" | "changed">();
    // Signing one pack can raise a pin in another that this pass has signed already, so passes
    // repeat until every pack is signed or refused. Each pack is raised once at most, which bounds
    // them; the limit is for an author who goes on typing.
    let queue = stagedCheckOrder(() => true);
    for (let pass = 0; queue.length > 0 && pass <= workspace.size + 1; pass++) {
      for (const packId of queue) {
        const latest = workspace.get(packId);
        if (!latest) continue;
        if (workspace.rawDraftOf(packId) !== undefined) {
          outcomes.set(packId, "refused");
          errorMessage = `${packId} holds raw JSON that does not parse yet, so it was not checked. Open it and correct the text.`;
          continue;
        }
        const sentRevision = workspace.revisionOf(packId);
        const res = await rpc.request({
          op: "check",
          id: latest.id,
          content: latest.currentDoc,
          live_check: true,
        });
        if (res.status === "error") {
          outcomes.set(packId, "refused");
          errorMessage = res.message;
          continue;
        }
        if (res.status !== "checked") continue;
        const applied = workspace.markChecked(
          packId,
          res.repo_path,
          res.pack,
          res.digest,
          res.refusals,
          res.cascade,
          sentRevision,
        );
        if (!applied) {
          outcomes.set(packId, "changed");
          continue;
        }
        outcomes.set(packId, res.refusals.length === 0 ? "signed" : "refused");
        syncWorkspaceSnapshot();
        if (packId === selectedPackId) {
          refusals = res.refusals;
          cascadePacks = res.cascade;
        }
        showActiveStagedCopy();
      }
      queue = stagedCheckOrder(
        (f) => !f.checked && f.refusals.length === 0 && outcomes.get(f.id) !== "refused",
      );
    }
    checkingAll = false;
    syncWorkspaceSnapshot();
    for (const id of queue) outcomes.set(id, "changed");
    const count = (kind: string): number => [...outcomes.values()].filter((o) => o === kind).length;
    const changed = count("changed");
    statusMessage = `Batch Check complete: ${count("signed")} signed, ${count("refused")} refused${
      changed > 0 ? `, ${changed} changed meanwhile and not signed` : ""
    }.`;
  }

  function revertStagedFile(packId: string): void {
    const others = workspace.list().filter((f) => f.id !== packId);
    const signed = others.filter((f) => f.checked);
    const open = workspace.get(selectedPackId);
    const removed = workspace.revert(packId);
    syncWorkspaceSnapshot();
    if (!removed) return;
    if (open && !workspace.get(selectedPackId)) forgetCheck();
    if (open?.baselineDoc && !workspace.get(selectedPackId)) {
      baselineJson = open.baselineDoc;
      documentJson = JSON.parse(JSON.stringify(open.baselineDoc)) as JsonValue;
      rawEditorText = JSON.stringify(documentJson, null, 2);
    } else {
      showActiveStagedCopy();
    }
    const paths = (files: StagedWorkspaceFile[]): string => files.map((f) => f.repoPath).join(", ");
    const left = others.filter((f) => !workspace.get(f.id));
    const unsigned = signed.filter((f) => workspace.get(f.id)?.checked === false);
    statusMessage = `Reverted ${removed.repoPath}.`;
    if (left.length > 0) statusMessage += ` These only followed its new version and left too: ${paths(left)}.`;
    if (unsigned.length > 0) statusMessage += ` These must be signed again: ${paths(unsigned)}.`;
  }

  function revertAllStagedFiles(): void {
    const active = selectedPackId ? workspace.get(selectedPackId) : null;
    workspace.clear();
    syncWorkspaceSnapshot();
    if (active?.baselineDoc) {
      baselineJson = active.baselineDoc;
      documentJson = JSON.parse(JSON.stringify(active.baselineDoc)) as JsonValue;
      rawEditorText = JSON.stringify(documentJson, null, 2);
    }
    forgetCheck();
    statusMessage = "Cleared all staged workspace files.";
  }

  /**
   * Publish the open design to the world's registry (doc 31 D-31-9). The registry checks the rules, and
   * keeps the look for good as it is sent, so the look is checked first, also against its units.
   */
  async function publishDesign(design: UnitDesign): Promise<void> {
    const targetId = selectedPackId;
    const sentRevision = workspace.revisionOf(targetId);
    publishing = true;
    errorMessage = "";
    statusMessage = "";
    refusals = [];
    const outcome = await sendDesign(design);
    publishing = false;
    if (selectedPackId !== targetId) return;
    errorMessage = outcome.error ?? "";
    refusals = outcome.refusals ?? [];
    if (errorMessage || refusals.length > 0) return;
    const later =
      workspace.revisionOf(targetId) === sentRevision
        ? ""
        : " Your later edits are kept and are not published yet.";
    statusMessage = `Published ${design.id}@${design.version}: the game fields it after the next restart.${later}${outcome.note ?? ""}`;
  }

  async function sendDesign(design: UnitDesign): Promise<{ error?: string; refusals?: string[]; note?: string }> {
    if (!rpc || !designRpc) return { error: "Not connected to the server." };
    const found = await lookDrawing(design.id);
    if ("failure" in found) return { error: found.failure };
    const look = found.look;
    if (!look) {
      return { error: `No look draws ${design.id}. Bind the unit to a look in Looks & Dolls first.` };
    }
    const checked = await rpc.request({ op: "check", id: look.id, content: look.doc, live_check: false });
    if (checked.status === "error") return { error: checked.message };
    if (checked.status === "checked" && checked.refusals.length > 0) return { refusals: checked.refusals };
    const picture = localCapable() ? await pixelModule().catch(() => null) : null;
    const { refusals: unfit } = picture
      ? checkLookAgainstUnits(look.doc, hullUnitsCatalog(stagedFiles, catalog), (l, rules) =>
          picture.checkLook(l, rules),
        )
      : { refusals: [] };
    if (unfit.length > 0) return { refusals: unfit.map((line) => `look: ${line}`) };
    const answer = await designRpc.request({ op: "publish", ...design, look: look.doc });
    if (answer.status === "error") return { error: answer.message };
    return {
      refusals: answer.refusals,
      note: picture ? "" : " The picture module is not here, so the look was not checked against its units.",
    };
  }

  async function publishToWorld(): Promise<void> {
    if (!rpc || !documentJson || refuseUnparsedRawText()) return;
    if (openDesign) {
      await publishDesign(openDesign);
      return;
    }
    const targetId = selectedPackId;
    const sentRevision = workspace.revisionOf(targetId);
    publishing = true;
    errorMessage = "";
    statusMessage = "";
    refusals = [];
    const res = await rpc.request({
      op: "publish",
      id: targetId,
      content: documentJson,
      relocate_npcs: relocateNpcs,
    });
    publishing = false;
    if (res.status === "error") {
      if (selectedPackId === targetId) {
        errorMessage = res.message;
      }
      return;
    }
    if (res.status === "published") {
      let applied = workspace.revisionOf(targetId) === sentRevision;
      if (applied && res.pack !== null && targetId) {
        applied = workspace.markPublished(targetId, res.pack, sentRevision);
        syncWorkspaceSnapshot();
      }
      // B-72: apply active editor state only if the user has not switched to another pack.
      if (selectedPackId === targetId) {
        refusals = res.refusals;
        statusMessage = applied
          ? res.summary
          : `${res.summary} Your later edits are kept and are not published yet.`;
        if (applied && res.pack !== null) {
          documentJson = res.pack;
          rawEditorText = JSON.stringify(res.pack, null, 2);
        }
      }
      showActiveStagedCopy();
      const catRes = await rpc.request({ op: "catalog" });
      if (catRes.status === "catalog") {
        takeCatalog(catRes.catalog);
        const updatedPack = catalog.packs.find((p) => p.id === selectedPackId);
        if (updatedPack) {
          latchedVersion = updatedPack.latched_version;
          retired = updatedPack.retired;
        }
      }
    }
  }

  function downloadFile(filename: string, text: string): void {
    if (typeof document === "undefined") return;
    const isRhai = filename.trim().toLowerCase().endsWith(".rhai");
    const blob = new Blob([text.endsWith("\n") ? text : `${text}\n`], {
      type: isRhai ? "text/plain;charset=utf-8" : "application/json",
    });
    const url = URL.createObjectURL(blob);
    const a = document.createElement("a");
    a.href = url;
    a.download = filename.split("/").pop() ?? filename;
    a.click();
    URL.revokeObjectURL(url);
  }

  async function downloadForRepo(): Promise<void> {
    if (!(await checkAndSign()) || !documentJson) return;
    downloadFile(repoPath, formatStagedFileContent(repoPath, documentJson));
    const historicalVersion = historicalVersionOf(baselineJson, latchedVersion);
    if (liveIncrementExport && baselineJson && historicalVersion !== null) {
      const snapPath = historicalSnapshotPath(repoPath, historicalVersion);
      // The browser reads 10.0 as 10, and the digest of the old version is over the text as it was signed.
      statusMessage =
        `Downloaded ${repoPath}. To keep the old version, copy the file of your checkout before you replace it: ` +
        `cp ${repoPath} ${snapPath} (in crates/tacsim/content)`;
    }
  }

  function keepHistoricalCopy(packId: string, keep: boolean): void {
    workspace.setPreserveHistorical(packId, keep);
    if (packId === selectedPackId) liveIncrementExport = keep;
  }

  function toggleLiveIncrementExport(checked: boolean): void {
    liveIncrementExport = checked;
    if (selectedPackId && workspace.get(selectedPackId)) {
      workspace.setPreserveHistorical(selectedPackId, checked);
      syncWorkspaceSnapshot();
    }
  }
</script>

<svelte:window onkeydown={handleWindowKeydown} onstorage={handleStorageChange} />

<div class="content-studio">
  <div class="studio-header">
    <div class="pill-bar" role="tablist" aria-label="Content Studio families">
      <button
        type="button"
        role="tab"
        aria-selected={subTab === "stations"}
        class="pill"
        class:active={subTab === "stations"}
        onclick={() => selectSubTab("stations")}
      >
        Stations &amp; Storefronts ({catalog.stations.length})
      </button>
      <button
        type="button"
        role="tab"
        aria-selected={subTab === "npcs"}
        class="pill"
        class:active={subTab === "npcs"}
        onclick={() => selectSubTab("npcs")}
      >
        NPCs &amp; Cast ({catalog.npcs.length})
      </button>
      <button
        type="button"
        role="tab"
        aria-selected={subTab === "quests"}
        class="pill"
        class:active={subTab === "quests"}
        onclick={() => selectSubTab("quests")}
      >
        Quests
      </button>
      <button
        type="button"
        role="tab"
        aria-selected={subTab === "units"}
        class="pill"
        class:active={subTab === "units"}
        onclick={() => selectSubTab("units")}
      >
        Ships &amp; Units ({catalog.units.length})
      </button>
      <button
        type="button"
        role="tab"
        aria-selected={subTab === "looks"}
        class="pill"
        class:active={subTab === "looks"}
        onclick={() => selectSubTab("looks")}
      >
        Looks &amp; Dolls ({catalog.looks.length})
      </button>
      <button
        type="button"
        role="tab"
        aria-selected={subTab === "components"}
        class="pill"
        class:active={subTab === "components"}
        onclick={() => selectSubTab("components")}
      >
        Components &amp; Goods
      </button>
      <button
        type="button"
        role="tab"
        aria-selected={subTab === "corridor"}
        class="pill"
        class:active={subTab === "corridor"}
        onclick={() => selectSubTab("corridor")}
      >
        Corridor &amp; Relays
      </button>
      <button
        type="button"
        role="tab"
        aria-selected={subTab === "workspace"}
        class="pill"
        class:active={subTab === "workspace"}
        onclick={() => (subTab = "workspace")}
      >
        Workspace &amp; PR ({stagedFiles.length})
      </button>
    </div>

    <div class="pack-bar">
      <label class="pack-picker">
        <span class="muted">Document:</span>
        <select
          value={selectedPackId}
          onchange={(e) => void loadPack((e.currentTarget as HTMLSelectElement).value)}
        >
          {#each pickerDocuments as pack (pack.id)}
            <option value={pack.id}>
              {pack.staged ? "* " : ""}{pack.repo_path} ({pack.id}{pack.version !== null ? `@${pack.version}` : " [new]"})
            </option>
          {/each}
        </select>
      </label>

      {#if latchedVersion !== null}
        <span class="badge latched" title="Latched on the running world">
          Live v{latchedVersion}
        </span>
      {/if}
      {#if retired}
        <span class="badge retired" title="Retired on the running world">RETIRED</span>
      {/if}
      {#if documentJson}
        <button
          type="button"
          class={`badge check-pill check-${activeCheckStatus.kind}`}
          data-check-status={activeCheckStatus.kind}
          aria-label={`Server check status: ${activeCheckStatus.label}`}
          title={activeCheckStatus.title}
          disabled={checking || loading}
          onclick={() => void checkAndSign()}
        >
          {activeCheckStatus.label}
        </button>
      {/if}
      {#if uncheckedStagedCount > 0}
        <span
          class="badge check-unchecked"
          data-unchecked-count={uncheckedStagedCount}
          title="Staged files awaiting Check & Sign before PR submission"
        >
          {uncheckedStagedCount} unchecked
        </span>
      {/if}

      <div class="actions">
        <button type="button" onclick={() => (showGlobalSearch = !showGlobalSearch)}>
          {showGlobalSearch ? "Close Search" : "Global Search (Ctrl+K)"}
        </button>
        <button type="button" onclick={() => (showWizard ? (showWizard = false) : openWizard(null))}>
          {showWizard ? "Close Wizard" : "New Content Wizard"}
        </button>
        <button
          type="button"
          disabled={!documentJson}
          onclick={() => (showCloneBar = !showCloneBar)}
        >
          {showCloneBar ? "Cancel Clone" : "Clone Active"}
        </button>
        <button type="button" onclick={undoEdit} disabled={!canUndo && !rawSyntaxError} title="Undo">Undo</button>
        <button type="button" onclick={redoEdit} disabled={!canRedo} title="Redo">Redo</button>
        <button type="button" onclick={() => void checkAndSign()} disabled={checking || loading}>
          {checking ? "Checking…" : "Check & Sign"}
        </button>
        <button
          type="button"
          class="primary"
          onclick={() => void publishToWorld()}
          disabled={publishing || loading}
        >
          {publishing ? "Publishing…" : openDesign ? "Publish Design to World Registry" : "Publish to Running World"}
        </button>
        <button type="button" onclick={() => void downloadForRepo()} disabled={checking || loading}>
          Download for Repo ({repoPath})
        </button>
      </div>
    </div>

    {#if liveContext.totalJumpCount > 0 || liveContext.quickCreateActions.length > 0}
      <div class="inworld-bar" aria-label="In-world quick-edit shortcuts" data-testid="inworld-context-bar">
        <span class="muted" title={liveContext.summary}>In-world shortcuts:</span>
        {#if liveRoomShortcut}
          <button
            type="button"
            class="shortcut-chip"
            onclick={() => jumpToLiveTarget(liveRoomShortcut)}
          >
            Edit Current Room: {liveRoomShortcut.label}{#if liveContext.roomTarget?.stagedDirty} [staged]{/if}
          </button>
        {/if}
        {#if liveContext.portTarget}
          <button
            type="button"
            class="shortcut-chip"
            data-testid="inworld-port-jump"
            onclick={() => liveContext.portTarget && jumpToLiveTarget(liveContext.portTarget)}
          >
            Edit Port: {liveContext.portTarget.label}{#if liveContext.portTarget.stagedDirty} [staged]{/if}
          </button>
        {/if}
        {#each liveNpcShortcuts as npcTarget (npcTarget.entryId)}
          <button
            type="button"
            class="shortcut-chip npc"
            onclick={() => jumpToLiveTarget(npcTarget)}
          >
            Edit Character: {npcTarget.label}{#if liveContext.npcTargets.find((n) => n.entryId === npcTarget.entryId)?.stagedDirty} [staged]{/if}
          </button>
        {/each}
        {#each liveContext.questPackTargets as qTarget (qTarget.packId)}
          <button
            type="button"
            class="shortcut-chip"
            data-testid="inworld-quest-jump"
            onclick={() => jumpToLiveTarget(qTarget)}
          >
            Edit Quest Pack: {qTarget.label}{#if qTarget.stagedDirty} [staged]{/if}
          </button>
        {/each}
        {#if liveContext.unitTarget}
          <button
            type="button"
            class="shortcut-chip"
            data-testid="inworld-unit-jump"
            onclick={() => liveContext.unitTarget && jumpToLiveTarget(liveContext.unitTarget)}
          >
            Edit Unit: {liveContext.unitTarget.label}{#if liveContext.unitTarget.stagedDirty} [staged]{/if}
          </button>
        {/if}
        {#if liveContext.lookTarget}
          <button
            type="button"
            class="shortcut-chip"
            data-testid="inworld-look-jump"
            onclick={() => liveContext.lookTarget && jumpToLiveTarget(liveContext.lookTarget)}
          >
            Edit Look: {liveContext.lookTarget.label}{#if liveContext.lookTarget.stagedDirty} [staged]{/if}
          </button>
        {/if}
        {#each liveContext.quickCreateActions as act (`${act.domain}:${act.roomId || act.unitId}`)}
          <button
            type="button"
            class="shortcut-chip"
            data-testid={`inworld-quick-create-${act.domain}`}
            title={act.reason}
            onclick={() => openWizard(act.domain, act)}
          >
            + {act.label}
          </button>
        {/each}
      </div>
    {/if}
  </div>

  {#if showGlobalSearch}
    <GlobalSearchModal
      {catalog}
      {stagedFiles}
      onApplyRefactor={applyBatchWorkspaceEdits}
      onJump={(tab, packId, label) => {
        subTab = tab;
        void loadPack(packId);
        statusMessage = `Opened ${label} (${packId}) from Global Search.`;
      }}
      onClose={() => (showGlobalSearch = false)}
    />
  {/if}
  {#if showWizard}
    {#key wizardStart}
      <StudioWizardModal
        {catalog}
        {stagedFiles}
        place={wizardStart.place}
        initialDomain={wizardStart.domain ??
          (subTab === "looks"
            ? "look"
            : subTab === "units"
              ? "unit"
              : subTab === "components"
                ? "component"
                : subTab === "quests"
                  ? "quest"
                  : subTab === "corridor"
                    ? "storefront"
                    : "station")}
        onGenerate={(res) => {
          handleWizardGenerate(res);
        }}
        onSubmitStorefront={handleStorefrontBundleSubmit}
        onClose={() => {
          showWizard = false;
        }}
      />
    {/key}
  {/if}
  {#if showCloneBar && documentJson}
    <div class="inworld-bar" role="region" aria-label="Clone active document bar">
      <span class="muted">Clone <code>{repoPath}</code> as:</span>
      <input
        type="text"
        class="clone-in"
        placeholder="new_slug (e.g. corvette_escort)"
        bind:value={cloneSlug}
      />
      <input
        type="text"
        class="clone-in"
        placeholder="Optional display label"
        bind:value={cloneLabel}
      />
      <button
        type="button"
        class="primary"
        disabled={cloneFamilyBatch ? cloneFamilyBatch.readyCount === 0 : cloneVerification?.packIdCollision === true}
        onclick={submitCloneActive}
      >
        {cloneFamilyBatch
          ? `Stage Variant Family (${cloneFamilyBatch.readyCount}/${cloneFamilyBatch.requestedCount})`
          : "Stage Cloned File"}
      </button>
      {#if clonePreview}
        <span class="muted">
          Target: <code>{clonePreview.newRepoPath}</code> (<code>{clonePreview.newId}</code>)
        </span>
      {/if}
      {#if cloneFamilyBatch}
        <span class="muted" data-testid="clone-verification-preview">
          {cloneFamilyBatch.summary}
        </span>
      {:else if cloneVerification}
        <span class="muted" data-testid="clone-verification-preview">
          {cloneVerification.summary}
        </span>
      {/if}
    </div>
  {/if}

  {#if keptAutosave}
    <div class="banner error" role="alert">
      {keptAutosave.reason}
      The saved text is kept{keptAutosave.key === WORKSPACE_AUTOSAVE_KEY
        ? ", and new edits are not saved in this browser until you discard it"
        : ""}.
      <button type="button" class="small-btn" onclick={downloadKeptAutosave}>Download Saved Text</button>
      <button type="button" class="small-btn" onclick={discardKeptAutosave}>Discard Saved Text</button>
    </div>
  {/if}
  {#if autosaveError}
    <div class="banner error" role="alert">{autosaveError}</div>
  {/if}
  {#if errorMessage}
    <div class="banner error" role="alert">{errorMessage}</div>
  {/if}
  {#if refusals.length > 0}
    <div class="banner error" role="alert">
      <strong>Validation refusals ({refusals.length}):</strong>
      <ul>
        {#each refusals as ref, i (i)}
          <li>{ref}</li>
        {/each}
      </ul>
    </div>
  {/if}
  {#if statusMessage}
    <div class="banner ok">{statusMessage}</div>
  {/if}

  {#if cascadePacks.length > 0}
    <div class="banner cascade" data-testid="cascade-notice-banner">
      <strong>Cascade notice:</strong> {cascadePacks.length} dependent pack{cascadePacks.length === 1 ? "" : "s"} require re-signing for this version change:
      <button
        type="button"
        class="small-btn"
        onclick={() => {
          const first = cascadePacks[0] as Record<string, unknown> | undefined;
          workspaceFocusPackId = typeof first?.id === "string" ? first.id : "";
          subTab = "workspace";
        }}
      >
        Review in PR Workspace
      </button>
      {#if uncheckedStagedCount > 0}
        <button
          type="button"
          class="small-btn"
          disabled={checkingAll}
          onclick={() => void checkAllStaged()}
        >
          {checkingAll ? "Re-Signing..." : `Re-Sign Unchecked (${uncheckedStagedCount})`}
        </button>
      {/if}
      {#each cascadePacks as c, i (i)}
        {@const dep = c as Record<string, unknown>}
        {#if typeof dep.id === "string" && dep.id}
          <button
            type="button"
            class="small-btn"
            onclick={() => openPackInEditor(String(dep.id))}
          >
            Open {dep.id}
          </button>
        {/if}
        <button
          type="button"
          class="small-btn"
          onclick={() => downloadFile(String(dep.repo_path), JSON.stringify(dep.pack, null, 2))}
        >
          Download {dep.repo_path} (v{dep.version})
        </button>
      {/each}
    </div>
  {/if}

  <div class="studio-body">
    <div class="summary-pane">
      <h4>Catalog &amp; Export</h4>
      <p class="muted">
        Path: <code>{#each fullRepoPath(repoPath).split("/") as part, at (at)}{#if at > 0}/<wbr />{/if}{part}{/each}</code>
      </p>
      {#if computedDigest}
        <p class="muted">
          Canonical SHA-256: <code>{computedDigest.slice(0, 16)}…</code>
        </p>
      {/if}
      <label class="checkbox-row">
        <input
          type="checkbox"
          checked={liveIncrementExport}
          onchange={(e) => toggleLiveIncrementExport((e.currentTarget as HTMLInputElement).checked)}
        />
        <span>Live-world version bump (keep historical <code>{historicalSnapshotPath(repoPath, historicalVersionOf(baselineJson, latchedVersion) ?? 1)}</code>)</span>
      </label>
      <details class="snippet-box">
        <summary>What a new file needs in the repository</summary>
        <pre>{newPackRegistrationSnippet(selectedPackId, repoPath)}</pre>
      </details>
    </div>

    <div class="editor-pane">
      {#if gunPacksFailed && (subTab === "units" || subTab === "components" || subTab === "workspace")}
        <div class="banner" role="status" data-testid="gun-packs-unread">
          The server's gun, ammunition and space mount packs could not all be read. A gun may be scored
          with its shipped figures, and a reference that leads nowhere is not marked.
          <button type="button" class="small-btn" onclick={() => void readGunPacks()}>Read them again</button>
        </div>
      {/if}
      {#if subTab === "stations"}
        <StationLayoutStudio
          {documentJson}
          {catalog}
          {stagedFiles}
          {rpc}
          onChange={applyStructuredEdit}
          onCompanionChange={stageCompanionEdit}
          companionRevisionOf={(id) => workspace.revisionOf(id)}
          companionRefusal={rawDraftRefusal}
          onCompanionPublished={applyCompanionPublish}
          onOpenPack={openPackInEditor}
          onStatus={(msg) => (statusMessage = msg)}
          onError={(msg) => (errorMessage = msg)}
        />
      {:else if subTab === "workspace"}
        <IntegrityAuditPanel
          {catalog}
          {stagedFiles}
          onOpenPack={openPackInEditor}
          onApplyWorkspaceFixes={applyBatchWorkspaceEdits}
          onLaunchWizard={(dom) => openWizard(dom)}
        />
        <WorkspacePrDrawer
          {stagedFiles}
          {catalog}
          preferredSelectedId={workspaceFocusPackId}
          catalogPacks={catalog.packs}
          codeBoundIds={catalog.npcs.filter((n) => n.code_bound).map((n) => n.entry_id)}
          {checkingAll}
          onCheckAll={checkAllStaged}
          onSelectFile={openPackInEditor}
          onRevertFile={revertStagedFile}
          refusePrune={refuseOverRawDraft}
          onRevertAll={revertAllStagedFiles}
          onToggleHistorical={(id, preserve) => {
            keepHistoricalCopy(id, preserve);
            syncWorkspaceSnapshot();
          }}
          onApplyBatchEdits={applyBatchWorkspaceEdits}
          author={app.session.character?.name}
          onAdoptBase={adoptBaseTexts}
          onExportSnapshot={exportWorkspaceSnapshot}
          onImportSnapshot={(raw) => restoreWorkspaceSnapshot(raw)}
          onStatus={(msg) => (statusMessage = msg)}
          onError={(msg) => (errorMessage = msg)}
        />
      {:else if subTab === "npcs"}
        <NpcStudio
          {documentJson}
          {catalog}
          {stagedFiles}
          {rpc}
          bind:relocateNpcs
          onChange={applyStructuredEdit}
          onStatus={(msg) => (statusMessage = msg)}
          onError={(msg) => (errorMessage = msg)}
        />
      {:else if subTab === "quests"}
        <QuestStudio
          packId={selectedPackId}
          {latchedVersion}
          {documentJson}
          {catalog}
          {stagedFiles}
          {rpc}
          onChange={applyStructuredEdit}
          onStatus={(msg) => (statusMessage = msg)}
          onError={(msg) => (errorMessage = msg)}
        />
      {:else if subTab === "units"}
        <ShipUnitStudio
          {documentJson}
          {catalog}
          {stagedFiles}
          {rpc}
          onChange={applyStructuredEdit}
          onStatus={(msg) => (statusMessage = msg)}
          onNewDesign={(name) => void startDesign(name)}
        />
      {:else if subTab === "looks"}
        <LookStudio
          {documentJson}
          catalog={lookCatalog}
          onChange={applyStructuredEdit}
          onStatus={(msg) => (statusMessage = msg)}
        />
      {:else if subTab === "components"}
        {#if openKinds.has("arena")}
          <div class="arena-map">
            <LazyPanel
              name="the Terrain & Arena Studio"
              load={() => import("./MapEditorStudio.svelte")}
              props={{ app, arenaDoc: documentJson, onArenaChange: applyStructuredEdit, catalog, stagedFiles }}
            />
          </div>
        {/if}
        {#if !openKinds.has("arena") || openKinds.size > 1}
          <CatalogStudio {documentJson} {catalog} {stagedFiles} onChange={applyStructuredEdit} />
        {/if}
      {:else if subTab === "corridor"}
        <CorridorStudio {documentJson} {catalog} {stagedFiles} onChange={applyStructuredEdit} />
      {/if}
      <div class="pane-head">
        <span>Canonical Pack / Table JSON (<code>{selectedPackId}</code>)</span>
        <button
          type="button"
          class="small-btn"
          onclick={() => (showRawJson = !showRawJson)}
        >
          {showRawJson ? "Hide Raw JSON" : "Show Raw JSON"}
        </button>
      </div>
      {#if showRawJson}
        <textarea
          class="json-textarea"
          spellcheck="false"
          value={rawEditorText}
          oninput={(e) => applyRawJsonEdit((e.currentTarget as HTMLTextAreaElement).value)}
        ></textarea>
      {/if}
    </div>
  </div>
</div>

<style>
  .content-studio {
    display: flex;
    flex-direction: column;
    height: 100%;
    min-height: 0;
    color: var(--fg, #d8dee9);
    font-size: 12px;
  }

  /* The map studio fills the height that it is given. */
  .arena-map {
    height: min(56rem, 82vh);
    border: 1px solid var(--border, #2a2f3a);
  }

  .studio-header {
    display: flex;
    flex-direction: column;
    gap: 0.45rem;
    padding: 0.5rem 0.65rem;
    border-bottom: 1px solid var(--border, #2a2f3a);
    background: var(--bg-elev, #141821);
  }

  .pill-bar {
    display: flex;
    gap: 0.35rem;
    flex-wrap: wrap;
  }

  .pill {
    background: rgba(255, 255, 255, 0.04);
    border: 1px solid var(--border, #2a2f3a);
    color: var(--muted, #8892b0);
    border-radius: 999px;
    padding: 0.22rem 0.7rem;
    font: inherit;
    font-weight: 600;
    cursor: pointer;
  }

  .pill.active {
    color: var(--accent, #88c0d0);
    border-color: var(--accent, #88c0d0);
    background: rgba(136, 192, 208, 0.12);
  }

  .pack-bar {
    display: flex;
    align-items: center;
    gap: 0.5rem;
    flex-wrap: wrap;
  }

  .inworld-bar {
    display: flex;
    align-items: center;
    gap: 0.4rem;
    flex-wrap: wrap;
    padding-top: 0.25rem;
    border-top: 1px dashed rgba(255, 255, 255, 0.08);
  }

  .shortcut-chip {
    background: rgba(56, 139, 253, 0.14);
    border: 1px solid rgba(88, 166, 255, 0.45);
    color: #79c0ff;
    border-radius: 999px;
    padding: 0.16rem 0.65rem;
    font: inherit;
    font-size: 11px;
    cursor: pointer;
  }

  .shortcut-chip.npc {
    background: rgba(63, 185, 80, 0.14);
    border-color: rgba(86, 211, 100, 0.45);
    color: #56d364;
  }

  .pack-picker {
    display: flex;
    align-items: center;
    gap: 0.35rem;
  }

  .pack-picker select {
    background: var(--bg, #0f1218);
    color: inherit;
    border: 1px solid var(--border, #2a2f3a);
    border-radius: 3px;
    padding: 0.2rem 0.4rem;
    font: inherit;
  }

  .actions {
    margin-left: auto;
    display: flex;
    gap: 0.35rem;
    flex-wrap: wrap;
  }

  button {
    background: var(--btn-bg, #1e2430);
    color: inherit;
    border: 1px solid var(--border, #2e3440);
    border-radius: 3px;
    padding: 0.22rem 0.55rem;
    font: inherit;
    cursor: pointer;
  }

  button.primary {
    border-color: var(--accent, #88c0d0);
    color: var(--accent, #88c0d0);
  }

  button:disabled {
    opacity: 0.5;
    cursor: default;
  }

  .badge {
    font-size: 10px;
    padding: 0.1rem 0.4rem;
    border-radius: 3px;
    font-weight: 600;
  }

  .badge.latched {
    background: rgba(163, 190, 140, 0.18);
    color: #a3be8c;
  }

  .badge.retired {
    background: rgba(191, 97, 106, 0.2);
    color: #bf616a;
  }

  .badge.check-pill {
    cursor: pointer;
    border: 1px solid rgba(148, 163, 184, 0.35);
    font-weight: 600;
  }

  .badge.check-checked {
    background: rgba(16, 185, 129, 0.2);
    border-color: rgba(52, 211, 153, 0.5);
    color: #6ee7b7;
  }

  .badge.check-unchecked {
    background: rgba(245, 158, 11, 0.2);
    border-color: rgba(251, 191, 36, 0.55);
    color: #fde68a;
  }

  .badge.check-refused {
    background: rgba(244, 63, 94, 0.22);
    border-color: rgba(251, 113, 133, 0.55);
    color: #fda4af;
  }

  .badge.check-checking {
    background: rgba(56, 189, 248, 0.2);
    border-color: rgba(56, 189, 248, 0.45);
    color: #7dd3fc;
  }

  .badge.check-clean {
    background: rgba(100, 116, 139, 0.18);
    color: #cbd5e1;
  }

  .banner {
    padding: 0.4rem 0.65rem;
    border-bottom: 1px solid var(--border, #2a2f3a);
  }

  .banner.error {
    background: rgba(191, 97, 106, 0.16);
    color: #ebcb8b;
  }

  .banner.ok {
    background: rgba(163, 190, 140, 0.14);
    color: #a3be8c;
  }

  .banner.cascade {
    background: rgba(235, 203, 139, 0.14);
    color: #ebcb8b;
    display: flex;
    align-items: center;
    gap: 0.5rem;
    flex-wrap: wrap;
  }

  .studio-body {
    flex: 1;
    min-height: 0;
    display: grid;
    grid-template-columns: 280px minmax(0, 1fr);
  }

  .summary-pane {
    padding: 0.65rem;
    border-right: 1px solid var(--border, #2a2f3a);
    overflow-y: auto;
    display: flex;
    flex-direction: column;
    gap: 0.5rem;
  }

  .summary-pane code {
    overflow-wrap: anywhere;
  }

  .summary-pane h4 {
    margin: 0;
  }

  .checkbox-row {
    display: flex;
    align-items: flex-start;
    gap: 0.4rem;
  }

  .snippet-box pre {
    white-space: pre-wrap;
    word-break: break-all;
    background: rgba(0, 0, 0, 0.25);
    padding: 0.4rem;
    border-radius: 3px;
    font-size: 11px;
  }

  /* A studio is longer than the pane, so the pane scrolls and presses none of it flat. */
  .editor-pane {
    display: flex;
    flex-direction: column;
    min-height: 0;
    overflow-y: auto;
    padding: 0.5rem;
  }

  .editor-pane > :global(*) {
    flex-shrink: 0;
  }

  .pane-head {
    padding: 0.35rem 0.65rem;
    border-bottom: 1px solid var(--border, #2a2f3a);
    color: var(--muted, #8892b0);
  }

  .json-textarea {
    flex: 1;
    width: 100%;
    min-height: 24rem;
    resize: none;
    border: none;
    background: var(--bg, #0f1218);
    color: inherit;
    font-family: monospace;
    font-size: 12px;
    padding: 0.65rem;
    box-sizing: border-box;
  }

  .muted {
    color: var(--muted, #8892b0);
  }

  .clone-in {
    background: #0d1117;
    color: #e6edf3;
    border: 1px solid #30363d;
    border-radius: 4px;
    padding: 0.18rem 0.45rem;
    font: inherit;
    min-width: 150px;
  }
</style>
