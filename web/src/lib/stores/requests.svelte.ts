// Server-initiated interaction (interface plan I10, D-I-21): the pending
// `Request` events the server has posed, the one whose time ends first in
// front. The server owns the effect; the client only reports the viewer's
// choice by the request id, or lets the request expire (the server applies its
// own default). This store holds them; `GameApp.respond` sends the answer and
// removes it.
//
// Nothing answers a question but the player, and nothing takes one away but an
// answer, its time, a new run of the server and another character. A new
// connection does not: the server sends no question again that this client has
// had. Unity's twin is `TacSimQuestions`.

import { isTextField } from "../keys";
import type { RequestKind, RequestOption, RespondChoice, RichText } from "../proto";
import { plainText } from "../render";

/** The most options a Choice request renders; mirrors the server's
 * `MAX_REQUEST_OPTIONS` (a Rust const, not a ts-rs type). */
export const MAX_REQUEST_OPTIONS = 32;

/** The most bytes of a written answer that the server takes: `MAX_REQUEST_TEXT_BYTES`, a Rust const too. It drops a longer one, and says nothing. */
const MOST_TEXT_BYTES = 2_048;

/** Whether the server would take the words of an answer. */
export const answerFits = (words: string): boolean => new TextEncoder().encode(words).length <= MOST_TEXT_BYTES;

/** The most answers that go out once more on a new connection. */
const MOST_ANSWERED = 8;

/** One pending server request. */
export interface PendingRequest {
  id: number;
  epoch: string;
  kind: RequestKind;
  prompt: RichText;
  options: RequestOption[];
  /** Unix ms when it expires, or `null` for the server's default. */
  deadlineMs: number | null;
  /** What the player has written to it so far. It stays while the question waits. */
  draft: string;
}

/** What went out for a question, for {@link RequestStore.unheard}. */
export interface SentAnswer {
  id: number;
  epoch: string;
  choice: RespondChoice;
  deadlineMs: number | null;
}

/** The player writes in a field now. */
const isTyping = (): boolean => typeof document !== "undefined" && isTextField(document.activeElement);

const byEnd = (a: PendingRequest, b: PendingRequest): number =>
  (a.deadlineMs ?? Number.MAX_SAFE_INTEGER) - (b.deadlineMs ?? Number.MAX_SAFE_INTEGER) || a.id - b.id;

/** `12 min left`, rounded down, so that nobody counts on more than there is. Empty for a question without an end. */
export function requestTimeLeft(deadlineMs: number | null, nowMs: number): string {
  if (deadlineMs === null) return "";
  const mins = Math.floor((deadlineMs - nowMs) / 60_000);
  if (mins < 1) return "under 1 min left";
  if (mins < 60) return `${mins} min left`;
  const hours = Math.floor(mins / 60);
  if (hours < 3) return `${hours} h ${String(mins % 60).padStart(2, "0")} min left`;
  return hours < 48 ? `${hours} h left` : `${Math.floor(hours / 24)} days left`;
}

function isObj(v: unknown): v is Record<string, unknown> {
  return typeof v === "object" && v !== null && !Array.isArray(v);
}

const KINDS: readonly RequestKind[] = ["confirm", "choice", "target", "text"];

/** Parse a `request` envelope's payload into a `PendingRequest`, or `null`
 * when it is malformed (options clamped to the cap). */
export function parseRequest(d: unknown): PendingRequest | null {
  if (!isObj(d) || typeof d.id !== "number" || typeof d.kind !== "string") {
    return null;
  }
  const kind = KINDS.find((k) => k === d.kind);
  if (!kind || !Array.isArray(d.prompt)) {
    return null;
  }
  const options: RequestOption[] = Array.isArray(d.options)
    ? d.options
        .flatMap((o) =>
          isObj(o) && typeof o.id === "string" && typeof o.label === "string"
            ? [{ id: o.id, label: o.label }]
            : [],
        )
        .slice(0, MAX_REQUEST_OPTIONS)
    : [];
  return {
    id: d.id,
    epoch: typeof d.epoch === "string" ? d.epoch : "",
    kind,
    prompt: d.prompt as RichText,
    options,
    deadlineMs: typeof d.deadline_ms === "number" ? d.deadline_ms : null,
    draft: "",
  };
}

export class RequestStore {
  /** All that wait, also the open one. */
  pending = $state<PendingRequest[]>([]);
  #openId = $state<number | null>(null);
  #answered: SentAnswer[] = [];
  #owner: string | null = null;

  /** `now` is the clock of the server, in Unix milliseconds. `onOver` hears the words of each question whose time was up. */
  constructor(
    readonly now: () => number = Date.now,
    private onOver: (prompt: string) => void = () => {},
  ) {}

  /** The one whose time ends first. */
  get current(): PendingRequest | null {
    return this.pending[0] ?? null;
  }

  /** The question that the player looks at, or null while all of them wait on the card. */
  get open(): PendingRequest | null {
    return this.pending.find((r) => r.id === this.#openId) ?? null;
  }

  /** Those on the card. */
  get waiting(): PendingRequest[] {
    return this.pending.filter((r) => r.id !== this.#openId);
  }

  /** Take in a parsed request; a duplicate id replaces the old one, for it is
   * the same ask restated (D-I-29): it stays open or waiting, and keeps what
   * the player wrote. An epoch change drops all of the old run of the server.
   * A new one opens by itself, unless another is open or the player is typing:
   * then it waits, and takes no focus. */
  push(d: unknown): boolean {
    const req = parseRequest(d);
    if (!req) {
      return false;
    }
    const rest = this.pending.filter((r) => r.epoch === req.epoch);
    // Numbers begin again with a run of the server, and another question never takes the place of the open one.
    if (rest.length < this.pending.length) this.#openId = null;
    const same = rest.find((r) => r.id === req.id);
    if (same) req.draft = same.draft;
    this.pending = [...rest.filter((r) => r.id !== req.id), req].sort(byEnd);
    this.#answered = this.#answered.filter((sent) => sent.epoch === req.epoch);
    if (!this.open) this.#openId = same || isTyping() ? null : req.id;
    return true;
  }

  /** The player wants to answer this one. */
  show(id: number): void {
    this.#openId = id;
  }

  /** Puts the open question back on its card. Nothing is sent. */
  setAside(): void {
    this.#openId = null;
  }

  /** Keeps what the player writes. */
  write(id: number, words: string): void {
    const req = this.pending.find((r) => r.id === id);
    if (req) req.draft = words;
  }

  /** An answer went out: the next question that waits opens. */
  answered(id: number, choice: RespondChoice): void {
    const req = this.pending.find((r) => r.id === id);
    if (!req) return;
    this.#answered = [...this.#answered, { id, epoch: req.epoch, choice, deadlineMs: req.deadlineMs }].slice(-MOST_ANSWERED);
    this.remove(id);
    this.#openId = this.current?.id ?? null;
  }

  /**
   * The last answers, for a new connection. A socket can be dead for a while before the browser knows it. What was answered
   * then is lost, and nobody says so. The server takes none for a question that is closed.
   */
  get unheard(): SentAnswer[] {
    const now = this.now();
    // Without an epoch nobody can tell whether the number is still that of the same question.
    return this.#answered.filter((sent) => sent.epoch !== "" && (sent.deadlineMs === null || sent.deadlineMs > now));
  }

  /** Remove the request with `id`. */
  remove(id: number): void {
    this.pending = this.pending.filter((r) => r.id !== id);
  }

  /** Drop every request whose deadline has passed; the server applies its
   * own default for each and says nothing. Returns the ids dropped. */
  expireDue(now = this.now()): number[] {
    const due = this.pending.filter((r) => r.deadlineMs !== null && r.deadlineMs <= now);
    if (due.length > 0) {
      const ids = new Set(due.map((r) => r.id));
      this.pending = this.pending.filter((r) => !ids.has(r.id));
      for (const r of due) this.onOver(plainText(r.prompt));
    }
    return due.map((r) => r.id);
  }

  /** Says who plays. Another account or character has no part in the old questions, and the same one keeps them. */
  playedBy(owner: string): void {
    if (this.#owner !== null && this.#owner !== owner) this.clear();
    this.#owner = owner;
  }

  clear(): void {
    this.pending = [];
    this.#openId = null;
    this.#answered = [];
  }
}
