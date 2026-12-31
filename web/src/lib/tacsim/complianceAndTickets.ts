/** The safe command builders for the fines, for a new request and for the support tickets. Their rows are in `worldFeeds.ts`. */

import { stripNumericId } from "./squadAndLog";

export function buildPayFineCommand(fineId: string): string | null {
  const id = stripNumericId(fineId);
  return id ? `+debts/pay #${id}` : null;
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

