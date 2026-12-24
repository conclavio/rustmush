// The economy code that loads with the login page: the folds that `stores/tacsim.svelte.ts` runs on each
// line that arrives, and what the chart, quarry and deck screens read. The rest is `economy.ts`, which
// comes with the windows over the scene (doc 53 unit CL.15, B-135). Nothing here may import from it.

import { isValidSurfacePlanAddress } from "../quarry";

export function isValidHullDbref(hullRef: string | null | undefined): boolean {
  return typeof hullRef === "string" && /^#\d+$/.test(hullRef.trim());
}

export const JOB_LINE_RE =
  /^\s*([A-Za-z][A-Za-z0-9 _-]{1,24}):\s*(.+?)\.\s*Pays\s+(.+?)(?:,\s*bond\s+(.+?))?\.?\s*$/i;
/** A person who lists themselves for hire is taken on by a page to them: `Take it: page <name>` (`BOARD_TAKE`). */
export const JOB_TAKE_RE = /^\s*(.+?);\s*posted by\s+(.+?)\.\s*Take it:\s*(\+\S+(?:\s+.*)?|page\s+\S.*)$/i;
/** The start of a page. A button puts it in the input line, for the player to finish. */
export const isPageTo = (command: string): boolean => /^page\s/i.test(command);
export const CREW_HEADER_RE = /^\s*([^:()\r\n]{2,60}?)\s+\(#(\d+)\):\s*(.+)$/;
export const CREW_HIRE_CMD_RE = /^\s*Accept:\s*(\+sortie\/hire\s+#\d+)\s*$/i;
export const CREW_BOARD_CMD_RE = /^\s*Board:\s*(\+sortie\/board\s+#\d+)\s*$/i;

export const FACILITY_HEAD_RE = /^The\s+(works|yard)\s+here:\s*(.+?)\.?$/i;
export const ORDER_LINE_RE = /^\s*Order\s+(\d+):\s*([A-Za-z0-9_.-]+)\s+x(\d+),\s*(.+?)\.?$/i;
// Wave NV: Matches `crates/tacsim/src/port/works.rs:1169` quote format:
// `{word} x{quantity}: bill {bill}; {days} IC days ({units} work units); fee {fee}; booking fee {booking}.`
export const INDUSTRY_QUOTE_RE =
  /^([A-Za-z0-9_.-]+)\s+x(\d+):\s*bill\s+(.+?);\s*([^;()]+?)\s+IC\s+days?\s*\((\d+)\s+work\s+units?\);\s*fee\s+([^;]+?);\s*booking\s+fee\s+([^;]+?)\.?$/i;
// Wave NV: Matches `crates/tacsim/src/port/works.rs:1969` (`COMMISSIONS_AS`):
// `Order {n}: the yard commissions her as {mark}; she is handed over when the work is done.`
export const YARD_COMMISSION_RE =
  /^Order\s+(\d+):\s*the\s+yard\s+commissions\s+her\s+as\s+([^;]+?)(?:;|$)/i;
// Wave NV: Matches `crates/tacsim/src/port/works.rs:180` (`LISTED_TO_YOU`):
// `{seller} lists you {qty} {good} at {price} each for order {n}; buy again to take it.`
export const PRIVATE_ASK_LISTED_RE =
  /^(.+?)\s+lists\s+you\s+(\d+)\s+([A-Za-z0-9_.:-]+)\s+at\s+(.+?)\s+each\s+for\s+order\s+(\d+);/i;

/**
 * Rolling line accumulator for `+market/jobs` & `+sortie/crew` replies. A line that names the
 * command to press is kept only when the server marked that command as its own offer
 * (`serverOffers`): a note or an order read in the same window can hold the same words.
 */
export function foldJobBoardLines(
  current: readonly string[],
  rawLine: string,
  serverOffers: readonly string[],
): string[] | null {
  const trimmed = rawLine.trim();
  if (!trimmed) return null;
  for (const l of trimmed.split(/\r?\n/)) {
    const command =
      JOB_TAKE_RE.exec(l)?.[3] ?? CREW_HIRE_CMD_RE.exec(l)?.[1] ?? CREW_BOARD_CMD_RE.exec(l)?.[1];
    // The server marks no page as its offer: it is a talk, and the button only writes its first words.
    if (command && !isPageTo(command) && !serverOffers.includes(command.trim())) return null;
  }
  if (/^Jobs on this board \(\d+\):/i.test(trimmed) || /^No jobs are posted on this board/i.test(trimmed)) {
    return [trimmed];
  }
  if (/^No NPC crew available/i.test(trimmed)) {
    return [trimmed];
  }
  const hasJobLine = trimmed
    .split(/\r?\n/)
    .some(
      (l) =>
        JOB_LINE_RE.test(l.trim()) ||
        JOB_TAKE_RE.test(l.trim()) ||
        CREW_HEADER_RE.test(l.trim()) ||
        CREW_HIRE_CMD_RE.test(l.trim()) ||
        CREW_BOARD_CMD_RE.test(l.trim()),
    );
  if (!hasJobLine) return null;
  const next = [...current, trimmed];
  if (next.length > 80) next.splice(0, next.length - 80);
  return next;
}

/**
 * Rolling line accumulator for `+works` & `+yard` replies.
 */
export function foldIndustryOrderLines(current: readonly string[], rawLine: string): string[] | null {
  const trimmed = rawLine.trim();
  if (!trimmed) return null;
  const sublines = trimmed.split(/\r?\n/);
  if (sublines.some((l) => FACILITY_HEAD_RE.test(l.trim()))) {
    // Keep latest quote/commission notices only if they appear in the same block; facility status refreshes board.
    return [trimmed];
  }
  if (
    sublines.some((l) => {
      const s = l.trim();
      return (
        ORDER_LINE_RE.test(s) ||
        INDUSTRY_QUOTE_RE.test(s) ||
        YARD_COMMISSION_RE.test(s) ||
        PRIVATE_ASK_LISTED_RE.test(s)
      );
    })
  ) {
    const next = [...current, trimmed];
    if (next.length > 64) next.splice(0, next.length - 64);
    return next;
  }
  return null;
}

// Mirrors `crates/tacsim/src/port/orders.rs`:
// `The Salt Moth's sailing plan (DR-01), revision 3: running.`
export const SAILING_HEADER_RE =
  /^The\s+(.+?)'s\s+sailing\s+plan\s*\([^)]*\),\s*revision\s+(\d+):\s*([a-z]+)\.?$/i;
// `  1. buy 10t metals — next, at Ceres Freeport`
export const SAILING_ORDER_ROW_RE =
  /^(\d+)\.\s+(.+?)\s+[—-]\s+(next|pending|at the counter|done|skipped|held)(?:,\s*at\s+(.+))?$/i;
const SAILING_STRUCK_RE = /^Order\s+(\d+)\s+is\s+struck\s+from\s+the\s+sailing\s+plan/i;
// Review B-19: match real server strings from `crates/tacsim/src/port/orders.rs:791, 825, 831, 833`.
const SAILING_CLEARED_RE =
  /^(?:The\s+sailing\s+plan\s+is\s+cleared|Sailing\s+plan\s+cleared|No\s+sailing\s+plan\s+is\s+filed\s+for|The\s+.+?\s+has\s+no\s+sailing\s+plan|No\s+sailing\s+orders)/i;
/** `CLEARED_INFLIGHT` in `crates/tacsim/src/port/orders.rs`. */
const SAILING_CLEARED_INFLIGHT_RE = / Order (\d+), being carried out, stays\.$/;
export const SAILING_RESUMED_RE =
  /^The\s+sailing\s+plan\s+(?:is\s+resumed|runs\s+again\b)/i;

/**
 * Wave E: Rolling line accumulator for `+ship/orders`, `+ship/plan`, and `+ship/order` replies.
 */
export function foldSailingOrderLines(
  current: readonly string[],
  rawLine: string,
): string[] | null {
  const trimmed = rawLine.trim();
  if (!trimmed) return null;
  const sublines = trimmed.split(/\r?\n/).map((l) => l.trim()).filter(Boolean);
  if (sublines.length === 0) return null;

  const rowOf = (id: string) => new RegExp(`^(?:Order\\s+)?${id}(?:[.:]\\s+|\\s+filed:)`, "i");
  const clearedLine = sublines.find((l) => SAILING_CLEARED_RE.test(l));
  if (clearedLine) {
    const inflight = SAILING_CLEARED_INFLIGHT_RE.exec(clearedLine)?.[1];
    if (!inflight) return [];
    const stays = rowOf(inflight);
    return current
      .flatMap((block) => block.split(/\r?\n/))
      .filter((l) => SAILING_HEADER_RE.test(l.trim()) || stays.test(l.trim()));
  }

  const struckLine = sublines.find((l) => SAILING_STRUCK_RE.test(l));
  if (struckLine) {
    const m = SAILING_STRUCK_RE.exec(struckLine);
    if (m && m[1]) {
      const dropRow = rowOf(m[1]);
      return current.filter((block) =>
        !block.split(/\r?\n/).some((l) => dropRow.test(l.trim())),
      );
    }
  }

  if (
    sublines.some(
      (l) =>
        SAILING_HEADER_RE.test(l) ||
        /^The\s+sailing\s+plan\s+from\s+order\s+\d+/i.test(l),
    )
  ) {
    return [trimmed];
  }

  const relevant = sublines.some(
    (l) =>
      SAILING_ORDER_ROW_RE.test(l) ||
      /^Order\s+\d+\s+filed:/i.test(l) ||
      /^\d+[.:]\s*(?:buy|sell|depart|stop|await)\b/i.test(l) ||
      /^Next due:/i.test(l) ||
      /^Waiting:/i.test(l) ||
      /^Held:/i.test(l) ||
      /^The\s+sailing\s+plan\s+is\s+paused/i.test(l) ||
      SAILING_RESUMED_RE.test(l),
  );
  if (!relevant) return null;

  const next = [...current, trimmed];
  if (next.length > 32) next.splice(0, next.length - 32);
  return next;
}

export const COOP_STMT_HEAD_RE =
  /^Statement:\s+the\s+(.+?)\s*\(([^)]+)\),\s*First\s+Captain\s+program\.?$/i;
export const COOP_TERMS_RE =
  /^Terms:\s*stake\s+([^;]+);\s*(\d+)‰\s+of\s+trading\s+margin;\s*buyout\s+(.+?)\.?$/i;
export const COOP_SALES_RE =
  /^Sales:\s*(\d+);\s*margin\s+([^;]+);\s*Co-op\s+share\s+paid\s+(.+?)\.?$/i;
export const COOP_CASH_RE = /^Cash:\s*(.+?)\s+available;\s*the\s+buyout\s+is\s+(.+?)\.?$/i;
export const COOP_NO_ACCT_RE = /^Cash:\s*no\s+account\s+is\s+open;\s*the\s+buyout\s+is\s+(.+?)\.?$/i;
export const COOP_CHARTER_RE = /^Charter:\s*(.+?)\.?$/i;

export function parseCreditsMinor(raw: string): number {
  const cleaned = (raw ?? "").replace(/[^\d.-]/g, "");
  const major = Number.parseFloat(cleaned);
  return Number.isFinite(major) ? Math.round(major * 100) : 0;
}

/**
 * Wave F: Rolling accumulator for `+coop/statement` server lines.
 */
export function foldCoopStatementLines(
  current: readonly string[],
  rawLine: string,
): string[] | null {
  const trimmed = rawLine.trim();
  if (!trimmed) return null;
  const sublines = trimmed.split(/\r?\n/).map((l) => l.trim()).filter(Boolean);
  if (sublines.length === 0) return null;

  if (sublines.some((l) => /^You hold no charter\.?$/i.test(l))) {
    return ["You hold no charter."];
  }
  if (sublines.some((l) => COOP_STMT_HEAD_RE.test(l))) {
    return [trimmed];
  }
  if (
    current.length > 0 &&
    sublines.some(
      (l) =>
        COOP_TERMS_RE.test(l) ||
        COOP_SALES_RE.test(l) ||
        COOP_CASH_RE.test(l) ||
        COOP_NO_ACCT_RE.test(l) ||
        COOP_CHARTER_RE.test(l),
    )
  ) {
    const next = [...current, trimmed];
    if (next.length > 10) next.splice(0, next.length - 10);
    return next;
  }
  return null;
}

export const CREW_CONTRACT_HEAD_RE =
  /^Crew\s+contract\s+[—-]\s+NPC\s+#(\d+);\s*employer\s+#(\d+);\s*(.+?)\.?$/i;
/**
 * A hire that ended (`crates/tacsim/src/detachment/crew/discharge.rs`): `STANDING_DEBT` names the crew member by
 * number, and `RETURNED`, the answer to a discharge, by name.
 */
const CREW_CONTRACT_ENDED_RE = /^(?:No crew contract with #(\d+) stands;|The contract is ended\. )/;
export const CREW_WAGE_LINE_RE = /^(?:Wage:\s*.+|No\s+wage\s+is\s+charged:.+)$/i;
export const PASSAGE_ROW_RE =
  /^([^:\r\n]{2,64}):\s*(fare\s+reserved;\s*ready\s+to\s+board|awaiting\s+fare\s+reservation|aboard|arrived\s+and\s+paid|arrived;\s*payment\s+settling|canceled[^.]*)\.\s*Passage\s+to\s+(.+?)\s+aboard\s+([^;]+);\s*agreed\s+fare\s+(.+?)\.?$/i;
export const NO_PASSAGE_RE = /^You\s+have\s+no\s+passage\s+agreement/i;

/**
 * Wave F: Rolling line accumulator for `+sortie/contract` & `+passage` active roster updates.
 * `discharged`: the number of the crew member that the player discharged last.
 */
export function foldActiveRosterLines(
  current: readonly string[],
  rawLine: string,
  discharged = "",
): string[] | null {
  const trimmed = rawLine.trim();
  if (!trimmed) return null;
  const sublines = trimmed.split(/\r?\n/).map((l) => l.trim()).filter(Boolean);
  if (sublines.length === 0) return null;

  if (sublines.some((l) => NO_PASSAGE_RE.test(l))) {
    const crewOnly = current.filter(
      (block) => !block.split(/\r?\n/).some((l) => PASSAGE_ROW_RE.test(l.trim()) || NO_PASSAGE_RE.test(l.trim())),
    );
    return [...crewOnly, "You have no passage agreement."];
  }

  const over = CREW_CONTRACT_ENDED_RE.exec(trimmed);
  if (over) {
    const ended = over[1] ?? discharged;
    let theirs = false;
    return current
      .flatMap((block) => block.split(/\r?\n/))
      .filter((l) => {
        const head = CREW_CONTRACT_HEAD_RE.exec(l.trim());
        if (head || !CREW_WAGE_LINE_RE.test(l.trim())) theirs = head?.[1] === ended;
        return !theirs;
      });
  }

  const relevant = sublines.some(
    (l) =>
      CREW_CONTRACT_HEAD_RE.test(l) ||
      CREW_WAGE_LINE_RE.test(l) ||
      PASSAGE_ROW_RE.test(l),
  );
  if (!relevant) return null;

  const next = [
    ...current.filter((block) => !NO_PASSAGE_RE.test(block.trim())),
    trimmed,
  ];
  if (next.length > 48) next.splice(0, next.length - 48);
  return next;
}

export const HAUL_ROW_RE =
  /^([A-Za-z0-9_#-]+)\s+(\d+)\s+(.+?)\s+on\s+hire\s+from\s+(.+?)\s+to\s+([^:]+):\s*(.+)$/i;
export const ESCORT_ROW_RE = /^([A-Za-z0-9_#-]+)\s+([^,]+),\s*escorted\s+on\s+([^:]+):\s*(.+)$/i;
export const SURVEY_ROW_RE =
  /^([a-z0-9][a-z0-9_-]{1,31}):\s+(.+?),\s+block\s+([A-Z])\s+[—-]\s+([^,]+),\s+(\d+)\s+IC\s+days;\s*(.+?)\.?$/i;
export const RETRIEVAL_ROW_RE =
  /^([A-Za-z0-9_#-]+)\s+(.+?)\s+[—-]\s+lies\s+([^;]+);\s*to\s+([^;]+);\s*fee\s+([^;]+);\s*(\d+)\s+IC\s+days\s+left(.*)$/i;

/**
 * Wave G: Rolling accumulator for `+haul`, `+escort`, `+survey`, and `+salvage/jobs` replies.
 */
export function foldActiveContractsLines(
  current: readonly string[],
  rawLine: string,
): string[] | null {
  const trimmed = rawLine.trim();
  if (!trimmed) return null;
  const sublines = trimmed.split(/\r?\n/).map((l) => l.trim()).filter(Boolean);
  if (sublines.length === 0) return null;

  const dropKind = (re: RegExp) =>
    current.filter((blk) => !blk.split(/\r?\n/).some((l) => re.test(l.trim())));

  // The server's reply is one block, and only one of its rows ends.
  const dropRow = (re: RegExp, id: string) =>
    current
      .map((blk) => blk.split(/\r?\n/).filter((l) => re.exec(l.trim())?.[1] !== id).join("\n"))
      .filter((blk) => blk.length > 0);

  if (sublines.some((l) => /^You have no hauls\.?$/i.test(l))) {
    return [...dropKind(HAUL_ROW_RE), "You have no hauls."];
  }
  if (sublines.some((l) => /^You have no escorts\.?$/i.test(l))) {
    return [...dropKind(ESCORT_ROW_RE), "You have no escorts."];
  }
  if (sublines.some((l) => /^No retrieval jobs are open\.?$/i.test(l))) {
    return [...dropKind(RETRIEVAL_ROW_RE), "No retrieval jobs are open."];
  }

  // Prune withdrawn or handed-over hauls/escorts immediately
  const haulDone = /^(?:Haul\s+([A-Za-z0-9_#-]+)\s+is\s+withdrawn|The\s+goods\s+of\s+haul\s+([A-Za-z0-9_#-]+)\s+are\s+handed\s+over)/i.exec(
    trimmed,
  );
  if (haulDone && (haulDone[1] || haulDone[2])) {
    return dropRow(HAUL_ROW_RE, (haulDone[1] || haulDone[2])!);
  }
  const escortDone = /^Escort\s+([A-Za-z0-9_#-]+)\s+is\s+withdrawn/i.exec(trimmed);
  if (escortDone && escortDone[1]) {
    return dropRow(ESCORT_ROW_RE, escortDone[1]);
  }

  if (sublines.some((l) => /^Your hauls, posted and taken:?$/i.test(l))) {
    return [...dropKind(HAUL_ROW_RE), trimmed];
  }
  if (sublines.some((l) => /^Your escorts:?$/i.test(l))) {
    return [...dropKind(ESCORT_ROW_RE), trimmed];
  }
  if (sublines.some((l) => /^Occator survey commissions/i.test(l))) {
    return [...dropKind(SURVEY_ROW_RE), trimmed];
  }
  if (sublines.some((l) => /^Open retrieval jobs:?$/i.test(l))) {
    return [...dropKind(RETRIEVAL_ROW_RE), trimmed];
  }

  const relevant = sublines.some(
    (l) =>
      HAUL_ROW_RE.test(l) ||
      ESCORT_ROW_RE.test(l) ||
      SURVEY_ROW_RE.test(l) ||
      RETRIEVAL_ROW_RE.test(l),
  );
  if (!relevant) return null;

  const next = [...current, trimmed];
  if (next.length > 64) next.splice(0, next.length - 64);
  return next;
}

export const INV_LOTS_HEAD_RE = /^Lots\s+at\s+(vault#(\d+)|[^:]+):$/i;
export const INV_LOT_ROW_RE =
  /^(lot#[0-9a-f]{16})\s+[—-]\s+(\d+)\s+(\S+)\s+\(grade\s+(\d+)\)$/i;
export const INV_LOT_DETAIL_RE =
  /^(lot#[0-9a-f]{16})\s+[—-]\s+(\d+)\s+(\S+)\s+\(grade\s+(\d+)\)\s+at\s+([^,]+),\s*lineage\s+depth\s+(\d+)$/i;
export const INV_LOT_LINEAGE_RE =
  /^(?:origin:|heirloom:|gray:|split\s+from\s+|merged\s+from\s+|crystallized\s+from\s+|that\s+tranche\s+absorbed\s+|…\s+and\s+\d+\s+more\s+stored\s+parents)/i;
export const INV_LOTS_CONT_RE = /continue\s+with\s+(@inv\/lots\s+.+)$/i;
export const INV_LOTS_NOTICE_RE =
  /^(?:No such (?:lot|endpoint)\.|Usage:\s*@inv\/|That is too many lots\.|How much\?|A grade is 0 to 100\.|Indivisible\b|Cannot merge\b|Merged\b|Split\b|Dissolved\b|Crystallized\b)/i;

export function foldInventoryLotsLines(
  current: readonly string[],
  rawLine: string,
): string[] | null {
  const trimmed = rawLine.trim();
  if (!trimmed) return null;
  const sublines = trimmed.split(/\r?\n/).map((l) => l.trim()).filter(Boolean);
  if (sublines.length === 0) return null;

  if (sublines.some((l) => INV_LOTS_HEAD_RE.test(l))) {
    return [trimmed];
  }
  const relevant = sublines.some(
    (l) =>
      INV_LOT_ROW_RE.test(l) ||
      INV_LOT_DETAIL_RE.test(l) ||
      INV_LOT_LINEAGE_RE.test(l) ||
      INV_LOTS_CONT_RE.test(l) ||
      INV_LOTS_NOTICE_RE.test(l) ||
      /^\(none\)$/i.test(l),
  );
  if (!relevant) return null;
  const next = [...current, trimmed];
  if (next.length > 80) next.splice(0, next.length - 80);
  return next;
}

export const BAY_STANDS_RE = /^(.+?)\s*\((#\d+)\)\s+stands\s+in\s+a\s+(.+?)\.?$/i;
/** `show` in `port/bay_work/command.rs` for a hull that no bay and no workshop works on: the reason is any sentence. */
const BAY_REASON_HEAD_RE = /^(.+?)\s*\((#\d+)\):\s+(.+)$/;
export const BAY_CONDITION_RE = /^Condition:\s*([a-z0-9_-]+)\.?$/i;
export const BAY_SECTION_RE = /^([a-z0-9_.-]+(?:\s+[a-z0-9_.-]+)?)\s{2,}([a-z0-9_-]+)\s+(\d+)\s*\/\s*(\d+)$/i;
export const BAY_SECTION_COMPACT_RE = /^([a-z0-9_.-]+)\s+([a-z0-9_-]+)\s+(\d+)\/(\d+)$/i;
export const BAY_COMP_ROUNDS_RE = /^([a-z0-9_.-]+(?:\s+[a-z0-9_.-]+)?)\s+([a-z0-9_-]+)\s+(\d+)\/(\d+)\s+rounds$/i;
export const BAY_COMP_INDENT_RE = /^\s{6,}([a-z0-9_.-]+(?:\s+[a-z0-9_.-]+)?)\s{2,}([a-z0-9_-]+)(?:\s+(\d+)\/(\d+)\s+rounds)?\s*$/i;
export const BAY_ALL_QUOTE_RE = /^all\s{2,}(.+?)\s{2,}(\d+h\d{2})$/i;
export const BAY_FLOOR_QUOTE_RE = /^floor\s{2,}(.+?)\s{2,}the\s+berth's\s+cost/i;
export const BAY_JOB_QUOTE_RE =
  /^(armor|rebuild|mend|unjam|replace|rearm|recharge|fit)\s+(.+?)\s{2,}(no\s+fee|[0-9,.]+\s*cr)\s{2,}(\d+h\d{2})$/i;
export const BAY_STORE_PART_PRICE_RE = /^the\s+part\s{2,}(.+?)\s{2,}from\s+the\s+workshop's\s+stores$/i;
/** `NO_PART` in `port/bay_work/mod.rs`, and the same line for a workshop that keeps no stores. */
export const BAY_STORE_PART_NONE_RE = /^(?:The\s+workshop\s+has\s+no\s+.+\s+in\s+its\s+stores;|That\s+workshop\s+keeps\s+no\s+stores\.)/i;
export const BAY_HOLD_DRAW_RE = /^From\s+the\s+carrier's\s+hold,\s+all\s+of\s+it:\s*(.+?)\.?$/i;
export const BAY_MAG_SPLIT_RE = /^Rounds\s+(?:from\s+her\s+hold|bought\s+from\s+the\s+workshop's\s+stores):.+$/i;
export const BAY_BALE_AFTER_RE = /^Her\s+bale\s+after\s+it:\s*(\d+)\s+kg\s+of\s+alloys\s+and\s+(\d+)\s+kg\s+of\s+fittings\s+left\.?$/i;
export const BAY_ELSEWHERE_RE = /^(.+?)\s+needs\s+a\s+workshop\.?$/i;
export const BAY_HELD_FOR_RE = /^(.+?)\s+is\s+held\s+for\s+(.+?):/i;
export const BAY_AT_RISK_RE = /^At\s+your\s+risk:\s+the\s+claim\s+on\s+her\s+is\s+open/i;
export const BAY_ACTION_NOTICE_RE =
  /^(?:.+?\s+is\s+(?:towed\s+out\s+of\s+her\s+carrier's\s+bay|stowed\s+(?:back\s+)?in\s+the?\s*.+?'s\s+bay)|.+?\s+comes\s+off\s+#\d+\s+and\s+goes\s+to\s+the\s+carrier's\s+hold|#\d+\s+is\s+broken\s+up:|#\d+'s\s+bale\s+goes\s+back\s+to\s+the\s+workshop:)/i;
export const BAY_RIGHT_RE = /^Your\s+right:\s*(.+?)\.?$/i;
export const BAY_NO_RIGHT_RE = /^You\s+hold\s+no\s+right\s+to\s+have\s+this\s+hull\s+worked\s+on\.?$/i;
export const BAY_ORDER_ROW_RE = /^Order\s+(\d+):\s+(.+?)\s+for\s+([^,]+),\s*(.+?)\.?$/i;
export const BAY_ORDER_TAKEN_RE = /^Order\s+(\d+)\s+taken\s+in\s+the\s+([^:]+):\s*(.+)$/i;

/** A crew list names its people the same way, so the line below decides: a report goes on with the hull itself. */
export function matchBayReasonHead(line: string, below: string | undefined): RegExpExecArray | null {
  const next = (below ?? "").trim();
  return BAY_CONDITION_RE.test(next) || BAY_RIGHT_RE.test(next) || BAY_NO_RIGHT_RE.test(next)
    ? BAY_REASON_HEAD_RE.exec(line)
    : null;
}

/**
 * Wave J + Wave NW: Rolling accumulator for all `+bay` / `+bay/*` server lines.
 */
export function foldBayLines(current: readonly string[], rawLine: string): string[] | null {
  if (!rawLine || !rawLine.trim()) return null;
  const sublines = rawLine.split(/\r?\n/).filter((l) => l.trim().length > 0);
  if (sublines.length === 0) return null;

  if (
    sublines.some((l, i) => BAY_STANDS_RE.test(l.trim()) || matchBayReasonHead(l.trim(), sublines[i + 1]) !== null)
  ) {
    return [rawLine];
  }

  if (
    sublines.some((l) => {
      const t = l.trim();
      return (
        BAY_CONDITION_RE.test(t) ||
        BAY_SECTION_RE.test(t) ||
        BAY_SECTION_COMPACT_RE.test(t) ||
        BAY_COMP_ROUNDS_RE.test(t) ||
        BAY_COMP_INDENT_RE.test(l) ||
        BAY_ALL_QUOTE_RE.test(t) ||
        BAY_FLOOR_QUOTE_RE.test(t) ||
        BAY_JOB_QUOTE_RE.test(t) ||
        BAY_STORE_PART_PRICE_RE.test(t) ||
        // Without the quote's indent it is the refusal of an order, and no part of the quote.
        (BAY_STORE_PART_NONE_RE.test(t) && /^\s/.test(l)) ||
        BAY_HOLD_DRAW_RE.test(t) ||
        BAY_MAG_SPLIT_RE.test(t) ||
        BAY_BALE_AFTER_RE.test(t) ||
        BAY_ELSEWHERE_RE.test(t) ||
        BAY_HELD_FOR_RE.test(t) ||
        BAY_AT_RISK_RE.test(t) ||
        BAY_ACTION_NOTICE_RE.test(t) ||
        BAY_RIGHT_RE.test(t) ||
        BAY_NO_RIGHT_RE.test(t) ||
        BAY_ORDER_ROW_RE.test(t) ||
        BAY_ORDER_TAKEN_RE.test(t) ||
        /^Built\s+on\s+this\s+floor;/i.test(t) ||
        /^Berthed\s+in\s+this\s+workshop;/i.test(t) ||
        /^Scrapped:/i.test(t) ||
        /^The\s+bay's\s+stores\s+are\s+still\s+settling/i.test(t) ||
        /^Nothing\s+needs\s+doing\.?$/i.test(t)
      );
    })
  ) {
    const next = [...current, rawLine];
    if (next.length > 64) next.splice(0, next.length - 64);
    return next;
  }

  return null;
}

export const CORE_SHOP_RE = /^The\s+(.+?)\s+stands\s+at\s+(.+?)\.?$/i;
export const CORE_SHOP_WIRE_RE = /^The\s+(.+?)\s+takes\s+orders\s+by\s+wire;/i;
export const CORE_IN_HAND_RE = /^In\s+your\s+hands:\s*(.+?),\s+a\s+governed\s+Class\s+(I{1,3})\s+core\.?$/i;
export const CORE_DELIVERED_RE = /^The\s+shop\s+delivers\s+(.+?)\s+into\s+your\s+hands:\s+a\s+governed\s+Class\s+(I{1,3})\s+core/i;
export const CORE_WORKING_RE = /^The\s+counter\s+is\s+(.+?):\s*(.+?)\.?$/i;
export const CORE_NOTHING_RE = /^You\s+hold\s+no\s+governed\s+core\s+and\s+the\s+counter\s+is\s+doing\s+nothing\s+for\s+you\.?$/i;
export const CORE_BUY_PREVIEW_RE = /^A\s+governed\s+Class\s+(I{1,3})\s+core:\s*(.+?),\s*made\s+in\s+([^\s]+)\s+IC\s+hours/i;
export const CORE_BUY_QUEUED_RE = /^The\s+counter\s+takes\s+your\s+order\s+for\s+a\s+Class\s+(I{1,3})\s+core,\s*(.+?)\.(?:\s|$)/i;
export const CORE_FIT_PREVIEW_RE = /^Fitting\s+(.+?)\s+to\s+the\s+(.+?):\s*([^,]+),\s*([^\s]+)\s+IC\s+hours/i;
export const CORE_FIT_QUEUED_RE = /^The\s+counter\s+takes\s+the\s+(.+?)\s+in\s+hand\s+to\s+fit\s+(.+?),\s*(.+?)\.(?:\s|$)/i;
export const CORE_OFFER_ROW_RE =
  /^Core\s+#(\d+)([^:]*):\s*(.+?)\s+to\s+(.+?),\s*([^;]+);\s*(\d+)\s+days?\s+left\s+to\s+accept\s+it\.?$/i;
export const CORE_NO_OFFERS_RE = /^No\s+core\s+offers\s+stand\s+to\s+or\s+from\s+you\.?$/i;
export const CORE_SELL_QUOTE_RE =
  /^The\s+fitting\s+shop\s+pays\s+(.+?)\s+for\s+core\s+#(\d+)\s+and\s+takes\s+its\s+title\./i;
export const CORE_SELL_SUBMITTED_RE = /^You\s+hand\s+core\s+#(\d+)\s+across\s+the\s+counter\.?$/i;
export const CORE_OFFER_POSTED_RE =
  /^You\s+offer\s+(?:the\s+.+?\s+with\s+her\s+)?core\s+#(\d+)\s+to\s+(.+?)\s+for\s+([^;]+);/i;
export const CORE_OFFER_WITHDRAWN_RE = /^Your\s+offer\s+of\s+core\s+#(\d+)\s+is\s+withdrawn\.?$/i;
export const END_USER_UNLISTED_RE =
  /^The\s+Registry\s+does\s+not\s+list\s+you\s+as\s+a\s+Class\s+III\s+end\s+user\.\s*\+enduser\/apply\s+registers\s+you:\s*(.+?),\s+/i;
export const END_USER_REQUIRED_RE =
  /^A\s+Class\s+III\s+core\s+is\s+built\s+only\s+for\s+a\s+registered\s+end\s+user;\s*\+enduser\/apply\s+registers\s+you\.?$/i;
export const END_USER_PREVIEW_RE =
  /^The\s+Registry\s+registers\s+you\s+as\s+a\s+Class\s+III\s+end\s+user\s+for\s+(.+?),\s*once\./i;
export const END_USER_LISTED_RE =
  /^The\s+Registry\s+lists\s+you\s+as\s+a\s+Class\s+III\s+end\s+user,\s*account\s+#(\d+)\./i;
export const END_USER_DONE_RE =
  /^The\s+Registry\s+lists\s+you\s+as\s+a\s+Class\s+III\s+end\s+user:\s*([^\s]+)\s+paid,\s*account\s+#(\d+)\.?$/i;
export const END_USER_SUSPENDED_RE =
  /^The\s+Registry\s+has\s+suspended\s+your\s+Class\s+III\s+end-user\s+registration,\s*account\s+#(\d+)\./i;

/**
 * Wave J: Rolling accumulator for `+core` and `+core/offers` server lines.
 */
export function foldCoreLines(current: readonly string[], rawLine: string): string[] | null {
  const trimmed = rawLine.trim();
  if (!trimmed) return null;
  const sublines = trimmed.split(/\r?\n/).map((l) => l.trim()).filter(Boolean);
  if (sublines.length === 0) return null;

  if (sublines.some((l) => CORE_SHOP_RE.test(l) || CORE_SHOP_WIRE_RE.test(l))) {
    // Keep any existing resale offers & end-user status while resetting the counter snapshot.
    const keptMeta = current.filter((line) =>
      line
        .split(/\r?\n/)
        .some((s) => {
          const t = s.trim();
          return (
            CORE_OFFER_ROW_RE.test(t) ||
            END_USER_UNLISTED_RE.test(t) ||
            END_USER_PREVIEW_RE.test(t) ||
            END_USER_LISTED_RE.test(t) ||
            END_USER_DONE_RE.test(t) ||
            END_USER_SUSPENDED_RE.test(t)
          );
        }),
    );
    return [...keptMeta, trimmed];
  }

  if (sublines.some((l) => CORE_NO_OFFERS_RE.test(l))) {
    const keptShop = current.filter(
      (line) => !line.split(/\r?\n/).some((s) => CORE_OFFER_ROW_RE.test(s.trim()) || CORE_NO_OFFERS_RE.test(s.trim())),
    );
    return [...keptShop, trimmed];
  }

  if (
    sublines.some(
      (l) =>
        CORE_IN_HAND_RE.test(l) ||
        CORE_DELIVERED_RE.test(l) ||
        CORE_WORKING_RE.test(l) ||
        CORE_NOTHING_RE.test(l) ||
        CORE_BUY_PREVIEW_RE.test(l) ||
        CORE_BUY_QUEUED_RE.test(l) ||
        CORE_FIT_PREVIEW_RE.test(l) ||
        CORE_FIT_QUEUED_RE.test(l) ||
        CORE_OFFER_ROW_RE.test(l) ||
        CORE_SELL_QUOTE_RE.test(l) ||
        CORE_SELL_SUBMITTED_RE.test(l) ||
        CORE_OFFER_POSTED_RE.test(l) ||
        CORE_OFFER_WITHDRAWN_RE.test(l) ||
        END_USER_UNLISTED_RE.test(l) ||
        END_USER_REQUIRED_RE.test(l) ||
        END_USER_PREVIEW_RE.test(l) ||
        END_USER_LISTED_RE.test(l) ||
        END_USER_DONE_RE.test(l) ||
        END_USER_SUSPENDED_RE.test(l),
    )
  ) {
    const next = [...current, trimmed];
    if (next.length > 40) next.splice(0, next.length - 40);
    return next;
  }

  return null;
}

export type LicenseBadgeState = "none" | "active" | "grace" | "lapsed" | "suspended" | "preview";

export interface ParsedLicenseStatus {
  state: LicenseBadgeState;
  badgeLabel: string;
  issuer: string | null;
  account: string | null;
  untilText: string | null;
  daysLeft: number | null;
  feeText: string | null;
  detailText: string;
}

export interface ParsedAccountStanding {
  license: ParsedLicenseStatus | null;
}

const LIC_NONE_RE = /^You\s+hold\s+no\s+prospecting\s+license\.\s*(.+)$/i;
const LIC_ACTIVE_RE =
  /^Your\s+prospecting\s+license\s+from\s+the\s+([^,]+),\s*account\s+#([^:]+):\s*in\s+force\s+until\s+([^(]+?)\s*\((\d+)\s+IC\s+days\s+left\)/i;
const LIC_GRACE_RE =
  /^Your\s+prospecting\s+license\s+from\s+the\s+([^,]+),\s*account\s+#([^:]+):\s*it\s+ended\s+at\s+([^;]+);\s*its\s+grace\s+runs\s+to\s+([^.]+)\./i;
const LIC_LAPSED_RE = /^Your\s+license\s+lapsed\s+at\s+([^.]+)\./i;
const LIC_SUSPENDED_RE = /^The\s+(.+?)\s+has\s+suspended\s+your\s+prospecting\s+license,\s*account\s+#([^.]+)\./i;
const LIC_PREVIEW_RE =
  /^The\s+(.+?)\s+(?:licenses\s+you\s+to\s+prospect\s+at\s+its\s+sites\s+for|extends\s+your\s+license\s+by)\s+(\d+)\s+IC\s+days.*?(?:until|to)\s+([^,]+),\s+for\s+(.+?)\.(?:\s|$)/i;
// Review B-144: `ic_stamp` contains a colon (`05-12 08:30`), so match up to `: <fee> paid` greedily-safely.
const LIC_BOUGHT_RE =
  /^The\s+(.+?)\s+(?:licenses\s+you\s+to\s+prospect\s+at\s+its\s+sites\s+until|extends\s+your\s+license\s+to)\s+(.+?):\s*([\d.,]+\s*cr)\s+paid/i;

/**
 * Wave J: Rolling accumulator for `+license` status lines.
 */
export function foldAccountStandingLines(
  current: readonly string[],
  rawLine: string,
): string[] | null {
  const trimmed = rawLine.trim();
  if (!trimmed) return null;
  const sublines = trimmed.split(/\r?\n/).map((l) => l.trim()).filter(Boolean);
  if (sublines.length === 0) return null;

  const isLicense = sublines.some(
    (l) =>
      LIC_NONE_RE.test(l) ||
      LIC_ACTIVE_RE.test(l) ||
      LIC_GRACE_RE.test(l) ||
      LIC_LAPSED_RE.test(l) ||
      LIC_SUSPENDED_RE.test(l) ||
      LIC_PREVIEW_RE.test(l) ||
      LIC_BOUGHT_RE.test(l),
  );
  if (!isLicense) return null;

  const filtered = current.filter((existing) => {
    const subs = existing.split(/\r?\n/).map((l) => l.trim());
    if (
      subs.some(
        (l) =>
          LIC_NONE_RE.test(l) ||
          LIC_ACTIVE_RE.test(l) ||
          LIC_GRACE_RE.test(l) ||
          LIC_LAPSED_RE.test(l) ||
          LIC_SUSPENDED_RE.test(l) ||
          LIC_PREVIEW_RE.test(l) ||
          LIC_BOUGHT_RE.test(l),
      )
    ) {
      return false;
    }
    return true;
  });
  filtered.push(trimmed);
  return filtered;
}

/**
 * Wave J: Parses verbatim `+license` lines into a compact visual badge.
 */
export function parseAccountStandingLines(lines: readonly string[]): ParsedAccountStanding {
  let license: ParsedLicenseStatus | null = null;

  for (const rawBlock of lines) {
    for (const rawLine of rawBlock.split(/\r?\n/)) {
      const line = rawLine.trim();
      if (!line) continue;

      const am = LIC_ACTIVE_RE.exec(line);
      if (am && am[1] && am[2] && am[3] && am[4]) {
        const days = Number.parseInt(am[4], 10) || 0;
        license = {
          state: "active",
          badgeLabel: `Active · ${days}d left`,
          issuer: am[1].trim(),
          account: am[2].trim(),
          untilText: am[3].trim(),
          daysLeft: days,
          feeText: null,
          detailText: `In force until ${am[3].trim()} (Account #${am[2].trim()})`,
        };
        continue;
      }

      const gm = LIC_GRACE_RE.exec(line);
      if (gm && gm[1] && gm[2] && gm[3] && gm[4]) {
        license = {
          state: "grace",
          badgeLabel: "Grace Period",
          issuer: gm[1].trim(),
          account: gm[2].trim(),
          untilText: gm[4].trim(),
          daysLeft: 0,
          feeText: null,
          detailText: `Ended ${gm[3].trim()} · grace runs to ${gm[4].trim()}`,
        };
        continue;
      }

      const lm = LIC_LAPSED_RE.exec(line);
      if (lm && lm[1]) {
        license = {
          state: "lapsed",
          badgeLabel: "Lapsed",
          issuer: null,
          account: null,
          untilText: lm[1].trim(),
          daysLeft: 0,
          feeText: null,
          detailText: `Lapsed at ${lm[1].trim()} — renew to work Registry ore`,
        };
        continue;
      }

      const sm = LIC_SUSPENDED_RE.exec(line);
      if (sm && sm[1] && sm[2]) {
        license = {
          state: "suspended",
          badgeLabel: "Suspended",
          issuer: sm[1].trim(),
          account: sm[2].trim(),
          untilText: null,
          daysLeft: 0,
          feeText: null,
          detailText: `Suspended by ${sm[1].trim()} (Account #${sm[2].trim()})`,
        };
        continue;
      }

      const nm = LIC_NONE_RE.exec(line);
      if (nm && nm[1]) {
        const feeM = /([\d.,]+\s*cr)\s+for\s+(\d+)\s+IC\s+days/i.exec(nm[1]);
        license = {
          state: "none",
          badgeLabel: "No License",
          issuer: "Freeport Registry",
          account: null,
          untilText: null,
          daysLeft: 0,
          feeText: feeM && feeM[1] ? feeM[1].trim() : null,
          detailText: feeM && feeM[1] && feeM[2]
            ? `Unlicensed (${feeM[1].trim()} for ${feeM[2]} IC days)`
            : "No prospecting license held",
        };
        continue;
      }

      const pm = LIC_PREVIEW_RE.exec(line);
      if (pm && pm[1] && pm[2] && pm[3] && pm[4]) {
        license = {
          state: "preview",
          badgeLabel: `Quote · ${pm[4].trim()}`,
          issuer: pm[1].trim(),
          account: null,
          untilText: pm[3].trim(),
          daysLeft: Number.parseInt(pm[2], 10) || null,
          feeText: pm[4].trim(),
          detailText: `${pm[2]} IC days until ${pm[3].trim()} for ${pm[4].trim()}`,
        };
        continue;
      }

      const bm = LIC_BOUGHT_RE.exec(line);
      if (bm && bm[1] && bm[2] && bm[3]) {
        license = {
          state: "active",
          badgeLabel: "Active",
          issuer: bm[1].trim(),
          account: null,
          untilText: bm[2].trim(),
          daysLeft: null,
          feeText: bm[3].trim(),
          detailText: `Active until ${bm[2].trim()} (${bm[3].trim()} paid)`,
        };
      }
    }
  }

  return { license };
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

export const SALVAGE_NO_CLAIMS_RE = /^You\s+stand\s+in\s+no\s+salvage\s+claim\.?$/i;
export const SALVAGE_CLAIM_ROW_RE =
  /^#(\d+)\s+the\s+(.+?)\s+[—-]\s+recovered\s+at\s+(.+?),\s+in\s+the\s+(.+?)'s\s+bay;\s*(.+?);\s*([^;]+?)\.?$/i;
export const SALVAGE_FORSALE_HEAD_RE = /^Hulls\s+for\s+sale\s+by\s+the\s+recovery\s+houses:?$/i;
export const SALVAGE_NONE_FORSALE_RE = /^No\s+recovery\s+house\s+has\s+a\s+hull\s+for\s+sale\.?$/i;
export const SALVAGE_FORSALE_ROW_RE =
  /^#(\d+)\s+(.+?),\s+restored\s+by\s+(.+?)\s+at\s+(.+?):\s*(.+?)\.?$/i;
export const SALVAGE_BUY_PREVIEW_RE =
  /^(.+?)\s+sells\s+the\s+(.+?),\s+berthed\s+in\s+its\s+workshop\s+at\s+(.+?),\s+for\s+(.+?)\.\s+Her\s+title\s+passes/i;
export const SALVAGE_BUY_FILED_RE =
  /^The\s+Registry\s+writes\s+the\s+sale\s+of\s+the\s+(.+?):\s*(.+?)\s+is\s+held\s+against\s+it/i;
export const SALVAGE_INSPECTED_RE =
  /^You\s+read\s+the\s+(.+?)'s\s+black\s+box:\s*(.+?)\.\s+What\s+you\s+read\s+is\s+your\s+evidence/i;
export const SALVAGE_NOTICE_RE =
  /^(?:You\s+(?:would\s+(?:file|contest|hand|authorize|ask|refuse)|file\s+(?:a\s+salvage|your\s+contest)|hand\s+your\s+evidence|authorize)|The\s+registry\s+(?:has\s+sent|records\s+your\s+refusal|awards|vacates)|Post\s+a\s+retrieval\s+of|Retrieval\s+job\s+\S+\s+posted)/i;

/** Wave OA: Rolling accumulator for `+salvage`, `+salvage/forsale`, and legal recovery replies. */
export function foldSalvageDeskLines(current: readonly string[], rawLine: string): string[] | null {
  const trimmed = rawLine.trim();
  if (!trimmed) return null;
  const sublines = trimmed.split(/\r?\n/).map((l) => l.trim()).filter(Boolean);
  if (sublines.length === 0) return null;

  if (sublines.some((l) => SALVAGE_FORSALE_HEAD_RE.test(l) || SALVAGE_NONE_FORSALE_RE.test(l))) {
    const keptClaims = current.filter(
      (block) =>
        !block
          .split(/\r?\n/)
          .some(
            (s) =>
              SALVAGE_FORSALE_HEAD_RE.test(s.trim()) ||
              SALVAGE_FORSALE_ROW_RE.test(s.trim()) ||
              SALVAGE_NONE_FORSALE_RE.test(s.trim()),
          ),
    );
    return [...keptClaims, trimmed];
  }

  if (sublines.some((l) => SALVAGE_NO_CLAIMS_RE.test(l))) {
    const keptRest = current.filter(
      (block) =>
        !block
          .split(/\r?\n/)
          .some((s) => SALVAGE_CLAIM_ROW_RE.test(s.trim()) || SALVAGE_NO_CLAIMS_RE.test(s.trim())),
    );
    return [...keptRest, trimmed];
  }

  if (
    sublines.some(
      (l) =>
        SALVAGE_CLAIM_ROW_RE.test(l) ||
        SALVAGE_FORSALE_ROW_RE.test(l) ||
        SALVAGE_BUY_PREVIEW_RE.test(l) ||
        SALVAGE_BUY_FILED_RE.test(l) ||
        SALVAGE_INSPECTED_RE.test(l) ||
        SALVAGE_NOTICE_RE.test(l),
    )
  ) {
    const next = [...current, trimmed];
    if (next.length > 48) next.splice(0, next.length - 48);
    return next;
  }

  return null;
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

/** Adds the lines of one message that belong to a desk. The server can put several lines in one message (53a B-079). */
function foldDeskLines(
  prev: readonly string[],
  raw: string,
  belongs: (line: string) => boolean,
): string[] | null {
  const lines = (raw ?? "").split(/\r?\n/).map((line) => line.trim()).filter(belongs);
  return lines.length > 0 ? [...prev, ...lines].slice(-80) : null;
}

export const TREASURY_ACCOUNT_ROW_RE =
  /^#(\d+)\s+(.+?)\s+([A-Za-z0-9_.:-]+)\s+=\s+(.+?)\s+\[([^\]]+)\](\s+\(approval rule\))?$/i;
export const TREASURY_APPROVAL_ROW_RE =
  /^#(\d+)\s+[—-]\s+requested\s+by\s+(.+?),\s+(\d+)\s+approval\(s\)\s+so\s+far,\s+account\(s\)\s+(.+?)(?:\s+\(yours\))?(?:\s+\[approved\])?$/i;
export const TREASURY_HOLD_ROW_RE =
  /^#(\d+)\s+(#\d+|an\s+account)\s+(.+?)\s+\[(held|captured|released|expired)\]$/i;
export const TREASURY_OBLIGATION_ROW_RE =
  /^#(\d+)\s+(#\d+|an\s+account)\s+(?:→|->)\s+(#\d+|an\s+account)\s+(.+?)\s+\[([^\]]+)\]$/i;
export const TREASURY_CONTRACT_ROW_RE =
  /^#(\d+)\s+"([^"]+)"\s+[—-]\s+(.+?)(?:\s+\((\d+)\s+part(?:y|ies)\))?$/i;
export const TREASURY_EMPTY_OR_NOTICE_RE =
  /^(?:No accounts\.|No approval requests await you\.|No holds\.|No obligations\.|No contracts\.|Account #\d+|Approval #\d+|Request #\d+|Hold #\d+|Obligation #\d+|Contract #\d+|Approval required: request #\d+|Approved request #\d+|Denied request #\d+|Paid\b|Transferred\b|Released\b|Captured\b|\(store \[ECONOMY FROZEN\]\))/i;
/** The end of a list that was cut (`emit_list` in `crates/mush-economy/src/commands.rs`). It names no list. */
export const TREASURY_CUT_RE = /^\((\d+) more\)$/;

export function isTreasuryGovernanceLine(rawLine: string): boolean {
  const s = (rawLine ?? "").trim();
  if (!s) return false;
  return (
    TREASURY_ACCOUNT_ROW_RE.test(s) ||
    TREASURY_APPROVAL_ROW_RE.test(s) ||
    TREASURY_HOLD_ROW_RE.test(s) ||
    TREASURY_OBLIGATION_ROW_RE.test(s) ||
    TREASURY_CONTRACT_ROW_RE.test(s) ||
    TREASURY_CUT_RE.test(s) ||
    TREASURY_EMPTY_OR_NOTICE_RE.test(s)
  );
}

export const foldTreasuryGovernanceLines = (prev: readonly string[], raw: string): string[] | null =>
  foldDeskLines(prev, raw, isTreasuryGovernanceLine);

// Note: `@vault/list` ALWAYS contains `— owner ` whereas `@asset/list` never uses the `owner ` prefix.
export const FLEET_VAULT_ROW_RE = /^#(\d+)\s+(.+?)\s+[—-]\s+owner\s+(.+?)\s+\[([^\]]+)\]$/i;
export const FLEET_ASSET_ROW_RE = /^#(\d+)\s+(.+?)\s+[—-]\s+(?!owner\s+)(.+?)\s+\[([^\]]+)\](\s+FROZEN)?$/i;
export const FLEET_ASSET_SHOW_HEAD_RE = /^asset\s+#(\d+)\s+[—-]\s+title\s+(.+?)\s+\[([^\]]+)\]$/i;
export const FLEET_ASSET_ASSIGNED_RE = /^assigned\s+to\s+(.+?)\s+\(([^)]*)\)$/i;
export const FLEET_ASSET_ENC_RE = /^encumbrances:\s*(\d+)$/i;
export const FLEET_ASSET_STOLEN_RE = /^REPORTED\s+STOLEN\s+(.+)$/i;
export const FLEET_ASSET_MORE_RE = /^\(more\s+[—-]\s+@asset\/list\s+after=#(\d+)\)$/i;
export const FLEET_VAULT_SHOW_HEAD_RE = /^vault\s+#(\d+)\s+"([^"]+)"\s+[—-]\s+owner\s+(.+?)\s+\[([^\]]+)\]$/i;
export const FLEET_VAULT_BACKING_RE = /^backing\s+#(\d+)\s+\((.+)\)$/i;
export const FLEET_VAULT_HOLDS_RE = /^holds\s+#(\d+)\s+\((.+)\)$/i;
export const FLEET_GRANT_MORE_RE = /^More:\s+@unitgrant\/list\s+(\d+)$/i;
export const FLEET_CUSTODY_NOTICE_RE =
  /^(?:No assets\.|No vaults\.|No visible unit grants\.|Unit permission is (?:currently allowed|unavailable)\.|Title transferred\b|Assigned\b|Unassigned\b|Maintenance payer\b|Reported stolen\b|Written off\b|Deposited\b|Withdrawn\b|Vault #\d+|Asset #\d+|Created vault #\d+|unassigned|empty|\(\d+\s+more\)|contents unavailable)/i;

export function isUnitGrantJsonLine(trimmed: string): boolean {
  return (
    trimmed.startsWith("{") &&
    trimmed.endsWith("}") &&
    trimmed.includes('"capability"') &&
    trimmed.includes('"grantor"') &&
    trimmed.includes('"grantee"')
  );
}

export function isFleetCustodyLine(rawLine: string): boolean {
  const s = (rawLine ?? "").trim();
  if (!s) return false;
  return (
    isUnitGrantJsonLine(s) ||
    FLEET_VAULT_ROW_RE.test(s) ||
    FLEET_ASSET_ROW_RE.test(s) ||
    FLEET_ASSET_SHOW_HEAD_RE.test(s) ||
    FLEET_ASSET_ASSIGNED_RE.test(s) ||
    FLEET_ASSET_ENC_RE.test(s) ||
    FLEET_ASSET_STOLEN_RE.test(s) ||
    FLEET_ASSET_MORE_RE.test(s) ||
    FLEET_VAULT_SHOW_HEAD_RE.test(s) ||
    FLEET_VAULT_BACKING_RE.test(s) ||
    FLEET_VAULT_HOLDS_RE.test(s) ||
    FLEET_GRANT_MORE_RE.test(s) ||
    FLEET_CUSTODY_NOTICE_RE.test(s)
  );
}

export const foldFleetCustodyLines = (prev: readonly string[], raw: string): string[] | null =>
  foldDeskLines(prev, raw, isFleetCustodyLine);

export const WRECK_SITE_RE =
  /^Wreck\s+#(\d+)\s+\(in\s+#(\d+)\):\s+endpoint\s+(\d+)\s+[—-]\s+@salvage\/recover\s+(\d+\/\d+)\/<lot>=<endpoint>$/i;
export const WRECK_TRUNC_RE = /^\(more than \d+ recoverable sites;.*$/i;
export const INV_SHOW_HEAD_RE = /^(?:vault#)?(\d+)\s+[—-]\s+([A-Za-z][A-Za-z0-9_\s-]{0,32})$/;
export const INV_QUARANTINE_RE = /^QUARANTINED:\s+(.+)$/i;
export const INV_POOL_ROW_RE = /^([A-Za-z0-9_.:-]+)\s+[—-]\s+(\d+)\s+held\s+reservation\(s\)$/i;
export const INV_RES_HEAD_RE = /^Reservations\s+at\s+([^:]+):$/i;
export const INV_RES_ROW_RE = /^([A-Za-z0-9_.:-]+)\s+([\d,]+)\s+[×x]\s+([0-9a-f]+)\s+[—-]\s+([A-Za-z0-9_]+)$/i;
export const INV_CONT_SHOW_RE = /continue\s+with\s+@inv\/show\s+\d+\s+after=([^\s]+)/i;
export const INV_CONT_RES_RE = /continue\s+with\s+@inv\/reservations\s+\d+\s+after=([^\s]+)/i;
export const SHIP_MIND_ABOARD_RE =
  /^(.+?)\s+is\s+sealed\s+aboard\s+the\s+(.+?)\s+under\s+license\s+(\d+),\s+at\s+Class\s+(I{1,3})\.?$/i;
export const SHIP_MIND_SEALED_RE =
  /^The\s+Registry\s+admits\s+the\s+claim:\s+(.+?)\s+is\s+sealed\s+aboard\s+the\s+(.+?)\s+at\s+Class\s+(I{1,3})\.?$/i;
export const SHIP_MIND_ADMITTING_RE =
  /^The\s+Registry\s+is\s+admitting\s+license\s+(\d+)'s\s+claim\s+on\s+the\s+(.+?)\.?$/i;
export const SHIP_MIND_NONE_RE = /^No\s+mind\s+is\s+sealed\s+aboard\s+the\s+(.+?)\./i;
export const SHIP_MIND_UNSEALED_RE = /^The\s+mind\s+aboard\s+the\s+(.+?)\s+is\s+unsealed/i;
export const SHIP_MIND_CLOSING_RE = /^The\s+claim\s+on\s+the\s+mind\s+last\s+sealed\s+aboard\s+the\s+(.+?)\s+is\s+closing\.?$/i;
export const SHIP_MIND_UNFIT_RE = /^(.+?)\s+was\s+sealed\s+aboard\s+the\s+(.+?)\.?$/i;
export const SHIP_MIND_NO_CORE_RE = /^The\s+(.+?)\s+carries\s+no\s+core;/i;
export const SHIP_MIND_REFUSED_RE = /^The\s+Registry\s+(?:did|would)\s+not\s+admit\s+/i;
export const SHIP_MIND_HOLDS_HER_RE = /^The\s+(.+?)\s+is\s+held\s+as\s+she\s+is\s+while\s+a\s+mind\s+is\s+sealed\s+aboard:/i;
export const WRECK_LEDGER_NOTICE_RE =
  /^(?:\(nothing to recover\)|\(nothing pooled here\)|\(none\)|Seal license \d+ aboard|Unseal the mind aboard|The .+ has no mind sealed aboard|Minds cannot be sealed aboard)/i;

export function isWreckAndLedgerLine(rawLine: string): boolean {
  const s = (rawLine ?? "").trim();
  if (!s) return false;
  return (
    WRECK_SITE_RE.test(s) ||
    WRECK_TRUNC_RE.test(s) ||
    INV_SHOW_HEAD_RE.test(s) ||
    INV_QUARANTINE_RE.test(s) ||
    INV_POOL_ROW_RE.test(s) ||
    INV_RES_HEAD_RE.test(s) ||
    INV_RES_ROW_RE.test(s) ||
    INV_CONT_SHOW_RE.test(s) ||
    INV_CONT_RES_RE.test(s) ||
    SHIP_MIND_ABOARD_RE.test(s) ||
    SHIP_MIND_SEALED_RE.test(s) ||
    SHIP_MIND_ADMITTING_RE.test(s) ||
    SHIP_MIND_NONE_RE.test(s) ||
    SHIP_MIND_UNSEALED_RE.test(s) ||
    SHIP_MIND_CLOSING_RE.test(s) ||
    SHIP_MIND_UNFIT_RE.test(s) ||
    SHIP_MIND_NO_CORE_RE.test(s) ||
    SHIP_MIND_REFUSED_RE.test(s) ||
    SHIP_MIND_HOLDS_HER_RE.test(s) ||
    WRECK_LEDGER_NOTICE_RE.test(s)
  );
}

export const foldWreckAndLedgerLines = (prev: readonly string[], raw: string): string[] | null =>
  foldDeskLines(prev, raw, isWreckAndLedgerLine);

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

export const MIND_ROW_RE =
  /^([A-Za-z0-9]{8})\s{2,}(.+?)\s{2,}(sealed|open-resale|open)\s+class\s+([A-Za-z0-9]+)\s+(\S+)\s+(\d+)\+(\d+)\s+days(?:\s+(.*))?$/i;
export const MIND_MORE_RE = /^More:\s+\+minds\/next\s+([A-Za-z0-9]{8})$/i;
export const MIND_DETAIL_RE = /^Listing\s+([A-Za-z0-9]{8}):\s+(.+?),\s+([^,]+),\s+class\s+([A-Za-z0-9]+)\s+and above\.$/i;
export const MIND_TERMS_LINE_RE = /^One seat for\s+(\d+)\s+IC days plus\s+(\d+)\s+days of Grace;\s+(.+)$/i;
export const MIND_SPLIT_RE = /^Price\s+([^:]+):\s+Registry\s+(.+)$/i;
export const MIND_YOUR_QUOTE_RE =
  /^Your quote:\s+([^,]+),\s+good for\s+(\d+)\s+more seconds\.\s+Pay it with\s+\+minds\/buy\/pay\s+([A-Za-z0-9]{8})\.$/i;
export const MIND_QUOTE_EXPIRED_RE = /^Your quote has expired\.\s+Ask for a new one with\s+\+minds\/buy\s+([A-Za-z0-9]{8})\.$/i;
export const MIND_YOUR_ESCROW_RE = /^Your payment is held in escrow\.\s+Take the licen[cs]e with\s+\+minds\/buy\/complete\s+([A-Za-z0-9]{8})\.$/i;
export const MIND_HOLD_OWNER_RE = /^filed\s+(\d+)\s+(\S+)\s+(.+?)\s{2,}(.+)$/i;
export const MIND_HOLD_PAID_RE = /^licen[cs]e\s+(\d+)\s+(\S+)\s+(.+?)\s{2,}(sealed|open-resale|open)\s+(.+)$/i;
export const MIND_HOLD_MORE_RE = /^More:\s+(\+minds\/holdings\s+(?:owner|paid)\s+\S+)$/i;
export const MIND_HOLD_WAIT_RE = /^listing\s+([A-Za-z0-9]{8})\s+paid into escrow:/i;
export const MIND_RENEW_OFFER_RE =
  /^Licen[cs]e\s+(\d+)\s+renews for\s+([^\s(]+)\s+\((\d+)\+(\d+)\s+IC days\);\s+the offer is open\s+(\d+)\s+more IC hours\.$/i;
export const MIND_RESALE_OFFER_RE =
  /^Licen[cs]e\s+(\d+)\s+is offered to you for\s+([^;]+);\s+the offer is open\s+(\d+)\s+more minutes\.$/i;
export const MIND_RESALE_ACCEPT_HOW_RE = /^Accept it with\s+(\+minds\/resell\/accept\s+(\d+)\s+price=([0-9.]+))\.$/i;
export const MIND_CHARTER_OFFER_RE =
  /^Filed mind\s+(\d+)\s+and its charter are offered to you for\s+([^;]+);\s+the offer is open\s+(\d+)\s+more minutes\.$/i;
export const MIND_CHARTER_ACCEPT_HOW_RE = /^Accept it with\s+(\+minds\/charter\/accept\s+(\d+)\s+price=([0-9.]+))\.$/i;
export const MIND_MARKET_NOTICE_RE =
  /^(?:The mind market is not open here\.|Listing and buying minds happen at a market counter\.|No minds are for sale at this counter\.|You hold no mind licen[cs]es\.|Asking for a quote on listing|Paying your quote on listing|Taking the licen[cs]e from listing|Asking for your payment on listing|Listing filed mind |Offering licen[cs]e |Offering filed mind |Once that is confirmed|Accepting the offer for licen[cs]e|Paying .+ for filed mind |Licen[cs]e \d+ is not due for renewal|Your renewal payment for licen[cs]e|Paying .+ for the renewal of licen[cs]e|Turning down the renewal offer on licen[cs]e|Renewing your owner's licen[cs]e|Forking licen[cs]e |You hold no licen[cs]e |You own no filed mind |You have no offer for |None of your offers for |No listing here has the code|Your last market request is still being recorded)/i;

export function foldMindMarketLines(
  existing: readonly string[],
  rawLine: string,
): string[] | null {
  const s = (rawLine ?? "").trim();
  if (!s) return null;
  const recognized =
    /^Minds for sale here/i.test(s) ||
    /^Your mind licen[cs]es:$/i.test(s) ||
    /^Purchases waiting:$/i.test(s) ||
    MIND_ROW_RE.test(s) ||
    MIND_MORE_RE.test(s) ||
    MIND_DETAIL_RE.test(s) ||
    MIND_TERMS_LINE_RE.test(s) ||
    MIND_SPLIT_RE.test(s) ||
    MIND_YOUR_QUOTE_RE.test(s) ||
    MIND_QUOTE_EXPIRED_RE.test(s) ||
    MIND_YOUR_ESCROW_RE.test(s) ||
    MIND_HOLD_OWNER_RE.test(s) ||
    MIND_HOLD_PAID_RE.test(s) ||
    MIND_HOLD_MORE_RE.test(s) ||
    MIND_HOLD_WAIT_RE.test(s) ||
    MIND_RENEW_OFFER_RE.test(s) ||
    MIND_RESALE_OFFER_RE.test(s) ||
    MIND_RESALE_ACCEPT_HOW_RE.test(s) ||
    MIND_CHARTER_OFFER_RE.test(s) ||
    MIND_CHARTER_ACCEPT_HOW_RE.test(s) ||
    MIND_MARKET_NOTICE_RE.test(s);
  if (!recognized) return null;
  if (/^Minds for sale here/i.test(s)) {
    const filtered = existing.filter(
      (line) => !MIND_ROW_RE.test(line.trim()) && !MIND_MORE_RE.test(line.trim()) && !/^No minds are for sale/i.test(line.trim()),
    );
    return [...filtered.slice(-95), s];
  }
  if (/^Your mind licen[cs]es:$/i.test(s)) {
    const filtered = existing.filter(
      (line) =>
        !MIND_HOLD_OWNER_RE.test(line.trim()) &&
        !MIND_HOLD_PAID_RE.test(line.trim()) &&
        !MIND_HOLD_MORE_RE.test(line.trim()) &&
        !MIND_HOLD_WAIT_RE.test(line.trim()) &&
        !/^You hold no mind licen[cs]es\.$/i.test(line.trim()),
    );
    return [...filtered.slice(-95), s];
  }
  return [...existing.slice(-95), s];
}

export const STATION_BILLET_ROW_RE = /^(.+?)\s+[—-]\s+`([^`]+)`\s+\(([^)]+)\)(\s+\[FOCUSED\])?$/i;
export const STATION_DRIVING_RE = /^You are (?:directing .+? at|driving)\s+`([^`]+)`\s+on\s+(.+?)\.$/i;
export const STATION_NOTICE_RE = /^(?:You hold no billets\.|You are driving no station\.)/i;

export function foldStationLines(existing: readonly string[], rawLine: string): string[] | null {
  const s = (rawLine ?? "").trim();
  if (!s) return null;
  const recognized =
    /^Your billets:$/i.test(s) ||
    STATION_BILLET_ROW_RE.test(s) ||
    STATION_DRIVING_RE.test(s) ||
    STATION_NOTICE_RE.test(s);
  if (!recognized) return null;
  if (/^Your billets:$/i.test(s)) {
    const filtered = existing.filter(
      (line) => !STATION_BILLET_ROW_RE.test(line.trim()) && !/^You hold no billets\.$/i.test(line.trim()),
    );
    return [...filtered.slice(-95), s];
  }
  return [...existing.slice(-95), s];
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

export interface ParsedMindDraftInfo {
  name: string;
  bytes: number;
  declaredClass: string;
  edit: number;
  revision: string;
  namedVersions: number;
}

export interface ParsedMindCheckReport {
  picture: string;
  armed: boolean;
  ops: number;
  fees: number;
  intents: number;
  fault: string;
}

export interface ParsedJourneyAndMindWorkshopDesk {
  journeys: ParsedCarrierJourneyRow[];
  journeysEmpty: boolean;
  journeyDetail: ParsedCarrierJourneyDetail | null;
  draftNames: string[];
  draftsEmpty: boolean;
  draftInfo: ParsedMindDraftInfo | null;
  checkReports: ParsedMindCheckReport[];
  pendingReserveFileCommand: string | null;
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

export function formatMindInfoCommand(name: string): string | null {
  const clean = cleanSingleLineToken(name, 64);
  if (!clean || /[=@/]/.test(clean)) return null;
  return `@mind/info ${clean}`;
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

const MIND_INFO_RE =
  /^([^:\r\n]+?):\s+(\d+)\s+bytes;\s+class\s+([^;]+);\s+edit\s+(\d+);\s+revision\s+([^;]+);\s+(\d+)\s+named versions\.$/i;
/** The answer to a save. It names no draft. */
export const MIND_SAVED_RE = /^Saved revision \d+ \([0-9a-f]+\)$/i;
export const MIND_JOB_QUEUED_RE = /^Authoring job \d+ queued\.$/;
const MIND_CHECK_REPORT_RE =
  /^(\S+)\s+(armed|unarmed):\s+ops\s+(\d+);\s+fees\s+(\d+);\s+(\d+)\s+intents;\s+fault\s+(.+?)\.?$/i;
const MIND_RESERVE_FILE_RE =
  /^Reserving a charter for this filing first\. Once that is confirmed, type\s+(@mind\/file\s+.+?)\s+again\.$/i;
const MIND_LIST_LINE_RE =
  /^[A-Za-z0-9][A-Za-z0-9_-]{0,47}(?:\s+[A-Za-z0-9_-]{1,32})?(?:,\s*[A-Za-z0-9][A-Za-z0-9_-]{0,47}(?:\s+[A-Za-z0-9_-]{1,32})?)*$/;

const JOURNEY_MIND_NOTICE_RE =
  /^(?:No carrier journeys\.|No journey\.|Nothing was written\.|Carrier journeys:|No authored minds\.|Mind draft created\.|Owned draft copied\.|Working library entry removed\.|Draft removal requested\.|Library lifecycle change saved\.|Pruned \d+ unreferenced owned revisions|Launch draft imported\.|Authoring job \d+ queued\.|Reserving a charter for this filing first\.|Filing .+? as .+\.|Filing .+? on the line of filed mind \d+\.|Withdrawing filed revision \d+\.|Your claim is filed\.|The Registry is already working|The owned Registry computation is unavailable\.|You have no saved revision |.+? has no finished Registry rating\.|You own no filed mind \d+\.)/i;

export function foldJourneyAndMindWorkshopLines(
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
    MIND_INFO_RE.test(s) ||
    MIND_SAVED_RE.test(s) ||
    MIND_CHECK_REPORT_RE.test(s) ||
    MIND_RESERVE_FILE_RE.test(s) ||
    JOURNEY_MIND_NOTICE_RE.test(s);

  const looksLikeDraftList =
    !isKnownStructured &&
    MIND_LIST_LINE_RE.test(s) &&
    !/^(?:Queued|Done|OK|Yes|No|None)$/i.test(s);

  if (!isKnownStructured && !looksLikeDraftList) return null;

  const next = prev.slice(-119);
  next.push(rawLine);
  return next;
}

export function parseJourneyAndMindWorkshopLines(
  lines: readonly string[],
): ParsedJourneyAndMindWorkshopDesk {
  const journeyMap = new Map<string, ParsedCarrierJourneyRow>();
  let journeysEmpty = false;
  let journeyDetail: ParsedCarrierJourneyDetail | null = null;
  let draftNames: string[] = [];
  let draftsEmpty = false;
  let draftInfo: ParsedMindDraftInfo | null = null;
  const checkReports: ParsedMindCheckReport[] = [];
  let pendingReserveFileCommand: string | null = null;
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

    if (/^No authored minds\.$/i.test(s)) {
      draftNames = [];
      draftsEmpty = true;
      latestNotice = s;
      continue;
    }

    const mInfo = s.match(MIND_INFO_RE);
    if (mInfo) {
      draftsEmpty = false;
      const name = mInfo[1]!.trim();
      draftInfo = {
        name,
        bytes: Number.parseInt(mInfo[2]!, 10) || 0,
        declaredClass: mInfo[3]!.trim(),
        edit: Number.parseInt(mInfo[4]!, 10) || 0,
        revision: mInfo[5]!.trim(),
        namedVersions: Number.parseInt(mInfo[6]!, 10) || 0,
      };
      if (!draftNames.includes(name)) draftNames = [...draftNames, name];
      continue;
    }

    if (MIND_SAVED_RE.test(s)) {
      // The info read before a save has the revision before it (53a B-093).
      if (draftInfo) draftInfo = { ...draftInfo, revision: "" };
      latestNotice = s;
      continue;
    }

    const mCheck = s.match(MIND_CHECK_REPORT_RE);
    if (mCheck) {
      checkReports.push({
        picture: mCheck[1]!,
        armed: mCheck[2]!.toLowerCase() === "armed",
        ops: Number.parseInt(mCheck[3]!, 10) || 0,
        fees: Number.parseInt(mCheck[4]!, 10) || 0,
        intents: Number.parseInt(mCheck[5]!, 10) || 0,
        fault: mCheck[6]!.trim(),
      });
      continue;
    }

    // A new job: the reports are of the one before it.
    if (MIND_JOB_QUEUED_RE.test(s)) {
      checkReports.length = 0;
      latestNotice = s;
      continue;
    }

    const mResFile = s.match(MIND_RESERVE_FILE_RE);
    if (mResFile) {
      pendingReserveFileCommand = mResFile[1]!.trim();
      latestNotice = s;
      continue;
    }

    if (/^Filing .+? as .+\.$/i.test(s)) {
      pendingReserveFileCommand = null;
      latestNotice = s;
      continue;
    }

    if (JOURNEY_MIND_NOTICE_RE.test(s)) {
      latestNotice = s;
      continue;
    }

    if (MIND_LIST_LINE_RE.test(s)) {
      const parsed = s
        .split(",")
        .map((item) => item.trim())
        .filter((item) => item.length > 0);
      if (parsed.length > 0) {
        draftNames = parsed;
        draftsEmpty = false;
      }
    }
  }

  const journeys = [...journeyMap.values()];
  const hasData =
    journeys.length > 0 ||
    journeysEmpty ||
    journeyDetail !== null ||
    draftNames.length > 0 ||
    draftsEmpty ||
    draftInfo !== null ||
    checkReports.length > 0 ||
    pendingReserveFileCommand !== null ||
    latestNotice !== null;

  return {
    journeys,
    journeysEmpty,
    journeyDetail,
    draftNames,
    draftsEmpty,
    draftInfo,
    checkReports,
    pendingReserveFileCommand,
    latestNotice,
    hasData,
  };
}

export const OP_HEAD_ROW_RE =
  /^Operation\s+(op\d+)(?:\s+declared by\s+(\S+))?:\s+window\s+(-?\d+)-(-?\d+),\s+notice\s+(-?\d+)\.$/i;
export const OP_DECLARED_RECEIPT_RE =
  /^Operation\s+(op\d+)\s+declared\.\s+Set its terms with\s+\x60@op\/terms\s+op\d+\/<field>=<value>\x60\.$/i;
export const OP_STATE_ROW_RE = /^State:\s+(.+?)\.$/i;
export const OP_OBJECTIVE_ROW_RE = /^Objective:\s+(.+?)\.$/i;
export const OP_PARTICIPANTS_ROW_RE = /^Participants:\s+(.+?)\.$/i;
export const OP_LEGAL_TARGETS_ROW_RE = /^Legal targets:\s+(.+?)\.$/i;
export const OP_STAKES_ROW_RE = /^Stakes:\s+(\d+)\.$/i;
export const OP_BOND_ROW_RE = /^Bond:\s+(.+?)\.$/i;
export const OP_RESOLVING_ROW_RE = /^Resolving:\s+(.+?)\.$/i;
export const OP_NOTICE_ONLY_RE =
  /^You are entitled to defend within that window\. No further detail is disclosed\.$/i;

export const CAMPAIGN_FORCES_OPS_NOTICE_RE =
  /^(?:No operations are declared\.|No such operation\.|Operation op\d+:\s+.+\.|Operation op\d+ activated;|Operation op\d+ is resolving as |Notice runs from now:|Those terms froze when the operation was activated|That operation is already activated\.|That operation is already resolved\.|That operation has not been activated yet|That operation is no longer taking units\.|That account cannot fund the bond|That unit is not committed to it\.|#\d+ is already committed|Permission denied\.)/i;

export function foldCampaignForcesAndOpsLines(
  prev: readonly string[],
  rawLine: string,
): string[] | null {
  const s = (rawLine ?? "").trim();
  if (!s) return null;
  const matched =
    OP_HEAD_ROW_RE.test(s) ||
    OP_DECLARED_RECEIPT_RE.test(s) ||
    OP_STATE_ROW_RE.test(s) ||
    OP_OBJECTIVE_ROW_RE.test(s) ||
    OP_PARTICIPANTS_ROW_RE.test(s) ||
    OP_LEGAL_TARGETS_ROW_RE.test(s) ||
    OP_STAKES_ROW_RE.test(s) ||
    OP_BOND_ROW_RE.test(s) ||
    OP_RESOLVING_ROW_RE.test(s) ||
    OP_NOTICE_ONLY_RE.test(s) ||
    CAMPAIGN_FORCES_OPS_NOTICE_RE.test(s);
  if (!matched) return null;
  const next = prev.slice(-119);
  next.push(rawLine);
  return next;
}

/**
 * The desk lists whose answer starts with no line of its own. A desk keeps the lines of many answers, so the
 * first line of a new answer drops the old one: its rows, its empty word and the line that offers the next page
 * (53a B-081).
 */
const DESK_LISTS: readonly { desk: string; command: string; rows: readonly RegExp[]; more?: RegExp }[] = [
  { desk: "treasuryDesk", command: "@account/list", rows: [TREASURY_ACCOUNT_ROW_RE, /^No accounts\.$/i] },
  { desk: "treasuryDesk", command: "@econ/approvals", rows: [TREASURY_APPROVAL_ROW_RE, /^No approval requests await you\.$/i] },
  { desk: "treasuryDesk", command: "@hold/list", rows: [TREASURY_HOLD_ROW_RE, /^No holds\.$/i] },
  { desk: "treasuryDesk", command: "@obligation/list", rows: [TREASURY_OBLIGATION_ROW_RE, /^No obligations\.$/i] },
  { desk: "treasuryDesk", command: "@contract/list", rows: [TREASURY_CONTRACT_ROW_RE, /^No contracts\.$/i] },
  { desk: "fleetCustody", command: "@asset/list", rows: [FLEET_ASSET_ROW_RE, /^No assets\.$/i], more: FLEET_ASSET_MORE_RE },
  { desk: "fleetCustody", command: "@vault/list", rows: [FLEET_VAULT_ROW_RE, /^No vaults\.$/i] },
  { desk: "fleetCustody", command: "@unitgrant/list", rows: [/^\{.*"grantee".*\}$/, /^No visible unit grants\.$/i], more: FLEET_GRANT_MORE_RE },
  { desk: "wreckAndLedger", command: "@salvage/status", rows: [WRECK_SITE_RE, WRECK_TRUNC_RE, /^\(nothing to recover\)$/i] },
  { desk: "autonomyAndCaptives", command: "+ship/captives", rows: [AUTONOMY_CAPTIVE_ROW_RE, AUTONOMY_NO_CAPTIVES_RE] },
  { desk: "campaignForcesOps", command: "@op/list", rows: [OP_HEAD_ROW_RE, /^No operations are declared\.$/i] },
];

/** The list a command asks for, if its answer needs `startDeskList`. */
export function deskListOf(rawCmd: string): string | null {
  const head = (rawCmd ?? "").trim().split(/\s+/)[0]!.toLowerCase();
  return DESK_LISTS.some((list) => list.command === head) ? head : null;
}

/**
 * The lines a desk keeps when `rawLine` arrives: without the old answer, when this is the first line of the
 * answer to a list in `asked` (from each list's command to the whole line sent). The next page of a list keeps
 * the rows before it.
 */
export function startDeskList(
  desk: string,
  kept: readonly string[],
  rawLine: string,
  asked: Map<string, string>,
): readonly string[] {
  let lines = kept;
  const fresh = (rawLine ?? "").split(/\r?\n/).map((line) => line.trim());
  for (const list of DESK_LISTS) {
    const sent = list.desk === desk ? asked.get(list.command) : undefined;
    if (sent === undefined || !fresh.some((line) => list.rows.some((row) => row.test(line)))) continue;
    asked.delete(list.command);
    const cursor = sent.split(/\s+/).slice(1).at(-1);
    const isMore = (line: string): boolean => list.more?.test(line) ?? false;
    const nextPage = cursor !== undefined && lines.some((line) => isMore(line.trim()) && line.includes(cursor));
    let kept = true;
    lines = lines.filter((line) => {
      const s = line.trim();
      // The end of a cut list names no list, so it goes with the row before it.
      if (!TREASURY_CUT_RE.test(s)) kept = !isMore(s) && (nextPage || !list.rows.some((row) => row.test(s)));
      return kept;
    });
  }
  return lines;
}

