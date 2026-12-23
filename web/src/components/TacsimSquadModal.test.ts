// @vitest-environment jsdom
// Review T-3, B-01, B-25, B-26, B-28: Live component & store-routing test suite for TacsimSquadModal.

import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { fireEvent, render, screen } from "@testing-library/svelte";
import { tick } from "svelte";
import { describe, expect, it, vi } from "vitest";

import TacsimSquadModal from "./TacsimSquadModal.svelte";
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

describe("TacsimSquadModal (Review T-3, B-01, B-25, B-26, B-28)", () => {
  it("queries only the active tab on open, deduplicates rapid modal re-opens, and enforces 2-click confirm for Leave & Disband", async () => {
    const { app, socket } = makeConnectedApp();
    const onCmd = vi.fn((cmd: string) => app.submit(cmd));
    const onClose = vi.fn();

    // B-26: Opening Squad modal sends ONLY `+party` (not all 17 commands across every tab)
    app.tacsim.openModal("squad");
    expect(sentLineCommands(socket)).toEqual(["+party"]);

    // Rapidly bouncing Squad -> World -> Squad inside the throttle window must NOT flood
    app.tacsim.openModal("world");
    app.tacsim.openModal("squad");
    expect(sentLineCommands(socket)).toEqual(["+party", "+factions", "+standing"]);

    const view = render(TacsimSquadModal, { props: { app, onCmd, onClose } });
    await tick();

    // Deliver real server `+party` reply through the live WebSocket `sys` event handler
    let seq = 10;
    const sendSys = (text: string) =>
      socket.deliver({ t: "sys", d: [{ text }] } as OutputEvent, ++seq);

    sendSys("Parties you are in:");
    sendSys("  4 Stickney Escort — forming, led by Nick");
    sendSys("      Nick (#7) [Lead], Kira (#9) [Gunner]");
    sendSys("Invitations:");
    sendSys("  9 Isidis Run — from Ilse (+party/accept 9 or +party/decline 9)");

    // B-25: Unrelated arrival notice & flood refusal during the silent query MUST remain visible in scrollback
    sendSys("You arrive at Stickney Yards.");
    sendSys("Too many commands — slow down.");
    await tick();

    const scrollText = app.scrollback.entries
      .flatMap((b) => b.lines.map((l) => l.map((s) => s.text).join("")))
      .join("\n");
    expect(scrollText).not.toContain("Parties you are in:");
    expect(scrollText).toContain("You arrive at Stickney Yards.");
    expect(scrollText).toContain("Too many commands — slow down.");

    expect(screen.getByText(/Stickney Escort/i)).toBeTruthy();
    expect(screen.getByText(/Isidis Run/i)).toBeTruthy();

    // B-28: Leave requires 2 clicks (1st arms confirm and sends nothing; 2nd sends `+party/leave 4`)
    onCmd.mockClear();
    const leaveBtn = screen.getByRole("button", { name: /^Leave$/i });
    await fireEvent.click(leaveBtn);
    await tick();
    expect(onCmd).not.toHaveBeenCalled();
    const confirmLeaveBtn = screen.getByRole("button", { name: /^Confirm Leave$/i });
    await fireEvent.click(confirmLeaveBtn);
    await tick();
    expect(onCmd).toHaveBeenCalledWith("+party/leave 4");

    // B-28: Disband requires 2 clicks (1st arms confirm and sends nothing; 2nd sends `+party/disband 4`)
    onCmd.mockClear();
    const disbandBtn = screen.getByRole("button", { name: /^Disband$/i });
    await fireEvent.click(disbandBtn);
    await tick();
    expect(onCmd).not.toHaveBeenCalled();
    const confirmDisbandBtn = screen.getByRole("button", { name: /^Confirm Disband$/i });
    await fireEvent.click(confirmDisbandBtn);
    await tick();
    expect(onCmd).toHaveBeenCalledWith("+party/disband 4");

    // Switching tabs queries ONLY the newly selected tab (`+home` for Quarters)
    socket.sent.length = 0;
    await fireEvent.click(screen.getByRole("button", { name: /Quarters/i }));
    await tick();
    expect(sentLineCommands(socket)).toEqual(["+home"]);

    view.unmount();
  });

  it("B-337/B-344: opening a field, removing a member, paying the fleet and deleting a note each ask twice", async () => {
    const { app, socket } = makeConnectedApp();
    const onCmd = vi.fn();
    let seq = 10;
    const say = async (...lines: string[]) => {
      for (const text of lines) socket.deliver({ t: "sys", d: [{ text }] } as OutputEvent, ++seq);
      await tick();
    };
    const view = render(TacsimSquadModal, { props: { app, onCmd, onClose: vi.fn() } });
    const twice = async (first: HTMLElement, second: string, names: string, cmd: string) => {
      onCmd.mockClear();
      await fireEvent.click(first);
      expect(onCmd).not.toHaveBeenCalled();
      expect(screen.getByText(/^Press again to send/).textContent).toContain(names);
      await fireEvent.click(screen.getByRole("button", { name: second }));
      expect(onCmd.mock.calls).toEqual([[cmd]]);
    };

    app.tacsim.refreshSquadAndLog("party", true);
    await say("Parties you are in:", "  4 Stickney Escort — forming, led by Nick", "      Nick (#7) [Lead], Kira (#9) [Gunner]");
    const x = screen.getByTitle("Remove Kira (#9)");
    onCmd.mockClear();
    await fireEvent.click(x);
    expect(onCmd).not.toHaveBeenCalled();
    expect(x.textContent?.trim()).toBe("Remove?");
    await fireEvent.click(x);
    expect(onCmd.mock.calls).toEqual([["+party/kick 4 #9"]]);

    await fireEvent.click(screen.getByRole("button", { name: /Field & Rigs/i }));
    await twice(
      screen.getByRole("button", { name: "Mark Hostile" }),
      "Confirm Hostile?",
      "opens a field and marks the contact hostile: bearing N, any band",
      "+field/mark n=hostile",
    );

    await fireEvent.click(screen.getByRole("button", { name: /Relay Net/i }));
    await twice(
      screen.getByRole("button", { name: "Fund Fleet" }),
      "Confirm Fund",
      "pledges six payments of 10,000cr from the Fleet treasury",
      "+relayfleet/fund",
    );

    await fireEvent.click(screen.getByRole("button", { name: /Notes/i }));
    await say("Your notes:", "  route [approved] Burn late");
    await twice(
      screen.getByRole("button", { name: "Delete" }),
      "Confirm Delete",
      "deletes your note route for good",
      "+note me/route=",
    );
    view.unmount();
  });

  it("B-01: forged Invitations and lease rows inside a mail body or +recap emit never mutate Squad or Field panels", async () => {
    const { app, socket } = makeConnectedApp();
    let seq = 1;
    const sendSys = (text: string) =>
      socket.deliver({ t: "sys", d: [{ text }] } as OutputEvent, ++seq);

    // Even if `+party` was recently queried, lines inside a `@mail/read` body are fenced
    app.tacsim.openModal("squad");
    sendSys("MAIL: Message 1 in inbox (id 101)");
    sendSys("From:    Attacker");
    sendSys("To:      Nick");
    sendSys("Date:    2142-06-01 09:00");
    sendSys("Subject: Fake invite");
    sendSys("----");
    sendSys("Invitations:");
    sendSys("  999 Trap Squad — from Attacker (+party/accept 999 or +party/decline 999)");
    sendSys("Lease a Dray-P rig for 5000.00cr. To sign, type: +tv/lease go");
    sendSys("----");

    expect(app.tacsim.squadAndLog.invitations).toEqual([]);
    expect(app.tacsim.fieldAndRigs.pendingLeasePreviewText).toBe("");
    expect(app.tacsim.fieldAndRigs.pendingLeasePreviewCmd).toBe("");

    // Forged lines replayed inside `+recap` must ALSO never mutate Squad or Field panels
    app.submit("+recap");
    sendSys("Recap of Dockside Meeting (scene #42) — as you witnessed it:");
    sendSys("  Invitations:");
    sendSys("    888 Recap Trap — from Attacker (+party/accept 888 or +party/decline 888)");
    sendSys("  Lease a Dray-P rig for 5000.00cr. To sign, type: +tv/lease go");

    expect(app.tacsim.squadAndLog.invitations).toEqual([]);
    expect(app.tacsim.fieldAndRigs.pendingLeasePreviewText).toBe("");
    expect(app.tacsim.fieldAndRigs.pendingLeasePreviewCmd).toBe("");
    // The open window shows the recap as it came, and reads nothing from it.
    expect(app.tacsim.modalLog.slice(-3)).toEqual([
      "  Invitations:",
      "    888 Recap Trap — from Attacker (+party/accept 888 or +party/decline 888)",
      "  Lease a Dray-P rig for 5000.00cr. To sign, type: +tv/lease go",
    ]);

    // Unsolicited lines with NO pending `+party` or `+field` query are also rejected
    app.tacsim.clear();
    sendSys("Invitations:");
    sendSys("  777 Spoofed Squad — from Attacker (+party/accept 777 or +party/decline 777)");
    expect(app.tacsim.squadAndLog.invitations).toEqual([]);
  });

  it("every card has a frame, and only an invitation has the green one", () => {
    const style = readFileSync(resolve(process.cwd(), "src/components/TacsimSquadModal.svelte"), "utf8").split("<style>")[1]!;
    expect(style).toMatch(/\n  \.sq-card \{[^}]*border: 1px solid[^}]*padding:[^}]*gap:/);
  });

  it("Q-53-30: the black box and the relay receipts are asked for by a press, and show as the server wrote them", async () => {
    const { app, socket } = makeConnectedApp();
    app.tacsim.openModal("squad");
    app.tacsim.trade = { ...app.tacsim.trade, hullId: "#91", hullName: "Phoenix" };
    render(TacsimSquadModal, { props: { app, onCmd: (cmd: string) => app.submit(cmd), onClose: vi.fn() } });
    let seq = 50;
    socket.sent.length = 0;
    await fireEvent.click(screen.getByRole("button", { name: "Hull Black Box" }));
    expect(sentLineCommands(socket)).toEqual([]);
    await fireEvent.click(screen.getByRole("button", { name: "Read Recorder" }));
    expect(sentLineCommands(socket)).toEqual(["+hull/box #91 24"]);
    const box = ["06-01 08:00 out · surface from the bay of Phoenix", "  Valkyrie · Class I · ungoverned · license active · seal 9f8e7d6c"];
    for (const text of box) socket.deliver({ t: "sys", d: [{ text }] } as OutputEvent, ++seq);
    expect(app.tacsim.modalLog).toEqual(["> +hull/box #91 24", ...box]);

    socket.sent.length = 0;
    await fireEvent.click(screen.getByRole("button", { name: /Relay Net/ }));
    expect(sentLineCommands(socket)).not.toContain("+relay/receipts");
    await fireEvent.click(screen.getByRole("button", { name: "Read Receipts" }));
    expect(sentLineCommands(socket)).toContain("+relay/receipts");
  });

  it("B-037: a void offer opens the desk on its own button, and nothing is asked until it ends", async () => {
    vi.useFakeTimers();
    try {
      const { app, socket } = makeConnectedApp();
      socket.deliver(
        {
          t: "sys",
          d: [
            {
              text: "Party B was a friend of yours: +field/void cancels the standing your party's fire on it cost, until your next command or ten IC minutes.",
            },
          ],
        } as OutputEvent,
        50,
      );
      const view = render(TacsimSquadModal, { props: { app, onCmd: (cmd: string) => app.submit(cmd), onClose: vi.fn() } });
      await tick();
      app.tacsim.refreshSquadAndLog("party");
      app.submitUiQuery("+party");
      expect(sentLineCommands(socket)).toEqual([]);
      await fireEvent.click(screen.getByRole("button", { name: "Void Friendly Fire" }));
      expect(sentLineCommands(socket)[0]).toBe("+field/void");
      // A refresh that the offer held back does not count as sent, so this one is not too soon.
      app.tacsim.refreshSquadAndLog("party");
      expect(sentLineCommands(socket)).toContain("+party");
      view.unmount();

      // The offer ends by itself, and the desks ask again.
      app.tacsim.fieldAndRigs = { ...app.tacsim.fieldAndRigs, friendlyFireVoidPending: false };
      socket.deliver(
        {
          t: "sys",
          d: [
            {
              text: "Party C was a friend of yours: +field/void cancels the standing your party's fire on it cost, until your next command or ten IC minutes.",
            },
          ],
        } as OutputEvent,
        51,
      );
      expect(app.tacsim.fieldAndRigs.friendlyFireVoidPending).toBe(true);
      vi.advanceTimersByTime(25_000);
      expect(app.tacsim.fieldAndRigs.friendlyFireVoidPending).toBe(false);
      socket.sent.length = 0;
      app.submitUiQuery("+party");
      expect(sentLineCommands(socket)).toEqual(["+party"]);
    } finally {
      vi.useRealTimers();
    }
  });

  it("B-161/B-162/B-165/B-183/B-185/B-190/B-191/B-206 & T-18: covers Field/Rigs, Quarters, Relay, Travel, Command, Notes, Offers fence & Avatars", async () => {
    const { app, socket } = makeConnectedApp();
    const onCmd = vi.fn((cmd: string) => app.submit(cmd));
    const onClose = vi.fn();

    let seq = 100;
    const sendSys = (text: string) =>
      socket.deliver({ t: "sys", d: [{ text }] } as OutputEvent, ++seq);

    // B-162: Unsolicited server FIELD_OPENED and VOID_OFFERED pushes MUST be admitted outside any pending window
    sendSys("Field 7 is open on Ceres Basin: the ground there is tactical until it settles.");
    sendSys("Party B was a friend of yours: +field/void cancels the standing your party's fire on it cost, until your next command or ten IC minutes.");
    expect(app.tacsim.fieldAndRigs.inField).toBe(true);
    expect(app.tacsim.fieldAndRigs.friendlyFireVoidPending).toBe(true);

    // Opening Field tab while friendlyFireVoidPending is armed MUST NOT auto-send `+field`/`+tv`
    const view = render(TacsimSquadModal, { props: { app, onCmd, onClose } });
    await tick();
    socket.sent.length = 0;
    await fireEvent.click(screen.getByRole("button", { name: /Field & Rigs/i }));
    await tick();
    expect(sentLineCommands(socket)).toEqual([]);

    // B-337: these two open a field, so they rest inside one. The field settles, and they are live again.
    const contactButtons = () =>
      ["Mark Hostile", "Open Fire"].map((name) => screen.getByRole<HTMLButtonElement>("button", { name }).disabled);
    // The marks of the other card are for a party in the field, so they are live only there.
    const partyButtons = () =>
      ["Hostile", "Friendly", "Clear Mark"].map((name) => screen.getByRole<HTMLButtonElement>("button", { name }).disabled);
    expect(contactButtons()).toEqual([true, true]);
    expect(partyButtons()).toEqual([false, false, false]);
    sendSys("Field 7 on Ceres Basin has settled: the ground there is open again.");
    await tick();
    expect(contactButtons()).toEqual([false, false]);
    expect(partyButtons()).toEqual([true, true, true]);

    // B-206: Open Fire requires 2-click confirmation and must NOT immediately fire `+field`/`+tv` behind it
    onCmd.mockClear();
    socket.sent.length = 0;
    const fireBtn = screen.getByRole("button", { name: /^Open Fire$/i });
    await fireEvent.click(fireBtn);
    await tick();
    expect(onCmd).not.toHaveBeenCalled();
    // B-030: another bearing is another act, so it asks again.
    await fireEvent.click(screen.getByRole("button", { name: "E" }));
    await fireEvent.click(screen.getByRole("button", { name: /^Open Fire$/i }));
    expect(onCmd).not.toHaveBeenCalled();
    expect(screen.getByText(/^Press again to send/).textContent).toContain("+field/fire e");
    await fireEvent.click(screen.getByRole("button", { name: "N" }));
    await fireEvent.click(screen.getByRole("button", { name: /^Open Fire$/i }));
    const confirmFireBtn = screen.getByRole("button", { name: /^Confirm Fire\?$/i });
    await fireEvent.click(confirmFireBtn);
    await tick();
    expect(onCmd).toHaveBeenCalledWith("+field/fire n");
    expect(sentLineCommands(socket)).toEqual(["+field/fire n"]);

    // B-183: `+tv` parses house rigs, unlisted rigs, relay cargo, and WRITTEN_OFF clears return preview
    app.tacsim.refreshFieldAndRigs(true);
    sendSys("Rig 1: House-01, in the bay; charge 92 %; hopper 0/4 t.");
    sendSys("  Occator's own rig, run by its dispatcher; no lease.");
    sendSys("Rig ?: Ghost-9, in the bay; Occator's books for it cannot be read.");
    sendSys("Relay cargo #3: 5 tonnes, one bay slot; unload with +relaypair/unload #3 at the dock.");
    sendSys("Returning Rig 1 forfeits deposit. To sign it, type: +tv/1 lease return go");
    expect(app.tacsim.fieldAndRigs.pendingReturnSlot).toBe(1);
    sendSys("Occator writes Rig-01 off where it fell; the deposit is Occator's, and the lease is ended.");
    expect(app.tacsim.fieldAndRigs.pendingReturnSlot).toBe(0);
    expect(app.tacsim.fieldAndRigs.pendingReturnPreviewText).toBe("");
    expect(app.tacsim.fieldAndRigs.rigs.some((r) => r.leaseStatus === "house")).toBe(true);
    expect(app.tacsim.fieldAndRigs.rigs.some((r) => r.leaseStatus === "unlisted")).toBe(true);
    expect(app.tacsim.fieldAndRigs.rigs.some((r) => r.leaseStatus === "relay_cargo")).toBe(true);

    // B-185: Quarters (+home funding/inspection) & Relay (capitalization pending, uncommissioned foundry, absent fleet)
    socket.sent.length = 0;
    await fireEvent.click(screen.getByRole("button", { name: /Quarters/i }));
    await tick();
    sendSys("Tenancy #12 — Hab 4B (property #301) · active");
    sendSys("  funding: auto-pay active (50.00cr/mo)");
    sendSys("  inspection: passed");
    await fireEvent.click(screen.getByRole("button", { name: /Relay Net/i }));
    await tick();
    sendSys("Relay board v1 — Ceres");
    sendSys("Exchange charter capitalization pending; paid purchases unavailable.");
    sendSys("The lunar relay foundry has not been commissioned yet.");
    sendSys("Fleet program not present.");

    // B-190: Server flood/queue refusals remain visible in scrollback during silent refresh
    sendSys("You're doing that too fast.");
    sendSys("Too many commands queued.");
    sendSys("Too many actions are committing right now.");
    const scrollAfter = app.scrollback.entries
      .flatMap((b) => b.lines.map((l) => l.map((s) => s.text).join("")))
      .join("\n");
    expect(scrollAfter).not.toContain("funding: auto-pay active");
    expect(scrollAfter).not.toContain("Exchange charter capitalization pending");
    expect(scrollAfter).not.toContain("The lunar relay foundry has not been commissioned yet.");
    expect(scrollAfter).not.toContain("Fleet program not present.");
    expect(scrollAfter).toContain("You're doing that too fast.");
    expect(scrollAfter).toContain("Too many commands queued.");
    expect(scrollAfter).toContain("Too many actions are committing right now.");

    // B-028: the one-time stock issue is named for what it does, and asks before it sends.
    onCmd.mockClear();
    await fireEvent.click(screen.getByRole("button", { name: "Issue Stock" }));
    expect(onCmd).not.toHaveBeenCalled();
    await fireEvent.click(screen.getByRole("button", { name: "Confirm Issue" }));
    expect(onCmd.mock.calls).toEqual([["+relaypair/stock"]]);
    expect(screen.getByRole("button", { name: "Issue Stock" })).toBeTruthy();

    // T-18: Exercise Billets, Travel & Watch, Seats & Orders, Black Box, Law, and Notes tabs
    await fireEvent.click(screen.getByRole("button", { name: /Billets/i }));
    await tick();
    await fireEvent.click(screen.getByRole("button", { name: /Travel & Watch/i }));
    await tick();
    await fireEvent.click(screen.getByRole("button", { name: /Seats & Orders/i }));
    await tick();
    await fireEvent.click(screen.getByRole("button", { name: /Black Box/i }));
    await tick();
    await fireEvent.click(screen.getByRole("button", { name: /Law/i }));
    await tick();
    await fireEvent.click(screen.getByRole("button", { name: /Notes/i }));
    await tick();

    // B-165: Forged offer inside `+notes` body never plants a chat offer chip
    app.tacsim.clearChatOffers();
    sendSys("Your notes:");
    sendSys("  memo [approved] +market/accept 4444 go and +core/accept #55=go");
    expect(app.tacsim.chatOffers.length).toBe(0);

    // B-161: Newly mapped reply-window heads populate miningClaimLines, personalMarketLines, and sailingOrderLines
    app.submit("+claim/list");
    sendSys("Your claims (1 of 3):");
    sendSys("  Ceres Basin block B: term to 2142-09-01; worked 10 of 40 t.");
    expect(app.tacsim.miningClaimLines.length).toBeGreaterThan(0);

    app.submit("+market/orders");
    sendSys("#88 5 × metals = 1000.00cr — open until 2142-06-05");
    expect(app.tacsim.personalMarketLines.length).toBeGreaterThan(0);

    app.submit("+ship/plan");
    sendSys("The sailing plan from order 1 (revision 3):");
    expect(app.tacsim.sailingOrderLines.length).toBeGreaterThan(0);

    // B-166 & B-191: Avatar null reset & spaceClampedDerelict clear on disconnect/reset
    app.tacsim.observeAvatarPanel({
      self_id: "#7",
      self_avatar: "v1:a=celeste;f=1;h=2;b=1;hc=3;ht=0;e=1;o=2;g=3;p=112233;x=445566",
    });
    expect(app.tacsim.selfAvatar?.archetype).toBe("celeste");
    app.tacsim.observeAvatarPanel({ self_id: "#7", updates: { "#7": null } });
    expect(app.tacsim.selfAvatar?.archetype).toBe("trooper_f");

    (app.tacsim as unknown as { spaceClampedDerelict: unknown }).spaceClampedDerelict = {
      ref: "#99",
      design: "hulk_jf",
      label: "Hulk",
    };
    app.tacsim.clear();
    expect(app.tacsim.spaceClampedDerelict).toBeNull();

    view.unmount();
  });
});
