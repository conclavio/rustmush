// What the World window shows of the site builder (doc 53 unit CL.61), from the feed `build`, as
// `docs/interface/08-panel-feeds.md` describes it. The server decides what a player may do. A field that is not there
// reads as "unknown", never as zero or "no". **The brief, the questions, the findings and the names in a plan are the
// words of a player or of a model: they are shown, and nothing is read from them.** The twins are `TacSimSiteBuilder.cs`
// and the terminal's `world_desk/site_builder.rs`.

import { gateButton, type FeedParams, type GateButton } from "../stores/portFeeds.svelte";
import { whyOff, type Act } from "./squadFeeds";
import { asRow, cutLine, emptyLine, listOf, numberIn, said, UNKNOWN, type Row } from "./worldFeeds";

export const BUILD_FEED = "build";
export const BUILD_SECTIONS = ["proposals", "standing", "places"] as const;

/** One proposal whole. The list has only the start of its brief. */
export const oneProposal = (id: string): FeedParams => ({ proposal_id: Number(id) });

const STATUSES: Record<string, string> = {
  planning: "Being planned",
  needs_answers: "Needs answers",
  needs_work: "Needs work",
  ready: "Ready to build",
  capped: "At its cost cap",
  failed: "Failed",
  applied: "Built",
  withdrawn: "Withdrawn",
};

/** Whose the words are that the plan brings. */
export const WHOSE_WORDS =
  "The names in the plan, the findings and the questions are the words of the building agent, which is a model, or of a player.";

export interface ProposalCard {
  /** "" when the server did not say it. Then nothing can be done with it. */
  id: string;
  title: string;
  status: string;
  tone: "member" | "warn" | "alert" | "";
  /** What was asked for, in the words of whoever asked. */
  asked: string;
}

const tone = (status: unknown): ProposalCard["tone"] =>
  status === "ready" || status === "applied"
    ? "member"
    : status === "needs_answers" || status === "needs_work"
      ? "warn"
      : status === "failed" || status === "capped"
        ? "alert"
        : "";

/** `site.park` as the player types it. */
const kindWord = (kind: unknown): string => said(kind).replace(/^site\./, "");

function askedFor(row: Row): string {
  const pack = row["from_pack"];
  if (pack !== null && pack !== undefined) return `Asked for: ${said(asRow(pack)["id"])}@${said(asRow(pack)["version"])}, made anew`;
  const kind = row["kind"] === null ? "" : `${kindWord(row["kind"])} — `;
  return `Asked for: ${kind}${said(row["brief"])}${row["brief_truncated"] === true ? "…" : ""}`;
}

function proposalCard(row: Row): ProposalCard {
  const id = numberIn(row["id"]);
  return {
    id: id === null ? "" : String(id),
    title: `Proposal #${said(row["id"])}`,
    status: STATUSES[said(row["status"])] ?? UNKNOWN,
    tone: tone(row["status"]),
    asked: askedFor(row),
  };
}

/** Those that are still worked at come first, as the server sends them. */
export const proposalCards = (proposals: unknown): ProposalCard[] => (listOf(proposals) ?? []).map(proposalCard);

export interface QuestionCard {
  number: string;
  text: string;
  /** The answer that stands, or that there is none. */
  answer: string;
  isAnswered: boolean;
  gate: GateButton;
}

/** A list of the plan under its heading. */
export interface Told {
  title: string;
  lines: string[];
}

export interface ProposalDetail extends ProposalCard {
  /** Why it failed or needs work, and what the planning has cost. */
  lines: string[];
  told: Told[];
  /** Null when the server did not send them. */
  questions: QuestionCard[] | null;
  questionsCut: string;
  build: BuildAct;
  withdraw: BuildAct;
  feedback: GateButton;
  /** Why buttons are off, each reason once. */
  reasons: string[];
}

/** An act that ends something. It takes a second press, which says what it does. */
export interface BuildAct extends Act {
  readonly names: string;
}

function buildAct(label: string, gate: GateButton, id: number | null, verb: string, names: string): BuildAct {
  const reason = gate.disabled ? gate.reason : id === null ? "The server did not say which one it is." : null;
  const isOff = gate.disabled || id === null;
  return { offered: gate.offered, disabled: isOff, reason, label, command: isOff ? null : `+build/${verb} ${id}`, names };
}

/** The lines of a list. One that the server left out as null, or that is empty, has no heading either. */
function told(title: string, list: unknown, line: (row: unknown) => string): Told[] {
  if (list === null) return [];
  const rows = asRow(list)["rows"];
  const lines = Array.isArray(rows) ? [...rows.map(line), cutLine(list)] : [emptyLine(list, "")];
  return lines.some(Boolean) ? [{ title, lines: lines.filter(Boolean) }] : [];
}

function costLine(row: Row): string {
  const cost = numberIn(row["cost_usd"]);
  const rounds = said(row["rounds"]);
  const model = row["model"] === null ? "" : `, by ${said(row["model"])}`;
  return `Planned so far: ${rounds} ${rounds === "1" ? "call" : "calls"} for ${cost === null ? UNKNOWN : `$${cost.toFixed(2)}`}${model}.`;
}

function planOf(row: Row): Told[] {
  const pack = row["pack"];
  if (pack === null) return [{ title: "The plan", lines: ["There is none yet."] }];
  if (pack === undefined) return [{ title: "The plan", lines: [UNKNOWN] }];
  const { id, version, entries } = asRow(pack);
  return told(`The plan: ${said(id)}@${said(version)}`, entries, (row) => {
    const entry = asRow(row);
    const name = entry["name"] === null ? "" : ` — ${said(entry["name"])}`;
    return `${said(entry["kind"])} ${said(entry["id"])}${name}`;
  });
}

function findingsOf(row: Row): Told[] {
  const findings = row["findings"];
  const stops = (listOf(findings) ?? []).filter((finding) => finding["is_blocking"] === true).length;
  const title = `What the check found${stops > 0 ? `, of which ${stops} ${stops === 1 ? "stops" : "stop"} the build` : ""}`;
  return told(title, findings, (finding) => said(asRow(finding)["text"]));
}

function questionCard(row: Row): QuestionCard {
  const { answer } = row;
  return {
    number: said(row["number"]),
    text: said(row["text"]),
    answer: answer === null ? "Not answered yet." : `Your answer: ${said(answer)}`,
    isAnswered: typeof answer === "string",
    gate: gateButton(row, "can_answer"),
  };
}

/** The proposal that the request named, or null when the player has none of that number. */
export function proposalDetail(proposals: unknown): ProposalDetail | null {
  const row = listOf(proposals)?.[0];
  if (!row) return null;
  const id = numberIn(row["id"]);
  const why = row["status_text"] === null ? "" : `Why: ${said(row["status_text"])}`;
  const changes = told("What it changes of what stands", row["changes"], (change) =>
    ["change", "kind", "id"].map((key) => said(asRow(change)[key])).join(" "),
  );
  // What staff ask for has no request behind it, and no review before it.
  const isStaffs = row["request_id"] === null;
  const questions = listOf(row["questions"])?.map(questionCard) ?? null;
  const build = buildAct(
    "Build It",
    gateButton(row, "can_build"),
    id,
    "go",
    `builds proposal ${id}: the site stands at once${isStaffs ? "" : " and waits for its review"}, and you cannot withdraw it any more`,
  );
  const withdraw = buildAct(
    "Withdraw",
    gateButton(row, "can_withdraw"),
    id,
    "withdraw",
    `withdraws proposal ${id} for good${isStaffs ? "" : ", and the request behind it"}`,
  );
  const feedback = gateButton(row, "can_send_feedback");
  const box = (label: string, gate: GateButton): Act => ({ ...gate, label, command: null });
  return {
    ...proposalCard(row),
    lines: [why, costLine(row)].filter(Boolean),
    told: [...planOf(row), ...changes, ...findingsOf(row), ...told("What you told the building agent", row["feedback"], (text) => said(text))],
    questions,
    questionsCut: cutLine(row["questions"]),
    build,
    withdraw,
    feedback,
    reasons: whyOff([build, withdraw, ...(questions ?? []).map(({ gate }) => box("Answer", gate)), box("Send Feedback", feedback)]),
  };
}

// ---- The standing -------------------------------------------------------------------------------

export interface RequestCard {
  line: string;
  /** Its ticket, where the words of the reviewer are, or "". */
  ticket: string;
}

function requestCard(row: Row): RequestCard {
  const place = row["place"] === null ? "a place that is gone" : said(row["place"]);
  const ticket = numberIn(row["ticket_id"]);
  const inTicket = row["ticket_id"] === null ? "" : ` (ticket #${said(row["ticket_id"])})`;
  const because = row["reason"] === null ? "" : `: ${said(row["reason"])}`;
  const states: Record<string, string> = {
    generating: "being planned",
    proposed: `planned, in proposal #${said(row["proposal_id"])}`,
    activated: `built, and waits for its review${inTicket}`,
    needs_changes: `built, and the reviewer wants something changed${inTicket}`,
    approved: "built and approved",
    withdrawn: `withdrawn${because}`,
    struck: `struck by staff${because}`,
  };
  return {
    line: `${kindWord(row["kind"])} in ${place}: ${states[said(row["state"])] ?? UNKNOWN}`,
    ticket: ticket === null ? "" : String(ticket),
  };
}

/** How much the player may still ask for. */
export function standingLine(standing: unknown): string {
  const { cap, used, strikes } = asRow(standing);
  const none = cap === 0 ? " You can ask for nothing until staff set your cap anew." : "";
  return `Requests: ${said(used)} of ${said(cap)} in use. Strikes: ${said(strikes)}.${none}`;
}

export const requestCards = (standing: unknown): RequestCard[] =>
  (listOf(asRow(standing)["requests"]) ?? []).map(requestCard);

/** What stands under the requests: that there are none, or not all. */
export function requestsNote(standing: unknown): string {
  const requests = asRow(standing)["requests"];
  return cutLine(requests) || (requestCards(standing).length === 0 ? emptyLine(requests, "You have asked for nothing yet.") : "");
}

// ---- The places and the words that go out -------------------------------------------------------

export interface PlaceCard {
  /** The word for the command. Another place can have the same name. */
  id: string;
  name: string;
  line: string;
  gate: GateButton;
}

export const placeCards = (places: unknown): PlaceCard[] =>
  (listOf(places) ?? []).map((row) => ({
    id: typeof row["id"] === "string" ? row["id"] : "",
    name: said(row["name"]),
    line:
      `${said(row["name"])}${row["is_here"] === true ? " (you are here)" : ""}: ` +
      `${said(row["used"])} of ${said(row["allowed"])} sites taken.`,
    gate: gateButton(row, "can_place"),
  }));

/** A command is one line, and the server takes the spaces off its ends. */
const oneLine = (text: string): string => text.replace(/[\r\n]+/g, " ").trim();

/** Why these words cannot go out, or "". Nothing is cut: the server counts bytes, and so does this. */
export function tooLong(text: string, most: unknown): string {
  const bytes = new TextEncoder().encode(oneLine(text)).length;
  return typeof most === "number" && bytes > most ? `This is ${bytes} bytes long, and the game takes ${most}.` : "";
}

/** Null when the kind is not one word, or when something is missing. */
export function placeCommand(kind: string, place: string, brief: string): string | null {
  const [word, words] = [kind.trim(), oneLine(brief)];
  return /^[^\s=]+$/.test(word) && place && words ? `+build/place ${word} ${place}=${words}` : null;
}

export function answerCommand(id: string, number: string, answer: string): string | null {
  const words = oneLine(answer);
  return id && /^\d+$/.test(number) && words ? `+build/answer ${id}/${number}=${words}` : null;
}

export function feedbackCommand(id: string, text: string): string | null {
  const words = oneLine(text);
  return id && words ? `+build/feedback ${id}=${words}` : null;
}

/** The proposals with this brief. A long one has only its start in the list. */
export const proposalsWithBrief = (brief: string, proposals: unknown): string[] =>
  (listOf(proposals) ?? [])
    .filter((row) => row["brief"] === brief || (row["brief_truncated"] === true && brief.startsWith(said(row["brief"]))))
    .map((row) => said(row["id"]));

/** What went out to the one proposal: `<number>=<answer>`, or `=<feedback>`. */
export function repliesWith(words: string, proposals: unknown): string[] {
  const row = listOf(proposals)?.[0] ?? {};
  const answers = (listOf(row["questions"]) ?? [])
    .map((question) => `${said(question["number"])}=${said(question["answer"])}`)
    .filter((line) => line === words);
  const told = asRow(row["feedback"])["rows"];
  const feedback = (Array.isArray(told) ? told : []).flatMap((text, at) => (`=${said(text)}` === words ? [`feedback ${at}`] : []));
  return [...answers, ...feedback];
}
