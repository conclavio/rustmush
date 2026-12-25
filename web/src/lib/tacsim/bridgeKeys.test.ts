// @vitest-environment jsdom
//
// The keys of the bridge, by the table that the terminal (`tui/bridge_keys_tests.rs`) and Unity
// (`TacSimBridgeKeyTests.cs`) read too.

import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { fireEvent, render } from "@testing-library/svelte";
import { tick } from "svelte";
import { describe, expect, it, vi } from "vitest";

import TacsimSceneDeck from "../../components/TacsimSceneDeck.svelte";
import { withOrders } from "../fixtures/bridgeOrders";
import { GameApp } from "../game.svelte";
import { navIntent } from "../keys";
import { dockOrderToFrameInput, nextHolotankZoom, spacePictureKey } from "../picture";
import type { RoomView } from "../proto";
import type { WebSocketLike } from "../ws";

interface Row {
  keys: string[];
  does: string;
}
interface Table {
  frames: Record<string, { cockpit: Record<string, unknown>; holotank: unknown }>;
  orders: (Row & { cases: { frame: string; gives: string[]; says?: string }[] })[];
  view: (Row & { view: string })[];
  docking: (Row & { thrust: Record<string, number> })[];
  no_order: string[];
  no_thrust: string[];
}
const table = JSON.parse(readFileSync(resolve(__dirname, "../fixtures/space/bridge_keys.json"), "utf-8")) as Table;

/** The key of an event, by its name in the table. A letter is pressed without Shift. */
function named(name: string): string {
  if (name === "Space") return " ";
  if (["Left", "Right", "Up", "Down"].includes(name)) return `Arrow${name}`;
  return name.length === 1 ? name.toLowerCase() : name;
}

/** A letter without Shift and with it, any other key once. */
function presses(name: string): string[] {
  const key = named(name);
  return /^[a-z]$/.test(key) ? [key, key.toUpperCase()] : [key];
}

/** The lines that a press gives, and what the player is told. */
async function press(frame: string, name: string, key = named(name.replace("Shift+", ""))): Promise<{ gives: string[]; said: string[] }> {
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
    ambient: { kind: "tacsim.room.v1", scope: "ship", hull_id: "#77", hull_name: "Drift Kestrel", compartment: "bridge", docked: false },
  } as unknown as RoomView);
  app.tacsim.sitAtBridgeHelm();
  app.tacsim.orbitalCruiseView = false;
  const { cockpit, holotank } = table.frames[frame]!;
  const rows = withOrders(cockpit);
  app.picture.observeSpaceHolotank(holotank);
  app.picture.observeSpaceCockpit(rows);
  app.tacsim.observeSpaceCockpit(rows);
  const onCmd = vi.fn();
  const deck = render(TacsimSceneDeck, { props: { app, onCmd } });
  await tick();
  // The keys are live while the tactical strip is open, which a fight opens by itself.
  const strip = [...document.querySelectorAll("button")].find((node) => /Tactical/.test(node.textContent ?? ""));
  if (strip?.getAttribute("aria-expanded") === "false") await fireEvent.click(strip);
  onCmd.mockClear();
  await fireEvent.keyDown(document.body, { key, shiftKey: name.startsWith("Shift+") || /^[A-Z]$/.test(key) });
  deck.unmount();
  const lock = (cockpit["fire"] as { lock_id: string | null } | undefined)?.lock_id;
  const gives = onCmd.mock.calls.map(([line]) => (line as string).replace(new RegExp(`^(\\+tac/(?:beam|torp|railgun)) ${lock}`), "$1"));
  return { gives, said: app.toasts.map((toast) => toast.text) };
}

describe("the keys of the bridge are alike on all three clients", () => {
  const orders = table.orders.flatMap((row) =>
    row.keys.flatMap((key) => row.cases.map((it) => ({ key, does: row.does, ...it }))),
  );

  it.each(orders)("$key in $frame: $does", async ({ key, frame, gives, says }) => {
    for (const pressed of presses(key.replace("Shift+", ""))) {
      const seen = await press(frame, key, pressed);
      expect(seen.gives, pressed).toEqual(gives);
      if (says) expect(seen.said, pressed).toEqual([says]);
    }
  });

  it.each(table.no_order)("%s gives no order", async (key) => {
    for (const pressed of presses(key)) {
      expect((await press("fight", key, pressed)).gives, pressed).toEqual([]);
      for (const mode of ["holotank", "space_cockpit"] as const) expect(spacePictureKey(pressed, mode), pressed).toBeNull();
    }
  });

  it.each(table.view.flatMap((row) => row.keys.map((key) => ({ key, view: row.view }))))("$key: $view", ({ key, view }) => {
    const does = {
      next: { kind: "spaceView" },
      zoom_cycle: { kind: "zoomCycle" },
      zoom_in: { kind: "zoom", dir: 1 },
      zoom_out: { kind: "zoom", dir: -1 },
      turn_left: { kind: "holotankOrbit", deltaMdeg: -15_000 },
      turn_right: { kind: "holotankOrbit", deltaMdeg: 15_000 },
    }[view];
    for (const pressed of presses(key)) expect(spacePictureKey(pressed, "holotank"), pressed).toEqual(does);
  });

  it("goes round three zooms of the holotank", () => {
    expect([1_000, 1_500, 2_000, 500, 1_750].map(nextHolotankZoom)).toEqual([1_500, 2_000, 1_000, 1_500, 2_000]);
  });

  it.each(table.docking.flatMap((row) => row.keys.map((key) => ({ key, does: row.does, thrust: row.thrust }))))(
    "docking, $key: $does",
    ({ key, thrust }) => {
      const order = spacePictureKey(named(key), "docking");
      for (const pressed of presses(key)) expect(spacePictureKey(pressed, "docking"), pressed).toEqual(order);
      expect(order?.kind).toBe("dockOrder");
      if (thrust["abort"]) {
        expect(order).toEqual({ kind: "dockOrder", cmd: "+helm/dock abort" });
        return;
      }
      const input = dockOrderToFrameInput((order as { cmd: string }).cmd)!;
      const given = {
        trans_x: input.transX,
        trans_y: input.transY,
        closure: input.closurePulse,
        pitch: input.pitchTrim,
        yaw: input.yawTrim,
        roll: input.rollTrim,
        dampeners: Number(input.toggleDampeners ?? false),
      };
      expect(Object.fromEntries(Object.entries(given).filter(([, value]) => value !== 0))).toEqual(thrust);
    },
  );

  it.each(table.no_thrust)("docking, %s: nothing", (key) => {
    expect(spacePictureKey(named(key), "docking")).toBeNull();
  });

  it("leaves `+` to the command line on every camera", () => {
    for (const mode of ["holotank", "space_cockpit", "docking"] as const) expect(spacePictureKey("+", mode)).toBeNull();
    const plus = { key: "+", alt: false, ctrl: false, meta: false, shift: true, inField: false };
    expect(navIntent(plus, new Map(), new Set())).toBeTruthy();
  });
});
