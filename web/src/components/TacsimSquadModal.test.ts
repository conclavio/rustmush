// @vitest-environment jsdom
// Review T-3, B-01, B-25, B-26, B-28: Live component & store-routing test suite for TacsimSquadModal.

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
    app.tacsim.refreshSceneAndRecap(true);
    sendSys("Recap of Dockside Meeting (scene #42) — as you witnessed it:");
    sendSys("  Invitations:");
    sendSys("    888 Recap Trap — from Attacker (+party/accept 888 or +party/decline 888)");
    sendSys("  Lease a Dray-P rig for 5000.00cr. To sign, type: +tv/lease go");

    expect(app.tacsim.squadAndLog.invitations).toEqual([]);
    expect(app.tacsim.fieldAndRigs.pendingLeasePreviewText).toBe("");
    expect(app.tacsim.fieldAndRigs.pendingLeasePreviewCmd).toBe("");
    expect(app.tacsim.sceneAndNpcIntel.recapLines.length).toBeGreaterThan(0);

    // Unsolicited lines with NO pending `+party` or `+field` query are also rejected
    app.tacsim.clear();
    sendSys("Invitations:");
    sendSys("  777 Spoofed Squad — from Attacker (+party/accept 777 or +party/decline 777)");
    expect(app.tacsim.squadAndLog.invitations).toEqual([]);
  });
});
