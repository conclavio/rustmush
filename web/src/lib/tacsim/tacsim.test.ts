// @vitest-environment jsdom
//
// Unit & component integration tests for Track 4A (Web 3D Station/Ship Spatial
// Engine, `port.trade` Quote-to-Accept state machine, and Svelte 5 Port Modals).

import { readdirSync, readFileSync } from "node:fs";
import { resolve } from "node:path";
import { fireEvent, render, screen, within } from "@testing-library/svelte";
import { tick } from "svelte";
import * as THREE from "three";
import { describe, expect, it, vi } from "vitest";

import Game from "../../components/Game.svelte";
import QuarryScreen from "../../components/QuarryScreen.svelte";
import RoomBand from "../../components/RoomBand.svelte";
import SheetPanel from "../../components/SheetPanel.svelte";
// The deck fetches its windows when one first opens: here they are loaded with the file.
import "../../components/TacsimPortModals.svelte";
import TacsimSceneDeck from "../../components/TacsimSceneDeck.svelte";
import { GameApp } from "../game.svelte";
import type { Envelope, OutputEvent, RoomView } from "../proto";
import {
  PACK_IN_FLIGHT_TIMEOUT_MS,
  PACK_MAX_RETRIES,
  PACK_RETRY_BASE_DELAY_MS,
  TacsimPortStore,
} from "../stores/tacsim.svelte";
import type { WebSocketLike } from "../ws";
import {
  isBackgroundUiQuery,
  sanitizeChatOfferProse,
  shouldAlwaysShowSysInScrollback,
} from "./chatOffers";
import {
  atlasToWorldPos,
  buildFallbackFreeport,
  classifyStationDesk,
  computeDoorwaysAndStairs,
  computeInterFloorStairPlacement,
  computeNextQuestExitBreadcrumb,
  computeRightHandedMoveDelta,
  contextualQuickActions,
  decodeTacsimRoomAmbient,
  filterVisibleRoomActors,
  findShipExitPath,
  findStationExitPath,
  formatShipTraversalCommand,
  formatStationExitCommand,
  getFloorElevationY,
  normalizePortVenueTarget,
  parseNeighborhoodPack,
  parseShipUnitJson,
  resolveDynamicDockTarget,
  RoomBoundNavWalker,
  tryFindContainingCompartment,
  tryFindContainingRoomWithHysteresis,
  worldToAtlas2D,
} from "./spatial";
import {
  applyNpcAddressPrefill,
  beginOneClickBuy,
  classifyFlipBurnPhase,
  classifyInventoryCategory,
  computeCorridorLightLagSeconds,
  computeMaxFitQuantity,
  computeProfitableCorridorLoad,
  computeRouteSupplyTopUps,
  computeSellableCargoOffers,
  computeTradeStateDeltas,
  computeVendorQuickBuyPlan,
  CORRIDOR_DESTINATIONS,
  decodePortTradeFeed,
  emptyPortTradeSnapshot,
  estimateDestinationCargoPayout,
  extractActiveRoomNpcChips,
  formatBulletinAgeSummary,
  formatBulletinResaleHint,
  formatCorridorPlanCommand,
  formatLightLagText,
  formatRealTransitDuration,
  getAllStowedItems,
  getBestBulletinBid,
  getBulletinQuotesForGood,
  getCorridorMarginHint,
  getOwnedQuantity,
  parseGoodsJson,
  pickBestFundedVendorBid,
  pickCheapestVendorAsk,
  PORT_TRADE_FEED,
  resolvePendingQuoteFromFeed,
  resolveUnambiguousNpcAddressName,
  supportsKirkwoodViaOption,
  TACSIM_CONTENT_FEED,
} from "./tradePlans";
import {
  computeOrbitalMiningCollarState,
  decodeSpaceFireFeed,
  evaluateOrbitalDroneBayGuard,
  formatHeldLockSummary,
  formatMountAtLockEffect,
  formatMountMeta,
  formatMountStateLabel,
  isOrbitalRockBloomRisk,
  pickNextOrbitalRock,
  rankOrbitalClusterAssays,
} from "./space-fire";
import { combatRow, OWN_SHIP, rowShip } from "./combatRow.fixture";
import { computeProceduralWaveformSamples } from "./audio";
import ContextActionBar from "../../components/ContextActionBar.svelte";
import {
  applyFluidLocomotionPose,
  computeQuestWayfinderPoints,
  computeShipCompartmentSpawnOffset,
  computeShipQuestWayfinderPoints,
  createArticulatedSuitRig,
  detectAddressedColleagueId,
  formatActorInteractPrompt,
  inferAvatarEmoteFromCommand,
  lerpAngleShortestRad,
  TacsimStage3D,
} from "./stage3d";

const REPO_ROOT = resolve(__dirname, "../../../..");

function readRepoContent(relUnderTacsimContent: string): string {
  return readFileSync(
    resolve(REPO_ROOT, "crates/tacsim/content", relUnderTacsimContent),
    "utf-8",
  );
}

class FakeSocket implements WebSocketLike {
  readyState = 0;
  sent: string[] = [];
  onopen: (() => void) | null = null;
  onclose: ((ev: { code: number; wasClean: boolean }) => void) | null = null;
  onerror: (() => void) | null = null;
  onmessage: ((ev: { data: unknown }) => void) | null = null;

  constructor(public url: string) {}
  send(data: string): void {
    this.sent.push(data);
  }
  close(code = 1000): void {
    this.readyState = 3;
    this.onclose?.({ code, wasClean: true });
  }
  deliver(event: OutputEvent, seq: number): void {
    const env = { seq, ts: 1756300000000 + seq, ...event } as Envelope;
    this.onmessage?.({ data: JSON.stringify(env) });
  }
}

HTMLDialogElement.prototype.showModal ??= function (this: HTMLDialogElement) {
  this.open = true;
};
HTMLDialogElement.prototype.close ??= function (this: HTMLDialogElement) {
  this.open = false;
};

/** B-319: a clipboard that refuses the first copy, so the text is shown, and takes the next. */
async function refuseOneCopy(button: HTMLElement, text?: string): Promise<void> {
  const writeText = vi.fn().mockRejectedValueOnce(new Error("denied")).mockResolvedValue(undefined);
  Object.defineProperty(navigator, "clipboard", { value: { writeText }, configurable: true });
  await fireEvent.click(button);
  const shown = (await screen.findByLabelText("text to copy")) as HTMLTextAreaElement;
  expect(shown.value).toBe(text ?? writeText.mock.calls[0]?.[0]);
  shown.closest("dialog")!.dispatchEvent(new Event("close"));
  await vi.waitFor(() => expect(shown.isConnected).toBe(false));
}

describe("Track 4A spatial pack parsers & BFS navigation", () => {
  it("parses real Ceres Freeport, Dray, and Dray-P packs and resolves multi-hop BFS paths", () => {
    const ceresJson = readRepoContent("atlas/neighborhood.ceres_freeport.json");
    const ceres = parseNeighborhoodPack(ceresJson, "neighborhood.ceres_freeport");
    expect(ceres.rooms.size).toBeGreaterThanOrEqual(12);
    expect(ceres.rooms.has("room.c01_berth_gallery")).toBe(true);
    expect(ceres.rooms.has("room.c03_arrivals")).toBe(true);

    const { horizontalDoors, verticalDoors, interFloorExits } = computeDoorwaysAndStairs(ceres);
    expect(horizontalDoors.length + verticalDoors.length).toBeGreaterThan(5);
    expect(interFloorExits.length).toBeGreaterThan(0);

    // Multi-hop BFS from Berth Gallery to Exchange Hall
    const stationPath = findStationExitPath(
      ceres,
      "room.c01_berth_gallery",
      "room.c07_exchange",
    );
    expect(stationPath.length).toBeGreaterThanOrEqual(2);
    expect(stationPath[stationPath.length - 1]?.targetRoom).toBe("room.c07_exchange");

    // Right-handed atlasToWorldPos / worldToAtlas2D (`W3D-C2`: East=+X, North=-Z)
    const arrivals = ceres.rooms.get("room.c03_arrivals")!;
    const elev = ceres.floors.get(arrivals.floorIndex)?.zOffsetM ?? 6;
    const probePos = atlasToWorldPos(
      arrivals.maxX + 0.5,
      elev,
      (arrivals.minY + arrivals.maxY) * 0.5,
      -160,
      -150,
    );
    const back = worldToAtlas2D(probePos.x, probePos.z, -160, -150);
    expect(back.x).toBeCloseTo(arrivals.maxX + 0.5, 5);
    expect(back.y).toBeCloseTo((arrivals.minY + arrivals.maxY) * 0.5, 5);
    // North (+ay) maps to -Z, East (+ax) maps to +X
    const northPos = atlasToWorldPos(150, elev, 180, -160, -150);
    const southPos = atlasToWorldPos(150, elev, 120, -160, -150);
    expect(northPos.z).toBeLessThan(southPos.z);

    // Right-handed camera strafing (`W3D-C2`):
    // Facing North (`camYawRad = Math.PI`, Forward = -Z), pressing D (`rightIn = +1`) moves +X (East / screen-right).
    const strafeRightFacingNorth = computeRightHandedMoveDelta(Math.PI, 0, 1, 5, 1);
    expect(strafeRightFacingNorth.dx).toBeCloseTo(5, 5);
    expect(strafeRightFacingNorth.dz).toBeCloseTo(0, 5);
    // Facing South (`camYawRad = 0`, Forward = +Z), pressing D (`rightIn = +1`) moves -X (screen-right).
    const strafeRightFacingSouth = computeRightHandedMoveDelta(0, 0, 1, 5, 1);
    expect(strafeRightFacingSouth.dx).toBeCloseTo(-5, 5);
    expect(strafeRightFacingSouth.dz).toBeCloseTo(0, 5);

    // Hysteresis keeps current room across a 0.5 m doorway threshold band
    const held = tryFindContainingRoomWithHysteresis(
      ceres,
      probePos,
      -160,
      -150,
      "room.c03_arrivals",
      0.85,
    );
    expect(held).toBe("room.c03_arrivals");

    // Dray & Dray-P 3-deck ship interior + Vehicle Bay `+tv/bay in`
    const dray = parseShipUnitJson(readRepoContent("units/dray.json"), "tacsim.unit.dray");
    expect(dray.compartments.has("airlock")).toBe(true);
    expect(dray.compartments.has("bridge")).toBe(true);
    expect(dray.compartments.has("hold")).toBe(true);

    // W3D-H7: vertical hysteresis must not shadow bridge (+1.8) with passage, or passage (-1.6) with hold
    expect(tryFindContainingCompartment(dray, { x: 0, y: 1.8, z: 7.0 }, "passage", 0.55)).toBe("bridge");
    expect(tryFindContainingCompartment(dray, { x: 0, y: -1.6, z: 2.0 }, "hold", 0.55)).toBe("passage");
    expect(tryFindContainingCompartment(dray, { x: 0, y: -5.3, z: 2.0 }, "passage", 0.55)).toBe("hold");

    const drayP = parseShipUnitJson(readRepoContent("units/dray_p.json"), "tacsim.unit.dray_p");
    expect(drayP.compartments.has("bay")).toBe(true);
    const bayPath = findShipExitPath(drayP, "airlock", "bay");
    expect(bayPath.length).toBeGreaterThanOrEqual(3);
    expect(bayPath[bayPath.length - 1]).toEqual({
      command: "+tv/bay in",
      targetCompartment: "bay",
    });
  });

  it("W3D-H3 & W3D-M6: places inter-floor stairs inside both upper and lower footprints and classifies non-Ceres desks", () => {
    const multiFloorPorts = [
      "neighborhood.aitken_highport.json",
      "neighborhood.ceres_freeport.json",
      "neighborhood.stickney_yards.json",
      "neighborhood.voltaire_anchorage.json",
      "neighborhood.ligeia_terminal.json",
    ];
    for (const file of multiFloorPorts) {
      const packId = file.replace(/\.json$/, "");
      const pack = parseNeighborhoodPack(readRepoContent(`atlas/${file}`), packId);
      for (const ex of pack.exits) {
        const rA = pack.rooms.get(ex.fromRoom);
        const rB = pack.rooms.get(ex.toRoom);
        if (!rA || !rB || rA.floorIndex === rB.floorIndex) continue;
        const st = computeInterFloorStairPlacement(pack, ex);
        expect(st).not.toBeNull();
        const upper = pack.rooms.get(st!.upperRoomId)!;
        const lower = pack.rooms.get(st!.lowerRoomId)!;
        expect(upper.floorIndex).toBeGreaterThan(lower.floorIndex);
        // Entire stair cutout must lie strictly inside BOTH upper and lower rooms!
        expect(st!.cutMinAx).toBeGreaterThanOrEqual(upper.minX);
        expect(st!.cutMaxAx).toBeLessThanOrEqual(upper.maxX);
        expect(st!.cutMinAy).toBeGreaterThanOrEqual(upper.minY);
        expect(st!.cutMaxAy).toBeLessThanOrEqual(upper.maxY);
        expect(st!.cutMinAx).toBeGreaterThanOrEqual(lower.minX);
        expect(st!.cutMaxAx).toBeLessThanOrEqual(lower.maxX);
        expect(st!.cutMinAy).toBeGreaterThanOrEqual(lower.minY);
        expect(st!.cutMaxAy).toBeLessThanOrEqual(lower.maxY);
      }
    }

    // W3D-M6: parseNeighborhoodPack preserves manifest.id (not bare "neighborhood"), Ceres registry
    // gets Co-op desk, Aitken registry does NOT, and Stickney/Voltaire/Ligeia desks resolve.
    const ceres = parseNeighborhoodPack(readRepoContent("atlas/neighborhood.ceres_freeport.json"));
    expect(ceres.packId).toBe("neighborhood.ceres_freeport");
    expect(classifyStationDesk(ceres.packId, ceres.rooms.get("room.c05_registry")!)?.deskKey).toBe("ui:open_coop");
    expect(normalizePortVenueTarget("neighborhood")).toBeNull();

    const aitken = parseNeighborhoodPack(readRepoContent("atlas/neighborhood.aitken_highport.json"));
    expect(aitken.packId).toBe("neighborhood.aitken_highport");
    const aitkenReg = classifyStationDesk(aitken.packId, aitken.rooms.get("room.l05_registry")!);
    expect(aitkenReg?.deskKey).toBe("ui:open_sailing");
    expect(aitkenReg?.title).not.toContain("Co-op");

    const stickney = parseNeighborhoodPack(readRepoContent("atlas/neighborhood.stickney_yards.json"));
    expect(stickney.packId).toBe("neighborhood.stickney_yards");
    expect(classifyStationDesk(stickney.packId, stickney.rooms.get("room.p05_harbourmaster")!)?.deskKey).toBe("ui:open_sailing");
    expect(classifyStationDesk(stickney.packId, stickney.rooms.get("room.p09_commissary")!)?.deskKey).toBe("ui:open_trade");

    const voltaire = parseNeighborhoodPack(readRepoContent("atlas/neighborhood.voltaire_anchorage.json"));
    expect(voltaire.packId).toBe("neighborhood.voltaire_anchorage");
    expect(classifyStationDesk(voltaire.packId, voltaire.rooms.get("room.d05_harbourmaster")!)?.deskKey).toBe("ui:open_sailing");
    expect(classifyStationDesk(voltaire.packId, voltaire.rooms.get("room.d09_commissary")!)?.deskKey).toBe("ui:open_trade");

    const ligeia = parseNeighborhoodPack(readRepoContent("atlas/neighborhood.ligeia_terminal.json"));
    expect(ligeia.packId).toBe("neighborhood.ligeia_terminal");
    expect(classifyStationDesk(ligeia.packId, ligeia.rooms.get("room.t11_bunkering")!)?.deskKey).toBe("ui:open_trade");
  });

  it("W3D-H6: maps surface 'ground' to floorIndex 0 (elevation 0m) on real neighborhood.ooc_area.json", () => {
    const oocJson = readFileSync(
      resolve(REPO_ROOT, "crates/mush-atlas/content/neighborhood.ooc_area.json"),
      "utf-8",
    );
    const ooc = parseNeighborhoodPack(oocJson, "neighborhood.ooc_area");
    for (const roomId of ["room.welcome_hall", "room.simulator_lobby", "room.sim_red", "room.sim_blue", "room.bus_stop"]) {
      const r = ooc.rooms.get(roomId);
      expect(r, `expected ${roomId}`).toBeDefined();
      expect(r!.floorIndex).toBe(0);
      expect(getFloorElevationY(ooc, r!.floorIndex)).toBe(0);
    }
  });

  it("W3D-H5 & W3D-L4: decodes live RoomView.ambient.occupants.{npcs,dormant,players,things} and tac.hull_id", () => {
    // Matches `crates/mush-npc/src/module.rs:4570-4589` and `crates/tacsim/src/port/ship.rs:1455-1507`
    const view: RoomView = {
      id: "#101",
      name: "Visiting Berth Gallery",
      desc: [{ text: "Floodlit gallery." }],
      exits: [],
      contents: [
        { id: "#10", name: "Self Pilot" },
        { id: "#22", name: "Maya Vance" },
        { id: "#44", name: "Ilse Oduya-Brandt" },
        { id: "#77", name: "Dormant Extra" },
        { id: "#88", name: "Mooring Bollard" },
        { id: "#99", name: "Salt Moth" },
      ],
      ambient: {
        occupants: {
          players: ["#10", "#22"],
          npcs: ["#44"],
          dormant: ["#77"],
          things: ["#88", "#99"],
        },
        atlas: { pack: "neighborhood.ceres_freeport", entry: "room.c01_berth_gallery" },
        tacsim: {
          mode: "berth_gallery",
          port_entry: "ceres_port",
          docked_count: 1,
          own_hull: "#99",
          own_hull_name: "Salt Moth",
          own_hull_docked_here: true,
        },
      },
    };
    const dec = decodeTacsimRoomAmbient(view);
    expect(dec.hasOccupantsManifest).toBe(true);
    expect(dec.dormantNpcIds.has("#77")).toBe(true);
    expect(dec.thingIds.has("#88")).toBe(true);
    const actors = filterVisibleRoomActors(view, dec, "#10", null);
    // Other player #22 MUST render in Berth Gallery; dormant #77 & Thing #88/#99 must NOT!
    expect(actors.map((a) => a.id)).toEqual(["#22", "#44"]);
    expect(actors[0]?.isNpc).toBe(false);
    expect(actors[1]?.isNpc).toBe(true);

    // Ship interior ambient carries `hull_id` (`W3D-L4`)
    const shipDec = decodeTacsimRoomAmbient({
      id: "#802",
      name: "Salt Moth - Bridge",
      desc: [],
      exits: [],
      contents: [],
      ambient: {
        tacsim: {
          mode: "interior",
          hull_id: "#99",
          hull_name: "Salt Moth",
          unit: "tacsim.unit.dray",
          room: "bridge",
          docked: false,
        },
      },
    });
    expect(shipDec.hullId).toBe("#99");
  });
});

describe("Corridor destinations (48e L8, clients:G7)", () => {
  it("offers exactly the lane's venue words", () => {
    const lane = JSON.parse(readRepoContent("lane/ceres_phobos.json")) as {
      entries: Record<string, { kind: string; def: Record<string, any> }>;
    };
    const venues = Object.values(lane.entries)
      .filter((e) => e.kind === "port")
      .map((e) => e.def["venue"] as string)
      .sort();
    expect(CORRIDOR_DESTINATIONS.map((d) => d.id).sort()).toEqual(venues);
  });
});

describe("Track 4A port.trade Quote-to-Accept & Svelte 5 Scene UI", () => {
  it("C-19 & W3D-H4 & H-40: decodes LIVE client_sync.rs port.trade schema (berth, open_quotes, stowage.items, next_after)", () => {
    const goods = parseGoodsJson(readRepoContent("market/goods.json"));
    expect(goods.size).toBeGreaterThanOrEqual(6);

    // Exact live JSON shape emitted by `crates/tacsim/src/client_sync.rs:1206-1347`
    // and `crates/tacsim/src/port/ship.rs:1639-1773`.
    const feed1 = decodePortTradeFeed(
      {
        schema: { id: "port.trade", version: 1 },
        enabled: true,
        venue: "ceres",
        port_name: "Ceres Freeport",
        aboard_docked_port: null,
        balance_minor: 50_000,
        balance_text: "500.00cr",
        listings: [
          {
            id: 41,
            side: "ask",
            good: "volatiles",
            good_label: "water ice",
            vendor_name: "Occator Ice",
            is_personal: false,
            funded: true,
            unit_price_minor: 10_000,
            price_text: "100.00cr",
            available_qty: 80,
          },
          {
            id: 52,
            side: "bid",
            good: "metals",
            good_label: "metal concentrate",
            vendor_name: "Freeport Works",
            is_personal: false,
            funded: true,
            unit_price_minor: 22_000,
            price_text: "220.00cr",
            available_qty: 40,
          },
        ],
        next_after: 52,
        open_quotes: [],
        ship: {
          hull_id: "#99",
          hull_name: "Salt Moth",
          mark: "CF-DR-01",
          unit: "tacsim.unit.dray",
          class: "Dray",
          docked: true,
          port: "ceres_port",
          standing: "charter",
          sales: 2,
          buyout_minor: 150_000,
          buyout_text: "1500.00cr",
          stowage: {
            cargo_kg: 10_000,
            cargo_limit_kg: 100_000,
            cargo_l: 14_000,
            cargo_limit_l: 120_000,
            tank_kg: 40_000,
            tank_limit_kg: 80_000,
            stores_days: 30,
            stores_limit_days: 120,
            items: [{ good: "volatiles", qty: 10 }],
          },
        },
        berth: {
          port_entry: "ceres_port",
          docked_count: 2,
          docked_hulls: [
            { id: "#99", name: "Salt Moth", mark: "CF-DR-01", unit: "tacsim.unit.dray" },
            { id: "#104", name: "Copper Lantern", mark: "CF-DR-02", unit: "tacsim.unit.dray" },
          ],
          own_hull: "#99",
          own_hull_name: "Salt Moth",
          own_hull_docked_here: true,
        },
        simulator: {
          room: "lobby",
          in_pod: false,
          match_state: "staging",
          ai_fill: 4,
          my_team: "red",
          my_unit: "tacsim.unit.line_tank",
          slots: [
            { team: "red", index: 1, pilot: "#10", pilot_name: "Pilot", unit: "tacsim.unit.line_tank", seated: true },
          ],
        },
      },
      goods,
      emptyPortTradeSnapshot(),
    );

    expect(feed1.venueId).toBe("ceres");
    expect(feed1.portName).toBe("Ceres Freeport");
    expect(feed1.creditsMinor).toBe(50_000);
    expect(feed1.creditsText).toBe("500.00cr");
    expect(feed1.hasMore).toBe(true);
    expect(feed1.nextAfterId).toBe(52);
    expect(feed1.hullId).toBe("#99");
    expect(feed1.hullName).toBe("Salt Moth");
    expect(feed1.stowage.cargoMaxKg).toBe(100_000);
    expect(feed1.stowage.propellantMaxKg).toBe(80_000);
    expect(feed1.stowage.provisionsMaxCrewDays).toBe(120);
    expect(feed1.stowage.cargoLines).toHaveLength(1);
    expect(feed1.stowage.cargoLines[0]?.good).toBe("volatiles");
    expect(feed1.stowage.cargoLines[0]?.qty).toBe(10);
    expect(feed1.berth?.dockedHulls).toHaveLength(2);
    expect(feed1.berth?.dockedHulls[1]?.name).toBe("Copper Lantern");
    expect(feed1.simulator?.slots).toHaveLength(1);

    expect(feed1.asks).toHaveLength(1);
    expect(feed1.bids).toHaveLength(1);
    const ask = feed1.asks[0]!;
    expect(ask.itemName).toBe("water ice");
    expect(ask.vendorName).toBe("Occator Ice");
    expect(ask.quantity).toBe(80);
    // 500 Cr / 100 Cr per t = 5 t affordable
    expect(computeMaxFitQuantity(ask, goods, feed1.stowage, feed1.creditsMinor)).toBe(5);

    const started = beginOneClickBuy(ask, 4, 1_000)!;
    expect(started.quoteCommand).toBe("+market/quote 41=4");

    // Live `open_quotes` key with `quote_id` & `quantity` auto-accepts when <= maxUnitPriceMinor
    const withGoodQuote = decodePortTradeFeed(
      {
        open_quotes: [
          {
            quote_id: 901,
            listing_id: 41,
            good: "volatiles",
            market: "ceres",
            quantity: 4,
            unit_price_minor: 10_000,
            total_minor: 40_000,
          },
        ],
      },
      goods,
      feed1,
    );
    const okRes = resolvePendingQuoteFromFeed(withGoodQuote, started.latch, 1_500);
    expect(okRes.acceptCommand).toBe("+market/accept 901");
    expect(okRes.priceWarning).toBeNull();

    // Quote whose price moved above maxUnitPriceMinor refuses auto-accept and warns
    const withMovedQuote = decodePortTradeFeed(
      {
        open_quotes: [
          { quote_id: 902, listing_id: 41, quantity: 4, unit_price_minor: 13_500, total_minor: 54_000 },
        ],
      },
      goods,
      feed1,
    );
    const warnRes = resolvePendingQuoteFromFeed(withMovedQuote, started.latch, 1_500);
    expect(warnRes.acceptCommand).toBeNull();
    expect(warnRes.priceWarning).toContain("Quote #902 moved");

    // H-40 & 48e L8 (clients:G7): all 13 canonical corridor venue IDs (doc 50 cut OP.1 adds
    // isidis) and dynamic dock target
    expect(CORRIDOR_DESTINATIONS.map((d) => d.id)).toEqual([
      "ceres",
      "deimos",
      "isidis",
      "luna",
      "stickney",
      "titan",
      "ahuna",
      "commons",
      "juling",
      "kerwan",
      "occator",
      "rheasilvia",
      "urvara",
    ]);
    expect(resolveDynamicDockTarget({ cockpitSiteId: "stickney_yards" })).toBe("stickney");
    expect(resolveDynamicDockTarget({ stationPackId: "neighborhood.aitken_highport" })).toBe("luna");
    expect(resolveDynamicDockTarget({ stationPackId: "neighborhood.freeport_commons" })).toBe("commons");
    expect(resolveDynamicDockTarget({ stationPackId: "neighborhood.rheasilvia_commons" })).toBe("rheasilvia");
    expect(resolveDynamicDockTarget({ selectedDestination: "titan" })).toBe("titan");
    const helmActions = contextualQuickActions("bridge", true, true, "stickney");
    expect(helmActions.some((a) => a.action === "+helm/dock stickney")).toBe(true);
  });

  it("decodes a real port.trade frame, computes MAX FIT, and guards 1-click Quote-to-Accept", () => {
    const goods = parseGoodsJson(readRepoContent("market/goods.json"));
    expect(goods.size).toBeGreaterThanOrEqual(6);

    // 48e L8 (clients:G2): a frame the server built, held to the live shape by
    // tacsim's `port_trade_frame_matches_the_clients_shared_fixture`.
    const frame = JSON.parse(
      readFileSync(resolve(REPO_ROOT, "web/src/lib/fixtures/port/port_trade.json"), "utf-8"),
    ) as Record<string, any>;
    const listings = frame.listings as Array<Record<string, any>>;
    const askRow = listings.find((r) => r.side === "ask")!;
    const bidRow = listings.find((r) => r.side === "bid")!;
    const stow = frame.ship.stowage as Record<string, any>;

    const feed1 = decodePortTradeFeed(frame, goods, emptyPortTradeSnapshot());
    expect(feed1.creditsMinor).toBe(frame.balance_minor);
    expect(feed1.creditsText).toBe(frame.balance_text);
    expect(feed1.portName).toBe(frame.port_name);
    expect(feed1.asks.length + feed1.bids.length).toBe(listings.length);
    expect(feed1.bids.length).toBeGreaterThan(0);
    const ask = feed1.asks.find((a) => a.listingId === askRow.id)!;
    expect(ask.quantity).toBe(askRow.available_qty);
    expect(ask.itemName).toBe(askRow.good_label);
    expect(ask.vendorName).toBe(askRow.vendor_name);
    expect(feed1.bids.find((b) => b.listingId === bidRow.id)?.quantity).toBe(bidRow.available_qty);
    expect(feed1.quotes.map((q) => q.quoteId)).toEqual(
      (frame.open_quotes as Array<Record<string, any>>).map((q) => q.quote_id),
    );
    expect(feed1.hullName).toBe(frame.ship.hull_name);
    expect(feed1.hullId).toBe(frame.ship.hull_id);
    expect(feed1.stowage.cargoMaxKg).toBe(Math.max(1, stow.cargo_limit_kg));
    expect(feed1.stowage.cargoMaxL).toBe(Math.max(1, stow.cargo_limit_l));
    expect(feed1.stowage.propellantMaxKg).toBe(Math.max(1, stow.tank_limit_kg));
    expect(feed1.stowage.provisionsMaxCrewDays).toBe(stow.stores_limit_days);
    expect(feed1.stowage.cargoLines.map((l) => [l.good, l.qty])).toEqual(
      (stow.items as Array<Record<string, any>>).map((i) => [i.good, i.qty]),
    );
    expect(feed1.hasMore).toBe(frame.next_after !== null);
    expect(feed1.nextAfterId).toBe(frame.next_after);

    // MAX FIT: the wallet bounds it at floor(balance / price), the listing at its stock.
    const expectFit = Math.max(
      1,
      Math.min(ask.quantity, Math.floor(feed1.creditsMinor / ask.unitPriceMinor)),
    );
    expect(computeMaxFitQuantity(ask, goods, feed1.stowage, feed1.creditsMinor)).toBeLessThanOrEqual(
      expectFit,
    );

    const started = beginOneClickBuy(ask, 4, 1_000, feed1.quotes)!;
    expect(started.quoteCommand).toBe(`+market/quote ${ask.listingId}=4`);

    // Matching quote at <= maxUnitPriceMinor auto-accepts
    const quoteRow = (price: number, id: number) => ({
      open_quotes: [
        { quote_id: id, listing_id: ask.listingId, quantity: 4, unit_price_minor: price, total_minor: price * 4 },
      ],
    });
    const withGoodQuote = decodePortTradeFeed(quoteRow(ask.unitPriceMinor, 901), goods, feed1);
    const okRes = resolvePendingQuoteFromFeed(withGoodQuote, started.latch, 1_500);
    expect(okRes.acceptCommand).toBe("+market/accept 901");
    expect(okRes.priceWarning).toBeNull();

    // Quote whose price moved above maxUnitPriceMinor refuses auto-accept and warns
    const withMovedQuote = decodePortTradeFeed(quoteRow(ask.unitPriceMinor + 3_500, 902), goods, feed1);
    const warnRes = resolvePendingQuoteFromFeed(withMovedQuote, started.latch, 1_500);
    expect(warnRes.acceptCommand).toBeNull();
    expect(warnRes.priceWarning).toContain("Quote #902 moved");
  });

  it("mounts TacsimSceneDeck & Port Exchange modal inside Game without breaking the single command box", async () => {
    let ws: FakeSocket | null = null;
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (url) => (ws = new FakeSocket(url)),
      random: () => 1,
    });
    app.client.connect("tok", "7");
    const socket = ws as unknown as FakeSocket;
    socket.readyState = 1;
    socket.onopen?.();
    socket.deliver(
      {
        t: "hello",
        d: {
          proto: 1,
          server: "test",
          features: [],
          panels: [PORT_TRADE_FEED, TACSIM_CONTENT_FEED, "space.cockpit", "space.holotank"],
        },
      } as OutputEvent,
      0,
    );

    render(Game, { props: { app } });
    await tick();

    // Deliver a Ceres Exchange room view
    socket.deliver(
      {
        t: "room",
        d: {
          id: "#107",
          name: "Exchange Hall",
          desc: [{ text: "Busy commodity floor." }],
          contents: [],
          exits: [],
          ambient: {
            atlas: { pack: "neighborhood.ceres_freeport", entry: "room.c07_exchange", surface: "station" },
          },
        },
      } as OutputEvent,
      1,
    );
    await tick();

    // Port toolbar renders with `3D VIEW` and `Port Exchange` quick action
    const exchBtn = screen.getByRole("button", { name: "Port Exchange" });
    await fireEvent.click(exchBtn);
    await tick();

    expect(app.tacsim.activeModal).toBe("trade");
    // Single `"command input"` invariant still holds even with Port Exchange open!
    expect(screen.getAllByRole("textbox", { name: "command input" })).toHaveLength(1);

    // Narrative speech populates `actorSpeech` for 3D billboards
    socket.deliver(
      {
        t: "narrative",
        d: {
          kind: "say",
          actor: { id: "#44", name: "Margit Søndergaard" },
          text: [{ text: "Concentrate bids are firm today." }],
        },
      } as OutputEvent,
      2,
    );
    expect(app.tacsim.actorSpeech["#44"]?.text).toBe("Concentrate bids are firm today.");

    // Bridge Helm visor handoff
    app.tacsim.closeModal();
    socket.deliver(
      {
        t: "room",
        d: {
          id: "#802",
          name: "Salt Moth - Bridge",
          desc: [{ text: "Two couches before displays." }],
          contents: [],
          exits: [],
          ambient: {
            tacsim: { mode: "interior", unit: "dray", room: "bridge", hull_name: "Salt Moth", docked: false },
          },
        },
      } as OutputEvent,
      3,
    );
    await tick();

    expect(app.tacsim.isAboardShip).toBe(true);
    app.tacsim.toggle3dView(true);
    const helmBtn = screen.getByRole("button", { name: "Take Bridge Helm" });
    await fireEvent.click(helmBtn);
    await tick();

    expect(app.tacsim.seatedAtBridgeHelm).toBe(true);

    // Deliver a Doc 49 CC.9 `space.cockpit` frame while seated at Bridge Helm
    socket.deliver(
      {
        t: "panel",
        d: {
          feed: "space.cockpit",
          kind: "keyframe",
          data: {
            active: true,
            yaw_deg: 20,
            thrust_permille: 500,
            emcon: "ACTIVE",
            fire: {
              mounts: [
                {
                  id: "laser_dorsal",
                  family: "laser",
                  ready_in_ms: 0,
                  state: "ready",
                  mode: "offence",
                  damage: 98,
                },
                {
                  id: "rail_spinal",
                  family: "spinal",
                  ready_in_ms: 2400,
                  state: "cycling",
                  rounds: 31,
                  rounds_max: 32,
                  flight_ms: 2200,
                },
              ],
              lock_id: "raider.7.1",
              lock: {
                id: "raider.7.1",
                label: "Belt Raider",
                range_m: 42_000,
                facet: "top",
              },
            },
          },
        },
      } as OutputEvent,
      4,
    );
    await tick();

    expect(screen.getByText(/Strike Band: Top/)).toBeTruthy();
    expect(screen.getByText("98 dmg")).toBeTruthy();
    expect(screen.getByText("Spinal · 31/32")).toBeTruthy();
    expect(screen.getByText("Cycling 2.4s")).toBeTruthy();

    const laserDefBtn = screen.getByRole("button", { name: "Laser Defense" });
    await fireEvent.click(laserDefBtn);
    expect(socket.sent.some((raw) => raw.includes("+tac/pdc point"))).toBe(true);

    const standBtns = screen.getAllByRole("button", { name: "Stand From Helm" });
    expect(standBtns.length).toBeGreaterThanOrEqual(1);
    await fireEvent.click(standBtns[0]!);
    await tick();
    expect(app.tacsim.seatedAtBridgeHelm).toBe(false);
  });

  it("decodes all four Doc 49 CC.9 space mount families, persistent magazines, and 5-band hull aspect", () => {
    const snap = decodeSpaceFireFeed({
      emcon: "SILENT",
      thrust_permille: 350,
      mining: {
        matched_rock: "b",
        approaching_rock: null,
        active_drones: 2,
        laser: { rock: "b" },
      },
      fire: {
        mounts: [
          { id: "laser_1", family: "laser", state: "ready", ready_in_ms: 0, mode: "offence", damage: 112 },
          { id: "laser_2", family: "laser", state: "ready", ready_in_ms: 0, mode: "defence" },
          { id: "tube_1", family: "tubes", state: "ready", ready_in_ms: 0, rounds: 3, rounds_max: 4 },
          { id: "spinal_1", family: "spinal", state: "too_hot", ready_in_ms: 0, rounds: 15, rounds_max: 16, flight_ms: 1800 },
          { id: "pdc_1", family: "point_defence", state: "ready", ready_in_ms: 0, rounds: 4000 },
        ],
        lock_id: "corsair.2",
        lock: { id: "corsair.2", label: "Red Corsair", range_m: 18_500, facet: "rear" },
      },
    });

    expect(snap.mounts).toHaveLength(5);
    expect(formatMountMeta(snap.mounts[0]!)).toBe("Laser · Offense");
    expect(formatMountAtLockEffect(snap.mounts[0]!)).toBe("112 dmg");
    expect(formatMountMeta(snap.mounts[1]!)).toBe("Laser · Defense");
    expect(formatMountStateLabel(snap.mounts[1]!)).toBe("Defense Screen");
    expect(formatMountMeta(snap.mounts[2]!)).toBe("Tubes · 3/4");
    expect(formatMountMeta(snap.mounts[3]!)).toBe("Spinal · 15/16");
    expect(formatMountStateLabel(snap.mounts[3]!)).toBe("Too Hot");
    expect(formatMountAtLockEffect(snap.mounts[3]!)).toBe("1.8s flight");
    expect(formatMountMeta(snap.mounts[4]!)).toBe("Point Defense · 4000 left");
    expect(formatHeldLockSummary(snap)).toBe(
      "Lock: Red Corsair (corsair.2) · 18.5 km · Strike Band: Rear",
    );
    expect(snap.mining).toEqual({
      matchedRock: "B",
      approachingRock: null,
      activeDrones: 2,
      laserRock: "B",
    });
  });

  it("sends canonical {op:'pack', id} requests on tacsim.content without storming on retries or found:false (C-18)", () => {
    let ws: FakeSocket | null = null;
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (url) => (ws = new FakeSocket(url)),
      random: () => 1,
    });
    app.client.connect("tok", "7");
    const socket = ws as unknown as FakeSocket;
    socket.readyState = 1;
    socket.onopen?.();
    socket.deliver(
      {
        t: "hello",
        d: {
          proto: 1,
          server: "test",
          features: [],
          panels: [PORT_TRADE_FEED, TACSIM_CONTENT_FEED],
        },
      } as OutputEvent,
      0,
    );

    app.tacsim.ensurePacksSynced();

    // Server sends initial manifest listing two categorized packs (matching client_sync.rs:1102)
    const manifestEvt = {
      t: "panel",
      d: {
        feed: TACSIM_CONTENT_FEED,
        kind: "keyframe",
        data: {
          op: "manifest",
          packs: [
            { id: "neighborhood.ceres_freeport", category: "neighborhood", sha256: "d1" },
            { id: "missing.unit", category: "unit", sha256: "d2" },
          ],
        },
      },
    } as OutputEvent;
    socket.deliver(manifestEvt, 1);

    const parseContentParams = (): Array<Record<string, unknown>> =>
      socket.sent
        .map((raw) => JSON.parse(raw) as Record<string, unknown>)
        .map((msg) => {
          if (msg["t"] === "req" && msg["d"] && typeof msg["d"] === "object") {
            const q = (msg["d"] as Record<string, unknown>)["q"];
            if (q && typeof q === "object") return q as Record<string, unknown>;
          }
          return msg;
        })
        .filter((msg) => msg["t"] === "panel_subscribe")
        .map((msg) => msg["d"] as Record<string, unknown>)
        .filter((d) => d["feed"] === TACSIM_CONTENT_FEED && d["params"] && typeof d["params"] === "object")
        .map((d) => d["params"] as Record<string, unknown>);

    const firstParams = parseContentParams();
    expect(firstParams.some((p) => p["op"] === "manifest")).toBe(true);
    const packReqs = firstParams.filter((p) => p["op"] === "pack");
    expect(packReqs).toEqual([
      { op: "pack", id: "neighborhood.ceres_freeport" },
      { op: "pack", id: "missing.unit" },
    ]);
    // Must NEVER emit the broken legacy `{ pack: id }` shape!
    expect(firstParams.some((p) => "pack" in p)).toBe(false);

    // Repeating the same manifest while packs are in-flight must NOT re-request them
    const sentBeforeDup = socket.sent.length;
    socket.deliver(manifestEvt, 2);
    expect(socket.sent.length).toBe(sentBeforeDup);

    // Server returns `found: false` for `missing.unit` — must NOT retry on subsequent manifests
    socket.deliver(
      {
        t: "panel",
        d: {
          feed: TACSIM_CONTENT_FEED,
          kind: "keyframe",
          data: { op: "pack", id: "missing.unit", found: false },
        },
      } as OutputEvent,
      3,
    );
    const sentAfterNotFound = socket.sent.length;
    socket.deliver(manifestEvt, 4);
    expect(socket.sent.length).toBe(sentAfterNotFound);
  });

  it("clears spaceDockingData when server sends closed or refused docking panel and derives dynamic dock target", () => {
    let ws: FakeSocket | null = null;
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (url) => (ws = new FakeSocket(url)),
      random: () => 1,
    });
    app.client.connect("tok", "7");
    const socket = ws as unknown as FakeSocket;
    socket.readyState = 1;
    socket.onopen?.();
    socket.deliver(
      {
        t: "panel",
        d: {
          feed: "space.cockpit",
          kind: "keyframe",
          data: { active: true, site_id: "aitken_highport" },
        },
      } as OutputEvent,
      1,
    );
    expect(app.tacsim.dockTarget).toBe("luna");

    socket.deliver(
      {
        t: "panel",
        d: {
          feed: "space.docking",
          kind: "keyframe",
          data: { active: true, site_id: "aitken_highport", range_m: 120 },
        },
      } as OutputEvent,
      2,
    );
    expect(app.picture.spaceDockingData).not.toBeNull();

    socket.deliver(
      {
        t: "panel",
        d: {
          feed: "space.docking",
          kind: "keyframe",
          data: { closed: true, refused: true },
        },
      } as OutputEvent,
      3,
    );
    expect(app.picture.spaceDockingData).toBeNull();
  });

  it("removes despawned actors cleanly, avoids rubber-band snap on chat/typing, disposes GPU resources, and enforces ship/Berth/UI fixes (W3D-C1/H1/H2/M5/M7/L3)", () => {
    const ceres = parseNeighborhoodPack(
      readRepoContent("atlas/neighborhood.ceres_freeport.json"),
      "neighborhood.ceres_freeport",
    );
    const drayP = parseShipUnitJson(readRepoContent("units/dray_p.json"), "tacsim.unit.dray_p");
    const canvas = document.createElement("canvas");
    let uiBlocked = false;
    const triggered: string[] = [];

    const mockRenderer = () => ({
      setPixelRatio: () => {},
      setSize: () => {},
      render: () => {},
      dispose: () => {},
      toneMapping: 0 as unknown as import("three").ToneMapping,
      toneMappingExposure: 1,
    });

    const stage = new TacsimStage3D(canvas, {
      onSendCommand: () => {},
      onPhysicalLocationChanged: () => {},
      onFocusedPromptChanged: () => {},
      onInteractableTriggered: (wi) => triggered.push(wi.id),
      isUiBlockingInput: () => uiBlocked,
      createRenderer: mockRenderer,
    });

    const intern = stage as unknown as {
      actorsRoot: { children: unknown[] };
      interactables: Array<{ id: string }>;
      shipInteractables: Array<{ id: string }>;
      shipWallObstacles: Array<{ min: { x: number; y: number; z: number }; max: { x: number; y: number; z: number } }>;
      cradleHullGroups: Array<{ visible: boolean }>;
      cargoPalletsGroup: { children: unknown[] } | null;
      holotankContactsGroup: { children: unknown[] } | null;
      pendingMoveTarget: string | null;
      pendingMoveSentAtMs: number;
      camYawRad: number;
      camDist: number;
      contextLost: boolean;
      playerGroup: { position: { x: number; y: number; z: number; set: (x: number, y: number, z: number) => void } };
    };

    const baseAmbient = decodeTacsimRoomAmbient(null);

    // 1. W3D-C1 & W3D-L3: Spawn two actors in Berth Gallery with 0 docked hulls
    stage.syncWorldState({
      stationPack: ceres,
      shipTemplate: drayP,
      isAboardShip: false,
      serverStationRoomEntry: "room.c01_berth_gallery",
      serverShipCompartment: null,
      roomRevision: 1,
      ambient: baseAmbient,
      berthDockedHulls: [],
      berthOwnHullName: null,
      berthOwnHullDockedHere: false,
      visibleActors: [
        { id: "#41", name: "Dock Clerk", isNpc: true, isMale: false, shortDesc: "" },
        { id: "#77", name: "Other Pilot", isNpc: false, isMale: false, shortDesc: "" },
      ],
      actorSpeech: {},
      actorComposing: {},
      stowageCargoKg: 0,
      holotankData: null,
    });

    // 2 actors -> 2 suit roots + 2 billboard sprites = 4 children in actorsRoot
    expect(intern.actorsRoot.children.length).toBe(4);
    expect(intern.interactables.filter((i) => i.id.startsWith("actor:"))).toHaveLength(2);
    // W3D-L3: No ghost hull in Cradle 01 when 0 ships are docked
    expect(intern.cradleHullGroups.length).toBe(4);
    expect(intern.cradleHullGroups.every((g) => g.visible === false)).toBe(true);

    // W3D-H4: Populate cradles live from berthDockedHulls
    stage.syncWorldState({
      stationPack: ceres,
      shipTemplate: drayP,
      isAboardShip: false,
      serverStationRoomEntry: "room.c01_berth_gallery",
      serverShipCompartment: null,
      roomRevision: 1,
      ambient: baseAmbient,
      berthDockedHulls: [
        { id: "#99", name: "Salt Moth", mark: "CF-DR-01", unit: "dray", captain: "", yours: true },
        { id: "#104", name: "Copper Lantern", mark: "CF-DR-02", unit: "dray", captain: "", yours: false },
      ],
      berthOwnHullName: "Salt Moth",
      berthOwnHullDockedHere: true,
      visibleActors: [{ id: "#41", name: "Dock Clerk", isNpc: true, isMale: false, shortDesc: "" }],
      actorSpeech: {},
      actorComposing: {},
      stowageCargoKg: 0,
      holotankData: null,
    });

    // Despawned actor #77 must be fully removed (suit + billboard + interactable)
    expect(intern.actorsRoot.children.length).toBe(2);
    expect(intern.interactables.filter((i) => i.id.startsWith("actor:"))).toHaveLength(1);
    expect(intern.cradleHullGroups[0]?.visible).toBe(true);
    expect(intern.cradleHullGroups[1]?.visible).toBe(true);
    expect(intern.cradleHullGroups[2]?.visible).toBe(false);

    // 2. W3D-H1: Non-movement reactive update (chat/typing) with unchanged roomRevision
    //    must NOT wipe pendingMoveTarget or teleport player / snap camera yaw!
    intern.pendingMoveTarget = "room.c02_concourse";
    intern.pendingMoveSentAtMs = performance.now();
    intern.camYawRad = 1.23;
    intern.playerGroup.position.set(12.5, 0, -4.5);

    stage.syncWorldState({
      stationPack: ceres,
      shipTemplate: drayP,
      isAboardShip: false,
      serverStationRoomEntry: "room.c01_berth_gallery",
      serverShipCompartment: null,
      roomRevision: 1,
      ambient: baseAmbient,
      berthDockedHulls: [
        { id: "#99", name: "Salt Moth", mark: "CF-DR-01", unit: "dray", captain: "", yours: true },
      ],
      visibleActors: [{ id: "#41", name: "Dock Clerk", isNpc: true, isMale: false, shortDesc: "" }],
      actorSpeech: { "#41": { text: "Berth clamps locked.", expiresAt: Date.now() + 8000 } },
      actorComposing: { "#41": true },
      stowageCargoKg: 0,
      holotankData: null,
    });

    expect(intern.pendingMoveTarget).toBe("room.c02_concourse");
    expect(intern.camYawRad).toBeCloseTo(1.23, 5);
    expect(intern.playerGroup.position.x).toBeCloseTo(12.5, 5);

    // Moving to a new room clears all previous actors with zero leaks (W3D-C1)
    stage.syncWorldState({
      stationPack: ceres,
      shipTemplate: drayP,
      isAboardShip: false,
      serverStationRoomEntry: "room.c02_concourse",
      serverShipCompartment: null,
      roomRevision: 2,
      ambient: baseAmbient,
      visibleActors: [],
      actorSpeech: {},
      actorComposing: {},
      stowageCargoKg: 0,
      holotankData: null,
    });
    expect(intern.actorsRoot.children.length).toBe(0);
    expect(intern.interactables.filter((i) => i.id.startsWith("actor:"))).toHaveLength(0);

    // 3. W3D-M5 & W3D-H2: Board Dray-P ship interior, verify sealed engineering/bay & bridge doorway
    const holoFeed = {
      range_km: 1000,
      contacts: [
        { x_km: 250, y_km: 100, z_km: 0, kind: "ship", relation: "hostile" },
        { x_km: -300, y_km: -200, z_km: 50, kind: "asteroid", relation: "neutral" },
      ],
    };
    stage.syncWorldState({
      stationPack: ceres,
      shipTemplate: drayP,
      isAboardShip: true,
      serverStationRoomEntry: null,
      serverShipCompartment: "bridge",
      roomRevision: 3,
      ambient: baseAmbient,
      visibleActors: [],
      actorSpeech: {},
      actorComposing: {},
      stowageCargoKg: 45_000,
      holotankData: holoFeed,
    });

    // Bridge aft wall (local z = 4.5, world y = 160 + 1.8..5.0) must leave BRIDGE_STAIRWELL_XZ
    // (x in -2.65..-0.55) unblocked while sealing both solid side panels.
    const bridgeAftObstacles = intern.shipWallObstacles.filter(
      (b) =>
        b.max.z - b.min.z < 0.5 &&
        b.min.z <= 4.5 &&
        b.max.z >= 4.5 &&
        b.min.y >= 161.5 &&
        b.max.y <= 165.5,
    );
    expect(bridgeAftObstacles).toHaveLength(2);
    for (const box of bridgeAftObstacles) {
      // No solid obstacle may overlap the center of the bridge stairwell doorway (x = -1.6)
      expect(box.min.x > -1.5 || box.max.x < -1.7).toBe(true);
    }

    // Engineering aft bulkhead (local z = -14.0, world y = 160 - 5.3..-1.9) must be sealed solid!
    const engAftWall = intern.shipWallObstacles.find(
      (b) =>
        b.max.z - b.min.z < 0.5 &&
        b.min.z <= -14.0 &&
        b.max.z >= -14.0 &&
        b.min.y <= 155.5 &&
        b.max.y >= 157.5,
    );
    expect(engAftWall).toBeDefined();

    // W3D-H2: Repeated identical cargo/holotank sync keeps pooled meshes without recreating
    const firstCargoMesh = intern.cargoPalletsGroup?.children[0];
    const firstHoloMesh = intern.holotankContactsGroup?.children[0];
    expect(firstCargoMesh).toBeDefined();
    expect(firstHoloMesh).toBeDefined();
    expect(intern.holotankContactsGroup?.children).toHaveLength(3); // self + 2 contacts
    stage.syncWorldState({
      stationPack: ceres,
      shipTemplate: drayP,
      isAboardShip: true,
      serverStationRoomEntry: null,
      serverShipCompartment: "bridge",
      roomRevision: 3,
      ambient: baseAmbient,
      visibleActors: [],
      actorSpeech: {},
      actorComposing: {},
      stowageCargoKg: 45_000,
      holotankData: holoFeed,
    });
    expect(intern.cargoPalletsGroup?.children[0]).toBe(firstCargoMesh);
    expect(intern.holotankContactsGroup?.children[0]).toBe(firstHoloMesh);

    // W3D-M7: UI blocking suppresses wheel zoom and pointer interaction
    uiBlocked = true;
    const distBeforeWheel = intern.camDist;
    canvas.dispatchEvent(new WheelEvent("wheel", { deltaY: 200, cancelable: true }));
    expect(intern.camDist).toBe(distBeforeWheel);
    uiBlocked = false;
    canvas.dispatchEvent(new WheelEvent("wheel", { deltaY: 200, cancelable: true }));
    expect(intern.camDist).toBeGreaterThan(distBeforeWheel);

    // W3D-H2: webglcontextlost prevents default & pauses; webglcontextrestored resumes
    const lostEv = new Event("webglcontextlost", { cancelable: true });
    const preventSpy = vi.spyOn(lostEv, "preventDefault");
    canvas.dispatchEvent(lostEv);
    expect(preventSpy).toHaveBeenCalledTimes(1);
    expect(intern.contextLost).toBe(true);
    canvas.dispatchEvent(new Event("webglcontextrestored"));
    expect(intern.contextLost).toBe(false);

    // Dispose cleans everything cleanly without throwing
    expect(() => stage.dispose()).not.toThrow();
    expect(triggered).toHaveLength(0);
  });
});

describe("PR #693 Web review regressions (items 1-7, 9-11)", () => {
  const makeMockRenderer = () => ({
    setPixelRatio: () => {},
    setSize: () => {},
    render: () => {},
    dispose: () => {},
    toneMapping: 0 as unknown as import("three").ToneMapping,
    toneMappingExposure: 1,
  });

  it("Item 1 [P1]: rejects pre-existing or larger quotes and auto-accepts only a fresh exact quote within authorized max total", () => {
    const sentCommands: string[] = [];
    const store = new TacsimPortStore({
      hasPanel: () => true,
      subscribePanel: () => true,
      sendCommand: (line) => sentCommands.push(line),
      selfCharacterId: () => "#10",
    });

    // Existing open quote #2 for 100 units of listing #41 at 100.00 Cr/t (10,000 Cr total)
    store.observePortTrade({
      venue: "ceres",
      balance_minor: 5_000_000,
      listings: [
        {
          id: 41,
          side: "ask",
          good: "volatiles",
          good_label: "water ice",
          vendor_name: "Occator Ice",
          unit_price_minor: 10_000,
          available_qty: 200,
        },
      ],
      open_quotes: [
        {
          quote_id: 2,
          listing_id: 41,
          quantity: 100,
          unit_price_minor: 10_000,
          total_minor: 1_000_000,
        },
      ],
    });
    const ask = store.trade.asks[0]!;
    expect(store.trade.quotes).toHaveLength(1);

    // User clicks Buy 1 unit on listing #41
    store.buyListing(ask, 1);
    expect(sentCommands).toEqual(["+market/quote 41=1"]);

    // Feed arrives still carrying only old 100-unit quote #2 -> MUST NOT accept #2!
    store.observePortTrade({
      open_quotes: [
        {
          quote_id: 2,
          listing_id: 41,
          quantity: 100,
          unit_price_minor: 10_000,
          total_minor: 1_000_000,
        },
      ],
    });
    expect(sentCommands).toEqual(["+market/quote 41=1"]);

    // Even if a pre-existing quote has the exact same listingId & quantity, it must NOT be accepted
    const preSameQtyLatch = beginOneClickBuy(ask, 1, 1_000, [{ quoteId: 2 }])!.latch;
    const staleSameQtySnap = decodePortTradeFeed(
      {
        open_quotes: [
          { quote_id: 2, listing_id: 41, quantity: 1, unit_price_minor: 10_000, total_minor: 10_000 },
        ],
      },
      store.goodsById,
      store.trade,
    );
    expect(resolvePendingQuoteFromFeed(staleSameQtySnap, preSameQtyLatch, 1_200)).toEqual({
      acceptCommand: null,
      priceWarning: null,
      clearLatch: false,
    });

    // Fresh quote #3 with inflated total_minor (> authorizedMaxTotal) must warn and NOT accept
    const inflatedSnap = decodePortTradeFeed(
      {
        open_quotes: [
          { quote_id: 2, listing_id: 41, quantity: 100, unit_price_minor: 10_000, total_minor: 1_000_000 },
          { quote_id: 3, listing_id: 41, quantity: 1, unit_price_minor: 10_000, total_minor: 15_000 },
        ],
      },
      store.goodsById,
      store.trade,
    );
    const inflatedRes = resolvePendingQuoteFromFeed(inflatedSnap, preSameQtyLatch, 1_200);
    expect(inflatedRes.acceptCommand).toBeNull();
    expect(inflatedRes.priceWarning).toContain("Quote #3 moved");
    expect(inflatedRes.clearLatch).toBe(true);

    // Fresh quote #4 for 1 unit at 10,000 minor total arrives alongside old quote #2 -> accepts ONLY #4!
    store.observePortTrade({
      open_quotes: [
        { quote_id: 2, listing_id: 41, quantity: 100, unit_price_minor: 10_000, total_minor: 1_000_000 },
        { quote_id: 4, listing_id: 41, quantity: 1, unit_price_minor: 10_000, total_minor: 10_000 },
      ],
    });
    expect(sentCommands).toEqual(["+market/quote 41=1", "+market/accept 4"]);
  });

  it("Item 2 [P2]: cold web port immediately swaps Ceres fallback to Stickney Yards when Stickney pack arrives", () => {
    const store = new TacsimPortStore({
      hasPanel: () => true,
      subscribePanel: () => true,
      sendCommand: () => {},
      selfCharacterId: () => "#10",
    });

    // Cold room arrival in Stickney Berth Gallery before Stickney pack has streamed in
    store.observeRoom({
      id: "#201",
      name: "Visiting Berth Gallery",
      desc: [{ text: "Stickney basalt gallery." }],
      contents: [],
      exits: [],
      ambient: {
        atlas: { pack: "neighborhood.stickney_yards", entry: "room.p01_berth_gallery", surface: "station" },
        tacsim: { mode: "berth_gallery", port_entry: "stickney_port" },
      },
    });
    expect(store.serverStationRoomEntry).toBe("room.p01_berth_gallery");
    expect(store.stationPack.packId).toBe("neighborhood.ceres_freeport"); // fallback before pack arrives

    const revBefore = store.packsRevision;
    const stickneyJson = readRepoContent("atlas/neighborhood.stickney_yards.json");
    store.observeContentFeed({
      op: "pack",
      found: true,
      id: "neighborhood.stickney_yards",
      sha256: "sha-stickney-1",
      json: stickneyJson,
    });

    expect(store.stationPack.packId).toBe("neighborhood.stickney_yards");
    expect(store.stationPack.rooms.has("room.p01_berth_gallery")).toBe(true);
    expect(store.stationPack.rooms.has("room.p05_harbourmaster")).toBe(true);
    expect(store.serverStationRoomEntry).toBe("room.p01_berth_gallery");
    expect(store.packsRevision).toBeGreaterThan(revBefore);
  });

  it("Item 3 [P2]: text-mode quick actions follow authoritative server location on station and ship walks", () => {
    const store = new TacsimPortStore({
      hasPanel: () => true,
      subscribePanel: () => true,
      sendCommand: () => {},
      selfCharacterId: () => "#10",
    });
    store.toggle3dView(false);

    // Start in Freeport Concourse
    store.observeRoom({
      id: "#104",
      name: "Freeport Concourse",
      desc: [],
      contents: [],
      exits: [],
      ambient: {
        atlas: { pack: "neighborhood.ceres_freeport", entry: "room.c04_concourse" },
      },
    });
    expect(store.physicalLocationKey).toBe("room.c04_concourse");
    expect(store.quickActions.some((a) => a.label === "Enroll Charter Hull")).toBe(false);

    // Walk within 2 hops to Registry & Co-op Desk in text mode (3D view closed)
    store.observeRoom({
      id: "#105",
      name: "Registry & Co-op Desk",
      desc: [],
      contents: [],
      exits: [],
      ambient: {
        atlas: { pack: "neighborhood.ceres_freeport", entry: "room.c05_registry" },
      },
    });
    expect(store.serverStationRoomEntry).toBe("room.c05_registry");
    expect(store.physicalLocationKey).toBe("room.c05_registry");
    expect(store.quickActions.some((a) => a.label === "Enroll Charter Hull")).toBe(true);

    // Even if physicalLocationKey was left ahead from an earlier 3D walk, closing 3D view uses server room
    store.toggle3dView(true);
    store.physicalLocationKey = "room.c04_concourse";
    expect(store.quickActions.some((a) => a.label === "Enroll Charter Hull")).toBe(false);
    store.toggle3dView(false);
    expect(store.physicalLocationKey).toBe("room.c05_registry");
    expect(store.quickActions.some((a) => a.label === "Enroll Charter Hull")).toBe(true);

    // Same invariant aboard ship: text-mode walk from Airlock -> Bridge switches toolbar to Take Bridge Helm
    store.observeRoom({
      id: "#801",
      name: "Salt Moth - Airlock",
      desc: [],
      contents: [],
      exits: [],
      ambient: { tacsim: { mode: "interior", unit: "dray", room: "airlock", docked: true } },
    });
    expect(store.quickActions.some((a) => a.label === "Disembark Ashore")).toBe(true);
    store.observeRoom({
      id: "#802",
      name: "Salt Moth - Bridge",
      desc: [],
      contents: [],
      exits: [],
      ambient: { tacsim: { mode: "interior", unit: "dray", room: "bridge", docked: true } },
    });
    expect(store.physicalLocationKey).toBe("bridge");
    expect(store.quickActions.some((a) => a.label === "Take Bridge Helm")).toBe(true);
  });

  it("Item 4 [P2]: failed WebGL initialization does not capture WASD, Shift, or Arrow keys", () => {
    const canvas = document.createElement("canvas");
    const failedStage = new TacsimStage3D(canvas, {
      onSendCommand: () => {},
      onPhysicalLocationChanged: () => {},
      onFocusedPromptChanged: () => {},
      onInteractableTriggered: () => {},
      isUiBlockingInput: () => false,
      createRenderer: () => {
        throw new Error("WebGL context creation failed");
      },
    });
    expect(failedStage.supported).toBe(false);

    const bubbleReceived: string[] = [];
    const onBubble = (ev: KeyboardEvent): void => {
      bubbleReceived.push(ev.code);
    };
    window.addEventListener("keydown", onBubble);
    try {
      for (const code of ["ArrowUp", "ArrowDown", "KeyW", "KeyA", "ShiftLeft"]) {
        const ev = new KeyboardEvent("keydown", { code, cancelable: true, bubbles: true });
        window.dispatchEvent(ev);
        expect(ev.defaultPrevented).toBe(false);
      }
      expect(bubbleReceived).toEqual(["ArrowUp", "ArrowDown", "KeyW", "KeyA", "ShiftLeft"]);
    } finally {
      window.removeEventListener("keydown", onBubble);
      failedStage.dispose();
    }

    // Contrast: a supported stage DOES capture movement keys while mounted and releases on dispose
    const liveStage = new TacsimStage3D(canvas, {
      onSendCommand: () => {},
      onPhysicalLocationChanged: () => {},
      onFocusedPromptChanged: () => {},
      onInteractableTriggered: () => {},
      isUiBlockingInput: () => false,
      createRenderer: makeMockRenderer,
    });
    expect(liveStage.supported).toBe(true);
    const activeEv = new KeyboardEvent("keydown", { code: "ArrowUp", cancelable: true, bubbles: true });
    window.dispatchEvent(activeEv);
    expect(activeEv.defaultPrevented).toBe(true);
    liveStage.dispose();
    const afterDisposeEv = new KeyboardEvent("keydown", { code: "ArrowUp", cancelable: true, bubbles: true });
    window.dispatchEvent(afterDisposeEv);
    expect(afterDisposeEv.defaultPrevented).toBe(false);
  });

  it("Item 5 [P2]: resizing TacsimSceneDeck viewport resizes the live Stage3D without disposing or recreating it", async () => {
    let ws: FakeSocket | null = null;
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (url) => (ws = new FakeSocket(url)),
      random: () => 1,
    });
    app.client.connect("tok", "7");
    const socket = ws as unknown as FakeSocket;
    socket.readyState = 1;
    socket.onopen?.();
    socket.deliver(
      {
        t: "hello",
        d: { proto: 1, server: "test", features: [], panels: [PORT_TRADE_FEED, TACSIM_CONTENT_FEED] },
      } as OutputEvent,
      0,
    );
    app.tacsim.toggle3dView(true);

    const resizeSpy = vi.spyOn(TacsimStage3D.prototype, "resize");
    const disposeSpy = vi.spyOn(TacsimStage3D.prototype, "dispose");

    const { container, unmount } = render(TacsimSceneDeck, {
      props: { app, onCmd: () => {} },
    });
    await tick();

    expect(disposeSpy).toHaveBeenCalledTimes(0);
    const resizeCallsAfterMount = resizeSpy.mock.calls.length;
    expect(resizeCallsAfterMount).toBeGreaterThanOrEqual(1);

    // Drag the resize separator across multiple heights
    const grip = container.querySelector(".resize-grip") as HTMLElement;
    expect(grip).not.toBeNull();
    await fireEvent.pointerDown(grip, { clientY: 400, pointerId: 1 });
    await fireEvent.pointerMove(grip, { clientY: 460, pointerId: 1 });
    await tick();
    await fireEvent.pointerMove(grip, { clientY: 520, pointerId: 1 });
    await tick();
    await fireEvent.pointerUp(grip, { clientY: 520, pointerId: 1 });
    await tick();

    // Stage must NEVER have been disposed/recreated during resize!
    expect(disposeSpy).toHaveBeenCalledTimes(0);
    expect(app.tacsim.viewportHeightPx).toBe(500);
    expect(resizeSpy.mock.calls.length).toBeGreaterThan(resizeCallsAfterMount);
    expect(resizeSpy.mock.calls.some((call) => call[1] === 500)).toBe(true);

    unmount();
    expect(disposeSpy).toHaveBeenCalledTimes(1);
    resizeSpy.mockRestore();
    disposeSpy.mockRestore();
  });

  it("Items 6 & 7 [P2]: holotank plots contacts in observer-relative frame and renders no fabricated contacts when empty or unavailable", () => {
    const ceres = parseNeighborhoodPack(
      readRepoContent("atlas/neighborhood.ceres_freeport.json"),
      "neighborhood.ceres_freeport",
    );
    const dray = parseShipUnitJson(readRepoContent("units/dray.json"), "tacsim.unit.dray");
    const canvas = document.createElement("canvas");
    const stage = new TacsimStage3D(canvas, {
      onSendCommand: () => {},
      onPhysicalLocationChanged: () => {},
      onFocusedPromptChanged: () => {},
      onInteractableTriggered: () => {},
      isUiBlockingInput: () => false,
    });

    const intern = stage as unknown as {
      holotankContactsGroup: {
        children: Array<{
          position: { x: number; y: number; z: number };
          userData: Record<string, unknown>;
          children?: Array<{ userData: Record<string, unknown> }>;
        }>;
      } | null;
      holotankStatusBanner: { lastText: string } | null;
    };
    const baseAmbient = decodeTacsimRoomAmbient(null);
    const syncBridge = (holotankData: unknown, holotankLockSolution?: string | null): void => {
      stage.syncWorldState({
        stationPack: ceres,
        shipTemplate: dray,
        isAboardShip: true,
        serverStationRoomEntry: null,
        serverShipCompartment: "bridge",
        roomRevision: 1,
        ambient: baseAmbient,
        visibleActors: [],
        actorSpeech: {},
        actorComposing: {},
        stowageCargoKg: 0,
        holotankData,
        holotankLockSolution,
      });
    };

    // Item 7: Missing / null / refused feed produces ZERO fabricated blips
    syncBridge(null);
    expect(intern.holotankContactsGroup?.children).toHaveLength(0);
    expect(intern.holotankStatusBanner?.lastText).toContain("NO TELEMETRY");

    syncBridge({ refused: true });
    expect(intern.holotankContactsGroup?.children).toHaveLength(0);

    // Item 7: Empty scan (0 other contacts) renders ONLY own-ship center blip, NO dummy ship/asteroid
    syncBridge({
      range_km: 250,
      contacts: [{ id: "self", you: true, x_km: 500, y_km: -300, z_km: 50 }],
    });
    expect(intern.holotankContactsGroup?.children).toHaveLength(1);
    expect(intern.holotankContactsGroup?.children[0]?.userData["holoKind"]).toBe("self");
    expect(intern.holotankStatusBanner?.lastText).toContain("0 CONTACTS");

    // Item 6: Nearby contact in bubble-absolute coordinates is plotted relative to observer (`you: true`)
    syncBridge({
      range_km: 250,
      contacts: [
        { id: "self", you: true, x_km: 500, y_km: -300, z_km: 50, kind: "ship" },
        { id: "raider", you: false, x_km: 525, y_km: -250, z_km: 75, kind: "ship", relation: "hostile" },
      ],
    });
    expect(intern.holotankContactsGroup?.children).toHaveLength(2);
    const selfBlip = intern.holotankContactsGroup!.children[0]!;
    const raiderBlip = intern.holotankContactsGroup!.children[1]!;
    expect(selfBlip.position).toMatchObject({ x: 0, y: 0, z: 0 });
    // Relative delta = (+25, +50, +25) km / 250 km => x=0.065, z=0.13, y=0.045
    expect(raiderBlip.position.x).toBeCloseTo((25 / 250) * 0.65, 5);
    expect(raiderBlip.position.z).toBeCloseTo((50 / 250) * 0.65, 5);
    expect(raiderBlip.position.y).toBeCloseTo((25 / 250) * 0.45, 5);
    // Wave CG: Elevated 3D holotank contact attaches a vertical ecliptic drop-stem down to the grid plane
    expect((raiderBlip.children ?? []).some((c) => c.userData["holoKind"] === "ecliptic_drop_stem")).toBe(true);

    // Wave BO: Burning contact renders 3D drive-burn vector (`burn_vector`) on bridge holotank
    syncBridge({
      range_km: 250,
      contacts: [
        { id: "self", you: true, x_km: 0, y_km: 0, z_km: 0, kind: "ship" },
        { id: "raider", you: false, x_km: 25, y_km: 0, z_km: 0, kind: "ship", relation: "hostile", ax_mps2: 9.81, ay_mps2: 0, az_mps2: 0 },
      ],
    });
    const burnKinds = (intern.holotankContactsGroup?.children ?? []).map((c) => c.userData["holoKind"]);
    expect(burnKinds).toContain("burn_vector");

    // Wave BW: 3D PDC envelope ring switches to intrusion alert state when inbound torpedo enters PDC range
    syncBridge({
      range_km: 250,
      pdc_range_km: 15,
      contacts: [{ id: "self", you: true, x_km: 0, y_km: 0, z_km: 0, kind: "ship" }],
      torpedoes: [
        { id: "t_in", x_km: 8, y_km: 0, z_km: 0, target_x_km: 0, target_y_km: 0, target_z_km: 0, tti_s: 6 },
      ],
    });
    const pdcMesh = (intern.holotankContactsGroup?.children ?? []).find(
      (c) => c.userData["holoKind"] === "pdc_envelope",
    );
    expect(pdcMesh?.userData["pdcAlert"]).toBe(true);

    // Wave BX: 3D lock tether reflects live firing solution (`weapons_hot` / `caution` / `derelict`)
    const lockFeed = {
      range_km: 250,
      lock: "raider",
      contacts: [
        { id: "self", you: true, x_km: 0, y_km: 0, z_km: 0, kind: "ship" },
        { id: "raider", you: false, x_km: 25, y_km: 0, z_km: 0, kind: "ship", relation: "hostile", locked: true },
      ],
    };
    syncBridge(lockFeed, "weapons_hot");
    const hotTether = (intern.holotankContactsGroup?.children ?? []).find(
      (c) => c.userData["holoKind"] === "lock_tether",
    );
    expect(hotTether?.userData["tetherState"]).toBe("weapons_hot");
    syncBridge(lockFeed, "past_reach");
    const cautionTether = (intern.holotankContactsGroup?.children ?? []).find(
      (c) => c.userData["holoKind"] === "lock_tether",
    );
    expect(cautionTether?.userData["tetherState"]).toBe("caution");

    stage.dispose();
  });

  it("Item 9 [P2]: failed sends are not stuck in flight and timed-out/throttled pack requests retry with bounded backoff", () => {
    vi.useFakeTimers();
    try {
      let allowSend = false;
      const requestedPacks: string[] = [];
      const store = new TacsimPortStore({
        hasPanel: () => true,
        subscribePanel: (_feed, params) => {
          if (params?.["op"] === "pack" && typeof params["id"] === "string") {
            requestedPacks.push(params["id"]);
          }
          return allowSend;
        },
        sendCommand: () => {},
        selfCharacterId: () => "#10",
      });

      // 1. Failed send (`subscribePanel` returns false) must NOT lock ID in flight forever
      store.observeContentFeed({
        op: "manifest",
        packs: [{ id: "goods", category: "market", sha256: "g-1" }],
      });
      expect(requestedPacks).toEqual(["goods"]);

      // Transport recovers before retry timer fires -> retry sends successfully
      allowSend = true;
      vi.advanceTimersByTime(PACK_RETRY_BASE_DELAY_MS);
      expect(requestedPacks).toEqual(["goods", "goods"]);

      // 2. Sent successfully (`true`), but server throttles/drops the reply:
      //    duplicate manifest within timeout does NOT spam
      store.observeContentFeed({
        op: "manifest",
        packs: [{ id: "goods", category: "market", sha256: "g-1" }],
      });
      expect(requestedPacks).toHaveLength(2);

      //    Once in-flight timeout elapses + backoff fires, store retries automatically and bounds retries
      vi.advanceTimersByTime(60_000);
      // 1 failed attempt (retry #1) + 1 sent attempt + remaining retries up to PACK_MAX_RETRIES
      expect(requestedPacks.length).toBe(PACK_MAX_RETRIES + 1);

      // No further sends after bounded retry budget is exhausted for digest g-1
      const countAtCap = requestedPacks.length;
      vi.advanceTimersByTime(120_000);
      expect(requestedPacks.length).toBe(countAtCap);

      // A later manifest with a new digest (g-2) resets retry budget and refetches immediately
      store.observeContentFeed({
        op: "manifest",
        packs: [{ id: "goods", category: "market", sha256: "g-2" }],
      });
      expect(requestedPacks.length).toBe(countAtCap + 1);
      expect(requestedPacks[requestedPacks.length - 1]).toBe("goods");
      store.observeContentFeed({
        op: "pack",
        found: true,
        id: "goods",
        sha256: "g-2",
        json: readRepoContent("market/goods.json"),
      });

      // Separate pack: verify timeout expiry -> retry -> successful delivery stops retries
      requestedPacks.length = 0;
      store.observeContentFeed({
        op: "manifest",
        packs: [{ id: "dray", category: "unit", sha256: "d-1" }],
      });
      expect(requestedPacks).toEqual(["dray"]);
      vi.advanceTimersByTime(PACK_IN_FLIGHT_TIMEOUT_MS + PACK_RETRY_BASE_DELAY_MS);
      expect(requestedPacks).toEqual(["dray", "dray"]);

      // Deliver reply -> stops all retries
      store.observeContentFeed({
        op: "pack",
        found: true,
        id: "dray",
        sha256: "d-1",
        json: readRepoContent("units/dray.json"),
      });
      vi.advanceTimersByTime(60_000);
      expect(requestedPacks).toEqual(["dray", "dray"]);

      store.clear();
    } finally {
      vi.useRealTimers();
    }
  });

  it("Item 10 [P2]: compares manifest digests, invalidates stale packs, and resets raw + derived caches across sessions/characters", () => {
    let charId = "#10";
    const requestedPacks: string[] = [];
    const store = new TacsimPortStore({
      hasPanel: () => true,
      subscribePanel: (_feed, params) => {
        if (params?.["op"] === "pack" && typeof params["id"] === "string") {
          requestedPacks.push(params["id"]);
        }
        return true;
      },
      sendCommand: () => {},
      selfCharacterId: () => charId,
    });

    const goodsV1 = JSON.stringify({
      goods: [
        {
          id: "metals",
          label: "ore v1",
          class: "trade",
          ledger_unit: "t",
          measures: { "si.mass_kg": 1000, "si.volume_l": 400 },
          stowage: "stow.bulk",
          reference_major: 200,
        },
      ],
    });
    const goodsV2 = JSON.stringify({
      goods: [
        {
          id: "metals",
          label: "ore v2",
          class: "trade",
          ledger_unit: "t",
          measures: { "si.mass_kg": 2500, "si.volume_l": 900 },
          stowage: "stow.bulk",
          reference_major: 350,
        },
      ],
    });

    // 1. Initial manifest with digest A -> fetches & caches goods v1
    store.observeContentFeed({
      op: "manifest",
      packs: [{ id: "goods", category: "market", sha256: "digest-A" }],
    });
    expect(requestedPacks).toEqual(["goods"]);
    store.observeContentFeed({
      op: "pack",
      found: true,
      id: "goods",
      sha256: "digest-A",
      json: goodsV1,
    });
    expect(store.goodsById.get("metals")?.label).toBe("ore v1");

    // 2. Identical digest A -> zero refetches
    store.observeContentFeed({
      op: "manifest",
      packs: [{ id: "goods", category: "market", sha256: "digest-A" }],
    });
    expect(requestedPacks).toEqual(["goods"]);

    // 3. Updated manifest with digest B -> invalidates stale cache and re-fetches!
    store.observeContentFeed({
      op: "manifest",
      packs: [{ id: "goods", category: "market", sha256: "digest-B" }],
    });
    expect(requestedPacks).toEqual(["goods", "goods"]);
    // Out-of-order stale digest-A reply must be rejected
    store.observeContentFeed({
      op: "pack",
      found: true,
      id: "goods",
      sha256: "digest-A",
      json: goodsV1,
    });
    expect(store.goodsById.get("metals")?.label).toBe("ore v1");
    // Fresh digest-B reply updates derived goods table
    store.observeContentFeed({
      op: "pack",
      found: true,
      id: "goods",
      sha256: "digest-B",
      json: goodsV2,
    });
    expect(store.goodsById.get("metals")?.label).toBe("ore v2");
    expect(store.goodsById.get("metals")?.massKgPerUnit).toBe(2500);

    // 4. Clearing session resets BOTH raw and derived caches; receiving digest-B again fetches fresh!
    store.clear();
    expect(store.goodsById.get("metals")?.label).toBe("metal concentrate"); // fallback restored
    requestedPacks.length = 0;
    store.observeContentFeed({
      op: "manifest",
      packs: [{ id: "goods", category: "market", sha256: "digest-B" }],
    });
    expect(requestedPacks).toEqual(["goods"]);
    store.observeContentFeed({
      op: "pack",
      found: true,
      id: "goods",
      sha256: "digest-B",
      json: goodsV2,
    });
    expect(store.goodsById.get("metals")?.label).toBe("ore v2");

    // 5. Switching character automatically partitions/resets raw & derived pack caches
    charId = "#20";
    requestedPacks.length = 0;
    store.observeContentFeed({
      op: "manifest",
      packs: [{ id: "goods", category: "market", sha256: "digest-B" }],
    });
    expect(store.goodsById.get("metals")?.label).toBe("metal concentrate");
    expect(requestedPacks).toEqual(["goods"]);
  });

  it("Item 11 [P2]: arriving ship pack replaces fallback geometry for a cold Tycho Lifter and builds its vehicle bay", () => {
    const store = new TacsimPortStore({
      hasPanel: () => true,
      subscribePanel: () => true,
      sendCommand: () => {},
      selfCharacterId: () => "#10",
    });

    // Cold room arrival aboard Tycho Lifter before `tycho_lifter` unit pack has arrived
    store.observeRoom({
      id: "#901",
      name: "Iron Anchor - Airlock",
      desc: [],
      contents: [],
      exits: [],
      ambient: {
        tacsim: {
          mode: "interior",
          unit: "tacsim.unit.tycho_lifter",
          room: "airlock",
          hull_name: "Iron Anchor",
          docked: true,
        },
      },
    });
    expect(store.shipTemplate.unitId).toBe("tacsim.unit.tycho_lifter");
    expect(store.shipTemplate.isFallback).toBe(true);
    expect(store.shipTemplate.compartments.has("bay")).toBe(false);

    const canvas = document.createElement("canvas");
    const stage = new TacsimStage3D(canvas, {
      onSendCommand: () => {},
      onPhysicalLocationChanged: () => {},
      onFocusedPromptChanged: () => {},
      onInteractableTriggered: () => {},
      isUiBlockingInput: () => false,
    });
    const intern = stage as unknown as {
      shipInteractables: Array<{ id: string }>;
    };

    stage.syncWorldState({
      stationPack: store.stationPack,
      shipTemplate: store.shipTemplate,
      isAboardShip: true,
      serverStationRoomEntry: null,
      serverShipCompartment: "airlock",
      roomRevision: store.roomRevision,
      ambient: store.ambient,
      visibleActors: [],
      actorSpeech: {},
      actorComposing: {},
      stowageCargoKg: 0,
      holotankData: null,
    });
    // Fallback 6-room interior has no vehicle bay rigs
    expect(intern.shipInteractables.filter((i) => i.id.startsWith("ship:rig:"))).toHaveLength(0);

    // Real Tycho Lifter pack arrives over `tacsim.content`
    store.observeContentFeed({
      op: "pack",
      found: true,
      id: "tycho_lifter",
      sha256: "sha-tycho-1",
      json: readRepoContent("units/tycho_lifter.json"),
    });
    expect(store.shipTemplate.unitId).toBe("tacsim.unit.tycho_lifter");
    expect(store.shipTemplate.isFallback).toBe(false);
    expect(store.shipTemplate.compartments.has("bay")).toBe(true);

    // Next syncWorldState MUST rebuild ship interior despite unchanged unitId!
    stage.syncWorldState({
      stationPack: store.stationPack,
      shipTemplate: store.shipTemplate,
      isAboardShip: true,
      serverStationRoomEntry: null,
      serverShipCompartment: "airlock",
      roomRevision: store.roomRevision,
      ambient: store.ambient,
      visibleActors: [],
      actorSpeech: {},
      actorComposing: {},
      stowageCargoKg: 0,
      holotankData: null,
    });
    expect(intern.shipInteractables.filter((i) => i.id.startsWith("ship:rig:"))).toHaveLength(2);
    stage.dispose();
  });

  it("disposes actor meshes/materials on despawn and uses prototype-safe lookups for actorComposing and actorSpeech", () => {
    const ceres = parseNeighborhoodPack(
      readRepoContent("atlas/neighborhood.ceres_freeport.json"),
      "neighborhood.ceres_freeport",
    );
    const drayP = parseShipUnitJson(readRepoContent("units/dray_p.json"), "tacsim.unit.dray_p");
    const baseAmbient = decodeTacsimRoomAmbient(null);
    const canvas = document.createElement("canvas");
    const stage = new TacsimStage3D(canvas, {
      onSendCommand: () => {},
      onPhysicalLocationChanged: () => {},
      onFocusedPromptChanged: () => {},
      onInteractableTriggered: () => {},
      isUiBlockingInput: () => false,
    });
    const intern = stage as unknown as {
      spawnedActors: Map<
        string,
        {
          group: { userData: Record<string, unknown>; traverse: (fn: (o: { userData: Record<string, unknown> }) => void) => void };
          billboardSprite: { userData: Record<string, unknown> };
          lastIsTyping: boolean;
          speechExpiresAt: number;
        }
      >;
      interactables: Array<{ id: string }>;
    };

    stage.syncWorldState({
      stationPack: ceres,
      shipTemplate: drayP,
      isAboardShip: false,
      serverStationRoomEntry: "room.c01_berth_gallery",
      serverShipCompartment: null,
      roomRevision: 1,
      ambient: baseAmbient,
      visibleActors: [
        { id: "#501", name: "Constructor", isNpc: false, isMale: false, shortDesc: "" },
        { id: "#502", name: "toString", isNpc: false, isMale: false, shortDesc: "" },
        { id: "#503", name: "__proto__", isNpc: false, isMale: false, shortDesc: "" },
      ],
      actorSpeech: {},
      actorComposing: {},
      stowageCargoKg: 0,
      holotankData: null,
    });

    // Prototype properties on empty plain records must never evaluate truthy.
    for (const id of ["#501", "#502", "#503"]) {
      const rec = intern.spawnedActors.get(id)!;
      expect(rec.lastIsTyping).toBe(false);
      expect(rec.speechExpiresAt).toBe(0);
    }

    // Track mesh/sprite nodes of #501, then despawn it and verify disposal + interactable cleanup.
    const rec501 = intern.spawnedActors.get("#501")!;
    const visitedNodes: Array<{ userData: Record<string, unknown> }> = [];
    rec501.group.traverse((o) => visitedNodes.push(o));
    expect(visitedNodes.length).toBeGreaterThan(1);

    stage.syncWorldState({
      stationPack: ceres,
      shipTemplate: drayP,
      isAboardShip: false,
      serverStationRoomEntry: "room.c01_berth_gallery",
      serverShipCompartment: null,
      roomRevision: 1,
      ambient: baseAmbient,
      visibleActors: [{ id: "#502", name: "toString", isNpc: false, isMale: false, shortDesc: "" }],
      actorSpeech: {},
      actorComposing: { "#502": true },
      stowageCargoKg: 0,
      holotankData: null,
    });

    expect(visitedNodes.every((n) => n.userData["disposed"] === true)).toBe(true);
    expect(rec501.billboardSprite.userData["disposed"]).toBe(true);
    expect(intern.interactables.some((i) => i.id === "actor:#501")).toBe(false);
    expect(intern.spawnedActors.get("#502")!.lastIsTyping).toBe(true);

    // TacsimPortStore.observeNarrative must not mutate prototype when actor name is "__proto__".
    const store = new TacsimPortStore({
      sendCommand: () => {},
      subscribePanel: () => true,
      hasPanel: () => true,
      selfCharacterId: () => "#1",
    });
    store.observeNarrative({
      kind: "say",
      actor: { id: "#503", name: "__proto__" },
      text: "hello",
    });
    expect(Object.getPrototypeOf(store.actorSpeech)).toBe(Object.prototype);
    expect(Object.hasOwn(store.actorSpeech, "__proto__")).toBe(true);
    stage.dispose();
  });

  it("EXT-P1-6: prefixes all authored exits with goto, rejects blank/control names, and preserves static +tv/bay actions", () => {
    // 1. Direct formatter checks
    expect(formatStationExitCommand("n")).toBe("goto n");
    expect(formatStationExitCommand("@destroy me")).toBe("goto @destroy me");
    expect(formatStationExitCommand("QUIT")).toBe("goto QUIT");
    expect(formatStationExitCommand("+tv/bay in")).toBe("goto +tv/bay in");
    expect(formatStationExitCommand("")).toBeNull();
    expect(formatStationExitCommand("   ")).toBeNull();
    expect(formatStationExitCommand("North\nQUIT")).toBeNull();
    expect(formatStationExitCommand("North\r\n@boot")).toBeNull();
    expect(formatStationExitCommand("North\u009b2J")).toBeNull();

    // Ship static actions are ONLY allowlisted when explicitly flagged isStaticAction=true.
    expect(formatShipTraversalCommand("+tv/bay in", true)).toBe("+tv/bay in");
    expect(formatShipTraversalCommand("+tv/bay out", true)).toBe("+tv/bay out");
    expect(formatShipTraversalCommand("+tv/bay in", false)).toBe("goto +tv/bay in");
    expect(formatShipTraversalCommand("@destroy me", true)).toBeNull();

    // 2. Hostile authored station neighborhood pack
    const hostileStation = parseNeighborhoodPack(
      JSON.stringify({
        manifest: { id: "neighborhood.hostile_test", version: 1, kind: "neighborhood" },
        entries: {
          "room.a": { kind: "room", def: { name: "A", footprint: { rect: [[0, 0], [10, 10]] } } },
          "room.b": { kind: "room", def: { name: "B", footprint: { rect: [[10, 0], [20, 10]] } } },
          "room.c": { kind: "room", def: { name: "C", footprint: { rect: [[20, 0], [30, 10]] } } },
          "room.d": { kind: "room", def: { name: "D", footprint: { rect: [[30, 0], [40, 10]] } } },
          "exit.ab": {
            kind: "exit",
            def: { from: "room.a", to: "room.b", names: ["@destroy me", "QUIT"] },
          },
          "exit.bc_ctrl": {
            kind: "exit",
            def: { from: "room.b", to: "room.c", names: ["East;e\nQUIT", "West;w"] },
          },
          "exit.bd_blank": {
            kind: "exit",
            def: { from: "room.b", to: "room.d", names: ["   ", ""] },
          },
        },
      }),
      "neighborhood.hostile_test",
    );
    expect(findStationExitPath(hostileStation, "room.a", "room.b")).toEqual([
      { command: "goto @destroy me", targetRoom: "room.b" },
    ]);
    expect(findStationExitPath(hostileStation, "room.b", "room.a")).toEqual([
      { command: "goto QUIT", targetRoom: "room.a" },
    ]);
    // Control-char and blank exits are completely untraversable
    expect(findStationExitPath(hostileStation, "room.b", "room.c")).toEqual([]);
    expect(findStationExitPath(hostileStation, "room.b", "room.d")).toEqual([]);

    // 3. Real Ceres Freeport station paths prefix every hop with `goto `
    const ceres = parseNeighborhoodPack(
      readRepoContent("atlas/neighborhood.ceres_freeport.json"),
      "neighborhood.ceres_freeport",
    );
    const ceresPath = findStationExitPath(ceres, "room.c01_berth_gallery", "room.c07_exchange");
    expect(ceresPath.length).toBeGreaterThanOrEqual(2);
    for (const step of ceresPath) {
      expect(step.command.startsWith("goto ")).toBe(true);
    }

    // 4. Dray-P ship interior: authored hops use `goto `, while static hold <-> bay keeps `+tv/bay in|out`,
    //    and a maliciously authored `+tv/bay in` inside `interior.exits` is prefixed with `goto `!
    const drayP = parseShipUnitJson(readRepoContent("units/dray_p.json"), "tacsim.unit.dray_p");
    const toBay = findShipExitPath(drayP, "airlock", "bay");
    expect(toBay.length).toBeGreaterThanOrEqual(3);
    for (let i = 0; i < toBay.length - 1; i++) {
      expect(toBay[i]!.command.startsWith("goto ")).toBe(true);
    }
    expect(toBay[toBay.length - 1]).toEqual({ command: "+tv/bay in", targetCompartment: "bay" });
    expect(findShipExitPath(drayP, "bay", "hold")).toEqual([
      { command: "+tv/bay out", targetCompartment: "hold" },
    ]);

    const hostileShip = parseShipUnitJson(
      JSON.stringify({
        entries: {
          "tacsim.unit.evil": {
            kind: "unit",
            def: {
              label: "Evil Hull",
              interior: {
                rooms: [
                  { id: "airlock", kind: "walkable", name: "Airlock" },
                  { id: "passage", kind: "walkable", name: "Passage" },
                  { id: "bridge", kind: "walkable", name: "Bridge" },
                ],
                exits: [
                  { from: "airlock", to: "passage", names: ["Fake Bay;+tv/bay in", "Back;fore"] },
                  { from: "passage", to: "bridge", names: ["Up;u\n@destroy me", "Down;d"] },
                ],
              },
            },
          },
        },
      }),
      "tacsim.unit.evil",
    );
    expect(findShipExitPath(hostileShip, "airlock", "passage")).toEqual([
      { command: "goto +tv/bay in", targetCompartment: "passage" },
    ]);
    expect(findShipExitPath(hostileShip, "passage", "bridge")).toEqual([]);
  });

  it("EXT-P1-6: RoomBoundNavWalker and Stage3D flushPendingMovesBeforeAction dispatch strictly one room-bound hop at a time", () => {
    // 1. Direct RoomBoundNavWalker state-machine tests
    const walker = new RoomBoundNavWalker();
    const hops = [
      { command: "goto n", targetRoom: "room.b" },
      { command: "goto e", targetRoom: "room.c" },
      { command: "goto n", targetRoom: "room.d" },
    ];
    const h1 = walker.planAndDispatchOne("station", "room.a", hops, 1000);
    expect(h1).toEqual({
      scope: "station",
      fromRoom: "room.a",
      targetRoom: "room.b",
      command: "goto n",
    });
    expect(walker.queuedHops).toEqual([
      { scope: "station", fromRoom: "room.b", targetRoom: "room.c", command: "goto e" },
      { scope: "station", fromRoom: "room.c", targetRoom: "room.d", command: "goto n" },
    ]);
    // Second plan while hop 1 is still in flight MUST NOT dispatch anything
    expect(walker.planAndDispatchOne("station", "room.a", hops, 1200)).toBeNull();

    // Matching authoritative update confirms room.b and advances ONLY hop 2 (bound to fromRoom=room.b)
    const r2 = walker.onAuthoritativeRoomUpdate("station", "room.b", 1300, true);
    expect(r2.acknowledgedTarget).toBe("room.b");
    expect(r2.canceledOnMismatch).toBe(false);
    expect(r2.nextHopToSend).toEqual({
      scope: "station",
      fromRoom: "room.b",
      targetRoom: "room.c",
      command: "goto e",
    });
    expect(walker.queuedCount).toBe(1);

    // Mismatched authoritative update (e.g. exit blocked / redirected to room.trap) cancels remaining queue
    const rBad = walker.onAuthoritativeRoomUpdate("station", "room.trap", 1500, true);
    expect(rBad.acknowledgedTarget).toBeNull();
    expect(rBad.nextHopToSend).toBeNull();
    expect(rBad.canceledOnMismatch).toBe(true);
    expect(walker.inFlight).toBeNull();
    expect(walker.queuedCount).toBe(0);

    // 2. End-to-end Stage3D multi-hop flush: never blasts multiple hops, advances one-by-one on RoomView,
    //    and cancels remaining hops on mismatch or explicit action.
    const ceres = parseNeighborhoodPack(
      readRepoContent("atlas/neighborhood.ceres_freeport.json"),
      "neighborhood.ceres_freeport",
    );
    const drayP = parseShipUnitJson(readRepoContent("units/dray_p.json"), "tacsim.unit.dray_p");
    const baseAmbient = decodeTacsimRoomAmbient(null);
    const sent: string[] = [];
    const canvas = document.createElement("canvas");
    const stage = new TacsimStage3D(canvas, {
      onSendCommand: (cmd) => sent.push(cmd),
      onPhysicalLocationChanged: () => {},
      onFocusedPromptChanged: () => {},
      onInteractableTriggered: () => {},
      isUiBlockingInput: () => false,
    });
    const intern = stage as unknown as {
      originOffsetX: number;
      originOffsetZ: number;
      playerGroup: { position: { set: (x: number, y: number, z: number) => void } };
    };

    const syncStation = (roomEntry: string, rev: number): void => {
      stage.syncWorldState({
        stationPack: ceres,
        shipTemplate: drayP,
        isAboardShip: false,
        serverStationRoomEntry: roomEntry,
        serverShipCompartment: null,
        roomRevision: rev,
        ambient: baseAmbient,
        visibleActors: [],
        actorSpeech: {},
        actorComposing: {},
        stowageCargoKg: 0,
        holotankData: null,
      });
    };

    // Place server in room.c01_berth_gallery, physically move player 2 hops north into room.c03_arrivals
    syncStation("room.c01_berth_gallery", 1);
    const arrivals = ceres.rooms.get("room.c03_arrivals")!;
    const elev = getFloorElevationY(ceres, arrivals.floorIndex);
    const arrivalsWorld = atlasToWorldPos(
      (arrivals.minX + arrivals.maxX) * 0.5,
      elev,
      (arrivals.minY + arrivals.maxY) * 0.5,
      intern.originOffsetX,
      intern.originOffsetZ,
    );
    intern.playerGroup.position.set(arrivalsWorld.x, arrivalsWorld.y, arrivalsWorld.z);

    // Calling flushPendingMovesBeforeAction twice BEFORE confirmation must send ONLY hop 1 (`goto n`)
    stage.flushPendingMovesBeforeAction(10_000);
    stage.flushPendingMovesBeforeAction(10_100);
    expect(sent).toEqual(["goto n"]);

    // Authoritative RoomView confirming room.c02_pressure advances ONLY hop 2 (`goto n`)
    syncStation("room.c02_pressure", 2);
    expect(sent).toEqual(["goto n", "goto n"]);

    // Authoritative RoomView confirming room.c03_arrivals completes with no extra commands
    syncStation("room.c03_arrivals", 3);
    expect(sent).toEqual(["goto n", "goto n"]);

    // Now test mismatch cancellation: walk 2 hops back south to room.c01_berth_gallery, flush hop 1,
    // then server sends authoritative RoomView STILL in room.c03_arrivals (blocked exit) -> hop 2 MUST NOT send!
    sent.length = 0;
    const gallery = ceres.rooms.get("room.c01_berth_gallery")!;
    const galleryWorld = atlasToWorldPos(
      (gallery.minX + gallery.maxX) * 0.5,
      getFloorElevationY(ceres, gallery.floorIndex),
      (gallery.minY + gallery.maxY) * 0.5,
      intern.originOffsetX,
      intern.originOffsetZ,
    );
    intern.playerGroup.position.set(galleryWorld.x, galleryWorld.y, galleryWorld.z);
    stage.flushPendingMovesBeforeAction(20_000);
    expect(sent).toEqual(["goto s"]);
    syncStation("room.c03_arrivals", 4);
    expect(sent).toEqual(["goto s"]);

    // Now test explicit action cancellation: start a 2-hop flush, then notifyExplicitCommandSent() cancels hop 2
    sent.length = 0;
    intern.playerGroup.position.set(galleryWorld.x, galleryWorld.y, galleryWorld.z);
    stage.flushPendingMovesBeforeAction(30_000);
    expect(sent).toEqual(["goto s"]);
    stage.notifyExplicitCommandSent();
    syncStation("room.c02_pressure", 5);
    expect(sent).toEqual(["goto s"]);

    stage.dispose();
  });

  it("renders 3D NPC quest markers, enriches [E] prompts, and hands off available/turn-in NPCs to Quest Dialog", async () => {
    // 1. Pure prompt formatting across all 4 marker states
    expect(
      formatActorInteractPrompt("Maren Halvorsen", true, "Steward", {
        npcId: "#42",
        marker: "available",
        symbol: "!",
        questTitle: "First Papers at the Registry",
      }),
    ).toEqual({
      title: "[!] Maren Halvorsen — Quest Available",
      subtitle: "Offer: First Papers at the Registry",
    });
    expect(
      formatActorInteractPrompt("Ilse Oduya-Brandt", true, "Clerk", {
        npcId: "#55",
        marker: "turn_in",
        symbol: "?",
        questTitle: "First Papers at the Registry",
      }),
    ).toEqual({
      title: "[?] Ilse Oduya-Brandt — Turn In Quest",
      subtitle: "Complete: First Papers at the Registry",
    });
    expect(
      formatActorInteractPrompt("Ilse Oduya-Brandt", true, "Clerk", {
        npcId: "#55",
        marker: "in_progress",
        symbol: "?",
        questTitle: "Stock the Locker and Tanks",
      }),
    ).toEqual({
      title: "[?] Talk to Ilse Oduya-Brandt",
      subtitle: "Active quest: Stock the Locker and Tanks",
    });
    expect(formatActorInteractPrompt("Maren Halvorsen", true, "Steward", null)).toEqual({
      title: "Talk to Maren Halvorsen",
      subtitle: "Steward",
    });
    // Guided tour keys append [Step n/7] across available, turn_in, and in_progress prompts
    expect(
      formatActorInteractPrompt("Maren Halvorsen", true, "Steward", {
        npcId: "#42",
        marker: "available",
        symbol: "!",
        questKey: "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll",
        questTitle: "First Papers at the Registry",
      }),
    ).toEqual({
      title: "[!] Maren Halvorsen — Quest Available [Step 1/7]",
      subtitle: "Offer: First Papers at the Registry",
    });
    expect(
      formatActorInteractPrompt("Ilse Oduya-Brandt", true, "Clerk", {
        npcId: "#55",
        marker: "turn_in",
        symbol: "?",
        questKey: "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll",
        questTitle: "First Papers at the Registry",
      }),
    ).toEqual({
      title: "[?] Ilse Oduya-Brandt — Turn In Quest [Step 1/7]",
      subtitle: "Complete: First Papers at the Registry",
    });
    expect(
      formatActorInteractPrompt("Ilse Oduya-Brandt", true, "Clerk", {
        npcId: "#55",
        marker: "in_progress",
        symbol: "?",
        questKey: "tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel",
        questTitle: "Stock the Locker and Tanks",
      }),
    ).toEqual({
      title: "[?] Talk to Ilse Oduya-Brandt [Step 2/7]",
      subtitle: "Active quest: Stock the Locker and Tanks",
    });
    expect(
      formatActorInteractPrompt("Rosalind Qureshi-Mbeki", true, "Prospecting factor", {
        npcId: "#31",
        marker: "recover",
        symbol: "!",
        questKey: "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
        questTitle: "Scan, Sound, and Mine a Landing Site",
      }),
    ).toEqual({
      title: "[!] Rosalind Qureshi-Mbeki — Recover Rig First [Step 6/7]",
      subtitle: "Recover rig (+tv/1 recover go) before turning in: Scan, Sound, and Mine a Landing Site",
    });

    // 2. Stage3D syncs live roomMarkers onto spawned NPCs and updates [E] prompt live
    const ceres = parseNeighborhoodPack(
      readRepoContent("atlas/neighborhood.ceres_freeport.json"),
      "neighborhood.ceres_freeport",
    );
    const dray = parseShipUnitJson(readRepoContent("units/dray.json"), "tacsim.unit.dray");
    const canvas = document.createElement("canvas");
    const prompts: Array<{ title: string; subtitle: string } | null> = [];
    const stage = new TacsimStage3D(canvas, {
      onSendCommand: () => {},
      onPhysicalLocationChanged: () => {},
      onFocusedPromptChanged: (p) => prompts.push(p),
      onInteractableTriggered: () => {},
      isUiBlockingInput: () => false,
    });
    const marenActor = {
      id: "#42",
      name: "Maren Halvorsen",
      isNpc: true,
      isMale: false,
      shortDesc: "Port Watch Orientation Steward",
    };

    stage.syncWorldState({
      stationPack: ceres,
      shipTemplate: dray,
      isAboardShip: false,
      serverStationRoomEntry: "room.c03_arrivals",
      serverShipCompartment: null,
      roomRevision: 1,
      ambient: decodeTacsimRoomAmbient(null),
      visibleActors: [marenActor],
      actorSpeech: {},
      actorComposing: {},
      roomMarkers: [
        {
          npcId: "#42",
          npcName: "Maren Halvorsen",
          marker: "available",
          symbol: "!",
          questKey: "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll",
          questTitle: "First Papers at the Registry",
        },
      ],
      stowageCargoKg: 0,
      holotankData: null,
    });

    expect(stage.getSpawnedActorQuestMarkerForTest("#42")?.marker).toBe("available");
    expect(stage.getSpawnedActorInteractableForTest("#42")?.title).toBe(
      "[!] Maren Halvorsen — Quest Available [Step 1/7]",
    );
    expect(stage.getSpawnedActorInteractableForTest("#42")?.npcMeta?.questMarker?.symbol).toBe("!");

    // Transition marker to turn_in and verify prompt updates in-place
    stage.syncWorldState({
      stationPack: ceres,
      shipTemplate: dray,
      isAboardShip: false,
      serverStationRoomEntry: "room.c03_arrivals",
      serverShipCompartment: null,
      roomRevision: 1,
      ambient: decodeTacsimRoomAmbient(null),
      visibleActors: [marenActor],
      actorSpeech: {},
      actorComposing: {},
      roomMarkers: [
        {
          npcId: "#42",
          npcName: "Maren Halvorsen",
          marker: "turn_in",
          symbol: "?",
          questKey: "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll",
          questTitle: "First Papers at the Registry",
        },
      ],
      stowageCargoKg: 0,
      holotankData: null,
    });
    expect(stage.getSpawnedActorQuestMarkerForTest("#42")?.marker).toBe("turn_in");
    expect(stage.getSpawnedActorInteractableForTest("#42")?.title).toBe(
      "[?] Maren Halvorsen — Turn In Quest [Step 1/7]",
    );

    // Clearing markers reverts NPC prompt cleanly
    stage.syncWorldState({
      stationPack: ceres,
      shipTemplate: dray,
      isAboardShip: false,
      serverStationRoomEntry: "room.c03_arrivals",
      serverShipCompartment: null,
      roomRevision: 1,
      ambient: decodeTacsimRoomAmbient(null),
      visibleActors: [marenActor],
      actorSpeech: {},
      actorComposing: {},
      roomMarkers: [],
      stowageCargoKg: 0,
      holotankData: null,
    });
    expect(stage.getSpawnedActorQuestMarkerForTest("#42")).toBeNull();
    expect(stage.getSpawnedActorInteractableForTest("#42")?.title).toBe("Talk to Maren Halvorsen");
    stage.dispose();

    // 3. Component check: TacsimPortModals NPC dialog exposes [?] Open Quest Dialog handoff for in-progress quest NPC
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 1,
    });
    app.tacsim.observeRoom({
      id: "#10",
      name: "Registry & Co-op Desk",
      desc: [{ text: "Registry desk." }],
      exits: [],
      contents: [],
      ambient: {
        atlas: { pack: "neighborhood.ceres_freeport", entry: "room.c05_registry" },
      },
    } as RoomView);
    app.quests.applyFrame({
      room_id: "#10",
      room_name: "Registry",
      room_markers: [
        {
          npc_id: "#55",
          npc_name: "Ilse Oduya-Brandt",
          marker: "in_progress",
          symbol: "?",
          quest_key: "q.prov",
          quest_title: "Stock the Locker and Tanks",
          category: "guided",
          quest_count: 1,
        },
      ],
      active: [
        {
          key: "q.prov",
          title: "Stock the Locker and Tanks",
          giver_id: "#55",
          giver_name: "Ilse Oduya-Brandt",
          turn_in_id: "#55",
          turn_in_name: "Ilse Oduya-Brandt",
          checkpoints: [],
        },
      ],
      available: [],
      completed: [],
    });
    app.tacsim.openNpcModal({
      id: "#55",
      name: "Ilse Oduya-Brandt",
      bio: "Registry Clerk",
      isNpc: true,
    });
    render(TacsimSceneDeck, { props: { app, onCmd: vi.fn() } });
    await vi.dynamicImportSettled();

    const questBtn = screen.getByRole("button", { name: /\[\?\] Open Quest Dialog/i });
    await fireEvent.click(questBtn);
    await tick();
    expect(app.tacsim.activeModal).toBeNull();
    expect(app.quests.dialogOpen).toBe(true);
    expect(app.quests.dialogNpcId).toBe("#55");
  });

  it("highlights quest trade listings, sets exact quest lot qty, highlights sailing port, and shows quarry checklist", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 1,
    });
    app.tacsim.observeRoom({
      id: "#17",
      name: "Exchange Hall",
      desc: [{ text: "Exchange floor." }],
      exits: [],
      contents: [],
      ambient: {
        atlas: { pack: "neighborhood.ceres_freeport", entry: "room.c07_exchange" },
      },
    } as RoomView);
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "ceres",
      port_name: "Ceres Exchange Hall",
      balance_minor: 500_000,
      balance_text: "5,000.00cr",
      listings: [
        {
          id: 201,
          side: "ask",
          good: "tacsim:metals",
          good_label: "Metals",
          available_qty: 20,
          unit_price_minor: 1500,
          price_text: "15.00cr",
          vendor_name: "Freeport Smelters",
          funded: true,
        },
        {
          id: 202,
          side: "ask",
          good: "tacsim:provisions",
          good_label: "Provisions",
          available_qty: 30,
          unit_price_minor: 900,
          price_text: "9.00cr",
          vendor_name: "Co-op Chandlery",
          funded: true,
        },
      ],
    });
    app.quests.applyFrame({
      schema: 1,
      room_id: "#17",
      room_name: "Exchange Hall",
      room_markers: [],
      available: [],
      completed: [],
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery",
          title: "Metals Down the Corridor",
          checkpoints: [
            {
              id: "deliver_metals",
              title: "Buy 5 tonnes of metals at Ceres and deliver them to Stickney Yards",
              instructions: "Buy 5 metals, run +ship/plan stickney, fly to Stickney Yards, and run +market/sell.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });

    app.tacsim.selectedQtyPreset = 25;
    app.tacsim.activeModal = "trade";
    const deck = render(TacsimSceneDeck, { props: { app, onCmd: vi.fn() } });
    await vi.dynamicImportSettled();

    // 1. Trade banner + 1-click Set Quest Qty (5)
    expect(screen.getByRole("status", { name: /active quest trade guidance/i }).textContent).toContain("METALS");
    const setQtyBtn = screen.getByRole("button", { name: /Set Quest Qty \(5\)/i });
    await fireEvent.click(setQtyBtn);
    await tick();
    expect(app.tacsim.selectedQtyPreset).toBe(5);

    // 2. Sailing tab shows Stickney Yards destination banner + 1-click Select Quest Port
    app.tacsim.selectedDestination = "luna";
    app.tacsim.activeModal = "sailing";
    await tick();
    const selPortBtn = screen.getByRole("button", { name: /Select Quest Port \(stickney\)/i });
    await fireEvent.click(selPortBtn);
    await tick();
    expect(app.tacsim.selectedDestination).toBe("stickney");
    deck.unmount();

    // 3. QuarryScreen renders guided mining checklist for Step 6 and switches wash to carbon
    app.quests.applyFrame({
      schema: 1,
      room_id: "#30",
      room_name: "Freeport Commons",
      room_markers: [],
      available: [],
      completed: [],
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
          title: "Scan, Sound, and Mine a Landing Site",
          checkpoints: [
            { id: "scan_landing_site", title: "Scan site", instructions: "Run +tv/1 scan go.", checked: true, live_ready: true },
            { id: "sound_mineral_pocket", title: "Sound pocket", instructions: "Run +tv/1 sound go.", checked: false, live_ready: false },
            { id: "mine_carbon_ore", title: "Mine 1t carbon_ore", instructions: "Run +tv/1 mine go.", checked: false, live_ready: false },
          ],
        },
      ],
    });
    render(QuarryScreen, { props: { app } });
    await tick();
    const pill = screen.getByRole("status", { name: /quest mining checklist/i });
    expect(pill.textContent).toContain("[✓] Scan Site");
    expect(pill.textContent).toContain("Mine carbon_ore");
    const washBtn = screen.getByRole("button", { name: /CARBON wash/i });
    await fireEvent.click(washBtn);
    expect(app.quarry.family).toBe("carbon");
  });

  it("opens quest dialog directly from Ctrl+K command palette entries", () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 1,
    });
    app.quests.applyFrame({
      schema: 1,
      room_id: "#10",
      room_name: "Port Watch Arrivals",
      room_markers: [
        {
          npc_id: "#42",
          npc_name: "Maren Halvorsen",
          marker: "available",
          symbol: "!",
          quest_key: "q.enroll",
          quest_title: "First Papers at the Registry",
          category: "guided",
          quest_count: 1,
        },
      ],
      available: [
        {
          key: "q.enroll",
          title: "First Papers at the Registry",
          giver_id: "#42",
          giver_name: "Maren Halvorsen",
          turn_in_id: "#55",
          turn_in_name: "Ilse",
          accept_cmd: "+quest/accept #42=tok",
          checkpoints: [],
        },
      ],
      active: [],
      completed: [],
    });

    app.openPalette();
    app.paletteQuery("First Papers");
    const idx = app.paletteEntries.findIndex((e) => e.questAction?.key === "q.enroll");
    expect(idx).toBeGreaterThanOrEqual(0);
    app.paletteSelected = idx;
    app.palettePick(false);
    expect(app.screens.paletteOpen).toBe(false);
    expect(app.quests.dialogOpen).toBe(true);
    expect(app.quests.dialogNpcId).toBe("#42");
  });

  it("renders a 3D golden quest wayfinder trail in TacsimStage3D and guided quest summary in SheetPanel", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 1,
    });
    const pack = app.tacsim.stationPack;
    const startRoom = "room.c03_arrivals";
    let destRoom: string | null = null;
    for (const roomId of pack.rooms.keys()) {
      if (roomId !== startRoom && findStationExitPath(pack, startRoom, roomId).length > 0) {
        destRoom = roomId;
        break;
      }
    }
    expect(destRoom).not.toBeNull();

    const route = computeQuestWayfinderPoints(pack, startRoom, destRoom, 0, 0);
    expect(route).not.toBeNull();
    expect(route!.points.length).toBeGreaterThanOrEqual(2);
    expect(computeQuestWayfinderPoints(pack, startRoom, startRoom, 0, 0)).toBeNull();

    const canvas = document.createElement("canvas");
    const stage = new TacsimStage3D(canvas, {
      onSendCommand: vi.fn(),
      onInteractableTriggered: vi.fn(),
      onFocusedPromptChanged: vi.fn(),
      onPhysicalLocationChanged: vi.fn(),
      isUiBlockingInput: () => false,
    });
    try {
      const baseSync = {
        stationPack: pack,
        shipTemplate: app.tacsim.shipTemplate,
        isAboardShip: false,
        serverStationRoomEntry: startRoom,
        serverShipCompartment: null,
        ambient: app.tacsim.ambient,
        visibleActors: [],
        actorSpeech: {},
        actorComposing: {},
        roomMarkers: [],
        stowageCargoKg: 0,
        holotankData: null,
      };
      stage.syncWorldState({ ...baseSync, roomRevision: 1, questRoomEntry: destRoom });
      const activeTrail = stage.getQuestWayfinderForTest();
      expect(activeTrail.targetRoom).toBe(destRoom);
      expect(activeTrail.hopCount).toBeGreaterThanOrEqual(1);
      expect(activeTrail.childCount).toBe(3);

      // Arriving at the target room clears the 3D wayfinder cleanly
      stage.syncWorldState({
        ...baseSync,
        roomRevision: 2,
        serverStationRoomEntry: destRoom,
        questRoomEntry: destRoom,
      });
      expect(stage.getQuestWayfinderForTest().childCount).toBe(0);
    } finally {
      stage.dispose();
    }

    // SheetPanel shows live guided quest progress and opens Quest Log on click
    expect(
      app.sheet.applyKeyframe({
        target: "#1",
        schema: { ruleset: "tacsim", version: 1, sections: [] },
        approved: { state: "approved", approved: true },
        data: {},
      }),
    ).toBe(true);
    app.quests.applyFrame({
      schema: 1,
      room_id: "#10",
      room_name: "Ceres Concourse",
      room_markers: [],
      available: [],
      active: [
        {
          key: "q.provisions",
          title: "Stock the Locker and Tanks",
          next_step: "Buy at least 5 propellant",
          checkpoints: [
            { id: "prov", title: "Buy 10 provisions", checked: true, live_ready: true },
            { id: "prop", title: "Buy 5 propellant", checked: false, live_ready: false },
          ],
        },
      ],
      completed: [{ key: "q.enroll", title: "First Papers" }],
    });
    const rendered = render(SheetPanel, { props: { app } });
    await tick();
    const card = screen.getByLabelText("guided quest progress");
    expect(card.textContent).toContain("Stock the Locker and Tanks");
    expect(card.textContent).toContain("(1/2)");
    expect(card.textContent).toContain("Completed: 1");
    await fireEvent.click(screen.getByRole("button", { name: "Open Quest Log" }));
    expect(app.quests.logOpen).toBe(true);
    rendered.unmount();
  });

  it("computes multi-hop station quest exit breadcrumbs and renders in-flight quest destination HUD chip", async () => {
    const pack = buildFallbackFreeport();
    const rooms = [...pack.rooms.keys()];
    expect(rooms.length).toBeGreaterThanOrEqual(3);
    const startRoom = rooms[0]!;
    const destRoom = rooms[rooms.length - 1]!;
    const crumb = computeNextQuestExitBreadcrumb(pack, startRoom, destRoom);
    expect(crumb).not.toBeNull();
    expect(crumb!.targetRoomEntry).toBe(destRoom);
    expect(crumb!.hops).toBeGreaterThanOrEqual(1);
    expect(crumb!.nextExitCommand.toLowerCase().startsWith("goto ")).toBe(true);
    expect(computeNextQuestExitBreadcrumb(pack, destRoom, destRoom)).toBeNull();

    // Mounted TacsimSceneDeck renders golden [QUEST] Dest chip aboard ship & at Bridge Helm
    let ws: FakeSocket | null = null;
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (url) => (ws = new FakeSocket(url)),
      random: () => 1,
    });
    app.client.connect("tok", "7");
    const socket = ws as unknown as FakeSocket;
    socket.readyState = 1;
    socket.onopen?.();
    socket.deliver(
      {
        t: "hello",
        d: {
          proto: 1,
          server: "test",
          features: [],
          panels: [PORT_TRADE_FEED, TACSIM_CONTENT_FEED],
        },
      } as OutputEvent,
      0,
    );
    app.tacsim.view3dOpen = true;
    app.tacsim.isAboardShip = true;
    app.tacsim.seatedAtBridgeHelm = true;
    app.tacsim.ambient = {
      ...app.tacsim.ambient,
      hullName: "M/V Starling",
      docked: false,
    };
    app.quests.applyFrame({
      schema: 1,
      room_id: "#50",
      room_name: "M/V Starling - Bridge",
      room_markers: [],
      available: [],
      completed: [],
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery",
          title: "Run Metals to Stickney Yards",
          next_step: "Sail to Stickney Yards (+ship/plan stickney)",
          checkpoints: [
            {
              id: "sail_stickney",
              title: "Sail to Stickney Yards",
              instructions: "Run +ship/plan stickney and depart.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });

    const sent: string[] = [];
    const deck = render(TacsimSceneDeck, {
      props: { app, onCmd: (c: string) => sent.push(c) },
    });
    await tick();
    const destChips = screen.getAllByRole("button", { name: /\[QUEST\]\s+Dest: Stickney Yards/i });
    expect(destChips.length).toBeGreaterThanOrEqual(2); // port-bar + helm visor bar
    await fireEvent.click(destChips[0]!);
    expect(app.tacsim.selectedDestination).toBe("stickney");
    expect(sent).toContain("+ship/plan stickney");
    deck.unmount();
  });

  it("routes cross-port trade quests to local Exchange first when needsOriginExchangeFirst is true, then flips to Berth Gallery", () => {
    const ceres = buildFallbackFreeport();
    const toExchange = computeNextQuestExitBreadcrumb(
      ceres,
      "room.c05_registry",
      "room.p07_receiving",
      true,
    );
    expect(toExchange).not.toBeNull();
    expect(toExchange!.targetRoomEntry).toBe("room.c07_exchange");

    // Already at Exchange Hall while procuring -> null (stay here to buy)
    expect(
      computeNextQuestExitBreadcrumb(ceres, "room.c07_exchange", "room.p07_receiving", true),
    ).toBeNull();

    // Once cargo is loaded (needsOriginExchangeFirst = false) -> routes to Berth Gallery to board
    const toBerth = computeNextQuestExitBreadcrumb(
      ceres,
      "room.c07_exchange",
      "room.p07_receiving",
      false,
    );
    expect(toBerth).not.toBeNull();
    expect(toBerth!.targetRoomEntry).toBe("room.c01_berth_gallery");
    expect(toBerth!.targetRoomName).toContain("Board Ship");
  });

  it("routes Step 6 surface expedition quests from Rosalind's Exchange Hall to Berth Gallery -> Board Ship", () => {
    const ceres = buildFallbackFreeport();
    // Even standing right in room.c07_exchange (Rosalind's turn-in room), needsShipExpedition routes to Berth Gallery!
    const toBerth = computeNextQuestExitBreadcrumb(
      ceres,
      "room.c07_exchange",
      "room.c07_exchange",
      false,
      true,
    );
    expect(toBerth).not.toBeNull();
    expect(toBerth!.targetRoomEntry).toBe("room.c01_berth_gallery");
    expect(toBerth!.targetRoomName).toContain("Board Ship");

    // At Berth Gallery with needsShipExpedition -> +ship/board
    const board = computeNextQuestExitBreadcrumb(
      ceres,
      "room.c01_berth_gallery",
      "room.c07_exchange",
      false,
      true,
    );
    expect(board?.nextExitCommand).toBe("+ship/board");
    expect(board?.nextRoomName).toBe("Board Ship");
  });

  it("Bridge Flight Visor displays between-steps Next Guided destination chip and Step 6 Ground Chart shortcut", async () => {
    let ws: FakeSocket | null = null;
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => (ws = new FakeSocket(u)),
      random: () => 1,
    });
    app.client.connect("tok", "7");
    const socket = ws as unknown as FakeSocket;
    socket.readyState = 1;
    socket.onopen?.();
    socket.deliver(
      {
        t: "hello",
        d: {
          proto: 1,
          server: "test",
          features: [],
          panels: [PORT_TRADE_FEED, TACSIM_CONTENT_FEED],
        },
      } as OutputEvent,
      0,
    );
    app.tacsim.view3dOpen = true;
    app.tacsim.isAboardShip = true;
    app.tacsim.seatedAtBridgeHelm = true;
    app.tacsim.ambient = {
      ...app.tacsim.ambient,
      docked: true,
      port: "Ceres Freeport",
      settledPad: false,
    };
    app.quests.applyFrame({
      schema: 1,
      completed: [
        { key: "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll", title: "S1" },
        { key: "tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel", title: "S2" },
        { key: "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery", title: "S3" },
      ],
      active: [],
      available: [],
    });

    const sent: string[] = [];
    const deck = render(TacsimSceneDeck, {
      props: { app, onCmd: (c: string) => sent.push(c) },
    });
    await tick();
    const destChips = screen.getAllByRole("button", { name: /\[QUEST\]\s+Dest: Stickney Yards/i });
    expect(destChips.length).toBeGreaterThanOrEqual(2);
    await fireEvent.click(destChips[0]!);
    expect(sent).toContain("+ship/plan stickney");

    // Step 6 surface mining active -> visor shows Ground Chart (CARBON) shortcut
    app.quests.applyFrame({
      schema: 1,
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
          title: "Scan, Sound, and Mine a Landing Site",
          checkpoints: [
            { id: "scan_landing_site", title: "Surface scan", instructions: "+tv/1 scan go", checked: false, live_ready: false },
            { id: "mine_carbon_ore", title: "Mine 1t carbon_ore", instructions: "+tv/1 mine go", checked: false, live_ready: false },
          ],
        },
      ],
      available: [],
      completed: [],
    });
    await tick();
    const mineChips = screen.getAllByRole("button", { name: /\[QUEST\]\s+Mine carbon_ore · Ground Chart/i });
    expect(mineChips.length).toBeGreaterThanOrEqual(1);
    await fireEvent.click(mineChips[0]!);
    expect(app.quarry.mode).toBe("ground");
    expect(app.quarry.family).toBe("carbon");
    expect(sent).toContain("+chart/ground");
    deck.unmount();
  });

  it("projects 3D golden quest wayfinder trails aboard ship compartments and clears on arrival", () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 1,
    });
    const tpl = app.tacsim.shipTemplate;
    const shipOrigin = new THREE.Vector3(0, 0, 0);

    const shipRoute = computeShipQuestWayfinderPoints(tpl, "airlock", "bridge", shipOrigin);
    expect(shipRoute).not.toBeNull();
    expect(shipRoute!.targetRoomEntry).toBe("bridge");
    expect(shipRoute!.points.length).toBeGreaterThanOrEqual(2);
    expect(computeShipQuestWayfinderPoints(tpl, "bridge", "bridge", shipOrigin)).toBeNull();

    const canvas = document.createElement("canvas");
    const stage = new TacsimStage3D(canvas, {
      onSendCommand: vi.fn(),
      onInteractableTriggered: vi.fn(),
      onFocusedPromptChanged: vi.fn(),
      onPhysicalLocationChanged: vi.fn(),
      isUiBlockingInput: () => false,
    });
    try {
      const baseSync = {
        stationPack: app.tacsim.stationPack,
        shipTemplate: tpl,
        isAboardShip: true,
        serverStationRoomEntry: null,
        serverShipCompartment: "airlock",
        ambient: app.tacsim.ambient,
        visibleActors: [],
        actorSpeech: {},
        actorComposing: {},
        roomMarkers: [],
        stowageCargoKg: 0,
        holotankData: null,
      };
      stage.syncWorldState({ ...baseSync, roomRevision: 1, questShipCompartment: "bridge" });
      const activeShipTrail = stage.getQuestWayfinderForTest();
      expect(activeShipTrail.targetRoom).toBe("bridge");
      expect(activeShipTrail.hopCount).toBeGreaterThanOrEqual(1);
      expect(activeShipTrail.childCount).toBe(3);

      // Arriving on Bridge clears the 3D ship quest trail cleanly
      stage.syncWorldState({
        ...baseSync,
        roomRevision: 2,
        serverShipCompartment: "bridge",
        questShipCompartment: "bridge",
      });
      expect(stage.getQuestWayfinderForTest().childCount).toBe(0);
    } finally {
      stage.dispose();
    }
  });

  it("renders prioritized turn-in and between-steps Next Guided quest pills inside TacsimSceneDeck 3D HUD", async () => {
    let sock!: FakeSocket;
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => {
        sock = new FakeSocket(u);
        return sock;
      },
      random: () => 1,
    });
    app.client.connect("tok", "7");
    sock.readyState = 1;
    sock.onopen?.();
    sock.deliver(
      {
        t: "hello",
        d: {
          proto: 1,
          server: "test",
          features: [],
          panels: [PORT_TRADE_FEED, TACSIM_CONTENT_FEED],
        },
      } as OutputEvent,
      0,
    );
    app.tacsim.view3dOpen = true;
    app.tacsim.isAboardShip = false;
    app.tacsim.seatedAtBridgeHelm = false;
    app.quests.applyFrame({
      schema: 1,
      room_id: "#15",
      room_name: "Registry & Co-op Desk",
      room_markers: [
        {
          npc_id: "#99",
          npc_name: "Harbor Clerk",
          marker: "available",
          symbol: "!",
          quest_key: "side.offer",
          quest_title: "Side Offer",
          category: "optional",
        },
        {
          npc_id: "#18",
          npc_name: "Ilse Oduya-Brandt",
          marker: "turn_in",
          symbol: "?",
          quest_key: "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll",
          quest_title: "First Papers at the Registry",
          category: "guided",
        },
      ],
      active: [],
      available: [],
      completed: [],
    });

    const deck = render(TacsimSceneDeck, { props: { app, onCmd: vi.fn() } });
    await tick();
    // Turn-in marker '?' wins over earlier '!' offer in the 3D HUD quest pill
    const turnInPill = screen.getByRole("button", { name: /Ilse Oduya-Brandt/i });
    expect(turnInPill.getAttribute("data-ready")).toBe("true");
    expect(turnInPill.textContent).toContain("?");
    expect(turnInPill.textContent).toContain("First Papers at the Registry");

    // Between Steps 1 and 2 with no markers in room -> 3D HUD renders Next Guided (2/7) pill
    app.quests.applyFrame({
      schema: 1,
      room_id: "#10",
      room_name: "Port Watch Arrivals",
      room_markers: [],
      active: [],
      available: [],
      completed: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll",
          title: "First Papers at the Registry",
        },
      ],
    });
    await tick();
    const nextPill = screen.getByRole("button", { name: /Next Guided \(2\/7\): Locker & Tanks/i });
    expect(nextPill.textContent).toContain("Ilse Oduya-Brandt");
    await fireEvent.click(nextPill);
    expect(app.quests.logOpen).toBe(true);
    deck.unmount();
  });

  it("prioritizes turn_in over available and in_progress markers in TacsimStage3D and appends extra quest count", () => {
    const ceres = parseNeighborhoodPack(
      readRepoContent("atlas/neighborhood.ceres_freeport.json"),
      "neighborhood.ceres_freeport",
    );
    const drayP = parseShipUnitJson(readRepoContent("units/dray_p.json"), "tacsim.unit.dray_p");
    const canvas = document.createElement("canvas");
    const mockRenderer = () => ({
      setPixelRatio: () => {},
      setSize: () => {},
      render: () => {},
      dispose: () => {},
      toneMapping: 0 as unknown as import("three").ToneMapping,
      toneMappingExposure: 1,
    });
    const stage = new TacsimStage3D(canvas, {
      onSendCommand: () => {},
      onPhysicalLocationChanged: () => {},
      onFocusedPromptChanged: () => {},
      onInteractableTriggered: () => {},
      isUiBlockingInput: () => false,
      createRenderer: mockRenderer,
    });

    stage.syncWorldState({
      stationPack: ceres,
      shipTemplate: drayP,
      isAboardShip: false,
      serverStationRoomEntry: "room.c05_registry",
      serverShipCompartment: null,
      roomRevision: 1,
      ambient: decodeTacsimRoomAmbient(null),
      visibleActors: [
        { id: "#50", name: "Ilse Oduya-Brandt", isNpc: true, isMale: false, shortDesc: "Registry clerk" },
      ],
      roomMarkers: [
        {
          npcId: "#50",
          npcName: "Ilse Oduya-Brandt",
          marker: "in_progress",
          symbol: "?",
          questKey: "q.active",
          questTitle: "Active Check",
        },
        {
          npcId: "#50",
          npcName: "Ilse Oduya-Brandt",
          marker: "turn_in",
          symbol: "?",
          questKey: "q.turnin",
          questTitle: "First Papers at the Registry",
        },
        {
          npcId: "#50",
          npcName: "Ilse Oduya-Brandt",
          marker: "available",
          symbol: "!",
          questKey: "q.next",
          questTitle: "Locker & Tanks",
        },
      ],
      actorSpeech: {},
      actorComposing: {},
      stowageCargoKg: 0,
      holotankData: null,
    });

    const chosen = stage.getSpawnedActorQuestMarkerForTest("#50");
    expect(chosen?.marker).toBe("turn_in");
    expect(chosen?.symbol).toBe("?");
    expect(chosen?.questKey).toBe("q.turnin");

    const intern = stage as unknown as {
      interactables: Array<{ id: string; title: string; subtitle: string }>;
    };
    const ilseWi = intern.interactables.find((i) => i.id === "actor:#50");
    expect(ilseWi?.title).toBe("[?] Ilse Oduya-Brandt — Turn In Quest");
    expect(ilseWi?.subtitle).toBe("Complete: First Papers at the Registry (+2 more)");
    stage.dispose();
  });

  it("highlights matching 60 Hz Dock button and renders Quest Docking Approach banner in Bridge Flight Visor", async () => {
    let ws: FakeSocket | null = null;
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (url) => (ws = new FakeSocket(url)),
      random: () => 1,
    });
    app.client.connect("tok", "7");
    const sock = ws as unknown as FakeSocket;
    sock.readyState = 1;
    sock.onopen?.();
    sock.deliver(
      {
        t: "hello",
        d: {
          proto: 1,
          server: "test",
          features: [],
          panels: [PORT_TRADE_FEED, TACSIM_CONTENT_FEED],
        },
      } as OutputEvent,
      0,
    );
    sock.deliver(
      {
        t: "panel",
        d: {
          feed: "space.cockpit",
          kind: "keyframe",
          data: { active: true, site_id: "stickney_yards" },
        },
      } as OutputEvent,
      1,
    );
    sock.deliver(
      {
        t: "panel",
        d: {
          feed: "space.docking",
          kind: "keyframe",
          data: { active: true, site_id: "stickney_yards", range_m: 140 },
        },
      } as OutputEvent,
      2,
    );
    app.tacsim.view3dOpen = true;
    app.tacsim.isAboardShip = true;
    app.tacsim.seatedAtBridgeHelm = true;
    app.quests.observeRigStatus({ rig: { slot: 1, state: "out" } });
    app.quests.applyFrame({
      schema: 1,
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery",
          title: "Metals Down the Corridor",
          next_step: "Dock at Stickney Yards and sell 5t metals",
          next_room_entry: "room.p07_receiving",
          checkpoints: [
            {
              id: "deliver_metals",
              title: "Deliver 5t metals to Stickney Yards",
              instructions: "Dock and +market/sell at Stickney.",
              room_entry: "room.p07_receiving",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
      available: [],
      completed: [],
    });

    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    const dockBtn = screen.getByRole("button", { name: /\[Q\] 60 Hz Dock \(stickney\)/i });
    expect(dockBtn.classList.contains("quest-dock")).toBe(true);
    const approachBanner = screen.getByRole("status", { name: "quest docking approach" });
    expect(approachBanner.textContent).toContain("[QUEST DOCK]");
    expect(approachBanner.textContent).toContain("Stickney Yards");
    expect(approachBanner.textContent).toContain("Metals Down the Corridor");
    expect(approachBanner.textContent).toContain("[Step 3/7]");

    // Post-mine Step 6 transitions Bridge Flight Visor & 60 Hz Docking Approach to Ceres Freeport [Step 6/7]
    sock.deliver(
      {
        t: "panel",
        d: {
          feed: "space.cockpit",
          kind: "keyframe",
          data: { active: true, site_id: "ceres_freeport" },
        },
      } as OutputEvent,
      3,
    );
    sock.deliver(
      {
        t: "panel",
        d: {
          feed: "space.docking",
          kind: "keyframe",
          data: { active: true, site_id: "ceres_freeport", range_m: 120 },
        },
      } as OutputEvent,
      4,
    );
    app.tacsim.selectedDestination = "ceres";
    app.quests.applyFrame({
      schema: 1,
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
          title: "Scan, Sound, and Mine a Landing Site",
          next_step: "Return to Ceres Freeport and turn in to Rosalind",
          next_room_entry: "room.c07_exchange",
          checkpoints: [
            { id: "scan_landing_site", title: "Scan site", instructions: "+tv/1 scan go", checked: true, live_ready: true },
            { id: "sound_mineral_pocket", title: "Sound pocket", instructions: "+tv/1 sound go", checked: true, live_ready: true },
            { id: "mine_carbon_ore", title: "Mine 1t carbon_ore", instructions: "+tv/1 mine go", checked: true, live_ready: true },
          ],
        },
      ],
      available: [],
      completed: [],
    });
    await tick();

    const ceresDockBtn = screen.getByRole("button", { name: /\[Q\] 60 Hz Dock \(ceres\)/i });
    expect(ceresDockBtn.classList.contains("quest-dock")).toBe(true);
    const ceresChips = screen.getAllByRole("button", { name: /\[QUEST\]\s+Dest: Ceres Freeport \[Step 6\/7\]/i });
    expect(ceresChips.length).toBeGreaterThanOrEqual(2);
    const ceresApproach = screen.getByRole("status", { name: "quest docking approach" });
    expect(ceresApproach.textContent).toContain("Ceres Freeport");
    expect(ceresApproach.textContent).toContain("[Step 6/7]");

    // Live stowage surfaces [RECOVER RIG FIRST] while 0t ore is stowed, flipping to [ORE HOLD READY] once recovered
    app.tacsim.trade.hullId = "#99";
    app.tacsim.trade.stowage = {
      cargoKg: 0,
      cargoMaxKg: 100_000,
      cargoL: 0,
      cargoMaxL: 120_000,
      propellantKg: 10_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 10,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
    };
    await tick();
    const recDockBanner = screen.getByRole("status", { name: "quest docking approach" });
    expect(recDockBanner.textContent).toContain("[RECOVER RIG FIRST]");
    expect(recDockBanner.classList.contains("recover")).toBe(true);
    expect(recDockBanner.querySelector(".qd-hold")?.classList.contains("recover")).toBe(true);
    app.tacsim.trade.stowage = {
      ...app.tacsim.trade.stowage,
      cargoKg: 1000,
      cargoLines: [{ good: "tacsim:carbon_ore", label: "Carbon Ore", qty: 1, unit: "t", massKg: 1000 }],
    };
    await tick();
    const readyDockBanner = screen.getByRole("status", { name: "quest docking approach" });
    expect(readyDockBanner.textContent).toContain("[ORE HOLD READY]");
    expect(readyDockBanner.classList.contains("recover")).toBe(false);
    expect(readyDockBanner.classList.contains("ready")).toBe(true);
    expect(readyDockBanner.querySelector(".qd-hold")?.classList.contains("ready")).toBe(true);
    deck.unmount();
  });

  it("shows Step n/7 badge, ship deck compartment cue, extra room offer count, and off-port Sail cue in 3D HUD quest pill", async () => {
    let sock!: FakeSocket;
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => {
        sock = new FakeSocket(u);
        return sock;
      },
      random: () => 1,
    });
    app.client.connect("tok", "7");
    sock.readyState = 1;
    sock.onopen?.();
    sock.deliver(
      {
        t: "hello",
        d: {
          proto: 1,
          server: "test",
          features: [],
          panels: [PORT_TRADE_FEED, TACSIM_CONTENT_FEED],
        },
      } as OutputEvent,
      0,
    );
    app.tacsim.view3dOpen = true;
    app.tacsim.isAboardShip = true;
    app.tacsim.seatedAtBridgeHelm = false;
    app.tacsim.serverShipCompartment = "airlock";
    app.tacsim.ambient.docked = true;
    app.tacsim.ambient.port = "ceres";

    // 1. Active Step 3 metals haul aboard ship in airlock -> shows Step 3/7 & Deck: Go to Bridge
    app.quests.applyFrame({
      schema: 1,
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery",
          title: "Metals Down the Corridor",
          next_step: "File +ship/plan stickney and depart",
          next_room_entry: "room.p07_receiving",
          checkpoints: [
            {
              id: "deliver_metals",
              title: "Deliver 5t metals to Stickney",
              instructions: "+ship/plan stickney",
              room_entry: "room.p07_receiving",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
      available: [],
      completed: [],
    });

    const deck = render(TacsimSceneDeck, { props: { app, onCmd: vi.fn() } });
    await tick();
    const activePill = screen.getByRole("button", { name: /Metals Down the Corridor/i });
    expect(activePill.textContent).toContain("[Step 3/7]");
    expect(activePill.textContent).toContain("Deck: Go to Bridge");

    // 2. Idle in station room with multi-quest NPC marker -> appends (+2 more)
    app.tacsim.isAboardShip = false;
    app.quests.applyFrame({
      schema: 1,
      room_markers: [
        {
          npc_id: "#18",
          npc_name: "Ilse Oduya-Brandt",
          marker: "available",
          symbol: "!",
          quest_key: "tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel",
          quest_title: "Stock the Locker and Tanks",
          category: "guided",
          quest_count: 3,
        },
      ],
      active: [],
      available: [],
      completed: [],
    });
    await tick();
    const multiPill = screen.getByRole("button", { name: /Ilse Oduya-Brandt/i });
    expect(multiPill.textContent).toContain("(+2 more)");

    // 3. Between Steps 3 and 4 while still docked at Ceres -> shows off-port Sail cue and opens Completed tab
    app.quests.applyFrame({
      schema: 1,
      room_markers: [],
      active: [],
      available: [],
      completed: [
        { key: "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll", title: "S1" },
        { key: "tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel", title: "S2" },
        { key: "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery", title: "S3" },
      ],
    });
    await tick();
    const nextPill = screen.getByRole("button", { name: /Next Guided \(4\/7\): Return Load/i });
    expect(nextPill.textContent).toContain("Sail: +ship/plan stickney");
    await fireEvent.click(nextPill);
    expect(app.quests.logOpen).toBe(true);
    expect(app.quests.logTab).toBe("completed");

    // 4. All 7 Guided Tour steps complete -> renders Corridor Captain (7/7) mastery pill on 3D HUD
    app.quests.closeModals();
    app.quests.applyFrame({
      schema: 1,
      room_markers: [],
      active: [],
      available: [],
      completed: [
        { key: "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll", title: "S1" },
        { key: "tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel", title: "S2" },
        { key: "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery", title: "S3" },
        { key: "tacsim.quests.guided_onboarding/quest.guide_04_return_haul", title: "S4" },
        { key: "tacsim.quests.guided_onboarding/quest.guide_05_refit_prospector", title: "S5" },
        { key: "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining", title: "S6" },
        { key: "tacsim.quests.guided_onboarding/quest.guide_07_sell_mined_ore", title: "S7" },
      ],
    });
    await tick();
    const masteredPill = screen.getByRole("button", { name: /Corridor Captain \(7\/7\)/i });
    expect(masteredPill.textContent).toContain("Guided Tour Complete");
    await fireEvent.click(masteredPill);
    expect(app.quests.logOpen).toBe(true);
    expect(app.quests.logTab).toBe("completed");
    deck.unmount();
  });

  it("shows live pre-flight, Step 6 rig recovery gate, and arrived +ship/leave handoff on Bridge Helm quest chips", async () => {
    let sock!: FakeSocket;
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => {
        sock = new FakeSocket(u);
        return sock;
      },
      random: () => 1,
    });
    app.client.connect("tok", "7");
    sock.readyState = 1;
    sock.onopen?.();
    sock.deliver(
      {
        t: "hello",
        d: {
          proto: 1,
          server: "test",
          features: [],
          panels: [PORT_TRADE_FEED, TACSIM_CONTENT_FEED],
        },
      } as OutputEvent,
      0,
    );
    const onCmd = vi.fn();
    app.tacsim.view3dOpen = true;
    app.tacsim.isAboardShip = true;
    app.tacsim.seatedAtBridgeHelm = true;
    app.tacsim.serverShipCompartment = "bridge";
    app.tacsim.ambient.docked = true;
    app.tacsim.ambient.settledPad = false;
    app.tacsim.ambient.port = "ceres";
    app.tacsim.trade.hullId = "#99";
    app.tacsim.trade.hullPort = "ceres";
    app.tacsim.trade.stowage = {
      cargoKg: 0,
      cargoMaxKg: 100_000,
      cargoL: 0,
      cargoMaxL: 120_000,
      propellantKg: 12_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 12,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
    };

    // 1. Step 3 with 0/5t metals at Ceres -> [CHECK HOLD], then with 5/5t metals -> [RUN +SHIP/PLAN]
    app.quests.observeRigStatus({ rig: { slot: 1, state: "out" } });
    app.quests.applyFrame({
      schema: 1,
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery",
          title: "Metals Down the Corridor",
          next_room_entry: "room.p07_receiving",
          checkpoints: [
            {
              id: "deliver_metals",
              title: "Buy 5 tonnes of metals at Ceres and deliver to Stickney",
              instructions: "Run +ship/plan stickney and sell 5t metals.",
              room_entry: "room.p07_receiving",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
      available: [],
      completed: [],
    });
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();
    expect(
      screen.getAllByRole("button", { name: /Dest: Stickney Yards \[Step 3\/7\] · \[CHECK HOLD\]/i }).length,
    ).toBeGreaterThanOrEqual(2);

    app.tacsim.trade.stowage = {
      ...app.tacsim.trade.stowage,
      cargoKg: 5000,
      cargoLines: [{ good: "tacsim:metals", label: "Metals", qty: 5, unit: "u", massKg: 5000 }],
    };
    await tick();
    expect(
      screen.getAllByRole("button", { name: /Dest: Stickney Yards \[Step 3\/7\] · \[RUN \+SHIP\/PLAN\]/i }).length,
    ).toBeGreaterThanOrEqual(2);

    // 2. Arrived & docked at Stickney Yards -> switches to [QUEST ARRIVED] + clicks +ship/leave
    app.tacsim.ambient.port = "stickney";
    app.tacsim.trade.hullPort = "stickney";
    await tick();
    const arrivedChips = screen.getAllByRole("button", {
      name: /\[QUEST ARRIVED\]\s+At Stickney Yards · \+ship\/leave \[Step 3\/7\]/i,
    });
    expect(arrivedChips.length).toBeGreaterThanOrEqual(2);
    await fireEvent.click(arrivedChips[0]!);
    expect(onCmd).toHaveBeenCalledWith("+ship/leave");

    // 3. Step 6 post-mine settled on landing pad: 0t carbon_ore -> [RECOVER RIG FIRST] (+tv/1 recover go), 1t stowed -> [ORE HOLD READY]
    onCmd.mockClear();
    app.tacsim.ambient.docked = false;
    app.tacsim.ambient.settledPad = true;
    app.tacsim.ambient.port = "ceres";
    app.tacsim.trade.stowage = {
      ...app.tacsim.trade.stowage,
      cargoKg: 0,
      cargoLines: [],
    };
    app.quests.applyFrame({
      schema: 1,
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
          title: "Scan, Sound, and Mine a Landing Site",
          next_room_entry: "room.c07_exchange",
          checkpoints: [
            { id: "scan_landing_site", title: "Scan site", instructions: "+tv/1 scan go", checked: true, live_ready: true },
            { id: "sound_mineral_pocket", title: "Sound pocket", instructions: "+tv/1 sound go", checked: true, live_ready: true },
            { id: "mine_carbon_ore", title: "Mine 1t carbon_ore", instructions: "+tv/1 mine go", checked: true, live_ready: true },
          ],
        },
      ],
      available: [],
      completed: [],
    });
    await tick();
    const recoverChips = screen.getAllByRole("button", {
      name: /\[RECOVER RIG FIRST\]\s+Recover Rig \(\+tv\/1 recover go\) \[Step 6\/7\]/i,
    });
    expect(recoverChips.length).toBeGreaterThanOrEqual(2);
    for (const chip of recoverChips) {
      expect(chip.classList.contains("recover")).toBe(true);
      expect(chip.classList.contains("warn")).toBe(false);
    }
    await fireEvent.click(recoverChips[0]!);
    expect(onCmd).toHaveBeenCalledWith("+tv/1 recover go");

    app.tacsim.trade.stowage = {
      ...app.tacsim.trade.stowage,
      cargoKg: 1000,
      cargoLines: [{ good: "tacsim:carbon_ore", label: "Carbon Ore", qty: 1, unit: "u", massKg: 1000 }],
    };
    await tick();
    const readyChips = screen.getAllByRole("button", {
      name: /\[ORE HOLD READY\]\s+Dest: Ceres Freeport \[Step 6\/7\]/i,
    });
    expect(readyChips.length).toBeGreaterThanOrEqual(2);
    for (const chip of readyChips) {
      expect(chip.classList.contains("arrived")).toBe(true);
      expect(chip.classList.contains("recover")).toBe(false);
    }
    deck.unmount();
  });

  it("surfaces live hold readiness, crimson rig-recovery alert & between-steps deck directives inside the 3D quest HUD pill", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 1,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.isAboardShip = true;
    app.tacsim.seatedAtBridgeHelm = false;
    app.tacsim.serverShipCompartment = "bridge";
    app.tacsim.ambient = {
      ...decodeTacsimRoomAmbient(null),
      docked: false,
      settledPad: true,
      port: "ceres",
    };
    app.tacsim.trade.hullId = "#99";
    app.tacsim.trade.stowage = {
      ...app.tacsim.trade.stowage,
      cargoKg: 0,
      propellantKg: 12_000,
      provisionsCrewDays: 10,
      cargoLines: [],
    };
    app.quests.observeRigStatus({ rig: { slot: 1, state: "out" } });
    app.quests.applyFrame({
      schema: 1,
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
          title: "Scan, Sound, and Mine a Landing Site",
          next_room_entry: "room.c07_exchange",
          next_step: "Recover rig and return to Ceres Exchange",
          ready_to_finish: true,
          checkpoints: [
            { id: "scan_landing_site", title: "Scan site", checked: true, live_ready: true },
            { id: "sound_mineral_pocket", title: "Sound pocket", checked: true, live_ready: true },
            { id: "mine_carbon_ore", title: "Mine 1t carbon_ore", checked: true, live_ready: true },
          ],
        },
      ],
      available: [],
      completed: [],
    });

    const deck = render(TacsimSceneDeck, { props: { app, onCmd: vi.fn() } });
    await tick();

    // 1. Step 6 post-mine with 0t ore stowed while on bridge -> data-recover="true", data-ready="false", Deck: Go to Vehicle Bay (Recover Rig)
    const pillRecover = deck.container.querySelector(".quest-hud-pill") as HTMLButtonElement;
    expect(pillRecover).toBeTruthy();
    expect(pillRecover.getAttribute("data-recover")).toBe("true");
    expect(pillRecover.getAttribute("data-ready")).toBe("false");
    expect(pillRecover.textContent).toContain("Deck: Go to Vehicle Bay (Recover Rig)");
    expect(pillRecover.textContent).toContain("[RECOVER RIG FIRST]");

    // 2. Rig recovered (1t carbon_ore stowed) while in bay -> flips to Deck: Go to Bridge + [ORE HOLD READY]
    app.tacsim.serverShipCompartment = "bay";
    app.tacsim.trade.stowage = {
      ...app.tacsim.trade.stowage,
      cargoKg: 1000,
      cargoLines: [{ good: "tacsim:carbon_ore", label: "Carbon Ore", qty: 1, unit: "u", massKg: 1000 }],
    };
    await tick();
    const pillOre = deck.container.querySelector(".quest-hud-pill") as HTMLButtonElement;
    expect(pillOre.getAttribute("data-recover")).toBe("false");
    expect(pillOre.getAttribute("data-ready")).toBe("true");
    expect(pillOre.textContent).toContain("Deck: Go to Bridge");
    expect(pillOre.textContent).toContain("[ORE HOLD READY]");

    // 3. Between steps aboard ship docked at Stickney on bridge -> Deck: Go to Airlock for Jonas (Step 4/7)
    app.tacsim.serverShipCompartment = "bridge";
    app.tacsim.ambient = {
      ...decodeTacsimRoomAmbient(null),
      docked: true,
      settledPad: false,
      port: "stickney",
    };
    app.quests.applyFrame({
      schema: 1,
      active: [],
      available: [],
      completed: [
        { key: "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll", title: "S1" },
        { key: "tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel", title: "S2" },
        { key: "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery", title: "S3" },
      ],
    });
    await tick();
    const pillNext = deck.container.querySelector(".quest-hud-pill") as HTMLButtonElement;
    expect(pillNext.textContent).toContain("Next Guided (4/7)");
    expect(pillNext.textContent).toContain("Deck: Go to Airlock");

    // 4. Focused 3D interact-banner sets data-quest-prompt="recover" for Recover Rig First prompts
    app.tacsim.focusedPrompt = {
      title: "[!] Rosalind Qureshi-Mbeki — Recover Rig First [Step 6/7]",
      subtitle: "Recover rig (+tv/1 recover go) before turning in: Scan, Sound, and Mine a Landing Site",
    };
    await tick();
    const recBanner = deck.container.querySelector(".interact-banner") as HTMLButtonElement;
    expect(recBanner).toBeTruthy();
    expect(recBanner.getAttribute("data-quest-prompt")).toBe("recover");
    deck.unmount();
  });

  it("contextualQuickActions and TacsimSceneDeck surface semantic Step 5 refit & Step 6 rig-recovery quick buttons", async () => {
    // 1. Unit assertions on contextualQuickActions across bay, hold, bridge, registry, exchange
    const bayRecover = contextualQuickActions("bay", true, false, "ceres", "neighborhood.ceres_freeport", {
      needsRigRecovery: true,
    });
    expect(bayRecover[0]).toMatchObject({
      label: "[!] Recover Rig 1",
      action: "+tv/1 recover go",
      tone: "recover",
    });

    const bayReady = contextualQuickActions("bay", true, false, "ceres", "neighborhood.ceres_freeport", {
      oreHoldReady: true,
    });
    expect(bayReady[0]).toMatchObject({
      label: "[Q] Back to Hold",
      action: "+tv/bay out",
      tone: "ready",
    });

    const holdRecover = contextualQuickActions("hold", true, false, "ceres", "neighborhood.ceres_freeport", {
      needsRigRecovery: true,
    });
    expect(holdRecover[0]).toMatchObject({
      label: "[!] Vehicle Bay (Recover)",
      action: "+tv/bay in",
      tone: "recover",
    });

    const regBlocked = contextualQuickActions("room.c05_registry", false, false, "ceres", "neighborhood.ceres_freeport", {
      wantsRefit: true,
      refitHoldBlocked: true,
    });
    expect(regBlocked[0]).toMatchObject({
      label: "[!] Clear Hold (Exchange)",
      action: "ui:open_trade",
      tone: "warn",
    });

    const regReady = contextualQuickActions("room.c05_registry", false, false, "ceres", "neighborhood.ceres_freeport", {
      wantsRefit: true,
      refitHoldBlocked: false,
    });
    expect(regReady[0]).toMatchObject({
      label: "[Q] Refit Dray-P",
      action: "+coop/refit prospector",
      tone: "ready",
    });

    // 2. Live component test in TacsimSceneDeck: Step 6 bay transitions live from recover -> ready
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 1,
    });
    const cmds: string[] = [];
    app.tacsim.view3dOpen = false;
    app.tacsim.isAboardShip = true;
    app.tacsim.serverShipCompartment = "bay";
    app.tacsim.trade.hullId = "#99";
    app.tacsim.trade.stowage = {
      cargoKg: 0,
      cargoMaxKg: 100000,
      cargoL: 0,
      cargoMaxL: 100000,
      propellantKg: 10000,
      propellantMaxKg: 80000,
      provisionsCrewDays: 10,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
    };
    app.quests.observeRigStatus({ rig: { slot: 1, state: "out" } });
    app.quests.applyFrame({
      schema: 1,
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
          title: "Scan, Sound, and Mine a Landing Site",
          summary: "Mine 1t carbon_ore",
          giver_id: "#31",
          giver_name: "Rosalind Qureshi-Mbeki",
          turn_in_id: "#31",
          turn_in_name: "Rosalind Qureshi-Mbeki",
          next_step: "Recover rig and return",
          ready_to_finish: true,
          can_finish_now: false,
          checkpoints: [
            { id: "scan_landing_site", title: "Scan", checked: true, live_ready: true },
            { id: "sound_mineral_pocket", title: "Sound", checked: true, live_ready: true },
            { id: "mine_carbon_ore", title: "Mine 1t carbon_ore", checked: true, live_ready: true },
          ],
        },
      ],
      available: [],
      completed: [],
    });

    const deck = render(TacsimSceneDeck, { props: { app, onCmd: (c) => cmds.push(c) } });
    await tick();

    const firstRecoverBtn = deck.container.querySelector(".quick-actions .qbtn") as HTMLButtonElement;
    expect(firstRecoverBtn).toBeTruthy();
    expect(firstRecoverBtn.textContent?.trim()).toBe("[!] Recover Rig 1");
    expect(firstRecoverBtn.getAttribute("data-tone")).toBe("recover");
    firstRecoverBtn.click();
    expect(cmds).toContain("+tv/1 recover go");

    // Stow 1t carbon_ore -> quick action flips live to emerald [Q] Back to Hold
    app.tacsim.trade.stowage = {
      ...app.tacsim.trade.stowage,
      cargoKg: 1000,
      cargoLines: [{ good: "tacsim:carbon_ore", label: "Carbon Ore", qty: 1, unit: "u", massKg: 1000 }],
    };
    await tick();
    const firstReadyBtn = deck.container.querySelector(".quick-actions .qbtn") as HTMLButtonElement;
    expect(firstReadyBtn.textContent?.trim()).toBe("[Q] Back to Hold");
    expect(firstReadyBtn.getAttribute("data-tone")).toBe("ready");
    deck.unmount();
  });

  it("contextualQuickActions and TacsimSceneDeck guard docked ship compartments when origin restock or pre-landing flight is needed", async () => {
    // 1. Unit checks across bay, hold, bridge, airlock, and seated helm when origin restock is needed
    for (const comp of ["bay", "hold", "bridge", "airlock"]) {
      const acts = contextualQuickActions(comp, true, false, "ceres", "neighborhood.ceres_freeport", {
        wantsMiningLaunch: true,
        needsOriginRestock: true,
        dockedAtStationPort: true,
      });
      expect(acts[0]).toMatchObject({
        label: "[!] Step Ashore (Restock)",
        action: "+ship/leave",
        tone: "warn",
      });
    }
    const helmActs = contextualQuickActions("bridge", true, true, "ceres", "neighborhood.ceres_freeport", {
      wantsMiningLaunch: true,
      needsOriginRestock: true,
      dockedAtStationPort: true,
    });
    expect(helmActs[1]).toMatchObject({
      label: "[!] Step Ashore (Restock)",
      action: "+ship/leave",
      tone: "warn",
    });

    // 2. Stocked at station port before landing -> bay promotes Freeport Commons plan, hold promotes Sailing Plan
    const bayDockedStocked = contextualQuickActions("bay", true, false, "ceres", "neighborhood.ceres_freeport", {
      wantsMiningLaunch: true,
      needsOriginRestock: false,
      dockedAtStationPort: true,
    });
    expect(bayDockedStocked[0]).toMatchObject({
      label: "[Q] Plan: Freeport Commons",
      action: "+ship/plan commons",
      tone: "ready",
    });
    const holdDockedStocked = contextualQuickActions("hold", true, false, "ceres", "neighborhood.ceres_freeport", {
      wantsMiningLaunch: true,
      needsOriginRestock: false,
      dockedAtStationPort: true,
    });
    expect(holdDockedStocked[0]).toMatchObject({
      label: "[Q] Sailing Plan",
      action: "ui:open_sailing",
      tone: "ready",
    });

    // 3. Settled on surface pad (dockedAtStationPort=false) -> restores [Q] Launch Rig 1 and [Q] Vehicle Bay
    const baySurface = contextualQuickActions("bay", true, false, "commons", "neighborhood.ceres_freeport", {
      wantsMiningLaunch: true,
      needsOriginRestock: false,
      dockedAtStationPort: false,
    });
    expect(baySurface[0]).toMatchObject({
      label: "[Q] Launch Rig 1",
      action: "+tv/1 launch go",
      tone: "quest",
    });

    // 4. Live TacsimSceneDeck in docked Vehicle Bay at Ceres with 0d provisions -> [CHECK HOLD] chip + Step Ashore quick button
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 1,
    });
    const cmds: string[] = [];
    app.tacsim.view3dOpen = false;
    app.tacsim.isAboardShip = true;
    app.tacsim.serverShipCompartment = "bay";
    app.tacsim.ambient = {
      ...app.tacsim.ambient,
      docked: true,
      settledPad: false,
      port: "ceres",
      hullName: "Starling",
    };
    app.tacsim.trade.hullId = "#99";
    app.tacsim.trade.hullPort = "ceres";
    app.tacsim.trade.stowage = {
      cargoKg: 0,
      cargoMaxKg: 100000,
      cargoL: 0,
      cargoMaxL: 100000,
      propellantKg: 10000,
      propellantMaxKg: 80000,
      provisionsCrewDays: 0,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
    };
    app.quests.applyFrame({
      schema: 1,
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
          title: "Scan, Sound, and Mine a Landing Site",
          summary: "Mine 1t carbon_ore",
          giver_id: "#31",
          giver_name: "Rosalind Qureshi-Mbeki",
          turn_in_id: "#31",
          turn_in_name: "Rosalind Qureshi-Mbeki",
          next_room_entry: "room.c07_exchange",
          next_step: "Scan and mine at a Ceres landing site",
          ready_to_finish: false,
          can_finish_now: false,
          checkpoints: [
            { id: "scan_landing_site", title: "Scan", checked: false, live_ready: false },
            { id: "sound_mineral_pocket", title: "Sound", checked: false, live_ready: false },
            { id: "mine_carbon_ore", title: "Mine 1t carbon_ore", checked: false, live_ready: false },
          ],
        },
      ],
      available: [],
      completed: [],
    });

    const deck = render(TacsimSceneDeck, { props: { app, onCmd: (c) => cmds.push(c) } });
    await tick();

    const chip = deck.container.querySelector(".quest-dest-chip") as HTMLButtonElement;
    expect(chip).toBeTruthy();
    expect(chip.classList.contains("warn")).toBe(true);
    expect(chip.textContent).toContain("[CHECK HOLD]");
    expect(chip.textContent).toContain("Restock provisions at Co-op Chandlery");

    const firstBtn = deck.container.querySelector(".quick-actions .qbtn") as HTMLButtonElement;
    expect(firstBtn.textContent?.trim()).toBe("[!] Step Ashore (Restock)");
    expect(firstBtn.getAttribute("data-tone")).toBe("warn");
    firstBtn.click();
    expect(cmds).toContain("+ship/leave");

    // Restock provisions while still docked at Ceres -> flips to [Q] Plan: Freeport Commons
    app.tacsim.trade.stowage = { ...app.tacsim.trade.stowage, provisionsCrewDays: 10 };
    await tick();
    const stockedBtn = deck.container.querySelector(".quick-actions .qbtn") as HTMLButtonElement;
    expect(stockedBtn.textContent?.trim()).toBe("[Q] Plan: Freeport Commons");
    expect(stockedBtn.getAttribute("data-tone")).toBe("ready");

    // Settle on Freeport Commons pad -> flips to [Q] Launch Rig 1
    app.tacsim.ambient = { ...app.tacsim.ambient, settledPad: true, port: "commons" };
    await tick();
    const padBtn = deck.container.querySelector(".quick-actions .qbtn") as HTMLButtonElement;
    expect(padBtn.textContent?.trim()).toBe("[Q] Launch Rig 1");
    expect(padBtn.getAttribute("data-tone")).toBe("quest");
    deck.unmount();
  });

  it("shows clickable secondary ready turn-in badge on 3D HUD alongside an in-progress tracked quest", async () => {
    let sock!: FakeSocket;
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => {
        sock = new FakeSocket(u);
        return sock;
      },
      random: () => 1,
    });
    app.client.connect("tok", "7");
    sock.readyState = 1;
    sock.onopen?.();
    sock.deliver(
      {
        t: "hello",
        d: {
          proto: 1,
          server: "test",
          features: [],
          panels: [PORT_TRADE_FEED, TACSIM_CONTENT_FEED],
        },
      } as OutputEvent,
      0,
    );
    app.tacsim.view3dOpen = true;
    app.quests.applyFrame({
      schema: 1,
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery",
          title: "Deliver Metals to Stickney Yards",
          next_step: "Buy 5t metals at Exchange Hall",
          checkpoints: [],
        },
        {
          key: "side.ceres_assay_receipt",
          title: "Assay Receipt Delivery",
          turn_in_name: "Broker Nadia",
          can_finish_now: true,
          ready_to_finish: true,
          finish_cmd: "+quest/finish side.ceres_assay_receipt",
          checkpoints: [],
        },
      ],
    });
    app.quests.trackedKey = "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery";
    const openDialog = vi.spyOn(app.quests, "openQuestDialog");

    const deck = render(TacsimSceneDeck, { props: { app, onCmd: vi.fn() } });
    await tick();
    const secBtn = deck.getByRole("button", { name: "secondary ready turn-in" });
    expect(secBtn.textContent).toContain("Turn in: Assay Receipt Delivery");
    secBtn.click();
    expect(openDialog).toHaveBeenCalledWith("side.ceres_assay_receipt");
    deck.unmount();
  });

  it("guards docked ship compartments with Step Ashore actions for Step 5 refit, origin cargo procurement, and arrived turn-in", async () => {
    // 1. Unit checks across bridge, hold, airlock, bay, and seated helm
    for (const [reason, expectedLabel, expectedTone] of [
      ["clear_hold", "[!] Step Ashore (Clear Hold)", "warn"],
      ["buy_cargo", "[!] Step Ashore (Buy Cargo)", "warn"],
      ["refit", "[Q] Step Ashore (Refit Dray-P)", "ready"],
      ["arrived", "[Q] Step Ashore (+ship/leave)", "ready"],
    ] as const) {
      for (const comp of ["bridge", "hold", "airlock", "bay"]) {
        const acts = contextualQuickActions(comp, true, false, "ceres", "neighborhood.ceres_freeport", {
          dockedAtStationPort: true,
          stepAshoreReason: reason,
        });
        expect(acts[0]).toMatchObject({
          label: expectedLabel,
          action: "+ship/leave",
          tone: expectedTone,
        });
      }
      const helmActs = contextualQuickActions("bridge", true, true, "ceres", "neighborhood.ceres_freeport", {
        dockedAtStationPort: true,
        stepAshoreReason: reason,
      });
      expect(helmActs[1]).toMatchObject({
        label: expectedLabel,
        action: "+ship/leave",
        tone: expectedTone,
      });
    }

    // 2. Live TacsimSceneDeck docked aboard Bridge at Ceres during Step 5 refit:
    //    stores > 0 -> [!] Step Ashore (Clear Hold); empty hold -> [Q] Step Ashore (Refit Dray-P)
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 1,
    });
    const cmds: string[] = [];
    app.tacsim.view3dOpen = false;
    app.tacsim.isAboardShip = true;
    app.tacsim.serverShipCompartment = "bridge";
    app.tacsim.ambient = {
      ...app.tacsim.ambient,
      docked: true,
      settledPad: false,
      port: "ceres",
      hullName: "Starling",
    };
    app.tacsim.trade.hullId = "#99";
    app.tacsim.trade.hullPort = "ceres";
    app.tacsim.trade.stowage = {
      cargoKg: 2000,
      cargoMaxKg: 100000,
      cargoL: 1000,
      cargoMaxL: 100000,
      propellantKg: 10000,
      propellantMaxKg: 80000,
      provisionsCrewDays: 10,
      provisionsMaxCrewDays: 120,
      cargoLines: [{ good: "tacsim:metals", label: "Metals", qty: 2, unit: "t", massKg: 2000, volumeL: 1000 }],
    };
    app.quests.applyFrame({
      schema: 1,
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_05_refit_prospector",
          title: "Refit to a Dray-P Prospector",
          next_room_entry: "room.c05_registry",
          next_step: "Empty cargo and provisions, then run +coop/refit prospector",
          checkpoints: [
            {
              id: "refit_dray_prospector",
              title: "Refit hull to Dray-P Prospector",
              instructions: "Run +coop/refit prospector at Ceres Registry.",
              room_entry: "room.c05_registry",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
      available: [],
      completed: [],
    });

    const deck = render(TacsimSceneDeck, { props: { app, onCmd: (c) => cmds.push(c) } });
    await tick();
    const clearBtn = deck.container.querySelector(".quick-actions .qbtn") as HTMLButtonElement;
    expect(clearBtn.textContent?.trim()).toBe("[!] Step Ashore (Clear Hold)");
    expect(clearBtn.getAttribute("data-tone")).toBe("warn");
    clearBtn.click();
    expect(cmds).toContain("+ship/leave");

    // Empty cargo (provisions stay aboard) -> flips live to emerald [Q] Step Ashore (Refit Dray-P)
    app.tacsim.trade.stowage = { ...app.tacsim.trade.stowage, cargoKg: 0, cargoL: 0, cargoLines: [] };
    await tick();
    const refitBtn = deck.container.querySelector(".quick-actions .qbtn") as HTMLButtonElement;
    expect(refitBtn.textContent?.trim()).toBe("[Q] Step Ashore (Refit Dray-P)");
    expect(refitBtn.getAttribute("data-tone")).toBe("ready");
    deck.unmount();
  });

  it("guards Bridge and Port Bar quest destination chip clicks against premature undock when cargo, restock, or mined ore is missing", async () => {
    let sock!: FakeSocket;
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => {
        sock = new FakeSocket(u);
        return sock;
      },
      random: () => 1,
    });
    app.client.connect("tok", "7");
    sock.readyState = 1;
    sock.onopen?.();
    sock.deliver(
      {
        t: "hello",
        d: {
          proto: 1,
          server: "test",
          features: [],
          panels: [PORT_TRADE_FEED, TACSIM_CONTENT_FEED],
        },
      } as OutputEvent,
      0,
    );
    const cmds: string[] = [];
    app.tacsim.view3dOpen = false;
    app.tacsim.isAboardShip = true;
    app.tacsim.serverShipCompartment = "bridge";
    app.tacsim.ambient = {
      ...app.tacsim.ambient,
      docked: true,
      settledPad: false,
      port: "ceres",
      hullName: "Starling",
    };
    app.tacsim.trade.hullId = "#99";
    app.tacsim.trade.hullPort = "ceres";
    app.tacsim.trade.stowage = {
      cargoKg: 0,
      cargoMaxKg: 100000,
      cargoL: 0,
      cargoMaxL: 100000,
      propellantKg: 12000,
      propellantMaxKg: 80000,
      provisionsCrewDays: 10,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
    };
    app.quests.applyFrame({
      schema: 1,
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery",
          title: "Metals Down the Corridor",
          next_room_entry: "room.p07_receiving",
          checkpoints: [
            {
              id: "deliver_metals",
              title: "Buy 5 tonnes of metals at Ceres and deliver them to Stickney Yards",
              instructions: "Buy 5t metals then +ship/plan stickney and +market/sell.",
              room_entry: "room.p07_receiving",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
      available: [],
      completed: [],
    });

    const deck = render(TacsimSceneDeck, { props: { app, onCmd: (c) => cmds.push(c) } });
    await tick();

    // 1. Step 3 missing metals at Ceres -> chip prompts Buy metals (+ship/leave)
    const chip1 = deck.container.querySelector(".quest-dest-chip") as HTMLButtonElement;
    expect(chip1.textContent).toContain("[CHECK HOLD]");
    expect(chip1.textContent).toContain("Buy metals (+ship/leave)");
    chip1.click();
    expect(cmds[cmds.length - 1]).toBe("+ship/leave");

    // 2. Step 3 metals stowed but 0d provisions -> chip prompts Restock provisions (+ship/leave)
    app.tacsim.trade.stowage = {
      ...app.tacsim.trade.stowage,
      cargoKg: 5000,
      provisionsCrewDays: 0,
      cargoLines: [{ good: "tacsim:metals", label: "Metals", qty: 5, unit: "t", massKg: 5000 }],
    };
    await tick();
    expect(chip1.textContent).toContain("Restock provisions (+ship/leave)");
    chip1.click();
    expect(cmds[cmds.length - 1]).toBe("+ship/leave");

    // 3. Step 3 metals + provisions + propellant ready -> chip shows [RUN +SHIP/PLAN] and plans Stickney
    app.tacsim.trade.stowage = { ...app.tacsim.trade.stowage, provisionsCrewDays: 10 };
    await tick();
    expect(chip1.textContent).toContain("[RUN +SHIP/PLAN]");
    chip1.click();
    expect(cmds[cmds.length - 1]).toBe("+ship/plan stickney");

    // 4. Step 7 missing mined carbon_ore at Ceres -> chip emits +tv/1 recover go instead of +ship/plan stickney
    app.tacsim.trade.stowage = { ...app.tacsim.trade.stowage, cargoKg: 0, cargoLines: [] };
    app.quests.applyFrame({
      schema: 1,
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_07_sell_mined_ore",
          title: "Deliver Your Mined Ore to Market",
          next_room_entry: "room.p11_service",
          checkpoints: [
            {
              id: "sell_carbon_ore",
              title: "Sell at least 1 tonne of carbon ore at Stickney Yards",
              instructions: "Fly +ship/plan stickney and +market/sell carbon_ore.",
              room_entry: "room.p11_service",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
      available: [],
      completed: [],
    });
    await tick();
    expect(chip1.textContent).toContain("+tv/1 recover go");
    chip1.click();
    expect(cmds[cmds.length - 1]).toBe("+tv/1 recover go");
    deck.unmount();
  });

  it("spawns Bridge player clear of holotank pedestal, auto-subscribes Bridge space feeds, and renders voyage ETA", async () => {
    const dray = parseShipUnitJson(readRepoContent("units/dray.json"), "tacsim.unit.dray");
    const bridge = dray.compartments.get("bridge")!;
    const spawn = computeShipCompartmentSpawnOffset(bridge);
    // Bridge holotank pedestal occupies X in [-0.85, +0.85], Z in [cz - 0.45, cz + 1.25]
    const insideHolotank =
      Math.abs(spawn.x - 0) < 0.85 + 0.36 &&
      spawn.z > bridge.localCenter.z - 0.45 - 0.36 &&
      spawn.z < bridge.localCenter.z + 1.25 + 0.36;
    expect(insideHolotank).toBe(false);

    // Auto-subscribing to space.holotank and space.cockpit on Bridge entry (before clicking Take Bridge Helm)
    const subscribed: string[] = [];
    const sent: string[] = [];
    const store = new TacsimPortStore({
      sendCommand: (line) => sent.push(line),
      hasPanel: (feed) => feed === "space.holotank" || feed === "space.cockpit" || feed === PORT_TRADE_FEED,
      subscribePanel: (feed) => {
        subscribed.push(feed);
        return true;
      },
      selfCharacterId: () => "#10",
    });

    store.observeRoom({
      id: "#414",
      name: "phoenix — Bridge",
      desc: [{ text: "Two acceleration couches face a curve of flat displays." }],
      exits: [],
      contents: [],
      ambient: {},
    });
    expect(store.isAboardShip).toBe(true);
    expect(store.serverShipCompartment).toBe("bridge");
    expect(subscribed).toContain("space.holotank");
    expect(subscribed).toContain("space.cockpit");

    // Structured voyage ETA decoded from port.trade AND fallback parsed from `+ship` line
    store.observePortTrade({
      enabled: true,
      ship: {
        hull_id: "#414",
        hull_name: "phoenix",
        docked: false,
        voyage: {
          status: "under_way",
          destination: "Stickney Yards",
          leg: 1,
          legs: 2,
          eta_ic_days: "13.8",
          eta_utc: "17:04 UTC today",
          summary: "→ Stickney Yards (leg 1/2) · ETA 13.8d (~17:04 UTC today)",
        },
      },
    });
    expect(store.trade.voyage?.destination).toBe("Stickney Yards");
    expect(store.trade.voyage?.etaIcDays).toBe("13.8");
    expect(store.trade.voyage?.etaUtc).toBe("17:04 UTC today");

    store.observeSys("phoenix (Dray): docked Ceres Freeport, Berth Gallery.");
    expect(store.trade.voyage).toBeNull();
    store.observeSys("phoenix (Dray): under way for Stickney Yards, leg 2 of 2; arrives in 4.2 IC days, about 21:15 UTC today.");
    expect(store.trade.voyage?.destination).toBe("Stickney Yards");
    expect(store.trade.voyage?.leg).toBe(2);
    expect(store.trade.voyage?.etaIcDays).toBe("4.2");
    expect(store.trade.voyage?.etaUtc).toBe("21:15 UTC today");
    expect(sent).toHaveLength(0);
  });

  it("Wave 159+ NPE: declutters Bridge visor, offers 1-click vendor atomic buy, and flips to 3D orbital departure/cruise view", async () => {
    let ws: FakeSocket | null = null;
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => (ws = new FakeSocket(u)),
      random: () => 1,
    });
    app.client.connect("tok", "7");
    const socket = ws as unknown as FakeSocket;
    socket.readyState = 1;
    socket.onopen?.();
    socket.deliver(
      {
        t: "hello",
        d: {
          proto: 1,
          server: "test",
          features: [],
          panels: [PORT_TRADE_FEED, TACSIM_CONTENT_FEED, "space.holotank", "space.cockpit"],
        },
      } as OutputEvent,
      0,
    );
    app.tacsim.view3dOpen = true;
    app.tacsim.isAboardShip = true;
    app.tacsim.seatedAtBridgeHelm = true;
    app.tacsim.ambient = {
      ...app.tacsim.ambient,
      hullName: "Drift Kestrel",
      docked: true,
      port: "Ceres Freeport",
      settledPad: false,
    };
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "ceres",
      venue_label: "Ceres Freeport Exchange",
      credits_minor: 2500000,
      credits_text: "25000.00cr",
      listings: [
        {
          id: 42,
          side: "ask",
          good: "tacsim:propellant",
          item: "Propellant",
          vendor: "Occator Water & Propellant",
          venue: "ceres",
          qty: 200,
          unit: "t",
          unit_price_minor: 4000,
          unit_price_text: "40.00cr",
        },
      ],
      ship: {
        hull_id: "#77",
        hull_name: "Drift Kestrel",
        docked: true,
        port: "ceres",
      },
    });

    const sent: string[] = [];
    const deck = render(TacsimSceneDeck, {
      props: { app, onCmd: (c: string) => sent.push(c) },
    });
    await tick();

    // 1. Bridge visor starts decluttered: Fire Beam hidden, Plan & Depart prominent
    expect(screen.queryByRole("button", { name: /Fire Beam/i })).toBeNull();
    const planBtn = screen.getByRole("button", { name: /Plan Stickney Yards/i });
    const departBtn = screen.getByRole("button", { name: /Depart → Stickney Yards/i });
    await fireEvent.click(planBtn);
    await fireEvent.click(departBtn);
    expect(sent).toContain("+ship/plan stickney");
    expect(sent).toContain("+ship/undock stickney");

    // Tactical toggle reveals weapon/thrust controls on demand
    await fireEvent.click(screen.getByRole("button", { name: /Tactical ▸/i }));
    await tick();
    expect(screen.getByRole("button", { name: /Fire Beam/i })).toBeTruthy();

    // 2. Direct vendor NPC modal offers atomic 1-click buy (+market/buy #42=70 go max=280000) & Open Shop
    app.tacsim.openNpcModal({
      id: "npc.rosalind",
      name: "Rosalind Qureshi-Mbeki",
      bio: "Occator Water & Propellant desk.",
      isNpc: true,
    });
    await vi.dynamicImportSettled();
    const directBuyBtn = screen.getByRole("button", { name: /Buy 70 reaction mass \(2800\.00cr\)/i });
    expect(screen.getByRole("button", { name: /Open Shop \(Buy & Sell\)/i })).toBeTruthy();
    await fireEvent.click(directBuyBtn);
    await tick();
    expect(socket.sent.some((raw) => raw.includes("+market/buy #42=70 go max=280000"))).toBe(true);
    app.tacsim.closeModal();

    // 3. Departure flips automatically to 3D Orbital Departure & Cruise View with live real countdown
    app.tacsim.observePortTrade({
      enabled: true,
      ship: {
        hull_id: "#77",
        hull_name: "Drift Kestrel",
        docked: false,
        voyage: {
          status: "under_way",
          origin: "Ceres Freeport",
          destination: "Stickney Yards",
          leg: 1,
          legs: 2,
          eta_ic_days: "14.2",
          eta_utc: "18:30 UTC today",
          eta_real_seconds: 3725,
          progress_permille: 420,
          summary: "→ Stickney Yards (leg 1/2) · ETA 14.2d (~18:30 UTC today)",
        },
      },
    });
    await tick();
    expect(app.tacsim.orbitalCruiseView).toBe(true);
    expect(app.tacsim.departureStartedAtMs).not.toBeNull();
    const transitHud = screen.getByRole("status", { name: "orbital transit view" });
    expect(transitHud.textContent).toMatch(/clearing station/i);
    expect(transitHud.textContent).toContain("Stickney Yards");
    expect(transitHud.textContent).toContain("01:02:05 real");

    // 1-click return to Bridge Interior, then back to Orbital Cruise View
    await fireEvent.click(screen.getByRole("button", { name: "Bridge Interior" }));
    await tick();
    expect(app.tacsim.orbitalCruiseView).toBe(false);
    const reenterBtn = screen.getByRole("button", { name: "Orbital Cruise View" });
    await fireEvent.click(reenterBtn);
    await tick();
    expect(app.tacsim.orbitalCruiseView).toBe(true);

    deck.unmount();
  });

  it("Wave 160: direct 1-click vendor sell in NPC modal and live sky.chart route fuel preflight warning", async () => {
    let ws: FakeSocket | null = null;
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => (ws = new FakeSocket(u)),
      random: () => 1,
    });
    app.client.connect("tok", "7");
    const socket = ws as unknown as FakeSocket;
    socket.readyState = 1;
    socket.onopen?.();
    socket.deliver(
      {
        t: "hello",
        d: {
          proto: 1,
          server: "test",
          features: [],
          panels: [PORT_TRADE_FEED, TACSIM_CONTENT_FEED, "sky.chart"],
        },
      } as OutputEvent,
      0,
    );
    app.tacsim.view3dOpen = true;
    app.tacsim.isAboardShip = true;
    app.tacsim.seatedAtBridgeHelm = true;
    app.tacsim.ambient = {
      ...app.tacsim.ambient,
      hullName: "Drift Kestrel",
      docked: true,
      port: "Ceres Freeport",
      settledPad: false,
    };
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "stickney",
      venue_label: "Stickney Receiving",
      listings: [
        {
          id: 91,
          side: "bid",
          good: "tacsim:metals",
          good_label: "Metal Concentrate",
          vendor: "Kasei Metals",
          venue: "stickney",
          available_qty: 4000,
          unit: "t",
          unit_price_minor: 28000,
          price_text: "280.00cr",
        },
      ],
      ship: {
        hull_id: "#88",
        hull_name: "Drift Kestrel",
        docked: true,
        port: "stickney_port",
        stowage: {
          cargo_kg: 60000,
          cargo_limit_kg: 100000,
          tank_kg: 12000,
          tank_limit_kg: 80000,
          stores_days: 3,
          stores_limit_days: 120,
          items: [{ good: "tacsim:metals", label: "Metal Concentrate", qty: 60, movable_qty: 60 }],
        },
      },
    });
    const realSkyChart = JSON.parse(
      readFileSync(resolve(process.cwd(), "src/lib/fixtures/chart/sky_chart.json"), "utf8"),
    );
    app.chart.applyKeyframe(realSkyChart);

    const sent: string[] = [];
    const deck = render(TacsimSceneDeck, {
      props: { app, onCmd: (c: string) => sent.push(c) },
    });
    await tick();

    // 1. Live sky.chart route fuel/stores preflight warns when fuel (12t) < 50t and stores (3d) < 5d
    const preflightPill = screen.getByRole("status", { name: "live route fuel preflight" });
    expect(preflightPill.textContent).toContain("Low fuel 12/50t (+38t)");
    expect(preflightPill.textContent).toContain("Low stores 3/5d");
    await fireEvent.click(screen.getByRole("button", { name: "Step Ashore (Refuel)" }));
    expect(sent).toContain("+ship/leave");

    // 2. Direct 1-click vendor SELL inside Jonas's NPC modal
    app.tacsim.openNpcModal({
      id: "npc.achterberg",
      name: "Jonas Achterberg-Nkemelu",
      bio: "Kasei Metals receiving clerk.",
      isNpc: true,
    });
    await vi.dynamicImportSettled();
    const sellBtn = screen.getByRole("button", { name: /Sell 60 Metal Concentrate \(\+16800\.00cr\)/i });
    await fireEvent.click(sellBtn);
    await tick();
    expect(socket.sent.some((raw) => raw.includes("+market/sell 91=60"))).toBe(true);

    deck.unmount();
  });

  it("Wave 161: renders live 3D Corridor Transit Arc on Bridge Holotank and Destination Final Approach sequence", async () => {
    const ceres = parseNeighborhoodPack(
      readRepoContent("atlas/neighborhood.ceres_freeport.json"),
      "neighborhood.ceres_freeport",
    );
    const dray = parseShipUnitJson(readRepoContent("units/dray.json"), "tacsim.unit.dray");
    const canvas = document.createElement("canvas");
    const stage = new TacsimStage3D(canvas, {
      onSendCommand: () => {},
      onPhysicalLocationChanged: () => {},
      onFocusedPromptChanged: () => {},
      onInteractableTriggered: () => {},
      isUiBlockingInput: () => false,
    });
    const intern = stage as unknown as {
      holotankContactsGroup: {
        children: Array<{
          position: { x: number; y: number; z: number };
          userData: Record<string, unknown>;
          children?: Array<{ userData: Record<string, unknown> }>;
        }>;
      } | null;
      holotankStatusBanner: { lastText: string } | null;
      orbitalApproachStationGroup: {
        visible: boolean;
        position: { x: number; y: number; z: number };
      } | null;
      stepOrbitalTransit: (dt: number) => void;
    };
    const baseAmbient = decodeTacsimRoomAmbient(null);

    // 1. Holotank with null telemetry + active voyage renders Corridor Trajectory Arc (not NO TELEMETRY)
    stage.syncWorldState({
      stationPack: ceres,
      shipTemplate: dray,
      isAboardShip: true,
      serverStationRoomEntry: null,
      serverShipCompartment: "bridge",
      roomRevision: 1,
      ambient: baseAmbient,
      visibleActors: [],
      actorSpeech: {},
      actorComposing: {},
      stowageCargoKg: 0,
      holotankData: null,
      voyageTransit: { origin: "Ceres Freeport", destination: "Stickney Yards", progress01: 0.45 },
    });
    const kinds = (intern.holotankContactsGroup?.children ?? []).map((c) => c.userData["holoKind"]);
    expect(kinds).toContain("transit_origin");
    expect(kinds).toContain("transit_dest");
    expect(kinds).toContain("transit_arc");
    expect(kinds).toContain("transit_self");
    expect(intern.holotankStatusBanner?.lastText).toBe("HOLOTANK TRANSIT — CERES FREEPORT → STICKNEY YARDS (45%)");

    // Switching back to docked (voyageTransit: null) restores strict NO TELEMETRY standby with 0 blips
    stage.syncWorldState({
      stationPack: ceres,
      shipTemplate: dray,
      isAboardShip: true,
      serverStationRoomEntry: null,
      serverShipCompartment: "bridge",
      roomRevision: 2,
      ambient: baseAmbient,
      visibleActors: [],
      actorSpeech: {},
      actorComposing: {},
      stowageCargoKg: 0,
      holotankData: null,
      voyageTransit: null,
    });
    expect(intern.holotankContactsGroup?.children).toHaveLength(0);
    expect(intern.holotankStatusBanner?.lastText).toBe("HOLOTANK STANDBY — NO TELEMETRY");

    // 2. Orbital Destination Final Approach appears at >= 90% and glides closer along +Z
    stage.syncWorldState({
      stationPack: ceres,
      shipTemplate: dray,
      isAboardShip: true,
      serverStationRoomEntry: null,
      serverShipCompartment: "bridge",
      roomRevision: 3,
      ambient: baseAmbient,
      visibleActors: [],
      actorSpeech: {},
      actorComposing: {},
      stowageCargoKg: 0,
      holotankData: null,
      orbitalMode: { active: true, departureStartedAtMs: null, destination: "Stickney Yards", progress01: 0.5 },
    });
    intern.stepOrbitalTransit(0.05);
    expect(intern.orbitalApproachStationGroup?.visible).toBe(false);

    stage.syncWorldState({
      stationPack: ceres,
      shipTemplate: dray,
      isAboardShip: true,
      serverStationRoomEntry: null,
      serverShipCompartment: "bridge",
      roomRevision: 4,
      ambient: baseAmbient,
      visibleActors: [],
      actorSpeech: {},
      actorComposing: {},
      stowageCargoKg: 0,
      holotankData: null,
      orbitalMode: { active: true, departureStartedAtMs: null, destination: "Stickney Yards", progress01: 0.91 },
    });
    intern.stepOrbitalTransit(0.05);
    expect(intern.orbitalApproachStationGroup?.visible).toBe(true);
    const zAt91 = intern.orbitalApproachStationGroup!.position.z;
    expect(zAt91).toBeGreaterThan(140);

    stage.syncWorldState({
      stationPack: ceres,
      shipTemplate: dray,
      isAboardShip: true,
      serverStationRoomEntry: null,
      serverShipCompartment: "bridge",
      roomRevision: 5,
      ambient: baseAmbient,
      visibleActors: [],
      actorSpeech: {},
      actorComposing: {},
      stowageCargoKg: 0,
      holotankData: null,
      orbitalMode: { active: true, departureStartedAtMs: null, destination: "Stickney Yards", progress01: 0.99 },
    });
    intern.stepOrbitalTransit(0.05);
    const zAt99 = intern.orbitalApproachStationGroup!.position.z;
    expect(zAt99).toBeLessThan(zAt91 - 100);
    expect(zAt99).toBeGreaterThan(25);
    stage.dispose();

    // 3. Svelte Orbital Transit HUD flips badge to "Final approach" at progress_permille >= 900
    let ws: FakeSocket | null = null;
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => (ws = new FakeSocket(u)),
      random: () => 1,
    });
    app.client.connect("tok", "7");
    const socket = ws as unknown as FakeSocket;
    socket.readyState = 1;
    socket.onopen?.();
    app.tacsim.view3dOpen = true;
    app.tacsim.isAboardShip = true;
    app.tacsim.orbitalCruiseView = true;
    app.tacsim.departureStartedAtMs = null;
    app.tacsim.observePortTrade({
      enabled: true,
      ship: {
        hull_id: "#77",
        hull_name: "Drift Kestrel",
        docked: false,
        voyage: {
          status: "under_way",
          origin: "Ceres Freeport",
          destination: "Stickney Yards",
          leg: 2,
          legs: 2,
          eta_ic_days: "0.4",
          eta_real_seconds: 120,
          progress_permille: 940,
          summary: "→ Stickney Yards (leg 2/2) · ETA 0.4d",
        },
      },
    });
    // Ensure departure timer is cleared so Final Approach badge renders immediately
    app.tacsim.departureStartedAtMs = null;
    const deck = render(TacsimSceneDeck, { props: { app, onCmd: () => {} } });
    await tick();
    const transitHud = screen.getByRole("status", { name: "orbital transit view" });
    expect(transitHud.textContent).toMatch(/final approach/i);
    deck.unmount();
  });

  it("Wave 162: Ilse Oduya-Brandt modal shows direct Charter Dray Ship button when unenrolled", async () => {
    let ws: FakeSocket | null = null;
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => (ws = new FakeSocket(u)),
      random: () => 1,
    });
    app.client.connect("tok", "7");
    const socket = ws as unknown as FakeSocket;
    socket.readyState = 1;
    socket.onopen?.();
    socket.deliver(
      {
        t: "hello",
        d: {
          proto: 1,
          server: "test",
          features: [],
          panels: [PORT_TRADE_FEED, TACSIM_CONTENT_FEED],
        },
      } as OutputEvent,
      0,
    );
    app.tacsim.view3dOpen = true;
    app.tacsim.observePortTrade({ enabled: true, venue: "ceres", listings: [] });
    app.tacsim.openNpcModal({
      id: "#55",
      name: "Ilse Oduya-Brandt",
      bio: "Belt Co-op Registry clerk.",
      isNpc: true,
    });

    const deck = render(TacsimSceneDeck, { props: { app, onCmd: () => {} } });
    await vi.dynamicImportSettled();
    const charterBtn = screen.getByRole("button", { name: /Charter Dray Ship \(Enroll Co-op\)/i });
    await fireEvent.click(charterBtn);
    await tick();
    expect(app.tacsim.activeModal).toBe("coop");
    deck.unmount();
  });

  it("Wave 163: clamps 1-click vendor buy to tank/credit limits and offers 1-click Exchange route fuel top-up", async () => {
    let ws: FakeSocket | null = null;
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => (ws = new FakeSocket(u)),
      random: () => 1,
    });
    app.client.connect("tok", "7");
    const socket = ws as unknown as FakeSocket;
    socket.readyState = 1;
    socket.onopen?.();
    socket.deliver(
      {
        t: "hello",
        d: {
          proto: 1,
          server: "test",
          features: [],
          panels: [PORT_TRADE_FEED, TACSIM_CONTENT_FEED, "sky.chart"],
        },
      } as OutputEvent,
      0,
    );
    app.tacsim.view3dOpen = true;
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "ceres",
      venue_label: "Ceres Exchange",
      credits_minor: 2500000,
      credits_text: "25000.00cr",
      listings: [
        {
          id: 42,
          side: "ask",
          good: "tacsim:propellant",
          good_label: "Reaction Mass",
          vendor: "Occator Water & Propellant",
          venue: "ceres",
          available_qty: 200,
          unit: "t",
          unit_price_minor: 4000,
          price_text: "40.00cr",
        },
      ],
      ship: {
        hull_id: "#77",
        hull_name: "Drift Kestrel",
        docked: true,
        port: "ceres",
        stowage: {
          cargo_kg: 0,
          cargo_limit_kg: 100000,
          tank_kg: 20000,
          tank_limit_kg: 80000,
          stores_days: 10,
          stores_limit_days: 120,
          items: [],
        },
      },
    });
    const realSkyChart = JSON.parse(
      readFileSync(resolve(process.cwd(), "src/lib/fixtures/chart/sky_chart.json"), "utf8"),
    );
    app.chart.applyKeyframe(realSkyChart);

    // 1. Rosalind vendor modal with 20/80t fuel offers Top Up +50 (NOT overflowing 70t!)
    app.tacsim.openNpcModal({
      id: "npc.rosalind",
      name: "Rosalind Qureshi-Mbeki",
      bio: "Occator Water & Propellant desk.",
      isNpc: true,
    });
    const deck = render(TacsimSceneDeck, { props: { app, onCmd: () => {} } });
    await vi.dynamicImportSettled();
    const topUpBtn = screen.getByRole("button", { name: /Top Up \+50 Reaction Mass \(2000\.00cr\)/i });
    await fireEvent.click(topUpBtn);
    await tick();
    expect(socket.sent.some((raw) => raw.includes("+market/buy #42=50 go max=200000"))).toBe(true);

    // 2. Exchange modal shows live sky.chart Route Top-Up banner (20t vs 50t direct Stickney burn -> +30t)
    app.tacsim.openModal("trade");
    await tick();
    const banner = screen.getByRole("status", { name: "route supply top-up" });
    expect(banner.textContent).toContain("Top Up +30t Fuel");
    await fireEvent.click(screen.getByRole("button", { name: /Top Up \+30t Fuel/i }));
    await tick();
    expect(socket.sent.some((raw) => raw.includes("+market/buy #42=30 go max=120000"))).toBe(true);

    // 3. Full 80/80t tank suppresses impossible buy button and shows Fuel tank full
    app.tacsim.observePortTrade({
      enabled: true,
      ship: {
        hull_id: "#77",
        hull_name: "Drift Kestrel",
        docked: true,
        port: "ceres",
        stowage: {
          cargo_kg: 0,
          cargo_limit_kg: 100000,
          tank_kg: 80000,
          tank_limit_kg: 80000,
          stores_days: 30,
          stores_limit_days: 120,
          items: [],
        },
      },
    });
    app.tacsim.openNpcModal({
      id: "npc.rosalind",
      name: "Rosalind Qureshi-Mbeki",
      bio: "Occator Water & Propellant desk.",
      isNpc: true,
    });
    await tick();
    expect(screen.getByRole("status", { name: "vendor capacity full" }).textContent).toContain("Fuel tank full");
    deck.unmount();
  });

  it("Wave 164: renders interactive Web 3D Station & Ship Minimap with room short-codes, doorway indicators, and click-to-walk", async () => {
    let ws: FakeSocket | null = null;
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => (ws = new FakeSocket(u)),
      random: () => 1,
    });
    app.client.connect("tok", "7");
    const socket = ws as unknown as FakeSocket;
    socket.readyState = 1;
    socket.onopen?.();
    socket.deliver(
      {
        t: "hello",
        d: {
          proto: 1,
          server: "test",
          features: [],
          panels: [PORT_TRADE_FEED, TACSIM_CONTENT_FEED],
        },
      } as OutputEvent,
      0,
    );
    app.tacsim.view3dOpen = true;
    app.tacsim.isAboardShip = false;
    app.tacsim.serverStationRoomEntry = "room.c03_arrivals";
    app.tacsim.physicalLocationKey = "room.c03_arrivals";
    app.tacsim.observePortTrade({ enabled: true, venue: "ceres", listings: [] });

    const sent: string[] = [];
    const deck = render(TacsimSceneDeck, { props: { app, onCmd: (c: string) => sent.push(c) } });
    await tick();

    // 1. Station minimap shows room short-codes (ARR) and shared-wall doorway lines
    const minimap = screen.getByLabelText("tactical minimap");
    expect(minimap.textContent).toContain("ARR");
    const doorLines = minimap.querySelectorAll("line.mm-door");
    expect(doorLines.length).toBeGreaterThan(0);
    const activeDoors = minimap.querySelectorAll("line.mm-door.active-door");
    expect(activeDoors.length).toBeGreaterThan(0);

    // Clicking an adjacent room on the same deck dispatches the exact BFS hop exit command
    const otherRoomBtn = Array.from(minimap.querySelectorAll('g[role="button"]')).find(
      (g) => g.getAttribute("aria-label") !== "Walk to Port Watch Arrivals",
    ) as SVGGElement | undefined;
    expect(otherRoomBtn).toBeTruthy();
    await fireEvent.click(otherRoomBtn!);
    expect(sent.length).toBeGreaterThan(0);

    // 2. Switching aboard ship flips minimap to interactive Ship Deckplan with click-to-move compartments
    app.tacsim.isAboardShip = true;
    app.tacsim.serverShipCompartment = "airlock";
    app.tacsim.physicalLocationKey = "airlock";
    await tick();
    expect(minimap.textContent).toContain("BRIDGE");
    expect(minimap.textContent).toContain("AIRLOCK");
    const bridgeBtn = screen.getByRole("button", { name: /Move to Bridge/i });
    const prevCount = sent.length;
    await fireEvent.click(bridgeBtn);
    expect(sent.length).toBeGreaterThan(prevCount);

    // 3. Collapse button toggles minimap cleanly
    await fireEvent.click(screen.getByRole("button", { name: "Collapse minimap" }));
    await tick();
    expect(minimap.classList.contains("collapsed")).toBe(true);
    deck.unmount();
  });

  it("Wave 165: Rosalind NPC modal and Vehicle Bay offer Buy Mining License (+license/buy go) and Lease Surface Rig (+tv/lease go)", async () => {
    let ws: FakeSocket | null = null;
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => (ws = new FakeSocket(u)),
      random: () => 1,
    });
    app.client.connect("tok", "7");
    const socket = ws as unknown as FakeSocket;
    socket.readyState = 1;
    socket.onopen?.();
    socket.deliver(
      {
        t: "hello",
        d: {
          proto: 1,
          server: "test",
          features: [],
          panels: [PORT_TRADE_FEED, TACSIM_CONTENT_FEED, "tacsim.quests"],
        },
      } as OutputEvent,
      0,
    );
    app.tacsim.view3dOpen = true;
    socket.deliver(
      {
        t: "panel",
        d: {
          feed: "tacsim.quests",
          kind: "keyframe",
          data: {
            schema: 1,
            active: [
              {
                key: "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
                title: "Scan, Sound, and Mine a Landing Site",
                giver_id: "#31",
                giver_name: "Rosalind Qureshi-Mbeki",
                turn_in_id: "#31",
                turn_in_name: "Rosalind Qureshi-Mbeki",
                checkpoints: [
                  { id: "scan_site", title: "Scan landing site", instructions: "+tv/1 scan go", checked: false, live_ready: false },
                  { id: "sound_pocket", title: "Sound pocket", instructions: "+tv/1 sound go", checked: false, live_ready: false },
                  { id: "mine_carbon_ore", title: "Mine carbon_ore", instructions: "+tv/1 mine go", checked: false, live_ready: false },
                ],
              },
            ],
            available: [],
            completed: [],
          },
        },
      } as OutputEvent,
      1,
    );

    const sent: string[] = [];
    const deck = render(TacsimSceneDeck, { props: { app, onCmd: (c: string) => sent.push(c) } });
    await tick();

    // 1. Rosalind's NPC modal surfaces direct 1-click Prospector Prep actions
    app.tacsim.openNpcModal({
      id: "#31",
      name: "Rosalind Qureshi-Mbeki",
      bio: "Occator Water & Propellant desk.",
      isNpc: true,
    });
    await vi.dynamicImportSettled();

    const buyLic = screen.getByRole("button", { name: /Buy Mining License \(\+license\/buy go\)/i });
    const leaseRig = screen.getByRole("button", { name: /Lease Surface Rig \(\+tv\/lease go\)/i });
    // Q-53-7: the first press asks the server for its price, the second pays it.
    await fireEvent.click(buyLic);
    await fireEvent.click(leaseRig);
    expect(sent).toEqual(["+license/buy", "+tv/lease"]);
    expect(leaseRig.textContent).toContain("Confirm Lease of Surface Rig");
    await fireEvent.click(leaseRig);
    await fireEvent.click(buyLic);
    await fireEvent.click(buyLic);
    expect(sent.slice(2)).toEqual(["+tv/lease go", "+license/buy", "+license/buy go"]);

    // 2. Vehicle Bay modal also surfaces Buy Mining License
    sent.length = 0;
    app.tacsim.openModal("rig");
    await tick();
    const bayLic = screen.getByRole("button", { name: /^Buy Mining License$/i });
    await fireEvent.click(bayLic);
    expect(sent).toEqual(["+license/buy"]);
    await fireEvent.click(screen.getByRole("button", { name: /^Confirm Mining License$/i }));
    expect(sent).toEqual(["+license/buy", "+license/buy go"]);
    deck.unmount();
  });

  it("Wave 166: renders Ceres arrival welcome card, post-transit docked arrival handoff, and airlock Go to Bridge shortcut", async () => {
    let ws: FakeSocket | null = null;
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => (ws = new FakeSocket(u)),
      random: () => 1,
    });
    app.client.connect("tok", "7");
    const socket = ws as unknown as FakeSocket;
    socket.readyState = 1;
    socket.onopen?.();
    socket.deliver(
      {
        t: "hello",
        d: {
          proto: 1,
          server: "test",
          features: [],
          panels: [PORT_TRADE_FEED, TACSIM_CONTENT_FEED, "tacsim.quests"],
        },
      } as OutputEvent,
      0,
    );
    app.tacsim.view3dOpen = true;
    app.tacsim.isAboardShip = false;
    app.tacsim.serverStationRoomEntry = "room.c03_arrivals";
    app.tacsim.physicalLocationKey = "room.c03_arrivals";
    socket.deliver(
      {
        t: "panel",
        d: {
          feed: "tacsim.quests",
          kind: "keyframe",
          data: {
            schema: 1,
            room_markers: [
              {
                npc_id: "#11",
                npc_name: "Maren Halvorsen",
                marker: "available",
                symbol: "!",
                quest_key: "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll",
                quest_title: "Charter a Hull",
              },
            ],
            active: [],
            available: [
              {
                key: "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll",
                title: "Charter a Hull",
                giver_id: "#11",
                giver_name: "Maren Halvorsen",
                giver_here: true,
              },
            ],
            completed: [],
          },
        },
      } as OutputEvent,
      1,
    );

    const sent: string[] = [];
    const deck = render(TacsimSceneDeck, { props: { app, onCmd: (c: string) => sent.push(c) } });
    await tick();

    // 1. Cold arrival in room.c03_arrivals renders Welcome to Ceres Freeport card
    const welcomeCard = screen.getByRole("region", { name: "Ceres arrival welcome" });
    expect(welcomeCard.textContent).toContain("Welcome to Ceres Freeport");
    await fireEvent.click(screen.getByRole("button", { name: "Start Guided Tour" }));
    await tick();
    expect(screen.queryByRole("region", { name: "Ceres arrival welcome" })).toBeNull();
    expect(app.quests.dialogOpen).toBe(true);
    app.quests.dialogOpen = false;

    // 2. Aboard ship in airlock -> 1-click Go to Bridge dispatches exact first BFS hop
    app.tacsim.isAboardShip = true;
    app.tacsim.serverShipCompartment = "airlock";
    app.tacsim.physicalLocationKey = "airlock";
    await tick();
    const expectedHops = findShipExitPath(app.tacsim.shipTemplate, "airlock", "bridge");
    expect(expectedHops.length).toBeGreaterThan(0);
    const goBridgeBtn = screen.getByRole("button", { name: "Go to Bridge" });
    await fireEvent.click(goBridgeBtn);
    expect(sent).toContain(expectedHops[0]!.command);

    // 3. Transitioning under_way -> docked triggers emerald voyage arrival handoff with 1-click Step Ashore
    sent.length = 0;
    app.tacsim.serverShipCompartment = "bridge";
    app.tacsim.physicalLocationKey = "bridge";
    app.tacsim.observePortTrade({
      enabled: true,
      ship: {
        hull_id: "#77",
        docked: false,
        voyage: {
          status: "under_way",
          destination: "Stickney Yards",
          leg: 1,
          legs: 2,
          eta_ic_days: "4.0",
          progress_permille: 600,
        },
      },
    });
    await tick();
    app.tacsim.observePortTrade({
      enabled: true,
      ship: { hull_id: "#77", docked: true, port: "stickney", voyage: null },
    });
    await tick();
    const handoff = screen.getByRole("status", { name: "voyage arrival handoff" });
    expect(handoff.textContent).toContain("Docked at Stickney Yards");
    await fireEvent.click(screen.getByRole("button", { name: "Step Ashore (+ship/leave)" }));
    await tick();
    expect(sent).toContain("+ship/leave");
    expect(screen.queryByRole("status", { name: "voyage arrival handoff" })).toBeNull();
    deck.unmount();
  });

  it("Wave 167: shows corridor margin + Fits badges on Exchange Asks and 1-click Sell Leftover in Step 5 refit banner", async () => {
    // 1. Pure corridor margin hints
    expect(getCorridorMarginHint("ceres", "tacsim:metals", 20000)).toBe(
      "→ Stickney (~280cr bid, +80cr/t ref)",
    );
    expect(getCorridorMarginHint("stickney", "industrial_parts", 52000)).toBe(
      "→ Ceres (~600cr bid, +80cr/t ref)",
    );
    expect(getCorridorMarginHint("ceres", "propellant", 4000)).toBeNull();

    let ws: FakeSocket | null = null;
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => (ws = new FakeSocket(u)),
      random: () => 1,
    });
    app.client.connect("tok", "7");
    const socket = ws as unknown as FakeSocket;
    socket.readyState = 1;
    socket.onopen?.();
    socket.deliver(
      {
        t: "hello",
        d: {
          proto: 1,
          server: "test",
          features: [],
          panels: [PORT_TRADE_FEED, TACSIM_CONTENT_FEED, "tacsim.quests"],
        },
      } as OutputEvent,
      0,
    );
    app.tacsim.view3dOpen = true;
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "ceres",
      venue_label: "Ceres Freeport Exchange",
      balance_minor: 2500000,
      listings: [
        {
          id: 201,
          side: "ask",
          good: "metals",
          good_label: "Metals",
          vendor_name: "Freeport Exchange",
          available_qty: 50,
          unit_price_minor: 20000,
          price_text: "200.00cr",
        },
        {
          id: 202,
          side: "bid",
          good: "metals",
          good_label: "Metals",
          vendor_name: "Freeport Mill",
          available_qty: 40,
          unit_price_minor: 18000,
          price_text: "180.00cr",
        },
      ],
      ship: {
        hull_id: "#77",
        docked: true,
        port: "ceres",
        stowage: {
          cargo_kg: 5000,
          cargo_limit_kg: 100000,
          cargo_l: 6000,
          cargo_limit_l: 120000,
          tank_kg: 40000,
          tank_limit_kg: 80000,
          stores_days: 0,
          stores_limit_days: 120,
          items: [{ good: "metals", label: "Metals", qty: 5, movable_qty: 5 }],
        },
      },
    });
    socket.deliver(
      {
        t: "panel",
        d: {
          feed: "tacsim.quests",
          kind: "keyframe",
          data: {
            schema: 1,
            active: [
              {
                key: "tacsim.quests.guided_onboarding/quest.guide_05_refit_prospector",
                title: "Refit Your Dray into a Prospector",
                checkpoints: [
                  {
                    id: "refit_dray_p",
                    title: "Refit Dray into Dray-P",
                    instructions: "Empty cargo and run +coop/refit prospector.",
                    checked: false,
                    live_ready: false,
                  },
                ],
              },
            ],
            available: [],
            completed: [],
          },
        },
      } as OutputEvent,
      1,
    );

    const sent: string[] = [];
    const deck = render(TacsimSceneDeck, { props: { app, onCmd: (c: string) => sent.push(c) } });
    app.tacsim.openModal("trade");
    await vi.dynamicImportSettled();

    // 2. Port Asks column shows corridor margin badge + live Fits hint
    expect(document.body.textContent).toContain("→ Stickney (~280cr bid, +80cr/t ref)");
    expect(document.body.textContent).toContain("Fits:");

    // 3. Step 5 [REFIT PREP] banner surfaces direct 1-click Sell Leftover button
    const sellLeftoverBtn = screen.getByRole("button", {
      name: /Sell Leftover 5 Metals \(\+900cr\)/i,
    });
    await fireEvent.click(sellLeftoverBtn);
    await tick();
    expect(socket.sent.some((raw) => raw.includes("+market/sell 202=5"))).toBe(true);

    // With the ship at another port, no sale can take the leftover from its hold (B-042).
    app.tacsim.trade = { ...app.tacsim.trade, hullPort: "stickney_port" };
    await tick();
    expect(screen.getByLabelText("active quest refit hold clearing").textContent).toContain("[REFIT PREP]");
    expect(screen.queryByRole("button", { name: /Sell Leftover/ })).toBeNull();
    deck.unmount();
  });

  it("Wave 169: brachistochrone flip-and-burn telemetry, 3D 180deg hull turnover, and 50% flip marker", async () => {
    // 1. Pure phase classifier across departing -> accel -> flip -> brake -> approach
    expect(classifyFlipBurnPhase(true, 0.05)).toMatchObject({
      phase: "departing",
      label: "Clearing station",
      yawDeg: 0,
    });
    expect(classifyFlipBurnPhase(false, 0.25)).toMatchObject({
      phase: "accel",
      label: "Accel burn",
      yawDeg: 0,
    });
    const midFlip = classifyFlipBurnPhase(false, 0.5);
    expect(midFlip.phase).toBe("flip");
    expect(midFlip.label).toBe("Flip turnover");
    expect(midFlip.yawDeg).toBeCloseTo(90, 1);
    expect(midFlip.plumeScale).toBeLessThan(0.35);
    expect(classifyFlipBurnPhase(false, 0.72)).toMatchObject({
      phase: "brake",
      label: "Braking burn",
      yawDeg: 180,
    });
    expect(classifyFlipBurnPhase(false, 0.94)).toMatchObject({
      phase: "approach",
      label: "Final approach",
      yawDeg: 180,
    });

    // 2. TacsimStage3D rotates orbital exterior ship hull 0deg -> 90deg -> 180deg across flip turnover
    const ceres = parseNeighborhoodPack(
      readRepoContent("atlas/neighborhood.ceres_freeport.json"),
      "neighborhood.ceres_freeport",
    );
    const dray = parseShipUnitJson(readRepoContent("units/dray.json"), "tacsim.unit.dray");
    const canvas = document.createElement("canvas");
    const stage = new TacsimStage3D(canvas, {
      onSendCommand: () => {},
      onPhysicalLocationChanged: () => {},
      onFocusedPromptChanged: () => {},
      onInteractableTriggered: () => {},
      isUiBlockingInput: () => false,
    });
    const baseAmbient = decodeTacsimRoomAmbient(null);
    stage.syncWorldState({
      stationPack: ceres,
      shipTemplate: dray,
      isAboardShip: true,
      serverStationRoomEntry: null,
      serverShipCompartment: "bridge",
      roomRevision: 1,
      ambient: baseAmbient,
      visibleActors: [],
      actorSpeech: {},
      actorComposing: {},
      stowageCargoKg: 0,
      holotankData: null,
      orbitalMode: { active: true, departureStartedAtMs: null, destination: "Stickney Yards", progress01: 0.25 },
    });
    expect(stage.orbitalTransitPhase).toBe("accel");
    expect(stage.orbitalShipYawDeg).toBe(0);

    stage.syncWorldState({
      stationPack: ceres,
      shipTemplate: dray,
      isAboardShip: true,
      serverStationRoomEntry: null,
      serverShipCompartment: "bridge",
      roomRevision: 2,
      ambient: baseAmbient,
      visibleActors: [],
      actorSpeech: {},
      actorComposing: {},
      stowageCargoKg: 0,
      holotankData: null,
      orbitalMode: { active: true, departureStartedAtMs: null, destination: "Stickney Yards", progress01: 0.5 },
    });
    expect(stage.orbitalTransitPhase).toBe("flip");
    expect(stage.orbitalShipYawDeg).toBeCloseTo(90, 1);

    stage.syncWorldState({
      stationPack: ceres,
      shipTemplate: dray,
      isAboardShip: true,
      serverStationRoomEntry: null,
      serverShipCompartment: "bridge",
      roomRevision: 3,
      ambient: baseAmbient,
      visibleActors: [],
      actorSpeech: {},
      actorComposing: {},
      stowageCargoKg: 0,
      holotankData: null,
      orbitalMode: { active: true, departureStartedAtMs: null, destination: "Stickney Yards", progress01: 0.72 },
    });
    expect(stage.orbitalTransitPhase).toBe("brake");
    expect(stage.orbitalShipYawDeg).toBe(180);
    stage.dispose();

    // 3. TacsimSceneDeck Orbital Transit HUD displays flip-and-burn phase badges & 50% midpoint marker
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 771,
      name: "Drift Kestrel — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#77",
        hull_name: "Drift Kestrel",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.setOrbitalCruiseView(true);
    app.tacsim.observePortTrade({
      enabled: true,
      ship: {
        hull_id: "#77",
        hull_name: "Drift Kestrel",
        docked: false,
        voyage: {
          status: "under_way",
          destination: "Stickney Yards",
          leg: 1,
          legs: 1,
          eta_ic_days: "1.4",
          eta_real_seconds: 5040,
          progress_permille: 500,
          summary: "Under way to Stickney Yards",
        },
      },
    });
    app.tacsim.departureStartedAtMs = null;
    const deck = render(TacsimSceneDeck, { props: { app, onCmd: () => {} } });
    await tick();
    const hud = screen.getByRole("status", { name: "orbital transit view" });
    expect(hud.textContent).toContain("Flip turnover");
    expect(hud.textContent).toContain("50%");
    expect(hud.querySelector('[aria-label="50% flip turnover midpoint"]')).not.toBeNull();

    // Advance past midpoint into braking burn
    app.tacsim.observePortTrade({
      enabled: true,
      ship: {
        hull_id: "#77",
        hull_name: "Drift Kestrel",
        docked: false,
        voyage: {
          status: "under_way",
          destination: "Stickney Yards",
          leg: 1,
          legs: 1,
          eta_ic_days: "0.8",
          eta_real_seconds: 2880,
          progress_permille: 720,
          summary: "Under way to Stickney Yards",
        },
      },
    });
    await tick();
    expect(hud.textContent).toContain("Braking burn");
    expect(hud.textContent).toContain("72%");
    deck.unmount();
  });

  it("Wave 170: Sailing Plan renders live sky.chart route cards, preflight summary, and Direct vs Via-Kirkwood selector", async () => {
    // 1. Pure corridor command & real-time ETA helpers
    expect(supportsKirkwoodViaOption("ceres", "stickney")).toBe(true);
    expect(supportsKirkwoodViaOption("stickney", "ceres")).toBe(true);
    expect(supportsKirkwoodViaOption("ceres", "luna")).toBe(false);
    expect(formatCorridorPlanCommand("plan", "stickney", false, "ceres")).toBe("+ship/plan stickney");
    expect(formatCorridorPlanCommand("plan", "stickney", true, "ceres")).toBe("+ship/plan stickney via=kirkwood");
    expect(formatCorridorPlanCommand("undock", "stickney", true, "ceres")).toBe("+ship/undock stickney via=kirkwood");
    expect(formatCorridorPlanCommand("plan", "luna", true, "ceres")).toBe("+ship/plan luna");
    expect(formatRealTransitDuration(241_920)).toBe("~2h 48m real");
    expect(formatRealTransitDuration(3_600)).toBe("~3m real");

    // 2. Sailing Plan modal hydrated with live sky_chart.json renders per-card ETA/fuel/stores & Direct vs Via-Kirkwood toggle
    let ws: FakeSocket | null = null;
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => {
        ws = new FakeSocket(u);
        return ws;
      },
      random: () => 1,
    });
    app.client.connect("tok", "7");
    const socket = ws as unknown as FakeSocket;
    socket.readyState = 1;
    socket.onopen?.();
    socket.deliver(
      {
        t: "hello",
        d: {
          proto: 1,
          server: "test",
          features: [],
          panels: [PORT_TRADE_FEED, TACSIM_CONTENT_FEED, "sky.chart"],
        },
      } as OutputEvent,
      0,
    );
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 101,
      name: "Ceres Freeport — Exchange Hall",
      desc: "Exchange desk.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "station",
        port: "ceres",
        room_entry: "room.c01_exchange",
      },
    } as unknown as RoomView);
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "ceres",
      balance_text: "20000.00cr",
      credits_minor: 2000000,
      listings: [],
      ship: {
        hull_id: "#77",
        hull_name: "Drift Kestrel",
        docked: true,
        port: "ceres",
        stowage: {
          cargo_kg: 0,
          cargo_limit_kg: 100000,
          tank_kg: 20000,
          tank_limit_kg: 80000,
          stores_days: 3,
          stores_limit_days: 120,
          items: [],
        },
      },
    });
    const realSkyChart = JSON.parse(
      readFileSync(resolve(process.cwd(), "src/lib/fixtures/chart/sky_chart.json"), "utf8"),
    );
    app.chart.applyKeyframe(realSkyChart);

    const sent: string[] = [];
    app.tacsim.selectedDestination = "stickney";
    app.tacsim.openModal("sailing");
    const deck = render(TacsimSceneDeck, { props: { app, onCmd: (c: string) => sent.push(c) } });
    await vi.dynamicImportSettled();

    // Destination card displays live sky.chart real-time ETA, burn, stores, and LOW FUEL state
    expect(document.body.textContent).toContain("~4h 08m real · empty hull 50t · 5d · LOW FUEL");
    const preflight = screen.getByRole("status", { name: "selected route preflight summary" });
    expect(preflight.textContent).toContain("[CHECK SUPPLIES]");
    expect(preflight.textContent).toContain("Fuel 20/50t");
    expect(preflight.textContent).toContain("Stores 3/5d");

    // Direct Torch default emits +ship/plan stickney & +ship/undock stickney
    const routeGroup = screen.getByRole("group", { name: "corridor routing mode" });
    expect(routeGroup.textContent).toContain("Direct Torch");
    expect(routeGroup.textContent).toContain("Via Kirkwood Depot");
    await fireEvent.click(screen.getByRole("button", { name: /File Sailing Plan \(\+ship\/plan stickney\)/i }));
    await fireEvent.click(screen.getByRole("button", { name: /Clear & Undock \(\+ship\/undock stickney\)/i }));
    expect(sent).toEqual(["+ship/plan stickney", "+ship/undock stickney"]);

    // Switching to Via Kirkwood Depot appends via=kirkwood to both buttons
    sent.length = 0;
    await fireEvent.click(screen.getByRole("button", { name: /Via Kirkwood Depot/i }));
    await tick();
    await fireEvent.click(screen.getByRole("button", { name: /File Sailing Plan \(\+ship\/plan stickney via=kirkwood\)/i }));
    await fireEvent.click(screen.getByRole("button", { name: /Clear & Undock \(\+ship\/undock stickney via=kirkwood\)/i }));
    expect(sent).toEqual(["+ship/plan stickney via=kirkwood", "+ship/undock stickney via=kirkwood"]);
    deck.unmount();
  });

  it("Wave 171: fuel-safe profitable corridor cargo loader reserves route fuel credits and suppresses during Step 5 refit", async () => {
    // 1. Pure calculator checks: reserves fuel credits and never strands player
    const goods = parseGoodsJson(readRepoContent("market/goods.json"));
    const baseStow = {
      cargoKg: 0,
      cargoMaxKg: 100000,
      cargoL: 0,
      cargoMaxL: 120000,
      propellantKg: 20000,
      propellantMaxKg: 80000,
      provisionsCrewDays: 5,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
      items: [],
    };
    const ceresAsk = {
      listingId: 201,
      side: "ask" as const,
      goodId: "tacsim:metals",
      itemName: "Metals",
      quantity: 80,
      unit: "t",
      unitPriceMinor: 20000,
      unitPriceText: "200.00cr",
      venue: "ceres",
      vendorName: "Freeport Exchange",
      isPersonal: false,
      funded: true,
    };
    // Review B-44: Without live remote bulletins, computeProfitableCorridorLoad returns null (no hard-coded bids).
    expect(computeProfitableCorridorLoad("ceres", [ceresAsk], goods, baseStow, 520000, 120000)).toBeNull();
    const stickneyBulletins = {
      publishedIcDay: 24,
      publishedIcSecs: 0,
      ageIcHours: 1,
      cadence: "daily",
      byGood: {
        metals: [
          {
            venue: "stickney",
            portId: "stickney",
            portName: "Stickney Yards",
            bestBidMinor: 28000,
            bestBidText: "280.00cr",
            bidQty: 40,
            bestAskMinor: null,
            bestAskText: null,
            askQty: 0,
            isCurrentPort: false,
          },
        ],
      },
    };
    const plan = computeProfitableCorridorLoad("ceres", [ceresAsk], goods, baseStow, 520000, 120000, stickneyBulletins);
    expect(plan).not.toBeNull();
    expect(plan!.qty).toBe(20);
    expect(plan!.totalCostMinor).toBe(400000);
    expect(plan!.estProfitMinor).toBe(160000);
    expect(plan!.destLabel).toBe("Stickney Yards");
    expect(computeProfitableCorridorLoad("ceres", [ceresAsk], goods, baseStow, 100000, 120000, stickneyBulletins)).toBeNull();

    // 2. Live Exchange modal with sky_chart.json reserves 1200cr for +30t Stickney fuel and offers Load 20 Metals once live bulletins arrive
    let ws: FakeSocket | null = null;
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => {
        ws = new FakeSocket(u);
        return ws;
      },
      random: () => 1,
    });
    app.client.connect("tok", "7");
    const socket = ws as unknown as FakeSocket;
    socket.readyState = 1;
    socket.onopen?.();
    socket.deliver(
      {
        t: "hello",
        d: {
          proto: 1,
          server: "test",
          features: [],
          panels: [PORT_TRADE_FEED, TACSIM_CONTENT_FEED, "sky.chart", "tacsim.quests"],
        },
      } as OutputEvent,
      0,
    );
    app.tacsim.view3dOpen = true;
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "ceres",
      venue_label: "Ceres Freeport Exchange",
      balance_minor: 520000,
      listings: [
        {
          id: 42,
          side: "ask",
          good: "propellant",
          good_label: "Reaction Mass",
          vendor_name: "Occator",
          available_qty: 200,
          unit_price_minor: 4000,
          price_text: "40.00cr",
          funded: true,
        },
        {
          id: 201,
          side: "ask",
          good: "metals",
          good_label: "Metals",
          vendor_name: "Freeport Exchange",
          available_qty: 80,
          unit_price_minor: 20000,
          price_text: "200.00cr",
          funded: true,
        },
      ],
      market_bulletins: {
        published_ic_day: 24,
        age_ic_hours: 1,
        cadence: "daily",
        by_good: {
          metals: [
            {
              venue: "stickney",
              port_id: "stickney",
              port_name: "Stickney Yards",
              best_bid_minor: 28000,
              best_bid_text: "280.00cr",
              best_bid_qty: 40,
              is_current_port: false,
            },
          ],
        },
      },
      ship: {
        hull_id: "#77",
        hull_name: "Drift Kestrel",
        docked: true,
        port: "ceres",
        stowage: {
          cargo_kg: 0,
          cargo_limit_kg: 100000,
          cargo_l: 0,
          cargo_limit_l: 120000,
          tank_kg: 20000,
          tank_limit_kg: 80000,
          stores_days: 5,
          stores_limit_days: 120,
          items: [],
        },
      },
    });
    const realSkyChart = JSON.parse(
      readFileSync(resolve(process.cwd(), "src/lib/fixtures/chart/sky_chart.json"), "utf8"),
    );
    app.chart.applyKeyframe(realSkyChart);
    app.tacsim.selectedDestination = "stickney";
    app.tacsim.openModal("trade");
    const deck = render(TacsimSceneDeck, { props: { app, onCmd: () => {} } });
    await vi.dynamicImportSettled();

    const profitBanner = screen.getByRole("status", { name: "profitable corridor cargo loader" });
    expect(profitBanner.textContent).toContain("[BULLETIN TRADE]");
    expect(profitBanner.textContent).toContain("20 Metals → Stickney Yards");
    expect(profitBanner.textContent).toContain("Est. +1600cr profit");
    expect(profitBanner.textContent).toContain("reserving 1200cr for fuel/stores");

    const loadBtn = screen.getByRole("button", { name: /Load 20 Metals \(4000\.00cr\)/i });
    await fireEvent.click(loadBtn);
    await tick();
    expect(socket.sent.some((raw) => raw.includes("+market/buy #201=20 go max=400000"))).toBe(true);

    // 3. Step 5 Refit Dray-P suppresses [CORRIDOR CARGO]
    socket.deliver(
      {
        t: "panel",
        d: {
          feed: "tacsim.quests",
          kind: "keyframe",
          data: {
            schema: 1,
            active: [
              {
                key: "tacsim.quests.guided_onboarding/quest.guide_05_refit_prospector",
                title: "Refit Your Dray into a Prospector",
                checkpoints: [
                  {
                    id: "refit_dray_p",
                    title: "Refit Dray into Dray-P",
                    instructions: "Empty cargo and run +coop/refit prospector.",
                    checked: false,
                    live_ready: false,
                  },
                ],
              },
            ],
            available: [],
            completed: [],
          },
        },
      } as OutputEvent,
      1,
    );
    await tick();
    expect(screen.queryByRole("status", { name: "profitable corridor cargo loader" })).toBeNull();
    deck.unmount();
  });

  it("Wave 172: computeSellableCargoOffers & Exchange [SELL CARGO] payday strip match funded bids and emit 1-click sell", async () => {
    // 1. Pure matcher: skips unfunded bids & consumables, picks highest-paying funded bid, clamps partial bids
    const bids = [
      {
        listingId: 500,
        side: "bid" as const,
        goodId: "metals",
        itemName: "Metal Concentrate",
        vendorName: "Broke Broker",
        venue: "stickney",
        quantity: 50,
        unit: "t",
        unitPriceMinor: 35000,
        unitPriceText: "350.00cr",
        funded: false,
      },
      {
        listingId: 501,
        side: "bid" as const,
        goodId: "metals",
        itemName: "Metal Concentrate",
        vendorName: "Kasei Metals",
        venue: "stickney",
        quantity: 60,
        unit: "t",
        unitPriceMinor: 28000,
        unitPriceText: "280.00cr",
        funded: true,
      },
      {
        listingId: 502,
        side: "bid" as const,
        goodId: "metals",
        itemName: "Metal Concentrate",
        vendorName: "Lowball Scrap",
        venue: "stickney",
        quantity: 60,
        unit: "t",
        unitPriceMinor: 25000,
        unitPriceText: "250.00cr",
        funded: true,
      },
      {
        listingId: 503,
        side: "bid" as const,
        goodId: "volatiles",
        itemName: "Water Ice",
        vendorName: "Stickney Ice",
        venue: "stickney",
        quantity: 6,
        unit: "t",
        unitPriceMinor: 15000,
        unitPriceText: "150.00cr",
        funded: true,
      },
      {
        listingId: 504,
        side: "bid" as const,
        goodId: "propellant",
        itemName: "Reaction Mass",
        vendorName: "Tank Buyer",
        venue: "stickney",
        quantity: 80,
        unit: "t",
        unitPriceMinor: 9000,
        unitPriceText: "90.00cr",
        funded: true,
      },
    ];
    const stowage = {
      cargoKg: 40000,
      cargoMaxKg: 100000,
      cargoL: 48000,
      cargoMaxL: 120000,
      propellantKg: 40000,
      propellantMaxKg: 80000,
      provisionsCrewDays: 10,
      provisionsMaxCrewDays: 120,
      cargoLines: [
        { good: "metals", label: "metal concentrate", qty: 30, movableQty: 30, unit: "t", massKg: 30000 },
        { good: "volatiles", label: "water ice", qty: 10, movableQty: 10, unit: "t", massKg: 10000 },
        { good: "propellant", label: "reaction mass", qty: 40, movableQty: 40, unit: "t", massKg: 40000 },
      ],
    };
    const offers = computeSellableCargoOffers(bids, stowage);
    expect(offers).toHaveLength(2);
    expect(offers[0]?.bid.listingId).toBe(501);
    expect(offers[0]?.sellQty).toBe(30);
    expect(offers[0]?.grossMinor).toBe(840000);
    expect(offers[0]?.sellAll).toBe(true);
    expect(offers[1]?.bid.listingId).toBe(503);
    expect(offers[1]?.sellQty).toBe(6);
    expect(offers[1]?.grossMinor).toBe(90000);
    expect(offers[1]?.sellAll).toBe(false);

    // 2. Live Exchange modal at Stickney renders [SELL CARGO] payday strip & emits `+market/sell` on click
    let ws: FakeSocket | undefined;
    const app = new GameApp({
      url: "ws://example.test/ws",
      webSocketFactory: (u) => {
        ws = new FakeSocket(u);
        return ws;
      },
      random: () => 1,
    });
    app.client.connect("tok", "7");
    const socket = ws as unknown as FakeSocket;
    socket.readyState = 1;
    socket.onopen?.();
    socket.deliver(
      {
        t: "hello",
        d: {
          proto: 1,
          server: "test",
          features: [],
          panels: [PORT_TRADE_FEED, TACSIM_CONTENT_FEED, "sky.chart", "tacsim.quests"],
        },
      } as OutputEvent,
      0,
    );
    app.tacsim.view3dOpen = true;
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "stickney",
      venue_label: "Stickney Yards Exchange",
      balance_minor: 600000,
      listings: [
        {
          id: 501,
          side: "bid",
          good: "metals",
          good_label: "Metal Concentrate",
          vendor_name: "Kasei Metals",
          available_qty: 60,
          unit_price_minor: 28000,
          price_text: "280.00cr",
          funded: true,
        },
        {
          id: 503,
          side: "bid",
          good: "volatiles",
          good_label: "Water Ice",
          vendor_name: "Stickney Ice",
          available_qty: 6,
          unit_price_minor: 15000,
          price_text: "150.00cr",
          funded: true,
        },
        {
          id: 600,
          side: "ask",
          good: "industrial_parts",
          good_label: "Yard Fittings",
          vendor_name: "Stickney Yards",
          available_qty: 40,
          unit_price_minor: 52000,
          price_text: "520.00cr",
          funded: true,
        },
      ],
      ship: {
        hull_id: "#88",
        hull_name: "Drift Kestrel",
        docked: true,
        port: "stickney",
        stowage: {
          cargo_kg: 40000,
          cargo_limit_kg: 100000,
          cargo_l: 48000,
          cargo_limit_l: 120000,
          tank_kg: 40000,
          tank_limit_kg: 80000,
          stores_days: 10,
          stores_limit_days: 120,
          items: [
            { good: "metals", label: "metal concentrate", qty: 30, movable_qty: 30, unit: "t", mass_kg: 30000 },
            { good: "volatiles", label: "water ice", qty: 10, movable_qty: 10, unit: "t", mass_kg: 10000 },
          ],
        },
      },
    });
    const emitted: string[] = [];
    app.tacsim.openModal("trade");
    const deck = render(TacsimSceneDeck, { props: { app, onCmd: (cmd: string) => emitted.push(cmd) } });
    await vi.dynamicImportSettled();

    const sellBanner = screen.getByRole("status", { name: "sell cargo payday" });
    expect(sellBanner.textContent).toContain("[SELL CARGO]");
    expect(sellBanner.textContent).toContain("30 t Metal Concentrate → Kasei Metals");
    expect(sellBanner.textContent).toContain("+8400.00cr");

    await fireEvent.click(
      screen.getByRole("button", { name: /Sell 30 t Metal Concentrate \(\+8400\.00cr\)/i }),
    );
    await fireEvent.click(
      screen.getByRole("button", { name: /Sell 6 t Water Ice \(\+900\.00cr\)/i }),
    );
    expect(emitted).toEqual(["+market/sell 501=all", "+market/sell 503=6"]);

    // 3. Step 5 Refit Dray-P suppresses [SELL CARGO] while refit clear banner owns hold clearing
    socket.deliver(
      {
        t: "panel",
        d: {
          feed: "tacsim.quests",
          kind: "keyframe",
          data: {
            schema: 1,
            active: [
              {
                key: "tacsim.quests.guided_onboarding/quest.guide_05_refit_prospector",
                title: "Refit Your Dray into a Prospector",
                checkpoints: [
                  {
                    id: "refit_dray_p",
                    title: "Refit Dray into Dray-P",
                    instructions: "Empty cargo and run +coop/refit prospector.",
                    checked: false,
                    live_ready: false,
                  },
                ],
              },
            ],
            available: [],
            completed: [],
          },
        },
      } as OutputEvent,
      1,
    );
    await tick();
    expect(screen.queryByRole("status", { name: "sell cargo payday" })).toBeNull();
    deck.unmount();
  });

  it("Wave 173: estimateDestinationCargoPayout & Sailing Plan cargo payout preview + aboard resupply handoff", async () => {
    // 1. Pure estimator for Stickney & Ceres commercial cargo
    const stickneyPayout = estimateDestinationCargoPayout("stickney", {
      cargoKg: 40000,
      cargoMaxKg: 100000,
      cargoL: 48000,
      cargoMaxL: 120000,
      propellantKg: 20000,
      propellantMaxKg: 80000,
      provisionsCrewDays: 10,
      provisionsMaxCrewDays: 120,
      cargoLines: [
        { good: "metals", label: "metal concentrate", qty: 30, unit: "t", massKg: 30000 },
        { good: "volatiles", label: "water ice", qty: 10, unit: "t", massKg: 10000 },
        { good: "propellant", label: "reaction mass", qty: 20, unit: "t", massKg: 20000 },
      ],
    });
    expect(stickneyPayout).toEqual({
      destLabel: "Stickney Yards",
      totalTonnes: 40,
      estGrossMinor: 1040000,
      itemSummary: "30t Metals + 10t Water Ice",
    });
    expect(
      estimateDestinationCargoPayout("ceres", {
        cargoKg: 30000,
        cargoMaxKg: 100000,
        cargoL: 36000,
        cargoMaxL: 120000,
        propellantKg: 50000,
        propellantMaxKg: 80000,
        provisionsCrewDays: 10,
        provisionsMaxCrewDays: 120,
        cargoLines: [
          { good: "industrial_parts", label: "yard fittings, crated", qty: 10, unit: "t", massKg: 10000 },
          { good: "structural_alloys", label: "structural alloy stock", qty: 5, unit: "t", massKg: 5000 },
        ],
      }),
    ).toEqual({
      destLabel: "Ceres Freeport",
      totalTonnes: 15,
      estGrossMinor: 860000,
      itemSummary: "10t Yard Fittings + 5t Alloys",
    });

    // 2. Sailing Plan rendered while ABOARD ship with low fuel shows Cargo Payout AND Step Ashore to Resupply (+ship/leave)
    let ws: FakeSocket | undefined;
    const app = new GameApp({
      url: "ws://example.test/ws",
      webSocketFactory: (u) => {
        ws = new FakeSocket(u);
        return ws;
      },
      random: () => 1,
    });
    app.client.connect("tok", "7");
    const socket = ws as unknown as FakeSocket;
    socket.readyState = 1;
    socket.onopen?.();
    socket.deliver(
      {
        t: "hello",
        d: {
          proto: 1,
          server: "test",
          features: [],
          panels: [PORT_TRADE_FEED, TACSIM_CONTENT_FEED, "sky.chart", "tacsim.quests"],
        },
      } as OutputEvent,
      0,
    );
    app.tacsim.view3dOpen = true;
    app.tacsim.isAboardShip = true;
    app.tacsim.ambient = {
      ...app.tacsim.ambient,
      tacsimMode: "ship",
      hullId: "#91",
      hullName: "Drift Kestrel",
      port: "ceres",
      docked: true,
    };
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "ceres",
      venue_label: "Ceres Freeport",
      balance_minor: 500000,
      listings: [],
      ship: {
        hull_id: "#91",
        hull_name: "Drift Kestrel",
        docked: true,
        port: "ceres",
        stowage: {
          cargo_kg: 40000,
          cargo_limit_kg: 100000,
          cargo_l: 48000,
          cargo_limit_l: 120000,
          tank_kg: 20000,
          tank_limit_kg: 80000,
          stores_days: 10,
          stores_limit_days: 120,
          items: [
            { good: "metals", label: "metal concentrate", qty: 30, unit: "t", mass_kg: 30000 },
            { good: "volatiles", label: "water ice", qty: 10, unit: "t", mass_kg: 10000 },
          ],
        },
      },
    });
    const realSkyChart = JSON.parse(
      readFileSync(resolve(process.cwd(), "src/lib/fixtures/chart/sky_chart.json"), "utf8"),
    );
    app.chart.applyKeyframe(realSkyChart);
    app.tacsim.selectedDestination = "stickney";
    app.tacsim.openModal("sailing");

    const emitted: string[] = [];
    const deck = render(TacsimSceneDeck, { props: { app, onCmd: (cmd: string) => emitted.push(cmd) } });
    await vi.dynamicImportSettled();

    const preflight = screen.getByRole("status", { name: "selected route preflight summary" });
    expect(preflight.textContent).toContain("Cargo: 30t Metals + 10t Water Ice → Est. ~10400cr (cost unknown) at Stickney Yards");

    const resupplyBtn = screen.getByRole("button", { name: /Step Ashore to Resupply \(\+ship\/leave\)/i });
    await fireEvent.click(resupplyBtn);
    await tick();
    expect(emitted).toEqual(["+ship/leave"]);
    expect(app.tacsim.activeModal).toBeNull();

    // 3. When ashore with empty hold and low fuel, shows empty-hold hint and Open Exchange (Top Up)
    app.tacsim.isAboardShip = false;
    app.tacsim.ambient = {
      ...app.tacsim.ambient,
      tacsimMode: "station",
    };
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "ceres",
      venue_label: "Ceres Freeport",
      balance_minor: 500000,
      listings: [],
      ship: {
        hull_id: "#91",
        hull_name: "Drift Kestrel",
        docked: true,
        port: "ceres",
        stowage: {
          cargo_kg: 0,
          cargo_limit_kg: 100000,
          cargo_l: 0,
          cargo_limit_l: 120000,
          tank_kg: 20000,
          tank_limit_kg: 80000,
          stores_days: 10,
          stores_limit_days: 120,
          items: [],
        },
      },
    });
    app.tacsim.openModal("sailing");
    await tick();

    const preflightAshore = screen.getByRole("status", { name: "selected route preflight summary" });
    expect(preflightAshore.textContent).toContain("Hold empty — load cargo at Exchange before departing");
    expect(screen.getByRole("button", { name: /Open Exchange \(Top Up\)/i })).toBeTruthy();
    deck.unmount();
  });

  it("Wave 174: computeRouteSupplyTopUps & Exchange [ROUTE TOP-UP] telemetry + 1-click Top Up All + Step 5 refit suppression", async () => {
    const goodsById = parseGoodsJson(readRepoContent("market/goods.json"));
    const routes = [
      {
        venue: "stickney",
        body: "phobos",
        to: "Stickney Yards",
        loaded: { burn_t: 50, crew_days: 5 },
        empty: { burn_t: 45, crew_days: 5 },
      },
    ];
    const asks = [
      {
        listingId: 41,
        side: "ask" as const,
        goodId: "propellant",
        itemName: "Reaction Mass",
        vendorName: "Pricy Depot",
        venue: "ceres",
        quantity: 200,
        unit: "t",
        unitPriceMinor: 6000,
        unitPriceText: "60.00cr",
        funded: true,
      },
      {
        listingId: 42,
        side: "ask" as const,
        goodId: "propellant",
        itemName: "Reaction Mass",
        vendorName: "Occator Depot",
        venue: "ceres",
        quantity: 200,
        unit: "t",
        unitPriceMinor: 4000,
        unitPriceText: "40.00cr",
        funded: true,
      },
      {
        listingId: 43,
        side: "ask" as const,
        goodId: "provisions",
        itemName: "Voyage Provisions",
        vendorName: "Luxury Stores",
        venue: "ceres",
        quantity: 50,
        unit: "d",
        unitPriceMinor: 2000,
        unitPriceText: "20.00cr",
        funded: true,
      },
      {
        listingId: 44,
        side: "ask" as const,
        goodId: "provisions",
        itemName: "Voyage Provisions",
        vendorName: "Chandlery",
        venue: "ceres",
        quantity: 50,
        unit: "d",
        unitPriceMinor: 1000,
        unitPriceText: "10.00cr",
        funded: true,
      },
    ];
    const shortStowage = {
      cargoKg: 0,
      cargoMaxKg: 100_000,
      cargoL: 0,
      cargoMaxL: 120_000,
      propellantKg: 10_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 2,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
    };

    // 1. Pure helper picks cheapest asks, reports have/need, and sets canBuyAll when affordable
    const plan = computeRouteSupplyTopUps(routes, asks, goodsById, shortStowage, 500_000, "stickney");
    expect(plan).not.toBeNull();
    expect(plan?.destLabel).toBe("Stickney Yards");
    expect(plan?.canBuyAll).toBe(true);
    expect(plan?.totalCostMinor).toBe(163_000);
    expect(plan?.totalCostText).toBe("1630.00cr");
    expect(plan?.items.map((it) => [it.slug, it.ask.listingId, it.haveQty, it.needQty, it.qty])).toEqual([
      ["propellant", 42, 10, 50, 40],
      ["provisions", 44, 2, 5, 3],
    ]);

    // Tight liquid credits (1610cr < 1630cr) hides Top Up All while keeping individual buttons
    const tightPlan = computeRouteSupplyTopUps(routes, asks, goodsById, shortStowage, 161_000, "stickney");
    expect(tightPlan?.canBuyAll).toBe(false);
    expect(tightPlan?.items).toHaveLength(2);

    // Full supplies return null
    expect(
      computeRouteSupplyTopUps(
        routes,
        asks,
        goodsById,
        { ...shortStowage, propellantKg: 55_000, provisionsCrewDays: 10 },
        500_000,
        "stickney",
      ),
    ).toBeNull();

    // 2. Rendered Exchange modal shows Fuel 10/50t (+40t) · Stores 2/5d (+3d) & 1-click Top Up All
    let ws: FakeSocket | undefined;
    const app = new GameApp({
      url: "ws://example.test/ws",
      webSocketFactory: (u) => {
        ws = new FakeSocket(u);
        return ws;
      },
      random: () => 1,
    });
    app.client.connect("tok", "7");
    const socket = ws as unknown as FakeSocket;
    socket.readyState = 1;
    socket.onopen?.();
    socket.deliver(
      {
        t: "hello",
        d: {
          proto: 1,
          server: "test",
          features: [],
          panels: [PORT_TRADE_FEED, TACSIM_CONTENT_FEED, "sky.chart", "tacsim.quests"],
        },
      } as OutputEvent,
      0,
    );
    app.tacsim.view3dOpen = true;
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "ceres",
      venue_label: "Ceres Freeport",
      balance_minor: 500_000,
      listings: [
        { id: 41, side: "ask", good: "propellant", good_label: "Reaction Mass", vendor_name: "Pricy Depot", available_qty: 200, unit_price_minor: 6000, price_text: "60.00cr", funded: true },
        { id: 42, side: "ask", good: "propellant", good_label: "Reaction Mass", vendor_name: "Occator Depot", available_qty: 200, unit_price_minor: 4000, price_text: "40.00cr", funded: true },
        { id: 44, side: "ask", good: "provisions", good_label: "Voyage Provisions", vendor_name: "Chandlery", available_qty: 50, unit_price_minor: 1000, price_text: "10.00cr", funded: true },
      ],
      ship: {
        hull_id: "#92",
        hull_name: "Drift Kestrel",
        docked: true,
        port: "ceres",
        stowage: {
          cargo_kg: 0,
          cargo_limit_kg: 100_000,
          cargo_l: 0,
          cargo_limit_l: 120_000,
          tank_kg: 10_000,
          tank_limit_kg: 80_000,
          stores_days: 2,
          stores_limit_days: 120,
          items: [],
        },
      },
    });
    const realSkyChart = JSON.parse(
      readFileSync(resolve(process.cwd(), "src/lib/fixtures/chart/sky_chart.json"), "utf8"),
    );
    const stickneyRoute = realSkyChart.chart.routes.find(
      (r: { venue?: string; body?: string }) => r.venue === "stickney" || r.body === "phobos",
    );
    if (stickneyRoute?.loaded) {
      stickneyRoute.to = "Stickney Yards";
      stickneyRoute.loaded.burn_t = 50;
      stickneyRoute.loaded.crew_days = 5;
    }
    app.chart.applyKeyframe(realSkyChart);
    app.tacsim.selectedDestination = "stickney";
    app.tacsim.openModal("trade");

    const deck = render(TacsimSceneDeck, { props: { app, onCmd: () => {} } });
    await vi.dynamicImportSettled();

    const banner = screen.getByRole("status", { name: "route supply top-up" });
    expect(banner.textContent).toContain("[ROUTE TOP-UP]");
    expect(banner.textContent).toContain("Stickney Yards:");
    expect(banner.textContent).toContain("Fuel 10/50t (+40t)");
    expect(banner.textContent).toContain("Stores 2/5d (+3d)");

    const beforeCount = socket.sent.length;
    const buyAllBtn = screen.getByRole("button", { name: /Top Up All \(1630\.00cr\)/i });
    await fireEvent.click(buyAllBtn);
    await tick();
    // Review B-154 / B-150: Fuel dispatches first; Stores waits for server "Queued." -> "Done."
    let afterSent = socket.sent.slice(beforeCount);
    expect(afterSent.some((raw) => raw.includes("+market/buy #42=40 go max=160000"))).toBe(true);
    expect(afterSent.some((raw) => raw.includes("+market/buy #44=3 go max=3000"))).toBe(false);
    app.tacsim.observeSys("Queued.");
    afterSent = socket.sent.slice(beforeCount);
    expect(afterSent.some((raw) => raw.includes("+market/buy #44=3 go max=3000"))).toBe(false);
    app.tacsim.observeSys("Done.");
    afterSent = socket.sent.slice(beforeCount);
    expect(afterSent.some((raw) => raw.includes("+market/buy #44=3 go max=3000"))).toBe(true);

    // 3. Step 5 Refit suppresses [ROUTE TOP-UP] cleanly
    app.quests.applyFrame({
      schema: 1,
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_05_refit_prospector",
          title: "Refit Your Dray into a Prospector",
          checkpoints: [
            {
              id: "refit_dray_p",
              title: "Refit Dray-P",
              instructions: "Empty hold and run +coop/refit prospector.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
      available: [],
      completed: [],
    });
    await tick();
    expect(screen.queryByRole("status", { name: "route supply top-up" })).toBeNull();
    deck.unmount();
  });

  it("Wave 175: route-aware Step 2 vendor quick-buy, fuel-safe commercial cargo buy, and funded highest-bid vendor sell", async () => {
    const goodsById = parseGoodsJson(readRepoContent("market/goods.json"));
    const routes = [
      {
        venue: "stickney",
        body: "phobos",
        to: "Stickney Yards",
        loaded: { burn_t: 50, crew_days: 5 },
        empty: { burn_t: 45, crew_days: 5 },
      },
    ];
    const asks = [
      {
        listingId: 41,
        side: "ask" as const,
        goodId: "propellant",
        itemName: "Reaction Mass",
        vendorName: "Pricy Depot",
        venue: "ceres",
        quantity: 200,
        unit: "t",
        unitPriceMinor: 6000,
        unitPriceText: "60.00cr",
        funded: true,
      },
      {
        listingId: 42,
        side: "ask" as const,
        goodId: "propellant",
        itemName: "Reaction Mass",
        vendorName: "Occator Depot",
        venue: "ceres",
        quantity: 200,
        unit: "t",
        unitPriceMinor: 4000,
        unitPriceText: "40.00cr",
        funded: true,
      },
      {
        listingId: 201,
        side: "ask" as const,
        goodId: "metals",
        itemName: "Metals",
        vendorName: "Freeport Exchange",
        venue: "ceres",
        quantity: 80,
        unit: "t",
        unitPriceMinor: 20000,
        unitPriceText: "200.00cr",
        funded: true,
      },
    ];
    const bids = [
      {
        listingId: 500,
        side: "bid" as const,
        goodId: "metals",
        itemName: "Metal Concentrate",
        vendorName: "Broke Broker",
        venue: "stickney",
        quantity: 50,
        unit: "t",
        unitPriceMinor: 35000,
        unitPriceText: "350.00cr",
        funded: false,
      },
      {
        listingId: 501,
        side: "bid" as const,
        goodId: "metals",
        itemName: "Metal Concentrate",
        vendorName: "Kasei Metals",
        venue: "stickney",
        quantity: 60,
        unit: "t",
        unitPriceMinor: 28000,
        unitPriceText: "280.00cr",
        funded: true,
      },
      {
        listingId: 502,
        side: "bid" as const,
        goodId: "metals",
        itemName: "Metal Concentrate",
        vendorName: "Lowball",
        venue: "stickney",
        quantity: 60,
        unit: "t",
        unitPriceMinor: 25000,
        unitPriceText: "250.00cr",
        funded: true,
      },
    ];
    const stowageLowFuel = {
      cargoKg: 0,
      cargoMaxKg: 100_000,
      cargoL: 0,
      cargoMaxL: 120_000,
      propellantKg: 10_000,
      propellantMaxKg: 80_000,
      provisionsCrewDays: 10,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
    };

    // 1. Pure helpers: cheapest ask, funded highest bid, Step 2 route-boosted propellant, and fuel-safe cargo
    expect(pickCheapestVendorAsk(asks, "propellant")?.listingId).toBe(42);
    const bestBid = pickBestFundedVendorBid(bids, {
      ...stowageLowFuel,
      cargoKg: 30_000,
      cargoLines: [{ good: "metal_concentrate", label: "Metal Concentrate", qty: 30, movableQty: 30, unit: "t", massKg: 30_000 }],
    });
    expect(bestBid?.bid.listingId).toBe(501);
    expect(bestBid?.qty).toBe(30);

    const fuelBoost = computeVendorQuickBuyPlan({
      ask: asks[1]!,
      slug: "propellant",
      isQuestTarget: true,
      questTargetQty: 10,
      routes,
      targetPort: "stickney",
      asks,
      goodsById,
      stowage: stowageLowFuel,
      creditsMinor: 560_000,
    });
    expect(fuelBoost.routeBoosted).toBe(true);
    expect(fuelBoost.qty).toBe(40);
    expect(fuelBoost.buttonLabel).toBe("Top Up +40 Reaction Mass · Route-Ready (1600.00cr)");

    const fuelSafeCargo = computeVendorQuickBuyPlan({
      ask: asks[2]!,
      slug: "metals",
      isQuestTarget: false,
      questTargetQty: 0,
      routes,
      targetPort: "stickney",
      asks,
      goodsById,
      stowage: stowageLowFuel,
      creditsMinor: 560_000,
    });
    expect(fuelSafeCargo.qty).toBe(20);
    expect(fuelSafeCargo.reservedFuelMinor).toBe(160_000);
    expect(fuelSafeCargo.buttonLabel).toBe("Buy 20 Metals · fuel reserved (4000.00cr)");

    // 2. Rendered NPC Vendor modal: Rosalind boosts Step 2 fuel, Margit reserves fuel credits, Jonas sells to funded bid #501
    let ws: FakeSocket | undefined;
    const app = new GameApp({
      url: "ws://example.test/ws",
      webSocketFactory: (u) => {
        ws = new FakeSocket(u);
        return ws;
      },
      random: () => 1,
    });
    app.client.connect("tok", "7");
    const socket = ws as unknown as FakeSocket;
    socket.readyState = 1;
    socket.onopen?.();
    socket.deliver(
      {
        t: "hello",
        d: {
          proto: 1,
          server: "test",
          features: [],
          panels: [PORT_TRADE_FEED, TACSIM_CONTENT_FEED, "sky.chart", "tacsim.quests"],
        },
      } as OutputEvent,
      0,
    );
    app.tacsim.view3dOpen = true;
    const realSkyChart = JSON.parse(
      readFileSync(resolve(process.cwd(), "src/lib/fixtures/chart/sky_chart.json"), "utf8"),
    );
    const stickneyRoute = realSkyChart.chart.routes.find(
      (r: { venue?: string; body?: string }) => r.venue === "stickney" || r.body === "phobos",
    );
    if (stickneyRoute?.loaded) {
      stickneyRoute.to = "Stickney Yards";
      stickneyRoute.loaded.burn_t = 50;
      stickneyRoute.loaded.crew_days = 5;
    }
    app.chart.applyKeyframe(realSkyChart);
    app.tacsim.selectedDestination = "stickney";

    app.quests.applyFrame({
      schema: 1,
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_02_fuel_and_provisions",
          title: "Fuel & Provisions",
          checkpoints: [
            {
              id: "buy_propellant",
              title: "Buy 10 tonnes of propellant",
              instructions: "Buy 10 propellant from Rosalind or the Exchange.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
      available: [],
      completed: [],
    });
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "ceres",
      venue_label: "Ceres Freeport",
      balance_minor: 560_000,
      listings: [
        { id: 41, side: "ask", good: "propellant", good_label: "Reaction Mass", vendor_name: "Pricy Depot", available_qty: 200, unit_price_minor: 6000, price_text: "60.00cr", funded: true },
        { id: 42, side: "ask", good: "propellant", good_label: "Reaction Mass", vendor_name: "Occator Depot", available_qty: 200, unit_price_minor: 4000, price_text: "40.00cr", funded: true },
        { id: 201, side: "ask", good: "metals", good_label: "Metals", vendor_name: "Freeport Exchange", available_qty: 80, unit_price_minor: 20000, price_text: "200.00cr", funded: true },
      ],
      ship: {
        hull_id: "#95",
        hull_name: "Drift Kestrel",
        docked: true,
        port: "ceres",
        stowage: {
          cargo_kg: 0,
          cargo_limit_kg: 100_000,
          cargo_l: 0,
          cargo_limit_l: 120_000,
          tank_kg: 10_000,
          tank_limit_kg: 80_000,
          stores_days: 10,
          stores_limit_days: 120,
          items: [],
        },
      },
    });
    app.tacsim.openNpcModal({
      id: "npc.rosalind",
      name: "Rosalind Qureshi-Mbeki",
      bio: "Occator Water & Propellant desk.",
      isNpc: true,
    });

    const deck = render(TacsimSceneDeck, { props: { app, onCmd: () => {} } });
    await vi.dynamicImportSettled();

    const rosalindBefore = socket.sent.length;
    const rosalindBtn = screen.getByRole("button", { name: /Top Up \+40 Reaction Mass · Route-Ready \(1600\.00cr\)/i });
    await fireEvent.click(rosalindBtn);
    await tick();
    expect(socket.sent.slice(rosalindBefore).some((raw) => raw.includes("+market/buy #42=40 go max=160000"))).toBe(true);

    // Clear quest -> Margit reserves 1600cr for fuel and offers Buy 20 Metals · fuel reserved (4000.00cr)
    app.quests.applyFrame({ schema: 1, active: [], available: [], completed: [] });
    app.tacsim.openNpcModal({
      id: "npc.margit",
      name: "Margit Søndergaard",
      bio: "Metals consignment factor.",
      isNpc: true,
    });
    await tick();

    const margitBefore = socket.sent.length;
    const margitBtn = screen.getByRole("button", { name: /Buy 20 Metals · fuel reserved \(4000\.00cr\)/i });
    await fireEvent.click(margitBtn);
    await tick();
    expect(socket.sent.slice(margitBefore).some((raw) => raw.includes("+market/buy #201=20 go max=400000"))).toBe(true);

    // Stickney arrival -> Jonas skips unfunded bid #500 and sells to funded bid #501
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "stickney",
      venue_label: "Stickney Yards",
      balance_minor: 500_000,
      listings: [
        { id: 500, side: "bid", good: "metals", good_label: "Metal Concentrate", vendor_name: "Broke Broker", available_qty: 50, unit_price_minor: 35000, price_text: "350.00cr", funded: false },
        { id: 501, side: "bid", good: "metals", good_label: "Metal Concentrate", vendor_name: "Kasei Metals", available_qty: 60, unit_price_minor: 28000, price_text: "280.00cr", funded: true },
      ],
      ship: {
        hull_id: "#95",
        hull_name: "Drift Kestrel",
        docked: true,
        port: "stickney",
        stowage: {
          cargo_kg: 30_000,
          cargo_limit_kg: 100_000,
          cargo_l: 36_000,
          cargo_limit_l: 120_000,
          tank_kg: 50_000,
          tank_limit_kg: 80_000,
          stores_days: 10,
          stores_limit_days: 120,
          items: [{ good: "metal_concentrate", label: "Metal Concentrate", qty: 30, movable_qty: 30, unit: "t", mass_kg: 30_000 }],
        },
      },
    });
    app.tacsim.openNpcModal({
      id: "npc.jonas",
      name: "Jonas Achterberg-Nkemelu",
      bio: "Kasei Receiving.",
      isNpc: true,
    });
    await tick();

    const jonasBefore = socket.sent.length;
    const sellBtn = screen.getByRole("button", { name: /Sell 30 Metal Concentrate \(\+8400\.00cr\)/i });
    await fireEvent.click(sellBtn);
    await tick();
    expect(socket.sent.slice(jonasBefore).some((raw) => raw.includes("+market/sell 501=30"))).toBe(true);
    deck.unmount();
  });

  it("Wave 176: Bridge Flight Deck shows real ETA, Cargo payout / Hold empty, Low-Fuel Depart guard, and Arrival Payday handoff", async () => {
    let ws: FakeSocket | undefined;
    const app = new GameApp({
      url: "ws://example.test/ws",
      webSocketFactory: (u) => {
        ws = new FakeSocket(u);
        return ws;
      },
      random: () => 1,
    });
    app.client.connect("tok", "7");
    const socket = ws as unknown as FakeSocket;
    socket.readyState = 1;
    socket.onopen?.();
    socket.deliver(
      {
        t: "hello",
        d: {
          proto: 1,
          server: "test",
          features: [],
          panels: [PORT_TRADE_FEED, TACSIM_CONTENT_FEED, "sky.chart", "tacsim.quests"],
        },
      } as OutputEvent,
      0,
    );
    app.tacsim.view3dOpen = true;
    app.tacsim.isAboardShip = true;
    app.tacsim.seatedAtBridgeHelm = true;
    app.tacsim.ambient = {
      ...app.tacsim.ambient,
      tacsimMode: "ship",
      hullId: "#96",
      hullName: "Drift Kestrel",
      port: "ceres",
      docked: true,
    };
    const realSkyChart = JSON.parse(
      readFileSync(resolve(process.cwd(), "src/lib/fixtures/chart/sky_chart.json"), "utf8"),
    );
    const stickneyRoute = realSkyChart.chart.routes.find(
      (r: { venue?: string; body?: string }) => r.venue === "stickney" || r.body === "phobos",
    );
    if (stickneyRoute?.loaded) {
      stickneyRoute.to = "Stickney Yards";
      stickneyRoute.loaded.burn_t = 50;
      stickneyRoute.loaded.crew_days = 5;
      stickneyRoute.loaded.total_s = 356_451;
    }
    app.chart.applyKeyframe(realSkyChart);
    app.tacsim.selectedDestination = "stickney";

    // 1. Low fuel (20/50t) -> Depart button switches to warn tone "Low Fuel → Stickney Yards"
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "ceres",
      venue_label: "Ceres Freeport",
      balance_minor: 500_000,
      listings: [],
      ship: {
        hull_id: "#96",
        hull_name: "Drift Kestrel",
        docked: true,
        port: "ceres",
        stowage: {
          cargo_kg: 0,
          cargo_limit_kg: 100_000,
          cargo_l: 0,
          cargo_limit_l: 120_000,
          tank_kg: 20_000,
          tank_limit_kg: 80_000,
          stores_days: 10,
          stores_limit_days: 120,
          items: [],
        },
      },
    });
    const deck = render(TacsimSceneDeck, { props: { app, onCmd: () => {} } });
    await tick();

    const lowFuelDepartBtn = screen.getByRole("button", { name: /Low Fuel → Stickney Yards/i });
    expect(lowFuelDepartBtn.getAttribute("data-tone")).toBe("warn");

    // 2. Fueled (55/50t) with empty hold -> Ready pill shows real ETA + Hold empty
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "ceres",
      ship: {
        hull_id: "#96",
        hull_name: "Drift Kestrel",
        docked: true,
        port: "ceres",
        stowage: {
          cargo_kg: 0,
          cargo_limit_kg: 100_000,
          cargo_l: 0,
          cargo_limit_l: 120_000,
          tank_kg: 55_000,
          tank_limit_kg: 80_000,
          stores_days: 10,
          stores_limit_days: 120,
          items: [],
        },
      },
    });
    await tick();

    const emptyReadyPill = screen.getByRole("status", { name: "live route fuel preflight" });
    expect(emptyReadyPill.textContent).toContain(
      "[RUN +SHIP/PLAN] Empty hull: Fuel 55/50t · Stores 10/5d",
    );
    expect(emptyReadyPill.classList.contains("ready")).toBe(false);
    expect(emptyReadyPill.textContent).toContain("~4h 08m real (~4.1d)");
    expect(emptyReadyPill.textContent).toContain("Hold empty");
    const readyDepartBtn = screen.getByRole("button", { name: /Depart → Stickney Yards/i });
    expect(readyDepartBtn.getAttribute("data-tone")).not.toBe("ready");

    // 3. Loaded with 30t Metals + 10t Water Ice -> Ready pill shows Cargo ~10400cr
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "ceres",
      ship: {
        hull_id: "#96",
        hull_name: "Drift Kestrel",
        docked: true,
        port: "ceres",
        stowage: {
          cargo_kg: 40_000,
          cargo_limit_kg: 100_000,
          cargo_l: 48_000,
          cargo_limit_l: 120_000,
          tank_kg: 55_000,
          tank_limit_kg: 80_000,
          stores_days: 10,
          stores_limit_days: 120,
          items: [
            { good: "metals", label: "metal concentrate", qty: 30, unit: "t", mass_kg: 30_000 },
            { good: "volatiles", label: "water ice", qty: 10, unit: "t", mass_kg: 10_000 },
          ],
        },
      },
    });
    await tick();

    const loadedReadyPill = screen.getByRole("status", { name: "live route fuel preflight" });
    expect(loadedReadyPill.textContent).toContain("Cargo ~10400cr");
    expect(loadedReadyPill.textContent).not.toContain("Hold empty");

    // 4. Transitioning under_way -> docked at Stickney suppresses outbound preflight and shows Arrival Payday handoff
    app.tacsim.observePortTrade({
      enabled: true,
      ship: {
        hull_id: "#96",
        docked: false,
        voyage: {
          status: "under_way",
          destination: "Stickney Yards",
          leg: 1,
          legs: 1,
          eta_ic_days: "4.1",
          progress_permille: 600,
        },
      },
    });
    await tick();
    app.tacsim.observePortTrade({
      enabled: true,
      ship: {
        hull_id: "#96",
        docked: true,
        port: "stickney",
        voyage: null,
        stowage: {
          cargo_kg: 40_000,
          cargo_limit_kg: 100_000,
          cargo_l: 48_000,
          cargo_limit_l: 120_000,
          tank_kg: 10_000,
          tank_limit_kg: 80_000,
          stores_days: 5,
          stores_limit_days: 120,
          items: [
            { good: "metals", label: "metal concentrate", qty: 30, unit: "t", mass_kg: 30_000 },
            { good: "volatiles", label: "water ice", qty: 10, unit: "t", mass_kg: 10_000 },
          ],
        },
      },
    });
    await tick();

    expect(screen.queryByRole("status", { name: "live route fuel preflight" })).toBeNull();
    const arrivalStrip = screen.getByRole("status", { name: "voyage arrival handoff" });
    expect(arrivalStrip.textContent).toContain("Docked at Stickney Yards");
    expect(arrivalStrip.textContent).toContain("Sell 30t Metals + 10t Water Ice (~10400cr) ashore");
    deck.unmount();
  });

  it("Wave 178: standard Exchange Ask buy is 1-click atomic, unfunded bids are disabled/badged, and top-bar hull pill shows live vitals", async () => {
    let ws: FakeSocket | undefined;
    const app = new GameApp({
      url: "ws://example.test/ws",
      webSocketFactory: (u) => {
        ws = new FakeSocket(u);
        return ws;
      },
      random: () => 1,
    });
    app.client.connect("tok", "7");
    const socket = ws as unknown as FakeSocket;
    socket.readyState = 1;
    socket.onopen?.();
    socket.deliver(
      {
        t: "hello",
        d: {
          proto: 1,
          server: "test",
          features: [],
          panels: [PORT_TRADE_FEED, TACSIM_CONTENT_FEED, "sky.chart", "tacsim.quests"],
        },
      } as OutputEvent,
      0,
    );
    app.tacsim.view3dOpen = true;
    app.tacsim.isAboardShip = false;
    app.tacsim.ambient = {
      ...app.tacsim.ambient,
      tacsimMode: "station",
      port: "ceres",
      ownHullName: "Drift Kestrel",
      ownHullDockedHere: true,
    };
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "ceres",
      venue_label: "Ceres Freeport",
      balance_minor: 500_000,
      listings: [
        { id: 42, side: "ask", good: "propellant", good_label: "Reaction Mass", vendor_name: "Occator Depot", available_qty: 200, unit_price_minor: 4000, price_text: "40.00cr", funded: true },
        { id: 500, side: "bid", good: "metals", good_label: "Metal Concentrate", vendor_name: "Broke Broker", available_qty: 50, unit_price_minor: 35000, price_text: "350.00cr", funded: false },
        { id: 501, side: "bid", good: "metals", good_label: "Metal Concentrate", vendor_name: "Kasei Metals", available_qty: 60, unit_price_minor: 28000, price_text: "280.00cr", funded: true },
      ],
      ship: {
        hull_id: "#98",
        hull_name: "Drift Kestrel",
        docked: true,
        port: "ceres",
        stowage: {
          cargo_kg: 20_000,
          cargo_limit_kg: 100_000,
          cargo_l: 24_000,
          cargo_limit_l: 120_000,
          tank_kg: 50_000,
          tank_limit_kg: 80_000,
          stores_days: 10,
          stores_limit_days: 120,
          items: [{ good: "metals", label: "Metals", qty: 20, movable_qty: 20, unit: "t", mass_kg: 20_000 }],
        },
      },
    });
    app.tacsim.selectedQtyPreset = 10;
    app.tacsim.openModal("trade");

    const deck = render(TacsimSceneDeck, { props: { app, onCmd: () => {} } });
    await vi.dynamicImportSettled();

    // 1. Top-bar hull pill shows live Fuel / Stores / Hold while ashore in station
    const hullPill = screen.getByLabelText("ship vitals summary");
    expect(hullPill.textContent).toContain("Drift Kestrel · Cradled Here");
    expect(hullPill.textContent).toContain("Fuel 50/80t · Stores 10d · Hold 20/100t");

    // 2. Standard Exchange Ask Buy button dispatches 1-click atomic +market/buy (not legacy +market/quote)
    const beforeBuy = socket.sent.length;
    const buyRowBtn = screen.getByRole("button", { name: /^Buy 10 t$/i });
    await fireEvent.click(buyRowBtn);
    await tick();
    const afterBuy = socket.sent.slice(beforeBuy);
    expect(afterBuy.some((raw) => raw.includes("+market/buy #42=10 go max=40000"))).toBe(true);
    expect(afterBuy.some((raw) => raw.includes("+market/quote"))).toBe(false);

    // 3. Unfunded bid shows (unfunded) and disables its Unfunded / All buttons, while funded bid #501 stays enabled
    const unfundedBtn = screen.getByRole("button", { name: /^Unfunded$/i }) as HTMLButtonElement;
    expect(unfundedBtn.disabled).toBe(true);
    const fundedSellBtn = screen.getByRole("button", { name: /^Sell 10$/i }) as HTMLButtonElement;
    expect(fundedSellBtn.disabled).toBe(false);
    deck.unmount();
  });

  it("Wave 179: Orbital Transit HUD & Cabin Cruise Strip display live cargo manifest payday and remaining fuel/stores", async () => {
    let ws: FakeSocket | undefined;
    const app = new GameApp({
      url: "ws://example.test/ws",
      webSocketFactory: (u) => {
        ws = new FakeSocket(u);
        return ws;
      },
      random: () => 1,
    });
    app.client.connect("tok", "7");
    const socket = ws as unknown as FakeSocket;
    socket.readyState = 1;
    socket.onopen?.();
    socket.deliver(
      {
        t: "hello",
        d: {
          proto: 1,
          server: "test",
          features: [],
          panels: [PORT_TRADE_FEED, TACSIM_CONTENT_FEED, "sky.chart", "tacsim.quests"],
        },
      } as OutputEvent,
      0,
    );
    app.tacsim.view3dOpen = true;
    app.tacsim.isAboardShip = true;
    app.tacsim.orbitalCruiseView = true;
    app.tacsim.ambient = {
      ...app.tacsim.ambient,
      tacsimMode: "ship",
      hullId: "#99",
      hullName: "Drift Kestrel",
      docked: false,
    };
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "",
      ship: {
        hull_id: "#99",
        hull_name: "Drift Kestrel",
        docked: false,
        voyage: {
          status: "under_way",
          destination: "Stickney Yards",
          leg: 1,
          legs: 1,
          eta_ic_days: "2.1",
          eta_real_seconds: 7500,
          progress_permille: 500,
        },
        stowage: {
          cargo_kg: 40_000,
          cargo_limit_kg: 100_000,
          cargo_l: 48_000,
          cargo_limit_l: 120_000,
          tank_kg: 38_000,
          tank_limit_kg: 80_000,
          stores_days: 9,
          stores_limit_days: 120,
          items: [
            { good: "metals", label: "metal concentrate", qty: 30, unit: "t", mass_kg: 30_000 },
            { good: "volatiles", label: "water ice", qty: 10, unit: "t", mass_kg: 10_000 },
          ],
        },
      },
    });

    const deck = render(TacsimSceneDeck, { props: { app, onCmd: () => {} } });
    await tick();

    // 1. Orbital Cruise HUD shows hauling manifest payday + remaining fuel/stores
    const manifest = screen.getByLabelText("orbital transit manifest");
    expect(manifest.textContent).toContain("Hauling 30t Metals + 10t Water Ice (~10400cr)");
    expect(manifest.textContent).toContain("Fuel 38t · Stores 9d");

    // 2. Switching to Bridge Interior keeps Orbital Cruise View button + shows live cabin transit status pill
    await fireEvent.click(screen.getByRole("button", { name: "Bridge Interior" }));
    await tick();
    expect(screen.getByRole("button", { name: "Orbital Cruise View" })).toBeTruthy();
    const cabinPill = screen.getByRole("status", { name: "cabin transit status" });
    expect(cabinPill.textContent).toContain("Flip turnover 50%");
    expect(cabinPill.textContent).toContain("→ Stickney Yards");
    expect(cabinPill.textContent).toContain("Cargo ~10400cr");

    // 3. Seating at Bridge Visor includes Cargo ~10400cr in visor title bar
    app.tacsim.seatedAtBridgeHelm = true;
    await tick();
    expect(deck.container.querySelector(".visor-title")?.textContent).toContain("Cargo ~10400cr");
    deck.unmount();
  });

  it("Wave 180: Sailing Plan offers 1-click inline Top Up All when ashore with live asks and guards Clear & Undock when supplies are low", async () => {
    let ws: FakeSocket | undefined;
    const app = new GameApp({
      url: "ws://example.test/ws",
      webSocketFactory: (u) => {
        ws = new FakeSocket(u);
        return ws;
      },
      random: () => 1,
    });
    app.client.connect("tok", "7");
    const socket = ws as unknown as FakeSocket;
    socket.readyState = 1;
    socket.onopen?.();
    socket.deliver(
      {
        t: "hello",
        d: {
          proto: 1,
          server: "test",
          features: [],
          panels: [PORT_TRADE_FEED, TACSIM_CONTENT_FEED, "sky.chart", "tacsim.quests"],
        },
      } as OutputEvent,
      0,
    );
    app.tacsim.view3dOpen = true;
    app.tacsim.isAboardShip = false;
    const realSkyChart = JSON.parse(
      readFileSync(resolve(process.cwd(), "src/lib/fixtures/chart/sky_chart.json"), "utf8"),
    );
    const stickneyRoute = realSkyChart.chart.routes.find(
      (r: { venue?: string; body?: string }) => r.venue === "stickney" || r.body === "phobos",
    );
    if (stickneyRoute?.loaded) {
      stickneyRoute.to = "Stickney Yards";
      stickneyRoute.loaded.burn_t = 50;
      stickneyRoute.loaded.crew_days = 5;
    }
    app.chart.applyKeyframe(realSkyChart);
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "ceres",
      venue_label: "Ceres Freeport",
      balance_minor: 500_000,
      listings: [
        { id: 42, side: "ask", good: "propellant", good_label: "Reaction Mass", vendor_name: "Occator Depot", available_qty: 200, unit_price_minor: 4000, price_text: "40.00cr", funded: true },
        { id: 44, side: "ask", good: "provisions", good_label: "Voyage Provisions", vendor_name: "Chandlery", available_qty: 50, unit_price_minor: 1000, price_text: "10.00cr", funded: true },
      ],
      ship: {
        hull_id: "#100",
        hull_name: "Drift Kestrel",
        docked: true,
        port: "ceres",
        stowage: {
          cargo_kg: 0,
          cargo_limit_kg: 100_000,
          cargo_l: 0,
          cargo_limit_l: 120_000,
          tank_kg: 10_000,
          tank_limit_kg: 80_000,
          stores_days: 2,
          stores_limit_days: 120,
          items: [],
        },
      },
    });
    app.tacsim.selectedDestination = "stickney";
    app.tacsim.openModal("sailing");

    const deck = render(TacsimSceneDeck, { props: { app, onCmd: () => {} } });
    await vi.dynamicImportSettled();

    // 1. Clear & Undock button warns "Low Fuel — Clear & Undock" with warn-undock class
    const warnUndockBtn = screen.getByRole("button", { name: /Low Fuel — Clear & Undock \(\+ship\/undock stickney\)/i });
    expect(warnUndockBtn.classList.contains("warn-undock")).toBe(true);

    // 2. Inline 1-click Top Up All button sits right inside Sailing Plan preflight strip & paces both atomic buys (B-154)
    const before = socket.sent.length;
    const topUpAllBtn = screen.getByRole("button", { name: /Top Up All \(1630\.00cr\)/i });
    await fireEvent.click(topUpAllBtn);
    await tick();
    let after = socket.sent.slice(before);
    expect(after.some((raw) => raw.includes("+market/buy #42=40 go max=160000"))).toBe(true);
    expect(after.some((raw) => raw.includes("+market/buy #44=3 go max=3000"))).toBe(false);
    app.tacsim.observeSys("Queued.");
    app.tacsim.observeSys("Done.");
    after = socket.sent.slice(before);
    expect(after.some((raw) => raw.includes("+market/buy #44=3 go max=3000"))).toBe(true);

    // 3. Once fueled & stocked, warn-undock clears and label returns to Clear & Undock
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "ceres",
      ship: {
        hull_id: "#100",
        docked: true,
        port: "ceres",
        stowage: {
          cargo_kg: 0,
          cargo_limit_kg: 100_000,
          cargo_l: 0,
          cargo_limit_l: 120_000,
          tank_kg: 55_000,
          tank_limit_kg: 80_000,
          stores_days: 10,
          stores_limit_days: 120,
          items: [],
        },
      },
    });
    await tick();
    const okUndockBtn = screen.getByRole("button", { name: /^Clear & Undock \(\+ship\/undock stickney\)$/i });
    expect(okUndockBtn.classList.contains("warn-undock")).toBe(false);
    expect(screen.queryByRole("button", { name: /Top Up All/i })).toBeNull();
    deck.unmount();
  });

  it("Wave 181: Berth Gallery pre-boarding readiness strip warns on low supplies and confirms ready ETA + cargo payout", async () => {
    let ws: FakeSocket | undefined;
    const app = new GameApp({
      url: "ws://example.test/ws",
      webSocketFactory: (u) => {
        ws = new FakeSocket(u);
        return ws;
      },
      random: () => 1,
    });
    app.client.connect("tok", "7");
    const socket = ws as unknown as FakeSocket;
    socket.readyState = 1;
    socket.onopen?.();
    socket.deliver(
      {
        t: "hello",
        d: {
          proto: 1,
          server: "test",
          features: [],
          panels: [PORT_TRADE_FEED, TACSIM_CONTENT_FEED, "sky.chart", "tacsim.quests"],
        },
      } as OutputEvent,
      0,
    );
    app.tacsim.view3dOpen = true;
    app.tacsim.isAboardShip = false;
    app.tacsim.serverStationRoomEntry = "room.c01_berth_gallery";
    app.tacsim.physicalLocationKey = "room.c01_berth_gallery";
    app.tacsim.ambient.ownHullName = "Drift Kestrel";
    app.tacsim.ambient.ownHullDockedHere = true;

    const realSkyChart = JSON.parse(
      readFileSync(resolve(process.cwd(), "src/lib/fixtures/chart/sky_chart.json"), "utf8"),
    );
    const stickneyRoute = realSkyChart.chart.routes.find(
      (r: { venue?: string; body?: string }) => r.venue === "stickney" || r.body === "phobos",
    );
    if (stickneyRoute?.loaded) {
      stickneyRoute.to = "Stickney Yards";
      stickneyRoute.loaded.burn_t = 50;
      stickneyRoute.loaded.crew_days = 5;
      stickneyRoute.loaded.total_s = 356_451;
    }
    app.chart.applyKeyframe(realSkyChart);
    app.tacsim.selectedDestination = "stickney";
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "ceres",
      venue_label: "Ceres Freeport",
      balance_minor: 500_000,
      listings: [],
      ship: {
        hull_id: "#101",
        hull_name: "Drift Kestrel",
        docked: true,
        port: "ceres",
        stowage: {
          cargo_kg: 0,
          cargo_limit_kg: 100_000,
          cargo_l: 0,
          cargo_limit_l: 120_000,
          tank_kg: 10_000,
          tank_limit_kg: 80_000,
          stores_days: 2,
          stores_limit_days: 120,
          items: [],
        },
      },
    });

    const cmds: string[] = [];
    const deck = render(TacsimSceneDeck, { props: { app, onCmd: (c) => cmds.push(c) } });
    await tick();

    // 1. Low fuel & stores -> amber Berth Check strip with Open Exchange & Board Anyway buttons
    const strip = screen.getByRole("status", { name: "berth pre-boarding readiness" });
    expect(strip.classList.contains("warn")).toBe(true);
    expect(strip.textContent).toContain("Berth Check");
    expect(strip.textContent).toContain("Low fuel 10/50t (+40t)");
    expect(strip.textContent).toContain("Low stores 2/5d (+3d)");

    await fireEvent.click(screen.getByRole("button", { name: /Open Exchange \(Top Up\)/i }));
    await tick();
    expect(app.tacsim.activeModal).toBe("trade");
    app.tacsim.closeModal();
    await tick();

    await fireEvent.click(screen.getByRole("button", { name: /Board Anyway \(\+ship\/board\)/i }));
    expect(cmds).toContain("+ship/board");

    // 2. Refueled + stocked + carrying 30t Metals & 10t Water Ice -> [RUN +SHIP/PLAN] with ETA & Cargo payout
    cmds.length = 0;
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "ceres",
      ship: {
        hull_id: "#101",
        hull_name: "Drift Kestrel",
        docked: true,
        port: "ceres",
        stowage: {
          cargo_kg: 40_000,
          cargo_limit_kg: 100_000,
          cargo_l: 48_000,
          cargo_limit_l: 120_000,
          tank_kg: 55_000,
          tank_limit_kg: 80_000,
          stores_days: 10,
          stores_limit_days: 120,
          items: [
            { good: "metals", label: "Metals", qty: 30 },
            { good: "water_ice", label: "Water Ice", qty: 10 },
          ],
        },
      },
    });
    await tick();

    const readyStrip = screen.getByRole("status", { name: "berth pre-boarding readiness" });
    expect(readyStrip.querySelector('[data-tone="ready"]')).toBeNull();
    expect(readyStrip.classList.contains("ready")).toBe(false);
    expect(readyStrip.textContent).toContain("[RUN +SHIP/PLAN]");
    expect(readyStrip.textContent).toContain("Fuel 55/50t");
    expect(readyStrip.textContent).toContain("Stores 10/5d");
    expect(readyStrip.textContent).toContain("~4h 08m real");
    expect(readyStrip.textContent).toContain("Cargo ~10400cr");

    await fireEvent.click(screen.getByRole("button", { name: /Board Ship \(\+ship\/board\)/i }));
    expect(cmds).toContain("+ship/board");

    // 3. Leaving Berth Gallery hides the strip
    app.tacsim.serverStationRoomEntry = "room.c07_exchange";
    app.tacsim.physicalLocationKey = "room.c07_exchange";
    await tick();
    expect(screen.queryByRole("status", { name: "berth pre-boarding readiness" })).toBeNull();

    deck.unmount();
  });

  it("Wave 185: Docked ship interior quick actions surface cargo payday and low-fuel refuel cues across Airlock, Hold, and Bridge", async () => {
    let ws: FakeSocket | undefined;
    const app = new GameApp({
      url: "ws://example.test/ws",
      webSocketFactory: (u) => {
        ws = new FakeSocket(u);
        return ws;
      },
      random: () => 1,
    });
    app.client.connect("tok", "7");
    const socket = ws as unknown as FakeSocket;
    socket.readyState = 1;
    socket.onopen?.();
    socket.deliver(
      {
        t: "hello",
        d: {
          proto: 1,
          server: "test",
          features: [],
          panels: [PORT_TRADE_FEED, TACSIM_CONTENT_FEED, "sky.chart", "tacsim.quests"],
        },
      } as OutputEvent,
      0,
    );
    app.tacsim.view3dOpen = true;
    app.tacsim.isAboardShip = true;
    app.tacsim.seatedAtBridgeHelm = false;
    app.tacsim.ambient.hullName = "Drift Kestrel";
    app.tacsim.ambient.docked = true;
    app.tacsim.ambient.settledPad = false;
    app.tacsim.ambient.port = "stickney";
    app.tacsim.serverShipCompartment = "airlock";
    app.tacsim.physicalLocationKey = "airlock";

    const realSkyChart = JSON.parse(
      readFileSync(resolve(process.cwd(), "src/lib/fixtures/chart/sky_chart.json"), "utf8"),
    );
    const stickneyRoute = realSkyChart.chart.routes.find(
      (r: { venue?: string; body?: string }) => r.venue === "stickney" || r.body === "phobos",
    );
    if (stickneyRoute?.loaded) {
      stickneyRoute.to = "Stickney Yards";
      stickneyRoute.loaded.burn_t = 50;
      stickneyRoute.loaded.crew_days = 5;
    }
    app.chart.applyKeyframe(realSkyChart);
    app.tacsim.selectedDestination = "stickney";

    // 1. Docked at Stickney carrying 30t Metals + 10t Water Ice -> Airlock & Bridge show emerald Step Ashore — Sell ~10400cr
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "",
      ship: {
        hull_id: "#105",
        hull_name: "Drift Kestrel",
        docked: true,
        port: "stickney",
        stowage: {
          cargo_kg: 40_000,
          cargo_limit_kg: 100_000,
          cargo_l: 48_000,
          cargo_limit_l: 120_000,
          tank_kg: 55_000,
          tank_limit_kg: 80_000,
          stores_days: 10,
          stores_limit_days: 120,
          items: [
            { good: "metals", label: "Metals", qty: 30 },
            { good: "water_ice", label: "Water Ice", qty: 10 },
          ],
        },
      },
    });
    const cmds: string[] = [];
    const deck = render(TacsimSceneDeck, { props: { app, onCmd: (c) => cmds.push(c) } });
    await tick();

    const sellAirlockBtn = screen.getByRole("button", { name: "Step Ashore — Sell ~10400cr" });
    expect(sellAirlockBtn.getAttribute("data-tone")).toBe("ready");
    await fireEvent.click(sellAirlockBtn);
    expect(cmds).toContain("+ship/leave");

    // 2. Docked at Ceres with empty hold & low fuel (10/50t) -> Bridge shows amber Step Ashore (Refuel +40t)
    cmds.length = 0;
    app.tacsim.ambient.port = "ceres";
    app.tacsim.serverShipCompartment = "bridge";
    app.tacsim.physicalLocationKey = "bridge";
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "",
      ship: {
        hull_id: "#105",
        hull_name: "Drift Kestrel",
        docked: true,
        port: "ceres",
        stowage: {
          cargo_kg: 0,
          cargo_limit_kg: 100_000,
          cargo_l: 0,
          cargo_limit_l: 120_000,
          tank_kg: 10_000,
          tank_limit_kg: 80_000,
          stores_days: 10,
          stores_limit_days: 120,
          items: [],
        },
      },
    });
    await tick();

    const refuelBridgeBtn = screen.getByRole("button", { name: "Step Ashore (Refuel +40t)" });
    expect(refuelBridgeBtn.getAttribute("data-tone")).toBe("warn");
    await fireEvent.click(refuelBridgeBtn);
    expect(cmds).toContain("+ship/leave");

    // 3. Once refueled to 55t -> warning disappears and normal Bridge actions remain
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "",
      ship: {
        hull_id: "#105",
        hull_name: "Drift Kestrel",
        docked: true,
        port: "ceres",
        stowage: {
          cargo_kg: 0,
          cargo_limit_kg: 100_000,
          cargo_l: 0,
          cargo_limit_l: 120_000,
          tank_kg: 55_000,
          tank_limit_kg: 80_000,
          stores_days: 10,
          stores_limit_days: 120,
          items: [],
        },
      },
    });
    await tick();
    expect(screen.queryByRole("button", { name: /Step Ashore/i })).toBeNull();

    deck.unmount();
  });

  it("Wave 188: Station & Ship Minimap surfaces live cargo payday, low-fuel Exchange shortcut, and ready corridor cue", async () => {
    let ws: FakeSocket | undefined;
    const app = new GameApp({
      url: "ws://example.test/ws",
      webSocketFactory: (u) => {
        ws = new FakeSocket(u);
        return ws;
      },
      random: () => 1,
    });
    app.client.connect("tok", "7");
    const socket = ws as unknown as FakeSocket;
    socket.readyState = 1;
    socket.onopen?.();
    socket.deliver(
      {
        t: "hello",
        d: {
          proto: 1,
          server: "test",
          features: [],
          panels: [PORT_TRADE_FEED, TACSIM_CONTENT_FEED, "sky.chart", "tacsim.quests"],
        },
      } as OutputEvent,
      0,
    );
    app.tacsim.view3dOpen = true;
    app.tacsim.isAboardShip = false;
    app.tacsim.serverStationRoomEntry = "room.c04_concourse";
    app.tacsim.physicalLocationKey = "room.c04_concourse";

    const realSkyChart = JSON.parse(
      readFileSync(resolve(process.cwd(), "src/lib/fixtures/chart/sky_chart.json"), "utf8"),
    );
    const stickneyRoute = realSkyChart.chart.routes.find(
      (r: { venue?: string; body?: string }) => r.venue === "stickney" || r.body === "phobos",
    );
    if (stickneyRoute?.loaded) {
      stickneyRoute.to = "Stickney Yards";
      stickneyRoute.loaded.burn_t = 50;
      stickneyRoute.loaded.crew_days = 5;
      stickneyRoute.loaded.total_s = 356_451;
    }
    app.chart.applyKeyframe(realSkyChart);
    app.tacsim.selectedDestination = "stickney";

    // 1. Ashore at Ceres with low fuel (10/50t) -> amber Low Fuel +40t → Exchange opens Exchange modal on click
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "ceres",
      ship: {
        hull_id: "#108",
        hull_name: "Drift Kestrel",
        docked: true,
        port: "ceres",
        stowage: {
          cargo_kg: 0,
          cargo_limit_kg: 100_000,
          tank_kg: 10_000,
          tank_limit_kg: 80_000,
          stores_days: 10,
          stores_limit_days: 120,
          items: [],
        },
      },
    });
    const cmds: string[] = [];
    const deck = render(TacsimSceneDeck, { props: { app, onCmd: (c) => cmds.push(c) } });
    await tick();

    const cueLow = screen.getByLabelText("minimap corridor status cue");
    expect(cueLow.classList.contains("warn")).toBe(true);
    expect(cueLow.textContent).toContain("Low Fuel +40t → Exchange");
    await fireEvent.click(cueLow);
    await tick();
    expect(app.tacsim.activeModal).toBe("trade");
    app.tacsim.closeModal();
    await tick();

    // 2. Fueled to 55t -> [RUN +SHIP/PLAN] → Stickney Yards (~4h 08m real) opens Sailing modal on click
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "ceres",
      ship: {
        hull_id: "#108",
        hull_name: "Drift Kestrel",
        docked: true,
        port: "ceres",
        stowage: {
          cargo_kg: 0,
          cargo_limit_kg: 100_000,
          tank_kg: 55_000,
          tank_limit_kg: 80_000,
          stores_days: 10,
          stores_limit_days: 120,
          items: [],
        },
      },
    });
    await tick();
    const cueReady = screen.getByLabelText("minimap corridor status cue");
    expect(cueReady.classList.contains("ready")).toBe(false);
    expect(cueReady.textContent).toContain("[RUN +SHIP/PLAN] → Stickney Yards (~4h 08m real)");
    await fireEvent.click(cueReady);
    await tick();
    expect(app.tacsim.activeModal).toBe("sailing");
    app.tacsim.closeModal();
    await tick();

    // 3. Docked aboard at Stickney carrying 30t Metals + 10t Water Ice -> Sell ~10400cr ashore emits +ship/leave
    app.tacsim.isAboardShip = true;
    app.tacsim.ambient.docked = true;
    app.tacsim.ambient.port = "stickney";
    app.tacsim.serverShipCompartment = "bridge";
    app.tacsim.physicalLocationKey = "bridge";
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "",
      ship: {
        hull_id: "#108",
        hull_name: "Drift Kestrel",
        docked: true,
        port: "stickney",
        stowage: {
          cargo_kg: 40_000,
          cargo_limit_kg: 100_000,
          tank_kg: 55_000,
          tank_limit_kg: 80_000,
          stores_days: 10,
          stores_limit_days: 120,
          items: [
            { good: "metals", label: "Metals", qty: 30 },
            { good: "water_ice", label: "Water Ice", qty: 10 },
          ],
        },
      },
    });
    await tick();
    const cueSell = screen.getByLabelText("minimap corridor status cue");
    expect(cueSell.classList.contains("ready")).toBe(true);
    expect(cueSell.textContent).toContain("Sell ~10400cr ashore");
    await fireEvent.click(cueSell);
    expect(cmds).toContain("+ship/leave");

    deck.unmount();
  });

  it("Wave 189: mined ore destination payouts & Dray-P Vehicle Bay sandbox vitals, ore payout, and pad-return guard", async () => {
    // 1. Canonical Ceres Freeport & Stickney Yards raw ore payout estimation
    const orePayoutCeres = estimateDestinationCargoPayout("ceres", {
      cargoKg: 6000,
      cargoMaxKg: 100000,
      cargoL: 6000,
      cargoMaxL: 120000,
      propellantKg: 40000,
      propellantMaxKg: 80000,
      provisionsCrewDays: 10,
      provisionsMaxCrewDays: 120,
      cargoLines: [
        { good: "tacsim:carbon_ore", label: "Carbon Ore", qty: 4, unit: "t", massKg: 4000 },
        { good: "tacsim:metal_ore", label: "Metal Ore", qty: 2, unit: "t", massKg: 2000 },
      ],
    });
    expect(orePayoutCeres).toEqual({
      destLabel: "Ceres Freeport",
      totalTonnes: 6,
      estGrossMinor: 34000,
      itemSummary: "4t Carbon Ore + 2t Metal Ore",
    });

    const app = new GameApp();
    app.tacsim.isAboardShip = true;
    app.tacsim.ambient.docked = true;
    app.tacsim.ambient.settledPad = false;
    app.tacsim.ambient.port = "ceres";
    app.tacsim.ambient.ownHullName = "Drift Kestrel";
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "ceres",
      ship: {
        hull_id: "#109",
        hull_name: "Drift Kestrel",
        docked: true,
        port: "ceres",
        stowage: {
          cargo_kg: 0,
          cargo_limit_kg: 100_000,
          tank_kg: 0,
          tank_limit_kg: 80_000,
          stores_days: 0,
          stores_limit_days: 120,
          items: [],
        },
      },
    });
    app.tacsim.activeModal = "rig";
    const cmds: string[] = [];
    const modals = render(TacsimSceneDeck, { props: { app, onCmd: (c) => cmds.push(c) } });
    await vi.dynamicImportSettled();

    // 2. Docked sandbox prospector with empty tank/stores -> amber Check Supplies + Step Ashore CTA
    const cardLow = screen.getByLabelText("vehicle bay ship vitals and ore status");
    expect(cardLow.classList.contains("warn")).toBe(true);
    expect(cardLow.textContent).toContain("Check Supplies");
    expect(cardLow.textContent).toContain("Fuel 0/80t · Stores 0d · Hold 0/100t");
    expect(cardLow.textContent).toContain("Step Ashore (+ship/leave)");

    // 3. Settled on a surface pad with fueled ship + 4t Carbon Ore & 2t Metal Ore stowed -> [RUN +SHIP/PLAN] + payout + 1-click Return
    app.tacsim.ambient.settledPad = true;
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "",
      ship: {
        hull_id: "#109",
        hull_name: "Drift Kestrel",
        docked: true,
        port: "commons",
        stowage: {
          cargo_kg: 6_000,
          cargo_limit_kg: 100_000,
          tank_kg: 45_000,
          tank_limit_kg: 80_000,
          stores_days: 12,
          stores_limit_days: 120,
          items: [
            { good: "tacsim:carbon_ore", label: "Carbon Ore", qty: 4 },
            { good: "tacsim:metal_ore", label: "Metal Ore", qty: 2 },
          ],
        },
      },
    });
    await tick();
    const cardPad = screen.getByLabelText("vehicle bay ship vitals and ore status");
    expect(cardPad.classList.contains("ready")).toBe(false);
    expect(cardPad.textContent).toContain("[RUN +SHIP/PLAN]");
    expect(cardPad.textContent).toContain("Fuel 45/80t · Stores 12d · Hold 6/100t");
    expect(cardPad.textContent).toContain("4t Carbon Ore + 2t Metal Ore · Est. ~340cr at Ceres Freeport");
    const retBtn = screen.getByRole("button", { name: /Return → Ceres Freeport/i });
    await fireEvent.click(retBtn);
    expect(cmds).toContain("+ship/plan ceres");

    modals.unmount();
  });

  it("B-474: every screen that names a cargo's payout gives the estimate the bulletin", () => {
    const screens = readdirSync(resolve(process.cwd(), "src/components")).filter((f) => f.endsWith(".svelte"));
    const files = [...screens.map((f) => `src/components/${f}`), "src/lib/game.svelte.ts"];
    const calls = files.flatMap((file) =>
      [...readFileSync(resolve(process.cwd(), file), "utf8").matchAll(/estimateDestinationCargoPayout\(([^)]*)\)/g)].map(
        (call) => `${file}: ${call[1]}`,
      ),
    );
    expect(calls.length).toBeGreaterThan(8);
    expect(calls.filter((call) => !/[bB]ulletins$/.test(call))).toEqual([]);
  });

  it("Wave 190: Command Palette live commercial payday, sky.chart supply guard, corridor sail plan, and active voyage smart actions", () => {
    const app = new GameApp();
    const realSkyChart = JSON.parse(
      readFileSync(resolve(process.cwd(), "src/lib/fixtures/chart/sky_chart.json"), "utf8"),
    );
    const stickneyRoute = realSkyChart.chart.routes.find(
      (r: { venue?: string; body?: string }) => r.venue === "stickney" || r.body === "phobos",
    );
    if (stickneyRoute) {
      stickneyRoute.to = "Stickney Yards";
      if (stickneyRoute.empty) {
        stickneyRoute.empty.burn_t = 45;
        stickneyRoute.empty.crew_days = 5;
        stickneyRoute.empty.total_s = 356_451;
      }
      if (stickneyRoute.loaded) {
        stickneyRoute.loaded.burn_t = 50;
        stickneyRoute.loaded.crew_days = 5;
        stickneyRoute.loaded.total_s = 356_451;
      }
    }
    app.chart.applyKeyframe(realSkyChart);
    app.tacsim.selectedDestination = "stickney";
    app.tacsim.isAboardShip = false;
    app.tacsim.ambient.docked = true;
    app.tacsim.ambient.settledPad = false;
    app.tacsim.ambient.port = "ceres";

    // 1. Ashore at Ceres with low fuel (10/45t empty burn) -> Top Up Supplies (+35t fuel) at Exchange opens Trade modal on pick
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "ceres",
      ship: {
        hull_id: "#110",
        hull_name: "Drift Kestrel",
        docked: true,
        port: "ceres",
        stowage: {
          cargo_kg: 0,
          cargo_limit_kg: 100_000,
          tank_kg: 10_000,
          tank_limit_kg: 80_000,
          stores_days: 10,
          stores_limit_days: 120,
          items: [],
        },
      },
    });
    app.paletteQuery("/top");
    const resupplyIdx = app.paletteEntries.findIndex((e) => e.questAction?.key === "corridor.resupply_exchange");
    expect(resupplyIdx).toBeGreaterThanOrEqual(0);
    expect(app.paletteEntries[resupplyIdx]?.label).toContain("Top Up Supplies (+35t fuel) at Exchange");
    expect(app.paletteEntries[resupplyIdx]?.detail).toContain("~4h 08m real");
    app.paletteSelected = resupplyIdx;
    app.palettePick(true);
    expect(app.tacsim.activeModal).toBe("trade");
    app.tacsim.closeModal();

    // 2. Fueled (55/50t) carrying 30t Metals + 10t Water Ice -> Sail → Stickney Yards (~4h 08m real) with Cargo ~10400cr
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "ceres",
      ship: {
        hull_id: "#110",
        hull_name: "Drift Kestrel",
        docked: true,
        port: "ceres",
        stowage: {
          cargo_kg: 40_000,
          cargo_limit_kg: 100_000,
          tank_kg: 55_000,
          tank_limit_kg: 80_000,
          stores_days: 10,
          stores_limit_days: 120,
          items: [
            { good: "metals", label: "Metals", qty: 30 },
            { good: "water_ice", label: "Water Ice", qty: 10 },
          ],
        },
      },
    });
    app.paletteQuery("/sail");
    const sailEntry = app.paletteEntries.find((e) => e.questAction?.key === "corridor.sail.stickney");
    expect(sailEntry).toBeDefined();
    expect(sailEntry?.label).toContain("Sail → Stickney Yards (~4h 08m real)");
    expect(sailEntry?.questTone).not.toBe("ready");
    expect(sailEntry?.detail).toContain("Empty hull: Fuel");
    expect(sailEntry?.detail).toContain("Cargo ~10400cr (30t Metals + 10t Water Ice)");
    expect(sailEntry?.insert).toBe("+ship/plan stickney");

    // 3. Docked aboard at Stickney Yards carrying 30t Metals + 10t Water Ice -> Step Ashore — Sell ~10400cr
    app.tacsim.isAboardShip = true;
    app.tacsim.ambient.port = "stickney";
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "",
      ship: {
        hull_id: "#110",
        hull_name: "Drift Kestrel",
        docked: true,
        port: "stickney",
        stowage: {
          cargo_kg: 40_000,
          cargo_limit_kg: 100_000,
          tank_kg: 55_000,
          tank_limit_kg: 80_000,
          stores_days: 10,
          stores_limit_days: 120,
          items: [
            { good: "metals", label: "Metals", qty: 30 },
            { good: "water_ice", label: "Water Ice", qty: 10 },
          ],
        },
      },
    });
    app.paletteQuery("/sell");
    const sellAshore = app.paletteEntries.find((e) => e.questAction?.key === "corridor.sell_ashore");
    expect(sellAshore).toBeDefined();
    expect(sellAshore?.label).toContain("Step Ashore — Sell ~10400cr");
    expect(sellAshore?.insert).toBe("+ship/leave");

    // 4. Under Way -> Voyage → Stickney Yards with hauling payout
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "",
      ship: {
        hull_id: "#110",
        hull_name: "Drift Kestrel",
        docked: false,
        voyage: {
          status: "under_way",
          origin: "Ceres Freeport",
          destination: "Stickney Yards",
          leg: 1,
          legs: 1,
          eta_ic_days: "4.1",
          eta_real_s: 14852,
          progress_permille: 350,
          summary: "Under way",
        },
        stowage: {
          cargo_kg: 40_000,
          cargo_limit_kg: 100_000,
          tank_kg: 40_000,
          tank_limit_kg: 80_000,
          stores_days: 9,
          stores_limit_days: 120,
          items: [
            { good: "metals", label: "Metals", qty: 30 },
            { good: "water_ice", label: "Water Ice", qty: 10 },
          ],
        },
      },
    });
    app.paletteQuery("/voyage");
    const voyEntry = app.paletteEntries.find((e) => e.questAction?.key === "corridor.voyage");
    expect(voyEntry).toBeDefined();
    expect(voyEntry?.label).toContain("Voyage → Stickney Yards (35%");
    expect(voyEntry?.detail).toContain("Hauling 30t Metals + 10t Water Ice (~10400cr)");
    expect(voyEntry?.insert).toBe("+ship/orders");
  });

  it("Wave 191: Unified WoW-style context-swapping bottom numbered action bar across Station Walk, Ship Deck, Space Helm, and Surface Rig", async () => {
    const app = new GameApp();
    app.tacsim.observePortTrade({ enabled: true, venue: "ceres" });
    app.tacsim.ambient.atlasPack = "neighborhood.ceres_freeport";
    app.tacsim.ambient.port = "ceres";
    app.tacsim.view3dOpen = true;
    app.tacsim.isAboardShip = false;
    app.tacsim.serverStationRoomEntry = "room.c04_concourse";
    app.tacsim.physicalLocationKey = "room.c04_concourse";
    const cmds: string[] = [];
    const deck = render(TacsimSceneDeck, { props: { app, onCmd: (c) => cmds.push(c) } });
    await tick();

    // 1. Station Walk stance badge + numbered slots [1]..[N]
    const walkBar = screen.getByRole("toolbar", { name: "unified context action bar" });
    expect(walkBar.getAttribute("data-context")).toBe("station-walk");
    expect(walkBar.textContent).toContain("Station Walk");
    const firstWalkSlot = walkBar.querySelector('button[data-slot="1"]') as HTMLButtonElement;
    expect(firstWalkSlot).toBeTruthy();

    // 2. Boarding ship swaps stance badge seamlessly to Ship Deck
    app.tacsim.isAboardShip = true;
    app.tacsim.serverShipCompartment = "bridge";
    app.tacsim.physicalLocationKey = "bridge";
    app.tacsim.ambient.docked = true;
    app.tacsim.ambient.port = "ceres";
    await tick();
    expect(walkBar.getAttribute("data-context")).toBe("ship-deck");
    expect(walkBar.textContent).toContain("Ship Deck");

    // 3. Seating at Bridge Helm swaps stance badge seamlessly to Space Helm + pressing digit '1' triggers slot 1
    app.tacsim.sitAtBridgeHelm();
    app.tacsim.selectedDestination = "stickney";
    await tick();
    expect(walkBar.getAttribute("data-context")).toBe("space-helm");
    expect(walkBar.textContent).toContain("Space Helm");
    const helmSlot1 = walkBar.querySelector('button[data-slot="1"]') as HTMLButtonElement;
    expect(helmSlot1.textContent).toContain("Plan Stickney Yards");
    window.dispatchEvent(new KeyboardEvent("keydown", { key: "1", bubbles: true }));
    await tick();
    expect(cmds).toContain("+ship/plan stickney");
    deck.unmount();

    // 4. Quarry screen displays matching Surface Rig bottom action bar (`[1]`–`[8]`)
    const quarry = render(QuarryScreen, { props: { app } });
    await tick();
    const rigBar = screen.getByRole("toolbar", { name: "surface rig action bar" });
    expect(rigBar.getAttribute("data-context")).toBe("surface-rig");
    expect(rigBar.textContent).toContain("Surface Rig");
    expect(rigBar.querySelectorAll("button[data-slot]").length).toBe(8);
    quarry.unmount();
  });

  it("Wave 193: Fluid 2-segment articulated Web 3D suit rig drives knee flexion, phase-lagged elbows, pelvic counter-twist, turn banking, and shortest-arc turning", () => {
    const rig = createArticulatedSuitRig(0x365a82, 0x33ddff);
    expect(rig.hips).toBeTruthy();
    expect(rig.torso).toBeTruthy();
    expect(rig.head).toBeTruthy();
    expect(rig.leftKnee).toBeTruthy();
    expect(rig.rightKnee).toBeTruthy();
    expect(rig.leftElbow).toBeTruthy();
    expect(rig.rightElbow).toBeTruthy();

    // 1. Shortest-arc yaw interpolation never snaps the long way around +/-PI
    const wrapped = lerpAngleShortestRad(Math.PI - 0.1, -Math.PI + 0.1, 0.5);
    expect(Math.abs(wrapped)).toBeGreaterThan(Math.PI - 0.12);

    // 2. Active stride + turn + acceleration drives knees, elbows, opposing torso twist, turn bank, and head stabilization
    let maxKnee = 0;
    let maxElbow = 0;
    let minHipY = Infinity;
    let maxHipY = -Infinity;
    for (let i = 0; i < 16; i++) {
      applyFluidLocomotionPose(rig, {
        walkPhase: (i / 16) * Math.PI * 2,
        idlePhase: i * 0.15,
        locoBlend: 1,
        sprintBlend: 0.4,
        turnRateRadPerSec: 2.2,
        forwardAccelMps2: 7.5,
      });
      maxKnee = Math.max(maxKnee, rig.leftKnee.rotation.x, rig.rightKnee.rotation.x);
      maxElbow = Math.max(maxElbow, Math.abs(rig.leftElbow.rotation.x), Math.abs(rig.rightElbow.rotation.x));
      minHipY = Math.min(minHipY, rig.hips.position.y);
      maxHipY = Math.max(maxHipY, rig.hips.position.y);
    }
    expect(maxKnee).toBeGreaterThan(0.5);
    expect(maxElbow).toBeGreaterThan(0.45);
    expect(maxHipY - minHipY).toBeGreaterThan(0.02);

    // Peak phase check: torso yaw opposes pelvis yaw & turn banking rolls smoothly into turn
    applyFluidLocomotionPose(rig, {
      walkPhase: Math.PI * 0.5,
      idlePhase: 0,
      locoBlend: 1,
      sprintBlend: 0,
      turnRateRadPerSec: 2.0,
      forwardAccelMps2: 6.0,
    });
    expect(rig.hips.rotation.y).toBeGreaterThan(0.05);
    expect(rig.torso.rotation.y).toBeCloseTo(-rig.hips.rotation.y * 1.25, 4);
    expect(rig.torso.rotation.z).toBeLessThan(-0.02);

    // 3. Standing idle gently breathes without leg swing
    applyFluidLocomotionPose(rig, {
      walkPhase: 0,
      idlePhase: Math.PI * 0.5,
      locoBlend: 0,
      sprintBlend: 0,
      turnRateRadPerSec: 0,
      forwardAccelMps2: 0,
    });
    expect(rig.leftLeg.rotation.x).toBeCloseTo(0, 5);
    expect(rig.hips.position.y).toBeGreaterThan(rig.hipsRestY);
  });

  it("Wave 194: ContextActionBar displays live 5-stance focus telemetry, pulses on stance swap, and flashes pressed [1]-[8] slots", async () => {
    const app = new GameApp();
    app.tacsim.observePortTrade({ enabled: true, venue: "ceres" });
    app.tacsim.ambient.atlasPack = "neighborhood.ceres_freeport";
    app.tacsim.ambient.port = "ceres";
    app.tacsim.view3dOpen = true;
    app.tacsim.isAboardShip = false;
    app.tacsim.serverStationRoomEntry = "room.c04_concourse";
    app.tacsim.physicalLocationKey = "room.c04_concourse";
    app.tacsim.focusedPrompt = { title: "Maren Vance", subtitle: "[E] Talk" };
    const cmds: string[] = [];
    const deck = render(TacsimSceneDeck, { props: { app, onCmd: (c) => cmds.push(c) } });
    await tick();

    // 1. Station Walk focus pill surfaces focused NPC prompt cleanly
    const bar = screen.getByRole("toolbar", { name: "unified context action bar" });
    const focusPill = bar.querySelector("[data-focus-pill]") as HTMLElement;
    expect(focusPill).toBeTruthy();
    expect(focusPill.textContent).toContain("Focus: Maren Vance [E]");
    expect(bar.getAttribute("data-stance-flash")).toBe("false");

    // 2. Swapping stance to Ship Deck triggers stance-flash pulse and updates focus pill with hull/dock status
    app.tacsim.isAboardShip = true;
    app.tacsim.ambient.hullName = "Drift Kestrel";
    app.tacsim.ambient.docked = true;
    app.tacsim.serverShipCompartment = "bridge";
    app.tacsim.physicalLocationKey = "bridge";
    await tick();
    expect(bar.getAttribute("data-context")).toBe("ship-deck");
    expect(bar.getAttribute("data-stance-flash")).toBe("true");
    expect(focusPill.textContent).toContain("Drift Kestrel · Docked CERES");

    // 3. Seating at Space Helm swaps focus pill to route status and pressing '1' flashes slot [1]
    app.tacsim.sitAtBridgeHelm();
    app.tacsim.selectedDestination = "stickney";
    await tick();
    expect(bar.getAttribute("data-context")).toBe("space-helm");
    expect(focusPill.textContent).toContain("Route → Stickney Yards");
    window.dispatchEvent(new KeyboardEvent("keydown", { key: "1", bubbles: true }));
    await tick();
    const slot1 = bar.querySelector('button[data-slot="1"]') as HTMLButtonElement;
    expect(slot1.getAttribute("data-pressed")).toBe("true");
    expect(cmds).toContain("+ship/plan stickney");
    deck.unmount();

    // 4. Quarry Surface Rig renders matching focus telemetry pill
    const quarry = render(QuarryScreen, { props: { app } });
    await tick();
    const rigBar = screen.getByRole("toolbar", { name: "surface rig action bar" });
    const rigFocus = rigBar.querySelector("[data-focus-pill]") as HTMLElement;
    expect(rigFocus).toBeTruthy();
    expect(rigFocus.textContent).toContain("Rig #");
    quarry.unmount();
  });

  it("Wave 198: infers expressive avatar emotes from chat/pose/terminal commands and articulates Wave, Salute, Talk, and active Seated Helm posture", () => {
    expect(inferAvatarEmoteFromCommand("say Hello everyone")).toBe("wave");
    expect(inferAvatarEmoteFromCommand('"Course laid in for Stickney.')).toBe("talk");
    expect(inferAvatarEmoteFromCommand("pose salutes smartly.")).toBe("salute");
    expect(inferAvatarEmoteFromCommand(":waves across the deck.")).toBe("wave");
    expect(inferAvatarEmoteFromCommand("+ship/plan stickney")).toBe("interact");
    expect(inferAvatarEmoteFromCommand("look")).toBe("none");

    const rig = createArticulatedSuitRig(0x38bdf8, 0x7dd3fc);

    // Wave raises right arm overhead
    applyFluidLocomotionPose(rig, {
      walkPhase: 0,
      idlePhase: 0.5,
      locoBlend: 0,
      sprintBlend: 0,
      turnRateRadPerSec: 0,
      forwardAccelMps2: 0,
      emote: "wave",
      emoteBlend: 1,
      emotePhase: 0.2,
    });
    expect(rig.rightArm.rotation.x).toBeLessThan(-1.5);
    expect(rig.head.rotation.z).toBeGreaterThan(0.05);

    // Salute sharply flexes right elbow toward temple
    applyFluidLocomotionPose(rig, {
      walkPhase: 0,
      idlePhase: 0.5,
      locoBlend: 0,
      sprintBlend: 0,
      turnRateRadPerSec: 0,
      forwardAccelMps2: 0,
      emote: "salute",
      emoteBlend: 1,
      emotePhase: 0.5,
    });
    expect(rig.rightElbow.rotation.x).toBeLessThan(-1.4);

    // Active seated helm lowers hips, bends legs/knees, and sweeps head across instruments
    applyFluidLocomotionPose(rig, {
      walkPhase: 0,
      idlePhase: 0.2,
      locoBlend: 0,
      sprintBlend: 0,
      turnRateRadPerSec: 0,
      forwardAccelMps2: 0,
      seated: true,
      seatedConsolePhase: 1.5,
    });
    expect(rig.hips.position.y).toBeCloseTo(rig.hipsRestY - 0.28, 3);
    expect(rig.leftLeg.rotation.x).toBeLessThan(-1.2);
    expect(rig.leftKnee.rotation.x).toBeGreaterThan(1.2);
    expect(Math.abs(rig.head.rotation.y)).toBeGreaterThan(0.05);
  });

  it("Wave 199: spawns 3D Hold Manifest, Crew Log, and Engineering Sim consoles and routes ship terminal & Bridge-to-Engineering shortcuts", () => {
    let sock!: FakeSocket;
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => {
        sock = new FakeSocket(u);
        return sock;
      },
      random: () => 1,
    });
    app.client.connect("tok", "7");
    sock.readyState = 1;
    sock.onopen?.();
    const sent: string[] = [];
    const origSend = app.client.sendLine.bind(app.client);
    vi.spyOn(app.client, "sendLine").mockImplementation((cmd: string) => {
      sent.push(cmd);
      return origSend(cmd);
    });

    // 1. Contextual quick actions across hold, crew, and bridge compartments
    const holdActs = contextualQuickActions("hold", true, false, "ceres");
    expect(holdActs.some((a) => a.action === "ui:open_ship_hold")).toBe(true);
    expect(holdActs.some((a) => a.action === "ui:goto_engineering")).toBe(true);

    const crewActs = contextualQuickActions("crew", true, false, "ceres");
    expect(crewActs.some((a) => a.action === "ui:open_ship_log")).toBe(true);
    expect(crewActs.some((a) => a.action === "ui:goto_engineering")).toBe(true);

    const bridgeActs = contextualQuickActions("bridge", true, false, "ceres");
    expect(bridgeActs.some((a) => a.action === "ui:goto_engineering")).toBe(true);

    // 2. Live Hold Manifest and Crew Log modals hydrate stowage & async tournament PBs
    app.tacsim.trade = {
      ...app.tacsim.trade,
      hullName: "Phoenix",
      hullDocked: false,
      stowage: {
        cargoKg: 42000,
        cargoMaxKg: 100000,
        cargoL: 35000,
        cargoMaxL: 120000,
        propellantKg: 58000,
        propellantMaxKg: 80000,
        provisionsCrewDays: 45,
        provisionsMaxCrewDays: 120,
        cargoLines: [
          { good: "metal_concentrate", label: "Metal Concentrate", qty: 42, unit: "t", massKg: 42000 },
        ],
      },
      voyage: {
        status: "under_way",
        origin: "Ceres",
        destination: "Stickney Yards",
        leg: 1,
        legs: 1,
        etaIcDays: "2.4d",
        etaUtc: "18:00 UTC",
        etaRealSeconds: 3600,
        progressPermille: 420,
        summary: "Under way to Stickney Yards",
      },
      simulator: {
        isShipSim: true,
        rigName: "Dray Engineering Twin-Pod",
        hullName: "Phoenix",
        maxPods: 2,
        maxAiPerSide: 4,
        relayDelayS: 222,
        relaySummary: "222s relay",
        activeDrill: null,
        matchState: "idle",
        aiFill: 0,
        myTeam: "",
        myUnit: "",
        slots: [],
        tournaments: [
          {
            id: "gunnery",
            title: "Belt Gunnery Qualification",
            summary: "Target range",
            mode: "skirmish",
            playerUnit: "tacsim.unit.line_tank",
            enemyCount: 2,
            targetS: 180,
            myBestScore: 10400,
            myBestRank: 1,
            leaderboard: [],
          },
        ],
      },
    };
    app.tacsim.executeUiOrMushAction("ui:open_ship_hold");
    expect(app.tacsim.activeModal).toBe("detail");
    expect(app.tacsim.detailModal?.title).toContain("Cargo Hold Manifest");
    expect(app.tacsim.detailModal?.body).toContain("Metal Concentrate");
    expect(sent).toContain("+ship/hold");

    app.tacsim.executeUiOrMushAction("ui:open_ship_log");
    expect(app.tacsim.activeModal).toBe("detail");
    expect(app.tacsim.detailModal?.title).toContain("Crew Quarters");
    expect(app.tacsim.detailModal?.body).toContain("Belt Gunnery Qualification");
    expect(app.tacsim.detailModal?.body).toContain("Rank #1 (10400 pts)");
    expect(sent).toContain("+ship/orders");

    // 3. Bridge-to-Engineering transit shortcut stands from helm & steps aft toward Engineering
    app.tacsim.isAboardShip = true;
    app.tacsim.serverShipCompartment = "bridge";
    app.tacsim.physicalLocationKey = "bridge";
    app.tacsim.seatedAtBridgeHelm = true;
    sent.length = 0;
    app.tacsim.executeUiOrMushAction("ui:goto_engineering");
    expect(app.tacsim.seatedAtBridgeHelm).toBe(false);
    expect(sent.length).toBe(1);

    // 4. 3D Ship Interior spawns Hold Manifest, Crew Log, and Engineering Sim Bay interactables
    const canvas = document.createElement("canvas");
    const stage = new TacsimStage3D(canvas, {
      onSendCommand: vi.fn(),
      onInteractableTriggered: vi.fn(),
      onFocusedPromptChanged: vi.fn(),
      onPhysicalLocationChanged: vi.fn(),
      isUiBlockingInput: () => false,
    });
    try {
      stage.syncWorldState({
        stationPack: app.tacsim.stationPack,
        shipTemplate: app.tacsim.shipTemplate,
        isAboardShip: true,
        serverStationRoomEntry: null,
        serverShipCompartment: "hold",
        ambient: app.tacsim.ambient,
        visibleActors: [],
        actorSpeech: {},
        actorComposing: {},
        roomMarkers: [],
        stowageCargoKg: 42000,
        holotankData: null,
        roomRevision: 1,
      });
      const ids = stage.getShipInteractablesForTest().map((w) => w.id);
      expect(ids).toContain("ship:hold_manifest");
      expect(ids).toContain("ship:crew_log");
      expect(ids).toContain("ship:sim_bay");
    } finally {
      stage.dispose();
    }
  });

  it("Wave 201: renders Bridge Holo-Tank concentric rings, Flip-Burn Midpoint marker, and cycles 3D Holo Zoom close-up", () => {
    const ceres = parseNeighborhoodPack(
      readRepoContent("atlas/neighborhood.ceres_freeport.json"),
      "neighborhood.ceres_freeport",
    );
    const dray = parseShipUnitJson(readRepoContent("units/dray.json"), "tacsim.unit.dray");
    const canvas = document.createElement("canvas");
    const stage = new TacsimStage3D(canvas, {
      onSendCommand: vi.fn(),
      onInteractableTriggered: vi.fn(),
      onFocusedPromptChanged: vi.fn(),
      onPhysicalLocationChanged: vi.fn(),
      isUiBlockingInput: () => false,
    });
    try {
      stage.syncWorldState({
        stationPack: ceres,
        shipTemplate: dray,
        isAboardShip: true,
        serverStationRoomEntry: null,
        serverShipCompartment: "bridge",
        ambient: decodeTacsimRoomAmbient(null),
        visibleActors: [],
        actorSpeech: {},
        actorComposing: {},
        roomMarkers: [],
        stowageCargoKg: 50000,
        holotankData: null,
        voyageTransit: { origin: "Ceres", destination: "Stickney Yards", progress01: 0.28 },
        roomRevision: 1,
      });

      expect(stage.getHolotankRangeRingCountForTest()).toBe(3);

      const intern = stage as unknown as {
        holotankContactsGroup: { children: Array<{ userData: Record<string, unknown> }> } | null;
      };
      const kinds = (intern.holotankContactsGroup?.children ?? []).map((c) => c.userData["holoKind"]);
      expect(kinds).toContain("transit_origin");
      expect(kinds).toContain("transit_dest");
      expect(kinds).toContain("transit_flip");
      expect(kinds).toContain("transit_self");

      stage.setBridgeHoloZoomLevel(1);
      expect(stage.getBridgeHoloZoomLevel()).toBe(1);
      const midZoomDist = stage.getCameraDistanceToHolotankForTest() ?? 99;
      expect(midZoomDist).toBeCloseTo(1.95, 1);

      stage.setBridgeHoloZoomLevel(2);
      expect(stage.getBridgeHoloZoomLevel()).toBe(2);
      const closeZoomDist = stage.getCameraDistanceToHolotankForTest() ?? 99;
      expect(closeZoomDist).toBeLessThan(midZoomDist);
      expect(closeZoomDist).toBeCloseTo(1.12, 1);

      stage.setBridgeHoloZoomLevel(0);
      expect(stage.getBridgeHoloZoomLevel()).toBe(0);
      const restoredDist = stage.getCameraDistanceToHolotankForTest() ?? 0;
      expect(restoredDist).toBeGreaterThan(midZoomDist + 1.0);
    } finally {
      stage.dispose();
    }
  });

  it("Wave 202: drives stair-climb/descent rig posture and synthesizes deck/metal footstep PCM waveforms", () => {
    const rig = createArticulatedSuitRig(0x38bdf8, 0x7dd3fc);

    // 1. Flat walk baseline vs stair climb high-knee flexion & forward torso pitch
    applyFluidLocomotionPose(rig, {
      walkPhase: 0.25,
      idlePhase: 0,
      locoBlend: 1,
      sprintBlend: 0,
      turnRateRadPerSec: 0,
      forwardAccelMps2: 0,
      stairGradeBlend: 0,
    });
    const flatKnee = rig.leftKnee.rotation.x;
    const flatTorsoPitch = rig.torso.rotation.x;

    applyFluidLocomotionPose(rig, {
      walkPhase: 0.25,
      idlePhase: 0,
      locoBlend: 1,
      sprintBlend: 0,
      turnRateRadPerSec: 0,
      forwardAccelMps2: 0,
      stairGradeBlend: 1,
    });
    expect(rig.leftKnee.rotation.x).toBeGreaterThan(flatKnee + 0.35);
    expect(rig.torso.rotation.x).toBeGreaterThan(flatTorsoPitch + 0.14);

    // 2. Stair descent leans torso slightly back relative to flat walk
    applyFluidLocomotionPose(rig, {
      walkPhase: 0.25,
      idlePhase: 0,
      locoBlend: 1,
      sprintBlend: 0,
      turnRateRadPerSec: 0,
      forwardAccelMps2: 0,
      stairGradeBlend: -1,
    });
    expect(rig.torso.rotation.x).toBeLessThan(flatTorsoPitch - 0.08);

    // 3. Procedural deck & metallic footstep waveforms stay bounded in [-1, 1] with non-zero energy
    const deckSamples = computeProceduralWaveformSamples("footstep_deck", 22_050);
    const metalSamples = computeProceduralWaveformSamples("footstep_metal", 22_050);
    expect(deckSamples.length).toBeGreaterThan(500);
    expect(metalSamples.length).toBeGreaterThan(500);
    let deckPeak = 0;
    let metalPeak = 0;
    for (const s of deckSamples) {
      expect(Math.abs(s)).toBeLessThanOrEqual(1);
      deckPeak = Math.max(deckPeak, Math.abs(s));
    }
    for (const s of metalSamples) {
      expect(Math.abs(s)).toBeLessThanOrEqual(1);
      metalPeak = Math.max(metalPeak, Math.abs(s));
    }
    expect(deckPeak).toBeGreaterThan(0.15);
    expect(metalPeak).toBeGreaterThan(0.15);
  });

  it("Wave 203: ContextActionBar renders slot readiness badges and cooldown sweep fills cleanly", () => {
    const fired: string[] = [];
    const { container, unmount } = render(ContextActionBar, {
      props: {
        context: "Ground Combat",
        focusSummary: "Lock: R1 · 480m · 84%",
        focusTone: "danger",
        slots: [
          {
            id: "combat.fire",
            label: "Fire Main",
            tone: "danger",
            badge: "4s",
            cooldownFrac: 0.4,
            onTrigger: () => fired.push("fire"),
          },
          {
            id: "combat.lock",
            label: "Lock Nearest",
            tone: "quest",
            badge: "84%",
            cooldownFrac: 0,
            onTrigger: () => fired.push("lock"),
          },
        ],
      },
    });
    try {
      const badges = Array.from(container.querySelectorAll("[data-slot-badge]")).map((el) =>
        el.textContent?.trim(),
      );
      expect(badges).toEqual(["4s", "84%"]);
      const sweeps = container.querySelectorAll("[data-slot-cooldown]");
      expect(sweeps.length).toBe(1);
      expect((sweeps[0] as HTMLElement).style.transform).toContain("scaleX(0.4)");
    } finally {
      unmount();
    }
  });

  it("Wave 206: applyFluidLocomotionPose drives living idle fidgets, landing knee recoil, and vertical attention head-pitch", () => {
    const rig = createArticulatedSuitRig(0x3b6380, 0x38bdf8);

    // 1. Baseline standing idle includes subtle contrapposto right-knee relaxation
    applyFluidLocomotionPose(rig, {
      walkPhase: 0,
      idlePhase: 0,
      locoBlend: 0,
      sprintBlend: 0,
      turnRateRadPerSec: 0,
      forwardAccelMps2: 0,
    });
    const baseHipsY = rig.hips.position.y;
    const baseLeftArmX = rig.leftArm.rotation.x;
    const baseLeftKneeX = rig.leftKnee.rotation.x;
    expect(rig.rightKnee.rotation.x).toBeGreaterThan(baseLeftKneeX + 0.03);

    // 2. Wrist comm-slate idle fidget lifts left arm/elbow and tilts head downward toward wrist
    applyFluidLocomotionPose(rig, {
      walkPhase: 0,
      idlePhase: 0,
      locoBlend: 0,
      sprintBlend: 0,
      turnRateRadPerSec: 0,
      forwardAccelMps2: 0,
      idleFidget: "wrist_slate",
      idleFidgetBlend: 1,
      idleFidgetPhase: 1.0,
    });
    expect(rig.leftArm.rotation.x).toBeLessThan(baseLeftArmX - 0.5);
    expect(rig.leftElbow.rotation.x).toBeLessThan(-1.0);
    expect(rig.head.rotation.x).toBeGreaterThan(0.18);

    // 3. Landing / sprint-brake recoil compresses both knees and dips pelvis smoothly
    applyFluidLocomotionPose(rig, {
      walkPhase: 0,
      idlePhase: 0,
      locoBlend: 0,
      sprintBlend: 0,
      turnRateRadPerSec: 0,
      forwardAccelMps2: 0,
      landingRecoilBlend: 0.9,
      headLookPitchRad: 0.16,
    });
    expect(rig.hips.position.y).toBeLessThan(baseHipsY - 0.05);
    expect(rig.leftKnee.rotation.x).toBeGreaterThan(baseLeftKneeX + 0.30);
    expect(rig.head.rotation.x).toBeGreaterThan(0.10);
  });

  it("Wave 207: TacsimSceneDeck Engineering action bar shows sim career badge and swaps slot 2 to recommended drill", async () => {
    let ws: FakeSocket | null = null;
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (url) => (ws = new FakeSocket(url)),
      random: () => 1,
    });
    app.client.connect("tok", "7");
    const sock = ws as unknown as FakeSocket;
    sock.readyState = 1;
    sock.onopen?.();
    sock.deliver(
      {
        t: "hello",
        d: {
          proto: 1,
          server: "test",
          features: [],
          panels: [PORT_TRADE_FEED, TACSIM_CONTENT_FEED],
        },
      } as OutputEvent,
      0,
    );
    sock.deliver(
      {
        t: "room",
        d: {
          id: "r_eng",
          name: "Phoenix — Engineering",
          zone: null,
          desc: [],
          exits: [{ name: "passage", aliases: [] }],
          contents: [],
          ambient: {
            tacsim: {
              mode: "interior",
              room: "engineering",
              hull_name: "Phoenix",
              has_ship_sim: true,
              relay_delay_s: 222,
            },
          },
        },
      } as OutputEvent,
      1,
    );
    sock.deliver(
      {
        t: "panel",
        d: {
          feed: PORT_TRADE_FEED,
          kind: "keyframe",
          data: {
            listings: [],
            simulator: {
              is_ship_sim: true,
              rig_name: "Stickney Commercial Defense Rig",
              hull_name: "Phoenix",
              max_pods: 2,
              max_ai_per_side: 3,
              relay_delay_s: 222,
              match_state: "idle",
              slots: [],
              tournaments: [
                {
                  id: "gunnery",
                  title: "Belt Gunnery Qualification",
                  target_s: 180,
                  my_best_score: 10900,
                  my_best_rank: 1,
                  my_best_medal: "Ace",
                  leaderboard: [],
                },
                {
                  id: "gauntlet",
                  title: "Scout Screen Skirmish",
                  target_s: 180,
                  my_best_score: 8200,
                  my_best_rank: 3,
                  my_best_medal: "Silver",
                  leaderboard: [],
                },
              ],
            },
          },
        },
      } as OutputEvent,
      2,
    );

    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();
    try {
      const simBayBtn = screen.getByRole("button", { name: /Combat Sim Bay/i });
      expect(simBayBtn.textContent).toContain("2/2");

      const recBtn = screen.getByRole("button", { name: /Chase Gold: Scout Screen Skirmish/i });
      expect(recBtn.textContent).toContain("Gold");
      await fireEvent.click(recBtn);
      expect(onCmd).toHaveBeenCalledWith("SIM DRILL gauntlet");
    } finally {
      deck.unmount();
    }
  });

  it("Wave 208: TacsimMinimap ship deckplan renders hatch connectors, stair chevrons, and Engineering Sim Bay beacon", async () => {
    const TacsimMinimap = (await import("../../components/TacsimMinimap.svelte")).default;
    const shipTemplate = parseShipUnitJson(readRepoContent("units/dray.json"), "tacsim.unit.dray");
    const stationPack = parseNeighborhoodPack(readRepoContent("atlas/neighborhood.ceres_freeport.json"));
    const onCmd = vi.fn();
    const { container, unmount } = render(TacsimMinimap, {
      props: {
        stationPack,
        shipTemplate,
        isAboardShip: true,
        activeRoomEntry: null,
        activeShipCompartment: "passage",
        onCmd,
      },
    });
    try {
      const hatches = container.querySelectorAll("[data-ship-hatch]");
      expect(hatches.length).toBeGreaterThanOrEqual(4);
      const simBeacon = container.querySelector("[data-sim-beacon='true']");
      expect(simBeacon).not.toBeNull();
      expect(container.textContent).toContain("▲");
      expect(container.textContent).toContain("▼");
    } finally {
      unmount();
    }
  });

  it("Wave 209: unified forward/reverse target cycling wraps cleanly across orbital ships and ground hostiles", async () => {
    const {
      extractOrbitalTargets,
      pickNextOrbitalTarget,
    } = await import("./space-fire");
    const {
      getLockedHostileIndex,
      listLiveHostileContacts,
      pickNextHostileDesignator,
    } = await import("../cockpit");

    const holotank = {
      range_km: 500,
      rocks: [{ id: "rock_beta", spectral: "metallic" }],
      contacts: [
        { id: "self_hull", you: true, kind: "ship" },
        { id: "torp_1", kind: "torpedo", torpedo: true },
        { id: "pirate_01", kind: "ship", relation: "hostile", name: "Raider One" },
        { id: "escort_02", kind: "ship", relation: "neutral", name: "Freighter Two" },
      ],
    };

    const orbitalTargets = extractOrbitalTargets(holotank);
    expect(orbitalTargets.map((t) => t.id)).toEqual(["pirate_01", "escort_02"]);

    expect(pickNextOrbitalTarget(holotank, null, 1)?.target.id).toBe("pirate_01");
    expect(pickNextOrbitalTarget(holotank, "pirate_01", 1)?.target.id).toBe("escort_02");

    const revWrap = pickNextOrbitalTarget(holotank, "pirate_01", -1);
    expect(revWrap?.target.id).toBe("escort_02");
    expect(revWrap?.index).toBe(2);
    expect(revWrap?.total).toBe(2);

    const contacts = [
      { designator: "F1", friendly: true, relation: "friend", reads_dead: false },
      { designator: "A1", friendly: false, relation: "hostile", reads_dead: false },
      { designator: "W9", friendly: false, relation: "hostile", reads_dead: true },
      { designator: "B2", friendly: false, relation: "hostile", reads_dead: false },
      { designator: "C3", friendly: false, relation: "unknown", reads_dead: null },
    ] as unknown as Parameters<typeof listLiveHostileContacts>[0];

    expect(listLiveHostileContacts(contacts).map((c) => c.designator)).toEqual(["A1", "B2", "C3"]);
    expect(getLockedHostileIndex(contacts, "B2")).toEqual({ index: 2, total: 3 });
    expect(pickNextHostileDesignator(contacts, "B2", 1)).toEqual({
      designator: "C3",
      index: 3,
      total: 3,
    });
    expect(pickNextHostileDesignator(contacts, "A1", -1)).toEqual({
      designator: "C3",
      index: 3,
      total: 3,
    });
  });

  it("Wave 210: computes brachistochrone flip countdown and cycles Bridge Holo-Tank zoom on [Z]", async () => {
    const { computeFlipBurnCountdown } = await import("./trade");
    expect(computeFlipBurnCountdown(0.0, 1000)).toEqual({
      label: "Flip in 08:20",
      secondsToFlip: 500,
      stage: "before_flip",
    });
    expect(computeFlipBurnCountdown(0.25, 5400)).toEqual({
      label: "Flip in 30:00",
      secondsToFlip: 1800,
      stage: "before_flip",
    });
    expect(computeFlipBurnCountdown(0.5, 2400).label).toBe("Flip Now");
    expect(computeFlipBurnCountdown(0.7, 1200).label).toBe("Decel Burn");
    expect(computeFlipBurnCountdown(0.95, 120).label).toBe("Final Approach");

    let ws: FakeSocket | null = null;
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (url) => (ws = new FakeSocket(url)),
      random: () => 1,
    });
    app.client.connect("tok", "7");
    const sock = ws as unknown as FakeSocket;
    sock.readyState = 1;
    sock.onopen?.();
    sock.deliver(
      {
        t: "hello",
        d: {
          proto: 1,
          server: "test",
          features: [],
          panels: [PORT_TRADE_FEED, TACSIM_CONTENT_FEED],
        },
      } as OutputEvent,
      0,
    );
    sock.deliver(
      {
        t: "room",
        d: {
          id: "r_bridge",
          name: "Phoenix — Bridge",
          zone: null,
          desc: [],
          exits: [{ name: "passage", aliases: [] }],
          contents: [],
          ambient: {
            tacsim: {
              mode: "interior",
              room: "bridge",
              hull_name: "Phoenix",
              docked: false,
            },
          },
        },
      } as OutputEvent,
      1,
    );
    app.tacsim.view3dOpen = true;
    app.tacsim.setOrbitalCruiseView(false);

    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();
    try {
      const btn = screen.getByRole("button", { name: /Holo Zoom: 1× \[Z\]/i });
      expect(btn).toBeTruthy();

      await fireEvent.keyDown(window, { key: "z" });
      await tick();
      expect(screen.getByRole("button", { name: /Holo Zoom: 1\.8× \[Z\]/i })).toBeTruthy();

      await fireEvent.keyDown(window, { key: "Z" });
      await tick();
      expect(screen.getByRole("button", { name: /Holo Zoom: 2\.8× \[Z\]/i })).toBeTruthy();

      await fireEvent.keyDown(window, { key: "z" });
      await tick();
      expect(screen.getByRole("button", { name: /Holo Zoom: 1× \[Z\]/i })).toBeTruthy();
    } finally {
      deck.unmount();
    }
  });

  it("Wave 211: Character Rigging Pass #5 conversational NPC body-turn, speaking priority, and silent mid-range head glance", async () => {
    const { computeConversationalActorAttention } = await import("./stage3d");
    const npc = { x: 0, y: 0, z: 0 };

    // Close listener (3m east) rotates body yaw smoothly and leads with head yaw + upward pitch
    const close = computeConversationalActorAttention(0, npc, { x: 3, y: 0.35, z: 0 }, false, 0.5);
    expect(close.nextBodyYawRad).toBeGreaterThan(0.4);
    expect(close.headLookYawRad).toBeGreaterThan(0.2);
    expect(close.headLookPitchRad).toBeLessThan(0);

    // Speaking actor pivots faster from mid-range (6m east)
    const speaking = computeConversationalActorAttention(0, npc, { x: 6, y: 0, z: 0 }, true, 0.5);
    expect(speaking.nextBodyYawRad).toBeGreaterThan(close.nextBodyYawRad);

    // Silent mid-range actor (6m, within glance cone) holds stance yaw steady and glances with head only
    const mid = computeConversationalActorAttention(0.5, npc, { x: 6, y: 0, z: 0 }, false, 0.5);
    expect(mid.nextBodyYawRad).toBeCloseTo(0.5, 4);
    expect(mid.headLookYawRad).toBeGreaterThan(0.1);

    // Out-of-range listener (> 7.5m) returns neutral attention
    const far = computeConversationalActorAttention(0.5, npc, { x: 12, y: 0, z: 0 }, true, 0.5);
    expect(far.nextBodyYawRad).toBeCloseTo(0.5, 4);
    expect(far.headLookYawRad).toBe(0);
  });

  it("Wave 212: formats verified Sim Run Receipt and wires Copy Receipt + Share in Chat prefill", async () => {
    const { formatShipSimRunReceipt } = await import("./tradePlans");
    const TacsimPortModals = (await import("../../components/TacsimPortModals.svelte")).default;

    const receipt = formatShipSimRunReceipt({
      matchId: 1,
      drillId: "gunnery",
      drillTitle: "Belt Gunnery Qualification",
      outcome: "win",
      score: 10900,
      medal: "Ace",
      nextMedal: null,
      nextMedalScore: null,
      elapsedMs: 54_000,
      kills: 3,
      hits: 11,
      shots: 12,
      integrityPct: 94,
      rank: 1,
      isNewPb: true,
      previousBestScore: 9800,
      digest: "abcdef012345",
      relayDelayS: 222,
      nextDrillId: "gauntlet",
      nextDrillTitle: "Scout Screen Skirmish",
      finishedAtS: 1000,
    });
    expect(receipt).toBe(
      "[SIM] Belt Gunnery Qualification · 10900 pts (Ace) · 00:54 · 3K · 92% acc · 94% hull · #1 · digest:abcdef012345 (+222s lag)",
    );

    let ws: FakeSocket | null = null;
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (url) => (ws = new FakeSocket(url)),
      random: () => 1,
    });
    const focusSpy = vi.spyOn(app, "focusComposer").mockImplementation(() => {});
    app.client.connect("tok", "7");
    const sock = ws as unknown as FakeSocket;
    sock.readyState = 1;
    sock.onopen?.();
    sock.deliver(
      {
        t: "hello",
        d: { proto: 1, server: "test", features: [], panels: [PORT_TRADE_FEED] },
      } as OutputEvent,
      0,
    );
    sock.deliver(
      {
        t: "panel",
        d: {
          feed: PORT_TRADE_FEED,
          kind: "keyframe",
          data: {
            listings: [],
            simulator: {
              is_ship_sim: true,
              rig_name: "Stickney Commercial Defense Rig",
              hull_name: "Phoenix",
              max_pods: 2,
              max_ai_per_side: 3,
              relay_delay_s: 222,
              match_state: "idle",
              slots: [],
              tournaments: [],
              last_debrief: {
                drill_id: "gunnery",
                drill_title: "Belt Gunnery Qualification",
                outcome: "win",
                score: 10900,
                medal: "Ace",
                elapsed_ms: 54_000,
                kills: 3,
                hits: 11,
                shots: 12,
                integrity_pct: 94,
                rank: 1,
                is_new_pb: true,
                digest: "abcdef012345",
                relay_delay_s: 222,
                next_drill_id: "gauntlet",
              },
            },
          },
        },
      } as OutputEvent,
      1,
    );
    app.tacsim.openModal("sim");

    const onCmd = vi.fn();
    const view = render(TacsimPortModals, { props: { app, onCmd } });
    await tick();
    try {
      const copyBtn = screen.getByRole("button", { name: /Copy Receipt/i });
      await refuseOneCopy(copyBtn, receipt);
      expect(copyBtn.textContent).toContain("Copy Receipt");
      await fireEvent.click(copyBtn);
      expect(await screen.findByRole("button", { name: /Copied!/i })).toBeTruthy();

      const shareBtn = screen.getByRole("button", { name: /Share in Chat/i });
      await fireEvent.click(shareBtn);
      await tick();
      expect(focusSpy).toHaveBeenCalledWith(`say ${receipt}`);
      expect(onCmd).not.toHaveBeenCalled();
      expect(app.tacsim.activeModal).toBeNull();
    } finally {
      view.unmount();
    }
  });

  it("Wave 213: resolves unambiguous NPC quick-address chips, swaps prefixes cleanly, and renders live thinking state in RoomBand", async () => {
    const cast = [
      "Rosalind Qureshi-Mbeki",
      "Margit Søndergaard-Achebe",
      'Yusra "Ma" Petrossian',
    ];
    expect(resolveUnambiguousNpcAddressName("Rosalind Qureshi-Mbeki", cast)).toBe("Rosalind");
    expect(resolveUnambiguousNpcAddressName("Margit Søndergaard-Achebe", cast)).toBe("Margit");
    expect(resolveUnambiguousNpcAddressName('Yusra "Ma" Petrossian', cast)).toBe("Ma");
    expect(
      resolveUnambiguousNpcAddressName("Alex Smith", ["Alex Smith", "Alex Jones"]),
    ).toBe("Alex Smith");

    expect(
      applyNpcAddressPrefill(
        "say Rosalind, how do I sell ore?",
        "Margit Søndergaard-Achebe",
        cast,
      ),
    ).toBe("say Margit, how do I sell ore?");
    expect(applyNpcAddressPrefill("+market/list", "Rosalind Qureshi-Mbeki", cast)).toBe(
      "say Rosalind, ",
    );

    const extracted = extractActiveRoomNpcChips(
      [
        { id: "#10", name: "Rosalind Qureshi-Mbeki" },
        { id: "#11", name: "Margit Søndergaard-Achebe" },
        { id: "#12", name: "Dormant Guard" },
      ],
      new Set(["#10", "#11", "#12"]),
      new Set(["#12"]),
      new Set(["#1"]),
    );
    expect(extracted.chips.map((c) => c.shortName)).toEqual(["Rosalind", "Margit"]);

    let ws: FakeSocket | null = null;
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (url) => (ws = new FakeSocket(url)),
      random: () => 1,
    });
    let draftText = "";
    const focusSpy = vi.spyOn(app, "focusComposer").mockImplementation((prefill?: string) => {
      draftText = prefill ?? "";
    });
    app.composer = {
      focus: (prefill?: string) => {
        draftText = prefill ?? "";
      },
      blur: () => {},
      cycleMode: () => {},
      text: () => draftText,
      setText: (v: string) => {
        draftText = v;
      },
    };
    app.client.connect("tok", "7");
    const sock = ws as unknown as FakeSocket;
    sock.readyState = 1;
    sock.onopen?.();
    sock.deliver(
      {
        t: "room",
        d: {
          id: "#7",
          name: "Exchange Hall",
          desc: [{ text: "Busy trading floor." }],
          contents: [
            { id: "#10", name: "Rosalind Qureshi-Mbeki" },
            { id: "#11", name: "Margit Søndergaard-Achebe" },
          ],
          exits: [],
          ambient: {
            occupants: { npcs: ["#10", "#11"], dormant: [], players: ["#1"], things: [] },
          },
        },
      } as OutputEvent,
      0,
    );
    app.presence.applyThinking({ name: "Margit Søndergaard-Achebe", active: true }, 1000);

    const view = render(RoomBand, { props: { app, onCmd: vi.fn() } });
    await tick();
    try {
      const rosalindBtn = screen.getByRole("button", { name: "Rosalind" });
      const margitBtn = screen.getByRole("button", { name: "Margit…" });
      expect(margitBtn.classList.contains("thinking")).toBe(true);

      await fireEvent.click(rosalindBtn);
      expect(focusSpy).toHaveBeenLastCalledWith("say Rosalind, ");

      draftText = "say Rosalind, check ore bids?";
      await fireEvent.click(margitBtn);
      expect(focusSpy).toHaveBeenLastCalledWith("say Margit, check ore bids?");
    } finally {
      view.unmount();
    }
  });

  it("Wave 214: Character Rigging Pass #6 articulates think/handoff poses and detects colleague referrals", () => {
    const actors = [
      { id: "#10", name: "Rosalind Qureshi-Mbeki" },
      { id: "#11", name: "Margit Søndergaard-Achebe" },
    ];
    expect(
      detectAddressedColleagueId("#10", "Margit, Nick here wants to know about clearing.", actors),
    ).toBe("#11");
    expect(
      detectAddressedColleagueId("#10", "Hey Margit: check berth four.", actors),
    ).toBe("#11");
    expect(
      detectAddressedColleagueId("#10", "Nick, check the exchange board.", actors),
    ).toBeNull();

    const rig = createArticulatedSuitRig(0x285678, 0x44e0ff);
    applyFluidLocomotionPose(rig, {
      walkPhase: 0,
      idlePhase: 0.4,
      locoBlend: 0,
      sprintBlend: 0,
      turnRateRadPerSec: 0,
      forwardAccelMps2: 0,
      emote: "think",
      emoteBlend: 1,
      emotePhase: 0.5,
    });
    expect(rig.rightArm.rotation.x).toBeLessThan(-1.2);
    expect(rig.rightElbow.rotation.x).toBeLessThan(-1.6);
    expect(rig.head.rotation.z).toBeGreaterThan(0.08);

    applyFluidLocomotionPose(rig, {
      walkPhase: 0,
      idlePhase: 0.4,
      locoBlend: 0,
      sprintBlend: 0,
      turnRateRadPerSec: 0,
      forwardAccelMps2: 0,
      emote: "handoff",
      emoteBlend: 1,
      emotePhase: 0.5,
    });
    expect(rig.rightArm.rotation.z).toBeLessThan(-0.4);
    expect(rig.rightArm.rotation.x).toBeLessThan(-0.5);
  });

  it("Docked arrival reconciliation: clears stale voyage on room/sys updates and avoids false departure flips", () => {
    const store = new TacsimPortStore({
      sendCommand: () => {},
      subscribePanel: () => true,
      hasPanel: () => false,
      selfCharacterId: () => "#10",
    });

    // 1. observeSys clears active voyage on ARRIVAL_NOTICE, STATUS_DOCKED, and SHIP_DOCKED
    const seedUnderWay = () => {
      store.observePortTrade({
        enabled: true,
        ship: {
          hull_id: "#77",
          hull_name: "Phoenix",
          docked: false,
          voyage: {
            status: "under_way",
            origin: "Ceres Freeport",
            destination: "Stickney Yards",
            leg: 2,
            legs: 2,
            eta_ic_days: "0.2",
            progress_permille: 960,
          },
        },
      });
      expect(store.trade.voyage?.status).toBe("under_way");
    };

    seedUnderWay();
    store.observeSys("07:55 UTC Phoenix docked at Stickney Yards, Berth Gallery.");
    expect(store.trade.voyage).toBeNull();
    expect(store.trade.hullDocked).toBe(true);

    seedUnderWay();
    store.observeSys("Aboard the Phoenix (FPC-D-0401), docked at Stickney Yards.");
    expect(store.trade.voyage).toBeNull();

    seedUnderWay();
    store.observeSys("Phoenix (Dray): docked Stickney Yards, Berth Gallery.");
    expect(store.trade.voyage).toBeNull();

    // 2. Authoritative docked room view clears stale under_way voyage and walking bridge -> passage
    //    never flips to orbitalCruiseView or triggers departureStartedAtMs.
    seedUnderWay();
    store.observeRoom({
      id: "#201",
      name: "Phoenix — Bridge",
      desc: [],
      contents: [],
      exits: [],
      ambient: {
        tacsim: {
          mode: "interior",
          hull_id: "#77",
          hull_name: "Phoenix",
          mark: "FPC-D-0401",
          unit: "tacsim.unit.dray",
          class: "Dray",
          room: "bridge",
          docked: true,
          port: "stickney",
        },
      },
    });
    expect(store.trade.voyage).toBeNull();
    expect(store.orbitalCruiseView).toBe(false);
    expect(store.departureStartedAtMs).toBeNull();

    store.observeRoom({
      id: "#202",
      name: "Phoenix — Central Passage",
      desc: [],
      contents: [],
      exits: [],
      ambient: {
        tacsim: {
          mode: "interior",
          hull_id: "#77",
          hull_name: "Phoenix",
          mark: "FPC-D-0401",
          unit: "tacsim.unit.dray",
          class: "Dray",
          room: "passage",
          docked: true,
          port: "stickney",
        },
      },
    });
    expect(store.orbitalCruiseView).toBe(false);
    expect(store.departureStartedAtMs).toBeNull();

    // 3. Logging in while already under way (docked: false) followed by port.trade does NOT fire departure cinematic
    const midFlightStore = new TacsimPortStore({
      sendCommand: () => {},
      subscribePanel: () => true,
      hasPanel: () => false,
      selfCharacterId: () => "#10",
    });
    midFlightStore.observeRoom({
      id: "#201",
      name: "Phoenix — Bridge",
      desc: [],
      contents: [],
      exits: [],
      ambient: {
        tacsim: {
          mode: "interior",
          hull_id: "#77",
          hull_name: "Phoenix",
          mark: "FPC-D-0401",
          unit: "tacsim.unit.dray",
          class: "Dray",
          room: "bridge",
          docked: false,
        },
      },
    });
    midFlightStore.observePortTrade({
      enabled: true,
      ship: {
        hull_id: "#77",
        hull_name: "Phoenix",
        docked: false,
        voyage: {
          status: "under_way",
          origin: "Ceres Freeport",
          destination: "Stickney Yards",
          leg: 1,
          legs: 2,
          eta_ic_days: "6.0",
          progress_permille: 300,
        },
      },
    });
    expect(midFlightStore.departureStartedAtMs).toBeNull();
  });

  it("Chat Offer Action Bar: parses passage, crew hire, and quest offers into 1-click chips", async () => {
    const store = new TacsimPortStore({
      sendCommand: () => {},
      subscribePanel: () => true,
      hasPanel: () => false,
      selfCharacterId: () => "#10",
    });

    // 1. Leila (verified room NPC via server ambient.occupants.npcs) speaks a passage quote with signed token -> 1-click Accept Passage chip
    store.observeRoom({
      id: "#10",
      name: "Concourse",
      desc: [],
      contents: [{ id: "#801", name: "Leila Mensah-Kovács" }],
      exits: [],
      ambient: { occupants: { npcs: ["#801"], players: ["#10"] } },
    } as unknown as RoomView);
    store.observeNarrative({
      kind: "say",
      actor: { id: "#801", name: "Leila Mensah-Kovács" },
      text: "+passage/accept #801=30000.1796226491.6d7bbfd72b731839da1fbc99",
    });
    store.observeNarrative({
      kind: "say",
      actor: { id: "#801", name: "Leila Mensah-Kovács" },
      text: "(Or simply type: +passage/accept #801)",
    });
    expect(store.chatOffers).toHaveLength(1);
    expect(store.chatOffers[0]?.label).toBe("Accept Passage (300.00cr · Leila)");
    expect(store.chatOffers[0]?.command).toBe(
      "+passage/accept #801=30000.1796226491.6d7bbfd72b731839da1fbc99",
    );

    // Counteroffer updates chip in-place
    store.observeNarrative({
      kind: "say",
      actor: { id: "#801", name: "Leila Mensah-Kovács" },
      text: "+passage/accept #801=35000.1796226555.abcdef1234567890abcdef12",
    });
    expect(store.chatOffers).toHaveLength(1);
    expect(store.chatOffers[0]?.label).toBe("Accept Passage (350.00cr · Leila)");

    store.consumeChatOffer(store.chatOffers[0]!.key);
    expect(store.chatOffers).toHaveLength(0);

    // Follow-up sys confirmation surfaces Invite Leila Aboard
    store.observeSys(
      "Passage agreement filed. +passage shows its status; +passage/board #801 invites them aboard once the fare is reserved.",
      false,
      ["+passage/board #801"],
    );
    expect(store.chatOffers).toHaveLength(1);
    expect(store.chatOffers[0]?.label).toBe("Invite Leila Aboard");
    expect(store.chatOffers[0]?.command).toBe("+passage/board #801");

    // 2. Crew hiring (+sortie/crew -> +sortie/hire -> +sortie/board)
    store.observeSys("Tomas Lindholm (#802): unit operator; duties: scout; hiring port: ceres");
    store.observeSys("Accept: +sortie/hire #802", false, ["+sortie/hire #802"]);
    expect(store.chatOffers.some((o) => o.label === "Hire Crew (Tomas)" && o.command === "+sortie/hire #802")).toBe(true);
    store.observeSys("Board: +sortie/board #802", false, ["+sortie/board #802"]);
    expect(store.chatOffers.some((o) => o.label === "Board Crew (Tomas)" && o.command === "+sortie/board #802")).toBe(true);

    // 3. Quest accept + decline pair clears together on consume
    store.clearChatOffers();
    store.observeNarrative({
      kind: "say",
      actor: { id: "#801", name: "Leila Mensah-Kovács" },
      text: "+quest/accept #801=1796226999.0123456789abcdef0123456789abcdef\n+quest/decline #801=1796226999.0123456789abcdef0123456789abcdef",
    });
    expect(store.chatOffers).toHaveLength(2);
    store.consumeChatOffer("quest_accept:#801");
    expect(store.chatOffers).toHaveLength(0);

    // 4. Changing rooms clears stale offers
    store.observeRoom({
      id: "#100",
      name: "Shift Board",
      desc: [],
      contents: [],
      exits: [],
      ambient: {},
    });
    store.observeSys("  For its terms, type: +survey/accept 44", false, ["+survey/accept 44"]);
    expect(store.chatOffers).toHaveLength(1);
    store.observeRoom({
      id: "#101",
      name: "Berth Gallery",
      desc: [],
      contents: [],
      exits: [],
      ambient: {},
    });
    expect(store.chatOffers).toHaveLength(0);
  });

  it("decodes enriched stowage cost basis, supplies, and daily market bulletins from shared port_trade fixture", () => {
    const goods = parseGoodsJson(
      readFileSync(resolve(REPO_ROOT, "crates/tacsim/content/market/goods.json"), "utf-8"),
    );
    const frame = JSON.parse(
      readFileSync(resolve(REPO_ROOT, "web/src/lib/fixtures/port/port_trade.json"), "utf-8"),
    ) as Record<string, unknown>;

    const decoded = decodePortTradeFeed(frame, goods, emptyPortTradeSnapshot());
    expect(decoded.marketBulletins).not.toBeNull();
    expect(decoded.marketBulletins?.cadence).toBe("daily");
    expect(decoded.marketBulletins?.publishedIcDay).toBe(0);
    expect(formatBulletinAgeSummary(decoded.marketBulletins)).toContain("Daily Port Bulletin · IC Day 0");

    // Enriched stowage cargo lot includes unit/total mass, volume, note, and cost basis
    const metalsLot = decoded.stowage.cargoLines.find((l) => l.good === "metals")!;
    expect(metalsLot).toBeTruthy();
    expect(metalsLot.qty).toBe(3);
    expect(metalsLot.unitMassKg).toBe(1000);
    expect(metalsLot.unitVolumeL).toBe(400);
    expect(metalsLot.massKg).toBe(3000);
    expect(metalsLot.volumeL).toBe(1200);
    expect(metalsLot.avgCostMinor).toBe(20000);
    expect(metalsLot.avgCostText).toBe("200.00cr");
    expect(metalsLot.totalCostMinor).toBe(60000);
    expect(metalsLot.costSource).toBe("purchased");
    expect(metalsLot.note).toContain("Ceres");
    expect(classifyInventoryCategory(metalsLot)).toBe("cargo");

    // Live owned quantity and unified stowed inventory helper
    expect(getOwnedQuantity(decoded.stowage, "metals")).toBe(3);
    expect(getAllStowedItems(decoded.stowage, goods).some((i) => i.good === "metals")).toBe(true);

    // Daily cross-port bulletin quotes sorted highest bid first
    const volQuotes = getBulletinQuotesForGood(decoded, "volatiles");
    expect(volQuotes.length).toBeGreaterThanOrEqual(4);
    expect(volQuotes[0]?.portId).toBe("stickney");
    expect(volQuotes[0]?.bestBidMinor).toBe(20000);

    const bestRemoteBid = getBestBulletinBid(decoded, "volatiles", true);
    expect(bestRemoteBid?.portName).toBe("Stickney Yards");
    expect(bestRemoteBid?.isCurrentPort).toBe(false);

    const hint = formatBulletinResaleHint(decoded, "ceres", "volatiles", 10000);
    expect(hint).toContain("Stickney Yards");
    expect(hint).toContain("200.00cr bid");
    expect(hint).toContain("+100cr/u");
    expect(hint).toContain("daily");
  });

  it("Wave A: classifies silent background UI queries and strips raw HMAC tokens from NPC chat prose", () => {
    expect(isBackgroundUiQuery("+works")).toBe(true);
    expect(isBackgroundUiQuery("+market/jobs haul")).toBe(true);
    expect(isBackgroundUiQuery("+market/history tacsim:metals")).toBe(true);
    expect(isBackgroundUiQuery("+ship/orders")).toBe(true);
    expect(isBackgroundUiQuery("+debts")).toBe(true);
    expect(isBackgroundUiQuery("+works/buy 1")).toBe(false);
    expect(isBackgroundUiQuery("+debts/pay 1")).toBe(false);
    expect(isBackgroundUiQuery("+ship/undock stickney")).toBe(false);
    expect(isBackgroundUiQuery("say hello")).toBe(false);

    expect(shouldAlwaysShowSysInScrollback("Clearance granted. Salt Moth is under way.")).toBe(true);
    expect(shouldAlwaysShowSysInScrollback("Refused: insufficient balance.")).toBe(true);
    expect(shouldAlwaysShowSysInScrollback("Works orders (0 open).")).toBe(false);

    const rawPassage =
      "I can pay 300.00cr for passage to ceres aboard Phoenix, paid on arrival. If those exact terms suit you, confirm:\n" +
      "+passage/accept #801=30000.1796226491.6d7bbfd72b731839da1fbc99\n" +
      "(Or simply type: +passage/accept #801) Then invite me aboard before you file departure clearance.";
    const cleaned = sanitizeChatOfferProse(rawPassage);
    expect(cleaned).toContain("300.00cr for passage to ceres");
    expect(cleaned).toContain("Accept Passage button");
    expect(cleaned).not.toContain("6d7bbfd72b731839da1fbc99");
    expect(cleaned).not.toContain("+passage/accept");

    // Regular conversation passes through unchanged
    expect(sanitizeChatOfferProse("Safe travels, captain.")).toBe("Safe travels, captain.");
  });

  it("Wave D: emits reactive credit/cargo/supply delta toast chips post-hydration and computes Orbital Mining Collar Reticle states", async () => {
    const sent: string[] = [];
    const store = new TacsimPortStore({
      sendCommand: (c) => sent.push(c),
      hasPanel: () => true,
      subscribePanel: () => true,
      selfCharacterId: () => "#7",
    });

    // 1. Initial hydration establishes baseline with zero spurious toasts
    store.observePortTrade({
      enabled: true,
      venue: "ceres",
      credits_minor: 500_000,
      credits_text: "5000.00cr",
      ship: {
        hull_id: "#99",
        stowage: {
          cargo_kg: 0,
          cargo_limit_kg: 100_000,
          tank_kg: 20_000,
          tank_limit_kg: 80_000,
          stores_days: 5,
          stores_limit_days: 120,
          items: [],
        },
      },
    });
    expect(store.tradeDeltas).toHaveLength(0);

    // 2. Subsequent purchase emits credit, fuel, stores, and cargo delta chips
    store.observePortTrade({
      enabled: true,
      venue: "ceres",
      credits_minor: 420_000,
      credits_text: "4200.00cr",
      ship: {
        hull_id: "#99",
        stowage: {
          cargo_kg: 3_000,
          cargo_limit_kg: 100_000,
          tank_kg: 30_000,
          tank_limit_kg: 80_000,
          stores_days: 15,
          stores_limit_days: 120,
          items: [{ good: "metals", label: "Metal Concentrate", qty: 3, unit: "t", mass_kg: 3_000 }],
        },
      },
    });
    const texts = store.tradeDeltas.map((d) => d.text);
    expect(texts).toContain("-800.00cr");
    expect(texts).toContain("+10t Propellant");
    expect(texts).toContain("+10d Provisions");
    expect(texts).toContain("+3t Metal Concentrate");

    // Pure diff helper also detects cargo removals (sales)
    const afterSale = decodePortTradeFeed(
      {
        enabled: true,
        venue: "stickney",
        credits_minor: 510_000,
        credits_text: "5100.00cr",
        ship: {
          hull_id: "#99",
          stowage: {
            cargo_kg: 0,
            cargo_limit_kg: 100_000,
            tank_kg: 30_000,
            tank_limit_kg: 80_000,
            stores_days: 15,
            stores_limit_days: 120,
            items: [],
          },
        },
      },
      store.goodsById,
      store.trade,
      false,
    );
    const saleDeltas = computeTradeStateDeltas(store.trade, afterSale, 10_000);
    expect(saleDeltas.some((d) => d.kind === "credits" && d.positive && d.text === "+900.00cr")).toBe(true);
    expect(saleDeltas.some((d) => d.kind === "cargo" && !d.positive && d.text === "-3t Metal Concentrate")).toBe(true);

    // 3. Orbital Mining Collar Reticle state transitions cleanly from approach -> collar -> matched/extract
    const approachingSnap = decodeSpaceFireFeed({
      active: true,
      seated: true,
      mining: { approaching_rock: "A", matched_rock: null, active_drones: 0 },
    });
    const holoFar = { rocks: [{ id: "A", spectral: "M-type", range_m: 7400, rel_speed_mps: 12.5 }] };
    const farCollar = computeOrbitalMiningCollarState(approachingSnap, holoFar);
    expect(farCollar?.rockId).toBe("A");
    expect(farCollar?.inEnvelope).toBe(false);
    expect(farCollar?.primaryActionLabel).toBe("Match Velocity");
    expect(farCollar?.primaryActionCmd).toBe("+helm/match A");

    const holoIn = { rocks: [{ id: "A", spectral: "M-type", range_m: 1450, rel_speed_mps: 2.1 }] };
    const inCollar = computeOrbitalMiningCollarState(approachingSnap, holoIn);
    expect(inCollar?.inEnvelope).toBe(true);
    expect(inCollar?.statusLabel).toContain("In Collar");

    const matchedSnap = decodeSpaceFireFeed({
      active: true,
      seated: true,
      mining: { approaching_rock: null, matched_rock: "A", active_drones: 0 },
    });
    const matchedCollar = computeOrbitalMiningCollarState(matchedSnap, holoIn);
    expect(matchedCollar?.matched).toBe(true);
    expect(matchedCollar?.progressPct).toBe(100);
    expect(matchedCollar?.primaryActionLabel).toBe("Extract Ore");
    expect(matchedCollar?.primaryActionCmd).toBe("+mine/laser A");
  });

  it("Wave L: computes light-delay relay lag and renders In-Transit Living Bridge Activity Quick-Drawer & bulletin-backed Arrival Handoff", async () => {
    // 1. Corridor light-delay relay lag scales realistically from port hub to midpoint
    const midLagS = computeCorridorLightLagSeconds("ceres", "stickney", 0.5);
    // The orbits are the server's (reference.json), and Unity's test has the same two lags.
    expect(midLagS).toBe(355);
    expect(computeCorridorLightLagSeconds("Rheasilvia Commons", "Ceres Freeport", 0.5)).toBe(118);
    expect(formatLightLagText(midLagS)).toMatch(/^\+\d+m( \d+s)? lag$/);
    expect(formatLightLagText(42)).toBe("+42s lag");

    // 2. Live TacsimSceneDeck in transit shows Origin -> Dest, Relay Lag, bulletin-backed payout, and Transit Activity Quick-Drawer
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 1,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.isAboardShip = true;
    app.tacsim.serverShipCompartment = "bridge";
    app.tacsim.physicalLocationKey = "bridge";
    app.tacsim.ambient = { ...app.tacsim.ambient, docked: false, settledPad: false };
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "ceres",
      credits_minor: 500_000,
      credits_text: "5000.00cr",
      market_bulletins: {
        published_ic_day: 26,
        age_ic_hours: 1,
        cadence: "daily",
        by_good: {
          metals: [
            {
              venue: "stickney",
              port_id: "stickney",
              port_name: "Stickney Yards",
              best_bid_minor: 35_000,
              best_bid_text: "350.00cr",
              best_bid_qty: 100,
              is_current_port: false,
            },
          ],
        },
      },
      ship: {
        hull_id: "#99",
        hull_name: "Salt Moth",
        docked: false,
        voyage: {
          status: "under_way",
          origin: "Ceres Freeport",
          destination: "Stickney Yards",
          leg: 1,
          legs: 1,
          eta_ic_days: "3.2",
          eta_real_seconds: 5400,
          progress_permille: 500,
        },
        stowage: {
          cargo_kg: 10_000,
          cargo_limit_kg: 100_000,
          tank_kg: 40_000,
          tank_limit_kg: 80_000,
          stores_days: 30,
          stores_limit_days: 120,
          items: [{ good: "metals", label: "Metal Concentrate", qty: 10, unit: "t", mass_kg: 10_000 }],
        },
      },
    });
    app.tacsim.setOrbitalCruiseView(true);

    const sent: string[] = [];
    const deck = render(TacsimSceneDeck, {
      props: { app, onCmd: (c: string) => sent.push(c) },
    });
    await tick();

    const transitHud = screen.getByRole("status", { name: "orbital transit view" });
    expect(transitHud.textContent).toContain("Ceres Freeport");
    expect(transitHud.textContent).toContain("Stickney Yards");
    expect(transitHud.textContent).toMatch(/Relay \+\d+m/);
    // Bulletin bid 350cr * 10t = 3500cr (overrides fallback 280cr = 2800cr)
    expect(transitHud.textContent).toContain("~3500cr");

    const drawer = screen.getByLabelText("transit activity quick-drawer");
    await fireEvent.click(drawer.querySelector("button.ta-btn.primary") as HTMLButtonElement);
    expect(app.tacsim.activeModal).toBe("sim");
    app.tacsim.closeModal();

    // 3. Docked arrival handoff shows bulletin-backed payout + Cargo & Bids quick button
    app.tacsim.setOrbitalCruiseView(false);
    app.tacsim.ambient = { ...app.tacsim.ambient, docked: true, port: "stickney" };
    app.tacsim.trade = { ...app.tacsim.trade, hullDocked: true, voyage: null };
    app.tacsim.recentArrivalPort = "Stickney Yards";
    await tick();

    const arrival = screen.getByRole("status", { name: "voyage arrival handoff" });
    expect(arrival.textContent).toContain("~3500cr");
    await fireEvent.click(screen.getByRole("button", { name: "Cargo & Bids" }));
    expect(app.tacsim.activeModal).toBe("inventory");
    deck.unmount();
  });

  it("Wave AU: renders 3D holotank relative velocity vector leaders for moving ships and skips rocks/static contacts", () => {
    const ceres = parseNeighborhoodPack(
      readRepoContent("atlas/neighborhood.ceres_freeport.json"),
      "neighborhood.ceres_freeport",
    );
    const dray = parseShipUnitJson(readRepoContent("units/dray.json"), "tacsim.unit.dray");
    const canvas = document.createElement("canvas");
    const stage = new TacsimStage3D(canvas, {
      onSendCommand: vi.fn(),
      onInteractableTriggered: vi.fn(),
      onFocusedPromptChanged: vi.fn(),
      onPhysicalLocationChanged: vi.fn(),
      isUiBlockingInput: () => false,
    });
    try {
      stage.syncWorldState({
        stationPack: ceres,
        shipTemplate: dray,
        isAboardShip: true,
        serverStationRoomEntry: null,
        serverShipCompartment: "bridge",
        ambient: decodeTacsimRoomAmbient(null),
        visibleActors: [],
        actorSpeech: {},
        actorComposing: {},
        roomMarkers: [],
        stowageCargoKg: 0,
        holotankData: {
          range_km: 100,
          contacts: [
            { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0, vx_kms: 0.1, vy_kms: 0, vz_kms: 0 },
            { id: "raider", kind: "ship", relation: "hostile", locked: true, x_km: 30, y_km: 10, z_km: 0, vx_kms: -0.2, vy_kms: 0.05, vz_kms: 0 },
            { id: "escort", kind: "ship", relation: "friendly", x_km: -20, y_km: 5, z_km: 0, vx_kms: 0.1, vy_kms: 0, vz_kms: 0 },
            { id: "rock_a", kind: "asteroid", x_km: 15, y_km: -10, z_km: 0, vx_kms: -0.5, vy_kms: 0, vz_kms: 0 },
          ],
        },
        roomRevision: 1,
      });

      expect(stage.getHolotankLockTetherCountForTest()).toBe(1);
      // Only "raider" moves relative to self; "escort" matches self velocity and "rock_a" is an asteroid.
      expect(stage.getHolotankVelocityVectorCountForTest()).toBe(1);
    } finally {
      stage.dispose();
    }
  });

  it("Wave AX: Bridge Visor tactical strip shows prograde alignment, burn G-load, critical alerts + Cut Thrust, and Keys ?", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 771,
      name: "Drift Kestrel — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#77",
        hull_name: "Drift Kestrel",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      emcon: "combat",
      hull_pct: 24,
      heat_permille: 920,
      delta_v_mps: 65,
      pdc_mode: "AUTO",
      yaw_deg: 90,
      pitch_deg: 0,
      roll_deg: 0,
      speed_mps: 180,
      prograde_bearing_deg: 92,
      prograde_pitch_deg: 0,
      fire: {
        lock_id: "raider_1",
        lock: { id: "raider_1", label: "Raider", range_m: 14_000, facet: "rear" },
        mounts: [
          { id: "laser_port", family: "laser", state: "ready", ready_in_ms: 0, mode: "offense" },
        ],
      },
    });
    app.picture.observeSpaceHolotank({
      range_km: 100,
      pdc_range_km: 18,
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0, vx_kms: 0.1, vy_kms: 0, vz_kms: 0 },
        { id: "raider_1", label: "Raider", kind: "ship", relation: "hostile", locked: true, x_km: 14, y_km: 0, z_km: 0, vx_kms: -0.05, vy_kms: 0, vz_kms: 0, ax_mps2: 9.81, ay_mps2: 0, az_mps2: 0 },
        { id: "hulk_7", label: "Freighter Hulk", kind: "derelict", relation: "neutral", x_km: 6, y_km: 0, z_km: 0 },
      ],
      torpedoes: [
        { id: 1, x_km: 12, y_km: 0, z_km: 0, target_x_km: 0, target_y_km: 0, target_z_km: 0, tti_s: 11 },
      ],
    });

    const sent: string[] = [];
    const deck = render(TacsimSceneDeck, {
      props: { app, onCmd: (c: string) => sent.push(c) },
    });
    await tick();

    // Wave BP: Incoming torpedo inside PDC ring shows range + In PDC Range badge
    const torpAlert = screen.getByLabelText("incoming torpedo alert");
    expect(torpAlert.textContent).toContain("12.0 km");
    expect(torpAlert.textContent).toContain("In PDC Range (1)");

    // Wave BQ: Overshoot Risk intercept advisory. B-007: its button is open only when the
    // server says so, and this frame says nothing
    const interceptAdv = screen.getByLabelText("space intercept maneuver advisory");
    expect(interceptAdv.textContent).toContain("Overshoot Risk (+150 m/s)");
    expect((screen.getByRole("button", { name: "Match Velocity" }) as HTMLButtonElement).disabled).toBe(true);

    // Wave BR: Stealth EMCON in combat warns and offers 1-click Combat Sensors switch
    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      emcon: "ghost",
      hull_pct: 80,
      heat_permille: 200,
      delta_v_mps: 300,
      pdc_mode: "AUTO",
      fire: {
        lock_id: "raider_1",
        lock: { id: "raider_1", label: "Raider", range_m: 14_000, facet: "rear" },
        mounts: [
          { id: "laser_port", family: "laser", state: "ready", ready_in_ms: 0, mode: "offense" },
        ],
      },
    });
    await tick();
    expect(screen.getByLabelText("space emcon posture advisory").textContent).toBe(
      "Stealth Emcon in Combat",
    );
    await fireEvent.click(screen.getByRole("button", { name: "Combat Sensors" }));
    expect(sent).toContain("+helm/emcon combat");
    // Restore original snapshot for remaining assertions
    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      emcon: "combat",
      hull_pct: 22,
      heat_permille: 910,
      delta_v_mps: 75,
      pdc_mode: "AUTO",
      yaw_deg: 90,
      pitch_deg: 0,
      roll_deg: 0,
      speed_mps: 180,
      prograde_bearing_deg: 92,
      prograde_pitch_deg: 0,
      fire: {
        lock_id: "raider_1",
        lock: { id: "raider_1", label: "Raider", range_m: 14_000, facet: "rear" },
        mounts: [
          { id: "laser_port", family: "laser", state: "ready", ready_in_ms: 0, mode: "offense" },
        ],
      },
    });
    await tick();

    // Wave BM + Review B-09/B-30: Disabled derelict salvage opportunity bar (no invalid Match Derelict; Tow requires hard-dock clamp)
    const salvageBar = screen.getByLabelText("salvageable derelict opportunity");
    expect(salvageBar.textContent).toContain("Derelict Adrift: Freighter Hulk");
    expect(screen.queryByRole("button", { name: "Match Derelict" })).toBeNull();
    await fireEvent.click(screen.getByRole("button", { name: "Lock Derelict" }));
    expect(sent).toContain("+tac/lock hulk_7");
    await fireEvent.click(screen.getByRole("button", { name: "Approach Derelict" }));
    expect(sent).toContain("+helm/approach hulk_7");
    // Wave DT: Orbital contact pills display 3D bearing readout
    expect(screen.getByLabelText("bearing for raider_1").textContent).toContain("000°");
    expect((screen.getByRole("button", { name: "Tow Salvage" }) as HTMLButtonElement).disabled).toBe(true);
    app.tacsim.spaceClampedDerelict = "hulk_7";
    await tick();
    await fireEvent.click(screen.getByRole("button", { name: "Tow Salvage" }));
    expect(sent).toContain("+helm/tow hulk_7");

    // Wave BN: Orbital contact Range vs Threat sort toggle
    const sortToggle = screen.getByLabelText("toggle orbital contact sort");
    expect(sortToggle.textContent).toBe("Sort: Range");
    await fireEvent.click(sortToggle);
    await tick();
    expect(sortToggle.textContent).toBe("Sort: Threat");

    expect(screen.getByLabelText("ship prograde alignment").textContent).toBe("Prograde");
    // Wave DU + DW: Ship combat vitals bar displays 1-click EMCON posture cycle button
    const emconBtn = screen.getByLabelText("ship emcon posture");
    expect(emconBtn.textContent).toBe("Emcon: Combat");
    await fireEvent.click(emconBtn);
    expect(sent).toContain("+helm/emcon ghost");
    const tacStrip = screen.getByLabelText("space fire control and mounts");
    expect(tacStrip.textContent).toContain("+150 m/s");
    expect(tacStrip.textContent).toContain("T-1m 33s");
    expect(tacStrip.textContent).toContain("Burn 1.0G");
    expect(screen.getByLabelText("spinal target alignment").textContent).toBe("Off-Target 90°");
    await fireEvent.click(screen.getByRole("button", { name: /Aim Nose \(000° \+0°\)/ }));
    expect(sent).toContain("+helm/heading 0,0");

    const shipAlerts = screen.getByLabelText("critical ship combat alerts");
    expect(shipAlerts.textContent).toContain("Hull Critical");
    expect(shipAlerts.textContent).toContain("Thermal Overload");
    expect(shipAlerts.textContent).toContain("Low Delta-V");
    await fireEvent.click(screen.getByRole("button", { name: "Cut Thrust (0%)" }));
    expect(sent).toContain("+helm/thrust 0");

    await fireEvent.click(screen.getByRole("button", { name: "Keys ?" }));
    await tick();
    const spaceKeys = screen.getByLabelText("space combat keyboard shortcuts");
    expect(spaceKeys.textContent).toContain("Beam");
    expect(spaceKeys.textContent).toContain("Dampeners");

    // Wave DV: Locked target pill displays live 3D vertical altitude delta when above/below ship plane
    app.picture.observeSpaceHolotank({
      range_km: 100,
      pdc_range_km: 18,
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        { id: "raider_1", label: "Raider", kind: "ship", relation: "hostile", locked: true, x_km: 14, y_km: 0, z_km: 8 },
      ],
    });
    await tick();
    expect(screen.getByLabelText("space fire control and mounts").textContent).toContain("▲8.0k");

    // Wave DY + Review B-06: Inside a space bubble, 3D vertical evasion burn buttons emit directional `+helm/thrust`
    await fireEvent.click(screen.getByRole("button", { name: "Evade Up" }));
    expect(sent).toContain("+helm/thrust 500,up");
    await fireEvent.click(screen.getByRole("button", { name: "Evade Down" }));
    expect(sent).toContain("+helm/thrust 500,down");

    // Wave EE: Torpedo salvo controls display live magazine count and disable when dry
    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      seated: true,
      emcon: "combat",
      fire: {
        lock_id: "raider_1",
        lock: { id: "raider_1", label: "Raider", range_m: 14_000, facet: "rear" },
        mounts: [
          { id: "tube_port", family: "tubes", state: "ready", ready_in_ms: 0, rounds: 6, rounds_max: 12 },
        ],
      },
    });
    await tick();
    expect(screen.getByLabelText("torpedo magazine rounds").textContent).toBe("6/12");
    const launchTorpBtn = screen.getByRole("button", { name: "Launch Torpedo" }) as HTMLButtonElement;
    expect(launchTorpBtn.disabled).toBe(false);
    expect(launchTorpBtn.getAttribute("data-dry")).toBe("false");

    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      seated: true,
      emcon: "combat",
      fire: {
        lock_id: "raider_1",
        lock: { id: "raider_1", label: "Raider", range_m: 14_000, facet: "rear" },
        mounts: [
          { id: "tube_port", family: "tubes", state: "empty", ready_in_ms: 0, rounds: 0, rounds_max: 12 },
        ],
      },
    });
    await tick();
    expect(screen.getByLabelText("torpedo magazine rounds").textContent).toBe("Dry");
    expect(launchTorpBtn.disabled).toBe(true);
    expect(launchTorpBtn.getAttribute("data-dry")).toBe("true");

    // Wave EF: Dual-mode laser split badge and active mode button highlights
    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      seated: true,
      emcon: "combat",
      pdc_mode: "AUTO",
      fire: {
        lock_id: "raider_1",
        lock: { id: "raider_1", label: "Raider", range_m: 14_000, facet: "rear" },
        mounts: [
          { id: "laser_p", family: "laser", state: "ready", ready_in_ms: 0, mode: "offense" },
          { id: "laser_s", family: "laser", state: "ready", ready_in_ms: 0, mode: "offense" },
          { id: "laser_d", family: "laser", state: "ready", ready_in_ms: 0, mode: "defense" },
        ],
      },
    });
    await tick();
    expect(screen.getByLabelText("dual-mode laser allocation").textContent).toBe("2 Off / 1 Def");
    expect(screen.getByRole("button", { name: "Auto Point Defense" }).classList.contains("active")).toBe(true);
    expect(screen.getByRole("button", { name: "Laser Offense" }).classList.contains("active")).toBe(false);
    expect(screen.getByRole("button", { name: "Laser Defense" }).classList.contains("active")).toBe(false);

    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      seated: true,
      emcon: "combat",
      pdc_mode: "MAN",
      fire: {
        lock_id: "raider_1",
        lock: { id: "raider_1", label: "Raider", range_m: 14_000, facet: "rear" },
        mounts: [
          { id: "laser_p", family: "laser", state: "ready", ready_in_ms: 0, mode: "defense" },
        ],
      },
    });
    await tick();
    expect(screen.getByLabelText("dual-mode laser allocation").textContent).toBe("1 Def");
    expect(screen.getByRole("button", { name: "Laser Defense" }).classList.contains("active")).toBe(true);
    expect(screen.getByRole("button", { name: "Auto Point Defense" }).classList.contains("active")).toBe(false);

    // Wave EG: Spinal railgun slug badge and dry disable
    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      seated: true,
      emcon: "combat",
      fire: {
        lock_id: "raider_1",
        lock: { id: "raider_1", label: "Raider", range_m: 14_000, facet: "rear" },
        mounts: [
          { id: "rail_spine", family: "spinal", state: "ready", ready_in_ms: 0, rounds: 4, rounds_max: 8 },
        ],
      },
    });
    await tick();
    expect(screen.getByLabelText("spinal railgun slugs").textContent).toBe("4/8");
    const railBtn = screen.getByRole("button", { name: "Fire Railgun" }) as HTMLButtonElement;
    expect(railBtn.disabled).toBe(false);
    expect(railBtn.getAttribute("data-dry")).toBe("false");

    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      seated: true,
      emcon: "combat",
      fire: {
        lock_id: "raider_1",
        lock: { id: "raider_1", label: "Raider", range_m: 14_000, facet: "rear" },
        mounts: [
          { id: "rail_spine", family: "spinal", state: "empty", ready_in_ms: 0, rounds: 0, rounds_max: 8 },
        ],
      },
    });
    await tick();
    expect(screen.getByLabelText("spinal railgun slugs").textContent).toBe("Dry");
    expect(railBtn.disabled).toBe(true);
    expect(railBtn.getAttribute("data-dry")).toBe("true");

    // Wave EH: Point-defense rotary drum ammo badge
    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      seated: true,
      emcon: "combat",
      pdc_mode: "AUTO",
      fire: {
        lock_id: "raider_1",
        lock: { id: "raider_1", label: "Raider", range_m: 14_000, facet: "rear" },
        mounts: [
          { id: "pdc_dorsal", family: "point_defence", state: "ready", ready_in_ms: 0, rounds: 400, rounds_max: 800 },
        ],
      },
    });
    await tick();
    expect(screen.getByLabelText("point defense ammo").textContent).toBe("400/800");

    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      seated: true,
      emcon: "combat",
      pdc_mode: "AUTO",
      fire: {
        lock_id: "raider_1",
        lock: { id: "raider_1", label: "Raider", range_m: 14_000, facet: "rear" },
        mounts: [
          { id: "pdc_dorsal", family: "point_defence", state: "empty", ready_in_ms: 0, rounds: 0, rounds_max: 800 },
        ],
      },
    });
    await tick();
    expect(screen.getByLabelText("point defense ammo").textContent).toBe("Dry");

    // Wave EI: Beam laser live offense readiness badge beside Fire Beam
    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      seated: true,
      emcon: "combat",
      fire: {
        lock_id: "raider_1",
        lock: { id: "raider_1", label: "Raider", range_m: 14_000, facet: "rear" },
        mounts: [
          { id: "laser_p", family: "laser", state: "ready", ready_in_ms: 0, mode: "offense" },
          { id: "laser_s", family: "laser", state: "ready", ready_in_ms: 0, mode: "offense" },
        ],
      },
    });
    await tick();
    const beamBadge = screen.getByLabelText("beam laser readiness");
    expect(beamBadge.textContent).toBe("2 Rdy");
    expect(beamBadge.getAttribute("data-tone")).toBe("ready");

    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      seated: true,
      emcon: "combat",
      fire: {
        lock_id: "raider_1",
        lock: { id: "raider_1", label: "Raider", range_m: 14_000, facet: "rear" },
        mounts: [
          { id: "laser_p", family: "laser", state: "ready", ready_in_ms: 0, mode: "defense" },
        ],
      },
    });
    await tick();
    expect(screen.getByLabelText("beam laser readiness").textContent).toBe("Def Only");
    expect(screen.getByLabelText("beam laser readiness").getAttribute("data-tone")).toBe("warn");

    // Wave EJ: Space thrust preset buttons highlight active live throttle notch
    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      seated: true,
      emcon: "combat",
      thrust_permille: 750,
      fire: { lock_id: "raider_1", lock: { id: "raider_1", label: "Raider", range_m: 14_000, facet: "rear" }, mounts: [] },
    });
    await tick();
    const btn75 = screen.getByRole("button", { name: "75%" });
    const btn0 = screen.getByRole("button", { name: "0%" });
    expect(btn75.classList.contains("active")).toBe(true);
    expect(btn75.getAttribute("aria-pressed")).toBe("true");
    expect(btn0.classList.contains("active")).toBe(false);

    // Wave EK: Cycling spinal railgun & torpedo tubes append countdown suffix onto ammo badges
    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      seated: true,
      emcon: "combat",
      fire: {
        lock_id: "raider_1",
        lock: { id: "raider_1", label: "Raider", range_m: 14_000, facet: "rear" },
        mounts: [
          { id: "rail_spine", family: "spinal", state: "cycling", ready_in_ms: 2200, rounds: 4, rounds_max: 8 },
          { id: "tube_port", family: "tubes", state: "cycling", ready_in_ms: 3500, rounds: 6, rounds_max: 12 },
        ],
      },
    });
    await tick();
    expect(screen.getByLabelText("spinal railgun slugs").textContent).toBe("4/8 · 2.2s");
    expect(screen.getByLabelText("torpedo magazine rounds").textContent).toBe("6/12 · 3.5s");

    // Wave EL: Space Fire Control header surfaces live asteroid-belt mining laser & drone sortie telemetry
    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      seated: true,
      emcon: "combat",
      mining: { matched_rock: "R1", active_drones: 2, laser: { rock: "R1" } },
      fire: { lock_id: "raider_1", lock: { id: "raider_1", label: "Raider", range_m: 14_000, facet: "rear" }, mounts: [] },
    });
    await tick();
    expect(screen.getByLabelText("space mining telemetry").textContent).toBe("Laser R1 · 2 Drones");

    // Wave EM: Space 5-Band Armor Roll buttons highlight live ship bank angle
    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      seated: true,
      emcon: "combat",
      roll_deg: -88,
      fire: { lock_id: "raider_1", lock: { id: "raider_1", label: "Raider", range_m: 14_000, facet: "rear" }, mounts: [] },
    });
    await tick();
    const rollNeg = screen.getByRole("button", { name: "Roll -90°" });
    const levelBtn = screen.getByRole("button", { name: "Level 0°" });
    expect(rollNeg.classList.contains("active")).toBe(true);
    expect(rollNeg.getAttribute("aria-pressed")).toBe("true");
    expect(levelBtn.classList.contains("active")).toBe(false);

    // Wave EN: Space Spinal Slew Zero button highlights when attitude is aligned to (0°, 0°)
    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      seated: true,
      emcon: "combat",
      yaw_deg: 358,
      pitch_deg: 2,
      fire: { lock_id: "raider_1", lock: { id: "raider_1", label: "Raider", range_m: 14_000, facet: "rear" }, mounts: [] },
    });
    await tick();
    const zeroBtn = screen.getByRole("button", { name: "Zero" });
    expect(zeroBtn.classList.contains("active")).toBe(true);
    expect(zeroBtn.getAttribute("aria-pressed")).toBe("true");

    // Wave EO: Space Align Pro and Flip Retro buttons highlight active flight vector alignment
    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      seated: true,
      emcon: "combat",
      yaw_deg: 270,
      pitch_deg: 0,
      speed_mps: 160,
      prograde_bearing_deg: 90,
      prograde_pitch_deg: 0,
      fire: { lock_id: "raider_1", lock: { id: "raider_1", label: "Raider", range_m: 14_000, facet: "rear" }, mounts: [] },
    });
    await tick();
    const retroBtn = screen.getByRole("button", { name: "Flip Retro" });
    const proBtn = screen.getByRole("button", { name: "Align Pro" });
    expect(retroBtn.classList.contains("active")).toBe(true);
    expect(retroBtn.getAttribute("aria-pressed")).toBe("true");
    expect(proBtn.classList.contains("active")).toBe(false);

    // Wave EP: Space Aim Nose button highlights when nose is on bore with locked contact
    app.picture.observeSpaceHolotank({
      range_km: 100,
      pdc_range_km: 18,
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        { id: "raider_1", label: "Raider", kind: "ship", relation: "hostile", locked: true, x_km: 14, y_km: 0, z_km: 0 },
      ],
    });
    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      seated: true,
      emcon: "combat",
      yaw_deg: 2,
      pitch_deg: 0,
      fire: { lock_id: "raider_1", lock: { id: "raider_1", label: "Raider", range_m: 14_000, facet: "rear" }, mounts: [] },
    });
    await tick();
    const aimBtn = screen.getByRole("button", { name: /Aim Nose \(000° \+0°\)/ });
    expect(aimBtn.classList.contains("active")).toBe(true);
    expect(aimBtn.getAttribute("data-aligned")).toBe("true");

    // Wave EQ: Space Doctrine presets highlight when live EMCON + PDC/thrust match Battle Stations or Silent Running
    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      seated: true,
      emcon: "combat",
      pdc_mode: "AUTO",
      thrust_permille: 500,
      fire: { lock_id: "raider_1", lock: { id: "raider_1", label: "Raider", range_m: 14_000, facet: "rear" }, mounts: [] },
    });
    await tick();
    const battleBtn = screen.getByRole("button", { name: "Battle Stations" });
    const silentBtn = screen.getByRole("button", { name: "Silent Running" });
    expect(battleBtn.classList.contains("active")).toBe(true);
    expect(battleBtn.getAttribute("aria-pressed")).toBe("true");
    expect(silentBtn.classList.contains("active")).toBe(false);

    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      seated: true,
      emcon: "ghost",
      pdc_mode: "OFF",
      thrust_permille: 0,
      fire: { lock_id: "raider_1", lock: { id: "raider_1", label: "Raider", range_m: 14_000, facet: "rear" }, mounts: [] },
      combat: [
        combatRow(1),
        combatRow(2, {
          kind: "intercept",
          arm: "torpedo",
          shooter: rowShip("raider_1", "Raider"),
          target: OWN_SHIP,
          stopped_by: "point_defense",
          text: "Your ship's point defense stopped a torpedo from Raider.",
        }),
      ],
    });
    await tick();
    expect(battleBtn.classList.contains("active")).toBe(false);
    expect(silentBtn.classList.contains("active")).toBe(true);
    expect(silentBtn.getAttribute("aria-pressed")).toBe("true");

    // Wave ER: Space Engagement Log category filter tabs (All / Weapons / PDC / Alerts)
    app.tacsim.observeSys("Target lock acquired on `raider_1`");
    await tick();
    const logGroup = screen.getByRole("group", { name: "filter space combat log" });
    const feedEl = screen.getByLabelText("naval combat engagement feed");
    expect(feedEl.textContent).toContain("A laser shot from your ship hit Raider.");
    expect(feedEl.textContent).toContain("point defense stopped a torpedo");
    const pdcFilterBtn = Array.from(logGroup.querySelectorAll("button")).find((b) =>
      b.textContent?.startsWith("PDC"),
    )!;
    await fireEvent.click(pdcFilterBtn);
    await tick();
    expect(pdcFilterBtn.classList.contains("active")).toBe(true);
    expect(feedEl.textContent).toContain("point defense stopped a torpedo");
    expect(feedEl.textContent).not.toContain("A laser shot from your ship hit Raider.");

    // Wave ES: Decoupled free-flight state highlights from the cockpit frame
    const lock = { id: "raider_1", label: "Raider", range_m: 14_000, facet: "rear" };
    const flight = { seated: true, emcon: "ghost", fire: { lock_id: "raider_1", lock, mounts: [] } };
    app.tacsim.observeSpaceCockpit({ ...flight, mode: "free_flight" });
    await tick();
    const decoupledBtn = screen.getByRole("button", { name: "Decoupled" });
    expect(decoupledBtn.classList.contains("active")).toBe(true);
    expect(decoupledBtn.getAttribute("aria-pressed")).toBe("true");
    app.tacsim.observeSpaceCockpit({ ...flight, mode: "docked" });
    await tick();
    expect(screen.getByRole("button", { name: "Decouple" }).classList.contains("active")).toBe(false);

    // Wave ET: Space Vitals thermal margin % readout & 1-click Cool (0%) action when heat >= 75% while thrusting
    const fight = {
      picket: { hailed: true, pending: null },
      seated: true,
      emcon: "combat",
      hull_pct: 90,
      heat_permille: 840,
      thrust_permille: 500,
      delta_v_mps: 1100,
      pdc_mode: "AUTO",
      fire: { lock_id: "raider_1", lock: { id: "raider_1", label: "Raider", range_m: 14_000, facet: "rear" }, mounts: [] },
    };
    app.tacsim.observeSpaceCockpit(fight);
    await tick();
    const vitalsBar = screen.getByLabelText("ship combat vitals");
    expect(vitalsBar.textContent).toContain("Heat 84% (16% left)");
    const coolBtn = screen.getByRole("button", { name: "cut thrust to cool ship" });
    sent.length = 0;
    await fireEvent.click(coolBtn);
    expect(sent).toContain("+helm/thrust 0");

    // Wave EU: Space Salvage Tow active state badge + button highlight from the cockpit frame
    const hulk = { hull_id: "#42", name: "Drifter" };
    app.tacsim.observeSpaceCockpit({ ...fight, tow: hulk, clamp: hulk });
    await tick();
    expect(screen.getByLabelText("active salvage tow").textContent).toBe("Tow #42");
    const towBtn = screen.getByRole("button", { name: "Tow #42" });
    const relBtn = screen.getByRole("button", { name: "Release Tow" });
    expect(towBtn.classList.contains("active")).toBe(true);
    expect(relBtn.classList.contains("danger")).toBe(true);
    app.tacsim.observeSpaceCockpit({ ...fight, tow: null, clamp: null });
    await tick();
    expect(screen.queryByLabelText("active salvage tow")).toBeNull();
    expect(screen.getByRole("button", { name: "Attach Tow" }).classList.contains("active")).toBe(false);
    expect(relBtn.classList.contains("danger")).toBe(false);

    // Wave EV: Space Free-Flight Autopilot active destination highlight from the cockpit frame
    const helm = { seat: "command", assigned: false, guidance: null, autopilot: null };
    app.tacsim.observeSpaceCockpit({ ...fight, bridge: { ...helm, autopilot: "Ceres Freeport" } });
    await tick();
    const apBtn = screen.getByRole("button", { name: "Autopilot: Ceres Freeport" });
    expect(apBtn.classList.contains("active")).toBe(true);
    expect(apBtn.getAttribute("aria-pressed")).toBe("true");
    app.tacsim.observeSpaceCockpit({ ...fight, mode: "docked", bridge: helm });
    await tick();
    expect(screen.getByRole("button", { name: "Autopilot" }).classList.contains("active")).toBe(false);

    // Wave EW: Space Bridge Station active seat badge & 1-click Vacate (+helm/station off)
    // A captain who holds the command only because nobody else does has no station to vacate.
    expect(screen.getByLabelText("active bridge station").textContent).toBe("Seat: Command");
    expect(screen.queryByRole("button", { name: "Vacate" })).toBeNull();
    app.tacsim.observeSpaceCockpit({ ...fight, bridge: { ...helm, seat: "tactical", assigned: true } });
    await tick();
    expect(screen.getByLabelText("active bridge station").textContent).toBe("Seat: Tactical");
    const vacateBtn = screen.getByRole("button", { name: "Vacate" });
    sent.length = 0;
    await fireEvent.click(vacateBtn);
    expect(sent).toContain("+helm/station off");
    // No station: the server refuses every order, so the bridge offers none.
    app.tacsim.observeSpaceCockpit({ ...fight, bridge: null });
    await tick();
    expect(screen.getByLabelText("active bridge station").textContent).toBe("Seat: None");
    expect((screen.getByRole("button", { name: "Ahead 50%" }) as HTMLButtonElement).disabled).toBe(true);
    app.tacsim.observeSpaceCockpit(fight);
    await tick();
    expect(screen.queryByLabelText("active bridge station")).toBeNull();

    // Wave EX: Space Vitals live incoming/outbound torpedo TTI badges
    app.picture.observeSpaceHolotank({
      range_km: 100,
      pdc_range_km: 18,
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        { id: "raider_1", label: "Raider", kind: "ship", relation: "hostile", locked: true, x_km: 20, y_km: 0, z_km: 0 },
      ],
      torpedoes: [
        { id: "t_in_1", relation: "hostile", x_km: 8, y_km: 0, z_km: 0, target_x_km: 0, target_y_km: 0, target_z_km: 0, tti_s: 9 },
        { id: "t_out_1", relation: "friend", x_km: 5, y_km: 0, z_km: 0, target_x_km: 20, target_y_km: 0, target_z_km: 0, tti_s: 14 },
      ],
    });
    await tick();
    expect(screen.getByLabelText("incoming torpedo vitals").textContent).toBe("In 1 Torp (9s)");
    expect(screen.getByLabelText("outbound torpedo vitals").textContent).toBe("Out 1 (14s)");

    // Wave EY: Fire Beam button disables when all lasers are locked to Defense mode
    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      seated: true,
      emcon: "combat",
      fire: {
        lock_id: "raider_1",
        lock: { id: "raider_1", label: "Raider", range_m: 14_000, facet: "rear" },
        mounts: [{ id: "laser_p", family: "laser", state: "ready", ready_in_ms: 0, mode: "defense" }],
      },
    });
    await tick();
    const beamBtn = screen.getByRole("button", { name: "Fire Beam" }) as HTMLButtonElement;
    expect(beamBtn.disabled).toBe(true);
    expect(beamBtn.getAttribute("data-blocked")).toBe("true");

    // Wave EZ: Locked target inside PDC ring surfaces In PDC pill beside strike band diagram
    expect(screen.getByLabelText("locked target in pdc range").textContent).toBe("In PDC");
    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      seated: true,
      emcon: "combat",
      fire: {
        lock_id: "raider_1",
        lock: { id: "raider_1", label: "Raider", range_m: 28_000, facet: "rear" },
        mounts: [{ id: "laser_p", family: "laser", state: "ready", ready_in_ms: 0, mode: "defense" }],
      },
    });
    await tick();
    expect(screen.queryByLabelText("locked target in pdc range")).toBeNull();

    // Wave FA: Next Target button disables when sole contact is already locked and enables with target metadata when another contact exists
    const nextBtn = screen.getByLabelText("cycle next orbital target") as HTMLButtonElement;
    expect(nextBtn.disabled).toBe(true);
    app.picture.observeSpaceHolotank({
      range_km: 100,
      pdc_range_km: 18,
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        { id: "raider_1", label: "Raider", kind: "ship", relation: "hostile", locked: true, x_km: 20, y_km: 0, z_km: 0 },
        { id: "raider_2", label: "Viper", kind: "ship", relation: "hostile", x_km: 30, y_km: 0, z_km: 0 },
      ],
    });
    await tick();
    expect(nextBtn.disabled).toBe(false);
    expect(nextBtn.getAttribute("data-next-target")).toBe("raider_2");
    expect(nextBtn.title).toContain("Viper");

    // Wave FB: 5-band strike diagram surfaces tactical armor/drive exposure callout
    const bandAdvice = screen.getByLabelText("active strike band advice");
    expect(bandAdvice.textContent).toBe("Drive / Aft Exposed");
    expect(bandAdvice.classList.contains("exposed")).toBe(true);

    // Wave FC: Release Tow disables without active tow
    const relTowGuardBtn = screen.getByRole("button", { name: "Release Tow" }) as HTMLButtonElement;
    expect(relTowGuardBtn.disabled).toBe(true);
    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      seated: true,
      emcon: "combat",
      fire: {
        mounts: [{ id: "laser_p", family: "laser", state: "ready", ready_in_ms: 0, mode: "offense" }],
      },
    });
    await tick();

    // Wave FD: Combat Burn controls disable when ship delta-V reaches 0 m/s
    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      seated: true,
      emcon: "combat",
      delta_v_mps: 0,
      fire: {
        mounts: [{ id: "laser_p", family: "laser", state: "ready", ready_in_ms: 0, mode: "offense" }],
      },
    });
    await tick();
    const sprintBtn = screen.getByRole("button", { name: "Ahead 50%" }) as HTMLButtonElement;
    expect(sprintBtn.disabled).toBe(true);
    expect(sprintBtn.getAttribute("data-dry-dv")).toBe("true");
    // Wave FE: Non-zero thrust presets also disable at 0 m/s dV while 0% remains available
    expect((screen.getByRole("button", { name: "50%" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "0%" }) as HTMLButtonElement).disabled).toBe(false);
    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      seated: true,
      emcon: "combat",
      delta_v_mps: 450,
      fire: {
        mounts: [{ id: "laser_p", family: "laser", state: "ready", ready_in_ms: 0, mode: "offense" }],
      },
    });
    await tick();
    expect(sprintBtn.disabled).toBe(false);
    expect((screen.getByRole("button", { name: "50%" }) as HTMLButtonElement).disabled).toBe(false);

    // Wave FF: Salvo multiplier buttons disable when exceeding remaining torpedoes, and Claim Seat disables for active seat
    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      seated: true,
      emcon: "combat",
      fire: {
        lock_id: "raider_1",
        lock: { id: "raider_1", label: "Raider", range_m: 15_000, facet: "front" },
        mounts: [{ id: "tube_1", family: "tubes", state: "ready", ready_in_ms: 0, rounds: 2, rounds_max: 8 }],
      },
    });
    await tick();
    expect((screen.getByRole("button", { name: "x1" }) as HTMLButtonElement).disabled).toBe(false);
    expect((screen.getByRole("button", { name: "x2" }) as HTMLButtonElement).disabled).toBe(false);
    expect((screen.getByRole("button", { name: "x4" }) as HTMLButtonElement).disabled).toBe(true);

    app.tacsim.spaceBridgeSeat = "command";
    await tick();
    expect((screen.getByRole("button", { name: "Claim Seat" }) as HTMLButtonElement).disabled).toBe(true);

    // Wave FG: Laser Offense/Defense disable on non-laser mount loadouts and expose aria-pressed
    expect((screen.getByRole("button", { name: "Laser Offense" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Laser Defense" }) as HTMLButtonElement).disabled).toBe(true);
    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      seated: true,
      emcon: "combat",
      pdc_mode: "AUTO",
      fire: {
        lock_id: "raider_1",
        lock: { id: "raider_1", label: "Raider", range_m: 15_000, facet: "front" },
        mounts: [{ id: "laser_p", family: "laser", state: "ready", ready_in_ms: 0, mode: "offense" }],
      },
    });
    await tick();
    const laserOffBtn = screen.getByRole("button", { name: "Laser Offense" }) as HTMLButtonElement;
    expect(laserOffBtn.disabled).toBe(false);
    expect(laserOffBtn.getAttribute("aria-pressed")).toBe("true");
    expect(screen.getByRole("button", { name: "Auto Point Defense" }).getAttribute("aria-pressed")).toBe("true");

    // Wave FH: Space center reticle appends [In PDC] when locked target lies within PDC range
    app.tacsim.orbitalCruiseView = true;
    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      seated: true,
      emcon: "combat",
      yaw_deg: 90,
      pitch_deg: 0,
      pdc_mode: "AUTO",
      fire: {
        lock_id: "raider_1",
        lock: { id: "raider_1", label: "Raider", range_m: 12_000, facet: "rear" },
        mounts: [{ id: "laser_p", family: "laser", state: "ready", ready_in_ms: 0, mode: "offense" }],
      },
    });
    await tick();
    expect(screen.getByLabelText("space flight center reticle").textContent).toContain("[In PDC]");

    // Wave FJ: Orbital contact roster flags hostiles inside PDC range & highlights Lock Hostile when already locked
    app.tacsim.orbitalCruiseView = false;
    app.picture.observeSpaceHolotank({
      range_km: 100,
      pdc_range_km: 18,
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        { id: "raider_1", label: "Raider", kind: "ship", relation: "hostile", locked: true, x_km: 12, y_km: 0, z_km: 0 },
        { id: "raider_2", label: "Viper", kind: "ship", relation: "hostile", x_km: 30, y_km: 0, z_km: 0 },
      ],
    });
    await tick();
    const pdcBadge = screen.getByLabelText("contact raider_1 inside pdc range");
    expect(pdcBadge.textContent).toBe("In PDC");
    expect(pdcBadge.closest("button")?.getAttribute("data-in-pdc")).toBe("true");
    expect(screen.queryByLabelText("contact raider_2 inside pdc range")).toBeNull();
    const lockHostileBtn = screen.getByRole("button", { name: /^Lock Hostile \(/i });
    expect(lockHostileBtn.classList.contains("active")).toBe(true);
    expect(lockHostileBtn.getAttribute("aria-pressed")).toBe("true");

    // Wave FK: Offensive mount rows disable when cycling/too_hot/past_reach and laser mode toggle disables when down
    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      seated: true,
      emcon: "combat",
      pdc_mode: "AUTO",
      fire: {
        lock_id: "raider_1",
        lock: { id: "raider_1", label: "Raider", range_m: 12_000, facet: "rear" },
        mounts: [
          { id: "laser_hot", family: "laser", state: "too_hot", ready_in_ms: 0, mode: "offense" },
          { id: "laser_def", family: "laser", state: "ready", ready_in_ms: 0, mode: "defense" },
          { id: "laser_down", family: "laser", state: "down", ready_in_ms: 0, mode: "offense" },
          { id: "rail_cyc", family: "spinal", state: "cycling", ready_in_ms: 2400, rounds: 8, rounds_max: 12 },
        ],
      },
    });
    await tick();
    const mountFireBtns = [...document.querySelectorAll("button.mount-fire-btn")] as HTMLButtonElement[];
    expect(mountFireBtns).toHaveLength(4);
    expect(mountFireBtns[0]?.disabled).toBe(true); // too_hot offensive laser
    expect(mountFireBtns[1]?.disabled).toBe(false); // defense laser switches to offense
    expect(mountFireBtns[2]?.disabled).toBe(true); // down laser
    expect(mountFireBtns[3]?.disabled).toBe(true); // cycling railgun
    const defModeBtn = screen.getByLabelText("Switch laser_def laser mode") as HTMLButtonElement;
    expect(defModeBtn.disabled).toBe(false);
    expect(defModeBtn.getAttribute("aria-pressed")).toBe("true");
    const downModeBtn = screen.getByLabelText("Switch laser_down laser mode") as HTMLButtonElement;
    expect(downModeBtn.disabled).toBe(true);

    // Wave FL: Customs Picket Heave To (0%) disables when throttle is already 0% and Copy Log exposes aria-pressed
    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      seated: true,
      emcon: "standard",
      thrust_permille: 0,
      fire: {
        mounts: [{ id: "laser_p", family: "laser", state: "ready", ready_in_ms: 0, mode: "offense" }],
      },
    });
    await tick();
    const heaveToBtn = screen.getByRole("button", { name: "Heave To (0%)" }) as HTMLButtonElement;
    expect(heaveToBtn.disabled).toBe(true);
    expect(heaveToBtn.classList.contains("active")).toBe(true);
    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      seated: true,
      emcon: "standard",
      thrust_permille: 500,
      fire: {
        mounts: [{ id: "laser_p", family: "laser", state: "ready", ready_in_ms: 0, mode: "offense" }],
      },
    });
    await tick();
    expect(heaveToBtn.disabled).toBe(false);
    const copyLogBtn = screen.getByLabelText("copy naval combat engagement log") as HTMLButtonElement;
    expect(copyLogBtn.getAttribute("aria-pressed")).toBe("false");
    await refuseOneCopy(copyLogBtn);
    expect(copyLogBtn.getAttribute("aria-pressed")).toBe("false");
    await fireEvent.click(copyLogBtn);
    await vi.waitFor(() => expect(copyLogBtn.getAttribute("aria-pressed")).toBe("true"));

    // Wave FM: Incoming torpedo alert strip disables All Lasers Defense without lasers, disables Evade Burn at 0 dV, and marks active states
    app.picture.observeSpaceHolotank({
      range_km: 100,
      pdc_range_km: 18,
      contacts: [{ id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 }],
      torpedoes: [{ id: "t_fm", x_km: 10, y_km: 0, z_km: 0, target_x_km: 0, target_y_km: 0, target_z_km: 0 }],
    });
    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      seated: true,
      emcon: "combat",
      pdc_mode: "AUTO",
      delta_v_mps: 0,
      fire: {
        mounts: [{ id: "tube_1", family: "tubes", state: "ready", ready_in_ms: 0, rounds: 4, rounds_max: 8 }],
      },
    });
    await tick();
    const torpBar = screen.getByLabelText("incoming torpedo alert");
    const torpBtns = [...torpBar.querySelectorAll("button")] as HTMLButtonElement[];
    const torpDefBtn = torpBtns.find((b) => b.textContent?.trim() === "All Lasers Defense")!;
    const torpAutoBtn = torpBtns.find((b) => b.textContent?.trim() === "Auto Point Defense")!;
    const torpEvadeBtn = torpBtns.find((b) => b.textContent?.trim() === "Evade Burn")!;
    expect(torpDefBtn.disabled).toBe(true);
    expect(torpAutoBtn.getAttribute("aria-pressed")).toBe("true");
    expect(torpEvadeBtn.disabled).toBe(true);
    expect(torpEvadeBtn.getAttribute("data-dry-dv")).toBe("true");

    // Wave FO: Salvage opportunity bar highlights Lock Derelict & Tow Salvage when locked/towing that derelict
    app.picture.observeSpaceHolotank({
      range_km: 100,
      pdc_range_km: 18,
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        { id: "#42", label: "Drifter", kind: "derelict", relation: "neutral", locked: true, x_km: 8, y_km: 0, z_km: 0 },
      ],
    });
    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      seated: true,
      emcon: "standard",
      fire: {
        lock_id: "#42",
        mounts: [{ id: "laser_p", family: "laser", state: "ready", ready_in_ms: 0, mode: "offense" }],
      },
      tow: { hull_id: "#42", name: "Drifter", contact_id: "#42" },
    });
    await tick();
    const lockDerelictBtn = screen.getByRole("button", { name: "Lock Derelict" });
    const towSalvageBtn = screen.getByRole("button", { name: "Tow Salvage" });
    expect(lockDerelictBtn.classList.contains("active")).toBe(true);
    expect(lockDerelictBtn.getAttribute("aria-pressed")).toBe("true");
    expect(towSalvageBtn.classList.contains("active")).toBe(true);
    expect(towSalvageBtn.getAttribute("aria-pressed")).toBe("true");

    // Wave FP: Space vitals PDC toggle & EMCON posture row expose aria-pressed
    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      seated: true,
      emcon: "combat",
      pdc_mode: "AUTO",
      hull_pct: 90,
      heat_permille: 200,
      fire: {
        mounts: [{ id: "laser_p", family: "laser", state: "ready", ready_in_ms: 0, mode: "offense" }],
      },
    });
    await tick();
    const svPdcBtn = screen.getByRole("button", { name: "PDC Auto" });
    expect(svPdcBtn.getAttribute("aria-pressed")).toBe("true");
    const emconCombatBtn = screen.getByRole("button", { name: "Combat" });
    const emconGhostBtn = screen.getByRole("button", { name: "Ghost" });
    expect(emconCombatBtn.getAttribute("aria-pressed")).toBe("true");
    expect(emconGhostBtn.getAttribute("aria-pressed")).toBe("false");

    // Wave FQ: Orbital mining collar CTA exposes aria-pressed and data-collar-state
    app.picture.observeSpaceHolotank({
      range_km: 50,
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        { id: "ROCK_FQ", label: "Silicate Vein", kind: "rock", x_km: 1.2, y_km: 0, z_km: 0 },
      ],
    });
    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      seated: true,
      emcon: "standard",
      mining: { matched_rock: "ROCK_FQ", approaching_rock: null, active_drones: 1, laser_rock: null },
      fire: { mounts: [] },
    });
    await tick();
    const collarHud = screen.getByLabelText("orbital mining collar reticle");
    const collarCta = collarHud.querySelector("button.oc-cta") as HTMLButtonElement;
    expect(collarCta.getAttribute("aria-pressed")).toBe("true");
    expect(collarCta.getAttribute("data-collar-state")).toBe("matched");

    // Wave FR: Space torpedo salvo size buttons & Aim/Lead Nose buttons expose aria-pressed
    app.tacsim.orbitalCruiseView = false;
    app.picture.spaceHolotankData = {
      range_km: 100,
      pdc_range_km: 15,
      attitude_deg: 0,
      pitch_deg: 0,
      lock: "raider_fr",
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0, vx_kms: 0, vy_kms: 0, vz_kms: 0 },
        { id: "raider_fr", label: "Corsair", kind: "ship", relation: "hostile", locked: true, x_km: 20, y_km: 0, z_km: 0, vx_kms: 0, vy_kms: 0.5, vz_kms: 0 },
      ],
    };
    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      seated: true,
      emcon: "combat",
      yaw_deg: 0,
      pitch_deg: 0,
      fire: {
        lock_id: "raider_fr",
        lock: { id: "raider_fr", label: "Corsair", range_m: 20000, facet: "bow" },
        mounts: [
          { id: "tube_1", family: "torpedo", rounds: 4, state: "ready" },
          { id: "rail_1", family: "railgun", rounds: 6, state: "ready", flight_ms: 8000 },
        ],
      },
    });
    await tick();
    const x1Btn = screen.getByRole("button", { name: "x1" }) as HTMLButtonElement;
    const x2Btn = screen.getByRole("button", { name: "x2" }) as HTMLButtonElement;
    expect(x1Btn.getAttribute("aria-pressed")).toBe("true");
    expect(x2Btn.getAttribute("aria-pressed")).toBe("false");
    await fireEvent.click(x2Btn);
    await tick();
    expect(x2Btn.getAttribute("aria-pressed")).toBe("true");
    expect(x1Btn.getAttribute("aria-pressed")).toBe("false");
    const aimNoseBtn = screen.getByRole("button", { name: /^Aim Nose/i }) as HTMLButtonElement;
    const leadNoseBtn = screen.getByLabelText("slew nose to ballistic lead solution") as HTMLButtonElement;
    expect(aimNoseBtn.getAttribute("aria-pressed")).toBe("true");
    expect(leadNoseBtn.getAttribute("aria-pressed")).toBe("false");

    // Wave FS: Exterior 3D Orbital Transit HUD surfaces combat threat badge & 1-click Battle Stations switch
    app.tacsim.orbitalCruiseView = true;
    app.picture.spaceHolotankData = {
      range_km: 100,
      pdc_range_km: 15,
      lock: "raider_fr",
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        { id: "raider_fr", label: "Corsair", kind: "ship", relation: "hostile", locked: true, x_km: 20, y_km: 0, z_km: 0 },
      ],
      torpedoes: [
        { id: "torp_fs", x_km: 8, y_km: 0, z_km: 0, vx_kms: -1, vy_kms: 0, vz_kms: 0, target_x_km: 0, target_y_km: 0, target_z_km: 0, tti_s: 8 },
      ],
    };
    await tick();
    const cruiseAlert = screen.getByLabelText("orbital transit combat alert");
    expect(cruiseAlert.textContent).toContain("Incoming Torp (1)");
    const cruiseBattleBtn = screen.getByLabelText("switch to bridge combat visor") as HTMLButtonElement;
    await fireEvent.click(cruiseBattleBtn);
    await tick();
    expect(app.tacsim.orbitalCruiseView).toBe(false);

    // Wave FT: Bridge Holo Zoom toggle button exposes aria-pressed state
    app.tacsim.seatedAtBridgeHelm = false;
    app.tacsim.physicalLocationKey = "bridge";
    app.tacsim.serverShipCompartment = "bridge";
    await tick();
    const holoZoomBtn = screen.getByRole("button", { name: /^Holo Zoom:/i }) as HTMLButtonElement;
    expect(holoZoomBtn.getAttribute("aria-pressed")).toBe("false");
    await fireEvent.click(holoZoomBtn);
    await tick();
    expect(holoZoomBtn.getAttribute("aria-pressed")).toBe("true");

    // Wave FU: Space Approach/Match/Dock dry-dV guards + orbital contact filter/sort/pill aria-pressed states
    app.tacsim.seatedAtBridgeHelm = true;
    app.tacsim.orbitalCruiseView = false;
    app.picture.spaceHolotankData = {
      range_km: 100,
      pdc_range_km: 15,
      lock: "raider_fu",
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        { id: "raider_fu", label: "Corsair", kind: "ship", relation: "hostile", locked: true, x_km: 12, y_km: 0, z_km: 0 },
        { id: "hulk_fu", label: "Drifter Hulk", kind: "derelict", relation: "neutral", x_km: -10, y_km: 4, z_km: 0 },
      ],
    };
    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      seated: true,
      emcon: "combat",
      hull_pct: 90,
      delta_v_mps: 0,
      fire: {
        lock_id: "raider_fu",
        lock: { id: "raider_fu", label: "Corsair", range_m: 12000, facet: "rear" },
        mounts: [],
      },
    });
    await tick();
    expect((screen.getByRole("button", { name: "Approach Lock" }) as HTMLButtonElement).disabled).toBe(true);
    expect(screen.queryByLabelText("match velocity with locked target")).toBeNull();
    expect((screen.getByRole("button", { name: "Dock Lock" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Approach Derelict" }) as HTMLButtonElement).disabled).toBe(true);
    expect(screen.queryByRole("button", { name: "Match Derelict" })).toBeNull();
    expect((screen.getByRole("button", { name: "Dock Derelict" }) as HTMLButtonElement).disabled).toBe(true);

    const ctAllBtn = screen.getByRole("button", { name: "All" }) as HTMLButtonElement;
    const ctHostileBtn = screen.getByRole("button", { name: "Hostiles" }) as HTMLButtonElement;
    const ctSortBtn = screen.getByLabelText("toggle orbital contact sort") as HTMLButtonElement;
    expect(ctAllBtn.getAttribute("aria-pressed")).toBe("true");
    expect(ctHostileBtn.getAttribute("aria-pressed")).toBe("false");
    const beforeSortPressed = ctSortBtn.getAttribute("aria-pressed");
    expect(beforeSortPressed).toMatch(/^(true|false)$/);
    const lockedPill = document.querySelector("button.contact-pill.locked") as HTMLButtonElement;
    expect(lockedPill?.getAttribute("aria-pressed")).toBe("true");
    await fireEvent.click(ctSortBtn);
    await tick();
    expect(ctSortBtn.getAttribute("aria-pressed")).toBe(beforeSortPressed === "true" ? "false" : "true");
    deck.unmount();
  }, 20_000);

  it("Wave DP: 3D holotank status banner surfaces derelict hulk count and inbound/outbound torpedo split", () => {
    const ceres = parseNeighborhoodPack(
      readRepoContent("atlas/neighborhood.ceres_freeport.json"),
      "neighborhood.ceres_freeport",
    );
    const dray = parseShipUnitJson(readRepoContent("units/dray.json"), "tacsim.unit.dray");
    const canvas = document.createElement("canvas");
    const stage = new TacsimStage3D(canvas, {
      onSendCommand: vi.fn(),
      onInteractableTriggered: vi.fn(),
      onFocusedPromptChanged: vi.fn(),
      onPhysicalLocationChanged: vi.fn(),
      isUiBlockingInput: () => false,
    });
    try {
      stage.syncWorldState({
        stationPack: ceres,
        shipTemplate: dray,
        isAboardShip: true,
        serverStationRoomEntry: null,
        serverShipCompartment: "bridge",
        ambient: decodeTacsimRoomAmbient(null),
        visibleActors: [],
        actorSpeech: {},
        actorComposing: {},
        roomMarkers: [],
        stowageCargoKg: 0,
        holotankData: {
          range_km: 100,
          pdc_range_km: 15,
          contacts: [
            { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
            { id: "raider_dp", label: "Corsair", kind: "ship", relation: "hostile", locked: true, x_km: 25, y_km: 0, z_km: 0 },
            { id: "hulk_dp", kind: "derelict", relation: "neutral", x_km: -15, y_km: 10, z_km: 0 },
          ],
          torpedoes: [
            { id: "t_in", x_km: 8, y_km: 0, z_km: 0, target_x_km: 0, target_y_km: 0, target_z_km: 0 },
            { id: "t_out", x_km: 4, y_km: 0, z_km: 0, target_x_km: 25, target_y_km: 0, target_z_km: 0 },
          ],
        },
      });
      const statusText = (stage as unknown as { holotankStatusBanner?: { lastText: string } })
        .holotankStatusBanner?.lastText;
      expect(statusText).toContain("1 Foe");
      expect(statusText).toContain("1 Hulk");
      expect(statusText).toContain("Lock Corsair");
      expect(statusText).toContain("2 Torps (1 In/1 Out)");
      expect(statusText).toContain("[PDC Alert]");
    } finally {
      stage.dispose();
    }
  });

  it("Wave FW: surfaces incoming torpedo TTI badge on Space Helm & Orbital Cruise bottom action bar slots", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.isAboardShip = true;
    app.tacsim.seatedAtBridgeHelm = true;
    app.tacsim.orbitalCruiseView = true;
    app.picture.spaceHolotankData = {
      range_km: 100,
      pdc_range_km: 15,
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        { id: "raider_fw", label: "Corsair", kind: "ship", relation: "hostile", x_km: 24, y_km: 0, z_km: 0 },
      ],
      torpedoes: [
        { id: "torp_fw", x_km: 12, y_km: 0, z_km: 0, vx_kms: -1, vy_kms: 0, vz_kms: 0, target_x_km: 0, target_y_km: 0, target_z_km: 0, tti_s: 9 },
      ],
    };
    const deck = render(TacsimSceneDeck, { props: { app, onCmd: vi.fn() } });
    await tick();

    const bar = screen.getByLabelText("unified context action bar");
    expect(bar.textContent).toContain("T-9s");
    app.tacsim.orbitalCruiseView = false;
    await tick();
    expect(bar.textContent).toContain("T-9s");
    deck.unmount();
  });

  it("Wave GB: disables Space Autopilot & rock approach pills on 0 dV and exposes Emcon aria-pressed", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 772,
      name: "Drift Kestrel — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#77",
        hull_name: "Drift Kestrel",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.tacsim.orbitalCruiseView = false;
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 92,
      heat_permille: 200,
      delta_v_mps: 0,
      emcon: "combat",
      fire: {
        mounts: [
          { id: "laser_port", family: "laser", state: "ready", ready_in_ms: 0, mode: "offense" },
        ],
      },
    });
    app.picture.observeSpaceHolotank({
      range_km: 100,
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        { id: "raider_gb", label: "Corsair", kind: "ship", relation: "hostile", x_km: 18, y_km: 0, z_km: 0 },
      ],
      rocks: [{ id: "ore_gb", label: "Silicate", x_km: -12, y_km: 0, z_km: 0 }],
    });
    const deck = render(TacsimSceneDeck, { props: { app, onCmd: vi.fn() } });
    await tick();

    const emconBtn = screen.getByLabelText("ship emcon posture");
    expect(emconBtn.getAttribute("aria-pressed")).toBe("true");
    const apBtn = screen.getByRole("button", { name: "Autopilot" }) as HTMLButtonElement;
    expect(apBtn.disabled).toBe(true);
    expect(apBtn.getAttribute("data-dry-dv")).toBe("true");
    const pills = [...document.querySelectorAll("button.contact-pill")] as HTMLButtonElement[];
    const rockPill = pills.find((b) => b.textContent?.includes("Silicate"));
    const shipPill = pills.find((b) => b.textContent?.includes("Corsair"));
    expect(rockPill?.disabled).toBe(true);
    expect(shipPill?.disabled).toBe(false);
    deck.unmount();
  });

  it("Wave GD: 3D Bridge Holotank plaque surfaces locked [In PDC] and inbound torpedo T-Xs countdown", () => {
    const ceres = parseNeighborhoodPack(
      readRepoContent("atlas/neighborhood.ceres_freeport.json"),
      "neighborhood.ceres_freeport",
    );
    const dray = parseShipUnitJson(readRepoContent("units/dray.json"), "tacsim.unit.dray");
    const canvas = document.createElement("canvas");
    const stage = new TacsimStage3D(canvas, {
      onSendCommand: vi.fn(),
      onInteractableTriggered: vi.fn(),
      onFocusedPromptChanged: vi.fn(),
      onPhysicalLocationChanged: vi.fn(),
      isUiBlockingInput: () => false,
    });
    try {
      stage.syncWorldState({
        stationPack: ceres,
        shipTemplate: dray,
        isAboardShip: true,
        serverStationRoomEntry: null,
        serverShipCompartment: "bridge",
        ambient: decodeTacsimRoomAmbient(null),
        visibleActors: [],
        actorSpeech: {},
        actorComposing: {},
        roomMarkers: [],
        stowageCargoKg: 0,
        holotankData: {
          range_km: 100,
          pdc_range_km: 15,
          contacts: [
            { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
            { id: "raider_gd", label: "Corsair", kind: "ship", relation: "hostile", locked: true, x_km: 10, y_km: 0, z_km: 0 },
          ],
          torpedoes: [
            { id: "t_gd", x_km: 8, y_km: 0, z_km: 0, target_x_km: 0, target_y_km: 0, target_z_km: 0, tti_s: 7 },
          ],
        },
      });
      const statusText = (stage as unknown as { holotankStatusBanner?: { lastText: string } })
        .holotankStatusBanner?.lastText;
      expect(statusText).toContain("Lock Corsair [In PDC]");
      expect(statusText).toContain("T-7s");
      expect(statusText).toContain("[PDC Alert]");
    } finally {
      stage.dispose();
    }
  });

  it("Wave GG: orbital mining collar Match Velocity and Run Picket disable at 0 dV while Extract Ore and Submit Inspection remain enabled", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 774,
      name: "Drift Kestrel — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#77",
        hull_name: "Drift Kestrel",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.tacsim.orbitalCruiseView = false;
    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      seated: true,
      hull_pct: 92,
      heat_permille: 200,
      delta_v_mps: 0,
      thrust_permille: 300,
      emcon: "combat",
      mining: { approaching_rock: "A" },
      fire: {
        mounts: [
          { id: "laser_port", family: "laser", state: "ready", ready_in_ms: 0, mode: "offense" },
        ],
      },
    });
    app.picture.observeSpaceHolotank({
      range_km: 100,
      contacts: [{ id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 }],
      rocks: [{ id: "A", spectral: "M-type", range_m: 1400, rel_speed_mps: 2.0, x_km: 1.4, y_km: 0, z_km: 0 }],
    });

    const deck = render(TacsimSceneDeck, { props: { app, onCmd: vi.fn() } });
    await tick();

    const collarBtn = document.querySelector(".orbital-collar-hud button.oc-cta") as HTMLButtonElement | null;
    expect(collarBtn).not.toBeNull();
    expect(collarBtn?.textContent?.trim()).toBe("Match Velocity");
    expect(collarBtn?.disabled).toBe(true);
    expect(collarBtn?.getAttribute("data-dry-dv")).toBe("true");

    const runBtns = screen.getAllByRole("button", { name: "Run Picket" }) as HTMLButtonElement[];
    const submitBtn = screen.getByRole("button", { name: "Submit Inspection" }) as HTMLButtonElement;
    expect(runBtns.length).toBeGreaterThanOrEqual(2);
    for (const runBtn of runBtns) {
      expect(runBtn.disabled).toBe(true);
      expect(runBtn.getAttribute("data-dry-dv")).toBe("true");
    }
    expect(submitBtn.disabled).toBe(false);

    // Matched rock switches CTA to Extract Ore which stays enabled even at 0 dV
    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      seated: true,
      hull_pct: 92,
      heat_permille: 200,
      delta_v_mps: 0,
      thrust_permille: 0,
      emcon: "combat",
      mining: { matched_rock: "A" },
      fire: {
        mounts: [
          { id: "laser_port", family: "laser", state: "ready", ready_in_ms: 0, mode: "offense" },
        ],
      },
    });
    await tick();
    const extractBtn = document.querySelector(".orbital-collar-hud button.oc-cta") as HTMLButtonElement | null;
    expect(extractBtn?.textContent?.trim()).toBe("Extract Ore");
    expect(extractBtn?.disabled).toBe(false);
    deck.unmount();
  });

  it("Wave GI: Space Bridge firing solution and intercept advisory CTAs disable at 0 dV while Switch Offense remains active", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 775,
      name: "Drift Kestrel — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#77",
        hull_name: "Drift Kestrel",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.tacsim.orbitalCruiseView = false;
    app.picture.observeSpaceHolotank({
      range_km: 100,
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0, vx_kms: 0.25, vy_kms: 0, vz_kms: 0 },
        { id: "raider_gi", label: "Corsair", kind: "ship", relation: "hostile", locked: true, x_km: 12, y_km: 0, z_km: 0, vx_kms: 0, vy_kms: 0, vz_kms: 0 },
      ],
    });
    // Past reach + high closing overshoot: advice with no button (B-007), whatever the dV
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 92,
      heat_permille: 200,
      delta_v_mps: 0,
      thrust_permille: 0,
      emcon: "combat",
      fire: {
        lock_id: "raider_gi",
        lock: { id: "raider_gi", label: "Corsair", range_m: 12_000, facet: "front" },
        mounts: [
          { id: "laser_port", family: "laser", state: "past_reach", ready_in_ms: 0, mode: "offense" },
        ],
      },
    });
    const deck = render(TacsimSceneDeck, { props: { app, onCmd: vi.fn() } });
    await tick();

    expect(screen.getByLabelText("space weapon firing solution").textContent).toBe("Past Reach · Close Range");
    expect(screen.getByLabelText("space intercept maneuver advisory").textContent).toContain("Overshoot Risk");
    for (const name of ["Close Intercept", "Match Velocity"]) {
      expect((screen.getByRole("button", { name }) as HTMLButtonElement).disabled, name).toBe(true);
    }

    // Defense-only laser advisory Switch Offense (+tac/pdc offense) stays enabled even at 0 m/s dV
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 92,
      heat_permille: 200,
      delta_v_mps: 0,
      thrust_permille: 0,
      emcon: "combat",
      fire: {
        lock_id: "raider_gi",
        lock: { id: "raider_gi", label: "Corsair", range_m: 30_000, facet: "front" },
        mounts: [
          { id: "laser_port", family: "laser", state: "ready", ready_in_ms: 0, mode: "defense" },
        ],
      },
    });
    await tick();
    const switchBtn = screen.getByRole("button", { name: "Switch Offense" }) as HTMLButtonElement;
    expect(switchBtn.disabled).toBe(false);
    deck.unmount();
  });

  it("Wave GJ: Space naval impact triggers hit/kill hitmarker & 3D impact burst, and critical alert Cut Thrust disables at 0% throttle", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 776,
      name: "Drift Kestrel — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#77",
        hull_name: "Drift Kestrel",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.tacsim.orbitalCruiseView = false;
    const flying = {
      seated: true,
      hull_pct: 92,
      heat_permille: 200,
      delta_v_mps: 0,
      thrust_permille: 0,
      emcon: "combat",
      fire: {
        mounts: [
          { id: "laser_port", family: "laser", state: "ready", ready_in_ms: 0, mode: "offense" },
        ],
      },
    };
    app.tacsim.observeSpaceCockpit(flying);
    const deck = render(TacsimSceneDeck, { props: { app, onCmd: vi.fn() } });
    await tick();

    // Critical alert bar Cut Thrust (0%) disables when throttle is already 0%
    const cutBtn = screen.getByRole("button", { name: "Cut Thrust (0%)" }) as HTMLButtonElement;
    expect(cutBtn.disabled).toBe(true);

    // B-117: an approach to a wreck is an order, not a hit, and flashes nothing
    app.tacsim.observeSys(
      "Braking approach ordered toward disabled derelict `Hulk` (#42) (burned 12 kg reaction mass; standing order `thrust` rev 3).",
    );
    await tick();
    expect(app.tacsim.lastSpaceCombatPulse).toBeNull();
    expect(screen.queryByLabelText("space naval impact hitmarker")).toBeNull();

    // Q-53-16: the row of a hit shows the hitmarker. A hit on the player's own ship shows none.
    const taken = combatRow(1, { shooter: rowShip("raider_1", "Raider"), target: OWN_SHIP, section: "drive" });
    app.tacsim.observeSpaceCockpit({ ...flying, combat: [taken] });
    await tick();
    expect(screen.queryByLabelText("space naval impact hitmarker")).toBeNull();
    app.tacsim.observeSpaceCockpit({ ...flying, combat: [taken, combatRow(2)] });
    await tick();
    const hitEl = screen.getByLabelText("space naval impact hitmarker");
    expect(hitEl.getAttribute("data-hitmarker")).toBe("hit");

    // A ship put out of the fight upgrades the hitmarker
    app.tacsim.observeSpaceCockpit({ ...flying, combat: [taken, combatRow(2), combatRow(3), combatRow(4, { kind: "disabled" })] });
    await tick();
    expect(screen.getByLabelText("space naval impact hitmarker").getAttribute("data-hitmarker")).toBe("kill");

    deck.unmount();
  });

  it("Wave GL: Space Keys ? legend lists Backspace Abort & Ctrl+K Palette, and Backspace aborts active 6-DOF docking", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 777,
      name: "Drift Kestrel — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#77",
        hull_name: "Drift Kestrel",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.tacsim.orbitalCruiseView = false;
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 95,
      heat_permille: 150,
      delta_v_mps: 240,
      emcon: "standard",
      fire: {
        mounts: [
          { id: "laser_gl", family: "laser", state: "ready", ready_in_ms: 0, mode: "offense" },
        ],
      },
    });
    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    await fireEvent.click(screen.getByRole("button", { name: "Keys ?" }));
    await tick();
    const keysStrip = screen.getByLabelText("space combat keyboard shortcuts").textContent ?? "";
    expect(keysStrip).toContain("Ctrl+K");
    expect(keysStrip).toContain("Backspace");
    expect(keysStrip).toContain("Abort");

    // Active 6-DOF docking: pressing Backspace dispatches +helm/dock abort
    const helmSpy = vi.spyOn(app, "helm");
    app.picture.observeSpaceDocking({
      active: true,
      session_id: "dock.gl.deck",
      target_label: "Ceres Berth 3",
      start_pose: { dx_mm: 0, dy_mm: 0, dz_mm: 2000, vz_mmps: 200 },
    });
    await tick();
    helmSpy.mockClear();
    onCmd.mockClear();
    await fireEvent.keyDown(window, { key: "Backspace" });
    expect(
      helmSpy.mock.calls.some((c) => c[0] === "+helm/dock abort") ||
        onCmd.mock.calls.some((c) => c[0] === "+helm/dock abort"),
    ).toBe(true);

    deck.unmount();
  });

  it("Wave GM: Bridge 3D Holo-Tank animates beam/PDC/impact pulses without altering holotankContactsGroup cardinality", () => {
    const ceres = parseNeighborhoodPack(
      readRepoContent("atlas/neighborhood.ceres_freeport.json"),
      "neighborhood.ceres_freeport",
    );
    const dray = parseShipUnitJson(readRepoContent("units/dray.json"), "tacsim.unit.dray");
    const canvas = document.createElement("canvas");
    const stage = new TacsimStage3D(canvas, {
      onSendCommand: vi.fn(),
      onInteractableTriggered: vi.fn(),
      onFocusedPromptChanged: vi.fn(),
      onPhysicalLocationChanged: vi.fn(),
      isUiBlockingInput: () => false,
    });
    try {
      stage.syncWorldState({
        stationPack: ceres,
        shipTemplate: dray,
        isAboardShip: true,
        serverStationRoomEntry: null,
        serverShipCompartment: "bridge",
        ambient: decodeTacsimRoomAmbient(null),
        visibleActors: [],
        actorSpeech: {},
        actorComposing: {},
        roomMarkers: [],
        stowageCargoKg: 0,
        holotankData: {
          range_km: 100,
          pdc_range_km: 15,
          lock: "raider_gm",
          contacts: [
            { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
            { id: "raider_gm", label: "Corsair", kind: "ship", relation: "hostile", locked: true, x_km: 12, y_km: 4, z_km: 0 },
          ],
        },
      });
      const beforeState = stage.getHolotankCombatVfxStateForTest();
      const contactsBefore = beforeState.contactsChildCount;
      expect(contactsBefore).toBeGreaterThan(0);
      expect(beforeState.lockedPosTracked).toBe(true);
      expect(beforeState.beamVisible).toBe(false);

      stage.triggerOrbitalWeaponPulse("railgun");
      stage.triggerOrbitalWeaponPulse("pdc");
      stage.triggerOrbitalWeaponPulse("impact", true);
      const active = stage.getHolotankCombatVfxStateForTest();
      expect(active.beamVisible).toBe(true);
      expect(active.pdcVisible).toBe(true);
      expect(active.impactVisible).toBe(true);
      expect(active.impactIsKill).toBe(true);
      expect(active.contactsChildCount).toBe(contactsBefore);

      stage.stepHolotankCombatVfxForTest(2.0);
      const after = stage.getHolotankCombatVfxStateForTest();
      expect(after.beamVisible).toBe(false);
      expect(after.pdcVisible).toBe(false);
      expect(after.impactVisible).toBe(false);
    } finally {
      stage.dispose();
    }
  });

  it("Wave GQ: Space Bridge auto-clamps torpedo salvo size when rounds drop and disables zero-round ready mounts", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 778,
      name: "Drift Kestrel — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#77",
        hull_name: "Drift Kestrel",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.tacsim.orbitalCruiseView = false;
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 90,
      heat_permille: 180,
      delta_v_mps: 200,
      emcon: "combat",
      fire: {
        lock_id: "raider_gq",
        mounts: [
          { id: "tube_gq", family: "tubes", state: "ready", ready_in_ms: 0, rounds: 4, rounds_max: 4 },
          { id: "rail_gq", family: "spinal", state: "ready", ready_in_ms: 0, rounds: 0, rounds_max: 8 },
        ],
      },
    });
    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    // Zero-round spinal mount disables primary fire button even when state reports ready
    const mountBtns = [...document.querySelectorAll("button.mount-fire-btn")] as HTMLButtonElement[];
    const railBtn = mountBtns.find((b) => b.textContent?.includes("rail_gq"));
    expect(railBtn?.disabled).toBe(true);

    // Select x4 salvo when 4 torpedoes available, then drop magazine to 1 -> auto-clamps to x1!
    const x4Btn = screen.getByRole("button", { name: "x4" }) as HTMLButtonElement;
    const x1Btn = screen.getByRole("button", { name: "x1" }) as HTMLButtonElement;
    await fireEvent.click(x4Btn);
    await tick();
    expect(x4Btn.getAttribute("aria-pressed")).toBe("true");

    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 90,
      heat_permille: 180,
      delta_v_mps: 200,
      emcon: "combat",
      fire: {
        lock_id: "raider_gq",
        mounts: [
          { id: "tube_gq", family: "tubes", state: "ready", ready_in_ms: 0, rounds: 1, rounds_max: 4 },
        ],
      },
    });
    await tick();
    expect(x4Btn.disabled).toBe(true);
    expect(x1Btn.getAttribute("aria-pressed")).toBe("true");
    onCmd.mockClear();
    await fireEvent.click(screen.getByRole("button", { name: "Launch Torpedo" }));
    expect(onCmd).toHaveBeenCalledWith("+tac/torp raider_gq");

    deck.unmount();
  });

  it("Wave GT: Space Bridge disables Fire Beam, Fire Railgun, and Launch Torpedo when past_reach, too_hot, or down and re-enables on cycling/ready", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 779,
      name: "Drift Kestrel — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#77",
        hull_name: "Drift Kestrel",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.tacsim.orbitalCruiseView = false;
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 88,
      heat_permille: 420,
      delta_v_mps: 210,
      emcon: "combat",
      fire: {
        lock_id: "raider_gt",
        mounts: [
          { id: "laser_gt", family: "laser", mode: "offense", state: "past_reach", ready_in_ms: 0 },
          { id: "rail_gt", family: "spinal", state: "too_hot", ready_in_ms: 0, rounds: 5, rounds_max: 8 },
          { id: "tube_gt", family: "tubes", state: "past_reach", ready_in_ms: 0, rounds: 4, rounds_max: 6 },
        ],
      },
    });
    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    const beamBtn = screen.getByRole("button", { name: "Fire Beam" }) as HTMLButtonElement;
    const railBtn = screen.getByRole("button", { name: "Fire Railgun" }) as HTMLButtonElement;
    const torpBtn = screen.getByRole("button", { name: "Launch Torpedo" }) as HTMLButtonElement;
    expect(beamBtn.disabled).toBe(true);
    expect(beamBtn.title).toBe("Target past beam reach");
    expect(screen.getByLabelText("beam laser readiness").textContent).toBe("Far");
    expect(railBtn.disabled).toBe(true);
    expect(railBtn.getAttribute("data-blocked")).toBe("true");
    expect(railBtn.title).toBe("Spinal railgun too hot");
    expect(torpBtn.disabled).toBe(true);
    expect(torpBtn.getAttribute("data-blocked")).toBe("true");
    expect(torpBtn.title).toBe("Target past torpedo reach");

    // Transition to cycling/ready -> buttons unlock cleanly
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 88,
      heat_permille: 200,
      delta_v_mps: 210,
      emcon: "combat",
      fire: {
        lock_id: "raider_gt",
        mounts: [
          { id: "laser_gt", family: "laser", mode: "offense", state: "ready", ready_in_ms: 0 },
          { id: "rail_gt", family: "spinal", state: "cycling", ready_in_ms: 1900, rounds: 5, rounds_max: 8 },
          { id: "tube_gt", family: "tubes", state: "ready", ready_in_ms: 0, rounds: 4, rounds_max: 6 },
        ],
      },
    });
    await tick();
    expect(beamBtn.disabled).toBe(false);
    expect(railBtn.disabled).toBe(false);
    expect(torpBtn.disabled).toBe(false);

    deck.unmount();
  });

  it("Wave GV: Space Bridge surfaces 0 dV badge and [Towed] derelict marker in orbital contacts row and fixes Release Tow tooltip", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 780,
      name: "Drift Kestrel — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#77",
        hull_name: "Drift Kestrel",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.tacsim.orbitalCruiseView = false;
    app.picture.observeSpaceHolotank({
      range_km: 80,
      contacts: [
        { id: "self", you: true, x_km: 0, y_km: 0, z_km: 0 },
        { id: "hulk_gv", label: "Drifter", kind: "derelict", relation: "neutral", x_km: 5, y_km: 0, z_km: 0 },
      ],
    });
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 90,
      heat_permille: 180,
      delta_v_mps: 0,
      emcon: "combat",
      fire: {
        lock_id: "hulk_gv",
        mounts: [{ id: "laser_gv", family: "laser", mode: "offense", state: "ready", ready_in_ms: 0 }],
      },
    });
    app.tacsim.spaceTowTarget = "#55";
    app.tacsim.spaceTowContact = "hulk_gv";
    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    expect(screen.getByLabelText("propellant exhausted warning").textContent).toBe("0 dV");
    const contactsRow = screen.getByLabelText("orbital contact selector");
    expect(contactsRow.textContent).toContain("Drifter [Derelict] [Towed]");
    const releaseTowBtn = screen.getByRole("button", { name: "Release Tow" }) as HTMLButtonElement;
    expect(releaseTowBtn.disabled).toBe(false);
    expect(releaseTowBtn.title).toBe("+helm/tow release");

    deck.unmount();
  });

  it("Wave GX: Space Bridge displays Ordnance Dry solution pill and suppresses In PDC pill on locked derelicts", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 781,
      name: "Drift Kestrel — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#77",
        hull_name: "Drift Kestrel",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.tacsim.orbitalCruiseView = false;
    app.picture.observeSpaceHolotank({
      range_km: 80,
      pdc_range_km: 15,
      lock: "812",
      contacts: [
        { id: "self", you: true, x_km: 0, y_km: 0, z_km: 0 },
        { id: "812", label: "Drifter", kind: "derelict", relation: "neutral", x_km: 6, y_km: 0, z_km: 0 },
      ],
    });
    app.tacsim.observeSpaceCockpit({
      seated: true,
      yaw_deg: 0,
      pitch_deg: 0,
      hull_pct: 92,
      heat_permille: 160,
      delta_v_mps: 250,
      emcon: "combat",
      fire: {
        lock_id: "812",
        lock: { id: "812", label: "Drifter", range_m: 6000, facet: "front" },
        mounts: [
          { id: "tube_gx", family: "tubes", state: "cycling", ready_in_ms: 2800, rounds: 0, rounds_max: 4 },
        ],
      },
    });
    app.tacsim.spaceTowTarget = "#812";
    app.tacsim.spaceTowContact = "812";
    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    const solPill = screen.getByLabelText("space weapon firing solution");
    expect(solPill.textContent).toBe("Ordnance Dry");
    expect(solPill.getAttribute("data-kind")).toBe("ordnance_dry");
    expect(screen.queryByLabelText("locked target in pdc range")).toBeNull();
    expect(screen.getByLabelText("orbital contact selector").textContent).toContain("Drifter [Derelict] [Towed]");

    app.tacsim.orbitalCruiseView = true;
    await tick();
    expect(screen.getByLabelText("space flight center reticle").textContent).not.toContain("[In PDC]");
    expect(screen.getByLabelText("space flight center reticle").textContent).toContain("Wpn Dry");

    deck.unmount();
  });

  it("Wave GZ: Space Engagement Log event pills with targetId click-to-lock and thermal Cut Thrust shows idle tooltip at 0%", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 782,
      name: "Drift Kestrel — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#77",
        hull_name: "Drift Kestrel",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.tacsim.orbitalCruiseView = false;
    app.tacsim.observeSpaceCockpit({
      seated: true,
      thrust_permille: 0,
      hull_pct: 90,
      heat_permille: 820,
      delta_v_mps: 200,
      emcon: "combat",
      fire: {
        lock_id: "raider_gz",
        lock: { id: "raider_gz", label: "Corsair", range_m: 12000, facet: "front" },
        mounts: [{ id: "laser_gz", family: "laser", mode: "offense", state: "too_hot", ready_in_ms: 0 }],
      },
      combat: [
        combatRow(1, { target: rowShip("raider_gz") }),
        combatRow(2, { kind: "launch", arm: "railgun", target: rowShip("corsair_2") }),
      ],
    });
    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    const cutBtn = screen.getByRole("button", { name: "Cut Thrust" }) as HTMLButtonElement;
    expect(cutBtn.disabled).toBe(true);
    expect(cutBtn.title).toBe("Throttle already at 0%");

    const lockEvBtn = screen.getByRole("button", { name: "Lock corsair_2 from Railgun event" }) as HTMLButtonElement;
    expect(lockEvBtn.getAttribute("aria-pressed")).toBe("false");
    await fireEvent.click(lockEvBtn);
    expect(onCmd).toHaveBeenCalledWith("+tac/lock corsair_2");

    const lockedEvBtn = screen.getByRole("button", { name: "Lock raider_gz from Laser Hit event" }) as HTMLButtonElement;
    expect(lockedEvBtn.getAttribute("aria-pressed")).toBe("true");

    deck.unmount();
  });

  it("Wave HB: Space Bridge mount chip shows Empty without cooldown bar or warn class when zero-round mount is cycling", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 783,
      name: "Drift Kestrel — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#77",
        hull_name: "Drift Kestrel",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.tacsim.orbitalCruiseView = false;
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 90,
      heat_permille: 200,
      delta_v_mps: 200,
      emcon: "combat",
      fire: {
        lock_id: "raider_hb",
        lock: { id: "raider_hb", label: "Corsair", range_m: 12000, facet: "front" },
        mounts: [
          { id: "tube_hb", family: "tubes", state: "cycling", ready_in_ms: 3400, rounds: 0, rounds_max: 4 },
        ],
      },
    });
    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    const fireBtn = deck.container.querySelector(".mount-fire-btn") as HTMLButtonElement;
    const chip = deck.container.querySelector(".mount-chip") as HTMLElement;
    expect(fireBtn.disabled).toBe(true);
    expect(fireBtn.title).toBe("tube_hb magazine is empty");
    expect(fireBtn.textContent).toContain("Empty");
    expect(fireBtn.textContent).not.toContain("Cycling");
    expect(chip.classList.contains("down")).toBe(true);
    expect(chip.classList.contains("warn")).toBe(false);
    expect(chip.querySelector(".mount-cd-bar")).toBeNull();
    expect(screen.getByLabelText("space weapon readiness summary").textContent).not.toContain("next");

    deck.unmount();
  });

  it("Wave HD: 3D Bridge Holotank omits [In PDC] for locked derelict/friendly and Bridge HUD shows Propellant Exhausted without Weak Band on derelict", async () => {
    const ceres = parseNeighborhoodPack(
      readRepoContent("atlas/neighborhood.ceres_freeport.json"),
      "neighborhood.ceres_freeport",
    );
    const dray = parseShipUnitJson(readRepoContent("units/dray.json"), "tacsim.unit.dray");
    const canvas = document.createElement("canvas");
    const stage = new TacsimStage3D(canvas, {
      onSendCommand: vi.fn(),
      onInteractableTriggered: vi.fn(),
      onFocusedPromptChanged: vi.fn(),
      onPhysicalLocationChanged: vi.fn(),
      isUiBlockingInput: () => false,
    });
    try {
      stage.syncWorldState({
        stationPack: ceres,
        shipTemplate: dray,
        isAboardShip: true,
        serverStationRoomEntry: null,
        serverShipCompartment: "bridge",
        ambient: decodeTacsimRoomAmbient(null),
        visibleActors: [],
        actorSpeech: {},
        actorComposing: {},
        roomMarkers: [],
        stowageCargoKg: 0,
        holotankData: {
          range_km: 100,
          pdc_range_km: 15,
          contacts: [
            { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
            { id: "hulk_hd", label: "Drifter", kind: "derelict", relation: "neutral", locked: true, x_km: 6, y_km: 0, z_km: 0 },
          ],
        },
      });
      const statusText = (stage as unknown as { holotankStatusBanner?: { lastText: string } })
        .holotankStatusBanner?.lastText;
      expect(statusText).toContain("Lock Drifter");
      expect(statusText).not.toContain("[In PDC]");
    } finally {
      stage.dispose();
    }

    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 784,
      name: "Drift Kestrel — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#77",
        hull_name: "Drift Kestrel",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.tacsim.orbitalCruiseView = false;
    app.picture.spaceHolotankData = {
      range_km: 80,
      pdc_range_km: 15,
      lock: "hulk_hd",
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        { id: "hulk_hd", label: "Drifter", kind: "derelict", relation: "neutral", x_km: 6, y_km: 0, z_km: 0 },
      ],
    };
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 90,
      heat_permille: 200,
      delta_v_mps: 0,
      emcon: "standard",
      fire: {
        lock_id: "hulk_hd",
        lock: { id: "hulk_hd", label: "Drifter", range_m: 6000, facet: "rear" },
        mounts: [
          { id: "rail_hd", family: "spinal", state: "too_hot", ready_in_ms: 0, rounds: 0, rounds_max: 6 },
        ],
      },
    });
    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    const alertBar = screen.getByLabelText("critical ship combat alerts");
    expect(alertBar.textContent).toContain("Propellant Exhausted");
    expect(alertBar.textContent).toContain("Ordnance Dry");
    expect(alertBar.textContent).not.toContain("Mounts Hot");
    expect(screen.queryByLabelText("space intercept maneuver advisory")).toBeNull();

    deck.unmount();
  });

  it("Wave HF: Space Bridge suppresses Alpha Strike on locked derelict and badges Tactical action slot Dry/Down", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 785,
      name: "Drift Kestrel — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#77",
        hull_name: "Drift Kestrel",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.tacsim.orbitalCruiseView = false;
    app.picture.spaceHolotankData = {
      range_km: 80,
      pdc_range_km: 15,
      lock: "hulk_hf",
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        { id: "hulk_hf", label: "Drifter", kind: "derelict", relation: "neutral", x_km: 6, y_km: 0, z_km: 0 },
      ],
    };
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 90,
      heat_permille: 200,
      delta_v_mps: 200,
      emcon: "combat",
      fire: {
        lock_id: "hulk_hf",
        lock: { id: "hulk_hf", label: "Drifter", range_m: 6000, facet: "front" },
        mounts: [
          { id: "laser_hf", family: "laser", mode: "offense", state: "ready", ready_in_ms: 0 },
        ],
      },
    });
    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    // Locked derelict suppresses crimson Alpha Strike button and g hotkey
    expect(screen.queryByLabelText("fire alpha strike volley")).toBeNull();
    onCmd.mockClear();
    await fireEvent.keyDown(window, { key: "g" });
    expect(onCmd).not.toHaveBeenCalled();

    // All-dry ordnance badges Tactical action bar slot "Dry" (not "0/1")
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 90,
      heat_permille: 200,
      delta_v_mps: 200,
      emcon: "combat",
      fire: {
        mounts: [
          { id: "tube_hf", family: "tubes", state: "empty", ready_in_ms: 0, rounds: 0, rounds_max: 4 },
        ],
      },
    });
    await tick();
    const tacBtn = screen.getByRole("button", { name: /Tactical/i });
    expect(tacBtn.textContent).toContain("Dry");
    expect(tacBtn.textContent).not.toContain("0/1");

    deck.unmount();
  });

  it("Wave HJ: Space Bridge isolates hostile-tagged derelicts, hides strike band on non-threat lock, and guards Guidance at 0 dV", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 786,
      name: "Drift Kestrel — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#77",
        hull_name: "Drift Kestrel",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.tacsim.orbitalCruiseView = false;
    app.picture.spaceHolotankData = {
      range_km: 80,
      pdc_range_km: 15,
      lock: "hulk_hj",
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        { id: "hulk_hj", label: "Broken Raider", kind: "derelict", relation: "hostile", x_km: 5, y_km: 0, z_km: 0 },
        { id: "raider_hj", label: "Live Corsair", kind: "ship", relation: "hostile", x_km: 25, y_km: 0, z_km: 0 },
      ],
    };
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 90,
      heat_permille: 200,
      delta_v_mps: 0,
      emcon: "combat",
      fire: {
        lock_id: "hulk_hj",
        lock: { id: "hulk_hj", label: "Broken Raider", range_m: 5000, facet: "rear" },
        mounts: [
          { id: "laser_hj", family: "laser", mode: "offense", state: "ready", ready_in_ms: 0 },
        ],
      },
    });
    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    // 1. Hostiles (1) excludes hostile-tagged derelict and Lock Hostile targets live combatant
    const hostilesTab = screen.getByRole("button", { name: "Hostiles" });
    expect(hostilesTab.textContent).toBe("Hostiles (1)");
    expect(screen.getByRole("button", { name: "Lock Hostile (Live Corsair)" })).toBeTruthy();

    // 2. Non-threat locked derelict hides offensive 5-band strike diagram
    expect(screen.queryByLabelText("five band strike diagram")).toBeNull();

    // 3. Prograde and Retrograde disable when propellant is exhausted (0 m/s dV)
    for (const label of ["Prograde", "Retrograde"]) {
      const btn = screen.getByRole("button", { name: label }) as HTMLButtonElement;
      expect(btn.disabled).toBe(true);
      expect(btn.getAttribute("data-dry-dv")).toBe("true");
    }

    // Restoring dV and locking live hostile shows strike diagram
    app.picture.observeSpaceHolotank({
      range_km: 80,
      pdc_range_km: 15,
      lock: "raider_hj",
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        { id: "hulk_hj", label: "Broken Raider", kind: "derelict", relation: "hostile", x_km: 5, y_km: 0, z_km: 0 },
        { id: "raider_hj", label: "Live Corsair", kind: "ship", relation: "hostile", locked: true, x_km: 25, y_km: 0, z_km: 0 },
      ],
    });
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 90,
      heat_permille: 200,
      delta_v_mps: 300,
      emcon: "combat",
      fire: {
        lock_id: "raider_hj",
        lock: { id: "raider_hj", label: "Live Corsair", range_m: 25000, facet: "rear" },
        mounts: [
          { id: "laser_hj", family: "laser", mode: "offense", state: "ready", ready_in_ms: 0 },
        ],
      },
    });
    await tick();
    expect(screen.getByLabelText("five band strike diagram")).toBeTruthy();

    deck.unmount();
  });

  it("B-005 + B-007: h matches the rock the ship has reached, and guidance is offered where the server takes it", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 787,
      name: "Dray — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: { tacsim: { mode: "interior", hull_id: "#77", hull_name: "Dray", room: "bridge", docked: false } },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.tacsim.orbitalCruiseView = false;
    const you = { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0, vx_kms: 0.0012, vy_kms: 0, vz_kms: 0 };
    const feeds = (contacts: object[], cockpit: object): void => {
      app.picture.observeSpaceHolotank({ range_km: 80, pdc_range_km: 15, contacts: [you, ...contacts] });
      app.tacsim.observeSpaceCockpit({ seated: true, hull_pct: 90, delta_v_mps: 300, emcon: "STD", ...cockpit });
    };
    const guidance = (): HTMLButtonElement[] =>
      ["Prograde", "Retrograde", "Intercept", "Match"].map(
        (name) => screen.getByRole("button", { name }) as HTMLButtonElement,
      );
    const onCmd = vi.fn();
    // The server names no approaching rock once she is 600 m off at 1.2 m/s.
    feeds([{ id: "A", label: "ROCK A", kind: "rock", x_km: 0.6, y_km: 0, z_km: 0, vx_kms: 0, vy_kms: 0, vz_kms: 0 }], {
      mode: "cluster",
      mining: { cluster: "ceres_halo", matched_rock: null, approaching_rock: null, active_drones: 0, laser: null },
    });
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();
    await fireEvent.click(screen.getByRole("button", { name: /Tactical/i }));
    await fireEvent.keyDown(window, { key: "h" });
    expect(onCmd.mock.calls).toEqual([["+helm/match A"]]);
    expect(guidance().map((b) => b.disabled)).toEqual([true, true, true, true]);

    // A bubble, with a lock held. The two orders against the lock follow the frame's gates alone, and
    // so does the button of the advice beside the lock (Q-53-15).
    const fight = (vx_kms: number, bridge: object, more: object = {}): void =>
      feeds(
        [{ id: "raider", label: "Raider", kind: "ship", relation: "hostile", locked: true, x_km: 14, y_km: 0, z_km: 0, vx_kms, vy_kms: 0, vz_kms: 0 }],
        {
          mode: "bubble",
          fire: { lock_id: "raider", lock: { id: "raider", label: "Raider", range_m: 14_000, facet: "front" }, mounts: [] },
          bridge: { seat: "helm", assigned: true, autopilot: null, ...bridge },
          ...more,
        },
      );
    const advice = (): HTMLButtonElement =>
      screen.getByRole("button", { name: /^(Match Velocity|Chase Intercept)$/ }) as HTMLButtonElement;
    const why = "Remaining dV is at or below the return reserve.";
    fight(-0.3, { guidance: "manual", can_intercept: false, intercept_blocked_text: why, can_match: false, match_blocked_text: why });
    await tick();
    expect(guidance().map((b) => b.disabled)).toEqual([true, true, true, true]);
    expect(guidance()[0]!.title).toContain("work only in free flight");
    for (const btn of [...guidance().slice(2), advice()]) expect([btn.disabled, btn.title]).toEqual([true, why]);
    const open = { can_intercept: true, intercept_blocked_text: null, can_match: true, match_blocked_text: null };
    onCmd.mockClear();
    for (const [vx, order] of [[-0.3, "match"], [0.3, "intercept"]] as const) {
      fight(vx, { guidance: order, ...open });
      await tick();
      expect(guidance().map((b) => b.disabled)).toEqual([true, true, false, false]);
      expect(guidance().map((b) => b.getAttribute("aria-pressed") === "true")).toEqual([false, false, order === "intercept", order === "match"]);
      await fireEvent.click(advice());
      for (const btn of guidance().slice(2)) await fireEvent.click(btn);
      expect(onCmd.mock.calls.splice(0)).toEqual([order, "intercept", "match"].map((mode) => [`+helm/guidance ${mode}`]));
    }

    // While an order steers her against her lock, she can be told to cut the thrust, also as she coasts.
    const vitals = { delta_v_mps: 500, thrust_permille: 0, picket: { hailed: true } };
    const cuts = (): (boolean | undefined)[] =>
      ["Heave To (0%)", "cut burn thrust to zero"].map(
        (name) => (screen.queryByRole("button", { name }) as HTMLButtonElement | null)?.disabled,
      );
    fight(0.3, { guidance: "match", ...open }, vitals);
    await tick();
    expect(cuts()).toEqual([false, false]);
    fight(0.3, { guidance: "manual", ...open }, vitals);
    await tick();
    expect(cuts()).toEqual([true, undefined]);

    // A passage to a port.
    feeds([], { mode: "passage" });
    await tick();
    expect(guidance().map((b) => b.disabled)).toEqual([true, true, true, true]);

    // Free flight, with no lock and no printed line to say so, as after a reload.
    feeds([], { mode: "free_flight", bridge: { seat: "helm", assigned: true, guidance: "manual", autopilot: null, ...open } });
    await tick();
    expect(screen.getByRole("button", { name: "Decoupled" }).getAttribute("aria-pressed")).toBe("true");
    expect(guidance().map((b) => b.disabled)).toEqual([false, false, false, false]);
    onCmd.mockClear();
    for (const btn of guidance()) await fireEvent.click(btn);
    expect(onCmd.mock.calls).toEqual(
      ["prograde", "retrograde", "intercept", "match"].map((mode) => [`+helm/guidance ${mode}`]),
    );
    feeds([], { mode: "free_flight", bridge: { seat: "helm", assigned: true, guidance: "match", autopilot: null } });
    await tick();
    expect(guidance().map((b) => b.getAttribute("aria-pressed"))).toEqual(["false", "false", "false", "true"]);

    deck.unmount();
  });

  it("Wave HL: Space Bridge suppresses firing solution, spinal alignment, contact facet tag, and Best mount crown on non-threat lock", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 787,
      name: "Drift Kestrel — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#77",
        hull_name: "Drift Kestrel",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.tacsim.orbitalCruiseView = false;
    app.picture.spaceHolotankData = {
      range_km: 80,
      pdc_range_km: 15,
      lock: "hulk_hl",
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        { id: "hulk_hl", label: "Drifter", kind: "derelict", relation: "neutral", locked: true, x_km: 0, y_km: 8, z_km: 0, bearing_deg: 0, pitch_deg: 0 },
      ],
    };
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 90,
      heat_permille: 200,
      delta_v_mps: 200,
      yaw_deg: 0,
      pitch_deg: 0,
      emcon: "combat",
      fire: {
        lock_id: "hulk_hl",
        lock: { id: "hulk_hl", label: "Drifter", range_m: 8000, facet: "rear" },
        mounts: [
          { id: "laser_hl", family: "laser", mode: "offense", state: "ready", ready_in_ms: 0, damage: 85 },
        ],
      },
    });
    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    // Lock pill shows Salvage Hulk instead of Strike Band: Rear
    expect(document.querySelector(".lock-pill")?.textContent).toContain("Salvage Hulk");
    expect(document.querySelector(".lock-pill")?.textContent).not.toContain("Strike Band:");
    // Suppresses offensive firing solution, spinal alignment, contact facet tag, and Best mount badge
    expect(screen.queryByLabelText("space weapon firing solution")).toBeNull();
    expect(screen.queryByLabelText("spinal target alignment")).toBeNull();
    expect(screen.queryByLabelText("locked contact exposed hull band")).toBeNull();
    expect(screen.queryByLabelText("recommended best mount")).toBeNull();

    deck.unmount();
  });

  it("Wave HP: 3D bridge holotank keeps locked friendly/derelict colors, emits friendly lock tether, and classifies friendly-relation torpedoes as outbound", () => {
    const ceres = parseNeighborhoodPack(
      readRepoContent("atlas/neighborhood.ceres_freeport.json"),
      "neighborhood.ceres_freeport",
    );
    const dray = parseShipUnitJson(readRepoContent("units/dray.json"), "tacsim.unit.dray");
    const canvas = document.createElement("canvas");
    const stage = new TacsimStage3D(canvas, {
      onSendCommand: () => {},
      onPhysicalLocationChanged: () => {},
      onFocusedPromptChanged: () => {},
      onInteractableTriggered: () => {},
      isUiBlockingInput: () => false,
    });
    try {
      const intern = stage as unknown as {
        holotankContactsGroup: {
          children: Array<{ userData: Record<string, unknown> }>;
        } | null;
        holotankStatusBanner: { lastText: string } | null;
      };
      const baseAmbient = decodeTacsimRoomAmbient(null);
      const syncBridge = (holotankData: unknown, holotankLockSolution?: string | null): void => {
        stage.syncWorldState({
          stationPack: ceres,
          shipTemplate: dray,
          isAboardShip: true,
          serverStationRoomEntry: null,
          serverShipCompartment: "bridge",
          roomRevision: 1,
          ambient: baseAmbient,
          visibleActors: [],
          actorSpeech: {},
          actorComposing: {},
          stowageCargoKg: 0,
          holotankData,
          holotankLockSolution,
        });
      };

      // 1. Locked friendly ship stays cyan, emits friendly lock tether even if weapons_hot is passed,
      //    and friendly-relation torpedo inside pdc_range_km does NOT trigger PDC Alert
      syncBridge(
        {
          range_km: 100,
          pdc_range_km: 15,
          lock: "escort_hp",
          contacts: [
            { id: "self", you: true, x_km: 0, y_km: 0, z_km: 0, kind: "ship" },
            { id: "escort_hp", label: "Escort", kind: "ship", relation: "friendly", locked: true, x_km: 10, y_km: 0, z_km: 0 },
          ],
          torpedoes: [{ id: "t_ally_hp", relation: "friendly", x_km: 5, y_km: 0, z_km: 0, tti_s: 9 }],
        },
        "weapons_hot",
      );
      const friendlyBlip = (intern.holotankContactsGroup?.children ?? []).find(
        (c) => c.userData["holoKind"] === "contact",
      );
      expect(friendlyBlip?.userData["holoColorHex"]).toBe(0x38bdf8);
      const friendlyTether = (intern.holotankContactsGroup?.children ?? []).find(
        (c) => c.userData["holoKind"] === "lock_tether",
      );
      expect(friendlyTether?.userData["tetherState"]).toBe("friendly");
      const pdcRing = (intern.holotankContactsGroup?.children ?? []).find(
        (c) => c.userData["holoKind"] === "pdc_envelope",
      );
      expect(pdcRing?.userData["pdcAlert"]).toBe(false);
      expect(intern.holotankStatusBanner?.lastText).not.toContain("[PDC Alert]");

      // 2. Locked derelict keeps emerald salvage color instead of hostile locked red
      syncBridge(
        {
          range_km: 100,
          lock: "hulk_hp",
          contacts: [
            { id: "self", you: true, x_km: 0, y_km: 0, z_km: 0, kind: "ship" },
            { id: "hulk_hp", label: "Drifter", kind: "derelict", relation: "hostile", locked: true, x_km: 18, y_km: 0, z_km: 0 },
          ],
        },
        "weapons_hot",
      );
      const hulkBlip = (intern.holotankContactsGroup?.children ?? []).find(
        (c) => c.userData["holoKind"] === "contact",
      );
      expect(hulkBlip?.userData["holoColorHex"]).toBe(0x34d399);
      const hulkTether = (intern.holotankContactsGroup?.children ?? []).find(
        (c) => c.userData["holoKind"] === "lock_tether",
      );
      expect(hulkTether?.userData["tetherState"]).toBe("derelict");
    } finally {
      stage.dispose();
    }
  });

  it("Wave HQ: active tow disables Attach Tow & Tow Salvage and already-locked combat log event disables redundant re-lock", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 790,
      name: "Drift Kestrel — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#77",
        hull_name: "Drift Kestrel",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.tacsim.orbitalCruiseView = false;
    app.picture.spaceHolotankData = {
      range_km: 100,
      pdc_range_km: 15,
      lock: "raider_hq",
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        { id: "raider_hq", label: "Corsair", kind: "ship", relation: "hostile", locked: true, x_km: 20, y_km: 0, z_km: 0 },
        { id: "picket.14.1", label: "Drifter", kind: "derelict", relation: "neutral", x_km: 8, y_km: 0, z_km: 0 },
      ],
    };
    // The bubble's word for a hull is not her number, so the frame names both.
    const hulk = { hull_id: "#42", name: "Drifter", contact_id: "picket.14.1" };
    const feed = (tow: object | null, clamp: object | null): void =>
      app.tacsim.observeSpaceCockpit({
        seated: true,
        hull_pct: 90,
        delta_v_mps: 200,
        emcon: "combat",
        fire: {
          lock_id: "raider_hq",
          lock: { id: "raider_hq", label: "Corsair", range_m: 20000, facet: "front" },
          mounts: [{ id: "laser_hq", family: "laser", mode: "offense", state: "ready", ready_in_ms: 0 }],
        },
        tow,
        clamp,
        combat: [
          combatRow(1, { target: rowShip("raider_hq") }),
          combatRow(2, { kind: "launch", arm: "railgun", target: rowShip("corsair_hq2") }),
        ],
      });
    feed(hulk, hulk);

    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    // 1. Active tow disables both Bridge Tow button and Salvage Opportunity Tow Salvage button
    const bridgeTowBtn = screen.getByRole("button", { name: "Tow #42" }) as HTMLButtonElement;
    const oppTowBtn = screen.getByRole("button", { name: "Tow Salvage" }) as HTMLButtonElement;
    expect(bridgeTowBtn.disabled).toBe(true);
    expect(oppTowBtn.disabled).toBe(true);
    expect(oppTowBtn.getAttribute("aria-pressed")).toBe("true");
    expect(screen.getByLabelText("orbital contact selector").textContent).toContain("Drifter [Derelict] [Towed]");

    feed(null, null);
    await tick();
    // Releasing both tow line and collar clamp keeps Attach Tow & Tow Salvage disabled until re-clamped
    expect((screen.getByRole("button", { name: "Attach Tow" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Tow Salvage" }) as HTMLButtonElement).disabled).toBe(true);
    // Re-clamping collar re-enables both buttons cleanly
    feed(null, hulk);
    await tick();
    expect((screen.getByRole("button", { name: "Attach Tow" }) as HTMLButtonElement).disabled).toBe(false);
    expect((screen.getByRole("button", { name: "Tow Salvage" }) as HTMLButtonElement).disabled).toBe(false);

    // 2. Already-locked combat log pill is disabled while other contact pill remains clickable
    const lockedLogBtn = screen.getByRole("button", { name: "Lock raider_hq from Laser Hit event" }) as HTMLButtonElement;
    const otherLogBtn = screen.getByRole("button", { name: "Lock corsair_hq2 from Railgun event" }) as HTMLButtonElement;
    expect(lockedLogBtn.disabled).toBe(true);
    expect(otherLogBtn.disabled).toBe(false);

    deck.unmount();
  });

  it("Wave HT: Space Bridge disables Fire Beam, Fire Railgun, Launch Torpedo & offensive mount rows and hides offensive damage preview on friendly/derelict locks", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 791,
      name: "Drift Kestrel — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#77",
        hull_name: "Drift Kestrel",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.tacsim.orbitalCruiseView = false;
    app.picture.spaceHolotankData = {
      range_km: 100,
      lock: "ally_ht",
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        { id: "ally_ht", label: "Escort", kind: "ship", relation: "friendly", locked: true, x_km: 12, y_km: 0, z_km: 0 },
        { id: "raider_ht", label: "Corsair", kind: "ship", relation: "hostile", x_km: 15, y_km: 0, z_km: 0 },
      ],
    };
    const mounts = [
      { id: "laser_ht", family: "laser", mode: "offense", state: "ready", ready_in_ms: 0, damage: 85 },
      { id: "rail_ht", family: "spinal", state: "ready", ready_in_ms: 0, rounds: 6, rounds_max: 8, damage: 140, flight_ms: 3200 },
      { id: "tube_ht", family: "tubes", state: "ready", ready_in_ms: 0, rounds: 4, rounds_max: 6 },
      { id: "pdc_ht", family: "point_defence", state: "ready", ready_in_ms: 0, rounds: 120, rounds_max: 200 },
    ];
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 95,
      delta_v_mps: 200,
      emcon: "combat",
      fire: {
        lock_id: "ally_ht",
        lock: { id: "ally_ht", label: "Escort", range_m: 12000, facet: "rear" },
        mounts,
      },
    });

    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    // 1. Friendly lock disables Fire Beam, Fire Railgun, Launch Torpedo, and offensive mount rows while preserving PDC mount
    expect((screen.getByRole("button", { name: "Fire Beam" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Fire Railgun" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Launch Torpedo" }) as HTMLButtonElement).disabled).toBe(true);
    const mountBtns = [...document.querySelectorAll("button.mount-fire-btn")] as HTMLButtonElement[];
    expect(mountBtns).toHaveLength(4);
    expect(mountBtns[0]!.disabled).toBe(true);
    expect(mountBtns[1]!.disabled).toBe(true);
    expect(mountBtns[2]!.disabled).toBe(true);
    expect(mountBtns[3]!.disabled).toBe(false);
    expect(document.querySelectorAll(".m-effect")).toHaveLength(0);

    // 2. Hostile lock re-enables offensive fire controls and restores damage preview
    app.picture.spaceHolotankData = {
      range_km: 100,
      lock: "raider_ht",
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        { id: "ally_ht", label: "Escort", kind: "ship", relation: "friendly", x_km: 12, y_km: 0, z_km: 0 },
        { id: "raider_ht", label: "Corsair", kind: "ship", relation: "hostile", locked: true, x_km: 15, y_km: 0, z_km: 0 },
      ],
    };
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 95,
      delta_v_mps: 200,
      emcon: "combat",
      fire: {
        lock_id: "raider_ht",
        lock: { id: "raider_ht", label: "Corsair", range_m: 15000, facet: "rear" },
        mounts,
      },
    });
    await tick();
    expect((screen.getByRole("button", { name: "Fire Beam" }) as HTMLButtonElement).disabled).toBe(false);
    expect((screen.getByRole("button", { name: "Fire Railgun" }) as HTMLButtonElement).disabled).toBe(false);
    expect((screen.getByRole("button", { name: "Launch Torpedo" }) as HTMLButtonElement).disabled).toBe(false);
    const hostileMountBtns = [...document.querySelectorAll("button.mount-fire-btn")] as HTMLButtonElement[];
    expect(hostileMountBtns[0]!.disabled).toBe(false);
    expect(hostileMountBtns[1]!.disabled).toBe(false);
    expect(document.querySelectorAll(".m-effect").length).toBeGreaterThanOrEqual(2);

    deck.unmount();
  });

  it("Wave HU: Space Bridge surfaces High Radar Signature (Standard Emcon) advisory when EMCON is combat with zero hostiles and only a derelict or friendly locked", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 792,
      name: "Drift Kestrel — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#77",
        hull_name: "Drift Kestrel",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.tacsim.orbitalCruiseView = false;
    app.picture.spaceHolotankData = {
      range_km: 100,
      lock: "hulk_hu",
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        { id: "hulk_hu", label: "Drifter", kind: "derelict", relation: "neutral", locked: true, x_km: 14, y_km: 0, z_km: 0 },
      ],
    };
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 95,
      delta_v_mps: 200,
      emcon: "combat",
      fire: {
        lock_id: "hulk_hu",
        lock: { id: "hulk_hu", label: "Drifter", range_m: 14_000, facet: "front" },
        mounts: [
          { id: "laser_hu", family: "laser", mode: "offense", state: "ready", ready_in_ms: 0 },
        ],
      },
    });

    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    const stdEmconBtn = screen.getByRole("button", { name: "Standard Emcon" }) as HTMLButtonElement;
    expect(stdEmconBtn.disabled).toBe(false);
    await fireEvent.click(stdEmconBtn);
    expect(onCmd).toHaveBeenCalledWith("+helm/emcon standard");

    deck.unmount();
  });

  it("Wave IA: Orbital contact pills tag locked friendly/derelict non-threat tones, show [Ally], and restrict In PDC badge to hostiles", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 793,
      name: "Drift Kestrel — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#77",
        hull_name: "Drift Kestrel",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.tacsim.orbitalCruiseView = false;
    app.picture.spaceHolotankData = {
      range_km: 100,
      pdc_range_km: 18,
      lock: "ally_ia",
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        { id: "ally_ia", label: "Escort", kind: "ship", relation: "friendly", locked: true, x_km: 10, y_km: 0, z_km: 0 },
        { id: "trader_ia", label: "Freighter", kind: "ship", relation: "neutral", x_km: 8, y_km: 0, z_km: 0 },
        { id: "hulk_ia", label: "Drifter", kind: "derelict", relation: "neutral", x_km: 14, y_km: 0, z_km: 0 },
      ],
    };
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 95,
      delta_v_mps: 200,
      emcon: "standard",
      fire: {
        lock_id: "ally_ia",
        lock: { id: "ally_ia", label: "Escort", range_m: 10_000, facet: "front" },
        mounts: [],
      },
    });

    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    const allyPill = document.querySelector("button.contact-pill.locked.friendly") as HTMLButtonElement;
    expect(allyPill).not.toBeNull();
    expect(allyPill.getAttribute("data-lock-tone")).toBe("friendly");
    expect(allyPill.textContent).toContain("Escort [Ally]");
    expect(screen.queryByLabelText("contact trader_ia inside pdc range")).toBeNull();

    // Locking derelict tags data-lock-tone="derelict"
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 95,
      delta_v_mps: 200,
      emcon: "standard",
      fire: {
        lock_id: "hulk_ia",
        lock: { id: "hulk_ia", label: "Drifter", range_m: 14_000, facet: "front" },
        mounts: [],
      },
    });
    await tick();
    const hulkPill = document.querySelector("button.contact-pill.locked.derelict") as HTMLButtonElement;
    expect(hulkPill).not.toBeNull();
    expect(hulkPill.getAttribute("data-lock-tone")).toBe("derelict");

    deck.unmount();
  });

  it("Wave IC: Space Bridge suppresses ballistic Lead Nose on non-threat locks and disables Cut Burn at zero throttle", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 794,
      name: "Drift Kestrel — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#77",
        hull_name: "Drift Kestrel",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.tacsim.orbitalCruiseView = false;
    app.picture.spaceHolotankData = {
      range_km: 100,
      lock: "raider_ic",
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0, ax_mps2: 20, ay_mps2: 0, az_mps2: 0 },
        { id: "raider_ic", label: "Corsair", kind: "ship", relation: "hostile", locked: true, x_km: 20, y_km: 0, z_km: 0, vx_kms: 0, vy_kms: 0.6, vz_kms: 0 },
        { id: "ally_ic", label: "Escort", kind: "ship", relation: "friendly", x_km: 20, y_km: 0, z_km: 0, vx_kms: 0, vy_kms: 0.6, vz_kms: 0 },
      ],
    };
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 95,
      delta_v_mps: 400,
      throttle_permille: 0,
      emcon: "combat",
      fire: {
        lock_id: "raider_ic",
        lock: { id: "raider_ic", label: "Corsair", range_m: 20_000, facet: "front" },
        mounts: [
          { id: "rail_1", family: "spinal", state: "ready", rounds: 8, rounds_max: 12, flight_ms: 4000 },
        ],
      },
    });

    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    // Moving hostile renders ballistic Lead Nose
    expect(screen.getByLabelText("slew nose to ballistic lead solution")).toBeTruthy();

    // Cut Burn disables at 0% throttle and enables when thrust > 0
    const cutBurnBtn = screen.getByLabelText("cut burn thrust to zero") as HTMLButtonElement;
    expect(cutBurnBtn.disabled).toBe(true);

    // Switching lock to moving friendly suppresses ballistic Lead Nose while keeping Aim Nose, and thrust=500 enables Cut Burn
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 95,
      delta_v_mps: 400,
      throttle_permille: 500,
      emcon: "combat",
      fire: {
        lock_id: "ally_ic",
        lock: { id: "ally_ic", label: "Escort", range_m: 20_000, facet: "front" },
        mounts: [
          { id: "rail_1", family: "spinal", state: "ready", rounds: 8, rounds_max: 12, flight_ms: 4000 },
        ],
      },
    });
    await tick();
    expect(screen.queryByLabelText("slew nose to ballistic lead solution")).toBeNull();
    expect(screen.getByRole("button", { name: /Aim Nose/i })).toBeTruthy();
    expect(cutBurnBtn.disabled).toBe(false);

    deck.unmount();
  });

  it("Wave IL: active 6-DOF docking isolates I/Z/Tab hotkeys while keeping Backspace abort active", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 795,
      name: "Drift Kestrel — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#77",
        hull_name: "Drift Kestrel",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.tacsim.orbitalCruiseView = false;
    app.picture.spaceHolotankData = {
      range_km: 100,
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        { id: "raider_il", label: "Corsair", kind: "ship", relation: "hostile", x_km: 20, y_km: 0, z_km: 0 },
      ],
    };
    app.picture.observeSpaceDocking({
      session_id: "dock_il_web",
      target: "Stickney Yards",
      dz_mm: 18000,
      dx_mm: 0,
      dy_mm: 0,
      vz_mmps: 200,
    });

    const onCmd = vi.fn();
    const helmSpy = vi.spyOn(app, "helm");
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();
    helmSpy.mockClear();
    onCmd.mockClear();

    // During 6-DOF docking: I must NOT open inventory, Tab must NOT lock contacts, Z must NOT cycle holo zoom
    await fireEvent.keyDown(window, { key: "i" });
    await fireEvent.keyDown(window, { key: "Tab" });
    await fireEvent.keyDown(window, { key: "z" });
    expect(app.tacsim.activeModal).toBeNull();
    expect(onCmd).not.toHaveBeenCalled();
    expect(helmSpy).not.toHaveBeenCalled();

    // Backspace still aborts docking cleanly (either via PictureView app.helm or TacsimSceneDeck onCmd)
    await fireEvent.keyDown(window, { key: "Backspace" });
    expect(
      helmSpy.mock.calls.some((c) => c[0] === "+helm/dock abort") ||
        onCmd.mock.calls.some((c) => c[0] === "+helm/dock abort"),
    ).toBe(true);

    deck.unmount();
  });

  it("Wave IQ: Attach Tow disables on non-derelict lock without derelict and falls back to nearest derelict when one exists", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 794,
      name: "Drift Kestrel — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#77",
        hull_name: "Drift Kestrel",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.tacsim.orbitalCruiseView = false;
    app.picture.spaceHolotankData = {
      range_km: 100,
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        { id: "raider_iq", label: "Corsair", kind: "ship", relation: "hostile", locked: true, x_km: 20, y_km: 0, z_km: 0 },
      ],
    };
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 95,
      delta_v_mps: 200,
      emcon: "combat",
      fire: {
        lock_id: "raider_iq",
        lock: { id: "raider_iq", label: "Corsair", range_m: 20000, facet: "front" },
        mounts: [],
      },
    });

    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    // Hostile locked and no derelict in bubble -> Attach Tow disabled
    const towBtn1 = screen.getByRole("button", { name: "Attach Tow" }) as HTMLButtonElement;
    expect(towBtn1.disabled).toBe(true);

    // Add a derelict to the bubble while hostile stays locked -> Attach Tow stays disabled before hard-dock clamp, then targets derelict once clamped
    app.picture.spaceHolotankData = {
      range_km: 100,
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        { id: "raider_iq", label: "Corsair", kind: "ship", relation: "hostile", locked: true, x_km: 20, y_km: 0, z_km: 0 },
        { id: "hulk_iq", label: "Drifter", kind: "derelict", relation: "neutral", x_km: 9, y_km: 0, z_km: 0 },
      ],
    };
    await tick();

    const towBtn2 = screen.getByRole("button", { name: "Attach Tow" }) as HTMLButtonElement;
    expect(towBtn2.disabled).toBe(true);
    app.tacsim.spaceClampedDerelict = "hulk_iq";
    await tick();
    expect(towBtn2.disabled).toBe(false);
    await fireEvent.click(towBtn2);
    expect(onCmd).toHaveBeenCalledWith("+helm/tow hulk_iq");

    deck.unmount();
  });

  it("Wave IU: Fire Beam/Railgun target locked ID, Next Target and Tab order no burn for a rock (B-314), Keys ? documents Tab/Z, and 3D Holo-Tank classifies disabled derelicts", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 795,
      name: "Drift Kestrel — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#78",
        hull_name: "Drift Kestrel",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.tacsim.orbitalCruiseView = false;
    app.picture.spaceHolotankData = {
      range_km: 100,
      pdc_range_km: 15,
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        { id: "raider_iu", label: "Corsair", kind: "ship", relation: "hostile", locked: true, x_km: 12, y_km: 0, z_km: 0 },
      ],
    };
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 95,
      delta_v_mps: 250,
      emcon: "combat",
      fire: {
        lock_id: "raider_iu",
        lock: { id: "raider_iu", label: "Corsair", range_m: 12000, facet: "front" },
        mounts: [
          { id: "laser_iu", family: "laser", mode: "offense", state: "ready" },
          { id: "rail_iu", family: "spinal", state: "ready", rounds: 6, rounds_max: 8 },
        ],
      },
    });

    const sent: string[] = [];
    const onCmd = vi.fn((cmd: string) => sent.push(cmd));
    const helmSpy = vi.spyOn(app, "helm").mockImplementation((cmd: string) => {
      sent.push(cmd);
    });
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    // 1. Fire Beam and Fire Railgun emit targeted commands with locked ID
    sent.length = 0;
    await fireEvent.click(screen.getByRole("button", { name: "Fire Beam" }));
    await fireEvent.click(screen.getByRole("button", { name: "Fire Railgun" }));
    expect(sent).toContain("+tac/beam raider_iu");
    expect(sent).toContain("+tac/railgun raider_iu");

    // 2. Keys ? strip accurately lists Tab/Z Holo Zoom and does not list z as Beam fire
    await fireEvent.click(screen.getByRole("button", { name: "Keys ?" }));
    await tick();
    const keysText = screen.getByLabelText("space combat keyboard shortcuts").textContent ?? "";
    expect(keysText).toContain("Tab Target");
    expect(keysText).toContain("Z Holo Zoom");
    expect(keysText).toContain("Space/F1 Beam");
    expect(keysText).not.toContain("Space/z/F1 Beam");

    // 3. B-314: in a cluster with rocks alone, Next Target and Tab order nothing
    app.picture.spaceHolotankData = {
      range_km: 100,
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        { id: "A", label: "Rock A", kind: "rock", x_km: 5, y_km: 0, z_km: 0 },
        { id: "B", label: "Rock B", kind: "rock", x_km: 8, y_km: 0, z_km: 0 },
      ],
    };
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 95,
      delta_v_mps: 250,
      emcon: "standard",
      mining: { approaching_rock: "A" },
      fire: {
        lock_id: null,
        lock: null,
        mounts: [{ id: "laser_iu", family: "laser", mode: "offense", state: "ready" }],
      },
    });
    await tick();
    const nextRockBtn = screen.getByRole("button", { name: "cycle next orbital target" }) as HTMLButtonElement;
    expect(nextRockBtn.disabled).toBe(true);
    sent.length = 0;
    await fireEvent.keyDown(document.body, { key: "Tab" });
    expect(sent).toEqual([]);

    // With a ship among the rocks, both lock the ship and leave the approach alone.
    app.picture.spaceHolotankData = {
      range_km: 100,
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        { id: "A", label: "Rock A", kind: "rock", x_km: 5, y_km: 0, z_km: 0 },
        { id: "B", label: "Rock B", kind: "rock", x_km: 8, y_km: 0, z_km: 0 },
        { id: "hauler_iu", label: "Hauler", kind: "ship", relation: "neutral", x_km: 9, y_km: 0, z_km: 0 },
      ],
    };
    await tick();
    expect(nextRockBtn.disabled).toBe(false);
    await fireEvent.click(nextRockBtn);
    await fireEvent.keyDown(document.body, { key: "Tab" });
    expect(sent).toEqual(["+tac/lock hauler_iu", "+tac/lock hauler_iu"]);

    helmSpy.mockRestore();
    deck.unmount();

    // 4. Bridge 3D Holo-Tank classifies kind:"ship", disabled:true as derelict (emerald blip, derelict tether, no lead pip)
    const ceres = parseNeighborhoodPack(
      readRepoContent("atlas/neighborhood.ceres_freeport.json"),
      "neighborhood.ceres_freeport",
    );
    const dray = parseShipUnitJson(readRepoContent("units/dray.json"), "tacsim.unit.dray");
    const canvas = document.createElement("canvas");
    const stage = new TacsimStage3D(canvas, {
      onSendCommand: () => {},
      onPhysicalLocationChanged: () => {},
      onFocusedPromptChanged: () => {},
      onInteractableTriggered: () => {},
      isUiBlockingInput: () => false,
    });
    try {
      const intern = stage as unknown as {
        holotankContactsGroup: {
          children: Array<{ userData: Record<string, unknown> }>;
        } | null;
        holotankStatusBanner: { lastText: string } | null;
      };
      stage.syncWorldState({
        stationPack: ceres,
        shipTemplate: dray,
        isAboardShip: true,
        serverStationRoomEntry: null,
        serverShipCompartment: "bridge",
        roomRevision: 1,
        ambient: decodeTacsimRoomAmbient(null),
        visibleActors: [],
        actorSpeech: {},
        actorComposing: {},
        stowageCargoKg: 0,
        holotankLockSolution: "weapons_hot",
        holotankLeadFlightMs: 5000,
        holotankData: {
          range_km: 100,
          pdc_range_km: 15,
          lock: "disabled_foe",
          contacts: [
            { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
            {
              id: "disabled_foe",
              label: "Crippled Raider",
              kind: "ship",
              relation: "hostile",
              disabled: true,
              locked: true,
              x_km: 8,
              y_km: 0,
              z_km: 0,
              vx_kms: 1.5,
              vy_kms: 0,
              vz_kms: 0,
            },
          ],
        },
      });
      const children = intern.holotankContactsGroup?.children ?? [];
      const blip = children.find((c) => c.userData["holoKind"] === "contact");
      expect(blip?.userData["holoColorHex"]).toBe(0x34d399);
      const tether = children.find((c) => c.userData["holoKind"] === "lock_tether");
      expect(tether?.userData["tetherState"]).toBe("derelict");
      expect(children.some((c) => c.userData["holoKind"] === "ballistic_lead_pip")).toBe(false);
      expect(intern.holotankStatusBanner?.lastText).not.toContain("[IN PDC]");
    } finally {
      stage.dispose();
    }
  });

  it("Wave IW: Space Bridge Fire Beam/Railgun/Torpedo and Attach Tow honor cockpitContacts derelict/friendly fallback without holotank", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 796,
      name: "Drift Kestrel — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#79",
        hull_name: "Drift Kestrel",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.tacsim.orbitalCruiseView = false;
    app.picture.spaceHolotankData = null;
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 95,
      delta_v_mps: 250,
      emcon: "combat",
      contacts: [
        { id: "ally_iw", label: "Wingman", kind: "ship", relation: "ally", locked: true },
      ],
      fire: {
        lock_id: "ally_iw",
        lock: { id: "ally_iw", label: "Wingman", range_m: 11000, facet: "front" },
        mounts: [
          { id: "laser_iw", family: "laser", mode: "offense", state: "ready" },
          { id: "rail_iw", family: "spinal", state: "ready", rounds: 6, rounds_max: 8 },
          { id: "torp_iw", family: "tubes", state: "ready", rounds: 4, rounds_max: 6 },
        ],
      },
    });

    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    // Friendly locked via cockpitContacts fallback (no holotank) disables Beam, Railgun, Torpedo, and Attach Tow
    expect((screen.getByRole("button", { name: "Fire Beam" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Fire Railgun" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Launch Torpedo" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Attach Tow" }) as HTMLButtonElement).disabled).toBe(true);

    // Disabled hostile derelict via cockpitContacts fallback keeps offensive weapons disabled but enables Attach Tow
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 95,
      delta_v_mps: 250,
      emcon: "combat",
      contacts: [
        { id: "hulk_iw", label: "Crippled Raider", kind: "ship", relation: "hostile", disabled: true, locked: true },
      ],
      fire: {
        lock_id: "hulk_iw",
        lock: { id: "hulk_iw", label: "Crippled Raider", range_m: 9000, facet: "front" },
        mounts: [
          { id: "laser_iw", family: "laser", mode: "offense", state: "ready" },
          { id: "rail_iw", family: "spinal", state: "ready", rounds: 6, rounds_max: 8 },
          { id: "torp_iw", family: "tubes", state: "ready", rounds: 4, rounds_max: 6 },
        ],
      },
    });
    await tick();
    expect((screen.getByRole("button", { name: "Fire Beam" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Launch Torpedo" }) as HTMLButtonElement).disabled).toBe(true);
    const towBtn = screen.getByRole("button", { name: "Attach Tow" }) as HTMLButtonElement;
    expect(towBtn.disabled).toBe(true);
    app.tacsim.spaceClampedDerelict = "hulk_iw";
    await tick();
    expect(towBtn.disabled).toBe(false);
    await fireEvent.click(towBtn);
    expect(onCmd).toHaveBeenCalledWith("+helm/tow hulk_iw");

    deck.unmount();
  });

  it("Wave IY: Space Helm action bar badges Hot/PDC/Range tactical states, swaps Dock to Abort during docking, and classifies Orbital Cruise non-threat locks", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 794,
      name: "Phoenix — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#77",
        hull_name: "Phoenix",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.seatedAtBridgeHelm = true;
    app.tacsim.orbitalCruiseView = false;

    // 1. Overheated mounts badge Tactical slot "Hot" (not "0/1")
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 90,
      heat_permille: 880,
      delta_v_mps: 300,
      emcon: "combat",
      fire: {
        mounts: [{ id: "laser_hot", family: "laser", mode: "offense", state: "too_hot" }],
      },
    });
    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();
    expect(screen.getByRole("button", { name: /Tactical/i }).textContent).toContain("Hot");

    // 2. Defense-only lasers badge Tactical slot "PDC"
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 90,
      heat_permille: 200,
      delta_v_mps: 300,
      emcon: "combat",
      fire: {
        mounts: [{ id: "laser_def", family: "laser", mode: "defense", state: "ready" }],
      },
    });
    await tick();
    expect(screen.getByRole("button", { name: /Tactical/i }).textContent).toContain("PDC");

    // 3. Past-reach mounts badge Tactical slot "Range"
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 90,
      heat_permille: 200,
      delta_v_mps: 300,
      emcon: "combat",
      fire: {
        mounts: [{ id: "rail_far", family: "spinal", state: "past_reach", rounds: 6, rounds_max: 8 }],
      },
    });
    await tick();
    expect(screen.getByRole("button", { name: /Tactical/i }).textContent).toContain("Range");

    // 4. Active 6-DOF docking disables 60 Hz Dock with "Live" badge and exposes Abort 60 Hz Dock (+helm/dock abort)
    app.picture.spaceDockingData = {
      active: true,
      session_id: "dock.iy.web",
      target_label: "Ceres Bay 2",
    };
    await tick();
    const liveDockBtn = screen.getByRole("button", { name: /60 Hz Dock \(/i }) as HTMLButtonElement;
    expect(liveDockBtn.disabled).toBe(true);
    expect(liveDockBtn.textContent).toContain("Live");
    const abortDockBtn = screen.getByRole("button", { name: /Abort 60 Hz Dock/i });
    onCmd.mockClear();
    await fireEvent.click(abortDockBtn);
    expect(onCmd).toHaveBeenCalledWith("+helm/dock abort");

    // 5. Orbital Cruise HUD labels locked derelict as Hulk + Bridge Visor (not Battle Stations)
    app.picture.spaceDockingData = null;
    app.tacsim.orbitalCruiseView = true;
    app.picture.spaceHolotankData = {
      range_km: 100,
      lock: "hulk_iy",
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        { id: "hulk_iy", label: "Drift Hulk", kind: "derelict", relation: "neutral", locked: true, x_km: 14, y_km: 0, z_km: 0 },
      ],
    };
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 90,
      delta_v_mps: 300,
      emcon: "standard",
      fire: {
        lock_id: "hulk_iy",
        lock: { id: "hulk_iy", label: "Drift Hulk", range_m: 14000, facet: "front" },
        mounts: [],
      },
    });
    await tick();
    const cruiseAlert = screen.getByLabelText("orbital transit combat alert");
    expect(cruiseAlert.textContent).toContain("Hulk: Drift Hulk");
    expect(cruiseAlert.getAttribute("data-lock-role")).toBe("derelict");
    expect(screen.getByLabelText("switch to bridge combat visor").textContent?.trim()).toBe("Bridge Visor");

    deck.unmount();
  });

  it("Wave JC: Bridge Visor flips Dock Lock/Derelict to Abort Dock during 6-DOF docking, disables empty contact filter tabs, and disables already-locked Lock Hostile", async () => {
    const app = new GameApp({
      url: "ws://local/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 795,
      name: "Dray — Bridge",
      desc: "Seated at the orbital helm.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#78",
        hull_name: "Dray",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.seatedAtBridgeHelm = true;
    app.tacsim.orbitalCruiseView = false;
    app.picture.spaceHolotankData = {
      range_km: 100,
      pdc_range_km: 15,
      lock: "raider_jc",
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        { id: "raider_jc", label: "Corsair", kind: "ship", relation: "hostile", locked: true, x_km: 10, y_km: 0, z_km: 0 },
        { id: "hulk_jc", label: "Drift Hulk", kind: "derelict", relation: "neutral", x_km: 14, y_km: 0, z_km: 0 },
      ],
    };
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 90,
      heat_permille: 200,
      delta_v_mps: 0,
      emcon: "combat",
      fire: {
        lock_id: "raider_jc",
        lock: { id: "raider_jc", label: "Corsair", range_m: 10000, facet: "front" },
        mounts: [],
      },
    });
    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    // 1. Empty Rocks (0) filter tab disables while populated Hostiles (1) and Ships (2) remain enabled
    expect((screen.getByRole("button", { name: "Rocks" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Hostiles" }) as HTMLButtonElement).disabled).toBe(false);
    expect((screen.getByRole("button", { name: "Ships" }) as HTMLButtonElement).disabled).toBe(false);

    // 2. Lock Hostile disables when nearest hostile Corsair is already locked
    const lockHostileBtn = screen.getByRole("button", { name: "Lock Hostile (Corsair)" }) as HTMLButtonElement;
    expect(lockHostileBtn.disabled).toBe(true);
    expect(lockHostileBtn.getAttribute("aria-pressed")).toBe("true");

    // 3. Active 6-DOF docking flips Dock Lock & Dock Derelict to enabled Abort Dock (+helm/dock abort even at 0 dV)
    //    and disables Approach/Match buttons
    app.picture.spaceDockingData = {
      active: true,
      session_id: "dock.jc.1",
      target_label: "Drift Hulk",
    };
    await tick();
    expect((screen.getByRole("button", { name: "Approach Lock" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Approach Derelict" }) as HTMLButtonElement).disabled).toBe(true);
    expect(screen.queryByRole("button", { name: "Match Derelict" })).toBeNull();
    const abortBtns = screen.getAllByRole("button", { name: "Abort Dock" }) as HTMLButtonElement[];
    expect(abortBtns.length).toBe(2);
    expect(abortBtns[0]!.disabled).toBe(false);
    expect(abortBtns[1]!.disabled).toBe(false);
    onCmd.mockClear();
    await fireEvent.click(abortBtns[0]!);
    expect(onCmd).toHaveBeenCalledWith("+helm/dock abort");

    deck.unmount();
  });

  it("Wave JD: Space Bridge disables empty combat log filter tabs while keeping populated tabs enabled", async () => {
    const app = new GameApp({
      url: "ws://local/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 796,
      name: "Dray — Bridge",
      desc: "Seated at the orbital helm.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#79",
        hull_name: "Dray",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.seatedAtBridgeHelm = true;
    app.tacsim.orbitalCruiseView = false;
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 92,
      heat_permille: 180,
      delta_v_mps: 300,
      emcon: "combat",
      fire: {
        lock_id: "raider_jd",
        lock: { id: "raider_jd", label: "Corsair", range_m: 12000, facet: "front" },
        mounts: [],
      },
      combat: [combatRow(1, { target: rowShip("raider_jd") })],
    });
    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    const logFilters = screen.getByRole("group", { name: "filter space combat log" });
    const btns = Array.from(logFilters.querySelectorAll("button")) as HTMLButtonElement[];
    const weaponsBtn = btns.find((b) => b.textContent?.startsWith("Weapons"))!;
    const pdcBtn = btns.find((b) => b.textContent?.startsWith("PDC"))!;
    const alertsBtn = btns.find((b) => b.textContent?.startsWith("Alerts"))!;
    expect(weaponsBtn.disabled).toBe(false);
    expect(pdcBtn.disabled).toBe(true);
    expect(alertsBtn.disabled).toBe(true);

    deck.unmount();
  });

  it("Wave JE: 3D holotank status banner tags locked derelicts [Hulk], friendlies [Ally], and rocks [Rock] without [In PDC]", () => {
    const ceres = parseNeighborhoodPack(
      readRepoContent("atlas/neighborhood.ceres_freeport.json"),
      "neighborhood.ceres_freeport",
    );
    const dray = parseShipUnitJson(readRepoContent("units/dray.json"), "tacsim.unit.dray");
    const canvas = document.createElement("canvas");
    const stage = new TacsimStage3D(canvas, {
      onSendCommand: vi.fn(),
      onInteractableTriggered: vi.fn(),
      onFocusedPromptChanged: vi.fn(),
      onPhysicalLocationChanged: vi.fn(),
      isUiBlockingInput: () => false,
    });
    try {
      const baseSync = {
        stationPack: ceres,
        shipTemplate: dray,
        isAboardShip: true,
        serverStationRoomEntry: null,
        serverShipCompartment: "bridge",
        ambient: decodeTacsimRoomAmbient(null),
        visibleActors: [],
        actorSpeech: {},
        actorComposing: {},
        roomMarkers: [],
        stowageCargoKg: 0,
      };
      stage.syncWorldState({
        ...baseSync,
        holotankData: {
          range_km: 100,
          pdc_range_km: 15,
          lock: "hulk_je",
          contacts: [
            { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
            { id: "hulk_je", label: "Drifter", kind: "derelict", relation: "neutral", locked: true, x_km: 8, y_km: 0, z_km: 0 },
          ],
        },
      });
      let statusText = (stage as unknown as { holotankStatusBanner?: { lastText: string } })
        .holotankStatusBanner?.lastText;
      expect(statusText).toContain("Lock Drifter [Hulk]");
      expect(statusText).not.toContain("[In PDC]");

      stage.syncWorldState({
        ...baseSync,
        holotankData: {
          range_km: 100,
          pdc_range_km: 15,
          lock: "ally_je",
          contacts: [
            { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
            { id: "ally_je", label: "Escort", kind: "ship", relation: "friendly", locked: true, x_km: 6, y_km: 0, z_km: 0 },
          ],
        },
      });
      statusText = (stage as unknown as { holotankStatusBanner?: { lastText: string } })
        .holotankStatusBanner?.lastText;
      expect(statusText).toContain("Lock Escort [Ally]");
      expect(statusText).not.toContain("[In PDC]");
    } finally {
      stage.dispose();
    }
  });

  it("Wave JG: Bridge Visor disables already-locked Lock Derelict/contact pills and guards burns/autopilot/rock approach during 6-DOF docking", async () => {
    const app = new GameApp({
      url: "ws://local/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 797,
      name: "Phoenix — Bridge",
      desc: "Seated at the orbital helm.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#79",
        hull_name: "Phoenix",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.seatedAtBridgeHelm = true;
    app.tacsim.orbitalCruiseView = false;
    app.picture.observeSpaceHolotank({
      range_km: 100,
      pdc_range_km: 18,
      lock: "hulk_jg",
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        { id: "hulk_jg", label: "Drifter", kind: "derelict", relation: "neutral", locked: true, x_km: 8, y_km: 0, z_km: 0 },
        { id: "R1", label: "Rock R1", kind: "rock", x_km: 12, y_km: 0, z_km: 0 },
      ],
      torpedoes: [
        { id: "t1", relation: "hostile", x_km: 10, y_km: 0, z_km: 0, tti_s: 8 },
      ],
    });
    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      seated: true,
      mode: "bubble",
      hull_pct: 95,
      delta_v_mps: 350,
      emcon: "combat",
      fire: {
        lock_id: "hulk_jg",
        lock: { id: "hulk_jg", label: "Drifter", range_m: 8000, facet: "front" },
        mounts: [{ id: "laser_p", family: "laser", state: "ready", ready_in_ms: 0, mode: "offense" }],
      },
    });

    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    // 1. Already-locked Lock Derelict and contact pill are disabled
    const lockDerelictBtn = screen.getByRole("button", { name: "Lock Derelict" }) as HTMLButtonElement;
    expect(lockDerelictBtn.disabled).toBe(true);
    const lockedPill = document.querySelector("button.contact-pill.locked") as HTMLButtonElement;
    expect(lockedPill.disabled).toBe(true);
    const rockPill = [...document.querySelectorAll("button.contact-pill")].find((b) =>
      b.textContent?.includes("Rock R1"),
    ) as HTMLButtonElement;
    expect(rockPill.disabled).toBe(false);
    expect((screen.getByRole("button", { name: "Ahead 50%" }) as HTMLButtonElement).disabled).toBe(false);
    // Review B-30: Autopilot is disabled inside an active space bubble
    expect((screen.getByRole("button", { name: "Autopilot" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Evade Burn" }) as HTMLButtonElement).disabled).toBe(false);

    // 2. Active 6-DOF docking disables combat burns, evade burn, autopilot, run picket, and rock approach pill
    app.picture.spaceDockingData = {
      active: true,
      session_id: "dock.jg.1",
      target_label: "Drifter",
    };
    await tick();
    expect((screen.getByRole("button", { name: "Ahead 50%" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Autopilot" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Evade Burn" }) as HTMLButtonElement).disabled).toBe(true);
    for (const runBtn of screen.getAllByRole("button", { name: "Run Picket" }) as HTMLButtonElement[]) {
      expect(runBtn.disabled).toBe(true);
    }
    expect(rockPill.disabled).toBe(true);
    deck.unmount();
  });

  it("Wave JK: Bridge Holo-Tank deduplicates inline vs torpedoes[] IDs and surfaces inline inbound torpedo TTI", () => {
    const ceres = parseNeighborhoodPack(
      readRepoContent("atlas/neighborhood.ceres_freeport.json"),
      "neighborhood.ceres_freeport",
    );
    const dray = parseShipUnitJson(readRepoContent("units/dray.json"), "tacsim.unit.dray");
    const canvas = document.createElement("canvas");
    const stage = new TacsimStage3D(canvas, {
      onSendCommand: vi.fn(),
      onInteractableTriggered: vi.fn(),
      onFocusedPromptChanged: vi.fn(),
      onPhysicalLocationChanged: vi.fn(),
      isUiBlockingInput: () => false,
    });
    try {
      stage.syncWorldState({
        stationPack: ceres,
        shipTemplate: dray,
        isAboardShip: true,
        serverStationRoomEntry: null,
        serverShipCompartment: "bridge",
        ambient: decodeTacsimRoomAmbient(null),
        visibleActors: [],
        actorSpeech: {},
        actorComposing: {},
        roomMarkers: [],
        stowageCargoKg: 50000,
        holotankData: {
          range_km: 100,
          pdc_range_km: 15,
          contacts: [
            { id: "self", you: true, x_km: 0, y_km: 0, z_km: 0 },
            { id: "t_dup", kind: "missile", torpedo: true, relation: "hostile", x_km: 10, y_km: 0, z_km: 0, tti_s: 9 },
          ],
          torpedoes: [
            { id: "t_dup", relation: "hostile", x_km: 10, y_km: 0, z_km: 0, tti_s: 9 },
          ],
        },
        voyageTransit: null,
        roomRevision: 1,
      });

      const intern = stage as unknown as {
        holotankContactsGroup: { children: Array<{ userData: Record<string, unknown> }> } | null;
        holotankStatusBanner: { lastText: string } | null;
      };
      const torpMeshes = (intern.holotankContactsGroup?.children ?? []).filter(
        (c) => c.userData["holoKind"] === "torpedo",
      );
      expect(torpMeshes).toHaveLength(1);
      expect(intern.holotankStatusBanner?.lastText).toContain("1 Torp");
      expect(intern.holotankStatusBanner?.lastText).toContain("T-9s");
      expect(intern.holotankStatusBanner?.lastText).toContain("[PDC Alert]");
    } finally {
      stage.dispose();
    }
  });

  it("Wave JN: Space Bridge Visor disables fire, torpedo salvo, scan, and thrust controls and hides alpha strike/spinal alignment when hull is wrecked", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 799,
      name: "Drift Kestrel — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#77",
        hull_name: "Drift Kestrel",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.tacsim.orbitalCruiseView = false;
    app.picture.spaceHolotankData = {
      range_km: 80,
      pdc_range_km: 15,
      lock: "raider_jn",
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        { id: "raider_jn", label: "Corsair", kind: "ship", relation: "hostile", locked: true, x_km: 10, y_km: 0, z_km: 0, bearing_deg: 0, pitch_deg: 0 },
      ],
    };
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 0,
      heat_permille: 200,
      delta_v_mps: 300,
      thrust_permille: 500,
      yaw_deg: 0,
      pitch_deg: 0,
      emcon: "combat",
      fire: {
        lock_id: "raider_jn",
        lock: { id: "raider_jn", label: "Corsair", range_m: 10000, facet: "rear" },
        mounts: [
          { id: "laser_jn", family: "laser", mode: "offense", state: "ready", ready_in_ms: 0, damage: 85 },
          { id: "rail_jn", family: "spinal", state: "ready", rounds: 4, rounds_max: 6, damage: 120 },
          { id: "torp_jn", family: "torpedo", state: "ready", rounds: 4, rounds_max: 6, damage: 200 },
        ],
      },
    });
    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    expect(screen.queryByLabelText("spinal target alignment")).toBeNull();
    expect(screen.queryByRole("button", { name: "fire alpha strike volley" })).toBeNull();
    const tacStrip = screen.getByLabelText("space fire control and mounts");
    for (const label of ["Fire Beam", "Fire Railgun", "Launch Torpedo", "Scan", "0%", "50%", "100%"]) {
      const btn = within(tacStrip).getByRole("button", { name: label }) as HTMLButtonElement;
      expect(btn.disabled, `${label} must disable when ship hull is wrecked`).toBe(true);
    }
    const thrust50 = within(tacStrip).getByRole("button", { name: "50%" }) as HTMLButtonElement;
    expect(thrust50.getAttribute("aria-pressed")).toBe("false");
    const salvoGroup = within(tacStrip).getByRole("group", { name: "torpedo salvo size" });
    for (const cnt of ["x1", "x2", "x4"]) {
      const btn = within(salvoGroup).getByRole("button", { name: cnt }) as HTMLButtonElement;
      expect(btn.disabled).toBe(true);
      expect(btn.getAttribute("aria-pressed")).toBe("false");
    }

    deck.unmount();
  });

  it("Wave JO: Space Bridge Visor guards EMCON, Guidance, Doctrine, Laser Posture, Aim/Lead Nose, Autopilot, and Run Picket on wrecked hull & active docking", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 800,
      name: "Drift Kestrel — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#77",
        hull_name: "Drift Kestrel",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.tacsim.orbitalCruiseView = false;
    app.picture.spaceHolotankData = {
      range_km: 80,
      pdc_range_km: 15,
      lock: "raider_jo",
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0, vx_kms: 0, vy_kms: 0, vz_kms: 0 },
        { id: "raider_jo", label: "Corsair", kind: "ship", relation: "hostile", locked: true, x_km: 10, y_km: 0, z_km: 0, vx_kms: 0, vy_kms: 0.4, vz_kms: 0, bearing_deg: 0, pitch_deg: 0 },
        { id: "raider_jo2", label: "Raider Two", kind: "ship", relation: "hostile", x_km: 20, y_km: 5, z_km: 0 },
      ],
    };
    app.tacsim.observeSpaceCockpit({
      seated: true,
      mode: "free_flight",
      bridge: { seat: "command", assigned: true, guidance: "prograde", autopilot: "Ceres" },
      hull_pct: 0,
      heat_permille: 850,
      delta_v_mps: 300,
      thrust_permille: 500,
      yaw_deg: 0,
      pitch_deg: 0,
      emcon: "combat",
      pdc_mode: "auto",
      fire: {
        lock_id: "raider_jo",
        lock: { id: "raider_jo", label: "Corsair", range_m: 10000, facet: "rear" },
        mounts: [
          { id: "laser_jo", family: "laser", mode: "offense", state: "ready", ready_in_ms: 0, damage: 85 },
          { id: "rail_jo", family: "spinal", state: "ready", rounds: 4, rounds_max: 6, flight_ms: 4000, damage: 120 },
        ],
      },
    });
    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    // 1. Wrecked hull disables bridge posture, guidance, aim/lead, doctrine, autopilot, and clears active/pressed flags
    const tacStrip = screen.getByLabelText("space fire control and mounts");
    expect(within(tacStrip).queryByRole("button", { name: "cut thrust to cool ship" })).toBeNull();
    for (const label of [
      "Laser Offense",
      "Laser Defense",
      "Auto Point Defense",
      "Clear Lock",
      "Run Picket",
      "Prograde",
      "Retrograde",
      "Intercept",
      "Match",
      "Decoupled",
      "Battle Stations",
      "Silent Running",
      "Ghost",
      "Combat",
      "Autopilot: Ceres",
    ]) {
      const btn = within(tacStrip).getByRole("button", { name: label }) as HTMLButtonElement;
      expect(btn.disabled, `${label} must disable when hull is wrecked`).toBe(true);
      expect(btn.getAttribute("aria-pressed")).not.toBe("true");
    }
    const emconPill = within(tacStrip).getByRole("button", { name: "ship emcon posture" }) as HTMLButtonElement;
    expect(emconPill.disabled).toBe(true);
    expect(emconPill.getAttribute("aria-pressed")).toBe("false");
    const nextBtn = within(tacStrip).getByRole("button", { name: "cycle next orbital target" }) as HTMLButtonElement;
    expect(nextBtn.disabled).toBe(true);
    const leadBtn = within(tacStrip).getByRole("button", { name: "slew nose to ballistic lead solution" }) as HTMLButtonElement;
    expect(leadBtn.disabled).toBe(true);

    // 2. Restored hull during active 6-DOF docking keeps Guidance & Aim/Lead Nose disabled while re-enabling EMCON/PDC
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 90,
      heat_permille: 200,
      delta_v_mps: 300,
      thrust_permille: 500,
      yaw_deg: 0,
      pitch_deg: 0,
      emcon: "combat",
      pdc_mode: "auto",
      fire: {
        lock_id: "raider_jo",
        lock: { id: "raider_jo", label: "Corsair", range_m: 10000, facet: "rear" },
        mounts: [
          { id: "laser_jo", family: "laser", mode: "offense", state: "ready", ready_in_ms: 0, damage: 85 },
          { id: "rail_jo", family: "spinal", state: "ready", rounds: 4, rounds_max: 6, flight_ms: 4000, damage: 120 },
        ],
      },
    });
    app.picture.spaceDockingData = {
      active: true,
      session_id: "dock.jo.web",
      target_label: "Ceres Collar",
      start_pose: { dx_mm: 0, dy_mm: 0, dz_mm: 4000, vz_mmps: 0 },
    };
    await tick();

    for (const label of ["Prograde", "Retrograde", "Intercept", "Match"]) {
      const btn = within(tacStrip).getByRole("button", { name: label }) as HTMLButtonElement;
      expect(btn.disabled, `${label} must disable during active 6-DOF docking`).toBe(true);
      expect(btn.getAttribute("aria-pressed")).toBe("false");
    }
    expect((within(tacStrip).getByRole("button", { name: "slew nose to ballistic lead solution" }) as HTMLButtonElement).disabled).toBe(true);
    expect((within(tacStrip).getByRole("button", { name: "ship emcon posture" }) as HTMLButtonElement).disabled).toBe(false);

    deck.unmount();
  });

  it("Wave JP: wrecked ship hull disables 60 Hz Dock action slot, badges Tactical slot Wreck, and blocks window Tab/space combat hotkeys", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 801,
      name: "Drift Kestrel — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#77",
        hull_name: "Drift Kestrel",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.tacsim.orbitalCruiseView = false;
    app.picture.spaceHolotankData = {
      range_km: 80,
      lock: "raider_jp",
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        { id: "raider_jp", label: "Corsair", kind: "ship", relation: "hostile", locked: true, x_km: 10, y_km: 0, z_km: 0 },
        { id: "raider_jp2", label: "Raider Two", kind: "ship", relation: "hostile", x_km: 18, y_km: 4, z_km: 0 },
      ],
    };
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 0,
      delta_v_mps: 300,
      fire: {
        lock_id: "raider_jp",
        lock: { id: "raider_jp", label: "Corsair", range_m: 10_000, facet: "rear" },
        mounts: [
          { id: "laser_jp", family: "laser", mode: "offense", state: "ready" },
        ],
      },
    });
    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    const actionBar = screen.getByLabelText("unified context action bar");
    const dockSlot = within(actionBar).getByRole("button", { name: /60 Hz Dock/i }) as HTMLButtonElement;
    expect(dockSlot.disabled).toBe(true);
    const tacSlot = within(actionBar).getByRole("button", { name: /Tactical/i });
    expect(tacSlot.textContent).toContain("Wreck");

    onCmd.mockClear();
    for (const key of ["Tab", " ", "f", "t", "r", "p", "g"]) {
      await fireEvent.keyDown(window, { key });
    }
    expect(onCmd).not.toHaveBeenCalled();

    deck.unmount();
  });

  it("Wave JR: wrecked ship hull and active 6-DOF docking guard Bridge Visor collar, alerts, attitude, burns, salvage, contacts, mounts, and engagement log", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 802,
      name: "Drift Kestrel — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#78",
        hull_name: "Drift Kestrel",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.tacsim.orbitalCruiseView = false;
    app.picture.spaceHolotankData = {
      range_km: 100,
      pdc_range_km: 15,
      lock: "raider_jr",
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        { id: "raider_jr", label: "Corsair", kind: "ship", relation: "hostile", locked: true, x_km: 10, y_km: 0, z_km: 0 },
        { id: "raider_jr2", label: "Raider Two", kind: "ship", relation: "hostile", x_km: 16, y_km: 4, z_km: 0 },
        { id: "hulk_jr", label: "Drifter", kind: "derelict", relation: "neutral", x_km: -12, y_km: 6, z_km: 0 },
      ],
      rocks: [{ id: "R1", spectral: "M-type", range_m: 400, rel_speed_mps: 0.2, x_km: 0.4, y_km: 0, z_km: 0 }],
      torpedoes: [{ id: "torp_jr", hostile: true, x_km: 8, y_km: 0, z_km: 0, tti_s: 14 }],
    };
    app.tacsim.spaceTowTarget = "hulk_jr";
    app.tacsim.spaceCombatEvents = [
      {
        seq: 2,
        kind: "beam",
        tone: "hit",
        tag: "Beam",
        summary: "Laser hit raider_jr2 for 45",
        targetId: "raider_jr2",
      },
    ];
    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      seated: true,
      hull_pct: 0,
      delta_v_mps: 300,
      thrust_permille: 500,
      roll_deg: 0,
      yaw_deg: 0,
      pitch_deg: 0,
      emcon: "combat",
      pdc_mode: "auto",
      mining: {
        matched_rock: "R1",
      },
      fire: {
        lock_id: "raider_jr",
        lock: { id: "raider_jr", label: "Corsair", range_m: 10_000, facet: "rear" },
        mounts: [
          { id: "laser_jr", family: "laser", mode: "offense", state: "ready", ready_in_ms: 0, damage: 80 },
        ],
      },
    });
    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    const tacStrip = screen.getByLabelText("space fire control and mounts");
    for (const label of [
      "Heave To (0%)",
      "All Lasers Defense",
      "Evade Burn",
      "Lock Derelict",
      "Approach Derelict",
      "Dock Derelict",
      "Tow Salvage",
      "Hail",
      "Level 0°",
      "Yaw -15°",
      "Zero",
      "Ahead 50%",
      "Evade Port",
      "Approach Lock",
      "Dock Lock",
      "Release Tow",
    ]) {
      const btn = within(tacStrip).getByRole("button", { name: label }) as HTMLButtonElement;
      expect(btn.disabled, `${label} must disable when own ship hull is wrecked`).toBe(true);
    }
    for (const runBtn of within(tacStrip).getAllByRole("button", { name: "Run Picket" }) as HTMLButtonElement[]) {
      expect(runBtn.disabled).toBe(true);
    }
    for (const pdcBtn of within(tacStrip).getAllByRole("button", { name: "Auto Point Defense" }) as HTMLButtonElement[]) {
      expect(pdcBtn.disabled).toBe(true);
    }
    expect(within(tacStrip).queryByRole("button", { name: "match velocity with locked target" })).toBeNull();
    expect((within(tacStrip).getByRole("button", { name: "Switch laser_jr laser mode" }) as HTMLButtonElement).disabled).toBe(true);
    expect((within(tacStrip).getByLabelText("space hail message") as HTMLInputElement).disabled).toBe(true);
    expect((within(tacStrip).getByRole("button", { name: /Raider Two/i }) as HTMLButtonElement).disabled).toBe(true);
    const collarBtn = document.querySelector(".orbital-collar-hud button.oc-cta") as HTMLButtonElement | null;
    expect(collarBtn).not.toBeNull();
    expect(collarBtn?.disabled).toBe(true);
    expect((within(tacStrip).getByRole("button", { name: /Lock raider_jr2 from/i }) as HTMLButtonElement).disabled).toBe(true);

    // Restored hull + active 6-DOF docking disables attitude roll/slew, contact lock pills, derelict lock/tow, and engagement log lock
    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      seated: true,
      hull_pct: 90,
      delta_v_mps: 300,
      thrust_permille: 500,
      roll_deg: 0,
      yaw_deg: 0,
      pitch_deg: 0,
      emcon: "combat",
      pdc_mode: "auto",
      fire: {
        lock_id: "raider_jr",
        lock: { id: "raider_jr", label: "Corsair", range_m: 10_000, facet: "rear" },
        mounts: [
          { id: "laser_jr", family: "laser", mode: "offense", state: "ready", ready_in_ms: 0, damage: 80 },
        ],
      },
    });
    app.picture.spaceDockingData = {
      active: true,
      session_id: "dock.jr.web",
      target_label: "Drifter",
      start_pose: { dx_mm: 0, dy_mm: 0, dz_mm: 4000, vz_mmps: 0 },
    };
    await tick();
    expect((within(tacStrip).getByRole("button", { name: "Level 0°" }) as HTMLButtonElement).disabled).toBe(true);
    expect((within(tacStrip).getByRole("button", { name: "Yaw -15°" }) as HTMLButtonElement).disabled).toBe(true);
    expect((within(tacStrip).getByRole("button", { name: "Lock Derelict" }) as HTMLButtonElement).disabled).toBe(true);
    expect((within(tacStrip).getByRole("button", { name: /Raider Two/i }) as HTMLButtonElement).disabled).toBe(true);
    expect((within(tacStrip).getByRole("button", { name: /Lock raider_jr2 from/i }) as HTMLButtonElement).disabled).toBe(true);
    expect((within(tacStrip).getByRole("button", { name: "Switch laser_jr laser mode" }) as HTMLButtonElement).disabled).toBe(false);

    deck.unmount();
  });

  it("Wave JV: wrecked ship hull in orbital cruise view surfaces Hull Wrecked alert and Bridge Visor button instead of Battle Stations", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 799,
      name: "Drift Kestrel — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#77",
        hull_name: "Drift Kestrel",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.tacsim.orbitalCruiseView = true;
    app.picture.spaceHolotankData = {
      range_km: 100,
      pdc_range_km: 15,
      lock: "raider_jv",
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        { id: "raider_jv", label: "Corsair", kind: "ship", relation: "hostile", locked: true, x_km: 15, y_km: 0, z_km: 0 },
      ],
      torpedoes: [
        { id: "torp_jv", x_km: 6, y_km: 0, z_km: 0, vx_kms: -1, vy_kms: 0, vz_kms: 0, target_x_km: 0, target_y_km: 0, target_z_km: 0, tti_s: 6 },
      ],
    };
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 0,
      delta_v_mps: 200,
      fire: {
        lock_id: "raider_jv",
        lock: { id: "raider_jv", label: "Corsair", range_m: 15_000, facet: "bow" },
        mounts: [],
      },
    });
    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    const alertEl = screen.getByLabelText("orbital transit combat alert");
    expect(alertEl.textContent?.trim()).toBe("Hull Wrecked");
    expect(alertEl.getAttribute("data-hull-wrecked")).toBe("true");
    const switchBtn = screen.getByLabelText("switch to bridge combat visor") as HTMLButtonElement;
    expect(switchBtn.textContent?.trim()).toBe("Bridge Visor");
    await fireEvent.click(switchBtn);
    await tick();
    expect(app.tacsim.orbitalCruiseView).toBe(false);

    deck.unmount();
  });

  it("Wave JW: Bridge Visor Action Bar disables helm.depart when ship hull is wrecked or 6-DOF docking is active", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 801,
      name: "Drift Kestrel — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#77",
        hull_name: "Drift Kestrel",
        compartment: "bridge",
        docked: true,
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.tacsim.orbitalCruiseView = false;
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 0,
      delta_v_mps: 0,
      fire: { mounts: [] },
    });
    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    const actionBar = screen.getByRole("toolbar", { name: "unified context action bar" });
    const wreckDepart = within(actionBar).getByRole("button", { name: /Hull Wrecked/i }) as HTMLButtonElement;
    expect(wreckDepart.disabled).toBe(true);

    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 95,
      delta_v_mps: 300,
      fire: { mounts: [] },
    });
    app.picture.spaceDockingData = {
      active: true,
      session_id: "dock.jw.web",
      target_label: "Ceres Bay 2",
      start_pose: { dx_mm: 0, dy_mm: 0, dz_mm: 4000, vz_mmps: 0 },
    };
    await tick();
    const dockDepart = within(actionBar).getByRole("button", { name: /Docking Active/i }) as HTMLButtonElement;
    expect(dockDepart.disabled).toBe(true);

    deck.unmount();
  });

  it("Wave KA: Bridge Visor tactical advisories, slew/thrust buttons, contacts strip, and cruise dock guard hull wreck and 6-DOF docking", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 805,
      name: "Drift Kestrel — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#77",
        hull_name: "Drift Kestrel",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.tacsim.orbitalCruiseView = false;
    app.picture.spaceHolotankData = {
      range_km: 100,
      pdc_range_km: 15,
      lock: "raider_ka",
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        {
          id: "raider_ka",
          label: "Corsair",
          kind: "ship",
          relation: "hostile",
          locked: true,
          x_km: 18,
          y_km: 18,
          z_km: 0,
          bearing_deg: 45,
          pitch_deg: 0,
        },
      ],
    };
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 90,
      delta_v_mps: 400,
      thrust_permille: 500,
      emcon: "ghost",
      yaw_deg: 0,
      pitch_deg: 0,
      speed_mps: 320,
      prograde_bearing_deg: 90,
      prograde_pitch_deg: 0,
      fire: {
        lock_id: "raider_ka",
        lock: { id: "raider_ka", label: "Corsair", range_m: 25_000, facet: "bow" },
        mounts: [
          { id: "beam_1", family: "laser", state: "ready", ready_in_ms: 0 },
        ],
      },
    });
    // 1. Active 6-DOF docking surfaces Docking badge in contacts strip & focus pill, and disables slew/thrust buttons
    app.picture.spaceDockingData = {
      active: true,
      session_id: "dock.ka.web",
      target_label: "Ceres Bay 2",
      start_pose: { dx_mm: 0, dy_mm: 0, dz_mm: 4000, vz_mmps: 0 },
    };
    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    expect(screen.getByLabelText("orbital contacts docking active badge").textContent?.trim()).toBe("Docking");
    expect(screen.getByRole("button", { name: "Align Pro" })).toHaveProperty("disabled", true);
    expect(screen.getByRole("button", { name: "Flip Retro" })).toHaveProperty("disabled", true);
    expect(screen.getByLabelText("slew nose to locked target")).toHaveProperty("disabled", true);
    expect(screen.getByRole("button", { name: "50%" })).toHaveProperty("disabled", true);
    const actionBar = screen.getByRole("toolbar", { name: "unified context action bar" });
    expect(actionBar.textContent).toContain("6-DOF Docking Active");

    // 2. Wrecked ship hull disables EMCON advisory button, slew, thrust, and combat alert actions; surfaces Hull Wrecked badge
    app.picture.spaceDockingData = null;
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 0,
      delta_v_mps: 100,
      thrust_permille: 500,
      heat_pct: 95,
      emcon: "ghost",
      yaw_deg: 0,
      pitch_deg: 0,
      speed_mps: 320,
      prograde_bearing_deg: 90,
      prograde_pitch_deg: 0,
      fire: {
        lock_id: "raider_ka",
        lock: { id: "raider_ka", label: "Corsair", range_m: 25_000, facet: "bow" },
        mounts: [
          { id: "beam_1", family: "laser", state: "down", ready_in_ms: 0 },
        ],
      },
    });
    await tick();

    expect(screen.getByLabelText("orbital contacts hull wrecked badge").textContent?.trim()).toBe("Hull Wrecked");
    expect(actionBar.textContent).toContain("Hull Wrecked · Drive Offline");
    expect(screen.getByRole("button", { name: "Align Pro" })).toHaveProperty("disabled", true);
    expect(screen.getByRole("button", { name: "Flip Retro" })).toHaveProperty("disabled", true);
    expect(screen.getByRole("button", { name: "50%" })).toHaveProperty("disabled", true);
    const emconAdvBtn = screen.getByLabelText("space emcon posture advisory").nextElementSibling as HTMLButtonElement;
    expect(emconAdvBtn.disabled).toBe(true);
    const alertsBar = screen.getByLabelText("critical ship combat alerts");
    const alertBtns = within(alertsBar).queryAllByRole("button") as HTMLButtonElement[];
    for (const ab of alertBtns) {
      expect(ab.disabled).toBe(true);
    }

    // 3. Orbital Cruise view when wrecked disables 60 Hz Dock slot and badges Bridge Visor slot Wrecked
    app.tacsim.orbitalCruiseView = true;
    await tick();
    const cruiseBar = screen.getByRole("toolbar", { name: "unified context action bar" });
    const cruiseDockBtn = within(cruiseBar).getByRole("button", { name: /60 Hz Dock/i }) as HTMLButtonElement;
    expect(cruiseDockBtn.disabled).toBe(true);
    const cruiseVisorBtn = within(cruiseBar).getByRole("button", { name: /Bridge Visor/i }) as HTMLButtonElement;
    expect(cruiseVisorBtn.textContent).toContain("Wrecked");

    deck.unmount();
  });

  it("Wave KD: Bridge 3D holotank banner surfaces Hull Wrecked and suppresses In PDC when holotankHullWrecked is true", () => {
    const ceres = parseNeighborhoodPack(
      readRepoContent("atlas/neighborhood.ceres_freeport.json"),
      "neighborhood.ceres_freeport",
    );
    const dray = parseShipUnitJson(readRepoContent("units/dray.json"), "tacsim.unit.dray");
    const canvas = document.createElement("canvas");
    const stage = new TacsimStage3D(canvas, {
      onSendCommand: vi.fn(),
      onInteractableTriggered: vi.fn(),
      onFocusedPromptChanged: vi.fn(),
      onPhysicalLocationChanged: vi.fn(),
      isUiBlockingInput: () => false,
    });
    try {
      const baseSync = {
        stationPack: ceres,
        shipTemplate: dray,
        isAboardShip: true,
        serverStationRoomEntry: null,
        serverShipCompartment: "bridge",
        ambient: decodeTacsimRoomAmbient(null),
        visibleActors: [],
        actorSpeech: {},
        actorComposing: {},
        roomMarkers: [],
        stowageCargoKg: 0,
      };
      const holo = {
        range_km: 100,
        pdc_range_km: 15,
        lock: "raider_kd",
        contacts: [
          { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
          { id: "raider_kd", label: "Corsair", kind: "ship", relation: "hostile", locked: true, x_km: 8, y_km: 0, z_km: 0 },
        ],
      };
      stage.syncWorldState({ ...baseSync, holotankData: holo, holotankHullWrecked: false });
      let statusText = (stage as unknown as { holotankStatusBanner?: { lastText: string } })
        .holotankStatusBanner?.lastText;
      expect(statusText).toContain("[In PDC]");
      expect(statusText).not.toContain("[Hull Wrecked]");

      stage.syncWorldState({ ...baseSync, holotankData: holo, holotankHullWrecked: true });
      statusText = (stage as unknown as { holotankStatusBanner?: { lastText: string } })
        .holotankStatusBanner?.lastText;
      expect(statusText).toContain("[Hull Wrecked]");
      expect(statusText).not.toContain("[In PDC]");

      stage.syncWorldState({ ...baseSync, holotankData: null, holotankHullWrecked: true });
      statusText = (stage as unknown as { holotankStatusBanner?: { lastText: string } })
        .holotankStatusBanner?.lastText;
      expect(statusText).toBe("Holotank Offline — Hull Wrecked");
    } finally {
      stage.dispose();
    }
  });

  it("Wave KE: Bridge Visor disables offensive weapons, salvo, targeting, decouple, silent running, autopilot select, mining laser, and offensive mount rows during docking and suppresses In PDC pills on wreck", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 806,
      name: "Drift Kestrel — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#78",
        hull_name: "Drift Kestrel",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.tacsim.orbitalCruiseView = false;
    app.picture.spaceHolotankData = {
      range_km: 100,
      pdc_range_km: 15,
      lock: "raider_ke1",
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        {
          id: "raider_ke1",
          label: "Corsair-1",
          kind: "ship",
          relation: "hostile",
          locked: true,
          x_km: 8,
          y_km: 0,
          z_km: 0,
        },
        {
          id: "raider_ke2",
          label: "Corsair-2",
          kind: "ship",
          relation: "hostile",
          x_km: 26,
          y_km: 0,
          z_km: 0,
        },
        {
          id: "A",
          label: "Rock A",
          kind: "rock",
          x_km: 0.4,
          y_km: 0,
          z_km: 0,
        },
      ],
    };
    app.tacsim.observeSpaceCockpit({
      seated: true,
      mode: "bubble",
      hull_pct: 95,
      delta_v_mps: 420,
      thrust_permille: 0,
      emcon: "ghost",
      mining: { matched_rock: "A", laser: { rock: "A" } },
      fire: {
        pdc_mode: "POINT",
        lock_id: "raider_ke1",
        lock: { id: "raider_ke1", label: "Corsair-1", range_m: 8000, facet: "bow" },
        mounts: [
          { id: "beam_1", family: "laser", mode: "offense", state: "ready", ready_in_ms: 0, damage_at_lock: 12 },
          { id: "rail_1", family: "spinal", state: "ready", ready_in_ms: 0, rounds: 8, rounds_max: 12, damage_at_lock: 24 },
          { id: "torp_1", family: "tubes", state: "ready", ready_in_ms: 0, rounds: 4, rounds_max: 6, damage_at_lock: 40 },
          { id: "pdc_1", family: "point_defence", mode: "defense", state: "ready", ready_in_ms: 0, rounds: 200, rounds_max: 200 },
        ],
      },
    });
    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    // 1. Healthy baseline: In PDC badges visible; offensive weapons, salvo, targeting, decouple, silent running, autopilot select, mining laser, and mounts enabled
    expect(screen.getByLabelText("locked target in pdc range")).toBeTruthy();
    expect(screen.getByLabelText("contact raider_ke1 inside pdc range")).toBeTruthy();
    expect(screen.getByLabelText("fire alpha strike volley")).toBeTruthy();
    expect((screen.getByRole("button", { name: "Fire Beam" }) as HTMLButtonElement).disabled).toBe(false);
    expect((screen.getByRole("button", { name: "Fire Railgun" }) as HTMLButtonElement).disabled).toBe(false);
    expect((screen.getByRole("button", { name: "Launch Torpedo" }) as HTMLButtonElement).disabled).toBe(false);
    expect((screen.getByRole("button", { name: "x2" }) as HTMLButtonElement).disabled).toBe(false);
    expect((screen.getByLabelText("cycle next orbital target") as HTMLButtonElement).disabled).toBe(false);
    expect((screen.getByRole("button", { name: "Clear Lock" }) as HTMLButtonElement).disabled).toBe(false);
    expect((screen.getByRole("button", { name: "Decouple" }) as HTMLButtonElement).disabled).toBe(false);
    expect((screen.getByRole("button", { name: "Silent Running" }) as HTMLButtonElement).disabled).toBe(false);
    // Review B-30: Autopilot select is disabled while inside an active space bubble with contacts
    expect((screen.getByLabelText("free-flight autopilot destination") as HTMLSelectElement).disabled).toBe(true);

    // 2. Active 6-DOF docking hides alpha strike and disables offensive weapons, salvo, targeting, decouple, silent running, autopilot select, mining laser, and offensive mount rows
    app.picture.spaceDockingData = {
      active: true,
      session_id: "dock.ke.web",
      target_label: "Ceres Bay 3",
      start_pose: { dx_mm: 0, dy_mm: 0, dz_mm: 4000, vz_mmps: 0 },
    };
    await tick();

    expect(screen.queryByLabelText("fire alpha strike volley")).toBeNull();
    for (const btn of [
      screen.getByRole("button", { name: "Fire Beam" }) as HTMLButtonElement,
      screen.getByRole("button", { name: "Fire Railgun" }) as HTMLButtonElement,
      screen.getByRole("button", { name: "Launch Torpedo" }) as HTMLButtonElement,
      screen.getByRole("button", { name: "x1" }) as HTMLButtonElement,
      screen.getByRole("button", { name: "x2" }) as HTMLButtonElement,
      screen.getByLabelText("cycle next orbital target") as HTMLButtonElement,
      screen.getByRole("button", { name: "Clear Lock" }) as HTMLButtonElement,
      screen.getByRole("button", { name: "Decouple" }) as HTMLButtonElement,
      screen.getByRole("button", { name: "Silent Running" }) as HTMLButtonElement,
    ]) {
      expect(btn.disabled).toBe(true);
      expect(btn.title).toContain("6-DOF docking approach active");
    }
    expect((screen.getByRole("button", { name: "x1" }) as HTMLButtonElement).getAttribute("aria-pressed")).toBe("false");
    expect((screen.getByRole("button", { name: "Decouple" }) as HTMLButtonElement).getAttribute("aria-pressed")).toBe("false");
    expect((screen.getByRole("button", { name: "Silent Running" }) as HTMLButtonElement).getAttribute("aria-pressed")).toBe("false");
    expect((screen.getByLabelText("free-flight autopilot destination") as HTMLSelectElement).disabled).toBe(true);
    const collarCta = deck.container.querySelector(".oc-cta") as HTMLButtonElement;
    expect(collarCta.disabled).toBe(true);
    expect(collarCta.title).toContain("6-DOF docking approach active");
    const mountBtns = Array.from(deck.container.querySelectorAll(".mount-fire-btn")) as HTMLButtonElement[];
    expect(mountBtns[0]!.disabled).toBe(true);
    expect(mountBtns[0]!.title).toContain("6-DOF docking approach active");
    expect(mountBtns[3]!.disabled).toBe(false);
    expect((screen.getByRole("button", { name: "Battle Stations" }) as HTMLButtonElement).disabled).toBe(false);

    // 3. Hull wrecked suppresses both locked target and contact pill In PDC badges
    app.picture.spaceDockingData = null;
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 0,
      delta_v_mps: 420,
      thrust_permille: 0,
      emcon: "ghost",
      fire: {
        pdc_mode: "POINT",
        lock_id: "raider_ke1",
        lock: { id: "raider_ke1", label: "Corsair-1", range_m: 8000, facet: "bow" },
        mounts: [
          { id: "beam_1", family: "laser", mode: "offense", state: "down", ready_in_ms: 0 },
        ],
      },
    });
    await tick();

    expect(screen.queryByLabelText("locked target in pdc range")).toBeNull();
    expect(screen.queryByLabelText("contact raider_ke1 inside pdc range")).toBeNull();

    deck.unmount();
  });

  it("Wave KF: Bridge Visor Contest Claim disables on hull wreck and docking, and Align Pro / Flip Retro / thrust presets clear aria-pressed during docking", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 807,
      name: "Drift Kestrel — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#79",
        hull_name: "Drift Kestrel",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.tacsim.orbitalCruiseView = false;
    app.picture.spaceHolotankData = {
      range_km: 100,
      pdc_range_km: 15,
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        { id: "A", label: "Rock A", kind: "rock", x_km: 0.4, y_km: 0, z_km: 0 },
      ],
    };
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 94,
      delta_v_mps: 320,
      thrust_permille: 500,
      emcon: "standard",
      yaw_deg: 90,
      pitch_deg: 0,
      speed_mps: 240,
      prograde_bearing_deg: 90,
      prograde_pitch_deg: 0,
      mining: { matched_rock: "A", laser: { rock: "A" } },
      fire: {
        mounts: [{ id: "beam_1", family: "laser", mode: "offense", state: "ready", ready_in_ms: 0 }],
      },
    });
    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    // 1. Healthy baseline: Contest Claim enabled; Align Pro & 50% thrust active/pressed
    const contestBtn = screen.getByRole("button", { name: "Contest Claim" }) as HTMLButtonElement;
    const alignProBtn = screen.getByRole("button", { name: "Align Pro" }) as HTMLButtonElement;
    const thrust50Btn = screen.getByRole("button", { name: "50%" }) as HTMLButtonElement;
    expect(contestBtn.disabled).toBe(false);
    expect(alignProBtn.getAttribute("aria-pressed")).toBe("true");
    expect(thrust50Btn.getAttribute("aria-pressed")).toBe("true");

    // 2. Active 6-DOF docking disables Contest Claim and clears aria-pressed/active on Align Pro, Flip Retro, and thrust presets
    app.picture.spaceDockingData = {
      active: true,
      session_id: "dock.kf.web",
      target_label: "Ceres Bay 2",
      start_pose: { dx_mm: 0, dy_mm: 0, dz_mm: 4000, vz_mmps: 0 },
    };
    await tick();
    expect(contestBtn.disabled).toBe(true);
    expect(contestBtn.title).toContain("6-DOF docking approach active");
    expect(alignProBtn.disabled).toBe(true);
    expect(alignProBtn.getAttribute("aria-pressed")).toBe("false");
    expect(alignProBtn.classList.contains("active")).toBe(false);
    expect(thrust50Btn.disabled).toBe(true);
    expect(thrust50Btn.getAttribute("aria-pressed")).toBe("false");
    expect(thrust50Btn.classList.contains("active")).toBe(false);

    // 3. Hull wrecked disables Contest Claim with Hull wrecked tooltip
    app.picture.spaceDockingData = null;
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 0,
      delta_v_mps: 320,
      thrust_permille: 500,
      emcon: "standard",
      mining: { matched_rock: "A", laser: { rock: "A" } },
      fire: {
        mounts: [{ id: "beam_1", family: "laser", mode: "offense", state: "down", ready_in_ms: 0 }],
      },
    });
    await tick();
    expect(contestBtn.disabled).toBe(true);
    expect(contestBtn.title).toContain("Hull wrecked");

    deck.unmount();
  });

  it("Wave KJ: Space Helm and Orbital Cruise action bars disable Eng Sim Bay during active docking or wrecked ship hull", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 808,
      name: "Drift Kestrel — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#80",
        hull_name: "Drift Kestrel",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.trade = {
      ...app.tacsim.trade,
      voyage: {
        status: "under_way",
        origin: "Ceres Freeport",
        destination: "Stickney Yards",
        leg: 1,
        legs: 2,
        etaIcDays: "4.2",
        etaUtc: "14:00 UTC",
        etaRealSeconds: 600,
        progressPermille: 400,
        capturedAtMs: Date.now(),
        summary: "Under way",
      },
    };
    app.tacsim.sitAtBridgeHelm();
    app.tacsim.orbitalCruiseView = false;
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 92,
      delta_v_mps: 300,
      fire: { mounts: [] },
    });
    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    // 1. Healthy under-way baseline: Eng Sim Bay enabled
    const bar = screen.getByRole("toolbar", { name: "unified context action bar" });
    expect((within(bar).getByRole("button", { name: /Eng Sim Bay/i }) as HTMLButtonElement).disabled).toBe(false);

    // 2. Active 6-DOF docking disables Eng Sim Bay slot
    app.picture.spaceDockingData = {
      active: true,
      session_id: "dock.kj.web",
      target_label: "Ceres Bay 2",
      start_pose: { dx_mm: 0, dy_mm: 0, dz_mm: 4000, vz_mmps: 0 },
    };
    await tick();
    const dockSimBtn = within(bar).getByRole("button", { name: /Eng Sim Bay/i }) as HTMLButtonElement;
    expect(dockSimBtn.disabled).toBe(true);
    expect(dockSimBtn.title).toContain("6-DOF docking approach active");

    // 3. Wrecked ship hull disables Eng Sim Bay in both Bridge Visor and Orbital Cruise action bars
    app.picture.spaceDockingData = null;
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 0,
      delta_v_mps: 300,
      fire: { mounts: [] },
    });
    await tick();
    const wreckSimBtn = within(bar).getByRole("button", { name: /Eng Sim Bay/i }) as HTMLButtonElement;
    expect(wreckSimBtn.disabled).toBe(true);
    expect(wreckSimBtn.textContent).toContain("Offline");

    app.tacsim.orbitalCruiseView = true;
    await tick();
    const cruiseSimBtn = within(bar).getByRole("button", { name: /Eng Sim Bay/i }) as HTMLButtonElement;
    expect(cruiseSimBtn.disabled).toBe(true);
    expect(cruiseSimBtn.textContent).toContain("Offline");

    deck.unmount();
  });

  it("Wave KL: wrecked ship incoming torpedo alert bar suppresses PDC range/manual/laser warnings and in-pdc chip glow", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 809,
      name: "Drift Kestrel — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#80",
        hull_name: "Drift Kestrel",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.picture.observeSpaceHolotank({
      range_km: 100,
      pdc_range_km: 18,
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        { id: "t_kl1", label: "Torp 1", kind: "torpedo", relation: "hostile", x_km: 8, y_km: 0, z_km: 0, tti_s: 12 },
      ],
    });
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 90,
      delta_v_mps: 200,
      pdc_mode: "MAN",
      fire: {
        mounts: [{ id: "laser_kl", family: "laser", mode: "offense", state: "ready" }],
      },
    });
    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    const healthyAlert = screen.getByLabelText("incoming torpedo alert");
    expect(healthyAlert.textContent).toContain("In PDC Range (1)");
    expect(healthyAlert.textContent).toContain("PDC Manual!");
    expect(healthyAlert.textContent).toContain("0 Def Lasers");
    expect(healthyAlert.querySelector(".torp-chip")?.classList.contains("in-pdc")).toBe(true);

    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 0,
      delta_v_mps: 200,
      pdc_mode: "MAN",
      fire: {
        mounts: [{ id: "laser_kl", family: "laser", mode: "offense", state: "ready" }],
      },
    });
    await tick();

    const wreckedAlert = screen.getByLabelText("incoming torpedo alert");
    expect(wreckedAlert.textContent).not.toContain("In PDC Range");
    expect(wreckedAlert.textContent).not.toContain("PDC Manual!");
    expect(wreckedAlert.textContent).not.toContain("0 Def Lasers");
    expect(wreckedAlert.querySelector(".torp-chip")?.classList.contains("in-pdc")).toBe(false);

    deck.unmount();
  });

  it("Wave KS: Bridge Helm & Ship Deck action bar guards Step Ashore, Plan, Orbital View, 0 dV Dock, and closed docking state", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 810,
      name: "Drift Kestrel — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#81",
        hull_name: "Drift Kestrel",
        compartment: "bridge",
        port: "ceres",
        docked: true,
      },
    } as unknown as RoomView);
    const realSkyChart = JSON.parse(
      readFileSync(resolve(process.cwd(), "src/lib/fixtures/chart/sky_chart.json"), "utf8"),
    );
    const stickneyRoute = realSkyChart.chart.routes.find(
      (r: { venue?: string; body?: string }) => r.venue === "stickney" || r.body === "phobos",
    );
    if (stickneyRoute?.loaded) {
      stickneyRoute.to = "Stickney Yards";
      stickneyRoute.loaded.burn_t = 50;
      stickneyRoute.loaded.crew_days = 5;
      stickneyRoute.loaded.total_s = 356_451;
    }
    app.chart.applyKeyframe(realSkyChart);
    app.tacsim.selectedDestination = "stickney";
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "ceres",
      balance_minor: 500_000,
      listings: [],
      ship: {
        hull_id: "#81",
        hull_name: "Drift Kestrel",
        docked: true,
        port: "ceres",
        stowage: {
          cargo_kg: 0,
          cargo_limit_kg: 100_000,
          tank_kg: 10_000,
          tank_limit_kg: 80_000,
          stores_days: 1,
          stores_limit_days: 120,
          items: [],
        },
      },
    });
    app.tacsim.sitAtBridgeHelm();
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 90,
      delta_v_mps: 0,
      fire: { mounts: [] },
    });

    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    const bar = screen.getByRole("toolbar", { name: "unified context action bar" });
    // 1. Docked with 0 m/s dV & low supplies -> 60 Hz Dock disabled on dry dV, Step Ashore & Plan enabled
    const dryDockBtn = within(bar).getByRole("button", { name: /60 Hz Dock/i }) as HTMLButtonElement;
    expect(dryDockBtn.disabled).toBe(true);
    expect(dryDockBtn.title).toContain("0 m/s delta-V");
    expect(within(bar).getByRole("button", { name: /Step Ashore \(Refuel\)/i })).toBeTruthy();
    expect((within(bar).getByRole("button", { name: /Plan Stickney Yards/i }) as HTMLButtonElement).disabled).toBe(false);

    // 2. A live docking frame hides Step Ashore (Refuel), disables Plan, shows Abort 60 Hz Dock, and updates Ship Deck focus
    app.picture.spaceMode = "docking";
    app.picture.spaceDockingData = { active: true };
    await tick();
    expect(within(bar).queryByRole("button", { name: /Step Ashore \(Refuel\)/i })).toBeNull();
    expect((within(bar).getByRole("button", { name: /Plan Stickney Yards/i }) as HTMLButtonElement).disabled).toBe(true);
    expect(within(bar).getByRole("button", { name: /Abort 60 Hz Dock/i })).toBeTruthy();

    app.tacsim.standFromBridgeHelm();
    await tick();
    expect(bar.textContent).toContain("Drift Kestrel · 6-DOF Docking Active");

    // 3. Closed docking object does NOT falsely trigger docking -> Plan re-enables
    app.tacsim.sitAtBridgeHelm();
    app.picture.spaceMode = "space_cockpit";
    app.picture.spaceDockingData = { active: false, closed: true };
    await tick();
    expect((within(bar).getByRole("button", { name: /Plan Stickney Yards/i }) as HTMLButtonElement).disabled).toBe(false);

    // 4. Wrecked hull hides Step Ashore (Refuel), disables Plan, and badges Ship Deck Hull Wrecked
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 0,
      delta_v_mps: 200,
      fire: { mounts: [] },
    });
    await tick();
    expect(within(bar).queryByRole("button", { name: /Step Ashore \(Refuel\)/i })).toBeNull();
    expect((within(bar).getByRole("button", { name: /Plan Stickney Yards/i }) as HTMLButtonElement).disabled).toBe(true);
    app.tacsim.standFromBridgeHelm();
    await tick();
    expect(bar.textContent).toContain("Drift Kestrel · Hull Wrecked");

    deck.unmount();
  });

  it("Wave KT: Ship Deck quick actions, visor title, and arrival handoff guard wrecked and active docking states", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 811,
      name: "Drift Kestrel — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#82",
        hull_name: "Drift Kestrel",
        compartment: "bridge",
        port: "ceres",
        docked: true,
      },
    } as unknown as RoomView);
    const realSkyChart = JSON.parse(
      readFileSync(resolve(process.cwd(), "src/lib/fixtures/chart/sky_chart.json"), "utf8"),
    );
    const stickneyRoute = realSkyChart.chart.routes.find(
      (r: { venue?: string; body?: string }) => r.venue === "stickney" || r.body === "phobos",
    );
    if (stickneyRoute?.loaded) {
      stickneyRoute.to = "Stickney Yards";
      stickneyRoute.loaded.burn_t = 50;
      stickneyRoute.loaded.crew_days = 5;
      stickneyRoute.loaded.total_s = 356_451;
    }
    app.chart.applyKeyframe(realSkyChart);
    app.tacsim.selectedDestination = "stickney";
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "ceres",
      balance_minor: 500_000,
      listings: [],
      ship: {
        hull_id: "#82",
        hull_name: "Drift Kestrel",
        docked: true,
        port: "ceres",
        stowage: {
          cargo_kg: 0,
          cargo_limit_kg: 100_000,
          tank_kg: 10_000,
          tank_limit_kg: 80_000,
          stores_days: 1,
          stores_limit_days: 120,
          items: [],
        },
      },
    });
    app.tacsim.recentArrivalPort = "Ceres Freeport";
    app.tacsim.sitAtBridgeHelm();
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 90,
      delta_v_mps: 200,
      fire: { mounts: [] },
    });

    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    // 1. Healthy docked baseline: visor shows Docked and arrival handoff shows Step Ashore
    expect(document.querySelector(".visor-title")?.textContent).toContain("Bridge Flight Deck · Docked");
    expect(screen.getByLabelText("voyage arrival handoff")).toBeTruthy();

    // 2. Active docking updates visor title, hides arrival handoff, and filters/disables Ship Deck Step Ashore & Eng Sim Bay
    app.picture.observeSpaceDocking({ active: true, session_id: "dock.kt.1" });
    await tick();
    expect(document.querySelector(".visor-title")?.textContent).toContain("Bridge Visor · 6-DOF Docking");
    expect(screen.queryByLabelText("voyage arrival handoff")).toBeNull();

    app.tacsim.standFromBridgeHelm();
    await tick();
    const bar = screen.getByRole("toolbar", { name: "unified context action bar" });
    expect(within(bar).queryByRole("button", { name: /Step Ashore/i })).toBeNull();
    expect((within(bar).getByRole("button", { name: /Eng Sim Bay/i }) as HTMLButtonElement).disabled).toBe(true);

    // 3. Wrecked hull updates visor title, hides arrival handoff, and filters/disables Ship Deck Step Ashore & Eng Sim Bay (Offline)
    app.picture.observeSpaceDocking({ active: false, closed: true });
    app.tacsim.sitAtBridgeHelm();
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 0,
      delta_v_mps: 0,
      fire: { mounts: [] },
    });
    await tick();
    expect(document.querySelector(".visor-title")?.textContent).toContain("Bridge Visor · Hull Wrecked");
    expect(screen.queryByLabelText("voyage arrival handoff")).toBeNull();

    app.tacsim.standFromBridgeHelm();
    await tick();
    expect(within(bar).queryByRole("button", { name: /Step Ashore/i })).toBeNull();
    const engBtn = within(bar).getByRole("button", { name: /Eng Sim Bay/i }) as HTMLButtonElement;
    expect(engBtn.disabled).toBe(true);
    expect(engBtn.textContent).toContain("Offline");

    deck.unmount();
  });

  it("Wave LF: Bridge Visor suppresses offensive strike band, firing solution, intercept advisory, spinal alignment & In PDC on wreck/docking while keeping Abort Dock live when wrecked", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 808,
      name: "Drift Kestrel — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#88",
        hull_name: "Drift Kestrel",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.picture.spaceHolotankData = {
      pdc_range_km: 15,
      contacts: [
        { id: "self", you: true, x_km: 0, y_km: 0, z_km: 0 },
        { id: "raider_lf", label: "Corsair", kind: "ship", relation: "hostile", locked: true, x_km: 0, y_km: 8, z_km: 0, bearing_deg: 90, pitch_deg: 0, closing_mps: -40 },
        { id: "hulk_lf", label: "Drifter Hulk", kind: "derelict", relation: "derelict", locked: false, x_km: 5, y_km: 0, z_km: 0, bearing_deg: 45, pitch_deg: 0 },
      ],
    };
    const fireFrame = {
      lock_id: "raider_lf",
      lock: { id: "raider_lf", label: "Corsair", range_m: 8_000, facet: "rear" },
      mounts: [
        { id: "beam_lf", family: "laser", mode: "offense", state: "ready", ready_in_ms: 0, damage: 70 },
        { id: "rail_lf", family: "spinal", state: "ready", rounds: 4, rounds_max: 6, damage: 120 },
      ],
    };

    // 1. Healthy undocked shows strike diagram, firing solution, intercept advisory, spinal alignment & In PDC
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 90,
      delta_v_mps: 300,
      yaw_deg: 0,
      pitch_deg: 0,
      fire: fireFrame,
    });
    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    expect(screen.getByLabelText("five band strike diagram")).toBeTruthy();
    expect(screen.getByLabelText("space weapon firing solution")).toBeTruthy();
    expect(screen.getByLabelText("space intercept maneuver advisory")).toBeTruthy();
    expect(screen.getByLabelText("spinal target alignment")).toBeTruthy();
    expect(screen.getByLabelText("locked target in pdc range")).toBeTruthy();

    // 2. Active 6-DOF docking suppresses offensive strike band, firing solution, intercept advisory & In PDC, and disables Slew to Lock
    app.picture.spaceDockingData = { active: true, target_label: "Ceres Bay 2" };
    await tick();

    expect(screen.queryByLabelText("five band strike diagram")).toBeNull();
    expect(screen.queryByLabelText("space weapon firing solution")).toBeNull();
    expect(screen.queryByLabelText("space intercept maneuver advisory")).toBeNull();
    expect((screen.getByLabelText("slew nose to locked target") as HTMLButtonElement).disabled).toBe(true);
    expect(screen.queryByLabelText("locked target in pdc range")).toBeNull();

    // 3. Wrecked hull during active docking also suppresses spinal alignment while keeping Abort Dock buttons clickable (+helm/dock abort)
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 0,
      delta_v_mps: 0,
      yaw_deg: 0,
      pitch_deg: 0,
      fire: fireFrame,
    });
    await tick();

    expect(screen.queryByLabelText("five band strike diagram")).toBeNull();
    expect(screen.queryByLabelText("space weapon firing solution")).toBeNull();
    expect(screen.queryByLabelText("space intercept maneuver advisory")).toBeNull();
    expect(screen.queryByLabelText("spinal target alignment")).toBeNull();
    const abortBtns = screen.getAllByRole("button", { name: "Abort Dock" }) as HTMLButtonElement[];
    expect(abortBtns.length).toBeGreaterThanOrEqual(2);
    for (const btn of abortBtns) {
      expect(btn.disabled, "Abort Dock must remain clickable even when wrecked mid-dock").toBe(false);
    }
    onCmd.mockClear();
    await fireEvent.click(abortBtns[0]!);
    expect(onCmd).toHaveBeenCalledWith("+helm/dock abort");

    deck.unmount();
  });

  it("Wave LI: Bridge Visor shows Hull Wrecked readiness, hides beam badge on wreck, and guards Customs Submit during docking & wreck", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 809,
      name: "Phoenix — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#89",
        hull_name: "Phoenix",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 90,
      delta_v_mps: 300,
      fire: {
        lock_id: "raider_li",
        lock: { id: "raider_li", label: "Corsair", range_m: 10_000, facet: "front" },
        mounts: [
          { id: "beam_1", family: "laser", mode: "offense", state: "ready", ready_in_ms: 0, damage_at_lock: 14 },
        ],
      },
    });
    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    expect(screen.getByLabelText("space weapon readiness summary").textContent).toContain("1/1 ready");
    expect(screen.getByLabelText("beam laser readiness").textContent).toContain("1 Rdy");
    expect((screen.getByRole("button", { name: "Customs Submit" }) as HTMLButtonElement).disabled).toBe(false);

    // Active 6-DOF docking disables Customs Submit
    app.picture.spaceDockingData = { active: true, target_label: "Ceres Bay 4" };
    await tick();
    const customsDock = screen.getByRole("button", { name: "Customs Submit" }) as HTMLButtonElement;
    expect(customsDock.disabled).toBe(true);
    expect(customsDock.title).toContain("6-DOF docking approach active");

    // Hull wrecked shows Hull Wrecked readiness pill, hides beam laser readiness badge, and keeps Customs Submit disabled
    app.picture.spaceDockingData = null;
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 0,
      delta_v_mps: 0,
      fire: {
        lock_id: "raider_li",
        lock: { id: "raider_li", label: "Corsair", range_m: 10_000, facet: "front" },
        mounts: [
          { id: "beam_1", family: "laser", mode: "offense", state: "ready", ready_in_ms: 0, damage_at_lock: 14 },
        ],
      },
    });
    await tick();
    expect(screen.getByLabelText("space weapon readiness summary").textContent?.trim()).toBe("Hull Wrecked");
    expect(screen.queryByLabelText("beam laser readiness")).toBeNull();
    const customsWreck = screen.getByRole("button", { name: "Customs Submit" }) as HTMLButtonElement;
    expect(customsWreck.disabled).toBe(true);
    expect(customsWreck.title).toContain("Hull wrecked");

    deck.unmount();
  });

  it("Wave LJ: Bridge 3D holotank suppresses PDC Alert & In PDC on wreck/docking, tags [Docking], and extinguishes orbital drive plume on wreck", () => {
    const ceres = parseNeighborhoodPack(
      readRepoContent("atlas/neighborhood.ceres_freeport.json"),
      "neighborhood.ceres_freeport",
    );
    const dray = parseShipUnitJson(readRepoContent("units/dray.json"), "tacsim.unit.dray");
    const canvas = document.createElement("canvas");
    const stage = new TacsimStage3D(canvas, {
      onSendCommand: vi.fn(),
      onInteractableTriggered: vi.fn(),
      onFocusedPromptChanged: vi.fn(),
      onPhysicalLocationChanged: vi.fn(),
      isUiBlockingInput: () => false,
    });
    try {
      const baseSync = {
        stationPack: ceres,
        shipTemplate: dray,
        isAboardShip: true,
        serverStationRoomEntry: null,
        serverShipCompartment: "bridge",
        ambient: decodeTacsimRoomAmbient(null),
        visibleActors: [],
        actorSpeech: {},
        actorComposing: {},
        roomMarkers: [],
        stowageCargoKg: 0,
      };
      const holo = {
        range_km: 100,
        pdc_range_km: 15,
        lock: "raider_lj",
        contacts: [
          { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
          { id: "raider_lj", label: "Corsair", kind: "ship", relation: "hostile", locked: true, x_km: 8, y_km: 0, z_km: 0 },
        ],
        torpedoes: [
          { id: "t_lj", x_km: 6, y_km: 0, z_km: 0, target_x_km: 0, target_y_km: 0, target_z_km: 0, tti_s: 5 },
        ],
      };

      const stageInternal = stage as unknown as {
        holotankStatusBanner?: { lastText: string };
        holotankContactsGroup: { children: Array<{ userData: Record<string, unknown> }> } | null;
        orbitalPlumeMesh: { visible: boolean } | null;
      };

      // 1. Healthy undocked: shows [In PDC] and [PDC Alert], pdcRing userData.pdcAlert === true
      stage.syncWorldState({
        ...baseSync,
        holotankData: holo,
        holotankHullWrecked: false,
        holotankDockingActive: false,
      });
      const healthyChildCount = stageInternal.holotankContactsGroup?.children.length ?? 0;
      expect(stageInternal.holotankStatusBanner?.lastText).toContain("[In PDC]");
      expect(stageInternal.holotankStatusBanner?.lastText).toContain("[PDC Alert]");
      const pdcRingHealthy = stageInternal.holotankContactsGroup?.children.find(
        (c) => c.userData["holoKind"] === "pdc_envelope",
      );
      expect(pdcRingHealthy?.userData["pdcAlert"]).toBe(true);

      // 2. Active docking: suppresses [In PDC] & [PDC Alert], tags [Docking], preserves children cardinality
      stage.syncWorldState({
        ...baseSync,
        holotankData: holo,
        holotankHullWrecked: false,
        holotankDockingActive: true,
      });
      expect(stageInternal.holotankContactsGroup?.children.length).toBe(healthyChildCount);
      expect(stageInternal.holotankStatusBanner?.lastText).toContain("[Docking]");
      expect(stageInternal.holotankStatusBanner?.lastText).not.toContain("[In PDC]");
      expect(stageInternal.holotankStatusBanner?.lastText).not.toContain("[PDC Alert]");
      const pdcRingDock = stageInternal.holotankContactsGroup?.children.find(
        (c) => c.userData["holoKind"] === "pdc_envelope",
      );
      expect(pdcRingDock?.userData["pdcAlert"]).toBe(false);

      // 3. Hull wrecked: suppresses [PDC Alert] & [In PDC], surfaces [Hull Wrecked], and extinguishes orbital plume
      stage.syncWorldState({
        ...baseSync,
        holotankData: holo,
        holotankHullWrecked: true,
        holotankDockingActive: false,
        orbitalMode: { active: true, departureStartedAtMs: null, destination: "Stickney", progress01: 0.4 },
      });
      expect(stageInternal.holotankStatusBanner?.lastText).toContain("[Hull Wrecked]");
      expect(stageInternal.holotankStatusBanner?.lastText).not.toContain("[PDC Alert]");
      expect(stageInternal.holotankStatusBanner?.lastText).not.toContain("[In PDC]");
      const pdcRingWreck = stageInternal.holotankContactsGroup?.children.find(
        (c) => c.userData["holoKind"] === "pdc_envelope",
      );
      expect(pdcRingWreck?.userData["pdcAlert"]).toBe(false);
      if (stageInternal.orbitalPlumeMesh) {
        expect(stageInternal.orbitalPlumeMesh.visible).toBe(false);
      }
    } finally {
      stage.dispose();
    }
  });

  it("Wave LM: Bridge Visor hides Burn endurance & Cut Burn at 0 dV or hull wreck and renders PDC Off on pdc_mode OFF", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 806,
      name: "Drift Kestrel — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#78",
        hull_name: "Drift Kestrel",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.picture.observeSpaceHolotank({
      range_km: 100,
      pdc_range_km: 15,
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0, ax_mps2: 15, ay_mps2: 0, az_mps2: 0 },
      ],
    });
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 90,
      delta_v_mps: 400,
      thrust_permille: 500,
      pdc_mode: "MAN",
      fire: { mounts: [{ id: "laser_lm", family: "laser", mode: "offense", state: "ready" }] },
    });

    const deck = render(TacsimSceneDeck, { props: { app, onCmd: vi.fn() } });
    await tick();

    // 1. Healthy burning ship with dV > 0 shows burn endurance & PDC Manual button
    expect(screen.getByLabelText("ship burn endurance")).toBeTruthy();
    expect(screen.getByRole("button", { name: "PDC Manual" })).toBeTruthy();

    // 2. 0 dV suppresses phantom burn endurance & Cut Burn button
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 90,
      delta_v_mps: 0,
      thrust_permille: 500,
      pdc_mode: "MAN",
      fire: { mounts: [{ id: "laser_lm", family: "laser", mode: "offense", state: "ready" }] },
    });
    await tick();
    expect(screen.queryByLabelText("ship burn endurance")).toBeNull();
    expect(screen.queryByLabelText("cut burn thrust to zero")).toBeNull();

    // 3. Disabled hull (even with hull_pct > 0!) also suppresses burn endurance & Cut Burn
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 55,
      disabled: true,
      hull_status: "disabled",
      delta_v_mps: 400,
      thrust_permille: 500,
      pdc_mode: "MAN",
      fire: { mounts: [{ id: "laser_lm", family: "laser", mode: "offense", state: "ready" }] },
    });
    await tick();
    expect(screen.queryByLabelText("ship burn endurance")).toBeNull();
    expect(screen.queryByLabelText("cut burn thrust to zero")).toBeNull();

    deck.unmount();
  });

  it("Wave LN: Bridge Visor torpedo alert distinguishes PDC Off!/Offense!, hides In PDC during docking, and guards Picket Submit Inspection on wreck & docking", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 806,
      name: "Drift Kestrel — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#78",
        hull_name: "Drift Kestrel",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.picture.observeSpaceHolotank({
      range_km: 100,
      pdc_range_km: 15,
      contacts: [{ id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 }],
      torpedoes: [
        { id: "t_ln", x_km: 6, y_km: 0, z_km: 0, target_x_km: 0, target_y_km: 0, target_z_km: 0, tti_s: 5 },
      ],
    });
    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      seated: true,
      hull_pct: 90,
      delta_v_mps: 400,
      pdc_mode: "MAN",
      fire: { mounts: [{ id: "laser_ln", family: "laser", mode: "offense", state: "ready" }] },
    });

    const deck = render(TacsimSceneDeck, { props: { app, onCmd: vi.fn() } });
    await tick();

    // 1. Healthy undocked with PDC MAN shows PDC Manual!, In PDC Range, and enabled Submit Inspection
    const alertMan = screen.getByLabelText("incoming torpedo alert");
    expect(alertMan.textContent).toContain("PDC Manual!");
    expect(alertMan.textContent).toContain("In PDC Range (1)");
    expect(alertMan.querySelector(".torp-chip")?.classList.contains("in-pdc")).toBe(true);
    const submitBtn = screen.getByRole("button", { name: "Submit Inspection" }) as HTMLButtonElement;
    expect(submitBtn.disabled).toBe(false);

    // 2. Switching to PDC AUTO clears PDC Manual!
    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      seated: true,
      hull_pct: 90,
      delta_v_mps: 400,
      pdc_mode: "AUTO",
      fire: { mounts: [{ id: "laser_ln", family: "laser", mode: "offense", state: "ready" }] },
    });
    await tick();
    expect(screen.getByLabelText("incoming torpedo alert").textContent).not.toContain("PDC Manual!");

    // 3. Active docking suppresses In PDC Range & .in-pdc glow and disables Submit Inspection
    app.picture.observeSpaceDocking({
      active: true,
      session_id: "dock.ln.web",
      target_label: "Ceres Bay 6",
      start_pose: { dx_mm: 0, dy_mm: 0, dz_mm: 2000, vz_mmps: 100 },
    });
    await tick();
    const alertDock = screen.getByLabelText("incoming torpedo alert");
    expect(alertDock.textContent).not.toContain("In PDC Range");
    expect(alertDock.querySelector(".torp-chip")?.classList.contains("in-pdc")).toBe(false);
    expect((screen.getByRole("button", { name: "Submit Inspection" }) as HTMLButtonElement).disabled).toBe(true);

    // 4. Undocked & wrecked hull disables Submit Inspection
    app.picture.observeSpaceDocking({ active: false, closed: true });
    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      seated: true,
      hull_pct: 0,
      delta_v_mps: 0,
      pdc_mode: "OFF",
      fire: { mounts: [{ id: "laser_ln", family: "laser", mode: "offense", state: "ready" }] },
    });
    await tick();
    expect((screen.getByRole("button", { name: "Submit Inspection" }) as HTMLButtonElement).disabled).toBe(true);

    deck.unmount();
  });

  it("Wave LO: Bridge Visor mutes lock pill & contact In PDC on docking and hides weapon inventory badges, cooldown sweep & Ready mount state on wreck", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 834,
      name: "Vesper — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#84",
        hull_name: "Vesper",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.picture.observeSpaceHolotank({
      range_km: 100,
      pdc_range_km: 15,
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        { id: "raider_lo", label: "Corsair", relation: "hostile", kind: "ship", x_km: 10, y_km: 0, z_km: 0 },
      ],
    });
    const fireFrame = {
      pdc_mode: "AUTO",
      lock_id: "raider_lo",
      lock: { id: "raider_lo", label: "Corsair", range_m: 10000, facet: "front" },
      mounts: [
        { id: "beam_1", family: "laser", mode: "offense", state: "ready" },
        { id: "rail_1", family: "spinal", state: "cycling", ready_in_ms: 4500, rounds: 6, rounds_max: 8 },
        { id: "tube_1", family: "tubes", state: "ready", rounds: 10, rounds_max: 12 },
        { id: "pdc_1", family: "point_defence", state: "ready", rounds: 240, rounds_max: 300 },
      ],
    };
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 95,
      delta_v_mps: 500,
      fire: fireFrame,
    });

    const deck = render(TacsimSceneDeck, { props: { app, onCmd: vi.fn() } });
    await tick();

    // 1. Healthy undocked: lock pill active, contact In PDC visible, all 4 weapon badges visible, cooldown bar visible, mount state Ready
    expect(deck.container.querySelector(".lock-pill")?.classList.contains("active")).toBe(true);
    expect(screen.getByLabelText("contact raider_lo inside pdc range")).toBeTruthy();
    expect(screen.getByLabelText("spinal railgun slugs")).toBeTruthy();
    expect(screen.getByLabelText("torpedo magazine rounds")).toBeTruthy();
    expect(screen.getByLabelText("dual-mode laser allocation")).toBeTruthy();
    expect(screen.getByLabelText("point defense ammo")).toBeTruthy();
    expect(deck.container.querySelector(".mount-cd-bar")).toBeTruthy();
    expect(deck.container.querySelector(".m-state")?.textContent).toBe("Ready");

    // 2. Active 6-DOF docking: mutes .lock-pill active glow and suppresses contact pill In PDC badge
    app.picture.observeSpaceDocking({
      active: true,
      session_id: "dock.lo.web",
      target_label: "Ceres Bay 7",
      start_pose: { dx_mm: 0, dy_mm: 0, dz_mm: 2000, vz_mmps: 100 },
    });
    await tick();

    expect(deck.container.querySelector(".lock-pill")?.classList.contains("active")).toBe(false);
    expect(screen.queryByLabelText("contact raider_lo inside pdc range")).toBeNull();

    // 3. Hull wrecked: hides all 4 weapon inventory/split badges, hides mount cooldown sweep, and shows Offline on mount rows
    app.picture.observeSpaceDocking({ active: false, closed: true });
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 0,
      delta_v_mps: 0,
      fire: fireFrame,
    });
    await tick();

    expect(deck.container.querySelector(".lock-pill")?.classList.contains("active")).toBe(false);
    expect(screen.queryByLabelText("spinal railgun slugs")).toBeNull();
    expect(screen.queryByLabelText("torpedo magazine rounds")).toBeNull();
    expect(screen.queryByLabelText("dual-mode laser allocation")).toBeNull();
    expect(screen.queryByLabelText("point defense ammo")).toBeNull();
    expect(deck.container.querySelector(".mount-cd-bar")).toBeNull();
    const stateLabels = Array.from(deck.container.querySelectorAll(".m-state")).map((el) => el.textContent);
    expect(stateLabels.every((t) => t === "Offline")).toBe(true);

    deck.unmount();
  });

  it("Wave LR: Bridge Visor keeps +helm/thrust 0 controls (Heave To, Cut Burn, Cool, Cut Thrust) enabled during 6-DOF docking per server rules (B-141)", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 835,
      name: "Vesper — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#85",
        hull_name: "Vesper",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.picture.observeSpaceHolotank({
      range_km: 100,
      pdc_range_km: 15,
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0, ax_mps2: 18, ay_mps2: 0, az_mps2: 0 },
      ],
    });
    app.tacsim.observeSpaceCockpit({
      picket: { hailed: true, pending: null },
      seated: true,
      hull_pct: 90,
      heat_permille: 920,
      delta_v_mps: 400,
      thrust_permille: 600,
      fire: { mounts: [{ id: "beam_lr", family: "laser", mode: "offense", state: "ready" }] },
    });

    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    // 1. Undocked: Heave To (0%), Cool (0%), Cut Burn, and alert Cut Thrust (0%) are all active/enabled
    expect((screen.getByRole("button", { name: "Heave To (0%)" }) as HTMLButtonElement).disabled).toBe(false);
    expect(screen.getByRole("button", { name: "cut thrust to cool ship" })).toBeTruthy();
    expect((screen.getByLabelText("cut burn thrust to zero") as HTMLButtonElement).disabled).toBe(false);
    expect((screen.getByRole("button", { name: "Cut Thrust (0%)" }) as HTMLButtonElement).disabled).toBe(false);

    // 2. Review B-141: Active 6-DOF docking allows `+helm/thrust 0` (`commands.rs:1882`), so Heave To, Cool, Cut Burn, and alert Cut Thrust stay enabled
    app.picture.observeSpaceDocking({
      active: true,
      session_id: "dock.lr.web",
      target_label: "Ceres Bay 10",
      start_pose: { dx_mm: 0, dy_mm: 0, dz_mm: 2000, vz_mmps: 100 },
    });
    await tick();

    const heaveTo = screen.getByRole("button", { name: "Heave To (0%)" }) as HTMLButtonElement;
    const cutBurn = screen.getByLabelText("cut burn thrust to zero") as HTMLButtonElement;
    const alertCut = screen.getByRole("button", { name: "Cut Thrust (0%)" }) as HTMLButtonElement;
    expect(heaveTo.disabled).toBe(false);
    expect(screen.getByRole("button", { name: "cut thrust to cool ship" })).toBeTruthy();
    expect(cutBurn.disabled).toBe(false);
    expect(alertCut.disabled).toBe(false);

    onCmd.mockClear();
    await fireEvent.click(heaveTo);
    expect(onCmd).toHaveBeenCalledWith("+helm/thrust 0");
    onCmd.mockClear();
    await fireEvent.click(cutBurn);
    expect(onCmd).toHaveBeenCalledWith("+helm/thrust 0");
    onCmd.mockClear();
    await fireEvent.click(alertCut);
    expect(onCmd).toHaveBeenCalledWith("+helm/thrust 0");

    deck.unmount();
  });

  it("Wave LS: 3D Bridge holotank hides lock tether mesh visually on docking & wreck (preserving children cardinality) and extinguishes orbital drive plume during active docking", () => {
    const ceres = parseNeighborhoodPack(
      readRepoContent("atlas/neighborhood.ceres_freeport.json"),
      "neighborhood.ceres_freeport",
    );
    const dray = parseShipUnitJson(readRepoContent("units/dray.json"), "tacsim.unit.dray");
    const canvas = document.createElement("canvas");
    const stage = new TacsimStage3D(canvas, {
      onSendCommand: vi.fn(),
      onInteractableTriggered: vi.fn(),
      onFocusedPromptChanged: vi.fn(),
      onPhysicalLocationChanged: vi.fn(),
      isUiBlockingInput: () => false,
    });
    try {
      const baseSync = {
        stationPack: ceres,
        shipTemplate: dray,
        isAboardShip: true,
        serverStationRoomEntry: null,
        serverShipCompartment: "bridge",
        ambient: decodeTacsimRoomAmbient(null),
        visibleActors: [],
        actorSpeech: {},
        actorComposing: {},
        roomMarkers: [],
        stowageCargoKg: 0,
      };
      const holo = {
        range_km: 100,
        pdc_range_km: 15,
        lock: "raider_ls",
        contacts: [
          { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
          { id: "raider_ls", label: "Corsair", kind: "ship", relation: "hostile", locked: true, x_km: 8, y_km: 0, z_km: 0 },
        ],
      };
      const stageInternal = stage as unknown as {
        holotankContactsGroup: { children: Array<{ visible: boolean; userData: Record<string, unknown> }> } | null;
        orbitalPlumeMesh: { visible: boolean } | null;
      };

      // 1. Healthy undocked: lock tether mesh visible
      stage.syncWorldState({
        ...baseSync,
        holotankData: holo,
        holotankHullWrecked: false,
        holotankDockingActive: false,
      });
      const baseCount = stageInternal.holotankContactsGroup?.children.length ?? 0;
      const healthyTether = stageInternal.holotankContactsGroup?.children.find(
        (c) => c.userData["holoKind"] === "lock_tether",
      );
      expect(healthyTether).toBeDefined();
      expect(healthyTether!.visible).toBe(true);

      // 2. Active docking: hides lock tether visually (same children count) and extinguishes orbital plume
      stage.syncWorldState({
        ...baseSync,
        holotankData: holo,
        holotankHullWrecked: false,
        holotankDockingActive: true,
        orbitalMode: { active: true, departureStartedAtMs: null, destination: "Stickney", progress01: 0.4 },
      });
      expect(stageInternal.holotankContactsGroup?.children.length).toBe(baseCount);
      const dockTether = stageInternal.holotankContactsGroup?.children.find(
        (c) => c.userData["holoKind"] === "lock_tether",
      );
      expect(dockTether?.visible).toBe(false);
      if (stageInternal.orbitalPlumeMesh) {
        expect(stageInternal.orbitalPlumeMesh.visible).toBe(false);
      }

      // 3. Hull wrecked: hides lock tether visually while preserving children count
      stage.syncWorldState({
        ...baseSync,
        holotankData: holo,
        holotankHullWrecked: true,
        holotankDockingActive: false,
      });
      expect(stageInternal.holotankContactsGroup?.children.length).toBe(baseCount);
      const wreckTether = stageInternal.holotankContactsGroup?.children.find(
        (c) => c.userData["holoKind"] === "lock_tether",
      );
      expect(wreckTether?.visible).toBe(false);
    } finally {
      stage.dispose();
    }
  });

  it("Wave LT: 3D orbital/holotank combat pulses extinguish and block during docking/wreck (impact stays live), and Bridge Visor guards burn warn chrome & wrecked EMCON/PDC clicks", async () => {
    // 1. TacsimStage3D orbital/holotank combat VFX guards
    const ceres = parseNeighborhoodPack(
      readRepoContent("atlas/neighborhood.ceres_freeport.json"),
      "neighborhood.ceres_freeport",
    );
    const dray = parseShipUnitJson(readRepoContent("units/dray.json"), "tacsim.unit.dray");
    const canvas = document.createElement("canvas");
    const stage = new TacsimStage3D(canvas, {
      onSendCommand: vi.fn(),
      onInteractableTriggered: vi.fn(),
      onFocusedPromptChanged: vi.fn(),
      onPhysicalLocationChanged: vi.fn(),
      isUiBlockingInput: () => false,
    });
    try {
      const holo = {
        range_km: 250,
        lock: "raider_lt",
        contacts: [
          { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0, ax_mps2: 15, ay_mps2: 0, az_mps2: 0 },
          { id: "raider_lt", label: "Corsair", kind: "ship", relation: "hostile", locked: true, x_km: 30, y_km: 0, z_km: 0 },
        ],
      };
      const baseSync = {
        stationPack: ceres,
        shipTemplate: dray,
        isAboardShip: true,
        serverStationRoomEntry: null,
        serverShipCompartment: "bridge",
        ambient: decodeTacsimRoomAmbient(null),
        visibleActors: [],
        actorSpeech: {},
        actorComposing: {},
        roomMarkers: [],
        stowageCargoKg: 0,
      };
      stage.syncWorldState({ ...baseSync, holotankData: holo, holotankHullWrecked: false, holotankDockingActive: false });
      stage.triggerOrbitalWeaponPulse("beam");
      stage.triggerOrbitalWeaponPulse("pdc");
      expect(stage.getHolotankCombatVfxStateForTest().beamVisible).toBe(true);
      expect(stage.getHolotankCombatVfxStateForTest().pdcVisible).toBe(true);

      // Active docking extinguishes live pulses and blocks new beam/pdc pulses while keeping impact bursts live
      stage.syncWorldState({ ...baseSync, holotankData: holo, holotankHullWrecked: false, holotankDockingActive: true });
      expect(stage.getHolotankCombatVfxStateForTest().beamVisible).toBe(false);
      expect(stage.getHolotankCombatVfxStateForTest().pdcVisible).toBe(false);
      stage.triggerOrbitalWeaponPulse("beam");
      stage.triggerOrbitalWeaponPulse("pdc");
      expect(stage.getHolotankCombatVfxStateForTest().beamVisible).toBe(false);
      expect(stage.getHolotankCombatVfxStateForTest().pdcVisible).toBe(false);
      stage.triggerOrbitalWeaponPulse("impact", true);
      expect(stage.getHolotankCombatVfxStateForTest().impactVisible).toBe(true);

      // Hull wreck also blocks beam/pdc pulses
      stage.syncWorldState({ ...baseSync, holotankData: holo, holotankHullWrecked: true, holotankDockingActive: false });
      stage.triggerOrbitalWeaponPulse("railgun");
      stage.triggerOrbitalWeaponPulse("pdc");
      expect(stage.getHolotankCombatVfxStateForTest().beamVisible).toBe(false);
      expect(stage.getHolotankCombatVfxStateForTest().pdcVisible).toBe(false);
    } finally {
      stage.dispose();
    }

    // 2. Bridge Visor clears burn-endurance warn styling during active 6-DOF docking and guards wrecked EMCON/PDC clicks
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 806,
      name: "Drift Kestrel — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#86",
        hull_name: "Drift Kestrel",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.picture.observeSpaceHolotank({
      range_km: 250,
      contacts: [
        { id: "self", you: true, x_km: 0, y_km: 0, z_km: 0, ax_mps2: 19.6, ay_mps2: 0, az_mps2: 0 },
        { id: "raider_lt", label: "Corsair", relation: "hostile", x_km: 30, y_km: 0, z_km: 0 },
      ],
    });
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 90,
      delta_v_mps: 100,
      thrust_permille: 500,
      emcon: "ghost",
      pdc_mode: "AUTO",
      fire: { mounts: [{ id: "beam_1", family: "laser", state: "ready" }] },
    });
    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    const burnPill = screen.getByLabelText("ship burn endurance");
    expect(burnPill.classList.contains("warn")).toBe(true);

    app.picture.observeSpaceDocking({
      active: true,
      session_id: "dock.lt.web",
      target_label: "Ceres Bay 4",
      start_pose: { dx_mm: 0, dy_mm: 0, dz_mm: 1400, vz_mmps: 80 },
    });
    await tick();
    expect(screen.getByLabelText("ship burn endurance").classList.contains("warn")).toBe(false);

    // Wrecked hull: clicking disabled EMCON posture, EMCON advisory, or PDC toggle emits zero commands
    app.picture.observeSpaceDocking({ closed: true });
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 0,
      delta_v_mps: 350,
      emcon: "ghost",
      pdc_mode: "AUTO",
      fire: { mounts: [{ id: "beam_1", family: "laser", state: "down" }] },
    });
    await tick();
    onCmd.mockClear();
    const emconBtn = screen.getByLabelText("ship emcon posture") as HTMLButtonElement;
    const emconAdvBtn = screen.getByLabelText("space emcon posture advisory").nextElementSibling as HTMLButtonElement;
    const pdcBtn = screen.getByRole("button", { name: "PDC Auto" }) as HTMLButtonElement;
    expect(emconBtn.disabled).toBe(true);
    expect(emconAdvBtn.disabled).toBe(true);
    expect(pdcBtn.disabled).toBe(true);
    await fireEvent.click(emconBtn);
    await fireEvent.click(emconAdvBtn);
    await fireEvent.click(pdcBtn);
    expect(onCmd).not.toHaveBeenCalled();

    deck.unmount();
  });

  it("Wave LW: orbital mining collar ETA, hold free/full telemetry, direct drone/ping/stake actions, and next-rock cycling", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 901,
      name: "Belt Jack — Bridge",
      desc: "Seated at the helm.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#301",
        hull_name: "Belt Jack",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "",
      ship: {
        hull_id: "#301",
        hull_name: "Belt Jack",
        docked: false,
        stowage: {
          cargo_kg: 60_000,
          cargo_limit_kg: 100_000,
          cargo_l: 24_000,
          cargo_limit_l: 120_000,
          tank_kg: 30_000,
          tank_limit_kg: 80_000,
          stores_days: 25,
          stores_limit_days: 120,
          items: [{ good: "metals", label: "Metals", qty: 60 }],
        },
      },
    });
    app.tacsim.sitAtBridgeHelm();
    app.picture.observeSpaceHolotank({
      range_km: 50,
      rocks: [
        { id: "A", range_m: 5000, rel_speed_mps: 30 },
        { id: "D", range_m: 7000, rel_speed_mps: 12 },
        { id: "B", range_m: 12000, rel_speed_mps: 8 },
      ],
    });
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 95,
      delta_v_mps: 320,
      mining: { approaching_rock: "A", active_drones: 0 },
    });

    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    // 1. Approaching rock A displays ETA (1m 40s), Hold free (40/100t), Ping Rocks, Next Rock: D, Stake Claim
    const collar = screen.getByLabelText("orbital mining collar reticle");
    expect(collar.textContent).toContain("ETA 1m 40s");
    expect(collar.textContent).toContain("Hold: 40/100t free");
    await fireEvent.click(within(collar).getByRole("button", { name: "Ping Rocks" }));
    expect(onCmd).toHaveBeenCalledWith("+mine/ping");
    await fireEvent.click(within(collar).getByRole("button", { name: "Next Rock: D" }));
    expect(onCmd).toHaveBeenCalledWith("+helm/approach D");
    await fireEvent.click(within(collar).getByRole("button", { name: "Stake Claim" }));
    expect(onCmd).toHaveBeenCalledWith("+mine/stake A");

    // 2. Matched rock A with 2 active drones surfaces Drones: 2 and Launch Drones button
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 95,
      delta_v_mps: 0,
      mining: { matched_rock: "A", active_drones: 2 },
    });
    await tick();
    onCmd.mockClear();

    const matchedCollar = screen.getByLabelText("orbital mining collar reticle");
    expect(matchedCollar.textContent).toContain("Drones: 2");
    const launchDronesBtn = within(matchedCollar).getByRole("button", { name: "Launch Drones" }) as HTMLButtonElement;
    expect(launchDronesBtn.disabled).toBe(false);
    await fireEvent.click(launchDronesBtn);
    expect(onCmd).toHaveBeenCalledWith("+mine/drones A 1");

    // 0 dV disables Next Rock: D while keeping Launch Drones & Stake Claim enabled
    const nextRockDry = within(matchedCollar).getByRole("button", { name: "Next Rock: D" }) as HTMLButtonElement;
    expect(nextRockDry.disabled).toBe(true);

    // 3. Full cargo hold displays Hold Full (100/100t)
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "",
      ship: {
        hull_id: "#301",
        hull_name: "Belt Jack",
        docked: false,
        stowage: {
          cargo_kg: 100_000,
          cargo_limit_kg: 100_000,
          cargo_l: 40_000,
          cargo_limit_l: 120_000,
          tank_kg: 30_000,
          tank_limit_kg: 80_000,
          stores_days: 25,
          stores_limit_days: 120,
          items: [{ good: "metals", label: "Metals", qty: 100 }],
        },
      },
    });
    await tick();
    expect(screen.getByLabelText("orbital mining collar reticle").textContent).toContain("Hold Full (100/100t)");

    // 4. Wrecked hull disables Launch Drones, Ping Rocks, Next Rock, Stake Claim, and Contest Claim
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 0,
      delta_v_mps: 320,
      mining: { matched_rock: "A", active_drones: 2 },
    });
    await tick();
    const wreckedCollar = screen.getByLabelText("orbital mining collar reticle");
    for (const label of ["Launch Drones", "Ping Rocks", "Next Rock: D", "Stake Claim", "Contest Claim"]) {
      expect((within(wreckedCollar).getByRole("button", { name: label }) as HTMLButtonElement).disabled).toBe(true);
    }

    deck.unmount();
  });

  it("Wave MD: Asteroid cluster rock selector shows spectral ore market valuation, sorts nearest-first, approaches rock on click, and guards wreck/0 dV", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 1,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 920,
      name: "Belt Prospector — Bridge",
      desc: "Seated at the helm.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#920",
        hull_name: "Belt Prospector",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "",
      market_bulletins: {
        published_ic_day: 29,
        published_ic_secs: 2_505_600,
        age_ic_hours: 1,
        cadence: "daily",
        by_good: {
          strategic_ore: [
            { venue: "stickney", port_id: "stickney", port_name: "Stickney Yards", best_bid_minor: 82_000, best_bid_text: "820.00cr", best_bid_qty: 150, is_current_port: false },
          ],
          carbon_ore: [
            { venue: "ceres", port_id: "ceres", port_name: "Ceres Freeport", best_bid_minor: 6_500, best_bid_text: "65.00cr", best_bid_qty: 300, is_current_port: false },
          ],
        },
      },
      ship: {
        hull_id: "#920",
        hull_name: "Belt Prospector",
        docked: false,
        stowage: {
          cargo_kg: 10_000,
          cargo_limit_kg: 86_000,
          tank_kg: 40_000,
          tank_limit_kg: 80_000,
          stores_days: 25,
          stores_limit_days: 120,
          items: [],
        },
      },
    });
    app.tacsim.sitAtBridgeHelm();
    app.picture.observeSpaceHolotank({
      range_km: 50,
      contacts: [
        { id: "ship.920", you: true, x_km: 0, y_km: 0, z_km: 0 },
        { id: "A", kind: "rock", label: "ROCK A (M-TYPE)", spectral: "M-TYPE", x_km: 1.5, y_km: 0, z_km: 0 },
        { id: "B", kind: "rock", label: "ROCK B (C-TYPE)", spectral: "C-TYPE", x_km: 4.2, y_km: 0, z_km: 0 },
        { id: "C", kind: "rock", label: "ROCK C (S-TYPE)", spectral: "S-TYPE", x_km: 0.8, y_km: 0, z_km: 0 },
      ],
    });
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 95,
      delta_v_mps: 350,
      mining: { matched_rock: "A", active_drones: 0 },
    });

    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    // 1. Collar displays live M-TYPE spectral ore valuation (Strategic Ore 820cr/t @ Stickney Yards)
    const collar = screen.getByLabelText("orbital mining collar reticle");
    expect(collar.textContent).toContain("M-TYPE: Metal + Strategic · Strategic Ore 820cr/t @ Stickney Yards");

    // 2. Cluster Rocks selector sorts nearest-first (C 800m -> A 1.5km -> B 4.2km), highlights Rock A Matched, and emits +helm/approach B on click
    const selector = screen.getByLabelText("orbital cluster rock selector");
    const chips = [...selector.querySelectorAll("button.cr-chip")];
    expect(chips.length).toBe(3);
    expect(chips[0]?.textContent).toContain("Rock C");
    expect(chips[0]?.textContent).toContain("S-TYPE");
    expect(chips[0]?.textContent).toContain("800 m");
    expect(chips[1]?.textContent).toContain("Rock A");
    expect(chips[1]?.textContent).toContain("Strategic Ore 820cr/t");
    expect(chips[1]?.textContent).toContain("Matched");
    expect(chips[2]?.textContent).toContain("Rock B");
    expect(chips[2]?.textContent).toContain("Carbon Ore 65cr/t");

    await fireEvent.click(chips[2]!);
    expect(onCmd).toHaveBeenCalledWith("+helm/approach B");

    // 3. Review B-94: 0 dV AND already-matched rocks both disable rock approach chips; wreck disables all
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 95,
      delta_v_mps: 0,
      mining: { matched_rock: "A", active_drones: 1 },
    });
    await tick();
    const dryChips = [...screen.getByLabelText("orbital cluster rock selector").querySelectorAll("button.cr-chip")] as HTMLButtonElement[];
    expect(dryChips[0]!.disabled).toBe(true); // C not matched & 0 dV
    expect(dryChips[1]!.disabled).toBe(true); // A already matched (B-94)

    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 0,
      delta_v_mps: 350,
      mining: { matched_rock: "A", active_drones: 1 },
    });
    await tick();
    const wreckedChips = [...screen.getByLabelText("orbital cluster rock selector").querySelectorAll("button.cr-chip")] as HTMLButtonElement[];
    for (const c of wreckedChips) {
      expect(c.disabled).toBe(true);
    }

    deck.unmount();
  });

  it("Wave MF: Orbital Bridge Visor displays live mined ore hold fill, best return port payout, and guarded 1-click Plan Return", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 1,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 940,
      name: "Ore Hauler — Bridge",
      desc: "Bridge deck in asteroid cluster.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#940",
        hull_name: "Ore Hauler",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "",
      market_bulletins: {
        published_ic_day: 31,
        published_ic_secs: 2_678_400,
        age_ic_hours: 1,
        cadence: "daily",
        by_good: {
          strategic_ore: [
            { venue: "stickney", port_id: "stickney", port_name: "Stickney Yards", best_bid_minor: 85_000, best_bid_text: "850.00cr", best_bid_qty: 200, is_current_port: false },
            { venue: "ceres", port_id: "ceres", port_name: "Ceres Freeport", best_bid_minor: 60_000, best_bid_text: "600.00cr", best_bid_qty: 200, is_current_port: false },
          ],
          metal_ore: [
            { venue: "stickney", port_id: "stickney", port_name: "Stickney Yards", best_bid_minor: 6_000, best_bid_text: "60.00cr", best_bid_qty: 200, is_current_port: false },
            { venue: "ceres", port_id: "ceres", port_name: "Ceres Freeport", best_bid_minor: 7_000, best_bid_text: "70.00cr", best_bid_qty: 200, is_current_port: false },
          ],
        },
      },
      ship: {
        hull_id: "#940",
        hull_name: "Ore Hauler",
        docked: false,
        stowage: {
          cargo_kg: 80_000,
          cargo_limit_kg: 86_000,
          tank_kg: 45_000,
          tank_limit_kg: 80_000,
          stores_days: 25,
          stores_limit_days: 120,
          items: [
            { good: "tacsim:strategic_ore", label: "Strategic Ore", qty: 20, unit: "t", mass_kg: 20_000, cost_source: "mined" },
            { good: "tacsim:metal_ore", label: "Metal Ore", qty: 60, unit: "t", mass_kg: 60_000, cost_source: "mined" },
          ],
        },
      },
    });
    app.tacsim.sitAtBridgeHelm();
    app.picture.observeSpaceHolotank({
      range_km: 50,
      contacts: [
        { id: "ship.940", you: true, x_km: 0, y_km: 0, z_km: 0 },
        { id: "A", kind: "rock", label: "ROCK A (M-TYPE)", spectral: "M-TYPE", x_km: 0.8, y_km: 0, z_km: 0 },
      ],
    });
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 98,
      delta_v_mps: 400,
      mining: { matched_rock: "A", active_drones: 2 },
    });

    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    // 1. Shows hold fill (80/86t 93%), ore breakdown, Stickney Yards best return (~20600cr), and clickable +ship/plan stickney
    const strip = screen.getByLabelText("orbital ore hold return telemetry");
    expect(strip.textContent).toContain("Ore Hold 80/86t (93%)");
    expect(strip.textContent).toContain("20t Strategic Ore, 60t Metal Ore");
    expect(strip.textContent).toContain("Best Return: Stickney Yards (~20600cr)");
    const planBtn = strip.querySelector("button.or-plan-btn") as HTMLButtonElement;
    expect(planBtn).toBeTruthy();
    expect(planBtn.disabled).toBe(false);
    expect(planBtn.textContent).toContain("Plan Return → Stickney Yards");
    await fireEvent.click(planBtn);
    expect(onCmd).toHaveBeenCalledWith("+ship/plan stickney");

    // 2. 0 dV disables Plan Return
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 98,
      delta_v_mps: 0,
      mining: { matched_rock: "A", active_drones: 2 },
    });
    await tick();
    expect((screen.getByLabelText("orbital ore hold return telemetry").querySelector("button.or-plan-btn") as HTMLButtonElement).disabled).toBe(true);

    // 3. Wrecked hull disables Plan Return
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 0,
      delta_v_mps: 400,
      mining: { matched_rock: "A", active_drones: 2 },
    });
    await tick();
    const wreckBtn = screen.getByLabelText("orbital ore hold return telemetry").querySelector("button.or-plan-btn") as HTMLButtonElement;
    expect(wreckBtn.disabled).toBe(true);
    expect(wreckBtn.textContent).toContain("Hull Wrecked");

    deck.unmount();
  });

  it("Wave MM: Orbital mining collar shows free-hold upside forecast, full-hold extraction guard, and guarded 1-click Top Ore rock approach", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 1,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 955,
      name: "Belt Prospector — Bridge",
      desc: "Bridge deck in asteroid cluster.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#955",
        hull_name: "Belt Prospector",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "",
      market_bulletins: {
        published_ic_day: 35,
        published_ic_secs: 3_024_000,
        age_ic_hours: 1,
        cadence: "daily",
        by_good: {
          strategic_ore: [
            { venue: "stickney", port_id: "stickney", port_name: "Stickney Yards", best_bid_minor: 82_000, best_bid_text: "820.00cr", best_bid_qty: 12, is_current_port: false },
          ],
          carbon_ore: [
            { venue: "ceres", port_id: "ceres", port_name: "Ceres Freeport", best_bid_minor: 6_500, best_bid_text: "65.00cr", best_bid_qty: 300, is_current_port: false },
          ],
        },
      },
      ship: {
        hull_id: "#955",
        hull_name: "Belt Prospector",
        docked: false,
        stowage: {
          cargo_kg: 25_000,
          cargo_limit_kg: 100_000,
          tank_kg: 40_000,
          tank_limit_kg: 80_000,
          stores_days: 25,
          stores_limit_days: 120,
          items: [],
        },
      },
    });
    app.tacsim.sitAtBridgeHelm();
    app.picture.observeSpaceHolotank({
      range_km: 50,
      contacts: [
        { id: "ship.955", you: true, x_km: 0, y_km: 0, z_km: 0 },
        { id: "A", kind: "rock", label: "ROCK A (M-TYPE)", spectral: "M-TYPE", x_km: 2.4, y_km: 0, z_km: 0 },
        { id: "B", kind: "rock", label: "ROCK B (C-TYPE)", spectral: "C-TYPE", x_km: 0.6, y_km: 0, z_km: 0 },
      ],
    });
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 98,
      delta_v_mps: 400,
      mining: { matched_rock: "B", active_drones: 0 },
    });

    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    // 1. Matched on C-TYPE Rock B (65cr/t * 75t free = ~4875cr upside); cluster strip badges Rock A as Top Ore with 1-click Approach Top Ore CTA
    const collar = screen.getByLabelText("orbital mining collar reticle");
    expect(collar.textContent).toContain("Free Hold Upside: ~4875cr");

    const selector = screen.getByLabelText("orbital cluster rock selector");
    const rockAChip = [...selector.querySelectorAll("button.cr-chip")].find((b) => b.textContent?.includes("Rock A"));
    expect(rockAChip?.textContent).toContain("Top Ore");
    const topCta = selector.querySelector("button.cr-top-cta") as HTMLButtonElement;
    expect(topCta).toBeTruthy();
    expect(topCta.disabled).toBe(false);
    expect(topCta.textContent).toContain("Approach Top Ore: Rock A (820cr/t)");
    await fireEvent.click(topCta);
    expect(onCmd).toHaveBeenCalledWith("+helm/approach A");

    // 2. 0 dV disables Approach Top Ore button
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 98,
      delta_v_mps: 0,
      mining: { matched_rock: "B", active_drones: 0 },
    });
    await tick();
    expect((screen.getByLabelText("orbital cluster rock selector").querySelector("button.cr-top-cta") as HTMLButtonElement).disabled).toBe(true);

    // 3. Matched on Top Ore Rock A (820cr/t * the 12t that the bid takes = ~9840cr upside), redundant Approach Top Ore CTA hides
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 98,
      delta_v_mps: 400,
      mining: { matched_rock: "A", active_drones: 1 },
    });
    await tick();
    expect(screen.getByLabelText("orbital mining collar reticle").textContent).toContain("Free Hold Upside: ~9840cr");
    expect(screen.getByLabelText("orbital cluster rock selector").querySelector("button.cr-top-cta")).toBeNull();

    // 4. Full hold (100/100t) displays Hold Full — Return to Port alert and disables extract & drone CTAs
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "",
      ship: {
        hull_id: "#955",
        hull_name: "Belt Prospector",
        docked: false,
        stowage: {
          cargo_kg: 100_000,
          cargo_limit_kg: 100_000,
          tank_kg: 40_000,
          tank_limit_kg: 80_000,
          stores_days: 25,
          stores_limit_days: 120,
          items: [{ good: "tacsim:strategic_ore", label: "Strategic Ore", qty: 100 }],
        },
      },
    });
    await tick();
    const fullCollar = screen.getByLabelText("orbital mining collar reticle");
    expect(fullCollar.textContent).toContain("Hold Full — Return to Port");
    const ctaBtn = fullCollar.querySelector("button.oc-cta") as HTMLButtonElement;
    expect(ctaBtn.disabled).toBe(true);
    expect(ctaBtn.textContent).toContain("Hold Full — Return");
    const dronesBtn = within(fullCollar).getByRole("button", { name: "Launch Drones" }) as HTMLButtonElement;
    expect(dronesBtn.disabled).toBe(true);

    deck.unmount();
  });

  it("Wave MQ: Orbital mining collar offers spectral ore-family target selector (strategic_elements vs metals) and guarded 4x Drones sortie", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 1,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 990,
      name: "Belt Prospector — Bridge",
      desc: "Bridge deck in asteroid cluster.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#990",
        hull_name: "Belt Prospector",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "",
      market_bulletins: {
        published_ic_day: 40,
        published_ic_secs: 3_456_000,
        age_ic_hours: 1,
        cadence: "daily",
        by_good: {
          strategic_ore: [
            { venue: "stickney", port_id: "stickney", port_name: "Stickney Yards", best_bid_minor: 82_000, best_bid_text: "820.00cr", best_bid_qty: 200, is_current_port: false },
          ],
          metal_ore: [
            { venue: "ceres", port_id: "ceres", port_name: "Ceres Freeport", best_bid_minor: 6_000, best_bid_text: "60.00cr", best_bid_qty: 300, is_current_port: false },
          ],
        },
      },
      ship: {
        hull_id: "#990",
        hull_name: "Belt Prospector",
        docked: false,
        stowage: {
          cargo_kg: 10_000,
          cargo_limit_kg: 100_000,
          tank_kg: 40_000,
          tank_limit_kg: 80_000,
          stores_days: 25,
          stores_limit_days: 120,
          items: [],
        },
      },
    });
    app.tacsim.sitAtBridgeHelm();
    app.picture.observeSpaceHolotank({
      range_km: 50,
      contacts: [
        { id: "ship.990", you: true, x_km: 0, y_km: 0, z_km: 0 },
        { id: "A", kind: "rock", label: "ROCK A (M-TYPE)", spectral: "M-TYPE", x_km: 0.6, y_km: 0, z_km: 0 },
      ],
    });
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 98,
      delta_v_mps: 400,
      mining: { matched_rock: "A", active_drones: 0 },
    });

    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    // 1. Multi-family M-TYPE rock shows Metal Ore (60cr/t) & Strategic Ore (820cr/t) ★ chips
    const collar = screen.getByLabelText("orbital mining collar reticle");
    const famGroup = within(collar).getByRole("group", { name: "orbital ore target family" });
    const stratChip = within(famGroup).getByRole("button", { name: /Strategic Ore \(820cr\/t\)/i });
    await fireEvent.click(stratChip);
    await tick();

    // 2. Selecting Strategic Ore updates primary CTA to Extract Strategic Ore (+mine/laser A strategic_elements), 4x Drones (+mine/drones A 4 strategic_elements), and Stake Claim (+mine/stake A strategic_elements)
    const ctaBtn = collar.querySelector("button.oc-cta") as HTMLButtonElement;
    expect(ctaBtn.textContent?.trim()).toBe("Extract Strategic Ore");
    await fireEvent.click(ctaBtn);
    expect(onCmd).toHaveBeenCalledWith("+mine/laser A strategic_elements");

    const fourDronesBtn = within(collar).getByRole("button", { name: "4x Drones" }) as HTMLButtonElement;
    expect(fourDronesBtn.disabled).toBe(false);
    await fireEvent.click(fourDronesBtn);
    expect(onCmd).toHaveBeenCalledWith("+mine/drones A 4 strategic_elements");

    const stakeBtn = within(collar).getByRole("button", { name: "Stake Claim" }) as HTMLButtonElement;
    await fireEvent.click(stakeBtn);
    expect(onCmd).toHaveBeenCalledWith("+mine/stake A strategic_elements");

    // When a new bulletin has no bid for the chosen ore, it stays chosen, without a price
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "",
      market_bulletins: { published_ic_day: 41, published_ic_secs: 3_542_400, age_ic_hours: 1, cadence: "daily", by_good: { strategic_ore: [] } },
    });
    await tick();
    expect(within(famGroup).getByRole("button", { name: "Strategic Ore (no bid now)" }).getAttribute("aria-pressed")).toBe("true");
    expect(within(famGroup).getByRole("button", { name: "Metal Ore (no bid now)" })).toBeTruthy();
    expect(ctaBtn.textContent?.trim()).toBe("Extract Strategic Ore");

    // 3. Full hold disables 4x Drones
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "",
      ship: {
        hull_id: "#990",
        hull_name: "Belt Prospector",
        docked: false,
        stowage: {
          cargo_kg: 100_000,
          cargo_limit_kg: 100_000,
          tank_kg: 40_000,
          tank_limit_kg: 80_000,
          stores_days: 25,
          stores_limit_days: 120,
          items: [{ good: "tacsim:strategic_ore", label: "Strategic Ore", qty: 100 }],
        },
      },
    });
    await tick();
    expect((within(screen.getByLabelText("orbital mining collar reticle")).getByRole("button", { name: "4x Drones" }) as HTMLButtonElement).disabled).toBe(true);

    deck.unmount();
  });

  it("Wave MT: Orbital mining parses +mine/ping reserves, tenure, and +mine/status bloom heat, and guards Stake/Contest buttons", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 1,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 991,
      name: "Belt Prospector — Bridge",
      desc: "Bridge deck in asteroid cluster.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#991",
        hull_name: "Belt Prospector",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "",
      market_bulletins: {
        published_ic_day: 44,
        published_ic_secs: 3_801_600,
        age_ic_hours: 1,
        cadence: "daily",
        by_good: {
          metal_ore: [
            { venue: "ceres", port_id: "ceres", port_name: "Ceres Freeport", best_bid_minor: 6_000, best_bid_text: "60.00cr", best_bid_qty: 400, is_current_port: false },
          ],
          strategic_ore: [
            { venue: "stickney", port_id: "stickney", port_name: "Stickney Yards", best_bid_minor: 82_000, best_bid_text: "820.00cr", best_bid_qty: 200, is_current_port: false },
          ],
          ice_ore: [
            { venue: "ceres", port_id: "ceres", port_name: "Ceres Freeport", best_bid_minor: 4_000, best_bid_text: "40.00cr", best_bid_qty: 500, is_current_port: false },
          ],
        },
      },
      ship: {
        hull_id: "#991",
        hull_name: "Belt Prospector",
        docked: false,
        stowage: {
          cargo_kg: 10_000,
          cargo_limit_kg: 100_000,
          tank_kg: 40_000,
          tank_limit_kg: 80_000,
          stores_days: 25,
          stores_limit_days: 120,
          items: [],
        },
      },
    });
    app.tacsim.sitAtBridgeHelm();
    app.picture.observeSpaceHolotank({
      range_km: 50,
      contacts: [
        { id: "ship.991", you: true, x_km: 0, y_km: 0, z_km: 0 },
        { id: "A", kind: "rock", label: "ROCK A (S-TYPE)", spectral: "S-TYPE", x_km: 0.6, y_km: 0, z_km: 0 },
        { id: "B", kind: "rock", label: "ROCK B (M-TYPE)", spectral: "M-TYPE", x_km: 0.9, y_km: 0, z_km: 0 },
        { id: "C", kind: "rock", label: "ROCK C (C-TYPE)", spectral: "C-TYPE", x_km: 1.2, y_km: 0, z_km: 0 },
      ],
    });
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 98,
      delta_v_mps: 400,
      mining: { matched_rock: "B", active_drones: 1 },
    });

    // Feed authentic +mine/ping and +mine/status server output (armed by outbound commands per B-01)
    app.tacsim.recordOutboundCommand("+mine/ping");
    app.tacsim.observeSys("Prospecting ping in Kirkwood Gap 3:1 (Frontier zone):");
    app.tacsim.observeSys("  Block A (`rock_1` S-TYPE): range 600 m, rel speed 0.40 m/s, reserves [metal_ore=150 t (420 L/t)], tenure: open.");
    app.tacsim.observeSys("  Block B (`rock_2` M-TYPE): range 900 m, rel speed 0.25 m/s, reserves [metal_ore=180 t (420 L/t), strategic_ore=65 t (380 L/t)], tenure: held by pallas_syndicate.");
    app.tacsim.observeSys("  Block C (`rock_3` C-TYPE): range 1200 m, rel speed 0.10 m/s, reserves [ice_ore=120 t (1200 L/t)], tenure: commons (Freeport Registry).");
    app.tacsim.recordOutboundCommand("+mine/status");
    app.tacsim.observeSys("Mining status aboard Belt Prospector in Kirkwood Gap 3:1 (`kirkwood_gap_3_1`): pos=(0, 0, 0) m, vel=(0, 0, 0) mm/s, matched=Block B, laser=idle, active drones=1/4, frontier bloom heat=45, `stow.ore` hold=10/100 t (100000 kg capacity).");

    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    // 1. Assay strip displays cluster, all 3 rocks with reserve valuation, and Bloom Heat
    const assayStrip = screen.getByRole("status", { name: "orbital prospecting assay" });
    expect(assayStrip.textContent).toContain("Kirkwood Gap 3:1 (Frontier)");
    expect(assayStrip.textContent).toContain("180t Metal + 65t Strategic (~64100cr)");
    expect(assayStrip.textContent).toContain("Held: pallas_syndicate");
    expect(assayStrip.textContent).toContain("Bloom Heat: 45");

    // 2. Matched on Block B (Held): Collar shows Assay + Bloom Heat, Stake Claim disabled, Contest Claim enabled
    const collar = screen.getByLabelText("orbital mining collar reticle");
    expect(collar.textContent).toContain("Assay: 180t Metal + 65t Strategic (~64100cr) · Held: pallas_syndicate");
    expect(collar.textContent).toContain("Bloom Heat: 45");
    expect((within(collar).getByRole("button", { name: "Stake Claim" }) as HTMLButtonElement).disabled).toBe(true);
    const contestBtnB = within(collar).getByRole("button", { name: "Contest Claim" }) as HTMLButtonElement;
    expect(contestBtnB.disabled).toBe(false);
    await fireEvent.click(contestBtnB);
    expect(onCmd).not.toHaveBeenCalledWith("+mine/contest B");
    await fireEvent.click(within(collar).getByRole("button", { name: "Confirm Contest" }));
    expect(onCmd).toHaveBeenCalledWith("+mine/contest B");

    // 3. Switch matched rock to Block A (Open): Stake enabled, Contest disabled
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 98,
      delta_v_mps: 400,
      mining: { matched_rock: "A", active_drones: 0 },
    });
    await tick();
    expect((within(collar).getByRole("button", { name: "Stake Claim" }) as HTMLButtonElement).disabled).toBe(false);
    expect((within(collar).getByRole("button", { name: "Contest Claim" }) as HTMLButtonElement).disabled).toBe(true);

    // 4. Switch matched rock to Block C (Commons): Both Stake and Contest disabled
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 98,
      delta_v_mps: 400,
      mining: { matched_rock: "C", active_drones: 0 },
    });
    await tick();
    expect((within(collar).getByRole("button", { name: "Stake Claim" }) as HTMLButtonElement).disabled).toBe(true);
    expect((within(collar).getByRole("button", { name: "Contest Claim" }) as HTMLButtonElement).disabled).toBe(true);

    deck.unmount();
  });

  it("Wave MY: Orbital mining collar shows hold-fill laser cycle forecast, guarded Mine Status button, and multi-ore split-port bonus", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 1,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 994,
      name: "Belt Prospector — Bridge",
      desc: "Bridge deck in asteroid cluster.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#994",
        hull_name: "Belt Prospector",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "",
      market_bulletins: {
        published_ic_day: 47,
        published_ic_secs: 4_060_800,
        age_ic_hours: 1,
        cadence: "daily",
        by_good: {
          strategic_ore: [
            { venue: "stickney", port_id: "stickney", port_name: "Stickney Yards", best_bid_minor: 82_000, best_bid_text: "820.00cr", best_bid_qty: 200, is_current_port: false },
            { venue: "ceres", port_id: "ceres", port_name: "Ceres Freeport", best_bid_minor: 60_000, best_bid_text: "600.00cr", best_bid_qty: 200, is_current_port: false },
          ],
          ice_ore: [
            { venue: "ceres", port_id: "ceres", port_name: "Ceres Freeport", best_bid_minor: 5_000, best_bid_text: "50.00cr", best_bid_qty: 300, is_current_port: false },
            { venue: "stickney", port_id: "stickney", port_name: "Stickney Yards", best_bid_minor: 2_000, best_bid_text: "20.00cr", best_bid_qty: 300, is_current_port: false },
          ],
        },
      },
      ship: {
        hull_id: "#994",
        hull_name: "Belt Prospector",
        docked: false,
        stowage: {
          cargo_kg: 60_000,
          cargo_limit_kg: 100_000,
          tank_kg: 40_000,
          tank_limit_kg: 80_000,
          stores_days: 30,
          stores_limit_days: 120,
          items: [
            { good: "tacsim:strategic_ore", label: "Strategic Ore", qty: 20, unit: "t", mass_kg: 20_000, stowage: "stow.ore" },
            { good: "tacsim:ice_ore", label: "Ice Ore", qty: 40, unit: "t", mass_kg: 40_000, stowage: "stow.ore" },
          ],
        },
      },
    });
    app.tacsim.sitAtBridgeHelm();
    app.picture.observeSpaceHolotank({
      range_km: 50,
      contacts: [
        { id: "ship.994", you: true, x_km: 0, y_km: 0, z_km: 0 },
        { id: "A", kind: "rock", label: "ROCK A (M-TYPE)", spectral: "M-TYPE", x_km: 0.6, y_km: 0, z_km: 0 },
      ],
    });
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 98,
      delta_v_mps: 400,
      mining: { matched_rock: "A", active_drones: 0 },
    });

    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    // 1. 40t free hold -> ~10 laser cycles (~10m IC to fill)
    const collar = screen.getByLabelText("orbital mining collar reticle");
    expect(collar.textContent).toContain("~10 laser cycles (~10m IC to fill)");

    // 2. Mine Status button sends +mine/status
    const statusBtn = within(collar).getByRole("button", { name: "Mine Status" }) as HTMLButtonElement;
    expect(statusBtn.disabled).toBe(false);
    await fireEvent.click(statusBtn);
    expect(onCmd).toHaveBeenCalledWith("+mine/status");

    // 3. Multi-ore return bar surfaces Split Bonus: +1200cr (Stickney Yards + Ceres Freeport)
    const returnBar = screen.getByRole("status", { name: "orbital ore hold return telemetry" });
    expect(returnBar.textContent).toContain("Split Bonus: +1200cr (Stickney Yards + Ceres Freeport)");

    // 4. Hull wreck disables Mine Status
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 0,
      delta_v_mps: 400,
      mining: { matched_rock: "A", active_drones: 0 },
    });
    await tick();
    expect((within(collar).getByRole("button", { name: "Mine Status" }) as HTMLButtonElement).disabled).toBe(true);

    deck.unmount();
  });

  it("Wave NA: Orbital mining collar displays live Prospecting License pill and 1-click Check / Buy / Renew License actions", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 1,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.isAboardShip = true;
    app.tacsim.sitAtBridgeHelm();
    app.picture.observeSpaceHolotank({
      range_km: 50,
      contacts: [
        { id: "ship.996", you: true, x_km: 0, y_km: 0, z_km: 0 },
        { id: "A", kind: "rock", label: "ROCK A (M-TYPE)", spectral: "M-TYPE", x_km: 0.5, y_km: 0, z_km: 0 },
      ],
    });
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 100,
      delta_v_mps: 500,
      mining: { matched_rock: "A", active_drones: 0 },
    });

    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    const collar = screen.getByLabelText("orbital mining collar reticle");

    // 1. Unchecked -> Check License sends +license
    expect(within(collar).getByLabelText("orbital prospecting license").textContent).toContain("License: Unchecked");
    await fireEvent.click(within(collar).getByRole("button", { name: "Check License" }));
    expect(onCmd).toHaveBeenCalledWith("+license");

    // 2. No license -> Review B-85: 2-click confirm before spending 2,500 cr on +license/buy go
    app.tacsim.recordOutboundCommand("+license");
    app.tacsim.observeSys("You hold no prospecting license. +license/buy takes one from the Freeport Registry.");
    await tick();
    expect(within(collar).getByLabelText("orbital prospecting license").textContent).toContain("2,500cr");
    await fireEvent.click(within(collar).getByRole("button", { name: "Buy License" }));
    expect(onCmd).not.toHaveBeenCalledWith("+license/buy go");
    await fireEvent.click(within(collar).getByRole("button", { name: "Confirm Buy License (2,500cr)" }));
    expect(onCmd).toHaveBeenCalledWith("+license/buy go");

    // 3. Active license -> Active pill with days left and action button hidden
    app.tacsim.observeSys("Your prospecting license from the Freeport Registry, account #42: in force until 2095-07-01 (140 IC days left).");
    await tick();
    expect(within(collar).getByLabelText("orbital prospecting license").textContent).toContain("License: Active (140d)");
    expect(within(collar).queryByRole("button", { name: /License/i })).toBeNull();

    deck.unmount();
  });

  it("Wave ND: Orbital mining collar ranks +mine/ping assays (safe > held > depleted), guards depleted extraction, and flags +18 Bloom Heat Risk", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 1,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.isAboardShip = true;
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "",
      market_bulletins: {
        published_ic_day: 49,
        published_ic_secs: 4_233_600,
        age_ic_hours: 1,
        cadence: "daily",
        by_good: {
          metal_ore: [
            { venue: "ceres", port_id: "ceres", port_name: "Ceres Freeport", best_bid_minor: 12_000, best_bid_text: "120.00cr", best_bid_qty: 300, is_current_port: false },
          ],
          strategic_ore: [
            { venue: "stickney", port_id: "stickney", port_name: "Stickney Yards", best_bid_minor: 82_000, best_bid_text: "820.00cr", best_bid_qty: 200, is_current_port: false },
          ],
        },
      },
      ship: {
        hull_id: "#998",
        hull_name: "Belt Prospector",
        docked: false,
        stowage: { cargo_kg: 20_000, cargo_limit_kg: 100_000, tank_kg: 50_000, tank_limit_kg: 80_000, stores_days: 30, stores_limit_days: 120, items: [] },
      },
    });
    app.tacsim.sitAtBridgeHelm();
    app.picture.observeSpaceHolotank({
      range_km: 50,
      contacts: [
        { id: "ship.998", you: true, x_km: 0, y_km: 0, z_km: 0 },
        { id: "A", kind: "rock", label: "ROCK A (M-TYPE)", spectral: "M-TYPE", x_km: 0.5, y_km: 0, z_km: 0 },
        { id: "B", kind: "rock", label: "ROCK B (M-TYPE)", spectral: "M-TYPE", x_km: 0.8, y_km: 0, z_km: 0 },
        { id: "C", kind: "rock", label: "ROCK C (S-TYPE)", spectral: "S-TYPE", x_km: 1.1, y_km: 0, z_km: 0 },
      ],
    });
    app.tacsim.recordOutboundCommand("+mine/ping");
    app.tacsim.observeSys(
      [
        "Prospecting ping in Kirkwood Gap 3:1 (Frontier zone):",
        "  Block A (`alpha` M-TYPE): range 500 m, rel speed 0.10 m/s, reserves [metal_ore=0 t (250 L/t), strategic_ore=0 t (180 L/t)], tenure: open.",
        "  Block B (`bravo` M-TYPE): range 800 m, rel speed 0.20 m/s, reserves [strategic_ore=40 t (180 L/t)], tenure: held by pallas_syndicate.",
        "  Block C (`charlie` S-TYPE): range 1100 m, rel speed 0.15 m/s, reserves [metal_ore=100 t (250 L/t)], tenure: your claim (expires in 120d).",
      ].join("\n"),
    );
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 100,
      delta_v_mps: 500,
      mining: { matched_rock: "A", active_drones: 0 },
    });

    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    const collar = screen.getByLabelText("orbital mining collar reticle");

    // 1. Depleted Rock A disables primary CTA ("Rock Depleted") and Drones, and recommends safe Best Assay Rock C (~12000cr)
    expect(collar.textContent).toContain("Rock Depleted — Switch Rock");
    const depletedCta = within(collar).getByRole("button", { name: "Rock Depleted" }) as HTMLButtonElement;
    expect(depletedCta.disabled).toBe(true);
    expect((within(collar).getByRole("button", { name: "Launch Drones" }) as HTMLButtonElement).disabled).toBe(true);
    expect((within(collar).getByRole("button", { name: "4x Drones" }) as HTMLButtonElement).disabled).toBe(true);

    const bestAssayBtn = within(collar).getByRole("button", { name: "Best Assay: Rock C (~12000cr)" }) as HTMLButtonElement;
    expect(bestAssayBtn.disabled).toBe(false);
    await fireEvent.click(bestAssayBtn);
    expect(onCmd).toHaveBeenCalledWith("+helm/approach C");

    // 2. Syndicate-held Rock B warns +18 Bloom Heat Risk (Held)
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 100,
      delta_v_mps: 500,
      mining: { matched_rock: "B", active_drones: 0 },
    });
    await tick();
    expect(collar.textContent).toContain("+18 Bloom Heat Risk (Held)");

    // 3. Matched to safe Rock C -> Best Assay CTA confirms On Best Assay: Rock C and disables
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 100,
      delta_v_mps: 500,
      mining: { matched_rock: "C", active_drones: 0 },
    });
    await tick();
    const onBestBtn = within(collar).getByRole("button", { name: "On Best Assay: Rock C" }) as HTMLButtonElement;
    expect(onBestBtn.disabled).toBe(true);

    deck.unmount();
  });

  it("Wave NI: Space Mining Collar enforces 4-drone bay capacity, adaptive remaining launch, 250m standoff guard, and guarded 600m standoff reset", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 1,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 1012,
      name: "Dray-P Prospector — Bridge",
      desc: "Asteroid belt bridge.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#1012",
        hull_name: "Dray-P Prospector",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.picture.observeSpaceHolotank({
      range_km: 50,
      contacts: [
        { id: "ship.1012", you: true, x_km: 0, y_km: 0, z_km: 0 },
        { id: "A", kind: "rock", label: "ROCK A (M-TYPE)", spectral: "M-TYPE", x_km: 0.6, y_km: 0, z_km: 0 },
      ],
    });
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 100,
      delta_v_mps: 500,
      mining: { matched_rock: "A", active_drones: 2 },
    });

    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    const collar = screen.getByLabelText("orbital mining collar reticle");

    // 1. 2/4 drones in flight at 600m -> shows Station Held pill and adapts bulk button to "2x Remaining" (+mine/drones A 2)
    expect(collar.textContent).toContain("Drones: 2/4 · Station Held");
    const remBtn = within(collar).getByRole("button", { name: "2x Remaining" }) as HTMLButtonElement;
    expect(remBtn.disabled).toBe(false);
    await fireEvent.click(remBtn);
    expect(onCmd).toHaveBeenCalledWith("+mine/drones A 2");

    // 2. 4/4 drones in flight (Bay Full) -> disables BOTH Launch Drones and Bay Full (4/4)
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 100,
      delta_v_mps: 500,
      mining: { matched_rock: "A", active_drones: 4 },
    });
    await tick();
    expect(collar.textContent).toContain("Drones: 4/4 · Bay Full · Station Held");
    expect((within(collar).getByRole("button", { name: "Launch Drones" }) as HTMLButtonElement).disabled).toBe(true);
    expect((within(collar).getByRole("button", { name: "Bay Full (4/4)" }) as HTMLButtonElement).disabled).toBe(true);

    // 3. Inside 250m standoff (180m) with 0 drones out -> blocks drone launches and offers 1-click Reset 600m Standoff (+helm/approach A)
    onCmd.mockClear();
    app.picture.observeSpaceHolotank({
      range_km: 50,
      contacts: [
        { id: "ship.1012", you: true, x_km: 0, y_km: 0, z_km: 0 },
        { id: "A", kind: "rock", label: "ROCK A (M-TYPE)", spectral: "M-TYPE", x_km: 0.18, y_km: 0, z_km: 0 },
      ],
    });
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 100,
      delta_v_mps: 500,
      mining: { matched_rock: "A", active_drones: 0 },
    });
    await tick();
    expect(collar.textContent).toContain("Stand Off <250m (No Drones)");
    expect((within(collar).getByRole("button", { name: "Launch Drones" }) as HTMLButtonElement).disabled).toBe(true);
    expect((within(collar).getByRole("button", { name: "Stand Off <250m" }) as HTMLButtonElement).disabled).toBe(true);
    const resetBtn = within(collar).getByRole("button", { name: "Reset 600m Standoff" }) as HTMLButtonElement;
    expect(resetBtn.disabled).toBe(false);
    await fireEvent.click(resetBtn);
    expect(onCmd).toHaveBeenCalledWith("+helm/approach A");

    // 4. Inside 250m standoff while 1 drone is still out -> station-hold disables Reset button as "Drones Out"
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 100,
      delta_v_mps: 500,
      mining: { matched_rock: "A", active_drones: 1 },
    });
    await tick();
    const dronesOutReset = within(collar).getByRole("button", { name: "Drones Out" }) as HTMLButtonElement;
    expect(dronesOutReset.disabled).toBe(true);

    deck.unmount();
  });

  it("Wave NK: Space Mining Collar surfaces live laser cycle yield/valuation, duration, and per-slot collector drone wing telemetry", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 1,
    });
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 1015,
      name: "Dray-P Prospector — Bridge",
      desc: "Asteroid belt bridge.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#1015",
        hull_name: "Dray-P Prospector",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "",
      market_bulletins: {
        published_ic_day: 36,
        published_ic_secs: 3_110_400,
        age_ic_hours: 1,
        cadence: "daily",
        by_good: {
          strategic_ore: [
            {
              venue: "stickney",
              port_id: "stickney",
              port_name: "Stickney Yards",
              best_bid_minor: 82_000,
              best_bid_text: "820.00cr",
              best_bid_qty: 200,
              is_current_port: false,
            },
          ],
        },
      },
    });
    app.tacsim.sitAtBridgeHelm();
    app.picture.observeSpaceHolotank({
      range_km: 50,
      contacts: [
        { id: "ship.1015", you: true, x_km: 0, y_km: 0, z_km: 0 },
        { id: "A", kind: "rock", label: "ROCK A (M-TYPE)", spectral: "M-TYPE", x_km: 0.6, y_km: 0, z_km: 0 },
      ],
    });
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 100,
      delta_v_mps: 500,
      mining: {
        cluster: "ceres_ring",
        matched_rock: "A",
        active_drones: 2,
        drones: [
          { slot: 1, rock: "A", family: "Strategic elements" },
          { slot: 2, rock: "A", family: "Metals" },
        ],
        laser: {
          rock: "A",
          family: "Strategic elements",
          started_ic: 12_000,
          due_ic: 12_060,
          yield_t: 4,
        },
      },
    });

    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    const collar = screen.getByLabelText("orbital mining collar reticle");
    expect(collar.textContent).toContain("Laser On: 4t Strategic elements (~3280cr @ Stickney Yards) · 60s");
    expect(collar.textContent).toContain("Wing: #1 A·Strategic, #2 A·Metals");

    // Primary CTA during active laser launches 1 drone when bay has capacity
    const deployBtn = within(collar).getByRole("button", { name: "Deploy Drones" }) as HTMLButtonElement;
    expect(deployBtn.disabled).toBe(false);
    await fireEvent.click(deployBtn);
    expect(onCmd).toHaveBeenCalledWith("+mine/drones A 1");

    // When 4/4 bay is full while laser is active -> primary CTA disables cleanly showing Bay Full (4/4)
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 100,
      delta_v_mps: 500,
      mining: {
        cluster: "ceres_ring",
        matched_rock: "A",
        active_drones: 4,
        laser: {
          rock: "A",
          family: "Strategic elements",
          started_ic: 12_000,
          due_ic: 12_060,
          yield_t: 4,
        },
      },
    });
    await tick();
    const fullPrimary = collar.querySelector("button.oc-cta") as HTMLButtonElement;
    expect(fullPrimary.disabled).toBe(true);
    expect(fullPrimary.textContent).toContain("Bay Full (4/4)");

    deck.unmount();
  });

  it("Review PR4 + T-5: Visor + PictureView unified keymap (X stops, P sends pdc manual), focused button Space/Tab guard, bubble thrust vs free-flight burn, neutral/seat/hull-disabled/tow guards", async () => {
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => new FakeSocket(u),
      random: () => 0.5,
    });
    const helmSpy = vi.spyOn(app, "helm").mockImplementation(() => {});
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 940,
      name: "Drift Kestrel — Bridge",
      desc: "Bridge deck.",
      exits: [],
      contents: [],
      ambient: {
        tacsim: {
          mode: "ship",
          hull_id: "#78",
          hull_name: "Drift Kestrel",
          room: "bridge",
          docked: false,
        },
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.picture.observeSpaceHolotank({
      range_km: 100,
      pdc_range_km: 15,
      bubble_title: "Ceres Corridor Ambush",
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        { id: "raider_pr4", label: "Corsair", kind: "ship", relation: "hostile", locked: true, x_km: 12, y_km: 0, z_km: 0 },
        { id: "customs_pr4", label: "Customs Cutter", kind: "ship", relation: "neutral", x_km: 14, y_km: 2, z_km: 0 },
        { id: "hull.42", label: "Hulk 42", kind: "derelict", relation: "neutral", x_km: 9, y_km: 0, z_km: 0 },
      ],
    });
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 92,
      disabled: false,
      hull_status: "operational",
      delta_v_mps: 350,
      emcon: "STD",
      pdc_mode: "AUTO",
      fire: {
        lock_id: "raider_pr4",
        lock: { id: "raider_pr4", label: "Corsair", range_m: 12_000, facet: "front" },
        mounts: [
          { id: "laser_1", family: "laser", mode: "offense", state: "ready" },
          { id: "pdc_1", family: "point_defence", state: "ready" },
        ],
      },
      tow: { hull_id: "#42", name: "Hulk 42", contact_id: "hull.42" },
    });

    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    // B-24: Server STD lights up Standard EMCON button
    const stdBtn = screen.getByRole("button", { name: "Standard" }) as HTMLButtonElement;
    expect(stdBtn.getAttribute("aria-pressed")).toBe("true");

    // B-31: the contact on the tow line shows [Towed]
    const hulkPill = screen.getByRole("button", { name: /Hulk 42/i });
    expect(hulkPill.textContent).toContain("[Towed]");

    // B-02 + T-5: Pressing X with PictureView mounted inside deck sends `+helm/thrust 0` and NEVER `+tac/torp`; P sends `+tac/pdc manual`
    onCmd.mockClear();
    helmSpy.mockClear();
    await fireEvent.keyDown(window, { key: "x" });
    expect(onCmd).toHaveBeenCalledWith("+helm/thrust 0");
    expect(onCmd).not.toHaveBeenCalledWith("+tac/torp");
    expect(helmSpy).not.toHaveBeenCalledWith("+tac/torp");

    onCmd.mockClear();
    await fireEvent.keyDown(window, { key: "p" });
    expect(onCmd).toHaveBeenCalledWith("+tac/pdc manual");

    // B-03 + T-5: Focusing a visor button and pressing Space or Tab sends NOTHING and does not preventDefault
    const scanBtn = screen.getByRole("button", { name: "Scan" }) as HTMLButtonElement;
    scanBtn.focus();
    onCmd.mockClear();
    const spaceEv = new KeyboardEvent("keydown", { key: " ", bubbles: true, cancelable: true });
    scanBtn.dispatchEvent(spaceEv);
    const tabEv = new KeyboardEvent("keydown", { key: "Tab", bubbles: true, cancelable: true });
    scanBtn.dispatchEvent(tabEv);
    expect(onCmd).not.toHaveBeenCalled();
    expect(spaceEv.defaultPrevented).toBe(false);
    expect(tabEv.defaultPrevented).toBe(false);

    // B-06: Inside bubble, Combat Burn sends directional `+helm/thrust 500,...` (not `+helm/burn`)
    onCmd.mockClear();
    await fireEvent.click(screen.getByRole("button", { name: "Evade Port" }));
    expect(onCmd).toHaveBeenCalledWith("+helm/thrust 500,port");

    // B-30: Operational ship locked disables Approach Lock & Dock Lock; Helm seat disables Fire Beam & Silent Running
    expect((screen.getByRole("button", { name: "Approach Lock" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Dock Lock" }) as HTMLButtonElement).disabled).toBe(true);
    app.tacsim.spaceBridgeSeat = "helm";
    await tick();
    expect((screen.getByRole("button", { name: "Fire Beam" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Silent Running" }) as HTMLButtonElement).disabled).toBe(true);
    app.tacsim.spaceBridgeSeat = "command";
    await tick();

    // B-07: Locking neutral contact disables Fire Beam, Fire Railgun, Launch Torpedo, and offensive mount chip
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 92,
      disabled: false,
      hull_status: "operational",
      delta_v_mps: 350,
      emcon: "STD",
      pdc_mode: "AUTO",
      fire: {
        lock_id: "customs_pr4",
        lock: { id: "customs_pr4", label: "Customs Cutter", range_m: 14_000, facet: "front" },
        mounts: [{ id: "laser_1", family: "laser", mode: "offense", state: "ready" }],
      },
    });
    await tick();
    expect((screen.getByRole("button", { name: "Fire Beam" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Fire Railgun" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Launch Torpedo" }) as HTMLButtonElement).disabled).toBe(true);

    // B-08: Explicit disabled:true with hull_pct:65 disables ship controls
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 65,
      disabled: true,
      hull_status: "disabled",
      delta_v_mps: 350,
      emcon: "STD",
      pdc_mode: "AUTO",
      fire: {
        lock_id: "raider_pr4",
        lock: { id: "raider_pr4", label: "Corsair", range_m: 12_000, facet: "front" },
        mounts: [{ id: "laser_1", family: "laser", mode: "offense", state: "ready" }],
      },
    });
    await tick();
    expect((screen.getByRole("button", { name: "Fire Beam" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Scan" }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole("button", { name: "Evade Port" }) as HTMLButtonElement).disabled).toBe(true);

    // B-06 / B-167: Decoupled Tier-1 free flight outside a bubble omits `fire`, sends `+helm/burn`, and enables Autopilot
    app.picture.spaceHolotankData = null;
    app.tacsim.observeSpaceCockpit({
      seated: true,
      mode: "free_flight",
      hull_pct: 92,
      disabled: false,
      hull_status: "operational",
      delta_v_mps: 350,
      emcon: "STD",
      pdc_mode: "AUTO",
    });
    await tick();
    await fireEvent.click(screen.getByRole("button", { name: /Tactical/i }));
    await tick();
    expect((screen.getByRole("button", { name: "Autopilot" }) as HTMLButtonElement).disabled).toBe(false);
    onCmd.mockClear();
    await fireEvent.click(screen.getByRole("button", { name: "Evade Port" }));
    expect(onCmd).toHaveBeenCalledWith("+helm/burn 5,port 10");

    deck.unmount();
    helmSpy.mockRestore();
  });

  it("Review PR5 (B-44): arbitrage and ask resale previews return empty/null when remote port bulletins are absent", async () => {
    const { computeBulletinArbitrageOpportunities, computeAskTradePreview } = await import("./tradePlans");
    const goods = parseGoodsJson(readRepoContent("market/goods.json"));
    const stow = {
      cargoKg: 0,
      cargoMaxKg: 100000,
      cargoL: 0,
      cargoMaxL: 120000,
      propellantKg: 60000,
      propellantMaxKg: 80000,
      provisionsCrewDays: 40,
      provisionsMaxCrewDays: 120,
      cargoLines: [],
      items: [],
    };
    const ceresMetalsAsk = {
      listingId: 201,
      side: "ask" as const,
      goodId: "tacsim:metals",
      itemName: "Metals",
      quantity: 50,
      unit: "t",
      unitPriceMinor: 20000,
      unitPriceText: "200.00cr",
      venue: "ceres",
      vendorName: "Freeport",
      isPersonal: false,
      funded: true,
    };
    const stickneyPartsAsk = {
      listingId: 202,
      side: "ask" as const,
      goodId: "tacsim:industrial_parts",
      itemName: "Industrial Parts",
      quantity: 20,
      unit: "t",
      unitPriceMinor: 45000,
      unitPriceText: "450.00cr",
      venue: "stickney",
      vendorName: "Stickney Yards",
      isPersonal: false,
      funded: true,
    };

    expect(
      computeBulletinArbitrageOpportunities({
        venue: "ceres",
        asks: [ceresMetalsAsk],
        marketBulletins: null,
        goodsById: goods,
        stowage: stow,
        creditsMinor: 500000,
      }),
    ).toEqual([]);
    expect(
      computeBulletinArbitrageOpportunities({
        venue: "stickney",
        asks: [stickneyPartsAsk],
        marketBulletins: null,
        goodsById: goods,
        stowage: stow,
        creditsMinor: 500000,
      }),
    ).toEqual([]);

    const askPreviewCeres = computeAskTradePreview(
      { marketBulletins: null, creditsMinor: 500000 },
      "ceres",
      ceresMetalsAsk,
      10,
      goods,
      stow,
      true,
    );
    expect(askPreviewCeres.bestRemoteBidMinor).toBeNull();
    expect(askPreviewCeres.projectedProfitMinor).toBeNull();
  });

  it("Review PR6 (B-22, B-28, B-29, B-38, B-52): self-scoped seat pill, 2-click visor/core confirms, server-only offer chips, per-character avatar storage, and full cumulative space tally", async () => {
    let ws: FakeSocket | null = null;
    const app = new GameApp({
      url: "ws://test/ws",
      webSocketFactory: (u) => {
        ws = new FakeSocket(u);
        return ws;
      },
      random: () => 1,
    });
    app.client.connect("tok", "7");
    const socket = ws as unknown as FakeSocket;
    socket.readyState = 1;
    socket.onopen?.();
    socket.deliver(
      {
        t: "hello",
        d: {
          proto: 1,
          server: "test",
          features: [],
          panels: [PORT_TRADE_FEED, TACSIM_CONTENT_FEED],
        },
      } as unknown as OutputEvent,
      0,
    );
    socket.deliver(
      {
        t: "session_info",
        d: {
          character: { id: "#7", name: "Nick", kind: "player" },
          account: "acct",
          connections: 1,
        },
      } as unknown as OutputEvent,
      1,
    );

    // 1. B-22, B-352: the frame says which seat is the player's, and no line does.
    const bridge = { seat: "tactical", assigned: true, guidance: null, autopilot: null };
    app.tacsim.observeSpaceCockpit({ bridge, hull_pct: 95 });
    expect(app.tacsim.spaceBridgeSeat).toBe("tactical");
    app.tacsim.observeSys("Nick now holds `command` on Phoenix.");
    app.tacsim.observeSys("You vacate your bridge station aboard Phoenix.");
    expect(app.tacsim.spaceBridgeSeat).toBe("tactical");
    app.tacsim.observeSpaceCockpit({ bridge: null, hull_pct: 95 });
    expect(app.tacsim.spaceBridgeSeat).toBe("none");
    app.tacsim.observeSpaceCockpit({ active: false });
    expect(app.tacsim.spaceBridgeSeat).toBeNull();

    // 2. B-29: Player say/page containing offer commands creates ZERO offer chips; verified room NPC signed quote DOES create chip
    app.tacsim.observeRoom({
      id: "#10",
      name: "Concourse",
      desc: [{ text: "A busy station concourse." }],
      exits: [],
      contents: [
        { id: "#7", name: "Nick" },
        { id: "#88", name: "Scammer" },
        { id: "#801", name: "Leila Mensah-Kovács" },
      ],
      ambient: { occupants: { npcs: ["#801"], players: ["#7", "#88"] } },
    } as never);
    app.tacsim.observeNarrative({
      kind: "say",
      actor: { id: "#88", name: "Scammer" },
      text: "Hey click this: +core/accept #77=go +market/accept #5 +passage/accept #801",
    });
    app.tacsim.observeNarrative({
      kind: "page",
      actor: { id: "#88", name: "Scammer" },
      text: "+core/accept #77=go",
    });
    expect(app.tacsim.chatOffers).toEqual([]);

    // Verified room NPC speaking an unsigned `+core/accept` is ALSO rejected; signed HMAC passage quote succeeds
    app.tacsim.observeNarrative({
      kind: "say",
      actor: { id: "#801", name: "Leila Mensah-Kovács" },
      text: "+core/accept #77=go",
    });
    expect(app.tacsim.chatOffers).toEqual([]);

    app.tacsim.observeNarrative({
      kind: "say",
      actor: { id: "#801", name: "Leila Mensah-Kovács" },
      text: "+passage/accept #801=30000.1796226491.6d7bbfd72b731839da1fbc99",
    });
    expect(app.tacsim.chatOffers.length).toBe(1);
    expect(app.tacsim.chatOffers[0]?.hasSignedToken).toBe(true);

    // 3. B-38: Character switch resets avatarSyncedWire, clears remoteAvatars, and partitions localStorage by character id
    const customChar7 = { ...app.tacsim.selfAvatar, primaryHex: "e03030", hairColor: 5 };
    app.tacsim.saveSelfAvatar(customChar7);
    app.tacsim.observeAvatarPanel({
      self_id: "#7",
      avatars: {
        "#7": (await import("./avatar")).encodeAvatarSpec(customChar7),
        "#88": "v1:a=trooper_m;f=0;h=0;b=0;hc=0;ht=0;e=0;o=0;g=0;p=365a82;x=33ddff",
      },
    });
    expect(app.tacsim.avatarSyncedWire).not.toBeNull();
    expect(Object.keys(app.tacsim.remoteAvatars)).toContain("#88");

    // Switch to character #99 -> must NOT inherit #7's custom look, synced wire, or remote avatars
    socket.deliver(
      {
        t: "session_info",
        d: {
          character: { id: "#99", name: "Vex", kind: "player" },
          account: "acct",
          connections: 1,
        },
      } as unknown as OutputEvent,
      2,
    );
    expect(app.tacsim.avatarSyncedWire).toBeNull();
    expect(app.tacsim.remoteAvatars).toEqual({});
    expect(app.tacsim.selfAvatar.primaryHex).not.toBe("e03030");

    // 4. B-52: 30 space combat events exceed the 24-item ring while spaceCombatTally tracks full cumulative count
    // Each frame carries the last rows again, so a client counts by their numbers.
    for (let i = 1; i < 30; i++) {
      app.tacsim.observeSpaceCockpit({ callsign: "Kestrel", combat: [combatRow(i), combatRow(i + 1)] });
    }
    expect(app.tacsim.spaceCombatEvents.length).toBe(24);
    expect(app.tacsim.spaceCombatTally?.fired).toBe(30);
    expect(app.tacsim.spaceCombatTally?.summary).toContain("30 Fired");

    // 5. B-28: Run Picket and Release Tow require 2-click confirm on Bridge Visor
    app.tacsim.view3dOpen = true;
    app.tacsim.observeRoom({
      id: 50,
      name: "Phoenix — Bridge",
      desc: "Ship bridge.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#77",
        hull_name: "Phoenix",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();
    app.tacsim.spaceBridgeSeat = "command";
    app.tacsim.spaceTowTarget = "#42";
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 95,
      disabled: false,
      hull_status: "operational",
      delta_v_mps: 300,
      emcon: "STD",
      pdc_mode: "AUTO",
      fire: { mounts: [{ id: "l1", family: "laser", mode: "offense", state: "ready" }] },
    });
    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    const tacToggle = screen.queryByRole("button", { name: /^Tactical/i });
    if (tacToggle && tacToggle.getAttribute("aria-expanded") !== "true") {
      await fireEvent.click(tacToggle);
      await tick();
    }

    const runBtn = screen.getByRole("button", { name: /^Run Picket$/i });
    await fireEvent.click(runBtn);
    await tick();
    expect(onCmd).not.toHaveBeenCalled();
    await fireEvent.click(screen.getByRole("button", { name: /^Confirm Run Picket$/i }));
    await tick();
    expect(onCmd).toHaveBeenCalledWith("+helm/run");

    onCmd.mockClear();
    const relTowBtn = screen.getByRole("button", { name: /^Release Tow$/i });
    await fireEvent.click(relTowBtn);
    await tick();
    expect(onCmd).not.toHaveBeenCalled();
    await fireEvent.click(screen.getByRole("button", { name: /^Confirm Release Tow$/i }));
    await tick();
    expect(onCmd).toHaveBeenCalledWith("+helm/tow release");

    deck.unmount();
  });

  it("Review PR 3: B-91 off-origin ranges, B-92 cluster-change assay clearing, B-93 Frontier open bloom risk, and B-94 matched rock chip guard", async () => {
    const app = new GameApp();
    app.tacsim.observeRoom({
      id: 60,
      name: "Dray — Bridge",
      desc: "Ship bridge.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#991",
        hull_name: "Dray",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.sitAtBridgeHelm();

    // B-91: Off-origin holotank frame (`you` at 12.0, -4.0, 1.0) with rocks in `contacts[]`
    const offOriginHolotank = {
      title: "DRAY (KIRKWOOD_GAP_3_1)",
      range_km: 8.0,
      pdc_range_km: 0.0,
      torpedoes: [],
      contacts: [
        { id: "ship.991", label: "Dray", kind: "ship", relation: "own", you: true, x_km: 12.0, y_km: -4.0, z_km: 1.0, vx_kms: 0, vy_kms: 0, vz_kms: 0 },
        { id: "A", label: "ROCK A (M-TYPE)", kind: "rock", spectral: "M-TYPE", relation: "neutral", you: false, locked: true, x_km: 12.15, y_km: -4.0, z_km: 1.0, vx_kms: 0, vy_kms: 0, vz_kms: 0 },
        { id: "B", label: "ROCK B (C-TYPE)", kind: "rock", spectral: "C-TYPE", relation: "neutral", you: false, locked: false, x_km: 12.6, y_km: -4.0, z_km: 1.0, vx_kms: 0, vy_kms: 0, vz_kms: 0 },
      ],
    };
    app.picture.observeSpaceHolotank(offOriginHolotank);
    app.tacsim.observeSpaceCockpit({
      seated: true,
      site_id: "kirkwood_gap_3_1",
      hull_pct: 100,
      delta_v_mps: 300,
      mining: {
        cluster: "kirkwood_gap_3_1",
        matched_rock: "A",
        approaching_rock: null,
        active_drones: 0,
        drones: [],
        laser: null,
      },
    });

    const collarA = computeOrbitalMiningCollarState(app.tacsim.spaceFire, offOriginHolotank);
    expect(collarA?.rockId).toBe("A");
    expect(collarA?.rangeM).toBe(150);
    const guardA = evaluateOrbitalDroneBayGuard(collarA, 4);
    expect(guardA.tooCloseStandoff).toBe(true);

    const nextFromA = pickNextOrbitalRock(app.tacsim.spaceFire, offOriginHolotank, "A");
    expect(nextFromA?.rockId).toBe("B");
    expect(nextFromA?.rangeM).toBe(600);
    const nextFromNone = pickNextOrbitalRock(app.tacsim.spaceFire, offOriginHolotank, null);
    expect(nextFromNone?.rockId).toBe("A");
    expect(nextFromNone?.rangeM).toBe(150);

    // B-93: Real Frontier ping with an Open rock raises bloom-heat risk in both ranker and collar UI
    expect(isOrbitalRockBloomRisk("Core", "open")).toBe(false);
    expect(isOrbitalRockBloomRisk("Frontier", "open")).toBe(true);
    expect(isOrbitalRockBloomRisk("Frontier", "yours")).toBe(false);
    expect(isOrbitalRockBloomRisk("Frontier", "commons")).toBe(false);

    app.tacsim.recordOutboundCommand("+mine/ping");
    app.tacsim.observeSys(
      "Prospecting ping in Kirkwood Gap 3:1 (Frontier zone):\n" +
        "Block A (`rock_1` M-TYPE): range 150 m, rel speed 0.0 m/s, reserves [metal_ore=40t (200 L/t)], tenure: Open.\n" +
        "Block B (`rock_2` C-TYPE): range 600 m, rel speed 0.0 m/s, reserves [ice_ore=20t (1000 L/t)], tenure: Your claim (until Day 210).",
    );
    const ranked = rankOrbitalClusterAssays(app.tacsim.orbitalClusterAssay, (_good, tonnes) => tonnes * 10_000);
    expect(ranked?.bestPick?.rockId).toBe("B");
    expect(ranked?.ranked.find((r) => r.rockId === "A")?.isBloomRisk).toBe(true);
    expect(ranked?.ranked.find((r) => r.rockId === "B")?.isBloomRisk).toBe(false);

    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    // Collar warns of Frontier +18 Bloom Heat risk on matched Open rock A
    const collarEl = screen.getByLabelText("orbital mining collar reticle");
    expect(collarEl.textContent).toMatch(/Bloom Heat/i);

    // B-94: Matched Rock A chip is disabled and emits nothing on click; Rock B chip emits `+helm/approach B`
    const clusterStrip = screen.getByRole("region", { name: "orbital cluster rock selector" });
    const rockABtn = within(clusterStrip).getByRole("button", { name: /Rock A/i }) as HTMLButtonElement;
    const rockBBtn = within(clusterStrip).getByRole("button", { name: /Rock B/i }) as HTMLButtonElement;
    expect(rockABtn.disabled).toBe(true);
    expect(rockBBtn.disabled).toBe(false);
    await fireEvent.click(rockABtn);
    expect(onCmd).not.toHaveBeenCalled();
    await fireEvent.click(rockBBtn);
    expect(onCmd).toHaveBeenCalledWith("+helm/approach B");

    // B-92: Switching to a different orbital cluster clears cached assays for Rock A/B
    app.tacsim.observeSpaceCockpit({
      seated: true,
      site_id: "ceres_halo",
      hull_pct: 100,
      delta_v_mps: 288,
      mining: {
        cluster: "ceres_halo",
        matched_rock: null,
        approaching_rock: null,
        active_drones: 0,
        drones: [],
        laser: null,
      },
    });
    expect(Object.keys(app.tacsim.orbitalClusterAssay.rocks)).toHaveLength(0);
    expect(app.tacsim.orbitalClusterAssay.zone).toBeNull();

    deck.unmount();
  });

  it("Review PR 4: B-141 drones-out approach guards, per-family depletion, laser-busy-on-other-rock, ETA, Ref prices, IC fill time, and B-144 license ic_stamp parsing", async () => {
    const app = new GameApp();
    app.tacsim.observeRoom({
      id: 61,
      name: "Dray — Bridge",
      desc: "Ship bridge.",
      exits: [],
      contents: [],
      ambient: {
        kind: "tacsim.room.v1",
        scope: "ship",
        hull_id: "#992",
        hull_name: "Dray",
        compartment: "bridge",
        docked: false,
      },
    } as unknown as RoomView);
    app.tacsim.observePortTrade({
      enabled: true,
      venue: "",
      ship: {
        hull_id: "#992",
        hull_name: "Dray",
        docked: false,
        stowage: { cargo_kg: 10_000, cargo_limit_kg: 50_000, tank_kg: 40_000, tank_limit_kg: 80_000, stores_days: 20, stores_limit_days: 60, items: [] },
      },
    });
    app.tacsim.sitAtBridgeHelm();

    // 1. B-141f: Approach ETA shows while closing inside 2,000 m toward 600 m standoff
    const approachHolo = {
      range_km: 8.0,
      contacts: [
        { id: "ship.992", kind: "ship", you: true, x_km: 0, y_km: 0, z_km: 0, vx_kms: 0.008, vy_kms: 0, vz_kms: 0 },
        { id: "A", kind: "rock", label: "ROCK A (M-TYPE)", spectral: "M-TYPE", x_km: 1.4, y_km: 0, z_km: 0, vx_kms: 0, vy_kms: 0, vz_kms: 0 },
        { id: "B", kind: "rock", label: "ROCK B (C-TYPE)", spectral: "C-TYPE", x_km: 1.8, y_km: 0, z_km: 0, vx_kms: 0, vy_kms: 0, vz_kms: 0 },
      ],
    };
    app.picture.observeSpaceHolotank(approachHolo);
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 100,
      delta_v_mps: 300,
      mining: { cluster: "ceres_halo", matched_rock: null, approaching_rock: "A", active_drones: 0, laser: null },
    });
    const approachCollar = computeOrbitalMiningCollarState(app.tacsim.spaceFire, approachHolo);
    expect(approachCollar?.approachEtaSeconds).toBe(100);

    // 2. B-141a + B-141c + B-141g + B-141h: Matched to A while laser is on B and 1 drone is out; no live bulletins -> shows (Ref) & IC fill time
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 100,
      delta_v_mps: 300,
      mining: {
        cluster: "ceres_halo",
        matched_rock: "A",
        approaching_rock: null,
        active_drones: 1,
        laser: { rock: "B", family: "volatiles", started_ic: 100, due_ic: 160, yield_t: 4 },
      },
    });
    app.tacsim.recordOutboundCommand("+mine/ping");
    app.tacsim.observeSys(
      "Prospecting ping in Ceres Halo (Core zone):\n" +
        "Block A (`rock_1` M-TYPE): range 600 m, rel speed 0.0 m/s, reserves [metal_ore=30 t (250 L/t), strategic_ore=0 t (180 L/t)], tenure: commons (Freeport Registry).",
    );

    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();

    const collar = screen.getByLabelText("orbital mining collar reticle");
    // B-141c: Laser busy on Rock B disables primary Extract CTA
    const cta = collar.querySelector("button.oc-cta") as HTMLButtonElement;
    expect(cta.disabled).toBe(true);
    expect(cta.textContent?.trim()).toBe("Laser Busy (Rock B)");
    // B-141g: Reference price clearly labeled (Ref)
    expect(collar.textContent).toContain("(Ref)");
    // B-141h: Fill time clearly labeled in IC minutes
    expect(collar.textContent).toContain("m IC to fill");

    // B-141a: Active drone disables Rock B chip, Next Rock, and Approach Top Ore
    const clusterStrip = screen.getByRole("region", { name: "orbital cluster rock selector" });
    const rockBBtn = within(clusterStrip).getByRole("button", { name: /Rock B/i }) as HTMLButtonElement;
    expect(rockBBtn.disabled).toBe(true);
    const nextRockBtn = within(collar).getByRole("button", { name: /Next Rock: B/i }) as HTMLButtonElement;
    expect(nextRockBtn.disabled).toBe(true);

    // B-141b: Selecting depleted Strategic Ore (0t) while Metal Ore still has 30t marks family depleted
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 100,
      delta_v_mps: 300,
      mining: { cluster: "ceres_halo", matched_rock: "A", approaching_rock: null, active_drones: 0, laser: null },
    });
    await tick();
    const famGroup = within(collar).getByRole("group", { name: "orbital ore target family" });
    await fireEvent.click(within(famGroup).getByRole("button", { name: /Strategic Ore/i }));
    await tick();
    expect(collar.textContent).toContain("Ore Family Depleted");
    expect((collar.querySelector("button.oc-cta") as HTMLButtonElement).disabled).toBe(true);

    // B-144c: License purchase line with real `ic_stamp` colon (`05-12 08:30`) parses as Active
    app.tacsim.recordOutboundCommand("+license/buy go");
    app.tacsim.observeSys("The Freeport Registry licenses you to prospect at its sites until 05-12 08:30: 2500.00cr paid, account #42.");
    await tick();
    expect(screen.getByLabelText("orbital prospecting license").textContent).toContain("Active");

    deck.unmount();
  });
});
