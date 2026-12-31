// @vitest-environment jsdom
// What the chosen port or site is, on the sky chart and on the ground survey.
import { fireEvent, screen } from "@testing-library/svelte";
import { tick } from "svelte";
import { describe, expect, it, vi } from "vitest";

import skyChart from "$lib/fixtures/chart/sky_chart.json";
import { render } from "$lib/fixtures/passages";
import places from "$lib/fixtures/places.json";
import bodyGround from "$lib/fixtures/site/body_ground.json";
import type { GameApp } from "$lib/game.svelte";
import { ChartStore } from "$lib/stores/chart.svelte";
import { QuarryStore } from "$lib/stores/quarry.svelte";
import { QuestsStore } from "$lib/stores/quests.svelte";
import ChartScreen from "./ChartScreen.svelte";
import QuarryScreen from "./QuarryScreen.svelte";

type Texts = Readonly<Record<string, unknown>>;

/** The rows with these texts, and without a text where there is none. */
const told = (rows: readonly { venue: string }[], texts: Texts) => rows.map((row) => ({ ...row, about: texts[row.venue] ?? null }));

const note = () => screen.queryByRole("note")?.textContent;
const isAbout = (place: { kind: string; about: string; why: string }): void => {
  for (const text of [place.kind, place.about, place.why]) expect(note()).toContain(text);
};

function chart(texts: Texts): void {
  const store = new ChartStore();
  store.applyKeyframe({ ...skyChart, chart: { ...skyChart.chart, routes: told(skyChart.chart.routes, texts) } });
  const tacsim = { spaceOrder: () => ({ offered: false, disabled: true, reason: "" }), selectedDestination: "luna" };
  render(ChartScreen, { props: { app: { chart: store, quests: new QuestsStore(), tacsim, focusComposer: vi.fn() } as unknown as GameApp } });
}

function ground(texts: Texts): ReturnType<typeof vi.fn> {
  const quarry = new QuarryStore();
  quarry.mode = "ground";
  quarry.applyGround({ ...bodyGround, ground: { ...bodyGround.ground, sites: told(bodyGround.ground.sites, texts) } });
  const focusComposer = vi.fn();
  render(QuarryScreen, { props: { app: { quarry, quests: new QuestsStore(), focusComposer, refreshQuarry: vi.fn() } as unknown as GameApp } });
  return focusComposer;
}

describe("the sky chart", () => {
  it("says what the port of the drawer is, and changes with the pick", async () => {
    chart(places);
    isAbout(places.luna);
    await fireEvent.click(screen.getByRole("button", { name: /^Kerwan Floor/ }));
    isAbout(places.kerwan);
    // This one has no text.
    await fireEvent.click(screen.getByRole("button", { name: /^Stickney Yards/ }));
    expect(note()).toBeUndefined();
    expect(screen.getByRole("region", { name: "map route preflight drawer" }).textContent).toContain("Stickney Yards");
  });
});

describe("the ground survey", () => {
  it("says what the site is before its coordinates, and changes with the pick", async () => {
    const focusComposer = ground(places);
    isAbout(places.ahuna);
    const lines = document.querySelector(".side > .lines")!;
    expect(screen.getByRole("note").compareDocumentPosition(lines)).toBe(Node.DOCUMENT_POSITION_FOLLOWING);
    // The name of a site in the list and on the map does the same.
    for (const [name, venue] of [[/^K Kerwan Floor:/, "kerwan"], [/^A Ahuna Flank$/, "ahuna"]] as const) {
      await fireEvent.click(screen.getByRole("button", { name }));
      expect(focusComposer).toHaveBeenLastCalledWith(`+ship/plan ${venue}`);
      await tick();
      isAbout(places[venue]);
    }
  });

  it("shows the list as before from an older server", () => {
    ground({});
    expect(note()).toBeUndefined();
    expect(document.querySelector(".side > .lines")?.textContent).toContain("Kerwan Floor (10.8 S 123.9 E)");
  });
});
