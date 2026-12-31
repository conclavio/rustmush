/** What the tour tells a player to do next, from the fit-out to the pad and home, by the words of the shipped quests. */
import { readFileSync } from "node:fs";
import { resolve } from "node:path";

import { describe, expect, it } from "vitest";
import { parseSiteFrame } from "../quarry";
import { sealedLock, type ShipRig } from "../tacsim/pad";
import { PORT_IDS, PORTS } from "../tacsim/reference";
import { contextualQuickActions } from "../tacsim/spatial";
import { passageOfView } from "../tacsim/passage";
import {
  departureCheck,
  extractActiveDestinationPort,
  extractActiveTradeNeeds,
  extractQuestSuggestedAction,
  extractSurfaceMiningPrepActions,
  formatQuestHoldReadinessSummary,
  GUIDED_TOUR_KEYS,
  isMiningSite,
  QuestsStore,
  resolveQuestShipTargetCompartment,
  resolveStowageObjectiveRoom,
} from "./quests.svelte";

interface Step {
  id: string;
  title: string;
  instructions: string;
  room_entry: string;
}
const pack = JSON.parse(readFileSync(resolve(process.cwd(), "../crates/tacsim/content/quests/guided_onboarding.json"), "utf8")) as {
  entries: Record<string, { def: { title: string; introduction: string; checkpoints: Step[] } }>;
};
const FIT_OUT = "quest.guide_08_preflight";
const MINING = "quest.guide_06_surface_mining";
const PACK = "tacsim.quests.guided_onboarding/";

/** The quest as the server sends it, with `done` of its steps met and `checked` ones recorded. */
function told(entry: string, done: readonly string[], more: Record<string, unknown> = {}) {
  const { checkpoints, ...def } = pack.entries[entry]!.def;
  const steps = checkpoints.map((step) => ({ ...step, checked: false, live_ready: done.includes(step.id) }));
  const next = steps.find((step) => !step.live_ready);
  return {
    schema: 1,
    active: [
      {
        ...def,
        key: PACK + entry,
        turn_in_name: "Rosalind Qureshi-Mbeki",
        next_step: next?.title ?? "Record this step",
        next_room_entry: next?.room_entry ?? "room.c07_exchange",
        // On a pad the server lets a step be recorded aboard, and that must not hide the next act.
        can_check_now: done.length > 0,
        checkpoints: steps,
        ...more,
      },
    ],
  };
}

const HOLD = { cargoKg: 0, propellantKg: 0, provisionsCrewDays: 0, cargoLines: [] };
const BAY: ShipRig[] = [{ slot: 1, state: "bay" }];
const OUT: ShipRig[] = [{ slot: 1, state: "out" }];
const PAD = { docked: true, settledPad: true };

/** A `site.map` around rig 1 at cell (100, 100), with one row for each reading: target, meters east of the rig, grade. The
 * `m` of a row counts from the pad, as in the view of the whole site. */
function map(readings: readonly [string, number, string][], act: string | null = null, family = "carbon") {
  const frame = parseSiteFrame({
    schema: { shape: "grid" }, window: 0, title: "Ahuna Flank", width: 1, height: 1, rows: ["@"], legend: [], units: [], you: null,
    site: {
      view: "drive", site: "Ahuna Flank", family: "carbon feedstock", family_word: family,
      readings: readings.map(([target, m, grade]) => ({ target, m: 5_000, grade, family, cell: [100 + m / 10, 100], text: target, dir: "E" })),
      rigs: [{ slot: 1, mark: "R1", cell: [100, 100], line: "Rig 1: (100, 100).", doing: act && { kind: act, started_ic: 0, due_ic: 9 } }],
    },
  });
  if (!frame?.site) throw new Error("no site");
  return frame.site;
}

function onPad(done: readonly string[], rigs: readonly ShipRig[] | null, site?: ReturnType<typeof map>): QuestsStore {
  const store = new QuestsStore();
  store.applyFrame(told(MINING, done));
  store.observeShip(true, { ...PAD, rigs });
  if (site) store.observeSite(site);
  return store;
}

const SCAN = ["scan_landing_site"];
const SOUND = [...SCAN, "sound_mineral_pocket"];
const MINED = [...SOUND, "mine_carbon_ore"];

describe("the fit-out", () => {
  const steps = ["get_license", "lease_rig", "buy_provisions", "buy_propellant"];

  it("has a next act and a room for each step, in the order of the quest", () => {
    const wants = [
      ["+license/buy", "Buy License", "room.c07_exchange"],
      ["+tv/lease", "Lease Rig", "room.c07_exchange"],
      ["+market/list", "Market Board", "room.c08_chandlery"],
      ["+market/list", "Market Board", "room.c07_exchange"],
    ];
    steps.forEach((_, at) => {
      const store = new QuestsStore();
      store.applyFrame(told(FIT_OUT, steps.slice(0, at), { can_check_now: false }));
      store.observeShip(false, { docked: true, settledPad: false, rigs: null });
      const quest = store.trackedQuest!;
      const act = extractQuestSuggestedAction(quest, HOLD, "ceres");
      const room = resolveStowageObjectiveRoom(store.active, null, HOLD, "ceres") ?? quest.nextRoomEntry;
      expect([act?.command, act?.label, room]).toEqual(wants[at]);
      // It is no mining quest and it sends nobody away.
      expect(store.surfaceMiningStatus).toBeNull();
      expect(extractActiveDestinationPort(store.active, null)).toBeNull();
    });
  });

  it("reads the purchases from the objective and not from the words", () => {
    const store = new QuestsStore();
    const frame = told(FIT_OUT, []);
    for (const step of frame.active[0]!.checkpoints) step.id = step.title = step.instructions = "Metals for 99";
    store.applyFrame(frame);
    expect(extractActiveTradeNeeds(store.active, null).map((n) => [n.commoditySlug, n.targetQuantity, n.wantsBuy, n.wantsSell])).toEqual([
      ["provisions", 10, true, false],
      ["propellant", 5, true, false],
    ]);
  });

  it("puts the license and the lease on the quick bar of the Exchange Hall", () => {
    const bar = (ctx: object) => contextualQuickActions("room.c07_exchange", false, false, "ceres", undefined, ctx).map((a) => a.label);
    expect(bar({ wantsLicense: true })[0]).toBe("[Q] Buy License");
    expect(bar({ wantsRig: true })[0]).toBe("[Q] Lease Rig");
    expect(bar({})[0]).toBe("Port Exchange");
  });

  it("counts as done for a player who is past it, and for nobody else", () => {
    const done = (completed: number[], active: number[] = []) => {
      const store = new QuestsStore();
      const rows = (at: number[]) => at.map((n) => ({ key: GUIDED_TOUR_KEYS[n], title: "x", checkpoints: [] }));
      store.applyFrame({ schema: 1, completed: rows(completed), active: rows(active) });
      return [store.guidedTourProgress?.completed, store.guidedTourProgress?.allDone, store.guidedTourRoadmap[2]!.status];
    };
    expect(done([0, 1])).toEqual([2, false, "upcoming"]);
    expect(done([0, 1], [2])).toEqual([2, false, "active"]);
    expect(done([0, 1], [3])).toEqual([3, false, "completed"]);
    expect(done([0, 1, 3, 4, 5, 6, 7])).toEqual([8, true, "completed"]);
  });
});

describe("the way to the site and back", () => {
  const at = (aboard: boolean, room: { docked: boolean; settledPad: boolean }, done: readonly string[] = []) => {
    const store = new QuestsStore();
    store.applyFrame(told(MINING, done));
    store.observeShip(aboard, { ...room, rigs: aboard ? BAY : null });
    return [extractActiveDestinationPort(store.active, null)?.portId ?? null, extractQuestSuggestedAction(store.trackedQuest, null, null)?.command ?? null];
  };

  it("names the quest's own site at a station, nothing on the way, and home once the ore is mined", () => {
    expect(at(true, { docked: true, settledPad: false })).toEqual(["ahuna", "+ship/plan ahuna"]);
    expect(at(false, { docked: true, settledPad: false })).toEqual(["ahuna", "+ship/plan ahuna"]);
    expect(at(true, { docked: false, settledPad: false })).toEqual([null, null]);
    expect(at(true, PAD)[0]).toBeNull();
    expect(at(true, { docked: false, settledPad: false }, MINED)[0]).toBe("ceres");
  });

  it("takes Freeport Commons for a quest that names no site", () => {
    const store = new QuestsStore();
    const frame = told(MINING, []);
    for (const step of frame.active[0]!.checkpoints) step.instructions = "Go to a landing site. +ship/plan ceres takes you home.";
    store.applyFrame(frame);
    expect(extractActiveDestinationPort(store.active, null)?.portId).toBe("commons");
  });

  it("knows the landing sites of the server", () => {
    expect(PORT_IDS.filter(isMiningSite)).toEqual(PORT_IDS.filter((id) => PORTS[id].site !== null));
    expect(isMiningSite("ceres")).toBe(false);
  });

  it("warns of an empty bay before a landing site, and does not hold her", () => {
    const words = (portId: string, rigs: readonly ShipRig[] | null) =>
      departureCheck({ questTitle: "", portId, portLabel: portId }, null, { ...HOLD, propellantKg: 9_000, provisionsCrewDays: 9 }, passageOfView({ state: "loading" }), rigs)!;
    expect(words("ahuna", []).noRig).toBe("No rig in your bay. There is nothing to do at a landing site without one.");
    expect(words("ahuna", []).stocked).toBe(true);
    expect(words("ahuna", BAY).noRig + words("ahuna", null).noRig + words("stickney", []).noRig).toBe("");
  });
});

describe("the rule of the pad", () => {
  const rows: [string, QuestsStore, string, string][] = [
    ["no rig aboard", onPad([], []), "Fly Home for a Rig", "+ship/plan ceres"],
    ["mined, the rig out", onPad(MINED, OUT), "Recover Rig", "+tv/1 recover go"],
    ["mined, the rig parked", onPad(MINED, [{ slot: 1, state: "bay" }, { slot: 2, state: "parked" }]), "Recover Rig", "+tv/2 recover go"],
    ["mined, the rig in", onPad(MINED, BAY), "Fly Home", "+ship/plan ceres"],
    ["not scanned, the rig in", onPad([], BAY), "Launch and Scan", "+tv/1 scan go"],
    ["not scanned, the rig out", onPad([], [{ slot: 1, state: "bay" }, { slot: 2, state: "out" }]), "Scan Site", "+tv/2 scan go"],
    ["carbon in another field", onPad(SCAN, OUT, map([["C-N", 0, "barren"], ["C-NE", 330, "lean"], ["C-NW", 640, "rich"]])), "Drive to Carbon", "+tv/1 drive C-NW go"],
    ["carbon in this field", onPad(SCAN, OUT, map([["C-N", 40, "fair"], ["C-NW", 330, "fair"]])), "Sound Pockets", "+tv/1 sound go"],
    ["no carbon near", onPad(SCAN, OUT, map([["C-N", 40, "barren"]])), "Drive On and Scan", "+tv/1 drive ne 300 go"],
    ["a pocket some way off", onPad(SOUND, OUT, map([["C-N", 0, "rich"], ["C118", 90, "rich"], ["C117", 20, "lean"]])), "Drive to C117", "+tv/1 drive C117 go"],
    ["on the pocket", onPad(SOUND, OUT, map([["C117", 10, "lean"]])), "Mine Carbon", "+tv/1 mine carbon 1 go"],
    ["no pocket known", onPad(SOUND, OUT, map([["C-N", 0, "rich"], ["C117", 0, "barren"]])), "Drive On and Sound", "+tv/1 drive ne 300 go"],
    ["scanned, no map yet", onPad(SCAN, OUT), "Sound Pockets", "+tv/1 sound go"],
  ];

  it.each(rows)("%s", (_, store, label, command) => {
    expect(extractQuestSuggestedAction(store.trackedQuest, HOLD, "ahuna")).toEqual({ label, command });
    expect(store.padStep).toMatchObject({ label, command });
    expect(resolveQuestShipTargetCompartment(store.active, null, null, true, null, HOLD)).toBe(command.startsWith("+ship") ? "bridge" : "bay");
    expect(extractSurfaceMiningPrepActions(store.surfaceMiningStatus)).toEqual([]);
    for (const [comp, helm] of [["airlock", false], ["bay", false], ["hold", false], ["bridge", false], ["bridge", true], ["crew", false]] as const) {
      const bar = contextualQuickActions(comp, true, helm, "ahuna", undefined, { onPad: true, padStep: store.padStep });
      expect(bar.length).toBeGreaterThan(1);
      for (const { label: word, action } of bar) {
        expect(action).not.toMatch(/ship\/leave|lease|license/);
        expect(word).not.toMatch(/ashore|disembark|refuel|restock/i);
      }
    }
  });

  it("asks for a rig that is out first, also with ore in the hold", () => {
    const hold = { ...HOLD, cargoKg: 1_000, cargoLines: [{ good: "tacsim:carbon_ore", label: "Carbon Ore", qty: 1 }] };
    const says = (rigs: ShipRig[]) => {
      const store = onPad(MINED, rigs);
      const { tag, ready } = formatQuestHoldReadinessSummary(store.trackedQuest, hold)!;
      return [tag, ready, resolveQuestShipTargetCompartment(store.active, null, null, true, null, hold)];
    };
    expect(says(OUT)).toEqual(["[RECOVER RIG FIRST]", false, "bay"]);
    expect(says(BAY)).toEqual(["[ORE HOLD READY]", true, "bridge"]);
  });

  it("waits for each rig before the flight home, also for one in the bay", () => {
    const store = onPad(MINED, [{ slot: 1, state: "bay" }, { slot: 2, state: "bay" }]);
    store.observeRigStatus({ rig: { slot: 2, state: "bay", doing: { kind: "unload", started_ic: 0, due_ic: 600 } } });
    expect(store.padStep).toMatchObject({ command: null, line: "Rig 2: Unloading into the hold." });
    store.observeRigStatus({ rig: { slot: 2, state: "bay", doing: null } });
    expect(store.padStep?.label).toBe("Fly Home");
  });

  it("says why she flies home without a rig", () => {
    expect(onPad([], []).padStep?.line).toBe("No rig aboard. Lease one in the Exchange Hall at Ceres.");
  });

  it("scans or sounds again after it has driven on", () => {
    for (const [done, label] of [[SCAN, "Scan Site"], [SOUND, "Sound Pockets"]] as const) {
      const store = onPad(done, OUT, map([], "drive"));
      expect(store.padStep).toMatchObject({ command: null, line: "Rig 1: Driving." });
      expect(extractQuestSuggestedAction(store.trackedQuest, HOLD, "ahuna")).toBeNull();
      store.observeRigStatus({ rig: { slot: 1, state: "out" } });
      expect(store.padStep?.label).toBe(label);
      store.observeSite(map([], "scan"));
      store.observeSite(map([]));
      expect(store.padStep?.label).toMatch(/^Drive On/);
    }
  });

  it("takes no reading of another ore, and asks for a map until one has come", () => {
    const store = onPad(SCAN, OUT, map([["C117", 0, "rich"]], null, "metals"));
    expect([store.needsPadMap, store.padFamily]).toEqual([true, "carbon"]);
    store.observeSite(map([]));
    expect(store.needsPadMap).toBe(false);
  });

  it("says nothing of the rigs of a ship that is not the player's", () => {
    const store = onPad([], null);
    expect([store.rigs, store.padStep?.label]).toEqual([null, "Scan Site"]);
    store.observeShip(true, { ...PAD, rigs: [] });
    expect(store.padStep?.label).toBe("Fly Home for a Rig");
    // Ashore nobody says, so an empty bay is not remembered.
    store.observeShip(false, { docked: true, settledPad: false, rigs: null });
    expect(store.rigs).toBeNull();
  });
});

describe("the sealed lock", () => {
  it("says where one is and leads to the bay, or to the bridge of a ship with none", () => {
    expect(sealedLock("Ahuna Flank", true)).toMatchObject({
      title: "Outer lock sealed",
      line: "You are on the pad at Ahuna Flank. The crew stays aboard. Work the rig from the vehicle bay.",
      ways: [{ label: "Go to Vehicle Bay" }, { label: "Go to Bridge" }],
    });
    const plain = sealedLock("Ahuna Flank", false);
    expect([plain.line, plain.ways.length]).toEqual(["You are on the pad at Ahuna Flank. The crew stays aboard.", 1]);
  });
});
