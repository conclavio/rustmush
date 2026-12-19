/**
 * Wave U: Pure state folders, parsers, and safe command builders for:
 * - Lunar Relay Foundry (`+relaypair`, `/stock`, `/collect`, `/load`, `/unload`, `/discover`)
 * - Mobile Relay Fleet (`+relayfleet`, `/fund`, `/consent yes`, `/refit`, `/remove`)
 * - Operation Muster & Roster Lock (`+muster <op>`, `+muster/lock <op>`)
 */

import { normalizeOperationId } from "./travelSeatsOrders";

export interface RelayFabricationReceipt {
  workOrderHex: string;
  consumedLot: string;
  collected: boolean;
}

export interface MusterSlotEntry {
  unitName: string;
  station: string;
  fillLabel: string;
  isVacant: boolean;
}

export interface RelayFoundryAndMusterState {
  hasFoundryData: boolean;
  facilityId: string;
  placeId: string;
  ownerOrg: string;
  vaultId: string;
  originalStockIssued: boolean;
  blanksReceived: number;
  blanksIssued: number;
  installableLimit: number;
  receiptsCount: number;
  foundryNotice: string;
  receipts: RelayFabricationReceipt[];

  hasFleetData: boolean;
  fleetProgress: number;
  fleetProgressMax: number;
  fleetHullId: string;
  treasuryPayments: number;
  treasuryPaymentsMax: number;
  postmasterId: string;
  postmasterConsent: boolean;
  refitDone: boolean;
  launched: boolean;
  mounted: boolean;
  fleetNotice: string;

  hasMusterData: boolean;
  musterOperationId: string;
  rosterLocked: boolean;
  vacancies: number;
  musterNotice: string;
  musterSlots: MusterSlotEntry[];

  stream: "none" | "muster_list";
}

export function emptyRelayFoundryAndMusterState(): RelayFoundryAndMusterState {
  return {
    hasFoundryData: false,
    facilityId: "",
    placeId: "",
    ownerOrg: "",
    vaultId: "",
    originalStockIssued: false,
    blanksReceived: 0,
    blanksIssued: 0,
    installableLimit: 0,
    receiptsCount: 0,
    foundryNotice: "",
    receipts: [],

    hasFleetData: false,
    fleetProgress: 0,
    fleetProgressMax: 8,
    fleetHullId: "",
    treasuryPayments: 0,
    treasuryPaymentsMax: 6,
    postmasterId: "",
    postmasterConsent: false,
    refitDone: false,
    launched: false,
    mounted: false,
    fleetNotice: "",

    hasMusterData: false,
    musterOperationId: "",
    rosterLocked: false,
    vacancies: 0,
    musterNotice: "",
    musterSlots: [],

    stream: "none",
  };
}

function grp(m: RegExpMatchArray, i: number): string {
  return (m[i] ?? "").trim();
}

export function normalizeWorkOrderHex(raw: string | null | undefined): string | null {
  const m = (raw ?? "").trim().match(/([0-9a-fA-F]{16})/);
  return m && m[1] ? m[1].toLowerCase() : null;
}

function normalizeNumericId(raw: string | null | undefined): string | null {
  const m = (raw ?? "").trim().match(/(\d+)/);
  return m && m[1] ? m[1] : null;
}

export function buildRelayPairStockCommand(): string {
  return "+relaypair/stock";
}

export function buildRelayPairCollectCommand(workOrderHex: string): string | null {
  const hex = normalizeWorkOrderHex(workOrderHex);
  return hex ? `+relaypair/collect wo#${hex}` : null;
}

export function buildRelayPairCargoCommand(load: boolean, halfId: string): string | null {
  const id = normalizeNumericId(halfId);
  if (!id) return null;
  return load ? `+relaypair/load #${id}` : `+relaypair/unload #${id}`;
}

export function buildRelayPairDiscoverCommand(halfId: string): string | null {
  const id = normalizeNumericId(halfId);
  return id ? `+relaypair/discover #${id}` : null;
}

export function buildRelayFleetFundCommand(): string {
  return "+relayfleet/fund";
}

export function buildRelayFleetConsentCommand(): string {
  return "+relayfleet/consent yes";
}

export function buildRelayFleetRemoveCommand(): string {
  return "+relayfleet/remove";
}

export function buildRelayFleetRefitCommand(workOrderHex: string): string | null {
  const hex = normalizeWorkOrderHex(workOrderHex);
  return hex ? `+relayfleet/refit wo#${hex}` : null;
}

export function buildMusterCommand(opId: string, lockRoster = false): string | null {
  const op = normalizeOperationId(opId);
  if (!op) return null;
  return lockRoster ? `+muster/lock ${op}` : `+muster ${op}`;
}

const FOUNDRY_HEADER_RE =
  /^Lunar relay foundry\s+#(\d+)\s+at\s+#(\d+);\s*org:([^;]+);\s*vault\s+(\S+)\./i;
const FOUNDRY_QUOTA_RE =
  /^Original blank stock issued:\s*(true|false);\s*blanks received:\s*(\d+);\s*blanks issued:\s*(\d+)\s*\/\s*(\d+);\s*fabrication receipts:\s*(\d+)\s*\/\s*(\d+)\./i;
const FOUNDRY_RECEIPT_RE =
  /^Work order\s+([0-9a-fA-F]{16}),\s*consumed lot\s+([^,]+),\s*collected:\s*(true|false)$/i;
const RELAY_CARGO_RE = /^Relay cargo\s+#(\d+)\s+(loaded|unloaded)\b/i;
const FLEET_STATUS_RE =
  /^A Half Afloat:\s*(\d+)\/(\d+);\s*hull\s+#(\d+);\s*(\d+)\s+of\s+(\d+)\s+treasury payments;\s*Postmaster\s+#(\d+)\s+consent\s+(true|false);\s*refit\s+(true|false);\s*launched\s+(true|false);\s*mounted\s+(true|false)\./i;
const MUSTER_HEADER_RE = /^Muster for operation\s+([A-Za-z0-9#_-]+)(\s+\(roster locked\))?:$/i;
const MUSTER_SLOT_RE = /^(.+?)\s+`([^`]+)`\s+[—-]+\s+(.+)$/;
const MUSTER_VACANCIES_RE = /^(\d+)\s+vacancy\(ies\)\s+[—-]+\s+the operation stands\.$/i;

function foldLine(
  state: RelayFoundryAndMusterState,
  rawLine: string,
): { next: RelayFoundryAndMusterState; changed: boolean } {
  if (!rawLine || !rawLine.trim()) return { next: state, changed: false };
  const indented = rawLine.startsWith("  ");
  const trimmed = rawLine.trim();

  // ---- Lunar Relay Foundry (+relaypair) ----
  const fh = trimmed.match(FOUNDRY_HEADER_RE);
  if (fh) {
    return {
      next: {
        ...state,
        hasFoundryData: true,
        facilityId: grp(fh, 1),
        placeId: grp(fh, 2),
        ownerOrg: grp(fh, 3),
        vaultId: grp(fh, 4),
        receipts: [],
        foundryNotice: "",
        stream: "none",
      },
      changed: true,
    };
  }

  const fq = trimmed.match(FOUNDRY_QUOTA_RE);
  if (fq) {
    return {
      next: {
        ...state,
        hasFoundryData: true,
        originalStockIssued: grp(fq, 1).toLowerCase() === "true",
        blanksReceived: Number.parseInt(grp(fq, 2), 10) || 0,
        blanksIssued: Number.parseInt(grp(fq, 3), 10) || 0,
        installableLimit: Number.parseInt(grp(fq, 4), 10) || 0,
        receiptsCount: Number.parseInt(grp(fq, 5), 10) || 0,
      },
      changed: true,
    };
  }

  const fr = trimmed.match(FOUNDRY_RECEIPT_RE);
  if (fr) {
    const hex = grp(fr, 1).toLowerCase();
    const entry: RelayFabricationReceipt = {
      workOrderHex: hex,
      consumedLot: grp(fr, 2),
      collected: grp(fr, 3).toLowerCase() === "true",
    };
    const idx = state.receipts.findIndex((r) => r.workOrderHex === hex);
    const receipts = idx < 0 ? [...state.receipts, entry] : state.receipts.map((r, i) => (i === idx ? entry : r));
    return {
      next: { ...state, hasFoundryData: true, receipts },
      changed: true,
    };
  }

  if (
    RELAY_CARGO_RE.test(trimmed) ||
    trimmed === "The lunar relay foundry is unavailable" ||
    trimmed === "The lunar relay foundry needs repair" ||
    trimmed === "The lunar relay foundry has not been commissioned yet."
  ) {
    return { next: { ...state, foundryNotice: trimmed }, changed: true };
  }

  // ---- Mobile Relay Fleet (+relayfleet) ----
  const fl = trimmed.match(FLEET_STATUS_RE);
  if (fl) {
    return {
      next: {
        ...state,
        hasFleetData: true,
        fleetProgress: Number.parseInt(grp(fl, 1), 10) || 0,
        fleetProgressMax: Math.max(1, Number.parseInt(grp(fl, 2), 10) || 8),
        fleetHullId: grp(fl, 3),
        treasuryPayments: Number.parseInt(grp(fl, 4), 10) || 0,
        treasuryPaymentsMax: Math.max(1, Number.parseInt(grp(fl, 5), 10) || 6),
        postmasterId: grp(fl, 6),
        postmasterConsent: grp(fl, 7).toLowerCase() === "true",
        refitDone: grp(fl, 8).toLowerCase() === "true",
        launched: grp(fl, 9).toLowerCase() === "true",
        mounted: grp(fl, 10).toLowerCase() === "true",
        fleetNotice: "",
        stream: "none",
      },
      changed: true,
    };
  }

  if (
    trimmed === "Postmaster consent recorded." ||
    /^Fleet program not present\.?$/i.test(trimmed) ||
    trimmed.startsWith("Fleet refit complete;") ||
    trimmed.startsWith("Fleet pair removed to the Lunar dock") ||
    trimmed.startsWith("Fleet refit restored using")
  ) {
    return { next: { ...state, fleetNotice: trimmed }, changed: true };
  }

  // ---- Operation Muster (+muster) ----
  const mh = trimmed.match(MUSTER_HEADER_RE);
  if (mh) {
    return {
      next: {
        ...state,
        hasMusterData: true,
        musterOperationId: grp(mh, 1),
        rosterLocked: Boolean(mh[2]),
        musterSlots: [],
        vacancies: 0,
        musterNotice: "",
        stream: "muster_list",
      },
      changed: true,
    };
  }

  if (indented && state.stream === "muster_list") {
    if (trimmed === "(no committed units)") {
      return {
        next: { ...state, musterNotice: "No committed units on this operation." },
        changed: true,
      };
    }
    const ms = trimmed.match(MUSTER_SLOT_RE);
    if (ms) {
      const fillLabel = grp(ms, 3);
      return {
        next: {
          ...state,
          musterSlots: [
            ...state.musterSlots,
            {
              unitName: grp(ms, 1),
              station: grp(ms, 2),
              fillLabel,
              isVacant: fillLabel.toLowerCase() === "vacant",
            },
          ],
        },
        changed: true,
      };
    }
  }

  const mv = trimmed.match(MUSTER_VACANCIES_RE);
  if (mv) {
    return {
      next: {
        ...state,
        vacancies: Number.parseInt(grp(mv, 1), 10) || 0,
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

export function foldRelayFoundryAndMusterOutput(
  state: RelayFoundryAndMusterState,
  text: string,
): { next: RelayFoundryAndMusterState; changed: boolean } {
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
