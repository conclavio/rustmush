// The words that the World and the Squad window make of the feeds (doc 53 unit CL.40a), read from the
// server's own samples. The windows themselves are tested in `TacsimWorldModal.test.ts` and
// `TacsimSquadModal.test.ts`.
import { describe, expect, it } from "vitest";

import { sample } from "../fixtures/recordedServer";
import {
  contactCards,
  cutLine,
  dossier,
  envelopeCards,
  factionCards,
  fineCards,
  holdingLines,
  intelCards,
  regionCards,
  relayCards,
  sceneCard,
  sceneIsOver,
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
    const old = dossier(one(named, { members: undefined, voices: undefined, resources: undefined, standing: undefined }), null)!;
    expect(old.lines.slice(3)).toEqual(["Known members: unknown", "Voice of the faction: unknown", "Resource: unknown"]);
    expect(old.standing).toMatchObject({ band: "unknown", score: null });
    expect(old.receipts).toBeNull();
    expect(dossier({ rows: [] }, null)).toBeNull();
  });

  it("tells a covert member that they are", () => {
    const covert = one(network["my_memberships"], { visibility: "covert", title: "" });
    expect(dossier(named, covert)!.lines.at(-1)).toBe("Your membership: level 2  (covert — only you and staff know)");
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
      "Stance toward B: Hostile (mutual).",
      "Stance toward C: Allied (unreciprocated).",
      "D stands Hostile toward it.",
    ]);
  });
});

it("keeps apart a region that nobody holds and one whose holder is unknown", () => {
  const card = (values: Row) => regionCards(one(network["regions"], values))[0]!;
  expect(card({ control: [] })).toMatchObject({ holds: [], contested: false });
  expect(card({ control: undefined }).holds).toBeNull();
  expect(card({ footprint: null }).footprint).toBe("");
  expect(card({ footprint: undefined }).footprint).toBe("Map: unknown");
});

it("prices a relay only from what the server sent", () => {
  const relays = network["relays"] as Row;
  expect(tariffLine({ ...relays, tariff: undefined })).toBe("Retail tariff: unknown");
  const [pair] = (relays["pairs"] as { rows: Row[] }).rows;
  const cards = relayCards({ pairs: { rows: [{ ...pair, service_class: null, service: "suspended", schedule: undefined }] } });
  expect(cards[0]).toMatchObject({ service: "Suspended", serviceClass: "unavailable" });
  expect(cards[0]!.title).toContain("schedule vunknown");
});

it("gives an age by the clock of the answer, and acknowledges only what came in and waits", () => {
  const cards = (values: Row, frame: Row = { ...network, now_ic: 292_517 + 7_500 }) =>
    envelopeCards(one(network["envelopes"], values), frame)[0]!;
  expect(cards({}).age).toBe("2h05m");
  expect(cards({}, {}).age).toBe("unknown");
  expect(cards({ issuer_name: "Kira" }).from).toBe("Kira");
  expect(cards({}).acknowledge).toEqual({ offered: true, disabled: false, reason: null });
  expect(cards({ state: "acknowledged" }).acknowledge).toBeNull();
  expect(cards({ direction: "outgoing" }).acknowledge).toBeNull();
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
    });
  });
});

it("takes the fines and the charges that the reader owes, and says whose they are", () => {
  const debts = sample("port_finance.json")["obligations"];
  const fines = (values: Row) => fineCards(one(debts, values));
  expect(fines({})).toEqual([]);
  expect(fines({ cause: "fine", role: "creditor" })).toEqual([]);
  expect(fines({ cause: "fine" })[0]).toMatchObject({
    kind: "Fine",
    amount: "5.00cr",
    owedBy: "",
    pay: { disabled: true, reason: "You owe no debt #51; +debts lists yours." },
  });
  expect(fines({ cause: "charge", is_personal: false, organization_name: "Dock Union" })[0]).toMatchObject({
    kind: "Charge",
    owedBy: "Dock Union",
  });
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
    expect(paused(undefined)).toEqual(["(paused: unknown)"]);
    expect(sceneIsOver(scene)).toBe(false);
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
});
