/**
 * Wave R: Pure state folder for the Class III End-User Registry (`+enduser`, `+enduser/apply [go]`), until doc 53 unit
 * CL.40b moves it onto a feed, and the safe command builders for it, for the fines and for the support tickets. The
 * fines and the tickets themselves come from `port.finance` and `port.operations` (`worldFeeds.ts`).
 */

import { stripNumericId } from "./squadAndLog";

export type EndUserRegistryStatus = "unknown" | "closed" | "unlisted" | "registered" | "suspended";

export interface ComplianceAndTicketsState {
  endUserStatus: EndUserRegistryStatus;
  endUserAccountId: string;
  endUserFeeText: string;
  endUserMessage: string;
  endUserPreviewArmed: boolean;
}

export function emptyComplianceAndTicketsState(): ComplianceAndTicketsState {
  return {
    endUserStatus: "unknown",
    endUserAccountId: "",
    endUserFeeText: "",
    endUserMessage: "",
    endUserPreviewArmed: false,
  };
}

const ENDUSER_UNLISTED_RE =
  /^The Registry does not list you as a Class III end user\.\s+\+enduser\/apply registers you:\s*([^,]+),/i;
const ENDUSER_LISTED_RE =
  /^The Registry lists you as a Class III end user(?:,\s*account\s+#(\d+)|:\s*([^,]+)\s+paid,\s*account\s+#(\d+))/i;
const ENDUSER_SUSPENDED_RE =
  /^The Registry has suspended your Class III end-user registration,\s*account\s+#(\d+)/i;
const ENDUSER_PREVIEW_RE =
  /^The Registry registers you as a Class III end user for\s+([^,]+),\s*once\./i;

export function buildPayFineCommand(fineId: string): string | null {
  const id = stripNumericId(fineId);
  return id ? `+debts/pay #${id}` : null;
}

export function buildEndUserApplyCommand(confirm: boolean): string {
  return confirm ? "+enduser/apply go" : "+enduser/apply";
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

function foldSingleLine(
  state: ComplianceAndTicketsState,
  rawLine: string,
): { next: ComplianceAndTicketsState; changed: boolean } {
  if (!rawLine || !rawLine.trim()) return { next: state, changed: false };
  const trimmed = rawLine.trim();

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

  return { next: state, changed: false };
}

export function foldComplianceAndTicketsOutput(
  current: ComplianceAndTicketsState,
  rawBlock: string,
): { next: ComplianceAndTicketsState; changed: boolean } {
  if (!rawBlock || !rawBlock.trim()) return { next: current, changed: false };
  let state = current;
  let anyChanged = false;
  for (const line of rawBlock.replace(/\r\n/g, "\n").split("\n")) {
    const res = foldSingleLine(state, line);
    state = res.next;
    if (res.changed) anyChanged = true;
  }
  return { next: state, changed: anyChanged };
}
