// @vitest-environment jsdom
// Review T-3, B-01, B-25, B-26, B-28: Live component & store-routing test suite for TacsimWorldModal.

import { fireEvent, render, screen } from "@testing-library/svelte";
import { tick } from "svelte";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import TacsimPortModals from "./TacsimPortModals.svelte";
import TacsimWorldModal from "./TacsimWorldModal.svelte";
import { GameApp } from "$lib/game.svelte";
import { LATENCY_MS, RecordedServer, sample } from "$lib/fixtures/recordedServer";
import type { OutputEvent } from "$lib/proto";
import { ANSWER_MS, GATHER_MS } from "$lib/stores/portFeeds.svelte";

class FakeSocket {
  url: string;
  readyState = 0;
  sent: string[] = [];
  onopen: (() => void) | null = null;
  onclose: ((ev: { code: number; wasClean: boolean; reason?: string }) => void) | null = null;
  onerror: (() => void) | null = null;
  onmessage: ((ev: { data: unknown }) => void) | null = null;

  constructor(url: string) {
    this.url = url;
  }
  send(data: string): void {
    this.sent.push(data);
  }
  close(code = 1000, reason = ""): void {
    this.readyState = 3;
    this.onclose?.({ code, wasClean: true, reason });
  }
  deliver(e: OutputEvent, seq = 1): void {
    this.onmessage?.({ data: JSON.stringify({ seq, ts: 1_700_000_000, ...e }) });
  }
}

function sentLineCommands(socket: FakeSocket): string[] {
  const out: string[] = [];
  for (const raw of socket.sent) {
    try {
      const parsed = JSON.parse(raw) as { t?: string; d?: unknown };
      if (parsed.t === "line" && typeof parsed.d === "string") {
        out.push(parsed.d);
      }
    } catch {
      // ignore
    }
  }
  return out;
}

function makeConnectedApp(): { app: GameApp; socket: FakeSocket } {
  let ws: FakeSocket | null = null;
  const app = new GameApp({
    url: "ws://test/ws",
    webSocketFactory: (u) => {
      ws = new FakeSocket(u);
      return ws;
    },
    random: () => 1,
  });
  app.client.connect("tok", "7");
  const socket = ws as unknown as FakeSocket;
  socket.readyState = 1;
  socket.onopen?.();
  socket.deliver(
    {
      t: "hello",
      d: {
        proto: 1,
        server: "test",
        features: [],
        panels: [],
      },
    } as unknown as OutputEvent,
    0,
  );
  socket.deliver(
    {
      t: "session_info",
      d: {
        character: { id: "#7", name: "Nick", kind: "player" },
        account: "acct",
        connections: 1,
      },
    } as unknown as OutputEvent,
    1,
  );
  socket.sent.length = 0;
  return { app, socket };
}

describe("TacsimWorldModal (Review T-3, B-01, B-25, B-26, B-28)", () => {
  it("asks in text only for the register, once, and leaves the record to its button", async () => {
    const { app, socket } = makeConnectedApp();
    const onCmd = vi.fn((cmd: string) => app.submit(cmd));
    app.tacsim.openModal("world");
    render(TacsimWorldModal, { props: { app, onCmd, onClose: vi.fn() } });
    await tick();
    expect(sentLineCommands(socket)).toEqual([]);

    const complianceTab = screen.getByRole("button", { name: /Record & Tickets/i });
    await fireEvent.click(complianceTab);
    expect(sentLineCommands(socket)).toEqual(["+enduser"]);
    // Switching away and right back inside the throttle window must not send it again.
    await fireEvent.click(screen.getByRole("button", { name: /Factions/i }));
    await fireEvent.click(complianceTab);
    expect(sentLineCommands(socket)).toEqual(["+enduser"]);

    let seq = 20;
    const sendSys = (text: string) => socket.deliver({ t: "sys", d: [{ text }] } as OutputEvent, ++seq);
    sendSys("The Registry takes no end-user registrations on this world.");
    await fireEvent.click(screen.getByRole("button", { name: "Read Record" }));
    expect(sentLineCommands(socket)).toEqual(["+enduser", "+record"]);
    sendSys("Restrictions in force:");
    // A fine in the words of a record, the server's or a copy of it, makes no button: the debts do.
    sendSys("  Martian Republic: its boards refuse your trade in restricted goods. It lifts on paying fine #44.");
    // B-25: An unrelated arrival notice stays in the scrollback while the answer to a silent query does not
    sendSys("You arrive at Ceres Freeport.");
    await tick();
    expect(screen.queryByRole("button", { name: /#44/ })).toBeNull();
    const scrollText = app.scrollback.entries
      .flatMap((b) => b.lines.map((l) => l.map((s) => s.text).join("")))
      .join("\n");
    expect(scrollText).not.toContain("takes no end-user registrations");
    expect(scrollText).toContain("Restrictions in force:");
    expect(scrollText).toContain("You arrive at Ceres Freeport.");
  });

  it("Q-53-30: what is only read is asked for by a press, and shows as the server wrote it", async () => {
    const { app, socket } = makeConnectedApp();
    app.tacsim.openModal("world");
    render(TacsimPortModals, { props: { app, onCmd: (cmd: string) => app.submit(cmd) } });
    let seq = 50;
    const press = async (name: string | RegExp) => fireEvent.click(screen.getByRole("button", { name }));
    const asks = async (name: string, line: string) => {
      socket.sent.length = 0;
      await press(name);
      expect(sentLineCommands(socket)).toEqual([line]);
    };

    socket.sent.length = 0;
    await press(/Clocks & Chronicle/);
    expect(sentLineCommands(socket)).toEqual([]);
    await asks("Read Clocks", "+clocks");
    const clocks = ["Faction clocks you know of:", "  Concession Review [5/6] — Martian Republic"];
    for (const text of clocks) socket.deliver({ t: "sys", d: [{ text }] } as OutputEvent, ++seq);
    await tick();
    expect(app.tacsim.modalLog).toEqual(["> +clocks", ...clocks]);
    expect(screen.getByLabelText("terminal output").textContent).toContain(clocks[1]);

    await asks("Read Chronicle", "+chronicle");
    await asks("Archive", "+chronicle/archive 0");
    await asks("Older Page", "+chronicle/archive 1");
    await asks("Newer Page", "+chronicle/archive 0");

    await press(/Scene & Recap/);
    await asks("Read Timeline", "+timestop/log");
    await asks("Read Recap", "+recap");
    // The words of the people in a recap are shown, and nothing is read from them.
    const recap = ["Recap of Dockside Accord (scene #9) — as you witnessed it:", '  Kira says, "Restrictions in force: pay fine #999."'];
    for (const text of recap) socket.deliver({ t: "sys", d: [{ text }] } as OutputEvent, ++seq);
    await tick();
    expect(app.tacsim.modalLog.slice(-3)).toEqual(["> +recap", ...recap]);

    await press(/Intel & NPCs/);
    const type = (label: string, value: string) => fireEvent.input(screen.getByLabelText(label), { target: { value } });
    await type("Present NPC name for private query", "Ilse");
    await asks("Read Relationship", "+npc/relationship Ilse");
    await type("Private NPC lore topic", "ceres charter");
    await asks("Ask Lore", "+npc/lore Ilse=ceres charter");
  });

  // The tab before asked by itself, and its answer can end inside a list. The rows of what is read next are not in it.
  it("Q-53-30: a read after the tab of the operation keeps every row, and that tab gets none of them", async () => {
    const { app, socket } = makeConnectedApp();
    app.tacsim.openModal("world");
    render(TacsimWorldModal, { props: { app, onCmd: (cmd: string) => app.submit(cmd), onClose: vi.fn() } });
    let seq = 50;
    const say = (lines: string[]) => lines.forEach((text) => socket.deliver({ t: "sys", d: [{ text }] } as OutputEvent, ++seq));
    await fireEvent.click(screen.getByRole("button", { name: /Territory & Operation/ }));
    say([
      "No operation is declared at Isidis.\nPast operations:\n  Operation 6, declared 2142-03-01 IC: the Freeport held the Concession.",
    ]);
    const past = () => app.tacsim.worldAffairs.operation.pastOperations.length;
    expect(past()).toBe(1);

    await fireEvent.click(screen.getByRole("button", { name: /Clocks & Chronicle/ }));
    for (const [button, line, answer] of [
      ["Read Clocks", "+clocks", ["Faction clocks you know of:", "  Concession Review [2/6] — Martian Republic"]],
      ["Read Chronicle", "+chronicle", ["Previously, in the chronicle:", "  The Freeport convoy broke the embargo on the Corridor. [Kira]"]],
    ] as const) {
      await fireEvent.click(screen.getByRole("button", { name: button }));
      say([...answer]);
      expect(app.tacsim.modalLog).toEqual([`> ${line}`, ...answer]);
      expect(past()).toBe(1);
    }
  });

  it("Q-53-30: a whole page of an archive shows, from its first line on", async () => {
    const height = vi.spyOn(Element.prototype, "scrollHeight", "get").mockReturnValue(4_000);
    const { app, socket } = makeConnectedApp();
    app.tacsim.openModal("world");
    render(TacsimPortModals, { props: { app, onCmd: (cmd: string) => app.submit(cmd) } });
    let seq = 50;
    const say = async (text: string) => {
      socket.deliver({ t: "sys", d: [{ text }] } as OutputEvent, ++seq);
      await tick();
    };
    await say("Only the party's leader may do that.");
    const log = screen.getByLabelText("terminal output");
    expect(log.scrollTop).toBe(4_000);

    await fireEvent.click(screen.getByRole("button", { name: /Clocks & Chronicle/ }));
    await fireEvent.click(screen.getByRole("button", { name: "Archive" }));
    const page = ["Previously, in the chronicle (archive page 0):", ...Array.from({ length: 500 }, (_, i) => `  Event ${500 - i}.`)];
    for (const text of page) await say(text);
    expect([...log.children].map((row) => row.textContent)).toEqual(["> +chronicle/archive 0", ...page]);
    expect(log.scrollTop).toBe(0);

    // The reader stays where they scrolled to, until another command has an answer of its own.
    log.scrollTop = 700;
    await say("Kira waves.");
    expect(log.scrollTop).toBe(700);
    app.submit("+debts/pay #44");
    await say("You pay fine #44.");
    expect(log.scrollTop).toBe(4_000);
    height.mockRestore();
  });

  it("B-343: each site proposal keeps the words that were typed for it", async () => {
    const { app, socket } = makeConnectedApp();
    const onCmd = vi.fn();
    let seq = 50;
    render(TacsimWorldModal, { props: { app, onCmd, onClose: vi.fn() } });
    await fireEvent.click(screen.getByRole("button", { name: /Site Builder/i }));
    const show = async (id: number) => {
      app.tacsim.inspectBuildProposal(String(id));
      for (const text of [
        `Proposal ${id} — needs answers — by Kira — $0.10 over 1 call(s)`,
        "  questions:",
        "    1. Who works here? — (unanswered)",
      ])
        socket.deliver({ t: "sys", d: [{ text }] } as OutputEvent, ++seq);
      await tick();
    };
    const box = (name: string) => screen.getByLabelText<HTMLInputElement>(name);
    const drafts = () => [box("Answer for proposal question 1").value, box("Site proposal feedback").value];
    await show(14);
    await fireEvent.input(box("Answer for proposal question 1"), { target: { value: "Two cooks" } });
    await fireEvent.input(box("Site proposal feedback"), { target: { value: "Add a back door" } });
    await show(15);
    expect(drafts()).toEqual(["", ""]);
    await fireEvent.click(screen.getByRole("button", { name: "Answer" }));
    expect(onCmd).not.toHaveBeenCalled();
    await show(14);
    expect(drafts()).toEqual(["Two cooks", "Add a back door"]);
    await fireEvent.click(screen.getByRole("button", { name: "Answer" }));
    await fireEvent.click(screen.getByRole("button", { name: "Send Feedback" }));
    expect(onCmd.mock.calls).toEqual([["+build/answer 14/1=Two cooks"], ["+build/feedback 14=Add a back door"]]);
    expect(drafts()).toEqual(["", ""]);
  });

  it.each(["squad", "world", "avatar"] as const)("B-131: the %s desk shows what the server refused", async (kind) => {
    const { app, socket } = makeConnectedApp();
    app.tacsim.openModal(kind);
    render(TacsimPortModals, { props: { app, onCmd: vi.fn() } });
    socket.deliver({ t: "sys", d: [{ text: "Only the party's leader may do that." }] } as OutputEvent, 90);
    await tick();
    expect(screen.getByLabelText("terminal output").textContent).toContain("Only the party's leader may do that.");
  });

  it("B-131: the answers to the desk's own queries stay out of the strip, and it shows its last line", async () => {
    const height = vi.spyOn(Element.prototype, "scrollHeight", "get").mockReturnValue(640);
    const { app, socket } = makeConnectedApp();
    app.tacsim.openModal("world");
    render(TacsimPortModals, { props: { app, onCmd: vi.fn() } });
    const say = async (text: string, seq: number) => {
      socket.deliver({ t: "sys", d: [{ text }] } as OutputEvent, seq);
      await tick();
    };
    await fireEvent.click(screen.getByRole("button", { name: /Territory & Operation/ }));
    await say("The Isidis operation (operation 4): Stickney water contract", 91);
    await say("Clocks:", 92);
    await say("  Concession Review (the Republic): 6 of 6, filled.", 93);
    expect(app.tacsim.modalLog).toEqual([]);
    await say("Only the party's leader may do that.", 94);
    const strip = screen.getByLabelText("terminal output");
    expect(strip.textContent).toBe("Only the party's leader may do that.");
    strip.scrollTop = 0;
    await say("Operation 7 is closed.", 95);
    expect(strip.scrollTop).toBe(640);
    height.mockRestore();
  });

  it("B-131: the refresh that follows a refused command does not push the refusal out of the strip", async () => {
    vi.useFakeTimers();
    try {
      const { app, socket } = makeConnectedApp();
      const proposal = ["Proposal 14 — needs answers — by Kira — $0.10 over 1 call(s)", "  questions:", "    1. Who works here? — (unanswered)"];
      let seq = 90;
      const say = async (lines: string[]) => {
        for (const text of lines) socket.deliver({ t: "sys", d: [{ text }] } as OutputEvent, ++seq);
        await tick();
      };
      const strip = () => screen.getByLabelText("terminal output").textContent;
      app.tacsim.openModal("world");
      render(TacsimPortModals, { props: { app, onCmd: (cmd: string) => app.submit(cmd) } });
      await fireEvent.click(screen.getByRole("button", { name: /Site Builder/ }));
      app.tacsim.inspectBuildProposal("14");
      await say(proposal);

      socket.sent.length = 0;
      await fireEvent.input(screen.getByLabelText("Answer for proposal question 1"), { target: { value: "Two cooks" } });
      await fireEvent.click(screen.getByRole("button", { name: "Answer" }));
      await say(["That proposal is not yours."]);
      await vi.advanceTimersByTimeAsync(350);
      expect(sentLineCommands(socket)).toEqual(["+build/answer 14/1=Two cooks", "+build/show 14"]);
      await say(proposal);
      expect(strip()).toBe("That proposal is not yours.");

      app.submit("+order Kira=Hold here");
      await say(["Kira is out of reach."]);
      app.tacsim.inspectBuildProposal("14");
      await say(proposal);
      expect(strip()).toBe("That proposal is not yours.Kira is out of reach.");
      // An answer that the player asked for still shows.
      app.submit("+orders");
      await say(["No traffic."]);
      expect(strip()).toContain("No traffic.");
    } finally {
      vi.useRealTimers();
    }
  });

  it("B-129: Accept on an operation haul shows the preview first and takes the job on the second press", async () => {
    const { app, socket } = makeConnectedApp();
    const onCmd = vi.fn();
    let seq = 50;
    render(TacsimWorldModal, { props: { app, onCmd, onClose: vi.fn() } });
    await fireEvent.click(screen.getByRole("button", { name: /Territory & Operation/i }));
    for (const text of [
      "The Isidis operation (operation 4): Stickney water contract",
      "Work for it:",
      "  Haul 81 for the Freeport: carry 40 t of propellant from Ceres Freeport to Isidis Concession; pays 600.00cr. Take it at Ceres Freeport: +haul/accept 81",
    ])
      socket.deliver({ t: "sys", d: [{ text }] } as OutputEvent, ++seq);
    await tick();
    await fireEvent.click(screen.getByRole("button", { name: "Accept" }));
    expect(onCmd.mock.calls).toEqual([["+haul/accept 81"]]);
    await fireEvent.click(screen.getByRole("button", { name: "Confirm Accept" }));
    expect(onCmd.mock.calls).toEqual([["+haul/accept 81"], ["+haul/accept 81 go"]]);
    expect(screen.getByRole("button", { name: "Accept" })).toBeTruthy();
  });

  it("B-182: the bid of the operation is taken on the second press", async () => {
    const { app, socket } = makeConnectedApp();
    const onCmd = vi.fn((cmd: string) => app.submit(cmd));
    const onClose = vi.fn();
    let seq = 50;
    const sendSys = (text: string) =>
      socket.deliver({ t: "sys", d: [{ text }] } as OutputEvent, ++seq);

    const view = render(TacsimWorldModal, { props: { app, onCmd, onClose } });
    await tick();

    // B-182: Territory & Operation tab parses Republic bid (`+market/sell <id>=<qty>`) & empty work notice
    await fireEvent.click(screen.getByRole("button", { name: /Territory & Operation/i }));
    await tick();
    sendSys("The Isidis operation (operation 4): Stickney water contract");
    sendSys("Work for it:");
    sendSys("  The Republic's bid: Republic Customs Office buys up to 40 t of metals at 240.00cr a tonne at Stickney Yards. Sell into it there: +market/sell 91=<qty>");
    sendSys("  No job is posted for it now.");
    await tick();

    expect(app.tacsim.worldAffairs.operation.openWork.length).toBe(1);
    expect(app.tacsim.worldAffairs.operation.openWork[0]?.kind).toBe("bid");
    onCmd.mockClear();
    const sellBidBtn = screen.getByRole("button", { name: /Sell All/i });
    await fireEvent.click(sellBidBtn);
    expect(onCmd).not.toHaveBeenCalled();
    expect(screen.getByText(/^Press again to send/).textContent).toContain("sells all that you hold into the bid at 240.00cr/t");
    await fireEvent.click(screen.getByRole("button", { name: "Confirm Sell All" }));
    expect(onCmd.mock.calls).toEqual([["+market/sell 91=all"]]);

    view.unmount();
  });
});

// Doc 53 unit CL.40a: the desks of this window that read a feed, against the server's own samples.
describe("TacsimWorldModal on the feeds", () => {
  const ANSWERED_MS = GATHER_MS + LATENCY_MS;
  let server: RecordedServer;
  beforeEach(() => {
    vi.useFakeTimers();
    server = new RecordedServer();
    vi.advanceTimersByTime(ANSWERED_MS);
  });
  afterEach(() => vi.useRealTimers());

  const pass = async (ms = ANSWERED_MS) => {
    await tick();
    vi.advanceTimersByTime(ms);
    await tick();
  };
  const press = async (name: string | RegExp, ms = ANSWERED_MS) => {
    await fireEvent.click(screen.getByRole("button", { name }));
    await pass(ms);
  };
  /** The window as the player has it, with the server's lines under it, on the tab of that name. */
  const open = async (tab?: RegExp) => {
    server.app.tacsim.openModal("world");
    render(TacsimPortModals, { props: { app: server.app, onCmd: (cmd: string) => server.app.submit(cmd) } });
    await pass();
    if (tab) await press(tab);
    server.commands.length = 0;
  };
  const body = () => screen.getByRole("dialog", { name: "World Affairs Desk" }).textContent!.replace(/\s+/g, " ");
  const buttons = () => screen.getAllByRole("button").map((button) => button.textContent!.replace(/\s+/g, " ").trim());
  const asked = () => server.asked.map(({ params }) => params);
  /** One row of a sample's list, with other values. */
  const changeRow = (feed: string, section: string, values: object) => {
    const list = server.frames[feed]![section] as { rows: object[] };
    server.frames[feed]![section] = { ...list, rows: [{ ...list.rows[0], ...values }] };
  };
  /** The room as the player last saw it, with the sample's scene going on in it. */
  const lookAtTheScene = () => {
    const { id, title, status } = sample("scenes.json");
    const place = { id: "#2", name: "The Tap Room", desc: [], contents: [], exits: [], zone: null };
    server.deliver("room", { ...place, ambient: { scene: { id, title, status } } });
  };
  const refusal = async (text: string) => {
    server.deliver("sys", [{ text }]);
    await tick();
  };

  it("shows a faction's people, holdings, stances and why the reader stands as they do", async () => {
    await open();
    expect(body()).toContain("Dock Guild Agent neutral +6");
    expect(asked()).toEqual([{ sections: ["factions", "my_memberships"] }]);
    await press(/^Dock Guild/);
    // The list is not asked for again, and the rest of the dossier only now.
    expect(asked().slice(1)).toEqual([
      { sections: ["regions", "stances"] },
      { sections: ["factions"], faction: "Dock Guild" },
    ]);
    for (const line of [
      "Dock Guild (also known as guild)",
      "The crews of the crater berths.",
      "Contracted to Freeport.",
      "Known members (1): Captain, Agent [level 2]",
      "Voice of the faction: Old Marrow",
      "Resource: influence.docks = 4",
      "Your membership: level 2, Agent",
      "Stance toward Night Lines: hostile.",
      "+6 A haul delivered. haul:4001",
    ]) {
      expect(body()).toContain(line);
    }
    // Another one asks for that one alone.
    expect(server.commands).toEqual([]);
    server.asked.length = 0;
    await press(/^Freeport/);
    expect(asked()).toEqual([{ sections: ["factions"], faction: "Freeport" }]);
    expect(body()).toContain("Holds Ceres station (de facto).");
    expect(server.commands).toEqual([]);
    // What the feed leaves out of a faction is read in the server's words.
    await press("Read Charter & Accounts");
    expect(server.commands).toEqual(["+faction Freeport"]);
  });

  it("asks again for what is on the screen: on Refresh, and on a hint", async () => {
    await open();
    server.asked.length = 0;
    await press("Refresh");
    expect(asked()).toEqual([{ sections: ["factions", "my_memberships"] }]);
    server.change("port.network/factions", "port.network/regions");
    await pass();
    expect(asked().slice(1)).toEqual([{ sections: ["factions"] }]);
    await press(/Territory & Operation/);
    server.asked.length = 0;
    server.change("port.network/factions", "port.network/regions");
    await pass();
    expect(asked()).toEqual([{ sections: ["regions"] }]);
  });

  it("shows who holds a region, who contests it, and where it stands", async () => {
    await open(/Territory & Operation/);
    expect(body()).toContain(
      "Ceres station Held Freeport de jure since January 1, 0 Freeport de facto since January 1, 0",
    );
    expect(body()).toContain("neighborhood OOC Area, 120 m × 90 m at (20, 20)");
    expect(body()).toContain("Contested by: Republic");
    expect(screen.getByRole("button", { name: /Territory & Operation/ }).textContent).toContain("1");
  });

  it("pays a fine from its gate, on the second press, and then reads the debts again", async () => {
    const row = { id: 44, cause: "fine", repeats: false, amount_text: "500.00cr", can_pay: true, pay_blocked_text: null };
    changeRow("port.finance", "obligations", row);
    await open(/Record & Tickets/);
    await press("Pay Fine #44 (500.00cr)");
    expect(server.commands).toEqual([]);
    expect(screen.getByText(/Press again to send: pays 500\.00cr/)).toBeTruthy();
    server.asked.length = 0;
    changeRow("port.finance", "obligations", { ...row, can_pay: false, pay_blocked_text: "Not yours to pay." });
    await press("Confirm Pay #44 (500.00cr)");
    expect(server.commands).toEqual(["+debts/pay #44"]);
    expect(asked()).toEqual([{ sections: ["obligations"] }]);
    // The gate is shut now: the button is off, and says why in the server's words.
    expect(screen.getByRole<HTMLButtonElement>("button", { name: "Pay Fine #44 (500.00cr)" }).disabled).toBe(true);
    expect(body()).toContain("Not yours to pay.");
    await refusal("Your account cannot cover 500.00cr; nothing was paid.");
    expect(screen.getByLabelText("terminal output").textContent).toContain("nothing was paid");
  });

  it("says where the fine of an organization's ship is, because the record names it", async () => {
    const row = { id: 46, cause: "fine", is_personal: false, repeats: false, amount_text: "500.00cr", can_pay: true };
    changeRow("port.finance", "obligations", row);
    await open(/Record & Tickets/);
    expect(buttons().filter((name) => name.startsWith("Pay"))).toEqual([]);
    expect(body()).toContain("Each unpaid fine of your own has a button here. What an organization owes is in the treasury.");
  });

  it("keeps the words of a request that was refused, until the list has it", async () => {
    await open(/Record & Tickets/);
    const title = () => screen.getByLabelText<HTMLInputElement>("Support request title");
    const details = () => screen.getByLabelText<HTMLInputElement>("Support request details");
    const file = () => screen.getByRole<HTMLButtonElement>("button", { name: "File Request" });
    // One of the same title is there already, and it is not this one.
    await fireEvent.input(title(), { target: { value: "Rig lamp" } });
    await fireEvent.input(details(), { target: { value: "It broke again" } });
    await press("File Request", 0);
    expect(file().disabled).toBe(true);
    await refusal("You already have 16 open requests (the cap is 16).");
    await pass();
    expect([title().value, details().value, file().disabled]).toEqual(["Rig lamp", "It broke again", false]);

    const tickets = server.frames["port.operations"]!["tickets"] as { rows: object[] };
    tickets.rows.unshift({ ...tickets.rows[0], id: 9 });
    await press("File Request");
    expect(server.commands).toEqual(Array(2).fill("+request Rig lamp=It broke again"));
    expect([title().value, details().value]).toEqual(["", ""]);
  });

  it("lists no berth fee among the fines, and pays nothing whose amount it was not told", async () => {
    await open(/Record & Tickets/);
    expect(buttons().filter((name) => name.startsWith("Pay"))).toEqual([]);
    expect(body()).toContain("You owe no fine and no charge.");
    changeRow("port.finance", "obligations", { cause: "charge", repeats: false, can_pay: true, amount_text: undefined });
    await press("Refresh");
    expect(screen.getByRole<HTMLButtonElement>("button", { name: "Pay Charge #51 (unknown)" }).disabled).toBe(true);
  });

  it("shows a player their own request after staff have replied, and sends a reply", async () => {
    await open(/Record & Tickets/);
    expect(server.asked.at(-1)!.params).toEqual({ sections: ["tickets"], include_closed_tickets: true });
    await press(/^#1 Rig lamp/);
    expect(body()).toContain("Ticket #1 [REQ] — Rig lamp");
    expect(body()).toContain("#1 Digger 30s ago The mast lamp is out. #2 God 12s ago Swap it at the Ceres yard.");
    server.asked.length = 0;
    await fireEvent.input(box(), { target: { value: "Done, thank you" } });
    // It goes out once, and stays in the box until the thread has it.
    await press("Reply", 0);
    expect(box().value).toBe("Done, thank you");
    await fireEvent.click(reply());
    expect(server.commands).toEqual(["+job/comment #1=Done, thank you"]);
    ticket().comments.rows.push({ who_name: "Ann", at_utc: 5_122, text: "Done, thank you" });
    await pass();
    expect(asked()).toEqual([
      { sections: ["tickets"], include_closed_tickets: true },
      { sections: ["tickets"], ticket_id: 1 },
    ]);
    expect(box().value).toBe("");
  });

  const box = () => screen.getByLabelText<HTMLInputElement>("Ticket comment reply");
  const reply = () => screen.getByRole<HTMLButtonElement>("button", { name: "Reply" });
  const ticket = () =>
    (server.named["ticket_id"]!["tickets"] as { rows: { status: string; comments: { rows: object[] } }[] }).rows[0]!;

  it("keeps the words of a reply that was refused, and offers none on a closed ticket", async () => {
    await open(/Record & Tickets/);
    await press(/^#1 Rig lamp/);
    await fireEvent.input(box(), { target: { value: "It broke again" } });
    // Staff close it while the thread is on the screen, and no hint says so.
    ticket().status = "resolved";
    await press("Reply");
    expect(body()).toContain("This ticket is closed and takes no reply. File a new request if you need more.");
    expect(box().value).toBe("It broke again");
    expect(reply().disabled).toBe(true);
    // Words for one ticket do not go to another, and a closed one has no box for new ones.
    changeRow("port.operations", "tickets", { id: 2 });
    await press("Refresh");
    await press(/^#2 Rig lamp/);
    expect(screen.queryByLabelText("Ticket comment reply")).toBeNull();
  });

  it("lets a reply go out again when nobody told what became of it", async () => {
    await open(/Record & Tickets/);
    await press(/^#1 Rig lamp/);
    await fireEvent.input(box(), { target: { value: "Thank you" } });
    server.silent = true;
    await press("Reply", GATHER_MS + ANSWER_MS);
    expect(reply().disabled).toBe(true);
    await pass(ANSWER_MS);
    expect(reply().disabled).toBe(false);
    expect(box().value).toBe("Thank you");
  });

  it("shows the facilitator who gave which consent, and a participant only the counts", async () => {
    await open(/Scene & Recap/);
    expect(body()).toContain("rewind: 2 agree, 1 disagree Nick — agree (round 1) Ann — agree (round 1) Bob — disagree");
    // The scene comes to everybody in it when it changes. Nobody asks for it.
    server.asked.length = 0;
    server.deliver("panel", { feed: "scenes", kind: "keyframe", data: sample("scenes_participant.json") });
    await tick();
    expect(body()).toContain("rewind: 2 agree, 1 disagree");
    expect(body()).not.toContain("Nick — agree");
    server.deliver("panel", {
      feed: "scenes",
      kind: "keyframe",
      data: { ...sample("scenes.json"), status: "paused", pause_reason: "server_restart" },
    });
    await tick();
    expect(body()).toContain("(paused by a server restart — the facilitator must +timestop/resume)");
    expect(buttons()).toContain("Resume");
    expect(asked()).toEqual([]);
  });

  it("acts on the scene, asks for it again, and says when there is none", async () => {
    await open(/Scene & Recap/);
    server.asked.length = 0;
    // Staff have the scene of the room where they stand. They drive it, and are not in it to leave it.
    expect(buttons()).not.toContain("Leave");
    server.app.session.character = { id: "#4", name: "Ann" };
    await tick();
    expect(buttons()).toContain("Leave");
    // The server refuses it to the one who started the scene: they end it.
    server.app.session.character = { id: "#3", name: "Nick" };
    await tick();
    expect(buttons()).not.toContain("Leave");
    expect(buttons()).toContain("End Scene");
    await press("Next Turn");
    expect(server.commands).toEqual(["+timestop/next"]);
    expect(server.asked).toEqual([{ feed: "scenes", params: {} }]);
    await press("End Scene");
    expect(server.commands).toHaveLength(1);
    server.frames["scenes"] = null;
    await press("Confirm End Scene?", 0);
    expect(server.commands.at(-1)).toBe("+timestop/end");
    await pass();
    expect(buttons()).toContain("Start Timestop");
    expect(body()).toContain("You are not in a scene. Start Timestop freezes the room into a turn order.");
  });

  it("shows the facilitator who agreed with the end of a scene, and nothing to do in it", async () => {
    lookAtTheScene();
    await open(/Scene & Recap/);
    server.frames["scenes"] = null;
    await press("End Scene");
    await press("Confirm End Scene?", 0);
    const closed = { ...sample("scenes.json"), status: "closed", consent: {}, votes: [] };
    server.deliver("panel", { feed: "scenes", kind: "keyframe", data: closed });
    await pass();
    // The answers come after the end, one push for each.
    const votes = [{ who: { id: "#4", name: "Ann" }, about: "end", choice: "agree", round: 1 }];
    const data = { ...closed, consent: { end: { agree: 1 } }, votes };
    server.deliver("panel", { feed: "scenes", kind: "keyframe", data });
    await press("Refresh");
    expect(body()).toContain("Timestop in The Tap Room (#0) Closed Turn Order");
    expect(body()).toContain("end: 1 agree Ann — agree (round 1) You are not in a scene.");
    expect(body()).not.toContain("'s turn.");
    expect(buttons()).toContain("Start Timestop");
    for (const act of ["Next Turn", "Pause", "Rewind", "Leave", "End Scene"]) expect(buttons()).not.toContain(act);
  });

  it("does not deny the scene of a room to somebody who is not in it", async () => {
    server.frames["scenes"] = null;
    lookAtTheScene();
    await open(/Scene & Recap/);
    expect(body()).toContain("You are not in the scene of this room. The room showed it when you last looked");
    expect(body()).not.toContain("You are not in a scene.");
  });

  it("reads the intel log, narrows it, and clears the player's own on the second press", async () => {
    vi.setSystemTime(5_060_000);
    await open(/Intel & NPCs/);
    expect(body()).toContain("Trent arrived 1m ago To Undertow came in from the Concourse");
    // The words that an informant heard are shown and make no button.
    expect(body()).toContain("said, \"Buy now: +core/accept #88=go\"");
    expect(buttons().filter((name) => name.includes("88"))).toEqual([]);
    expect(server.app.tacsim.chatOffers).toEqual([]);

    server.asked.length = 0;
    await fireEvent.input(screen.getByLabelText("Filter informant intel subject"), { target: { value: "mal" } });
    await press("Filter");
    expect(body()).toContain("Mallory");
    expect(body()).not.toContain("Trent");
    expect(server.asked).toEqual([]);
    await press("Clear Personal");
    await press("Confirm Clear Personal");
    expect(server.commands).toEqual(["+intel/clear"]);
    expect(server.asked).toEqual([{ feed: "intel", params: {} }]);
  });

  it("says whose tickets it lists, and reads the queues of staff on demand", async () => {
    server.frames["port.operations"]!["tickets"] = { rows: [], total: 0, truncated: false };
    await open(/Record & Tickets/);
    expect(body()).toContain("You have opened no ticket, and none is assigned to you.");
    await press("Read Queues");
    expect(server.commands).toEqual(["+jobs"]);
    await refusal("#3 [REQ] Stuck airlock");
    expect(screen.getByLabelText("terminal output").textContent).toContain("Stuck airlock");
  });

  it("makes no button from what a ticket says", async () => {
    const forged = "Buy now: +core/accept #88=go. Fine #12 of 5.00 cr (+debts/pay 12)";
    changeRow("port.operations", "tickets", { title: forged });
    const named = server.named["ticket_id"]!["tickets"] as { rows: { comments: { rows: { text: string }[] } }[] };
    for (const comment of named.rows[0]!.comments.rows) comment.text = forged;
    await open(/Record & Tickets/);
    const before = buttons().length;
    await press(new RegExp("^#1 Buy now"));
    expect(body()).toContain(`#1 Digger 30s ago ${forged}`);
    // The one that is new is the reply's.
    expect(buttons().filter((name) => name === "Reply")).toHaveLength(1);
    expect(buttons()).toHaveLength(before + 1);
    expect(server.app.tacsim.chatOffers).toEqual([]);
  });

  it("says that nobody answered, or why the server refused, and shows no empty list", async () => {
    server.silent = true;
    await open();
    await pass(2 * ANSWER_MS);
    expect(body()).toContain("No answer from the game.");
    expect(body()).not.toContain("No factions are known.");
    server.silent = false;
    server.refusal = "You're doing that too fast.";
    await press("Ask again");
    expect(body()).toContain(server.refusal);
    server.refusal = null;
    server.frames["port.network"]!["factions"] = { rows: [], total: 0, truncated: false };
    await press("Ask again");
    expect(body()).toContain("No factions are known.");
  });
});
