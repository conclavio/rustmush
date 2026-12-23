/**
 * Wave S: Pure state folders, parsers, and safe command builders for:
 * - Atlas Travel, Checkpoint Watch & Interception (`+travel`, `+travel/status`, `+stakeout`, `+intercept`)
 * - Proxy Seats & Crew Call (`+seat/list`, `+seat/accept`, `+seat/decline`, `+seat/activate`, `+seat/leave`)
 * - Standing Orders & Command Envelopes (`+orders`, `+orders/ack`, `+order`)
 */

export interface AtlasTravelRouteEntry {
  place: string;
  mode: string;
  way: string;
  eta: string;
  leavesFrom: string;
  isStrandedEnd: boolean;
}

export interface AtlasCheckpointEntry {
  name: string;
  way: string;
}

export interface ProxySeatOfferEntry {
  seatId: string;
  operationId: string;
  station: string;
  isTaken: boolean;
  isAcceptedByMe: boolean;
}

export interface OrderEnvelopeEntry {
  id: string;
  isOutbound: boolean;
  revision: number;
  state: string;
  hops: string;
  age: string;
  source: string;
  payload: string;
}

export interface StandingOrderEntry {
  revision: number;
  payload: string;
  source: string;
}

export type TravelSeatsOrdersStream =
  | "none"
  | "travel_routes"
  | "travel_stranded"
  | "stakeout_list"
  | "seats_list"
  | "orders_list";

export interface TravelSeatsOrdersState {
  hasTravelStatus: boolean;
  isTraveling: boolean;
  isAboardCarrier: boolean;
  isStranded: boolean;
  isHeld: boolean;
  travelStatusText: string;
  standingVehicle: string;
  travelNotice: string;
  routes: AtlasTravelRouteEntry[];

  activeWatchCheckpoint: string;
  activeWatchWay: string;
  watchNotice: string;
  checkpoints: AtlasCheckpointEntry[];

  heldTarget: string;
  pendingInterceptTarget: string;
  interceptNotice: string;

  hasSeatsData: boolean;
  seatsNotice: string;
  activeSeatId: string;
  activeSeatNpc: string;
  activeSeatStation: string;
  seats: ProxySeatOfferEntry[];
  /** The seats this player held when a new list began. The server's list says "(taken)", not by whom. */
  acceptedSeats: string[];

  hasOrdersData: boolean;
  ordersNotice: string;
  standingOrders: StandingOrderEntry[];
  envelopes: OrderEnvelopeEntry[];

  stream: TravelSeatsOrdersStream;
  freshOrdersPending: boolean;
}

export function emptyTravelSeatsOrdersState(): TravelSeatsOrdersState {
  return {
    hasTravelStatus: false,
    isTraveling: false,
    isAboardCarrier: false,
    isStranded: false,
    isHeld: false,
    travelStatusText: "",
    standingVehicle: "",
    travelNotice: "",
    routes: [],

    activeWatchCheckpoint: "",
    activeWatchWay: "",
    watchNotice: "",
    checkpoints: [],

    heldTarget: "",
    pendingInterceptTarget: "",
    interceptNotice: "",

    hasSeatsData: false,
    seatsNotice: "",
    activeSeatId: "",
    activeSeatNpc: "",
    activeSeatStation: "",
    seats: [],
    acceptedSeats: [],

    hasOrdersData: false,
    ordersNotice: "",
    standingOrders: [],
    envelopes: [],

    stream: "none",
    freshOrdersPending: false,
  };
}

function seatKey(seat: Pick<ProxySeatOfferEntry, "operationId" | "seatId">): string {
  return `${seat.operationId}/${seat.seatId}`.toLowerCase();
}

export function canAcknowledgeEnvelope(env: OrderEnvelopeEntry): boolean {
  return !env.isOutbound && env.state.toLowerCase() === "delivered";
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

export function buildStakeoutStartCommand(checkpoint: string): string | null {
  const clean = sanitizeToken(checkpoint, 64);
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

export function prepareFreshOrdersQuery(state: TravelSeatsOrdersState): TravelSeatsOrdersState {
  return {
    ...state,
    freshOrdersPending: true,
    stream: "orders_list",
  };
}

const STANDING_VEHICLE_RE = /^The\s+(.+?)\s+stands here;\s*board it and it will take you\.$/i;
const ROUTE_ROW_RE =
  /^(.+?)\s+by\s+(\S+)\s+via the\s+(.+?)\s+(moments|about\s+\d+\s+(?:seconds?|minutes?))(?:\s+\(leaves from\s+(.+?)\))?$/i;
const STRANDED_ROW_RE = /^(.+?)\s+(moments|about\s+\d+\s+(?:seconds?|minutes?))$/i;
const ABOARD_CARRIER_RE =
  /^You are aboard the\s+(.+?),\s*under way:\s*leg\s+(\d+)\s+of\s+(\d+),\s*bound for\s+(.+?);\s*it arrives in\s+(.+?)\.$/i;
const ABOARD_VEHICLE_RE = /^You are aboard the\s+(.+?):\s*(.+)$/i;
const STRANDED_STATUS_RE = /^You are stopped on the\s+(.+?),\s*(\d+)\s+checkpoints?\s+along;/i;
const ON_ROAD_STATUS_RE = /^(?:On the\s+.+?,\s*past\s+.+?;|At the end of the\s+.+\.)/i;
const HELD_STATUS_RE = /^(.+?)\s+is stopped at\s+(.+?)\s+by\s+(.+?)\.$/i;
const CHECKPOINT_ROW_RE = /^(.+?)\s+on the\s+(.+)$/i;
const SETTLE_WATCH_RE =
  /^You settle in at\s+(.+?)\.\s*Anything that comes along the\s+(.+?)\s+stops in front of you;/i;
const HOLD_TARGET_RE = /^You hold the\s+(.+?)\s+here\s+\(\+intercept\/release lets it go\)\.$/i;
const WAIT_TARGET_RE = /^You wait for the\s+(.+?):\s*if it comes this way,\s*you stop it\.$/i;
const RELEASE_HOLD_RE = /^You (?:let the|release the hold on the)\s+(.+?)\s*(?:go on\.|go\.|\.)$/i;
const STOP_WAITING_RE = /^You stop waiting for the\s+(.+?)\.$/i;
const SEAT_ROW_RE =
  /^([A-Za-z0-9#_-]+)\s+[—-]+\s+operation\s+([A-Za-z0-9#_-]+),\s*station\s+`([^`]+)`(\s+\(taken\))?$/i;
const SEAT_ACCEPT_RE =
  /^You accept seat\s+([A-Za-z0-9#_-]+)\s+on operation\s+([A-Za-z0-9#_-]+)\./i;
const SEAT_DECLINE_RE = /^You decline seat\s+([A-Za-z0-9#_-]+)\.$/i;
const SEAT_TAKE_RE =
  /^You take seat\s+([A-Za-z0-9#_-]+):\s*you now direct\s+(.+?)\s+at\s+`([^`]+)`\./i;
const OUTBOUND_ENV_RE =
  /^->\s+#(\d+)\s+rev\s+(\d+)\s+([A-Za-z]+)\s+age\s+(\S+)\s+from\s+(.+?)\s{2,}"(.*)"$/;
const INBOUND_ENV_RE =
  /^<-\s+#(\d+)\s+rev\s+(\d+)\s+([A-Za-z]+)\s+hops\s+(\d+\/\d+)\s+age\s+(\S+)\s+from\s+(.+?)\s{2,}"(.*)"$/;
const STANDING_ORDER_RE =
  /^Standing order:\s*revision\s+(\d+)\s+[—-]+\s+"(.*)"\s+\(from\s+(.+?)\)$/;
const ORDER_QUEUED_RE = /^Queued revision\s+(\d+)\s+to\s+(.+?)\s+as envelope\s+#(\d+)\./i;
const ACK_QUEUED_RE = /^(?:Acknowledgement queued as|Already acknowledged;)\s+envelope\s+#(\d+)/i;

function upsertEnvelope(list: OrderEnvelopeEntry[], entry: OrderEnvelopeEntry): OrderEnvelopeEntry[] {
  const idx = list.findIndex((e) => e.id === entry.id);
  if (idx < 0) return [...list, entry];
  const copy = list.slice();
  copy[idx] = entry;
  return copy;
}

function upsertStandingOrder(
  list: StandingOrderEntry[],
  entry: StandingOrderEntry,
): StandingOrderEntry[] {
  const idx = list.findIndex((o) => o.source.toLowerCase() === entry.source.toLowerCase());
  if (idx < 0) return [...list, entry];
  const copy = list.slice();
  copy[idx] = entry;
  return copy;
}

function grp(m: RegExpMatchArray, i: number): string {
  return (m[i] ?? "").trim();
}

function grpRaw(m: RegExpMatchArray, i: number): string {
  return m[i] ?? "";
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
        standingVehicle: "",
        travelNotice: trimmed,
        stream: "none",
      },
      changed: true,
    };
  }

  const sv = trimmed.match(STANDING_VEHICLE_RE);
  if (sv) {
    return {
      next: { ...state, standingVehicle: grp(sv, 1), travelNotice: trimmed },
      changed: true,
    };
  }

  if (trimmed === "From here you can travel to:") {
    return {
      next: {
        ...state,
        routes: [],
        standingVehicle: "",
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
        standingVehicle: "",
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

  // ---- Travel Status (+travel/status) ----
  if (trimmed === "You are not traveling.") {
    return {
      next: {
        ...state,
        hasTravelStatus: true,
        isTraveling: false,
        isAboardCarrier: false,
        isStranded: false,
        isHeld: false,
        travelStatusText: trimmed,
        stream: "none",
      },
      changed: true,
    };
  }

  if (ABOARD_CARRIER_RE.test(trimmed)) {
    return {
      next: {
        ...state,
        hasTravelStatus: true,
        isTraveling: true,
        isAboardCarrier: true,
        isStranded: false,
        isHeld: false,
        travelStatusText: trimmed,
        stream: "none",
      },
      changed: true,
    };
  }

  if (ABOARD_VEHICLE_RE.test(trimmed)) {
    return {
      next: {
        ...state,
        hasTravelStatus: true,
        isTraveling: true,
        isAboardCarrier: false,
        isStranded: false,
        isHeld: trimmed.includes("is stopped at"),
        travelStatusText: trimmed,
        stream: "none",
      },
      changed: true,
    };
  }

  if (STRANDED_STATUS_RE.test(trimmed)) {
    return {
      next: {
        ...state,
        hasTravelStatus: true,
        isTraveling: false,
        isAboardCarrier: false,
        isStranded: true,
        isHeld: false,
        travelStatusText: trimmed,
        stream: "none",
      },
      changed: true,
    };
  }

  if (ON_ROAD_STATUS_RE.test(trimmed)) {
    return {
      next: {
        ...state,
        hasTravelStatus: true,
        isTraveling: true,
        isAboardCarrier: false,
        isStranded: false,
        isHeld: false,
        travelStatusText: trimmed,
        stream: "none",
      },
      changed: true,
    };
  }

  if (HELD_STATUS_RE.test(trimmed)) {
    return {
      next: {
        ...state,
        hasTravelStatus: true,
        isTraveling: true,
        isAboardCarrier: false,
        isStranded: false,
        isHeld: true,
        travelStatusText: trimmed,
        stream: "none",
      },
      changed: true,
    };
  }

  // ---- Checkpoint Watch (+stakeout) ----
  if (trimmed === "No road out of here has a checkpoint you could watch.") {
    return {
      next: { ...state, checkpoints: [], watchNotice: trimmed, stream: "none" },
      changed: true,
    };
  }

  if (trimmed === "Checkpoints you could watch from here:") {
    return {
      next: { ...state, checkpoints: [], watchNotice: "", stream: "stakeout_list" },
      changed: true,
    };
  }

  if (trimmed.startsWith("+stakeout <checkpoint>")) {
    return {
      next: state.stream === "stakeout_list" ? { ...state, stream: "none" } : state,
      changed: true,
    };
  }

  if (indented && state.stream === "stakeout_list") {
    const cm = trimmed.match(CHECKPOINT_ROW_RE);
    if (cm) {
      return {
        next: {
          ...state,
          checkpoints: [
            ...state.checkpoints,
            { name: grp(cm, 1), way: grp(cm, 2) },
          ],
        },
        changed: true,
      };
    }
  }

  const sw = trimmed.match(SETTLE_WATCH_RE);
  if (sw) {
    return {
      next: {
        ...state,
        activeWatchCheckpoint: grp(sw, 1),
        activeWatchWay: grp(sw, 2),
        watchNotice: trimmed,
        stream: "none",
      },
      changed: true,
    };
  }

  if (trimmed === "You give up the watch.") {
    return {
      next: {
        ...state,
        activeWatchCheckpoint: "",
        activeWatchWay: "",
        watchNotice: trimmed,
        stream: "none",
      },
      changed: true,
    };
  }

  // ---- Intercept (+intercept) ----
  const ht = trimmed.match(HOLD_TARGET_RE);
  if (ht) {
    return {
      next: { ...state, heldTarget: grp(ht, 1), interceptNotice: trimmed },
      changed: true,
    };
  }

  const wt = trimmed.match(WAIT_TARGET_RE);
  if (wt) {
    return {
      next: { ...state, pendingInterceptTarget: grp(wt, 1), interceptNotice: trimmed },
      changed: true,
    };
  }

  if (RELEASE_HOLD_RE.test(trimmed)) {
    return {
      next: { ...state, heldTarget: "", interceptNotice: trimmed },
      changed: true,
    };
  }

  if (STOP_WAITING_RE.test(trimmed)) {
    return {
      next: { ...state, pendingInterceptTarget: "", interceptNotice: trimmed },
      changed: true,
    };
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

  // ---- Standing Orders & Envelopes (+orders / +order) ----
  if (trimmed === "No traffic.") {
    return {
      next: {
        ...state,
        hasOrdersData: true,
        envelopes: [],
        standingOrders: [],
        ordersNotice: trimmed,
        freshOrdersPending: false,
        stream: "none",
      },
      changed: true,
    };
  }

  const outEnv = trimmed.match(OUTBOUND_ENV_RE);
  if (outEnv) {
    const baseEnvs = state.freshOrdersPending ? [] : state.envelopes;
    const baseOrders = state.freshOrdersPending ? [] : state.standingOrders;
    return {
      next: {
        ...state,
        hasOrdersData: true,
        ordersNotice: "",
        freshOrdersPending: false,
        standingOrders: baseOrders,
        envelopes: upsertEnvelope(baseEnvs, {
          id: grpRaw(outEnv, 1),
          isOutbound: true,
          revision: Number.parseInt(grpRaw(outEnv, 2), 10) || 0,
          state: grpRaw(outEnv, 3),
          hops: "",
          age: grpRaw(outEnv, 4),
          source: grp(outEnv, 5),
          payload: grpRaw(outEnv, 6),
        }),
      },
      changed: true,
    };
  }

  const inEnv = trimmed.match(INBOUND_ENV_RE);
  if (inEnv) {
    const baseEnvs = state.freshOrdersPending ? [] : state.envelopes;
    const baseOrders = state.freshOrdersPending ? [] : state.standingOrders;
    return {
      next: {
        ...state,
        hasOrdersData: true,
        ordersNotice: "",
        freshOrdersPending: false,
        standingOrders: baseOrders,
        envelopes: upsertEnvelope(baseEnvs, {
          id: grpRaw(inEnv, 1),
          isOutbound: false,
          revision: Number.parseInt(grpRaw(inEnv, 2), 10) || 0,
          state: grpRaw(inEnv, 3),
          hops: grpRaw(inEnv, 4),
          age: grpRaw(inEnv, 5),
          source: grp(inEnv, 6),
          payload: grpRaw(inEnv, 7),
        }),
      },
      changed: true,
    };
  }

  const so = trimmed.match(STANDING_ORDER_RE);
  if (so) {
    const baseEnvs = state.freshOrdersPending ? [] : state.envelopes;
    const baseOrders = state.freshOrdersPending ? [] : state.standingOrders;
    return {
      next: {
        ...state,
        hasOrdersData: true,
        ordersNotice: "",
        freshOrdersPending: false,
        envelopes: baseEnvs,
        standingOrders: upsertStandingOrder(baseOrders, {
          revision: Number.parseInt(grpRaw(so, 1), 10) || 0,
          payload: grpRaw(so, 2),
          source: grp(so, 3),
        }),
      },
      changed: true,
    };
  }

  if (ORDER_QUEUED_RE.test(trimmed) || ACK_QUEUED_RE.test(trimmed)) {
    return {
      next: { ...state, ordersNotice: trimmed },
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
