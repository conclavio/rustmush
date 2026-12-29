// A sailing plan that is filed whole (doc 53 unit CL.34). The same file of cases and words is read by
// `TacSimPlanDraftTests.cs`.
import { readFileSync } from "node:fs";
import { resolve } from "node:path";

import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import { sample } from "../fixtures/recordedServer";
import { draftOrder, goodLimit, orderText, PLAN_ANSWER_MS, planAnswer, PlanDraftStore } from "./planDraft.svelte";

type Row = Record<string, unknown>;
interface Case { name: string; sample: string; set?: Row; says: Row & { rows: string[][] | null } }
const words = JSON.parse(readFileSync(resolve(process.cwd(), "src/lib/fixtures/plan_draft.json"), "utf8")) as {
  orders: [string, string, string, string][];
  may_be_filed: string;
  limits: { good: string[]; bad: string[] };
  cases: Case[];
};

/** `set` names keys of the frame itself. */
const frameOf = (file: string, set: Row = {}): Row => ({
  ...sample(`${file}.json`),
  ...Object.fromEntries(Object.entries(set).map(([pointer, value]) => [pointer.slice(1), value])),
});

describe("the words of a plan to file", () => {
  it.each(words.orders)("%s", (command, text, limitWord, limit) => {
    expect(draftOrder(command)).toEqual({ text, limitWord: limitWord || null, limit });
    expect(orderText(draftOrder(command)).split(" ").sort()).toEqual(command.split(" ").slice(1).sort());
  });

  it("knows a limit that can be sent", () => {
    expect([words.limits.good.every(goodLimit), words.limits.bad.some(goodLimit)]).toEqual([true, false]);
  });

  it.each(words.cases)("$name", ({ sample: file, set, says }) => {
    const { rows, ...answer } = planAnswer(frameOf(file, set))!;
    expect(answer).toEqual({ ...says, rows: undefined });
    if (says.rows) expect(rows.map((row) => [row.head, row.note])).toEqual(says.rows);
  });
});

describe("a departure that names its arrival (doc 54 unit DP.2)", () => {
  afterEach(() => void vi.restoreAllMocks());
  const answerTo = (what: Row, summary = "depart for Ceres Freeport") => {
    const order = { number: 1, typed_text: "depart ceres", summary, refused_text: null, forecast: null, what: { kind: "depart", to: { venue: "ceres", port_name: "Ceres Freeport" }, when: "now", ...what } };
    return planAnswer(frameOf("port_plan", { "/now_utc": 1_798_280_940, "/orders": [order] }))!;
  };

  it("asks what that voyage takes, and not what the soonest does", () => {
    // 05:10 UTC of the next day, and a departure at 20:10 UTC before it.
    const [there, leaves] = [1_798_348_200, 1_798_315_800];
    expect(answerTo({ arrive_after_utc_secs: 28_800 }).leaves).toMatchObject({ arrive: "+480m", hasHour: false });
    expect(answerTo({ arrive_utc: there }).leaves).toMatchObject({ arrive: "05:10" });
    expect(answerTo({ arrive_utc: there, when: "at", not_before_utc: leaves }).leaves).toMatchObject({ arrive: "+540m", hasHour: true });
    expect(answerTo({ fuel_t: 30 }).leaves).toMatchObject({ fuel: 30 });
    expect(answerTo({}).leaves).not.toHaveProperty("arrive");
  });

  it("says its hours in the player's own time", () => {
    vi.spyOn(Date.prototype, "getTimezoneOffset").mockReturnValue(420);
    expect(answerTo({}, "depart for Ceres Freeport now, to be there by 05:10 UTC tomorrow").rows[0]!.head).toBe(
      "1. depart for Ceres Freeport now, to be there by 22:10 (05:10 UTC) today",
    );
  });
});

describe("filing it", () => {
  let sent: string[];
  let draft: PlanDraftStore;
  /** What the server answers to the last command, with the orders that were sent. */
  const answer = (over: Row = {}): void => {
    const line = sent.at(-1)!;
    const typed = line.replace(/^\+ship\/order (check|file)( rev=\S+)?( from=\S+)? /, "").split("; ");
    const orders = typed.map((typed_text, index) => ({ number: index + 1, typed_text, summary: typed_text, refused_text: null, forecast: null }));
    draft.observe({ ...frameOf("port_plan"), act: line.split(" ")[1], filed: line.startsWith("+ship/order file"), rev: 4, orders, ...over });
  };
  beforeEach(() => {
    vi.useFakeTimers();
    sent = [];
    draft = new PlanDraftStore((command) => sent.push(command));
  });
  afterEach(() => vi.useRealTimers());

  const RUN = ["+ship/order buy metals 20 max=210 short=hold", "+ship/order depart stickney", "+ship/order sell metals all min=250"];

  it("asks first what a plan would spend, and files all of it on the second press, for the plan and the port that it was made for", () => {
    draft.start("Metals", RUN);
    expect(sent).toEqual(["+ship/order check buy metals 20 short=hold max=210; depart stickney; sell metals all min=250"]);
    draft.file();
    expect(sent).toHaveLength(1);
    answer();
    expect([draft.state, draft.canFile, draft.words]).toEqual(["checked", true, "The buys spend 1000.00cr at most."]);
    draft.file();
    draft.file();
    expect(sent.slice(1)).toEqual(["+ship/order file rev=4 from=stickney buy metals 20 short=hold max=210; depart stickney; sell metals all min=250"]);
    answer();
    expect([draft.state, draft.words, draft.canFile]).toEqual(["filed", "Filed on the sailing plan.", false]);
  });

  it("files a plan that neither buys nor departs as soon as the check is good", () => {
    draft.start("Stop", ["+ship/order stop"]);
    answer({ act_kind: "plain", most_minor: null, from: { venue: null } });
    expect(sent).toEqual(["+ship/order check stop", "+ship/order file rev=4 stop"]);
  });

  it("holds a departure that costs nothing until the second press, and files it once", () => {
    draft.start("Leave", ["+ship/order depart ceres"]);
    answer({ act_kind: "ending", most_minor: null });
    expect(sent).toHaveLength(1);
    expect([draft.canFile, draft.words]).toEqual([true, "She leaves by herself when it is due, also while you are logged off."]);
    draft.file();
    draft.file();
    expect(sent.slice(1)).toEqual(["+ship/order file rev=4 from=stickney depart ceres"]);
  });

  it("leaves nothing behind when the tenth order is refused, and says which it is", () => {
    draft.start("Ten", Array.from({ length: 10 }, (_, index) => (index === 9 ? "+ship/order depart titan" : "+ship/order stop")));
    const orders = Array.from({ length: 10 }, (_, index) => ({
      number: index + 1, typed_text: index === 9 ? "depart titan" : "stop", refused_text: index === 9 ? "No passage leaves for that port." : null, forecast: null,
    }));
    answer({ act_kind: "plain", refused_count: 1, orders });
    expect(sent).toHaveLength(1);
    expect(draft.canFile).toBe(false);
    expect(draft.words).toBe("1 of 10 orders are refused, so none is filed.");
    expect(draft.answer?.rows[9]).toEqual({ head: "10. depart titan", note: "No passage leaves for that port.", refused: true });
  });

  it("sends the player's own limit, and asks again what the plan spends with it", () => {
    draft.start("Metals", RUN);
    answer();
    draft.setLimit(0, "180");
    expect([draft.canFile, draft.words]).toEqual([false, "Nothing is filed yet."]);
    draft.setLimit(2, "ten");
    draft.check();
    expect(sent).toHaveLength(1);
    expect(draft.words).toBe("A price limit is a whole number of credits, or nothing.");
    draft.setLimit(2, "");
    draft.check();
    expect(sent.at(-1)).toBe("+ship/order check buy metals 20 short=hold max=180; depart stickney; sell metals all");
  });

  it("does not file a plan again by itself when the answer to it was lost", () => {
    const plain = { act_kind: "plain", most_minor: null };
    draft.start("Loop", ["+ship/order stop"]);
    answer(plain);
    vi.advanceTimersByTime(PLAN_ANSWER_MS);
    draft.check();
    answer({ ...plain, rev: 5 });
    expect(sent.filter((line) => line.includes(" file "))).toHaveLength(1);
    expect(draft.words).toBe(`${words.may_be_filed} It buys nothing.`);
    // It stays said through another check, until the player files the orders after all.
    draft.check();
    answer({ ...plain, rev: 5 });
    expect([draft.canFile, draft.words.startsWith(words.may_be_filed)]).toEqual([true, true]);
    draft.file();
    answer({ rev: 6 });
    expect([sent.at(-1), draft.words]).toEqual(["+ship/order file rev=5 from=stickney stop", "Filed on the sailing plan."]);
  });

  it.each(["the answer was lost", "no answer came yet", "the run was dropped"])("warns when a run is put there again after %s", (when) => {
    const again = (over: Row): void => {
      if (when !== "no answer came yet") vi.advanceTimersByTime(PLAN_ANSWER_MS);
      if (when === "the run was dropped") draft.close();
      draft.start("Again", RUN);
      answer(over);
    };
    draft.start("Metals", RUN);
    answer();
    draft.file();
    again({ rev: 5 });
    expect([draft.canFile, draft.words]).toEqual([true, `${words.may_be_filed} The buys spend 1000.00cr at most.`]);
    // One that buys nothing is not filed by itself then.
    again({ rev: 5, act_kind: "plain", most_minor: null });
    expect(sent.filter((line) => line.includes(" file "))).toHaveLength(1);
    // The plan is still the one that it was filed for, so nothing was filed.
    again({});
    expect(draft.words).toBe("The buys spend 1000.00cr at most.");
  });

  it("holds no lost answer against another character", () => {
    draft.start("Metals", RUN);
    answer();
    draft.file();
    draft.forget();
    draft.start("Metals", RUN);
    answer({ rev: 5 });
    expect(draft.words).toBe("The buys spend 1000.00cr at most.");
  });

  it("files it after all when the plan is still the one that it was made for", () => {
    draft.start("Loop", ["+ship/order stop"]);
    answer({ act_kind: "plain" });
    vi.advanceTimersByTime(PLAN_ANSWER_MS);
    draft.check();
    answer({ act_kind: "plain" });
    expect(sent.at(-1)).toBe("+ship/order file rev=4 from=stickney stop");
    expect(draft.state).toBe("filing");
  });

  it("takes a late answer to a plan that was filed, and none to a check", () => {
    draft.start("Metals", RUN);
    vi.advanceTimersByTime(PLAN_ANSWER_MS);
    answer();
    expect(draft.state).toBe("no_answer");
    draft.check();
    answer();
    draft.file();
    vi.advanceTimersByTime(PLAN_ANSWER_MS);
    expect(draft.state).toBe("no_answer");
    answer();
    expect([draft.state, draft.words]).toEqual(["filed", "Filed on the sailing plan."]);
  });

  it("takes no answer to another plan, and says when none came", () => {
    draft.start("Metals", RUN);
    draft.observe(frameOf("port_plan"));
    expect(draft.state).toBe("checking");
    vi.advanceTimersByTime(PLAN_ANSWER_MS);
    expect([draft.canFile, draft.words]).toEqual([false, "The game did not answer. The log has what it said."]);
    draft.check();
    answer();
    draft.close();
    expect(draft.open).toBe(false);
  });
});
