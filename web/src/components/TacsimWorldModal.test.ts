// @vitest-environment jsdom
// Review T-3, B-01, B-25, B-26, B-28: Live component & store-routing test suite for TacsimWorldModal.

import { fireEvent, render, screen } from "@testing-library/svelte";
import { tick } from "svelte";
import { describe, expect, it, vi } from "vitest";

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

    // Switch to Record & Tickets tab -> sends ONLY compliance queries (`+record`, `+enduser`, `+jobs`)
    socket.sent.length = 0;
    const complianceTab = screen.getByRole("button", { name: /Record & Tickets/i });
    await fireEvent.click(complianceTab);
    await tick();
    expect(sentLineCommands(socket)).toEqual(["+record", "+enduser", "+jobs"]);

    // Switching away and right back inside the throttle window must NOT resend `+record`/`+enduser`/`+jobs`
    socket.sent.length = 0;
    await fireEvent.click(screen.getByRole("button", { name: /Factions/i }));
    await fireEvent.click(complianceTab);
    await tick();
    expect(sentLineCommands(socket)).toEqual([]);

    // Feed real server `+record` lines through live WebSocket `sys` frames
    let seq = 20;
    const sendSys = (text: string) =>
      socket.deliver({ t: "sys", d: [{ text }] } as OutputEvent, ++seq);

    sendSys("Restrictions in force:");
    sendSys("  Martian Republic: its boards refuse your trade in restricted goods. It lifts on paying fine #44.");
    // B-25: Unrelated arrival notice remains in scrollback while silent compliance lines stay suppressed
    sendSys("You arrive at Ceres Freeport.");
    await tick();

    const scrollText = app.scrollback.entries
      .flatMap((b) => b.lines.map((l) => l.map((s) => s.text).join("")))
      .join("\n");
    expect(scrollText).not.toContain("Restrictions in force:");
    expect(scrollText).toContain("You arrive at Ceres Freeport.");

    // B-28: Pay Fine #44 requires 2 clicks (1st arms confirm, 2nd sends `+debts/pay #44`)
    onCmd.mockClear();
    const payBtn = screen.getByRole("button", { name: /^Pay Fine #44$/i });
    await fireEvent.click(payBtn);
    await tick();
    expect(onCmd).not.toHaveBeenCalled();

    const confirmPayBtn = screen.getByRole("button", { name: /^Confirm Pay #44$/i });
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
    app.tacsim.refreshComplianceAndTickets(true);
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
    app.tacsim.refreshSceneAndRecap(true);
    sendSys("Recap of Barroom Brawl (scene #7) — as you witnessed it:");
    sendSys("  Restrictions in force:");
    sendSys("    Fake Polity: refuses trade. It lifts on paying fine #888.");
    expect(app.tacsim.complianceAndTickets.restrictions).toEqual([]);
  });
});
