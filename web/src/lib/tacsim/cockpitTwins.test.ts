// @vitest-environment jsdom
//
// Tables that the web client and the Unity client read alike, so that the same button in the same
// state sends the same order from both. The Unity side is `TacSimArenaAndSpaceCockpitFixTests.cs`.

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
  app.tacsim.observeSpaceCockpit({
    seated: true,
    hull_pct: 90,
    delta_v_mps: 500,
    emcon: "combat",
    yaw_deg: row.yaw_deg,
    pitch_deg: row.pitch_deg,
    bridge: { seat: "helm", assigned: true, guidance: row.guidance ?? "manual", autopilot: null },
    ...(row.free_flight ? { mode: "free_flight" } : { mode: "bubble", fire: { lock_id: null, lock: null, mounts: [] } }),
  });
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
    tacsim.observeSpaceCockpit(frame([]));
    tacsim.observeSpaceCockpit(frame(rows.slice(0, 6)));
    // The next frame is lost, and the one after it still has the rows between, and some old ones.
    tacsim.observeSpaceCockpit(frame(rows.slice(3)));
    tacsim.observeSpaceCockpit(frame(rows.slice(3)));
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
    tacsim.observeSpaceCockpit(frame([combatRow(5)], "Lark"));
    tacsim.observeSpaceCockpit(frame(rows.slice(3)));
    expect(tacsim.spaceCombatTally?.hits).toBe(4);
  });

  it("make no flash when they come with the first frame, as after a reload", () => {
    const { tacsim } = helmApp();
    tacsim.observeSpaceCockpit(frame(rows));
    expect(tacsim.spaceCombatTally?.summary).toBe(SUMMARY);
    expect(tacsim.lastSpaceCombatPulse).toBeNull();
    tacsim.observeSpaceCockpit(frame([...rows, combatRow(21)]));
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
    tacsim.observeSpaceCockpit({ ...fight, tow: hulk, clamp: hulk });
    expect(bridge()).toEqual(["bubble", "tactical", true, "manual", null, "#42", "picket.14.1", "picket.14.1"]);
    // The gunner of the sample has a lock and no helm, and the frame gives the reason.
    const { intercept, match } = tacsim.spaceGuidanceGates;
    expect(intercept).toEqual(match);
    expect(intercept.can).toBe(false);
    expect(intercept.why).toContain("does not control the movement channel");
    tacsim.observeSpaceCockpit(sample("space_cluster_cockpit.json"));
    expect(bridge()).toEqual(["cluster", "command", false, null, null, null, null, null]);
    tacsim.observeSpaceCockpit({
      ...fight,
      mode: "free_flight",
      bridge: { seat: "helm", assigned: true, guidance: "intercept", autopilot: "Ceres Halo (ceres_halo)" },
    });
    expect(bridge()).toEqual(["free_flight", "helm", true, "intercept", "Ceres Halo (ceres_halo)", null, null, null]);
    tacsim.observeSpaceCockpit({ active: false });
    expect(bridge()).toEqual([null, null, false, null, null, null, null, null]);
    expect(tacsim.spaceGuidanceGates.match).toEqual({ can: false, why: null });
  });

  // The server refuses each of these orders at a station without the channel (`NO_BRIDGE_STATION`).
  it("gives the palette, the keys and the contacts only the orders of the station", async () => {
    const app = helmApp();
    app.tacsim.ambient = { ...app.tacsim.ambient, docked: false };
    const contact = (id: string, kind: string, relation: string, x_km: number) => ({ id, label: id, kind, relation, x_km, y_km: 0, z_km: 0 });
    app.picture.spaceHolotankData = {
      range_km: 100,
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0, ax_mps2: 9 },
        contact("raider.14.1", "ship", "hostile", 20),
        contact("raider.14.2", "ship", "hostile", 10),
        contact("picket.14.1", "derelict", "neutral", 1),
        contact("A", "rock", "neutral", 2),
      ],
    };
    const hulk = { hull_id: "#42", name: "Drifter", contact_id: "picket.14.1" };
    const sit = (seat: string | null) =>
      app.tacsim.observeSpaceCockpit({
        mode: "bubble",
        bridge: seat && { seat, assigned: true, guidance: null, autopilot: null },
        hull_pct: 90,
        delta_v_mps: 500,
        speed_mps: 120,
        prograde_bearing_deg: 90,
        prograde_pitch_deg: 0,
        thrust_permille: 500,
        emcon: "combat",
        pdc_mode: "AUTO",
        tow: hulk,
        clamp: hulk,
        fire: {
          lock_id: "raider.14.1",
          lock: { id: "raider.14.1", label: "Raider", range_m: 20_000, facet: "front" },
          mounts: [{ id: "laser", family: "laser", mode: "offense", state: "ready", ready_in_ms: 0 }],
        },
      });
    const verbs = (lines: string[]) => [...new Set(lines.map((line) => line.split(" ")[0]!))].sort();
    const palette = () =>
      verbs(
        ["+helm/", "+tac/"].flatMap((family) => {
          app.paletteQuery(`/${family}`);
          return app.paletteEntries.map((e) => e.insert).filter((line) => line.startsWith(family));
        }),
      );
    const keys = () =>
      verbs(
        [" ", "r", "p", "k", "x", "u", "b", "o", "y", "g"].flatMap(
          (key) =>
            resolveSpaceBridgeHotkey(key, app.tacsim.spaceFire, 1, null, false, false, null, app.tacsim.spaceBridgeSeat)
              ?.commands ?? [],
        ),
      );
    const move = ["+helm/approach", "+helm/decouple", "+helm/heading", "+helm/thrust"];
    const orders = {
      none: { palette: ["+helm/station"], keys: [] },
      helm: { palette: [...move, "+helm/station", "+helm/tow"].sort(), keys: move },
      ew: {
        palette: ["+helm/emcon", "+helm/station", "+tac/lock", "+tac/scan"],
        keys: ["+helm/emcon", "+tac/scan"],
      },
      tactical: {
        palette: ["+helm/emcon", "+helm/station", "+tac/beam", "+tac/lock", "+tac/pdc", "+tac/railgun", "+tac/scan", "+tac/torp"],
        keys: ["+helm/emcon", "+tac/beam", "+tac/pdc", "+tac/scan"],
      },
    };
    sit("command");
    const deck = render(TacsimSceneDeck, { props: { app, onCmd: vi.fn() } });
    await tick();
    if (!screen.queryByRole("button", { name: /^Yaw \+15°/ })) {
      await fireEvent.click(screen.getByRole("button", { name: /Tactical/i }));
      await tick();
    }
    const live = (name: RegExp) => !(screen.getByRole("button", { name }) as HTMLButtonElement).disabled;
    for (const [seat, want] of Object.entries(orders)) {
      sit(seat === "none" ? null : seat);
      await tick();
      expect({ palette: palette(), keys: keys() }, seat).toEqual(want);
      const [moves, senses] = [seat === "helm", seat === "ew" || seat === "tactical"];
      expect([live(/^cut burn thrust to zero/), live(/^Yaw \+15°/), live(/^A\b/)], seat).toEqual([moves, moves, moves]);
      expect([live(/^Lock Hostile/), live(/^picket\.14\.1/)], seat).toEqual([senses, senses]);
    }
    deck.unmount();
  });

  it("sends the order of a button, or of the Tab key, only from a station that controls it", async () => {
    const app = helmApp();
    app.tacsim.ambient = { ...app.tacsim.ambient, docked: false };
    const contact = (id: string, kind: string, relation: string, x_km: number) => ({ id, label: id, kind, relation, x_km, y_km: 0, z_km: 0 });
    app.picture.spaceHolotankData = {
      range_km: 100,
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        contact("raider.14.1", "ship", "hostile", 20),
        contact("raider.14.2", "ship", "hostile", 10),
        contact("A", "rock", "neutral", 2),
      ],
    };
    app.tacsim.spaceCombatEvents = [{ seq: 1, kind: "beam", tone: "info", tag: "Beam", summary: "a hit", targetId: "raider.14.2" }];
    const sit = (seat: string, burning: boolean) =>
      app.tacsim.observeSpaceCockpit({
        mode: "bubble",
        bubble_active: true,
        bridge: seat === "none" ? null : { seat, assigned: true, guidance: null, autopilot: null },
        hull_pct: 90,
        delta_v_mps: 500,
        propellant_kg: 1_000,
        speed_mps: 120,
        yaw_deg: 135,
        pitch_deg: 0,
        prograde_bearing_deg: 90,
        prograde_pitch_deg: 0,
        thrust_permille: burning ? 500 : 0,
        heat_permille: 900,
        crits: ["drive"],
        emcon: "passive",
        pdc_mode: "AUTO",
        fire: {
          lock_id: "raider.14.1",
          lock: { id: "raider.14.1", label: "Raider", range_m: 20_000, facet: "front" },
          mounts: [{ id: "laser", family: "laser", mode: burning ? "offense" : "defense", state: burning ? "too_hot" : "ready", ready_in_ms: 0 }],
        },
      });
    const onCmd = vi.fn();
    sit("command", false);
    const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
    await tick();
    if (!screen.queryByRole("button", { name: "cycle next orbital target" })) {
      await fireEvent.click(screen.getByRole("button", { name: /Tactical/i }));
    }
    const [move, sense] = [["command", "helm"], ["command", "tactical", "ew"]];
    const rows: [button: string, burning: boolean, order: string, seats: string[]][] = [
      ["slew nose to locked target", false, "+helm/heading", move],
      ["Align Pro", false, "+helm/heading", move],
      ["Flip Retro", false, "+helm/heading", move],
      ["ship emcon posture", false, "+helm/emcon", sense],
      ["Combat Sensors", false, "+helm/emcon", sense],
      ["Lock raider.14.2 from Beam event", false, "+tac/lock", sense],
      ["Repair Main Drive", false, "+helm/repair", ["command", "engineering"]],
      ["Vent Coolant", false, "+helm/coolant", ["command", "helm", "engineering"]],
      ["Switch Offense", false, "+tac/pdc", ["command", "tactical"]],
      ["Cut Thrust (0%)", true, "+helm/thrust", move],
      ["Cut Thrust", true, "+helm/thrust", move],
    ];
    const verbs = () => onCmd.mock.calls.map(([line]) => (line as string).split(" ")[0]);
    for (const seat of ["command", "helm", "tactical", "ew", "engineering", "flight_ops", "none"]) {
      for (const [button, burning, order, seats] of rows) {
        sit(seat, burning);
        await tick();
        onCmd.mockClear();
        for (const one of screen.getAllByRole("button", { name: button })) one.click();
        const want = seats.includes(seat) ? order : undefined;
        expect([...new Set(verbs())], `${seat}: ${button}`).toEqual(want ? [want] : []);
      }
      // The next contact is one that the station can act on: a rock for the helm, a ship for the sensors.
      const next = sense.includes(seat) ? [["+tac/lock raider.14.2"]] : seat === "helm" ? [["+helm/approach A"]] : [];
      onCmd.mockClear();
      screen.getByRole("button", { name: "cycle next orbital target" }).click();
      expect(onCmd.mock.calls, `${seat}: Next Target`).toEqual(next);
      onCmd.mockClear();
      await fireEvent.keyDown(document.body, { key: "Tab" });
      expect(onCmd.mock.calls, `${seat}: Tab`).toEqual(next);
    }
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
    app.tacsim.observeSpaceCockpit(frame({ hailed: true, pending: null }));
    const deck = render(TacsimSceneDeck, { props: { app, onCmd: vi.fn() } });
    await tick();
    expect(banner()?.textContent).toContain("Heave to under 10 m/s");
    expect(buttons(/^(Submit Inspection|Customs Submit|Run Picket)$/).map((b) => b.disabled)).toEqual([
      false,
      false,
      false,
      false,
    ]);

    app.tacsim.observeSpaceCockpit(frame({ hailed: true, pending: "submit" }));
    await tick();
    expect(banner()?.textContent).toContain("Inspection ordered");
    expect(buttons(/^(Submit Inspection|Customs Submit|Run Picket)$/).every((b) => b.disabled)).toBe(true);
    app.tacsim.observeSpaceCockpit(frame({ hailed: true, pending: "run" }));
    await tick();
    expect(banner()?.textContent).toContain("Run ordered");

    app.tacsim.observeSpaceCockpit(frame({ hailed: false, pending: null }));
    await tick();
    expect(banner()).toBeNull();
    expect(buttons(/^(Customs Submit|Run Picket)$/).map((b) => [b.disabled, b.title])).toEqual([
      [true, "No customs picket is hailing this ship"],
      [true, "No customs picket is hailing this ship"],
    ]);
    deck.unmount();
  });

  it("is not raised by a line, and a server without the field leaves the lower orders open", async () => {
    const app = helmApp();
    app.tacsim.observeSpaceCockpit(frame());
    const deck = render(TacsimSceneDeck, { props: { app, onCmd: vi.fn() } });
    app.tacsim.observeNarrative({ kind: "emit", actor: null, text: hail });
    await tick();
    expect(banner()).toBeNull();
    expect(buttons(/^(Customs Submit|Run Picket)$/).map((b) => b.disabled)).toEqual([false, false]);
    deck.unmount();
  });

  it("leaves the picket's lines in the log: heard twice is one row, and a player's words are none", () => {
    const app = helmApp();
    const actor = { id: "#9", name: "Kestrel" };
    app.tacsim.observeNarrative({ kind: "spoof", actor, text: hail });
    app.tacsim.observeNarrative({ kind: "emit", actor, text: hail });
    app.tacsim.observeSys('[RADIO +0.020s light-lag (6000 m)] Kestrel: "Republic Customs Corvette: heave to for the customs picket."');
    expect(app.tacsim.spaceCombatEvents).toEqual([]);
    app.tacsim.observeNarrative({ kind: "emit", actor: null, text: hail });
    app.tacsim.observeSys(hail);
    app.tacsim.observeSys("[PICKET] Republic Customs Corvette `customs_1` inspected `carrier_1` manifest (0 kg `strategic_ore`, licensed/compliant): customs clearance granted.");
    app.tacsim.observeSys("[SPACE] Interdiction contact cleared; local bubble closed and transit burn resumed.");
    expect(app.tacsim.spaceCombatEvents.map((ev) => [ev.tag, ev.tone, ev.targetId])).toEqual([
      ["Picket", "warn", null],
      ["Picket", "info", "customs_1"],
      ["Contact", "info", null],
    ]);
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
    app.tacsim.observeSpaceCockpit(frame({ bubble_active: false, crits: ["drive"], damaged_subsystems: ["drive", "sensor"], patches: [] }));
    const deck = render(TacsimSceneDeck, { props: { app, onCmd: vi.fn() } });
    await tick();
    expect(screen.getByLabelText("main drive damage").textContent).toContain("damaged");
    await fireEvent.click(screen.getByRole("button", { name: /Tactical/i }));
    await tick();
    expect(button("emergency coolant blowdown")!.disabled).toBe(true);
    expect(button("emergency coolant blowdown")!.title).toBe("Works only in a combat bubble");
    expect(button("deploy ecm decoy canister")!.disabled).toBe(true);
    expect(button("Vent Coolant")).toBeNull();
    expect(screen.queryAllByRole("button", { name: /repair/i })).toEqual([]);
    expect(screen.getByLabelText("main drive damage").textContent).toContain("damaged");
    expect(screen.getByLabelText("sensors damage").textContent).toContain("damaged");
    deck.unmount();
  });

  it("shows old damage without arming the bridge keys", async () => {
    const app = helmApp();
    const onCmd = vi.fn();
    app.tacsim.observeSpaceCockpit(frame({ bubble_active: false, damaged_subsystems: ["sensor"], patches: [] }));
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

  it("repairs from crits in a bubble, never twice, and shows the time", async () => {
    const app = helmApp();
    const onCmd = vi.fn();
    app.tacsim.observeSpaceCockpit(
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
    );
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
      app.tacsim.observeSpaceCockpit({ seated: true, hull_pct: 90, delta_v_mps: 500, bubble_active: false, emcon: held });
      expect(resolveSpaceBridgeHotkey("k", app.tacsim.spaceFire)?.commands).toEqual([`+helm/emcon ${next}`]);
    }
  });
});
