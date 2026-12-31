/** The commands of a field (`+field`) and of the rigs of a bay (`+tv`). What the window shows of both is in `squadFeeds.ts`. */

const VALID_BEARINGS = new Set(["n", "ne", "e", "se", "s", "sw", "w", "nw"]);
const VALID_BANDS = new Set(["close", "near", "far", "distant"]);

function normBearing(raw: string | null | undefined): string | null {
  const t = (raw ?? "").trim().toLowerCase();
  return VALID_BEARINGS.has(t) ? t : null;
}

function normBand(raw: string | null | undefined): string | null {
  const t = (raw ?? "").trim().toLowerCase();
  return VALID_BANDS.has(t) ? t : null;
}

/** It says that it is a bearing, so inside a field it marks nobody: there a lone N, E, S or W is a party. */
export function buildFieldMarkContactCommand(bearing: string, band?: string | null): string | null {
  const b = normBearing(bearing);
  if (!b) return null;
  const bd = normBand(band);
  return bd ? `+field/mark bearing ${b} ${bd}=hostile` : `+field/mark bearing ${b}=hostile`;
}

export function buildFieldFireContactCommand(bearing: string, band?: string | null): string | null {
  const b = normBearing(bearing);
  if (!b) return null;
  const bd = normBand(band);
  return bd ? `+field/fire ${b} ${bd}` : `+field/fire ${b}`;
}

/** It names the field, by its site and its number there, so it marks nobody anywhere else. */
export function buildFieldMarkPartyCommand(
  site: unknown,
  ordinal: unknown,
  partyLetter: string,
  mark: "hostile" | "friendly" | "clear",
): string | null {
  const p = (partyLetter ?? "").trim().toUpperCase();
  if (!/^[A-Z]$/.test(p) || typeof site !== "string" || !/^[a-z0-9_.]+$/.test(site) || !Number.isInteger(ordinal)) return null;
  return `+field/mark ${site}#${ordinal}/${p}=${mark}`;
}

export function buildFieldVoidCommand(): string {
  return "+field/void";
}

/** Signs the lease of a design. The prospecting rig has no word of its own. */
export function buildTvLeaseCommand(design: string | null): string | null {
  if (design === null) return "+tv/lease go";
  return /^[a-z0-9_-]{1,32}$/.test(design) ? `+tv/lease ${design} go` : null;
}

export function buildTvReturnCommand(slot: number): string | null {
  return Number.isInteger(slot) && slot >= 1 && slot <= 8 ? `+tv/${slot} lease return go` : null;
}

/** The words with which a lessee signs for the rights that Occator lends with a rig. */
export function buildTvSignLoansCommand(slot: number): string | null {
  return Number.isInteger(slot) && slot >= 1 && slot <= 8 ? `+tv/${slot}/permissions go` : null;
}

export function buildTvBoardCommand(slot: number, board: boolean): string | null {
  if (!Number.isInteger(slot) || slot < 1 || slot > 8) return null;
  return board ? `+tv/${slot} board` : `+tv/${slot} leave`;
}

export function buildTvPostureCommand(
  slot: number,
  posture: "return" | "guard" | "hold",
): string | null {
  if (!Number.isInteger(slot) || slot < 1 || slot > 8) return null;
  return `+tv/${slot} posture ${posture}`;
}

export function buildTvPlanClearCommand(slot: number): string | null {
  if (!Number.isInteger(slot) || slot < 1 || slot > 8) return null;
  return `+tv/${slot} plan clear`;
}

export function buildTvBayCommand(enterBay: boolean): string {
  return enterBay ? "+tv/bay in" : "+tv/bay out";
}

export function buildTvQuietCommand(quietOn: boolean): string {
  return quietOn ? "+tv/quiet on" : "+tv/quiet off";
}
