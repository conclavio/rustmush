// CL.0 (B-001, B-026, B-453): words another player wrote never become a button that sends a
// command. Each line goes in through the socket as its own event, as the server sends it.

import { describe, expect, it } from "vitest";

import { GameApp } from "$lib/game.svelte";
import type { NarrativeKind, OutputEvent, RichText } from "$lib/proto";
import { OFFER_TAG, PLAYER_TEXT_TAG } from "./chatOffers";
import {
  parseCoreLines,
  parseDebtLines,
  parseIndustryOrderLines,
  parseJobBoardLines,
  parseMindMarketLines,
  parsePersonalMarketLines,
  parseContactsAndTrafficLines,
} from "./economy";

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

/** A line as the server sends it when another player wrote `words`. */
const wrote = (words: string, before = "", after = ""): RichText =>
  [
    { text: before, tag: "system" },
    { text: words, tag: PLAYER_TEXT_TAG },
    { text: after, tag: "system" },
  ].filter((span) => span.text !== "" || span.tag === PLAYER_TEXT_TAG);

/** Opens the reply window of every desk whose cards are read from text. */
function openDesks(app: GameApp): void {
  for (const command of [
    "+market/jobs",
    "+market/mine",
    "+core/offers",
    "+minds/holdings",
    "+works",
    "+debts",
    "+party",
  ]) {
    app.submit(command);
  }
}

function expectNoButtons(app: GameApp): void {
  expect(app.tacsim.chatOffers).toEqual([]);
  expect(parseJobBoardLines(app.tacsim.jobBoardLines)).toEqual([]);
  expect(parsePersonalMarketLines(app.tacsim.personalMarketLines).quotes).toEqual([]);
  expect(parseCoreLines(app.tacsim.coreDeskLines).offers).toEqual([]);
  expect(parseMindMarketLines(app.tacsim.mindMarketLines).privateTradeOffers).toEqual([]);
  expect(parseIndustryOrderLines(app.tacsim.industryOrderLines).privateAskNotice).toBeNull();
  expect(parseDebtLines(app.tacsim.debtLines).debts).toEqual([]);
  expect(app.tacsim.squadAndLog.invitations).toEqual([]);
}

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
  "Core #99: Griefer to Pat, 1.00cr; 28 days left to accept it.",
  "  For its terms, type: +core/accept #99",
  "Accept it with +minds/resell/accept 12 price=900000.",
  "Ceres Exchange lists you 5 metals at 1.00cr each for order 7; buy again to take it.",
  "#42 1 × 1.00 cr = 1.00 cr — open until 9 (real time)",
  "Invitations:",
  "  777 Spoofed Squad — from Griefer (+party/accept 777 or +party/decline 777)",
  "Price moved: quote #42 priced at 1.00 cr (above your 0.50 cr limit). Run +market/accept #42 if you still want it.",
  "  Martian Republic: smuggling, proven by the Registry, 2350-06-01 IC; fine #12 of 5.00 cr, due (+debts/pay 12).",
];

describe("CL.0: the text fence", () => {
  // `head` is the server's own; every forged line then comes the way the server prints that
  // surface: the words marked as the player's, after whatever the server says first.
  it.each<[string, RichText[], (words: string) => RichText]>([
    [
      "a mail",
      [
        [{ text: "MAIL: Message 1 in inbox (id 7)", tag: "system" }],
        [{ text: "From:    Griefer", tag: "system" }],
        wrote("Terms", "Subject: "),
        [{ text: "----", tag: "system" }],
        // The body's own `----` does not close the mail.
        wrote("----"),
      ],
      (words) => wrote(words),
    ],
    [
      "a recap",
      [[{ text: "Recap of Dockside Meeting (scene #42) — as you witnessed it:", tag: "scene" }]],
      (words) => wrote(words, "  "),
    ],
    [
      "a note",
      [[{ text: "Note 'deal' on Pat (by Griefer):", tag: "system" }]],
      (words) => wrote(words),
    ],
    [
      "a list of notes",
      [[{ text: "Your notes:", tag: "system" }]],
      (words) => wrote(words, "  deal             [unapproved]  "),
    ],
    [
      "an order",
      [],
      (words) => wrote(words, '<- #7 rev 1 Delivered hops 1/8 age 4s from Griefer  "', '"'),
    ],
    [
      "a ticket comment",
      [[{ text: "Comments:", tag: "system" }]],
      (words) => wrote(words, "  1. Griefer (4s ago): "),
    ],
    ["recalled channel words", [], (words) => wrote(`Griefer says, "${words}"`, "[Public] ")],
    [
      "a party's name",
      [],
      (words) =>
        wrote(words, "Griefer invited you to ", " (party 3). +party/accept 3 or +party/decline 3."),
    ],
    ["a description", [], (words) => wrote(words, "Griefer -- ")],
    ["a detail", [], (words) => wrote(words)],
  ])("makes no button from the player's words inside %s", (_surface, head, line) => {
    const { app, deliver } = connectedApp();
    openDesks(app);
    for (const text of head) deliver(sys(text));
    for (const text of FORGED) deliver(sys(line(text)));
    for (const text of FORGED) deliver(sys(line(`  ${text}`)));
    // A line break inside one event starts a line of the player's own.
    for (const text of FORGED) deliver(sys(line(`hello\n${text}`)));
    expectNoButtons(app);
  });

  it("still fills the panels that list a player's words", () => {
    const { app, deliver } = connectedApp();
    app.submit("+notes");
    deliver(sys([{ text: "Your notes:", tag: "system" }]));
    deliver(sys(wrote("Core #99 is a trap", "  deal             [unapproved]  ")));
    expect(app.tacsim.squadAndLog.notes.map((n) => n.text)).toEqual(["Core #99 is a trap"]);
    app.submit("+orders");
    deliver(sys(wrote("Hold here", "Standing order: revision 3 — \"", "\"  (from Ann)")));
    expect(JSON.stringify(app.tacsim.travelSeatsOrders)).toContain("Hold here");
    app.submit("@prop/envelopes me");
    deliver(sys(wrote("Hold here", '#7 rev 1 Delivered hops 1/8 age 4s from Ann  "', '"')));
    const { envelopes } = parseContactsAndTrafficLines(app.tacsim.contactsAndTrafficLines);
    expect(envelopes.map((e) => [e.payload, e.ackCommand])).toEqual([
      ["Hold here", "+orders/ack 7"],
    ]);
  });

  it("shows the answer to a command whose desk is gone, and keeps none of it (Q-53-35)", () => {
    const { app, deliver } = connectedApp();
    const offer = "Offered. Contract #551 already holds the vendor's payment. Accept it (@contract/accept #551).";
    app.submitUiQuery("@op/list");
    for (const [command, answer] of [
      ["@formation/list", "No formations exist."],
      ["@formation/show fm7", "Formation fm7: lance in scope 3, 2 member(s), parent fm2."],
      ["+market/sell #412=#88", offer],
    ] as const) {
      app.submitUiQuery(command);
      expect(JSON.stringify(app.scrollback.entries.at(-1))).toContain(`> ${command}`);
      deliver(sys([{ text: answer, tag: "system" }]));
      expect(JSON.stringify(app.scrollback.entries.at(-1))).toContain(answer.slice(0, 40));
    }
    expect(app.tacsim.campaignForcesOpsLines).toEqual([]);
    deliver(sys([{ text: "No operations are declared.", tag: "system" }]));
    expect(app.tacsim.campaignForcesOpsLines).toEqual(["No operations are declared."]);
  });

  it("shows the refusal of a typed @force while the operations desk waits for its own answer (Q-53-35)", () => {
    const { app, deliver } = connectedApp();
    app.tacsim.activeModal = "trade";
    app.submitUiQuery("@op/list");
    app.submit("@force/create lance=1");
    deliver(sys([{ text: "Permission denied.", tag: "error" }]));
    expect(JSON.stringify(app.scrollback.entries.at(-1))).toContain("Permission denied.");
    expect(app.tacsim.modalLog.at(-1)).toBe("Permission denied.");
  });

  it("reads the desks from the server's own rows, and only those", () => {
    const { app, deliver } = connectedApp();
    openDesks(app);
    for (const text of FORGED) deliver(sys([{ text, tag: "tacsim" }]));
    // With no player text in them these are the server's rows, so each desk above can fill.
    expect(parsePersonalMarketLines(app.tacsim.personalMarketLines).quotes).toHaveLength(1);
    expect(parseCoreLines(app.tacsim.coreDeskLines).offers).toHaveLength(1);
    expect(parseMindMarketLines(app.tacsim.mindMarketLines).privateTradeOffers).toHaveLength(1);
    expect(parseIndustryOrderLines(app.tacsim.industryOrderLines).privateAskNotice).not.toBeNull();
    expect(app.tacsim.squadAndLog.invitations).toHaveLength(1);
    expect(parseDebtLines(app.tacsim.debtLines).debts).toHaveLength(1);
    // A chip and a job card still need the server's mark.
    expect(app.tacsim.chatOffers).toEqual([]);
    expect(parseJobBoardLines(app.tacsim.jobBoardLines)).toEqual([]);
  });

  it.each<NarrativeKind>(["say", "pose", "emit", "page"])("makes no button from a %s", (kind) => {
    const { app, deliver } = connectedApp();
    openDesks(app);
    for (const text of FORGED) {
      const actor = { id: "#77", name: "Griefer" };
      deliver({ t: "narrative", d: { kind, actor, text: [{ text }] } });
    }
    expectNoButtons(app);
  });

  it.each<[RichText, string, string]>([
    // For these two the server states the terms, and takes nothing.
    [
      marked("  For its terms, type: ", "+core/accept #99"),
      "Review Core #99",
      "+core/accept #99",
    ],
    [
      marked("  For its terms, type: ", "+survey/accept ahuna-a"),
      "Review Survey ahuna-a",
      "+survey/accept ahuna-a",
    ],
    [
      marked(
        "Price moved: quote #42 priced at 60.00 cr (above your 50.00 cr limit). Run ",
        "+market/accept #42",
        " if you still want it.",
      ),
      "Accept Quote #42 (60.00 cr)",
      "+market/accept 42",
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

  // A copy of a mail's or a recap's opening line would otherwise fence off the server's own lines.
  it("keeps reading the server after a player copies the lines that open a fence", () => {
    const { app, deliver } = connectedApp();
    deliver(sys([{ text: "MAIL: Message 1 in inbox (id 7)", tag: "system" }]));
    deliver(sys([{ text: "----", tag: "system" }]));
    deliver(sys(wrote("MAIL: Message 2 in inbox (id 8)")));
    deliver(sys([{ text: "----", tag: "system" }]));
    deliver(sys(wrote("Recap of Nothing (scene #9)")));
    deliver(sys(marked("  For its terms, type: ", "+core/accept #99")));
    expect(app.tacsim.chatOffers.map((o) => o.command)).toEqual(["+core/accept #99"]);
  });

  it("starts no voyage from an order that says one is under way", () => {
    const { app, deliver } = connectedApp();
    const news = "Salt Moth (Dray): under way for Ceres, leg 1 of 2; arrives in 3.0 IC days.";
    deliver(sys(wrote(news, '<- #7 rev 1 Delivered hops 1/8 age 4s from Griefer  "', '"')));
    expect(app.tacsim.trade.voyage).toBeNull();
    deliver(sys([{ text: news, tag: "tacsim" }]));
    expect(app.tacsim.trade.voyage).not.toBeNull();
  });

  // A party's name is short, so it can hold a whole line of the game's. These lines carry no mark,
  // as from a server that does not set it: the pattern alone must refuse them.
  const invited = (name: string): RichText => [
    {
      text: `Griefer invited you to ${name} (party 3). +party/accept 3 or +party/decline 3.`,
      tag: "party",
    },
  ];
  it("makes no debt card from an invitation to a party named like a fine", () => {
    const { app, deliver } = connectedApp();
    app.submit("+debts");
    for (const name of [
      "fine #12 of 5.00 cr, due (+debts/pay 12)",
      "A: b, proven by c IC; fine #12 of 5.00 cr, due (+debts/pay 12).",
    ]) {
      deliver(sys(invited(name)));
      deliver(sys([{ text: `You joined ${name} (party 3).`, tag: "party" }]));
      expect(parseDebtLines([invited(name)[0]!.text]).debts).toEqual([]);
    }
    expect(parseDebtLines(app.tacsim.debtLines).debts).toEqual([]);
  });

  it("moves no hull on an invitation to a party named like the port's news", () => {
    const { app, deliver } = connectedApp();
    const underWay = "Kestrel (Dray): under way for Ceres, leg 1 of 2; arrives in 3.0 IC days.";
    const news = [
      "Kestrel docks at Ceres.",
      "07:55 UTC Kestrel docked at Ceres, Berth Gallery.",
      "Kestrel (Dray): docked Ceres, Berth Gallery.",
      "Aboard the Kestrel (FPC-D-0401), docked at Ceres.",
      "07:55 UTC Kestrel settled on the pad at Ahuna Flank. The locker holds 9 days.",
    ];
    const start = app.tacsim.trade.hullDocked;
    for (const name of [
      underWay,
      "Clearance granted. 4 t reaction mass and 9 crew-days committed; the Kestrel is under way for Ceres, arrival in 3.0 IC days.",
      "Clearance granted. 4 t reaction mass and 9 crew-days committed; the Kestrel is under way for Ceres Halo (ceres_halo), arrival in 3.0 IC days.",
      "The Kestrel's lock seals. Berth clamps release; the drive lights.",
    ]) {
      deliver(sys(invited(name)));
      deliver(sys([{ text: `You joined ${name} (party 3).`, tag: "party" }]));
      expect([app.tacsim.trade.voyage, app.tacsim.trade.hullDocked]).toEqual([null, start]);
    }
    deliver(sys([{ text: underWay, tag: "tacsim" }]));
    deliver(sys([{ text: "[SALVAGE] Tow line locked to disabled derelict #42 (120 t).", tag: "tacsim" }]));
    const at = [app.tacsim.trade.voyage, app.tacsim.trade.hullDocked];
    expect(at[0]).not.toBeNull();
    for (const name of [...news, "K. Tow line and collar clamp released from derelict #42."]) {
      deliver(sys(invited(name)));
      deliver(sys([{ text: `You joined ${name} (party 3).`, tag: "party" }]));
    }
    expect([app.tacsim.trade.voyage, app.tacsim.trade.hullDocked]).toEqual(at);
    expect(app.tacsim.spaceTowTarget).toBe("#42");
    for (const line of news) {
      deliver(sys([{ text: line, tag: "tacsim" }]));
      expect(app.tacsim.trade.voyage, line).toBeNull();
      deliver(sys([{ text: underWay, tag: "tacsim" }]));
      expect(app.tacsim.trade.voyage).not.toBeNull();
    }
  });

  it("moves no hull for another ship's news, or for an order that waits for this ship to dock", () => {
    const { app, deliver } = connectedApp();
    deliver(sys([{ text: "Kestrel (Dray): under way for Ceres, leg 1 of 2; arrives in 3.0 IC days.", tag: "tacsim" }]));
    // B-455: `+ship/orders` prints this when the next leg is a sale at the destination.
    deliver(sys([{ text: "Next due: order 2 when the Kestrel docks at Stickney.", tag: "tacsim" }]));
    expect(app.tacsim.trade.voyage).not.toBeNull();
    app.tacsim.trade = { ...app.tacsim.trade, hullName: "Kestrel" };
    app.tacsim.spaceDecoupled = true;
    app.tacsim.spaceClampedDerelict = "#42";
    const voyage = app.tacsim.trade.voyage;
    expect(voyage).not.toBeNull();
    for (const text of [
      "Lark docks at Ceres.",
      "07:55 UTC Lark docked at Ceres, Berth Gallery.",
      "Lark (Dray): docked Ceres, Berth Gallery.",
      "Aboard the Lark (FPC-D-0402), docked at Ceres.",
      "Lark (Dray): under way for Stickney, leg 1 of 1; arrives in 9.0 IC days.",
      "Clearance granted. 4 t reaction mass and 9 crew-days committed; the Lark is under way for Stickney, arrival in 9.0 IC days.",
      "The Lark's lock seals. Berth clamps release; the drive lights.",
    ]) {
      deliver(sys([{ text, tag: "tacsim" }]));
      expect(app.tacsim.trade.voyage, text).toEqual(voyage);
      expect([app.tacsim.trade.hullDocked, app.tacsim.spaceDecoupled, app.tacsim.spaceClampedDerelict], text).toEqual([
        false,
        true,
        "#42",
      ]);
    }
    deliver(sys([{ text: "Kestrel docks at Ceres.", tag: "tacsim" }]));
    expect([app.tacsim.trade.voyage, app.tacsim.trade.hullDocked, app.tacsim.spaceDecoupled]).toEqual([null, true, false]);
  });

  it("starts the voyage to an orbital cluster, which the server names with its id", () => {
    for (const line of [
      "Clearance granted. 4 t reaction mass and 9 crew-days committed; the Kestrel is under way for Ceres Halo (ceres_halo), arrival in 3.0 IC days.",
      "Kestrel (Dray): under way for Ceres Halo (ceres_halo), leg 1 of 1; arrives in 3.0 IC days.",
    ]) {
      const { app, deliver } = connectedApp();
      deliver(sys([{ text: line, tag: "tacsim" }]));
      expect(app.tacsim.trade.voyage?.destination, line).toBe("Ceres Halo (ceres_halo)");
      expect(app.tacsim.trade.hullDocked).toBe(false);
    }
  });

  // B-002: a list is not an offer. Its commands stay on its cards.
  it("keeps a signed offer in the chip bar through +market/jobs and a list of surveys", () => {
    const { app, deliver } = connectedApp();
    const passage = "+passage/accept #801=30000.1796226491.6d7bbfd72b731839da1fbc99";
    deliver(sys(marked("Accept: ", passage)));
    app.submit("+market/jobs");
    for (const id of ["a", "b", "c", "d"]) {
      deliver(sys([{ text: `Survey ${id}: core the Ahuna flank. Pays 900.00cr.`, tag: "market" }]));
      deliver(
        sys(marked("  5 IC days from acceptance; posted by Occator. Take it: ", `+survey/accept ${id}`)),
      );
    }
    expect(parseJobBoardLines(app.tacsim.jobBoardLines)).toHaveLength(4);
    expect(app.tacsim.chatOffers.map((o) => o.command)).toEqual([passage]);
    // Four single surveys fill the rest of the bar and leave the signed offer in it.
    for (const id of ["a", "b", "c", "d"]) {
      deliver(sys(marked("  For its terms, type: ", `+survey/accept ${id}`)));
    }
    expect(app.tacsim.chatOffers.map((o) => o.command)).toEqual([
      passage,
      "+survey/accept c",
      "+survey/accept d",
    ]);
    // With every chip signed there is no room for one.
    deliver(sys(marked("", `+quest/accept #801=${TOKEN}`)));
    deliver(sys(marked("", `+quest/decline #801=${TOKEN}`)));
    deliver(sys(marked("Accept: ", passage)));
    const signed = app.tacsim.chatOffers.filter((o) => o.hasSignedToken).length;
    deliver(sys(marked("  For its terms, type: ", "+core/accept #99")));
    expect(app.tacsim.chatOffers.filter((o) => o.hasSignedToken)).toHaveLength(signed);
  });

  // The chip's command prints the terms. If they gave the chip back, a click would go in a circle.
  it.each<[string, string, string]>([
    ["+core/accept #99", "#99", "To buy it, type: +core/accept #99=go"],
    ["+survey/accept ahuna-a", "ahuna-a", "To accept it, type: +survey/accept ahuna-a go"],
  ])("does not give the review chip back after %s", (command, id, terms) => {
    const { app, deliver } = connectedApp();
    deliver(sys(marked("  For its terms, type: ", command)));
    const [chip] = app.tacsim.chatOffers;
    expect(chip).toMatchObject({ targetNpcId: id, command });
    app.submit(command);
    expect(app.tacsim.chatOffers).toEqual([]);
    deliver(sys([{ text: terms, tag: "tacsim" }]));
    // Not even if the server marked it: a chip never commits in one click.
    const at = terms.indexOf("+");
    deliver(sys(marked(terms.slice(0, at), terms.slice(at))));
    expect(app.tacsim.chatOffers).toEqual([]);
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
