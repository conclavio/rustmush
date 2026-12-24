// @vitest-environment jsdom
//
// Tables that the web client and the Unity client read alike, so that the same button in the same
// state sends the same order from both. The Unity side is `TacSimArenaAndSpaceCockpitFixTests.cs`.

import { noOrders, withOrders } from "../fixtures/bridgeOrders";
import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { fireEvent, render, screen } from "@testing-library/svelte";
import { tick } from "svelte";
import { describe, expect, it, vi } from "vitest";

import TacsimSceneDeck from "../../components/TacsimSceneDeck.svelte";
import { GameApp } from "../game.svelte";
import type { RoomView } from "../proto";
import type { WebSocketLike } from "../ws";
import { combatRow, OWN_SHIP, rowShip } from "./combatRow.fixture";
import { resolveSpaceBridgeHotkey } from "./space-fire";

function readTable<T>(name: string): T[] {
  return JSON.parse(readFileSync(resolve(__dirname, "../fixtures/space", name), "utf-8")) as T[];
}

/** A pilot at the helm in the 3D view. */
function helmApp(): GameApp {
  const app = new GameApp({
    url: "ws://test/ws",
    webSocketFactory: () => ({ readyState: 0, send() {}, close() {} }) as unknown as WebSocketLike,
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
  return app;
}

interface ManeuverRow {
  button: string;
  yaw_deg: number;
  pitch_deg: number;
  velocity_kms?: [number, number, number];
  free_flight?: boolean;
  guidance?: string;
  order: string;
}

function flyRow(app: GameApp, row: ManeuverRow): void {
  const [vx_kms, vy_kms, vz_kms] = row.velocity_kms ?? [0, 0, 0];
  const own = { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0, vx_kms, vy_kms, vz_kms };
  const raider = { id: "raider", kind: "ship", relation: "hostile", x_km: 20, y_km: 0, z_km: 0 };
  app.picture.spaceHolotankData = { range_km: 100, contacts: row.free_flight ? [own] : [own, raider] };
  app.tacsim.observeSpaceCockpit(withOrders({
    seated: true,
    hull_pct: 90,
    delta_v_mps: 500,
    emcon: "combat",
    yaw_deg: row.yaw_deg,
    pitch_deg: row.pitch_deg,
    bridge: { seat: "helm", assigned: true, guidance: row.guidance ?? "manual", autopilot: null },
    ...(row.free_flight ? { mode: "free_flight" } : { mode: "bubble", fire: { lock_id: null, lock: null, mounts: [] } }),
  }));
}

describe("B-006: the push buttons of the bridge", () => {
  it("send the orders of the table that Unity reads", async () => {
    const app = helmApp();
    const onCmd = vi.fn();
    const rows = readTable<ManeuverRow>("maneuver_orders.json");
    flyRow(app, rows[0]!);
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();
    const label = (row: ManeuverRow): string =>
      ({
        ahead: row.free_flight ? "Burn +5" : "Ahead 50%",
        brake: row.free_flight ? "Brake -5" : "Brake 50%",
        port: "Evade Port",
        starboard: "Evade Stbd",
        up: "Evade Up",
        down: "Evade Down",
      })[row.button]!;
    for (const row of rows) {
      flyRow(app, row);
      await tick();
      const tactical = screen.queryByRole("button", { name: label(row) });
      if (!tactical) {
        await fireEvent.click(screen.getByRole("button", { name: /Tactical/i }));
        await tick();
      }
      onCmd.mockClear();
      await fireEvent.click(screen.getByRole("button", { name: label(row) }));
      expect(onCmd.mock.calls, JSON.stringify(row)).toEqual([[row.order]]);
    }
    deck.unmount();
  });
});

describe("CL.8c: the combat rows", () => {
  const raider = rowShip("raider.14.2", "Raider");
  const far = rowShip("hull.9", "Far");
  // Each row a crew can get, with the event it makes.
  const rows = [
    combatRow(10, { kind: "launch", arm: "torpedo", count: 2 }),
    combatRow(11, { kind: "launch", arm: "railgun" }),
    combatRow(12, { count: 2 }),
    combatRow(13, { arm: "railgun" }),
    combatRow(14, { kind: "launch", arm: "torpedo", shooter: raider, target: OWN_SHIP }),
    combatRow(15, { kind: "intercept", arm: "torpedo", shooter: raider, target: OWN_SHIP, stopped_by: "laser" }),
    combatRow(16, { kind: "intercept", arm: "torpedo", target: raider }),
    combatRow(17, { arm: "torpedo", shooter: null, target: OWN_SHIP, section: "drive" }),
    combatRow(18, { arm: null, shooter: null, target: far }),
    combatRow(19, { kind: "disabled", target: raider }),
    combatRow(20, { kind: "disabled", shooter: null, target: far }),
  ];
  const frame = (combat: unknown[], callsign = "Kestrel") => ({ callsign, mode: "bubble", combat });
  const SUMMARY = "3 Fired · 1 Salvo · 3 Hits · 1 Stopped · 1 Disabled · 1 Taken";

  it("make the log and the tally, each counted once", () => {
    const { tacsim } = helmApp();
    tacsim.observeSpaceCockpit(withOrders(frame([])));
    tacsim.observeSpaceCockpit(withOrders(frame(rows.slice(0, 6))));
    // The next frame is lost, and the one after it still has the rows between, and some old ones.
    tacsim.observeSpaceCockpit(withOrders(frame(rows.slice(3))));
    tacsim.observeSpaceCockpit(withOrders(frame(rows.slice(3))));
    expect(tacsim.spaceCombatTally?.summary).toBe(SUMMARY);
    expect(tacsim.spaceCombatEvents.map((ev) => [ev.kind, ev.tag, ev.targetId])).toEqual([
      ["torpedo", "Torpedo", "raider_1"],
      ["railgun", "Railgun", "raider_1"],
      ["beam", "Laser Hit", "raider_1"],
      ["impact", "Hit", "raider_1"],
      ["report", "Incoming", "raider.14.2"],
      ["pdc", "Point Def", "raider.14.2"],
      ["report", "Stopped", "raider.14.2"],
      ["warning", "Hit Taken", null],
      ["report", "Hit", "hull.9"],
      ["impact", "Disabled", "raider.14.2"],
      ["report", "Disabled", "hull.9"],
    ]);
    expect(tacsim.lastSpaceCombatPulse).toMatchObject({ kind: "impact", isKill: true, beam: false });
    // Point defense modes and the server's own lines of the rows count for nothing (B-117).
    tacsim.observeSys("PDC auto-intercept enabled.");
    tacsim.observeSys(`[COMBAT] ${rows[2]!.text}`);
    expect(tacsim.spaceCombatTally?.summary).toBe(SUMMARY);
    // Another ship numbers her rows for herself.
    tacsim.observeSpaceCockpit(withOrders(frame([combatRow(5)], "Lark")));
    tacsim.observeSpaceCockpit(withOrders(frame(rows.slice(3))));
    expect(tacsim.spaceCombatTally?.hits).toBe(4);
  });

  it("make no flash when they come with the first frame, as after a reload", () => {
    const { tacsim } = helmApp();
    tacsim.observeSpaceCockpit(withOrders(frame(rows)));
    expect(tacsim.spaceCombatTally?.summary).toBe(SUMMARY);
    expect(tacsim.lastSpaceCombatPulse).toBeNull();
    tacsim.observeSpaceCockpit(withOrders(frame([...rows, combatRow(21)])));
    expect(tacsim.lastSpaceCombatPulse).toMatchObject({ kind: "impact", isKill: false, beam: true });
  });

  it("are read from the server's own frame", () => {
    const sample = JSON.parse(readFileSync(resolve(__dirname, "../fixtures/space/space_cockpit.json"), "utf-8")) as {
      combat: { text: string }[];
    };
    const { tacsim } = helmApp();
    tacsim.observeSpaceCockpit(sample);
    expect(tacsim.spaceCombatEvents.map((ev) => ev.summary)).toEqual(sample.combat.map((row) => row.text));
    expect(tacsim.spaceCombatTally?.summary).toBe("2 Taken");
  });
});

describe("CL.8: the bridge", () => {
  it("comes from the server's own frames, and nothing of an older one stays", () => {
    const sample = (name: string) =>
      JSON.parse(readFileSync(resolve(__dirname, "../fixtures/space", name), "utf-8")) as Record<string, unknown>;
    const { tacsim } = helmApp();
    const bridge = (): unknown[] => [
      tacsim.spaceFlightMode,
      tacsim.spaceBridgeSeat,
      tacsim.spaceSeatAssigned,
      tacsim.spaceGuidanceMode,
      tacsim.spaceAutopilotDest,
      tacsim.spaceTowTarget,
      tacsim.spaceTowContact,
      tacsim.spaceClampedDerelict,
    ];
    const fight = sample("space_cockpit.json");
    const hulk = { hull_id: "#42", name: "Drifter", contact_id: "picket.14.1" };
    tacsim.observeSpaceCockpit(withOrders({ ...fight, tow: hulk, clamp: hulk }));
    expect(bridge()).toEqual(["bubble", "tactical", true, "manual", null, "#42", "picket.14.1", "picket.14.1"]);
    // The gunner of the sample has a lock and no helm, and the frame gives the reason.
    for (const order of ["intercept", "match"]) {
      expect(tacsim.spaceOrder(`+helm/guidance ${order}`)).toEqual({
        offered: true,
        disabled: true,
        reason: "Your bridge station (tactical) does not control the movement channel.",
      });
    }
    tacsim.observeSpaceCockpit(sample("space_cluster_cockpit.json"));
    expect(bridge()).toEqual(["cluster", "command", false, null, null, null, null, null]);
    tacsim.observeSpaceCockpit(withOrders({
      ...fight,
      mode: "free_flight",
      bridge: { seat: "helm", assigned: true, guidance: "intercept", autopilot: "Ceres Halo (ceres_halo)" },
    }));
    expect(bridge()).toEqual(["free_flight", "helm", true, "intercept", "Ceres Halo (ceres_halo)", null, null, null]);
    tacsim.observeSpaceCockpit(withOrders({ active: false }));
    expect(bridge()).toEqual([null, null, false, null, null, null, null, null]);
    expect(tacsim.spaceOrder("+helm/guidance match").disabled).toBe(true);
  });

  const contact = (id: string, kind: string, relation: string, x_km: number) => ({ id, label: id, kind, relation, x_km, y_km: 0, z_km: 0 });
  /** The gunner of the server's own frame: the guns and the sensors are on, and the helm is not. */
  async function gunner() {
    const frame = JSON.parse(readFileSync(resolve(__dirname, "../fixtures/space/space_cockpit.json"), "utf-8")) as Record<string, unknown>;
    const app = helmApp();
    app.tacsim.ambient = { ...app.tacsim.ambient, docked: false };
    app.picture.observeSpaceHolotank({
      range_km: 100,
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0, ax_mps2: 9 },
        contact("picket.14.1", "ship", "hostile", 20),
        contact("raider.14.2", "ship", "hostile", 10),
        contact("A", "rock", "neutral", 2),
      ],
    });
    const flying = { ...frame, speed_mps: 120, thrust_permille: 500, heat_permille: 900 };
    app.tacsim.observeSpaceCockpit(flying);
    const onCmd = vi.fn();
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();
    if (!screen.queryByRole("button", { name: "cycle next orbital target" })) {
      await fireEvent.click(screen.getByRole("button", { name: /Tactical/i }));
    }
    return { app, onCmd, deck, flying };
  }
  const NO_HELM = "Your bridge station (tactical) does not control the movement channel.";

  it("draws each control from the row of its order, with the server's reason", async () => {
    const { app, onCmd, deck, flying } = await gunner();
    const button = (name: string) => screen.queryAllByRole("button", { name })[0] as HTMLButtonElement | undefined;
    const drawn = (name: string) => {
      const one = button(name);
      return one ? (one.disabled ? one.title : "on") : "none";
    };
    expect({
      heading: drawn("Yaw +15°"),
      roll: drawn("Level 0°"),
      thrust: drawn("50%"),
      cut: drawn("cut burn thrust to zero"),
      burn: drawn("Evade Port"),
      align: drawn("Align Pro"),
      intercept: drawn("Intercept"),
      coolant: drawn("emergency coolant blowdown"),
      repair: drawn("repair main drive critical damage"),
      beam: drawn("Fire Beam"),
      torpedo: drawn("Launch Torpedo"),
      scan: drawn("Scan"),
      posture: drawn("ship emcon posture"),
      lock: drawn("cycle next orbital target"),
      decoy: drawn("deploy ecm decoy canister"),
      // No picket hails, no session is open, and she is not in free flight.
      submit: drawn("Customs Submit"),
      dock: drawn("Dock Lock"),
      decouple: drawn("Decouple"),
      autopilot: drawn("Autopilot"),
      prograde: drawn("Prograde"),
    }).toEqual({
      heading: NO_HELM,
      roll: NO_HELM,
      thrust: NO_HELM,
      cut: NO_HELM,
      burn: NO_HELM,
      align: NO_HELM,
      intercept: NO_HELM,
      coolant: "Your bridge station (tactical) does not control the damage_control or movement channel.",
      repair: "Your bridge station (tactical) does not control the damage_control channel.",
      beam: "on",
      torpedo: "No torpedo left her tubes: she carries none.",
      scan: "on",
      posture: "on",
      lock: "on",
      decoy: "on",
      submit: "none",
      dock: "none",
      decouple: "none",
      autopilot: "none",
      prograde: "none",
    });
    button("Fire Beam")!.click();
    expect(onCmd.mock.calls).toEqual([["+tac/beam picket.14.1"]]);

    // A decoy is up: the button keeps its place and the server's line stands on it.
    const up = "A decoy is already up for another 9 s. Launch the next one when it is gone.";
    app.tacsim.observeSpaceCockpit(withOrders({ ...flying, active_decoy_ms: 9_000 }, { "+tac/decoy": up }));
    await tick();
    expect(drawn("deploy ecm decoy canister")).toBe(up);
    deck.unmount();
  });

  it("says why when a key's order is off, and sends nothing", async () => {
    const { app, onCmd, deck } = await gunner();
    const press = async (key: string) => {
      onCmd.mockClear();
      app.toasts = [];
      await fireEvent.keyDown(document.body, { key });
      return [onCmd.mock.calls.flat(), app.toasts.map((toast) => toast.text)];
    };
    expect(await press(" ")).toEqual([["+tac/beam picket.14.1"], []]);
    expect(await press("Tab")).toEqual([["+tac/lock raider.14.2"], []]);
    expect(await press("x")).toEqual([[], [NO_HELM]]);
    expect(await press("o")).toEqual([[], [NO_HELM]]);
    expect(await press("t")).toEqual([[], ["No torpedo left her tubes: she carries none."]]);
    expect(await press("u")).toEqual([[], ["There is no such order to give now."]]);
    deck.unmount();
  });

  it("lists in the palette only the orders that are on", async () => {
    const { app, deck } = await gunner();
    const palette = (): string[] => {
      const found = ["+helm/", "+tac/"].flatMap((family) => {
        app.paletteQuery(`/${family}`);
        return app.paletteEntries.map((entry) => entry.insert).filter((line) => line.startsWith(family));
      });
      return [...new Set(found.map((line) => line.split(" ")[0]!))].sort();
    };
    expect(palette()).toEqual(["+helm/emcon", "+helm/station", "+tac/beam", "+tac/hail", "+tac/lock", "+tac/pdc", "+tac/scan"]);
    app.tacsim.observeSpaceCockpit(noOrders({ mode: "adrift", bridge: null }, "Adrift."));
    expect(palette()).toEqual([]);
    deck.unmount();
  });

  it("keeps the small map to the orders of the station", async () => {
    const { app, onCmd, deck } = await gunner();
    app.tacsim.standFromBridgeHelm();
    onCmd.mockClear();
    await tick();
    const ship = screen.getByLabelText("Lock raider.14.2");
    const rock = screen.getByLabelText("Approach A");
    await fireEvent.click(rock);
    await fireEvent.keyDown(rock, { key: "Enter" });
    expect(onCmd).not.toHaveBeenCalled();
    expect(rock.getAttribute("aria-disabled")).toBe("true");
    await fireEvent.click(ship);
    expect(onCmd.mock.calls).toEqual([["+tac/lock raider.14.2"]]);
    deck.unmount();
  });
});

describe("B-116: the customs banner", () => {
  const hail =
    '[RADIO +0.020s light-lag (6000 m)] Republic Customs Corvette: "Heave-to under 10 m/s (|dv| < 10.0 m/s) and run +helm/submit for Freeport Registry manifest & claim inspection."';
  const banner = (): HTMLElement | null => screen.queryByLabelText("customs picket hail alert");
  const buttons = (name: RegExp): HTMLButtonElement[] => screen.queryAllByRole("button", { name }) as HTMLButtonElement[];
  const frame = (picket?: { hailed: boolean; pending: string | null }) => ({
    seated: true,
    hull_pct: 90,
    delta_v_mps: 500,
    emcon: "combat",
    fire: { mounts: [{ id: "laser_1", family: "laser", state: "ready", mode: "offense" }] },
    ...(picket ? { picket } : {}),
  });

  it("follows the cockpit feed, with no line heard, and locks the orders while one is pending", async () => {
    const app = helmApp();
    app.tacsim.observeSpaceCockpit(withOrders(frame({ hailed: true, pending: null })));
    const deck = render(TacsimSceneDeck, { props: { app, onCmd: vi.fn() } });
    await tick();
    expect(banner()?.textContent).toContain("Heave to under 10 m/s");
    expect(buttons(/^(Submit Inspection|Customs Submit|Run Picket)$/).map((b) => b.disabled)).toEqual([
      false,
      false,
      false,
      false,
    ]);

    const recording = "Customs is still recording your last order.";
    const shut = { "+helm/submit": recording, "+helm/run": recording };
    app.tacsim.observeSpaceCockpit(withOrders(frame({ hailed: true, pending: "submit" }), shut));
    await tick();
    expect(banner()?.textContent).toContain("Inspection ordered");
    expect(buttons(/^(Submit Inspection|Customs Submit|Run Picket)$/).every((b) => b.disabled)).toBe(true);
    app.tacsim.observeSpaceCockpit(withOrders(frame({ hailed: true, pending: "run" }), shut));
    await tick();
    expect(banner()?.textContent).toContain("Run ordered");

    const gone = { "+helm/submit": null, "+helm/run": null };
    app.tacsim.observeSpaceCockpit(withOrders(frame({ hailed: false, pending: null }), gone));
    await tick();
    expect(banner()).toBeNull();
    expect(buttons(/^(Customs Submit|Run Picket)$/)).toEqual([]);
    deck.unmount();
  });

  it("takes neither its banner nor its log from a line that anybody could say", async () => {
    const app = helmApp();
    app.tacsim.observeSpaceCockpit(withOrders(frame({ hailed: false, pending: null })));
    const deck = render(TacsimSceneDeck, { props: { app, onCmd: vi.fn() } });
    app.tacsim.observeNarrative({ kind: "emit", actor: null, text: hail });
    app.tacsim.observeSys(hail);
    await tick();
    expect(banner()).toBeNull();
    expect(app.tacsim.spaceCombatEvents).toEqual([]);
    app.tacsim.observeSpaceCockpit(withOrders(frame({ hailed: true, pending: null })));
    expect(app.tacsim.spaceCombatEvents.map((ev) => [ev.tag, ev.tone, ev.summary])).toEqual([
      ["Picket", "warn", "Customs hails: heave to under 10 m/s and submit for inspection."],
    ]);
    deck.unmount();
  });
});

describe("B-215 and B-220: the engineering strip", () => {
  const frame = (over: Record<string, unknown>) => ({
    seated: true,
    hull_pct: 90,
    heat_permille: 900,
    thrust_permille: 0,
    propellant_kg: 4000,
    delta_v_mps: 500,
    emcon: "STD",
    decoys_remaining: 4,
    active_decoy_ms: 0,
    crits: [],
    ...over,
  });
  const button = (name: string): HTMLButtonElement | null => screen.queryByRole("button", { name }) as HTMLButtonElement | null;

  it("offers no coolant, decoy or repair outside a bubble, and still shows the damage", async () => {
    const app = helmApp();
    const none = { "+helm/coolant": null, "+tac/decoy": null, "+helm/repair": null };
    app.tacsim.observeSpaceCockpit(
      withOrders(frame({ bubble_active: false, crits: [], damaged_subsystems: ["drive", "sensor"], patches: [] }), none),
    );
    const deck = render(TacsimSceneDeck, { props: { app, onCmd: vi.fn() } });
    await tick();
    expect(screen.getByLabelText("main drive damage").textContent).toContain("damaged");
    await fireEvent.click(screen.getByRole("button", { name: /Tactical/i }));
    await tick();
    expect(button("emergency coolant blowdown")).toBeNull();
    expect(button("deploy ecm decoy canister")).toBeNull();
    expect(button("Vent Coolant")).toBeNull();
    expect(screen.queryAllByRole("button", { name: /repair/i })).toEqual([]);
    expect(screen.getByLabelText("main drive damage").textContent).toContain("damaged");
    expect(screen.getByLabelText("sensors damage").textContent).toContain("damaged");
    deck.unmount();
  });

  it("shows old damage without arming the bridge keys", async () => {
    const app = helmApp();
    const onCmd = vi.fn();
    app.tacsim.observeSpaceCockpit(withOrders(frame({ bubble_active: false, damaged_subsystems: ["sensor"], patches: [] })));
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    const press = async (): Promise<void> => {
      for (const key of ["u", "k", "p", "r"]) await fireEvent.keyDown(window, { key });
    };
    await tick();
    expect(screen.getByLabelText("sensors damage").textContent).toContain("damaged");
    await press();
    app.tacsim.orbitalCruiseView = true;
    await tick();
    await press();
    expect(onCmd).not.toHaveBeenCalled();

    app.tacsim.orbitalCruiseView = false;
    await tick();
    const tactical = screen.getByRole("button", { name: /Tactical/i });
    await fireEvent.click(tactical);
    expect(screen.getAllByLabelText("sensors damage")).toHaveLength(1);
    await fireEvent.keyDown(window, { key: "k" });
    expect(onCmd.mock.calls).toEqual([["+helm/emcon combat"]]);
    await fireEvent.click(tactical);
    await press();
    expect(onCmd).toHaveBeenCalledTimes(1);
    deck.unmount();
  });

  it("says why the volley key does nothing while no mount is ready (CL.8e)", async () => {
    const app = helmApp();
    const onCmd = vi.fn();
    const toast = vi.spyOn(app, "toast");
    const cycling = "No laser fired: cycling, ready in 4 s.";
    const fire = { lock_id: "raider", mounts: [{ id: "laser_1", family: "laser", state: "cycling", ready_in_ms: 4000, mode: "offense" }] };
    const cockpit = withOrders(frame({ bubble_active: true, fire }), { "+tac/beam": cycling });
    app.picture.observeSpaceCockpit(cockpit);
    app.tacsim.observeSpaceCockpit(cockpit);
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();
    await fireEvent.keyDown(window, { key: "g" });
    expect(toast.mock.calls).toEqual([[cycling]]);
    expect(onCmd).not.toHaveBeenCalled();
    deck.unmount();
  });

  it("repairs from crits in a bubble, never twice, and shows the time", async () => {
    const app = helmApp();
    const onCmd = vi.fn();
    app.tacsim.observeSpaceCockpit(withOrders(
      frame({
        bubble_active: true,
        crits: ["radiator", "pdc"],
        damaged_subsystems: ["radiator", "drive", "pdc"],
        patches: [
          { subsystem: "radiator", remaining_ms: 12_300 },
          { subsystem: "drive", remaining_ms: 0 },
        ],
        fire: { mounts: [{ id: "laser_1", family: "laser", state: "ready", mode: "offense" }] },
      }),
    ));
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();
    expect(button("emergency coolant blowdown")!.disabled).toBe(false);
    expect(button("deploy ecm decoy canister")!.disabled).toBe(false);
    expect(button("repair radiator critical damage")).toBeNull();
    expect(screen.getByLabelText("radiator damage").textContent).toMatch(/patching 13s/);
    expect(screen.getByLabelText("main drive damage").textContent).toMatch(/patched/);
    await fireEvent.click(button("repair point defense critical damage")!);
    expect(onCmd).toHaveBeenCalledWith("+helm/repair pdc");
    deck.unmount();
  });

  it("shows mining bloom from its own field, with no alert and no coolant", async () => {
    const cluster = JSON.parse(
      readFileSync(resolve(__dirname, "../fixtures/space/space_cluster_cockpit.json"), "utf-8"),
    ) as Record<string, unknown>;
    const app = helmApp();
    app.tacsim.observeSpaceCockpit({ ...cluster, mining: { ...(cluster["mining"] as object), bloom_permille: 900 } });
    const deck = render(TacsimSceneDeck, { props: { app, onCmd: vi.fn() } });
    await tick();
    expect(document.body.textContent).toContain("Mining Bloom: 90%");
    expect(document.body.textContent).not.toContain("Thermal Overload");
    expect(button("Vent Coolant")).toBeNull();
    deck.unmount();
  });
});

describe("B-313: the corner map", () => {
  it("turns to the orbital radar in a combat bubble by itself, and drops a choice made before it", async () => {
    const app = helmApp();
    const flight = (bubble_active: boolean) => ({ seated: true, hull_pct: 90, delta_v_mps: 500, emcon: "STD", bubble_active });
    const radar = (): HTMLElement | null => screen.queryByLabelText("orbital tactical radar");
    app.tacsim.standFromBridgeHelm();
    app.picture.spaceHolotankData = {
      range_km: 100,
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        { id: "raider", kind: "ship", relation: "hostile", x_km: 20, y_km: 0, z_km: 0 },
      ],
    };
    app.tacsim.observeSpaceCockpit(flight(false));
    const deck = render(TacsimSceneDeck, { props: { app, onCmd: vi.fn() } });
    await tick();
    expect(radar()).toBeNull();

    app.tacsim.observeSpaceCockpit(flight(true));
    await tick();
    expect(radar()).toBeTruthy();
    await fireEvent.click(screen.getByLabelText("Toggle orbital radar and deckplan"));
    expect(radar()).toBeNull();

    app.tacsim.observeSpaceCockpit(flight(false));
    await tick();
    app.tacsim.observeSpaceCockpit(flight(true));
    await tick();
    expect(radar()).toBeTruthy();
    deck.unmount();
  });
});

describe("B-137: the posture key", () => {
  it("cycles from the posture of the feed, out of a bubble too", () => {
    const app = helmApp();
    for (const [held, next] of [
      ["STD", "combat"],
      ["COMBAT", "ghost"],
      ["GHOST", "passive"],
      ["PASSIVE", "standard"],
    ]) {
      app.tacsim.observeSpaceCockpit(withOrders({ seated: true, hull_pct: 90, delta_v_mps: 500, bubble_active: false, emcon: held }));
      expect(resolveSpaceBridgeHotkey("k", app.tacsim.spaceFire)).toEqual([`+helm/emcon ${next}`]);
    }
  });
});
