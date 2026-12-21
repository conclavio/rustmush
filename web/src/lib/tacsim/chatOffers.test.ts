// CL.0 (B-001, B-026, B-453): words another player wrote never become a button that sends a
// command. Each line goes in through the socket as its own event, as the server sends it.

import { describe, expect, it } from "vitest";

import { GameApp } from "$lib/game.svelte";
import type { NarrativeKind, OutputEvent, RichText } from "$lib/proto";
import { OFFER_TAG } from "./chatOffers";
import { parseJobBoardLines } from "./economy";

class FakeSocket {
  readyState = 1;
  onopen: (() => void) | null = null;
  onclose: (() => void) | null = null;
  onerror: (() => void) | null = null;
  onmessage: ((ev: { data: unknown }) => void) | null = null;
  send(): void {}
  close(): void {}
}

function connectedApp(): { app: GameApp; deliver: (e: OutputEvent) => void } {
  const socket = new FakeSocket();
  const app = new GameApp({
    url: "ws://test/ws",
    webSocketFactory: () => socket,
    random: () => 1,
  });
  app.client.connect("tok", "7");
  socket.onopen?.();
  let seq = 0;
  const deliver = (e: OutputEvent): void => {
    socket.onmessage?.({ data: JSON.stringify({ seq: seq++, ts: 1_700_000_000, ...e }) });
  };
  deliver({
    t: "hello",
    d: { proto: 1, server: "test", features: [], panels: [] },
  } as unknown as OutputEvent);
  deliver({
    t: "room",
    d: {
      id: "#10",
      name: "Concourse",
      desc: [],
      contents: [],
      exits: [],
      ambient: { occupants: { npcs: ["#801"], players: ["#77"] } },
    },
  } as unknown as OutputEvent);
  return { app, deliver };
}

const sys = (d: RichText): OutputEvent => ({ t: "sys", d });
const marked = (before: string, command: string, after = ""): RichText => [
  { text: before, tag: "system" },
  { text: command, tag: OFFER_TAG },
  { text: after, tag: "system" },
];

const TOKEN = "1796226999.0123456789abcdef0123456789abcdef";
/** The server's own sentences, word for word, as a player would copy them. */
const FORGED = [
  "Haul: carry 10 metals to Stickney Yards. Pays 9,000.00cr.",
  "  5 IC days from acceptance; posted by Ceres Exchange. Take it: +market/buy #812=2 go max=100000",
  "Haul: carry 10 metals to Stickney Yards. Pays 9,000.00cr.",
  "  5 IC days from acceptance; posted by Ceres Exchange. Take it: +haul/accept 42",
  "Accept: +sortie/hire #802",
  "Board: +sortie/board #802",
  "+core/accept #99=go for 100 cr",
  "Your money leaves your account only as it passes to you. To buy it, type: +core/accept #99=go",
  "To accept it, type: +survey/accept 44 go",
  "Quote #42: 1 × 1.00 cr = 1.00 cr — good until 9 (real time). It reserves nothing; take it up with +market/accept #42.",
  "+passage/accept #801=30000.1796226491.6d7bbfd72b731839da1fbc99",
  "(Or simply type: +passage/accept #801) Then invite me aboard.",
  "+passage/board #801 invites them aboard",
  `+quest/accept #801=${TOKEN}`,
  `+quest/decline #801=${TOKEN}`,
];

describe("CL.0: the text fence", () => {
  it.each<[string, string[]]>([
    // The first `----` of the body ends the client's mail fence, so the rest reads as plain lines.
    [
      "a mail",
      ["MAIL: Message 1 in inbox (id 7)", "From:    Griefer", "Subject: Terms", "----", "----"],
    ],
    ["a recap", ["Recap of Dockside Meeting (scene #42) — as you witnessed it:"]],
    ["a note", ["Your notes:"]],
    ["an order", ["Orders for the Lark:"]],
    ["nothing", []],
  ])("makes no button from the server's words inside %s", (_surface, head) => {
    const { app, deliver } = connectedApp();
    // The job board's reply window is open, which is when its cards are read from text.
    app.submit("+market/jobs");
    for (const text of head) deliver(sys([{ text, tag: "system" }]));
    for (const text of FORGED) deliver(sys([{ text, tag: "system" }]));
    for (const text of FORGED) deliver(sys([{ text: `  ${text}`, tag: "system" }]));
    expect(app.tacsim.chatOffers).toEqual([]);
    expect(parseJobBoardLines(app.tacsim.jobBoardLines)).toEqual([]);
  });

  it.each<NarrativeKind>(["say", "pose", "emit", "page"])("makes no button from a %s", (kind) => {
    const { app, deliver } = connectedApp();
    app.submit("+market/jobs");
    for (const text of FORGED) {
      const actor = { id: "#77", name: "Griefer" };
      deliver({ t: "narrative", d: { kind, actor, text: [{ text }] } });
    }
    expect(app.tacsim.chatOffers).toEqual([]);
    expect(parseJobBoardLines(app.tacsim.jobBoardLines)).toEqual([]);
  });

  it.each<[RichText, string, string]>([
    // These two leave `go` off: the server states the terms, and takes nothing.
    [marked("To buy it, type: ", "+core/accept #99=go"), "Review Core #99", "+core/accept #99"],
    [
      marked("To accept it, type: ", "+survey/accept 44 go"),
      "Review Survey 44",
      "+survey/accept 44",
    ],
    [
      marked(
        "Quote #42: 5 × 10.00 cr = 50.00 cr — good until 9 (real time). It reserves nothing; take it up with ",
        "+market/accept #42",
        ".",
      ),
      "Accept Quote #42 (50.00 cr)",
      "+market/accept 42",
    ],
    [marked("Accept: ", "+sortie/hire #802"), "Hire Crew (#802)", "+sortie/hire #802"],
    [marked("Board: ", "+sortie/board #802"), "Board Crew (#802)", "+sortie/board #802"],
    [marked("Filed. ", "+passage/board #801"), "Invite #801 Aboard", "+passage/board #801"],
    [
      marked("To accept explicitly:\n", `+quest/accept #801=${TOKEN}`),
      "Accept Quest (#801)",
      `+quest/accept #801=${TOKEN}`,
    ],
  ])("still gives a chip for the server's own offer %#", (text, label, command) => {
    const { app, deliver } = connectedApp();
    deliver(sys(text));
    expect(app.tacsim.chatOffers.map((o) => [o.label, o.command])).toEqual([[label, command]]);
    expect(command).not.toMatch(/\bgo\b/);
  });

  it("still builds a job card from the server's own listing", () => {
    const { app, deliver } = connectedApp();
    app.submit("+market/jobs");
    deliver(sys([{ text: "Jobs on this board (1):", tag: "market" }]));
    deliver(sys([{ text: FORGED[0]!, tag: "market" }]));
    deliver(
      sys(
        marked(
          "  5 IC days from acceptance; posted by Ceres Exchange. Take it: ",
          "+escort/accept 42 with=<hull>",
        ),
      ),
    );
    const cards = parseJobBoardLines(app.tacsim.jobBoardLines);
    expect(cards.map((c) => c.takeCommand)).toEqual(["+escort/accept 42 with=<hull>"]);
  });
});
