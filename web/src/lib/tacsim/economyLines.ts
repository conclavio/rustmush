// The economy code that loads with the login page: the folds that `stores/tacsim.svelte.ts` runs on each
// line that arrives, and what the chart, quarry and deck screens read. The rest is `economy.ts`, which
// comes with the windows over the scene (doc 53 unit CL.15, B-135). Nothing here may import from it.

import { isValidSurfacePlanAddress } from "../quarry";

export function isValidHullDbref(hullRef: string | null | undefined): boolean {
  return typeof hullRef === "string" && /^#\d+$/.test(hullRef.trim());
}

const AUTHORITATIVE_BATCH_CMD_RE =
  /^(?:\+market\/(?:buy|sell|accept|withdraw)|\+(?:works|yard)\/(?:deliver|collect)|\+claim\/renew|@inv\/move)\b/i;
const SAILING_ORDER_CMD_RE = /^\+ship\/order\s+(?:buy|sell|depart|await|stop)\b/i;
/** `ORDER_FILED` in `crates/tacsim/src/port/orders.rs`: the server's answer to one filed order. */
const SAILING_ORDER_FILED_RE = /^Order \d+ filed: /;
const BATCH_QUEUED_RE = /^queued\.?$/i;
const BATCH_DONE_RE = /^done\.?$/i;
/** `BID_WITHDRAWN` in `crates/mush-market/src/seller.rs`. A withdrawn bid stages nothing, so no "Queued." follows. */
const BATCH_BID_WITHDRAWN_RE = /^Withdrew bid #\d+;/;
/** `collect` in `crates/tacsim/src/port/works.rs`: the order is done, and it stages nothing, so no "Queued." follows. */
const WORKS_ESCROW_EMPTY_RE = /^Order \d+ is closed; its escrow was empty\.$/;
const BATCH_REFUSAL_RE =
  /(?:your earlier action is still committing|too many commands|doing that too fast|too many actions are committing|still settling|insufficient|not enough|no room|cannot\b|refused|usage:|no such\b|that order\b|that hold\b|you have no\b|is already\b|not docked|expired\b|closed\b|not found\b|not allowed\b|permission denied|error:|could not\b|failed\b)/i;
const BATCH_NOISE_RE = /^(?:>\s|\S+\s+(?:says|whispers|pages),|\S+\s+(?:arrives|leaves)\b)/i;

export type BatchObserveOutcome = "ignored" | "queued" | "advanced" | "completed" | "aborted";

export function isAuthoritativeBatchCommand(cmd: string): boolean {
  return AUTHORITATIVE_BATCH_CMD_RE.test((cmd ?? "").trim());
}

export function isBatchServerRefusalLine(line: string): boolean {
  return BATCH_REFUSAL_RE.test((line ?? "").trim());
}

/**
 * Review B-86 / B-150 / B-172: Commit-paced sequential command queue for multi-command
 * authoritative batch buttons.
 *
 * Server lifecycle (`crates/mush-core/src/engine.rs:5342-5375`, `world_task.rs:2835-2837, 4969`):
 * - Synchronous handler output and `"Queued."` arrive BEFORE `authoritative_submits` clears.
 * - `"Done."` (or a post-`"Queued."` provider summary) confirms commit and releases the slot.
 * - Refusals abort the remaining queue instead of firing dependent/paid commands blindly.
 * - A per-step watchdog timeout guarantees `#inFlight` can never wedge permanently.
 */
export class SequentialBatchDispatcher {
  #queue: string[] = [];
  #inFlight = false;
  #currentCmd = "";
  #currentIsAuthoritative = false;
  #seenQueued = false;
  #sendFn: ((cmd: string) => void) | null = null;
  #onCompleteQueue: Array<() => void> = [];
  #onAbortFn: ((reason: string, droppedCount: number) => void) | null = null;
  #watchdog: ReturnType<typeof setTimeout> | null = null;
  #stepTimeoutMs: number;
  #onBusy: (busy: boolean) => void;

  /** `onBusy` hears when a run begins to go out, and when it is over: sent, stopped or dropped. */
  constructor(stepTimeoutMs = 8_000, onBusy: (busy: boolean) => void = () => {}) {
    this.#stepTimeoutMs = Math.max(0, Math.trunc(stepTimeoutMs));
    this.#onBusy = onBusy;
  }

  get pendingCount(): number {
    return this.#queue.length;
  }

  get isInFlight(): boolean {
    return this.#inFlight;
  }

  get currentCommand(): string {
    return this.#currentCmd;
  }

  get seenQueued(): boolean {
    return this.#seenQueued;
  }

  enqueue(
    commands: readonly string[],
    send: (cmd: string) => void,
    onComplete?: () => void,
    onAbort?: (reason: string, droppedCount: number) => void,
  ): number {
    const clean = commands.map((c) => c.trim()).filter((c) => c.length > 0);
    if (clean.length === 0) return 0;
    this.#sendFn = send;
    if (onComplete) this.#onCompleteQueue.push(onComplete);
    if (onAbort) this.#onAbortFn = onAbort;
    this.#queue.push(...clean);
    this.#onBusy(true);
    if (!this.#inFlight) {
      this.#dispatchNext();
    }
    return clean.length;
  }

  observeServerLine(line: string, isError = false): BatchObserveOutcome {
    if (!this.#inFlight) return "ignored";
    const trimmed = (line ?? "").trim();
    if (!trimmed) return "ignored";
    if (!isError && BATCH_NOISE_RE.test(trimmed)) return "ignored";

    if (WORKS_ESCROW_EMPTY_RE.test(trimmed)) return this.#finishCurrentAndAdvance();
    if (isError || isBatchServerRefusalLine(trimmed)) {
      return this.#abort(trimmed);
    }

    if (BATCH_QUEUED_RE.test(trimmed)) {
      this.#seenQueued = true;
      return "queued";
    }

    if (this.#currentIsAuthoritative) {
      if (BATCH_DONE_RE.test(trimmed) || this.#seenQueued || BATCH_BID_WITHDRAWN_RE.test(trimmed)) {
        return this.#finishCurrentAndAdvance();
      }
      // Pre-Queued synchronous handler info line: keep waiting for `"Queued."` -> `"Done."`.
      return "ignored";
    }

    // Any other line can arrive first, and the next order must wait for this one's answer.
    if (SAILING_ORDER_CMD_RE.test(this.#currentCmd) && !SAILING_ORDER_FILED_RE.test(trimmed)) return "ignored";

    return this.#finishCurrentAndAdvance();
  }

  onReceipt(line?: string, isError = false): boolean {
    if (!this.#inFlight) return false;
    if (typeof line === "string") {
      const outcome = this.observeServerLine(line, isError);
      return outcome === "advanced";
    }
    return this.#finishCurrentAndAdvance() === "advanced";
  }

  /** Drops the run, and gives the number of commands that were not sent. */
  clear(): number {
    this.#clearWatchdog();
    const dropped = this.#queue.splice(0).length;
    this.#onBusy(false);
    this.#inFlight = false;
    this.#currentCmd = "";
    this.#currentIsAuthoritative = false;
    this.#seenQueued = false;
    this.#onCompleteQueue.length = 0;
    this.#onAbortFn = null;
    return dropped;
  }

  #finishCurrentAndAdvance(): "advanced" | "completed" {
    this.#clearWatchdog();
    this.#inFlight = false;
    this.#currentCmd = "";
    this.#currentIsAuthoritative = false;
    this.#seenQueued = false;
    return this.#dispatchNext() ? "advanced" : "completed";
  }

  #abort(reason: string): "aborted" {
    this.#clearWatchdog();
    const dropped = this.#queue.length;
    const onAbort = this.#onAbortFn;
    this.#onBusy(false);
    this.#queue.length = 0;
    this.#inFlight = false;
    this.#currentCmd = "";
    this.#currentIsAuthoritative = false;
    this.#seenQueued = false;
    this.#onCompleteQueue.length = 0;
    this.#onAbortFn = null;
    onAbort?.(reason, dropped);
    return "aborted";
  }

  #clearWatchdog(): void {
    if (this.#watchdog !== null) {
      clearTimeout(this.#watchdog);
      this.#watchdog = null;
    }
  }

  #armWatchdog(): void {
    this.#clearWatchdog();
    if (this.#stepTimeoutMs <= 0) return;
    const timer = setTimeout(() => {
      this.#watchdog = null;
      if (this.#inFlight) {
        this.#abort("Batch command timed out waiting for server confirmation.");
      }
    }, this.#stepTimeoutMs);
    if (typeof timer === "object" && timer !== null && "unref" in timer) {
      (timer as { unref?: () => void }).unref?.();
    }
    this.#watchdog = timer;
  }

  #dispatchNext(): boolean {
    if (this.#queue.length === 0) {
      const callbacks = this.#onCompleteQueue.splice(0, this.#onCompleteQueue.length);
      this.#onBusy(false);
      this.#onAbortFn = null;
      for (const done of callbacks) {
        done();
      }
      return false;
    }
    const next = this.#queue.shift()!;
    this.#inFlight = true;
    this.#currentCmd = next;
    this.#currentIsAuthoritative = isAuthoritativeBatchCommand(next);
    this.#seenQueued = false;
    this.#armWatchdog();
    this.#sendFn?.(next);
    return true;
  }
}

// ── Wave OB: Surface Mining Depth, Stealth Sounding, Route Plan Builder, Mind-Sealed Launch, Field Recovery & Claim Contestation ──

export type SurfaceFieldRecoveryAction = "tow" | "release" | "load" | "pickup" | "scrap";
export type SurfaceRigPosture = "" | "return" | "guard" | "hold";

function normalizeRigSlot(slot: number | null | undefined): number {
  return typeof slot === "number" && Number.isFinite(slot) && slot >= 1 ? Math.trunc(slot) : 1;
}

/** Wave OB: `+tv/<n> sound quiet[ go]` — stealth quarter-field sounding heard by nobody. */
export function formatSurfaceQuietSoundCommand(rigSlot: number | null | undefined, confirm: boolean): string {
  const n = normalizeRigSlot(rigSlot);
  return confirm ? `+tv/${n} sound quiet go` : `+tv/${n} sound quiet`;
}

/** Wave OB: `+tv/quiet on|off` — mute or unmute site-wide sounding thumps from other rigs. */
export function formatSurfaceQuietAlertsCommand(mute: boolean): string {
  return mute ? "+tv/quiet on" : "+tv/quiet off";
}

/** Wave OB: `+tv/<n> mine [family] [cycles 1..8] [go]` — targeted multi-cycle pocket extraction. */
export function formatSurfaceTargetedMineCommand(
  rigSlot: number | null | undefined,
  family: string,
  cycles: number | null,
  confirm: boolean,
): string {
  const n = normalizeRigSlot(rigSlot);
  const parts: string[] = [`+tv/${n} mine`];
  const fam = family.trim().toLowerCase().replace(/[^a-z0-9_]/g, "");
  if (fam && fam !== "auto" && fam !== "all") parts.push(fam);
  if (cycles !== null && Number.isFinite(cycles)) {
    const clamped = Math.max(1, Math.min(8, Math.trunc(cycles)));
    parts.push(String(clamped));
  }
  if (confirm) parts.push("go");
  return parts.join(" ");
}

/**
 * Wave OB: `+tv/<n> plan <targets> [family=<good>] [go]` — multi-pocket/block route plan.
 * One field name in the list would make the server refuse all of it, so only addresses go in.
 */
export function formatSurfaceRoutePlanCommand(
  rigSlot: number | null | undefined,
  targets: readonly string[],
  family: string,
  confirm: boolean,
): string {
  const n = normalizeRigSlot(rigSlot);
  const cleanTargets: string[] = [];
  const seen = new Set<string>();
  for (const raw of targets) {
    const tok = raw.trim().toUpperCase();
    if (!isValidSurfacePlanAddress(tok) || seen.has(tok)) continue;
    seen.add(tok);
    cleanTargets.push(tok);
  }
  if (cleanTargets.length === 0) return "";
  const parts: string[] = [`+tv/${n} plan`, cleanTargets.join(",")];
  const fam = family.trim().toLowerCase().replace(/[^a-z0-9_]/g, "");
  if (fam && fam !== "auto" && fam !== "all") parts.push(`family=${fam}`);
  if (confirm) parts.push("go");
  return parts.join(" ");
}

/** Wave OB: `+tv/<n> plan show` — inspect the rig's active unattended mining plan. */
export function formatSurfacePlanShowCommand(rigSlot: number | null | undefined): string {
  return `+tv/${normalizeRigSlot(rigSlot)} plan show`;
}

/** Wave OB: `+tv/<n> launch [mind=<mind>] [org=<org>] [go]` — seal a filed/draft mind on launch. */
export function formatSurfaceMindLaunchCommand(
  rigSlot: number | null | undefined,
  mindRef: string,
  orgName: string,
  confirm: boolean,
): string | null {
  const n = normalizeRigSlot(rigSlot);
  // The organization holds the license of the mind, so without a mind the server takes none.
  if (!mindRef.trim()) return `+tv/${n} launch${confirm ? " go" : ""}`;
  return formatTvLaunchMindCommand(n, mindRef, orgName, confirm);
}

/** Wave OB: `+tv/<n> posture [return|guard|hold]` — unattended rig autonomy posture. */
export function formatSurfacePostureCommand(
  rigSlot: number | null | undefined,
  posture: SurfaceRigPosture,
): string {
  const n = normalizeRigSlot(rigSlot);
  return posture ? `+tv/${n} posture ${posture}` : `+tv/${n} posture`;
}

/** Wave OB: `+tv/<n>/permissions [go]` — inspect or request operational loan permissions for leased rig. */
export function formatSurfacePermissionsCommand(
  rigSlot: number | null | undefined,
  confirm: boolean,
): string {
  const n = normalizeRigSlot(rigSlot);
  return confirm ? `+tv/${n}/permissions go` : `+tv/${n}/permissions`;
}

/** Wave OB: `+tv/forget <site|body> [go]` — strike readings from a full body chart. */
export function formatSurfaceForgetCommand(siteOrBody: string, confirm: boolean): string {
  const clean = siteOrBody.trim();
  if (!clean) return "";
  return confirm ? `+tv/forget ${clean} go` : `+tv/forget ${clean}`;
}

/** Wave OB: `+tv/<n> tow|release|load|pickup|scrap [target] [go]` — surface field recovery operations. */
export function formatSurfaceFieldRecoveryCommand(
  rigSlot: number | null | undefined,
  action: SurfaceFieldRecoveryAction,
  targetRef: string,
  confirm: boolean,
): string {
  const n = normalizeRigSlot(rigSlot);
  const rawTarget = targetRef.trim();
  const parts: string[] = [`+tv/${n} ${action}`];
  if (action === "tow" && rawTarget) {
    parts.push(/^\d+$/.test(rawTarget) ? `#${rawTarget}` : rawTarget);
  } else if ((action === "pickup" || action === "scrap") && rawTarget) {
    const objNum = rawTarget.replace(/^#/, "");
    if (/^\d+$/.test(objNum)) parts.push(objNum);
  }
  if (confirm) parts.push("go");
  return parts.join(" ");
}

export function normalizeTvSlot(slot: number): number | null {
  if (!Number.isFinite(slot)) return null;
  const n = Math.trunc(slot);
  return n >= 1 && n <= 4 ? n : null;
}

export function formatTvLaunchMindCommand(
  slot: number,
  mindSpec: string,
  orgName?: string | null,
  commit = false,
): string | null {
  const n = normalizeTvSlot(slot);
  if (n === null) return null;
  const rawMind = (mindSpec ?? "").trim();
  if (!rawMind || /[\r\n\s=]/.test(rawMind)) return null;
  let mindToken: string;
  if (/^(?:filed|draft):/i.test(rawMind)) {
    const colon = rawMind.indexOf(":");
    const prefix = rawMind.slice(0, colon).toLowerCase();
    const val = rawMind.slice(colon + 1);
    if (!val || /[\r\n\s=]/.test(val)) return null;
    if (prefix === "filed" && !/^[A-Za-z0-9._-]+$/.test(val)) return null;
    mindToken = `${prefix}:${val}`;
  } else if (/^\d+$/.test(rawMind)) {
    mindToken = `filed:${rawMind}`;
  } else if (/^[A-Za-z0-9._-]+$/.test(rawMind)) {
    mindToken = `draft:${rawMind}`;
  } else {
    return null;
  }
  const cleanOrg = (orgName ?? "").trim();
  if (cleanOrg && /[\r\n\s=]/.test(cleanOrg)) return null;
  const parts = [`+tv/${n}/launch`, `mind=${mindToken}`];
  if (cleanOrg) parts.push(`org=${cleanOrg}`);
  if (commit) parts.push("go");
  return parts.join(" ");
}

export function cleanSingleLineToken(raw: string | null | undefined, maxLen = 80): string {
  return (raw ?? "")
    .replace(/[\r\n\t]+/g, " ")
    .replace(/\s+/g, " ")
    .trim()
    .slice(0, maxLen);
}

