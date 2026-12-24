// The words that the World window makes of the Isidis operation (doc 53 unit CL.60), read from the server's own
// sample. The window itself is tested in `TacsimIsidisOperation.test.ts`.
import { describe, expect, it } from "vitest";

import { sample } from "../fixtures/recordedServer";
import { nextOperationTime, operationCard } from "./isidisOperation";

type Row = Record<string, unknown>;

const frame = sample("port_network_isidis.json");
const section = frame["isidis_operation"] as Row;
const operation = section["operation"] as Row;
const HOUR = 3_600;

/** The section with other values. A value of `undefined` takes the field away. */
const card = (values: Row = {}, clock: Row = frame) => operationCard({ ...section, ...values }, clock);
const inPhase = (phase: string, values: Row = {}) => card({ operation: { ...operation, phase, ...values } });
const jobs = (section["work"] as { rows: Row[] }).rows;
const job = (index: number, values: Row) =>
  card({ work: { rows: [{ ...jobs[index]!, ...values }] }, bid: null }).work![0]!;

describe("the Isidis operation", () => {
  it("says who declared it, when its window opens and what is at stake", () => {
    const held = card();
    expect(held).toMatchObject({ title: "Operation #11", phase: "Notice", isActive: true });
    expect(held.lines.slice(0, 2)).toEqual([
      "Republic Customs Office, for the Republic, against Occator Water & Propellant and Meridiani Security Group, " +
        "for the Freeport, defending.",
      "Declared 31s ago (IC). The window opens in 27d (IC), about 27 real hours, and closes in 55d (IC), about 55 real hours.",
    ]);
    expect(held.lines[2]).toMatch(/^The stake: If the Republic wins, it administers .* pays no import duty\.$/);
    expect(held.lines[3]).toBe(
      "How it is decided: the Freeport holds if Occator's tank farm at Isidis has at least 2905 t of reaction mass " +
        "when the window closes. The last reading is 2998 t, first read today (IC).",
    );
    expect(held.farm).toEqual({ good: "reaction mass", level: 2998, target: 2905 });
    expect(held.clocks).toEqual([
      { title: "The Concession Review", side: "the Republic", filled: 6, segments: 6 },
      { title: "Hold the Concession", side: "the Freeport", filled: 3, segments: 6 },
    ]);
    expect(held.holder).toBe(
      "Isidis now: the Freeport administers the Concession, for 2d (IC). Cargo sold at Isidis pays no import duty.",
    );
    expect(held.past).toEqual([
      "Operation #7, declared 1d ago (IC): it ended with no change at Isidis.",
      "Operation #3, declared 2d ago (IC): the Freeport held the Concession.",
    ]);
  });

  it("calls only the notice and the window active, and gives a result to a decided one alone", () => {
    expect(inPhase("open")).toMatchObject({ phase: "Open", isActive: true });
    expect(inPhase("open").lines[1]).toContain("The window is open. It closes in 55d (IC), about 55 real hours.");
    const settling = inPhase("settling");
    expect(settling).toMatchObject({ phase: "Settling", isActive: false, work: null, workNote: "" });
    expect(settling.lines[1]).toContain("The window is closed, and the result is not settled yet.");
    const decided = inPhase("decided", { outcome: "republic" });
    expect(decided).toMatchObject({ phase: "Decided", isActive: false, work: null });
    expect(decided.lines[1]).toContain("Decided: the Republic won, and assumed the Concession's administration.");
    expect(inPhase("decided", { outcome: undefined }).lines[1]).toContain("Decided: the result is unknown.");
  });

  it("says that there is none, with the farm and the holder still there", () => {
    const quiet = sample("port_network.json");
    const none = operationCard(quiet["isidis_operation"], quiet);
    expect(none).toMatchObject({ title: "No operation is declared at Isidis", phase: "None", isActive: false, work: null, past: [] });
    expect(none.lines).toHaveLength(2);
    expect(none.lines[0]).toBe("When the Concession Review fills, the Republic declares one.");
    expect(none.holder).toContain("the Freeport administers the Concession");
  });

  it("says unknown for what is not there, never zero and never none", () => {
    const nothing = operationCard({}, frame);
    expect(nothing).toMatchObject({ title: "Operation unknown", phase: "unknown", isActive: false, clocks: null });
    expect(nothing.lines).toEqual([
      "How it is decided: the Freeport holds if Occator's tank farm at Isidis has at least unknown t of unknown when " +
        "the window closes. The last reading is unknown t, first read on an unknown day.",
    ]);
    expect(nothing.farm).toEqual({ good: "unknown", level: null, target: null });
    expect(nothing.workNote).toBe("What is in this list is unknown.");
    expect(nothing.holder).toBe("Isidis now: unknown");
    expect(nothing.past).toEqual(["What is in this list is unknown."]);
    // Null is an answer.
    expect(card({ holder: null }).holder).toBe("Isidis now: nobody administers the Concession.");
    const unread = { ...(section["tank_farm"] as Row), level_t: null, read_ic_day: null };
    expect(card({ tank_farm: unread }).lines[3]).toContain("It has not been read yet.");
    const reading = { ...(section["tank_farm"] as Row), read_ic_day: 1 };
    expect(card({ tank_farm: reading }).lines[3]).toContain("first read 1 IC day ago.");
  });

  it("names the figures of each job in its second press, and where to take it", () => {
    const [escort, haul, bid] = card().work!;
    expect(haul).toEqual({
      key: "haul 7",
      title: "Haul #7",
      pay: "600.00cr",
      detail:
        "Carry 30 t of reaction mass from Ceres Freeport to Isidis Concession, with a bond of 300.00cr, " +
        "within 28d (IC) of taking it. Take it at Ceres Freeport.",
      acts: [
        {
          offered: true,
          disabled: true,
          label: "Accept",
          command: null,
          names: "",
          reason: "The goods wait at Ceres Freeport, and your hull is not docked there.",
        },
      ],
    });
    expect(job(1, { can_take: true }).acts[0]).toMatchObject({
      command: "+haul/accept 7 go",
      names: "takes haul #7 for 600.00cr, with a bond of 300.00cr, to be done within 28d (IC) of taking it",
    });
    expect(escort!.acts).toEqual([
      {
        offered: true,
        disabled: false,
        reason: null,
        label: "Accept with Salt Moth",
        command: "+escort/accept 8 with=#411 go",
        names: "takes escort #8 with Salt Moth for 400.00cr, with no bond, to be done within 28d (IC) of taking it",
      },
    ]);
    expect(bid).toMatchObject({ key: "bid 87", title: "The Republic's bid #87", pay: "56.00cr a tonne" });
    expect(bid!.detail).toBe("Republic Customs Office buys up to 200 t of reaction mass. Sell into it at Stickney Yards.");
    expect(bid!.acts[0]).toMatchObject({
      command: "+market/sell 87=all",
      names: "sells all the reaction mass that you hold there into the bid, 200 t at most, for 56.00cr a tonne",
    });
  });

  // The server's `subject` of such an escort names object 0.
  it("names no ship while nobody has taken the haul of an escort", () => {
    expect(jobs[0]!["subject"]).toContain("escort Limbo");
    const waiting = job(0, {});
    expect(waiting.detail).toBe(
      "Guard whoever takes the haul on the passage from Ceres Freeport to Isidis Concession, with no bond, " +
        "within 28d (IC) of taking it. It is posted at Ceres Freeport.",
    );
    expect(JSON.stringify(card())).not.toContain("Limbo");
    const escort = { ...(jobs[0]!["escort"] as Row), hull_name: "Long Haul" };
    expect(job(0, { escort }).detail).toContain("Guard Long Haul on the passage");
  });

  it("shuts a button whose terms, number or gate the server left out", () => {
    const shut = (index: number, values: Row) => job(index, values).acts[0]!;
    const terms = "The server did not say all of its terms.";
    expect(shut(1, { can_take: true, pay_text: undefined })).toMatchObject({ command: null, reason: terms });
    expect(shut(1, { can_take: true, bond_text: undefined })).toMatchObject({ command: null, reason: terms });
    expect(shut(1, { can_take: true, term: undefined })).toMatchObject({ command: null, reason: terms });
    expect(shut(1, { can_take: true, job: "7 go; x" })).toMatchObject({ command: null, disabled: true });
    expect(shut(1, { can_take: undefined })).toMatchObject({ command: null, reason: "The server did not say whether you can." });
    // A job that one ship may not do and another may: each has its own button.
    const other = { hull_id: "#412", hull_name: "Kestrel", can_take: false, take_blocked_text: "Kestrel is under way." };
    const ships = { ...(jobs[0]!["escort"] as Row), with: [...((jobs[0]!["escort"] as Row)["with"] as Row[]), other] };
    expect(job(0, { escort: ships }).acts.map(({ label, reason }) => [label, reason])).toEqual([
      ["Accept with Salt Moth", null],
      ["Accept with Kestrel", "Kestrel is under way."],
    ]);
    const refused = job(0, { can_take: false, take_blocked_text: "You have no ship here." });
    expect(refused.acts).toMatchObject([{ label: "Accept", command: null, reason: "You have no ship here." }]);
    const bid = { ...(section["bid"] as Row), unit_price_text: undefined };
    expect(card({ bid }).work!.at(-1)!.acts[0]).toMatchObject({ command: null, reason: terms });
  });

  it("calls the work empty only when the server says so", () => {
    const none = { rows: [], total: 0, truncated: false, record_unreadable: false };
    expect(card({ work: none, bid: null }).workNote).toBe("No job is posted for it now.");
    expect(card({ work: none }).workNote).toBe("");
    expect(card({ work: undefined }).workNote).toBe("What is in this list is unknown.");
    expect(card({ work: { ...none, record_unreadable: true } }).workNote).toBe("A record cannot be read, so there can be more.");
    expect(card({ work: { rows: jobs, total: 5, truncated: true } }).workNote).toBe("3 more not shown.");
  });

  it("knows when to ask again: a minute after the window opens, and after it closes", () => {
    const opens = (operation["opens_ic"] as number) - (frame["now_ic"] as number);
    expect(nextOperationTime(section, frame)).toBe(opens / 24 + 60);
    const later = { ...frame, now_ic: operation["opens_ic"] };
    expect(nextOperationTime(section, later)).toBe(28 * HOUR + 60);
    expect(nextOperationTime(section, { ...frame, now_ic: operation["closes_ic"] })).toBeNull();
    expect(nextOperationTime({ operation: null }, frame)).toBeNull();
  });
});
