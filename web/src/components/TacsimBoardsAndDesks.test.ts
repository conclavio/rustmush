// @vitest-environment jsdom
// The trade dialog's tabs, its reply log, the job board and the mind workshop (review 53a, unit TD-3).

import { cleanup, fireEvent, render, screen } from "@testing-library/svelte";
import { flushSync } from "svelte";
import { afterEach, describe, expect, it, vi } from "vitest";

import TacsimPortModals from "./TacsimPortModals.svelte";
import { GameApp } from "$lib/game.svelte";
import { MindRpcClient } from "$lib/mind-rpc";
import type { TacsimModalKind } from "$lib/stores/tacsim.svelte";

afterEach(cleanup);

function open(modal: TacsimModalKind, prepare: (app: GameApp) => void = () => undefined) {
  const app = new GameApp();
  const onCmd = vi.fn();
  app.tacsim.activeModal = modal;
  prepare(app);
  render(TacsimPortModals, { props: { app, onCmd } });
  flushSync();
  return { app, onCmd };
}
const button = (name: string | RegExp): HTMLButtonElement => screen.getByRole("button", { name });
const tab = (): string | undefined => document.querySelector(".tab-switch .tbtn.active")?.textContent?.trim();

/** Two goods in the hold. */
function stock(app: GameApp): void {
  const line = (good: string, name: string) => ({ good, label: name, qty: 5, unit: "t", massKg: 5_000, volumeL: 2_000 });
  app.tacsim.trade = {
    ...app.tacsim.trade,
    stowage: { ...app.tacsim.trade.stowage, cargoLines: [line("metals", "metal concentrate"), line("volatiles", "water ice")] as never },
  };
}

describe("the cargo hold", () => {
  it("opens the trade dialog on the tab that its button names (B-069)", async () => {
    for (const [name, wanted] of [["Works & Shipyard", "Works & Yard"], ["Crew Roster", "Jobs & Crew"]] as const) {
      const { app } = open("inventory");
      await fireEvent.click(button(name));
      expect(app.tacsim.activeModal).toBe("trade");
      expect(tab(), name).toBe(wanted);
      // The next plain opening starts at the exchange again.
      app.tacsim.activeModal = null;
      flushSync();
      app.tacsim.activeModal = "trade";
      flushSync();
      expect(tab(), name).toBe("Commodity Exchange");
      cleanup();
    }
  });

  it("opens each tab of the trade dialog from the sailing desk (B-069)", async () => {
    for (const name of ["24-Week History", "Jobs & Crew", "Works & Yard"]) {
      open("sailing");
      await fireEvent.click(button(name));
      expect(tab()).toBe(name);
      cleanup();
    }
  });

  it("keeps the search and the category when an item is picked (B-070)", async () => {
    const { app } = open("inventory", stock);
    const searchBox = () => screen.getByLabelText<HTMLInputElement>("filter inventory items");
    await fireEvent.input(searchBox(), { target: { value: "e" } });
    const card = (label: string) =>
      [...document.querySelectorAll<HTMLElement>(".inv-card")].find((el) => el.querySelector("strong")?.textContent === label)!;
    for (const label of ["water ice", "metal concentrate"]) {
      await fireEvent.click(card(label));
      expect(card(label).className).toContain("selected");
      expect(searchBox().value, label).toBe("e");
    }
    // Opening it again does start it again.
    app.tacsim.openInventoryModal("metals");
    app.tacsim.activeModal = null;
    flushSync();
    app.tacsim.openInventoryModal("metals");
    flushSync();
    expect(searchBox().value).toBe("");
  });
});

describe("a button whose answer is in another tab", () => {
  it("shows the line it sent and the answer in the log at the foot of the dialog (B-088)", async () => {
    const height = vi.spyOn(HTMLElement.prototype, "scrollHeight", "get").mockReturnValue(900);
    const { app } = open("trade");
    await fireEvent.click(button("Works & Yard"));
    app.tacsim.modalLog = [];
    await fireEvent.click(button("Core Shop"));
    flushSync();
    const log = screen.getByLabelText("terminal output");
    expect(log.textContent).toContain("> +core");
    app.tacsim.observeSys("The desk answers.");
    flushSync();
    expect(log.lastElementChild?.textContent).toBe("The desk answers.");
    expect(log.scrollTop).toBe(900);
    // The dock is the last thing in the dialog and stays at its foot while the cards scroll.
    const dock = log.parentElement!;
    expect(dock.className).toContain("reply-dock");
    expect(screen.getByRole("dialog", { name: "port terminal dialog" }).lastElementChild).toBe(dock);
    height.mockRestore();
  });
});

it("logs the answer of each read that a card asks for, also one that the scrollback leaves out (B-088)", () => {
  const { app } = open("trade");
  // The words of `NO_RECEIPTS` in crates/tacsim/src/port/law_report.rs, and lines that other desks fold.
  for (const [asked, answered] of [
    ["+law", "You hold no receipts of private sales of restricted goods."],
    ["+notes", "You have no notes."],
    ["+core", "You hold no cores."],
  ] as const) {
    app.tacsim.modalLog = [];
    app.tacsim.logAsk(asked);
    app.tacsim.recordOutboundCommand(asked, true);
    app.tacsim.observeSys(answered);
    expect(app.tacsim.modalLog, asked).toEqual([`> ${asked}`, answered]);
    // The desk's own refresh of the same list stays out of the log (B-131).
    app.tacsim.recordOutboundCommand(asked, true);
    app.tacsim.observeSys(answered);
    expect(app.tacsim.modalLog, asked).toEqual([`> ${asked}`, answered]);
  }
});

describe("the job board", () => {
  it("puts the start of a page in the input line for a person who lists themselves for hire (B-060)", async () => {
    const { app, onCmd } = open("trade", (it) => {
      it.tacsim.jobBoardLines = [
        "Crew: rating for hire (mining). Pays 10.00cr to open.",
        "paid by the IC day; posted by Mara Vale. Take it: page Mara Vale",
      ];
    });
    const fill = vi.spyOn(app, "fillComposer").mockImplementation(() => undefined);
    await fireEvent.click(button("Jobs & Crew"));
    onCmd.mockClear();
    await fireEvent.click(button("Page"));
    // The dialog covers the input line, so it closes. The player finishes the page and sends it.
    expect(fill.mock.calls).toEqual([["page Mara Vale="]]);
    expect(app.tacsim.activeModal).toBeNull();
    expect(onCmd).not.toHaveBeenCalled();
  });
});

describe("the mind workshop", () => {
  it("files the revision that the server named, and none before it is read (B-093)", async () => {
    const { app, onCmd } = open("trade");
    await fireEvent.click(button("Works & Yard"));
    await fireEvent.click(button("Journeys & Mind Bench"));
    app.tacsim.journeyWorkshopLines = ["scout, rook"];
    flushSync();
    const rate = () => button(/^Rate/);
    expect(rate().disabled).toBe(true);
    expect(rate().title).toContain("info");
    app.tacsim.journeyWorkshopLines = ["scout, rook", "scout: 1842 bytes; class II; edit 5; revision 4; 2 named versions."];
    flushSync();
    expect(screen.getByLabelText<HTMLInputElement>("mind revision").value).toBe("");
    expect(screen.getByLabelText<HTMLInputElement>("mind revision").placeholder).toBe("Rev 4");
    await fireEvent.input(screen.getByPlaceholderText("Filed #"), { target: { value: "12" } });
    onCmd.mockClear();
    await fireEvent.click(button("Rate @4"));
    await fireEvent.click(button("File Revision @4"));
    await fireEvent.click(button("Confirm File Revision @4"));
    await fireEvent.click(button("Update Filed @4"));
    await fireEvent.click(button("Confirm Update Line @4"));
    expect(onCmd.mock.calls).toEqual([["@mind/rate scout@4"], ["@mind/file scout@4"], ["@mind/update 12 scout@4"]]);
    // A save makes a newer revision. No button goes on with the old one, and the info is asked for again.
    const asked = vi.spyOn(app.tacsim, "recordOutboundCommand");
    app.tacsim.observeSys("Saved revision 5 (9f2c41aa)");
    flushSync();
    expect(button("Rate").disabled).toBe(true);
    expect(button("File Revision").disabled).toBe(true);
    expect([...new Set(asked.mock.calls.map(([line]) => line))]).toEqual(["@mind/info scout"]);
    app.tacsim.observeSys("scout: 1850 bytes; class II; edit 6; revision 5; 2 named versions.");
    flushSync();
    expect(button("File Revision @5").disabled).toBe(false);
    // Another draft's revision is not this one's.
    await fireEvent.click(button("rook"));
    expect(rate().disabled).toBe(true);
    await fireEvent.input(screen.getByLabelText("mind revision"), { target: { value: "2" } });
    expect(rate().textContent?.trim()).toBe("Rate @2");
  });

  it("does not file the old revision after a save in the mind editor, which answers by RPC (B-093)", async () => {
    const { app } = open("trade");
    await fireEvent.click(button("Works & Yard"));
    await fireEvent.click(button("Journeys & Mind Bench"));
    app.tacsim.journeyWorkshopLines = ["scout: 1842 bytes; class II; edit 5; revision 4; 2 named versions."];
    flushSync();
    expect(button("File Revision @4").disabled).toBe(false);
    const base = { edit: 5, revision: 4 };
    const draft = { source: "", schema: {}, presets: {}, profiles: {}, rules: {}, declared_class: "II", mind_abi: "v1" };
    const read = { status: "read" as const, name: "scout", revision: null, base, draft, rules_text: {}, rules_source: {}, diagnostics: [] };
    const digest = "9f2c41aa".repeat(8);
    const rpc = vi.spyOn(MindRpcClient.prototype, "request").mockImplementation(async (request) =>
      request.op === "save" ? { status: "saved", job: 3, revision: 5, digest, base: { edit: 6, revision: 5 } } : read,
    );
    const asked = vi.spyOn(app.tacsim, "recordOutboundCommand");
    await app.minds.load("scout");
    expect(asked).not.toHaveBeenCalled();
    await app.minds.save("", null);
    flushSync();
    expect(app.minds.error).toBe("");
    expect(button("File Revision").disabled).toBe(true);
    expect(button("Rate").disabled).toBe(true);
    expect([...new Set(asked.mock.calls.map(([line]) => line))]).toEqual(["@mind/info scout"]);
    app.tacsim.observeSys("scout: 1850 bytes; class II; edit 6; revision 5; 2 named versions.");
    flushSync();
    expect(button("File Revision @5").disabled).toBe(false);
    rpc.mockRestore();
  });
});

describe("a salvage authorization", () => {
  const form = async (target: string, days: string) => {
    const { app, onCmd } = open("trade");
    await fireEvent.click(button("Jobs & Crew"));
    await fireEvent.click(button("Salvage Claims"));
    await fireEvent.input(screen.getByLabelText("salvage authority target"), { target: { value: target } });
    await fireEvent.input(screen.getByLabelText("salvage authority player"), { target: { value: "Maren" } });
    await fireEvent.input(screen.getByLabelText("salvage authority days"), { target: { value: days } });
    onCmd.mockClear();
    return { app, onCmd };
  };

  it("asks for a duration, previews the end that it makes, and sends that same line (B-094)", async () => {
    vi.useFakeTimers({ now: 1_800_000_000_000, toFake: ["Date"] });
    const { onCmd } = await form("#801", "1");
    await fireEvent.click(button("Authorize"));
    const line = "+salvage/authorize #801=Maren until=1800086400";
    expect(onCmd.mock.calls).toEqual([[line]]);
    expect(document.querySelector(".second-press")?.textContent).toContain("until 2027-01-16 08:00 UTC");
    // The clock goes on between the presses, and the second still sends what the first one showed.
    vi.setSystemTime(1_800_000_004_000);
    await fireEvent.click(button("Confirm Authorize"));
    expect(onCmd.mock.calls).toEqual([[line], [`${line} go`]]);
    vi.useRealTimers();
  });

  it("reckons a block's end from the IC clock of a new sky chart (B-094)", async () => {
    const { app, onCmd } = await form("occator/A", "2");
    const asked = vi.spyOn(app, "refreshChart").mockImplementation(() => undefined);
    await fireEvent.click(button("Authorize"));
    expect(asked).toHaveBeenCalledTimes(1);
    expect(onCmd).not.toHaveBeenCalled();
    app.tacsim.icClock = { icNow: 1_000 };
    flushSync();
    expect(onCmd.mock.calls).toEqual([["+salvage/authorize occator/A=Maren until=173800"]]);
    await fireEvent.click(button("Confirm Authorize"));
    expect(onCmd).toHaveBeenLastCalledWith("+salvage/authorize occator/A=Maren until=173800 go");
  });
});
