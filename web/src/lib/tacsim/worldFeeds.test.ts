// The words that the World and the Squad window make of the feeds (doc 53 unit CL.40), read from the
// server's own samples. The windows themselves are tested in `TacsimWorldModal.test.ts` and
// `TacsimSquadModal.test.ts`.
import { describe, expect, it } from "vitest";

import { sample } from "../fixtures/recordedServer";
import {
  contactCards,
  cutLine,
  dossier,
  emptyLine,
  envelopeCards,
  factionCards,
  fineCards,
  finesNote,
  holdingLines,
  intelCards,
  noteCards,
  canLeaveScene,
  regionCards,
  relayCards,
  saleCards,
  sceneCard,
  sceneIsOver,
  speaksForLine,
  stanceLines,
  tariffLine,
  ticketCards,
  ticketThread,
} from "./worldFeeds";

type Row = Record<string, unknown>;

const network = sample("port_network.json");
const first = (list: unknown): Row => (list as { rows: Row[] }).rows[0]!;
/** A list whose one row is the sample's first, with other values. A value of `undefined` takes the field away. */
const one = (list: unknown, values: Row = {}): object => ({ rows: [{ ...first(list), ...values }] });

describe("factions", () => {
  const named = sample("port_network_faction.json")["factions"];

  it("gives a member their title, and staff the mark of a hidden one", () => {
    const cards = factionCards(network["factions"], network["my_memberships"]);
    expect(cards).toHaveLength(15);
    expect(cards[0]).toMatchObject({ name: "Dock Guild", title: "Agent", isHidden: false });
    expect(cards[0]!.standing).toEqual({ band: "neutral", tone: "neutral", score: 6, percent: 53 });
    expect(cards[1]).toMatchObject({ name: "Belt Carriers' Cooperative", title: "" });
    // The titles come in a section of their own, and may not be there yet.
    expect(factionCards(network["factions"], null)[0]!.title).toBe("Member");
    expect(factionCards(one(named, { is_member: undefined }), null)[0]!.title).toBe("Member: unknown");
    expect(factionCards(one(named, { is_hidden: true, standing: null }), null)[0]).toMatchObject({
      isHidden: true,
      standing: null,
    });
  });

  it("colors every band that the server knows", () => {
    const tone = (band: string) => factionCards(one(named, { standing: { band, score: 0 } }), null)[0]!.standing!.tone;
    expect(["hostile", "unfriendly", "neutral", "friendly", "trusted"].map(tone)).toEqual([
      "hostile", "cold", "neutral", "warm", "allied",
    ]);
  });

  it("tells a stranger no level and nothing of voices and pools, and says when a list is cut", () => {
    const stranger = dossier(
      one(named, {
        members: { rows: [{ name: "Ada", title: "", level: null }], total: 3, truncated: true },
        voices: null,
        resources: null,
        charter_truncated: true,
      }),
      null,
    )!;
    expect(stranger.lines).toEqual([
      "Dock Guild  (also known as guild)",
      "The crews of the crater berths.…",
      "Contracted to Freeport.",
      "Known members (3):",
      "  Ada",
      "  2 more not shown.",
    ]);
  });

  it("says unknown for what is not there, never none", () => {
    const missing = { charter: undefined, members: undefined, voices: undefined, resources: undefined, standing: undefined };
    const old = dossier(one(named, missing), null)!;
    expect(old.lines.slice(1)).toEqual([
      "Charter: unknown",
      "Contracted to Freeport.",
      "Known members: unknown",
      "Voice of the faction: unknown",
      "Resource: unknown",
    ]);
    expect(dossier(one(named, { members: null, voices: null, resources: null }), null)!.lines).toHaveLength(3);
    expect(old.standing).toMatchObject({ band: "unknown", score: null });
    expect(old.receipts).toBeNull();
    expect(dossier({ rows: [] }, null)).toBeNull();
  });

  it("tells a covert member that they are", () => {
    const covert = one(network["my_memberships"], { visibility: "covert", title: "" });
    expect(dossier(named, null)!.membership).toBe("");
    expect(dossier(named, covert)!.membership).toBe("Your membership: level 2  (covert — only you and staff know)");
  });

  it("lists what a faction holds, and each stance from its side", () => {
    expect(holdingLines("Ceres Clearing", network["regions"])).toEqual([
      "Holds Ceres station (economic).",
      "Holds Isidis Concession (economic).",
      "Holds Phobos and Stickney Yards (economic).",
    ]);
    const side = (name: string, kind = "faction") => ({ kind, name });
    const stance = (from: object, to: object, word: string) => ({ ...first(network["stances"]), from, to, stance: word });
    const stances = {
      rows: [
        stance(side("A"), side("B"), "hostile"),
        stance(side("B"), side("A"), "hostile"),
        stance(side("A"), side("C"), "allied"),
        stance(side("D"), side("A"), "hostile"),
        // An organization can have the name of a faction.
        stance(side("A", "organization"), side("E"), "hostile"),
      ],
    };
    expect(stanceLines("A", stances)).toEqual([
      "Stance toward B: hostile (mutual).",
      "Stance toward C: allied (unreciprocated).",
      "D stands hostile toward it.",
    ]);
    // What is looked up in a list that the server cut can be missing from it.
    expect(stanceLines("Z", { ...stances, truncated: true })).toEqual([
      "The game did not send every stance, so there can be more.",
    ]);
    expect(holdingLines("Z", { rows: [], truncated: true })).toEqual([
      "The game did not send every region, so it can hold more.",
    ]);
  });
});

it("keeps apart a region that nobody holds and one whose holder is unknown", () => {
  const card = (values: Row) => regionCards(one(network["regions"], values))[0]!;
  expect(card({ control: [] })).toMatchObject({ holds: [], contested: false });
  expect(card({ control: undefined }).holds).toBeNull();
  const [hold] = (first(network["regions"])["control"] as Row[]);
  expect(card({ control: [{ ...hold, contested_by: undefined }] })).toMatchObject({ holds: [{ contestedBy: null }], contested: false });
  expect(card({ footprint: null }).footprint).toBe("");
  expect(card({ footprint: undefined }).footprint).toBe("Map: unknown");
});

it("prices a relay only from what the server sent", () => {
  const relays = network["relays"] as Row;
  expect(tariffLine({ ...relays, tariff: undefined })).toBe("Retail tariff: unknown");
  expect(tariffLine({ ...relays, tariff: {} })).toMatch(/^Paid purchases: unknown\. /);
  const [pair] = (relays["pairs"] as { rows: Row[] }).rows;
  const cards = relayCards({ pairs: { rows: [{ ...pair, service_class: null, service: "suspended", schedule: undefined }] } });
  expect(cards[0]).toMatchObject({ service: "Suspended", serviceClass: "unavailable" });
  expect(cards[0]!.title).toContain("schedule vunknown");
  expect(cards[0]!.notes).toEqual(["operator.berth Throttled: an unpaid berth (IC 292523)."]);
  const notes = (can_use: unknown) => relayCards({ pairs: { rows: [{ ...pair, can_use, service_text: null }] } })[0]!.notes;
  expect([true, false, undefined].map(notes)).toEqual([
    [], ["You cannot send over this link."], ["Whether you can send over this link: unknown"],
  ]);
});

it("names the organization that the reader sends for, and why they may not", () => {
  expect(speaksForLine(network["relays"])).toBe("");
  expect(speaksForLine({})).toBe("You speak for: unknown");
  const { representation } = sample("port_network_operator.json")["relays"] as { representation: Row };
  expect(speaksForLine({ representation })).toBe("You speak for Malapert Exchange.");
  const lost = { ...representation, organization_name: null, valid: false, blocked_text: "You may not speak for it." };
  expect(speaksForLine({ representation: lost })).toBe("You speak for an organization. You may not speak for it.");
});

it("gives an age by the clock of the answer, and acknowledges only what came in and waits", () => {
  const cards = (values: Row, frame: Row = { ...network, now_ic: 292_535 + 7_500 }) =>
    envelopeCards(one(network["envelopes"], values), frame)[0]!;
  expect(cards({}).age).toBe("2h05m (IC)");
  expect(cards({}, {}).age).toBe("unknown");
  // Staff alone read who gets an order that somebody sent.
  expect(cards({ direction: "outgoing", recipient_name: "Kira" }).to).toBe("Kira");
  expect(cards({}).to).toBe("");
  expect(cards({ issuer_name: "Kira" }).from).toBe("Kira");
  expect(cards({}).acknowledge).toEqual({ offered: true, disabled: false, reason: null });
  expect(cards({ state: "acknowledged" }).acknowledge).toBeNull();
  expect(cards({ direction: "outgoing" }).acknowledge).toBeNull();
});

describe("receipts and notes", () => {
  const law = sample("port_network_law.json");
  const sale = (values: Row): ReturnType<typeof saleCards>[number] => saleCards(one(law["law_receipts"], values), law)[0]!;

  it("tells a seller of no goods to hand over", () => {
    expect(sale({ role: "seller", hands_over_goods: false })).toMatchObject({
      title: "Sale #2 — Sold 2 strategic ore",
      report: { disabled: false },
      names: "reports Smuggler for sale #2.",
    });
  });

  it("files no report whose price is not known", () => {
    const why = "The server did not say what the report does.";
    for (const gone of ["hands_over_goods", "counterparty"]) {
      expect(sale({ [gone]: undefined }).report, gone).toEqual({ offered: true, disabled: true, reason: why });
    }
    expect(sale({ can_report: undefined, counterparty: null }).report.reason).toBe("The server did not say whether you can.");
    expect(sale({ role: undefined, quantity: undefined, port_name: undefined, at_ic: undefined })).toMatchObject({
      title: "Sale #2 — Unknown unknown strategic ore",
      detail: "At unknown · Age unknown",
    });
  });

  it("writes over no note that it cannot read", () => {
    const notes = sample("port_operations.json")["notes"];
    const card = noteCards(one(notes, { text: undefined, is_approved: undefined }))[0]!;
    expect(card).toMatchObject({ approval: "Approval unknown", text: "unknown", erase: { disabled: false } });
    expect(card.edit).toEqual({ offered: true, disabled: true, reason: "The server did not say what is in it." });
  });
});

describe("tickets", () => {
  const frame = sample("port_operations_ticket.json");
  it("puts a long thread in order, with the first and the newest numbered as they are", () => {
    const comment = (n: number) => ({ who_name: "Digger", at_utc: 5_000 + n, text: `line ${n}` });
    // As the server cuts it: the first, and then the newest first.
    const comments = { rows: [comment(1), comment(6), comment(5)], total: 6, truncated: true };
    const thread = ticketThread(one(frame["tickets"], { comments, tags: ["dock", "lamp"] }), frame)!;
    expect(thread.comments!.map(({ index, text }) => [index, text])).toEqual([
      [1, "line 1"],
      [5, "line 5"],
      [6, "line 6"],
    ]);
    expect(thread.leftOut).toBe(3);
    expect(thread.tags).toBe("dock, lamp");
  });

  it("knows no thread that was not sent, and no ticket of somebody else", () => {
    const list = sample("port_operations.json")["tickets"];
    expect(ticketThread(list, frame)!.comments).toBeNull();
    expect(ticketThread({ rows: [], total: 0, truncated: false }, frame)).toBeNull();
    expect(ticketCards(one(list, { status: "in_progress", assignee_name: "God" }))[0]).toMatchObject({
      status: "In progress",
      assignee: "God",
      isClosed: false,
    });
    expect(ticketCards(one(list, { status: "denied" }))[0]).toMatchObject({ assignee: "(none)", isClosed: true });
    expect(ticketCards(one(list, { status: undefined }))[0]).toMatchObject({ status: "Unknown", isClosed: false });
  });
});

it("takes the fines and the charges that the reader owes and can pay by hand", () => {
  const debts = sample("port_finance.json")["obligations"];
  const fines = (values: Row) => fineCards(one(debts, values));
  expect(fines({})).toEqual([]);
  const fine = { cause: "fine", repeats: false };
  expect(fines({ ...fine, role: "creditor" })).toEqual([]);
  expect(fines({ ...fine, is_personal: false, organization_name: "Dock Union" })).toEqual([]);
  // What repeats is taken from the account by itself.
  expect(fines({ cause: "charge" })).toEqual([]);
  // The reason is the server's own.
  expect(fines({ ...fine, pay_blocked_text: "Your account is short." })[0]).toMatchObject({
    kind: "Fine",
    amount: "5.00cr",
    pay: { disabled: true, reason: "Your account is short." },
  });
  expect(fines({ ...fine, cause: "charge", can_pay: true, amount_text: undefined })[0]).toMatchObject({
    kind: "Charge",
    pay: { disabled: true, reason: "The server did not say how much it is." },
  });
  const byPort = { ...fine, cause: "port_fine" };
  expect(fines(byPort)[0]).toMatchObject({ kind: "Port fine", amount: "5.00cr" });
  expect(finesNote(one(debts, byPort))).toBe("");
  const release = { ...fine, cause: "release_fee" };
  expect(fines(release)[0]).toMatchObject({ kind: "Release fee", amount: "5.00cr" });
  expect(finesNote(one(debts, release))).toBe("");
  expect(finesNote(debts)).toBe("You owe no fine and no charge.");
  expect(finesNote(one(debts, fine))).toBe("");
  expect(finesNote({ rows: [], truncated: true })).toBe("The game did not send every debt, so there can be more.");
  expect(finesNote({})).toBe("What is in this list is unknown.");
});

describe("the scene", () => {
  const scene = sample("scenes.json");
  it("names nobody whom the reader may not see", () => {
    const votes = [{ who: null, about: "rewind", choice: "agree", round: 1 }];
    const card = sceneCard({ ...scene, current_actor: null, votes });
    expect(card.turn).toBe("Round 1 — it is Someone's turn.");
    expect(card.consent).toEqual(["rewind: 2 agree, 1 disagree", "  Someone — agree (round 1)"]);
    expect(card.participants.some((who) => who.isCurrentTurn)).toBe(false);
  });

  it("says why it is paused, what is asked of the turn, and that it is over", () => {
    expect(sceneCard(scene)).toMatchObject({
      title: "Timestop in The Tap Room (#0)",
      status: "Active",
      paused: false,
      turn: "Round 1 — it is Ann's turn.",
      notes: ["Nudge: the current actor is asked to pass or hold after 5 min on their turn."],
    });
    const paused = (reason: unknown) =>
      sceneCard({ ...scene, status: "paused", nudge_after_s: null, pause_reason: reason }).notes;
    expect(paused("facilitator")).toEqual(["(paused by the facilitator)"]);
    expect(paused(undefined)).toEqual(["(why it is paused: unknown)"]);
    const watched = { ...scene, nudge_after_s: null, observers: [{ id: "#9", name: "Eve" }, { id: "#10", name: "Zed" }] };
    expect(sceneCard(watched).notes).toEqual(["Observers: Eve, Zed"]);
    expect(sceneIsOver(scene)).toBe(false);
    const watching = { ...scene, observers: [{ id: "#7" }] };
    expect([canLeaveScene(scene, "#4"), canLeaveScene(scene, "#7"), canLeaveScene(watching, "#7")]).toEqual([true, false, true]);
    // The facilitator is in it, and ends it.
    expect(canLeaveScene(scene, "#3")).toBe(false);
    expect(sceneIsOver({ ...scene, status: "closed" })).toBe(true);
  });
});

it("reads the intel log by the player's own clock, and the contacts as they are sent", () => {
  const intel = intelCards(sample("intel.json"), 5_060);
  expect(intel.map(({ subject, ago, pool }) => [subject, ago, pool])).toEqual([
    ["Trent", "1m", "Undertow"],
    ["Mallory", "1h22m", ""],
  ]);
  const contacts = contactCards(sample("tactics_contacts.json"));
  expect(contacts.map(({ state, held }) => [state, held]).sort()).toEqual([["held", true], ["lost", false]]);
  expect(contacts.find((contact) => contact.held)!.detail).toContain("reported, 5s old");
});

it("says what a cut list leaves out", () => {
  expect(cutLine({ rows: [{}], total: 4, truncated: true })).toBe("3 more not shown.");
  expect(cutLine({ rows: [{}], truncated: true })).toBe("There are more, which are not shown.");
  expect(cutLine({ rows: [{}], total: 1, truncated: false })).toBe("");
  expect(emptyLine({ rows: [] }, "None.")).toBe("None.");
  expect(emptyLine({}, "None.")).toBe("What is in this list is unknown.");
});
