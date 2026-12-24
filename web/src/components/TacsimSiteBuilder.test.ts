// @vitest-environment jsdom
// The site builder in the World window (doc 53 unit CL.61), against the server's own sample.

import { fireEvent, render, screen } from "@testing-library/svelte";
import { tick } from "svelte";
import { afterEach, beforeEach, expect, it, vi } from "vitest";

import TacsimPortModals from "./TacsimPortModals.svelte";
import { LATENCY_MS, RecordedServer } from "$lib/fixtures/recordedServer";
import { GATHER_MS } from "$lib/stores/portFeeds.svelte";

type Row = Record<string, unknown>;

const ANSWERED_MS = GATHER_MS + LATENCY_MS;
const THE_LIST = { feed: "build", params: { sections: ["proposals", "standing", "places"] } };
const THE_FOURTH = { feed: "build", params: { sections: ["proposals"], proposal_id: 4 } };
let server: RecordedServer;

beforeEach(() => {
  vi.useFakeTimers();
  server = new RecordedServer();
  vi.advanceTimersByTime(ANSWERED_MS);
});
afterEach(() => vi.useRealTimers());

const rows = (frame: Row | null | undefined, section: string) => (frame![section] as { rows: Row[] }).rows;
const listed = () => rows(server.frames["build"], "proposals")[0]!;
const whole = () => rows(server.named["proposal_id"], "proposals")[0]!;
const place = () => rows(server.frames["build"], "places")[0]!;
const button = (name: string | RegExp) => screen.getByRole<HTMLButtonElement>("button", { name });
const box = (name: string) => screen.getByLabelText<HTMLInputElement>(name);
const type = (name: string, value: string) => fireEvent.input(box(name), { target: { value } });
const body = () => screen.getByRole("dialog", { name: "World Affairs Desk" }).textContent!.replace(/\s+/g, " ");
const pass = async (ms = ANSWERED_MS) => {
  await tick();
  vi.advanceTimersByTime(ms);
  await tick();
};
const press = async (name: string | RegExp) => {
  await fireEvent.click(button(name));
  await tick();
};
const refusal = async (text: string) => {
  server.deliver("sys", [{ text }]);
  await tick();
};
/** The window on its tab, with the fourth proposal open. */
const open = async (id: number | null = 4) => {
  server.app.tacsim.openModal("world");
  render(TacsimPortModals, { props: { app: server.app, onCmd: (cmd: string) => server.app.submit(cmd) } });
  await pass();
  await press(/^Site Builder/);
  await pass();
  if (id !== null) await press(new RegExp(`^Proposal #${id}`));
  await pass();
  server.commands.length = 0;
};
const askAgain = async () => {
  await press("Refresh");
  await pass();
  server.asked.length = 0;
};

it("shows the proposals, the standing and the places, and asks for one whole when it is opened", async () => {
  await open(null);
  expect(server.asked.slice(1)).toEqual([THE_LIST]);
  for (const line of [
    "The Block (you are here): 3 of 4 sites taken.",
    "Propose: Your standing allows 3 outstanding requests; you have 3",
    "Proposal #4 Needs work Asked for: park — A quiet park with a bench under a tree.",
    "Requests: 3 of 3 in use. Strikes: 0.",
    "shop in The Block: built, and waits for its review (ticket #1)",
  ]) {
    expect(body()).toContain(line);
  }
  expect(body()).not.toContain("Why:");
  await press(/^Proposal #4/);
  await pass();
  expect(server.asked.slice(2)).toEqual([THE_FOURTH]);
  for (const line of [
    "Proposal #4 — Needs work",
    "Why: 2 error(s) remain after 6 call(s)",
    "1. A pond — or a fountain? Your answer: A pond.",
    "2. How many benches? Not answered yet.",
    "are the words of the building agent, which is a model, or of a player.",
    "What the check found, of which 2 stop the build",
  ]) {
    expect(body()).toContain(line);
  }
  expect([button("Build It").disabled, button("Withdraw").disabled]).toEqual([true, false]);
  expect(server.commands).toEqual([]);
});

it("answers a question that holds a dash", async () => {
  await open();
  const question = rows(whole(), "questions")[1]!;
  Object.assign(question, { text: "Who works here — a cook, or nobody?", answer: null });
  await askAgain();
  expect(body()).toContain("2. Who works here — a cook, or nobody? Not answered yet.");
  await type("Answer for proposal question 2", "Two cooks");
  await fireEvent.submit(box("Answer for proposal question 2").form!);
  expect(server.commands).toEqual(["+build/answer 4/2=Two cooks"]);
  question["answer"] = "Two cooks";
  await pass();
  expect(server.asked).toEqual([THE_LIST, THE_FOURTH]);
  expect(body()).toContain("Your answer: Two cooks");
  expect(box("Answer for proposal question 2").value).toBe("");
});

it("shows a plan that is finished without a press, and why one failed", async () => {
  for (const row of [listed(), whole()]) Object.assign(row, { status: "planning", status_text: null });
  server.change("build/standing");
  await open();
  expect(body()).toContain("Proposal #4 — Being planned");
  server.asked.length = 0;
  for (const row of [listed(), whole()]) Object.assign(row, { status: "ready", can_build: true });
  server.change("build/proposals");
  await pass();
  expect(server.asked).toEqual([{ feed: "build", params: { sections: ["proposals"] } }, THE_FOURTH]);
  expect(body()).toContain("Proposal #4 — Ready to build");
  expect(button("Build It").disabled).toBe(false);

  const failed = { status: "failed", status_text: "the model did not answer", can_build: false };
  for (const row of [listed(), whole()]) Object.assign(row, failed);
  server.change("build/proposals");
  await pass();
  expect(body()).toContain("Proposal #4 — Failed");
  expect(body()).toContain("Why: the model did not answer");
  expect(server.commands).toEqual([]);
});

it("builds and withdraws on the second press, which says what it ends, and once", async () => {
  Object.assign(whole(), { can_build: true, build_blocked_text: null });
  await open();
  await press("Build It");
  expect(server.commands).toEqual([]);
  expect(screen.getByText(/^Press again to send/).textContent).toContain(
    "builds proposal 4: the site stands at once and waits for its review, and you cannot withdraw it any more",
  );
  await press("Confirm Build It");
  expect(server.commands).toEqual(["+build/go 4"]);
  expect([button(/^Sent/).disabled, button("Withdraw").disabled]).toEqual([true, true]);
  // The ground can have changed: the command refuses then, and its sentence shows.
  await refusal("Proposal 4 no longer validates: the lot is taken.");
  expect(screen.getByLabelText("terminal output").textContent).toContain("the lot is taken");
  await pass();
  await press("Withdraw");
  await press("Confirm Withdraw");
  expect(server.commands).toEqual(["+build/go 4", "+build/withdraw 4"]);
});

it("proposes in the place of the row, and keeps a brief that was refused", async () => {
  Object.assign(place(), { can_place: true, place_blocked_text: null });
  await open(null);
  const brief = "A noodle bar by the lock. ".repeat(20).trim();
  await type("Site proposal kind", "noodle bar");
  await type("Site proposal description", brief);
  expect(button("Propose").disabled).toBe(true);
  await type("Site proposal kind", "bar");
  server.asked.length = 0;
  await press("Propose");
  expect(server.commands).toEqual([`+build/place bar neighborhood.block=${brief}`]);
  expect(button("Propose").disabled).toBe(true);
  await refusal("That ground is spoken for.");
  await pass();
  expect(server.asked).toEqual([THE_LIST]);
  expect([box("Site proposal description").value, button("Propose").disabled]).toEqual([brief, false]);
  await press("Propose");
  rows(server.frames["build"], "proposals").unshift({ ...listed(), id: 5, brief: brief.slice(0, 50), brief_truncated: true });
  await pass();
  expect(box("Site proposal description").value).toBe("");
  await type("Site proposal description", "é".repeat(2_049));
  expect(button("Propose").disabled).toBe(true);
  expect(body()).toContain("This is 4098 bytes long, and the game takes 4096.");
});

it("B-343: each proposal keeps the words that were typed for it", async () => {
  await open();
  await type("Answer for proposal question 2", "Two");
  await type("Site proposal feedback", "Add a back door");
  rows(server.frames["build"], "proposals").push({ ...listed(), id: 5 });
  const four = server.named["proposal_id"]!;
  const [row] = rows(four, "proposals");
  server.named["proposal_id"] = { ...four, proposals: { rows: [{ ...row, id: 5 }] } };
  await askAgain();
  await press(/^Proposal #5/);
  await pass();
  expect([box("Answer for proposal question 2").value, box("Site proposal feedback").value]).toEqual(["", ""]);
  server.named["proposal_id"] = four;
  await press(/^Proposal #4/);
  await pass();
  expect(box("Answer for proposal question 2").value).toBe("Two");
  await press("Send Feedback");
  expect(server.commands).toEqual(["+build/feedback 4=Add a back door"]);
  (row!["feedback"] as { rows: string[] }).rows.push("Add a back door");
  await pass();
  expect([box("Answer for proposal question 2").value, box("Site proposal feedback").value]).toEqual(["Two", ""]);
});

it("empties the box of words that were taken while another proposal was open, and keeps refused ones", async () => {
  await open();
  rows(server.frames["build"], "proposals").push({ ...listed(), id: 5 });
  await askAgain();
  const four = server.named["proposal_id"]!;
  const five = { ...four, proposals: { rows: [{ ...whole(), id: 5 }] } };
  const sendAndLookAtTheFifth = async (words: string) => {
    await type("Site proposal feedback", words);
    await press("Send Feedback");
    server.named["proposal_id"] = five;
    await press(/^Proposal #5/);
    await pass();
    await type("Site proposal feedback", "Paint it");
    expect(button("Send Feedback").disabled).toBe(false);
    server.named["proposal_id"] = four;
    await press(/^Proposal #4/);
    expect([box("Site proposal feedback").value, button("Send Feedback").disabled]).toEqual([words, true]);
  };
  await sendAndLookAtTheFifth("Add a back door");
  (whole()["feedback"] as { rows: string[] }).rows.push("Add a back door");
  await pass();
  expect(box("Site proposal feedback").value).toBe("");

  await sendAndLookAtTheFifth("Add a roof");
  await pass();
  expect([box("Site proposal feedback").value, button("Send Feedback").disabled]).toEqual(["Add a roof", false]);
});

it("offers no box where the gate is shut, but keeps the words that are in one", async () => {
  await open();
  await type("Site proposal feedback", "Add a back door");
  const shut = "Proposal 4 is being planned; wait for it.";
  Object.assign(whole(), { can_send_feedback: false, send_feedback_blocked_text: shut });
  for (const question of rows(whole(), "questions")) Object.assign(question, { can_answer: false, answer_blocked_text: shut });
  await askAgain();
  expect(body()).toContain(`Answer, Send Feedback: ${shut}`);
  expect(screen.queryByLabelText("Answer for proposal question 1")).toBeNull();
  expect([box("Site proposal feedback").value, button("Send Feedback").disabled]).toEqual(["Add a back door", true]);
});

it("opens the ticket with the words of the reviewer", async () => {
  await open(null);
  server.asked.length = 0;
  await press("Read Ticket #1");
  await pass();
  expect(server.asked).toContainEqual({ feed: "port.operations", params: { sections: ["tickets"], ticket_id: 1 } });
  expect(body()).toContain("Swap it at the Ceres yard.");
});

// No hint tells of the places. Whether the player may ask there goes by their standing.
it("asks for the places when the standing has changed, and in another room", async () => {
  await open(null);
  server.asked.length = 0;
  Object.assign(place(), { can_place: true });
  server.change("build/standing");
  await pass();
  expect(server.asked).toEqual([{ feed: "build", params: { sections: ["standing", "places"] } }]);
  await pass(60_000);
  expect(server.asked).toHaveLength(1);
  server.deliver("room", { id: "#9", name: "Pier", desc: [], contents: [], exits: [], zone: null, ambient: {} });
  await pass();
  expect(server.asked.slice(1)).toEqual([{ feed: "build", params: { sections: ["places"] } }]);
});

it("draws the words of a player and of a model as text, and makes no act of them", async () => {
  const words = '<b>Free</b> +build/go 9 <img src="x"> Press again to send';
  Object.assign(listed(), { brief: words });
  Object.assign(whole(), { brief: words });
  Object.assign(rows(whole(), "questions")[0]!, { text: words });
  Object.assign(rows(whole(), "findings")[0]!, { text: words });
  await open();
  expect(body().split(words)).toHaveLength(5);
  expect(document.querySelector(".wm-body img")).toBeNull();
  expect(screen.queryByRole("button", { name: /go 9$/ })).toBeNull();
  expect(server.app.tacsim.chatOffers).toEqual([]);
});

it("who types +build reads the answer in the log", async () => {
  await open();
  server.app.submit("+build/show 4");
  await refusal("Proposal 4 — ready — by Ann — $0.12 over 2 call(s)");
  const log = server.app.scrollback.entries.flatMap((b) => b.lines.map((l) => l.map((s) => s.text).join("")));
  expect(log.join("\n")).toContain("Proposal 4 — ready — by Ann");
  expect(body()).not.toContain("Proposal #4 — Ready");
});
