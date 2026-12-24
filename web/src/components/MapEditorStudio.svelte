<script lang="ts">
  // The one editor of arenas and of the ground under them (doc 53, Q-53-24). It opens a ground draft
  // (`ground.draft.v1`), which holds both. With `arenaDoc` it opens an arena's own file, as the Content
  // Studio does: the ground then comes from the server and cannot be changed, because that file has none.
  import { onMount, untrack } from 'svelte';
  import type { GameApp } from '../lib/game.svelte';
  import type { JsonValue } from '../lib/proto';
  import type { CatalogData } from '../lib/content/store';
  import type { StagedWorkspaceFile } from '../lib/content/workspace-pr';
  import { holdSquareOverlapsEntryZone, MAX_KEY_SPOTS } from '../lib/content/arena-studio';
  import { auditArenaRoutes } from '../lib/content/arena-route-audit';
  import {
    arenaFileOf,
    arenaGroundId,
    arenaPartsOf,
    flatMapOf,
    layGround,
    readArena,
    takeArenaEdit,
    writeArena
  } from '../lib/content/arena-map';
  import ArenaPanel from './ArenaPanel.svelte';
  import { pixelModule } from '../lib/pixel/local';
  import {
    FEED_COCKPIT,
    FEED_MAP,
    KIND_COCKPIT,
    KIND_ISO25D,
    KIND_OVERHEAD,
    type PixelModule
  } from '../lib/pixel/wasm';
  import {
    BIOME_OPTIONS,
    TERRAIN_PALETTE,
    GENERATOR_PRESETS,
    SHIPPED_ARENA_IDS,
    BASE_ROOM_PRESETS,
    DEFAULT_SLIDER_MIN_ELEV_CM,
    DEFAULT_SLIDER_MAX_ELEV_CM,
    DEFAULT_HULL_SIZE_CM,
    createEditorMap,
    cloneEditorMap,
    EditorUndoStack,
    paintTerrainBrush,
    paintTerrainLine,
    floodFillTerrain,
    applySculptBrush,
    exportGroundDraftJson,
    importGroundDraftJson,
    editorToPictureFeeds,
    computePassabilityOverlay,
    computeViewshed,
    checkEditorMap,
    routeEditorMap,
    relaxEditorSlopes,
    despeckleEditorMap,
    autoMusterTanks,
    defaultTanksForZones,
    moveTankSlot,
    getHoldObjective,
    stampRoomOnGrid,
    updateEditorRoom,
    removeEditorRoom,
    inferEntranceSide,
    generatePresetMap,
    markStudioEdited,
    type BiomeName,
    type BrushShape,
    type DriveName,
    type EditorCameraPin,
    type EditorEntranceSide,
    type EditorMapState,
    type EditorRoomRole,
    type EditorTool,
    type GeneratorPresetName,
    type GroundCheckReport,
    type GroundDraftJson,
    type SculptMode,
    type StudioOverlayMode,
    type TerrainClassCode
  } from '../lib/map-editor';

  interface Props {
    app?: GameApp;
    game?: GameApp;
    /** The arena's file that is open, or nothing for a ground draft. */
    arenaDoc?: JsonValue | null;
    onArenaChange?: (nextDoc: JsonValue) => void;
    catalog?: CatalogData | null;
    stagedFiles?: readonly StagedWorkspaceFile[];
  }

  let { app, game, arenaDoc = null, onArenaChange, catalog = null, stagedFiles = [] }: Props = $props();
  const controller = $derived(app ?? game);
  const fileOpen = $derived(arenaDoc !== null);
  const groundId = $derived(arenaDoc === null ? '' : arenaGroundId(arenaDoc));

  let gridSize = $state<64 | 128 | 256 | 512>(64);
  let editorState = $state<EditorMapState>(createEditorMap(64, 64, 'temperate', 3));
  let undoStack = new EditorUndoStack(40);
  let canUndo = $state(false);
  let canRedo = $state(false);

  // Server Draft Selector & Procedural Generator State
  let serverDraftId = $state('proving_ground');
  let selectedPreset = $state<GeneratorPresetName>('mars_canyon');
  let presetSeed = $state(2350);

  // 2D Canvas Zoom & Pan State
  let canvasZoom = $state(1);
  let canvasPan = $state<[number, number]>([0.5, 0.5]);
  let isPanning = $state(false);
  let panStartClient = $state<[number, number] | null>(null);
  let panStartNorm = $state<[number, number]>([0.5, 0.5]);

  // Active Tool & Brush State. A ground tool changes the ground, which an arena's file does not hold.
  const TOOLS: readonly { id: EditorTool; label: string; ground?: true; title?: string }[] = [
    { id: 'paint', label: 'Paint', ground: true },
    { id: 'line', label: 'Line', ground: true },
    { id: 'fill', label: 'Fill', ground: true },
    { id: 'sculpt', label: 'Sculpt', ground: true },
    { id: 'spot', label: 'Key Spot' },
    {
      id: 'room',
      label: 'Hangar / Room',
      ground: true,
      title: 'Drag a rectangle on the canvas to stamp a MUSH Room or Base Hangar'
    },
    { id: 'waypoint', label: 'Waypoints' },
    { id: 'tanks', label: 'Tanks' },
    { id: 'camera_pin', label: '3D Pin' },
    { id: 'pan', label: 'Pan' },
    { id: 'zone_red', label: 'Red Zone' },
    { id: 'zone_blue', label: 'Blue Zone' }
  ];
  let activeTool = $state<EditorTool>(untrack(() => arenaDoc) === null ? 'paint' : 'pan');
  let selectedClass = $state<TerrainClassCode>(2);
  let sculptMode = $state<SculptMode>('raise');
  let brushShape = $state<BrushShape>('circle');
  let brushRadius = $state(3);
  let brushStrengthCm = $state(120);
  let brushTargetElevCm = $state(0);
  let brushFalloff = $state(0.5);
  let relaxToPassable = $state(false);

  // Overlays & Viewshed
  let showContours = $state(true);
  let showGridLines = $state(true);
  let overlayMode = $state<StudioOverlayMode>('none');
  let overlayDrive = $state<DriveName>('tracked');
  let viewshedSizeCm = $state(DEFAULT_HULL_SIZE_CM);
  let highlightedCells = $state<number[]>([]);
  let lastRepairNotice = $state<string | null>(null);

  // Camera Pin for Live 3D / 2.5D / Overhead Preview
  let previewPin = $state<EditorCameraPin>({ x: 16, y: 32, headingDeg: 90 });
  let previewSubMode = $state<'3d' | '25d' | 'overhead' | 'split'>('split');

  // Canvas Interaction State
  let gridCanvas = $state<HTMLCanvasElement | null>(null);
  let previewFpCanvas = $state<HTMLCanvasElement | null>(null);
  let preview25dCanvas = $state<HTMLCanvasElement | null>(null);
  let previewOverheadCanvas = $state<HTMLCanvasElement | null>(null);

  let isDragging = $state(false);
  let dragStartCell = $state<[number, number] | null>(null);
  let hoverCell = $state<[number, number] | null>(null);
  let selectedWaypointIdx = $state<number | null>(null);
  let draggingWaypointIdx = $state<number | null>(null);
  let selectedTankIdx = $state<number>(0);
  let draggingTankIdx = $state<number | null>(null);
  let roomToolRole = $state<EditorRoomRole>('hangar');
  let roomToolSide = $state<EditorEntranceSide>('south');
  let selectedRoomIdx = $state<number>(0);
  let statusNotice = $state<string | null>(null);

  // WASM Engine for Live Preview
  let engine = $state<PixelModule | null>(null);
  let renderTick = $state(0);
  let matchRev = 1;
  let lastLoadedDraftFrame: Record<string, unknown> | null = null;

  /** Whether the map shows the ground that the open arena stands on, and why not. */
  let groundHere = $state(false);
  let groundNote = $state('');
  const builtFromDraft = $derived(fileOpen && SHIPPED_ARENA_IDS.some((a) => a.id === editorState.id));
  /** Whether a test holds that draft to what its generator writes, so that no edit of it can be merged. */
  const draftIsGenerated = $derived(GENERATOR_PRESETS.some((p) => p.id === editorState.id));

  // As text, so that a stroke that leaves the arena alone does not judge the arena anew.
  const draftArena = $derived.by(() => {
    void renderTick;
    return fileOpen ? '' : JSON.stringify(arenaFileOf(editorState));
  });
  const arenaFile = $derived<JsonValue>(arenaDoc ?? (JSON.parse(draftArena || 'null') as JsonValue));
  const roads = $derived(auditArenaRoutes(arenaFile)?.objectives[0] ?? null);

  /** Take an edit of the arena panel, which works on the arena's file. */
  function editArena(next: JsonValue): void {
    if (fileOpen) {
      onArenaChange?.(next);
      return;
    }
    pushSnapshot();
    takeArenaEdit(editorState, next);
    refreshPreview();
  }

  let shownFile = '';
  let shownArena = '';

  /** Show the open file. The map is made anew for another file, and keeps its ground for a new text. */
  function showArenaFile(doc: JsonValue): void {
    const flat = flatMapOf(doc);
    if (!flat) return;
    const file = JSON.stringify([flat.id, groundId, flat.width, flat.height, flat.cellCm, flat.originM]);
    if (file === shownFile) {
      readArena(editorState, doc);
    } else {
      shownFile = file;
      editorState = flat;
      previewPin = { x: Math.floor(flat.width / 2), y: Math.floor(flat.height / 2), headingDeg: 90 };
      groundHere = false;
      groundNote = controller?.requestGroundDraft?.(groundId)
        ? `Asked the server for the ground ${groundId}. The map is flat until it is here.`
        : `Not connected, so the server was not asked for the ground ${groundId}. The map is flat. Open the file again later.`;
      takeGround(controller?.groundDraftFrame ?? null);
    }
    shownArena = JSON.stringify(arenaPartsOf(editorState));
    refreshPreview();
  }

  /** Lay the server's draft under the open arena, if it is the draft of its ground. */
  function takeGround(frame: Record<string, unknown> | null): void {
    if (!frame || frame.id !== groundId) return;
    if (typeof frame.error === 'string') {
      groundNote = `The server cannot give the ground ${groundId}, so the map is flat: ${frame.error}`;
      return;
    }
    try {
      groundHere = layGround(editorState, frame as unknown as GroundDraftJson);
      groundNote = groundHere ? '' : `The ground ${groundId} has another window than this arena, so the map is flat.`;
    } catch (err) {
      groundNote = `The ground ${groundId} could not be read: ${(err as Error).message}`;
    }
  }

  $effect(() => {
    const doc = arenaDoc;
    if (doc !== null) untrack(() => showArenaFile(doc));
  });

  /** Give the open file what a tool of the map did to the arena. A tool calls it once for each stroke. */
  function saveArena(): void {
    const before = arenaDoc;
    const parts = JSON.stringify(arenaPartsOf(editorState));
    if (before === null || parts === shownArena) return;
    shownArena = parts;
    onArenaChange?.(writeArena(before, editorState));
    // An edit that was refused must not stay on the map.
    if (arenaDoc === before) showArenaFile(before);
  }

  let checkReport = $derived.by<GroundCheckReport>(() => {
    void renderTick;
    return untrack(() => checkEditorMap(editorState));
  });

  function syncUndoFlags() {
    canUndo = undoStack.canUndo;
    canRedo = undoStack.canRedo;
  }

  function pushSnapshot() {
    undoStack.push(editorState);
    syncUndoFlags();
  }

  function handleUndo() {
    const prev = undoStack.undo(editorState);
    if (prev) {
      editorState = prev;
      highlightedCells = [];
      syncUndoFlags();
      refreshPreview();
    }
  }

  function handleRedo() {
    const next = undoStack.redo(editorState);
    if (next) {
      editorState = next;
      highlightedCells = [];
      syncUndoFlags();
      refreshPreview();
    }
  }

  function handleNewMap(size: 64 | 128 | 256 | 512, biome: BiomeName) {
    pushSnapshot();
    gridSize = size;
    const defaultClass: TerrainClassCode =
      biome === 'mars' ? 8 : biome === 'lunar' ? 17 : biome === 'ice' ? 16 : 3;
    editorState = createEditorMap(size, size, biome, defaultClass);
    highlightedCells = [];
    canvasZoom = 1;
    canvasPan = [0.5, 0.5];
    previewPin = {
      x: Math.floor(size * 0.2),
      y: Math.floor(size * 0.5),
      headingDeg: 90
    };
    refreshPreview();
  }

  function handleBiomeChange(biome: BiomeName) {
    pushSnapshot();
    editorState.biome = biome;
    markStudioEdited(editorState);
    refreshPreview();
  }

  function handleLoadServerDraft() {
    const targetId = serverDraftId || editorState.id || 'proving_ground';
    statusNotice = `Requesting draft "${targetId}" from server...`;
    controller?.requestGroundDraft?.(targetId);
  }

  function handleGeneratePreset() {
    pushSnapshot();
    const effectiveSeed = selectedPreset === 'proving_ground' ? 2350 : presetSeed;
    editorState = generatePresetMap(selectedPreset, effectiveSeed);
    gridSize = 256;
    canvasZoom = 1;
    canvasPan = [0.5, 0.5];
    highlightedCells = [];
    const firstSpot = editorState.keySpots[0];
    previewPin = firstSpot
      ? { x: firstSpot.x, y: firstSpot.y, headingDeg: 90 }
      : { x: 128, y: 128, headingDeg: 90 };
    lastRepairNotice = `Generated preset "${editorState.id}" (seed ${effectiveSeed})`;
    statusNotice = `Generated 256×256 preset "${editorState.label}" (seed ${effectiveSeed})`;
    refreshPreview();
  }

  function handleRandomizeSeed() {
    presetSeed = Math.floor(1000 + Math.random() * 8999);
    if (selectedPreset === 'proving_ground') {
      selectedPreset = 'mars_canyon';
    }
    handleGeneratePreset();
  }

  function handleZoomIn() {
    canvasZoom = Math.min(8, canvasZoom + 1);
  }

  function handleZoomOut() {
    canvasZoom = Math.max(1, canvasZoom - 1);
    if (canvasZoom === 1) {
      canvasPan = [0.5, 0.5];
    }
  }

  function handleZoomReset() {
    canvasZoom = 1;
    canvasPan = [0.5, 0.5];
  }

  function handleCanvasWheel(e: WheelEvent) {
    e.preventDefault();
    if (e.deltaY < 0) {
      handleZoomIn();
    } else if (e.deltaY > 0) {
      handleZoomOut();
    }
  }

  function handleAutoMusterTanks() {
    pushSnapshot();
    // The muster levels the cells round each tank, and an arena's file holds no ground.
    const tanks = fileOpen
      ? defaultTanksForZones(editorState.width, editorState.height, editorState.entryZones, editorState.classes)
      : autoMusterTanks(editorState);
    editorState.tanks = tanks;
    lastRepairNotice = `Mustered ${tanks.length} tanks in Red & Blue entry zones`;
    refreshPreview();
    saveArena();
  }

  function lookFrom(x: number, y: number, headingDeg = previewPin.headingDeg) {
    previewPin = { x, y, headingDeg };
    refreshPreview();
  }

  function handleStampQuickBaseHangar() {
    pushSnapshot();
    const w = editorState.width;
    const h = editorState.height;
    const redZone = editorState.entryZones.find((z) => z.team === 'red');
    const zx1 = redZone ? Math.max(redZone.x0, redZone.x1) : 15;
    const x0 = Math.min(w - 14, zx1 + 2);
    const x1 = Math.min(w - 4, x0 + 10);
    const midY = Math.floor(h * 0.38);
    const y0 = Math.max(4, midY - 4);
    const y1 = Math.min(h - 4, y0 + 8);
    const preset = BASE_ROOM_PRESETS[0]!;
    const stamped = stampRoomOnGrid(editorState, {
      x0,
      y0,
      x1,
      y1,
      role: 'hangar',
      side: 'south',
      id: `red_hangar_${editorState.rooms.length + 1}`,
      name: `Red Base Hangar ${editorState.rooms.length + 1}`,
      short_desc: 'Armored vehicle hangar bay with blast doors opening onto the tactical field.',
      connects_to: {
        pack: preset.pack,
        room: preset.room,
        pack_version: preset.pack_version,
        exit_name: preset.exit_name,
        back_name: preset.back_name
      }
    });
    if (stamped) {
      selectedRoomIdx = editorState.rooms.length - 1;
      lastRepairNotice = `Stamped "${stamped.name}" (${stamped.id}) linked to ${preset.pack}:${preset.room}`;
      refreshPreview();
    } else {
      statusNotice = 'Could not stamp quick hangar (footprint overlaps an existing room)';
    }
  }

  function handleUpdateSelectedRoom(patch: Parameters<typeof updateEditorRoom>[2]) {
    if (!editorState.rooms[selectedRoomIdx]) return;
    pushSnapshot();
    if (updateEditorRoom(editorState, selectedRoomIdx, patch)) {
      refreshPreview();
    }
  }

  function handleApplyBasePreset(presetIdx: number) {
    const preset = BASE_ROOM_PRESETS[presetIdx];
    if (!preset || !editorState.rooms[selectedRoomIdx]) return;
    handleUpdateSelectedRoom({
      connects_to: {
        pack: preset.pack,
        room: preset.room,
        pack_version: preset.pack_version,
        exit_name: preset.exit_name,
        back_name: preset.back_name
      }
    });
  }

  function handleDeleteSelectedRoom() {
    const rm = editorState.rooms[selectedRoomIdx];
    if (!rm) return;
    pushSnapshot();
    if (removeEditorRoom(editorState, selectedRoomIdx, true)) {
      selectedRoomIdx = Math.max(0, Math.min(selectedRoomIdx, editorState.rooms.length - 1));
      lastRepairNotice = `Removed room "${rm.name}" (${rm.id})`;
      refreshPreview();
    }
  }

  function handleStageToServer(apply = true) {
    const payload = exportGroundDraftJson(editorState);
    const json = JSON.stringify(payload);
    const sent = controller?.stageGroundDraft?.(json, apply) ?? false;
    statusNotice = sent
      ? `Staged "${editorState.id || 'custom_arena'}" (${json.length} B) to server (${apply ? '@ground/stage/apply' : '@ground/stage'})`
      : `Unable to stage "${editorState.id || 'custom_arena'}" — no active server connection`;
  }

  $effect(() => {
    const frame = controller?.groundDraftFrame ?? null;
    if (!frame || frame === lastLoadedDraftFrame) return;
    lastLoadedDraftFrame = frame;
    if (untrack(() => fileOpen)) {
      untrack(() => {
        takeGround(frame);
        refreshPreview();
      });
      return;
    }
    untrack(() => {
      if (typeof frame.error === 'string') {
        statusNotice = `Server draft error: ${frame.error}`;
        return;
      }
      try {
        const imported = importGroundDraftJson(frame as unknown as GroundDraftJson);
        pushSnapshot();
        editorState = imported;
        if (
          imported.width === 64 ||
          imported.width === 128 ||
          imported.width === 256 ||
          imported.width === 512
        ) {
          gridSize = imported.width;
        }
        highlightedCells = [];
        const firstSpot = imported.keySpots[0];
        previewPin = firstSpot
          ? { x: firstSpot.x, y: firstSpot.y, headingDeg: 90 }
          : { x: Math.floor(imported.width / 2), y: Math.floor(imported.height / 2), headingDeg: 90 };
        statusNotice = `Loaded server draft "${imported.id}" (${imported.width}x${imported.height})`;
        refreshPreview();
      } catch (err) {
        statusNotice = `Failed to load server draft: ${(err as Error).message}`;
      }
    });
  });

  function handleRelaxSlopes() {
    pushSnapshot();
    const changed = relaxEditorSlopes(editorState, 45);
    highlightedCells = changed;
    lastRepairNotice = `Relaxed ${changed.length} steep cell${changed.length === 1 ? '' : 's'}`;
    refreshPreview();
  }

  function handleDespeckle() {
    pushSnapshot();
    const changed = despeckleEditorMap(editorState, 3);
    highlightedCells = changed;
    lastRepairNotice = `Despeckled ${changed.length} cell${changed.length === 1 ? '' : 's'}`;
    refreshPreview();
  }

  function handleAutoRoute() {
    pushSnapshot();
    const graph = routeEditorMap(editorState);
    lastRepairNotice = `Routed ${graph.nodes.length} nodes, ${graph.edges.length} edges`;
    refreshPreview();
    saveArena();
  }

  function cellFromPointerEvent(e: MouseEvent): [number, number] | null {
    if (!gridCanvas) return null;
    const rect = gridCanvas.getBoundingClientRect();
    if (rect.width <= 0 || rect.height <= 0) return null;
    const screenU = (e.clientX - rect.left) / rect.width;
    const screenV = (e.clientY - rect.top) / rect.height;
    const u = (screenU + canvasPan[0] * (canvasZoom - 1)) / canvasZoom;
    const v = 1 - (screenV + canvasPan[1] * (canvasZoom - 1)) / canvasZoom; // South-up: y=0 at bottom
    const x = Math.max(0, Math.min(editorState.width - 1, Math.floor(u * editorState.width)));
    const y = Math.max(0, Math.min(editorState.height - 1, Math.floor(v * editorState.height)));
    return [x, y];
  }

  function applyToolAt(x: number, y: number, isStart: boolean, shiftKey = false) {
    if (activeTool === 'paint') {
      if (isStart) pushSnapshot();
      if (paintTerrainBrush(editorState, x, y, brushRadius, brushShape, selectedClass)) {
        highlightedCells = [];
        refreshPreview();
      }
    } else if (activeTool === 'sculpt') {
      if (isStart) pushSnapshot();
      if (
        applySculptBrush(editorState, x, y, {
          mode: sculptMode,
          shape: brushShape,
          radius: brushRadius,
          strengthCm: brushStrengthCm,
          targetElevCm: brushTargetElevCm,
          falloff: brushFalloff,
          relaxToPassable
        })
      ) {
        highlightedCells = [];
        refreshPreview();
      }
    } else if (activeTool === 'fill' && isStart) {
      pushSnapshot();
      if (floodFillTerrain(editorState, x, y, selectedClass) > 0) {
        highlightedCells = [];
        refreshPreview();
      }
    } else if (activeTool === 'camera_pin') {
      if (isStart) {
        previewPin = { ...previewPin, x, y };
      } else {
        const dx = x - previewPin.x;
        const dy = y - previewPin.y;
        if (dx !== 0 || dy !== 0) {
          const deg = Math.round(((Math.atan2(dx, dy) * 180) / Math.PI + 360) % 360);
          previewPin = { ...previewPin, headingDeg: deg };
        }
      }
      refreshPreview();
    } else if (activeTool === 'spot' && isStart) {
      const existingIdx = editorState.keySpots.findIndex(
        (s) => Math.abs(s.x - x) <= 1 && Math.abs(s.y - y) <= 1
      );
      const existing = editorState.keySpots[existingIdx];
      if (existing && editorState.modes.some((m) => m.spot === existing.name)) {
        statusNotice = `${existing.name} is the spot to hold. Give the hold objective another spot first.`;
      } else if (existing) {
        pushSnapshot();
        editorState.keySpots.splice(existingIdx, 1);
        markStudioEdited(editorState);
      } else if (editorState.keySpots.length < MAX_KEY_SPOTS) {
        pushSnapshot();
        const taken = new Set(editorState.keySpots.map((s) => s.name.toLowerCase()));
        let n = 0;
        while (taken.has(`point ${String.fromCharCode(97 + n)}`)) n++;
        editorState.keySpots.push({ name: `Point ${String.fromCharCode(65 + n)}`, x, y });
        markStudioEdited(editorState);
      }
      refreshPreview();
    } else if (activeTool === 'tanks') {
      if (isStart) {
        const hitIdx = editorState.tanks.findIndex(
          (t) => Math.abs(t.x - x) <= 2 && Math.abs(t.y - y) <= 2
        );
        pushSnapshot();
        if (hitIdx >= 0) {
          selectedTankIdx = hitIdx;
          draggingTankIdx = hitIdx;
        } else {
          draggingTankIdx = selectedTankIdx;
          if (moveTankSlot(editorState, selectedTankIdx, x, y)) {
            refreshPreview();
          }
        }
      } else if (draggingTankIdx !== null) {
        if (moveTankSlot(editorState, draggingTankIdx, x, y)) {
          refreshPreview();
        }
      }
    } else if (activeTool === 'waypoint') {
      if (isStart) {
        const hitIdx = editorState.waypoints.nodes.findIndex(
          (n) => Math.abs(n.x - x) <= 2 && Math.abs(n.y - y) <= 2
        );
        if (hitIdx >= 0) {
          if (shiftKey && selectedWaypointIdx !== null && selectedWaypointIdx !== hitIdx) {
            const nodeA = editorState.waypoints.nodes[selectedWaypointIdx];
            const nodeB = editorState.waypoints.nodes[hitIdx];
            if (nodeA && nodeB) {
              pushSnapshot();
              const a = nodeA.id;
              const b = nodeB.id;
              const existingEdgeIdx = editorState.waypoints.edges.findIndex(
                ([e0, e1]) => (e0 === a && e1 === b) || (e0 === b && e1 === a)
              );
              if (existingEdgeIdx >= 0) {
                editorState.waypoints.edges.splice(existingEdgeIdx, 1);
              } else if (editorState.waypoints.edges.length < 1024) {
                editorState.waypoints.edges.push([a, b]);
              }
              markStudioEdited(editorState);
              selectedWaypointIdx = hitIdx;
              refreshPreview();
            }
          } else {
            pushSnapshot();
            selectedWaypointIdx = hitIdx;
            draggingWaypointIdx = hitIdx;
          }
        } else if (editorState.waypoints.nodes.length < 256) {
          pushSnapshot();
          let seq = editorState.waypoints.nodes.length;
          let id = `wp_${String(seq).padStart(3, '0')}`;
          while (editorState.waypoints.nodes.some((n) => n.id === id)) {
            seq++;
            id = `wp_${String(seq).padStart(3, '0')}`;
          }
          editorState.waypoints.nodes.push({ id, x, y });
          const newIdx = editorState.waypoints.nodes.length - 1;
          if (shiftKey && selectedWaypointIdx !== null) {
            const prevNode = editorState.waypoints.nodes[selectedWaypointIdx];
            if (prevNode) {
              editorState.waypoints.edges.push([prevNode.id, id]);
            }
          }
          markStudioEdited(editorState);
          selectedWaypointIdx = newIdx;
          draggingWaypointIdx = newIdx;
          refreshPreview();
        }
      } else if (draggingWaypointIdx !== null) {
        const node = editorState.waypoints.nodes[draggingWaypointIdx];
        if (node && (node.x !== x || node.y !== y)) {
          node.x = x;
          node.y = y;
          markStudioEdited(editorState);
          refreshPreview();
        }
      }
    }
  }

  function onCanvasPointerDown(e: MouseEvent) {
    if (e.button === 1 || (e.button === 0 && (activeTool === 'pan' || e.altKey))) {
      isPanning = true;
      panStartClient = [e.clientX, e.clientY];
      panStartNorm = [canvasPan[0], canvasPan[1]];
      return;
    }
    if (e.button !== 0) return;
    const cell = cellFromPointerEvent(e);
    if (!cell) return;
    isDragging = true;
    dragStartCell = cell;
    hoverCell = cell;
    if (
      activeTool === 'line' ||
      activeTool === 'zone_red' ||
      activeTool === 'zone_blue' ||
      activeTool === 'room'
    ) {
      if (activeTool === 'room') {
        const hitRoomIdx = editorState.rooms.findIndex(
          (r) => cell[0] >= r.x0 && cell[0] <= r.x1 && cell[1] >= r.y0 && cell[1] <= r.y1
        );
        if (hitRoomIdx >= 0) {
          selectedRoomIdx = hitRoomIdx;
        }
      }
      pushSnapshot();
    } else {
      applyToolAt(cell[0], cell[1], true, e.shiftKey);
    }
  }

  function onCanvasPointerMove(e: MouseEvent) {
    if (isPanning && panStartClient && gridCanvas && canvasZoom > 1) {
      const rect = gridCanvas.getBoundingClientRect();
      if (rect.width > 0 && rect.height > 0) {
        const du = (e.clientX - panStartClient[0]) / (rect.width * (canvasZoom - 1));
        const dv = (e.clientY - panStartClient[1]) / (rect.height * (canvasZoom - 1));
        canvasPan = [
          Math.max(0, Math.min(1, panStartNorm[0] - du)),
          Math.max(0, Math.min(1, panStartNorm[1] - dv))
        ];
      }
      return;
    }
    const cell = cellFromPointerEvent(e);
    hoverCell = cell;
    if (!isDragging || !cell) return;
    if (
      activeTool === 'paint' ||
      activeTool === 'sculpt' ||
      activeTool === 'camera_pin' ||
      activeTool === 'waypoint' ||
      activeTool === 'tanks'
    ) {
      applyToolAt(cell[0], cell[1], false, e.shiftKey);
    }
  }

  function onCanvasPointerUp(e: MouseEvent) {
    if (isPanning) {
      isPanning = false;
      panStartClient = null;
      return;
    }
    if (!isDragging) return;
    const cell = cellFromPointerEvent(e) ?? hoverCell;
    if (cell && dragStartCell) {
      if (activeTool === 'line') {
        paintTerrainLine(
          editorState,
          dragStartCell[0],
          dragStartCell[1],
          cell[0],
          cell[1],
          brushRadius,
          brushShape,
          selectedClass
        );
        refreshPreview();
      } else if (activeTool === 'zone_red' || activeTool === 'zone_blue') {
        const team = activeTool === 'zone_red' ? 'red' : 'blue';
        const x0 = Math.min(dragStartCell[0], cell[0]);
        const x1 = Math.max(dragStartCell[0], cell[0]);
        const y0 = Math.min(dragStartCell[1], cell[1]);
        const y1 = Math.max(dragStartCell[1], cell[1]);
        const idx = editorState.entryZones.findIndex((z) => z.team === team);
        const zone = { team: team as 'red' | 'blue', x0, y0, x1, y1 };
        if (idx >= 0) {
          editorState.entryZones[idx] = zone;
        } else {
          editorState.entryZones.push(zone);
        }
        markStudioEdited(editorState);
        refreshPreview();
      } else if (activeTool === 'room') {
        let x0 = Math.min(dragStartCell[0], cell[0]);
        let x1 = Math.max(dragStartCell[0], cell[0]);
        let y0 = Math.min(dragStartCell[1], cell[1]);
        let y1 = Math.max(dragStartCell[1], cell[1]);
        // Single-click stamps a default 8×6 hangar/building centered on the click cell
        if (x1 - x0 < 2 && y1 - y0 < 2) {
          x0 = Math.max(0, cell[0] - 4);
          x1 = Math.min(editorState.width - 1, x0 + 8);
          y0 = Math.max(0, cell[1] - 3);
          y1 = Math.min(editorState.height - 1, y0 + 6);
        }
        const preset = roomToolRole === 'hangar' ? BASE_ROOM_PRESETS[0] : undefined;
        const stamped = stampRoomOnGrid(editorState, {
          x0,
          y0,
          x1,
          y1,
          role: roomToolRole,
          side: roomToolSide,
          ...(preset
            ? {
                connects_to: {
                  pack: preset.pack,
                  room: preset.room,
                  pack_version: preset.pack_version,
                  exit_name: preset.exit_name,
                  back_name: preset.back_name
                }
              }
            : {})
        });
        if (stamped) {
          selectedRoomIdx = editorState.rooms.length - 1;
          lastRepairNotice = `Stamped ${stamped.role} "${stamped.name}" (${stamped.x0},${stamped.y0})..(${stamped.x1},${stamped.y1})`;
          refreshPreview();
        }
      }
    }
    isDragging = false;
    dragStartCell = null;
    draggingWaypointIdx = null;
    draggingTankIdx = null;
    saveArena();
  }

  function refreshPreview() {
    renderTick += 1;
    if (!engine) return;
    const feeds = editorToPictureFeeds(editorState, previewPin);
    (feeds.arenaMap as Record<string, unknown>).match = -matchRev;
    matchRev += 1;
    engine.feed(FEED_MAP, JSON.stringify(feeds.arenaMap));
    engine.feed(FEED_COCKPIT, JSON.stringify(feeds.arenaCockpit));
  }

  function draw2DGridCanvas() {
    if (!gridCanvas) return;
    const ctx = gridCanvas.getContext('2d');
    if (!ctx) return;

    const w = editorState.width;
    const h = editorState.height;
    const classes = editorState.classes;
    const elevCm = editorState.elevCm;
    const cw = gridCanvas.width;
    const ch = gridCanvas.height;
    const cellW = cw / w;
    const cellH = ch / h;

    ctx.fillStyle = '#0d1016';
    ctx.fillRect(0, 0, cw, ch);

    if (canvasZoom > 1) {
      ctx.save?.();
      const tx = -canvasPan[0] * cw * (canvasZoom - 1);
      const ty = -canvasPan[1] * ch * (canvasZoom - 1);
      ctx.translate?.(tx, ty);
      ctx.scale?.(canvasZoom, canvasZoom);
    }

    const swatchByCode = new Map<number, string>();
    for (const s of TERRAIN_PALETTE) {
      swatchByCode.set(s.code, s.color);
    }

    const passability =
      overlayMode === 'passability'
        ? computePassabilityOverlay(editorState, overlayDrive)
        : null;
    const viewshed =
      overlayMode === 'viewshed'
        ? computeViewshed(editorState, previewPin.x, previewPin.y, viewshedSizeCm)
        : null;

    // 1. Draw cells with elevation hillshading + active overlay
    for (let y = 0; y < h; y++) {
      const py = ch - (y + 1) * cellH;
      for (let x = 0; x < w; x++) {
        const px = x * cellW;
        const idx = y * w + x;
        const code = classes[idx] ?? 2;
        const baseHex = swatchByCode.get(code) ?? '#4a6b3b';
        const elev = elevCm[idx] ?? 0;
        const eastElev = x + 1 < w ? (elevCm[y * w + (x + 1)] ?? elev) : elev;
        const northElev = y + 1 < h ? (elevCm[(y + 1) * w + x] ?? elev) : elev;
        const slopeShade = ((eastElev - elev) + (northElev - elev)) / 900;

        ctx.fillStyle = baseHex;
        ctx.fillRect(px, py, Math.ceil(cellW), Math.ceil(cellH));

        if (elev !== 0 || slopeShade !== 0) {
          const lum = Math.max(-0.35, Math.min(0.35, elev / 8000 + slopeShade * 0.25));
          if (lum > 0) {
            ctx.fillStyle = `rgba(255, 248, 220, ${lum.toFixed(2)})`;
            ctx.fillRect(px, py, Math.ceil(cellW), Math.ceil(cellH));
          } else if (lum < 0) {
            ctx.fillStyle = `rgba(8, 12, 20, ${(-lum).toFixed(2)})`;
            ctx.fillRect(px, py, Math.ceil(cellW), Math.ceil(cellH));
          }
        }

        if (passability) {
          const stateCode = passability[idx];
          if (stateCode === 0) {
            ctx.fillStyle = 'rgba(180, 28, 28, 0.62)';
          } else if (stateCode === 2) {
            ctx.fillStyle = 'rgba(245, 158, 11, 0.72)';
          } else {
            ctx.fillStyle = 'rgba(34, 197, 94, 0.22)';
          }
          ctx.fillRect(px, py, Math.ceil(cellW), Math.ceil(cellH));
        } else if (viewshed) {
          const vs = viewshed[idx];
          if (vs === 0) {
            ctx.fillStyle = 'rgba(10, 12, 18, 0.68)';
          } else if (vs === 2) {
            ctx.fillStyle = 'rgba(245, 158, 11, 0.58)';
          } else if (vs === 3) {
            ctx.fillStyle = 'rgba(56, 189, 248, 0.45)';
          } else {
            ctx.fillStyle = 'rgba(74, 222, 128, 0.28)';
          }
          ctx.fillRect(px, py, Math.ceil(cellW), Math.ceil(cellH));
        }
      }
    }

    // 2. Contour lines every 500 cm (5 m)
    if (showContours) {
      ctx.strokeStyle = 'rgba(255, 230, 160, 0.32)';
      ctx.lineWidth = 1;
      ctx.beginPath();
      for (let y = 0; y < h - 1; y++) {
        const py = ch - (y + 1) * cellH;
        for (let x = 0; x < w - 1; x++) {
          const px = x * cellW;
          const b0 = Math.floor((elevCm[y * w + x] ?? 0) / 500);
          const bE = Math.floor((elevCm[y * w + (x + 1)] ?? 0) / 500);
          const bN = Math.floor((elevCm[(y + 1) * w + x] ?? 0) / 500);
          if (b0 !== bE) {
            ctx.moveTo(px + cellW, py);
            ctx.lineTo(px + cellW, py + cellH);
          }
          if (b0 !== bN) {
            ctx.moveTo(px, py);
            ctx.lineTo(px + cellW, py);
          }
        }
      }
      ctx.stroke();
    }

    // 3. Highlighted cells from Relax Slopes / Despeckle
    if (highlightedCells.length > 0) {
      ctx.fillStyle = 'rgba(250, 204, 21, 0.48)';
      for (const idx of highlightedCells) {
        const x = idx % w;
        const y = (idx - x) / w;
        const px = x * cellW;
        const py = ch - (y + 1) * cellH;
        ctx.fillRect(px, py, Math.max(2, Math.ceil(cellW)), Math.max(2, Math.ceil(cellH)));
      }
    }

    // 4. Grid lines
    if (showGridLines && cellW * canvasZoom >= 4) {
      ctx.strokeStyle = 'rgba(255, 255, 255, 0.06)';
      ctx.lineWidth = 1 / canvasZoom;
      ctx.beginPath();
      for (let x = 0; x <= w; x += 8) {
        ctx.moveTo(x * cellW, 0);
        ctx.lineTo(x * cellW, ch);
      }
      for (let y = 0; y <= h; y += 8) {
        ctx.moveTo(0, y * cellH);
        ctx.lineTo(cw, y * cellH);
      }
      ctx.stroke();
    }

    // 5. Entry Zones (Red & Blue)
    for (const z of editorState.entryZones) {
      const x0 = Math.min(z.x0, z.x1);
      const x1 = Math.max(z.x0, z.x1);
      const y0 = Math.min(z.y0, z.y1);
      const y1 = Math.max(z.y0, z.y1);
      const rx = x0 * cellW;
      const ry = ch - (y1 + 1) * cellH;
      const rw = (x1 - x0 + 1) * cellW;
      const rh = (y1 - y0 + 1) * cellH;

      ctx.fillStyle = z.team === 'red' ? 'rgba(220, 60, 60, 0.20)' : 'rgba(60, 140, 240, 0.20)';
      ctx.strokeStyle = z.team === 'red' ? '#ef4444' : '#3b82f6';
      ctx.lineWidth = 2 / canvasZoom;
      ctx.fillRect(rx, ry, rw, rh);
      ctx.strokeRect(rx, ry, rw, rh);
    }

    // 5b. Hold Objective (the square round its key spot; red where it reaches an entry zone)
    const holdMode = getHoldObjective(editorState);
    if (holdMode) {
      const holdSpot = editorState.keySpots.find((s) => s.name === holdMode.spot);
      if (holdSpot) {
        const r = Math.max(1, holdMode.radius_cells);
        const x0 = Math.max(0, holdSpot.x - r);
        const x1 = Math.min(w - 1, holdSpot.x + r);
        const y0 = Math.max(0, holdSpot.y - r);
        const y1 = Math.min(h - 1, holdSpot.y + r);
        const overlaps =
          holdSquareOverlapsEntryZone(holdSpot.x, holdSpot.y, r, w, h, editorState.entryZones) !== null;
        ctx.fillStyle = overlaps ? 'rgba(239, 68, 68, 0.22)' : 'rgba(250, 204, 21, 0.14)';
        ctx.strokeStyle = overlaps ? '#f87171' : '#facc15';
        ctx.lineWidth = 2 / canvasZoom;
        const box = [
          x0 * cellW,
          ch - (y1 + 1) * cellH,
          (x1 - x0 + 1) * cellW,
          (y1 - y0 + 1) * cellH
        ] as const;
        ctx.fillRect(...box);
        ctx.setLineDash([5 / canvasZoom, 3 / canvasZoom]);
        ctx.strokeRect(...box);
        ctx.setLineDash([]);
      }
    }

    // 6. Waypoint Graph (Edges & Nodes)
    if (editorState.waypoints.nodes.length > 0) {
      const nodeById = new Map<string, { x: number; y: number }>();
      for (const n of editorState.waypoints.nodes) {
        nodeById.set(n.id, n);
      }
      ctx.strokeStyle = 'rgba(56, 189, 248, 0.78)';
      ctx.lineWidth = 1.5 / canvasZoom;
      ctx.setLineDash([4 / canvasZoom, 3 / canvasZoom]);
      ctx.beginPath();
      for (const [aId, bId] of editorState.waypoints.edges) {
        const a = nodeById.get(aId);
        const b = nodeById.get(bId);
        if (!a || !b) continue;
        ctx.moveTo((a.x + 0.5) * cellW, ch - (a.y + 0.5) * cellH);
        ctx.lineTo((b.x + 0.5) * cellW, ch - (b.y + 0.5) * cellH);
      }
      ctx.stroke();
      ctx.setLineDash([]);

      // Each side's shortest way by road to the first objective.
      for (const [ids, color] of [
        [roads?.redPathNodeIds ?? [], '#f87171'],
        [roads?.bluePathNodeIds ?? [], '#60a5fa']
      ] as const) {
        ctx.strokeStyle = color;
        ctx.lineWidth = 2.6 / canvasZoom;
        ctx.beginPath();
        ids.forEach((id, i) => {
          const n = nodeById.get(id);
          if (!n) return;
          const nx = (n.x + 0.5) * cellW;
          const ny = ch - (n.y + 0.5) * cellH;
          if (i === 0) ctx.moveTo(nx, ny);
          else ctx.lineTo(nx, ny);
        });
        ctx.stroke();
      }

      editorState.waypoints.nodes.forEach((n, idx) => {
        const nx = (n.x + 0.5) * cellW;
        const ny = ch - (n.y + 0.5) * cellH;
        ctx.fillStyle = idx === selectedWaypointIdx ? '#facc15' : '#38bdf8';
        ctx.strokeStyle = '#0f172a';
        ctx.lineWidth = 1.5 / canvasZoom;
        ctx.beginPath();
        ctx.arc(nx, ny, 4.5 / canvasZoom, 0, Math.PI * 2);
        ctx.fill();
        ctx.stroke();
      });
    }

    // 6b. MUSH Rooms & Base Hangars (Footprints, Door/Ramp Bays & Labels)
    editorState.rooms.forEach((rm, idx) => {
      const rx0 = Math.min(rm.x0, rm.x1);
      const rx1 = Math.max(rm.x0, rm.x1);
      const ry0 = Math.min(rm.y0, rm.y1);
      const ry1 = Math.max(rm.y0, rm.y1);
      const rx = rx0 * cellW;
      const ry = ch - (ry1 + 1) * cellH;
      const rw = (rx1 - rx0 + 1) * cellW;
      const rh = (ry1 - ry0 + 1) * cellH;
      const isSelected = idx === selectedRoomIdx;
      const isDock = rm.role === 'hangar' || rm.role === 'pad';

      ctx.fillStyle = isDock ? 'rgba(16, 185, 129, 0.22)' : 'rgba(168, 85, 247, 0.20)';
      ctx.strokeStyle = isSelected ? '#facc15' : isDock ? '#10b981' : '#a855f7';
      ctx.lineWidth = (isSelected ? 2.4 : 1.6) / canvasZoom;
      ctx.fillRect(rx, ry, rw, rh);
      ctx.strokeRect(rx, ry, rw, rh);

      // Doorway / hangar bay marker
      const [dx, dy] = rm.door;
      const dpx = (dx + 0.5) * cellW;
      const dpy = ch - (dy + 0.5) * cellH;
      ctx.fillStyle = '#f59e0b';
      ctx.strokeStyle = '#000';
      ctx.lineWidth = 1.4 / canvasZoom;
      ctx.beginPath();
      ctx.arc(dpx, dpy, 4.5 / canvasZoom, 0, Math.PI * 2);
      ctx.fill();
      ctx.stroke();

      // Label inside footprint
      const cx = rx + rw / 2;
      const cy = ry + rh / 2;
      const tag =
        rm.role === 'hangar'
          ? 'HGR'
          : rm.role === 'pad'
            ? 'PAD'
            : rm.role === 'bunker'
              ? 'BNK'
              : 'BLD';
      ctx.fillStyle = '#f8fafc';
      ctx.font = `bold ${Math.max(6, Math.round(9 / canvasZoom))}px monospace`;
      ctx.textAlign = 'center';
      ctx.textBaseline = 'middle';
      ctx.fillText(`[${tag}] ${rm.name}`, cx, cy);
    });

    // 7. Key Spots
    editorState.keySpots.forEach((spot, idx) => {
      const sx = (spot.x + 0.5) * cellW;
      const sy = ch - (spot.y + 0.5) * cellH;
      const letter = String.fromCharCode(65 + idx);
      ctx.fillStyle = '#facc15';
      ctx.strokeStyle = '#000';
      ctx.lineWidth = 2 / canvasZoom;
      ctx.beginPath();
      ctx.arc(sx, sy, 8 / canvasZoom, 0, Math.PI * 2);
      ctx.fill();
      ctx.stroke();
      ctx.fillStyle = '#000';
      ctx.font = `bold ${Math.round(10 / canvasZoom)}px monospace`;
      ctx.textAlign = 'center';
      ctx.textBaseline = 'middle';
      ctx.fillText(letter, sx, sy);
    });

    // 7b. Tank Roster Slots (R1..R6, B1..B6)
    editorState.tanks.forEach((tank, idx) => {
      const tx = (tank.x + 0.5) * cellW;
      const ty = ch - (tank.y + 0.5) * cellH;
      const isSelected = activeTool === 'tanks' && idx === selectedTankIdx;
      const hdgRad = ((tank.heading_mdeg / 1000 - 90) * Math.PI) / 180;
      const r = 6 / canvasZoom;
      const tickLen = 11 / canvasZoom;

      ctx.strokeStyle = isSelected ? '#facc15' : '#fff';
      ctx.lineWidth = 1.5 / canvasZoom;
      ctx.beginPath();
      ctx.moveTo(tx, ty);
      ctx.lineTo(tx + Math.cos(hdgRad) * tickLen, ty + Math.sin(hdgRad) * tickLen);
      ctx.stroke();

      ctx.fillStyle = tank.team === 'red' ? '#dc2626' : '#2563eb';
      ctx.strokeStyle = isSelected ? '#facc15' : '#0f172a';
      ctx.lineWidth = (isSelected ? 2.2 : 1.4) / canvasZoom;
      ctx.beginPath();
      ctx.arc(tx, ty, r, 0, Math.PI * 2);
      ctx.fill();
      ctx.stroke();

      const slotNum = tank.id.split('_')[1] ?? String((idx % 6) + 1);
      const callsign = `${tank.team === 'red' ? 'R' : 'B'}${slotNum}`;
      ctx.fillStyle = '#fff';
      ctx.font = `bold ${Math.max(5, Math.round(7 / canvasZoom))}px monospace`;
      ctx.textAlign = 'center';
      ctx.textBaseline = 'middle';
      ctx.fillText(callsign, tx, ty);
    });

    // 8. Camera Pin + FOV Wedge
    const camX = (previewPin.x + 0.5) * cellW;
    const camY = ch - (previewPin.y + 0.5) * cellH;
    const rad = ((previewPin.headingDeg - 90) * Math.PI) / 180;
    const fovHalf = (30 * Math.PI) / 180;
    const rayLen = 42 / canvasZoom;

    ctx.fillStyle = 'rgba(56, 189, 248, 0.22)';
    ctx.strokeStyle = '#38bdf8';
    ctx.lineWidth = 1.5 / canvasZoom;
    ctx.beginPath();
    ctx.moveTo(camX, camY);
    ctx.lineTo(camX + Math.cos(rad - fovHalf) * rayLen, camY + Math.sin(rad - fovHalf) * rayLen);
    ctx.lineTo(camX + Math.cos(rad + fovHalf) * rayLen, camY + Math.sin(rad + fovHalf) * rayLen);
    ctx.closePath();
    ctx.fill();
    ctx.stroke();

    ctx.fillStyle = '#38bdf8';
    ctx.beginPath();
    ctx.arc(camX, camY, 5 / canvasZoom, 0, Math.PI * 2);
    ctx.fill();

    // 9. Hover Brush Outline & Drag-Box Preview
    if (isDragging && dragStartCell && hoverCell && (activeTool === 'room' || activeTool === 'zone_red' || activeTool === 'zone_blue')) {
      const x0 = Math.min(dragStartCell[0], hoverCell[0]);
      const x1 = Math.max(dragStartCell[0], hoverCell[0]);
      const y0 = Math.min(dragStartCell[1], hoverCell[1]);
      const y1 = Math.max(dragStartCell[1], hoverCell[1]);
      const bx = x0 * cellW;
      const by = ch - (y1 + 1) * cellH;
      const bw = (x1 - x0 + 1) * cellW;
      const bh = (y1 - y0 + 1) * cellH;
      ctx.fillStyle =
        activeTool === 'room'
          ? 'rgba(16, 185, 129, 0.25)'
          : activeTool === 'zone_red'
            ? 'rgba(239, 68, 68, 0.25)'
            : 'rgba(59, 130, 246, 0.25)';
      ctx.strokeStyle =
        activeTool === 'room' ? '#10b981' : activeTool === 'zone_red' ? '#ef4444' : '#3b82f6';
      ctx.lineWidth = 2 / canvasZoom;
      ctx.fillRect(bx, by, bw, bh);
      ctx.strokeRect(bx, by, bw, bh);
    } else if (hoverCell) {
      const [hx, hy] = hoverCell;
      const r = activeTool === 'paint' || activeTool === 'sculpt' || activeTool === 'line' ? brushRadius : 0;
      ctx.strokeStyle = 'rgba(255, 255, 255, 0.85)';
      ctx.lineWidth = 1.5 / canvasZoom;
      if (brushShape === 'circle' && r > 0) {
        ctx.beginPath();
        ctx.arc((hx + 0.5) * cellW, ch - (hy + 0.5) * cellH, (r + 0.5) * cellW, 0, Math.PI * 2);
        ctx.stroke();
      } else {
        const bx = (hx - r) * cellW;
        const by = ch - (hy + r + 1) * cellH;
        const bw = (r * 2 + 1) * cellW;
        const bh = (r * 2 + 1) * cellH;
        ctx.strokeRect(bx, by, bw, bh);
      }
    }

    if (canvasZoom > 1) {
      ctx.restore?.();
    }
  }

  function renderWasmToCanvas(canvas: HTMLCanvasElement | null, kind: 'cockpit' | 'iso25d' | 'overhead') {
    if (!engine || !canvas) return;
    const w = canvas.width;
    const h = canvas.height;
    if (w <= 0 || h <= 0) return;
    const wasmKind =
      kind === 'overhead' ? KIND_OVERHEAD : kind === 'iso25d' ? KIND_ISO25D : KIND_COCKPIT;
    const drawn = engine.render(w, h, { offsetMdeg: 0, zoomPermille: 1000 }, wasmKind);
    if (!drawn) return;
    const ctx = canvas.getContext('2d');
    if (!ctx) return;
    ctx.putImageData(engine.image(), 0, 0);
  }

  $effect(() => {
    void renderTick;
    void hoverCell;
    void showContours;
    void showGridLines;
    void brushRadius;
    void brushShape;
    void activeTool;
    void overlayMode;
    void overlayDrive;
    void viewshedSizeCm;
    void highlightedCells;
    void canvasZoom;
    void canvasPan;
    void selectedTankIdx;
    void selectedRoomIdx;
    void isDragging;
    void roads;
    untrack(() => draw2DGridCanvas());
  });

  $effect(() => {
    void renderTick;
    void previewSubMode;
    if (!engine) return;
    if (previewSubMode === '3d' || previewSubMode === 'split') {
      renderWasmToCanvas(previewFpCanvas, 'cockpit');
    }
    if (previewSubMode === '25d' || previewSubMode === 'split') {
      renderWasmToCanvas(preview25dCanvas, 'iso25d');
    }
    if (previewSubMode === 'overhead' || previewSubMode === 'split') {
      renderWasmToCanvas(previewOverheadCanvas, 'overhead');
    }
  });

  function handleExportDraftJson() {
    // The arena came from its file, so the draft is not what its generator or extractor wrote.
    if (fileOpen) markStudioEdited(editorState);
    const payload = exportGroundDraftJson(editorState);
    const blob = new Blob([JSON.stringify(payload, null, 2)], { type: 'application/json' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = `${editorState.id || 'custom_arena'}.draft.json`;
    a.click();
    URL.revokeObjectURL(url);
    statusNotice = `Exported ${editorState.id || 'custom_arena'}.draft.json (ground.draft.v1)`;
  }

  function handleImportDraftJson(e: Event) {
    const input = e.target as HTMLInputElement;
    const file = input.files?.[0];
    if (!file) return;
    const reader = new FileReader();
    reader.onload = () => {
      try {
        const parsed = JSON.parse(String(reader.result)) as GroundDraftJson;
        pushSnapshot();
        editorState = importGroundDraftJson(parsed);
        if (
          editorState.width === 64 ||
          editorState.width === 128 ||
          editorState.width === 256 ||
          editorState.width === 512
        ) {
          gridSize = editorState.width;
        }
        highlightedCells = [];
        statusNotice = `Imported ${file.name} (${editorState.width}x${editorState.height})`;
        refreshPreview();
      } catch (err) {
        statusNotice = `Import failed: ${(err as Error).message}`;
      }
    };
    reader.readAsText(file);
  }

  onMount(() => {
    let cancelled = false;
    pixelModule()
      .then((loaded) => {
        if (cancelled) return;
        engine = loaded;
        refreshPreview();
      })
      .catch(() => {
        // Fallback: 2D canvas editor still works if WASM fails to load
      });
    return () => {
      cancelled = true;
    };
  });
</script>

<div class="studio-shell" data-testid="map-editor-studio">
  <!-- Top Toolbar -->
  <header class="studio-header">
    <div class="studio-brand">
      <span class="studio-badge">{fileOpen ? 'Arena file' : 'GROUND.DRAFT.V1'}</span>
      <input
        class="studio-title-input"
        type="text"
        bind:value={editorState.label}
        oninput={saveArena}
        aria-label="Arena label"
      />
      <input
        class="studio-id-input"
        type="text"
        bind:value={editorState.id}
        aria-label="Arena ID"
        title={fileOpen ? 'The id is part of the file and cannot be changed here' : 'Arena ID'}
        readonly={fileOpen}
      />
    </div>

    <div class="studio-controls">
      {#if fileOpen}
        <button
          type="button"
          class="btn"
          disabled={!groundHere}
          onclick={handleExportDraftJson}
          title="The ground of this arena and the arena on it, as one draft"
        >
          Export Draft
        </button>
      {:else}
        <label class="ctrl-item">
          <span>Biome</span>
          <select
            value={editorState.biome}
            onchange={(e) => handleBiomeChange((e.currentTarget as HTMLSelectElement).value as BiomeName)}
          >
            {#each BIOME_OPTIONS as b (b)}
              <option value={b}>{b.toUpperCase()}</option>
            {/each}
          </select>
        </label>

        <label class="ctrl-item">
          <span>Grid</span>
          <select
            aria-label="Grid size"
            value={gridSize}
            onchange={(e) =>
              handleNewMap(
                Number((e.currentTarget as HTMLSelectElement).value) as 64 | 128 | 256 | 512,
                editorState.biome
              )}
          >
            <option value={64}>64×64 (640m)</option>
            <option value={128}>128×128 (1.28km)</option>
            <option value={256}>256×256 (2.56km)</option>
            <option value={512}>512×512 (5.12km)</option>
          </select>
        </label>

        <label class="ctrl-item">
          <span>Server Arena</span>
          <select
            aria-label="Server arena draft"
            bind:value={serverDraftId}
            onchange={() => {
              editorState.id = serverDraftId;
            }}
          >
            {#each SHIPPED_ARENA_IDS as arena (arena.id)}
              <option value={arena.id}>{arena.label}</option>
            {/each}
          </select>
        </label>

        <button type="button" class="btn" disabled={!canUndo} onclick={handleUndo} title="Undo">
          Undo
        </button>
        <button type="button" class="btn" disabled={!canRedo} onclick={handleRedo} title="Redo">
          Redo
        </button>

        <button type="button" class="btn" onclick={handleLoadServerDraft} title="Load draft from server">
          Load Server Draft
        </button>
        <button
          type="button"
          class="btn btn-primary"
          onclick={() => handleStageToServer(true)}
          title="Sign, stage, and apply this draft to the live server (@ground/stage/apply)"
        >
          Stage to Server
        </button>

        <button type="button" class="btn" onclick={handleExportDraftJson}>
          Export Draft
        </button>
        <label class="btn file-btn">
          Import Draft
          <input type="file" accept=".json" onchange={handleImportDraftJson} hidden />
        </label>
      {/if}
    </div>
    {#if groundNote || builtFromDraft}
      <p class="file-note" role="status" data-testid="arena-file-note">
        {groundNote}
        {#if builtFromDraft && draftIsGenerated}
          In the repository a generator writes this file and its ground: <code>crates/tacsim/src/ground.rs</code>.
          A pull request must change it there, because the tests refuse an edit of the files alone. Publish
          tries an edit in the running world.
        {:else if builtFromDraft}
          The repository builds this file from <code>ground/{editorState.id}.draft.json</code>, so a pull
          request needs that draft with the same edit: Export Draft writes it.
        {/if}
      </p>
    {/if}
  </header>

  <div class="studio-body">
    <!-- Left Dock: Tools, Brushes, Overlays & Terrain Swatches -->
    <aside class="studio-dock-left">
      <section class="dock-section">
        <h3>Tools</h3>
        <div class="tool-grid">
          {#each TOOLS.filter((tool) => !fileOpen || !tool.ground) as tool (tool.id)}
            <button
              type="button"
              class="tool-btn"
              class:active={activeTool === tool.id}
              title={tool.title}
              onclick={() => (activeTool = tool.id)}
            >
              {tool.label}
            </button>
          {/each}
        </div>
      </section>

      {#if !fileOpen}
        <section class="dock-section" data-testid="procedural-generator-panel">
          <h3>Procedural Generator</h3>
          <div class="brush-row">
            <span>Biome Preset</span>
            <select aria-label="Generator preset" bind:value={selectedPreset}>
              {#each GENERATOR_PRESETS as preset (preset.id)}
                <option value={preset.id}>{preset.label}</option>
              {/each}
            </select>
          </div>
          <div class="seed-row">
            <label class="seed-label">
              <span>Seed</span>
              <input
                type="number"
                aria-label="Generator seed"
                bind:value={presetSeed}
                disabled={selectedPreset === 'proving_ground'}
              />
            </label>
            <button
              type="button"
              class="btn"
              onclick={handleRandomizeSeed}
              title="Pick a random seed and generate"
            >
              Randomize
            </button>
            <button
              type="button"
              class="btn btn-primary"
              onclick={handleGeneratePreset}
              title="Generate 256×256 preset map"
            >
              Generate Preset
            </button>
          </div>
        </section>

        <section class="dock-section">
          <h3>Brush Settings</h3>
          <div class="brush-row">
            <span>Shape</span>
            <div class="pill-group">
              <button
                type="button"
                class="pill"
                class:active={brushShape === 'circle'}
                onclick={() => (brushShape = 'circle')}
              >
                Circle
              </button>
              <button
                type="button"
                class="pill"
                class:active={brushShape === 'square'}
                onclick={() => (brushShape = 'square')}
              >
                Square
              </button>
            </div>
          </div>
          <label class="slider-row">
            <span>Radius: {brushRadius} cells</span>
            <input type="range" min="0" max="16" step="1" bind:value={brushRadius} />
          </label>

          {#if activeTool === 'room'}
            <div class="brush-row">
              <span>Stamp Role</span>
              <select aria-label="Stamp room role" bind:value={roomToolRole}>
                <option value="hangar">Hangar Bay (Sheltered Dock + Base Link)</option>
                <option value="pad">Landing Pad (Outdoor Dock)</option>
                <option value="building">Building (Sheltered Room)</option>
                <option value="bunker">Bunker (Fortified Room)</option>
              </select>
            </div>
            <div class="brush-row">
              <span>Entrance Side</span>
              <select aria-label="Stamp room entrance side" bind:value={roomToolSide}>
                <option value="south">South (Y0)</option>
                <option value="north">North (Y1)</option>
                <option value="east">East (X1)</option>
                <option value="west">West (X0)</option>
              </select>
            </div>
          {/if}

          {#if activeTool === 'sculpt'}
            <div class="brush-row">
              <span>Mode</span>
              <select bind:value={sculptMode}>
                <option value="raise">Raise (+)</option>
                <option value="lower">Lower (-)</option>
                <option value="smooth">Smooth</option>
                <option value="flatten">Flatten to Target</option>
              </select>
            </div>
            <label class="slider-row">
              <span>Step: {(brushStrengthCm / 100).toFixed(1)} m</span>
              <input type="range" min="25" max="1000" step="25" bind:value={brushStrengthCm} />
            </label>
            {#if sculptMode === 'flatten'}
              <label class="slider-row">
                <span>Target: {(brushTargetElevCm / 100).toFixed(1)} m</span>
                <input
                  type="range"
                  min={DEFAULT_SLIDER_MIN_ELEV_CM}
                  max={DEFAULT_SLIDER_MAX_ELEV_CM}
                  step="100"
                  bind:value={brushTargetElevCm}
                />
              </label>
            {/if}
            <label class="check-row">
              <input type="checkbox" bind:checked={relaxToPassable} />
              <span>Relax stroke to passable (≤45%)</span>
            </label>
          {/if}
        </section>
      {/if}

      <section class="dock-section">
        <h3>Canvas Overlays & Repair</h3>
        <label class="check-row">
          <input type="checkbox" bind:checked={showContours} />
          <span>Show 5m Contour Lines</span>
        </label>
        <label class="check-row">
          <input type="checkbox" bind:checked={showGridLines} />
          <span>Show Sector Grid</span>
        </label>
        <div class="brush-row">
          <span>Overlay</span>
          <select bind:value={overlayMode}>
            <option value="none">None</option>
            <option value="passability">Passability (§5)</option>
            <option value="viewshed">Viewshed (Camera Pin)</option>
          </select>
        </div>
        {#if overlayMode === 'passability'}
          <div class="brush-row">
            <span>Drive</span>
            <select bind:value={overlayDrive}>
              <option value="tracked">Tracked (≤45%)</option>
              <option value="wheeled">Wheeled (≤25%)</option>
              <option value="legged">Legged (≤70%)</option>
            </select>
          </div>
        {:else if overlayMode === 'viewshed'}
          <label class="slider-row">
            <span>Target Hull: {(viewshedSizeCm / 100).toFixed(1)} m</span>
            <input type="range" min="50" max="600" step="25" bind:value={viewshedSizeCm} />
          </label>
        {/if}

        <div class="repair-btn-row">
          {#if !fileOpen}
            <button
              type="button"
              class="btn"
              onclick={handleRelaxSlopes}
              title="Pull steep orthogonal edges down to ≤45% (roads ≤20%)"
            >
              Relax Slopes
            </button>
            <button
              type="button"
              class="btn"
              onclick={handleDespeckle}
              title="Replace non-built class islands under 3 cells with their majority neighbour"
            >
              Despeckle
            </button>
          {/if}
          <button
            type="button"
            class="btn"
            disabled={fileOpen && !groundHere}
            onclick={handleAutoRoute}
            title="Synthesize patrol waypoints over the tracked cost grid"
          >
            Auto-Route
          </button>
        </div>
        {#if lastRepairNotice}
          <div class="repair-notice">{lastRepairNotice}</div>
        {/if}
      </section>

      {#if !fileOpen}
        <section class="dock-section swatch-section">
          <h3>Terrain Palette</h3>
          <div class="swatch-list">
            {#each TERRAIN_PALETTE as swatch (swatch.code)}
              <button
                type="button"
                class="swatch-item"
                class:active={selectedClass === swatch.code}
                onclick={() => {
                  selectedClass = swatch.code;
                  if (activeTool !== 'paint' && activeTool !== 'line' && activeTool !== 'fill') {
                    activeTool = 'paint';
                  }
                }}
              >
                <span class="swatch-color" style:background={swatch.color}>{swatch.glyph}</span>
                <span class="swatch-label">{swatch.label}</span>
              </button>
            {/each}
          </div>
        </section>
      {/if}
    </aside>

    <!-- Center: Interactive 2D Grid & Elevation Canvas -->
    <main class="studio-canvas-stage">
      <div class="canvas-zoom-bar">
        <span>2D Canvas ({editorState.width}×{editorState.height}, {checkReport.quadrants}Q)</span>
        <div class="zoom-controls">
          <button
            type="button"
            class="btn"
            onclick={handleZoomOut}
            disabled={canvasZoom <= 1}
            aria-label="Zoom out"
          >
            -
          </button>
          <button
            type="button"
            class="btn"
            onclick={handleZoomReset}
            aria-label="Reset zoom"
          >
            {canvasZoom}x
          </button>
          <button
            type="button"
            class="btn"
            onclick={handleZoomIn}
            disabled={canvasZoom >= 8}
            aria-label="Zoom in"
          >
            +
          </button>
        </div>
      </div>
      <div class="canvas-frame">
        <canvas
          bind:this={gridCanvas}
          width={512}
          height={512}
          class="editor-grid-canvas"
          aria-label="map editor canvas"
          onmousedown={onCanvasPointerDown}
          onmousemove={onCanvasPointerMove}
          onmouseup={onCanvasPointerUp}
          onmouseleave={onCanvasPointerUp}
          onwheel={handleCanvasWheel}
        ></canvas>
      </div>
      <footer class="canvas-hud">
        {#if hoverCell}
          {@const idx = hoverCell[1] * editorState.width + hoverCell[0]}
          {@const code = editorState.classes[idx] ?? 2}
          {@const elev = editorState.elevCm[idx] ?? 0}
          {@const swatch = TERRAIN_PALETTE.find((s) => s.code === code)}
          <span>Cell ({hoverCell[0]}, {hoverCell[1]})</span>
          <span>Class: {swatch?.label ?? 'Ground'}</span>
          <span>Elev: {(elev / 100).toFixed(2)} m</span>
        {:else}
          <span>Drag on canvas to {fileOpen ? 'use the tool' : 'paint or sculpt'}; wheel to zoom ({canvasZoom}x); Alt-drag or Pan tool to pan.</span>
        {/if}
        {#if statusNotice}
          <span class="status-notice">{statusNotice}</span>
        {/if}
      </footer>
    </main>

    <!-- Right Dock: Live 3D / 2.5D / Overhead WASM Preview & §5 Check Report -->
    <aside class="studio-dock-right">
      <div class="preview-header">
        <h3>Live Engine Preview</h3>
        <div class="pill-group">
          <button
            type="button"
            class="pill"
            class:active={previewSubMode === 'split'}
            onclick={() => (previewSubMode = 'split')}
          >
            All
          </button>
          <button
            type="button"
            class="pill"
            class:active={previewSubMode === '3d'}
            onclick={() => (previewSubMode = '3d')}
          >
            1st-Person
          </button>
          <button
            type="button"
            class="pill"
            class:active={previewSubMode === '25d'}
            onclick={() => (previewSubMode = '25d')}
          >
            2.5D
          </button>
          <button
            type="button"
            class="pill"
            class:active={previewSubMode === 'overhead'}
            onclick={() => (previewSubMode = 'overhead')}
          >
            Overhead
          </button>
        </div>
      </div>

      <div class="camera-pin-bar">
        <span>Pin ({previewPin.x}, {previewPin.y})</span>
        <label>
          <span>Hdg {previewPin.headingDeg}°</span>
          <input
            type="range"
            min="0"
            max="359"
            step="5"
            value={previewPin.headingDeg}
            oninput={(e) => {
              previewPin = {
                ...previewPin,
                headingDeg: Number((e.currentTarget as HTMLInputElement).value)
              };
              refreshPreview();
            }}
          />
        </label>
      </div>

      <div class="preview-stack" class:single={previewSubMode !== 'split'}>
        {#if previewSubMode === '3d' || previewSubMode === 'split'}
          <div class="preview-card">
            <span class="preview-tag">1ST-PERSON COCKPIT (WASM)</span>
            <canvas
              bind:this={previewFpCanvas}
              width={320}
              height={180}
              aria-label="live 3d preview canvas"
            ></canvas>
          </div>
        {/if}
        {#if previewSubMode === '25d' || previewSubMode === 'split'}
          <div class="preview-card">
            <span class="preview-tag">2.5D ISOMETRIC TACTICAL (WASM)</span>
            <canvas bind:this={preview25dCanvas} width={320} height={180}></canvas>
          </div>
        {/if}
        {#if previewSubMode === 'overhead' || previewSubMode === 'split'}
          <div class="preview-card">
            <span class="preview-tag">OVERHEAD SATELLITE (WASM)</span>
            <canvas bind:this={previewOverheadCanvas} width={320} height={180}></canvas>
          </div>
        {/if}
      </div>

      {#if !fileOpen || groundHere}
        <section class="dock-section check-report-panel" data-testid="ground-check-report">
          <div class="report-title-row">
            <h3>§5 Check Report</h3>
            <span class="verdict-badge" class:pass={checkReport.passed} class:fail={!checkReport.passed}>
              {checkReport.passed ? 'PASS' : 'FAIL'}
            </span>
          </div>
          <div class="report-grid">
            <span>Wire Size</span>
            <span class:bad={checkReport.map_bytes > checkReport.map_max_bytes}>
              {(checkReport.map_bytes / 1024).toFixed(1)} / {(checkReport.map_max_bytes / 1024).toFixed(0)} KiB
            </span>
            <span>Tracked / Legged</span>
            <span class:bad={checkReport.tracked_passable_pct < 90 || checkReport.legged_passable_pct < 95}>
              {checkReport.tracked_passable_pct}% / {checkReport.legged_passable_pct}%
            </span>
            <span>Wheeled Reach</span>
            <span class:bad={!checkReport.key_spots_wheeled_reachable || !checkReport.rooms_wheeled_reachable}>
              {checkReport.wheeled_passable_pct}% (Spots: {checkReport.key_spots_wheeled_reachable ? 'OK' : 'FAIL'}, Rooms: {checkReport.rooms_wheeled_reachable ? 'OK' : 'FAIL'})
            </span>
            <span>Zones Mutual</span>
            <span class:bad={!checkReport.zones_reachable_tracked || !checkReport.zones_reachable_legged}>
              T:{checkReport.zones_reachable_tracked ? 'Y' : 'N'} W:{checkReport.zones_reachable_wheeled ? 'Y' : 'N'} L:{checkReport.zones_reachable_legged ? 'Y' : 'N'}
            </span>
            <span>Max / Road Grade</span>
            <span class:bad={checkReport.max_road_grade_pct > 20}>
              {checkReport.max_grade_pct}% / {checkReport.max_road_grade_pct}% (≤20%)
            </span>
            <span>Muster Step</span>
            <span>{checkReport.max_entry_zone_step_cm} cm</span>
            <span>Waypoints</span>
            <span class:bad={!checkReport.waypoints_reachable}>
              {editorState.waypoints.nodes.length} nodes / {editorState.waypoints.edges.length} edges
            </span>
          </div>
          {#if checkReport.failures.length > 0}
            <ul class="failure-list">
              {#each checkReport.failures as fail (fail)}
                <li>{fail}</li>
              {/each}
            </ul>
          {/if}
        </section>

      {/if}

      <ArenaPanel
        doc={arenaFile}
        {catalog}
        {stagedFiles}
        onChange={editArena}
        selectedSpawn={activeTool === 'tanks' ? selectedTankIdx : -1}
        onSelectSpawn={(idx) => {
          selectedTankIdx = idx;
          activeTool = 'tanks';
        }}
        onMuster={fileOpen && !groundHere ? undefined : handleAutoMusterTanks}
        onLook={lookFrom}
      />

      {#if !fileOpen}
        <section class="dock-section" data-testid="mush-rooms-panel">
          <div class="report-title-row">
            <h3>MUSH Rooms & Hangars ({editorState.rooms.length})</h3>
            <button
              type="button"
              class="btn"
              onclick={handleStampQuickBaseHangar}
              title="Stamp a Red Base Hangar bay linked to Malapert Exchange Freight Apron"
            >
              + Base Hangar
            </button>
          </div>
          {#if editorState.rooms.length > 0}
            <div class="room-chip-list">
              {#each editorState.rooms as rm, idx (rm.id)}
                <button
                  type="button"
                  class="room-chip"
                  class:dock={rm.role === 'hangar' || rm.role === 'pad'}
                  class:active={selectedRoomIdx === idx}
                  onclick={() => {
                    selectedRoomIdx = idx;
                    activeTool = 'room';
                  }}
                  title={`${rm.name} (${rm.id}) [${rm.x0},${rm.y0}..${rm.x1},${rm.y1}]`}
                >
                  <span>[{rm.role.toUpperCase()}] {rm.name}</span>
                  <small>door ({rm.door[0]},{rm.door[1]})</small>
                </button>
              {/each}
            </div>
            {#if editorState.rooms[selectedRoomIdx]}
              {@const selRoom = editorState.rooms[selectedRoomIdx]!}
              {@const selSide = inferEntranceSide(selRoom)}
              <div class="room-inspector">
                <div class="room-row-2col">
                  <label class="brush-row">
                    <span>Room Name</span>
                    <input
                      type="text"
                      aria-label="Room name"
                      value={selRoom.name}
                      oninput={(e) =>
                        handleUpdateSelectedRoom({
                          name: (e.currentTarget as HTMLInputElement).value
                        })}
                    />
                  </label>
                  <label class="brush-row">
                    <span>Room ID (`room.&lt;id&gt;`)</span>
                    <input
                      type="text"
                      aria-label="Room ID"
                      value={selRoom.id}
                      onchange={(e) =>
                        handleUpdateSelectedRoom({
                          id: (e.currentTarget as HTMLInputElement).value
                        })}
                    />
                  </label>
                </div>
                <div class="room-row-2col">
                  <label class="brush-row">
                    <span>Role</span>
                    <select
                      aria-label="Room role"
                      value={selRoom.role}
                      onchange={(e) =>
                        handleUpdateSelectedRoom({
                          role: (e.currentTarget as HTMLSelectElement).value as EditorRoomRole,
                          restamp: true
                        })}
                    >
                      <option value="hangar">Hangar Bay (Dock)</option>
                      <option value="pad">Landing Pad (Dock)</option>
                      <option value="building">Building (Indoor)</option>
                      <option value="bunker">Bunker (Fortified)</option>
                    </select>
                  </label>
                  <label class="brush-row">
                    <span>Entrance Side</span>
                    <select
                      aria-label="Room entrance side"
                      value={selSide}
                      onchange={(e) =>
                        handleUpdateSelectedRoom({
                          side: (e.currentTarget as HTMLSelectElement).value as EditorEntranceSide,
                          restamp: true
                        })}
                    >
                      <option value="south">South ({selRoom.door[0]},{selRoom.y0})</option>
                      <option value="north">North ({selRoom.door[0]},{selRoom.y1})</option>
                      <option value="east">East ({selRoom.x1},{selRoom.door[1]})</option>
                      <option value="west">West ({selRoom.x0},{selRoom.door[1]})</option>
                    </select>
                  </label>
                </div>
                <label class="brush-row">
                  <span>Short Description</span>
                  <input
                    type="text"
                    aria-label="Room short description"
                    placeholder="One-line MUSH room glance description..."
                    value={selRoom.short_desc ?? ''}
                    oninput={(e) =>
                      handleUpdateSelectedRoom({
                        short_desc: (e.currentTarget as HTMLInputElement).value
                      })}
                  />
                </label>

                <div class="room-link-box">
                  <div class="report-title-row">
                    <span>Base / Neighborhood Room Link (`exit.{selRoom.id}_link`)</span>
                  </div>
                  <label class="brush-row">
                    <span>Quick-Pick Base Room Preset</span>
                    <select
                      aria-label="Quick-pick base room preset"
                      value=""
                      onchange={(e) => {
                        const val = (e.currentTarget as HTMLSelectElement).value;
                        if (val !== '') {
                          handleApplyBasePreset(Number(val));
                          (e.currentTarget as HTMLSelectElement).value = '';
                        }
                      }}
                    >
                      <option value="">— Select Base / Neighborhood Room —</option>
                      {#each BASE_ROOM_PRESETS as preset, pIdx (preset.label)}
                        <option value={pIdx}>{preset.label} ({preset.pack}:{preset.room})</option>
                      {/each}
                    </select>
                  </label>
                  <div class="room-row-2col">
                    <label class="brush-row">
                      <span>Target Pack (blank = local map)</span>
                      <input
                        type="text"
                        aria-label="Linked pack ID"
                        placeholder="neighborhood.malapert_exchange"
                        value={selRoom.connects_to?.pack ?? ''}
                        oninput={(e) =>
                          handleUpdateSelectedRoom({
                            connects_to: {
                              pack: (e.currentTarget as HTMLInputElement).value.trim() || undefined,
                              room: selRoom.connects_to?.room ?? 'room.freight_apron',
                              pack_version: selRoom.connects_to?.pack_version ?? 1,
                              exit_name: selRoom.connects_to?.exit_name,
                              back_name: selRoom.connects_to?.back_name
                            }
                          })}
                      />
                    </label>
                    <label class="brush-row">
                      <span>Target Room ID</span>
                      <input
                        type="text"
                        aria-label="Linked room ID"
                        placeholder="room.freight_apron"
                        value={selRoom.connects_to?.room ?? ''}
                        oninput={(e) => {
                          const roomVal = (e.currentTarget as HTMLInputElement).value.trim();
                          if (!roomVal) {
                            handleUpdateSelectedRoom({ connects_to: null });
                          } else {
                            handleUpdateSelectedRoom({
                              connects_to: {
                                pack: selRoom.connects_to?.pack,
                                room: roomVal,
                                pack_version: selRoom.connects_to?.pack_version ?? 1,
                                exit_name: selRoom.connects_to?.exit_name,
                                back_name: selRoom.connects_to?.back_name
                              }
                            });
                          }
                        }}
                      />
                    </label>
                  </div>
                  <div class="room-row-2col">
                    <label class="brush-row">
                      <span>Exit Name (to Base/Room)</span>
                      <input
                        type="text"
                        aria-label="Exit name to linked room"
                        placeholder="Base Concourse;concourse;base"
                        value={selRoom.connects_to?.exit_name ?? ''}
                        oninput={(e) =>
                          handleUpdateSelectedRoom({
                            connects_to: {
                              pack: selRoom.connects_to?.pack,
                              room: selRoom.connects_to?.room ?? 'room.freight_apron',
                              pack_version: selRoom.connects_to?.pack_version ?? 1,
                              exit_name: (e.currentTarget as HTMLInputElement).value,
                              back_name: selRoom.connects_to?.back_name
                            }
                          })}
                      />
                    </label>
                    <label class="brush-row">
                      <span>Return Exit Name (to Hangar)</span>
                      <input
                        type="text"
                        aria-label="Return exit name"
                        placeholder="Hangar Bay;hangar;field"
                        value={selRoom.connects_to?.back_name ?? ''}
                        oninput={(e) =>
                          handleUpdateSelectedRoom({
                            connects_to: {
                              pack: selRoom.connects_to?.pack,
                              room: selRoom.connects_to?.room ?? 'room.freight_apron',
                              pack_version: selRoom.connects_to?.pack_version ?? 1,
                              exit_name: selRoom.connects_to?.exit_name,
                              back_name: (e.currentTarget as HTMLInputElement).value
                            }
                          })}
                      />
                    </label>
                  </div>
                </div>

                <div class="room-actions-bar">
                  <span>
                    Footprint [{selRoom.x0}..{selRoom.x1}, {selRoom.y0}..{selRoom.y1}] · Door ({selRoom.door[0]},{selRoom.door[1]})
                  </span>
                  <div class="pill-group">
                    <button
                      type="button"
                      class="spot-Jump"
                      onclick={() => {
                        previewPin = {
                          x: selRoom.door[0],
                          y: selRoom.door[1],
                          headingDeg:
                            selSide === 'south'
                              ? 0
                              : selSide === 'north'
                                ? 180
                                : selSide === 'east'
                                  ? 270
                                  : 90
                        };
                        refreshPreview();
                      }}
                      title="Jump 3D camera pin to this room's doorway"
                    >
                      Cam
                    </button>
                    <button
                      type="button"
                      class="btn"
                      aria-label="Delete selected room"
                      onclick={handleDeleteSelectedRoom}
                    >
                      Delete Room
                    </button>
                  </div>
                </div>
              </div>
            {/if}
          {:else}
            <div class="room-empty-hint">
              Use the <strong>Hangar / Room</strong> tool to drag a footprint on the map, or click
              <strong>+ Base Hangar</strong> to stamp a ready-linked hangar bay.
            </div>
          {/if}
        </section>

      {/if}
    </aside>
  </div>
</div>

<style>
  .studio-shell {
    display: flex;
    flex-direction: column;
    height: 100%;
    width: 100%;
    background: var(--bg, #0b0e14);
    color: var(--fg, #e2e8f0);
    font-family: var(--font-mono, monospace);
    font-size: 12px;
    overflow: hidden;
  }

  .studio-header {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 12px;
    padding: 8px 14px;
    background: rgba(15, 20, 28, 0.95);
    border-bottom: 1px solid rgba(148, 163, 184, 0.18);
    flex-wrap: wrap;
  }

  .file-note {
    flex-basis: 100%;
    margin: 0;
    color: #facc15;
  }

  .studio-brand {
    display: flex;
    align-items: center;
    gap: 8px;
  }

  .studio-badge {
    padding: 2px 6px;
    background: #1d4ed8;
    color: #fff;
    font-weight: 700;
    font-size: 10px;
    border-radius: 3px;
    letter-spacing: 0.06em;
  }

  .studio-title-input,
  .studio-id-input {
    background: rgba(30, 41, 59, 0.7);
    border: 1px solid rgba(148, 163, 184, 0.3);
    color: inherit;
    padding: 4px 8px;
    border-radius: 4px;
    font-family: inherit;
    font-weight: 600;
  }

  .studio-id-input {
    width: 120px;
    font-weight: 400;
    color: #94a3b8;
  }

  .studio-controls {
    display: flex;
    align-items: center;
    gap: 8px;
    flex-wrap: wrap;
  }

  .ctrl-item {
    display: flex;
    align-items: center;
    gap: 4px;
  }

  .ctrl-item select {
    background: #1e293b;
    color: inherit;
    border: 1px solid rgba(148, 163, 184, 0.3);
    border-radius: 4px;
    padding: 3px 6px;
    font-family: inherit;
    font-size: 11px;
  }

  .btn {
    background: #1e293b;
    color: #e2e8f0;
    border: 1px solid rgba(148, 163, 184, 0.3);
    border-radius: 4px;
    padding: 4px 9px;
    font-family: inherit;
    font-size: 11px;
    cursor: pointer;
  }

  .btn:hover:not(:disabled) {
    background: #334155;
  }

  .btn:disabled {
    opacity: 0.4;
    cursor: default;
  }

  .btn-primary {
    background: #0284c7;
    border-color: #38bdf8;
    color: #fff;
  }

  .studio-body {
    flex: 1;
    display: grid;
    grid-template-columns: 240px 1fr 340px;
    min-height: 0;
    overflow: hidden;
  }

  .studio-dock-left,
  .studio-dock-right {
    display: flex;
    flex-direction: column;
    gap: 10px;
    padding: 10px;
    background: rgba(13, 17, 24, 0.92);
    border-right: 1px solid rgba(148, 163, 184, 0.15);
    overflow-y: auto;
  }

  .studio-dock-right {
    border-right: none;
    border-left: 1px solid rgba(148, 163, 184, 0.15);
  }

  .dock-section {
    display: flex;
    flex-direction: column;
    gap: 6px;
    padding-bottom: 8px;
    border-bottom: 1px solid rgba(148, 163, 184, 0.12);
  }

  .dock-section h3,
  .preview-header h3 {
    margin: 0;
    font-size: 11px;
    text-transform: uppercase;
    letter-spacing: 0.06em;
    color: #94a3b8;
  }

  .tool-grid {
    display: grid;
    grid-template-columns: repeat(3, 1fr);
    gap: 4px;
  }

  .tool-btn {
    background: #161f2e;
    color: #cbd5e1;
    border: 1px solid rgba(148, 163, 184, 0.22);
    border-radius: 4px;
    padding: 5px 4px;
    font-family: inherit;
    font-size: 10px;
    cursor: pointer;
  }

  .tool-btn.active {
    background: #0369a1;
    border-color: #38bdf8;
    color: #fff;
    font-weight: 600;
  }

  .brush-row,
  .slider-row,
  .check-row {
    display: flex;
    flex-direction: column;
    gap: 3px;
    font-size: 11px;
  }

  .check-row {
    flex-direction: row;
    align-items: center;
    gap: 6px;
  }

  .repair-btn-row {
    display: flex;
    gap: 4px;
    flex-wrap: wrap;
    margin-top: 2px;
  }

  .repair-notice {
    font-size: 10px;
    color: #facc15;
  }

  .pill-group {
    display: flex;
    gap: 4px;
  }

  .pill {
    flex: 1;
    background: #161f2e;
    color: #cbd5e1;
    border: 1px solid rgba(148, 163, 184, 0.22);
    border-radius: 3px;
    padding: 3px 6px;
    font-family: inherit;
    font-size: 10px;
    cursor: pointer;
  }

  .pill.active {
    background: #0284c7;
    color: #fff;
    border-color: #38bdf8;
  }

  .swatch-list {
    display: grid;
    grid-template-columns: 1fr 1fr;
    gap: 4px;
  }

  .swatch-item {
    display: flex;
    align-items: center;
    gap: 6px;
    padding: 4px 6px;
    background: #131b28;
    border: 1px solid rgba(148, 163, 184, 0.18);
    border-radius: 4px;
    color: #e2e8f0;
    font-family: inherit;
    font-size: 10px;
    cursor: pointer;
    text-align: left;
  }

  .swatch-item.active {
    border-color: #38bdf8;
    background: #1e293b;
  }

  .swatch-color {
    width: 16px;
    height: 16px;
    border-radius: 3px;
    display: inline-flex;
    align-items: center;
    justify-content: center;
    font-weight: 700;
    color: #fff;
    text-shadow: 0 1px 2px #000;
    flex-shrink: 0;
  }

  .swatch-label {
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  .studio-canvas-stage {
    display: flex;
    flex-direction: column;
    align-items: center;
    justify-content: center;
    padding: 12px;
    background: #07090e;
    min-height: 0;
  }

  .canvas-frame {
    display: flex;
    align-items: center;
    justify-content: center;
    max-width: 100%;
    max-height: calc(100% - 28px);
    aspect-ratio: 1 / 1;
    border: 1px solid rgba(56, 189, 248, 0.35);
    border-radius: 4px;
    overflow: hidden;
    box-shadow: 0 8px 24px rgba(0, 0, 0, 0.65);
  }

  .editor-grid-canvas {
    width: 100%;
    height: 100%;
    cursor: crosshair;
    image-rendering: pixelated;
  }

  .canvas-hud {
    display: flex;
    gap: 16px;
    margin-top: 8px;
    color: #94a3b8;
    font-size: 11px;
  }

  .status-notice {
    color: #38bdf8;
  }

  .preview-header {
    display: flex;
    flex-direction: column;
    gap: 6px;
  }

  .camera-pin-bar {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
    padding: 4px 8px;
    background: #161f2e;
    border-radius: 4px;
    font-size: 11px;
  }

  .camera-pin-bar label {
    display: flex;
    align-items: center;
    gap: 6px;
  }

  .preview-stack {
    display: flex;
    flex-direction: column;
    gap: 8px;
  }

  .preview-card {
    position: relative;
    background: #05070b;
    border: 1px solid rgba(148, 163, 184, 0.25);
    border-radius: 4px;
    overflow: hidden;
  }

  .preview-card canvas {
    display: block;
    width: 100%;
    height: auto;
    image-rendering: pixelated;
  }

  .preview-tag {
    position: absolute;
    top: 4px;
    left: 6px;
    padding: 1px 5px;
    background: rgba(0, 0, 0, 0.68);
    color: #38bdf8;
    font-size: 9px;
    border-radius: 2px;
    pointer-events: none;
  }

  .report-title-row {
    display: flex;
    align-items: center;
    justify-content: space-between;
  }

  .verdict-badge {
    padding: 1px 6px;
    border-radius: 3px;
    font-weight: 700;
    font-size: 10px;
  }

  .verdict-badge.pass {
    background: rgba(22, 163, 74, 0.25);
    color: #4ade80;
    border: 1px solid #22c55e;
  }

  .verdict-badge.fail {
    background: rgba(220, 38, 38, 0.25);
    color: #f87171;
    border: 1px solid #ef4444;
  }

  .report-grid {
    display: grid;
    grid-template-columns: 1fr auto;
    gap: 3px 8px;
    font-size: 10px;
    color: #cbd5e1;
  }

  .report-grid .bad {
    color: #f87171;
    font-weight: 600;
  }

  .failure-list {
    margin: 4px 0 0;
    padding-left: 16px;
    color: #f87171;
    font-size: 10px;
  }

  .spot-Jump {
    background: #1e293b;
    color: #38bdf8;
    border: 1px solid rgba(56, 189, 248, 0.35);
    border-radius: 3px;
    padding: 2px 5px;
    font-size: 10px;
    cursor: pointer;
  }

  .seed-row {
    display: flex;
    align-items: center;
    gap: 6px;
  }

  .seed-label {
    color: #94a3b8;
    font-size: 11px;
    flex-shrink: 0;
  }

  .seed-row input {
    flex: 1;
    min-width: 0;
  }

  .canvas-zoom-bar {
    display: flex;
    align-items: center;
    justify-content: space-between;
    width: 100%;
    padding: 2px 6px 4px;
    box-sizing: border-box;
  }

  .zoom-controls {
    display: flex;
    align-items: center;
    gap: 4px;
  }

  .room-chip-list {
    display: flex;
    flex-wrap: wrap;
    gap: 4px;
  }

  .room-chip {
    display: flex;
    flex-direction: column;
    align-items: flex-start;
    gap: 1px;
    background: #161f2e;
    border: 1px solid rgba(168, 85, 247, 0.35);
    color: #e2e8f0;
    border-radius: 4px;
    padding: 3px 6px;
    font-family: inherit;
    font-size: 10px;
    cursor: pointer;
  }

  .room-chip.dock {
    border-color: rgba(16, 185, 129, 0.45);
    color: #6ee7b7;
  }

  .room-chip.active {
    background: rgba(56, 189, 248, 0.22);
    border-color: #38bdf8;
    color: #fff;
  }

  .room-inspector {
    display: flex;
    flex-direction: column;
    gap: 6px;
    padding: 6px;
    background: rgba(15, 23, 42, 0.65);
    border: 1px solid rgba(148, 163, 184, 0.2);
    border-radius: 4px;
  }

  .room-row-2col {
    display: grid;
    grid-template-columns: 1fr 1fr;
    gap: 6px;
  }

  .room-inspector input,
  .room-inspector select {
    background: #161f2e;
    border: 1px solid rgba(148, 163, 184, 0.28);
    color: inherit;
    border-radius: 3px;
    padding: 3px 5px;
    font-family: inherit;
    font-size: 10px;
    min-width: 0;
  }

  .room-link-box {
    display: flex;
    flex-direction: column;
    gap: 5px;
    padding: 5px;
    background: rgba(16, 185, 129, 0.08);
    border: 1px solid rgba(16, 185, 129, 0.28);
    border-radius: 4px;
    font-size: 10px;
  }

  .room-actions-bar {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 6px;
    font-size: 10px;
    color: #94a3b8;
  }

  .room-empty-hint {
    font-size: 10px;
    color: #94a3b8;
    line-height: 1.4;
  }
</style>
