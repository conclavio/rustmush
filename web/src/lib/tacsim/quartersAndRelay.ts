/**
 * What `+home` prints, until the homes move onto their feed (doc 53c unit CL.56), and the commands of a home, its
 * guests and a station. The billets of the Squad window come from `port.operations` (`squadFeeds.ts`).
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

export type QuartersStreamMode = "none" | "tenancy";

export interface QuartersAndRelayState {
  tenancies: HomeTenancyEntry[];
  homeNotice: string;
  expectingFreshHome: boolean;
  stream: QuartersStreamMode;
}

export function emptyQuartersAndRelayState(): QuartersAndRelayState {
  return {
    tenancies: [],
    homeNotice: "",
    expectingFreshHome: false,
    stream: "none",
  };
}

const TENANCY_HEAD_RE = /^Tenancy\s+#(\d+)\s+[—-]\s+(.+?)\s+\(property\s+#(\d+)\)\s+·\s+(.+)$/i;
const GUEST_LINE_RE = /^(.+?):\s+you\s+are\s+a\s+guest\s+here\.$/i;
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

export function prepareFreshHome(state: QuartersAndRelayState): QuartersAndRelayState {
  return { ...state, tenancies: [], homeNotice: "", expectingFreshHome: true };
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

    default:
      return { next: state, changed: false };
  }
}

export function foldQuartersAndRelayOutput(
  current: QuartersAndRelayState,
  rawBlock: string,
): { next: QuartersAndRelayState; changed: boolean } {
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
