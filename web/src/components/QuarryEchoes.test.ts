// @vitest-environment jsdom
//
// The quarry at a site with echoes: how a pocket sounds, the mix in the hopper, the next core and a find. The frame is a
// real one: the server's test `the_sample_of_the_echoes_is_the_servers` writes it.

import { readFileSync } from "node:fs";
import { resolve } from "node:path";

import { screen } from "@testing-library/svelte";
import { describe, expect, it, vi } from "vitest";

import QuarryScreen from "./QuarryScreen.svelte";
import { render } from "$lib/fixtures/passages";
import type { GameApp } from "$lib/game.svelte";
import { drillOrder, parseSiteFrame, rankSiteAutoFillTargets } from "$lib/quarry";
import { QuarryStore } from "$lib/stores/quarry.svelte";
import { QuestsStore } from "$lib/stores/quests.svelte";

type Row = Record<string, unknown>;
type Frame = { site: Row & { rigs: Row[]; readings: Row[] } };
const sample = (over: (site: Frame["site"]) => void = () => {}): Frame => {
  const frame = JSON.parse(readFileSync(resolve(process.cwd(), "src/lib/fixtures/site/site_map_echoes.json"), "utf8")) as Frame;
  over(frame.site);
  return frame;
};

const bid = (bestBidMinor: number) => [
  { venue: "ceres", portId: "ceres", portName: "Ceres Freeport", bestBidMinor, bestBidText: "", bidQty: 250, bestAskMinor: null, bestAskText: null, askQty: 0, isCurrentPort: false },
];

function mount(raw: Frame) {
  const quarry = new QuarryStore();
  quarry.applySite(raw, Date.now());
  const press = vi.fn();
  const focusComposer = vi.fn();
  const marketBulletins = { publishedIcDay: 1, publishedIcSecs: 86_400, ageIcHours: 1, cadence: "daily", byGood: { metal_ore: bid(7_000), carbon_ore: bid(6_500) } };
  const app = { quarry, quests: new QuestsStore(), press, focusComposer, refreshQuarry: vi.fn(), tacsim: { trade: { marketBulletins } } } as unknown as GameApp;
  render(QuarryScreen, { props: { app } });
  return { press, focusComposer };
}
const page = (): string => document.body.textContent ?? "";
const button = (name: string | RegExp): HTMLButtonElement => screen.getByRole("button", { name });

describe("the quarry at a site with echoes", () => {
  it("has the echo for a pill, and no price beside it", () => {
    mount(sample());
    expect([...document.querySelectorAll(".grade-pill")].map((it) => it.textContent)).toEqual(["Odd", "Faint", "Faint", "Faint", "Strong", "Faint", "Faint", "Strong"]);
    expect(screen.getByRole("status", { name: "site pocket portfolio summary" }).textContent).toContain("1 Odd · 2 Strong · 5 Faint");
    expect(page()).not.toContain("cr/t");
    expect(page()).not.toContain("Unknown");
  });

  it("shows the mix in the hopper with its own worth, and never the worth of one ore", () => {
    mount(sample());
    const hopper = screen.getByRole("status", { name: "hopper of rig 1" });
    expect(hopper.textContent?.trim()).toBe("1 case sealed crate, 3 t metal ore, 4 cases penny copper, 10 cases star iron and 1 more · about 823 cr");
    expect(screen.getByRole("status", { name: "fleet extraction estimator" }).textContent).toContain("(~823cr)");
  });

  it("asks for the next core with its risk, and sends the order as the server wrote it", () => {
    const { press } = mount(sample());
    expect(screen.getByRole("group", { name: "next core of rig 1" }).textContent).toContain("About the same below, if the core holds: 82 in 100 come up crushed.");
    button("Go deeper (82 in 100 crushed)").click();
    expect(press).toHaveBeenCalledExactlyOnceWith("+tv/1 mine metals at=N241:5 go");
  });

  it("has the button for the next core off when the rig cannot take it", () => {
    mount(sample((site) => Object.assign(site.rigs[0]!["ask"] as Row, { yes: null, crush_pct: 0, text: "Bring the rig in: the hopper has no room for a core." })));
    expect(button("Go deeper").disabled).toBe(true);
    expect(page()).toContain("Bring the rig in: the hopper has no room for a core.");
  });

  it("tells the story of a find", () => {
    mount(sample());
    const find = screen.getByRole("status", { name: "find of rig 1" }).textContent;
    expect(find).toContain("SEALED CRATE");
    expect(find).toContain("Something slides when you tilt it.");
  });

  it("calls a plan what it is, and offers a drive and no plan beside a pocket", () => {
    mount(sample((site) => Object.assign(site.rigs[0]!, { ask: null })));
    expect(screen.queryByRole("button", { name: "Mine" })).toBeNull();
    expect(screen.getAllByRole("button", { name: "Drive" })).toHaveLength(8);
    expect(button(/^Plan \(plain ore\)/).classList.contains("ready")).toBe(false);
    expect(screen.queryByRole("button", { name: /Auto-Fill/ })).toBeNull();
    expect(screen.queryByRole("combobox", { name: "mine cycles" })).toBeNull();
  });

  it("changes nothing at another site", () => {
    mount(sample((site) => {
      site["echoes"] = undefined;
      for (const row of site.readings) Object.assign(row, { hint: undefined, grade: "fair", grade_low: "fair" });
      Object.assign(site.rigs[0]!, { contents: undefined, hopper_worth_cr: undefined, ask: undefined, find: undefined });
    }));
    expect(page()).toContain("Metal Ore 70cr/t @ Ceres Freeport");
    expect(button(/^Auto-Fill Plan/).classList.contains("ready")).toBe(true);
    expect(screen.getAllByRole("button", { name: "Mine" })).toHaveLength(8);
    expect(page()).not.toContain("Go deeper");
  });
});

describe("the order to drill", () => {
  const site = (over?: (site: Frame["site"]) => void) => parseSiteFrame(sample(over))!.site;
  const alsoCarbon = (block: Frame["site"]): void => void block.readings.push({ ...block.readings.find((row) => row["target"] === "N241")!, family: "carbon" });

  it("takes the core that the drill asks about", () => {
    expect(drillOrder(site(), 1, null)).toBe("+tv/1 mine metals at=N241:5 go");
    expect(drillOrder(site((s) => Object.assign(s.rigs[0]!, { ask: null })), 1, null)).toBe("+tv/1 mine go");
  });

  it("names the hole and its depth when the quest wants the very ore that the drill asks about", () => {
    expect(drillOrder(site(), 1, "metals")).toBe("+tv/1 mine metals at=N241:5 go");
  });

  it("names the ore of the quest when the pocket under the rig has it", () => {
    expect(drillOrder(site(alsoCarbon), 1, "carbon")).toBe("+tv/1 mine carbon go");
    // Another pocket has it, 16 cells away.
    expect(drillOrder(site(), 1, "carbon")).toBe("+tv/1 mine metals at=N241:5 go");
  });

  it("is the plain one at another site", () => {
    expect(drillOrder(site((s) => { alsoCarbon(s); s["echoes"] = false; }), 1, "carbon")).toBe("+tv/1 mine go");
  });

  it("goes with a plan to no odd echo", () => {
    expect(rankSiteAutoFillTargets(site()!.readings)).toEqual(["M6", "M37", "M36", "N195"]);
  });
});
