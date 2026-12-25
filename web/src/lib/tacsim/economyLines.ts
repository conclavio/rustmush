// The economy code that loads with the login page: the folds that `stores/tacsim.svelte.ts` runs on each
// line that arrives, and what the chart, quarry and deck screens read. The rest is `economy.ts`, which
// comes with the windows over the scene (doc 53 unit CL.15, B-135). Nothing here may import from it.

import { isValidSurfacePlanAddress } from "../quarry";

export function isValidHullDbref(hullRef: string | null | undefined): boolean {
  return typeof hullRef === "string" && /^#\d+$/.test(hullRef.trim());
}

export const CREW_FIT_CLEAR_RE = /^Crew:\s*fit;\s*the\s+field\s+has\s+nothing\s+on\s+you\.?$/i;
export const CREW_STATUS_RE = /^Crew:\s*(fit|injured|incapacitated),\s*(.+?)\.?$/i;
export const CREW_TREAT_BEGUN_RE =
  /^You\s+are\s+under\s+treatment\s+at\s+([^:]+):\s*(?:every\s+bed\s+in\s+its\s+medical\s+room\s+is\s+taken,\s*so\s+it\s+is\s+the\s+full\s+time,\s*)?fit\s+again\s+in\s+about\s+([^\s]+)\s+IC\s+h/i;
export const CREW_FIT_AGAIN_RE = /^Your\s+treatment\s+is\s+done:\s*you\s+are\s+fit\s+again\.?$/i;
export const CREW_STRANDED_RE =
  /^#(\d+)\s+cannot\s+bring\s+you\s+home:\s*you\s+are\s+stranded\s+on\s+([^.]+)\./i;
export const CREW_INCAP_RE =
  /^Your\s+([^\s]+)\s+is\s+gone\s+and\s+you\s+with\s+it,\s*for\s+now:\s*you\s+are\s+incapacitated\./i;
export const CREW_EXTRACT_TAKEN_RE =
  /^Extraction\s+requested\.\s+A\s+recovery\s+service\s+will\s+lift\s+you\s+to\s+(.+?)\s+in\s+about\s+([^\s]+)\s+IC\s+h/i;
export const CREW_EXTRACTED_RE = /^The\s+recovery\s+service\s+sets\s+you\s+down\s+at\s+([^.]+)\./i;

/**
 * Wave K: Rolling accumulator for `+sortie/condition`, treatment, stranding, and extraction notices.
 */
export function foldPilotConditionLines(
  _current: readonly string[],
  rawLine: string,
): string[] | null {
  const trimmed = rawLine.trim();
  if (!trimmed) return null;
  const sublines = trimmed.split(/\r?\n/).map((l) => l.trim()).filter(Boolean);
  const matched = sublines.some(
    (l) =>
      CREW_FIT_CLEAR_RE.test(l) ||
      CREW_STATUS_RE.test(l) ||
      CREW_TREAT_BEGUN_RE.test(l) ||
      CREW_FIT_AGAIN_RE.test(l) ||
      CREW_STRANDED_RE.test(l) ||
      CREW_INCAP_RE.test(l) ||
      CREW_EXTRACT_TAKEN_RE.test(l) ||
      CREW_EXTRACTED_RE.test(l),
  );
  if (!matched) return null;
  // Each status/event line is a complete current snapshot.
  return [trimmed];
}

// ── Wave M: Visual Mining Claims & Prospecting Registry Portfolio (`+claim/list`, `+registry`) ──

export interface ParsedMiningClaim {
  site: string;
  block: string;
  untilText: string;
  workedT: number;
  floorT: number;
  workedPct: number;
  canRenew: boolean;
  plotCommand: string;
  renewCommand: string;
  releaseCommand: string;
}

export interface ParsedRegistryBlock {
  block: string;
  statusKind: "player" | "lapsing" | "org" | "paper";
  holderOrIssuer: string;
  detailText: string;
  workedT: number | null;
  floorT: number | null;
  /** Wave OB: Whether this block's claim is contestable (`+claim/contest <block> [go]`). */
  contestable?: boolean;
  contestCommand?: string;
  contestGoCommand?: string;
}

export interface ParsedClaimsPortfolio {
  hasData: boolean;
  claimsCount: number;
  claimsCap: number;
  noClaims: boolean;
  claims: ParsedMiningClaim[];
  registryIssuer: string | null;
  registrySite: string | null;
  registryOpenSummary: string | null;
  registryBlocks: ParsedRegistryBlock[];
}

const CLAIM_LIST_HEAD_RE = /^Your\s+claims\s*\((\d+)\s+of\s+(\d+)\):$/i;
const CLAIM_LIST_NONE_RE = /^You\s+hold\s+no\s+claims\.?$/i;
const CLAIM_LIST_ROW_RE =
  /^(.+?)\s+block\s+([A-P]):\s*term\s+to\s+([^;]+);\s*worked\s+(\d+)\s+of\s+(\d+)\s+t\.?$/i;
const REGISTRY_HEAD_RE = /^The\s+(.+?)'s\s+claims\s+at\s+([^:]+):$/i;
const REGISTRY_CLAIM_RE =
  /^Block\s+([A-P]):\s*([^;]+);\s*term\s+to\s+([^;]+);\s*epoch\s+(\d+);\s*([^;]+);\s*first\s+reading\s+([^;]+);\s*worked\s+(\d+)\s+of\s+(\d+)\s+t;\s*(.+?)\.?$/i;
const REGISTRY_LAPSING_RE = /^Block\s+([A-P]):\s*([^;]+);\s*term\s+ended\s+([^,]+),\s*lapsing\.?$/i;
const REGISTRY_HELD_RE = /^Block\s+([A-P]):\s*held\s+by\s+(.+?)\.?$/i;
const REGISTRY_PAPER_RE = /^Block\s+([A-P]):\s*the\s+(.+?)'s\s+paper,\s*(.+?)\.?$/i;
const REGISTRY_TAIL_RE = /^(\d+)\s+open,\s*(\d+)\s+commons,\s*unclaimed\.?$/i;
const REGISTRY_NONE_RE = /^No\s+block\s+is\s+under\s+claim\.?$/i;

/**
 * Wave M: Rolling accumulator for `+claim/list` and `+registry <site>` server lines.
 */
export function foldMiningClaimsLines(
  current: readonly string[],
  rawLine: string,
): string[] | null {
  const trimmed = rawLine.trim();
  if (!trimmed) return null;
  const sublines = trimmed.split(/\r?\n/).map((l) => l.trim()).filter(Boolean);
  if (sublines.length === 0) return null;

  const isOwnReset = sublines.some(
    (l) => CLAIM_LIST_HEAD_RE.test(l) || CLAIM_LIST_NONE_RE.test(l),
  );
  if (isOwnReset) {
    const keptReg = current.filter(
      (line) =>
        !line
          .split(/\r?\n/)
          .some((s) => CLAIM_LIST_HEAD_RE.test(s.trim()) || CLAIM_LIST_NONE_RE.test(s.trim()) || CLAIM_LIST_ROW_RE.test(s.trim())),
    );
    return [...keptReg, trimmed];
  }

  const isRegReset = sublines.some((l) => REGISTRY_HEAD_RE.test(l));
  if (isRegReset) {
    const keptOwn = current.filter((line) =>
      line
        .split(/\r?\n/)
        .some((s) => CLAIM_LIST_HEAD_RE.test(s.trim()) || CLAIM_LIST_NONE_RE.test(s.trim()) || CLAIM_LIST_ROW_RE.test(s.trim())),
    );
    return [...keptOwn, trimmed];
  }

  const isBody = sublines.some(
    (l) =>
      CLAIM_LIST_ROW_RE.test(l) ||
      REGISTRY_CLAIM_RE.test(l) ||
      REGISTRY_LAPSING_RE.test(l) ||
      REGISTRY_HELD_RE.test(l) ||
      REGISTRY_PAPER_RE.test(l) ||
      REGISTRY_TAIL_RE.test(l) ||
      REGISTRY_NONE_RE.test(l),
  );
  if (!isBody) return null;

  const next = [...current, trimmed];
  if (next.length > 64) next.splice(0, next.length - 64);
  return next;
}

// Review B-96: Shipped ground sites map display names / location slugs to canonical `+ship/plan` venue keys.
const GROUND_SITE_VENUE_KEYS: Readonly<Record<string, string>> = {
  "freeport commons": "commons",
  freeport_commons: "commons",
  commons: "commons",
  "kerwan floor": "kerwan",
  kerwan_floor: "kerwan",
  kerwan: "kerwan",
  "ahuna flank": "ahuna",
  ahuna_flank: "ahuna",
  ahuna: "ahuna",
  "juling shadow": "juling",
  juling_shadow: "juling",
  juling: "juling",
  "occator rim": "occator",
  occator_rim: "occator",
  occator: "occator",
  "rheasilvia commons": "rheasilvia",
  rheasilvia_commons: "rheasilvia",
  rheasilvia: "rheasilvia",
  "urvara reach": "urvara",
  urvara_reach: "urvara",
  urvara: "urvara",
};

export function resolveGroundSiteVenueKey(siteName: string | null | undefined): string {
  const norm = (siteName ?? "").trim().toLowerCase();
  if (!norm) return "";
  const direct = GROUND_SITE_VENUE_KEYS[norm];
  if (direct) return direct;
  const slug = norm.replace(/\s+/g, "_");
  const bySlug = GROUND_SITE_VENUE_KEYS[slug];
  if (bySlug) return bySlug;
  const firstWord = norm.split(/[\s_]+/)[0] ?? "";
  return firstWord || slug;
}

/**
 * Wave M: Parses verbatim `+claim/list` and `+registry <site>` outputs from `crates/tacsim/src/port/claims.rs`.
 */
export function parseMiningClaimsLines(lines: readonly string[]): ParsedClaimsPortfolio {
  const out: ParsedClaimsPortfolio = {
    hasData: false,
    claimsCount: 0,
    claimsCap: 2,
    noClaims: false,
    claims: [],
    registryIssuer: null,
    registrySite: null,
    registryOpenSummary: null,
    registryBlocks: [],
  };
  const claimMap = new Map<string, ParsedMiningClaim>();
  const regBlocks: ParsedRegistryBlock[] = [];

  for (const rawBlock of lines) {
    for (const rawLine of rawBlock.split(/\r?\n/)) {
      const line = rawLine.trim();
      if (!line) continue;

      const ch = CLAIM_LIST_HEAD_RE.exec(line);
      if (ch && ch[1] && ch[2]) {
        out.hasData = true;
        out.noClaims = false;
        out.claimsCount = Number.parseInt(ch[1], 10) || 0;
        out.claimsCap = Math.max(1, Number.parseInt(ch[2], 10) || 2);
        continue;
      }

      if (CLAIM_LIST_NONE_RE.test(line)) {
        out.hasData = true;
        out.noClaims = true;
        out.claimsCount = 0;
        claimMap.clear();
        continue;
      }

      const cr = CLAIM_LIST_ROW_RE.exec(line);
      if (cr && cr[1] && cr[2] && cr[3] && cr[4] && cr[5]) {
        out.hasData = true;
        out.noClaims = false;
        const site = cr[1].trim();
        const block = cr[2].toUpperCase();
        const workedT = Number.parseInt(cr[4], 10) || 0;
        const floorT = Math.max(1, Number.parseInt(cr[5], 10) || 1);
        const siteSlug = site.toLowerCase().replace(/\s+/g, "_");
        const venueKey = resolveGroundSiteVenueKey(site);
        claimMap.set(`${site.toLowerCase()}:${block}`, {
          site,
          block,
          untilText: cr[3].trim(),
          workedT,
          floorT,
          workedPct: Math.max(0, Math.min(100, Math.round((workedT * 100) / floorT))),
          canRenew: workedT >= floorT,
          plotCommand: `+ship/plan ${venueKey}`,
          // Review B-142: Omit trailing `go` on composer prefill so the server previews fee & expiry first.
          renewCommand: `+claim/renew ${siteSlug} ${block}`,
          releaseCommand: `+claim/release ${siteSlug} ${block}`,
        });
        continue;
      }

      const rh = REGISTRY_HEAD_RE.exec(line);
      if (rh && rh[1] && rh[2]) {
        out.hasData = true;
        out.registryIssuer = rh[1].trim();
        out.registrySite = rh[2].trim();
        continue;
      }

      const rc = REGISTRY_CLAIM_RE.exec(line);
      if (rc && rc[1] && rc[2] && rc[3] && rc[5] && rc[7] && rc[8] && rc[9]) {
        out.hasData = true;
        const block = rc[1].toUpperCase();
        const workedT = Number.parseInt(rc[7], 10) || 0;
        const floorT = Math.max(1, Number.parseInt(rc[8], 10) || 1);
        const contestRaw = rc[9].trim();
        const contestable = !/\b(?:closed|shut|past|uncontestable)\b/i.test(contestRaw);
        regBlocks.push({
          block,
          statusKind: "player",
          holderOrIssuer: rc[2].trim(),
          detailText: `${rc[5].trim()} · to ${rc[3].trim()} · ${workedT}/${floorT}t · ${contestRaw}`,
          workedT,
          floorT,
          contestable,
          contestCommand: `+claim/contest ${block}`,
          contestGoCommand: `+claim/contest ${block} go`,
        });
        continue;
      }

      const rl = REGISTRY_LAPSING_RE.exec(line);
      if (rl && rl[1] && rl[2] && rl[3]) {
        out.hasData = true;
        regBlocks.push({
          block: rl[1].toUpperCase(),
          statusKind: "lapsing",
          holderOrIssuer: rl[2].trim(),
          detailText: `Term ended ${rl[3].trim()} (lapsing)`,
          workedT: null,
          floorT: null,
        });
        continue;
      }

      const ro = REGISTRY_HELD_RE.exec(line);
      if (ro && ro[1] && ro[2]) {
        out.hasData = true;
        regBlocks.push({
          block: ro[1].toUpperCase(),
          statusKind: "org",
          holderOrIssuer: ro[2].trim(),
          detailText: `Held by ${ro[2].trim()}`,
          workedT: null,
          floorT: null,
        });
        continue;
      }

      const rp = REGISTRY_PAPER_RE.exec(line);
      if (rp && rp[1] && rp[2] && rp[3]) {
        out.hasData = true;
        regBlocks.push({
          block: rp[1].toUpperCase(),
          statusKind: "paper",
          holderOrIssuer: rp[2].trim(),
          detailText: `${rp[2].trim()} paper (${rp[3].trim()})`,
          workedT: null,
          floorT: null,
        });
        continue;
      }

      const rt = REGISTRY_TAIL_RE.exec(line);
      if (rt && rt[1] && rt[2]) {
        out.hasData = true;
        out.registryOpenSummary = `${rt[1]} open · ${rt[2]} commons`;
        continue;
      }

      if (REGISTRY_NONE_RE.test(line)) {
        out.hasData = true;
        out.registryOpenSummary = "No block under claim";
      }
    }
  }

  out.claims = [...claimMap.values()];
  if (out.claims.length > out.claimsCount) out.claimsCount = out.claims.length;
  out.registryBlocks = regBlocks;
  return out;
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

/** Wave OB: `+claim/contest <block> [go]` — contest a site block claim on prior loud sounding evidence. */
export function formatClaimContestCommand(block: string, confirm: boolean): string {
  const clean = block.trim().toUpperCase().replace(/[^A-P]/g, "");
  if (!clean || clean.length !== 1) return "";
  return confirm ? `+claim/contest ${clean} go` : `+claim/contest ${clean}`;
}

/** The end of a list that was cut (`emit_list` in `crates/mush-economy/src/commands.rs`). It names no list. */
const LIST_CUT_RE = /^\((\d+) more\)$/;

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

export const AUTONOMY_RIG_HOLD_RE = /^Rig\s+(\d+)\s+(holds|now holds|already holds)\s+(RETURN|GUARD|HOLD)\.$/i;
export const AUTONOMY_RIG_RELAYED_RE =
  /^Your order reaches Rig\s+(\d+)\s+over the relay:\s+it now holds\s+(RETURN|GUARD|HOLD)\.$/i;
export const AUTONOMY_RIG_JAMMED_RE =
  /^Your order does not reach Rig\s+(\d+):\s+the relay to it is jammed\.\s+It still holds\s+(RETURN|GUARD|HOLD)\.$/i;
export const AUTONOMY_SHIP_HOLD_RE = /^(.+?)\s+(holds|now holds|already holds)\s+(RETURN|GUARD|HOLD)\.$/i;
export const AUTONOMY_SHIP_STATUS_LINE_RE = /^Posture:\s+(RETURN|GUARD|HOLD)\./i;
export const AUTONOMY_RIG_LOAN_RE =
  /^Rig\s+(\d+)\s+loan\s+(\d+):\s+([A-Za-z0-9_./-]+)\s+(allowed now|inactive);\s+(delegable within this lease|no onward delegation)\.$/i;
export const AUTONOMY_RIG_LOAN_OFFER_RE =
  /^Occator offers rig\s+(\d+)\s+operational loans\b.*?\+tv\/(\d+)\/permissions\s+go$/i;
export const AUTONOMY_RIG_CAB_RE =
  /^You are at rig\s+(\d+)'s\s+([A-Za-z0-9_.-]+)\s+console\.\s+Choose\s+\+focus\s+#(\d+)\/([A-Za-z0-9_.-]+)\s+then\s+@station\/handoff\s+#(\d+)\/([A-Za-z0-9_.-]+)/i;
export const AUTONOMY_BAY_ACCESS_RE =
  /^(?:Carrier #\d+ internal bay access:|Control release requested\.|You step into the vehicle bay and give back your rig billet\.)/i;
export const AUTONOMY_CAPTIVE_ROW_RE =
  /^(.+?)\s+\(#(\d+)\):\s+held aboard the\s+(.+?),\s+(fit|injured|incapacitated),\s+for\s+(\d+)\s+IC h\.$/i;
export const AUTONOMY_NO_CAPTIVES_RE = /^You hold nobody aboard\.$/i;
export const AUTONOMY_RELEASED_RE = /^You release\s+(.+?)\.$/i;
export const AUTONOMY_NOTICE_RE =
  /^(?:A posture is an order|A posture is RETURN|A crew sets its rig's posture|Your order does not reach|You hold nobody aboard|You release |.+? has no way off this ground|The recorded equipment agreement is unchanged|The existing equipment loan needs lender review|Current OperateCrew permission is required|Stand in the carrier's actual vehicle bay|Use \+tv\/|You are not inside that rig|The unit still has an open flight|Release the existing helm billet|Board your carrier first|Carrier has no vehicle bay|Vehicle bay access unavailable|Control release requested|You step into the vehicle bay|Carrier #\d+ internal bay access:)/i;

export function foldAutonomyAndCaptivesLines(
  existing: readonly string[],
  rawLine: string,
): string[] | null {
  const s = (rawLine ?? "").trim();
  if (!s) return null;
  const recognized =
    AUTONOMY_RIG_HOLD_RE.test(s) ||
    AUTONOMY_RIG_RELAYED_RE.test(s) ||
    AUTONOMY_RIG_JAMMED_RE.test(s) ||
    AUTONOMY_SHIP_HOLD_RE.test(s) ||
    AUTONOMY_SHIP_STATUS_LINE_RE.test(s) ||
    AUTONOMY_RIG_LOAN_RE.test(s) ||
    AUTONOMY_RIG_LOAN_OFFER_RE.test(s) ||
    AUTONOMY_RIG_CAB_RE.test(s) ||
    AUTONOMY_BAY_ACCESS_RE.test(s) ||
    AUTONOMY_CAPTIVE_ROW_RE.test(s) ||
    AUTONOMY_NO_CAPTIVES_RE.test(s) ||
    AUTONOMY_RELEASED_RE.test(s) ||
    AUTONOMY_NOTICE_RE.test(s);
  if (!recognized) return null;
  if (AUTONOMY_NO_CAPTIVES_RE.test(s)) {
    const filtered = existing.filter(
      (line) => !AUTONOMY_CAPTIVE_ROW_RE.test(line.trim()) && !AUTONOMY_NO_CAPTIVES_RE.test(line.trim()),
    );
    return [...filtered.slice(-79), s];
  }
  const mCaptive = s.match(AUTONOMY_CAPTIVE_ROW_RE);
  if (mCaptive) {
    const filtered = existing.filter(
      (line) =>
        !AUTONOMY_NO_CAPTIVES_RE.test(line.trim()) &&
        !(AUTONOMY_CAPTIVE_ROW_RE.test(line.trim()) && line.includes(`(#${mCaptive[2]})`)),
    );
    return [...filtered.slice(-79), s];
  }
  const mLoan = s.match(AUTONOMY_RIG_LOAN_RE);
  if (mLoan) {
    const prefix = `Rig ${mLoan[1]} loan ${mLoan[2]}:`;
    const filtered = existing.filter((line) => !line.trim().startsWith(prefix));
    return [...filtered.slice(-79), s];
  }
  return [...existing.slice(-79), s];
}

export interface ParsedCarrierJourneyRow {
  id: string;
  carrier: string;
  routeId: string;
  state: string;
  cursor: number;
  totalLegs: number;
  showCommand: string;
}

export interface ParsedCarrierJourneyLeg {
  index: number;
  completed: boolean;
  place: string;
  secs: number;
  dueIc: string;
}

export interface ParsedCarrierJourneyDetail {
  isPlanned: boolean;
  id: string;
  carrier: string;
  routeId: string;
  state: string;
  cursor: number;
  totalLegs: number;
  legs: ParsedCarrierJourneyLeg[];
  destination: string | null;
  anomaly: string | null;
  commitDepartCommand: string | null;
}

export interface ParsedJourneyDesk {
  journeys: ParsedCarrierJourneyRow[];
  journeysEmpty: boolean;
  journeyDetail: ParsedCarrierJourneyDetail | null;
  latestNotice: string | null;
  hasData: boolean;
}

export function cleanSingleLineToken(raw: string | null | undefined, maxLen = 80): string {
  return (raw ?? "")
    .replace(/[\r\n\t]+/g, " ")
    .replace(/\s+/g, " ")
    .trim()
    .slice(0, maxLen);
}

const JOURNEY_LIST_ROW_RE =
  /^#(\d+)\s+(.+?)\s+on\s+`([^`]+)`\s+[—-]\s+(.+?),\s+leg\s+(\d+)\/(\d+)\.?$/i;
const JOURNEY_DETAIL_HEAD_RE =
  /^(Carrier|Planned)\s+journey\s+#(\d+)\s+for\s+(.+?)\s+on\s+route\s+`([^`]+)`\s+[—-]\s+(.+?),\s+leg\s+(\d+)\/(\d+)\.?$/i;
const JOURNEY_LEG_ROW_RE =
  /^(\*)?\s*leg\s+(\d+)\s*(?:→|->)\s*(.+?)\s+\((\d+)s,\s+IC\s+([^)]+)\)$/i;
const JOURNEY_DEST_RE = /^destination:\s+(.+)$/i;
const JOURNEY_ANOMALY_RE = /^ANOMALY:\s+(.+)$/i;
const JOURNEY_COMMIT_HINT_RE = /^Nothing was written\.\s+(@journey\/depart\s+#\d+=\S.+?)\s+commits it\.$/i;
const JOURNEY_DEPART_RECEIPT_RE =
  /^.+?\s+departs on journey\s+#\d+:\s+\d+\s+leg\(s\),\s+\d+\s+record\(s\)\s+aboard,\s+due at IC\s+.+\.$/i;

const JOURNEY_NOTICE_RE = /^(?:No carrier journeys\.|No journey\.|Nothing was written\.|Carrier journeys:)/i;

export function foldJourneyLines(
  prev: readonly string[],
  rawLine: string,
): string[] | null {
  const s = (rawLine ?? "").trim();
  if (!s) return null;

  const isKnownStructured =
    JOURNEY_LIST_ROW_RE.test(s) ||
    JOURNEY_DETAIL_HEAD_RE.test(s) ||
    JOURNEY_LEG_ROW_RE.test(s) ||
    JOURNEY_DEST_RE.test(s) ||
    JOURNEY_ANOMALY_RE.test(s) ||
    JOURNEY_COMMIT_HINT_RE.test(s) ||
    JOURNEY_DEPART_RECEIPT_RE.test(s) ||
    JOURNEY_NOTICE_RE.test(s);

  if (!isKnownStructured) return null;

  const next = prev.slice(-119);
  next.push(rawLine);
  return next;
}

export function parseJourneyLines(
  lines: readonly string[],
): ParsedJourneyDesk {
  const journeyMap = new Map<string, ParsedCarrierJourneyRow>();
  let journeysEmpty = false;
  let journeyDetail: ParsedCarrierJourneyDetail | null = null;
  let latestNotice: string | null = null;

  for (const raw of lines) {
    const s = (raw ?? "").trim();
    if (!s) continue;

    if (/^No carrier journeys\.$/i.test(s)) {
      journeyMap.clear();
      journeysEmpty = true;
      latestNotice = s;
      continue;
    }
    if (/^No journey\.$/i.test(s)) {
      journeyDetail = null;
      latestNotice = s;
      continue;
    }
    if (/^Carrier journeys:$/i.test(s)) {
      journeyMap.clear();
      journeysEmpty = false;
      continue;
    }

    const mJRow = s.match(JOURNEY_LIST_ROW_RE);
    if (mJRow) {
      journeysEmpty = false;
      const carrier = mJRow[2]!.trim();
      const id = mJRow[1]!;
      journeyMap.set(id, {
        id,
        carrier,
        routeId: mJRow[3]!.trim(),
        state: mJRow[4]!.trim(),
        cursor: Number.parseInt(mJRow[5]!, 10) || 0,
        totalLegs: Number.parseInt(mJRow[6]!, 10) || 0,
        showCommand: `@journey/show ${carrier}`,
      });
      continue;
    }

    const mJDet = s.match(JOURNEY_DETAIL_HEAD_RE);
    if (mJDet) {
      journeyDetail = {
        isPlanned: mJDet[1]!.toLowerCase() === "planned",
        id: mJDet[2]!,
        carrier: mJDet[3]!.trim(),
        routeId: mJDet[4]!.trim(),
        state: mJDet[5]!.trim(),
        cursor: Number.parseInt(mJDet[6]!, 10) || 0,
        totalLegs: Number.parseInt(mJDet[7]!, 10) || 0,
        legs: [],
        destination: null,
        anomaly: null,
        commitDepartCommand: null,
      };
      continue;
    }

    const mJLeg = s.match(JOURNEY_LEG_ROW_RE);
    if (mJLeg && journeyDetail) {
      journeyDetail.legs.push({
        completed: Boolean(mJLeg[1]),
        index: Number.parseInt(mJLeg[2]!, 10) || journeyDetail.legs.length + 1,
        place: mJLeg[3]!.trim(),
        secs: Number.parseInt(mJLeg[4]!, 10) || 0,
        dueIc: mJLeg[5]!.trim(),
      });
      continue;
    }

    const mJDest = s.match(JOURNEY_DEST_RE);
    if (mJDest && journeyDetail) {
      journeyDetail.destination = mJDest[1]!.trim();
      continue;
    }

    const mJAnom = s.match(JOURNEY_ANOMALY_RE);
    if (mJAnom && journeyDetail) {
      journeyDetail.anomaly = mJAnom[1]!.trim();
      continue;
    }

    const mJCommit = s.match(JOURNEY_COMMIT_HINT_RE);
    if (mJCommit) {
      if (journeyDetail) journeyDetail.commitDepartCommand = mJCommit[1]!.trim();
      latestNotice = s;
      continue;
    }

    if (JOURNEY_DEPART_RECEIPT_RE.test(s)) {
      latestNotice = s;
      if (journeyDetail?.isPlanned) journeyDetail.commitDepartCommand = null;
      continue;
    }

    if (JOURNEY_NOTICE_RE.test(s)) {
      latestNotice = s;
      continue;
    }
  }

  const journeys = [...journeyMap.values()];
  const hasData =
    journeys.length > 0 ||
    journeysEmpty ||
    journeyDetail !== null ||
    latestNotice !== null;

  return {
    journeys,
    journeysEmpty,
    journeyDetail,
    latestNotice,
    hasData,
  };
}

/**
 * The desk lists whose answer starts with no line of its own. A desk keeps the lines of many answers, so the
 * first line of a new answer drops the old one: its rows and its empty word (53a B-081).
 */
const DESK_LISTS: readonly { desk: string; command: string; rows: readonly RegExp[] }[] = [
  { desk: "autonomyAndCaptives", command: "+ship/captives", rows: [AUTONOMY_CAPTIVE_ROW_RE, AUTONOMY_NO_CAPTIVES_RE] },
];

/** The list a command asks for, if its answer needs `startDeskList`. */
export function deskListOf(rawCmd: string): string | null {
  const head = (rawCmd ?? "").trim().split(/\s+/)[0]!.toLowerCase();
  return DESK_LISTS.some((list) => list.command === head) ? head : null;
}

/**
 * The lines a desk keeps when `rawLine` arrives: without the old answer, when this is the first line of the
 * answer to a list in `asked`.
 */
export function startDeskList(
  desk: string,
  kept: readonly string[],
  rawLine: string,
  asked: Set<string>,
): readonly string[] {
  let lines = kept;
  const fresh = (rawLine ?? "").split(/\r?\n/).map((line) => line.trim());
  for (const list of DESK_LISTS) {
    if (list.desk !== desk || !asked.has(list.command) || !fresh.some((line) => list.rows.some((row) => row.test(line)))) continue;
    asked.delete(list.command);
    let kept = true;
    lines = lines.filter((line) => {
      const s = line.trim();
      // The end of a cut list names no list, so it goes with the row before it.
      if (!LIST_CUT_RE.test(s)) kept = !list.rows.some((row) => row.test(s));
      return kept;
    });
  }
  return lines;
}

