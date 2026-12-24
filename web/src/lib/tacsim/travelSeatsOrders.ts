/**
 * The commands of the seats of an operation, which `campaign` shows (`campaignFeeds.ts`), those of a journey, a watch and
 * an order to wait, which `atlas.travel` shows (`travelFeeds.ts`), and those for orders (`+order`, `+orders/ack`), which
 * come from `port.network` (`worldFeeds.ts`).
 */

function sanitizeToken(raw: string | null | undefined, maxLen: number): string {
  const cleaned = (raw ?? "").replace(/[\r\n]+/g, " ").trim();
  return cleaned.length > maxLen ? cleaned.slice(0, maxLen).trim() : cleaned;
}

export function normalizeOperationId(raw: string | null | undefined): string | null {
  const m = (raw ?? "").trim().match(/(\d+)/);
  if (!m || m[1] === "0") return null;
  return `op${m[1]}`;
}

export function normalizeSeatId(raw: string | null | undefined): string | null {
  const m = (raw ?? "").trim().match(/(\d+)/);
  if (!m || m[1] === "0") return null;
  return `seat${m[1]}`;
}

export function buildTravelCancelCommand(): string {
  return "+travel/cancel";
}

/** With the whole name: `+stakeout` takes that before a part of another's. */
export function buildStakeoutStartCommand(checkpoint: string): string | null {
  const clean = sanitizeToken(checkpoint, Infinity);
  return clean ? `+stakeout ${clean}` : null;
}

export function buildStakeoutEndCommand(): string {
  return "+stakeout/end";
}

export function buildInterceptCommand(traveler: string): string | null {
  const clean = sanitizeToken(traveler, 64);
  return clean ? `+intercept ${clean}` : null;
}

export function buildInterceptReleaseCommand(traveler: string): string | null {
  const clean = sanitizeToken(traveler, 64);
  return clean ? `+intercept/release ${clean}` : null;
}

export function buildSeatAcceptCommand(opId: string, seatId: string): string | null {
  const op = normalizeOperationId(opId);
  const seat = normalizeSeatId(seatId);
  return op && seat ? `+seat/accept ${op}/${seat}` : null;
}

export function buildSeatActivateCommand(opId: string, seatId: string): string | null {
  const op = normalizeOperationId(opId);
  const seat = normalizeSeatId(seatId);
  return op && seat ? `+seat/activate ${op}/${seat}` : null;
}

export function buildSeatLeaveCommand(): string {
  return "+seat/leave";
}

export function buildOrderIssueCommand(recipient: string, orderText: string): string | null {
  const cleanRec = sanitizeToken(recipient, 64).replace(/=/g, "").trim();
  const cleanBody = sanitizeToken(orderText, 300);
  if (!cleanRec || !cleanBody) return null;
  return `+order ${cleanRec}=${cleanBody}`;
}

export function buildOrderAckCommand(envelopeId: string): string | null {
  const m = (envelopeId ?? "").trim().match(/(\d+)/);
  return m ? `+orders/ack #${m[1]}` : null;
}
