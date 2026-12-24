/**
 * Wave S: Pure state folders, parsers, and safe command builders for:
 * - The roads out of here (`+travel`)
 * - Proxy Seats & Crew Call (`+seat/list`, `+seat/accept`, `+seat/decline`, `+seat/activate`, `+seat/leave`)
 * And the commands of a journey, a watch and an order to wait, which `atlas.travel` shows (`travelFeeds.ts`), and those
 * for orders (`+order`, `+orders/ack`), which come from `port.network` (`worldFeeds.ts`).
 */

export interface AtlasTravelRouteEntry {
  place: string;
  mode: string;
  way: string;
  eta: string;
  leavesFrom: string;
  isStrandedEnd: boolean;
}

export interface ProxySeatOfferEntry {
  seatId: string;
  operationId: string;
  station: string;
  isTaken: boolean;
  isAcceptedByMe: boolean;
}

export type TravelSeatsOrdersStream =
  | "none"
  | "travel_routes"
  | "travel_stranded"
  | "seats_list";

export interface TravelSeatsOrdersState {
  travelNotice: string;
  routes: AtlasTravelRouteEntry[];

  hasSeatsData: boolean;
  seatsNotice: string;
  activeSeatId: string;
  activeSeatNpc: string;
  activeSeatStation: string;
  seats: ProxySeatOfferEntry[];
  /** The seats this player held when a new list began. The server's list says "(taken)", not by whom. */
  acceptedSeats: string[];

  stream: TravelSeatsOrdersStream;
}

export function emptyTravelSeatsOrdersState(): TravelSeatsOrdersState {
  return {
    travelNotice: "",
    routes: [],

    hasSeatsData: false,
    seatsNotice: "",
    activeSeatId: "",
    activeSeatNpc: "",
    activeSeatStation: "",
    seats: [],
    acceptedSeats: [],

    stream: "none",
  };
}

function seatKey(seat: Pick<ProxySeatOfferEntry, "operationId" | "seatId">): string {
  return `${seat.operationId}/${seat.seatId}`.toLowerCase();
}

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

export function buildTravelDepartCommand(place: string, mode?: string | null): string | null {
  const cleanPlace = sanitizeToken(place, 64).replace(/\//g, "").trim();
  if (!cleanPlace) return null;
  const cleanMode = sanitizeToken(mode, 24).replace(/[\/\s]+/g, "").toLowerCase();
  return cleanMode ? `+travel ${cleanPlace}/${cleanMode}` : `+travel ${cleanPlace}`;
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

export function buildSeatDeclineCommand(opId: string, seatId: string): string | null {
  const op = normalizeOperationId(opId);
  const seat = normalizeSeatId(seatId);
  return op && seat ? `+seat/decline ${op}/${seat}` : null;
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

const ROUTE_ROW_RE =
  /^(.+?)\s+by\s+(\S+)\s+via the\s+(.+?)\s+(moments|about\s+\d+\s+(?:seconds?|minutes?))(?:\s+\(leaves from\s+(.+?)\))?$/i;
const STRANDED_ROW_RE = /^(.+?)\s+(moments|about\s+\d+\s+(?:seconds?|minutes?))$/i;
const SEAT_ROW_RE =
  /^([A-Za-z0-9#_-]+)\s+[—-]+\s+operation\s+([A-Za-z0-9#_-]+),\s*station\s+`([^`]+)`(\s+\(taken\))?$/i;
const SEAT_ACCEPT_RE =
  /^You accept seat\s+([A-Za-z0-9#_-]+)\s+on operation\s+([A-Za-z0-9#_-]+)\./i;
const SEAT_DECLINE_RE = /^You decline seat\s+([A-Za-z0-9#_-]+)\.$/i;
const SEAT_TAKE_RE =
  /^You take seat\s+([A-Za-z0-9#_-]+):\s*you now direct\s+(.+?)\s+at\s+`([^`]+)`\./i;
function grp(m: RegExpMatchArray, i: number): string {
  return (m[i] ?? "").trim();
}

function foldLine(
  state: TravelSeatsOrdersState,
  rawLine: string,
): { next: TravelSeatsOrdersState; changed: boolean } {
  if (!rawLine || !rawLine.trim()) return { next: state, changed: false };
  const indented = rawLine.startsWith("  ");
  const trimmed = rawLine.trim();

  // ---- Travel Options (+travel) ----
  if (trimmed === "You know no road out of here.") {
    return {
      next: {
        ...state,
        routes: [],
        travelNotice: trimmed,
        stream: "none",
      },
      changed: true,
    };
  }

  if (trimmed === "From here you can travel to:") {
    return {
      next: {
        ...state,
        routes: [],
        travelNotice: "",
        stream: "travel_routes",
      },
      changed: true,
    };
  }

  if (trimmed === "From here on the road you can go to:") {
    return {
      next: {
        ...state,
        routes: [],
        travelNotice: "Stranded on the road — pick an end to continue.",
        stream: "travel_stranded",
      },
      changed: true,
    };
  }

  if (trimmed.startsWith("+travel <place>")) {
    return {
      next: state.stream === "travel_routes" ? { ...state, stream: "none" } : state,
      changed: true,
    };
  }

  if (indented && state.stream === "travel_routes") {
    const rm = trimmed.match(ROUTE_ROW_RE);
    if (rm) {
      return {
        next: {
          ...state,
          routes: [
            ...state.routes,
            {
              place: grp(rm, 1),
              mode: grp(rm, 2),
              way: grp(rm, 3),
              eta: grp(rm, 4),
              leavesFrom: grp(rm, 5),
              isStrandedEnd: false,
            },
          ],
        },
        changed: true,
      };
    }
  }

  if (indented && state.stream === "travel_stranded") {
    const sm = trimmed.match(STRANDED_ROW_RE);
    if (sm) {
      return {
        next: {
          ...state,
          routes: [
            ...state.routes,
            {
              place: grp(sm, 1),
              mode: "foot",
              way: "current road",
              eta: grp(sm, 2),
              leavesFrom: "",
              isStrandedEnd: true,
            },
          ],
        },
        changed: true,
      };
    }
  }

  // ---- Proxy Seats (+seat/*) ----
  if (trimmed === "No seats are offered to you." || trimmed === "No seats are offered.") {
    return {
      next: { ...state, hasSeatsData: true, seats: [], seatsNotice: trimmed, stream: "none" },
      changed: true,
    };
  }

  if (trimmed === "Seats offered to you:") {
    return {
      next: {
        ...state,
        hasSeatsData: true,
        seats: [],
        acceptedSeats: state.seats.filter((s) => s.isAcceptedByMe).map(seatKey),
        seatsNotice: "",
        stream: "seats_list",
      },
      changed: true,
    };
  }

  if (indented && state.stream === "seats_list") {
    const sr = trimmed.match(SEAT_ROW_RE);
    if (sr) {
      const seat = { seatId: grp(sr, 1), operationId: grp(sr, 2), station: grp(sr, 3) };
      const isTaken = Boolean(sr[4]);
      const isAcceptedByMe = isTaken && state.acceptedSeats.includes(seatKey(seat));
      return {
        next: { ...state, seats: [...state.seats, { ...seat, isTaken, isAcceptedByMe }] },
        changed: true,
      };
    }
  }

  const sa = trimmed.match(SEAT_ACCEPT_RE);
  if (sa) {
    const seatId = grp(sa, 1);
    const opId = grp(sa, 2);
    let matched = false;
    const updatedSeats = state.seats.map((s) => {
      if (
        s.seatId.toLowerCase() === seatId.toLowerCase() &&
        s.operationId.toLowerCase() === opId.toLowerCase()
      ) {
        matched = true;
        return { ...s, isTaken: true, isAcceptedByMe: true };
      }
      return s;
    });
    if (!matched) {
      updatedSeats.push({
        seatId,
        operationId: opId,
        station: "assigned",
        isTaken: true,
        isAcceptedByMe: true,
      });
    }
    return {
      next: {
        ...state,
        hasSeatsData: true,
        seats: updatedSeats,
        seatsNotice: trimmed,
        stream: "none",
      },
      changed: true,
    };
  }

  const sd = trimmed.match(SEAT_DECLINE_RE);
  if (sd) {
    const seatId = grp(sd, 1).toLowerCase();
    return {
      next: {
        ...state,
        seats: state.seats.filter((s) => s.seatId.toLowerCase() !== seatId),
        seatsNotice: trimmed,
        stream: "none",
      },
      changed: true,
    };
  }

  const st = trimmed.match(SEAT_TAKE_RE);
  if (st) {
    return {
      next: {
        ...state,
        activeSeatId: grp(st, 1),
        activeSeatNpc: grp(st, 2),
        activeSeatStation: grp(st, 3),
        seatsNotice: trimmed,
        stream: "none",
      },
      changed: true,
    };
  }

  if (
    trimmed === "You leave the seat; its declared controller takes it back." ||
    trimmed === "You are driving no seat."
  ) {
    return {
      next: {
        ...state,
        activeSeatId: "",
        activeSeatNpc: "",
        activeSeatStation: "",
        seatsNotice: trimmed,
        stream: "none",
      },
      changed: true,
    };
  }

  if (!indented && state.stream !== "none") {
    return { next: { ...state, stream: "none" }, changed: false };
  }
  return { next: state, changed: false };
}

export function foldTravelSeatsOrdersOutput(
  state: TravelSeatsOrdersState,
  text: string,
): { next: TravelSeatsOrdersState; changed: boolean } {
  if (!text) return { next: state, changed: false };
  let cur = state;
  let changed = false;
  for (const line of text.replace(/\r\n/g, "\n").split("\n")) {
    const res = foldLine(cur, line);
    cur = res.next;
    if (res.changed) changed = true;
  }
  return { next: cur, changed };
}
