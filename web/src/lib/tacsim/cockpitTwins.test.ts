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
  order: string;
}

function flyRow(app: GameApp, row: ManeuverRow): void {
  const [vx_kms, vy_kms, vz_kms] = row.velocity_kms ?? [0, 0, 0];
  const own = { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0, vx_kms, vy_kms, vz_kms };
  const raider = { id: "raider", kind: "ship", relation: "hostile", x_km: 20, y_km: 0, z_km: 0 };
  app.tacsim.spaceDecoupled = row.free_flight === true;
  app.picture.spaceHolotankData = { range_km: 100, contacts: row.free_flight ? [own] : [own, raider] };
  app.tacsim.observeSpaceCockpit({
    seated: true,
    hull_pct: 90,
    delta_v_mps: 500,
    emcon: "combat",
    yaw_deg: row.yaw_deg,
    pitch_deg: row.pitch_deg,
    ...(row.free_flight ? {} : { fire: { lock_id: null, lock: null, mounts: [] } }),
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

interface PicketRow {
  banner: "up" | "down" | "keep" | "none";
  line: string;
}

describe("B-116: the customs banner", () => {
  const rows = readTable<PicketRow>("picket_lines.json");
  const hail = rows.find((r) => r.line.startsWith("[RADIO") && r.banner === "up")!.line;
  const granted = rows.find((r) => r.line.endsWith("customs clearance granted."))!.line;

  it("follows the lines of the table that Unity reads, as a reply and as narration", () => {
    const hear = {
      reply: (app: GameApp, line: string) => app.tacsim.observeSys(line),
      narration: (app: GameApp, line: string) =>
        app.tacsim.observeNarrative({ kind: "emit", actor: null, text: line }),
    };
    for (const [way, say] of Object.entries(hear)) {
      for (const row of rows) {
        for (const before of [hail, granted]) {
          const app = helmApp();
          say(app, before);
          const logged = app.tacsim.spaceCombatEvents.length;
          say(app, row.line);
          const up = app.tacsim.spacePicketAlert !== null;
          const expected = row.banner === "up" || (row.banner !== "down" && before === hail);
          expect(up, `${way}: ${row.line}`).toBe(expected);
          if (row.banner === "none") expect(app.tacsim.spaceCombatEvents.length).toBe(logged);
          if (row.line.startsWith("[SPACE] Drive")) expect(app.tacsim.spaceCombatEvents.at(-1)?.tag).toBe("Contact");
        }
      }
    }
  });

  it("is on the bridge from the hail to the clearance, and one line heard twice is one row", async () => {
    const app = helmApp();
    app.tacsim.observeSpaceCockpit({
      seated: true,
      hull_pct: 90,
      delta_v_mps: 500,
      emcon: "combat",
      fire: { mounts: [{ id: "laser_1", family: "laser", state: "ready", mode: "offense" }] },
    });
    const deck = render(TacsimSceneDeck, { props: { app, onCmd: vi.fn() } });
    const banner = (): HTMLElement | null => screen.queryByLabelText("customs picket hail alert");
    app.tacsim.observeNarrative({ kind: "emit", actor: null, text: rows[0]!.line });
    await tick();
    expect(banner()).toBeNull();
    app.tacsim.observeNarrative({ kind: "emit", actor: null, text: hail });
    await tick();
    expect(banner()?.textContent).toContain('Republic Customs Corvette: "Heave-to under 10 m/s');
    app.tacsim.observeNarrative({ kind: "emit", actor: null, text: granted });
    app.tacsim.observeSys(granted);
    await tick();
    expect(banner()).toBeNull();
    expect(app.tacsim.spaceCombatEvents.length).toBe(3);
    deck.unmount();
  });

  it("stays up through a fight longer than the event list", () => {
    const app = helmApp();
    app.tacsim.observeNarrative({ kind: "emit", actor: null, text: hail });
    for (let shot = 0; shot < 25; shot += 1) {
      app.tacsim.observeSys("Laser battery fired on `raider`.");
    }
    expect(app.tacsim.spaceCombatEvents.some((ev) => ev.kind === "picket")).toBe(false);
    expect(app.tacsim.spacePicketAlert).not.toBeNull();
  });

  it("is not raised by what a player says", () => {
    const app = helmApp();
    const actor = { id: "#9", name: "Kestrel" };
    app.tacsim.observeNarrative({ kind: "spoof", actor, text: hail });
    app.tacsim.observeNarrative({ kind: "emit", actor, text: hail });
    expect(app.tacsim.spaceCombatEvents).toEqual([]);
  });
});
