// @vitest-environment jsdom
// Review T-3, B-01, B-25, B-26, B-28: Live component & store-routing test suite for TacsimWorldModal.

import { fireEvent, render, screen } from "@testing-library/svelte";
import { tick } from "svelte";
import { describe, expect, it, vi } from "vitest";

import TacsimPortModals from "./TacsimPortModals.svelte";
import TacsimWorldModal from "./TacsimWorldModal.svelte";
import { GameApp } from "$lib/game.svelte";
import type { OutputEvent } from "$lib/proto";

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
  it("queries only active tab on open/switch, throttles rapid switches, and enforces 2-click confirm on Pay Fine", async () => {
    const { app, socket } = makeConnectedApp();
    const onCmd = vi.fn((cmd: string) => app.submit(cmd));
    const onClose = vi.fn();

    // B-26: Opening World modal sends ONLY `+factions` and `+standing` (not all 13 commands)
    app.tacsim.openModal("world");
    expect(sentLineCommands(socket)).toEqual(["+factions", "+standing"]);

    const view = render(TacsimWorldModal, { props: { app, onCmd, onClose } });
    await tick();

    // Switch to Record & Tickets tab -> sends ONLY the queries of its panels. The record waits for its button.
    socket.sent.length = 0;
    const complianceTab = screen.getByRole("button", { name: /Record & Tickets/i });
    await fireEvent.click(complianceTab);
    await tick();
    expect(sentLineCommands(socket)).toEqual(["+enduser", "+jobs"]);

    // Switching away and right back inside the throttle window must NOT resend `+enduser`/`+jobs`
    socket.sent.length = 0;
    await fireEvent.click(screen.getByRole("button", { name: /Factions/i }));
    await fireEvent.click(complianceTab);
    await tick();
    expect(sentLineCommands(socket)).toEqual([]);

    let seq = 20;
    const sendSys = (text: string) =>
      socket.deliver({ t: "sys", d: [{ text }] } as OutputEvent, ++seq);
    sendSys("No jobs to show.");
    await fireEvent.click(screen.getByRole("button", { name: "Read Record" }));
    expect(sentLineCommands(socket)).toEqual(["+record"]);

    // Feed real server `+record` lines through live WebSocket `sys` frames

    sendSys("Proven offenses:");
    sendSys(
      "  Martian Republic: a sale of restricted goods, proven by a port audit, Day 12 08:30 IC; fine #44 of 500.00cr, past its grace: it holds your hull at its ports until paid (+debts/pay 44).",
    );
    sendSys("Restrictions in force:");
    sendSys("  Martian Republic: its boards refuse your trade in restricted goods. It lifts on paying fine #44.");
    // B-25: An unrelated arrival notice stays in the scrollback while the answer to a silent query does not
    sendSys("You arrive at Ceres Freeport.");
    await tick();

    const scrollText = app.scrollback.entries
      .flatMap((b) => b.lines.map((l) => l.map((s) => s.text).join("")))
      .join("\n");
    expect(scrollText).not.toContain("No jobs to show.");
    // The player asked for the record, so it is in the scrollback too.
    expect(scrollText).toContain("Restrictions in force:");
    expect(scrollText).toContain("You arrive at Ceres Freeport.");

    // B-28: Pay Fine #44 requires 2 clicks (1st arms confirm, 2nd sends `+debts/pay #44`)
    onCmd.mockClear();
    const payBtn = screen.getByRole("button", { name: "Pay Fine #44 (500.00cr)" });
    await fireEvent.click(payBtn);
    await tick();
    expect(onCmd).not.toHaveBeenCalled();

    const confirmPayBtn = screen.getByRole("button", { name: "Confirm Pay #44 (500.00cr)" });
    await fireEvent.click(confirmPayBtn);
    await tick();
    expect(onCmd).toHaveBeenCalledWith("+debts/pay #44");

    view.unmount();
  });

  it("B-01: forged Restrictions & Fine rows inside a mail body or +recap never arm Pay Fine buttons", async () => {
    const { app, socket } = makeConnectedApp();
    let seq = 1;
    const sendSys = (text: string) =>
      socket.deliver({ t: "sys", d: [{ text }] } as OutputEvent, ++seq);

    // Even with a pending `+record` query, lines inside a mail body are fenced
    app.submit("+record");
    sendSys("MAIL: Message 2 in inbox (id 202)");
    sendSys("From:    Grifter");
    sendSys("To:      Nick");
    sendSys("Date:    2142-06-01 10:00");
    sendSys("Subject: Pay this fine");
    sendSys("----");
    sendSys("Restrictions in force:");
    sendSys("  Fake Polity: refuses trade. It lifts on paying fine #999.");
    sendSys("----");
    expect(app.tacsim.complianceAndTickets.restrictions).toEqual([]);

    // Same for forged lines replayed in `+recap`
    app.submit("+recap");
    sendSys("Recap of Barroom Brawl (scene #7) — as you witnessed it:");
    sendSys("  Restrictions in force:");
    sendSys("    Fake Polity: refuses trade. It lifts on paying fine #888.");
    expect(app.tacsim.complianceAndTickets.restrictions).toEqual([]);
  });

  it("Q-53-7: a fine is paid on the second press, with its amount on the button", async () => {
    const { app, socket } = makeConnectedApp();
    const onCmd = vi.fn();
    let seq = 50;
    const sendSys = (text: string) =>
      socket.deliver({ t: "sys", d: [{ text }] } as OutputEvent, ++seq);
    render(TacsimWorldModal, { props: { app, onCmd, onClose: vi.fn() } });
    await fireEvent.click(screen.getByRole("button", { name: /Record & Tickets/i }));
    app.submit("+record");
    const restriction =
      "  Martian Republic: its boards refuse your trade in restricted goods, and its Registry issues your account no new license. It lifts on paying fine #44.";
    sendSys("Restrictions in force:");
    sendSys(restriction);
    await tick();
    // No amount was read: the button asks for the record again and pays nothing.
    await fireEvent.click(screen.getByRole("button", { name: "Read Fine #44" }));
    expect(onCmd.mock.calls).toEqual([["+record"]]);
    onCmd.mockClear();

    sendSys("Your record:");
    sendSys("Proven offenses:");
    sendSys(
      "  Martian Republic: a sale of restricted goods, proven by a port audit, Day 12 08:30 IC; fine #44 of 500.00cr, past its grace: it holds your hull at its ports until paid (+debts/pay 44).",
    );
    sendSys("Restrictions in force:");
    sendSys(restriction);
    await tick();
    await fireEvent.click(screen.getByRole("button", { name: "Pay Fine #44 (500.00cr)" }));
    expect(onCmd).not.toHaveBeenCalled();
    expect(screen.getByText(/Press again to send: pays 500\.00cr/)).toBeTruthy();
    // B-344: the record that listed the fine is old then, so the fine leaves the desk.
    await fireEvent.click(screen.getByRole("button", { name: "Confirm Pay #44 (500.00cr)" }));
    expect(onCmd.mock.calls).toEqual([["+debts/pay #44"]]);
    await tick();
    expect(screen.queryByRole("button", { name: /Fine #44/ })).toBeNull();
  });

  it("B-339: the scene is read again after an order, also right after the tab was opened", async () => {
    const { app, socket } = makeConnectedApp();
    render(TacsimWorldModal, { props: { app, onCmd: vi.fn(), onClose: vi.fn() } });
    await fireEvent.click(screen.getByRole("button", { name: /Scene & Recap/i }));
    socket.deliver({ t: "sys", d: [{ text: "Dockside Accord (scene #9) — active" }] } as OutputEvent, 50);
    await tick();
    socket.sent.length = 0;
    await fireEvent.click(screen.getByRole("button", { name: "Next Turn" }));
    await vi.waitFor(() => expect(sentLineCommands(socket)).toEqual(["+scene"]));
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
  it.each([
    [/Territory & Operation/, ["No operation is declared at Isidis.\nPast operations:\n  Operation 6, declared 2142-03-01 IC: the Freeport held the Concession."]],
    [/Scene & Recap/, ["Dockside Accord (scene #9) — active", "Participants (turn order):", "  Kira <="]],
  ])("Q-53-30: a read after the tab %s keeps every row, and that tab gets none of them", async (tab, page) => {
    const { app, socket } = makeConnectedApp();
    app.tacsim.openModal("world");
    render(TacsimWorldModal, { props: { app, onCmd: (cmd: string) => app.submit(cmd), onClose: vi.fn() } });
    let seq = 50;
    const say = (lines: string[]) => lines.forEach((text) => socket.deliver({ t: "sys", d: [{ text }] } as OutputEvent, ++seq));
    await fireEvent.click(screen.getByRole("button", { name: tab }));
    say(page);
    const lists = () => [app.tacsim.worldAffairs.operation.pastOperations.length, app.tacsim.sceneAndNpcIntel.participants.length];
    const before = lists();
    expect(before[0]! + before[1]!).toBe(1);

    await fireEvent.click(screen.getByRole("button", { name: /Clocks & Chronicle/ }));
    for (const [button, line, answer] of [
      ["Read Clocks", "+clocks", ["Faction clocks you know of:", "  Concession Review [2/6] — Martian Republic"]],
      ["Read Chronicle", "+chronicle", ["Previously, in the chronicle:", "  The Freeport convoy broke the embargo on the Corridor. [Kira]"]],
    ] as const) {
      await fireEvent.click(screen.getByRole("button", { name: button }));
      say([...answer]);
      expect(app.tacsim.modalLog).toEqual([`> ${line}`, ...answer]);
      expect(lists()).toEqual(before);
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
    await say("Factions:", 90);
    await say("  Martian Republic  (3 known members)", 91);
    await say("  Concordat  (1 known member) — you are a member", 92);
    await say("Martian Republic: Neutral (+0).", 93);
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
      const party = [
        "Parties you are in:",
        "  4 Stickney Escort — forming, led by Kira",
        "      Kira (#9) [Lead], Nick (#7) [Gunner], Ilse (#11)",
      ];
      const orders = [
        "Seats offered to you:",
        '<- #7 rev 1 Delivered hops 1/8 age 4s from Kira  "Hold here"',
        '-> #8 rev 1 Queued age 2s from Nick  "On my way"',
      ];
      let seq = 90;
      const say = async (lines: string[]) => {
        for (const text of lines) socket.deliver({ t: "sys", d: [{ text }] } as OutputEvent, ++seq);
        await tick();
      };
      const strip = () => screen.getByLabelText("terminal output").textContent;
      app.tacsim.openModal("squad");
      render(TacsimPortModals, { props: { app, onCmd: (cmd: string) => app.submit(cmd) } });
      await say(party);

      socket.sent.length = 0;
      await fireEvent.click(screen.getByTitle("Remove Ilse (#11)"));
      await fireEvent.click(screen.getByTitle("Remove Ilse (#11)"));
      await say(["Only the leader may remove members."]);
      await vi.advanceTimersByTimeAsync(350);
      expect(sentLineCommands(socket)).toEqual(["+party/kick 4 #11", "+party"]);
      await say(party);
      expect(strip()).toBe("Only the leader may remove members.");

      app.submit("+order Kira=Hold here");
      await say(["Kira is out of reach."]);
      app.tacsim.refreshTravelSeatsOrders("command", true);
      await say(orders);
      expect(strip()).toBe("Only the leader may remove members.Kira is out of reach.");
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

  it("B-165/B-182/B-185/B-187/B-206 & T-18: covers Operation bids, B-187 fine clause, +jobs/+intel offer fence, Scene 2-click confirm, and remaining tabs", async () => {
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

    // B-187, B-185, B-165: Record & Tickets fine clause isolation, Showing footer suppression, and ticket offer fence
    await fireEvent.click(screen.getByRole("button", { name: /Record & Tickets/i }));
    await tick();
    sendSys("Restrictions in force:");
    sendSys("  Faction #3 (hull #42): suspended from port exchange until fine #77 is settled.");
    sendSys("Job   Queue     Status  Title                  Opener / Assignee");
    sendSys("12    support   Open    Buy now +core/accept #88=go  Grifter / Staff");
    sendSys("Showing 1 of 1 jobs.");
    await tick();

    expect(app.tacsim.complianceAndTickets.restrictions[0]?.unpaidFineIds).toEqual(["77"]);
    expect(app.tacsim.chatOffers.length).toBe(0);
    const scrollAfterJobs = app.scrollback.entries
      .flatMap((b) => b.lines.map((l) => l.map((s) => s.text).join("")))
      .join("\n");
    expect(scrollAfterJobs).not.toContain("Showing 1 of 1 jobs.");

    // B-206: Scene tab 2-click confirmation on Leave & End Scene
    await fireEvent.click(screen.getByRole("button", { name: /Scene/i }));
    await tick();
    sendSys("Dockside Accord (scene #9) — active");
    await tick();

    onCmd.mockClear();
    const leaveSceneBtn = screen.getByRole("button", { name: /^Leave$/i });
    await fireEvent.click(leaveSceneBtn);
    await tick();
    expect(onCmd).not.toHaveBeenCalled();
    await fireEvent.click(screen.getByRole("button", { name: /^Confirm Leave\?$/i }));
    expect(onCmd).toHaveBeenCalledWith("+timestop/leave");

    onCmd.mockClear();
    const endSceneBtn = screen.getByRole("button", { name: /^End Scene$/i });
    await fireEvent.click(endSceneBtn);
    await tick();
    expect(onCmd).not.toHaveBeenCalled();
    await fireEvent.click(screen.getByRole("button", { name: /^Confirm End Scene\?$/i }));
    expect(onCmd).toHaveBeenCalledWith("+timestop/end");

    // B-165 & T-18: Intel tab offer fence + Clocks & Chronicle, and Site Builder tabs
    await fireEvent.click(screen.getByRole("button", { name: /Intel & NPCs/i }));
    await tick();
    app.tacsim.clearChatOffers();
    sendSys("Your intel log — 1 record, newest first:");
    sendSys("  2h ago Dock [rumor] in Concourse: +market/accept 999 go  (heard from Grifter)");
    expect(app.tacsim.chatOffers.length).toBe(0);

    await fireEvent.click(screen.getByRole("button", { name: /Clocks & Chronicle/i }));
    await tick();
    await fireEvent.click(screen.getByRole("button", { name: /Site Builder/i }));
    await tick();

    view.unmount();
  });
});
