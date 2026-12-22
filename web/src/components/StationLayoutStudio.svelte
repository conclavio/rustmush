<script lang="ts">
  // Interactive 2D Multi-Deck Station Layout, NPC & Storefront Visualizer (Content Studio PR 3).
  import { untrack } from "svelte";
  import type { JsonValue } from "$lib/proto";
  import { type ContentStudioRpc, readForEdit } from "$lib/content/rpc";
  import type { CatalogData } from "$lib/content/store";
  import type { StagedWorkspaceFile } from "$lib/content/workspace-pr";
  import {
    type Rect2D,
    type StationBlueprint,
    type StationOverlays,
    type StationRoomNode,
    type StationValidationIssue,
    type StationVendorOverlay,
    addStationDeck,
    addStationExit,
    addStationFeature,
    addStationRoom,
    addStationStorefrontItem,
    buildStationOverlays,
    castPackIdForStation,
    castRepoPathForStation,
    duplicateStationRoom,
    extractStationBlueprint,
    reassignStationNpcRoom,
    reassignStationVendorStorefront,
    removeStationDeck,
    removeStationExit,
    removeStationFeature,
    removeStationNpcInCastDoc,
    removeStationRoom,
    stationRoomRemovalWarnings,
    removeStationStorefrontInLaneDoc,
    removeStationStorefrontItem,
    renameStationDeck,
    resolveStorefrontRefForRoom,
    snapToGrid,
    updateStationExit,
    updateStationRoomMeta,
    updateStationRoomRect,
    updateStationStorefrontItem,
    upsertStationNpcInCastDoc,
    upsertStationStorefrontInLaneDoc,
    validateStationBlueprint,
  } from "$lib/content/station-layout-editor";
  import {
    addEmergencyBulkheadEscape,
    analyzeStationEvacuation,
    analyzeStationStructuralResilience,
    analyzeStationWalkability,
    extractMultiDeckStack,
    findShortestRoomPath,
    linkRedundantBypassCorridor,
    repairAllWalkabilityIssues,
    repairMissingReturnExit,
    type MultiDeckStackSummary,
    type ShortestPathResult,
    type StationEvacuationReport,
    type StationStructuralResilienceReport,
    type StationWalkabilityReport,
  } from "$lib/content/station-walkability";
  import {
    autoSanitizeStationProse,
    lintStationProse,
    type StationProseLintReport,
  } from "$lib/content/station-prose-linter";
  import {
    STATION_WING_PRESETS,
    type StationGeometryAuditReport,
    type StationWingKind,
    auditStationFloorplanGeometry,
    autoArrangeStationDeck,
    autoPackAndRepairStationGeometry,
    renderDeckBlueprintSvg,
    stampStationWingTemplate,
  } from "$lib/content/station-autolayout";
  import {
    analyzeStationOccupancy,
    applyOccupancyRebalanceToCastDoc,
    planOccupancyRebalance,
    type StationOccupancyRebalancePlan,
    type StationOccupancyReport,
  } from "$lib/content/station-occupancy";
  import {
    analyzeStationDetailReadiness,
    auditCatalogStationAtmosphere,
    healStationDetails,
    seedMissingStationDetails,
    type CatalogStationAtmosphereBenchmark,
    type StationDetailAuditReport,
    type StationDetailReadinessReport,
  } from "$lib/content/station-detail-audit";
  import {
    analyzeStationPortAccessReadiness,
    optimizeStationPortAccess,
    repairStationPortBindings,
    type StationPortAccessReadinessReport,
    type StationPortBindingReport,
  } from "$lib/content/station-port-binding-audit";
  import {
    analyzeStationReleaseGate,
    auditCatalogStationPortfolioMatrix,
    healStationReleaseGateFull,
    isCastPackDoc,
    isStationPackDoc,
    type StationPortfolioPackInput,
    type StationReleaseGateReport,
  } from "$lib/content/station-release-gate";

  type CanvasTool = "select" | "add-room" | "connect-exit";
  type InspectorTab = "layout" | "npcs" | "storefronts";

  /** A pack edited beside the station: its cast, or the lane pack that holds its port. */
  interface CompanionPack {
    id: string;
    repoPath: string;
    /** `none`: the server has no such pack, so an edit may start it. `failed`: it may have one. */
    state: "none" | "loading" | "ready" | "failed";
    error: string;
    doc: JsonValue | null;
    /** What the edits started from; it goes with them, so that a pull request can compare. */
    baselineDoc: JsonValue | null;
    latchedVersion: number | null;
    dirty: boolean;
    /** Whether the workspace holds this pack. */
    staged: boolean;
  }
  type CompanionSlot = "cast" | "lane";

  let {
    documentJson,
    catalog = null,
    stagedFiles = [],
    rpc = null,
    onChange,
    onCompanionChange,
    companionRevisionOf,
    companionRefusal,
    onCompanionPublished,
    onOpenPack,
    onStatus,
    onError,
  }: {
    documentJson: JsonValue | null;
    catalog?: CatalogData | null;
    stagedFiles?: readonly StagedWorkspaceFile[];
    rpc?: ContentStudioRpc | null;
    onChange: (nextDoc: JsonValue) => void;
    onCompanionChange?: (
      packId: string,
      repoPath: string,
      nextDoc: JsonValue,
      loaded: { baselineDoc: JsonValue | null; latchedVersion: number | null },
    ) => void;
    /** The workspace's edit count of a pack. Both this and the next are needed to publish one. */
    companionRevisionOf?: (packId: string) => number;
    /** Why a pack may not be changed or published from here now, or an empty text. */
    companionRefusal?: (packId: string) => string;
    /** Hand over what was signed and what was then published. False when the pack was edited since `sentRevision`. */
    onCompanionPublished?: (
      packId: string,
      repoPath: string,
      signed: JsonValue,
      digest: string | null,
      cascade: JsonValue[],
      sentRevision: number,
      published: JsonValue,
    ) => boolean;
    /** Open another pack in the editor, such as the crew pack that owns an NPC listed here. */
    onOpenPack?: (packId: string) => void;
    onStatus?: (msg: string) => void;
    onError?: (msg: string) => void;
  } = $props();

  let activeDeck = $state<number>(1);
  let activeTool = $state<CanvasTool>("select");
  let inspectorTab = $state<InspectorTab>("layout");
  let gridSize = $state<number>(5);
  let zoom = $state<number>(1);
  let selectedRoomId = $state<string | null>(null);
  let connectSourceRoomId = $state<string | null>(null);
  let connectPortalMode = $state<string>("");
  let connectOneWay = $state<boolean>(false);
  let connectHoverWorld = $state<[number, number] | null>(null);
  let connectQuickTargetId = $state<string>("");
  let showAllStationNpcs = $state<boolean>(false);
  let newAskGood = $state<string>("provisions");
  let newAskPrice = $state<number>(14);

  // Companion documents loaded lazily over RPC so staff can co-edit NPCs & storefronts right on the map
  const NO_COMPANION: CompanionPack = {
    id: "",
    repoPath: "",
    state: "none",
    error: "",
    doc: null,
    baselineDoc: null,
    latchedVersion: null,
    dirty: false,
    staged: false,
  };
  let companions = $state.raw<Record<CompanionSlot, CompanionPack>>({
    cast: NO_COMPANION,
    lane: { ...NO_COMPANION, id: "tacsim.lane.ceres_phobos", repoPath: "lane/ceres_phobos.json" },
  });
  // Numbers each load, so that a reply to an earlier one is known and dropped.
  const companionLoads: Record<CompanionSlot, number> = { cast: 0, lane: 0 };
  let loadedForStation = "";
  const cast = $derived(companions.cast);
  const lane = $derived(companions.lane);
  const castDoc = $derived(cast.doc);
  const laneDoc = $derived(lane.doc);
  const castBlocked = $derived(cast.state === "loading" || cast.state === "failed");
  let companionBusy = $state<boolean>(false);
  let roomQuickJumpId = $state<string>("");

  // Drag state for direct manipulation on SVG blueprint (commits 1 Undo step on pointerup)
  let svgEl = $state<SVGSVGElement | null>(null);
  let dragState = $state<{
    roomId: string;
    mode: "move" | "resize";
    startWorldX: number;
    startWorldY: number;
    origRect: Rect2D;
    previewRect: Rect2D;
    moved: boolean;
  } | null>(null);

  // Quick-add form drafts
  let newDeckName = $state<string>("");
  let newDetailKey = $state<string>("");
  let newDetailText = $state<string>("");
  let newItemName = $state<string>("");
  let newItemDesc = $state<string>("");
  let newNpcName = $state<string>("");
  let newNpcTier = $state<string>("supporting");
  let newNpcPersona = $state<string>("");
  /** The act that waits for a second press, and what the author was told it will do. */
  let armed = $state.raw<{ act: string; warning: string } | null>(null);
  let editingNpcId = $state<string | null>(null);
  let selectedVendorIdx = $state<number | null>(null);
  let newVendorOrg = $state<string>("");
  let newVendorGood = $state<string>("provisions");
  let newVendorAskPrice = $state<number>(12);
  let newVendorStockQty = $state<number>(500);
  let newVendorSignatory = $state<string>("");

  let showWalkabilityOverlay = $state<boolean>(false);
  let showOccupancyHeatmap = $state<boolean>(false);
  let showMultiDeckStack = $state<boolean>(false);
  let showOccupancyDrawer = $state<boolean>(false);
  let showProseLinter = $state<boolean>(false);
  let showDetailAudit = $state<boolean>(false);
  let showPortBindingAudit = $state<boolean>(false);
  let showEvacuationDrawer = $state<boolean>(false);
  let showResilienceDrawer = $state<boolean>(false);
  let showReleaseGateDrawer = $state<boolean>(false);
  let wingTemplateKind = $state<StationWingKind>("market_wing");
  let pathFromRoomId = $state<string>("");
  let pathToRoomId = $state<string>("");

  const blueprint = $derived<StationBlueprint | null>(extractStationBlueprint(documentJson));
  const proseLint = $derived<StationProseLintReport>(lintStationProse(blueprint));
  const detailReadiness = $derived<StationDetailReadinessReport>(
    analyzeStationDetailReadiness(blueprint),
  );
  const detailAudit = $derived<StationDetailAuditReport>(detailReadiness.audit);
  const catalogAtmosphere = $derived<CatalogStationAtmosphereBenchmark | null>(
    catalog ? auditCatalogStationAtmosphere(catalog) : null,
  );
  const portAccessReadiness = $derived<StationPortAccessReadinessReport>(
    analyzeStationPortAccessReadiness(blueprint, catalog),
  );
  const portBindingAudit = $derived<StationPortBindingReport>(portAccessReadiness.audit);
  const overlays = $derived<StationOverlays | null>(
    blueprint ? buildStationOverlays(blueprint, catalog, castDoc, laneDoc) : null,
  );
  const occupancy = $derived<StationOccupancyReport>(
    analyzeStationOccupancy(blueprint, overlays),
  );
  const occupancyRebalance = $derived<StationOccupancyRebalancePlan>(
    planOccupancyRebalance(blueprint, overlays),
  );
  const occupancyByRoom = $derived(
    new Map(occupancy.rooms.map((r) => [r.roomId, r])),
  );
  const issues = $derived<StationValidationIssue[]>(
    blueprint ? validateStationBlueprint(blueprint, overlays) : [],
  );
  const walkability = $derived<StationWalkabilityReport | null>(
    blueprint ? analyzeStationWalkability(blueprint, pathFromRoomId || undefined) : null,
  );
  const evacuation = $derived<StationEvacuationReport>(
    analyzeStationEvacuation(blueprint),
  );
  const resilience = $derived<StationStructuralResilienceReport>(
    analyzeStationStructuralResilience(blueprint),
  );
  const releaseGate = $derived<StationReleaseGateReport | null>(
    documentJson ? analyzeStationReleaseGate(documentJson, catalog) : null,
  );
  let stationPortfolioCopyNote = $state<string>("");
  const catalogStationPortfolio = $derived.by(() => {
    const packs: StationPortfolioPackInput[] = [];
    let activeManifestId = "";
    if (documentJson && (isStationPackDoc(documentJson) || isCastPackDoc(documentJson))) {
      const m = (documentJson as Record<string, unknown>).manifest;
      if (m && typeof m === "object" && !Array.isArray(m)) {
        activeManifestId = String((m as Record<string, unknown>).id ?? "").trim();
      }
      packs.push({ packId: activeManifestId || "active_station", doc: documentJson });
    }
    if (castDoc && isCastPackDoc(castDoc)) {
      const cm = (castDoc as Record<string, unknown>).manifest;
      const cid =
        cm && typeof cm === "object" && !Array.isArray(cm)
          ? String((cm as Record<string, unknown>).id ?? "").trim()
          : "";
      packs.push({ packId: cid || "companion_cast", doc: castDoc });
    }
    let skippedSelf = false;
    for (const sf of stagedFiles) {
      if (!sf.currentDoc || (!isStationPackDoc(sf.currentDoc) && !isCastPackDoc(sf.currentDoc))) continue;
      if (sf.currentDoc === documentJson || sf.currentDoc === castDoc) continue;
      if (!skippedSelf && activeManifestId && sf.id === activeManifestId) {
        skippedSelf = true;
        continue;
      }
      packs.push({ packId: sf.repoPath || sf.id, doc: sf.currentDoc });
    }
    return packs.length > 0 ? auditCatalogStationPortfolioMatrix(packs, catalog) : null;
  });

  async function copyStationPortfolioMarkdown(): Promise<void> {
    if (!catalogStationPortfolio) return;
    if (typeof navigator !== "undefined" && navigator.clipboard?.writeText) {
      try {
        await navigator.clipboard.writeText(catalogStationPortfolio.markdownReport);
        stationPortfolioCopyNote = "Copied Station Portfolio (.md)";
        return;
      } catch {
        // fall through
      }
    }
    stationPortfolioCopyNote = "Generated Station Portfolio (.md)";
  }
  const geometryAudit = $derived<StationGeometryAuditReport | null>(
    documentJson ? auditStationFloorplanGeometry(documentJson) : null,
  );
  const multiDeckStack = $derived<MultiDeckStackSummary>(
    extractMultiDeckStack(blueprint),
  );
  const activePath = $derived<ShortestPathResult | null>(
    blueprint && pathFromRoomId && pathToRoomId
      ? findShortestRoomPath(blueprint, pathFromRoomId, pathToRoomId)
      : null,
  );

  // Project normalized room coordinates (nx, ny) on layer rank (0=bottom, N-1=top) to isometric SVG coords
  function isoProject(nx: number, ny: number, layerRank: number, totalLayers: number): [number, number] {
    const stepY = 58;
    const baseY = 34 + (Math.max(1, totalLayers) - 1 - layerRank) * stepY;
    const sx = 68 + nx * 175 + (1 - ny) * 62;
    const sy = baseY + (1 - ny) * 30;
    return [Math.round(sx * 10) / 10, Math.round(sy * 10) / 10];
  }
  const activePathRoomSet = $derived<Set<string>>(new Set(activePath?.roomIds ?? []));
  const activePathEdgeSet = $derived<Set<string>>(
    new Set((activePath?.steps ?? []).map((s) => `${s.fromRoomId}->${s.toRoomId}`)),
  );

  // Keep activeDeck valid when switching stations
  $effect(() => {
    if (!blueprint) return;
    if (!blueprint.decks.some((d) => d.index === activeDeck)) {
      const preferred =
        blueprint.decks.find((d) => d.index === 1) ?? blueprint.decks[0];
      if (preferred) activeDeck = preferred.index;
    }
    if (selectedRoomId && !blueprint.rooms.some((r) => r.id === selectedRoomId)) {
      selectedRoomId = blueprint.rooms[0]?.id ?? null;
    } else if (!selectedRoomId && blueprint.rooms.length > 0) {
      const deckRoom = blueprint.rooms.find((r) => r.floorIndex === activeDeck);
      selectedRoomId = deckRoom?.id ?? blueprint.rooms[0]!.id;
    }
  });

  // A half-filled NPC form and an act that waits for its second press belong to one station.
  const stationId = $derived(blueprint?.packId ?? "");
  $effect(() => {
    void stationId;
    clearNpcForm();
    newNpcTier = "supporting";
    armed = null;
  });

  // Load the station's cast pack and lane pack when the station changes, and again when the
  // connection or the catalog arrives.
  $effect(() => {
    const packId = blueprint?.packId ?? "";
    if (!packId) return;
    const castId = castPackIdForStation(packId);
    const castPath =
      catalog?.packs.find((p) => p.id === castId)?.repo_path ?? castRepoPathForStation(packId);
    const laneMeta = resolveLanePackMeta();
    const key = [packId, rpc !== null, castPath, laneMeta.id].join("|");
    if (key === loadedForStation) return;
    loadedForStation = key;
    untrack(() => {
      void loadCompanion("cast", castId, castPath);
      // The lane pack serves every station, so it stays loaded from one to the next.
      if (lane.id !== laneMeta.id || lane.state !== "ready") {
        void loadCompanion("lane", laneMeta.id, laneMeta.repoPath);
      }
    });
  });

  // An edit from elsewhere in the studio (a cascade, a batch fix) reaches the copy held here.
  $effect(() => {
    const files = stagedFiles;
    untrack(() => {
      for (const slot of ["cast", "lane"] as const) {
        const staged = files.find((f) => f.id === companions[slot].id);
        if (staged && JSON.stringify(staged.currentDoc) !== JSON.stringify(companions[slot].doc)) {
          companionLoads[slot] += 1;
          putCompanion(slot, stagedCompanion(staged));
        } else if (staged) {
          putCompanion(slot, { staged: true });
        } else if (companions[slot].staged) {
          // Reverted in another studio window: the next edit must not start from the dropped text.
          void loadCompanion(slot, companions[slot].id, companions[slot].repoPath);
        }
      }
    });
  });

  function putCompanion(slot: CompanionSlot, next: Partial<CompanionPack>): void {
    companions = { ...companions, [slot]: { ...companions[slot], ...next } };
  }

  function stagedCompanion(staged: StagedWorkspaceFile): CompanionPack {
    return {
      id: staged.id,
      repoPath: staged.repoPath,
      state: "ready",
      error: "",
      doc: staged.currentDoc,
      baselineDoc: staged.baselineDoc,
      latchedVersion: staged.latchedVersion,
      dirty: true,
      staged: true,
    };
  }

  /**
   * Load a companion pack: the author's staged copy if there is one, else the server's text. Only the
   * server can say that there is no such pack: the catalog does not list one that was published live
   * and never merged.
   */
  async function loadCompanion(slot: CompanionSlot, id: string, repoPath: string): Promise<void> {
    companionLoads[slot] += 1;
    const load = companionLoads[slot];
    const stagedNow = (): StagedWorkspaceFile | undefined => stagedFiles.find((f) => f.id === id);
    const before = stagedNow();
    if (before) {
      putCompanion(slot, stagedCompanion(before));
      return;
    }
    putCompanion(slot, { ...NO_COMPANION, id, repoPath, state: "loading" });
    if (!rpc) {
      putCompanion(slot, { state: "failed", error: "Not connected to the server." });
      return;
    }
    const res = await readForEdit(rpc, id);
    if (load !== companionLoads[slot]) return;
    const meanwhile = stagedNow();
    if (meanwhile) {
      putCompanion(slot, stagedCompanion(meanwhile));
    } else if (res.status === "document") {
      putCompanion(slot, {
        repoPath: res.repo_path || repoPath,
        state: "ready",
        doc: res.content,
        baselineDoc: res.baselineDoc,
        latchedVersion: res.latched_version,
      });
    } else if (res.status === "error" && res.code === "not_found") {
      putCompanion(slot, { state: "none" });
    } else {
      const reason = res.status === "error" ? res.message : "The server sent no document.";
      putCompanion(slot, { state: "failed", error: reason });
    }
  }

  function retryCompanion(slot: CompanionSlot): void {
    void loadCompanion(slot, companions[slot].id, companions[slot].repoPath);
  }

  function companionIsRefused(slot: CompanionSlot): boolean {
    const refusal = companionRefusal?.(companions[slot].id) ?? "";
    if (refusal) onError?.(refusal);
    return refusal !== "";
  }

  /**
   * Keep an edit of a companion pack here and hand it to the workspace with its baseline. False when
   * the pack may not be changed now.
   */
  function commitCompanion(slot: CompanionSlot, nextDoc: JsonValue): boolean {
    if (companionIsRefused(slot)) return false;
    // A read still on its way must not put the server's text over this edit.
    companionLoads[slot] += 1;
    putCompanion(slot, { doc: nextDoc, dirty: true, state: "ready", error: "" });
    const { id, repoPath, baselineDoc, latchedVersion } = companions[slot];
    onCompanionChange?.(id, repoPath, nextDoc, { baselineDoc, latchedVersion });
    return true;
  }

  function resolveLanePackMeta(): { id: string; repoPath: string } {
    const lanePack = catalog?.packs.find(
      (p) =>
        p.repo_path.replace(/\\/g, "/").startsWith("lane/") ||
        p.id.startsWith("tacsim.lane."),
    );
    return {
      id: lanePack?.id ?? "tacsim.lane.ceres_phobos",
      repoPath: lanePack?.repo_path ?? "lane/ceres_phobos.json",
    };
  }

  const deckRooms = $derived<StationRoomNode[]>(
    blueprint ? blueprint.rooms.filter((r) => r.floorIndex === activeDeck) : [],
  );
  const deckFeatures = $derived(
    blueprint ? blueprint.features.filter((f) => f.floorIndex === activeDeck) : [],
  );
  const selectedRoom = $derived<StationRoomNode | null>(
    blueprint?.rooms.find((r) => r.id === selectedRoomId) ?? null,
  );
  const roomById = $derived<Map<string, StationRoomNode>>(
    new Map((blueprint?.rooms ?? []).map((r) => [r.id, r])),
  );

  // Flip Y so North (higher world Y) renders toward the top of the SVG blueprint
  function toSvgY(worldY: number): number {
    if (!blueprint) return worldY;
    return blueprint.bounds.maxY + blueprint.bounds.minY - worldY;
  }

  function svgPointToWorld(clientX: number, clientY: number): [number, number] | null {
    if (!svgEl || !blueprint) return null;
    const box = svgEl.getBoundingClientRect();
    if (box.width <= 0 || box.height <= 0) return null;
    const vbW = (blueprint.bounds.maxX - blueprint.bounds.minX) / zoom;
    const vbH = (blueprint.bounds.maxY - blueprint.bounds.minY) / zoom;
    const cx = (blueprint.bounds.minX + blueprint.bounds.maxX) / 2;
    const cy = (blueprint.bounds.minY + blueprint.bounds.maxY) / 2;
    const vbX = cx - vbW / 2;
    const vbY = cy - vbH / 2;
    const sx = vbX + ((clientX - box.left) / box.width) * vbW;
    const sy = vbY + ((clientY - box.top) / box.height) * vbH;
    const worldY = blueprint.bounds.maxY + blueprint.bounds.minY - sy;
    return [sx, worldY];
  }

  const viewBoxStr = $derived.by(() => {
    if (!blueprint) return "0 0 140 120";
    const w = (blueprint.bounds.maxX - blueprint.bounds.minX) / zoom;
    const h = (blueprint.bounds.maxY - blueprint.bounds.minY) / zoom;
    const cx = (blueprint.bounds.minX + blueprint.bounds.maxX) / 2;
    const cy = (blueprint.bounds.minY + blueprint.bounds.maxY) / 2;
    return `${(cx - w / 2).toFixed(1)} ${(cy - h / 2).toFixed(1)} ${w.toFixed(1)} ${h.toFixed(1)}`;
  });

  function roomFillColor(room: StationRoomNode): string {
    if (showOccupancyHeatmap) {
      const occ = occupancyByRoom.get(room.id);
      if (occ?.heatTier === "crowded") return "rgba(244, 63, 94, 0.36)";
      if (occ?.heatTier === "lively") return "rgba(16, 185, 129, 0.34)";
      if (occ?.heatTier === "quiet") return "rgba(56, 189, 248, 0.24)";
      return "rgba(100, 116, 139, 0.14)";
    }
    if (showWalkabilityOverlay && walkability) {
      if (activePathRoomSet.has(room.id)) return "rgba(56, 189, 248, 0.36)";
      if (walkability.unreachableRoomIds.includes(room.id)) return "rgba(244, 63, 94, 0.32)";
      if (walkability.oneWayTrapRoomIds.includes(room.id)) return "rgba(245, 158, 11, 0.32)";
      return "rgba(52, 211, 153, 0.24)";
    }
    if (room.markers.includes("port.dock")) return "rgba(45, 212, 191, 0.24)";
    if (room.access === "staff" || room.access === "restricted") return "rgba(244, 63, 94, 0.22)";
    const hasVendor = overlays?.vendors.some((v) => v.resolvedRoomId === room.id) ?? false;
    const roles = overlays?.roomRoles[room.id] ?? [];
    if (hasVendor || roles.includes("exchange") || roles.includes("chandlery")) {
      return "rgba(245, 158, 11, 0.22)";
    }
    return "rgba(56, 189, 248, 0.16)";
  }

  function roomStrokeColor(room: StationRoomNode): string {
    if (room.id === selectedRoomId) return "#fbbf24";
    if (room.id === connectSourceRoomId) return "#34d399";
    if (room.markers.includes("port.dock")) return "#2dd4bf";
    if (room.access === "staff" || room.access === "restricted") return "#fb7185";
    return "#38bdf8";
  }

  function handleCanvasClick(event: MouseEvent): void {
    if (!documentJson || !blueprint || activeTool !== "add-room") return;
    const pt = svgPointToWorld(event.clientX, event.clientY);
    if (!pt) return;
    const wx = snapToGrid(pt[0], gridSize);
    const wy = snapToGrid(pt[1], gridSize);
    const created = addStationRoom(documentJson, {
      name: `Room ${blueprint.rooms.length + 1}`,
      floorIndex: activeDeck,
      rect: [wx - 15, wy - 10, wx + 15, wy + 10],
    });
    onChange(created.doc);
    selectedRoomId = created.roomId;
    activeTool = "select";
    onStatus?.(`Added ${created.roomId} on Deck ${activeDeck}.`);
  }

  function commitConnectExit(fromId: string, toId: string): void {
    if (!documentJson || !fromId || !toId || fromId === toId) return;
    const created = addStationExit(documentJson, {
      from: fromId,
      to: toId,
      mode: connectPortalMode || undefined,
      oneWay: connectOneWay,
    });
    onChange(created.doc);
    const arrow = connectOneWay ? "->" : "<->";
    onStatus?.(`Connected ${fromId} ${arrow} ${toId} (${created.exitId}).`);
    connectSourceRoomId = null;
    connectHoverWorld = null;
    connectQuickTargetId = "";
    activeTool = "select";
    selectedRoomId = toId;
  }

  function handleRoomClick(room: StationRoomNode, event: MouseEvent): void {
    event.stopPropagation();
    if (activeTool === "connect-exit" && documentJson) {
      if (!connectSourceRoomId) {
        connectSourceRoomId = room.id;
        onStatus?.(`Select destination room to connect from ${room.name}.`);
        return;
      }
      if (connectSourceRoomId === room.id) {
        connectSourceRoomId = null;
        connectHoverWorld = null;
        return;
      }
      commitConnectExit(connectSourceRoomId, room.id);
      return;
    }
    selectedRoomId = room.id;
  }

  function roomDisplayRect(room: StationRoomNode): Rect2D {
    if (dragState && dragState.roomId === room.id) {
      return dragState.previewRect;
    }
    return room.rect;
  }

  function jumpToRoom(roomId: string): void {
    const target = roomById.get(roomId);
    if (!target) return;
    activeDeck = target.floorIndex;
    selectedRoomId = target.id;
    roomQuickJumpId = "";
  }

  function startRoomDrag(room: StationRoomNode, mode: "move" | "resize", event: PointerEvent): void {
    if (activeTool !== "select") return;
    event.stopPropagation();
    const pt = svgPointToWorld(event.clientX, event.clientY);
    if (!pt) return;
    selectedRoomId = room.id;
    const orig = [...room.rect] as Rect2D;
    dragState = {
      roomId: room.id,
      mode,
      startWorldX: pt[0],
      startWorldY: pt[1],
      origRect: orig,
      previewRect: [...orig] as Rect2D,
      moved: false,
    };
  }

  function handleSvgPointerMove(event: PointerEvent): void {
    if (activeTool === "connect-exit" && connectSourceRoomId) {
      const pt = svgPointToWorld(event.clientX, event.clientY);
      connectHoverWorld = pt;
    }
    if (!dragState || !documentJson) return;
    const pt = svgPointToWorld(event.clientX, event.clientY);
    if (!pt) return;
    const dx = pt[0] - dragState.startWorldX;
    const dy = pt[1] - dragState.startWorldY;
    const [x0, y0, x1, y1] = dragState.origRect;
    let nextRect: Rect2D;
    if (dragState.mode === "move") {
      const nx0 = snapToGrid(x0 + dx, gridSize);
      const ny0 = snapToGrid(y0 + dy, gridSize);
      nextRect = [nx0, ny0, nx0 + (x1 - x0), ny0 + (y1 - y0)];
    } else {
      const nx1 = Math.max(x0 + 5, snapToGrid(x1 + dx, gridSize));
      const ny0 = Math.min(y1 - 5, snapToGrid(y0 + dy, gridSize));
      nextRect = [x0, ny0, nx1, y1];
    }
    const changed =
      nextRect[0] !== dragState.origRect[0] ||
      nextRect[1] !== dragState.origRect[1] ||
      nextRect[2] !== dragState.origRect[2] ||
      nextRect[3] !== dragState.origRect[3];
    dragState = {
      ...dragState,
      previewRect: nextRect,
      moved: dragState.moved || changed,
    };
  }

  function endRoomDrag(): void {
    if (!dragState) return;
    const finished = dragState;
    dragState = null;
    if (finished.moved && documentJson) {
      const [ox0, oy0, ox1, oy1] = finished.origRect;
      const [nx0, ny0, nx1, ny1] = finished.previewRect;
      if (ox0 !== nx0 || oy0 !== ny0 || ox1 !== nx1 || oy1 !== ny1) {
        onChange(updateStationRoomRect(documentJson, finished.roomId, finished.previewRect));
        onStatus?.(
          `${finished.mode === "move" ? "Moved" : "Resized"} ${finished.roomId} to [${nx0}, ${ny0} -> ${nx1}, ${ny1}].`,
        );
      }
    }
  }

  function nudgeSelectedRoom(dx: number, dy: number, dw = 0, dh = 0): void {
    if (!documentJson || !selectedRoom) return;
    const [x0, y0, x1, y1] = selectedRoom.rect;
    onChange(
      updateStationRoomRect(documentJson, selectedRoom.id, [
        x0 + dx,
        y0 + dy,
        Math.max(x0 + dx + 5, x1 + dx + dw),
        Math.max(y0 + dy + 5, y1 + dy + dh),
      ]),
    );
  }

  function handleAddDeck(): void {
    if (!documentJson) return;
    const label = newDeckName.trim() || `Deck ${(blueprint?.decks.length ?? 0)}`;
    onChange(addStationDeck(documentJson, { name: label, heightM: 4.5 }));
    newDeckName = "";
    onStatus?.(`Added deck "${label}".`);
  }

  function handleRenameActiveDeck(nextName: string): void {
    if (!documentJson) return;
    const updated = renameStationDeck(documentJson, activeDeck, nextName);
    if (updated !== documentJson) {
      onChange(updated);
      onStatus?.(`Renamed Deck ${activeDeck} to "${nextName.trim()}".`);
    }
  }

  function handleRemoveActiveDeck(): void {
    if (!documentJson || !blueprint) return;
    const res = removeStationDeck(documentJson, activeDeck);
    if (!res.removed) {
      onError?.(res.error ?? `Could not remove Deck ${activeDeck}.`);
      return;
    }
    const removedIdx = activeDeck;
    const fallbackDeck = blueprint.decks.find((d) => d.index !== removedIdx);
    if (fallbackDeck) activeDeck = fallbackDeck.index;
    onChange(res.doc);
    onStatus?.(`Removed empty Deck ${removedIdx}.`);
  }

  function handleDuplicateSelectedRoom(): void {
    if (!documentJson || !selectedRoom) return;
    const res = duplicateStationRoom(documentJson, selectedRoom.id);
    if (!res.roomId) {
      onError?.(res.error ?? `Could not duplicate ${selectedRoom.id}.`);
      return;
    }
    selectedRoomId = res.roomId;
    onChange(res.doc);
    onStatus?.(`Duplicated ${selectedRoom.id} -> ${res.roomId}.`);
  }

  /** True on the press that may act. The first press only shows `warning`, when there is one. */
  function pressedTwice(act: string, warning: string): boolean {
    if (!warning || (armed?.act === act && armed.warning === warning)) {
      armed = null;
      return true;
    }
    armed = { act, warning };
    return false;
  }

  function handleDeleteSelectedRoom(): void {
    if (!documentJson || !blueprint || !selectedRoom) return;
    const roomId = selectedRoom.id;
    const warnings = stationRoomRemovalWarnings(blueprint, overlays, roomId);
    if (!pressedTwice(`delete:${roomId}`, warnings.join("; "))) return;
    onChange(removeStationRoom(documentJson, roomId));
    selectedRoomId = null;
    onStatus?.(`Deleted ${roomId}${warnings.length > 0 ? ` (${warnings.join("; ")})` : ""}.`);
  }

  function handleQuickFeature(kind: "counter" | "wall"): void {
    if (!documentJson || !selectedRoom) return;
    const [x0, y0, x1, y1] = selectedRoom.rect;
    const midY = Math.round(((y0 + y1) / 2) * 10) / 10;
    const line: Array<[number, number]> =
      kind === "counter"
        ? [
            [x0 + 2, midY],
            [x1 - 2, midY],
          ]
        : [
            [x0, y1],
            [x1, y1],
          ];
    const res = addStationFeature(documentJson, {
      featureKind: kind,
      room: kind === "counter" ? selectedRoom.id : undefined,
      floorIndex: selectedRoom.floorIndex,
      polyline: line,
    });
    onChange(res.doc);
    onStatus?.(`Added ${kind} feature ${res.featureId}.`);
  }

  function handleAddDetail(): void {
    if (!documentJson || !selectedRoom || !newDetailKey.trim()) return;
    const nextDetails = {
      ...selectedRoom.details,
      [newDetailKey.trim()]: newDetailText.trim() || "Station fixture.",
    };
    onChange(updateStationRoomMeta(documentJson, selectedRoom.id, { details: nextDetails }));
    newDetailKey = "";
    newDetailText = "";
  }

  function handleRemoveDetail(key: string): void {
    if (!documentJson || !selectedRoom) return;
    const nextDetails = { ...selectedRoom.details };
    delete nextDetails[key];
    onChange(updateStationRoomMeta(documentJson, selectedRoom.id, { details: nextDetails }));
  }

  function handleAddStorefrontItem(): void {
    if (!documentJson || !selectedRoom || !newItemName.trim()) return;
    const res = addStationStorefrontItem(documentJson, {
      name: newItemName,
      desc: newItemDesc || `${newItemName} manifold serving ${selectedRoom.name}.`,
      room: selectedRoom.id,
    });
    onChange(res.doc);
    newItemName = "";
    newItemDesc = "";
    onStatus?.(`Added storefront manifold ${res.itemId} in ${selectedRoom.name}.`);
  }

  function clearNpcForm(): void {
    editingNpcId = null;
    newNpcName = "";
    newNpcPersona = "";
  }

  function handleSaveStationNpc(): void {
    const existingOverlay = editingNpcId
      ? overlays?.npcs.find((n) => n.packId === cast.id && n.entryId === editingNpcId) ?? null
      : null;
    // An edit keeps the NPC where they are. The room selector in the list moves them.
    const roomId = existingOverlay?.room ?? selectedRoom?.id;
    if (!blueprint || !roomId || !newNpcName.trim()) return;
    if (castBlocked) {
      // A pack started here would replace the station's own cast, which was not read.
      onError?.(`${cast.id} is not loaded, so its NPCs cannot be edited yet.`);
      return;
    }
    if (editingNpcId && !existingOverlay) {
      // Saving would add a second copy of them here, without the rest of their profile.
      onError?.(`${editingNpcId} is not in ${cast.id}, so there is nothing to update.`);
      return;
    }
    const baseCast: JsonValue =
      castDoc ??
      ({
        manifest: {
          id: castPackIdForStation(blueprint.packId),
          kind: "campaign_seed",
          version: 1,
          requires: [{ id: blueprint.packId, version: 1 }],
          digest: "0".repeat(64),
        },
        entries: {},
      } as JsonValue);
    const isEditing = Boolean(editingNpcId);
    const res = upsertStationNpcInCastDoc(baseCast, blueprint.packId, {
      entryId: editingNpcId ?? undefined,
      name: newNpcName,
      room: roomId,
      tier: newNpcTier,
      persona: newNpcPersona,
      background: isEditing
        ? existingOverlay?.background || undefined
        : `Stationed at ${selectedRoom?.name ?? roomId} in ${blueprint.name}.`,
      speechStyle: isEditing
        ? existingOverlay?.speechStyle || undefined
        : "Direct, practical portside register.",
      interfaces: isEditing
        ? existingOverlay && existingOverlay.interfaces.length > 0
          ? existingOverlay.interfaces
          : undefined
        : ["help"],
      commandRefs: isEditing
        ? existingOverlay && existingOverlay.commandRefs.length > 0
          ? existingOverlay.commandRefs
          : undefined
        : ["+market"],
    });
    if (!commitCompanion("cast", res.doc)) return;
    const cId = cast.id;
    onStatus?.(`Updated ${res.entryId} in ${cId} (ready to Check & Publish).`);
    clearNpcForm();
  }

  function handleMoveStationNpc(entryId: string, targetRoomId: string): void {
    if (!blueprint || !castDoc || !targetRoomId) return;
    const nextCast = reassignStationNpcRoom(castDoc, entryId, targetRoomId);
    if (nextCast === castDoc) return;
    if (!commitCompanion("cast", nextCast)) return;
    const cId = cast.id;
    onStatus?.(`Relocated ${entryId} to ${targetRoomId} in ${cId}.`);
  }

  function handleAutoRebalanceOccupancy(): void {
    if (!blueprint || !castDoc || occupancyRebalance.moves.length === 0) return;
    const major = occupancyRebalance.moves.filter((m) => m.npcTier === "major");
    const warning = major.map((m) => `${m.npcName} (major): ${m.fromRoomId} to ${m.toRoomId}`).join("; ");
    if (!pressedTwice("rebalance", warning)) return;
    const res = applyOccupancyRebalanceToCastDoc(castDoc, occupancyRebalance);
    if (res.appliedCount === 0) return;
    if (!commitCompanion("cast", res.doc)) return;
    const cId = cast.id;
    const after = analyzeStationOccupancy(
      blueprint,
      buildStationOverlays(blueprint, catalog, res.doc, laneDoc),
    );
    onStatus?.(
      `Rebalanced ${res.appliedCount} NPC(s) in ${cId} (${occupancyRebalance.beforeLivelinessScore}% -> ${after.livelinessScore}%).`,
    );
  }

  function handleRemoveStationNpc(entryId: string): void {
    if (!blueprint || !castDoc) return;
    const nextCast = removeStationNpcInCastDoc(castDoc, entryId);
    if (nextCast === castDoc) return;
    if (!commitCompanion("cast", nextCast)) return;
    if (editingNpcId === entryId) clearNpcForm();
    const cId = cast.id;
    onStatus?.(`Removed ${entryId} from ${cId}.`);
  }

  async function publishCompanionPack(slot: CompanionSlot): Promise<void> {
    const { id: packId, repoPath, doc } = companions[slot];
    if (!rpc || !doc || !companionRevisionOf || !onCompanionPublished || companionIsRefused(slot)) return;
    // The author may leave this tab and edit the pack in another while the replies are on their way.
    // This component is gone then, so the workspace is asked, not the copy held here.
    const [server, revisionOf, handOver] = [rpc, companionRevisionOf, onCompanionPublished];
    const sentRevision = revisionOf(packId);
    companionBusy = true;
    try {
      const checkRes = await server.request({ op: "check", id: packId, content: doc, live_check: true });
      if (checkRes.status === "error") {
        onError?.(checkRes.message);
        return;
      }
      if (checkRes.status !== "checked") return;
      if (checkRes.refusals.length > 0) {
        onError?.(`${packId} check refused: ${checkRes.refusals.join("; ")}`);
        return;
      }
      if (revisionOf(packId) !== sentRevision) {
        onError?.(`${packId} changed while it was checked, so nothing was published. Publish it again.`);
        return;
      }
      const signed = checkRes.pack ?? doc;
      const pubRes = await server.request({ op: "publish", id: packId, content: signed, relocate_npcs: [] });
      if (pubRes.status === "error") {
        onError?.(pubRes.message);
        return;
      }
      if (pubRes.status !== "published") return;
      if (pubRes.refusals.length > 0) {
        onError?.(`${packId} publish refused: ${pubRes.refusals.join("; ")}`);
        return;
      }
      const published = pubRes.pack ?? signed;
      if (!handOver(packId, repoPath, signed, checkRes.digest, checkRes.cascade, sentRevision, published)) {
        onStatus?.(`${pubRes.summary} Your later edits are kept and are not published yet.`);
        return;
      }
      if (companions[slot].id === packId) putCompanion(slot, { doc: published, dirty: false });
      onStatus?.(pubRes.summary);
    } finally {
      companionBusy = false;
    }
  }

  function handleSaveVendor(existing: StationVendorOverlay | null): void {
    if (!blueprint || !overlays?.portId || !laneDoc || !selectedRoom) return;
    const orgId = existing?.org || newVendorOrg.trim() || overlays.portOrgs[0]?.id || "freeport_exchange";
    // Use selected room's storefront item if one exists, otherwise reference the room directly
    const roomItem = blueprint.items.find((it) => it.room === selectedRoom.id);
    const sfRef = existing?.storefront || `${blueprint.packId}.${roomItem ? roomItem.id : selectedRoom.id}`;
    const sigNpc =
      existing?.signatory ||
      (newVendorSignatory
        ? `${blueprint.packId}.${newVendorSignatory}`
        : overlays.npcs[0]
          ? `${blueprint.packId}.${overlays.npcs[0].entryId}`
          : "");
    const stock = existing
      ? [...existing.stock]
      : [{ good: newVendorGood, qty: newVendorStockQty, grade: 50, issue: 1 }];
    const asks = existing
      ? [...existing.asks]
      : [{ good: newVendorGood, priceMajor: newVendorAskPrice, boards: ["exchange"] }];
    const bids = existing ? [...existing.bids] : [];

    const nextLane = upsertStationStorefrontInLaneDoc(
      laneDoc,
      overlays.portId,
      existing ? existing.index : null,
      {
        org: orgId,
        storefront: sfRef,
        signatory: sigNpc,
        stock,
        asks,
        bids,
      },
    );
    if (!commitCompanion("lane", nextLane)) return;
    onStatus?.(`Staged vendor "${orgId}" in ${lane.repoPath}.`);
  }

  function updateVendorAskPrice(vendor: StationVendorOverlay, askIdx: number, nextPrice: number): void {
    if (!overlays?.portId || !laneDoc) return;
    const nextAsks = vendor.asks.map((a, i) => (i === askIdx ? { ...a, priceMajor: nextPrice } : a));
    const nextLane = upsertStationStorefrontInLaneDoc(laneDoc, overlays.portId, vendor.index, {
      org: vendor.org,
      storefront: vendor.storefront,
      signatory: vendor.signatory,
      agent: vendor.agent,
      stock: vendor.stock,
      asks: nextAsks,
      bids: vendor.bids,
    });
    if (!commitCompanion("lane", nextLane)) return;
  }

  function updateVendorStockQty(vendor: StationVendorOverlay, stockIdx: number, nextQty: number): void {
    if (!overlays?.portId || !laneDoc) return;
    const nextStock = vendor.stock.map((s, i) => (i === stockIdx ? { ...s, qty: Math.max(0, nextQty) } : s));
    const nextLane = upsertStationStorefrontInLaneDoc(laneDoc, overlays.portId, vendor.index, {
      org: vendor.org,
      storefront: vendor.storefront,
      signatory: vendor.signatory,
      agent: vendor.agent,
      stock: nextStock,
      asks: vendor.asks,
      bids: vendor.bids,
    });
    if (!commitCompanion("lane", nextLane)) return;
  }

  function updateVendorBidPrice(vendor: StationVendorOverlay, bidIdx: number, nextPrice: number): void {
    if (!overlays?.portId || !laneDoc) return;
    const nextBids = vendor.bids.map((b, i) => (i === bidIdx ? { ...b, priceMajor: Math.max(1, nextPrice) } : b));
    const nextLane = upsertStationStorefrontInLaneDoc(laneDoc, overlays.portId, vendor.index, {
      org: vendor.org,
      storefront: vendor.storefront,
      signatory: vendor.signatory,
      agent: vendor.agent,
      stock: vendor.stock,
      asks: vendor.asks,
      bids: nextBids,
    });
    if (!commitCompanion("lane", nextLane)) return;
  }

  function addVendorAskQuote(vendor: StationVendorOverlay): void {
    if (!overlays?.portId || !laneDoc || !newAskGood.trim()) return;
    const goodId = newAskGood.trim();
    const price = Math.max(1, Math.round(newAskPrice) || 1);
    const nextAsks = [...vendor.asks, { good: goodId, priceMajor: price, boards: ["exchange"] }];
    const hasStock = vendor.stock.some((s) => s.good === goodId);
    const nextStock = hasStock
      ? vendor.stock
      : [...vendor.stock, { good: goodId, qty: 200, grade: 50, issue: 1 }];
    const nextLane = upsertStationStorefrontInLaneDoc(laneDoc, overlays.portId, vendor.index, {
      org: vendor.org,
      storefront: vendor.storefront,
      signatory: vendor.signatory,
      agent: vendor.agent,
      stock: nextStock,
      asks: nextAsks,
      bids: vendor.bids,
    });
    if (!commitCompanion("lane", nextLane)) return;
    onStatus?.(`Added ask quote for ${goodId} (${price} cr) on ${vendor.org}.`);
  }

  function handleReassignVendorRoom(vendor: StationVendorOverlay, targetRoomId: string): void {
    if (!blueprint || !overlays?.portId || !laneDoc || !targetRoomId) return;
    const nextRef = resolveStorefrontRefForRoom(blueprint, targetRoomId);
    const nextLane = reassignStationVendorStorefront(laneDoc, overlays.portId, vendor.index, {
      storefront: nextRef,
    });
    if (nextLane === laneDoc) return;
    if (!commitCompanion("lane", nextLane)) return;
    onStatus?.(`Reassigned storefront ${vendor.org} -> ${nextRef}.`);
  }

  function handleReassignVendorSignatory(vendor: StationVendorOverlay, nextNpcEntryId: string): void {
    if (!blueprint || !overlays?.portId || !laneDoc) return;
    const nextSig = nextNpcEntryId ? `${blueprint.packId}.${nextNpcEntryId}` : "";
    const nextLane = reassignStationVendorStorefront(laneDoc, overlays.portId, vendor.index, {
      signatory: nextSig,
    });
    if (nextLane === laneDoc) return;
    if (!commitCompanion("lane", nextLane)) return;
    onStatus?.(`Updated signatory for ${vendor.org} -> ${nextSig || "(none)"}.`);
  }

  function handleRemoveVendor(vendor: StationVendorOverlay): void {
    if (!overlays?.portId || !laneDoc) return;
    const nextLane = removeStationStorefrontInLaneDoc(laneDoc, overlays.portId, vendor.index);
    if (nextLane === laneDoc) return;
    if (!commitCompanion("lane", nextLane)) return;
    if (selectedVendorIdx === vendor.index) selectedVendorIdx = null;
    onStatus?.(`Removed vendor ${vendor.org} from ${overlays.portId}.`);
  }

  function handleAutoTidyDeck(): void {
    if (!documentJson) return;
    const res = autoArrangeStationDeck(documentJson, activeDeck, 0, Math.max(1, gridSize || 5));
    if (res.error) {
      onError?.(res.error);
      return;
    }
    if (res.movedCount === 0) {
      onStatus?.(`Deck ${activeDeck} is already cleanly arranged.`);
      return;
    }
    onChange(res.doc);
    onStatus?.(`Auto-arranged ${res.movedCount} room(s) on Deck ${activeDeck} with zero overlaps.`);
  }

  function handleAutoPackAllDecks(): void {
    if (!documentJson) return;
    const res = autoPackAndRepairStationGeometry(documentJson);
    if (!res.changed) {
      onStatus?.(`All station decks pass spatial geometry & lift alignment (${res.afterReport.grade} ${res.afterReport.geometryScore}%).`);
      return;
    }
    onChange(res.doc);
    onStatus?.(
      `Repaired station geometry (${res.fixesApplied} fix(es): ${res.packedDecks} deck(s) packed, ${res.addedLiftExits} lift(s), ${res.alignedShafts} shaft(s) -> Grade ${res.afterReport.grade} ${res.afterReport.geometryScore}%).`,
    );
  }

  function handleStampWing(): void {
    if (!documentJson) return;
    const res = stampStationWingTemplate(documentJson, activeDeck, wingTemplateKind, selectedRoomId);
    if (res.createdRoomIds.length === 0) {
      onError?.(res.error ?? `Could not stamp ${wingTemplateKind}.`);
      return;
    }
    onChange(res.doc);
    selectedRoomId = res.createdRoomIds[0]!;
    onStatus?.(
      `Stamped ${wingTemplateKind} (${res.createdRoomIds.length} rooms, ${res.createdExitCount} exits) on Deck ${activeDeck}.`,
    );
  }

  function handleExportDeckSvg(): void {
    if (!blueprint || typeof document === "undefined") return;
    const svgText = renderDeckBlueprintSvg(blueprint, activeDeck);
    const blob = new Blob([svgText], { type: "image/svg+xml" });
    const url = URL.createObjectURL(blob);
    const a = document.createElement("a");
    a.href = url;
    a.download = `${blueprint.packId}-deck-${activeDeck}.svg`;
    a.click();
    URL.revokeObjectURL(url);
    onStatus?.(`Exported Deck ${activeDeck} technical floorplan SVG.`);
  }
</script>

{#if !blueprint}
  <div class="empty-state">
    Select a station or site neighborhood pack (<code>atlas/neighborhood.*.json</code>) to open the visual layout editor.
  </div>
{:else}
  <div class="station-studio">
    <div class="toolbar">
      <div class="deck-tabs" role="tablist" aria-label="Station decks">
        {#each blueprint.decks as deck (deck.index)}
          <button
            type="button"
            role="tab"
            aria-selected={activeDeck === deck.index}
            class="deck-btn"
            class:active={activeDeck === deck.index}
            onclick={() => (activeDeck = deck.index)}
          >
            Deck {deck.index}: {deck.name} ({deck.zOffsetM >= 0 ? "+" : ""}{deck.zOffsetM}m)
          </button>
        {/each}
        <div class="inline-add">
          <input
            type="text"
            placeholder="New deck name"
            bind:value={newDeckName}
            aria-label="New deck name"
          />
          <button type="button" onclick={handleAddDeck}>+ Deck</button>
        </div>
        {#if blueprint.decks.find((d) => d.index === activeDeck)}
          {@const curDeck = blueprint.decks.find((d) => d.index === activeDeck)!}
          {@const activeDeckEmpty =
            blueprint.rooms.every((r) => r.floorIndex !== activeDeck) &&
            blueprint.features.every((f) => f.floorIndex !== activeDeck)}
          <div class="inline-add">
            <input
              type="text"
              value={curDeck.name}
              aria-label="Active deck name"
              onchange={(e) => handleRenameActiveDeck((e.currentTarget as HTMLInputElement).value)}
            />
            <button
              type="button"
              class="danger-btn"
              disabled={blueprint.decks.length <= 1 || !activeDeckEmpty}
              title={blueprint.decks.length <= 1
                ? "At least one deck is required"
                : !activeDeckEmpty
                  ? "Move or remove all rooms and features on this deck before removing it"
                  : `Remove empty Deck ${activeDeck}`}
              onclick={handleRemoveActiveDeck}
            >
              Remove Deck
            </button>
          </div>
        {/if}
      </div>

      <div class="tool-controls">
        <button
          type="button"
          class:active={activeTool === "select"}
          onclick={() => {
            activeTool = "select";
            connectSourceRoomId = null;
          }}
        >
          Select / Drag
        </button>
        <button
          type="button"
          class:active={activeTool === "add-room"}
          onclick={() => {
            activeTool = "add-room";
            connectSourceRoomId = null;
          }}
        >
          Add Room
        </button>
        <button
          type="button"
          class:active={activeTool === "connect-exit"}
          onclick={() => {
            activeTool = "connect-exit";
            connectSourceRoomId = selectedRoomId;
          }}
        >
          Connect Exit
        </button>
        <label class="snap-picker">
          Grid:
          <select bind:value={gridSize}>
            <option value={5}>5m</option>
            <option value={1}>1m</option>
            <option value={0}>Free</option>
          </select>
        </label>
        <button type="button" onclick={() => (zoom = Math.max(0.5, zoom - 0.25))}>-</button>
        <span class="zoom-readout">{Math.round(zoom * 100)}%</span>
        <button type="button" onclick={() => (zoom = Math.min(2.5, zoom + 0.25))}>+</button>
        <button type="button" onclick={() => (zoom = 1)}>Fit</button>
        <button type="button" onclick={handleAutoTidyDeck}>Auto-Tidy Deck</button>
        {#if geometryAudit}
          <span
            class="zoom-readout"
            data-testid="station-geometry-pill"
            title={geometryAudit.summary}
          >
            Geo {geometryAudit.grade} ({geometryAudit.geometryScore}%)
          </span>
          {#if geometryAudit.autoFixableCount > 0}
            <button
              type="button"
              data-testid="station-geometry-repair-btn"
              onclick={handleAutoPackAllDecks}
            >
              Pack &amp; Align All ({geometryAudit.autoFixableCount})
            </button>
          {/if}
        {/if}
        <select aria-label="Wing template" bind:value={wingTemplateKind}>
          {#each STATION_WING_PRESETS as wing (wing.id)}
            <option value={wing.id}>{wing.label}</option>
          {/each}
        </select>
        <button type="button" onclick={handleStampWing}>Stamp Wing</button>
        <button type="button" onclick={handleExportDeckSvg}>Export SVG</button>
        <label class="snap-picker">
          Jump:
          <select
            aria-label="Jump to room across decks"
            value={roomQuickJumpId}
            onchange={(e) => jumpToRoom((e.currentTarget as HTMLSelectElement).value)}
          >
            <option value="">Any room ({blueprint.rooms.length})…</option>
            {#each blueprint.rooms as rm (rm.id)}
              <option value={rm.id}>D{rm.floorIndex}: {rm.name}</option>
            {/each}
          </select>
        </label>
      </div>
    </div>

    {#if activeTool === "connect-exit"}
      {@const srcRoom = connectSourceRoomId ? roomById.get(connectSourceRoomId) ?? null : null}
      <div class="connect-exit-bar" data-testid="connect-exit-bar" role="region" aria-label="Exit wiring controls">
        <span class="connect-badge">
          {#if srcRoom}
            Wiring from: <strong>{srcRoom.name}</strong> (D{srcRoom.floorIndex}) — click destination room on any deck
          {:else}
            Wiring Exit: click a source room on the blueprint
          {/if}
        </span>
        <label class="walk-pick">
          <span>Portal:</span>
          <select aria-label="Connect exit portal mode" bind:value={connectPortalMode}>
            <option value="">auto</option>
            <option value="door">door</option>
            <option value="open">open</option>
            <option value="stair">stair</option>
            <option value="ladder">ladder</option>
            <option value="hatch">hatch</option>
          </select>
        </label>
        <label class="walk-toggle">
          <input type="checkbox" aria-label="One-way exit" bind:checked={connectOneWay} />
          <span>One-way</span>
        </label>
        {#if srcRoom}
          <label class="walk-pick">
            <span>Connect to:</span>
            <select
              aria-label="Connect exit target room"
              value={connectQuickTargetId}
              onchange={(e) => {
                const dest = (e.currentTarget as HTMLSelectElement).value;
                if (dest && connectSourceRoomId) commitConnectExit(connectSourceRoomId, dest);
              }}
            >
              <option value="">Pick target room (any deck)…</option>
              {#each blueprint.rooms.filter((r) => r.id !== srcRoom.id) as rm (rm.id)}
                <option value={rm.id}>D{rm.floorIndex}: {rm.name}</option>
              {/each}
            </select>
          </label>
        {/if}
        <button
          type="button"
          onclick={() => {
            activeTool = "select";
            connectSourceRoomId = null;
            connectHoverWorld = null;
            connectQuickTargetId = "";
          }}
        >
          Cancel Wiring
        </button>
      </div>
    {/if}

    {#if walkability}
      <div class="walkability-bar" aria-label="Station walkability and pathfinder controls">
        <span
          class="category-pill"
          class:relay={blueprint.category === "relay_compound"}
          class:surface={blueprint.category === "surface_site"}
          data-testid="station-category-badge"
        >
          {blueprint.category === "relay_compound"
            ? "Relay Compound"
            : blueprint.category === "surface_site"
              ? "Surface Site"
              : "Hub Station"}
        </span>
        {#if blueprint.crossPackExits.length > 0}
          <span
            class="cross-pack-pill"
            data-testid="station-cross-pack-links"
            title={blueprint.crossPackExits.map((e) => `${e.id}: ${e.from} -> ${e.to}`).join("; ")}
          >
            Cross-Pack Portals: {blueprint.crossPackExits.length}
          </span>
        {/if}
        {#if releaseGate}
          <button
            type="button"
            class="prose-pill-btn"
            class:warn={!releaseGate.readyForRelease || releaseGate.readinessScore < 90}
            data-testid="station-release-gate-pill"
            onclick={() => (showReleaseGateDrawer = !showReleaseGateDrawer)}
          >
            Release Gate {releaseGate.grade} ({releaseGate.readinessScore}% · {releaseGate.errorCount} err · {releaseGate.warningCount} warn)
          </button>
          {#if releaseGate.autoFixableCount > 0 && documentJson}
            <button
              type="button"
              class="walk-fix-btn"
              data-testid="station-heal-full-btn"
              onclick={() => {
                if (!documentJson) return;
                const res = healStationReleaseGateFull(documentJson, catalog);
                if (res.healed) {
                  onChange(res.doc);
                  onStatus?.(res.summary);
                }
              }}
            >
              Heal Station Full ({releaseGate.autoFixableCount})
            </button>
          {/if}
        {/if}
        <span class="walk-score" class:warn={walkability.walkabilityScore < 90}>
          Walkability {walkability.walkabilityScore}% ({walkability.reachableCount}/{walkability.totalRooms} reachable)
        </span>
        <button
          type="button"
          class="prose-pill-btn"
          class:warn={evacuation.safetyScore < 90}
          data-testid="station-evac-pill"
          onclick={() => (showEvacuationDrawer = !showEvacuationDrawer)}
        >
          Evac {evacuation.safetyGrade} ({evacuation.safetyScore}% · max {evacuation.maxEvacuationS}s{evacuation.trappedRoomIds.length > 0 ? ` · ${evacuation.trappedRoomIds.length} trapped` : ""})
        </button>
        <button
          type="button"
          class="prose-pill-btn"
          class:warn={resilience.resilienceScore < 90}
          data-testid="station-resilience-pill"
          onclick={() => (showResilienceDrawer = !showResilienceDrawer)}
        >
          Resilience {resilience.resilienceGrade} ({resilience.resilienceScore}% · {resilience.articulationPoints.length} choke{resilience.articulationPoints.length === 1 ? "" : "s"} · {resilience.bridgeCorridors.length} bridge{resilience.bridgeCorridors.length === 1 ? "" : "s"})
        </button>
        <button
          type="button"
          class="prose-pill-btn"
          class:warn={proseLint.findings.length > 0}
          onclick={() => (showProseLinter = !showProseLinter)}
        >
          Prose {proseLint.proseScore}% ({proseLint.findings.length} issue{proseLint.findings.length === 1 ? "" : "s"})
        </button>
        <button
          type="button"
          class="prose-pill-btn"
          class:warn={occupancy.findings.length > 0}
          onclick={() => (showOccupancyDrawer = !showOccupancyDrawer)}
        >
          Occupancy {occupancy.livelinessScore}% ({occupancy.totalNpcs} cast · {occupancy.findings.length} alert{occupancy.findings.length === 1 ? "" : "s"})
        </button>
        <button
          type="button"
          class="prose-pill-btn"
          class:warn={detailAudit.findings.length > 0}
          onclick={() => (showDetailAudit = !showDetailAudit)}
        >
          Details {detailAudit.coveragePct}% ({detailAudit.totalDetails} kw)
        </button>
        {#if portBindingAudit.matchedPortId}
          <button
            type="button"
            class="prose-pill-btn"
            class:warn={portBindingAudit.findings.length > 0}
            onclick={() => (showPortBindingAudit = !showPortBindingAudit)}
          >
            Port Roles {portBindingAudit.bindingScore}% ({portBindingAudit.boundRoles}/{portBindingAudit.totalRoles})
          </button>
        {/if}
        <label class="walk-toggle">
          <input type="checkbox" bind:checked={showWalkabilityOverlay} />
          <span>Reachability Overlay</span>
        </label>
        <label class="walk-toggle">
          <input type="checkbox" bind:checked={showOccupancyHeatmap} />
          <span>Occupancy Heatmap</span>
        </label>
        <button
          type="button"
          class="prose-pill-btn"
          aria-label="Toggle multi-deck isometric overview"
          onclick={() => (showMultiDeckStack = !showMultiDeckStack)}
        >
          {showMultiDeckStack ? "Hide 3D Deck Stack" : `3D Deck Stack (${multiDeckStack.layers.length}D · ${multiDeckStack.shafts.length} shafts)`}
        </button>
        <label class="walk-pick">
          <span>From:</span>
          <select bind:value={pathFromRoomId}>
            <option value="">Start ({walkability.startRoomId || "auto"})</option>
            {#each blueprint.rooms as rm (rm.id)}
              <option value={rm.id}>{rm.name} (D{rm.floorIndex})</option>
            {/each}
          </select>
        </label>
        <label class="walk-pick">
          <span>To:</span>
          <select bind:value={pathToRoomId}>
            <option value="">Pick target…</option>
            {#each blueprint.rooms as rm (rm.id)}
              <option value={rm.id}>{rm.name} (D{rm.floorIndex})</option>
            {/each}
          </select>
        </label>
        {#if activePath}
          <span class="path-readout" class:miss={!activePath.found} data-testid="station-walk-route-readout">
            {#if activePath.found}
              Path ({activePath.steps.length} hop{activePath.steps.length === 1 ? "" : "s"} · {activePath.totalDistanceM}m · ~{activePath.estimatedWalkSeconds}s{activePath.deckTransitions > 0 ? ` · ${activePath.deckTransitions} deck` : ""}):
              {activePath.steps.map((s) => `${s.exitName}${s.crossDeck ? " [deck]" : ""}`).join(" -> ") || "same room"}
            {:else}
              Unreachable destination
            {/if}
          </span>
        {/if}
        {#if walkability.overlappingPairs.length > 0}
          <span class="walk-alert">
            {walkability.overlappingPairs.length} room overlap(s)
          </span>
        {/if}
        {#if walkability.walkabilityScore < 100 && documentJson}
          <button
            type="button"
            class="walk-fix-btn"
            onclick={() => {
              if (!documentJson) return;
              const { doc: healed, fixedCount } = repairAllWalkabilityIssues(
                documentJson,
                walkability.startRoomId,
              );
              if (fixedCount > 0) {
                onChange(healed);
                onStatus?.(`Healed station walkability (${fixedCount} fix(es)).`);
              }
            }}
          >
            Heal All Walkability
          </button>
        {/if}
        {#if walkability.asymmetricExits.length > 0 && documentJson}
          {@const asym = walkability.asymmetricExits[0]!}
          <button
            type="button"
            class="walk-fix-btn"
            onclick={() => {
              if (!documentJson) return;
              onChange(
                repairMissingReturnExit(
                  documentJson,
                  asym.fromRoomId,
                  asym.toRoomId,
                  asym.suggestedReturnName,
                ),
              );
              onStatus?.(
                `Added return exit '${asym.suggestedReturnName}' from ${asym.toRoomId} to ${asym.fromRoomId}.`,
              );
            }}
          >
            Fix 1-Way Exit ({asym.toRoomId} -> {asym.fromRoomId})
          </button>
        {/if}
      </div>
    {/if}

    {#if showReleaseGateDrawer && releaseGate}
      <div class="prose-lint-drawer" data-testid="station-release-gate-drawer" aria-label="Station unified release gate scorecard and full healer">
        <div class="prose-drawer-head">
          <strong>
            Station Release Gate: Grade {releaseGate.grade} ({releaseGate.readinessScore}% · {releaseGate.readyForRelease ? "Ready for PR" : "Blocked"}) · Layout {releaseGate.layoutScore}% · Topology {releaseGate.topologyScore}% · Prose {releaseGate.proseScore}% · Details {releaseGate.detailScore}% · Port {releaseGate.portAccessScore}% · Advisory Resilience {releaseGate.resilienceGrade} ({releaseGate.resilienceScore}%)
          </strong>
          {#if releaseGate.autoFixableCount > 0 && documentJson}
            <button
              type="button"
              class="walk-fix-btn"
              data-testid="station-drawer-heal-full-btn"
              onclick={() => {
                if (!documentJson) return;
                const res = healStationReleaseGateFull(documentJson, catalog);
                if (res.healed) {
                  onChange(res.doc);
                  onStatus?.(res.summary);
                }
              }}
            >
              Run 5-Stage Station Healer ({releaseGate.autoFixableCount})
            </button>
          {/if}
        </div>
        <div class="muted" data-testid="station-release-gate-next">
          Next action: {releaseGate.nextPriorityAction}
        </div>
        {#if releaseGate.findings.length > 0}
          <div class="prose-findings-list">
            {#each releaseGate.findings as f (`${f.code}-${f.focusId}`)}
              <button
                type="button"
                class="prose-finding-row"
                onclick={() => {
                  if (f.focusId && blueprint?.rooms.some((r) => r.id === f.focusId)) {
                    jumpToRoom(f.focusId);
                  }
                }}
              >
                <span>
                  <strong>[{f.severity.toUpperCase()} · {f.pillar}]</strong> {f.message}
                </span>
                <span class="muted">{f.autoFixable ? "Auto-fixable" : "Advisory"}</span>
              </button>
            {/each}
          </div>
        {/if}
      </div>
    {/if}

    {#if catalogStationPortfolio}
      <div class="prose-lint-drawer" data-testid="catalog-station-portfolio-bar" role="region" aria-label="Multi-pack station portfolio and cast placement matrix">
        <div class="prose-drawer-head">
          <span>
            <strong>
              Station Portfolio Matrix: Grade {catalogStationPortfolio.grade} ({catalogStationPortfolio.portfolioScore}%)
            </strong>
            · {catalogStationPortfolio.readyStationCount}/{catalogStationPortfolio.stationPackCount} stations ({catalogStationPortfolio.totalRooms} rooms, {catalogStationPortfolio.populatedHubCount}/{catalogStationPortfolio.majorHubCount} hubs) · {catalogStationPortfolio.placedNpcCount}/{catalogStationPortfolio.totalNpcs} cast placed
          </span>
          <button
            type="button"
            class="walk-fix-btn"
            data-testid="copy-station-portfolio-md-btn"
            onclick={copyStationPortfolioMarkdown}
          >
            Copy Station Portfolio (.md)
          </button>
          {#if stationPortfolioCopyNote}
            <span data-testid="station-portfolio-copy-note">{stationPortfolioCopyNote}</span>
          {/if}
        </div>
      </div>
    {/if}

    {#if showEvacuationDrawer && blueprint}
      <div class="prose-lint-drawer" data-testid="station-evac-drawer" aria-label="Station emergency evacuation and airlock bottleneck simulator">
        <div class="prose-drawer-head">
          <strong>
            Emergency Evacuation Safety: Grade {evacuation.safetyGrade} ({evacuation.safetyScore}%) · Egress: {evacuation.egressRoomIds.join(", ") || "none"} · Max {evacuation.maxEvacuationS}s (Avg {evacuation.averageEvacuationS}s){evacuation.bottleneckRoomId ? ` · Choke-point: ${evacuation.bottleneckRoomId} (${evacuation.bottleneckTrafficCount} rooms, ${evacuation.bottleneckSharePct}%)` : ""}
          </strong>
          {#if evacuation.priorityFixRoomId && documentJson}
            <button
              type="button"
              class="walk-fix-btn"
              onclick={() => {
                if (!documentJson) return;
                const res = addEmergencyBulkheadEscape(documentJson, evacuation.priorityFixRoomId);
                if (res.exitId) {
                  onChange(res.doc);
                  onStatus?.(
                    `Wired emergency escape hatch (${res.exitId}) from ${res.fromRoomId} to ${res.toEgressId}.`,
                  );
                }
              }}
            >
              Add Emergency Escape Hatch ({evacuation.priorityFixRoomId})
            </button>
          {/if}
        </div>
        <div class="prose-findings-list">
          {#each evacuation.rooms as er (er.roomId)}
            <button
              type="button"
              class="prose-finding-row"
              onclick={() => jumpToRoom(er.roomId)}
            >
              <span>
                <strong>{er.name}</strong> (D{er.floorIndex}) — {er.isEgress
                  ? "Egress Airlock / Dock"
                  : er.trapped
                    ? "Trapped (no egress route)"
                    : `${er.evacuationSeconds}s (${er.hopsToEgress} hop${er.hopsToEgress === 1 ? "" : "s"} -> ${er.nearestEgressId})`}
              </span>
              {#if er.transitTrafficCount > 0}
                <span class="muted">Transit load: {er.transitTrafficCount} room(s)</span>
              {/if}
            </button>
          {/each}
        </div>
      </div>
    {/if}

    {#if showResilienceDrawer && blueprint}
      <div class="prose-lint-drawer" data-testid="station-resilience-drawer" aria-label="Station structural resilience, choke rooms, and bypass corridor linker">
        <div class="prose-drawer-head">
          <strong>
            Structural Resilience: Grade {resilience.resilienceGrade} ({resilience.resilienceScore}%) · {resilience.articulationPoints.length} choke room(s) · {resilience.bridgeCorridors.length} bridge corridor(s) · {resilience.redundancyPct}% 2-connected{resilience.singleEgressRisk ? " · Single-egress risk" : ""}
          </strong>
          {#if resilience.recommendedBypass && documentJson}
            <button
              type="button"
              class="walk-fix-btn"
              data-testid="station-link-bypass-btn"
              onclick={() => {
                if (!documentJson) return;
                const res = linkRedundantBypassCorridor(documentJson);
                if (res.exitId) {
                  onChange(res.doc);
                  onStatus?.(
                    `Linked bypass corridor (${res.exitId}) between ${res.fromRoomId} and ${res.toRoomId} around ${res.bypassedChokeId}.`,
                  );
                }
              }}
            >
              Link Bypass Corridor ({resilience.recommendedBypass.fromRoomId} &lt;-&gt; {resilience.recommendedBypass.toRoomId})
            </button>
          {/if}
        </div>
        <div class="prose-findings-list">
          {#if resilience.articulationPoints.length === 0 && resilience.bridgeCorridors.length === 0}
            <div class="prose-finding-row">
              <span>All reachable public rooms have redundant bulkhead routes (no single-room choke or single-door bridge).</span>
            </div>
          {:else}
            {#each resilience.articulationPoints as ap (ap.roomId)}
              <button
                type="button"
                class="prose-finding-row"
                onclick={() => jumpToRoom(ap.roomId)}
              >
                <span>
                  <strong>Choke Room: {ap.name}</strong> (D{ap.floorIndex}) — sealing isolates {ap.isolatedCount} room(s): {ap.isolatedRoomIds.join(", ")}
                </span>
                <span class="muted">{ap.safeSideCount} safe</span>
              </button>
            {/each}
            {#each resilience.bridgeCorridors as br (br.exitId)}
              <button
                type="button"
                class="prose-finding-row"
                onclick={() => jumpToRoom(br.fromRoomId)}
              >
                <span>
                  <strong>Bridge Exit: {br.exitId}</strong> ({br.fromRoomId} &lt;-&gt; {br.toRoomId}) — closing isolates {br.isolatedCount} room(s)
                </span>
                <span class="muted">Single passage</span>
              </button>
            {/each}
          {/if}
        </div>
      </div>
    {/if}

    {#if showMultiDeckStack && multiDeckStack.layers.length > 0}
      {@const layerCount = multiDeckStack.layers.length}
      {@const isoHeight = Math.max(120, 74 + layerCount * 58)}
      <div class="prose-lint-drawer" data-testid="station-isometric-stack" aria-label="Multi-deck isometric station overview">
        <div class="prose-drawer-head">
          <strong>
            Multi-Deck Isometric Elevation ({layerCount} deck{layerCount === 1 ? "" : "s"} · {multiDeckStack.shafts.length} vertical shaft{multiDeckStack.shafts.length === 1 ? "" : "s"}) — click any room slab to jump
          </strong>
        </div>
        <svg
          class="iso-stack-svg"
          viewBox={`0 0 360 ${isoHeight}`}
          role="img"
          aria-label="Multi-deck isometric elevation map"
        >
          {#each multiDeckStack.layers as layer, rank (layer.deckIndex)}
            {@const c0 = isoProject(0, 1, rank, layerCount)}
            {@const c1 = isoProject(1, 1, rank, layerCount)}
            {@const c2 = isoProject(1, 0, rank, layerCount)}
            {@const c3 = isoProject(0, 0, rank, layerCount)}
            {@const isCurDeck = layer.deckIndex === activeDeck}
            <polygon
              points={`${c0[0]},${c0[1]} ${c1[0]},${c1[1]} ${c2[0]},${c2[1]} ${c3[0]},${c3[1]}`}
              fill={isCurDeck ? "rgba(14, 165, 233, 0.14)" : "rgba(30, 41, 59, 0.45)"}
              stroke={isCurDeck ? "#38bdf8" : "rgba(148, 163, 184, 0.35)"}
              stroke-width={isCurDeck ? 1.5 : 0.9}
            />
            <text x="6" y={c0[1] + 14} fill={isCurDeck ? "#7dd3fc" : "#94a3b8"} font-size="9" font-weight="600">
              D{layer.deckIndex} ({layer.zOffsetM >= 0 ? "+" : ""}{layer.zOffsetM}m)
            </text>
            {#each layer.rooms as rm (rm.roomId)}
              {@const p0 = isoProject(rm.nx0, rm.ny1, rank, layerCount)}
              {@const p1 = isoProject(rm.nx1, rm.ny1, rank, layerCount)}
              {@const p2 = isoProject(rm.nx1, rm.ny0, rank, layerCount)}
              {@const p3 = isoProject(rm.nx0, rm.ny0, rank, layerCount)}
              {@const onWalkPath = activePathRoomSet.has(rm.roomId)}
              <!-- svelte-ignore a11y_click_events_have_key_events -->
              <!-- svelte-ignore a11y_no_static_element_interactions -->
              <polygon
                class="iso-room-poly"
                data-room-id={rm.roomId}
                points={`${p0[0]},${p0[1]} ${p1[0]},${p1[1]} ${p2[0]},${p2[1]} ${p3[0]},${p3[1]}`}
                fill={rm.roomId === selectedRoomId
                  ? "rgba(251, 191, 36, 0.55)"
                  : onWalkPath
                    ? "rgba(56, 189, 248, 0.52)"
                    : rm.isDock
                      ? "rgba(45, 212, 191, 0.36)"
                      : rm.isRestricted
                        ? "rgba(244, 63, 94, 0.34)"
                        : "rgba(56, 189, 248, 0.24)"}
                stroke={rm.roomId === selectedRoomId ? "#fbbf24" : "#94a3b8"}
                stroke-width={rm.roomId === selectedRoomId ? 1.3 : 0.7}
                onclick={() => jumpToRoom(rm.roomId)}
              >
                <title>D{rm.deckIndex}: {rm.name} ({rm.roomId})</title>
              </polygon>
            {/each}
          {/each}

          <!-- Cross-deck vertical shafts -->
          {#each multiDeckStack.shafts as shaft (shaft.exitId)}
            {@const fromRank = multiDeckStack.layers.findIndex((l) => l.deckIndex === shaft.fromDeck)}
            {@const toRank = multiDeckStack.layers.findIndex((l) => l.deckIndex === shaft.toDeck)}
            {#if fromRank >= 0 && toRank >= 0}
              {@const pFrom = isoProject(shaft.fromNx, shaft.fromNy, fromRank, layerCount)}
              {@const pTo = isoProject(shaft.toNx, shaft.toNy, toRank, layerCount)}
              {@const shaftOnPath =
                activePathEdgeSet.has(`${shaft.fromRoomId}->${shaft.toRoomId}`) ||
                activePathEdgeSet.has(`${shaft.toRoomId}->${shaft.fromRoomId}`)}
              <line
                data-testid="iso-deck-shaft"
                x1={pFrom[0]}
                y1={pFrom[1]}
                x2={pTo[0]}
                y2={pTo[1]}
                stroke={shaftOnPath ? "#38bdf8" : "#818cf8"}
                stroke-width={shaftOnPath ? 2.4 : 1.4}
                stroke-dasharray="3 2"
              />
              <circle cx={pFrom[0]} cy={pFrom[1]} r="2.2" fill="#818cf8" />
              <circle cx={pTo[0]} cy={pTo[1]} r="2.2" fill="#818cf8" />
            {/if}
          {/each}
        </svg>
      </div>
    {/if}

    {#if showPortBindingAudit && portBindingAudit.matchedPortId}
      <div
        class="prose-lint-drawer"
        data-testid="station-port-binding-drawer"
        aria-label="Station port role and berth gallery binding audit"
      >
        <div class="prose-drawer-head">
          <strong>
            Port Role &amp; Berth Gallery Bindings: {portBindingAudit.matchedPortVenue} ({portBindingAudit.boundRoles}/{portBindingAudit.totalRoles} roles · {portBindingAudit.vendorCount} vendors · Dock {portBindingAudit.galleryHasDockMarker ? "tagged" : "missing"})
          </strong>
          <div class="btn-row">
            {#if portAccessReadiness.needsOptimization && documentJson && blueprint}
              <button
                type="button"
                class="walk-fix-btn"
                data-testid="station-optimize-port-access-btn"
                onclick={() => {
                  if (!documentJson || !blueprint) return;
                  const res = optimizeStationPortAccess(documentJson, blueprint, catalog);
                  if (res.optimized) {
                    onChange(res.doc);
                    onStatus?.(res.summary);
                  }
                }}
              >
                Optimize Port Access
              </button>
            {/if}
            {#if portBindingAudit.findings.length > 0 && documentJson && blueprint}
              <button
                type="button"
                class="walk-fix-btn"
                onclick={() => {
                  if (!documentJson || !blueprint) return;
                  const { doc: fixed, fixedCount } = repairStationPortBindings(
                    documentJson,
                    blueprint,
                    catalog,
                  );
                  if (fixedCount > 0) {
                    onChange(fixed);
                    onStatus?.(
                      `Repaired ${fixedCount} port role / berth gallery binding(s) for ${portBindingAudit.matchedPortId}.`,
                    );
                  }
                }}
              >
                Repair Port Bindings ({portBindingAudit.findings.length})
              </button>
            {/if}
          </div>
        </div>
        <div class="hint" data-testid="station-port-access-readiness-bar">
          Port Access {portAccessReadiness.readinessGrade} ({portAccessReadiness.readinessScore}%) ·
          Berth Hops: max {portAccessReadiness.maxHopsFromBerth} (avg {portAccessReadiness.avgHopsFromBerth})
          {#if portAccessReadiness.farthestRole}
            · Farthest: {portAccessReadiness.farthestRole}
          {/if}
          {#if !portAccessReadiness.galleryReachableFromArrivals}
            · Gallery Disconnected
          {/if}
          {#if portAccessReadiness.extraDockMarkerRoomIds.length > 0}
            · Extra Docks: {portAccessReadiness.extraDockMarkerRoomIds.join(", ")}
          {/if}
          {#if portAccessReadiness.crossDeckDoorExitIds.length > 0}
            · Cross-Deck Doors: {portAccessReadiness.crossDeckDoorExitIds.length}
          {/if}
        </div>
        {#if portBindingAudit.findings.length === 0}
          <div class="prose-ok">
            All port role rooms resolve, public roles are reachable, and berth gallery carries port.dock.
          </div>
        {:else}
          <div class="prose-list">
            {#each portBindingAudit.findings.slice(0, 12) as finding, idx (`${finding.code}-${finding.role}-${idx}`)}
              <button
                type="button"
                class="prose-finding-row"
                class:err={finding.severity === "error"}
                onclick={() => {
                  activeDeck = finding.deckIndex;
                  if (finding.roomId && blueprint.rooms.some((r) => r.id === finding.roomId)) {
                    selectedRoomId = finding.roomId;
                  }
                }}
              >
                <span>[{finding.code}] {finding.message}</span>
                <em>Inspect</em>
              </button>
            {/each}
          </div>
        {/if}
      </div>
    {/if}

    {#if showDetailAudit}
      <div class="prose-lint-drawer" aria-label="Station room examine detail coverage audit">
        <div class="prose-drawer-head">
          <strong>
            Examine Detail Coverage ({detailAudit.roomsWithDetails}/{detailAudit.totalRooms} rooms · {detailAudit.totalDetails} keywords · avg {detailAudit.avgDetailsPerRoom}/room)
          </strong>
          <div class="btn-row">
            {#if detailReadiness.needsHealing && documentJson && blueprint}
              <button
                type="button"
                class="walk-fix-btn"
                data-testid="station-heal-details-btn"
                onclick={() => {
                  if (!documentJson || !blueprint) return;
                  const res = healStationDetails(documentJson, blueprint);
                  if (res.healed) {
                    onChange(res.doc);
                    onStatus?.(res.summary);
                  }
                }}
              >
                Polish &amp; Heal All Details
              </button>
            {/if}
            {#if detailAudit.emptyRoomCount > 0 && documentJson && blueprint}
              <button
                type="button"
                class="walk-fix-btn"
                onclick={() => {
                  if (!documentJson || !blueprint) return;
                  const { updated, seededRoomCount, addedDetailCount } = seedMissingStationDetails(
                    documentJson,
                    blueprint,
                  );
                  if (seededRoomCount > 0) {
                    onChange(updated);
                    onStatus?.(
                      `Seeded ${addedDetailCount} starter detail(s) across ${seededRoomCount} empty room(s).`,
                    );
                  }
                }}
              >
                Seed Missing Details ({detailAudit.emptyRoomCount})
              </button>
            {/if}
          </div>
        </div>
        <div class="hint" data-testid="station-detail-readiness-bar">
          Detail Readiness {detailReadiness.readinessGrade} ({detailReadiness.readinessScore}%) ·
          Tiers: {detailReadiness.richRoomCount} rich / {detailReadiness.standardRoomCount} std / {detailReadiness.sparseRoomCount} sparse / {detailReadiness.emptyRoomCount} empty ·
          Uniqueness {detailReadiness.uniquenessPct}%
          {#if detailReadiness.crossRoomDuplicateCount > 0}
            · Cross-Room Boilerplate: {detailReadiness.crossRoomDuplicateCount}
          {/if}
        </div>
        {#if catalogAtmosphere && catalogAtmosphere.totalStations > 0}
          <div class="hint" data-testid="catalog-station-atmosphere-bar">
            Catalog Atmosphere {catalogAtmosphere.overallGrade} ({catalogAtmosphere.meanAtmosphereScore}%) ·
            {catalogAtmosphere.flagshipCount} flagship / {catalogAtmosphere.solidCount} solid / {catalogAtmosphere.sparseCount} sparse / {catalogAtmosphere.hollowCount} hollow ·
            Top: {catalogAtmosphere.topStationPackId} · Needs polish: {catalogAtmosphere.weakestStationPackId}
          </div>
        {/if}
        {#if detailAudit.findings.length === 0}
          <div class="prose-ok">All rooms carry rich examine details and complete prose.</div>
        {:else}
          <div class="prose-list">
            {#each detailAudit.findings.slice(0, 12) as finding, idx (idx)}
              <button
                type="button"
                class="prose-finding-row"
                class:err={finding.severity === "error"}
                onclick={() => {
                  activeDeck = finding.deckIndex;
                  selectedRoomId = finding.roomId;
                }}
              >
                <span>[{finding.code}] {finding.message}</span>
                <em>Jump -></em>
              </button>
            {/each}
          </div>
        {/if}
      </div>
    {/if}

    {#if showOccupancyDrawer}
      <div class="prose-lint-drawer" aria-label="Station occupancy and storefront staffing audit">
        <div class="prose-drawer-head">
          <strong>
            Station Occupancy Audit ({occupancy.populatedRooms}/{occupancy.totalRooms} rooms active · {occupancy.totalNpcs} cast · {occupancy.totalStorefronts} storefronts)
          </strong>
          {#if occupancyRebalance.moves.length > 0}
            <button
              type="button"
              class="mini-btn"
              disabled={!castDoc}
              onclick={handleAutoRebalanceOccupancy}
            >
              {armed?.act === "rebalance"
                ? "Confirm Rebalance"
                : `Auto-Rebalance Cast (${occupancyRebalance.moves.length})`}
            </button>
          {/if}
        </div>
        {#if armed?.act === "rebalance"}
          <div class="prose-ok" role="alert">Press again to move {armed.warning}.</div>
        {/if}
        {#if occupancyRebalance.moves.length > 0}
          <div class="prose-ok" data-testid="station-occupancy-rebalance">
            Rebalance Plan: {occupancyRebalance.beforeLivelinessScore}% -&gt; {occupancyRebalance.afterLivelinessScore}%
            (+{occupancyRebalance.livelinessGain}) · {occupancyRebalance.moves.length} move(s)
            {#if occupancyRebalance.pinnedCodeBoundCount > 0}
              · {occupancyRebalance.pinnedCodeBoundCount} code-bound preserved
            {/if}
            {#each occupancyRebalance.moves as m (m.npcEntryId)}
              <div>{m.npcName} ({m.npcTier}): {m.fromRoomId} -&gt; {m.toRoomId}</div>
            {/each}
          </div>
        {/if}
        {#if occupancy.findings.length === 0}
          <div class="prose-ok">All storefronts are staffed and room crowd densities are balanced.</div>
        {:else}
          <div class="prose-list">
            {#each occupancy.findings.slice(0, 12) as finding, idx (idx)}
              <button
                type="button"
                class="prose-finding-row"
                class:err={finding.severity === "error"}
                onclick={() => {
                  activeDeck = finding.deckIndex;
                  if (finding.roomId) selectedRoomId = finding.roomId;
                }}
              >
                <span>[{finding.code}] {finding.message}</span>
                <em>Jump -></em>
              </button>
            {/each}
          </div>
        {/if}
      </div>
    {/if}

    {#if showProseLinter}
      <div class="prose-lint-drawer" aria-label="Station theme prose linter">
        <div class="prose-drawer-head">
          <strong>
            Theme Prose Linter ({proseLint.roomsChecked} rooms, {proseLint.detailsChecked} details · Score {proseLint.proseScore}%)
          </strong>
          {#if proseLint.findings.length > 0 && documentJson}
            <button
              type="button"
              class="mini-btn"
              data-testid="station-prose-sanitize-btn"
              onclick={() => {
                if (!documentJson) return;
                const res = autoSanitizeStationProse(documentJson);
                if (res.totalFixes > 0) {
                  onChange(res.doc);
                  onStatus?.(
                    `Sanitized ${res.totalFixes} theme prose issue(s) across ${res.roomsTouched} room(s).`,
                  );
                }
              }}
            >
              Auto-Sanitize Prose
            </button>
          {/if}
        </div>
        {#if proseLint.findings.length === 0}
          <div class="prose-ok">All room descriptions and observation details pass TacSim 2350 theme style rules.</div>
        {:else}
          <div class="prose-list">
            {#each proseLint.findings.slice(0, 12) as finding, idx (idx)}
              <button
                type="button"
                class="prose-finding-row"
                class:err={finding.severity === "error"}
                onclick={() => {
                  activeDeck = finding.deckIndex;
                  selectedRoomId = finding.roomId;
                }}
              >
                <span>[{finding.field}] {finding.message}</span>
                <em>Jump -></em>
              </button>
            {/each}
          </div>
        {/if}
      </div>
    {/if}

    {#if issues.length > 0}
      <div class="diag-strip" role="status">
        <strong>Diagnostics ({issues.length}):</strong>
        {#each issues.slice(0, 4) as iss, i (i)}
          <button
            type="button"
            class="diag-pill"
            class:err={iss.severity === "error"}
            onclick={() => {
              if (iss.focusId && roomById.has(iss.focusId)) {
                const r = roomById.get(iss.focusId)!;
                activeDeck = r.floorIndex;
                selectedRoomId = r.id;
              }
            }}
          >
            [{iss.code}] {iss.message}
          </button>
        {/each}
      </div>
    {/if}

    <div class="workspace-split">
      <div class="canvas-pane">
        <!-- svelte-ignore a11y_click_events_have_key_events -->
        <!-- svelte-ignore a11y_no_noninteractive_element_interactions -->
        <svg
          bind:this={svgEl}
          class="blueprint-svg"
          viewBox={viewBoxStr}
          role="img"
          aria-label="Station 2D blueprint for {blueprint.name}"
          onclick={handleCanvasClick}
          onpointermove={handleSvgPointerMove}
          onpointerup={endRoomDrag}
          onpointerleave={() => {
            endRoomDrag();
            connectHoverWorld = null;
          }}
        >
          <defs>
            <pattern id="bp-grid" width="10" height="10" patternUnits="userSpaceOnUse">
              <path d="M 10 0 L 0 0 0 10" fill="none" stroke="rgba(148,163,184,0.14)" stroke-width="0.35" />
            </pattern>
          </defs>
          <rect
            x={blueprint.bounds.minX - 200}
            y={blueprint.bounds.minY - 200}
            width={blueprint.bounds.maxX - blueprint.bounds.minX + 400}
            height={blueprint.bounds.maxY - blueprint.bounds.minY + 400}
            fill="url(#bp-grid)"
          />

          <!-- Exits (same-deck connectors & cross-deck stair/ladder markers) -->
          {#each blueprint.exits as ex (ex.id)}
            {@const rFrom = roomById.get(ex.from)}
            {@const rTo = roomById.get(ex.to)}
            {#if rFrom && rTo && rFrom.floorIndex === activeDeck && rTo.floorIndex === activeDeck}
              {@const fromRect = roomDisplayRect(rFrom)}
              {@const toRect = roomDisplayRect(rTo)}
              {@const fx = (fromRect[0] + fromRect[2]) / 2}
              {@const fy = toSvgY((fromRect[1] + fromRect[3]) / 2)}
              {@const tx = (toRect[0] + toRect[2]) / 2}
              {@const ty = toSvgY((toRect[1] + toRect[3]) / 2)}
              {@const onPath =
                activePathEdgeSet.has(`${ex.from}->${ex.to}`) ||
                activePathEdgeSet.has(`${ex.to}->${ex.from}`)}
              <line
                x1={fx}
                y1={fy}
                x2={tx}
                y2={ty}
                stroke={onPath
                  ? "#38bdf8"
                  : ex.lock
                    ? "#fb7185"
                    : ex.portalMode === "open"
                      ? "#34d399"
                      : "#94a3b8"}
                stroke-width={onPath ? "2.1" : "0.9"}
                stroke-dasharray={ex.portalMode === "open" ? "2 1.2" : undefined}
              />
              <circle cx={(fx + tx) / 2} cy={(fy + ty) / 2} r="1.8" fill="#0f172a" stroke="#cbd5e1" stroke-width="0.5" />
            {/if}
          {/each}

          <!-- Rooms on active deck -->
          {#each deckRooms as room (room.id)}
            {@const dispRect = roomDisplayRect(room)}
            {@const rx = dispRect[0]}
            {@const ry = toSvgY(dispRect[3])}
            {@const rw = Math.max(2, dispRect[2] - dispRect[0])}
            {@const rh = Math.max(2, dispRect[3] - dispRect[1])}
            {@const roomNpcs = (overlays?.npcs ?? []).filter((n) => n.room === room.id)}
            {@const roomVendors = (overlays?.vendors ?? []).filter((v) => v.resolvedRoomId === room.id)}
            {@const roomItems = blueprint.items.filter((it) => it.room === room.id)}
            {@const verticalExits = blueprint.exits.filter(
              (ex) =>
                (ex.from === room.id || ex.to === room.id) &&
                ex.from !== "limbo" &&
                roomById.get(ex.from)?.floorIndex !== roomById.get(ex.to)?.floorIndex,
            )}
            <!-- svelte-ignore a11y_click_events_have_key_events -->
            <!-- svelte-ignore a11y_no_static_element_interactions -->
            <g
              class="room-group"
              onclick={(e) => handleRoomClick(room, e)}
              onpointerdown={(e) => startRoomDrag(room, "move", e)}
            >
              <rect
                x={rx}
                y={ry}
                width={rw}
                height={rh}
                rx="0.8"
                fill={roomFillColor(room)}
                stroke={roomStrokeColor(room)}
                stroke-width={room.id === selectedRoomId ? 1.4 : 0.7}
              />
              <text x={rx + 1.4} y={ry + 3.6} class="room-title">{room.name}</text>
              <text x={rx + 1.4} y={ry + 6.4} class="room-sub">
                {room.id.replace(/^room\./, "")} ({Math.round(rw)}x{Math.round(rh)}m)
              </text>

              <!-- Badges: NPC count, Storefronts/Items, Vertical stairs -->
              {#if roomNpcs.length > 0}
                <rect x={rx + 1.4} y={ry + rh - 4.4} width="12" height="3.2" rx="0.6" fill="#0ea5e9" />
                <text x={rx + 2.2} y={ry + rh - 2.1} class="badge-txt">NPC {roomNpcs.length}</text>
              {/if}
              {#if roomVendors.length > 0 || roomItems.length > 0}
                <rect
                  x={rx + (roomNpcs.length > 0 ? 14.4 : 1.4)}
                  y={ry + rh - 4.4}
                  width="14"
                  height="3.2"
                  rx="0.6"
                  fill="#d97706"
                />
                <text x={rx + (roomNpcs.length > 0 ? 15.2 : 2.2)} y={ry + rh - 2.1} class="badge-txt">
                  Shop {Math.max(roomVendors.length, roomItems.length)}
                </text>
              {/if}
              {#if verticalExits.length > 0}
                <rect x={rx + rw - 11} y={ry + 1.2} width="9.8" height="3.2" rx="0.6" fill="#6366f1" />
                <text x={rx + rw - 10.2} y={ry + 3.4} class="badge-txt">Stair</text>
              {/if}

              <!-- Southeast resize handle when selected -->
              {#if room.id === selectedRoomId}
                <rect
                  x={rx + rw - 2.6}
                  y={ry + rh - 2.6}
                  width="2.6"
                  height="2.6"
                  fill="#fbbf24"
                  class="resize-handle"
                  onpointerdown={(e) => startRoomDrag(room, "resize", e)}
                />
              {/if}
            </g>
          {/each}

          <!-- Features (walls & counters) -->
          {#each deckFeatures as feat (feat.id)}
            {#if feat.polyline.length >= 2}
              <polyline
                points={feat.polyline.map(([px, py]) => `${px},${toSvgY(py)}`).join(" ")}
                fill="none"
                stroke={feat.featureKind === "wall" ? "#e2e8f0" : "#f59e0b"}
                stroke-width={feat.featureKind === "wall" ? 1.5 : 1.1}
                stroke-dasharray={feat.featureKind === "counter" ? "1.6 0.9" : undefined}
              />
            {/if}
          {/each}

          <!-- Interactive rubber-band preview when wiring an exit on the active deck -->
          {#if activeTool === "connect-exit" && connectSourceRoomId && connectHoverWorld}
            {@const previewSrc = roomById.get(connectSourceRoomId)}
            {#if previewSrc && previewSrc.floorIndex === activeDeck}
              {@const sr = roomDisplayRect(previewSrc)}
              <line
                data-testid="connect-exit-preview"
                x1={(sr[0] + sr[2]) / 2}
                y1={toSvgY((sr[1] + sr[3]) / 2)}
                x2={connectHoverWorld[0]}
                y2={toSvgY(connectHoverWorld[1])}
                stroke="#34d399"
                stroke-width="1.3"
                stroke-dasharray="2.4 1.4"
                pointer-events="none"
              />
            {/if}
          {/if}
        </svg>

        <div class="legend-bar">
          <span><i class="swatch dock"></i> Dock / Berth</span>
          <span><i class="swatch shop"></i> Storefront / Exchange</span>
          <span><i class="swatch staff"></i> Staff / Restricted</span>
          <span><i class="swatch room"></i> Public Room</span>
          <span class="muted">North is Up. Drag room body to move; drag gold corner to resize.</span>
        </div>
      </div>

      <div class="inspector-pane">
        <div class="insp-tabs" role="tablist">
          <button
            type="button"
            class:active={inspectorTab === "layout"}
            onclick={() => (inspectorTab = "layout")}
          >
            Room &amp; Layout
          </button>
          <button
            type="button"
            class:active={inspectorTab === "npcs"}
            onclick={() => (inspectorTab = "npcs")}
          >
            NPCs ({overlays?.npcs.length ?? 0}){cast.dirty ? " *" : ""}
          </button>
          <button
            type="button"
            class:active={inspectorTab === "storefronts"}
            onclick={() => (inspectorTab = "storefronts")}
          >
            Storefronts ({overlays?.vendors.length ?? 0}){lane.dirty ? " *" : ""}
          </button>
        </div>

        {#if inspectorTab === "layout"}
          {#if selectedRoom}
            <div class="insp-section">
              <div class="sec-head">
                <strong>{selectedRoom.id}</strong>
                <div class="row-btns">
                  <button type="button" onclick={handleDuplicateSelectedRoom}>
                    Duplicate Room
                  </button>
                  <button
                    type="button"
                    class="danger-btn"
                    onclick={handleDeleteSelectedRoom}
                  >
                    {armed?.act === `delete:${selectedRoom.id}` ? "Confirm Delete" : "Delete Room"}
                  </button>
                </div>
              </div>
              {#if armed?.act === `delete:${selectedRoom.id}`}
                <p class="muted" role="alert">Press again to delete the room: {armed.warning}.</p>
              {/if}
              <label class="field">
                <span>Name</span>
                <input
                  type="text"
                  value={selectedRoom.name}
                  oninput={(e) =>
                    documentJson &&
                    onChange(
                      updateStationRoomMeta(documentJson, selectedRoom.id, {
                        name: (e.currentTarget as HTMLInputElement).value,
                      }),
                    )}
                />
              </label>
              <div class="field-row">
                <label class="field">
                  <span>Kind</span>
                  <select
                    value={selectedRoom.kind}
                    onchange={(e) =>
                      documentJson &&
                      onChange(
                        updateStationRoomMeta(documentJson, selectedRoom.id, {
                          kind: (e.currentTarget as HTMLSelectElement).value,
                        }),
                      )}
                  >
                    <option value="indoor">indoor</option>
                    <option value="outdoor">outdoor</option>
                    <option value="circulation">circulation</option>
                  </select>
                </label>
                <label class="field">
                  <span>Access</span>
                  <select
                    value={selectedRoom.access}
                    onchange={(e) =>
                      documentJson &&
                      onChange(
                        updateStationRoomMeta(documentJson, selectedRoom.id, {
                          access: (e.currentTarget as HTMLSelectElement).value,
                        }),
                      )}
                  >
                    <option value="">public</option>
                    <option value="restricted">restricted</option>
                  </select>
                </label>
                <label class="field">
                  <span>Deck</span>
                  <select
                    value={selectedRoom.floorIndex}
                    onchange={(e) => {
                      if (!documentJson) return;
                      const fl = Number((e.currentTarget as HTMLSelectElement).value);
                      onChange(updateStationRoomRect(documentJson, selectedRoom.id, selectedRoom.rect, fl));
                      activeDeck = fl;
                    }}
                  >
                    {#each blueprint.decks as d (d.index)}
                      <option value={d.index}>Deck {d.index}: {d.name}</option>
                    {/each}
                  </select>
                </label>
              </div>
              <label class="field">
                <span>Short Description</span>
                <input
                  type="text"
                  value={selectedRoom.shortDesc}
                  oninput={(e) =>
                    documentJson &&
                    onChange(
                      updateStationRoomMeta(documentJson, selectedRoom.id, {
                        shortDesc: (e.currentTarget as HTMLInputElement).value,
                      }),
                    )}
                />
              </label>
              <label class="field">
                <span>Room Description</span>
                <textarea
                  rows="3"
                  value={selectedRoom.desc}
                  oninput={(e) =>
                    documentJson &&
                    onChange(
                      updateStationRoomMeta(documentJson, selectedRoom.id, {
                        desc: (e.currentTarget as HTMLTextAreaElement).value,
                      }),
                    )}
                ></textarea>
              </label>
              <div class="nudge-bar">
                <span class="muted">
                  Rect [{selectedRoom.rect.map((n) => Math.round(n)).join(", ")}]
                </span>
                <button type="button" onclick={() => nudgeSelectedRoom(0, 5)}>N</button>
                <button type="button" onclick={() => nudgeSelectedRoom(0, -5)}>S</button>
                <button type="button" onclick={() => nudgeSelectedRoom(-5, 0)}>W</button>
                <button type="button" onclick={() => nudgeSelectedRoom(5, 0)}>E</button>
                <button type="button" onclick={() => nudgeSelectedRoom(0, 0, 5, 0)}>W+</button>
                <button type="button" onclick={() => nudgeSelectedRoom(0, 0, -5, 0)}>W-</button>
                <button type="button" onclick={() => nudgeSelectedRoom(0, 0, 0, 5)}>H+</button>
                <button type="button" onclick={() => nudgeSelectedRoom(0, 0, 0, -5)}>H-</button>
              </div>
              <div class="quick-actions">
                <button type="button" onclick={() => handleQuickFeature("counter")}>Add Counter</button>
                <button type="button" onclick={() => handleQuickFeature("wall")}>Add Wall</button>
                <label class="inline-check">
                  <input
                    type="checkbox"
                    checked={selectedRoom.markers.includes("port.dock")}
                    onchange={(e) => {
                      if (!documentJson) return;
                      const checked = (e.currentTarget as HTMLInputElement).checked;
                      const nextMarkers = checked
                        ? Array.from(new Set([...selectedRoom.markers, "port.dock"]))
                        : selectedRoom.markers.filter((m) => m !== "port.dock");
                      onChange(updateStationRoomMeta(documentJson, selectedRoom.id, { markers: nextMarkers }));
                    }}
                  />
                  <span>port.dock</span>
                </label>
              </div>
            </div>

            <!-- Exits touching selected room -->
            <div class="insp-section">
              <strong>Connected Exits</strong>
              {#each blueprint.exits.filter((ex) => ex.from === selectedRoom.id || ex.to === selectedRoom.id) as ex (ex.id)}
                <div class="list-row">
                  <span>
                    <code>{ex.id}</code> ({ex.from === selectedRoom.id ? `-> ${ex.to}` : `<- ${ex.from}`})
                    [{ex.portalMode}{ex.dzM !== null ? ` dz ${ex.dzM}m` : ""}]
                  </span>
                  <div class="row-btns">
                    <select
                      value={ex.portalMode}
                      onchange={(e) =>
                        documentJson &&
                        onChange(
                          updateStationExit(documentJson, ex.id, {
                            mode: (e.currentTarget as HTMLSelectElement).value,
                          }),
                        )}
                    >
                      <option value="door">door</option>
                      <option value="open">open</option>
                      <option value="stair">stair</option>
                      <option value="ladder">ladder</option>
                      <option value="hatch">hatch</option>
                    </select>
                    <button
                      type="button"
                      class="danger-btn"
                      onclick={() => documentJson && onChange(removeStationExit(documentJson, ex.id))}
                    >
                      Remove
                    </button>
                  </div>
                </div>
              {/each}
            </div>

            <!-- Room Look Details -->
            <div class="insp-section">
              <strong>Look Details ({Object.keys(selectedRoom.details).length})</strong>
              {#each Object.entries(selectedRoom.details) as [key, val] (key)}
                <div class="list-row">
                  <span><strong>{key}:</strong> {val.slice(0, 70)}{val.length > 70 ? "..." : ""}</span>
                  <button type="button" class="danger-btn" onclick={() => handleRemoveDetail(key)}>
                    Remove
                  </button>
                </div>
              {/each}
              <div class="inline-add">
                <input type="text" placeholder="Detail keyword" bind:value={newDetailKey} />
                <input type="text" placeholder="Examine prose" bind:value={newDetailText} />
                <button type="button" onclick={handleAddDetail}>Add Detail</button>
              </div>
            </div>

            <!-- Features & Storefront Manifolds in Room -->
            <div class="insp-section">
              <strong>Storefront Manifolds ({blueprint.items.filter((it) => it.room === selectedRoom.id).length})</strong>
              {#each blueprint.items.filter((it) => it.room === selectedRoom.id) as item (item.id)}
                <div class="manifold-card">
                  <div class="list-row">
                    <code>{item.id}</code>
                    <button
                      type="button"
                      class="danger-btn"
                      onclick={() => documentJson && onChange(removeStationStorefrontItem(documentJson, item.id))}
                    >
                      Remove
                    </button>
                  </div>
                  <div class="field-row">
                    <input
                      type="text"
                      aria-label={`Manifold ${item.id} name`}
                      value={item.name}
                      onchange={(e) =>
                        documentJson &&
                        onChange(
                          updateStationStorefrontItem(documentJson, item.id, {
                            name: (e.currentTarget as HTMLInputElement).value,
                          }),
                        )}
                    />
                    <select
                      aria-label={`Manifold ${item.id} room`}
                      value={item.room}
                      onchange={(e) =>
                        documentJson &&
                        onChange(
                          updateStationStorefrontItem(documentJson, item.id, {
                            room: (e.currentTarget as HTMLSelectElement).value,
                          }),
                        )}
                    >
                      {#each blueprint.rooms as rm (rm.id)}
                        <option value={rm.id}>{rm.name}</option>
                      {/each}
                    </select>
                  </div>
                  <input
                    type="text"
                    aria-label={`Manifold ${item.id} description`}
                    value={item.desc}
                    onchange={(e) =>
                      documentJson &&
                      onChange(
                        updateStationStorefrontItem(documentJson, item.id, {
                          desc: (e.currentTarget as HTMLInputElement).value,
                        }),
                      )}
                  />
                </div>
              {/each}
              <div class="inline-add">
                <input type="text" placeholder="Manifold name" bind:value={newItemName} />
                <input type="text" placeholder="Description" bind:value={newItemDesc} />
                <button type="button" onclick={handleAddStorefrontItem}>Add Manifold</button>
              </div>
              {#each deckFeatures.filter((f) => f.room === selectedRoom.id) as feat (feat.id)}
                <div class="list-row">
                  <span>Feature <code>{feat.id}</code> ({feat.featureKind})</span>
                  <button
                    type="button"
                    class="danger-btn"
                    onclick={() => documentJson && onChange(removeStationFeature(documentJson, feat.id))}
                  >
                    Remove
                  </button>
                </div>
              {/each}
            </div>
          {:else}
            <p class="muted">Click any room on the blueprint to inspect or edit it.</p>
          {/if}
        {:else if inspectorTab === "npcs"}
          <div class="insp-section">
            <div class="sec-head">
              <strong>Station Cast ({overlays?.castPackId})</strong>
              <div class="row-btns">
                <label class="walk-toggle">
                  <input
                    type="checkbox"
                    aria-label="Show all station NPCs"
                    bind:checked={showAllStationNpcs}
                  />
                  <span>All rooms</span>
                </label>
                {#if cast.dirty && castDoc && rpc}
                  <button
                    type="button"
                    class="primary-btn"
                    disabled={companionBusy}
                    onclick={() => void publishCompanionPack("cast")}
                  >
                    {companionBusy ? "Publishing..." : "Publish Cast Pack"}
                  </button>
                {/if}
              </div>
            </div>
            {#each (overlays?.npcs ?? []).filter((n) => showAllStationNpcs || !selectedRoom || n.room === selectedRoom.id) as npc (`${npc.packId}:${npc.entryId}`)}
              {@const owned = npc.packId === cast.id}
              <div class="list-row">
                <div>
                  <strong>{npc.name}</strong> <code>{npc.entryId}</code> ({npc.tier})
                  {#if showAllStationNpcs}
                    <span class="muted">[{npc.room}]</span>
                  {/if}
                  {#if npc.signatoryOf.length > 0}
                    <span class="tag-pill">Signatory: {npc.signatoryOf.join(", ")}</span>
                  {/if}
                </div>
                <div class="row-btns">
                  {#if !owned}
                    <span class="muted">Read only: in <code>{npc.packId}</code></span>
                    {#if onOpenPack}
                      <button type="button" onclick={() => onOpenPack(npc.packId)}>Open Pack</button>
                    {/if}
                  {/if}
                  {#if castDoc && owned}
                    <select
                      aria-label={`Move NPC ${npc.entryId} to room`}
                      value={npc.room}
                      onchange={(e) =>
                        handleMoveStationNpc(
                          npc.entryId,
                          (e.currentTarget as HTMLSelectElement).value,
                        )}
                    >
                      {#each blueprint.rooms as rm (rm.id)}
                        <option value={rm.id}>D{rm.floorIndex}: {rm.name}</option>
                      {/each}
                    </select>
                  {/if}
                  {#if owned}
                    <button
                      type="button"
                      onclick={() => {
                        editingNpcId = npc.entryId;
                        newNpcName = npc.name;
                        newNpcTier = npc.tier;
                        newNpcPersona = npc.persona;
                      }}
                    >
                      Edit
                    </button>
                  {/if}
                  {#if castDoc && owned}
                    <button
                      type="button"
                      class="danger-btn"
                      aria-label={`Remove NPC ${npc.entryId}`}
                      onclick={() => handleRemoveStationNpc(npc.entryId)}
                    >
                      Remove
                    </button>
                  {/if}
                </div>
              </div>
            {/each}

            <h4>{editingNpcId ? `Edit ${editingNpcId}` : `Add NPC in ${selectedRoom?.name ?? "Room"}`}</h4>
            <label class="field">
              <span>Name</span>
              <input type="text" placeholder="e.g. Mira Chen" bind:value={newNpcName} />
            </label>
            <label class="field">
              <span>Tier</span>
              <select bind:value={newNpcTier}>
                <option value="minor">minor</option>
                <option value="major">major</option>
                <option value="extra">extra</option>
              </select>
            </label>
            <label class="field">
              <span>Persona</span>
              <textarea rows="2" placeholder="Role & temperament..." bind:value={newNpcPersona}></textarea>
            </label>
            {#if cast.state === "loading"}
              <p class="muted">Loading {cast.repoPath}…</p>
            {:else if cast.state === "failed"}
              <p class="muted" role="alert">
                Could not load {cast.repoPath}: {cast.error} NPC edits stay off until it loads.
                <button type="button" class="mini-btn" onclick={() => retryCompanion("cast")}>Retry Cast Pack</button>
              </p>
            {/if}
            <button
              type="button"
              class="primary-btn"
              disabled={castBlocked}
              onclick={handleSaveStationNpc}
            >
              {editingNpcId ? "Update NPC in Cast" : "Add NPC to Room"}
            </button>
          </div>
        {:else}
          <div class="insp-section">
            <div class="sec-head">
              <strong>Port Storefronts ({overlays?.portId ?? "No port linked"})</strong>
              {#if lane.dirty && laneDoc && rpc}
                <button
                  type="button"
                  class="primary-btn"
                  disabled={companionBusy}
                  onclick={() => void publishCompanionPack("lane")}
                >
                  {companionBusy ? "Publishing..." : "Publish Lane Pack"}
                </button>
              {/if}
            </div>

            {#each overlays?.vendors ?? [] as vendor (vendor.index)}
              <div class="vendor-card" class:selected={selectedVendorIdx === vendor.index}>
                <div class="sec-head">
                  <strong>{vendor.org}</strong>
                  <div class="row-btns">
                    <button
                      type="button"
                      onclick={() =>
                        (selectedVendorIdx = selectedVendorIdx === vendor.index ? null : vendor.index)}
                    >
                      {selectedVendorIdx === vendor.index ? "Collapse" : "Edit Quotes"}
                    </button>
                    {#if laneDoc}
                      <button
                        type="button"
                        class="danger-btn"
                        aria-label={`Remove vendor ${vendor.org}`}
                        onclick={() => handleRemoveVendor(vendor)}
                      >
                        Remove
                      </button>
                    {/if}
                  </div>
                </div>
                <div class="muted">
                  Storefront: <code>{vendor.storefront}</code> | Room: <code>{vendor.resolvedRoomId || "n/a"}</code>
                </div>
                {#if laneDoc && overlays?.portId}
                  <div class="field-row">
                    <label class="field">
                      <span>Assigned Room</span>
                      <select
                        aria-label={`Vendor ${vendor.org} room`}
                        value={vendor.resolvedRoomId}
                        onchange={(e) =>
                          handleReassignVendorRoom(
                            vendor,
                            (e.currentTarget as HTMLSelectElement).value,
                          )}
                      >
                        {#if !vendor.resolvedRoomId}
                          <option value="">(unlinked)</option>
                        {/if}
                        {#each blueprint.rooms as rm (rm.id)}
                          <option value={rm.id}>D{rm.floorIndex}: {rm.name}</option>
                        {/each}
                      </select>
                    </label>
                    <label class="field">
                      <span>Signatory</span>
                      <select
                        aria-label={`Vendor ${vendor.org} signatory`}
                        value={vendor.signatory.startsWith(`${blueprint.packId}.`)
                          ? vendor.signatory.slice(blueprint.packId.length + 1)
                          : vendor.signatory}
                        onchange={(e) =>
                          handleReassignVendorSignatory(
                            vendor,
                            (e.currentTarget as HTMLSelectElement).value,
                          )}
                      >
                        <option value="">(none)</option>
                        {#each overlays.npcs as npc (`${npc.packId}:${npc.entryId}`)}
                          <option value={npc.entryId}>{npc.name} ({npc.entryId})</option>
                        {/each}
                      </select>
                    </label>
                  </div>
                {/if}
                <div class="muted">
                  Stock: {vendor.stock.length} | Asks: {vendor.asks.length} | Bids: {vendor.bids.length}
                </div>
                {#if selectedVendorIdx === vendor.index}
                  {#each vendor.asks as ask, ai (ask.good)}
                    <div class="list-row">
                      <span>Ask <code>{ask.good}</code></span>
                      <input
                        type="number"
                        min="1"
                        aria-label={`Vendor ${vendor.org} ask ${ask.good}`}
                        value={ask.priceMajor}
                        onchange={(e) =>
                          updateVendorAskPrice(
                            vendor,
                            ai,
                            Math.max(1, Number((e.currentTarget as HTMLInputElement).value) || 1),
                          )}
                      />
                    </div>
                  {/each}
                  {#each vendor.bids as bid, bi (bid.good)}
                    <div class="list-row">
                      <span>Bid <code>{bid.good}</code></span>
                      <input
                        type="number"
                        min="1"
                        aria-label={`Vendor ${vendor.org} bid ${bid.good}`}
                        value={bid.priceMajor}
                        onchange={(e) =>
                          updateVendorBidPrice(
                            vendor,
                            bi,
                            Math.max(1, Number((e.currentTarget as HTMLInputElement).value) || 1),
                          )}
                      />
                    </div>
                  {/each}
                  {#each vendor.stock as stk, si (stk.good)}
                    <div class="list-row">
                      <span>Stock <code>{stk.good}</code> (G{stk.grade})</span>
                      <input
                        type="number"
                        min="0"
                        aria-label={`Vendor ${vendor.org} stock ${stk.good}`}
                        value={stk.qty}
                        onchange={(e) =>
                          updateVendorStockQty(
                            vendor,
                            si,
                            Math.max(0, Number((e.currentTarget as HTMLInputElement).value) || 0),
                          )}
                      />
                    </div>
                  {/each}
                  {#if laneDoc}
                    <div class="inline-add">
                      <input
                        type="text"
                        placeholder="Add ask good"
                        aria-label={`New ask good for ${vendor.org}`}
                        bind:value={newAskGood}
                      />
                      <input
                        type="number"
                        min="1"
                        aria-label={`New ask price for ${vendor.org}`}
                        bind:value={newAskPrice}
                      />
                      <button type="button" onclick={() => addVendorAskQuote(vendor)}>+ Ask</button>
                    </div>
                  {/if}
                {/if}
              </div>
            {/each}

            {#if overlays?.portId && laneDoc}
              <h4>Add Storefront Vendor</h4>
              <div class="field-row">
                <label class="field">
                  <span>Org ID</span>
                  <input
                    type="text"
                    placeholder={overlays.portOrgs[0]?.id ?? "freeport_exchange"}
                    bind:value={newVendorOrg}
                  />
                </label>
                <label class="field">
                  <span>Signatory NPC</span>
                  <select bind:value={newVendorSignatory}>
                    <option value="">(auto)</option>
                    {#each overlays.npcs as npc (`${npc.packId}:${npc.entryId}`)}
                      <option value={npc.entryId}>{npc.name} ({npc.entryId})</option>
                    {/each}
                  </select>
                </label>
              </div>
              <div class="field-row">
                <label class="field">
                  <span>Initial Good</span>
                  <input type="text" bind:value={newVendorGood} />
                </label>
                <label class="field">
                  <span>Ask (cr)</span>
                  <input type="number" min="1" bind:value={newVendorAskPrice} />
                </label>
                <label class="field">
                  <span>Stock Qty</span>
                  <input type="number" min="0" bind:value={newVendorStockQty} />
                </label>
              </div>
              <button type="button" class="primary-btn" onclick={() => handleSaveVendor(null)}>
                Add Storefront to Selected Room
              </button>
            {:else if lane.state === "loading"}
              <p class="muted">Loading {lane.repoPath}…</p>
            {:else if lane.state === "failed"}
              <p class="muted" role="alert">
                Could not load {lane.repoPath}: {lane.error} Vendor edits stay off until it loads.
                <button type="button" class="mini-btn" onclick={() => retryCompanion("lane")}>Retry Lane Pack</button>
              </p>
            {:else}
              <p class="muted">Load {lane.repoPath} over live RPC to edit port vendors.</p>
            {/if}
          </div>
        {/if}
      </div>
    </div>
  </div>
{/if}

<style>
  .station-studio {
    display: flex;
    flex-direction: column;
    gap: 8px;
  }
  .toolbar {
    display: flex;
    flex-wrap: wrap;
    justify-content: space-between;
    gap: 8px;
    padding: 6px 8px;
    background: rgba(15, 23, 42, 0.72);
    border: 1px solid rgba(148, 163, 184, 0.22);
    border-radius: 6px;
  }
  .deck-tabs,
  .tool-controls,
  .inline-add,
  .quick-actions,
  .nudge-bar,
  .row-btns {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 6px;
  }
  .deck-btn,
  .tool-controls button,
  .insp-tabs button {
    background: rgba(30, 41, 59, 0.9);
    color: #e2e8f0;
    border: 1px solid rgba(148, 163, 184, 0.3);
    border-radius: 4px;
    padding: 4px 8px;
    font-size: 12px;
    cursor: pointer;
  }
  .deck-btn.active,
  .tool-controls button.active,
  .insp-tabs button.active {
    background: rgba(14, 165, 233, 0.28);
    border-color: #38bdf8;
    color: #f8fafc;
  }
  .diag-strip {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 6px;
    padding: 6px 8px;
    background: rgba(120, 53, 15, 0.35);
    border: 1px solid rgba(245, 158, 11, 0.45);
    border-radius: 6px;
    font-size: 12px;
  }
  .diag-pill {
    background: rgba(245, 158, 11, 0.2);
    border: 1px solid rgba(245, 158, 11, 0.5);
    color: #fde68a;
    border-radius: 4px;
    padding: 2px 6px;
    font-size: 11px;
    cursor: pointer;
  }
  .diag-pill.err {
    background: rgba(244, 63, 94, 0.25);
    border-color: rgba(244, 63, 94, 0.6);
    color: #fecdd3;
  }
  .workspace-split {
    display: grid;
    grid-template-columns: minmax(340px, 1.4fr) minmax(300px, 1fr);
    gap: 10px;
    align-items: start;
  }
  .canvas-pane {
    display: flex;
    flex-direction: column;
    gap: 6px;
    background: #0b1220;
    border: 1px solid rgba(56, 189, 248, 0.28);
    border-radius: 6px;
    padding: 8px;
  }
  .blueprint-svg {
    width: 100%;
    height: 430px;
    background: #070d18;
    border-radius: 4px;
    user-select: none;
    touch-action: none;
  }
  .room-group {
    cursor: grab;
  }
  .room-title {
    fill: #f8fafc;
    font-size: 3px;
    font-weight: 600;
    pointer-events: none;
  }
  .room-sub {
    fill: #94a3b8;
    font-size: 2.2px;
    pointer-events: none;
  }
  .badge-txt {
    fill: #0f172a;
    font-size: 2.1px;
    font-weight: 700;
    pointer-events: none;
  }
  .resize-handle {
    cursor: nwse-resize;
  }
  .legend-bar {
    display: flex;
    flex-wrap: wrap;
    gap: 10px;
    font-size: 11px;
    color: #cbd5e1;
  }
  .swatch {
    display: inline-block;
    width: 10px;
    height: 10px;
    border-radius: 2px;
    margin-right: 4px;
    vertical-align: middle;
  }
  .swatch.dock {
    background: #2dd4bf;
  }
  .swatch.shop {
    background: #f59e0b;
  }
  .swatch.staff {
    background: #fb7185;
  }
  .swatch.room {
    background: #38bdf8;
  }
  .category-pill {
    font-size: 11px;
    font-weight: 600;
    padding: 2px 7px;
    border-radius: 4px;
    background: rgba(56, 189, 248, 0.16);
    border: 1px solid rgba(56, 189, 248, 0.45);
    color: #7dd3fc;
  }
  .category-pill.relay {
    background: rgba(167, 139, 250, 0.18);
    border-color: rgba(167, 139, 250, 0.55);
    color: #c4b5fd;
  }
  .category-pill.surface {
    background: rgba(251, 191, 36, 0.16);
    border-color: rgba(251, 191, 36, 0.45);
    color: #fde68a;
  }
  .cross-pack-pill {
    font-size: 11px;
    font-weight: 600;
    padding: 2px 7px;
    border-radius: 4px;
    background: rgba(45, 212, 191, 0.14);
    border: 1px solid rgba(45, 212, 191, 0.45);
    color: #5eead4;
  }
  .inspector-pane {
    display: flex;
    flex-direction: column;
    gap: 8px;
    background: rgba(15, 23, 42, 0.72);
    border: 1px solid rgba(148, 163, 184, 0.22);
    border-radius: 6px;
    padding: 8px;
    max-height: 480px;
    overflow-y: auto;
  }
  .insp-tabs {
    display: flex;
    gap: 6px;
  }
  .insp-section {
    display: flex;
    flex-direction: column;
    gap: 6px;
    border-top: 1px solid rgba(148, 163, 184, 0.16);
    padding-top: 6px;
  }
  .sec-head {
    display: flex;
    justify-content: space-between;
    align-items: center;
    gap: 6px;
  }
  .field {
    display: flex;
    flex-direction: column;
    gap: 2px;
    font-size: 12px;
    flex: 1;
  }
  .field-row {
    display: flex;
    gap: 6px;
  }
  .field input,
  .field select,
  .field textarea,
  .inline-add input {
    background: #0f172a;
    color: #f8fafc;
    border: 1px solid rgba(148, 163, 184, 0.3);
    border-radius: 4px;
    padding: 4px 6px;
    font-size: 12px;
  }
  .list-row {
    display: flex;
    justify-content: space-between;
    align-items: center;
    gap: 6px;
    font-size: 12px;
    padding: 3px 5px;
    background: rgba(30, 41, 59, 0.55);
    border-radius: 4px;
  }
  .vendor-card {
    padding: 6px;
    background: rgba(30, 41, 59, 0.6);
    border: 1px solid rgba(148, 163, 184, 0.2);
    border-radius: 5px;
    display: flex;
    flex-direction: column;
    gap: 4px;
    font-size: 12px;
  }
  .vendor-card.selected {
    border-color: #f59e0b;
  }
  .tag-pill {
    display: inline-block;
    background: rgba(245, 158, 11, 0.25);
    color: #fde68a;
    border-radius: 3px;
    padding: 1px 5px;
    font-size: 11px;
    margin-left: 4px;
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
  .zoom-readout {
    font-size: 12px;
    color: #cbd5e1;
    min-width: 38px;
    text-align: center;
  }
  .empty-state {
    padding: 16px;
    color: #94a3b8;
    font-size: 13px;
  }
  .connect-exit-bar {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 8px;
    padding: 6px 8px;
    background: rgba(6, 78, 59, 0.32);
    border: 1px solid rgba(52, 211, 153, 0.55);
    border-radius: 6px;
    font-size: 12px;
    color: #d1fae5;
  }
  .connect-badge {
    font-size: 12px;
    color: #a7f3d0;
  }
  .walkability-bar {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 8px;
    padding: 5px 8px;
    background: rgba(15, 23, 42, 0.85);
    border: 1px solid rgba(56, 189, 248, 0.25);
    border-radius: 5px;
    font-size: 11.5px;
  }
  .walk-score {
    padding: 2px 7px;
    border-radius: 999px;
    background: rgba(16, 185, 129, 0.2);
    color: #6ee7b7;
    font-weight: 600;
  }
  .walk-score.warn {
    background: rgba(245, 158, 11, 0.22);
    color: #fde68a;
  }
  .walk-toggle,
  .walk-pick {
    display: inline-flex;
    align-items: center;
    gap: 4px;
    color: #cbd5e1;
  }
  .walk-pick select {
    background: #0f172a;
    color: #f8fafc;
    border: 1px solid rgba(148, 163, 184, 0.35);
    border-radius: 4px;
    padding: 1px 4px;
    font-size: 11px;
  }
  .path-readout {
    color: #7dd3fc;
    font-family: ui-monospace, SFMono-Regular, Menlo, monospace;
    font-size: 11px;
  }
  .path-readout.miss,
  .walk-alert {
    color: #fda4af;
    font-weight: 600;
  }
  .walk-fix-btn {
    background: rgba(245, 158, 11, 0.2);
    border: 1px solid rgba(245, 158, 11, 0.5);
    color: #fde68a;
    border-radius: 4px;
    padding: 2px 7px;
    font-size: 11px;
    cursor: pointer;
  }
  .prose-pill-btn {
    background: rgba(16, 185, 129, 0.18);
    border: 1px solid rgba(16, 185, 129, 0.45);
    color: #6ee7b7;
    border-radius: 999px;
    padding: 2px 8px;
    font-size: 11px;
    cursor: pointer;
  }
  .prose-pill-btn.warn {
    background: rgba(248, 81, 73, 0.18);
    border-color: rgba(248, 81, 73, 0.45);
    color: #ffa198;
  }
  .prose-lint-drawer {
    background: rgba(15, 23, 42, 0.92);
    border: 1px solid rgba(148, 163, 184, 0.3);
    border-radius: 6px;
    padding: 7px 9px;
    display: flex;
    flex-direction: column;
    gap: 5px;
    font-size: 11.5px;
  }
  .prose-drawer-head {
    color: #bae6fd;
  }
  .prose-ok {
    color: #6ee7b7;
  }
  .prose-list {
    display: flex;
    flex-direction: column;
    gap: 3px;
  }
  .prose-finding-row {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
    text-align: left;
    background: rgba(255, 255, 255, 0.03);
    border: 1px solid #30363d;
    border-radius: 4px;
    padding: 3px 7px;
    color: #fde68a;
    font: inherit;
    font-size: 11px;
    cursor: pointer;
  }
  .prose-finding-row.err {
    color: #ffa198;
    border-color: rgba(248, 81, 73, 0.38);
  }
  .manifold-card {
    display: flex;
    flex-direction: column;
    gap: 4px;
    padding: 5px;
    background: rgba(255, 255, 255, 0.02);
    border: 1px solid #30363d;
    border-radius: 4px;
  }
  .iso-stack-svg {
    width: 100%;
    max-height: 240px;
    background: #070d18;
    border-radius: 4px;
  }
  .iso-room-poly {
    cursor: pointer;
  }
</style>
