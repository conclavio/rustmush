// The strip of a voyage (doc 53 unit CL.32). The same file of frames and words is read by
// `TacSimVoyageStripTests.cs` and by the terminal's `voyage_strip.rs`.
import { readFileSync } from "node:fs";
import { resolve } from "node:path";

import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import { combatRow } from "./combatRow.fixture";
import { RecordedServer } from "../fixtures/recordedServer";
import { classifyFlipBurnPhase, decodePortTradeFeed, emptyPortTradeSnapshot, flightPhases, flightWords } from "./trade";
import { voyageLine, voyageProgress01 } from "./voyageStrip";

interface Case {
  name: string;
  elapsed_secs: number;
  line: string;
  progress_permille?: number;
  ship: Record<string, unknown> & { hull_id: string; docked: boolean };
}
const cases = (
  JSON.parse(readFileSync(resolve(process.cwd(), "src/lib/fixtures/voyage_strip.json"), "utf8")) as { cases: Case[] }
).cases;
const shipOf = (name: string): Case["ship"] => {
  const found = cases.find((one) => one.name === name);
  if (!found) throw new Error(name);
  return found.ship;
};

beforeEach(() => vi.useFakeTimers({ now: 1_000_000 }));
afterEach(() => vi.useRealTimers());

describe("the words of the strip", () => {
  it.each(cases)("$name: $line", ({ ship, elapsed_secs, line, progress_permille }) => {
    const trade = decodePortTradeFeed({ enabled: true, ship }, new Map(), emptyPortTradeSnapshot(), false);
    vi.advanceTimersByTime(elapsed_secs * 1_000);
    expect(voyageLine(trade, Date.now())).toBe(line);
    if (progress_permille !== undefined) {
      expect(Math.round(voyageProgress01(trade.voyage, Date.now()) * 1_000)).toBe(progress_permille);
    }
  });
});

const PORTLESS = { docked: false, settled_pad: false, port: null };
/** A room of the ship `hull`, as a look at it says. */
function room(hull: string, name: string, place: object): object {
  return {
    id: name === "bridge" ? "#201" : "#202",
    name: `Salt Moth — ${name}`,
    desc: [],
    contents: [],
    exits: [],
    ambient: {
      tacsim: { mode: "interior", hull_id: hull, hull_name: "Salt Moth", unit: "tacsim.unit.dray", room: name, ...place },
    },
  };
}
const AT_CERES = { docked: true, settled_pad: false, port: "ceres_port" };

/** The player walks aboard, and the server tells of the ship what `ship` says. */
async function aboard(ship: Case["ship"], place: object = AT_CERES) {
  const server = new RecordedServer();
  const { app } = server;
  const { tacsim } = app;
  server.numbersInHeader = true;
  const close = app.portFeeds.show("port.trade", ["ship"]);
  const says = async (next: object | null): Promise<void> => {
    server.frames["port.trade"] = { ...server.frames["port.trade"], ship: next };
    server.change("port.trade/ship");
    await vi.advanceTimersByTimeAsync(300);
  };
  server.frames["port.trade"] = { ...server.frames["port.trade"], ship };
  server.deliver("room", room(ship.hull_id, "bridge", place));
  await vi.advanceTimersByTimeAsync(300);
  const line = (): string => voyageLine(tacsim.trade, Date.now());
  return { server, tacsim, says, line, close };
}

describe("a voyage without a line of text", () => {
  it("is shown as recorded: cleared, held, two legs, docked; and one that ends on a pad", async () => {
    const { server, tacsim, says, line } = await aboard(shipOf("at the berth"));
    const seen = [line()];
    const views = [tacsim.orbitalCruiseView];
    for (const name of ["cleared", "held", "on the first leg", "on the second leg", "docked"]) {
      await says(shipOf(name));
      seen.push(line());
      views.push(tacsim.orbitalCruiseView);
    }
    expect(seen).toEqual([
      "Docked at Ceres Freeport",
      "Cleared for Stickney Yards",
      "Held at Ceres Freeport, cleared for Stickney Yards",
      "Under way for Stickney Yards · leg 1 of 2 · arrives in 01:22",
      "Under way for Stickney Yards · leg 2 of 2 · arrives in 01:02:05",
      "Docked at Stickney Yards",
    ]);
    // The view turns to the outside when she leaves, and neither at the clearance nor while it is held.
    expect(views).toEqual([false, false, false, true, true, false]);
    expect(tacsim.recentArrivalPort).toBe("Stickney Yards");

    await says(shipOf("on the first leg"));
    expect(tacsim.recentArrivalPort).toBeNull();
    await says(shipOf("on a pad"));
    expect(line()).toBe("Settled on the pad at Ahuna Flank");
    // A pad is no port to trade in.
    expect(tacsim.recentArrivalPort).toBeNull();
    expect(server.commands).toEqual([]);
  });

  it("shows a ship that stopped as stopped, and not as one that arrived", async () => {
    const { tacsim, says, line } = await aboard(shipOf("on the first leg"), PORTLESS);
    const { hull_id } = shipOf("on the first leg");
    await says({ ...shipOf("stopped on the way"), hull_id });
    expect(line()).toBe("Stopped, at no port and on no passage");
    // The view stays outside, and what flew her is for the frames of her bridge to say.
    expect([tacsim.recentArrivalPort, tacsim.orbitalCruiseView, tacsim.spaceFlightMode]).toEqual([null, true, null]);
    // Then she is towed in.
    await says(shipOf("docked"));
    expect(line()).toBe("Docked at Stickney Yards");
    expect(tacsim.recentArrivalPort).toBe("Stickney Yards");
  });

  it("leaves the view where the player has it, until her voyage changes", async () => {
    const { tacsim, says } = await aboard(shipOf("on the first leg"), PORTLESS);
    tacsim.sitAtBridgeHelm();
    tacsim.standFromBridgeHelm();
    await says({ ...shipOf("on the first leg"), sales: 1 });
    await says(shipOf("on the second leg"));
    expect(tacsim.orbitalCruiseView).toBe(false);
    await says({ ...shipOf("stopped on the way"), hull_id: "#411" });
    await says(shipOf("on the second leg"));
    expect(tacsim.orbitalCruiseView).toBe(true);
  });

  it("makes no departure of a ship that staff take from her berth", async () => {
    const { tacsim, says, line } = await aboard(shipOf("docked"));
    await says({ ...shipOf("stopped on the way"), hull_id: "#411" });
    expect(line()).toBe("Stopped, at no port and on no passage");
    expect([tacsim.orbitalCruiseView, tacsim.departureStartedAtMs]).toEqual([false, null]);
  });

  it("shows the ship that the player is aboard, and not the docked one that they own", async () => {
    const own = { ...shipOf("docked"), hull_id: "#99" };
    const { tacsim, says, line, server } = await aboard(own);
    expect(line()).toBe("Docked at Stickney Yards");
    // They step over to a ship in flight. Until the answer comes, nobody has said where she is.
    server.deliver("room", room("#411", "airlock", PORTLESS));
    expect(line()).toBe("Where she is: unknown");
    // An answer that was asked for before still has their own ship.
    await says(own);
    expect(line()).toBe("Where she is: unknown");
    expect(tacsim.recentArrivalPort).toBeNull();
    await says(shipOf("on the first leg"));
    expect(line()).toMatch(/^Under way for Stickney Yards/);
  });

  it("flies nothing any more once she docks or settles", async () => {
    for (const end of ["docked", "on a pad"]) {
      const { tacsim, says } = await aboard(shipOf("off the lanes"), PORTLESS);
      const flight = (): unknown[] => [
        tacsim.spaceFlightMode,
        tacsim.spaceGuidanceMode,
        tacsim.spaceAutopilotDest,
        tacsim.spaceClampedDerelict,
        tacsim.spaceCombatTally,
      ];
      tacsim.observeSpaceCockpit({
        callsign: "Salt Moth",
        mode: "free_flight",
        bridge: { seat: "helm", assigned: true, guidance: "prograde", autopilot: "Ceres Halo" },
        clamp: { contact_id: "D-1", hull_id: "#42" },
        combat: [combatRow(1)],
      });
      expect(flight().map((value) => value === null)).toEqual([false, false, false, false, false]);
      await says(shipOf(end));
      expect(flight(), end).toEqual(["docked", null, null, null, null]);
    }
  });

  it("reads no line of text", async () => {
    const { server, line } = await aboard(shipOf("on the first leg"), PORTLESS);
    const before = line();
    const text = "Salt Moth docks at Stickney Yards.";
    server.deliver("sys", [{ text, tag: "tacsim" }]);
    expect(line()).toBe(before);
  });
});

describe("the parts of a passage (doc 54 unit DP.2)", () => {
  interface Flight { name: string; progress_permille: number; phases: [string, number][] | null; words: string | null; drive: boolean }
  const { flights } = JSON.parse(readFileSync(resolve(process.cwd(), "src/lib/fixtures/passage.json"), "utf8")) as { flights: Flight[] };
  const phasesOf = (phases: Flight["phases"]) => flightPhases(phases?.map(([kind, until]) => ({ kind, until_ic_secs: until })));

  it.each(flights)("says what the drive does: $name", ({ progress_permille, phases, words, drive }) => {
    const at = progress_permille / 1_000;
    expect(flightWords(phasesOf(phases), at)).toBe(words);
    expect(classifyFlipBurnPhase(false, at, phasesOf(phases)).plumeScale > 0).toBe(drive);
  });

  it("come with the voyage of the ship", () => {
    const phases = [{ kind: "burn", until_ic_secs: 10 }, { kind: "coast", until_ic_secs: 80 }, { kind: "brake", until_ic_secs: 90 }];
    const ship = { hull_id: "#1", docked: false, berth_state: "under_way", voyage: { status: "under_way", destination: "Ceres Freeport", phases } };
    const read = (of: object) => decodePortTradeFeed({ enabled: true, ship: { ...ship, ...of } }, new Map(), emptyPortTradeSnapshot(), false).voyage?.phases;
    expect(read({})).toEqual([{ kind: "burn", untilIcSecs: 10 }, { kind: "coast", untilIcSecs: 80 }, { kind: "brake", untilIcSecs: 90 }]);
    expect(read({ voyage: { ...ship.voyage, phases: null } })).toBeNull();
  });

  it("turn her in the last tenth of the coast, and once in each leg", () => {
    const yaw = (phases: Flight["phases"], at: number) => classifyFlipBurnPhase(false, at, phasesOf(phases)).yawDeg;
    const coasting: Flight["phases"] = [["burn", 100], ["coast", 900], ["brake", 1_000]];
    expect([0.05, 0.5, 0.81, 0.86, 0.95].map((at) => yaw(coasting, at))).toEqual([0, 0, 0, 90, 180]);
    const twoLegs: Flight["phases"] = [["burn", 200], ["brake", 400], ["burn", 700], ["brake", 1_000]];
    expect([0.1, 0.2, 0.3, 0.5, 0.7, 0.8].map((at) => yaw(twoLegs, at))).toEqual([0, 90, 180, 0, 90, 180]);
    // A bare passage of one leg turns where it always did.
    const bare: Flight["phases"] = [["burn", 500], ["brake", 1_000]];
    for (const at of [0, 0.46, 0.48, 0.5, 0.52, 0.54, 0.89, 0.91, 1]) {
      const [now, before] = [classifyFlipBurnPhase(false, at, phasesOf(bare)), classifyFlipBurnPhase(false, at)];
      expect(now.phase, String(at)).toBe(before.phase);
      expect(now.yawDeg).toBeCloseTo(before.yawDeg, 1);
    }
  });
});
