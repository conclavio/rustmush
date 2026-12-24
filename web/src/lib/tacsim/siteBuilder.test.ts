// The words that the World window makes of the feed `build` (doc 53 unit CL.61), read from the server's own sample. The
// window itself is tested in `TacsimSiteBuilder.test.ts`.
import { describe, expect, it } from "vitest";

import { sample } from "../fixtures/recordedServer";
import { isBackgroundUiQuery } from "./chatOffers";
import {
  answerCommand,
  feedbackCommand,
  placeCards,
  placeCommand,
  proposalCards,
  proposalDetail,
  proposalsWithBrief,
  repliesWith,
  requestCards,
  requestsNote,
  standingLine,
  tooLong,
} from "./siteBuilder";

type Row = Record<string, unknown>;

const frame = sample("build.json");
const row = (frame["proposals"] as { rows: Row[] }).rows[0]!;
const standing = frame["standing"] as Row;

/** The proposal with other values. A value of `undefined` takes the field away. */
const list = (values: Row = {}) => ({ rows: [{ ...row, ...values }], total: 1, truncated: false });
const detail = (values: Row = {}) => proposalDetail(list(values))!;
const part = (values: Row, title: RegExp) => detail(values).told.find((told) => title.test(told.title));
const request = (values: Row) =>
  requestCards({ requests: { rows: [{ ...(standing["requests"] as { rows: Row[] }).rows[0]!, ...values }] } })[0]!;

describe("the site builder", () => {
  it("shows a proposal whole: why it needs work, what it cost, the plan, the findings and the feedback", () => {
    const held = detail();
    expect(held).toMatchObject({
      id: "4",
      title: "Proposal #4",
      status: "Needs work",
      asked: "Asked for: park — A quiet park with a bench under a tree.",
      lines: ["Why: 2 error(s) remain after 6 call(s)", "Planned so far: 7 calls for $0.11, by test/mock."],
      reasons: ["Build It: Proposal 4 is needs work; only a ready proposal is built."],
    });
    expect(held.told.map(({ title }) => title)).toEqual([
      "The plan: site.hyd_5_07b1092c04a8@1",
      "What the check found, of which 2 stop the build",
      "What you told the building agent",
    ]);
    expect(held.told[0]!.lines).toEqual(["exit exit.green_plot", "room room.plot — Far Park", "site site.plot — Far Park"]);
    expect(held.told[1]!.lines[0]).toMatch(/^\[error\] site\.plot: its footprint leaves the neighborhood/);
    expect(held.told[2]!.lines).toEqual(["Keep the old oak."]);
  });

  it("takes a question that holds a dash whole, and for answered only one that has an answer", () => {
    const text = "Who works here — a cook, or nobody — (unanswered)?";
    const rows = [{ number: 1, text, answer: null, can_answer: true, answer_blocked_text: null }];
    expect(detail({ questions: { rows } }).questions).toEqual([
      { number: "1", text, answer: "Not answered yet.", isAnswered: false, gate: { offered: true, disabled: false, reason: null } },
    ]);
    expect(detail().questions!.map(({ text, answer }) => [text, answer])).toEqual([
      ["A pond — or a fountain?", "Your answer: A pond."],
      ["How many benches?", "Not answered yet."],
    ]);
  });

  it("names every state of a proposal, and calls none of them by a word that it does not know", () => {
    const states = ["planning", "needs_answers", "needs_work", "ready", "capped", "failed", "applied", "withdrawn", "new"];
    expect(states.map((status) => proposalCards(list({ status }))[0]!.status)).toEqual([
      "Being planned", "Needs answers", "Needs work", "Ready to build", "At its cost cap", "Failed", "Built", "Withdrawn", "unknown",
    ]);
  });

  it("says what staff asked for, and that the start of a long brief is only its start", () => {
    const asked = (values: Row) => proposalCards(list(values))[0]!.asked;
    expect(asked({ kind: null, brief: "A dock." })).toBe("Asked for: A dock.");
    expect(asked({ kind: null, brief: null, from_pack: { id: "neighborhood.block", version: 1 } })).toBe(
      "Asked for: neighborhood.block@1, made anew",
    );
    expect(asked({ brief: "A quiet", brief_truncated: true })).toBe("Asked for: park — A quiet…");
    // What has no request goes live without a review.
    expect(detail({ can_build: true, request_id: null }).build.names).not.toContain("review");
    expect(part({ changes: { rows: [{ id: "room.pond", kind: "room", change: "create" }] } }, /changes/)!.lines).toEqual([
      "create room room.pond",
    ]);
  });

  it("offers an act from its gate, by the number, and says what it ends", () => {
    const { build, withdraw } = detail({ can_build: true, build_blocked_text: null });
    expect(build).toMatchObject({ disabled: false, command: "+build/go 4" });
    expect(build.names).toBe(
      "builds proposal 4: the site stands at once and waits for its review, and you cannot withdraw it any more",
    );
    expect(withdraw).toMatchObject({ command: "+build/withdraw 4", names: "withdraws proposal 4 for good, and the request behind it" });
    expect(detail({ can_build: undefined }).build).toMatchObject({
      disabled: true, command: null, reason: "The server did not say whether you can.",
    });
    expect(detail({ can_build: true, id: undefined }).build).toMatchObject({ disabled: true, command: null });
  });

  it("calls what is not there unknown, and says nothing of what is null", () => {
    const held = detail({
      status: undefined, status_text: undefined, cost_usd: undefined, rounds: undefined, model: null, pack: undefined,
      findings: undefined, questions: undefined, feedback: undefined, brief: undefined, kind: undefined,
    });
    expect(held.status).toBe("unknown");
    expect(held.asked).toBe("Asked for: unknown — unknown");
    expect(held.lines).toEqual(["Why: unknown", "Planned so far: unknown calls for unknown."]);
    expect(held.told).toEqual([
      { title: "The plan", lines: ["unknown"] },
      { title: "What the check found", lines: ["What is in this list is unknown."] },
      { title: "What you told the building agent", lines: ["What is in this list is unknown."] },
    ]);
    expect(held.questions).toBeNull();
    expect(detail({ status_text: null, pack: null, findings: null, feedback: null })).toMatchObject({
      lines: ["Planned so far: 7 calls for $0.11, by test/mock."],
      told: [{ title: "The plan", lines: ["There is none yet."] }],
    });
    expect(part({ findings: { rows: [], total: 3, truncated: true } }, /check/)!.lines).toEqual(["3 more not shown."]);
  });

  it("says how many requests are left, and where the words of a reviewer are", () => {
    expect(standingLine(standing)).toBe("Requests: 3 of 3 in use. Strikes: 0.");
    expect(standingLine({ cap: 0, used: 0, strikes: 3 })).toBe(
      "Requests: 0 of 0 in use. Strikes: 3. You can ask for nothing until staff set your cap anew.",
    );
    expect(standingLine({})).toBe("Requests: unknown of unknown in use. Strikes: unknown.");
    expect(requestCards(standing)).toEqual([
      { line: "house in The Block: planned, in proposal #3", ticket: "" },
      { line: "park in The Block: being planned", ticket: "" },
      { line: "shop in The Block: built, and waits for its review (ticket #1)", ticket: "1" },
      { line: "stall in The Block: withdrawn: proposal withdrawn", ticket: "" },
    ]);
    expect(request({ state: "needs_changes", ticket_id: 7 })).toEqual({
      line: "house in The Block: built, and the reviewer wants something changed (ticket #7)", ticket: "7",
    });
    expect(request({ state: "struck", reason: "Not here.", place: null }).line).toBe(
      "house in a place that is gone: struck by staff: Not here.",
    );
    expect(request({ state: "approved" }).line).toBe("house in The Block: built and approved");
    expect(request({ state: "new" }).line).toBe("house in The Block: unknown");
    expect(requestsNote({ requests: { rows: [], total: 0, truncated: false } })).toBe("You have asked for nothing yet.");
    expect(requestsNote({})).toBe("What is in this list is unknown.");
  });

  it("says how many sites a place takes, and why the player cannot ask there", () => {
    const [place] = placeCards(frame["places"]);
    expect(place).toMatchObject({ id: "neighborhood.block", line: "The Block (you are here): 3 of 4 sites taken." });
    expect(place!.gate).toMatchObject({ disabled: true, reason: expect.stringContaining("Your standing allows 3") });
  });

  it("sends every word, and none when they are too long for the game", () => {
    const brief = "A long walk. ".repeat(60).trim();
    expect(placeCommand("park", "neighborhood.block", `${brief}\n`)).toBe(`+build/place park neighborhood.block=${brief}`);
    expect(placeCommand("noodle bar", "neighborhood.block", "Warm")).toBeNull();
    expect(placeCommand("a=b", "neighborhood.block", "Warm")).toBeNull();
    expect(placeCommand("park", "", "Warm")).toBeNull();
    expect(answerCommand("14", "1", "Spicy\nmiso")).toBe("+build/answer 14/1=Spicy miso");
    expect(answerCommand("14", "unknown", "Spicy")).toBeNull();
    expect(feedbackCommand("14", " Add a back alley ")).toBe("+build/feedback 14=Add a back alley");
    expect(feedbackCommand("14", "  ")).toBeNull();
    // Two bytes each.
    expect(tooLong("é".repeat(512), frame["max_answer_bytes"])).toBe("");
    expect(tooLong("é".repeat(513), frame["max_answer_bytes"])).toBe("This is 1026 bytes long, and the game takes 1024.");
    expect(tooLong("é".repeat(513), undefined)).toBe("");
  });

  it("finds the words that went out in what the server has", () => {
    expect(proposalsWithBrief("A quiet park with a bench under a tree.", list())).toEqual(["4"]);
    expect(proposalsWithBrief("A quiet park", list())).toEqual([]);
    expect(proposalsWithBrief("A quiet park and more", list({ brief: "A quiet park", brief_truncated: true }))).toEqual(["4"]);
    expect(repliesWith("1=A pond.", list())).toEqual(["1=A pond."]);
    expect(repliesWith("2=A pond.", list())).toEqual([]);
    expect(repliesWith("=Keep the old oak.", list())).toEqual(["feedback 0"]);
  });

  it("who types +build reads the answer in the log", () => {
    for (const typed of ["+build", "+build/status", "+build/show 14", "+build/go 14"]) expect(isBackgroundUiQuery(typed)).toBe(false);
  });
});
