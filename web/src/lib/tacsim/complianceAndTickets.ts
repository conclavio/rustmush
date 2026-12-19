/**
 * Wave R: Pure state folders, parsers, and safe command builders for:
 * - Legal Record, Restrictions & Registry Impounds (`+record`)
 * - Class III End-User Registry Registration (`+enduser`, `+enduser/apply [go]`)
 * - Player Support Tickets & Requests (`+jobs`, `+job <#>`, `+request`, `+job/comment`)
 */

import { stripNumericId } from "./squadAndLog";

export interface LegalOffenseEntry {
  polity: string;
  detail: string;
}

export interface LegalRestrictionEntry {
  polity: string;
  detail: string;
  unpaidFineIds: string[];
}

export interface LegalStandingLossEntry {
  polity: string;
  score: number;
}

export type EndUserRegistryStatus = "unknown" | "closed" | "unlisted" | "registered" | "suspended";

export interface SupportTicketRow {
  id: string;
  queue: string;
  status: string;
  title: string;
  opener: string;
  assignee: string;
}

export interface SupportTicketComment {
  index: number;
  author: string;
  age: string;
  text: string;
}

export interface SupportTicketDetail {
  id: string;
  queue: string;
  title: string;
  status: string;
  opener: string;
  assignee: string;
  timingLine: string;
  tags: string;
  comments: SupportTicketComment[];
}

export type ComplianceStreamMode =
  | "none"
  | "offenses"
  | "restrictions"
  | "standing_lost"
  | "jobs_table"
  | "job_detail"
  | "job_comments";

export interface ComplianceAndTicketsState {
  hasRecordData: boolean;
  offenses: LegalOffenseEntry[];
  restrictions: LegalRestrictionEntry[];
  standingLosses: LegalStandingLossEntry[];
  impoundedHulls: string[];
  recordNotice: string;
  endUserStatus: EndUserRegistryStatus;
  endUserAccountId: string;
  endUserFeeText: string;
  endUserMessage: string;
  endUserPreviewArmed: boolean;
  tickets: SupportTicketRow[];
  ticketsNotice: string;
  selectedTicket: SupportTicketDetail | null;
  stream: ComplianceStreamMode;
}

export function emptyComplianceAndTicketsState(): ComplianceAndTicketsState {
  return {
    hasRecordData: false,
    offenses: [],
    restrictions: [],
    standingLosses: [],
    impoundedHulls: [],
    recordNotice: "",
    endUserStatus: "unknown",
    endUserAccountId: "",
    endUserFeeText: "",
    endUserMessage: "",
    endUserPreviewArmed: false,
    tickets: [],
    ticketsNotice: "",
    selectedTicket: null,
    stream: "none",
  };
}

const POLITY_DETAIL_RE = /^([^:]{2,64}):\s*(.+)$/;
// Review B-187 (B-46 twin): Only extract `#<id>` inside fine clauses, never ship/hull dbrefs elsewhere on the line.
const FINE_CLAUSE_RE = /\bfines?\b[^.;]*/gi;
const FINE_ID_RE = /#(\d+)/g;
const STANDING_LOSS_RE = /^([^:]{2,64}):\s*(-?\d+)\.?$/;
const IMPOUNDED_HULL_RE = /^The Registry holds the core fitted on the\s+(.+?)\s+impounded\.$/i;
const ENDUSER_UNLISTED_RE =
  /^The Registry does not list you as a Class III end user\.\s+\+enduser\/apply registers you:\s*([^,]+),/i;
const ENDUSER_LISTED_RE =
  /^The Registry lists you as a Class III end user(?:,\s*account\s+#(\d+)|:\s*([^,]+)\s+paid,\s*account\s+#(\d+))/i;
const ENDUSER_SUSPENDED_RE =
  /^The Registry has suspended your Class III end-user registration,\s*account\s+#(\d+)/i;
const ENDUSER_PREVIEW_RE =
  /^The Registry registers you as a Class III end user for\s+([^,]+),\s*once\./i;
const JOBS_ROW_RE = /^(\d+)\s+([A-Za-z0-9_-]{2,12})\s+(Open|In progress|Resolved|Denied)\s+(.+)$/i;
const JOB_DETAIL_HEAD_RE = /^Job\s+(\d+)\s+\[([^\]]+)\]\s+--\s+(.+)$/;
const JOB_DETAIL_META_RE = /^Status:\s*(.+?)\s{2,}Opener:\s*(.+?)\s{2,}Assignee:\s*(.+)$/;
const JOB_COMMENT_RE = /^(\d+)\.\s+(.+?)\s+\(([^)]+)\):\s*(.+)$/;

export function buildPayFineCommand(fineId: string): string | null {
  const id = stripNumericId(fineId);
  return id ? `+debts/pay #${id}` : null;
}

export function buildEndUserApplyCommand(confirm: boolean): string {
  return confirm ? "+enduser/apply go" : "+enduser/apply";
}

export function buildTicketReadCommand(jobId: string): string | null {
  const id = stripNumericId(jobId);
  return id ? `+job #${id}` : null;
}

export function buildNewRequestCommand(rawTitle: string, rawBody: string): string | null {
  const title = (rawTitle ?? "").replace(/[\r\n=]+/g, " ").trim();
  const body = (rawBody ?? "").replace(/[\r\n]+/g, " ").trim();
  if (!title || title.length > 80) return null;
  if (!body || body.length > 500) return null;
  return `+request ${title}=${body}`;
}

export function buildTicketCommentCommand(jobId: string, rawComment: string): string | null {
  const id = stripNumericId(jobId);
  if (!id) return null;
  const body = (rawComment ?? "").replace(/[\r\n]+/g, " ").trim();
  if (!body || body.length > 500) return null;
  return `+job/comment #${id}=${body}`;
}

export function prepareFreshRecord(state: ComplianceAndTicketsState): ComplianceAndTicketsState {
  return {
    ...state,
    hasRecordData: false,
    offenses: [],
    restrictions: [],
    standingLosses: [],
    impoundedHulls: [],
    recordNotice: "",
  };
}

function foldSingleLine(
  state: ComplianceAndTicketsState,
  rawLine: string,
): { next: ComplianceAndTicketsState; changed: boolean } {
  if (!rawLine || !rawLine.trim()) return { next: state, changed: false };
  const indented = rawLine.startsWith("  ");
  const trimmed = rawLine.trim();

  if (trimmed === "No offense is proven against you.") {
    return {
      next: {
        ...state,
        hasRecordData: true,
        offenses: [],
        standingLosses: [],
        impoundedHulls: [],
        recordNotice: trimmed,
        stream: "none",
      },
      changed: true,
    };
  }
  if (trimmed === "Proven offenses:") {
    return {
      next: {
        ...state,
        hasRecordData: true,
        offenses: [],
        standingLosses: [],
        impoundedHulls: [],
        recordNotice: "",
        stream: "offenses",
      },
      changed: true,
    };
  }
  if (trimmed === "No restriction is in force.") {
    return {
      next: { ...state, hasRecordData: true, restrictions: [], stream: "none" },
      changed: true,
    };
  }
  if (trimmed === "Restrictions in force:") {
    return {
      next: { ...state, hasRecordData: true, restrictions: [], stream: "restrictions" },
      changed: true,
    };
  }
  if (trimmed.startsWith("Your standing where an offense is proven")) {
    return {
      next: { ...state, hasRecordData: true, standingLosses: [], stream: "standing_lost" },
      changed: true,
    };
  }
  const imp = IMPOUNDED_HULL_RE.exec(trimmed);
  if (imp) {
    const hull = (imp[1] ?? "").trim();
    const impoundedHulls = state.impoundedHulls.includes(hull)
      ? state.impoundedHulls
      : [...state.impoundedHulls, hull];
    return {
      next: { ...state, hasRecordData: true, impoundedHulls, stream: "none" },
      changed: true,
    };
  }

  if (trimmed === "The Registry takes no end-user registrations on this world.") {
    return {
      next: {
        ...state,
        endUserStatus: "closed",
        endUserMessage: trimmed,
        endUserPreviewArmed: false,
      },
      changed: true,
    };
  }
  const euUn = ENDUSER_UNLISTED_RE.exec(trimmed);
  if (euUn) {
    const fee = (euUn[1] ?? "").trim();
    return {
      next: {
        ...state,
        endUserStatus: "unlisted",
        endUserFeeText: fee,
        endUserMessage: `Not registered as a Class III end user (one-time fee: ${fee}).`,
        endUserPreviewArmed: false,
      },
      changed: true,
    };
  }
  const euPrev = ENDUSER_PREVIEW_RE.exec(trimmed);
  if (euPrev) {
    const fee = (euPrev[1] ?? "").trim();
    return {
      next: {
        ...state,
        endUserStatus: "unlisted",
        endUserFeeText: fee,
        endUserMessage: `Ready to register as a Class III end user for ${fee} (one-time fee).`,
        endUserPreviewArmed: true,
      },
      changed: true,
    };
  }
  const euList = ENDUSER_LISTED_RE.exec(trimmed);
  if (euList) {
    const acct = euList[1] ?? euList[3] ?? "";
    return {
      next: {
        ...state,
        endUserStatus: "registered",
        endUserAccountId: acct,
        endUserMessage: `Registered Class III End User (Account #${acct}).`,
        endUserPreviewArmed: false,
      },
      changed: true,
    };
  }
  const euSusp = ENDUSER_SUSPENDED_RE.exec(trimmed);
  if (euSusp) {
    return {
      next: {
        ...state,
        endUserStatus: "suspended",
        endUserAccountId: euSusp[1] ?? "",
        endUserMessage: trimmed,
        endUserPreviewArmed: false,
      },
      changed: true,
    };
  }

  if (trimmed === "No jobs to show.") {
    return {
      next: {
        ...state,
        tickets: [],
        ticketsNotice: "No support tickets or requests open.",
        stream: "none",
      },
      changed: true,
    };
  }
  if (
    trimmed.startsWith("Job") &&
    trimmed.includes("Queue") &&
    trimmed.includes("Opener / Assignee")
  ) {
    return {
      next: { ...state, tickets: [], ticketsNotice: "", stream: "jobs_table" },
      changed: true,
    };
  }
  const jh = JOB_DETAIL_HEAD_RE.exec(trimmed);
  if (jh) {
    return {
      next: {
        ...state,
        selectedTicket: {
          id: jh[1] ?? "",
          queue: (jh[2] ?? "").trim(),
          title: (jh[3] ?? "").trim(),
          status: "",
          opener: "",
          assignee: "",
          timingLine: "",
          tags: "",
          comments: [],
        },
        stream: "job_detail",
      },
      changed: true,
    };
  }

  switch (state.stream) {
    case "offenses": {
      if (!indented) return { next: { ...state, stream: "none" }, changed: false };
      const om = POLITY_DETAIL_RE.exec(trimmed);
      if (!om) return { next: state, changed: false };
      return {
        next: {
          ...state,
          offenses: [
            ...state.offenses,
            { polity: (om[1] ?? "").trim(), detail: (om[2] ?? "").trim() },
          ],
        },
        changed: true,
      };
    }

    case "restrictions": {
      if (!indented) return { next: { ...state, stream: "none" }, changed: false };
      const rm = POLITY_DETAIL_RE.exec(trimmed);
      if (!rm) return { next: state, changed: false };
      const detail = (rm[2] ?? "").trim();
      const unpaidFineIds: string[] = [];
      for (const clause of detail.matchAll(FINE_CLAUSE_RE)) {
        for (const m of clause[0].matchAll(FINE_ID_RE)) {
          const fid = m[1];
          if (fid && !unpaidFineIds.includes(fid)) unpaidFineIds.push(fid);
        }
      }
      return {
        next: {
          ...state,
          restrictions: [
            ...state.restrictions,
            { polity: (rm[1] ?? "").trim(), detail, unpaidFineIds },
          ],
        },
        changed: true,
      };
    }

    case "standing_lost": {
      if (!indented) return { next: { ...state, stream: "none" }, changed: false };
      const sm = STANDING_LOSS_RE.exec(trimmed);
      if (!sm) return { next: state, changed: false };
      return {
        next: {
          ...state,
          standingLosses: [
            ...state.standingLosses,
            {
              polity: (sm[1] ?? "").trim(),
              score: Number.parseInt(sm[2] ?? "0", 10) || 0,
            },
          ],
        },
        changed: true,
      };
    }

    case "jobs_table": {
      if (trimmed.startsWith("Showing ")) {
        // Review B-185: Consume `+jobs` pagination footer so silent refreshes don't leak it to scrollback.
        return { next: { ...state, stream: "none" }, changed: true };
      }
      const tr = JOBS_ROW_RE.exec(trimmed);
      if (!tr) return { next: { ...state, stream: "none" }, changed: false };
      const rest = (tr[4] ?? "").trim();
      let title = rest;
      let opener = "";
      let assignee = "";
      const slash = rest.lastIndexOf(" / ");
      if (slash > 0) {
        assignee = rest.slice(slash + 3).trim();
        const left = rest.slice(0, slash).trimEnd();
        const dbl = left.lastIndexOf("  ");
        if (dbl > 0) {
          title = left.slice(0, dbl).trim();
          opener = left.slice(dbl + 2).trim();
        } else {
          const sp = left.lastIndexOf(" ");
          if (sp > 0) {
            title = left.slice(0, sp).trim();
            opener = left.slice(sp + 1).trim();
          }
        }
      }
      const row: SupportTicketRow = {
        id: tr[1] ?? "",
        queue: (tr[2] ?? "").trim(),
        status: (tr[3] ?? "").trim(),
        title,
        opener,
        assignee,
      };
      return { next: { ...state, tickets: [...state.tickets, row] }, changed: true };
    }

    case "job_detail": {
      if (!state.selectedTicket) return { next: { ...state, stream: "none" }, changed: false };
      const dm = JOB_DETAIL_META_RE.exec(trimmed);
      if (dm) {
        return {
          next: {
            ...state,
            selectedTicket: {
              ...state.selectedTicket,
              status: (dm[1] ?? "").trim(),
              opener: (dm[2] ?? "").trim(),
              assignee: (dm[3] ?? "").trim(),
            },
          },
          changed: true,
        };
      }
      if (trimmed.startsWith("Opened:")) {
        return {
          next: {
            ...state,
            selectedTicket: { ...state.selectedTicket, timingLine: trimmed },
          },
          changed: true,
        };
      }
      if (trimmed.startsWith("Tags:")) {
        return {
          next: {
            ...state,
            selectedTicket: {
              ...state.selectedTicket,
              tags: trimmed.slice("Tags:".length).trim(),
            },
          },
          changed: true,
        };
      }
      if (trimmed === "Comments:") {
        return { next: { ...state, stream: "job_comments" }, changed: true };
      }
      if (trimmed === "No comments.") {
        return { next: { ...state, stream: "none" }, changed: true };
      }
      return { next: state, changed: false };
    }

    case "job_comments": {
      if (!indented || !state.selectedTicket) {
        return { next: { ...state, stream: "none" }, changed: false };
      }
      const cm = JOB_COMMENT_RE.exec(trimmed);
      if (!cm) return { next: { ...state, stream: "none" }, changed: false };
      const comment: SupportTicketComment = {
        index: Number.parseInt(cm[1] ?? "0", 10) || 0,
        author: (cm[2] ?? "").trim(),
        age: (cm[3] ?? "").trim(),
        text: (cm[4] ?? "").trim(),
      };
      return {
        next: {
          ...state,
          selectedTicket: {
            ...state.selectedTicket,
            comments: [...state.selectedTicket.comments, comment],
          },
        },
        changed: true,
      };
    }

    default:
      return { next: state, changed: false };
  }
}

export function foldComplianceAndTicketsOutput(
  current: ComplianceAndTicketsState,
  rawBlock: string,
): ComplianceAndTicketsState | null {
  if (!rawBlock || !rawBlock.trim()) return null;
  let state = current;
  let anyChanged = false;
  for (const line of rawBlock.replace(/\r\n/g, "\n").split("\n")) {
    const res = foldSingleLine(state, line);
    state = res.next;
    if (res.changed) anyChanged = true;
  }
  return anyChanged ? state : null;
}
