import { describe, expect, it } from "vitest";
import { sample } from "../fixtures/recordedServer";
import { musterCard, operationCards, seatCards, seatTimes } from "./campaignFeeds";
import type { Act } from "./squadFeeds";
import { asRow, type Row } from "./worldFeeds";

const frame = sample("campaign.json");
const rows = (list: unknown): Row[] => asRow(list)["rows"] as Row[];
const sends = (act: Act | null) => act && [act.label, act.command, act.reason];
const hulls = { rows: [{ hull_id: "#7", hull_name: "Moth", is_commanded: false }, { hull_id: "#91", hull_name: "Phoenix", is_captain: true, is_commanded: true }] };

describe("the seats of an operation", () => {
  const at = (more: Row, now: Row = {}) => seatCards({ rows: [{ ...rows(frame["seats"])[2]!, ...more }] }, { ...frame, ...now })[0]!;

  it("names the unit, the NPC and the task, and has the one act of each state", () => {
    const cards = seatCards(frame["seats"], frame);
    expect(cards.map(({ title, state, act }) => [title, state, sends(act)])).toEqual([
      ["Tank · pilot", "you drive it", ["Leave Seat", "+seat/leave", null]],
      ["Jeep · pilot", "yours, not active yet", ["Activate", "+seat/activate op1/seat2", null]],
      ["Jeep · pilot", "open", ["Accept", "+seat/accept op1/seat4", null]],
      ["Jeep · pilot", "taken", null],
    ]);
    // 28 IC days are 28 hours.
    expect(cards[2]!.lines).toEqual([
      "Whoever has it directs Duce.",
      "The task: hold the refinery",
      "Seat 4 of operation #1.",
      "The offer runs out in 1d.",
    ]);
    // The driven one does not go with its offer.
    expect(cards[0]!.lines).toHaveLength(3);
  });

  it("says what is given up for good, and by which act", () => {
    const cards = seatCards(frame["seats"], frame);
    const gone = "gives up your seat at Tank · pilot for good";
    expect(cards.map(({ names }) => names)).toEqual([gone, gone, "", ""]);
    expect(at({ state: "yours", can_activate: true }).names).toBe("");
  });

  it("shows why an act is refused, and guesses nothing", () => {
    const why = "That operation's roster is locked; no further seat can be taken on it.";
    expect(sends(at({ can_accept: false, accept_blocked_text: why }).act)).toEqual(["Accept", null, why]);
    const bare = seatCards({ rows: [{}, { state: "open" }] }, {});
    expect(bare[0]).toMatchObject({ title: "unknown · unknown", state: "unknown", act: null });
    expect(sends(bare[1]!.act)).toEqual(["Accept", null, "The server did not say whether you can."]);
    expect(bare[1]!.lines).toContain("The offer runs out at an unknown time.");
    expect(sends(at({ operation_id: undefined }).act)).toEqual(["Accept", null, "The server did not say which one it is."]);
    expect(at({ unit_name: null, npc_name: null })).toMatchObject({ title: "a unit that is gone · pilot" });
  });

  it("reckons in the player's own hours when each offer runs out, but not that of a driven seat", () => {
    expect(seatTimes(frame["seats"], frame)).toEqual([100_816, 100_816, 100_816].map((expiresUtc) => ({ expiresUtc })));
    expect(seatTimes({ rows: [{ state: "open" }] }, frame)).toEqual([{ expiresUtc: null }]);
    const why = "The offer of that seat has run out.";
    expect(at({ can_accept: false, accept_blocked_text: why }, { now_ic: 2_419_216 }).lines).toContain("The offer has run out.");
  });

  it("says why a seat can still be taken up when its offer has run out", () => {
    const kept = "The offer has run out, but the locked roster keeps this seat open to you.";
    expect(at({}, { now_ic: 2_419_216 }).lines).toContain(kept);
    expect(at({ state: "yours", can_activate: true }, { now_ic: 2_419_216 }).lines).toContain(kept);
  });
});

describe("the muster of an operation", () => {
  const declarer = (own: number | null) => ({ own, movesRoster: true });

  it("lists the operations whose plan the player reads and that are not over", () => {
    const cards = operationCards(frame["operations"], null, frame);
    expect(cards.map(({ id, title, state, lines }) => [id, title, state, ...lines])).toEqual([
      [3, "Operation #3: hold the refinery", "resolving", "0 units in it, 0 of them yours."],
      [2, "Operation #2: hold the refinery", "activated", "0 units in it, 0 of them yours."],
      [1, "Operation #1: hold the refinery", "declared", "2 units in it, 2 of them yours."],
      [4, "Operation #4: hold the refinery", "declared", "0 units in it, 0 of them yours."],
    ]);
    const over = ["resolved", "aborted"].map((state) => ({ id: 9, lens: "plan", state }));
    expect(operationCards({ rows: [...over, { lens: "plan" }] }, null, frame)).toMatchObject([
      { id: null, state: "unknown", lines: ["unknown units in it, unknown of them yours."], own: null, commit: null },
    ]);
  });

  it("commits the ship that the player commands to an operation of their own", () => {
    const closed = "That operation is no longer taking units.";
    // Nobody is offered it in an operation that somebody else declared.
    expect(operationCards(frame["operations"], hulls, frame).map(({ commit }) => sends(commit))).toEqual([
      ["Commit Ship", null, closed],
      ["Commit Ship", "@op/join op2=#91", null],
      ["Commit Ship", "@op/join op1=#91", null],
      null,
    ]);
    expect(operationCards(frame["operations"], hulls, frame)[2]!.lines[1]).toBe("The Phoenix, which you command, is not in it.");
    const own = { ...rows(frame["operations"])[2]!, units: [{ id: "#91", name: "Phoenix" }] };
    expect(operationCards({ rows: [own] }, hulls, frame)[0]!.commit).toBeNull();
  });

  it("offers no ship without a captain but to staff, and does not say where she is", () => {
    const docked = (more: Row, header: Row = {}) =>
      operationCards(frame["operations"], { rows: [{ ...hulls.rows[1], ...more }] }, { ...frame, ...header });
    const org = docked({ is_captain: false });
    expect(org.map(({ commit }) => commit)).toEqual([null, null, null, null]);
    expect(org[2]!.lines.slice(1)).toEqual([
      "The Phoenix has no captain now. File a passage for her, and you can commit her until she docks.",
    ]);
    // Whoever does not move the roster reads nothing of it.
    expect(org[3]!.lines).toHaveLength(1);
    expect(docked({ is_captain: undefined }, { max_live: undefined })[2]).toMatchObject({ commit: null, lines: [expect.any(String)] });
    // `@op/join` takes any unit from staff.
    const staff = docked({ is_captain: false }, { max_live: null })[2]!;
    expect(sends(staff.commit)).toEqual(["Commit Ship", "@op/join op1=#91", null]);
    expect(staff.lines.slice(1)).toEqual(["The Phoenix, which you command, is not in it."]);
  });

  it("says who is at each station, and locks from the gate", () => {
    const card = musterCard(frame["muster"], declarer(2));
    expect(card).toMatchObject({ roster: "roster open", vacancies: "1 vacancy", slotsLine: "" });
    expect(card.slots).toEqual([
      { title: "Tank · pilot", filledBy: "a human-directed NPC", isVacant: false },
      { title: "Jeep · gunner", filledBy: "vacant", isVacant: true },
      { title: "Jeep · pilot", filledBy: "a human-directed NPC", isVacant: false },
    ]);
    expect(sends(card.lock)).toEqual(["Lock Roster", "+muster/lock op1", null]);
    expect(card.lockNames).toBe("locks the roster of operation #1 for good");
    // It cannot be opened again.
    expect(musterCard({ ...asRow(frame["muster"]), is_locked: true }, declarer(2))).toMatchObject({ roster: "roster locked", lock: null });
    // Nor by anybody but its declarer.
    const [own, sids] = operationCards(frame["operations"], null, frame).slice(2);
    expect(musterCard(frame["muster"], own!).lock).not.toBeNull();
    expect(musterCard(frame["muster"], sids!).lock).toBeNull();
  });

  it("tells a ship without a station from an operation without a unit, and guesses nothing", () => {
    const empty = { ...asRow(frame["muster"]), vacancies: 0, slots: { rows: [], total: 0, truncated: false } };
    expect(musterCard(empty, declarer(0)).slotsLine).toBe("None of your units is in it.");
    expect(musterCard(empty, declarer(1)).slotsLine).toContain("+helm/station");
    expect(musterCard({ slots: { rows: [{}], total: 65, truncated: true } }, declarer(1))).toMatchObject({
      roster: "roster: unknown",
      vacancies: "unknown vacancies",
      slots: [{ title: "unknown · unknown", filledBy: "unknown", isVacant: false }],
      slotsLine: "64 more not shown.",
    });
    expect(musterCard({}, declarer(null))).toMatchObject({ slotsLine: "What is in this list is unknown.", lock: { disabled: true } });
  });
});
