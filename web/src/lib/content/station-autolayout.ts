// Station Deck Auto-Layout (overlap elimination), Architectural Wing Stamp
// Templates, and Standalone Technical Floorplan SVG Exporter (Content Studio PR 27).
import type { JsonValue } from "../proto";
import {
  type Rect2D,
  type StationBlueprint,
  addStationDeck,
  addStationExit,
  addStationRoom,
  addStationStorefrontItem,
  extractStationBlueprint,
  findStationSpot,
  roomBudgetProblem,
  snapToGrid,
  updateStationRoomRect,
} from "./station-layout-editor";
import { rectRing, ringInside, stationHullRings } from "./station-atlas-rules";

export type StationWingKind =
  | "market_wing"
  | "dock_airlock"
  | "repair_bay"
  | "hab_quarters"
  | "mining_outpost"
  | "relay_ops"
  | "medical_triage"
  | "vertical_core";

export interface StationWingPresetMeta {
  id: StationWingKind;
  label: string;
}

export const STATION_WING_PRESETS: readonly StationWingPresetMeta[] = [
  { id: "market_wing", label: "Market Wing" },
  { id: "dock_airlock", label: "Dock Airlock" },
  { id: "repair_bay", label: "Repair Bay" },
  { id: "hab_quarters", label: "Hab Quarters" },
  { id: "mining_outpost", label: "Mining Assay Wing" },
  { id: "relay_ops", label: "Entanglement Relay Wing" },
  { id: "medical_triage", label: "Medical & Triage Wing" },
  { id: "vertical_core", label: "Multi-Deck Lift Core" },
] as const;

export interface WingStampResult {
  doc: JsonValue;
  createdRoomIds: string[];
  createdExitCount: number;
  createdManifoldId: string | null;
  /** Why nothing was stamped. */
  error?: string;
}

/**
 * The room id behind a pack prefix.
 */
function stripPackRoomRef(raw: string, packId: string): string {
  if (!raw) return "";
  const prefix = packId ? `${packId}.` : "";
  if (prefix && raw.startsWith(prefix)) return raw.slice(prefix.length);
  const idx = raw.lastIndexOf(".room.");
  return idx >= 0 ? raw.slice(idx + 1) : raw;
}

/**
 * Rearrange every room on `deckIndex` into clean, non-overlapping rows snapped to `gridSize`,
 * inside the hull (sorted by exit connectivity so central hubs sit first). When the rooms do not
 * fit, nothing moves and `error` says so.
 */
export function autoArrangeStationDeck(
  doc: JsonValue,
  deckIndex: number,
  gapM = 0,
  gridSize = 5,
  maxRowWidthM = 110,
): { doc: JsonValue; movedCount: number; error?: string } {
  const bp = extractStationBlueprint(doc);
  if (!bp) return { doc, movedCount: 0 };

  const deckRooms = bp.rooms.filter((r) => r.floorIndex === deckIndex);
  if (deckRooms.length === 0) return { doc, movedCount: 0 };

  const degree = new Map<string, number>();
  for (const e of bp.exits) {
    const f = stripPackRoomRef(e.from, bp.packId);
    const t = stripPackRoomRef(e.to, bp.packId);
    degree.set(f, (degree.get(f) ?? 0) + 1);
    degree.set(t, (degree.get(t) ?? 0) + 1);
  }

  const ordered = [...deckRooms].sort((a, b) => {
    const da = degree.get(a.id) ?? 0;
    const db = degree.get(b.id) ?? 0;
    if (db !== da) return db - da;
    return a.name.localeCompare(b.name);
  });

  // The hull the rooms must stay in; a pack with no footprints at all packs from the origin.
  const hull = stationHullRings(doc, bp.primarySiteId, deckRooms[0]!.structureId);
  const lo = (axis: 0 | 1): number =>
    Math.max(...hull.map((r) => Math.min(...r.map((p) => p[axis] / 100))));
  const grid = Math.max(1, gridSize);
  const snapUp = (v: number): number => Math.ceil(v / grid - 1e-9) * grid;
  const startX = hull.length > 0 ? snapUp(lo(0)) : 0;
  const startY = hull.length > 0 ? snapUp(lo(1)) : 0;
  const endX = Math.min(
    startX + maxRowWidthM,
    ...hull.map((r) => Math.max(...r.map((p) => p[0] / 100))),
  );

  let nextDoc = doc;
  let cursorX = startX;
  let cursorY = startY;
  let rowHeight = 0;
  let movedCount = 0;

  for (const rm of ordered) {
    // In a hull a room keeps its size, so what stands in it moves with it. One with no area gets some.
    const side = (m: number): number => (m <= 0 || hull.length === 0 ? Math.max(10, Math.round(m)) : m);
    const w = side(rm.rect[2] - rm.rect[0]);
    const h = side(rm.rect[3] - rm.rect[1]);
    if (cursorX > startX && cursorX + w > endX) {
      cursorX = startX;
      cursorY = snapUp(cursorY + rowHeight + gapM);
      rowHeight = 0;
    }
    const x0 = snapUp(cursorX);
    const y0 = snapUp(cursorY);
    const block = rectRing(x0, y0, x0 + w, y0 + h);
    if (!block || !hull.every((outer) => ringInside(outer, block))) {
      return { doc, movedCount: 0, error: `The rooms of Deck ${deckIndex} do not fit inside the hull in rows. Nothing moved.` };
    }
    const nextRect: Rect2D = [x0, y0, x0 + w, y0 + h];
    if (
      nextRect[0] !== rm.rect[0] ||
      nextRect[1] !== rm.rect[1] ||
      nextRect[2] !== rm.rect[2] ||
      nextRect[3] !== rm.rect[3]
    ) {
      movedCount++;
      nextDoc = updateStationRoomRect(nextDoc, rm.id, nextRect, deckIndex);
    }
    cursorX = x0 + w + gapM;
    rowHeight = Math.max(rowHeight, h);
  }

  return { doc: nextDoc, movedCount };
}

interface WingRoomSpec {
  name: string;
  shortDesc: string;
  desc: string;
  dx: number;
  dy: number;
  w: number;
  h: number;
  markers?: string[];
  access?: string;
  details: Record<string, string>;
}

/**
 * Stamp a pre-wired, overlap-free architectural wing onto free ground of `deckIndex` inside the
 * hull (to the right of the existing rooms when it is free) and connect it to `anchorRoomId` if
 * given. With no free place, or no rooms left in the budget, nothing is stamped and `error` says why.
 */
export function stampStationWingTemplate(
  doc: JsonValue,
  deckIndex: number,
  kind: StationWingKind,
  anchorRoomId?: string | null,
): WingStampResult {
  const bp = extractStationBlueprint(doc);
  if (!bp) {
    return { doc, createdRoomIds: [], createdExitCount: 0, createdManifoldId: null };
  }

  const hasExistingDock = bp.rooms.some((r) => r.markers.includes("port.dock"));
  const refused = (error: string): WingStampResult => ({
    doc,
    createdRoomIds: [],
    createdExitCount: 0,
    createdManifoldId: null,
    error,
  });
  // Every wing has three rooms.
  const overBudget = roomBudgetProblem(bp, 3);
  if (overBudget) return refused(overBudget);
  const placeOn = (on: JsonValue, floorIndex: number, w: number, h: number): [number, number] | null => {
    const onBp = extractStationBlueprint(on)!;
    const rects = onBp.rooms.filter((r) => r.floorIndex === floorIndex).map((r) => r.rect);
    const near: [number, number] =
      rects.length > 0
        ? [
            snapToGrid(Math.max(...rects.map((r) => r[2])) + 10, 5),
            snapToGrid(Math.min(...rects.map((r) => r[1])), 5),
          ]
        : [0, 0];
    return findStationSpot(on, onBp, { structureId: onBp.primaryStructureId, floorIndex }, { w, h }, near);
  };
  const noPlace = (floorIndex: number, w: number, h: number): WingStampResult =>
    refused(`Deck ${floorIndex} has no free ${w} by ${h} m inside the hull for this wing.`);

  if (kind === "vertical_core") {
    let curDoc = doc;
    const upperDecks = bp.decks
      .filter((d) => d.index > deckIndex)
      .sort((a, b) => a.index - b.index);
    let upperDeckIndex: number;
    if (upperDecks.length > 0) {
      upperDeckIndex = upperDecks[0]!.index;
    } else {
      curDoc = addStationDeck(curDoc, { name: "Upper Mezzanine", heightM: 4.5 });
      const nextBp = extractStationBlueprint(curDoc);
      const addedDeck = nextBp?.decks
        .filter((d) => d.index > deckIndex)
        .sort((a, b) => a.index - b.index)[0];
      upperDeckIndex = addedDeck ? addedDeck.index : deckIndex + 1;
    }
    const lower = placeOn(curDoc, deckIndex, 20, 15);
    if (!lower) return noPlace(deckIndex, 20, 15);
    const upper = placeOn(curDoc, upperDeckIndex, 45, 15);
    if (!upper) return noPlace(upperDeckIndex, 45, 15);
    const [originX, originY] = lower;
    const [upperOriginX, upperOriginY] = upper;

    const r0 = addStationRoom(curDoc, {
      name: "Lower Lift Lobby",
      shortDesc: "Vertical transit core landing.",
      desc: "Brushed steel lift doors and deck call indicators anchor the lower transit shaft.",
      access: "public",
      floorIndex: deckIndex,
      rect: [originX, originY, originX + 20, originY + 15],
      details: {
        lift: "Twin counterweighted cabin doors framed in caution striping.",
        directory: "Illuminated deck directory listing concourse levels.",
      },
    });
    curDoc = r0.doc;
    const r1 = addStationRoom(curDoc, {
      name: "Upper Lift Mezzanine",
      shortDesc: "Upper deck lift landing.",
      desc: "A cantilevered steel mezzanine opens out from the upper lift bulkhead.",
      access: "public",
      floorIndex: upperDeckIndex,
      rect: [upperOriginX, upperOriginY, upperOriginX + 20, upperOriginY + 15],
      details: {
        balcony: "Waist-high guard rails overlooking the lower shaft indicator.",
        lift: "Reinforced pressure-rated lift doors with manual crank override.",
      },
    });
    curDoc = r1.doc;
    const r2 = addStationRoom(curDoc, {
      name: "Observation Gallery",
      shortDesc: "Upper promenade overlooking the yard.",
      desc: "Thick armored viewports and bolted benches line the upper station gallery.",
      access: "public",
      floorIndex: upperDeckIndex,
      rect: [upperOriginX + 20, upperOriginY, upperOriginX + 45, upperOriginY + 15],
      details: {
        viewports: "Multi-layered quartz panes looking out over the docking ring.",
        benches: "Riveted alloy benches bolted along the inner bulkhead.",
      },
    });
    curDoc = r2.doc;

    let createdExitCount = 0;
    curDoc = addStationExit(curDoc, {
      from: r0.roomId,
      to: r1.roomId,
      forwardName: "up",
      reverseName: "down",
      mode: "ladder",
    }).doc;
    createdExitCount++;
    curDoc = addStationExit(curDoc, {
      from: r1.roomId,
      to: r2.roomId,
      forwardName: "gallery",
      reverseName: "mezzanine",
    }).doc;
    createdExitCount++;

    if (anchorRoomId && bp.rooms.some((r) => r.id === anchorRoomId)) {
      curDoc = addStationExit(curDoc, {
        from: anchorRoomId,
        to: r0.roomId,
        forwardName: "lifts",
        reverseName: "main",
      }).doc;
      createdExitCount++;
    }
    return {
      doc: curDoc,
      createdRoomIds: [r0.roomId, r1.roomId, r2.roomId],
      createdExitCount,
      createdManifoldId: null,
    };
  }

  let specs: WingRoomSpec[] = [];
  let edges: Array<[number, number, string, string]> = [];
  let manifoldRoomIdx: number | null = null;
  let manifoldName = "";

  if (kind === "dock_airlock") {
    specs = [
      {
        name: "Berth Gantry",
        shortDesc: "Pressurized docking umbilical gallery.",
        desc: "Heavy mooring clamps and yellow safety rails frame the primary docking collar.",
        dx: 0,
        dy: 0,
        w: 25,
        h: 15,
        markers: hasExistingDock ? undefined : ["port.dock"],
        details: {
          clamps: "Hydraulic mooring jaws scarred by repeated freighter berthings.",
          collar: "A ribbed pressure sleeve bolted to the outer station flange.",
        },
      },
      {
        name: "Pressure Lock",
        shortDesc: "Dual-bulkhead airlock vestibule.",
        desc: "Green pressure gauges and steel deck grates separate the gantry from the concourse.",
        dx: 25,
        dy: 0,
        w: 20,
        h: 15,
        details: {
          gauges: "Matched barometric dials steadied at 101 kPa.",
          grates: "Perforated alloy grating set over drainage channels.",
        },
      },
      {
        name: "Dockmaster Office",
        shortDesc: "Berth clearance and manifest desk.",
        desc: "Glass-fronted dispatch consoles track inbound clearances and tug assignments.",
        dx: 25,
        dy: 15,
        w: 20,
        h: 15,
        access: "restricted",
        details: {
          consoles: "Backlit berth schedules and radio log terminals.",
          window: "Reinforced sight glass overlooking the umbilical bay.",
        },
      },
    ];
    edges = [
      [0, 1, "airlock", "gantry"],
      [1, 2, "office", "airlock"],
    ];
  } else if (kind === "repair_bay") {
    specs = [
      {
        name: "Maintenance Spine",
        shortDesc: "Utility service corridor.",
        desc: "Color-coded coolant pipes and overhead hoists line the steel service walkway.",
        dx: 0,
        dy: 0,
        w: 25,
        h: 15,
        details: {
          pipes: "Insulated glycol and compressed-air trunks bolted along the bulkhead.",
          hoists: "Chain falls rated for two-tonne thruster assemblies.",
        },
      },
      {
        name: "Drydock Fitting Bay",
        shortDesc: "Armor plate and thruster workbay.",
        desc: "Welding gantries surround a recessed chassis cradle with overhead crane tracks.",
        dx: 25,
        dy: 0,
        w: 30,
        h: 20,
        details: {
          cradle: "Heavy hydraulic jacks scored by tracked and legged hulls.",
          crane: "An overhead bridge trolley parked above the main service pit.",
        },
      },
      {
        name: "Parts Crib",
        shortDesc: "Spares and actuator storeroom.",
        desc: "Labeled steel bins hold spare servo linkages, seals, and diagnostic harnesses.",
        dx: 0,
        dy: 15,
        w: 25,
        h: 15,
        details: {
          bins: "Barcoded drawers packed with gaskets, bearings, and drive belts.",
          bench: "A grounded diagnostic bench with torque wrenches racked above it.",
        },
      },
    ];
    edges = [
      [0, 1, "bay", "spine"],
      [0, 2, "crib", "spine"],
    ];
  } else if (kind === "hab_quarters") {
    specs = [
      {
        name: "Quarters Corridor",
        shortDesc: "Quiet residential ring passage.",
        desc: "Numbered cabin doors and acoustic wall panels soften the hum of the station fans.",
        dx: 0,
        dy: 0,
        w: 25,
        h: 15,
        details: {
          panels: "Perforated acoustic cladding painted in muted slate.",
          vents: "Low-velocity air grilles circulating warm filtered air.",
        },
      },
      {
        name: "Crew Cabins",
        shortDesc: "Compact shift-berth sleeping bay.",
        desc: "Stacked bunk alcoves and bolted kit lockers serve off-watch crews between runs.",
        dx: 25,
        dy: 0,
        w: 25,
        h: 15,
        details: {
          bunks: "Curtained sleeping berths with individual reading lamps.",
          lockers: "Stamped aluminum footlockers anchored to the deck frame.",
        },
      },
      {
        name: "Galley Mess",
        shortDesc: "Communal dining and hot-brew hall.",
        desc: "Bolted alloy tables and a steam-vented serving counter anchor the off-duty lounge.",
        dx: 0,
        dy: 15,
        w: 25,
        h: 15,
        details: {
          counter: "A stainless serving line smelling of roasted grain tea and broth.",
          tables: "Magnetic tray strips inlaid along narrow bolted mess tables.",
        },
      },
    ];
    edges = [
      [0, 1, "cabins", "corridor"],
      [0, 2, "galley", "corridor"],
    ];
  } else if (kind === "mining_outpost") {
    specs = [
      {
        name: "Assay Office",
        shortDesc: "Ore grade testing and claim ledger desk.",
        desc: "Spectrometer hoods and core-tray scales track mineral yields across local claims.",
        dx: 0,
        dy: 0,
        w: 25,
        h: 15,
        details: {
          spectrometer: "A shielded laser-assay bench stained with silicate dust.",
          ledger: "Claim yield charts pinned beneath plastic sleeves.",
        },
      },
      {
        name: "Core Sample Vault",
        shortDesc: "Sealed geological sample archive.",
        desc: "Climate-locked drawers store numbered drill cores and certified assay seals.",
        dx: 25,
        dy: 0,
        w: 25,
        h: 15,
        access: "restricted",
        details: {
          drawers: "Heavy steel core cabinets stamped with claim block coordinates.",
          seals: "Lead-wired wax stamps authenticating assayed ore lots.",
        },
      },
      {
        name: "Ore Loading Lock",
        shortDesc: "Bulk hopper and freight chute bay.",
        desc: "Dust curtains and conveyor hoppers transfer bulk ore pods toward docked haulers.",
        dx: 0,
        dy: 15,
        w: 25,
        h: 15,
        details: {
          hopper: "An armored transfer chute fitted with strain-gauge weight cells.",
          curtains: "Weighted vinyl strips trapping loose regolith dust.",
        },
      },
    ];
    edges = [
      [0, 1, "vault", "assay"],
      [0, 2, "loading", "assay"],
    ];
    manifoldRoomIdx = 2;
    manifoldName = "Ore Assay Manifold";
  } else if (kind === "relay_ops") {
    specs = [
      {
        name: "Comms Concourse",
        shortDesc: "Public message dispatch lobby.",
        desc: "Acoustic booths and relay tariff boards serve captains filing corridor traffic.",
        dx: 0,
        dy: 0,
        w: 25,
        h: 15,
        details: {
          booths: "Sound-baffled message terminals lined with copper mesh.",
          board: "Current entanglement burst tariffs and queue estimates.",
        },
      },
      {
        name: "Relay Vault",
        shortDesc: "Shielded entanglement core chamber.",
        desc: "Cryogenic waveguides and optical isolators protect the station's paired relay crystals.",
        dx: 25,
        dy: 0,
        w: 25,
        h: 15,
        access: "restricted",
        details: {
          waveguides: "Frost-rimmed cryolines humming softly around the shielded core.",
          isolators: "Gold-plated Faraday baffles guarding the transceiver rack.",
        },
      },
      {
        name: "Signal Ops Deck",
        shortDesc: "Relay routing and SLA watch floor.",
        desc: "Watch officers monitor packet latencies, bandwidth shares, and link health across the Belt.",
        dx: 0,
        dy: 15,
        w: 25,
        h: 15,
        access: "staff",
        details: {
          consoles: "Stacked oscilloscope waterfalls tracing active relay links.",
          logs: "Shift handover binders recording outage windows.",
        },
      },
    ];
    edges = [
      [0, 1, "vault", "comms"],
      [0, 2, "ops", "comms"],
    ];
  } else if (kind === "medical_triage") {
    specs = [
      {
        name: "Triage Reception",
        shortDesc: "Clean clinic intake desk.",
        desc: "White composite bulkheads and pressure-sealed curtain bays receive injured dockhands.",
        dx: 0,
        dy: 0,
        w: 25,
        h: 15,
        details: {
          desk: "A sanitized intake counter stocked with dosimeter badges.",
          cabinet: "Glass-fronted trauma kits sealed with tamper tape.",
        },
      },
      {
        name: "Medbay Ward",
        shortDesc: "Pressurized diagnostic treatment bay.",
        desc: "Stabilized exam frames and overhead biometric monitors line the quiet ward.",
        dx: 25,
        dy: 0,
        w: 25,
        h: 15,
        details: {
          monitors: "Low-glare vital telemetry screens tracking oxygen saturation.",
          frames: "Gyrostabilized medical berths bolted to shock mounts.",
        },
      },
      {
        name: "Cryo Recovery",
        shortDesc: "Zero-g trauma and decompression recovery room.",
        desc: "Reinforced hyperbaric chambers stand ready for vacuum exposure incidents.",
        dx: 0,
        dy: 15,
        w: 25,
        h: 15,
        details: {
          chambers: "Cylindrical hyperbaric pods with heavy brass pressure valves.",
          tanks: "Color-coded oxygen and nitrogen breathing gas manifolds.",
        },
      },
    ];
    edges = [
      [0, 1, "ward", "triage"],
      [0, 2, "recovery", "triage"],
    ];
  } else {
    // market_wing
    specs = [
      {
        name: "Concourse Arcade",
        shortDesc: "Main public trade promenade.",
        desc: "Overhead price tickers and cargo lockers flank the bustling station promenade.",
        dx: 0,
        dy: 0,
        w: 30,
        h: 15,
        details: {
          tickers: "Amber LED strips scrolling spot commodity lots along the lintel.",
          lockers: "Numbered freight parcel lockers fitted with brass seal plates.",
        },
      },
      {
        name: "Exchange Floor",
        shortDesc: "Commodity clearing and quote hall.",
        desc: "Illuminated quote boards display spot lots for water, ore, and manufactured stock.",
        dx: 30,
        dy: 0,
        w: 25,
        h: 20,
        details: {
          boards: "Columnar freight ledgers listing bid and ask lots per tonne.",
          desks: "Bolted factor counters equipped with receipt printers.",
        },
      },
      {
        name: "Chandlery Counter",
        shortDesc: "Provisions and ship stores counter.",
        desc: "Reinforced glass counters showcase vacuum seals, rations, and deck consumables.",
        dx: 0,
        dy: 15,
        w: 25,
        h: 15,
        details: {
          counters: "Scratch-proof display cases holding suit patches and filter cartridges.",
          shelves: "Wire racks stocked with dehydrated rations and coolant jugs.",
        },
      },
    ];
    edges = [
      [0, 1, "exchange", "arcade"],
      [0, 2, "chandlery", "arcade"],
    ];
    manifoldRoomIdx = 1;
    manifoldName = "Exchange Cargo Manifold";
  }

  const wingW = Math.max(...specs.map((s) => s.dx + s.w));
  const wingH = Math.max(...specs.map((s) => s.dy + s.h));
  const origin = placeOn(doc, deckIndex, wingW, wingH);
  if (!origin) return noPlace(deckIndex, wingW, wingH);
  const [originX, originY] = origin;

  let curDoc = doc;
  const createdRoomIds: string[] = [];
  for (const s of specs) {
    const added = addStationRoom(curDoc, {
      name: s.name,
      shortDesc: s.shortDesc,
      desc: s.desc,
      access: s.access ?? "public",
      floorIndex: deckIndex,
      rect: [originX + s.dx, originY + s.dy, originX + s.dx + s.w, originY + s.dy + s.h],
      markers: s.markers,
      details: s.details,
    });
    curDoc = added.doc;
    createdRoomIds.push(added.roomId);
  }

  let createdExitCount = 0;
  for (const [aIdx, bIdx, fwd, rev] of edges) {
    const fromId = createdRoomIds[aIdx];
    const toId = createdRoomIds[bIdx];
    if (fromId && toId) {
      curDoc = addStationExit(curDoc, {
        from: fromId,
        to: toId,
        forwardName: fwd,
        reverseName: rev,
      }).doc;
      createdExitCount += 1;
    }
  }

  // Wire the first new room back into the existing anchor room (if provided and valid)
  if (anchorRoomId && createdRoomIds[0] && bp.rooms.some((r) => r.id === anchorRoomId)) {
    const wingLabel =
      kind === "dock_airlock"
        ? "gantry"
        : kind === "repair_bay"
          ? "maintenance"
          : kind === "hab_quarters"
            ? "quarters"
            : kind === "mining_outpost"
              ? "assay"
              : kind === "relay_ops"
                ? "comms"
                : kind === "medical_triage"
                  ? "triage"
                  : "arcade";
    curDoc = addStationExit(curDoc, {
      from: anchorRoomId,
      to: createdRoomIds[0],
      forwardName: wingLabel,
      reverseName: "main",
    }).doc;
    createdExitCount += 1;
  }

  let createdManifoldId: string | null = null;
  if (manifoldRoomIdx !== null && createdRoomIds[manifoldRoomIdx]) {
    const mf = addStationStorefrontItem(curDoc, {
      name: manifoldName,
      desc: "Metered freight manifold linking station storage to the trade counter.",
      room: createdRoomIds[manifoldRoomIdx]!,
    });
    curDoc = mf.doc;
    createdManifoldId = mf.itemId;
  }

  return { doc: curDoc, createdRoomIds, createdExitCount, createdManifoldId };
}

function escapeXml(s: string): string {
  return s
    .replace(/&/g, "&amp;")
    .replace(/</g, "&lt;")
    .replace(/>/g, "&gt;")
    .replace(/"/g, "&quot;");
}

/** Generate a crisp standalone SVG floorplan diagram for `deckIndex` ready for download or docs. */
export function renderDeckBlueprintSvg(bp: StationBlueprint, deckIndex: number): string {
  const deck = bp.decks.find((d) => d.index === deckIndex);
  const rooms = bp.rooms.filter((r) => r.floorIndex === deckIndex);
  const minX = rooms.length > 0 ? Math.min(...rooms.map((r) => r.rect[0])) - 10 : -10;
  const minY = rooms.length > 0 ? Math.min(...rooms.map((r) => r.rect[1])) - 10 : -10;
  const maxX = rooms.length > 0 ? Math.max(...rooms.map((r) => r.rect[2])) + 10 : 100;
  const maxY = rooms.length > 0 ? Math.max(...rooms.map((r) => r.rect[3])) + 10 : 80;
  const scale = 6;
  const padTop = 36;
  const wPx = Math.max(360, Math.round((maxX - minX) * scale) + 40);
  const hPx = Math.max(240, Math.round((maxY - minY) * scale) + padTop + 30);

  const tx = (x: number) => Math.round((x - minX) * scale + 20);
  const ty = (y: number) => Math.round(hPx - 20 - (y - minY) * scale);

  const roomMap = new Map(rooms.map((r) => [r.id, r]));
  const lines: string[] = [
    `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 ${wPx} ${hPx}" width="${wPx}" height="${hPx}">`,
    `<rect width="100%" height="100%" fill="#0b1018"/>`,
    `<text x="16" y="22" fill="#e6edf3" font-family="monospace" font-size="13" font-weight="bold">${escapeXml(bp.name)} — Deck ${deckIndex}: ${escapeXml(deck?.name ?? "Deck")} (${rooms.length} rooms)</text>`,
  ];

  // Exits between rooms on this deck (supporting pack-qualified refs)
  for (const e of bp.exits) {
    const a = roomMap.get(stripPackRoomRef(e.from, bp.packId));
    const b = roomMap.get(stripPackRoomRef(e.to, bp.packId));
    if (!a || !b) continue;
    const x1 = tx((a.rect[0] + a.rect[2]) / 2);
    const y1 = ty((a.rect[1] + a.rect[3]) / 2);
    const x2 = tx((b.rect[0] + b.rect[2]) / 2);
    const y2 = ty((b.rect[1] + b.rect[3]) / 2);
    lines.push(`<line x1="${x1}" y1="${y1}" x2="${x2}" y2="${y2}" stroke="#58a6ff" stroke-width="2" opacity="0.7"/>`);
  }

  // Room rectangles and labels
  for (const rm of rooms) {
    const x0 = tx(rm.rect[0]);
    const yTop = ty(rm.rect[3]);
    const rw = Math.max(12, Math.round((rm.rect[2] - rm.rect[0]) * scale));
    const rh = Math.max(12, Math.round((rm.rect[3] - rm.rect[1]) * scale));
    const isDock = rm.markers.includes("port.dock");
    const fill = isDock ? "#16354d" : "#131c29";
    const stroke = isDock ? "#58a6ff" : "#3fb950";
    lines.push(`<rect x="${x0}" y="${yTop}" width="${rw}" height="${rh}" rx="3" fill="${fill}" stroke="${stroke}" stroke-width="1.5"/>`);
    lines.push(
      `<text x="${x0 + rw / 2}" y="${yTop + rh / 2 - 2}" text-anchor="middle" fill="#e6edf3" font-family="sans-serif" font-size="10" font-weight="bold">${escapeXml(rm.name)}</text>`,
    );
    lines.push(
      `<text x="${x0 + rw / 2}" y="${yTop + rh / 2 + 10}" text-anchor="middle" fill="#8b949e" font-family="monospace" font-size="8.5">${Math.round(rm.rect[2] - rm.rect[0])}x${Math.round(rm.rect[3] - rm.rect[1])}m</text>`,
    );
  }

  lines.push("</svg>");
  return lines.join("\n");
}

export type StationGeometryFindingCode =
  | "DECK_ROOM_OVERLAP"
  | "DEGENERATE_ROOM_SIZE"
  | "DISCONNECTED_DECK"
  | "MISALIGNED_VERTICAL_SHAFT"
  | "OFF_GRID_COORDINATES"
  | "EMPTY_DECK";

export interface StationGeometryAuditOptions {
  minRoomDimM?: number;
  gridSnapM?: number;
}

export interface StationGeometryFinding {
  code: StationGeometryFindingCode;
  severity: "error" | "warn";
  autoFixable: boolean;
  deckIndex: number;
  roomId: string;
  otherRoomId: string;
  message: string;
}

export interface StationDeckGeometrySummary {
  deckIndex: number;
  deckName: string;
  roomCount: number;
  totalAreaM2: number;
  overlapPairCount: number;
  boundingWidthM: number;
  boundingHeightM: number;
  connectedToPrimary: boolean;
}

export interface StationGeometryAuditReport {
  packId: string;
  primaryDeckIndex: number;
  deckCount: number;
  populatedDeckCount: number;
  roomCount: number;
  totalFloorAreaM2: number;
  overlapPairCount: number;
  degenerateRoomCount: number;
  offGridRoomCount: number;
  crossDeckExitCount: number;
  disconnectedDeckCount: number;
  misalignedShaftCount: number;
  emptyDeckCount: number;
  decks: StationDeckGeometrySummary[];
  errorCount: number;
  warnCount: number;
  autoFixableCount: number;
  geometryScore: number;
  grade: "A" | "B" | "C" | "D" | "F";
  ready: boolean;
  findings: StationGeometryFinding[];
  summary: string;
}

export interface StationGeometryRepairResult {
  doc: JsonValue;
  changed: boolean;
  fixesApplied: number;
  repairedRooms: number;
  packedDecks: number;
  addedLiftExits: number;
  alignedShafts: number;
  actions: string[];
  beforeReport: StationGeometryAuditReport;
  afterReport: StationGeometryAuditReport;
}

function cmpOrdStation(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function resolveGeometryOptions(
  options?: StationGeometryAuditOptions,
): Required<StationGeometryAuditOptions> {
  const minRoomDimM =
    options?.minRoomDimM !== undefined && Number.isFinite(options.minRoomDimM)
      ? Math.max(2, Math.min(20, Math.round(options.minRoomDimM)))
      : 6;
  const gridSnapM =
    options?.gridSnapM !== undefined && Number.isFinite(options.gridSnapM)
      ? Math.max(1, Math.min(10, Math.round(options.gridSnapM)))
      : 1;
  return { minRoomDimM, gridSnapM };
}

function geoGradeFromScore(score: number): "A" | "B" | "C" | "D" | "F" {
  if (score >= 90) return "A";
  if (score >= 80) return "B";
  if (score >= 70) return "C";
  if (score >= 60) return "D";
  return "F";
}

function rectsOverlap2D(a: Rect2D, b: Rect2D): { overlap: boolean; area: number } {
  const ovX = Math.min(a[2], b[2]) - Math.max(a[0], b[0]);
  const ovY = Math.min(a[3], b[3]) - Math.max(a[1], b[1]);
  if (ovX > 0.01 && ovY > 0.01) {
    return { overlap: true, area: Math.round(ovX * ovY) };
  }
  return { overlap: false, area: 0 };
}

function isOffGrid(rect: Rect2D, gridSnapM: number): boolean {
  for (let i = 0; i < 4; i++) {
    const v = rect[i]!;
    const snapped = snapToGrid(v, gridSnapM);
    if (Math.abs(v - snapped) > 0.01) return true;
  }
  return false;
}

function resolvePrimaryDeckIndex(bp: StationBlueprint): number {
  let dockDeck: number | null = null;
  for (const r of bp.rooms) {
    if (r.markers.includes("port.dock")) {
      if (dockDeck === null || r.floorIndex < dockDeck) dockDeck = r.floorIndex;
    }
  }
  if (dockDeck !== null) return dockDeck;
  let lowestPop: number | null = null;
  for (const r of bp.rooms) {
    if (lowestPop === null || r.floorIndex < lowestPop) lowestPop = r.floorIndex;
  }
  if (lowestPop !== null) return lowestPop;
  return bp.decks[0]?.index ?? 0;
}

/**
 * Audit a multi-deck station blueprint for overlapping room rectangles, degenerate
 * room dimensions, off-grid coordinates, disconnected decks, empty decks, and
 * horizontally misaligned cross-deck vertical lift/stairwell shafts.
 */
export function auditStationFloorplanGeometry(
  doc: JsonValue | null,
  options?: StationGeometryAuditOptions,
): StationGeometryAuditReport {
  const opts = resolveGeometryOptions(options);
  const bp = extractStationBlueprint(doc);
  if (!bp) {
    return {
      packId: "",
      primaryDeckIndex: 0,
      deckCount: 0,
      populatedDeckCount: 0,
      roomCount: 0,
      totalFloorAreaM2: 0,
      overlapPairCount: 0,
      degenerateRoomCount: 0,
      offGridRoomCount: 0,
      crossDeckExitCount: 0,
      disconnectedDeckCount: 0,
      misalignedShaftCount: 0,
      emptyDeckCount: 0,
      decks: [],
      errorCount: 0,
      warnCount: 0,
      autoFixableCount: 0,
      geometryScore: 100,
      grade: "A",
      ready: true,
      findings: [],
      summary: "Grade A (100%): 0 rooms / 0 decks | 0 overlaps, 0 isolated decks, 0 shaft drift (0e/0w)",
    };
  }

  const primaryDeckIndex = resolvePrimaryDeckIndex(bp);
  const roomById = new Map(bp.rooms.map((r) => [r.id, r]));

  // Deck adjacency from cross-deck exits
  const deckAdj = new Map<number, Set<number>>();
  const crossDeckPairs = new Map<string, { a: (typeof bp.rooms)[number]; b: (typeof bp.rooms)[number] }>();
  for (const d of bp.decks) deckAdj.set(d.index, new Set<number>());
  for (const r of bp.rooms) {
    if (!deckAdj.has(r.floorIndex)) deckAdj.set(r.floorIndex, new Set<number>());
  }

  for (const ex of bp.exits) {
    const fId = stripPackRoomRef(ex.from, bp.packId);
    const tId = stripPackRoomRef(ex.to, bp.packId);
    const rA = roomById.get(fId);
    const rB = roomById.get(tId);
    if (!rA || !rB || rA.floorIndex === rB.floorIndex) continue;
    deckAdj.get(rA.floorIndex)?.add(rB.floorIndex);
    deckAdj.get(rB.floorIndex)?.add(rA.floorIndex);
    const key = cmpOrdStation(rA.id, rB.id) <= 0 ? `${rA.id}|${rB.id}` : `${rB.id}|${rA.id}`;
    if (!crossDeckPairs.has(key)) {
      const lower =
        rA.floorIndex < rB.floorIndex ||
        (rA.floorIndex === rB.floorIndex && cmpOrdStation(rA.id, rB.id) <= 0)
          ? rA
          : rB;
      const upper = lower === rA ? rB : rA;
      crossDeckPairs.set(key, { a: lower, b: upper });
    }
  }

  // BFS reachable decks from primaryDeckIndex
  const connectedDecks = new Set<number>([primaryDeckIndex]);
  const bfsQueue: number[] = [primaryDeckIndex];
  while (bfsQueue.length > 0) {
    const cur = bfsQueue.shift()!;
    for (const nxt of deckAdj.get(cur) ?? []) {
      if (!connectedDecks.has(nxt)) {
        connectedDecks.add(nxt);
        bfsQueue.push(nxt);
      }
    }
  }

  const findings: StationGeometryFinding[] = [];
  const decks: StationDeckGeometrySummary[] = [];
  const deckIndices = [...new Set([...bp.decks.map((d) => d.index), ...bp.rooms.map((r) => r.floorIndex)])].sort(
    (a, b) => a - b,
  );
  const deckNameByIdx = new Map(bp.decks.map((d) => [d.index, d.name]));

  let totalFloorAreaM2 = 0;
  let overlapPairCount = 0;
  let degenerateRoomCount = 0;
  let offGridRoomCount = 0;
  let populatedDeckCount = 0;
  let disconnectedDeckCount = 0;
  let emptyDeckCount = 0;

  for (const dIdx of deckIndices) {
    const deckRooms = bp.rooms
      .filter((r) => r.floorIndex === dIdx)
      .sort((a, b) => cmpOrdStation(a.id, b.id));
    const deckName = deckNameByIdx.get(dIdx) ?? `Deck ${dIdx}`;
    const connected = connectedDecks.has(dIdx);

    let deckArea = 0;
    let deckOverlaps = 0;
    let minX = Infinity;
    let minY = Infinity;
    let maxX = -Infinity;
    let maxY = -Infinity;

    for (const rm of deckRooms) {
      const w = rm.rect[2] - rm.rect[0];
      const h = rm.rect[3] - rm.rect[1];
      const area = Math.max(0, Math.round(w * h));
      deckArea += area;
      totalFloorAreaM2 += area;
      if (rm.rect[0] < minX) minX = rm.rect[0];
      if (rm.rect[1] < minY) minY = rm.rect[1];
      if (rm.rect[2] > maxX) maxX = rm.rect[2];
      if (rm.rect[3] > maxY) maxY = rm.rect[3];

      if (w < opts.minRoomDimM - 0.01 || h < opts.minRoomDimM - 0.01) {
        degenerateRoomCount++;
        findings.push({
          code: "DEGENERATE_ROOM_SIZE",
          severity: "error",
          autoFixable: true,
          deckIndex: dIdx,
          roomId: rm.id,
          otherRoomId: "",
          message: `Room '${rm.id}' on Deck ${dIdx} is too small (${Math.round(w)}x${Math.round(h)} m < ${opts.minRoomDimM} m minimum).`,
        });
      }
      if (isOffGrid(rm.rect, opts.gridSnapM)) {
        offGridRoomCount++;
        findings.push({
          code: "OFF_GRID_COORDINATES",
          severity: "warn",
          autoFixable: true,
          deckIndex: dIdx,
          roomId: rm.id,
          otherRoomId: "",
          message: `Room '${rm.id}' on Deck ${dIdx} is not snapped to the ${opts.gridSnapM} m architectural grid.`,
        });
      }
    }

    for (let i = 0; i < deckRooms.length; i++) {
      for (let j = i + 1; j < deckRooms.length; j++) {
        const a = deckRooms[i]!;
        const b = deckRooms[j]!;
        const ov = rectsOverlap2D(a.rect, b.rect);
        if (ov.overlap) {
          deckOverlaps++;
          overlapPairCount++;
          findings.push({
            code: "DECK_ROOM_OVERLAP",
            severity: "error",
            autoFixable: true,
            deckIndex: dIdx,
            roomId: a.id,
            otherRoomId: b.id,
            message: `Rooms '${a.id}' and '${b.id}' overlap on Deck ${dIdx} by ${ov.area} m2.`,
          });
        }
      }
    }

    if (deckRooms.length === 0) {
      emptyDeckCount++;
      findings.push({
        code: "EMPTY_DECK",
        severity: "warn",
        autoFixable: false,
        deckIndex: dIdx,
        roomId: "",
        otherRoomId: "",
        message: `Deck ${dIdx} (${deckName}) is declared with 0 rooms.`,
      });
    } else {
      populatedDeckCount++;
      if (!connected) {
        disconnectedDeckCount++;
        findings.push({
          code: "DISCONNECTED_DECK",
          severity: "error",
          autoFixable: true,
          deckIndex: dIdx,
          roomId: deckRooms[0]!.id,
          otherRoomId: "",
          message: `Deck ${dIdx} (${deckName}) has ${deckRooms.length} room(s) unreachable from primary Deck ${primaryDeckIndex}.`,
        });
      }
    }

    decks.push({
      deckIndex: dIdx,
      deckName,
      roomCount: deckRooms.length,
      totalAreaM2: deckArea,
      overlapPairCount: deckOverlaps,
      boundingWidthM: deckRooms.length > 0 ? Math.max(0, Math.round(maxX - minX)) : 0,
      boundingHeightM: deckRooms.length > 0 ? Math.max(0, Math.round(maxY - minY)) : 0,
      connectedToPrimary: connected,
    });
  }

  let crossDeckExitCount = 0;
  let misalignedShaftCount = 0;
  const sortedPairKeys = [...crossDeckPairs.keys()].sort(cmpOrdStation);
  for (const pk of sortedPairKeys) {
    const { a, b } = crossDeckPairs.get(pk)!;
    crossDeckExitCount++;
    const ov = rectsOverlap2D(a.rect, b.rect);
    if (!ov.overlap) {
      misalignedShaftCount++;
      findings.push({
        code: "MISALIGNED_VERTICAL_SHAFT",
        severity: "warn",
        autoFixable: true,
        deckIndex: b.floorIndex,
        roomId: a.id,
        otherRoomId: b.id,
        message: `Vertical transit between '${a.id}' (D${a.floorIndex}) and '${b.id}' (D${b.floorIndex}) has non-overlapping footprints.`,
      });
    }
  }

  findings.sort((a, b) => {
    const sa = a.severity === "error" ? 0 : 1;
    const sb = b.severity === "error" ? 0 : 1;
    if (sa !== sb) return sa - sb;
    const cc = cmpOrdStation(a.code, b.code);
    if (cc !== 0) return cc;
    if (a.deckIndex !== b.deckIndex) return a.deckIndex - b.deckIndex;
    const rc = cmpOrdStation(a.roomId, b.roomId);
    if (rc !== 0) return rc;
    return cmpOrdStation(a.otherRoomId, b.otherRoomId);
  });

  let errorCount = 0;
  let warnCount = 0;
  let autoFixableCount = 0;
  let penalty = 0;
  for (const f of findings) {
    if (f.severity === "error") errorCount++;
    else warnCount++;
    if (f.autoFixable) autoFixableCount++;
    if (f.code === "DECK_ROOM_OVERLAP") penalty += 18;
    else if (f.code === "DEGENERATE_ROOM_SIZE") penalty += 18;
    else if (f.code === "DISCONNECTED_DECK") penalty += 25;
    else if (f.code === "MISALIGNED_VERTICAL_SHAFT") penalty += 10;
    else if (f.code === "OFF_GRID_COORDINATES") penalty += 5;
    else if (f.code === "EMPTY_DECK") penalty += 6;
  }

  const geometryScore = Math.max(0, 100 - Math.min(100, penalty));
  const grade = geoGradeFromScore(geometryScore);
  const ready = errorCount === 0;
  const summary = `Grade ${grade} (${geometryScore}%): ${bp.rooms.length} rooms / ${decks.length} decks | ${overlapPairCount} overlaps, ${disconnectedDeckCount} isolated decks, ${misalignedShaftCount} shaft drift (${errorCount}e/${warnCount}w)`;

  return {
    packId: bp.packId,
    primaryDeckIndex,
    deckCount: decks.length,
    populatedDeckCount,
    roomCount: bp.rooms.length,
    totalFloorAreaM2,
    overlapPairCount,
    degenerateRoomCount,
    offGridRoomCount,
    crossDeckExitCount,
    disconnectedDeckCount,
    misalignedShaftCount,
    emptyDeckCount,
    decks,
    errorCount,
    warnCount,
    autoFixableCount,
    geometryScore,
    grade,
    ready,
    findings,
    summary,
  };
}

/** Rooms that stand outside their hull. */
function strayRooms(doc: JsonValue): number {
  return (extractStationBlueprint(doc)?.atlas?.issues ?? []).filter((i) => i.code === "outside_hull").length;
}

/**
 * 1-click strictly idempotent multi-deck station spatial repair: fixes degenerate
 * or off-grid room bounds, auto-packs overlapping decks without disturbing clean
 * decks, bridges isolated decks with bidirectional lift exits, and aligns cross-deck
 * vertical shafts cleanly via single-room placement or rigid deck translation.
 */
export function autoPackAndRepairStationGeometry(
  doc: JsonValue,
  options?: StationGeometryAuditOptions,
): StationGeometryRepairResult {
  const opts = resolveGeometryOptions(options);
  const beforeReport = auditStationFloorplanGeometry(doc, opts);
  if (beforeReport.autoFixableCount === 0) {
    return {
      doc,
      changed: false,
      fixesApplied: 0,
      repairedRooms: 0,
      packedDecks: 0,
      addedLiftExits: 0,
      alignedShafts: 0,
      actions: [],
      beforeReport,
      afterReport: beforeReport,
    };
  }

  let curDoc = doc;
  let repairedRooms = 0;
  let packedDecks = 0;
  let addedLiftExits = 0;
  let alignedShafts = 0;
  const actions: string[] = [];

  // Pass 1: Repair degenerate room dimensions and snap off-grid room coordinates
  const bp1 = extractStationBlueprint(curDoc);
  if (bp1) {
    const sortedRooms = [...bp1.rooms].sort((a, b) => cmpOrdStation(a.id, b.id));
    const minDim = Math.max(opts.minRoomDimM, opts.gridSnapM);
    for (const rm of sortedRooms) {
      const rawW = rm.rect[2] - rm.rect[0];
      const rawH = rm.rect[3] - rm.rect[1];
      const tooSmall = rawW < opts.minRoomDimM - 0.01 || rawH < opts.minRoomDimM - 0.01;
      const offG = isOffGrid(rm.rect, opts.gridSnapM);
      if (!tooSmall && !offG) continue;

      const x0 = snapToGrid(rm.rect[0], opts.gridSnapM);
      const y0 = snapToGrid(rm.rect[1], opts.gridSnapM);
      let w = Math.max(minDim, snapToGrid(Math.max(rawW, minDim), opts.gridSnapM));
      let h = Math.max(minDim, snapToGrid(Math.max(rawH, minDim), opts.gridSnapM));
      if (w < opts.minRoomDimM) w += opts.gridSnapM;
      if (h < opts.minRoomDimM) h += opts.gridSnapM;
      const candDoc = updateStationRoomRect(curDoc, rm.id, [x0, y0, x0 + w, y0 + h], rm.floorIndex);
      if (strayRooms(candDoc) > strayRooms(curDoc)) continue;
      curDoc = candDoc;
      repairedRooms++;
      actions.push(`Normalized room '${rm.id}' on Deck ${rm.floorIndex} to ${w}x${h} m on ${opts.gridSnapM} m grid.`);
    }
  }

  // Pass 2: Auto-pack decks that have overlapping room rectangles
  const repAfterP1 = auditStationFloorplanGeometry(curDoc, opts);
  for (const d of repAfterP1.decks) {
    if (d.overlapPairCount <= 0) continue;
    const packed = autoArrangeStationDeck(curDoc, d.deckIndex, 0, Math.max(1, opts.gridSnapM));
    if (packed.movedCount > 0) {
      curDoc = packed.doc;
      packedDecks++;
      actions.push(`Auto-packed Deck ${d.deckIndex} (${packed.movedCount} room(s) repositioned with zero overlaps).`);
    }
  }

  // Pass 3: Connect isolated populated decks via bidirectional lift exits
  const repAfterP2 = auditStationFloorplanGeometry(curDoc, opts);
  if (repAfterP2.disconnectedDeckCount > 0) {
    const bp3 = extractStationBlueprint(curDoc);
    if (bp3) {
      const degree = new Map<string, number>();
      for (const e of bp3.exits) {
        const f = stripPackRoomRef(e.from, bp3.packId);
        const t = stripPackRoomRef(e.to, bp3.packId);
        degree.set(f, (degree.get(f) ?? 0) + 1);
        degree.set(t, (degree.get(t) ?? 0) + 1);
      }
      const pickHub = (deckIndex: number) => {
        const list = bp3.rooms
          .filter((r) => r.floorIndex === deckIndex)
          .sort((a, b) => (degree.get(b.id) ?? 0) - (degree.get(a.id) ?? 0) || cmpOrdStation(a.id, b.id));
        return list[0] ?? null;
      };

      const connectedSet = new Set<number>(
        repAfterP2.decks.filter((d) => d.roomCount > 0 && d.connectedToPrimary).map((d) => d.deckIndex),
      );
      const isolatedDecks = repAfterP2.decks
        .filter((d) => d.roomCount > 0 && !d.connectedToPrimary)
        .map((d) => d.deckIndex)
        .sort((a, b) => a - b);

      for (const isoDeck of isolatedDecks) {
        const targetRm = pickHub(isoDeck);
        if (!targetRm || connectedSet.size === 0) continue;
        const anchorDeck = [...connectedSet].sort(
          (a, b) => Math.abs(a - isoDeck) - Math.abs(b - isoDeck) || a - b,
        )[0]!;
        const anchorRm = pickHub(anchorDeck);
        if (!anchorRm) continue;
        const goingUp = isoDeck > anchorDeck;
        curDoc = addStationExit(curDoc, {
          from: anchorRm.id,
          to: targetRm.id,
          forwardName: goingUp ? "up" : "down",
          reverseName: goingUp ? "down" : "up",
          mode: "ladder",
        }).doc;
        connectedSet.add(isoDeck);
        addedLiftExits++;
        actions.push(
          `Connected isolated Deck ${isoDeck} via ladder between '${anchorRm.id}' (D${anchorDeck}) and '${targetRm.id}' (D${isoDeck}).`,
        );
      }
    }
  }

  // Pass 4: Align misaligned cross-deck vertical shafts without creating deck overlaps
  const shiftedDecks = new Set<number>();
  for (let attempt = 0; attempt < 16; attempt++) {
    const repCur = auditStationFloorplanGeometry(curDoc, opts);
    const misFinding = repCur.findings.find((f) => f.code === "MISALIGNED_VERTICAL_SHAFT");
    if (!misFinding) break;
    const bp4 = extractStationBlueprint(curDoc);
    if (!bp4) break;
    const rA = bp4.rooms.find((r) => r.id === misFinding.roomId);
    const rB = bp4.rooms.find((r) => r.id === misFinding.otherRoomId);
    if (!rA || !rB) break;

    const anchor =
      Math.abs(rA.floorIndex - repCur.primaryDeckIndex) <=
      Math.abs(rB.floorIndex - repCur.primaryDeckIndex)
        ? rA
        : rB;
    const mover = anchor === rA ? rB : rA;

    const mw = mover.rect[2] - mover.rect[0];
    const mh = mover.rect[3] - mover.rect[1];
    const ax0 = snapToGrid(anchor.rect[0], opts.gridSnapM);
    const ay0 = snapToGrid(anchor.rect[1], opts.gridSnapM);
    const singleRect: Rect2D = [ax0, ay0, ax0 + mw, ay0 + mh];

    const moverDeckRooms = bp4.rooms.filter((r) => r.floorIndex === mover.floorIndex);
    const singleOverlaps = moverDeckRooms.some(
      (other) => other.id !== mover.id && rectsOverlap2D(singleRect, other.rect).overlap,
    );

    let appliedShift = false;
    if (!singleOverlaps) {
      const candDoc = updateStationRoomRect(curDoc, mover.id, singleRect, mover.floorIndex);
      const candRep = auditStationFloorplanGeometry(candDoc, opts);
      if (
        candRep.misalignedShaftCount < repCur.misalignedShaftCount &&
        candRep.overlapPairCount <= repCur.overlapPairCount &&
        strayRooms(candDoc) <= strayRooms(curDoc)
      ) {
        curDoc = candDoc;
        alignedShafts++;
        appliedShift = true;
        actions.push(
          `Aligned vertical shaft room '${mover.id}' (D${mover.floorIndex}) directly over '${anchor.id}' (D${anchor.floorIndex}).`,
        );
      }
    }

    if (!appliedShift && !shiftedDecks.has(mover.floorIndex)) {
      const dx = snapToGrid(anchor.rect[0] - mover.rect[0], opts.gridSnapM);
      const dy = snapToGrid(anchor.rect[1] - mover.rect[1], opts.gridSnapM);
      if (Math.abs(dx) > 0.01 || Math.abs(dy) > 0.01) {
        let candDoc = curDoc;
        for (const dr of moverDeckRooms) {
          candDoc = updateStationRoomRect(
            candDoc,
            dr.id,
            [dr.rect[0] + dx, dr.rect[1] + dy, dr.rect[2] + dx, dr.rect[3] + dy],
            dr.floorIndex,
          );
        }
        const candRep = auditStationFloorplanGeometry(candDoc, opts);
        if (
          candRep.misalignedShaftCount < repCur.misalignedShaftCount &&
          candRep.overlapPairCount <= repCur.overlapPairCount &&
          strayRooms(candDoc) <= strayRooms(curDoc)
        ) {
          curDoc = candDoc;
          shiftedDecks.add(mover.floorIndex);
          alignedShafts++;
          appliedShift = true;
          actions.push(
            `Translated Deck ${mover.floorIndex} rigidly by (${dx}, ${dy}) m to align lift shaft with '${anchor.id}'.`,
          );
        }
      }
    }

    if (!appliedShift) break;
  }

  const fixesApplied = repairedRooms + packedDecks + addedLiftExits + alignedShafts;
  const changed = fixesApplied > 0;
  const finalDoc = changed ? curDoc : doc;
  const afterReport = auditStationFloorplanGeometry(finalDoc, opts);

  return {
    doc: finalDoc,
    changed,
    fixesApplied,
    repairedRooms,
    packedDecks,
    addedLiftExits,
    alignedShafts,
    actions,
    beforeReport,
    afterReport,
  };
}
