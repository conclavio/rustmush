/**
 * Wave Q: Pure state folders, parsers, and safe command builders for:
 * - Quarters & Guest Access (`+home`, `+guest add/remove`, `+home/leave`)
 * - Control Billets & Foreground Focus (`+stations`, `+focus`, `+focus/release`, `+seat/leave`)
 * - Corridor Relay & Light-Speed Comms Tariff Board (`+relay`, `+relay/receipts`)
 */

import { stripNumericId } from "./squadAndLog";

export interface HomeTenancyEntry {
  tenancyId: string;
  propertyName: string;
  propertyId: string;
  status: string;
  tenants: string[];
  guests: string[];
  pendingNotice: string;
  isGuestOnly: boolean;
}

export interface ControlBilletEntry {
  unitName: string;
  stationId: string;
  role: string;
  isFocused: boolean;
  isProxySeat: boolean;
  proxyNpcName: string;
}

export interface RelayLinkEntry {
  pairState: string;
  userClass: string;
  serviceState: string;
  scheduleDetail: string;
}

export interface RelayReceiptEntry {
  pair: string;
  kind: string;
  trafficClass: string;
  timing: string;
  units: string;
}

export type QuartersStreamMode = "none" | "tenancy" | "billets" | "relay";

export interface QuartersAndRelayState {
  tenancies: HomeTenancyEntry[];
  homeNotice: string;
  billets: ControlBilletEntry[];
  billetsNotice: string;
  relayBoardHeader: string;
  relayTariffLine: string;
  relayNotice: string;
  relayLinks: RelayLinkEntry[];
  relayReceipts: RelayReceiptEntry[];
  expectingFreshHome: boolean;
  expectingFreshReceipts: boolean;
  stream: QuartersStreamMode;
}

export function emptyQuartersAndRelayState(): QuartersAndRelayState {
  return {
    tenancies: [],
    homeNotice: "",
    billets: [],
    billetsNotice: "",
    relayBoardHeader: "",
    relayTariffLine: "",
    relayNotice: "",
    relayLinks: [],
    relayReceipts: [],
    expectingFreshHome: false,
    expectingFreshReceipts: false,
    stream: "none",
  };
}

const TENANCY_HEAD_RE = /^Tenancy\s+#(\d+)\s+[—-]\s+(.+?)\s+\(property\s+#(\d+)\)\s+·\s+(.+)$/i;
const GUEST_LINE_RE = /^(.+?):\s+you\s+are\s+a\s+guest\s+here\.$/i;
const BILLET_ROW_RE = /^(.+?)\s+[—-]\s+`([^`]+)`\s+\(([^)]+)\)(\s+\[FOCUSED\])?$/;
const PROXY_ROLE_RE = /^seat:\s+you\s+are\s+directing\s+(.+)$/i;
const RELAY_LINK_RE = /^([^;]+);\s+your\s+class\s+([^;]+);\s+service\s+([A-Za-z]+);\s+(.+)$/i;
const RELAY_RECEIPT_RE = /^(\S+)\s+(\S+)\s+([^:]+):\s+(.+?);\s+(\d+)\s+units\.$/i;

const SAFE_ACTOR_RE = /^[#A-Za-z0-9][A-Za-z0-9 .,'_-]{0,47}$/;
/** A unit's number: alone, or after its name as `+stations` prints it. */
const UNIT_NUMBER_RE = /^#?(\d+)$|\(#(\d+)\)$/;
const SAFE_STATION_RE = /^[A-Za-z0-9_.-]{1,32}$/;

export function buildGuestAddCommand(rawPlayer: string, tenancyId?: string | null): string | null {
  const who = (rawPlayer ?? "").trim();
  if (!SAFE_ACTOR_RE.test(who)) return null;
  const tid = stripNumericId(tenancyId);
  return tid ? `+guest add ${who} home=#${tid}` : `+guest add ${who}`;
}

export function buildGuestRemoveCommand(
  rawPlayer: string,
  tenancyId?: string | null,
): string | null {
  const who = (rawPlayer ?? "").trim();
  if (!SAFE_ACTOR_RE.test(who)) return null;
  const tid = stripNumericId(tenancyId);
  return tid ? `+guest remove ${who} home=#${tid}` : `+guest remove ${who}`;
}

export function buildHomeLeaveCommand(tenancyId?: string | null): string {
  const tid = stripNumericId(tenancyId);
  return tid ? `+home/leave #${tid}` : "+home/leave";
}

/**
 * A command on one station of a unit, by the unit's number. From inside a cab or a bridge its name matches nothing in
 * the room, so the server finds it by number alone (53a B-080).
 */
export function buildStationCommand(verb: string, unit: string, stationId: string): string | null {
  const found = UNIT_NUMBER_RE.exec((unit ?? "").trim());
  const st = (stationId ?? "").trim();
  if (!found || !SAFE_STATION_RE.test(st)) return null;
  return `${verb} #${found[1] ?? found[2]}/${st}`;
}

export function buildReleaseFocusCommand(isProxySeat: boolean): string {
  return isProxySeat ? "+seat/leave" : "+focus/release";
}

export function prepareFreshHome(state: QuartersAndRelayState): QuartersAndRelayState {
  return { ...state, tenancies: [], homeNotice: "", expectingFreshHome: true };
}

export function prepareFreshRelayReceipts(state: QuartersAndRelayState): QuartersAndRelayState {
  return { ...state, relayReceipts: [], expectingFreshReceipts: true };
}

function parseCsv(raw: string): string[] {
  return raw
    .split(",")
    .map((s) => s.trim())
    .filter(Boolean);
}

function foldSingleLine(
  state: QuartersAndRelayState,
  rawLine: string,
): { next: QuartersAndRelayState; changed: boolean } {
  if (!rawLine || !rawLine.trim()) return { next: state, changed: false };
  const indented = rawLine.startsWith("  ");
  const trimmed = rawLine.trim();

  if (trimmed === "You have no home and no standing invitation.") {
    return {
      next: {
        ...state,
        tenancies: [],
        homeNotice: trimmed,
        expectingFreshHome: false,
        stream: "none",
      },
      changed: true,
    };
  }

  if (!indented) {
    const tm = TENANCY_HEAD_RE.exec(trimmed);
    if (tm) {
      const base = state.expectingFreshHome ? [] : state.tenancies;
      const tid = tm[1] ?? "";
      const entry: HomeTenancyEntry = {
        tenancyId: tid,
        propertyName: (tm[2] ?? "").trim(),
        propertyId: tm[3] ?? "",
        status: (tm[4] ?? "").trim(),
        tenants: [],
        guests: [],
        pendingNotice: "",
        isGuestOnly: false,
      };
      const idx = base.findIndex((t) => !t.isGuestOnly && t.tenancyId === tid);
      const nextList = idx >= 0 ? base.map((t, i) => (i === idx ? entry : t)) : [...base, entry];
      return {
        next: {
          ...state,
          tenancies: nextList,
          homeNotice: "",
          expectingFreshHome: false,
          stream: "tenancy",
        },
        changed: true,
      };
    }

    const gm = GUEST_LINE_RE.exec(trimmed);
    if (gm) {
      const base = state.expectingFreshHome ? [] : state.tenancies;
      const pname = (gm[1] ?? "").trim();
      const exists = base.some(
        (t) => t.isGuestOnly && t.propertyName.toLowerCase() === pname.toLowerCase(),
      );
      const nextList = exists
        ? base
        : [
            ...base,
            {
              tenancyId: "",
              propertyName: pname,
              propertyId: "",
              status: "guest",
              tenants: [],
              guests: [],
              pendingNotice: "",
              isGuestOnly: true,
            },
          ];
      return {
        next: {
          ...state,
          tenancies: nextList,
          homeNotice: "",
          expectingFreshHome: false,
          stream: "none",
        },
        changed: true,
      };
    }
  }

  if (trimmed === "You hold no billets.") {
    return {
      next: { ...state, billets: [], billetsNotice: trimmed, stream: "none" },
      changed: true,
    };
  }
  if (trimmed === "Your billets:") {
    return {
      next: { ...state, billets: [], billetsNotice: "", stream: "billets" },
      changed: true,
    };
  }

  if (trimmed === "Relay service unavailable." || trimmed === "No public relay service.") {
    return {
      next: { ...state, relayLinks: [], relayNotice: trimmed, stream: "none" },
      changed: true,
    };
  }
  if (trimmed.startsWith("Relay board v")) {
    return {
      next: {
        ...state,
        relayBoardHeader: trimmed,
        relayTariffLine: "",
        relayNotice: "",
        relayLinks: [],
        stream: "relay",
      },
      changed: true,
    };
  }
  if (
    trimmed.startsWith("Retail tariff v") ||
    trimmed.startsWith("No paid service composed") ||
    trimmed.startsWith("Exchange charter capitalization pending")
  ) {
    const cut = trimmed.toLowerCase().indexOf("+relay/outbox");
    const clean = cut > 0 ? trimmed.slice(0, cut).trim() : trimmed;
    const merged =
      trimmed.startsWith("Exchange charter capitalization pending")
        ? state.relayTariffLine
          ? `${clean} ${state.relayTariffLine}`
          : clean
        : clean;
    return { next: { ...state, relayTariffLine: merged }, changed: true };
  }

  const rl = RELAY_LINK_RE.exec(trimmed);
  if (rl) {
    const link: RelayLinkEntry = {
      pairState: (rl[1] ?? "").trim(),
      userClass: (rl[2] ?? "").trim(),
      serviceState: (rl[3] ?? "").trim(),
      scheduleDetail: (rl[4] ?? "").trim(),
    };
    return { next: { ...state, relayLinks: [...state.relayLinks, link] }, changed: true };
  }

  const rr = RELAY_RECEIPT_RE.exec(trimmed);
  if (rr) {
    const base = state.expectingFreshReceipts ? [] : state.relayReceipts;
    const rec: RelayReceiptEntry = {
      pair: (rr[1] ?? "").trim(),
      kind: (rr[2] ?? "").trim(),
      trafficClass: (rr[3] ?? "").trim(),
      timing: (rr[4] ?? "").trim(),
      units: (rr[5] ?? "").trim(),
    };
    return {
      next: {
        ...state,
        relayReceipts: [...base, rec],
        expectingFreshReceipts: false,
      },
      changed: true,
    };
  }

  switch (state.stream) {
    case "tenancy": {
      if (!indented || state.tenancies.length === 0) {
        return { next: { ...state, stream: "none" }, changed: false };
      }
      const idx = state.tenancies.length - 1;
      const cur = state.tenancies[idx]!;
      const lower = trimmed.toLowerCase();
      if (lower.startsWith("tenants:")) {
        const copy = state.tenancies.slice();
        copy[idx] = { ...cur, tenants: parseCsv(trimmed.slice("tenants:".length)) };
        return { next: { ...state, tenancies: copy }, changed: true };
      }
      if (lower.startsWith("guests:")) {
        const copy = state.tenancies.slice();
        copy[idx] = { ...cur, guests: parseCsv(trimmed.slice("guests:".length)) };
        return { next: { ...state, tenancies: copy }, changed: true };
      }
      if (lower.startsWith("waiting for you:")) {
        const copy = state.tenancies.slice();
        copy[idx] = { ...cur, pendingNotice: trimmed.slice("waiting for you:".length).trim() };
        return { next: { ...state, tenancies: copy }, changed: true };
      }
      // Review B-185: Consume `+home` indented `funding:`, `inspection:`, `defaults:`, `notice:` lines cleanly.
      if (
        lower.startsWith("funding:") ||
        lower.startsWith("inspection:") ||
        lower.startsWith("defaults:") ||
        lower.startsWith("notice:")
      ) {
        const copy = state.tenancies.slice();
        const extra = cur.pendingNotice ? `${cur.pendingNotice} · ${trimmed}` : trimmed;
        copy[idx] = { ...cur, pendingNotice: extra };
        return { next: { ...state, tenancies: copy }, changed: true };
      }
      return { next: state, changed: false };
    }

    case "billets": {
      if (!indented) return { next: { ...state, stream: "none" }, changed: false };
      const bm = BILLET_ROW_RE.exec(trimmed);
      if (!bm) return { next: state, changed: false };
      const role = (bm[3] ?? "").trim();
      const pm = PROXY_ROLE_RE.exec(role);
      const entry: ControlBilletEntry = {
        unitName: (bm[1] ?? "").trim(),
        stationId: (bm[2] ?? "").trim(),
        role,
        isFocused: Boolean(bm[4]),
        isProxySeat: Boolean(pm),
        proxyNpcName: pm ? (pm[1] ?? "").trim() : "",
      };
      return { next: { ...state, billets: [...state.billets, entry] }, changed: true };
    }

    default:
      return { next: state, changed: false };
  }
}

export function foldQuartersAndRelayOutput(
  current: QuartersAndRelayState,
  rawBlock: string,
): QuartersAndRelayState | null {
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
