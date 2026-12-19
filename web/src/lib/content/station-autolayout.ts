// Station Deck Auto-Layout (overlap elimination), Architectural Wing Stamp
// Templates, and Standalone Technical Floorplan SVG Exporter (Content Studio PR 27).
import type { JsonValue } from "../proto";
import {
  type Rect2D,
  type StationBlueprint,
  addStationExit,
  addStationRoom,
  addStationStorefrontItem,
  extractStationBlueprint,
  snapToGrid,
  updateStationRoomRect,
} from "./station-layout-editor";

export type StationWingKind = "market_wing" | "dock_airlock" | "repair_bay" | "hab_quarters";

export interface WingStampResult {
  doc: JsonValue;
  createdRoomIds: string[];
  createdExitCount: number;
  createdManifoldId: string | null;
}

/**
 * Rearrange every room on `deckIndex` into clean, non-overlapping rows snapped
 * to `gridSize` (sorted by exit connectivity so central hubs sit first).
 */
function stripPackRoomRef(raw: string, packId: string): string {
  if (!raw) return "";
  const prefix = packId ? `${packId}.` : "";
  if (prefix && raw.startsWith(prefix)) return raw.slice(prefix.length);
  const idx = raw.lastIndexOf(".room.");
  return idx >= 0 ? raw.slice(idx + 1) : raw;
}

export function autoArrangeStationDeck(
  doc: JsonValue,
  deckIndex: number,
  gapM = 5,
  gridSize = 5,
  maxRowWidthM = 110,
): { doc: JsonValue; movedCount: number } {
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

  let nextDoc = doc;
  let cursorX = 0;
  let cursorY = 0;
  let rowHeight = 0;
  let movedCount = 0;

  for (const rm of ordered) {
    const w = Math.max(10, Math.round(rm.rect[2] - rm.rect[0]));
    const h = Math.max(10, Math.round(rm.rect[3] - rm.rect[1]));
    if (cursorX > 0 && cursorX + w > maxRowWidthM) {
      cursorX = 0;
      cursorY = snapToGrid(cursorY + rowHeight + gapM, Math.max(1, gridSize));
      rowHeight = 0;
    }
    const x0 = snapToGrid(cursorX, Math.max(1, gridSize));
    const y0 = snapToGrid(cursorY, Math.max(1, gridSize));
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
 * Stamp a pre-wired, overlap-free architectural wing onto `deckIndex` (anchored
 * cleanly to the right of existing rooms) and connect it to `anchorRoomId` if given.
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

  const deckRooms = bp.rooms.filter((r) => r.floorIndex === deckIndex);
  const originX =
    deckRooms.length > 0
      ? snapToGrid(Math.max(...deckRooms.map((r) => r.rect[2])) + 10, 5)
      : 0;
  const originY = deckRooms.length > 0 ? snapToGrid(Math.min(...deckRooms.map((r) => r.rect[1])), 5) : 0;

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
        markers: ["port.dock"],
        details: {
          clamps: "Hydraulic mooring jaws scarred by repeated freighter berthings.",
          collar: "A ribbed pressure sleeve bolted to the outer station flange.",
        },
      },
      {
        name: "Pressure Lock",
        shortDesc: "Dual-bulkhead airlock vestibule.",
        desc: "Green pressure gauges and steel deck grates separate the gantry from the concourse.",
        dx: 30,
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
        dx: 30,
        dy: 20,
        w: 20,
        h: 15,
        access: "staff",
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
        dx: 30,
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
        dy: 20,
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
        dx: 30,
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
        dy: 20,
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
        dx: 35,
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
        dy: 20,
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
      curDoc = addStationExit(curDoc, { from: fromId, to: toId, forwardName: fwd }).doc;
      curDoc = addStationExit(curDoc, { from: toId, to: fromId, forwardName: rev }).doc;
      createdExitCount += 2;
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
            : "arcade";
    curDoc = addStationExit(curDoc, {
      from: anchorRoomId,
      to: createdRoomIds[0],
      forwardName: wingLabel,
    }).doc;
    curDoc = addStationExit(curDoc, {
      from: createdRoomIds[0],
      to: anchorRoomId,
      forwardName: "main",
    }).doc;
    createdExitCount += 2;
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
