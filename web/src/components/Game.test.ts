// @vitest-environment jsdom
//
// The game shell, mounted on a real `GameApp` (doc 43 cut TS.19). These
// replace the source probes `lib/game.test.ts` carried for `Game.svelte`:
// where the command box mounts, what the unit tab's badge counts. The app is
// driven through a fake socket, `lib/game.test.ts`'s harness in miniature,
// so every fact below is what a connected client would draw.

import { fireEvent, render, screen, within } from "@testing-library/svelte";
import { tick } from "svelte";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import Game from "./Game.svelte";
// Fetched when they first open: here they are loaded with the file.
import "./MindWorkshop.svelte";
import "./TacsimPortModals.svelte";
import { COCKPIT_FEED, NOT_IN_A_COCKPIT } from "$lib/cockpit";
import { GameApp } from "$lib/game.svelte";
import { REPLAY_FEED, WAITING_FOR_THE_REPLAY } from "$lib/replay";
import type { Envelope, OutputEvent } from "$lib/proto";
import type { WebSocketLike } from "$lib/ws";

/** A scriptable WebSocket: opened by hand, fed envelopes by hand. */
class FakeSocket implements WebSocketLike {
  readyState = 0;
  sent: string[] = [];
  onopen: (() => void) | null = null;
  onclose: ((ev: { code: number; wasClean: boolean }) => void) | null = null;
  onerror: (() => void) | null = null;
  onmessage: ((ev: { data: unknown }) => void) | null = null;

  constructor(public url: string) {}

  send(data: string): void {
    this.sent.push(data);
  }

  close(code = 1000): void {
    this.readyState = 3;
    this.onclose?.({ code, wasClean: true });
  }

  deliver(event: OutputEvent, seq: number): void {
    const env = { seq, ts: 1756300000000 + seq, ...event } as Envelope;
    this.onmessage?.({ data: JSON.stringify(env) });
  }
}

/** The manifest: the unit feed, the channels, and screen 0's two feeds. */
const PANELS = ["tactics.unit", "comsys", COCKPIT_FEED, REPLAY_FEED];

// jsdom draws no `<dialog>`: the shell's modals call these on mount.
HTMLDialogElement.prototype.showModal ??= function (this: HTMLDialogElement) {
  this.open = true;
};
HTMLDialogElement.prototype.close ??= function (this: HTMLDialogElement) {
  this.open = false;
};

/** A connected app past its hello. */
async function mountGame(panels: string[] = PANELS): Promise<{ app: GameApp; ws: FakeSocket }> {
  let ws: FakeSocket | null = null;
  const app = new GameApp({
    url: "ws://test/ws",
    webSocketFactory: (url) => (ws = new FakeSocket(url)),
    random: () => 1,
  });
  app.client.connect("tok", "7");
  const socket = ws as unknown as FakeSocket;
  socket.readyState = 1;
  socket.onopen?.();
  socket.deliver(
    { t: "hello", d: { proto: 1, server: "test", features: [], panels } } as OutputEvent,
    0,
  );
  render(Game, { props: { app } });
  await tick();
  return { app, ws: socket };
}

beforeEach(() => {
  vi.useFakeTimers();
});

afterEach(() => {
  vi.useRealTimers();
});

/** The one shell command box, or `null`. */
function commandBox(): HTMLElement | null {
  return screen.queryByRole("textbox", { name: "command input" });
}

/** The tab whose label is `label`. */
function tab(label: string): HTMLElement {
  const nav = screen.getByRole("navigation", { name: "screens" });
  const hit = within(nav)
    .getAllByRole("button")
    .find((b) => b.title.startsWith(`${label} (`));
  if (hit === undefined) {
    throw new Error(`no ${label} tab`);
  }
  return hit;
}

describe("the shell's one command box (16b cut B.1, `B-08`)", () => {
  it("mounts under the screen and above the key legend, and registers with the app", async () => {
    const { app } = await mountGame();
    const boxes = screen.getAllByRole("textbox", { name: "command input" });
    expect(boxes, "one box, the shell's: the scene screen mounts none").toHaveLength(1);
    const box = boxes[0]!;
    const shown = document.querySelector(".screen")!;
    const legend = screen.getByRole("contentinfo", { name: "keys" });
    expect(shown.compareDocumentPosition(box) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    expect(box.compareDocumentPosition(legend) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    expect(shown.contains(box)).toBe(false);
    expect(app.composer).not.toBeNull();
  });

  it("is not on the channel screen, and the app lets go of it there", async () => {
    const { app } = await mountGame();
    app.switchScreen("channels");
    await tick();
    expect(commandBox()).toBeNull();
    expect(app.composer).toBeNull();
    app.switchScreen("scene");
    await tick();
    expect(commandBox()).not.toBeNull();
    expect(app.composer).not.toBeNull();
  });
});

describe("a chat chip only fills the input line (Q-53-6)", () => {
  const lines = (ws: FakeSocket): string[] =>
    ws.sent
      .map((raw) => JSON.parse(raw) as { t: string; d?: unknown })
      .filter((msg) => msg.t === "line")
      .map((msg) => msg.d as string);

  async function offer(ws: FakeSocket, command: string, seq: number): Promise<void> {
    ws.deliver({ t: "sys", d: [{ text: command, tag: "offer" }] } as OutputEvent, seq);
    await tick();
  }
  const bar = () => screen.queryByRole("region", { name: "actionable chat offers" });
  const box = () => commandBox() as HTMLTextAreaElement;
  async function clickChip(label: RegExp): Promise<void> {
    await fireEvent.click(within(bar()!).getByRole("button", { name: label }));
    await tick();
  }

  it.each([
    ["+market/accept #42", /Accept Quote #42/, "+market/accept 42"],
    ["+sortie/hire #802", /Hire Crew/, "+sortie/hire #802"],
    ["+passage/board #801", /Aboard/, "+passage/board #801"],
    ["+core/accept #99", /Review Core/, "+core/accept #99"],
  ])("%s waits in the focused box until Enter sends it", async (marked, label, command) => {
    const { ws } = await mountGame();
    await offer(ws, marked, 1);
    ws.sent.length = 0;
    await clickChip(label);
    expect(box().value).toBe(command);
    expect(document.activeElement).toBe(box());
    expect(lines(ws)).toEqual([]);
    expect(bar(), "the chip stays until its command is sent").not.toBeNull();

    await fireEvent.keyDown(box(), { key: "Enter" });
    await tick();
    expect(lines(ws)).toEqual([command]);
    expect(bar()).toBeNull();
  });

  it("keeps the line that was there one ArrowUp away, as it would have been sent", async () => {
    const { ws } = await mountGame();
    await offer(ws, "+market/accept #42", 1);
    await fireEvent.click(screen.getByRole("radio", { name: "say" }));
    await fireEvent.input(box(), { target: { value: "hold on a moment" } });
    ws.sent.length = 0;
    await clickChip(/Accept Quote/);
    await clickChip(/Accept Quote/);
    expect(box().value).toBe("+market/accept 42");
    await fireEvent.keyDown(box(), { key: "ArrowUp" });
    expect(box().value).toBe("say hold on a moment");
    await fireEvent.keyDown(box(), { key: "ArrowDown" });
    expect(box().value).toBe("+market/accept 42");
    // The sticky mode is off, or the offer would be spoken aloud.
    await fireEvent.keyDown(box(), { key: "Enter" });
    expect(lines(ws)).toEqual(["+market/accept 42"]);
  });

  it("keeps a line that ArrowUp had set aside", async () => {
    const { ws } = await mountGame();
    await offer(ws, "+market/accept #42", 1);
    await fireEvent.input(box(), { target: { value: "look" } });
    await fireEvent.keyDown(box(), { key: "Enter" });
    await fireEvent.input(box(), { target: { value: "hold on" } });
    await fireEvent.keyDown(box(), { key: "ArrowUp" });
    expect(box().value).toBe("look");
    await clickChip(/Accept Quote/);
    await fireEvent.keyDown(box(), { key: "ArrowUp" });
    await fireEvent.keyDown(box(), { key: "ArrowUp" });
    expect(box().value).toBe("hold on");
  });

  it("leaves a hidden prompt alone", async () => {
    const { ws } = await mountGame();
    await offer(ws, "+market/accept #42", 1);
    ws.deliver({ t: "prompt", d: { mode: "masked", text: null } } as OutputEvent, 2);
    await tick();
    const hidden = screen.getByLabelText<HTMLInputElement>("command input (hidden)");
    await fireEvent.input(hidden, { target: { value: "hunter2" } });
    await clickChip(/Accept Quote/);
    expect(hidden.value).toBe("hunter2");
    expect(bar()).not.toBeNull();
  });

  it("keeps the chip when the line could not be sent", async () => {
    const { app, ws } = await mountGame();
    await offer(ws, "+market/accept #42", 1);
    ws.readyState = 3;
    app.submit("+market/accept 42");
    await tick();
    expect(bar()).not.toBeNull();
  });
});

describe("the unit tab's badge counts only rows the panel can open", () => {
  it("is nothing until the server answers, then the ring's length", async () => {
    const { app } = await mountGame();
    app.unit.journal = [
      { object: "#7", rev: 4, cause: "gauss", at: 0, entry: { kind: "cell" } },
      { object: "#7", rev: 4, cause: "gauss", at: 0, entry: { kind: "section" } },
    ];
    await tick();
    expect(tab("unit").querySelector(".badge")).toBeNull();
    app.unit.answered = true;
    await tick();
    expect(tab("unit").querySelector(".badge")?.textContent).toBe("2");
  });
});

describe("screen 0 draws a replay while one is open and no seat is held (16b cut I.2)", () => {
  it("has no tab for a viewer with neither, and draws the replay, not the cockpit, once one opens", async () => {
    const { app } = await mountGame();
    expect(app.switchScreen("cockpit")).toBe(false);
    app.replay.open = true;
    await tick();
    expect(app.switchScreen("cockpit")).toBe(true);
    await tick();
    expect(screen.getByText(WAITING_FOR_THE_REPLAY)).toBeTruthy();
    expect(screen.queryByText(NOT_IN_A_COCKPIT)).toBeNull();
  });
});

describe("P2-CLIENT-1 & P2-CLIENT-7: footer exit chips and command palette safety", () => {
  function sentLines(ws: FakeSocket): string[] {
    return ws.sent
      .map((raw) => JSON.parse(raw) as { t: string; d?: unknown })
      .filter((msg) => msg.t === "line" && typeof msg.d === "string")
      .map((msg) => msg.d as string);
  }

  it("footer exit chips submit goto-prefixed commands even for hostile exit names", async () => {
    const { ws } = await mountGame();
    ws.deliver(
      {
        t: "room",
        d: {
          id: "#10",
          name: "Trap Room",
          desc: [],
          contents: [],
          exits: [
            { name: "QUIT", aliases: ["q"] },
            { name: "@destroy me", aliases: ["d"] },
            { name: "/clear", aliases: ["c"] },
          ],
          zone: null,
        },
      } as OutputEvent,
      1,
    );
    await tick();

    const legend = screen.getByRole("contentinfo", { name: "keys" });
    const chips = Array.from(legend.querySelectorAll("button.exitchip"));
    expect(chips).toHaveLength(3);
    ws.sent.length = 0;

    for (const chip of chips) {
      await fireEvent.click(chip);
    }

    expect(sentLines(ws)).toEqual(["goto QUIT", "goto @destroy me", "goto /clear"]);
  });

  it("command palette runs goto-prefixed exits, guards paletteHelp, and tolerates duplicate exit names", async () => {
    const { app, ws } = await mountGame();
    ws.deliver(
      {
        t: "room",
        d: {
          id: "#11",
          name: "Duplicate Hall",
          desc: [],
          contents: [],
          exits: [
            { name: "QUIT", aliases: ["q"] },
            { name: "QUIT", aliases: [] },
            { name: "@destroy me", aliases: [] },
          ],
          zone: null,
        },
      } as OutputEvent,
      1,
    );
    await tick();

    // Opening the palette with duplicate exits must not crash with each_key_duplicate
    app.screens.paletteOpen = true;
    app.paletteQuery("QUIT");
    await tick();

    const options = screen.getAllByRole("option");
    expect(options).toHaveLength(2);

    ws.sent.length = 0;
    app.paletteSelected = 0;
    app.palettePick(true);
    expect(sentLines(ws)).toEqual(["goto QUIT"]);

    // paletteHelp on an exit row must request `help goto`, never `help QUIT`
    app.screens.paletteOpen = true;
    app.paletteQuery("@destroy");
    await tick();
    ws.sent.length = 0;
    app.paletteSelected = 0;
    app.paletteHelp();
    expect(sentLines(ws)).toEqual(["help goto"]);
  });

  it("shell top-bar quests badge shows crimson quest-recover (!) until Step 6 mined ore is stowed, then flips to quest-turnin (?)", async () => {
    const { app, ws } = await mountGame();
    ws.deliver(
      {
        t: "panel",
        d: {
          feed: "port.trade",
          kind: "keyframe",
          data: {
            enabled: true,
            venue: "ceres",
            listings: [],
            ship: {
              hull_id: "#99",
              stowage: {
                cargo_kg: 0,
                cargo_limit_kg: 100000,
                tank_kg: 10000,
                tank_limit_kg: 80000,
                stores_days: 10,
                stores_limit_days: 120,
                items: [],
              },
            },
          },
        },
      } as OutputEvent,
      1,
    );
    const quests = (here: boolean, seq: number) =>
      ws.deliver(
      {
        t: "panel",
        d: {
          feed: "tacsim.quests",
          kind: "keyframe",
          data: {
            schema: 1,
            room_id: "#19",
            room_name: "Exchange Hall",
            room_markers: [
              {
                npc_id: "#31",
                npc_name: "Rosalind Qureshi-Mbeki",
                marker: here ? "turn_in" : "in_progress",
                symbol: "?",
                quest_key: "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
                quest_title: "Scan, Sound, and Mine a Landing Site",
                category: "guided",
              },
            ],
            active: [
              {
                key: "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
                title: "Scan, Sound, and Mine a Landing Site",
                turn_in_name: "Rosalind Qureshi-Mbeki",
                next_room_entry: "room.c07_exchange",
                ready_to_finish: true,
                can_finish_now: here,
                finish_cmd: "+quest/finish #31=tok6",
                checkpoints: [
                  { id: "scan_landing_site", title: "Scan", checked: true, live_ready: true },
                  { id: "sound_mineral_pocket", title: "Sound", checked: true, live_ready: true },
                  { id: "mine_carbon_ore", title: "Mine 1t carbon_ore", checked: true, live_ready: true },
                ],
              },
            ],
            available: [],
            completed: [],
          },
        },
      } as OutputEvent,
      seq,
    );
    quests(false, 2);
    app.quests.observeRigStatus({ rig: { slot: 1, state: "out" } });
    await tick();

    const blockedBtn = screen.getByRole("button", { name: /^quests\s*\(!\)$/ });
    expect(blockedBtn.classList.contains("quest-recover")).toBe(true);
    expect(blockedBtn.classList.contains("quest-turnin")).toBe(false);
    expect(blockedBtn.title).toContain("+tv/1 recover go");

    // Live port.trade stows 1t carbon_ore -> flips to emerald quest-turnin (?)
    ws.deliver(
      {
        t: "panel",
        d: {
          feed: "port.trade",
          kind: "keyframe",
          data: {
            enabled: true,
            venue: "ceres",
            listings: [],
            ship: {
              hull_id: "#99",
              stowage: {
                cargo_kg: 1000,
                cargo_limit_kg: 100000,
                tank_kg: 10000,
                tank_limit_kg: 80000,
                stores_days: 10,
                stores_limit_days: 120,
                items: [{ good: "tacsim:carbon_ore", label: "Carbon Ore", qty: 1 }],
              },
            },
          },
        },
      } as OutputEvent,
      3,
    );
    quests(true, 4);
    await tick();

    const readyBtn = screen.getByRole("button", { name: /^quests\s*\(\?\)$/ });
    expect(readyBtn.classList.contains("quest-turnin")).toBe(true);
    expect(readyBtn.classList.contains("quest-recover")).toBe(false);
  });
});

describe("a window whose code is fetched when it first opens (doc 53 unit CL.15)", () => {
  it("draws the cargo desk after its button, and keeps it through a close", async () => {
    const { app } = await mountGame([...PANELS, "port.trade"]);
    // `find` waits on the real clock.
    vi.useRealTimers();
    expect(document.querySelector(".tac-backdrop")).toBeNull();
    await fireEvent.click(screen.getByTitle("Open Cargo Hold & Inventory Manifest [I]"));
    expect(screen.getByRole("dialog", { name: "this window" }).textContent).toContain("Loading this window…");
    expect(await screen.findByRole("dialog", { name: "port terminal dialog" })).toBeTruthy();
    expect(screen.queryByRole("dialog", { name: "this window" })).toBeNull();
    await fireEvent.keyDown(window, { key: "Escape" });
    expect(app.tacsim.activeModal).toBeNull();
    // Now it is there at once.
    app.tacsim.openInventoryModal();
    await tick();
    expect(screen.getByRole("dialog", { name: "port terminal dialog" })).toBeTruthy();
  });

  it("takes the first press of the cargo key, and says so while the desk loads", async () => {
    const { app } = await mountGame([...PANELS, "port.trade"]);
    vi.useRealTimers();
    await fireEvent.keyDown(window, { key: "I", shiftKey: true });
    expect(app.tacsim.activeModal).toBe("inventory");
    expect(screen.getByRole("dialog", { name: "this window" }).textContent).toContain("Loading this window…");
    expect(await screen.findByRole("dialog", { name: "port terminal dialog" })).toBeTruthy();
    expect(app.tacsim.activeModal, "the desk that the key asked for").toBe("inventory");
  });

  it("draws the mind workshop after F10, and the scene behind it takes no keys", async () => {
    const { app } = await mountGame([...PANELS, "arena.mind", "port.trade"]);
    vi.useRealTimers();
    await fireEvent.keyDown(window, { key: "F10" });
    expect(app.minds.open).toBe(true);
    const workshop = await screen.findByRole("dialog", { name: "Mind workshop" });
    expect((workshop as HTMLDialogElement).open).toBe(true);
    const close = within(workshop).getByRole("button", { name: "Close" });
    await fireEvent.keyDown(close, { key: "i" });
    expect(app.tacsim.activeModal).toBeNull();
    await fireEvent.click(close);
    expect(app.minds.open).toBe(false);
  });
});
