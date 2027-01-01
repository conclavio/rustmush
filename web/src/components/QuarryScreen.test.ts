// @vitest-environment jsdom
//
// QuarryScreen mounted (doc 20 cut SM.9; the lead's pre-commit round, the judge's
// correctness/F10): the Right pane's two sentences are the frame's own keys — `site.no_readings`
// and `site.other_rigs` — read whole, never picked out of `site.lines` by their opening words.
// The rig is a `QuarryStore` holding the blessed `site_map_other.json` frame, a `focusComposer`
// spy and a `refreshQuarry` spy — the whole of what the screen reaches for.

import { readFileSync } from "node:fs";
import { resolve } from "node:path";

import { cleanup, fireEvent, screen, within } from "@testing-library/svelte";

import { claimsWith, ownClaim, rigsAt } from "$lib/fixtures/claims";
import { heldFeeds, list } from "$lib/fixtures/heldFeeds";
import { render } from "$lib/fixtures/passages";
import { RecordedServer } from "$lib/fixtures/recordedServer";
import { tick } from "svelte";
import { describe, expect, it, vi } from "vitest";

import QuarryScreen from "./QuarryScreen.svelte";
import { GameApp } from "$lib/game.svelte";
import { QuarryStore } from "$lib/stores/quarry.svelte";
import { QuestsStore } from "$lib/stores/quests.svelte";

function fixture(name: string): { site: Record<string, unknown> } {
  return JSON.parse(
    readFileSync(resolve(process.cwd(), "src/lib/fixtures/site", name), "utf8"),
  ) as { site: Record<string, unknown> };
}

/** What the screen reads of the Registry and of the bay. */
const held = (claims: ReturnType<typeof claimsWith>, rigs: Parameters<typeof rigsAt>[0] = {}) =>
  heldFeeds({ "port.operations/claims": claims, "port.operations/rigs": rigsAt(rigs) });

function mount(raw: unknown): void {
  const quarry = new QuarryStore();
  quarry.applySite(raw, Date.now());
  const app = { quarry, quests: new QuestsStore(), focusComposer: vi.fn(), refreshQuarry: vi.fn() } as unknown as GameApp;
  render(QuarryScreen, { props: { app } });
}

/** The side pane's paragraphs' text. */
function sideTexts(): string[] {
  const side = document.querySelector(".side");
  return [...(side?.querySelectorAll("p") ?? [])].filter((p) => !p.closest(".claims-portfolio")).map((p) => p.textContent ?? "");
}

describe("QuarryScreen's side pane", () => {
  it("shows the blessed frame's two sentences from their keys", () => {
    const raw = fixture("site_map_other.json");
    mount(raw);
    // Doc 32 cut CF.4: the second principal's rig in the bay sees the viewer's as a band.
    expect(sideTexts()).toEqual([raw.site.no_readings, raw.site.presence_line]);
    expect(raw.site.other_rigs).toBeNull();
  });

  it("shows a wrapped other-rigs sentence whole, and never reads site.lines", () => {
    const raw = fixture("site_map_other.json");
    const other =
      "Other rigs: 300 m NE (a sounding); 460 m N; 520 m NNE; 610 m E; 700 m SE; 820 m S; " +
      "940 m SW; 1060 m W; 1180 m NW; 1300 m WNW";
    raw.site.no_readings = "Nothing of metals read in view.";
    raw.site.other_rigs = other;
    // `site.lines` as line mode wraps it, and worded otherwise: the screen never reads it.
    raw.site.lines = [
      "You have no readings of metals in view.",
      "Rig 1: in the bay, charge 100 %, hopper empty.",
      "Other rigs: 300 m NE (a sounding); 460 m N; 520 m NNE; 610 m E; 700 m SE; 820 m S;",
      "  940 m SW; 1060 m W; 1180 m NW; 1300 m WNW",
      "Hold: 86 t of room unreserved.",
    ];
    mount(raw);
    expect(sideTexts()).toEqual(["Nothing of metals read in view.", other, raw.site.presence_line]);
    expect(screen.getByText(other).tagName).toBe("P");
  });

  it("shows neither sentence when the frame carries neither key", () => {
    const raw = fixture("site_map_other.json");
    delete raw.site.no_readings;
    delete raw.site.other_rigs;
    delete raw.site.presence_line;
    mount(raw);
    expect(sideTexts()).toEqual([]);
  });

  it("highlights matching quest mineral readings and prefills the next mining action", () => {
    const raw = fixture("site_map_other.json");
    raw.site.family = "carbon";
    raw.site.readings = [
      { target: "B", line: "B · 140 m N — rich carbon_ore pocket", family: "carbon", grade: "rich", grade_low: "rich" },
    ];
    const quarry = new QuarryStore();
    quarry.applySite(raw, Date.now());
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
          title: "Scan, Sound, and Mine a Landing Site",
          checkpoints: [
            { id: "scan_landing_site", title: "Surface scan", instructions: "Run +tv/1 scan go.", checked: true, live_ready: true },
            { id: "sound_mineral_pocket", title: "Sound pocket", instructions: "Run +tv/1 sound go.", checked: false, live_ready: false },
            { id: "mine_carbon_ore", title: "Mine 1t carbon_ore", instructions: "Run +tv/1 mine go.", checked: false, live_ready: false },
          ],
        },
      ],
    });
    const focusComposer = vi.fn();
    const app = { quarry, quests, focusComposer, refreshQuarry: vi.fn() } as unknown as GameApp;
    render(QuarryScreen, { props: { app } });

    const nextBtn = screen.getByRole("button", { name: /Next: Sound Pocket/i });
    nextBtn.click();
    expect(focusComposer).toHaveBeenCalledWith("+tv/1 sound go");

    const readingBtn = screen.getByRole("button", { name: /\[QUEST\] B · 140 m N — rich carbon_ore pocket/i });
    expect(readingBtn.classList.contains("quest-match")).toBe(true);

    const chartBtn = screen.getByRole("button", { name: /Ground Chart/i });
    chartBtn.click();
    expect(focusComposer).toHaveBeenCalledWith("+chart/ground");

    const recoverBtn = screen.getByRole("button", { name: /Recover Rig/i });
    recoverBtn.click();
    expect(focusComposer).toHaveBeenCalledWith("+tv/1 recover go");
  });

  it("shows prospecting prep chips before first scan and switches Next button to Recover Rig after mining", () => {
    const raw = fixture("site_map_other.json");
    const quarry = new QuarryStore();
    quarry.applySite(raw, Date.now());
    const quests = new QuestsStore();
    quests.observeRigStatus({ rig: { slot: 1, state: "out" } });
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
          title: "Scan, Sound, and Mine a Landing Site",
          checkpoints: [
            { id: "scan_landing_site", title: "Surface scan", instructions: "Run +tv/1 scan go.", checked: false, live_ready: false },
            { id: "sound_mineral_pocket", title: "Sound pocket", instructions: "Run +tv/1 sound go.", checked: false, live_ready: false },
            { id: "mine_carbon_ore", title: "Mine 1t carbon_ore", instructions: "Run +tv/1 mine go.", checked: false, live_ready: false },
          ],
        },
      ],
    });
    const focusComposer = vi.fn();
    const app = { quarry, quests, focusComposer, refreshQuarry: vi.fn() } as unknown as GameApp;
    const first = render(QuarryScreen, { props: { app } });

    screen.getByRole("button", { name: /^License$/i }).click();
    expect(focusComposer).toHaveBeenCalledWith("+license");
    screen.getByRole("button", { name: /^Lease Rig$/i }).click();
    expect(focusComposer).toHaveBeenCalledWith("+tv/lease");
    first.unmount();

    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
          title: "Scan, Sound, and Mine a Landing Site",
          checkpoints: [
            { id: "scan_landing_site", title: "Surface scan", instructions: "Run +tv/1 scan go.", checked: true, live_ready: true },
            { id: "sound_mineral_pocket", title: "Sound pocket", instructions: "Run +tv/1 sound go.", checked: true, live_ready: true },
            { id: "mine_carbon_ore", title: "Mine 1t carbon_ore", instructions: "Run +tv/1 mine go.", checked: true, live_ready: true },
          ],
        },
      ],
    });
    render(QuarryScreen, { props: { app } });
    screen.getByRole("button", { name: /Next: Recover Rig/i }).click();
    expect(focusComposer).toHaveBeenCalledWith("+tv/1 recover go");
  });

  it("offers 1-click Plan button for matching carbon landing site on Ground Chart and Return button after mining", () => {
    const rawGround = fixture("body_ground.json") as unknown as {
      ground: { sites: Array<{ venue: string; site: string; best: string | null; best_line: string }> };
    };
    const commons = rawGround.ground.sites.find((s) => s.venue === "commons");
    if (commons) {
      commons.best = "carbon_ore";
      Object.assign(commons, { best_line: "Your readings: carbon_ore rich.", best_family: "carbon", best_grade: "rich", best_grade_low: "rich" });
    }
    const quarry = new QuarryStore();
    quarry.mode = "ground";
    quarry.applyGround(rawGround);
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
          title: "Scan, Sound, and Mine a Landing Site",
          next_room_entry: "room.c07_exchange",
          checkpoints: [
            { id: "scan_landing_site", title: "Surface scan", instructions: "+tv/1 scan go", checked: false, live_ready: false },
            { id: "mine_carbon_ore", title: "Mine 1t carbon_ore", instructions: "+tv/1 mine go", checked: false, live_ready: false },
          ],
        },
      ],
    });
    const focusComposer = vi.fn();
    const app = { quarry, quests, focusComposer, refreshQuarry: vi.fn() } as unknown as GameApp;
    const first = render(QuarryScreen, { props: { app } });

    const planBtn = screen.getByRole("button", { name: /Plan: Freeport Commons/i });
    planBtn.click();
    expect(focusComposer).toHaveBeenCalledWith("+ship/plan commons");
    first.unmount();

    // Once carbon_ore is mined, pill offers 1-click Return to Ceres Freeport
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
          title: "Scan, Sound, and Mine a Landing Site",
          next_room_entry: "room.c07_exchange",
          ready_to_finish: true,
          checkpoints: [
            { id: "scan_landing_site", title: "Surface scan", instructions: "+tv/1 scan go", checked: true, live_ready: true },
            { id: "mine_carbon_ore", title: "Mine 1t carbon_ore", instructions: "+tv/1 mine go", checked: true, live_ready: true },
          ],
        },
      ],
    });
    render(QuarryScreen, { props: { app } });
    const retBtn = screen.getByRole("button", { name: /Return: Ceres Freeport/i });
    retBtn.click();
    expect(focusComposer).toHaveBeenCalledWith("+ship/plan ceres");
  });

  it("highlights unsurveyed starter site Freeport Commons on Ground Chart and offers 1-click Drive to matching pocket on Site Map", () => {
    // 1. Unsurveyed Ground Chart (best: null everywhere) still highlights Freeport Commons as [QUEST]
    const rawGround = fixture("body_ground.json") as unknown as {
      ground: { sites: Array<{ venue: string; site: string; best: string | null; best_line: string; here?: boolean }> };
    };
    for (const s of rawGround.ground.sites) {
      s.best = null;
      s.best_line = "No readings yet.";
      s.here = false;
    }
    const quarryGround = new QuarryStore();
    quarryGround.mode = "ground";
    quarryGround.applyGround(rawGround);
    const quests = new QuestsStore();
    quests.applyFrame({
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
    });
    const focusComposer = vi.fn();
    const groundView = render(QuarryScreen, {
      props: { app: { quarry: quarryGround, quests, focusComposer, refreshQuarry: vi.fn() } as unknown as GameApp },
    });
    const commonsRow = screen.getByRole("button", { name: /\[QUEST\].*Freeport Commons/i });
    expect(commonsRow.classList.contains("quest-match")).toBe(true);
    groundView.unmount();

    // 2. Site Map with a matching carbon pocket exposes 1-click Drive: B prefill button
    const rawSite = fixture("site_map_other.json");
    rawSite.site.family = "carbon";
    rawSite.site.readings = [{ target: "B", line: "B · 140 m N — rich carbon_ore pocket", family: "carbon", grade: "rich", grade_low: "rich" }];
    const quarrySite = new QuarryStore();
    quarrySite.applySite(rawSite, Date.now());
    render(QuarryScreen, {
      props: { app: { quarry: quarrySite, quests, focusComposer, refreshQuarry: vi.fn() } as unknown as GameApp },
    });
    const driveBtn = screen.getByRole("button", { name: /Drive: B/i });
    driveBtn.click();
    expect(focusComposer).toHaveBeenCalledWith("+tv drive B");
  });

  it("sorts quest-matching landing sites and mineral readings first in the side pane", () => {
    // 1. Ground Chart: place non-matching site first and carbon_ore site last -> carbon_ore site sorts first
    const rawGround = fixture("body_ground.json") as unknown as {
      ground: { sites: Array<{ venue: string; site: string; letter: string; best: string | null; best_line: string; here?: boolean }> };
    };
    expect(rawGround.ground.sites.length).toBeGreaterThanOrEqual(2);
    for (const s of rawGround.ground.sites) {
      s.best = null;
      s.best_line = "No readings yet.";
      s.here = false;
    }
    const lastSite = rawGround.ground.sites[rawGround.ground.sites.length - 1]!;
    lastSite.best = "carbon_ore";
    Object.assign(lastSite, { best_line: "Your readings: carbon_ore rich.", best_family: "carbon", best_grade: "rich", best_grade_low: "rich" });

    const quarryGround = new QuarryStore();
    quarryGround.mode = "ground";
    quarryGround.applyGround(rawGround);
    const quests = new QuestsStore();
    quests.applyFrame({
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
    });
    const focusComposer = vi.fn();
    const gView = render(QuarryScreen, {
      props: { app: { quarry: quarryGround, quests, focusComposer, refreshQuarry: vi.fn() } as unknown as GameApp },
    });
    const siteButtons = [...document.querySelectorAll(".side ul button.row")];
    expect(siteButtons.length).toBeGreaterThanOrEqual(2);
    expect(siteButtons[0]!.textContent).toContain("[QUEST]");
    expect(siteButtons[0]!.textContent).toContain(lastSite.site);
    gView.unmount();

    // 2. Site Map: non-matching volatiles reading listed before carbon_ore reading -> carbon_ore sorts first & Drive targets it
    const rawSite = fixture("site_map_other.json");
    rawSite.site.family = "volatiles";
    rawSite.site.readings = [
      { target: "A", line: "A · 90 m W — lean water_ice trace", family: "volatiles", grade: "lean", grade_low: "lean" },
      { target: "C", line: "C · 170 m NE — rich carbon_ore pocket", family: "carbon", grade: "rich", grade_low: "rich" },
    ];
    const quarrySite = new QuarryStore();
    quarrySite.applySite(rawSite, Date.now());
    render(QuarryScreen, {
      props: { app: { quarry: quarrySite, quests, focusComposer, refreshQuarry: vi.fn() } as unknown as GameApp },
    });
    const readingButtons = [...document.querySelectorAll(".side ul button.row")];
    expect(readingButtons.length).toBe(2);
    expect(readingButtons[0]!.textContent).toContain("[QUEST]");
    expect(readingButtons[0]!.textContent).toContain("C · 170 m NE — rich carbon_ore pocket");
    screen.getByRole("button", { name: /Drive: C/i }).click();
    expect(focusComposer).toHaveBeenCalledWith("+tv drive C");
  });

  it("displays Step 4/8 badge, live hold ore quantity, and post-mine Return fallback to Ceres Freeport", () => {
    const quarry = new QuarryStore();
    quarry.applySite(fixture("site_map_other.json"), Date.now());
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
          title: "Scan, Sound, and Mine a Landing Site",
          next_room_entry: "room.c07_exchange",
          checkpoints: [
            { id: "scan_landing_site", title: "Surface scan", instructions: "+tv/1 scan go", checked: true, live_ready: true },
            { id: "sound_pocket", title: "Sound pocket", instructions: "+tv/1 sound go", checked: true, live_ready: true },
            { id: "mine_carbon_ore", title: "Mine 1t carbon_ore", instructions: "+tv/1 mine go", checked: true, live_ready: true },
          ],
        },
      ],
    });
    const focusComposer = vi.fn();
    render(QuarryScreen, {
      props: {
        app: {
          quarry,
          quests,
          tacsim: {
            trade: {
              stowage: {
                cargoKg: 2000,
                propellantKg: 5000,
                provisionsCrewDays: 10,
                cargoLines: [{ good: "tacsim:carbon_ore", label: "Carbon Ore", qty: 2, unit: "t", massKg: 2000 }],
              },
            },
          },
          focusComposer,
          refreshQuarry: vi.fn(),
        } as unknown as GameApp,
      },
    });

    const checklist = screen.getByRole("status", { name: "quest mining checklist" });
    expect(checklist.textContent).toContain("Step 4/8");
    expect(checklist.textContent).toContain("Hold: 2t carbon ore");
    const retBtn = screen.getByRole("button", { name: /Return: Ceres Freeport/i });
    retBtn.click();
    expect(focusComposer).toHaveBeenCalledWith("+ship/plan ceres");
  });

  it("distinguishes [RECOVER RIG FIRST] when hold is empty vs [ORE HOLD READY] once mined ore is stowed", () => {
    const quarry = new QuarryStore();
    quarry.rig = 1;
    const quests = new QuestsStore();
    quests.observeRigStatus({ rig: { slot: 1, state: "out" } });
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
          title: "Prospect the Surface",
          next_room_entry: "room.c07_exchange",
          checkpoints: [
            { id: "scan_landing_site", title: "Surface scan", instructions: "+tv/1 scan go", checked: true, live_ready: true },
            { id: "sound_pocket", title: "Sound pocket", instructions: "+tv/1 sound go", checked: true, live_ready: true },
            { id: "mine_carbon_ore", title: "Mine 1t carbon_ore", instructions: "+tv/1 mine go", checked: true, live_ready: true },
          ],
        },
      ],
    });
    const focusComposer = vi.fn();

    // 1. Mined ore still in rig hopper (0t in ship hold)
    const r1 = render(QuarryScreen, {
      props: {
        app: {
          quarry,
          quests,
          tacsim: {
            trade: {
              stowage: { cargoKg: 0, propellantKg: 5000, provisionsCrewDays: 10, cargoLines: [] },
            },
          },
          focusComposer,
          refreshQuarry: vi.fn(),
        } as unknown as GameApp,
      },
    });
    const c1 = screen.getByRole("status", { name: "quest mining checklist" });
    expect(c1.textContent).toContain("[RECOVER RIG FIRST] Step 4/8");
    expect(c1.classList.contains("recover")).toBe(true);
    expect(screen.queryByLabelText("quarry return preflight")).toBeNull();
    expect(screen.queryByRole("button", { name: /Return: Ceres Freeport/i })).toBeNull();
    screen.getByRole("button", { name: /Next: Recover Rig First/i }).click();
    expect(focusComposer).toHaveBeenCalledWith("+tv/1 recover go");
    r1.unmount();

    // 2. Mined ore recovered into ship hold (1t carbon_ore stowed) with fuel + stores OK -> emerald .stowed + [READY TO LEAVE]
    focusComposer.mockClear();
    const r2 = render(QuarryScreen, {
      props: {
        app: {
          quarry,
          quests,
          tacsim: {
            trade: {
              stowage: {
                cargoKg: 1000,
                propellantKg: 5000,
                provisionsCrewDays: 10,
                cargoLines: [{ good: "tacsim:carbon_ore", label: "Carbon Ore", qty: 1, unit: "t", massKg: 1000 }],
              },
            },
          },
          focusComposer,
          refreshQuarry: vi.fn(),
        } as unknown as GameApp,
      },
    });
    const c2 = screen.getByRole("status", { name: "quest mining checklist" });
    expect(c2.textContent).toContain("[ORE HOLD READY] Step 4/8");
    expect(c2.classList.contains("stowed")).toBe(true);
    const pfOk = screen.getByLabelText("quarry return preflight");
    expect(pfOk.textContent).toContain("[READY TO LEAVE]");
    expect(pfOk.classList.contains("ok")).toBe(false);
    expect(pfOk.textContent).toContain("Fuel 5/2 t");
    expect(screen.queryByRole("button", { name: /Recover Rig/i })).toBeNull();
    screen.getByRole("button", { name: /Return: Ceres Freeport/i }).click();
    expect(focusComposer).toHaveBeenCalledWith("+ship/plan ceres");
    r2.unmount();

    // 3. Mined ore stowed on a surface landing pad with 0d provisions -> [CHECK BEFORE UNDOCK] + surface pad no-market note
    render(QuarryScreen, {
      props: {
        app: {
          quarry,
          quests,
          tacsim: {
            ambient: { settledPad: true, port: "commons" },
            trade: {
              stowage: {
                cargoKg: 1000,
                propellantKg: 5000,
                provisionsCrewDays: 0,
                cargoLines: [{ good: "tacsim:carbon_ore", label: "Carbon Ore", qty: 1, unit: "t", massKg: 1000 }],
              },
            },
          },
          focusComposer,
          refreshQuarry: vi.fn(),
        } as unknown as GameApp,
      },
    });
    const pfWarn = screen.getByLabelText("quarry return preflight");
    expect(pfWarn.textContent).toContain("[PROVISIONS SHORT]");
    expect(pfWarn.textContent).toContain("Provisions 0/1 d (1 d short)");
    expect(pfWarn.textContent).toContain("Surface pad (no market) — restock at Ceres Freeport");
  });

  it("shows Step 3 pre-expedition restock warning and 1-click Restock / Step Ashore buttons on Ground Chart", () => {
    const quarry = new QuarryStore();
    quarry.mode = "ground";
    const quests = new QuestsStore();
    quests.applyFrame({
      schema: 1,
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
          title: "Scan, Sound, and Mine a Landing Site",
          next_room_entry: "room.c07_exchange",
          checkpoints: [
            { id: "scan_landing_site", title: "Surface scan", instructions: "+tv/1 scan go", checked: false, live_ready: false },
            { id: "mine_carbon_ore", title: "Mine 1t carbon_ore", instructions: "+tv/1 mine go", checked: false, live_ready: false },
          ],
        },
      ],
    });
    const focusComposer = vi.fn();

    // 1. Ashore at Ceres with 0d provisions -> Restock Provisions (Co-op Chandlery) -> +market/list
    const r1 = render(QuarryScreen, {
      props: {
        app: {
          quarry,
          quests,
          tacsim: {
            isAboardShip: false,
            trade: {
              venueId: "ceres",
              stowage: { cargoKg: 0, propellantKg: 12_000, provisionsCrewDays: 0, cargoLines: [] },
            },
          },
          focusComposer,
          refreshQuarry: vi.fn(),
        } as unknown as GameApp,
      },
    });
    const pfAshore = screen.getByLabelText("quarry expedition preflight");
    expect(pfAshore.textContent).toContain("[PROVISIONS SHORT]");
    expect(pfAshore.textContent).toContain("Restock provisions at Co-op Chandlery");
    screen.getByRole("button", { name: /Restock Provisions \(Co-op Chandlery\)/i }).click();
    expect(focusComposer).toHaveBeenCalledWith("+market/list");
    r1.unmount();

    // 2. Aboard ship docked at Ceres with 0d provisions -> Step Ashore (+ship/leave)
    focusComposer.mockClear();
    const r2 = render(QuarryScreen, {
      props: {
        app: {
          quarry,
          quests,
          tacsim: {
            isAboardShip: true,
            ambient: {
              docked: true,
              settledPad: false,
              port: "ceres",
              ownStowage: { cargoKg: 0, propellantKg: 12_000, provisionsCrewDays: 0, cargoLines: [] },
            },
          },
          focusComposer,
          refreshQuarry: vi.fn(),
        } as unknown as GameApp,
      },
    });
    const pfAboard = screen.getByLabelText("quarry expedition preflight");
    expect(pfAboard.textContent).toContain("Step ashore (+ship/leave) → Co-op Chandlery");
    screen.getByRole("button", { name: "Step Ashore (+ship/leave)" }).click();
    expect(focusComposer).toHaveBeenCalledWith("+ship/leave");
    r2.unmount();

    // 3. Stocked at Ceres -> [READY TO LEAVE] & no restock button
    render(QuarryScreen, {
      props: {
        app: {
          quarry,
          quests,
          tacsim: {
            isAboardShip: false,
            trade: {
              venueId: "ceres",
              stowage: { cargoKg: 0, propellantKg: 12_000, provisionsCrewDays: 10, cargoLines: [] },
            },
          },
          focusComposer,
          refreshQuarry: vi.fn(),
        } as unknown as GameApp,
      },
    });
    const pfOk = screen.getByLabelText("quarry expedition preflight");
    expect(pfOk.textContent).toContain("[READY TO LEAVE]");
    expect(pfOk.classList.contains("ok")).toBe(false);
    expect(screen.queryByRole("button", { name: /Restock Provisions/i })).toBeNull();
  });

  it("Wave 182: Ground Chart evaluates live site passage burn, real hop ETA, and guards 1-click Undock prefill even without a quest", () => {
    const rawGround = fixture("body_ground.json") as unknown as {
      ground: { sites: Array<{ venue: string; site: string; passage: string | null; here?: boolean }> };
    };
    const ahuna = rawGround.ground.sites.find((s) => s.venue === "ahuna");
    expect(ahuna).toBeTruthy();
    if (ahuna) {
      Object.assign(ahuna, { passage: "passage 6 h 0 min at this load, burn 12 t", passage_ic_secs: 21600, passage_burn_t: 12, passage_tank_needed_t: 14 });
      ahuna.here = false;
    }

    const quarry = new QuarryStore();
    quarry.mode = "ground";
    quarry.applyGround(rawGround);
    const focusComposer = vi.fn();

    // 1. Sandbox prospector (no quest) with 5t fuel against 12t passage burn -> what is short
    const r1 = render(QuarryScreen, {
      props: {
        app: {
          quests: new QuestsStore(),
          quarry,
          needs: { ahuna: { burn_t: 12, crew_days: 1, total_ic_secs: 21_600 } },
          tacsim: {
            isAboardShip: false,
            trade: {
              venueId: "ceres",
              stowage: {
                cargoKg: 0,
                cargoMaxKg: 100_000,
                propellantKg: 5_000,
                propellantMaxKg: 80_000,
                provisionsCrewDays: 10,
                cargoLines: [],
              },
            },
          },
          focusComposer,
          refreshQuarry: vi.fn(),
        } as unknown as GameApp,
      },
    });
    const barLow = screen.getByRole("status", { name: "ground chart ship readiness" });
    expect(barLow.classList.contains("warn")).toBe(true);
    expect(barLow.textContent).toContain("[FUEL SHORT]");
    expect(barLow.textContent).toContain("Fuel 5/80t · Stores 10d");
    expect(barLow.textContent).toContain("Fuel 5/13 t (8 t short)");

    screen.getByRole("button", { name: /Restock Supplies/i }).click();
    expect(focusComposer).toHaveBeenCalledWith("+market/list");
    screen.getByRole("button", { name: /\[FUEL SHORT\] Undock/ }).click();
    expect(focusComposer).toHaveBeenCalledWith("+ship/undock ahuna");
    expect(document.querySelector(".side")?.textContent).toContain("~15m real");
    expect(document.querySelector(".side")?.textContent).toContain("Low fuel (5/14t)");
    r1.unmount();

    // 2. Fueled to 20t -> burn 12t · ~15m real, sent to +ship/plan and cleared by nothing (B-027)
    focusComposer.mockClear();
    const r2 = render(QuarryScreen, {
      props: {
        app: {
          quests: new QuestsStore(),
          quarry,
          needs: { ahuna: { burn_t: 12, crew_days: 1, total_ic_secs: 21_600 } },
          tacsim: {
            isAboardShip: false,
            trade: {
              venueId: "ceres",
              stowage: {
                cargoKg: 0,
                cargoMaxKg: 100_000,
                propellantKg: 20_000,
                propellantMaxKg: 80_000,
                provisionsCrewDays: 10,
                cargoLines: [],
              },
            },
          },
          focusComposer,
          refreshQuarry: vi.fn(),
        } as unknown as GameApp,
      },
    });
    const barOk = screen.getByRole("status", { name: "ground chart ship readiness" });
    expect(barOk.classList.contains("ready")).toBe(false);
    expect(barOk.textContent).toContain("[READY TO LEAVE]");
    expect(barOk.textContent).toContain("Fuel 20/13 t");
    expect(barOk.textContent).toContain("~15m real");
    expect(screen.queryByRole("button", { name: /Restock Supplies/i })).toBeNull();
    const undock = screen.getByRole("button", { name: /Undock: Ahuna Flank/i });
    expect(undock.classList.contains("ready")).toBe(false);
    undock.click();
    expect(focusComposer).toHaveBeenCalledWith("+ship/undock ahuna");
    r2.unmount();
  });

  it("says the server's own words for a site it plans no passage to, and invents no burn (B-027)", () => {
    for (const [passage, fuelKg, lack] of [
      ["no passage from Ceres Freeport", 20_000, ""],
      ["not plannable now (the sky cannot state its revision)", 0, "Fuel 0 t"],
    ] as const) {
      const rawGround = fixture("body_ground.json") as unknown as { ground: Record<string, unknown> };
      rawGround.ground.sites = [
        { letter: "A", site: "Kerwan Floor", venue: "kerwan", tenure: "open", open_block_count: 16, commons_block_count: 0, here: false, dark: false, best: "*", best_line: "", passage },
      ];
      const quarry = new QuarryStore();
      quarry.mode = "ground";
      quarry.applyGround(rawGround);
      const r = render(QuarryScreen, {
        props: {
          app: {
            quests: new QuestsStore(),
            quarry,
            needs: { kerwan: passage },
            tacsim: {
              isAboardShip: false,
              trade: {
                venueId: "ceres",
                stowage: { cargoKg: 0, cargoMaxKg: 100_000, propellantKg: fuelKg, propellantMaxKg: 80_000, provisionsCrewDays: 10, cargoLines: [] },
              },
            },
            focusComposer: vi.fn(),
            refreshQuarry: vi.fn(),
          } as unknown as GameApp,
        },
      });
      const bar = screen.getByRole("status", { name: "ground chart ship readiness" });
      expect(bar.classList.contains("warn")).toBe(true);
      expect(bar.textContent).toContain(passage);
      expect(bar.textContent).toContain(lack || "[NO PASSAGE]");
      expect(bar.textContent).not.toMatch(/burn|\/1t|RUN \+SHIP/);
      r.unmount();
    }
  });

  it("Wave D: renders 4-stage Surface Prospecting Pipeline Strip (Scan -> Sound -> Drill -> Recover) and prefills rig commands", () => {
    const raw = fixture("site_map_other.json");
    raw.site.readings = [
      { target: "B", line: "B · 120 m N — sounded rich carbon_ore pocket", family: "carbon", grade: "rich", grade_low: "rich" },
    ];
    raw.site.rigs = [
      {
        slot: 1,
        mark: "1",
        cell: [12, 12],
        charge_pct: 84,
        hopper: "2 of 6 t", hopper_kg: 2_000, hopper_capacity_kg: 6_000,
        act: null,
        leg: null,
        line: "Rig 1: on ground, charge 84 %, hopper 2 of 6 t.",
        run: null,
        queued: null,
        plan: null,
      },
    ];
    const quarry = new QuarryStore();
    quarry.applySite(raw, Date.now());
    const focusComposer = vi.fn();
    const app = { quests: new QuestsStore(), quarry, focusComposer, refreshQuarry: vi.fn() } as unknown as GameApp;

    render(QuarryScreen, { props: { app } });

    const strip = screen.getByRole("region", { name: "surface prospecting pipeline" });
    expect(strip.textContent).toContain("1. Scan");
    expect(strip.textContent).toContain("2. Sound");
    expect(strip.textContent).toContain("3. Drill");
    expect(strip.textContent).toContain("4. Recover");
    expect(strip.textContent).toContain("Hopper 2/6t");
    expect(strip.textContent).toContain("Battery 84%");

    const recoverStep = screen.getByRole("button", { name: /4\. Recover/i });
    expect(recoverStep.classList.contains("urgent")).toBe(true);
    recoverStep.click();
    expect(focusComposer).toHaveBeenCalledWith("+tv/1 recover go");

    const drillStep = screen.getByRole("button", { name: /3\. Drill/i });
    drillStep.click();
    expect(focusComposer).toHaveBeenCalledWith("+tv/1 mine go");
  });

  it("Wave M: overlays color-coded sounding pins on Site Map and renders Mining Claims & Registry portfolio", async () => {
    const raw = fixture("site_map_other.json");
    raw.site.grid = { x0: 0, y0: 0, span: 1, cell_cm: 1000 };
    raw.site.readings = [
      { target: "B", cell: [4, 5], m: 120, dir: "N", text: "B", line: "B · 120 m N — sounded rich carbon_ore pocket", family: "carbon", grade: "rich", grade_low: "rich" },
    ];
    const quarry = new QuarryStore();
    quarry.applySite(raw, Date.now());
    const [focusComposer, press] = [vi.fn(), vi.fn()];
    const app = {
      quests: new QuestsStore(),
      quarry,
      portFeeds: held(claimsWith([ownClaim("ahuna", "C", 40, 40)], { sites: [{ site: "ahuna_port", port_name: "Ahuna Flank", open_block_count: 12, commons_block_count: 2 }] })),
      press,
      focusComposer,
      refreshQuarry: vi.fn(),
    } as unknown as GameApp;

    render(QuarryScreen, { props: { app } });

    // 1. Color-coded sounding pin appears on the Site Map SVG and prefills drive on click
    const pin = screen.getByRole("button", { name: "Sounding pin B (Rich)" });
    expect(pin.getAttribute("data-yield-grade")).toBe("rich");
    await fireEvent.click(pin);
    expect(focusComposer).toHaveBeenCalledWith("+tv drive B");

    // 2. Mining Claims & Registry portfolio renders worked/floor bar + 1-click Plot / Renew / Stake Block
    const portfolio = screen.getByLabelText("mining claims portfolio");
    expect(portfolio.textContent).toContain("Block C at Ahuna Flank");
    expect(portfolio.textContent).toContain("Worked 40 of 40 t this term.");
    expect(portfolio.textContent).toContain("Nobody claims 12 open blocks and 2 common blocks.");

    within(portfolio).getByRole("button", { name: "Plot Ahuna Flank" }).click();
    expect(focusComposer).toHaveBeenCalledWith("+ship/plan ahuna");
    const renew = within(portfolio).getByRole("button", { name: "Renew" });
    await fireEvent.click(renew);
    expect(press).not.toHaveBeenCalled();
    expect(renew.textContent).toContain("Confirm: Renew block C at Ahuna Flank for one more term, for 2000.00cr");
    await fireEvent.click(renew);
    expect(press).toHaveBeenCalledWith("+claim/renew ahuna_port C go");
    within(portfolio).getByRole("button", { name: "Stake Block" }).click();
    expect(focusComposer).toHaveBeenCalledWith("+claim/stake");
  });

  it("Wave JZ: Ground Chart disables Undock buttons when ship hull is wrecked, docking, or under way", () => {
    const rawGround = fixture("body_ground.json") as unknown as {
      ground: { sites: Array<{ venue: string; site: string; passage: string | null; here?: boolean }> };
    };
    const ahuna = rawGround.ground.sites.find((s) => s.venue === "ahuna");
    if (ahuna) {
      Object.assign(ahuna, { passage: "passage 6 h 0 min at this load, burn 12 t", passage_ic_secs: 21600, passage_burn_t: 12 });
      ahuna.here = false;
    }
    const quarry = new QuarryStore();
    quarry.mode = "ground";
    quarry.applyGround(rawGround);
    const focusComposer = vi.fn();

    const makeQuarryApp = (opts: { hullPct?: number; docking?: boolean; underway?: boolean }) =>
      ({
        quests: new QuestsStore(),
        quarry,
        picture: { spaceDockingData: opts.docking ? { active: true } : null },
        tacsim: {
          isAboardShip: false,
          spaceFire: { hullPct: opts.hullPct ?? 100 },
          trade: {
            venueId: "ceres",
            voyage: opts.underway ? { status: "under_way", destination: "Stickney Yards" } : null,
            stowage: {
              cargoKg: 0,
              cargoMaxKg: 100_000,
              propellantKg: 25_000,
              propellantMaxKg: 80_000,
              provisionsCrewDays: 10,
              cargoLines: [],
            },
          },
        },
        focusComposer,
        refreshQuarry: vi.fn(),
      }) as unknown as GameApp;

    const r1 = render(QuarryScreen, { props: { app: makeQuarryApp({ hullPct: 0 }) } });
    const wreckBtns = screen.getAllByRole("button", { name: "Hull Wrecked" }) as HTMLButtonElement[];
    expect(wreckBtns.length).toBeGreaterThanOrEqual(2);
    for (const b of wreckBtns) expect(b.disabled).toBe(true);
    r1.unmount();

    const r2 = render(QuarryScreen, { props: { app: makeQuarryApp({ docking: true }) } });
    const dockBtns = screen.getAllByRole("button", { name: "Docking Active" }) as HTMLButtonElement[];
    expect(dockBtns.length).toBeGreaterThanOrEqual(2);
    for (const b of dockBtns) expect(b.disabled).toBe(true);
    r2.unmount();

    const r3 = render(QuarryScreen, { props: { app: makeQuarryApp({ underway: true }) } });
    const wayBtns = screen.getAllByRole("button", { name: "Under Way" }) as HTMLButtonElement[];
    expect(wayBtns.length).toBeGreaterThanOrEqual(2);
    for (const b of wayBtns) expect(b.disabled).toBe(true);
    r3.unmount();
  });

  it("Wave KM: Ground Chart hides Step Ashore (Refuel) & Restock CTAs when ship is wrecked, docking, or under way", () => {
    const rawGround = fixture("body_ground.json") as unknown as {
      ground: { sites: Array<{ venue: string; site: string; passage: string | null; here?: boolean }> };
    };
    const ahuna = rawGround.ground.sites.find((s) => s.venue === "ahuna");
    if (ahuna) {
      Object.assign(ahuna, { passage: "passage 6 h 0 min at this load, burn 12 t", passage_ic_secs: 21600, passage_burn_t: 12 });
      ahuna.here = false;
    }
    const quarry = new QuarryStore();
    quarry.mode = "ground";
    quarry.applyGround(rawGround);

    const makeQuarryApp = (opts: { hullPct?: number; docking?: boolean; underway?: boolean }) =>
      ({
        quests: new QuestsStore(),
        quarry,
        picture: {
          spaceMode: opts.docking ? "docking" : null,
          spaceDockingData: opts.docking ? { active: true } : null,
        },
        tacsim: {
          isAboardShip: true,
          ambient: { docked: !opts.underway, settledPad: false },
          spaceFire: { hullPct: opts.hullPct ?? 100 },
          trade: {
            venueId: "ceres",
            voyage: opts.underway ? { status: "under_way", destination: "Stickney Yards" } : null,
            stowage: {
              cargoKg: 0,
              cargoMaxKg: 100_000,
              propellantKg: 2_000,
              propellantMaxKg: 80_000,
              provisionsCrewDays: 0,
              cargoLines: [],
            },
          },
        },
        focusComposer: vi.fn(),
        refreshQuarry: vi.fn(),
      }) as unknown as GameApp;

    // Healthy docked baseline shows Step Ashore (Refuel)
    const r0 = render(QuarryScreen, { props: { app: makeQuarryApp({}) } });
    expect(screen.queryByRole("button", { name: "Step Ashore (Refuel)" })).not.toBeNull();
    r0.unmount();

    // Wrecked, docking, and under way all hide Step Ashore (Refuel) / Restock Supplies
    for (const opts of [{ hullPct: 0 }, { docking: true }, { underway: true }]) {
      const r = render(QuarryScreen, { props: { app: makeQuarryApp(opts) } });
      expect(screen.queryByRole("button", { name: "Step Ashore (Refuel)" })).toBeNull();
      expect(screen.queryByRole("button", { name: "Restock Supplies" })).toBeNull();
      r.unmount();
    }
  });

  it("Wave KY: Ground Chart disables route-plan, quest return, claim plot, and suppresses preflight restock hints when wrecked, docking, or under way", async () => {
    const rawGround = fixture("body_ground.json") as unknown as {
      ground: { sites: Array<{ venue: string; site: string; passage: string | null; here?: boolean; best?: string; best_line?: string }> };
    };
    const ahuna = rawGround.ground.sites.find((s) => s.venue === "ahuna");
    if (ahuna) {
      Object.assign(ahuna, { passage: "passage 6 h 0 min at this load, burn 12 t", passage_ic_secs: 21600, passage_burn_t: 12 });
      ahuna.here = false;
      ahuna.best = "rich carbon_ore";
      Object.assign(ahuna, { best_line: "Best: rich carbon_ore seam", best_family: "carbon", best_grade: "rich", best_grade_low: "rich" });
    }
    const quarry = new QuarryStore();
    quarry.mode = "ground";
    quarry.applyGround(rawGround);
    const focusComposer = vi.fn();

    const makeApp = (opts: {
      hullPct?: number;
      docking?: boolean;
      underway?: boolean;
      mineDone?: boolean;
      cargoQty?: number;
      storesDays?: number;
    }) =>
      ({
        quarry,
        portFeeds: held(claimsWith([ownClaim("ahuna", "C", 40, 40)])),
        picture: {
          spaceMode: opts.docking ? "docking" : null,
          spaceDockingData: opts.docking ? { active: true } : null,
        },
        quests: {
          rigBusy: () => null,
          rigBusyLine: () => null,
          rigOrder: () => ({}),
          trackedKey: "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
          trackedQuest: {
            key: "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
            title: "Surface Prospecting",
            nextRoomEntry: "room.p11_service",
          },
          active: [
            {
              key: "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
              title: "Surface Prospecting",
              nextRoomEntry: "room.p11_service",
              checkpoints: [
                {
                  id: "mine",
                  title: "Mine carbon_ore",
                  instructions: "Mine carbon_ore",
                  checked: Boolean(opts.mineDone),
                  live_ready: Boolean(opts.mineDone),
                },
              ],
            },
          ],
          surfaceMiningStatus: {
            questTitle: "Surface Prospecting",
            targetOreSlug: "carbon_ore",
            recommendedFamily: "carbon",
            scanDone: Boolean(opts.mineDone),
            soundDone: Boolean(opts.mineDone),
            mineDone: Boolean(opts.mineDone),
            recoverRig: Boolean(opts.mineDone),
            recoverCommand: "+tv/1 recover go",
          },
          activeDestinationPort: opts.mineDone
            ? { questTitle: "Surface Prospecting", portId: "ceres", portLabel: "Ceres Freeport" }
            : { questTitle: "Surface Prospecting", portId: "ahuna", portLabel: "Ahuna Flank" },
        },
        tacsim: {
          isAboardShip: true,
          ambient: { docked: !opts.underway, settledPad: false, port: "ceres" },
          spaceFire: { hullPct: opts.hullPct ?? 100 },
          trade: {
            venueId: "ceres",
            voyage: opts.underway ? { status: "departing", destination: "ahuna" } : null,
            stowage: {
              cargoKg: (opts.cargoQty ?? 0) * 1000,
              cargoMaxKg: 100_000,
              propellantKg: 2_000,
              propellantMaxKg: 80_000,
              provisionsCrewDays: opts.storesDays ?? 0,
              cargoLines: opts.cargoQty ? [{ good: "carbon_ore", label: "Carbon Ore", qty: opts.cargoQty }] : [],
            },
          },
        },
        focusComposer,
        refreshQuarry: vi.fn(),
      }) as unknown as GameApp;

    // 1. Pre-mining low stores while hull wrecked: suppresses Step ashore (+ship/leave) & Restock text, disables Plan & site row & SVG label & claim Plot
    const rWreck = render(QuarryScreen, { props: { app: makeApp({ hullPct: 0, mineDone: false, storesDays: 0 }) } });
    const pfWreck = screen.getByLabelText("quarry expedition preflight");
    expect(pfWreck.textContent).not.toContain("+ship/leave");
    expect(pfWreck.textContent).not.toContain("Restock ");
    expect(pfWreck.textContent).toContain("Hull wrecked — restock unavailable");

    const planBtn = screen.getByRole("button", { name: /Plan: Ahuna Flank/i }) as HTMLButtonElement;
    expect(planBtn.disabled).toBe(true);
    const portfolio = screen.getByLabelText("mining claims portfolio");
    const claimPlotBtn = within(portfolio).getByRole("button", { name: "Plot Ahuna Flank" }) as HTMLButtonElement;
    expect(claimPlotBtn.disabled).toBe(true);
    const siteRowBtns = document.querySelectorAll<HTMLButtonElement>(".side button.row");
    expect(siteRowBtns.length).toBeGreaterThan(0);
    for (const btn of siteRowBtns) expect(btn.disabled).toBe(true);
    const svgSite = document.querySelector("svg text[role='button']") as Element;
    expect(svgSite?.getAttribute("aria-disabled")).toBe("true");
    await fireEvent.click(svgSite);
    expect(focusComposer).not.toHaveBeenCalled();
    rWreck.unmount();

    // 2. Under way / departing also suppresses expedition preflight Step ashore / Restock copy
    const rWay = render(QuarryScreen, { props: { app: makeApp({ underway: true, mineDone: false, storesDays: 0 }) } });
    const pfWay = screen.getByLabelText("quarry expedition preflight");
    expect(pfWay.textContent).not.toContain("+ship/leave");
    expect(pfWay.textContent).not.toContain("Restock ");
    expect(pfWay.textContent).toContain("Under way — restock unavailable");
    rWay.unmount();

    // 3. Stowed ore during active 6-DOF docking disables Return: Ceres Freeport & action bar Sail → Ceres Freeport
    const rDock = render(QuarryScreen, { props: { app: makeApp({ docking: true, mineDone: true, cargoQty: 2, storesDays: 10 }) } });
    const retBtn = screen.getByRole("button", { name: /Return: Ceres Freeport/i }) as HTMLButtonElement;
    expect(retBtn.disabled).toBe(true);
    const bar = screen.getByLabelText("surface rig action bar");
    expect(bar.textContent).toContain("Ore Stowed · Docking Active");
    const sailBtn = within(bar).getByRole("button", { name: /Sail → Ceres Freeport/i }) as HTMLButtonElement;
    expect(sailBtn.disabled).toBe(true);
    await fireEvent.click(sailBtn);
    expect(focusComposer).not.toHaveBeenCalled();
    rDock.unmount();
  });

  it("Wave LV: multi-port cargo payout selection, rig hopper-full and low-battery alerts, and 1-click drive to nearest rich pocket", async () => {
    const rawSite = fixture("site_map_other.json");
    rawSite.site.family = "carbon";
    rawSite.site.rigs = [
      {
        slot: 1,
        mark: "1",
        cell: [128, 128],
        charge_pct: 20,
        hopper: "6 of 6 t", hopper_kg: 6_000, hopper_capacity_kg: 6_000,
        act: null,
        leg: null,
        line: "Rig 1: on ground, charge 20 %, hopper 6 of 6 t.",
      },
    ];
    rawSite.site.readings = [
      { target: "A", cell: [128, 131], m: 30, dir: "N", line: "A · 30 m N — lean carbon_ore trace", family: "carbon", grade: "lean", grade_low: "lean" },
      { target: "C", cell: [134, 134], m: 80, dir: "NE", line: "C · 80 m NE — rich carbon_ore pocket", family: "carbon", grade: "rich", grade_low: "rich" },
    ];
    const quarry = new QuarryStore();
    quarry.applySite(rawSite, Date.now());
    const focusComposer = vi.fn();

    const makeSiteApp = (hullPct = 100) =>
      ({
        quests: new QuestsStore(),
        quarry,
        picture: { spaceMode: null, spaceDockingData: null },
        tacsim: {
          spaceFire: { hullPct },
          trade: {
            venueId: "",
            voyage: null,
            marketBulletins: {
              publishedIcDay: 20,
              publishedIcSecs: 1_728_000,
              ageIcHours: 1,
              cadence: "daily",
              byGood: {
                carbon_ore: [
                  { venue: "ceres", portId: "ceres", portName: "Ceres Freeport", bestBidMinor: 5000, bestBidText: "50.00cr", bidQty: 200, bestAskMinor: null, bestAskText: null, askQty: 0, isCurrentPort: false },
                  { venue: "stickney", portId: "stickney", portName: "Stickney Yards", bestBidMinor: 6000, bestBidText: "60.00cr", bidQty: 200, bestAskMinor: null, bestAskText: null, askQty: 0, isCurrentPort: false },
                  { venue: "titan", portId: "titan", portName: "Ligeia Terminal", bestBidMinor: 12000, bestBidText: "120.00cr", bidQty: 200, bestAskMinor: null, bestAskText: null, askQty: 0, isCurrentPort: false },
                ],
              },
            },
            stowage: {
              cargoKg: 4000,
              cargoMaxKg: 100_000,
              cargoL: 4800,
              cargoMaxL: 120_000,
              propellantKg: 40_000,
              propellantMaxKg: 80_000,
              provisionsCrewDays: 20,
              provisionsMaxCrewDays: 120,
              cargoLines: [
                { good: "tacsim:carbon_ore", label: "Carbon Ore", qty: 4, unit: "t", massKg: 4000 },
              ],
            },
          },
        },
        focusComposer,
        refreshQuarry: vi.fn(),
      }) as unknown as GameApp;

    const r1 = render(QuarryScreen, { props: { app: makeSiteApp(100) } });

    // 1. Pipeline strip surfaces Hopper Full + Low Battery alerts and ranks Rich Pocket (C) over closer lean (A)
    const pipe = screen.getByRole("region", { name: "surface prospecting pipeline" });
    expect(pipe.textContent).toContain("Hopper Full — Unload/Recover");
    expect(pipe.textContent).toContain("Low Battery (20%) — Return to Pad");
    const driveNearestBtn = screen.getByRole("button", { name: "drive to nearest ore pocket" });
    expect(driveNearestBtn.textContent).toContain("Drive Rich Pocket (80m NE)");
    await fireEvent.click(driveNearestBtn);
    expect(focusComposer).toHaveBeenCalledWith("+tv/1 drive C");

    // 2. Sandbox payout bar shows Titan (Ligeia Terminal, 480cr) and warns to recover rig while hopper has 6t
    const sandboxBar = screen.getByLabelText("sandbox prospector cargo return");
    expect(sandboxBar.textContent).toContain("Est. ~480cr at Ligeia Terminal");
    expect(sandboxBar.textContent).toContain("Rig Hopper: 6t — recover rig before undocking");
    await fireEvent.click(within(sandboxBar).getByRole("button", { name: "Recover Rig" }));
    expect(focusComposer).toHaveBeenCalledWith("+tv/1 recover go");
    r1.unmount();

    // 3. After recovering rig (hopper empty, charge 100%), Return: Ligeia Terminal prefills +ship/plan titan
    rawSite.site.rigs = [
      {
        slot: 1,
        mark: "1",
        cell: [128, 128],
        charge_pct: 100,
        hopper: "empty", hopper_kg: 0, hopper_capacity_kg: 6_000,
        act: null,
        leg: null,
        line: "Rig 1: in the bay, charge 100 %, hopper empty.",
      },
    ];
    quarry.applySite(rawSite, Date.now());
    focusComposer.mockClear();

    const r2 = render(QuarryScreen, { props: { app: makeSiteApp(100) } });
    const sandboxReady = screen.getByLabelText("sandbox prospector cargo return");
    const returnBtn = within(sandboxReady).getByRole("button", { name: "Return: Ligeia Terminal" }) as HTMLButtonElement;
    expect(returnBtn.disabled).toBe(false);
    await fireEvent.click(returnBtn);
    expect(focusComposer).toHaveBeenCalledWith("+ship/plan titan");
    r2.unmount();

    // 4. Wrecked hull disables sandbox Return button
    const rWreck = render(QuarryScreen, { props: { app: makeSiteApp(0) } });
    const sandboxWreck = screen.getByLabelText("sandbox prospector cargo return");
    const wreckBtn = within(sandboxWreck).getByRole("button", { name: "Hull Wrecked" }) as HTMLButtonElement;
    expect(wreckBtn.disabled).toBe(true);
    rWreck.unmount();
  });

  it("Wave LY: ground chart wash family ore market value, round-trip fuel check, and All/Open/Rich site filters", async () => {
    const rawGround = fixture("body_ground.json") as unknown as {
      ground: {
        family: string;
        family_word: string;
        sites: Array<{
          letter: string;
          site: string;
          venue: string;
          tenure: string;
          passage: string | null;
          here?: boolean;
          best?: string;
          best_line?: string;
          [figure: string]: unknown;
        }>;
      };
    };
    rawGround.ground.family = "carbon";
    rawGround.ground.family_word = "carbon";
    rawGround.ground.sites = [
      {
        letter: "A",
        site: "Ahuna Flank",
        venue: "ahuna",
        tenure: "open ground", open_block_count: 16, commons_block_count: 0,
        passage: "passage 4 h 0 min at this load, burn 8 t", passage_ic_secs: 14400, passage_burn_t: 8,
        here: false,
        best: "*",
        best_line: "Rich carbon_ore pocket", best_family: "carbon", best_grade: "rich", best_grade_low: "rich",
      },
      {
        letter: "B",
        site: "Occator Lease",
        venue: "occator",
        tenure: "claimed", open_block_count: 0, commons_block_count: 0,
        passage: "passage 2 h 0 min at this load, burn 3 t", passage_ic_secs: 7200, passage_burn_t: 3,
        here: false,
        best: "+",
        best_line: "Fair carbon_ore seam", best_family: "carbon", best_grade: "fair", best_grade_low: "fair",
      },
      {
        letter: "C",
        site: "Kerwan Floor",
        venue: "kerwan",
        tenure: "open commons", open_block_count: 16, commons_block_count: 0,
        passage: "passage 3 h 0 min at this load, burn 4 t", passage_ic_secs: 10800, passage_burn_t: 4,
        here: false,
        best: "-",
        best_line: "Lean carbon_ore trace", best_family: "carbon", best_grade: "lean", best_grade_low: "lean",
      },
    ];
    const quarry = new QuarryStore();
    quarry.mode = "ground";
    quarry.applyGround(rawGround);

    const app = {
      quests: new QuestsStore(),
      quarry,
      picture: { spaceMode: null, spaceDockingData: null },
      tacsim: {
        isAboardShip: false,
        spaceFire: { hullPct: 100 },
        trade: {
          venueId: "ceres",
          voyage: null,
          marketBulletins: {
            publishedIcDay: 24,
            publishedIcSecs: 2_073_600,
            ageIcHours: 2,
            cadence: "daily",
            byGood: {
              carbon_ore: [
                { venue: "titan", portId: "titan", portName: "Ligeia Terminal", bestBidMinor: 11_000, bestBidText: "110.00cr", bidQty: 500, bestAskMinor: null, bestAskText: null, askQty: 0, isCurrentPort: false },
              ],
            },
          },
          stowage: {
            cargoKg: 10_000,
            cargoMaxKg: 100_000,
            cargoL: 12_000,
            cargoMaxL: 120_000,
            propellantKg: 10_000,
            propellantMaxKg: 80_000,
            provisionsCrewDays: 15,
            provisionsMaxCrewDays: 120,
            cargoLines: [],
          },
        },
      },
      focusComposer: vi.fn(),
      refreshQuarry: vi.fn(),
    } as unknown as GameApp;

    const r = render(QuarryScreen, { props: { app } });

    // 1. Wash market bar displays Carbon Ore daily bulletin bid (110.00 Cr/t at Ligeia Terminal) & Free Hold (90t) full-load value (9,900.00 Cr)
    const washBar = screen.getByLabelText("wash family ore market");
    expect(washBar.textContent).toContain("Carbon Ore");
    expect(washBar.textContent).toContain("110.00 Cr/t");
    expect(washBar.textContent).toContain("Ligeia Terminal");
    expect(washBar.textContent).toContain("Free Hold (90t)");
    expect(washBar.textContent).toContain("9,900.00 Cr");

    // 2. The ship's own passage is the server's answer
    const shipBar = screen.getByLabelText("ground chart ship readiness");
    expect(shipBar.textContent).toContain("Fuel 10/2 t");

    // 3. Site filter chips filter All (3) -> Open (2) -> Rich (1: Ahuna Flank)
    const filterGroup = screen.getByRole("group", { name: "ground site filters" });
    expect(document.querySelectorAll(".side button.row").length).toBe(3);

    await fireEvent.click(within(filterGroup).getByRole("button", { name: "Open" }));
    expect(document.querySelectorAll(".side button.row").length).toBe(2);
    expect([...document.querySelectorAll(".side button.row")].some((row) => row.textContent?.includes("Occator Lease"))).toBe(false);

    await fireEvent.click(within(filterGroup).getByRole("button", { name: "Rich" }));
    expect(document.querySelectorAll(".side button.row").length).toBe(1);
    expect(document.querySelector(".side")?.textContent).toContain("Ahuna Flank");

    await fireEvent.click(within(filterGroup).getByRole("button", { name: "All" }));
    expect(document.querySelectorAll(".side button.row").length).toBe(3);
    r.unmount();
  });

  it("Wave MC: shows multi-rig fleet vitals, inactive-rig switch alert, per-rig unload/recover buttons, and claim renewal urgency CTA", async () => {
    const rawSite = fixture("site_map_other.json") as { site: Record<string, unknown> };
    rawSite.site.addressed = 1;
    rawSite.site.rigs = [
      {
        slot: 1,
        mark: "#1",
        cell: [2, 2],
        charge_pct: 80,
        hopper: "2 of 6 t", hopper_kg: 2_000, hopper_capacity_kg: 6_000,
        act: null,
        leg: null,
        line: "1  #1  bat 80%  hopper 2 of 6 t",
        run: null,
        queued: null,
        plan: null,
      },
      {
        slot: 2,
        mark: "#2",
        cell: [4, 4],
        charge_pct: 18,
        hopper: "6 of 6 t", hopper_kg: 6_000, hopper_capacity_kg: 6_000,
        act: null,
        leg: null,
        line: "2  #2  bat 18%  hopper 6 of 6 t",
        run: null,
        queued: null,
        plan: null,
      },
      {
        slot: 3,
        mark: "#3",
        cell: null,
        charge_pct: 100,
        hopper: "4 of 6 t", hopper_kg: 4_000, hopper_capacity_kg: 6_000,
        act: null,
        leg: null,
        line: "3  #3  bat 100%  hopper 4 of 6 t",
        run: null,
        queued: null,
        plan: null,
      },
    ];
    const quarry = new QuarryStore();
    quarry.mode = "site";
    quarry.rig = 1;
    quarry.applySite(rawSite, Date.now());

    const [focusComposer, press] = [vi.fn(), vi.fn()];
    const refreshQuarry = vi.fn();
    const app = {
      quests: new QuestsStore(),
      quarry,
      portFeeds: held(claimsWith([ownClaim("kerwan", "A", 15, 40), ownClaim("ahuna", "C", 40, 40)]), { "#3": "bay" }),
      press,
      focusComposer,
      refreshQuarry,
    } as unknown as GameApp;

    const r = render(QuarryScreen, { props: { app } });

    // 1. Left rig fleet shows per-rig Battery & Hopper pills + Recover for on-ground Rig 2 and Unload ONLY for in-bay Rig 3 (B-95)
    const rigsCol = document.querySelector(".rigs") as HTMLElement;
    expect(rigsCol.textContent).toContain("Bat 80%");
    expect(rigsCol.textContent).toContain("Hopper 2/6t");
    expect(rigsCol.textContent).toContain("Bat 18%");
    expect(rigsCol.textContent).toContain("Hopper 6/6t");
    await fireEvent.click(within(rigsCol).getByRole("button", { name: "Unload" }));
    expect(focusComposer).toHaveBeenCalledWith("+tv/3 unload go");
    await fireEvent.click(within(rigsCol).getByRole("button", { name: "Recover" }));
    expect(focusComposer).toHaveBeenCalledWith("+tv/2 recover go");

    // 2. Inactive Rig 2 alert appears inside pipeline strip and 1-click switches selected rig to 2
    const switchAlert = screen.getByRole("button", { name: "switch to rig 2 alert" });
    expect(switchAlert.textContent).toContain("Rig #2: Hopper Full · Low Battery — Switch");
    await fireEvent.click(switchAlert);
    expect(quarry.rig).toBe(2);
    expect(refreshQuarry).toHaveBeenCalled();

    // 3. The claims say why one cannot be renewed yet, and the bar offers the one that can
    const claims = screen.getByLabelText("mining claims portfolio");
    expect(claims.textContent).toContain("worked 15 of 40 t this term");
    const ready = within(claims).getByRole("button", { name: "Renew Ready (Blk C)" });
    await fireEvent.click(ready);
    await fireEvent.click(ready);
    expect(press).toHaveBeenCalledWith("+claim/renew ahuna_port C go");
    r.unmount();
  });

  it("Wave MI: Site Map shows live ore market valuation, hopper & hold estimates, per-reading market badges, and 1-click Drive Top Value pocket", async () => {
    const rawSite = fixture("site_map_other.json") as { site: Record<string, unknown> };
    rawSite.site.family = "strategic";
    rawSite.site.addressed = 1;
    rawSite.site.rigs = [
      {
        slot: 1,
        mark: "#1",
        cell: [2, 2],
        charge_pct: 90,
        hopper: "4 of 6 t", hopper_kg: 4_000, hopper_capacity_kg: 6_000,
        act: null,
        leg: null,
        line: "1  #1  bat 90%  hopper 4 of 6 t",
        run: null,
        queued: null,
        plan: null,
      },
    ];
    rawSite.site.readings = [
      { target: "A", cell: [2, 5], m: 30, dir: "N", line: "A · 30 m N — rich carbon_ore pocket", family: "carbon", grade: "rich", grade_low: "rich" },
      { target: "B", cell: [6, 6], m: 90, dir: "NE", line: "B · 90 m NE — fair strategic_ore pocket", family: "strategic", grade: "fair", grade_low: "fair" },
    ];
    const quarry = new QuarryStore();
    quarry.mode = "site";
    quarry.rig = 1;
    quarry.applySite(rawSite, Date.now());
    const focusComposer = vi.fn();
    const app = {
      quarry,
      quests: new QuestsStore(),
      focusComposer,
      refreshQuarry: vi.fn(),
      tacsim: {
        ambient: { docked: false, settledPad: true, port: "occator", ownStowage: null, stowage: null },
        trade: {
          stowage: {
            cargoKg: 10_000,
            cargoMaxKg: 86_000,
            cargoL: 4_000,
            cargoMaxL: 120_000,
            propellantKg: 50_000,
            propellantMaxKg: 80_000,
            provisionsCrewDays: 30,
            provisionsMaxCrewDays: 120,
            cargoLines: [],
          },
          marketBulletins: {
            publishedIcDay: 33,
            publishedIcSecs: 2_851_200,
            ageIcHours: 1,
            cadence: "daily",
            byGood: {
              strategic_ore: [
                { venue: "stickney", portId: "stickney", portName: "Stickney Yards", bestBidMinor: 82_000, bestBidText: "820.00cr", bidQty: 150, bestAskMinor: null, bestAskText: null, askQty: 0, isCurrentPort: false },
              ],
              carbon_ore: [
                { venue: "ceres", portId: "ceres", portName: "Ceres Freeport", bestBidMinor: 6_500, bestBidText: "65.00cr", bidQty: 250, bestAskMinor: null, bestAskText: null, askQty: 0, isCurrentPort: false },
              ],
            },
          },
        },
      },
    } as unknown as GameApp;

    const r = render(QuarryScreen, { props: { app } });

    // 1. Site ore market bar displays Strategic Ore 820cr/t @ Stickney Yards, 4t Hopper (~3280cr), and 76t Free Hold (~62320cr)
    const marketBar = screen.getByRole("status", { name: "site ore market value" });
    expect(marketBar.textContent).toContain("Strategic Ore · 820cr/t @ Stickney Yards");
    expect(marketBar.textContent).toContain("Hopper (4t): ~3280cr");
    expect(marketBar.textContent).toContain("Free Hold (76t): ~62320cr");

    // 2. Per-reading market badges reflect each reading's distinct ore value
    expect(document.body.textContent).toContain("Carbon Ore 65cr/t @ Ceres Freeport");
    expect(document.body.textContent).toContain("Strategic Ore 820cr/t @ Stickney Yards");

    // 3. Drive Top Value button targets higher-value fair Strategic Ore pocket B over rich Carbon Ore pocket A
    const topValBtn = screen.getByRole("button", { name: "drive to highest value ore pocket" });
    expect(topValBtn.textContent).toContain("Drive Top Value (Strategic Ore · 820cr/t)");
    await fireEvent.click(topValBtn);
    expect(focusComposer).toHaveBeenCalledWith("+tv/1 drive B");
    r.unmount();
  });

  it("Wave MN: Ground Chart ranks sites by ore market yield & fuel efficiency, toggles Best Yield sort, and provides guarded 1-click Plan Best", async () => {
    const rawGround = fixture("body_ground.json") as unknown as {
      ground: Record<string, unknown>;
    };
    rawGround.ground.family = "carbon";
    rawGround.ground.family_word = "carbon";
    rawGround.ground.sites = [
      {
        letter: "A",
        site: "Freeport Commons",
        entry: "ceres:commons",
        venue: "commons",
        lat_mdeg: 10_000,
        lon_mdeg: 20_000,
        survey: "open",
        tenure: "open", open_block_count: 16, commons_block_count: 0,
        passage: "12h, burn 4t", passage_ic_secs: 43200, passage_burn_t: 4,
        here: false,
        best: "*",
        dark: false,
        best_line: "carbon ore — rich", best_family: "carbon", best_grade: "rich", best_grade_low: "rich",
      },
      {
        letter: "B",
        site: "Occator Ridge",
        entry: "ceres:occator",
        venue: "occator",
        lat_mdeg: 25_000,
        lon_mdeg: 40_000,
        survey: "open",
        tenure: "open", open_block_count: 16, commons_block_count: 0,
        passage: "1d, burn 10t", passage_ic_secs: 86400, passage_burn_t: 10,
        here: false,
        best: "+",
        dark: false,
        best_line: "strategic ore — fair", best_family: "strategic", best_grade: "fair", best_grade_low: "fair",
      },
    ];

    const quarry = new QuarryStore();
    quarry.mode = "ground";
    quarry.applyGround(rawGround);
    const focusComposer = vi.fn();
    const app = {
      quarry,
      focusComposer,
      quests: new QuestsStore(),
      picture: { spaceMode: null, spaceDockingData: null },
      tacsim: {
        isAboardShip: true,
        spaceFire: { hullPct: 96 },
        ambient: {
          docked: true,
          settledPad: false,
          ownStowage: {
            cargoKg: 20_000,
            cargoMaxKg: 100_000,
            propellantKg: 40_000,
            propellantMaxKg: 80_000,
            provisionsCrewDays: 30,
            cargoLines: [],
          },
        },
        trade: {
          venueId: "ceres",
          voyage: null,
          marketBulletins: {
            publishedIcDay: 36,
            publishedIcSecs: 3_110_400,
            ageIcHours: 1,
            cadence: "daily",
            byGood: {
              strategic_ore: [
                { venue: "stickney", portId: "stickney", portName: "Stickney Yards", bestBidMinor: 80_000, bestBidText: "800.00cr", bidQty: 200, bestAskMinor: null, bestAskText: null, askQty: 0, isCurrentPort: false },
              ],
              carbon_ore: [
                { venue: "ceres", portId: "ceres", portName: "Ceres Freeport", bestBidMinor: 6_500, bestBidText: "65.00cr", bidQty: 300, bestAskMinor: null, bestAskText: null, askQty: 0, isCurrentPort: true },
              ],
            },
          },
        },
      },
    } as unknown as GameApp;

    const r = render(QuarryScreen, { props: { app } });

    // 1. Best Ground Yield banner highlights Occator Ridge (Strategic Ore · 800cr/t · ~64000cr hold · 6400cr/fuel t)
    const bestBar = screen.getByRole("status", { name: "best ground yield site" });
    expect(bestBar.textContent).toContain("Best Yield Site: Occator Ridge");
    expect(bestBar.textContent).toContain("Strategic Ore · 800cr/t · ~64000cr hold · 6400cr/fuel t");
    const planBestBtn = within(bestBar).getByRole("button", { name: "Plan Best: Occator Ridge" }) as HTMLButtonElement;
    expect(planBestBtn.disabled).toBe(false);
    await fireEvent.click(planBestBtn);
    expect(focusComposer).toHaveBeenCalledWith("+ship/plan occator");

    // 2. Default order starts with Freeport Commons; toggling Best Yield promotes Occator Ridge to row 0 with Best Yield & cr/fuel t badges
    const initialRows = [...document.querySelectorAll(".side button.row")];
    expect(initialRows[0]?.textContent).toContain("Freeport Commons");
    const filterGroup = screen.getByRole("group", { name: "ground site filters" });
    await fireEvent.click(within(filterGroup).getByRole("button", { name: "Best Yield" }));
    const sortedRows = [...document.querySelectorAll(".side button.row")];
    expect(sortedRows[0]?.textContent).toContain("Best Yield");
    expect(sortedRows[0]?.textContent).toContain("Occator Ridge");
    expect(document.querySelector(".side")?.textContent).toContain("800cr/t · 6400cr/fuel t");

    r.unmount();

    // 3. Wrecked hull disables Plan Best button
    const wreckedApp = {
      ...app,
      tacsim: {
        ...app.tacsim,
        spaceFire: { hullPct: 0 },
      },
    } as unknown as GameApp;
    const r2 = render(QuarryScreen, { props: { app: wreckedApp } });
    const wreckedBar = screen.getByRole("status", { name: "best ground yield site" });
    const wreckedBtn = wreckedBar.querySelector("button.best-site-plan-btn") as HTMLButtonElement;
    expect(wreckedBtn.disabled).toBe(true);
    expect(wreckedBtn.textContent).toContain("Hull Wrecked");
    r2.unmount();
  });

  it("Wave MS: Site Map shows fleet hopper extraction estimator, guards drill on full hopper/low battery, and summarizes claims work floor value", async () => {
    const rawSite = fixture("site_map_other.json") as { site: Record<string, unknown> };
    rawSite.site.family = "strategic";
    rawSite.site.addressed = 1;
    rawSite.site.rigs = [
      { slot: 1, mark: "#1", cell: [2, 2], charge_pct: 80, hopper: "2 of 6 t", hopper_kg: 2_000, hopper_capacity_kg: 6_000, act: null, leg: null, line: "1  #1  bat 80%  hopper 2 of 6 t", run: null, queued: null, plan: null },
      { slot: 2, mark: "#2", cell: [4, 4], charge_pct: 18, hopper: "6 of 6 t", hopper_kg: 6_000, hopper_capacity_kg: 6_000, act: null, leg: null, line: "2  #2  bat 18%  hopper 6 of 6 t", run: null, queued: null, plan: null },
    ];
    rawSite.site.readings = [
      { target: "A", cell: [3, 3], m: 40, dir: "NE", line: "A  40m NE  strategic_ore fair pocket", family: "strategic", grade: "fair", grade_low: "fair" },
    ];

    const makeSiteApp = (selectedSlot: number) => {
      rawSite.site.addressed = selectedSlot;
      const quarry = new QuarryStore();
      quarry.applySite(rawSite, Date.now());
      const focusComposer = vi.fn();
      const app = {
        quarry,
        portFeeds: held(claimsWith([ownClaim("kerwan", "A", 15, 40), ownClaim("ahuna", "C", 40, 40)])),
        focusComposer,
        quests: new QuestsStore(),
        picture: { spaceMode: null, spaceDockingData: null },
        tacsim: {
          isAboardShip: false,
          spaceFire: { hullPct: 100 },
          ambient: {
            docked: true,
            settledPad: true,
            ownStowage: {
              cargoKg: 20_000,
              cargoMaxKg: 100_000,
              propellantKg: 50_000,
              propellantMaxKg: 80_000,
              provisionsCrewDays: 30,
              cargoLines: [],
            },
          },
          trade: {
            venueId: "ceres",
            voyage: null,
            marketBulletins: {
              publishedIcDay: 42,
              publishedIcSecs: 3_628_800,
              ageIcHours: 1,
              cadence: "daily",
              byGood: {
                strategic_ore: [
                  { venue: "stickney", portId: "stickney", portName: "Stickney Yards", bestBidMinor: 80_000, bestBidText: "800.00cr", bidQty: 5, bestAskMinor: null, bestAskText: null, askQty: 0, isCurrentPort: false },
                ],
              },
            },
          },
        },
      } as unknown as GameApp;
      return { app, focusComposer };
    };

    // 1. Healthy Rig 1 selected: the bid takes 5 t: Fleet Hoppers 8/12t (~4000cr) · ~12 loads to fill 80t hold; Mine & Core/Drill enabled; Claims Summary shows 25t (~4000cr)
    const healthy = makeSiteApp(1);
    const r1 = render(QuarryScreen, { props: { app: healthy.app } });
    const fleetEst = screen.getByRole("status", { name: "fleet extraction estimator" });
    expect(fleetEst.textContent).toContain("Fleet Hoppers: 8/12t (~4000cr) · ~12 loads to fill 80t hold");
    const mineBtn1 = screen.getByRole("button", { name: "Mine" }) as HTMLButtonElement;
    expect(mineBtn1.disabled).toBe(false);
    const claimsSummary = screen.getByRole("status", { name: "mining claims work summary" });
    expect(claimsSummary.textContent).toContain("2 claims · 1 renew ready · 25t work floor left (~4000cr)");
    r1.unmount();

    // 2. Full-hopper / low-battery Rig 2 selected: disables per-reading Mine & Core / Drill action slot
    const blocked = makeSiteApp(2);
    const r2 = render(QuarryScreen, { props: { app: blocked.app } });
    const mineBtn2 = screen.getByRole("button", { name: "Mine" }) as HTMLButtonElement;
    expect(mineBtn2.disabled).toBe(true);
    const drillSlotBtn = document.querySelector('button[data-slot="3"]') as HTMLButtonElement;
    expect(drillSlotBtn.disabled).toBe(true);
    r2.unmount();
  });

  it("Wave MU: Site Map offers Auto-Fill Plan builder, live Clear Plan, and guarded Stop Run controls", async () => {
    const makeApp = (rigSpec: Record<string, unknown>, readings: Record<string, unknown>[]) => {
      const rawSite = fixture("site_map_other.json") as { site: Record<string, unknown> };
      rawSite.site.family = "strategic";
      rawSite.site.addressed = 1;
      rawSite.site.rigs = [rigSpec];
      rawSite.site.readings = readings;
      const quarry = new QuarryStore();
      quarry.applySite(rawSite, Date.now());
      const focusComposer = vi.fn();
      const app = {
        quarry,
        focusComposer,
        quests: new QuestsStore(),
        picture: { spaceMode: null, spaceDockingData: null },
        tacsim: {
          isAboardShip: false,
          spaceFire: { hullPct: 100 },
          ambient: { docked: true, settledPad: true },
          trade: { venueId: "ceres", voyage: null },
        },
      } as unknown as GameApp;
      return { app, focusComposer };
    };

    // 1. Healthy rig with sounded pockets -> Auto-Fill Plan prefills +tv/1 plan A,B family=strategic go
    const s1 = makeApp(
      { slot: 1, mark: "#1", cell: [2, 2], charge_pct: 85, hopper: "1 of 6 t", hopper_kg: 1_000, hopper_capacity_kg: 6_000, act: null, leg: null, line: "1  #1  bat 85%  hopper 1 of 6 t", run: null, queued: null, plan: null },
      [
        { target: "A", cell: [3, 3], m: 30, dir: "NE", line: "A  30m NE  strategic_ore rich pocket", family: "strategic", grade: "rich", grade_low: "rich" },
        { target: "B", cell: [4, 4], m: 50, dir: "E", line: "B  50m E  strategic_ore fair pocket", family: "strategic", grade: "fair", grade_low: "fair" },
      ],
    );
    const r1 = render(QuarryScreen, { props: { app: s1.app } });
    const autoGroup1 = screen.getByRole("group", { name: "surface automation controls" });
    const autoFillBtn = autoGroup1.querySelector("button.sp-auto-btn.ready") as HTMLButtonElement;
    expect(autoFillBtn.disabled).toBe(false);
    expect(autoFillBtn.textContent).toContain("Auto-Fill Plan (A,B)");
    await fireEvent.click(autoFillBtn);
    expect(s1.focusComposer).toHaveBeenCalledWith("+tv/1 plan A,B family=strategic go");
    r1.unmount();

    // 2. Active run (2/5) + live fill plan (3/9) -> Clear Plan & Stop Run prefill canonical commands
    const s2 = makeApp(
      {
        slot: 1,
        mark: "#1",
        cell: [3, 3],
        charge_pct: 70,
        hopper: "3 of 6 t", hopper_kg: 3_000, hopper_capacity_kg: 6_000,
        act: null,
        leg: null,
        line: "1  #1  bat 70%  hopper 3 of 6 t",
        run: { addr: "A", ore: "strategic_ore", k: 2, cycles: 5, due_ic: 100, stop: false, blind: false, text: "Drilling A (2/5)" },
        queued: null,
        plan: { no: 1, state: "live", step: 3, steps: 9, next: ["mine", "recover"], deadline_ic: 500, end: null, text: "Plan #1 live (3/9)" },
      },
      [],
    );
    const r2 = render(QuarryScreen, { props: { app: s2.app } });
    const autoGroup2 = screen.getByRole("group", { name: "surface automation controls" });
    const clearPlanBtn = autoGroup2.querySelector("button.sp-auto-btn.warn") as HTMLButtonElement;
    expect(clearPlanBtn.textContent).toContain("Clear Plan (3/9)");
    await fireEvent.click(clearPlanBtn);
    expect(s2.focusComposer).toHaveBeenCalledWith("+tv/1 plan clear");

    const stopRunBtn = autoGroup2.querySelector("button.sp-auto-btn.danger") as HTMLButtonElement;
    expect(stopRunBtn.disabled).toBe(false);
    expect(stopRunBtn.textContent).toContain("Stop Run (2/5)");
    await fireEvent.click(stopRunBtn);
    expect(s2.focusComposer).toHaveBeenCalledWith("+tv/1 mine stop");
    r2.unmount();

    // 3. Review B-144: Stopping run disables Stop Run; 15% low battery keeps Auto-Fill Plan enabled (server has no 25% floor)
    const s3 = makeApp(
      {
        slot: 1,
        mark: "#1",
        cell: [3, 3],
        charge_pct: 15,
        hopper: "3 of 6 t", hopper_kg: 3_000, hopper_capacity_kg: 6_000,
        act: null,
        leg: null,
        line: "1  #1  bat 15%  hopper 3 of 6 t",
        run: { addr: "A", ore: "strategic_ore", k: 2, cycles: 5, due_ic: 100, stop: true, blind: false, text: "Stopping A (2/5)" },
        queued: null,
        plan: null,
      },
      [{ target: "A", cell: [3, 3], m: 30, dir: "NE", line: "A  30m NE  strategic_ore rich pocket", family: "strategic", grade: "rich", grade_low: "rich" }],
    );
    const r3 = render(QuarryScreen, { props: { app: s3.app } });
    const autoGroup3 = screen.getByRole("group", { name: "surface automation controls" });
    expect((autoGroup3.querySelector("button.sp-auto-btn.ready") as HTMLButtonElement).disabled).toBe(false);
    const stoppingBtn = autoGroup3.querySelector("button.sp-auto-btn.danger") as HTMLButtonElement;
    expect(stoppingBtn.disabled).toBe(true);
    expect(stoppingBtn.textContent).toContain("Stopping... (2/5)");
    r3.unmount();
  });

  it("Wave MW: Site Map exposes In Bay Launch Rig control (+tv/N launch go) and grounded Dump Spoil control (+tv/N dump go)", async () => {
    const makeRigApp = (rigSpec: Record<string, unknown>, readings: Record<string, unknown>[]) => {
      const rawSite = fixture("site_map_other.json") as { site: Record<string, unknown> };
      rawSite.site.family = "strategic";
      rawSite.site.addressed = 1;
      rawSite.site.rigs = [rigSpec];
      rawSite.site.readings = readings;
      const quarry = new QuarryStore();
      quarry.applySite(rawSite, Date.now());
      const focusComposer = vi.fn();
      const app = {
        quarry,
        portFeeds: held(claimsWith([]), { "#1": "bay" }),
        focusComposer,
        quests: new QuestsStore(),
        picture: { spaceMode: null, spaceDockingData: null },
        tacsim: {
          isAboardShip: false,
          spaceFire: { hullPct: 100 },
          ambient: { docked: true, settledPad: true },
          trade: { venueId: "ceres", voyage: null },
        },
      } as unknown as GameApp;
      return { app, focusComposer };
    };

    // 1. Rig cradled in Vehicle Bay (cell: null) -> shows In Bay + Launch Rig #1 prefilling +tv/1 launch go and hides Auto-Fill Plan
    const bay = makeRigApp(
      { slot: 1, mark: "#1", cell: null, charge_pct: 100, hopper: "0 of 6 t", hopper_kg: 0, hopper_capacity_kg: 6_000, act: null, leg: null, line: "1  #1  in bay", run: null, queued: null, plan: null },
      [{ target: "A", cell: [3, 3], m: 30, dir: "NE", line: "A  30m NE  strategic_ore rich pocket", family: "strategic", grade: "rich", grade_low: "rich" }],
    );
    const r1 = render(QuarryScreen, { props: { app: bay.app } });
    const autoGroup1 = screen.getByRole("group", { name: "surface automation controls" });
    const launchBtn = autoGroup1.querySelector("button.sp-auto-btn.launch") as HTMLButtonElement;
    expect(launchBtn.textContent).toContain("Launch Rig #1");
    expect(autoGroup1.querySelector("button.sp-auto-btn.ready")).toBeNull();
    await fireEvent.click(launchBtn);
    expect(bay.focusComposer).toHaveBeenCalledWith("+tv/1 launch go");
    r1.unmount();

    // 2. Review B-142: Rig deployed on ground with 4/6t hopper -> shows Dump Spoil (4t) prefilling bare `+tv/1 dump` preview
    const ground = makeRigApp(
      { slot: 1, mark: "#1", cell: [3, 3], charge_pct: 80, hopper: "4 of 6 t", hopper_kg: 4_000, hopper_capacity_kg: 6_000, act: null, leg: null, line: "1  #1  bat 80%  hopper 4 of 6 t", run: null, queued: null, plan: null },
      [],
    );
    const r2 = render(QuarryScreen, { props: { app: ground.app } });
    const autoGroup2 = screen.getByRole("group", { name: "surface automation controls" });
    expect(autoGroup2.querySelector("button.sp-auto-btn.launch")).toBeNull();
    const dumpBtn = autoGroup2.querySelector("button.sp-auto-btn.dump") as HTMLButtonElement;
    expect(dumpBtn.textContent).toContain("Dump Spoil (4t)");
    await fireEvent.click(dumpBtn);
    expect(ground.focusComposer).toHaveBeenCalledWith("+tv/1 dump");
    r2.unmount();
  });

  it("Wave MZ: Ground Chart shows multi-family wash price matrix and 1-click Best Wash switcher", async () => {
    const rawGround = fixture("body_ground.json") as unknown as {
      ground: {
        family: string;
        family_word: string;
        families: string[];
        sites: Array<{ venue: string; site: string; letter: string; best: string | null; best_line: string; here?: boolean }>;
      };
    };
    rawGround.ground.family = "volatiles";
    rawGround.ground.family_word = "volatiles";
    rawGround.ground.families = ["volatiles", "metals", "carbon", "strategic"];

    const quarry = new QuarryStore();
    quarry.mode = "ground";
    quarry.family = "volatiles";
    quarry.applyGround(rawGround);

    const refreshQuarry = vi.fn();
    const focusComposer = vi.fn();
    const app = {
      quarry,
      focusComposer,
      refreshQuarry,
      quests: new QuestsStore(),
      picture: { spaceMode: null, spaceDockingData: null },
      tacsim: {
        isAboardShip: false,
        spaceFire: { hullPct: 100 },
        ambient: { docked: true, settledPad: false },
        trade: {
          venueId: "ceres",
          voyage: null,
          stowage: {
            cargoKg: 20000,
            cargoMaxKg: 100000,
            cargoL: 10000,
            cargoMaxL: 80000,
            propellantKg: 60000,
            propellantMaxKg: 80000,
            provisionsCrewDays: 40,
            provisionsMaxCrewDays: 120,
            cargoLines: [],
          },
          marketBulletins: {
            byGood: {
              ice_ore: [{ portId: "ceres", portName: "Ceres Freeport", bestBidMinor: 4500, bestBidText: "45.00cr", bidQty: 200 }],
              metal_ore: [{ portId: "ceres", portName: "Ceres Freeport", bestBidMinor: 18000, bestBidText: "180.00cr", bidQty: 150 }],
              carbon_ore: [{ portId: "stickney", portName: "Stickney Yards", bestBidMinor: 12000, bestBidText: "120.00cr", bidQty: 180 }],
              strategic_ore: [{ portId: "stickney", portName: "Stickney Yards", bestBidMinor: 84000, bestBidText: "840.00cr", bidQty: 60 }],
            },
          },
        },
      },
    } as unknown as GameApp;

    const r1 = render(QuarryScreen, { props: { app } });

    // 1. Wash family price matrix strip renders all 4 families with live bids and marks Strategic as Best
    const famGroup = screen.getByRole("group", { name: "mineral wash families" });
    expect(famGroup.textContent).toContain("Volatiles");
    expect(famGroup.textContent).toContain("45cr/t");
    expect(famGroup.textContent).toContain("Metals");
    expect(famGroup.textContent).toContain("180cr/t");
    expect(famGroup.textContent).toContain("Carbon");
    expect(famGroup.textContent).toContain("120cr/t");
    expect(famGroup.textContent).toContain("Strategic");
    expect(famGroup.textContent).toContain("840cr/t");
    expect(famGroup.textContent).toContain("Best");

    // 2. Wash market bar offers 1-click Best Wash switcher (+795cr/t over volatiles)
    const bestWashBtn = screen.getByRole("button", { name: /Best Wash: Strategic \(\+795cr\/t\)/i });
    await fireEvent.click(bestWashBtn);
    expect(quarry.family).toBe("strategic");
    expect(refreshQuarry).toHaveBeenCalledTimes(1);
    r1.unmount();

    // 3. Once switched to Strategic, wash market bar confirms Top Paying Wash and hides Best Wash button
    rawGround.ground.family = "strategic";
    rawGround.ground.family_word = "strategic";
    quarry.applyGround(rawGround);
    const r2 = render(QuarryScreen, { props: { app } });
    expect(screen.queryByRole("button", { name: /Best Wash:/i })).toBeNull();
    expect(screen.getByRole("status", { name: "wash family ore market" }).textContent).toContain("Top Paying Wash");
    r2.unmount();

    // 4. A family whose ore no port bids for keeps its button, without a price
    (app.tacsim.trade.marketBulletins!.byGood as Record<string, unknown>).metal_ore = [];
    const r3 = render(QuarryScreen, { props: { app } });
    await fireEvent.click(screen.getByRole("button", { name: "Metals no bid now" }));
    expect(quarry.family).toBe("metals");
    r3.unmount();
  });

  it("Wave NC: Multi-rig Site Map surfaces Fleet Triage posture and priority 1-click Recover > Unload > Launch CTA", async () => {
    const makeFleetApp = (rigs: Record<string, unknown>[]) => {
      const rawSite = fixture("site_map_other.json") as { site: Record<string, unknown> };
      rawSite.site.family = "strategic";
      rawSite.site.addressed = 1;
      rawSite.site.rigs = rigs;
      rawSite.site.readings = [];
      const quarry = new QuarryStore();
      quarry.applySite(rawSite, Date.now());
      const focusComposer = vi.fn();
      const app = {
        quarry,
        portFeeds: held(claimsWith([]), { "#3": "bay", "#4": "bay" }),
        focusComposer,
        refreshQuarry: vi.fn(),
        quests: new QuestsStore(),
        picture: { spaceMode: null, spaceDockingData: null },
        tacsim: {
          isAboardShip: false,
          spaceFire: { hullPct: 100 },
          ambient: { docked: true, settledPad: true },
          trade: { venueId: "ceres", voyage: null },
        },
      } as unknown as GameApp;
      return { app, focusComposer };
    };

    // 1. 4-rig fleet: Low-battery Rig #3 wins priority triage over Full Rig #2 and Bay Rig #4
    const s1 = makeFleetApp([
      { slot: 1, mark: "#1", cell: [2, 2], charge_pct: 85, hopper: "2 of 6 t", hopper_kg: 2_000, hopper_capacity_kg: 6_000, act: null, leg: null, line: "1 #1 ok", run: { addr: "A", ore: "strategic_ore", k: 1, cycles: 4, due_ic: 100, stop: false, blind: false, text: "Drilling A" }, queued: null, plan: null },
      { slot: 2, mark: "#2", cell: [4, 4], charge_pct: 60, hopper: "6 of 6 t", hopper_kg: 6_000, hopper_capacity_kg: 6_000, act: null, leg: null, line: "2 #2 full", run: null, queued: null, plan: null },
      { slot: 3, mark: "#3", cell: [6, 6], charge_pct: 15, hopper: "1 of 6 t", hopper_kg: 1_000, hopper_capacity_kg: 6_000, act: null, leg: null, line: "3 #3 low", run: null, queued: null, plan: null },
      { slot: 4, mark: "#4", cell: null, charge_pct: 100, hopper: "0 of 6 t", hopper_kg: 0, hopper_capacity_kg: 6_000, act: null, leg: null, line: "4 #4 bay", run: null, queued: null, plan: null },
    ]);
    const r1 = render(QuarryScreen, { props: { app: s1.app } });
    const bar1 = screen.getByRole("status", { name: "surface fleet triage" });
    expect(bar1.textContent).toContain("Fleet (4): 3 On Ground · 1 In Bay · 1 Drilling · 1 Full · 1 Low Bat");
    await fireEvent.click(within(bar1).getByRole("button", { name: "Recover Rig #3 (15%)" }));
    expect(s1.focusComposer).toHaveBeenCalledWith("+tv/3 recover go");
    r1.unmount();

    // 2. Review B-95: Without low-battery rig, Full Rig #2 on the ground surfaces Recover Rig #2 (6t) -> +tv/2 recover go
    const s2 = makeFleetApp([
      { slot: 1, mark: "#1", cell: [2, 2], charge_pct: 85, hopper: "2 of 6 t", hopper_kg: 2_000, hopper_capacity_kg: 6_000, act: null, leg: null, line: "1 #1 ok", run: null, queued: null, plan: null },
      { slot: 2, mark: "#2", cell: [4, 4], charge_pct: 60, hopper: "6 of 6 t", hopper_kg: 6_000, hopper_capacity_kg: 6_000, act: null, leg: null, line: "2 #2 full", run: null, queued: null, plan: null },
      { slot: 3, mark: "#3", cell: null, charge_pct: 100, hopper: "0 of 6 t", hopper_kg: 0, hopper_capacity_kg: 6_000, act: null, leg: null, line: "3 #3 bay", run: null, queued: null, plan: null },
    ]);
    const r2 = render(QuarryScreen, { props: { app: s2.app } });
    const bar2 = screen.getByRole("status", { name: "surface fleet triage" });
    await fireEvent.click(within(bar2).getByRole("button", { name: "Recover Rig #2 (6t)" }));
    expect(s2.focusComposer).toHaveBeenCalledWith("+tv/2 recover go");
    r2.unmount();

    // 2b. Rig in bay with ore surfaces Unload Rig #3 (4t) -> +tv/3 unload go
    const s2b = makeFleetApp([
      { slot: 1, mark: "#1", cell: [2, 2], charge_pct: 85, hopper: "2 of 6 t", hopper_kg: 2_000, hopper_capacity_kg: 6_000, act: null, leg: null, line: "1 #1 ok", run: null, queued: null, plan: null },
      { slot: 3, mark: "#3", cell: null, charge_pct: 100, hopper: "4 of 6 t", hopper_kg: 4_000, hopper_capacity_kg: 6_000, act: null, leg: null, line: "3 #3 bay loaded", run: null, queued: null, plan: null },
    ]);
    const r2b = render(QuarryScreen, { props: { app: s2b.app } });
    const bar2b = screen.getByRole("status", { name: "surface fleet triage" });
    await fireEvent.click(within(bar2b).getByRole("button", { name: "Unload Rig #3 (4t)" }));
    expect(s2b.focusComposer).toHaveBeenCalledWith("+tv/3 unload go");
    r2b.unmount();

    // 3. Only bay rig remaining -> Launch Rig #3 (In Bay) prefills +tv/3 launch go
    const s3 = makeFleetApp([
      { slot: 1, mark: "#1", cell: [2, 2], charge_pct: 85, hopper: "2 of 6 t", hopper_kg: 2_000, hopper_capacity_kg: 6_000, act: null, leg: null, line: "1 #1 ok", run: null, queued: null, plan: null },
      { slot: 3, mark: "#3", cell: null, charge_pct: 100, hopper: "0 of 6 t", hopper_kg: 0, hopper_capacity_kg: 6_000, act: null, leg: null, line: "3 #3 bay", run: null, queued: null, plan: null },
    ]);
    const r3 = render(QuarryScreen, { props: { app: s3.app } });
    const bar3 = screen.getByRole("status", { name: "surface fleet triage" });
    await fireEvent.click(within(bar3).getByRole("button", { name: "Launch Rig #3 (In Bay)" }));
    expect(s3.focusComposer).toHaveBeenCalledWith("+tv/3 launch go");
    r3.unmount();

    // 4. All rigs deployed & healthy -> All Clear with no triage button
    const s4 = makeFleetApp([
      { slot: 1, mark: "#1", cell: [2, 2], charge_pct: 85, hopper: "2 of 6 t", hopper_kg: 2_000, hopper_capacity_kg: 6_000, act: null, leg: null, line: "1 #1 ok", run: null, queued: null, plan: null },
      { slot: 2, mark: "#2", cell: [4, 4], charge_pct: 70, hopper: "1 of 6 t", hopper_kg: 1_000, hopper_capacity_kg: 6_000, act: null, leg: null, line: "2 #2 ok", run: null, queued: null, plan: null },
    ]);
    const r4 = render(QuarryScreen, { props: { app: s4.app } });
    const bar4 = screen.getByRole("status", { name: "surface fleet triage" });
    expect(bar4.textContent).toContain("All Clear");
    expect(within(bar4).queryByRole("button")).toBeNull();
    r4.unmount();
  });

  it("Wave NH: Site Map summarizes pocket yield portfolio, ranks Auto-Fill Plan Rich-first, and filters readings & pins by yield", async () => {
    const rawSite = fixture("site_map_other.json") as { site: Record<string, unknown> };
    rawSite.site.family = "strategic";
    rawSite.site.addressed = 1;
    rawSite.site.rigs = [
      { slot: 1, mark: "#1", cell: [2, 2], charge_pct: 90, hopper: "0 of 6 t", hopper_kg: 0, hopper_capacity_kg: 6_000, act: null, leg: null, line: "1 #1 ok", run: null, queued: null, plan: null },
    ];
    rawSite.site.readings = [
      { target: "A", cell: [1, 1], m: 380, dir: "SW", line: "A  380m SW  strategic_ore trace", family: "strategic", grade: "lean", grade_low: "lean" },
      { target: "B", cell: [2, 3], m: 190, dir: "N", line: "B  190m N   strategic_ore lean", family: "strategic", grade: "lean", grade_low: "lean" },
      { target: "E", cell: [3, 4], m: 110, dir: "NW", line: "E  110m NW  strategic_ore fair", family: "strategic", grade: "fair", grade_low: "fair" },
      { target: "D", cell: [5, 5], m: 140, dir: "E", line: "D  140m E   strategic_ore rich", family: "strategic", grade: "rich", grade_low: "rich" },
      { target: "C", cell: [4, 4], m: 80, dir: "NE", line: "C  80m NE   strategic_ore rich", family: "strategic", grade: "rich", grade_low: "rich" },
    ];
    const quarry = new QuarryStore();
    quarry.applySite(rawSite, Date.now());
    const focusComposer = vi.fn();
    const app = {
      quarry,
      focusComposer,
      refreshQuarry: vi.fn(),
      quests: new QuestsStore(),
      picture: { spaceMode: null, spaceDockingData: null },
      tacsim: {
        isAboardShip: false,
        spaceFire: { hullPct: 100 },
        ambient: { docked: true, settledPad: true },
        trade: { venueId: "ceres", voyage: null },
      },
    } as unknown as GameApp;

    const r = render(QuarryScreen, { props: { app } });

    // 1. Portfolio summary shows yield grade counts and nearest Rich pocket C (80m NE)
    const portfolioBar = screen.getByRole("status", { name: "site pocket portfolio summary" });
    expect(portfolioBar.textContent).toContain("Pockets (5): 2 Rich · 1 Fair · 2 Lean · Top: C (80m NE)");

    // 2. All mode ranks Auto-Fill Plan Rich > Fair > Lean, the nearer first (C,D,E,B)
    const autoGroup = screen.getByRole("group", { name: "surface automation controls" });
    const autoBtn = autoGroup.querySelector("button.sp-auto-btn.ready") as HTMLButtonElement;
    expect(autoBtn.textContent).toContain("Auto-Fill Plan (C,D,E,B)");

    // 3. Clicking Rich+ (3) filters out the lean A and B from readings and narrows Auto-Fill Plan to C,D,E
    const filterGroup = screen.getByRole("group", { name: "filter site readings by yield" });
    await fireEvent.click(within(filterGroup).getByRole("button", { name: "Rich+ (3)" }));
    expect(r.container.textContent).toContain("C  80m NE");
    expect(r.container.textContent).toContain("E  110m NW");
    expect(r.container.textContent).not.toContain("A  380m SW");
    expect(r.container.textContent).not.toContain("B  190m N");
    expect(autoBtn.textContent).toContain("Auto-Fill Plan (C,D,E)");

    // 4. Clicking Rich (2) shows ONLY rich veins C & D and prefills +tv/1 plan C,D family=strategic go
    await fireEvent.click(within(filterGroup).getByRole("button", { name: "Rich (2)" }));
    expect(r.container.textContent).toContain("C  80m NE");
    expect(r.container.textContent).toContain("D  140m E");
    expect(r.container.textContent).not.toContain("E  110m NW");
    expect(autoBtn.textContent).toContain("Auto-Fill Plan (C,D)");
    await fireEvent.click(autoBtn);
    expect(focusComposer).toHaveBeenCalledWith("+tv/1 plan C,D family=strategic go");
    r.unmount();
  });

  it("B-130: a field cannot join a route plan, and the queue does not follow the player to another rig", async () => {
    const rawSite = fixture("site_map_other.json") as { site: Record<string, unknown> };
    const rig = (slot: number) => ({ slot, mark: `#${slot}`, cell: [2, slot], charge_pct: 90, hopper: "0 of 6 t", hopper_kg: 0, hopper_capacity_kg: 6_000, act: null, leg: null, line: `${slot} ok`, run: null, queued: null, plan: null });
    rawSite.site.addressed = 1;
    rawSite.site.rigs = [rig(1), rig(2)];
    rawSite.site.readings = [
      { target: "C117", cell: [4, 4], m: 80, dir: "NE", line: "C117  80m NE   strategic_ore rich", family: "strategic", grade: "rich", grade_low: "rich" },
      { target: "C-NW", cell: [5, 5], m: 140, dir: "E", line: "C-NW  140m E   strategic_ore rich", family: "strategic", grade: "rich", grade_low: "rich" },
    ];
    const quarry = new QuarryStore();
    quarry.applySite(rawSite, Date.now());
    const app = {
      quarry,
      focusComposer: vi.fn(),
      refreshQuarry: vi.fn(),
      quests: new QuestsStore(),
      picture: { spaceMode: null, spaceDockingData: null },
      tacsim: {
        isAboardShip: false,
        spaceFire: { hullPct: 100 },
        ambient: { docked: true, settledPad: true },
        trade: { venueId: "ceres", voyage: null },
      },
    } as unknown as GameApp;
    render(QuarryScreen, { props: { app } });
    const plan = screen.getAllByRole("button", { name: "+Plan" });
    expect(plan).toHaveLength(1);
    // B-345: Mine names the reading beside it. A field has no address, so its row has no Mine.
    await fireEvent.click(screen.getByRole("button", { name: "Mine" }));
    expect(app.focusComposer).toHaveBeenLastCalledWith("+tv/1 plan C117 family=metals go");
    await fireEvent.click(plan[0]!);
    expect(screen.getByLabelText("queued surface route plan").textContent).toContain("Plan (1): C117");
    quarry.stepRig();
    await tick();
    expect(screen.queryByLabelText("queued surface route plan")).toBeNull();
  });

  it("Wave NN: Claims portfolio steps multi-claim Renew Ready, adds Work Floor navigator guarded while under way, and requires 2-click Release confirmation", async () => {
    const makeClaimsApp = (underWay: boolean) => {
      const rawSite = fixture("site_map_other.json") as { site: Record<string, unknown> };
      rawSite.site.family = "carbon";
      rawSite.site.addressed = 1;
      rawSite.site.rigs = [
        { slot: 1, mark: "#1", cell: [2, 2], charge_pct: 90, hopper: "0 of 6 t", hopper_kg: 0, hopper_capacity_kg: 6_000, act: null, leg: null, line: "1 #1 ok", run: null, queued: null, plan: null },
      ];
      rawSite.site.readings = [];
      const quarry = new QuarryStore();
      quarry.applySite(rawSite, Date.now());
      const [focusComposer, press] = [vi.fn(), vi.fn()];
      const app = {
        quarry,
        portFeeds: held(claimsWith([ownClaim("kerwan", "A", 15, 40), ownClaim("ahuna", "C", 40, 40), ownClaim("occator", "B", 45, 40)])),
        press,
        focusComposer,
        refreshQuarry: vi.fn(),
        quests: new QuestsStore(),
        picture: { spaceMode: null, spaceDockingData: null },
        tacsim: {
          isAboardShip: false,
          spaceFire: { hullPct: 100 },
          ambient: { docked: !underWay, settledPad: !underWay },
          trade: {
            venueId: "ceres",
            voyage: underWay
              ? { status: "under_way", destination: "stickney", leg: 1, legs: 1, etaIcDays: "1.5" }
              : null,
          },
        },
      } as unknown as GameApp;
      return { app, focusComposer, press };
    };

    // 1. Multi-claim Renew Ready steps through both renewable claims (1/2 -> 2/2)
    const s1 = makeClaimsApp(false);
    const r1 = render(QuarryScreen, { props: { app: s1.app } });
    const claims = screen.getByLabelText("mining claims portfolio");

    const renewBtn1 = within(claims).getByRole("button", { name: "Renew Ready (1/2: Blk C)" });
    await fireEvent.click(renewBtn1);
    expect(s1.press).not.toHaveBeenCalled();
    await fireEvent.click(renewBtn1);
    expect(s1.press).toHaveBeenCalledWith("+claim/renew ahuna_port C go");

    const renewBtn2 = within(claims).getByRole("button", { name: "Renew Ready (2/2: Blk B)" });
    await fireEvent.click(renewBtn2);
    await fireEvent.click(renewBtn2);
    expect(s1.press).toHaveBeenCalledWith("+claim/renew occator_port B go");

    // 2. Work Floor navigator targets Kerwan Floor block A (-25t) and prefills canonical venue `+ship/plan kerwan` (B-96)
    s1.focusComposer.mockClear();
    const workBtn = within(claims).getByRole("button", { name: "Work Floor (Blk A · -25t)" }) as HTMLButtonElement;
    expect(workBtn.disabled).toBe(false);
    await fireEvent.click(workBtn);
    expect(s1.focusComposer).toHaveBeenCalledWith("+ship/plan kerwan");

    // 3. 2-click Release confirmation guard on Kerwan Floor block A: click 1 arms Confirm Release and sends nothing; click 2 sends +claim/release
    s1.press.mockClear();
    const kerwan = within(claims).getByRole("group", { name: "Block A at Kerwan Floor" });
    const relBtn = within(kerwan).getByRole("button", { name: "Release" });
    await fireEvent.click(relBtn);
    expect(s1.press).not.toHaveBeenCalled();
    expect(relBtn.textContent).toContain("Confirm: Release block A at Kerwan Floor: the claim ends now");
    await fireEvent.click(relBtn);
    expect(s1.press).toHaveBeenCalledWith("+claim/release kerwan_port A go");
    r1.unmount();

    // 4. Under way voyage disables Work Floor navigator cleanly
    const s2 = makeClaimsApp(true);
    const r2 = render(QuarryScreen, { props: { app: s2.app } });
    const claims2 = screen.getByLabelText("mining claims portfolio");
    const workBtn2 = within(claims2).getByRole("button", { name: "Work Floor (Blk A · -25t)" }) as HTMLButtonElement;
    expect(workBtn2.disabled).toBe(true);
    r2.unmount();
  });

  it("Wave NQ: Ground Chart adds My Claims site filter chip and per-site My Claim work-floor/renew badges", async () => {
    const rawGround = fixture("body_ground.json") as unknown as { ground: Record<string, unknown> };
    rawGround.ground.sites = [
      { letter: "A", site: "Ahuna Flank", venue: "ahuna", tenure: "claimed", open_block_count: 0, commons_block_count: 0, here: false, dark: false, best: "*", best_line: "Rich carbon pocket", best_family: "carbon", best_grade: "rich", best_grade_low: "rich", passage: "passage 2 h 0 min, burn 4 t", passage_ic_secs: 7200, passage_burn_t: 4 },
      { letter: "B", site: "Occator Crater", venue: "occator", tenure: "open", open_block_count: 16, commons_block_count: 0, here: false, dark: false, best: "+", best_line: "Fair carbon pocket", best_family: "carbon", best_grade: "fair", best_grade_low: "fair", passage: "passage 3 h 0 min, burn 5 t", passage_ic_secs: 10800, passage_burn_t: 5 },
      { letter: "C", site: "Kerwan Floor", venue: "kerwan", tenure: "claimed", open_block_count: 0, commons_block_count: 0, here: false, dark: false, best: "-", best_line: "Lean carbon pocket", best_family: "carbon", best_grade: "lean", best_grade_low: "lean", passage: "passage 4 h 0 min, burn 6 t", passage_ic_secs: 14400, passage_burn_t: 6 },
    ];
    const quarry = new QuarryStore();
    quarry.mode = "ground";
    quarry.applyGround(rawGround);
    const focusComposer = vi.fn();
    const app = {
      quarry,
      portFeeds: held(claimsWith([ownClaim("ahuna", "C", 40, 40), ownClaim("kerwan", "A", 15, 40)])),
      focusComposer,
      refreshQuarry: vi.fn(),
      quests: new QuestsStore(),
      picture: { spaceMode: null, spaceDockingData: null },
      tacsim: {
        isAboardShip: false,
        spaceFire: { hullPct: 100 },
        ambient: { docked: true, settledPad: true },
        trade: { venueId: "ceres", voyage: null },
      },
    } as unknown as GameApp;

    const r = render(QuarryScreen, { props: { app } });
    const filters = screen.getByRole("group", { name: "ground site filters" });

    // 1. All filter shows My Claims (2) chip and per-site My Claim badges on Ahuna Flank (Renew Ready) & Kerwan Floor (-25t)
    const myClaimsBtn = within(filters).getByRole("button", { name: "My Claims (2)" });
    expect(r.container.textContent).toContain("My Claim: Blk C · Renew Ready");
    expect(r.container.textContent).toContain("My Claim: Blk A · -25t");

    // 2. Clicking My Claims (2) filters site rows to ONLY Ahuna Flank & Kerwan Floor (excluding Occator Crater)
    await fireEvent.click(myClaimsBtn);
    const siteButtons = Array.from(r.container.querySelectorAll("button.row")).map((el) => el.textContent ?? "");
    expect(siteButtons.length).toBe(2);
    expect(siteButtons.some((t) => t.includes("Ahuna Flank"))).toBe(true);
    expect(siteButtons.some((t) => t.includes("Kerwan Floor"))).toBe(true);
    expect(siteButtons.some((t) => t.includes("Occator Crater"))).toBe(false);
    r.unmount();
  });

  it("Review PR 3: B-62 filters field targets out of Auto-Fill Plan, B-95 skips busy rigs, and B-97 labels 1-way vs laden return honestly", async () => {
    // 1. B-62: Real site_map with field scans (`C-NW`, `B-SE-NE`) and pocket soundings (`A1`, `D4`)
    const rawSite = fixture("site_map_other.json") as { site: Record<string, unknown> };
    rawSite.site.family = "metals";
    rawSite.site.addressed = 1;
    rawSite.site.rigs = [
      {
        slot: 1,
        mark: "#1",
        cell: [2, 2],
        charge_pct: 15,
        hopper: "6 of 6 t", hopper_kg: 6_000, hopper_capacity_kg: 6_000,
        act: null,
        leg: null,
        line: "1 #1 busy",
        run: { addr: "A", ore: "metal_ore", k: 1, cycles: 4, due_ic: 100, stop: false, blind: false, text: "Drilling A" },
        queued: null,
        plan: null,
      },
      {
        slot: 2,
        mark: "#2",
        cell: [4, 4],
        charge_pct: 70,
        hopper: "6 of 6 t", hopper_kg: 6_000, hopper_capacity_kg: 6_000,
        act: null,
        leg: null,
        line: "2 #2 full idle",
        run: null,
        queued: null,
        plan: null,
      },
    ];
    rawSite.site.readings = [
      { target: "C-NW", m: 120, dir: "NW", line: "Rich metals scan field", family: "metals", grade: "rich", grade_low: "rich" },
      { target: "B-SE-NE", m: 150, dir: "SE", line: "Rich metals scan field", family: "metals", grade: "rich", grade_low: "rich" },
      { target: "A1", m: 300, dir: "N", line: "Fair metals pocket", family: "metals", grade: "fair", grade_low: "fair" },
      { target: "D4", m: 220, dir: "E", line: "Rich metals pocket", family: "metals", grade: "rich", grade_low: "rich" },
    ];
    const quarry = new QuarryStore();
    quarry.mode = "site";
    quarry.rig = 2;
    quarry.applySite(rawSite, Date.now());
    const focusComposer = vi.fn();
    const app = {
      quarry,
      focusComposer,
      refreshQuarry: vi.fn(),
      quests: new QuestsStore(),
      picture: { spaceMode: null, spaceDockingData: null },
      tacsim: {
        isAboardShip: false,
        spaceFire: { hullPct: 100 },
        ambient: { docked: true, settledPad: true },
        trade: { venueId: "ceres", voyage: null },
      },
    } as unknown as GameApp;

    const r = render(QuarryScreen, { props: { app } });
    // Auto-Fill Plan must include ONLY pocket addresses D4,A1 (never C-NW or B-SE-NE)
    const autoBtn = screen.getByRole("button", { name: /Auto-Fill Plan/i });
    expect(autoBtn.textContent).toContain("D4,A1");
    expect(autoBtn.textContent).not.toContain("C-NW");
    expect(autoBtn.textContent).not.toContain("B-SE-NE");
    await fireEvent.click(autoBtn);
    expect(focusComposer).toHaveBeenCalledWith("+tv/2 plan D4,A1 family=metals go");

    // B-95: Busy Rig #1 (even with 15% low bat) is skipped by triage in favor of idle full Rig #2
    const bar = screen.getByRole("status", { name: "surface fleet triage" });
    await fireEvent.click(within(bar).getByRole("button", { name: "Recover Rig #2 (6t)" }));
    expect(focusComposer).toHaveBeenCalledWith("+tv/2 recover go");
    r.unmount();

    // 2. B-97: Ground preflight with plenty of fuel shows the estimated round-trip burn and clears neither way
    const rawGround = fixture("body_ground.json") as unknown as { ground: Record<string, unknown> };
    rawGround.ground.sites = [
      { letter: "A", site: "Kerwan Floor", venue: "kerwan", tenure: "open", open_block_count: 16, commons_block_count: 0, here: false, dark: false, best: "*", best_line: "Rich metals pocket", best_family: "metals", best_grade: "rich", best_grade_low: "rich", passage: "passage 2 h 0 min, burn 4 t", passage_ic_secs: 7200, passage_burn_t: 4 },
    ];
    const qg = new QuarryStore();
    qg.mode = "ground";
    qg.applyGround(rawGround);
    const appG = {
      quarry: qg,
      focusComposer: vi.fn(),
      refreshQuarry: vi.fn(),
      quests: new QuestsStore(),
      picture: { spaceMode: null, spaceDockingData: null },
      tacsim: {
        isAboardShip: false,
        spaceFire: { hullPct: 100 },
        ambient: { docked: true, settledPad: true },
        trade: {
          venueId: "ceres",
          voyage: null,
          stowage: {
            cargoKg: 0,
            cargoMaxKg: 100_000,
            cargoL: 0,
            cargoMaxL: 100_000,
            propellantKg: 20_000,
            propellantMaxKg: 40_000,
            provisionsCrewDays: 10,
            provisionsMaxCrewDays: 60,
            cargoLines: [],
          },
        },
      },
    } as unknown as GameApp;
    const rg = render(QuarryScreen, { props: { app: appG } });
    const shipBar = screen.getByLabelText("ground chart ship readiness");
    expect(shipBar.textContent).toContain("Fuel 20/2 t");
    expect(shipBar.textContent).not.toMatch(/\bOK\b/);
    rg.unmount();
  });

  it("Review PR 4: B-142 labels Away rigs accurately without Launch/Unload and B-144 includes empty hoppers in fleet totals", () => {
    const rawSite = fixture("site_map_other.json") as { site: Record<string, unknown> };
    rawSite.site.family = "metals";
    rawSite.site.addressed = 1;
    rawSite.site.rigs = [
      {
        slot: 1,
        mark: "#1",
        cell: [2, 2],
        charge_pct: 80,
        hopper: "2 of 6 t", hopper_kg: 2_000, hopper_capacity_kg: 6_000,
        act: null,
        leg: null,
        line: "Rig 1: (2, 2), charge 80 %, hopper 2 of 6 t.",
        run: null,
        queued: null,
        plan: null,
      },
      {
        slot: 2,
        mark: "#2",
        cell: null,
        charge_pct: 90,
        hopper: "empty", hopper_kg: 0, hopper_capacity_kg: 6_000,
        act: null,
        leg: null,
        line: "Rig 2: away, charge 90 %, hopper empty.",
        run: null,
        queued: null,
        plan: null,
      },
    ];
    rawSite.site.readings = [];
    const quarry = new QuarryStore();
    quarry.mode = "site";
    quarry.rig = 2;
    quarry.applySite(rawSite, Date.now());
    const app = {
      quarry,
      portFeeds: held(claimsWith([]), { "#1": "ground", "#2": "away" }),
      focusComposer: vi.fn(),
      refreshQuarry: vi.fn(),
      quests: new QuestsStore(),
      picture: { spaceMode: null, spaceDockingData: null },
      tacsim: {
        isAboardShip: false,
        spaceFire: { hullPct: 100 },
        ambient: { docked: true, settledPad: true },
        trade: { venueId: "ceres", voyage: null },
      },
    } as unknown as GameApp;

    const r = render(QuarryScreen, { props: { app } });
    const rigsCol = document.querySelector(".rigs") as HTMLElement;
    expect(rigsCol.textContent).toContain("Away");
    expect(rigsCol.textContent).not.toContain("In Bay");
    expect(within(rigsCol).queryByRole("button", { name: "Launch" })).toBeNull();
    // Fleet triage ignores Away rig (no Bay launch suggested) -> All Clear
    const bar = screen.getByRole("status", { name: "surface fleet triage" });
    expect(bar.textContent).toContain("All Clear");
    // B-144: Empty rig hopper ("empty") stays in fleet capacity total: 2/12t (not 2/6t!)
    const fleetExt = screen.getByLabelText("fleet extraction estimator");
    expect(fleetExt.textContent).toContain("2/12t");
    r.unmount();
  });
});

describe("the quarry on the pad of a landing site", () => {
  /** The screen with `done` steps of the mining quest, a pocket of carbon some way off, and rig 1 out. */
  function onPad(done: number, act: string | null = null, cargo: object[] = [], toast = vi.fn(), portFeeds?: GameApp["portFeeds"]) {
    const quests = new QuestsStore();
    const steps = ["scan_landing_site", "sound_mineral_pocket", "mine_carbon_ore"];
    quests.applyFrame({
      schema: 1,
      active: [{ key: "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining", title: "Mine", next_room_entry: "room.c07_exchange", checkpoints: steps.map((id, at) => ({ id, title: id, live_ready: at < done })) }],
    });
    quests.observeShip(true, { docked: true, settledPad: true, rigs: [{ slot: 1, state: "out" }] });
    const raw = fixture("site_map_other.json");
    raw.site.addressed = 1;
    raw.site.family_word = "carbon";
    raw.site.readings = [{ target: "C117", m: 90, line: "C117", family: "carbon", grade: "rich", cell: [21, 12] }];
    raw.site.rigs = [{ slot: 1, mark: "1", cell: [12, 12], charge_pct: 84, doing: act && { kind: act, started_ic: 0, due_ic: 9 }, leg: null, line: "Rig 1: at work.", run: null, queued: null, plan: null }];
    const quarry = new QuarryStore();
    quarry.applySite(raw, Date.now());
    quests.observeSite(quarry.site!.site);
    const focusComposer = vi.fn();
    const stowage = { cargoKg: 0, propellantKg: 5000, provisionsCrewDays: 10, cargoLines: cargo };
    const tacsim = { isAboardShip: true, ambient: { docked: true, settledPad: true, port: "ahuna_port" }, trade: { stowage } };
    render(QuarryScreen, { props: { app: { quarry, quests, tacsim, focusComposer, toast, refreshQuarry: vi.fn(), ...(portFeeds && { portFeeds }) } as unknown as GameApp } });
    return focusComposer;
  }
  const lit = () => [...document.querySelectorAll(".sp-step.active")].map((it) => it.textContent?.trim());
  const bar = () => screen.getByRole("toolbar");

  it("has the act of the pad first in the bar, and nothing else is next", () => {
    const focusComposer = onPad(2);
    const [first, ...rest] = within(bar()).getAllByRole("button");
    expect(first!.textContent).toMatch(/Drive to C117.*Next/s);
    expect(rest.filter((it) => /Next/.test(it.textContent ?? ""))).toEqual([]);
    expect(lit()).toEqual([]);
    first!.click();
    expect(focusComposer).toHaveBeenCalledWith("+tv/1 drive C117 go");
  });

  it("says that a field is open here, and turns off what waits until it settles", () => {
    const at = (port: string): GameApp["portFeeds"] =>
      heldFeeds(
        { "port.operations/open_fields": list({ ordinal: 1, site: "ahuna_port", port_name: "Ahuna Flank" }) },
        { aboard_docked_port_name: port },
      );
    const says = "Field 1 is being fought on Ahuna Flank. Surface work there waits until it settles.";
    const toast = vi.fn();
    const focusComposer = onPad(2, null, [], toast, at("Ahuna Flank"));
    expect(screen.getByRole("status", { name: "open field" }).textContent).toBe(says);
    const button = (name: RegExp) => within(bar()).getByRole<HTMLButtonElement>("button", { name });
    for (const name of [/Sound Pocket/, /Core \/ Drill/, /Unload Hopper/]) {
      expect(button(name).disabled).toBe(true);
      expect(button(name).textContent).toContain("Field 1 is open");
    }
    // A rig that has left the field comes home.
    expect(button(/Ramp Recover/).disabled).toBe(false);
    cleanup();
    onPad(2, null, [], toast, at("Occator Rim"));
    expect(screen.queryByRole("status", { name: "open field" })).toBeNull();
    expect(button(/Sound Pocket/).disabled).toBe(false);
    expect(focusComposer).not.toHaveBeenCalled();
  });

  it("asks for the open fields again when the ship lands, for the last answer names no port or another one", async () => {
    const server = new RecordedServer();
    const { app } = server;
    vi.spyOn(app, "refreshQuarry").mockImplementation(() => {});
    const frame = server.frames["port.operations"]!;
    Object.assign(frame["open_fields"] as object, { rows: [{ ordinal: 1, site: "ahuna_port", port_name: "Ahuna Flank" }] });
    frame["aboard_docked_port_name"] = null;
    app.quarry.applySite(fixture("site_map_other.json"), Date.now());
    app.tacsim.isAboardShip = true;
    render(QuarryScreen, { props: { app } });
    const line = () => screen.queryByRole("status", { name: "open field" });
    await vi.waitFor(() => expect(app.portFeeds.view("port.operations", "open_fields").state).toBe("data"));
    frame["aboard_docked_port_name"] = "Ahuna Flank";
    app.tacsim.ambient = { ...app.tacsim.ambient, settledPad: true };
    await tick();
    expect(line()).toBeNull();
    await vi.waitFor(() => expect(line()?.textContent).toContain("Field 1 is being fought on Ahuna Flank."));
  });

  it("asks for the map again when the ship lands, for the one from under way shows no site", async () => {
    const app = new GameApp();
    const raw: Partial<ReturnType<typeof fixture>> = fixture("site_map_other.json");
    delete raw.site;
    app.quarry.applySite(raw, Date.now());
    const asks = vi.spyOn(app, "refreshQuarry").mockImplementation(() => {});
    app.tacsim.isAboardShip = true;
    render(QuarryScreen, { props: { app } });
    await tick();
    expect(asks).not.toHaveBeenCalled();
    app.tacsim.ambient = { ...app.tacsim.ambient, settledPad: true };
    await tick();
    expect(asks).toHaveBeenCalledOnce();
  });

  it("offers nothing as next while the rig works", () => {
    onPad(1, "drive");
    expect(bar().textContent).toContain("Scan Site");
    expect(bar().textContent).not.toContain("Next");
    expect(lit()).toEqual([]);
  });

  it("turns off what the server would refuse, and leaves on what it allows", () => {
    const busy = (kind: string): (string | undefined)[] => {
      const focusComposer = onPad(1, kind);
      const all = screen.getAllByRole<HTMLButtonElement>("button");
      for (const it of all.filter(({ disabled }) => disabled)) it.click();
      expect(focusComposer).not.toHaveBeenCalled();
      const off = all.filter((it) => it.disabled).map((it) => it.textContent!.trim().replace(/\s+/g, " "));
      expect(all.filter((it) => it.dataset["busy"]).every((it) => it.disabled)).toBe(true);
      cleanup();
      return ["Scan Site", "Sound Pocket", "Core / Drill", "Unload Hopper", "Ramp Recover", "Drive", "Quiet Sound", "Launch Sealed", "Stop Drill"].filter((label) => off.some((it) => it.includes(label)));
    };
    const always = ["Core / Drill", "Unload Hopper", "Ramp Recover", "Launch Sealed"];
    expect(busy("drive")).toEqual(["Scan Site", "Sound Pocket", "Core / Drill", "Unload Hopper", "Ramp Recover", "Drive", "Quiet Sound", "Launch Sealed"]);
    expect(busy("mine")).toEqual(always);
    onPad(1, "drive");
    expect(bar().textContent).toMatch(/Scan Site\s*Driving/);
  });

  it("says what the rig does at a press on a mark of the map", () => {
    const toast = vi.fn();
    const focusComposer = onPad(1, "drive", [], toast);
    document.querySelector("[data-sounding-pin]")!.dispatchEvent(new MouseEvent("click", { bubbles: true }));
    expect(toast.mock.calls).toEqual([["Rig 1: Driving."]]);
    expect(focusComposer).not.toHaveBeenCalled();
  });

  it("asks for the rig before the flight home, also with ore in the hold", () => {
    const focusComposer = onPad(3, null, [{ good: "tacsim:carbon_ore", label: "Carbon Ore", qty: 1, unit: "t", massKg: 1000 }]);
    const list = screen.getByRole("status", { name: "quest mining checklist" });
    expect(list.textContent).toContain("[RECOVER RIG FIRST]");
    expect(document.body.textContent).not.toMatch(/ORE HOLD READY|Ore Stowed/);
    expect(within(list).queryByRole("button", { name: /Return:/ })).toBeNull();
    within(list).getByRole("button", { name: "Next: Recover Rig" }).click();
    expect(focusComposer).toHaveBeenCalledWith("+tv/1 recover go");
  });
});
