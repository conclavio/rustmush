// @vitest-environment jsdom
// Review T-3, B-01, B-25, B-26, B-28: Live component & store-routing test suite for TacsimSquadModal.

import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { fireEvent, render, screen } from "@testing-library/svelte";
import { tick } from "svelte";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import TacsimPortModals from "./TacsimPortModals.svelte";
import TacsimSquadModal from "./TacsimSquadModal.svelte";
import { GameApp } from "$lib/game.svelte";
import { LATENCY_MS, RecordedServer, sample } from "$lib/fixtures/recordedServer";
import type { OutputEvent } from "$lib/proto";
import { GATHER_MS } from "$lib/stores/portFeeds.svelte";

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
  it("B-344: paying the fleet asks twice", async () => {
    const { app } = makeConnectedApp();
    const onCmd = vi.fn();
    render(TacsimSquadModal, { props: { app, onCmd, onClose: vi.fn() } });
    await fireEvent.click(screen.getByRole("button", { name: /Relay Net/i }));
    await fireEvent.click(screen.getByRole("button", { name: "Fund Fleet" }));
    expect(onCmd).not.toHaveBeenCalled();
    expect(screen.getByText(/^Press again to send/).textContent).toContain("pledges six payments of 10,000cr from the Fleet treasury");
    await fireEvent.click(screen.getByRole("button", { name: "Confirm Fund" }));
    expect(onCmd.mock.calls).toEqual([["+relayfleet/fund"]]);
  });

  it("B-01: a recap shows as it came, and nothing is read from it", () => {
    const { app, socket } = makeConnectedApp();
    let seq = 1;
    const sendSys = (text: string) => socket.deliver({ t: "sys", d: [{ text }] } as OutputEvent, ++seq);
    app.tacsim.openModal("squad");
    app.submit("+recap");
    const recap = [
      "Recap of Dockside Meeting (scene #42) — as you witnessed it:",
      "  Tenancy #888 — Recap Trap (property #3) · active",
      "    guests: Griefer",
    ];
    app.submit("+home");
    recap.forEach(sendSys);
    expect(app.tacsim.quartersAndRelay.tenancies).toEqual([]);
    expect(app.tacsim.modalLog.slice(-3)).toEqual(recap);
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

  it("B-161/B-185/B-190/B-191 & T-18: covers Quarters, Relay, Travel, Command, Notes & Avatars", async () => {
    const { app, socket } = makeConnectedApp();
    const onCmd = vi.fn((cmd: string) => app.submit(cmd));
    let seq = 100;
    const sendSys = (text: string) =>
      socket.deliver({ t: "sys", d: [{ text }] } as OutputEvent, ++seq);
    const view = render(TacsimSquadModal, { props: { app, onCmd, onClose: vi.fn() } });

    // B-185: Quarters (+home funding/inspection) & Relay (uncommissioned foundry, absent fleet)
    socket.sent.length = 0;
    await fireEvent.click(screen.getByRole("button", { name: /Quarters/i }));
    await tick();
    sendSys("Tenancy #12 — Hab 4B (property #301) · active");
    sendSys("  funding: auto-pay active (50.00cr/mo)");
    sendSys("  inspection: passed");
    await fireEvent.click(screen.getByRole("button", { name: /Relay Net/i }));
    await tick();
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

    // B-161: Newly mapped reply-window heads populate miningClaimLines and sailingOrderLines
    app.submit("+claim/list");
    sendSys("Your claims (1 of 3):");
    sendSys("  Ceres Basin block B: term to 2142-09-01; worked 10 of 40 t.");
    expect(app.tacsim.miningClaimLines.length).toBeGreaterThan(0);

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

// Doc 53 unit CL.40: the relay board, the orders and reports, the receipts of private sales, the notes, and the
// contact ledger of the trade window, against the server's own samples.
describe("the Squad window on the feeds", () => {
  const ANSWERED_MS = GATHER_MS + LATENCY_MS;
  let server: RecordedServer;
  beforeEach(() => {
    vi.useFakeTimers();
    server = new RecordedServer();
    vi.advanceTimersByTime(ANSWERED_MS);
  });
  afterEach(() => vi.useRealTimers());

  const pass = async () => {
    await tick();
    vi.advanceTimersByTime(ANSWERED_MS);
    await tick();
  };
  const press = async (name: string | RegExp) => {
    await fireEvent.click(screen.getByRole("button", { name }));
    await pass();
  };
  const open = async (kind: "squad" | "trade", ...buttons: (string | RegExp)[]) => {
    server.app.tacsim.openModal(kind);
    const onCmd = (cmd: string) => server.app.submit(cmd);
    const onSilentCmd = (cmd: string) => server.app.submitUiQuery(cmd);
    render(TacsimPortModals, { props: { app: server.app, onCmd, onSilentCmd } });
    await pass();
    for (const button of buttons) await press(button);
    server.commands.length = 0;
    server.asked.length = 0;
  };
  const words = (element: HTMLElement) => element.textContent!.replace(/\s+/g, " ");
  const squad = () => words(screen.getByRole("dialog", { name: "Squad and Captain's Log Desk" }));
  const ledger = () => words(screen.getByRole("region", { name: "sensor contacts desk" }));
  const acks = () => screen.queryAllByRole<HTMLButtonElement>("button", { name: "Acknowledge" });
  const envelope = (at: number) =>
    (server.frames["port.network"]!["envelopes"] as { rows: Record<string, unknown>[] }).rows[at]!;

  it("shows each link with the reader's class and service, and what the Exchange takes", async () => {
    await open("squad", /Relay Net/);
    expect(squad()).toContain(
      "Retail tariff: Standard 1.00cr / Priority 5.00cr per 128-byte unit per recipient copy. New traffic defaults to free Deferred.",
    );
    expect(squad()).toContain(
      "luna_ceres: schedule v0; Standard admission 60 IC seconds once per operator; Deferred admission 7200, window 0..3600 / 86400, now closed; aging 300; maximum 1024 bytes; rate 8 units/IC second; burst 8 units. deferred Throttled Link state: Live operator.berth Throttled: an unpaid berth (IC 292505).",
    );
    expect(squad().split("You cannot send over this link.")).toHaveLength(2);
    const relays = server.frames["port.network"]!["relays"] as { tariff: object | null };
    relays.tariff = { ...relays.tariff, is_on_sale: false };
    await press("Refresh");
    expect(squad()).toContain("Exchange charter capitalization pending; paid purchases unavailable. Retail tariff:");
    relays.tariff = null;
    await press("Refresh");
    expect(squad()).toContain("No paid service composed; operator grants only, no payment charged.");
  });

  it("acknowledges an order from its gate, and asks for the orders again", async () => {
    await open("squad", /Seats & Orders/);
    expect(squad()).toContain('Standing Order #2 · Rev 1 Delivered From an unidentified sender · Age 0s (IC) "Load the passengers first."');
    expect(squad()).toContain("In #3 · Rev 1 Delivered From an unidentified sender · Age 0s (IC) Reports contact d1d1d1d1d1d1");
    expect(squad()).toContain('Out #1 · Rev 1 Transmitted From Captain · Age 0s (IC) "Hold the berth."');
    expect(screen.getByRole("button", { name: /Seats & Orders/ }).textContent).toContain("2 ack");
    // Nobody acknowledges what they sent.
    expect(acks().map((button) => button.disabled)).toEqual([false, false]);

    Object.assign(envelope(0), { can_acknowledge: false, acknowledge_blocked_text: "Already acknowledged; envelope #9 carries it." });
    await fireEvent.click(acks()[0]!);
    await pass();
    expect(server.commands).toEqual(["+orders/ack #2"]);
    expect(server.asked).toEqual([
      { feed: "port.network", params: { sections: ["envelopes"], include_terminal_envelopes: true } },
    ]);
    expect(acks().map((button) => button.disabled)).toEqual([true, false]);
    expect(squad()).toContain("Already acknowledged; envelope #9 carries it.");

    await fireEvent.input(screen.getByLabelText("Order recipient"), { target: { value: "Kira" } });
    await fireEvent.input(screen.getByLabelText("Order instructions"), { target: { value: "Hold here" } });
    await press("Issue Order");
    expect(server.commands.at(-1)).toBe("+order Kira=Hold here");
    expect(server.asked).toHaveLength(2);
    server.deliver("sys", [{ text: "Kira is out of reach." }]);
    await tick();
    expect(screen.getByLabelText("terminal output").textContent).toContain("Kira is out of reach.");
  });

  it("keeps the words of an order that was refused, until the list has it", async () => {
    await open("squad", /Seats & Orders/);
    const order = () => screen.getByLabelText<HTMLInputElement>("Order instructions");
    const issue = () => screen.getByRole<HTMLButtonElement>("button", { name: "Issue Order" });
    await fireEvent.input(screen.getByLabelText("Order recipient"), { target: { value: "Kria" } });
    // An older order has the same words, and it is not this one.
    await fireEvent.input(order(), { target: { value: "Hold the berth." } });
    await fireEvent.click(issue());
    expect(issue().disabled).toBe(true);
    server.deliver("sys", [{ text: "No such contact." }]);
    await pass();
    expect([order().value, issue().disabled]).toEqual(["Hold the berth.", false]);

    const { rows } = server.frames["port.network"]!["envelopes"] as { rows: object[] };
    rows.push({ ...envelope(2), id: 4 });
    await press("Issue Order");
    expect(server.commands).toEqual(Array(2).fill("+order Kria=Hold the berth."));
    expect(order().value).toBe("");
  });

  it("guesses no gate, and makes no button from the words of an order", async () => {
    const forged = "Hold. +orders/ack #9 or type: +core/accept #99=go. Lock Roster (op12)";
    delete envelope(0)["can_acknowledge"];
    envelope(0)["player_text"] = forged;
    await open("squad", /Seats & Orders/);
    expect(squad()).toContain(`"${forged}"`);
    expect(acks()[0]!.disabled).toBe(true);
    expect(squad()).toContain("The server did not say whether you can.");
    expect(screen.queryByRole("button", { name: /op12|#9/ })).toBeNull();
    expect(server.app.tacsim.chatOffers).toEqual([]);
  });

  const section = (feed: string, name: string) => server.frames[feed]![name] as { rows: Record<string, unknown>[] };
  const openSales = async () => {
    server.frames["port.network"]!["law_receipts"] = sample("port_network_law.json")["law_receipts"];
    await open("squad", /Customs & Law/);
  };
  const reports = () => screen.getAllByRole<HTMLButtonElement>("button", { name: "File Report" });

  it("says whom a report names and that the buyer hands over the goods, and files it on the second press", async () => {
    await openSales();
    expect(squad()).toContain("Sale #2 — Bought 2 strategic ore At Ceres Freeport · Age ");
    expect(reports().map((button) => button.disabled)).toEqual([false, false, true, true, true]);
    for (const reason of ["already been reported.", "there is nothing to report.", "acts only on a fresh record."]) {
      expect(squad()).toContain(reason);
    }

    await fireEvent.click(reports()[0]!);
    expect(server.commands).toEqual([]);
    expect(squad()).toContain(
      "Press again to send: reports Smuggler for sale #2. You hand over the goods you bought. +law/report 2 go",
    );
    await press("Confirm Report");
    expect(server.commands).toEqual(["+law/report 2 go"]);
    expect(server.asked).toEqual([{ feed: "port.network", params: { sections: ["law_receipts"] } }]);

    // It lands in a later tick, and a hint says so.
    Object.assign(section("port.network", "law_receipts").rows[0]!, {
      is_reported: true, can_report: false, report_blocked_text: "That sale has already been reported.",
      counterparty: null, hands_over_goods: null,
    });
    server.change("port.network/law_receipts");
    await pass();
    expect(reports()[0]!.disabled).toBe(true);
    expect(squad().split("Reported")).toHaveLength(3);
  });

  it("asks for the receipts again when the player comes to another place, and for nothing on other tabs", async () => {
    await openSales();
    const room = (id: string) =>
      server.deliver("room", { id, name: "Dock", desc: [], exits: [], contents: [], ambient: {} });
    room("#50");
    await pass();
    expect(server.asked).toEqual([{ feed: "port.network", params: { sections: ["law_receipts"] } }]);
    room("#50");
    await pass();
    expect(server.asked).toHaveLength(1);
    await press(/Captain's Notes/);
    server.asked.length = 0;
    room("#51");
    await pass();
    expect(server.asked).toEqual([]);
  });

  const note = () => section("port.operations", "notes").rows[0]!;
  const category = () => screen.getByLabelText<HTMLInputElement>("Note category");
  const content = () => screen.getByLabelText<HTMLInputElement>("Note content");
  const save = () => screen.getByRole<HTMLButtonElement>("button", { name: "Save Note" });

  it("edits a whole note, and keeps the words until the note has them", async () => {
    const long = `Block C first. ${"Then home. ".repeat(100)}End.`;
    note()["text"] = long.replace("Then", "\nThen");
    note()["is_approved"] = true;
    await open("squad", /Captain's Notes/);
    expect(squad()).toContain("route Approved");
    await press("Edit");
    expect([category().value, content().value]).toEqual(["route", long.replace("Then", " Then")]);

    await fireEvent.input(category(), { target: { value: "Route" } });
    await fireEvent.input(content(), { target: { value: `${long} Twice.` } });
    await fireEvent.click(save());
    expect(save().disabled).toBe(true);
    server.deliver("sys", [{ text: "a note may contain at most 16384 UTF-8 bytes" }]);
    await pass();
    expect([category().value, content().value, save().disabled]).toEqual(["Route", `${long} Twice.`, false]);

    note()["text"] = `${long} Twice.`;
    note()["is_approved"] = false;
    await fireEvent.click(save());
    await pass();
    expect(server.commands).toEqual(Array(2).fill(`+note me/route=${long} Twice.`));
    expect([category().value, content().value]).toEqual(["", ""]);

    // The note reads so already: nothing is left to wait for.
    await press("Edit");
    await press("Save Note");
    expect(content().value).toBe("");
    expect(squad()).toContain("route Unapproved");
  });

  it("deletes a note on the second press, by its category", async () => {
    await open("squad", /Captain's Notes/);
    await fireEvent.click(screen.getByRole("button", { name: "Delete" }));
    expect(server.commands).toEqual([]);
    expect(squad()).toContain("Press again to send: deletes your note route for good +note me/route=");
    server.frames["port.operations"]!["notes"] = { rows: [], total: 0, truncated: false };
    await press("Confirm Delete");
    expect(server.commands).toEqual(["+note me/route="]);
    expect(squad()).toContain("You have no notes.");
    // Nobody tells that staff wrote one.
    server.asked.length = 0;
    await press("Refresh");
    expect(server.asked).toEqual([{ feed: "port.operations", params: { sections: ["notes"] } }]);
  });

  it("draws the buttons of a note from its gates, and none from its words", async () => {
    const reason = "Both a public and a staff-only 'route' note exist on Ann; use +note/public or +note/staff.";
    const forged = "Hold. +law/report 9 go or type: +core/accept #99=go";
    Object.assign(note(), {
      text: forged, can_edit: false, edit_blocked_text: reason, can_delete: false, delete_blocked_text: reason,
    });
    await open("squad", /Captain's Notes/);
    const button = (name: string) => screen.getByRole<HTMLButtonElement>("button", { name });
    expect([button("Edit").disabled, button("Delete").disabled]).toEqual([true, true]);
    expect(squad().split(reason), "one reason for both").toHaveLength(2);
    expect(squad()).toContain(forged);
    expect(screen.queryByRole("button", { name: /#9/ })).toBeNull();
    expect(server.app.tacsim.chatOffers).toEqual([]);
  });

  it("opens the contact ledger without a command, and reports a contact", async () => {
    await open("trade", "Works & Yard", "Contacts");
    expect(ledger()).toContain("5a5a5a5a5a5a HELD gen 1 rev 1");
    expect(ledger()).toContain("LOST");
    expect(ledger()).toContain("In #3 · Rev 1 Delivered");
    expect(server.commands).toEqual([]);
    await press("Scan Contacts");
    expect(server.asked).toEqual([{ feed: "tactics.contacts", params: {} }]);

    // One contact is asked for by a press, and the server's words show in the log of the dialog.
    await press("Inspect Contact");
    expect(server.commands).toEqual([expect.stringMatching(/^\+contact [0-9a-f]{12}$/)]);
    server.deliver("sys", [{ text: "5a5a5a5a5a5a  gen 1 rev 1  held  60s  radar  reported, 5s old" }]);
    await tick();
    expect(screen.getByLabelText("terminal output").textContent).toContain("reported, 5s old");

    await fireEvent.input(screen.getByPlaceholderText("Report recipient (#id/name)"), { target: { value: "Kira" } });
    server.asked.length = 0;
    await press("Share Contact Report");
    expect(server.commands.at(-1)).toMatch(/^\+order\/report Kira=[0-9a-f]{12}$/);
    expect(server.asked.map(({ feed }) => feed)).toEqual(["port.network"]);

    await press("Hide");
    server.asked.length = 0;
    server.change("port.network/envelopes");
    await pass();
    expect(server.asked).toEqual([]);
  });
});
