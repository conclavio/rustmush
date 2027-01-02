// @vitest-environment jsdom
//
// The wait beside a disabled ship, the hold of an approach and `Go on`.

import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { fireEvent, render, screen } from "@testing-library/svelte";
import { tick } from "svelte";
import { afterEach, describe, expect, it, vi } from "vitest";

import TacsimSceneDeck from "../../components/TacsimSceneDeck.svelte";
import { withOrders } from "../fixtures/bridgeOrders";
import { GameApp } from "../game.svelte";
import type { RoomView } from "../proto";
import type { WebSocketLike } from "../ws";
import { voyageWaitWords } from "./space-fire";

type Json = Record<string, unknown>;
const sample = <T = Json>(name: string): T =>
  JSON.parse(readFileSync(resolve(__dirname, "../fixtures/space", name), "utf-8")) as T;
const NO_HELM = "Your bridge station (tactical) does not control the movement channel.";

async function helm(frame: Json) {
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
  app.tacsim.observeSpaceCockpit(frame);
  const onCmd = vi.fn();
  render(TacsimSceneDeck, { props: { app, onCmd } });
  await tick();
  return { app, onCmd };
}
const bar = () => screen.queryByLabelText("what the voyage waits for");
const goOn = () => screen.queryByRole("button", { name: "Go on" }) as HTMLButtonElement | null;

afterEach(() => vi.useRealTimers());

describe("what keeps the ship beside a disabled one", () => {
  const { cases } = sample<{ cases: { name: string; frame: Json; after_s: number; says: string | null }[] }>("voyage_waits.json");
  it.each(cases)("$name", ({ frame, after_s, says }) => {
    expect(voyageWaitWords(frame, after_s * 1000)).toBe(says);
  });

  it("counts on between two frames, and `Go on` goes out at the first press", async () => {
    vi.useFakeTimers({ now: 1_000_000 });
    const { onCmd } = await helm(sample("space_cockpit_waiting.json"));
    expect(bar()?.textContent).toContain("The voyage goes on in 24 s.");
    await vi.advanceTimersByTimeAsync(12_000);
    expect(bar()?.textContent).toContain("The voyage goes on in 12 s.");
    await fireEvent.click(goOn()!);
    expect(onCmd.mock.calls).toEqual([["+helm/resume"]]);
  });

  it("says that the approach flies the ship, and the pilot can cut it", async () => {
    const { app } = await helm(sample("space_cockpit_approach.json"));
    expect(bar()?.textContent).toMatch(/The ship approaches\. Approach holds the ship here for \d+ s more\./);
    expect(goOn()?.disabled).toBe(false);
    expect(app.tacsim.spaceFlownByHand).toBe(false);
    expect((screen.getByRole("button", { name: "cut burn thrust to zero" }) as HTMLButtonElement).disabled).toBe(false);
  });

  it("is off with the server's words while a ship is in the collar", async () => {
    const why = "Drifter is in the collar. Tow it or let it go first.";
    const waiting = sample("space_cockpit_waiting.json");
    const hulk = { hull_id: "#42", name: "Drifter", contact_id: "raider.14.1" };
    await helm(withOrders({ ...waiting, goes_on_in_s: null, hold: { id: "raider.14.1", flies: false, left_s: 42 }, clamp: hulk }, { "+helm/resume": why }));
    expect(bar()?.textContent).toContain("No tow line yet: the collar lets go in 42 s.");
    expect(goOn()).toMatchObject({ disabled: true, title: why });
  });

  it.each([
    ["nothing waits", { goes_on_in_s: null, hold: null }],
    ["an older server", { goes_on_in_s: undefined, hold: undefined }],
  ])("is not there when %s, although a disabled ship is in sight", async (_, keys) => {
    const frame = { ...sample("space_cockpit_waiting.json"), ...keys };
    const { app } = await helm(withOrders(JSON.parse(JSON.stringify(frame)) as Json, { "+helm/resume": null }));
    expect(bar()).toBeNull();
    expect(goOn()).toBeNull();
    expect(app.tacsim.spaceFlownByHand).toBe(true);
  });

  it("is in the palette while there is something to end", async () => {
    const { app } = await helm(sample("space_cockpit_waiting.json"));
    app.tacsim.ambient = { ...app.tacsim.ambient, docked: false };
    const offers = () => {
      app.paletteQuery("/+helm/resume");
      return app.paletteEntries.some((entry) => entry.insert === "+helm/resume");
    };
    expect(offers()).toBe(true);
    app.tacsim.observeSpaceCockpit(withOrders(sample("space_cockpit_waiting.json"), { "+helm/resume": null }));
    expect(offers()).toBe(false);
  });
});

describe("H in a hail", () => {
  it.each(["+tac/lock", "+helm/thrust"])("sends neither line when the station does not give %s", async (order) => {
    const frame = withOrders(sample("space_cockpit_customs.json"), { [order]: NO_HELM });
    const { app, onCmd } = await helm(frame);
    await fireEvent.keyDown(document.body, { key: "h" });
    expect(onCmd).not.toHaveBeenCalled();
    expect(app.toasts.map((toast) => toast.text)).toEqual([NO_HELM]);
  });
});
