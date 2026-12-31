// The economy code that loads with the login page: what the chart, quarry and deck
// screens read. The rest is `economy.ts`, which
// comes with the windows over the scene (doc 53 unit CL.15, B-135). Nothing here may import from it.

import { isValidSurfacePlanAddress } from "../quarry";

export function isValidHullDbref(hullRef: string | null | undefined): boolean {
  return typeof hullRef === "string" && /^#\d+$/.test(hullRef.trim());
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

export function cleanSingleLineToken(raw: string | null | undefined, maxLen = 80): string {
  return (raw ?? "")
    .replace(/[\r\n\t]+/g, " ")
    .replace(/\s+/g, " ")
    .trim()
    .slice(0, maxLen);
}

