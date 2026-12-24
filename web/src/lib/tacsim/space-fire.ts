// Authoritative Doc 49 (`CC.8` / `CC.9`) `space.cockpit` fire-picture, mount magazine,
// dual-mode laser posture, and 5-band hull aspect decoder for the Web Bridge Flight Visor.

export type SpaceMountFamily = "laser" | "tubes" | "spinal" | "point_defence";

export type SpaceMountState =
  | "ready"
  | "cycling"
  | "empty"
  | "too_hot"
  | "past_reach"
  | "down";

export type SpaceLaserMode = "offense" | "defense" | null;

export interface SpaceMountRow {
  id: string;
  family: SpaceMountFamily;
  state: SpaceMountState;
  readyInMs: number;
  mode: SpaceLaserMode;
  rounds: number | null;
  roundsMax: number | null;
  damage: number | null;
  flightMs: number | null;
}

export interface SpaceHeldLock {
  id: string;
  label: string;
  rangeM: number;
  facet: string; // "front" | "left" | "right" | "rear" | "top"
}

export interface SpaceMiningDroneWingSlot {
  slot: number;
  rock: string;
  family: string;
}

export interface SpaceMiningState {
  clusterId?: string | null;
  clusterLabel?: string | null;
  zone?: "core" | "frontier" | null;
  isProspector?: boolean | null;
  maxDrones?: number | null;
  freeDroneSlots?: number | null;
  frontierBloomHeat?: number | null;
  /** B-215: mining bloom on the gauges' own scale, 0 to 1000. It is not hull heat. */
  bloomPermille?: number | null;
  holdCapacityTonnes?: number | null;
  matchedRock: string | null;
  approachingRock: string | null;
  activeDrones: number;
  laserRock: string | null;
  laserFamily?: string;
  laserYieldTonnes?: number;
  laserStartedIc?: number;
  laserDueIc?: number;
  drones?: SpaceMiningDroneWingSlot[];
}

export interface SpaceCockpitContactRow {
  id: string;
  label: string;
  kind: "ship" | "derelict" | "torpedo" | "rock";
  relation: string;
  locked: boolean;
  burning: boolean;
  bearingDeg: number;
  pitchDeg: number;
  ttiS: number | null;
}

export interface SpaceCanopyBody {
  id: string;
  label: string;
  bearingDeg: number;
  pitchDeg: number;
  distanceKm: number;
  radiusKm: number;
}

export type SpacePdcMode = "AUTO" | "MAN";

export interface SpaceFireSnapshot {
  mounts: SpaceMountRow[];
  lockId: string | null;
  lock: SpaceHeldLock | null;
  emcon: string;
  thrustPermille: number;
  siteId: string | null;
  mining: SpaceMiningState | null;
  hullPct: number | null;
  disabled?: boolean | null;
  hullStatus?: "operational" | "disabled" | null;
  heatPermille: number | null;
  deltaVMps: number | null;
  pdcMode: SpacePdcMode | null;
  yawDeg: number | null;
  pitchDeg: number | null;
  rollDeg: number | null;
  speedMps: number | null;
  progradeBearingDeg: number | null;
  progradePitchDeg: number | null;
  callsign?: string | null;
  cockpitContacts?: SpaceCockpitContactRow[];
  canopyBodies?: SpaceCanopyBody[];
  /** Wave NZ: Live reaction mass / coolant reserve in kilograms from `space.cockpit.propellant_kg`. */
  propellantKg?: number | null;
  /** Wave NZ: Subsystem faults that `+helm/repair` takes now (`radiator`, `drive`, `pdc`, `sensor`). */
  crits?: string[];
  /** B-220: every fault the ship carries, in a combat bubble or out; null when the server does not say. */
  damagedSubsystems?: string[] | null;
  /** Damage control's patches; at 0 ms left a patch holds. */
  patches?: SpaceSubsystemPatch[];
  /** B-215: whether coolant, decoys and repairs work now; null when the server does not say. */
  bubbleActive?: boolean | null;
  /** B-116: the customs picket on the ship; null when the server does not say. */
  picket?: SpacePicketState | null;
  /** Wave NZ: Remaining ECM decoy canisters from `space.cockpit.decoys_remaining`. */
  decoysRemaining?: number | null;
  /** Wave NZ: Remaining active ECM decoy burn time in milliseconds (`space.cockpit.active_decoy_ms`). */
  activeDecoyMs?: number;
}

export interface SpaceSubsystemPatch {
  subsystem: string;
  remainingMs: number;
}

export interface SpacePicketState {
  /** Whether a picket holds the ship: told to heave to, and neither cleared nor run. */
  hailed: boolean;
  /** Her order that customs has not recorded yet. */
  pending: "submit" | "run" | null;
}

/** One damaged subsystem as the crew sees it: open, under repair with the seconds left, or patched. */
export interface SpaceSubsystemDamageItem {
  slug: string;
  label: string;
  state: "open" | "patching" | "patched";
  remainingSec: number;
}

export interface SpaceSubsystemCritItem {
  slug: string;
  label: string;
  repairCommand: string;
}

export interface SpaceEngineeringState {
  /** Every damaged subsystem. */
  damage: SpaceSubsystemDamageItem[];
  /** The ones a repair can be ordered for now. */
  crits: SpaceSubsystemCritItem[];
  propellantKg: number | null;
  decoysRemaining: number | null;
  activeDecoySec: number;
  canRepair: boolean;
  repairDisabledReason: string | null;
  canCoolant: boolean;
  coolantDisabledReason: string | null;
  canDecoy: boolean;
  decoyDisabledReason: string | null;
}

export interface SpaceProgradeAlignment {
  kind: "prograde" | "retrograde" | "off_axis";
  angleDeg: number;
  label: string;
}

export interface SpaceShipVitals {
  hullPct: number | null;
  hullTone: "nominal" | "warn" | "critical";
  heatPct: number | null;
  heatTone: "nominal" | "warm" | "critical";
  deltaVMps: number | null;
  lowDeltaV: boolean;
  pdcMode: SpacePdcMode | null;
}

export interface SpaceCombatAlertItem {
  id:
    | "hull_critical"
    | "subsystem_crit"
    | "heat_critical"
    | "mounts_down"
    | "mounts_hot"
    | "mounts_dry"
    | "mounts_low"
    | "low_dv";
  severity: "danger" | "warn";
  label: string;
  detail: string;
  actionLabel?: string;
  actionCommand?: string;
}

/**
 * Review B-08: Shared own-hull disabled/wrecked check. Uses the server's explicit
 * `disabled` / `hull_status` field from `space.cockpit` when present, falling back to
 * `hullPct <= 0` only for frames that omit those fields.
 */
export function isSpaceHullDisabled(
  snap:
    | Pick<SpaceFireSnapshot, "disabled" | "hullStatus" | "hullPct">
    | null
    | undefined,
): boolean {
  if (!snap) return false;
  if (typeof snap.disabled === "boolean") return snap.disabled;
  if (snap.hullStatus === "disabled") return true;
  if (snap.hullStatus === "operational") return false;
  return snap.hullPct !== null && Number.isFinite(snap.hullPct) && snap.hullPct <= 0;
}

/**
 * Review B-53: Shared 6-DOF docking-session active check across bridge, chart, quarry,
 * port, and picture views. Only the docking frame is proof of a session: the camera is the
 * viewer's own choice (B-346), so its mode has no say here.
 */
export function isSpaceDockingActive(
  _spaceMode: string | null | undefined,
  spaceDockingData: unknown,
): boolean {
  if (spaceDockingData === null || typeof spaceDockingData !== "object") return false;
  const rec = spaceDockingData as { active?: unknown; closed?: unknown; refused?: unknown };
  return rec.active !== false && rec.closed !== true && rec.refused !== true;
}

/**
 * Review B-30: Mirrors `BridgeRole::channel_names` in `crates/tacsim/src/space/commands.rs`. The
 * station `none` controls nothing. Before a frame says which one the player holds (`null`/`""`), all are open.
 */
export function spaceSeatHasChannel(
  seat: string | null | undefined,
  channel: "movement" | "sensors" | "fire" | "damage_control" | "flight_ops",
): boolean {
  const norm = (seat ?? "").trim().toLowerCase();
  if (!norm || norm === "command") return true;
  if (norm === "helm") return channel === "movement";
  if (norm === "tactical") return channel === "sensors" || channel === "fire";
  if (norm === "ew") return channel === "sensors";
  if (norm === "engineering") return channel === "damage_control";
  if (norm === "flight_ops") return channel === "flight_ops";
  return false;
}

/**
 * Whether the station controls `command`, an order that an alert or a firing solution offers. Each has the
 * channel that its handler in `crates/tacsim/src/space/commands.rs` asks for.
 */
export function spaceSeatMaySend(seat: string | null | undefined, command: string): boolean {
  if (command === "+helm/coolant") {
    return spaceSeatHasChannel(seat, "damage_control") || spaceSeatHasChannel(seat, "movement");
  }
  if (command.startsWith("+helm/repair")) return spaceSeatHasChannel(seat, "damage_control");
  return spaceSeatHasChannel(seat, command.startsWith("+tac/") ? "fire" : "movement");
}

/**
 * Evaluates urgent ship-to-ship combat alert banners from live `space.cockpit` vitals and
 * mount states (hull breach, thermal overload, overheated/empty ordnance, low delta-v).
 */
export function evaluateSpaceCombatAlerts(snap: SpaceFireSnapshot): SpaceCombatAlertItem[] {
  if (isSpaceHullDisabled(snap)) {
    return [
      {
        id: "hull_critical",
        severity: "danger",
        label: "Hull Wrecked",
        detail: "0% integrity — systems offline",
      },
    ];
  }
  const alerts: SpaceCombatAlertItem[] = [];
  if (snap.hullPct !== null && snap.hullPct < 30) {
    alerts.push({
      id: "hull_critical",
      severity: "danger",
      label: "Hull Critical",
      detail: `${snap.hullPct}% integrity`,
    });
  }
  const faults = spaceSubsystemDamage(snap).filter((d) => d.state !== "patched");
  if (faults.length > 0) {
    const firstSlug = repairableCrits(snap)[0];
    alerts.push({
      id: "subsystem_crit",
      severity: "danger",
      label: faults.length === 1 ? "Subsystem Crit" : `${faults.length} Subsystem Crits`,
      detail: faults
        .slice(0, 3)
        .map((d) => (d.state === "patching" ? `${d.label} (${d.remainingSec}s)` : d.label))
        .join(", "),
      ...(firstSlug
        ? {
            actionLabel: `Repair ${formatSubsystemCritLabel(firstSlug)}`,
            actionCommand: formatSubsystemRepairCommand(firstSlug),
          }
        : {}),
    });
  }
  if (snap.heatPermille !== null && snap.heatPermille >= 850) {
    const heatPct = Math.round(snap.heatPermille / 10);
    const canVentCoolant =
      snap.bubbleActive !== false &&
      snap.thrustPermille <= 0 &&
      typeof snap.propellantKg === "number" &&
      snap.propellantKg >= 250;
    alerts.push({
      id: "heat_critical",
      severity: snap.heatPermille >= 950 ? "danger" : "warn",
      label: "Thermal Overload",
      detail: `${heatPct}% heat`,
      actionLabel: canVentCoolant ? "Vent Coolant" : "Cut Thrust (0%)",
      actionCommand: canVentCoolant ? "+helm/coolant" : "+helm/thrust 0",
    });
  }
  const downMounts = snap.mounts.filter((m) => m.state === "down").map((m) => m.id);
  if (downMounts.length > 0) {
    alerts.push({
      id: "mounts_down",
      severity: "danger",
      label: "Mount Offline",
      detail: downMounts.slice(0, 2).join(", "),
    });
  }
  const hotMounts = snap.mounts
    .filter((m) => m.state === "too_hot" && !(m.rounds !== null && m.rounds <= 0))
    .map((m) => m.id);
  if (hotMounts.length > 0) {
    alerts.push({
      id: "mounts_hot",
      severity: "warn",
      label: "Mounts Hot",
      detail: hotMounts.slice(0, 2).join(", "),
      actionLabel: "Cut Thrust (0%)",
      actionCommand: "+helm/thrust 0",
    });
  }
  const dryMounts = snap.mounts
    .filter((m) => m.state !== "down" && (m.state === "empty" || (m.rounds !== null && m.rounds <= 0)))
    .map((m) => m.id);
  if (dryMounts.length > 0) {
    alerts.push({
      id: "mounts_dry",
      severity: "warn",
      label: "Ordnance Dry",
      detail: dryMounts.slice(0, 2).join(", "),
    });
  } else {
    const lowMounts = snap.mounts
      .filter(
        (m) =>
          m.state !== "down" &&
          m.state !== "too_hot" &&
          m.rounds !== null &&
          m.roundsMax !== null &&
          m.roundsMax > 0 &&
          m.rounds > 0 &&
          m.rounds * 4 <= m.roundsMax,
      )
      .map((m) => `${m.id} (${m.rounds}/${m.roundsMax})`);
    if (lowMounts.length > 0) {
      alerts.push({
        id: "mounts_low",
        severity: "warn",
        label: "Low Ordnance",
        detail: lowMounts.slice(0, 2).join(", "),
      });
    }
  }
  if (snap.deltaVMps !== null && snap.deltaVMps <= 0) {
    alerts.push({
      id: "low_dv",
      severity: "danger",
      label: "Propellant Exhausted",
      detail: "0 m/s",
      actionLabel: "Cut Thrust (0%)",
      actionCommand: "+helm/thrust 0",
    });
  } else if (snap.deltaVMps !== null && snap.deltaVMps < 35) {
    alerts.push({
      id: "low_dv",
      severity: "danger",
      label: "Bingo Delta-V",
      detail: `${snap.deltaVMps} m/s`,
      actionLabel: "Cut Thrust (0%)",
      actionCommand: "+helm/thrust 0",
    });
  } else if (snap.deltaVMps !== null && snap.deltaVMps < 100) {
    alerts.push({
      id: "low_dv",
      severity: "warn",
      label: "Low Delta-V",
      detail: `${snap.deltaVMps} m/s`,
    });
  }
  return alerts;
}

function asObj(v: unknown): Record<string, unknown> | null {
  return typeof v === "object" && v !== null && !Array.isArray(v)
    ? (v as Record<string, unknown>)
    : null;
}

export function emptySpaceFireSnapshot(): SpaceFireSnapshot {
  return {
    mounts: [],
    lockId: null,
    lock: null,
    emcon: "standard",
    thrustPermille: 0,
    siteId: null,
    mining: null,
    hullPct: null,
    disabled: null,
    hullStatus: null,
    heatPermille: null,
    deltaVMps: null,
    pdcMode: null,
    yawDeg: null,
    pitchDeg: null,
    rollDeg: null,
    speedMps: null,
    progradeBearingDeg: null,
    progradePitchDeg: null,
    callsign: null,
    cockpitContacts: [],
    canopyBodies: [],
    propellantKg: null,
    crits: [],
    damagedSubsystems: null,
    patches: [],
    bubbleActive: null,
    picket: null,
    decoysRemaining: null,
    activeDecoyMs: 0,
  };
}

/** Wave NZ: Human-readable label for a canonical `space.cockpit.crits[]` slug. */
export function formatSubsystemCritLabel(slug: string): string {
  switch (slug.trim().toLowerCase()) {
    case "radiator":
      return "Radiator";
    case "drive":
      return "Main Drive";
    case "pdc":
      return "Point Defense";
    case "sensor":
      return "Sensors";
    default: {
      const clean = slug.trim();
      return clean ? clean.charAt(0).toUpperCase() + clean.slice(1) : "Subsystem";
    }
  }
}

/** Wave NZ: Format `+helm/repair <slug>` for underway damage-control recovery. */
export function formatSubsystemRepairCommand(slug: string): string {
  const clean = slug.trim().toLowerCase().replace(/[^a-z0-9_]/g, "");
  return clean ? `+helm/repair ${clean}` : "+helm/repair";
}

/** Every damaged subsystem of the ship, and how its repair stands. */
export function spaceSubsystemDamage(snap: SpaceFireSnapshot): SpaceSubsystemDamageItem[] {
  return (snap.damagedSubsystems ?? snap.crits ?? []).map((slug) => {
    const patch = snap.patches?.find((p) => p.subsystem === slug);
    return {
      slug,
      label: formatSubsystemCritLabel(slug),
      state: !patch ? "open" : patch.remainingMs > 0 ? "patching" : "patched",
      remainingSec: Math.ceil((patch?.remainingMs ?? 0) / 1000),
    };
  });
}

/** The faults a repair can be ordered for now: not one that a crew is already on. */
function repairableCrits(snap: SpaceFireSnapshot): string[] {
  if (snap.bubbleActive === false) return [];
  return (snap.crits ?? []).filter(
    (slug) => !snap.patches?.some((p) => p.subsystem === slug && p.remainingMs > 0),
  );
}

/** Why coolant and decoys are refused outside a combat bubble (B-215). */
const NO_BUBBLE_REASON = "Works only in a combat bubble";

/**
 * Wave NZ: Evaluates underway Space Engineering & Countermeasures controls
 * (`+helm/repair`, `+helm/coolant`, `+tac/decoy`) against live `space.cockpit`
 * telemetry, hull state, docking lock, and bridge station permissions.
 */
export function evaluateSpaceEngineeringState(
  snap: SpaceFireSnapshot,
  opts: { hullWrecked?: boolean; dockingActive?: boolean; seat?: string | null } = {},
): SpaceEngineeringState {
  const wrecked = opts.hullWrecked ?? isSpaceHullDisabled(snap);
  const docking = opts.dockingActive === true;
  const seat = opts.seat ?? null;
  const propellantKg = snap.propellantKg ?? null;
  const decoysRemaining = snap.decoysRemaining ?? null;
  const activeDecoyMs = Math.max(0, Math.trunc(snap.activeDecoyMs ?? 0));
  const activeDecoySec = activeDecoyMs > 0 ? Math.ceil(activeDecoyMs / 1000) : 0;

  const crits: SpaceSubsystemCritItem[] = repairableCrits(snap).map((slug) => ({
    slug,
    label: formatSubsystemCritLabel(slug),
    repairCommand: formatSubsystemRepairCommand(slug),
  }));

  const hasDcSeat = spaceSeatHasChannel(seat, "damage_control");
  const hasMoveSeat = spaceSeatHasChannel(seat, "movement");
  const hasFireOrSensorsSeat =
    spaceSeatHasChannel(seat, "fire") || spaceSeatHasChannel(seat, "sensors");

  let repairDisabledReason: string | null = null;
  if (wrecked) repairDisabledReason = "Hull wrecked — underway damage control offline";
  else if (docking) repairDisabledReason = "Unavailable during 6-DOF docking approach";
  else if (!hasDcSeat) repairDisabledReason = "Requires Command or Engineering bridge station";

  let coolantDisabledReason: string | null = null;
  if (wrecked) coolantDisabledReason = "Hull wrecked — coolant valves offline";
  else if (snap.bubbleActive === false) coolantDisabledReason = NO_BUBBLE_REASON;
  else if (docking) coolantDisabledReason = "Unavailable during 6-DOF docking approach";
  else if (!hasDcSeat && !hasMoveSeat)
    coolantDisabledReason = "Requires Command, Engineering, or Helm bridge station";
  else if (snap.heatPermille === null || snap.heatPermille <= 0)
    coolantDisabledReason = "Thermal load already at 0% — blowdown not needed";
  else if (propellantKg !== null && propellantKg < 250)
    coolantDisabledReason = `Insufficient propellant reserve (${propellantKg} kg left; needs 250 kg)`;

  let decoyDisabledReason: string | null = null;
  if (wrecked) decoyDisabledReason = "Hull wrecked — ECM launchers offline";
  else if (snap.bubbleActive === false) decoyDisabledReason = NO_BUBBLE_REASON;
  else if (docking) decoyDisabledReason = "Unavailable during 6-DOF docking approach";
  else if (!hasFireOrSensorsSeat)
    decoyDisabledReason = "Requires Command, Tactical, or EW bridge station";
  else if (decoysRemaining === null || decoysRemaining <= 0)
    decoyDisabledReason = "No ECM decoy canisters remaining";

  return {
    damage: spaceSubsystemDamage(snap),
    crits,
    propellantKg,
    decoysRemaining,
    activeDecoySec,
    canRepair: repairDisabledReason === null && crits.length > 0,
    repairDisabledReason,
    canCoolant: coolantDisabledReason === null,
    coolantDisabledReason,
    canDecoy: decoyDisabledReason === null,
    decoyDisabledReason,
  };
}

export function normalizeSpaceLaserMode(raw: unknown): SpaceLaserMode {
  if (typeof raw !== "string") return null;
  const w = raw.trim().toLowerCase();
  if (w === "offence" || w === "offense") return "offense";
  if (w === "defence" || w === "defense" || w === "point") return "defense";
  return null;
}

function normalizeFamily(raw: unknown): SpaceMountFamily {
  if (typeof raw !== "string") return "laser";
  const w = raw.trim().toLowerCase();
  if (w === "tubes" || w === "spinal" || w === "point_defence") return w;
  return "laser";
}

function normalizeState(raw: unknown): SpaceMountState {
  if (typeof raw !== "string") return "ready";
  const w = raw.trim().toLowerCase();
  if (
    w === "cycling" ||
    w === "empty" ||
    w === "too_hot" ||
    w === "past_reach" ||
    w === "down"
  ) {
    return w;
  }
  return "ready";
}

function decodeSubsystemSlugs(raw: unknown): string[] | null {
  if (!Array.isArray(raw)) return null;
  const slugs = raw
    .filter((item): item is string => typeof item === "string")
    .map((item) => item.trim().toLowerCase());
  return [...new Set(slugs)].filter(Boolean);
}

export function decodeSpaceFireFeed(cockpitData: unknown): SpaceFireSnapshot {
  const root = asObj(cockpitData);
  if (!root || root["active"] === false || root["seated"] === false) {
    return emptySpaceFireSnapshot();
  }

  // Review B-24: Server emits `"STD"` for standard emission posture (`crates/tacsim/src/space/bubble.rs:322`).
  const rawEmcon =
    typeof root["emcon"] === "string" && root["emcon"].trim().length > 0
      ? root["emcon"].trim()
      : "standard";
  const emconLow = rawEmcon.toLowerCase();
  const emcon = emconLow === "std" ? "standard" : emconLow;
  const rawThrust =
    typeof root["thrust_permille"] === "number" && Number.isFinite(root["thrust_permille"])
      ? root["thrust_permille"]
      : typeof root["throttle_permille"] === "number" && Number.isFinite(root["throttle_permille"])
        ? root["throttle_permille"]
        : 0;
  const thrustPermille = Math.max(0, Math.min(1000, Math.round(rawThrust)));
  const siteId =
    typeof root["site_id"] === "string" && root["site_id"].trim().length > 0
      ? root["site_id"].trim()
      : null;

  const hullPct =
    typeof root["hull_pct"] === "number" && Number.isFinite(root["hull_pct"])
      ? Math.max(0, Math.min(100, Math.round(root["hull_pct"])))
      : null;
  const rawHullStatus =
    typeof root["hull_status"] === "string" ? root["hull_status"].trim().toLowerCase() : "";
  const hullStatus: "operational" | "disabled" | null =
    rawHullStatus === "disabled"
      ? "disabled"
      : rawHullStatus === "operational"
        ? "operational"
        : null;
  const disabled: boolean | null =
    typeof root["disabled"] === "boolean"
      ? root["disabled"]
      : hullStatus !== null
        ? hullStatus === "disabled"
        : null;
  const heatPermille =
    typeof root["heat_permille"] === "number" && Number.isFinite(root["heat_permille"])
      ? Math.max(0, Math.min(1000, Math.round(root["heat_permille"])))
      : null;
  const deltaVMps =
    typeof root["delta_v_mps"] === "number" && Number.isFinite(root["delta_v_mps"])
      ? Math.max(0, Math.round(root["delta_v_mps"]))
      : null;
  const rawPdc =
    typeof root["pdc_mode"] === "string" ? root["pdc_mode"].trim().toUpperCase() : "";
  const pdcMode: SpacePdcMode | null =
    rawPdc === "AUTO"
      ? "AUTO"
      : rawPdc === "MAN" || rawPdc === "MANUAL"
        ? "MAN"
        : null;
  const yawDeg =
    typeof root["yaw_deg"] === "number" && Number.isFinite(root["yaw_deg"])
      ? ((Math.round(root["yaw_deg"]) % 360) + 360) % 360
      : null;
  const pitchDeg =
    typeof root["pitch_deg"] === "number" && Number.isFinite(root["pitch_deg"])
      ? Math.max(-90, Math.min(90, Math.round(root["pitch_deg"])))
      : null;
  const rollDeg =
    typeof root["roll_deg"] === "number" && Number.isFinite(root["roll_deg"])
      ? Math.max(-180, Math.min(180, Math.round(root["roll_deg"])))
      : null;
  const speedMps =
    typeof root["speed_mps"] === "number" && Number.isFinite(root["speed_mps"])
      ? Math.max(0, Math.round(root["speed_mps"]))
      : null;
  const progradeBearingDeg =
    typeof root["prograde_bearing_deg"] === "number" &&
    Number.isFinite(root["prograde_bearing_deg"])
      ? ((Math.round(root["prograde_bearing_deg"]) % 360) + 360) % 360
      : null;
  const progradePitchDeg =
    typeof root["prograde_pitch_deg"] === "number" &&
    Number.isFinite(root["prograde_pitch_deg"])
      ? Math.max(-90, Math.min(90, Math.round(root["prograde_pitch_deg"])))
      : null;
  const callsign =
    typeof root["callsign"] === "string" && root["callsign"].trim().length > 0
      ? root["callsign"].trim()
      : null;
  const propellantKg =
    typeof root["propellant_kg"] === "number" && Number.isFinite(root["propellant_kg"])
      ? Math.max(0, Math.round(root["propellant_kg"]))
      : null;
  const crits = decodeSubsystemSlugs(root["crits"]) ?? [];
  const damagedSubsystems = decodeSubsystemSlugs(root["damaged_subsystems"]);
  const patches: SpaceSubsystemPatch[] = [];
  for (const item of Array.isArray(root["patches"]) ? root["patches"] : []) {
    const p = asObj(item);
    if (typeof p?.["subsystem"] !== "string" || typeof p["remaining_ms"] !== "number") continue;
    patches.push({ subsystem: p["subsystem"].trim().toLowerCase(), remainingMs: Math.max(0, p["remaining_ms"]) });
  }
  const bubbleActive = typeof root["bubble_active"] === "boolean" ? root["bubble_active"] : null;
  const picketObj = asObj(root["picket"]);
  const pendingOrder = picketObj?.["pending"];
  const picket: SpacePicketState | null =
    typeof picketObj?.["hailed"] === "boolean"
      ? {
          hailed: picketObj["hailed"],
          pending: pendingOrder === "submit" || pendingOrder === "run" ? pendingOrder : null,
        }
      : null;
  const decoysRemaining =
    typeof root["decoys_remaining"] === "number" && Number.isFinite(root["decoys_remaining"])
      ? Math.max(0, Math.trunc(root["decoys_remaining"]))
      : null;
  const activeDecoyMs =
    typeof root["active_decoy_ms"] === "number" && Number.isFinite(root["active_decoy_ms"])
      ? Math.max(0, Math.trunc(root["active_decoy_ms"]))
      : 0;

  let mining: SpaceMiningState | null = null;
  const miningObj = asObj(root["mining"]);
  if (miningObj) {
    const laserObj = asObj(miningObj["laser"]);
    const clusterId =
      typeof miningObj["cluster"] === "string" && miningObj["cluster"].trim().length > 0
        ? miningObj["cluster"].trim()
        : typeof miningObj["cluster_id"] === "string" && miningObj["cluster_id"].trim().length > 0
          ? miningObj["cluster_id"].trim()
          : null;
    const matchedRock =
      typeof miningObj["matched_rock"] === "string" &&
      miningObj["matched_rock"].trim().length > 0
        ? miningObj["matched_rock"].trim().toUpperCase()
        : null;
    const approachingRock =
      typeof miningObj["approaching_rock"] === "string" &&
      miningObj["approaching_rock"].trim().length > 0
        ? miningObj["approaching_rock"].trim().toUpperCase()
        : null;
    const activeDrones =
      typeof miningObj["active_drones"] === "number"
        ? Math.max(0, Math.trunc(miningObj["active_drones"]))
        : 0;
    const laserRock =
      laserObj && typeof laserObj["rock"] === "string" && laserObj["rock"].trim().length > 0
        ? laserObj["rock"].trim().toUpperCase()
        : null;
    mining = { matchedRock, approachingRock, activeDrones, laserRock };
    if (clusterId !== null) {
      mining.clusterId = clusterId;
    }
    if (typeof miningObj["cluster_label"] === "string" && miningObj["cluster_label"].trim().length > 0) {
      mining.clusterLabel = miningObj["cluster_label"].trim();
    }
    if (typeof miningObj["zone"] === "string") {
      const z = miningObj["zone"].trim().toLowerCase();
      if (z === "core" || z === "frontier") {
        mining.zone = z;
      }
    }
    if (typeof miningObj["is_prospector"] === "boolean") {
      mining.isProspector = miningObj["is_prospector"];
    }
    if (typeof miningObj["max_drones"] === "number" && Number.isFinite(miningObj["max_drones"]) && miningObj["max_drones"] > 0) {
      mining.maxDrones = Math.trunc(miningObj["max_drones"]);
    }
    if (typeof miningObj["free_drone_slots"] === "number" && Number.isFinite(miningObj["free_drone_slots"]) && miningObj["free_drone_slots"] >= 0) {
      mining.freeDroneSlots = Math.trunc(miningObj["free_drone_slots"]);
    }
    if (typeof miningObj["frontier_bloom_heat"] === "number" && Number.isFinite(miningObj["frontier_bloom_heat"]) && miningObj["frontier_bloom_heat"] >= 0) {
      mining.frontierBloomHeat = Math.trunc(miningObj["frontier_bloom_heat"]);
    }
    if (typeof miningObj["bloom_permille"] === "number" && Number.isFinite(miningObj["bloom_permille"])) {
      mining.bloomPermille = Math.max(0, Math.min(1000, Math.round(miningObj["bloom_permille"])));
    }
    if (typeof miningObj["hold_capacity_t"] === "number" && Number.isFinite(miningObj["hold_capacity_t"]) && miningObj["hold_capacity_t"] > 0) {
      mining.holdCapacityTonnes = Math.trunc(miningObj["hold_capacity_t"]);
    }
    if (laserObj) {
      if (typeof laserObj["family"] === "string" && laserObj["family"].trim().length > 0) {
        mining.laserFamily = laserObj["family"].trim();
      }
      if (typeof laserObj["yield_t"] === "number" && Number.isFinite(laserObj["yield_t"]) && laserObj["yield_t"] > 0) {
        mining.laserYieldTonnes = Math.trunc(laserObj["yield_t"]);
      }
      if (typeof laserObj["started_ic"] === "number" && Number.isFinite(laserObj["started_ic"]) && laserObj["started_ic"] > 0) {
        mining.laserStartedIc = Math.trunc(laserObj["started_ic"]);
      }
      if (typeof laserObj["due_ic"] === "number" && Number.isFinite(laserObj["due_ic"]) && laserObj["due_ic"] > 0) {
        mining.laserDueIc = Math.trunc(laserObj["due_ic"]);
      }
    }
    if (Array.isArray(miningObj["drones"]) && miningObj["drones"].length > 0) {
      const wing: SpaceMiningDroneWingSlot[] = [];
      for (let di = 0; di < miningObj["drones"].length; di++) {
        const dn = asObj(miningObj["drones"][di]);
        if (!dn) continue;
        const slot =
          typeof dn["slot"] === "number" && Number.isFinite(dn["slot"]) && dn["slot"] > 0
            ? Math.trunc(dn["slot"])
            : di + 1;
        const rock = typeof dn["rock"] === "string" ? dn["rock"].trim().toUpperCase() : "";
        const family = typeof dn["family"] === "string" ? dn["family"].trim() : "";
        if (rock) wing.push({ slot, rock, family });
      }
      if (wing.length > 0) {
        mining.drones = wing;
      }
    }
  }

  const cockpitContacts: SpaceCockpitContactRow[] = [];
  if (Array.isArray(root["contacts"])) {
    for (const item of root["contacts"]) {
      const c = asObj(item);
      if (!c) continue;
      const id = typeof c["id"] === "string" ? c["id"].trim() : "";
      if (!id) continue;
      const rawKind = typeof c["kind"] === "string" ? c["kind"].trim().toLowerCase() : "ship";
      const isDerelictContact =
        rawKind === "derelict" || c["derelict"] === true || c["disabled"] === true;
      const isTorpedoContact =
        c["torpedo"] === true || rawKind === "torpedo" || rawKind === "missile";
      const isRockContact =
        c["rock"] === true || rawKind === "rock" || rawKind === "asteroid";
      const kind: "ship" | "derelict" | "torpedo" | "rock" =
        isDerelictContact
          ? "derelict"
          : isTorpedoContact
            ? "torpedo"
            : isRockContact
              ? "rock"
              : "ship";
      const label =
        typeof c["label"] === "string" && c["label"].trim().length > 0 ? c["label"].trim() : id;
      const relation =
        typeof c["relation"] === "string" && c["relation"].trim().length > 0
          ? c["relation"].trim().toLowerCase()
          : "neutral";
      const bearingDeg =
        typeof c["bearing_deg"] === "number" && Number.isFinite(c["bearing_deg"])
          ? ((Math.round(c["bearing_deg"]) % 360) + 360) % 360
          : 0;
      const pitchDeg =
        typeof c["pitch_deg"] === "number" && Number.isFinite(c["pitch_deg"])
          ? Math.max(-90, Math.min(90, Math.round(c["pitch_deg"])))
          : 0;
      const ttiS =
        typeof c["tti_s"] === "number" && Number.isFinite(c["tti_s"]) && c["tti_s"] >= 0
          ? Math.round(c["tti_s"])
          : null;
      cockpitContacts.push({
        id,
        label,
        kind,
        relation,
        locked: c["locked"] === true,
        burning: c["burning"] === true,
        bearingDeg,
        pitchDeg,
        ttiS,
      });
    }
  }

  const canopyBodies: SpaceCanopyBody[] = [];
  if (Array.isArray(root["bodies"])) {
    for (const item of root["bodies"]) {
      const b = asObj(item);
      if (!b) continue;
      const id = typeof b["id"] === "string" ? b["id"].trim() : "";
      const label =
        typeof b["label"] === "string" && b["label"].trim().length > 0
          ? b["label"].trim()
          : typeof b["name"] === "string" && b["name"].trim().length > 0
            ? b["name"].trim()
            : id;
      if (!label) continue;
      const bearingDeg =
        typeof b["bearing_deg"] === "number" && Number.isFinite(b["bearing_deg"])
          ? ((Math.round(b["bearing_deg"]) % 360) + 360) % 360
          : 0;
      const pitchDeg =
        typeof b["pitch_deg"] === "number" && Number.isFinite(b["pitch_deg"])
          ? Math.max(-90, Math.min(90, Math.round(b["pitch_deg"])))
          : 0;
      const distanceKm =
        typeof b["distance_km"] === "number" && Number.isFinite(b["distance_km"])
          ? Math.max(0, Math.round(b["distance_km"]))
          : 0;
      const radiusKm =
        typeof b["radius_km"] === "number" && Number.isFinite(b["radius_km"])
          ? Math.max(0, Math.round(b["radius_km"]))
          : 0;
      canopyBodies.push({
        id: id || label.toLowerCase(),
        label,
        bearingDeg,
        pitchDeg,
        distanceKm,
        radiusKm,
      });
    }
  }

  const fireObj = asObj(root["fire"]);
  if (!fireObj) {
    return {
      mounts: [],
      lockId: null,
      lock: null,
      emcon,
      thrustPermille,
      siteId,
      mining,
      hullPct,
      disabled,
      hullStatus,
      heatPermille,
      deltaVMps,
      pdcMode,
      yawDeg,
      pitchDeg,
      rollDeg,
      speedMps,
      progradeBearingDeg,
      progradePitchDeg,
      callsign,
      cockpitContacts,
      canopyBodies,
      propellantKg,
      crits,
      damagedSubsystems,
      patches,
      bubbleActive,
      picket,
      decoysRemaining,
      activeDecoyMs,
    };
  }

  const mounts: SpaceMountRow[] = [];
  if (Array.isArray(fireObj["mounts"])) {
    for (const item of fireObj["mounts"]) {
      const m = asObj(item);
      if (!m) continue;
      const id = typeof m["id"] === "string" ? m["id"].trim() : "";
      if (!id) continue;
      mounts.push({
        id,
        family: normalizeFamily(m["family"]),
        state: normalizeState(m["state"]),
        readyInMs:
          typeof m["ready_in_ms"] === "number"
            ? Math.max(0, Math.trunc(m["ready_in_ms"]))
            : 0,
        mode: normalizeSpaceLaserMode(m["mode"]),
        rounds: typeof m["rounds"] === "number" ? Math.trunc(m["rounds"]) : null,
        roundsMax:
          typeof m["rounds_max"] === "number" ? Math.trunc(m["rounds_max"]) : null,
        damage: typeof m["damage"] === "number" ? Math.trunc(m["damage"]) : null,
        flightMs:
          typeof m["flight_ms"] === "number" ? Math.trunc(m["flight_ms"]) : null,
      });
    }
  }

  let lockId =
    typeof fireObj["lock_id"] === "string" && fireObj["lock_id"].trim().length > 0
      ? fireObj["lock_id"].trim()
      : null;

  let lock: SpaceHeldLock | null = null;
  const lockObj = asObj(fireObj["lock"]);
  if (lockObj) {
    const id = typeof lockObj["id"] === "string" ? lockObj["id"].trim() : "";
    if (id) {
      lockId = id;
      const label =
        typeof lockObj["label"] === "string" && lockObj["label"].trim().length > 0
          ? lockObj["label"].trim()
          : id;
      const rangeM =
        typeof lockObj["range_m"] === "number"
          ? Math.max(0, Math.trunc(lockObj["range_m"]))
          : 0;
      const facet =
        typeof lockObj["facet"] === "string" && lockObj["facet"].trim().length > 0
          ? lockObj["facet"].trim().toLowerCase()
          : "front";
      lock = { id, label, rangeM, facet };
    }
  }

  return {
    mounts,
    lockId,
    lock,
    emcon,
    thrustPermille,
    siteId,
    mining,
    hullPct,
    disabled,
    hullStatus,
    heatPermille,
    deltaVMps,
    pdcMode,
    yawDeg,
    pitchDeg,
    rollDeg,
    speedMps,
    progradeBearingDeg,
    progradePitchDeg,
    callsign,
    cockpitContacts,
    canopyBodies,
    propellantKg,
    crits,
    damagedSubsystems,
    patches,
    bubbleActive,
    picket,
    decoysRemaining,
    activeDecoyMs,
  };
}

export function computeProgradeAngleDeg(
  yawDeg: number,
  pitchDeg: number,
  progradeBearingDeg: number,
  progradePitchDeg: number,
): number {
  const deg2rad = Math.PI / 180;
  const p1 = pitchDeg * deg2rad;
  const p2 = progradePitchDeg * deg2rad;
  const db = (yawDeg - progradeBearingDeg) * deg2rad;
  const cosTheta = Math.max(
    -1,
    Math.min(1, Math.sin(p1) * Math.sin(p2) + Math.cos(p1) * Math.cos(p2) * Math.cos(db)),
  );
  return Math.round((Math.acos(cosTheta) * 180) / Math.PI);
}

/**
 * Classifies how the ship's nose (`yaw_deg`, `pitch_deg`) aligns with its orbital velocity
 * vector (`prograde_bearing_deg`, `prograde_pitch_deg`) while moving (`speed_mps > 0`).
 */
export function classifyProgradeAlignment(
  snap: SpaceFireSnapshot,
): SpaceProgradeAlignment | null {
  if (
    snap.yawDeg === null ||
    snap.pitchDeg === null ||
    snap.progradeBearingDeg === null ||
    snap.progradePitchDeg === null ||
    snap.speedMps === null ||
    snap.speedMps <= 0
  ) {
    return null;
  }
  const angleDeg = computeProgradeAngleDeg(
    snap.yawDeg,
    snap.pitchDeg,
    snap.progradeBearingDeg,
    snap.progradePitchDeg,
  );
  if (angleDeg <= 15) {
    return { kind: "prograde", angleDeg, label: "Prograde" };
  }
  if (angleDeg >= 165) {
    return { kind: "retrograde", angleDeg, label: "Retrograde" };
  }
  return { kind: "off_axis", angleDeg, label: `Off-Axis ${angleDeg}°` };
}

export function formatSpaceAttitudeBadge(snap: SpaceFireSnapshot): string | null {
  if (
    snap.yawDeg === null &&
    snap.pitchDeg === null &&
    snap.rollDeg === null &&
    snap.speedMps === null
  ) {
    return null;
  }
  const parts: string[] = [];
  if (snap.yawDeg !== null) parts.push(`Hdg ${String(snap.yawDeg).padStart(3, "0")}°`);
  if (snap.pitchDeg !== null) {
    parts.push(`Pit ${snap.pitchDeg >= 0 ? `+${snap.pitchDeg}` : snap.pitchDeg}°`);
  }
  if (snap.rollDeg !== null) parts.push(`Rol ${snap.rollDeg}°`);
  if (snap.speedMps !== null) parts.push(`${snap.speedMps} m/s`);
  return parts.join(" · ");
}

export function evaluateSpaceShipVitals(snap: SpaceFireSnapshot): SpaceShipVitals | null {
  if (
    snap.hullPct === null &&
    snap.heatPermille === null &&
    snap.deltaVMps === null &&
    snap.pdcMode === null
  ) {
    return null;
  }
  const hullTone: SpaceShipVitals["hullTone"] =
    snap.hullPct === null || snap.hullPct >= 60
      ? "nominal"
      : snap.hullPct >= 30
        ? "warn"
        : "critical";
  const heatPct =
    snap.heatPermille !== null ? Math.max(0, Math.min(100, Math.round(snap.heatPermille / 10))) : null;
  const heatTone: SpaceShipVitals["heatTone"] =
    heatPct === null || heatPct < 65 ? "nominal" : heatPct < 85 ? "warm" : "critical";
  return {
    hullPct: snap.hullPct,
    hullTone,
    heatPct,
    heatTone,
    deltaVMps: snap.deltaVMps,
    lowDeltaV: snap.deltaVMps !== null && snap.deltaVMps < 100,
    pdcMode: snap.pdcMode,
  };
}

export function formatMountMeta(m: SpaceMountRow): string {
  const familyWord =
    m.family === "tubes"
      ? "Tubes"
      : m.family === "spinal"
        ? "Spinal"
        : m.family === "point_defence"
          ? "Point Defense"
          : "Laser";

  if (m.mode === "offense") return `${familyWord} · Offense`;
  if (m.mode === "defense") return `${familyWord} · Defense`;
  if (m.rounds !== null && m.roundsMax !== null && m.roundsMax > 0) {
    const lowMag = m.rounds > 0 && m.rounds <= Math.max(1, Math.floor(m.roundsMax / 4));
    return `${familyWord} · ${m.rounds}/${m.roundsMax}${lowMag ? "!" : ""}`;
  }
  if (m.rounds !== null) {
    return `${familyWord} · ${m.rounds} left`;
  }
  return familyWord;
}

export function formatMountStateLabel(m: SpaceMountRow): string {
  if (m.state === "down") return "Down";
  if (m.state === "empty" || (m.rounds !== null && m.rounds <= 0)) return "Empty";
  switch (m.state) {
    case "cycling":
      return `Cycling ${(m.readyInMs / 1000).toFixed(1)}s`;
    case "too_hot":
      return "Too Hot";
    case "past_reach":
      return "Past Reach";
    case "ready":
      return m.mode === "defense" ? "Defense Screen" : "Ready";
  }
}

export function formatMountAtLockEffect(m: SpaceMountRow): string | null {
  const parts: string[] = [];
  if (m.damage !== null && m.damage >= 0) {
    parts.push(`${m.damage} dmg`);
  }
  if (m.flightMs !== null && m.flightMs >= 0) {
    parts.push(`${(m.flightMs / 1000).toFixed(1)}s flight`);
  }
  return parts.length > 0 ? parts.join(" · ") : null;
}

/**
 * Picks the highest-priority ready offensive weapon mount against a held space lock:
 * prefers highest known damage at lock range, tie-breaking by shortest projectile flight time
 * (instantaneous beams first) and then weapon family (`laser` > `spinal` > `tubes`).
 */
export function pickBestReadySpaceMountId(
  mounts: readonly SpaceMountRow[],
  hasLock: boolean,
): string | null {
  if (!hasLock || mounts.length === 0) return null;
  let best: SpaceMountRow | null = null;
  let bestScore = -1;

  const familyRank = (fam: SpaceMountFamily): number =>
    fam === "laser" ? 3 : fam === "spinal" ? 2 : fam === "tubes" ? 1 : 0;

  for (const m of mounts) {
    if (m.state !== "ready") continue;
    if (m.family === "point_defence" || m.mode === "defense") continue;
    if (m.rounds !== null && m.rounds <= 0) continue;
    const dmg = m.damage !== null && m.damage > 0 ? m.damage : 0;
    const speedBonus =
      m.flightMs === null || m.flightMs <= 0
        ? 500
        : Math.max(0, 400 - Math.min(400, Math.round(m.flightMs / 50)));
    const score = dmg * 10000 + speedBonus * 10 + familyRank(m.family);
    if (best === null || score > bestScore) {
      best = m;
      bestScore = score;
    }
  }
  return best?.id ?? null;
}

export function formatHeldLockSummary(
  snap: SpaceFireSnapshot,
  lockedContactRole: "derelict" | "friendly" | "neutral" | null = null,
): string {
  if (snap.lock) {
    const dist =
      snap.lock.rangeM >= 1000
        ? `${(snap.lock.rangeM / 1000).toFixed(1)} km`
        : `${snap.lock.rangeM} m`;
    if (lockedContactRole === "derelict") {
      return `Lock: ${snap.lock.label} (${snap.lock.id}) · ${dist} · Salvage Hulk`;
    }
    if (lockedContactRole === "friendly") {
      return `Lock: ${snap.lock.label} (${snap.lock.id}) · ${dist} · Friendly`;
    }
    if (lockedContactRole === "neutral") {
      return `Lock: ${snap.lock.label} (${snap.lock.id}) · ${dist} · Neutral`;
    }
    const band =
      snap.lock.facet.charAt(0).toUpperCase() + snap.lock.facet.slice(1);
    return `Lock: ${snap.lock.label} (${snap.lock.id}) · ${dist} · Strike Band: ${band}`;
  }
  if (snap.lockId) {
    return `Lock Designated: ${snap.lockId}`;
  }
  return "No Lock Held";
}

export interface OrbitalCycleTarget {
  id: string;
  isRock: boolean;
  label: string;
}

/**
 * Wave 209: Extract targetable orbital ships and mineable rocks from a `space.holotank`
 * keyframe in deterministic cycle order (rocks first, then external ship contacts,
 * excluding own hull `you: true` and torpedoes).
 */
export function extractOrbitalTargets(holotankData: unknown): OrbitalCycleTarget[] {
  const root = asObj(holotankData);
  if (!root || root["refused"] === true || root["closed"] === true) {
    return [];
  }
  const results: OrbitalCycleTarget[] = [];
  const seen = new Set<string>();

  const pushUnique = (rawId: string, isRock: boolean, rawLabel: string): void => {
    const trimmed = rawId.trim();
    if (!trimmed) return;
    const id = isRock ? trimmed.toUpperCase() : trimmed;
    const key = id.toLowerCase();
    if (seen.has(key)) return;
    seen.add(key);
    results.push({
      id,
      isRock,
      label: rawLabel.trim() || id,
    });
  };

  const clusterObj = asObj(root["cluster"]);
  const rocksArr = Array.isArray(root["rocks"])
    ? root["rocks"]
    : clusterObj && Array.isArray(clusterObj["rocks"])
      ? clusterObj["rocks"]
      : [];
  for (const item of rocksArr) {
    const rk = asObj(item);
    if (!rk) continue;
    const rawId =
      typeof rk["id"] === "string"
        ? rk["id"]
        : typeof rk["letter"] === "string"
          ? rk["letter"]
          : "";
    const label =
      typeof rk["label"] === "string"
        ? rk["label"]
        : typeof rk["spectral"] === "string"
          ? `Rock ${rawId.toUpperCase()} [${rk["spectral"]}]`
          : `Rock ${rawId.toUpperCase()}`;
    pushUnique(rawId, true, label);
  }

  const contactsArr = Array.isArray(root["contacts"])
    ? root["contacts"]
    : Array.isArray(root["blips"])
      ? root["blips"]
      : [];
  for (const item of contactsArr) {
    const c = asObj(item);
    if (!c || c["you"] === true || c["torpedo"] === true) continue;
    const kind = typeof c["kind"] === "string" ? c["kind"].trim().toLowerCase() : "";
    if (kind === "torpedo" || kind === "missile") continue;
    const rawId =
      typeof c["designator"] === "string" && c["designator"].trim().length > 0
        ? c["designator"]
        : typeof c["id"] === "string"
          ? c["id"]
          : "";
    if (!rawId.trim()) continue;
    const isRock = kind === "rock" || kind === "asteroid";
    const label =
      typeof c["name"] === "string" && c["name"].trim().length > 0
        ? c["name"]
        : typeof c["label"] === "string" && c["label"].trim().length > 0
          ? c["label"]
          : rawId;
    pushUnique(rawId, isRock, label);
  }

  return results;
}

/**
 * Wave 209: Cycle forward (`+1`) or backward (`-1`) through orbital holotank targets,
 * wrapping cleanly at both ends.
 */
export function pickNextOrbitalTarget(
  holotankData: unknown,
  currentLockedId: string | null,
  direction: 1 | -1 = 1,
  excludeRocks = false,
  excludeShips = false,
): { target: OrbitalCycleTarget; index: number; total: number } | null {
  const targets = extractOrbitalTargets(holotankData).filter((t) => !(t.isRock ? excludeRocks : excludeShips));
  const total = targets.length;
  if (total === 0) return null;
  const step = direction < 0 ? -1 : 1;
  const needle = currentLockedId ? currentLockedId.trim().toLowerCase() : "";
  const curIdx = needle
    ? targets.findIndex((t) => t.id.toLowerCase() === needle)
    : -1;
  const nextIdx =
    curIdx < 0
      ? step < 0
        ? total - 1
        : 0
      : (curIdx + step + total) % total;
  const picked = targets[nextIdx];
  if (!picked) return null;
  return {
    target: picked,
    index: nextIdx + 1,
    total,
  };
}

/** Server command for locking a ship or approaching an orbital asteroid rock. */
export function orbitalTargetCommand(target: OrbitalCycleTarget): string {
  return target.isRock ? `+helm/approach ${target.id}` : `+tac/lock ${target.id}`;
}

export interface OrbitalMiningCollarState {
  rockId: string;
  rockLabel: string;
  spectral: string | null;
  rangeM: number | null;
  relSpeedMps: number | null;
  approachEtaSeconds: number | null;
  matched: boolean;
  laserActive: boolean;
  anyLaserActive: boolean;
  activeLaserRock: string | null;
  activeDrones: number;
  inEnvelope: boolean;
  progressPct: number;
  statusLabel: string;
  primaryActionLabel: string;
  primaryActionCmd: string;
  pinged?: boolean | null;
  tenureKind?: OrbitalRockTenureKind | null;
  tenureHolder?: string | null;
  tenureExpiresIc?: number | null;
  contestable?: boolean | null;
  reservesTonnes?: Record<string, number> | null;
}

/** The server's velocity-match range, meters (`MAX_MINING_MATCH_RANGE_M` in `mining.rs`). */
const MINING_MATCH_RANGE_M = 2_000;

/**
 * Wave D (P4): Computes live Orbital Asteroid Mining Collar Reticle telemetry
 * (`<= 2,000 m` & `< 5 m/s` envelope) from `space.cockpit` mining state and optional
 * `space.holotank` rock range/speed coordinates.
 *
 * The server stops naming the approached rock in the step that ends the approach, so with no rock
 * named the nearest one in match range stands in for it (B-005).
 */
export function computeOrbitalMiningCollarState(
  spaceFire: SpaceFireSnapshot,
  holotankData?: unknown,
): OrbitalMiningCollarState | null {
  const mining = spaceFire.mining;
  if (!mining) return null;
  const activeRock =
    mining.matchedRock ??
    mining.laserRock ??
    mining.approachingRock ??
    extractOrbitalClusterRocks(spaceFire, holotankData).find(
      (r) => r.rangeM !== null && r.rangeM <= MINING_MATCH_RANGE_M,
    )?.rockId;
  if (!activeRock) return null;

  const rockId = activeRock.trim().toUpperCase();
  let rockLabel = `Rock ${rockId}`;
  let spectral: string | null = null;
  let rangeM: number | null = null;
  let relSpeedMps: number | null = null;
  let pinged: boolean | null = null;
  let tenureKind: OrbitalRockTenureKind | null = null;
  let tenureHolder: string | null = null;
  let tenureExpiresIc: number | null = null;
  let contestable: boolean | null = null;
  let reservesTonnes: Record<string, number> | null = null;

  const root = asObj(holotankData);
  const clusterObj = asObj(root?.["cluster"]);
  const rocksArr = Array.isArray(root?.["rocks"])
    ? root["rocks"]
    : clusterObj && Array.isArray(clusterObj["rocks"])
      ? clusterObj["rocks"]
      : [];
  const contactsArr = Array.isArray(root?.["contacts"])
    ? root["contacts"]
    : Array.isArray(root?.["blips"])
      ? root["blips"]
      : [];
  // Review B-21: Real server sends rocks in `contacts[]` with `x_km`/`y_km`/`z_km` relative
  // to bubble origin; subtract own `you: true` coordinates & velocity for exact collar range/speed.
  let obsX = 0;
  let obsY = 0;
  let obsZ = 0;
  let obsVx = 0;
  let obsVy = 0;
  let obsVz = 0;
  for (const item of contactsArr) {
    const rec = asObj(item);
    if (rec?.["you"] === true) {
      obsX = typeof rec["x_km"] === "number" && Number.isFinite(rec["x_km"]) ? rec["x_km"] : 0;
      obsY = typeof rec["y_km"] === "number" && Number.isFinite(rec["y_km"]) ? rec["y_km"] : 0;
      obsZ = typeof rec["z_km"] === "number" && Number.isFinite(rec["z_km"]) ? rec["z_km"] : 0;
      obsVx = typeof rec["vx_kms"] === "number" && Number.isFinite(rec["vx_kms"]) ? rec["vx_kms"] : 0;
      obsVy = typeof rec["vy_kms"] === "number" && Number.isFinite(rec["vy_kms"]) ? rec["vy_kms"] : 0;
      obsVz = typeof rec["vz_kms"] === "number" && Number.isFinite(rec["vz_kms"]) ? rec["vz_kms"] : 0;
      break;
    }
  }
  const candidates = [...contactsArr, ...rocksArr];
  for (const item of candidates) {
    const rk = asObj(item);
    if (!rk) continue;
    if (rk["you"] === true) continue;
    const rawId =
      typeof rk["id"] === "string"
        ? rk["id"]
        : typeof rk["letter"] === "string"
          ? rk["letter"]
          : typeof rk["designator"] === "string"
            ? rk["designator"]
            : "";
    if (rawId.trim().toUpperCase() !== rockId) continue;
    if (typeof rk["spectral"] === "string" && rk["spectral"].trim().length > 0) {
      spectral = rk["spectral"].trim().toUpperCase();
    }
    if (typeof rk["label"] === "string" && rk["label"].trim().length > 0) {
      rockLabel = rk["label"].trim();
      if (!spectral) {
        const up = rockLabel.toUpperCase();
        if (up.includes("M-TYPE")) spectral = "M-TYPE";
        else if (up.includes("C-TYPE")) spectral = "C-TYPE";
        else if (up.includes("S-TYPE")) spectral = "S-TYPE";
      }
    } else if (spectral) {
      rockLabel = `Rock ${rockId} [${spectral}]`;
    }
    if (typeof rk["range_m"] === "number" && Number.isFinite(rk["range_m"])) {
      rangeM = Math.max(0, Math.round(rk["range_m"]));
    } else if (typeof rk["range_km"] === "number" && Number.isFinite(rk["range_km"])) {
      rangeM = Math.max(0, Math.round(rk["range_km"] * 1000));
    } else if (
      typeof rk["x_km"] === "number" &&
      typeof rk["y_km"] === "number" &&
      Number.isFinite(rk["x_km"]) &&
      Number.isFinite(rk["y_km"])
    ) {
      const zKm = typeof rk["z_km"] === "number" && Number.isFinite(rk["z_km"]) ? rk["z_km"] : obsZ;
      rangeM = Math.max(
        0,
        Math.round(Math.hypot(rk["x_km"] - obsX, rk["y_km"] - obsY, zKm - obsZ) * 1000),
      );
    }
    if (typeof rk["rel_speed_mps"] === "number" && Number.isFinite(rk["rel_speed_mps"])) {
      relSpeedMps = Math.max(0, Number(rk["rel_speed_mps"].toFixed(1)));
    } else if (
      typeof rk["vx_kms"] === "number" ||
      typeof rk["vy_kms"] === "number" ||
      typeof rk["vz_kms"] === "number"
    ) {
      const rvx = (typeof rk["vx_kms"] === "number" && Number.isFinite(rk["vx_kms"]) ? rk["vx_kms"] : 0) - obsVx;
      const rvy = (typeof rk["vy_kms"] === "number" && Number.isFinite(rk["vy_kms"]) ? rk["vy_kms"] : 0) - obsVy;
      const rvz = (typeof rk["vz_kms"] === "number" && Number.isFinite(rk["vz_kms"]) ? rk["vz_kms"] : 0) - obsVz;
      relSpeedMps = Math.max(0, Number((Math.hypot(rvx, rvy, rvz) * 1000).toFixed(1)));
    }
    if (typeof rk["pinged"] === "boolean") {
      pinged = rk["pinged"];
    }
    if (typeof rk["tenure_kind"] === "string") {
      const tk = rk["tenure_kind"].trim().toLowerCase();
      if (tk === "commons" || tk === "open" || tk === "yours" || tk === "held") {
        tenureKind = tk;
      }
    }
    if (typeof rk["tenure_holder"] === "string" && rk["tenure_holder"].trim().length > 0) {
      tenureHolder = rk["tenure_holder"].trim();
    }
    if (typeof rk["tenure_expires_ic"] === "number" && Number.isFinite(rk["tenure_expires_ic"]) && rk["tenure_expires_ic"] > 0) {
      tenureExpiresIc = Math.trunc(rk["tenure_expires_ic"]);
    }
    if (typeof rk["contestable"] === "boolean") {
      contestable = rk["contestable"];
    }
    const rawRes = asObj(rk["reserves_t"]);
    if (rawRes) {
      const parsedRes: Record<string, number> = {};
      for (const [k, v] of Object.entries(rawRes)) {
        if (typeof v === "number" && Number.isFinite(v) && v >= 0) {
          parsedRes[k] = Math.trunc(v);
        }
      }
      if (Object.keys(parsedRes).length > 0) {
        reservesTonnes = parsedRes;
      }
    }
    break;
  }

  const matched =
    Boolean(mining?.matchedRock) &&
    mining!.matchedRock!.trim().toUpperCase() === rockId;
  const activeLaserRock =
    mining?.laserRock && mining.laserRock.trim().length > 0
      ? mining.laserRock.trim().toUpperCase()
      : null;
  const anyLaserActive = activeLaserRock !== null;
  const laserActive = anyLaserActive && activeLaserRock === rockId;
  const activeDrones = mining?.activeDrones ?? 0;

  const inRange = matched || (rangeM !== null && rangeM <= MINING_MATCH_RANGE_M);
  const speedOk = matched || relSpeedMps === null || relSpeedMps < 5;
  const inEnvelope = inRange && speedOk;
  // Review B-141: Show ETA to 2,000 m collar outside envelope, or to 600 m standoff while actively approaching inside 2,000 m.
  const approachEtaSeconds =
    !matched && rangeM !== null && relSpeedMps !== null && relSpeedMps >= 1
      ? rangeM > 2000
        ? Math.max(1, Math.round((rangeM - 2000) / relSpeedMps))
        : Boolean(mining?.approachingRock) && rangeM > 600
          ? Math.max(1, Math.round((rangeM - 600) / relSpeedMps))
          : null
      : null;

  const progressPct = matched
    ? 100
    : rangeM !== null
      ? Math.max(8, Math.min(100, Math.round((1 - Math.max(0, rangeM - 2000) / 18000) * 100)))
      : 55;

  let statusLabel: string;
  let primaryActionLabel: string;
  let primaryActionCmd: string;
  if (laserActive && matched) {
    statusLabel = activeDrones > 0 ? `Extracting · ${activeDrones} Drones Active` : "Extracting Ore";
    primaryActionLabel = "Deploy Drones";
    primaryActionCmd = `+mine/drones ${rockId} 1`;
  } else if (matched) {
    statusLabel = "Velocity Matched · Ready to Extract";
    primaryActionLabel = "Extract Ore";
    primaryActionCmd = `+mine/laser ${rockId}`;
  } else if (inEnvelope) {
    statusLabel = "In Collar (≤2,000 m) · Match Velocity";
    primaryActionLabel = "Match Velocity";
    primaryActionCmd = `+helm/match ${rockId}`;
  } else {
    statusLabel = "Closing to 2,000 m Collar";
    primaryActionLabel = "Match Velocity";
    primaryActionCmd = `+helm/match ${rockId}`;
  }

  return {
    rockId,
    rockLabel,
    spectral,
    rangeM,
    relSpeedMps,
    approachEtaSeconds,
    matched,
    laserActive,
    anyLaserActive,
    activeLaserRock,
    activeDrones,
    inEnvelope,
    progressPct,
    statusLabel,
    primaryActionLabel,
    primaryActionCmd,
    ...(pinged !== null ? { pinged } : {}),
    ...(tenureKind !== null ? { tenureKind } : {}),
    ...(tenureHolder !== null ? { tenureHolder } : {}),
    ...(tenureExpiresIc !== null ? { tenureExpiresIc } : {}),
    ...(contestable !== null ? { contestable } : {}),
    ...(reservesTonnes !== null ? { reservesTonnes } : {}),
  };
}

export interface OrbitalContactDetail {
  id: string;
  label: string;
  isRock: boolean;
  isHostile: boolean;
  isFriendly: boolean;
  isDerelict?: boolean;
  rangeKm: number | null;
  closingMps?: number | null;
  accelMps2?: number | null;
  bearingDeg?: number | null;
  pitchDeg?: number | null;
  deltaZKm?: number | null;
}

export interface OrbitalInboundTorpedoDetail {
  id: string;
  rangeKm: number | null;
  ttiS: number | null;
  inPdc: boolean;
}

export interface OrbitalHolotankTacticalSummary {
  contacts: OrbitalContactDetail[];
  liveTorpedoCount: number;
  minTorpedoTtiS: number | null;
  inPdcEnvelopeCount?: number;
  minIncomingTorpedoKm?: number | null;
  inboundTorpedoes?: OrbitalInboundTorpedoDetail[];
  outboundTorpedoCount?: number;
  minOutboundTorpedoTtiS?: number | null;
  outboundTorpedoes?: OrbitalInboundTorpedoDetail[];
  pdcRangeKm: number | null;
  bubbleTitle?: string | null;
  derelictCount: number;
  hostileCount: number;
}

export const SPACE_STRIKE_BANDS = ["front", "left", "right", "rear", "top"] as const;
export type SpaceStrikeBand = (typeof SPACE_STRIKE_BANDS)[number];

export interface SpaceBandDiagramItem {
  key: SpaceStrikeBand;
  label: string;
  active: boolean;
  exposed: boolean;
}

/**
 * Computes 3D line-of-sight closing speed in m/s (`> 0` closing, `< 0` opening),
 * mirroring `crates/tacsim/src/space/view.rs:closing_cms`.
 */
export function computeClosingSpeedMps(
  dxKm: number,
  dyKm: number,
  dzKm: number,
  dvxKms: number,
  dvyKms: number,
  dvzKms: number,
): number {
  const distKm = Math.hypot(dxKm, dyKm, dzKm);
  if (!Number.isFinite(distKm) || distKm < 1e-6) return 0;
  const alongKms = (dvxKms * dxKm + dvyKms * dyKm + dvzKms * dzKm) / distKm;
  return Math.round(-alongKms * 1000);
}

/** Formats a relative closing speed badge (`+145 m/s` closing or `-60 m/s` opening). */
export function formatClosingSpeedBadge(closingMps: number | null | undefined): string | null {
  if (typeof closingMps !== "number" || !Number.isFinite(closingMps) || closingMps === 0) {
    return null;
  }
  return closingMps > 0 ? `+${closingMps} m/s` : `${closingMps} m/s`;
}

/**
 * Formats an active drive-burn badge (`Burn 1.2G`) from a contact's thrust acceleration
 * magnitude (`ax_mps2`, `ay_mps2`, `az_mps2`), or `null` when drifting (`< 0.5 m/s²`).
 */
export function formatContactBurnBadge(accelMps2: number | null | undefined): string | null {
  if (typeof accelMps2 !== "number" || !Number.isFinite(accelMps2) || accelMps2 < 0.5) {
    return null;
  }
  return `Burn ${(accelMps2 / 9.81).toFixed(1)}G`;
}

/**
 * Computes observer-to-target spherical bearing (`0..359°`) and pitch (`-90..+90°`)
 * matching `crates/tacsim/src/space/bubble.rs:vector_to_bearing_pitch`.
 */
export function computeBearingPitchDeg(
  dxKm: number,
  dyKm: number,
  dzKm: number,
): { bearingDeg: number; pitchDeg: number } | null {
  const horiz = Math.hypot(dxKm, dyKm);
  if (!Number.isFinite(horiz) || !Number.isFinite(dzKm) || (horiz < 1e-6 && Math.abs(dzKm) < 1e-6)) {
    return null;
  }
  const bearingDeg = ((Math.round((Math.atan2(dyKm, dxKm) * 180) / Math.PI) % 360) + 360) % 360;
  const pitchDeg = Math.max(
    -90,
    Math.min(90, Math.round((Math.atan2(dzKm, Math.max(1e-6, horiz)) * 180) / Math.PI)),
  );
  return { bearingDeg, pitchDeg };
}

export interface SpinalTargetAlignment {
  aligned: boolean;
  near: boolean;
  angleDeg: number;
  label: string;
}

/**
 * Measures 3D angular offset between ship nose (`yawDeg`, `pitchDeg`) and locked target
 * bearing/pitch for spinal railgun bore-sight alignment (`<= 5°` aligned).
 */
export function classifySpinalAlignment(
  snap: SpaceFireSnapshot,
  targetBearingDeg: number | null | undefined,
  targetPitchDeg: number | null | undefined,
): SpinalTargetAlignment | null {
  if (
    snap.yawDeg === null ||
    snap.pitchDeg === null ||
    typeof targetBearingDeg !== "number" ||
    typeof targetPitchDeg !== "number" ||
    !Number.isFinite(targetBearingDeg) ||
    !Number.isFinite(targetPitchDeg)
  ) {
    return null;
  }
  const angleDeg = computeProgradeAngleDeg(
    snap.yawDeg,
    snap.pitchDeg,
    targetBearingDeg,
    targetPitchDeg,
  );
  if (angleDeg <= 5) {
    return { aligned: true, near: false, angleDeg, label: "Spinal Aligned" };
  }
  if (angleDeg <= 20) {
    return { aligned: false, near: true, angleDeg, label: `Slew ${angleDeg}°` };
  }
  return { aligned: false, near: false, angleDeg, label: `Off-Target ${angleDeg}°` };
}

/**
 * Formats estimated time to range closure (`T-45s` or `T-1m 20s`) when actively closing
 * (`closingMps >= 10` and `eta <= 999s`), or `null` otherwise.
 */
export function formatClosureEtaBadge(
  rangeMeters: number | null | undefined,
  closingMps: number | null | undefined,
): string | null {
  if (
    typeof rangeMeters !== "number" ||
    typeof closingMps !== "number" ||
    !Number.isFinite(rangeMeters) ||
    !Number.isFinite(closingMps) ||
    rangeMeters <= 0 ||
    closingMps < 10
  ) {
    return null;
  }
  const secs = Math.round(rangeMeters / closingMps);
  if (secs <= 0 || secs > 999) return null;
  if (secs >= 60) {
    const m = Math.floor(secs / 60);
    const rem = secs % 60;
    return `T-${m}m ${String(rem).padStart(2, "0")}s`;
  }
  return `T-${secs}s`;
}

function readHolotankRelation(rec: Record<string, unknown>): string {
  if (typeof rec["relation"] === "string" && rec["relation"].trim().length > 0) {
    return rec["relation"].trim().toLowerCase();
  }
  if (typeof rec["iff"] === "string" && rec["iff"].trim().length > 0) {
    return rec["iff"].trim().toLowerCase();
  }
  return "";
}

function isFriendlyHolotankRecord(
  rec: Record<string, unknown>,
  rel = readHolotankRelation(rec),
): boolean {
  if (rec["hostile"] === true || rel === "hostile" || rel === "enemy") return false;
  return (
    rec["friendly"] === true ||
    rel === "friend" ||
    rel === "friendly" ||
    rel === "ally" ||
    rel === "own"
  );
}

function isOutboundTorpedoRecord(
  rec: Record<string, unknown>,
  obsXKm: number,
  obsYKm: number,
  obsZKm: number,
): boolean {
  // Review B-12: Trust the server's party-aware `relation` field directly in both feeds
  // so hostile salvos aimed at wingmen are never misclassified as outbound by distance.
  const rel = readHolotankRelation(rec);
  if (rel.length > 0) {
    return isFriendlyHolotankRecord(rec, rel);
  }
  if (rec["hostile"] === true) return false;
  if (rec["friendly"] === true) return true;
  if (
    typeof rec["target_x_km"] === "number" &&
    typeof rec["target_y_km"] === "number" &&
    Number.isFinite(rec["target_x_km"]) &&
    Number.isFinite(rec["target_y_km"])
  ) {
    const tz =
      typeof rec["target_z_km"] === "number" && Number.isFinite(rec["target_z_km"])
        ? rec["target_z_km"]
        : obsZKm;
    return Math.hypot(rec["target_x_km"] - obsXKm, rec["target_y_km"] - obsYKm, tz - obsZKm) > 1.0;
  }
  return false;
}

/**
 * Extracts clickable orbital ship & rock contacts together with live torpedo count
 * from a `space.holotank` keyframe for the Space Combat Fire Control deck.
 */
export function extractOrbitalHolotankSummary(holotankData: unknown): OrbitalHolotankTacticalSummary {
  const root = asObj(holotankData);
  if (!root || root["refused"] === true || root["closed"] === true) {
    return {
      contacts: [],
      liveTorpedoCount: 0,
      minTorpedoTtiS: null,
      inPdcEnvelopeCount: 0,
      minIncomingTorpedoKm: null,
      inboundTorpedoes: [],
      outboundTorpedoCount: 0,
      minOutboundTorpedoTtiS: null,
      outboundTorpedoes: [],
      pdcRangeKm: null,
      bubbleTitle: null,
      derelictCount: 0,
      hostileCount: 0,
    };
  }

  const contacts: OrbitalContactDetail[] = [];
  const seen = new Set<string>();
  let listInboundCount = 0;
  let contactInboundCount = 0;
  let minTorpedoTtiS: number | null = null;
  let inPdcEnvelopeCount = 0;
  let minIncomingTorpedoKm: number | null = null;
  const inboundTorpedoes: OrbitalInboundTorpedoDetail[] = [];
  let listOutboundCount = 0;
  let contactOutboundCount = 0;
  let minOutboundTorpedoTtiS: number | null = null;
  const outboundTorpedoes: OrbitalInboundTorpedoDetail[] = [];
  let derelictCount = 0;
  let hostileCount = 0;

  const pdcRangeKm =
    typeof root["pdc_range_km"] === "number" &&
    Number.isFinite(root["pdc_range_km"]) &&
    root["pdc_range_km"] > 0
      ? Number(root["pdc_range_km"].toFixed(1))
      : null;
  const bubbleTitle =
    typeof root["title"] === "string" && root["title"].trim().length > 0
      ? root["title"].trim()
      : null;

  const recordIncomingTti = (raw: unknown): void => {
    if (typeof raw === "number" && Number.isFinite(raw) && raw >= 0) {
      const secs = Math.round(raw);
      if (minTorpedoTtiS === null || secs < minTorpedoTtiS) {
        minTorpedoTtiS = secs;
      }
    }
  };
  const recordOutboundTti = (raw: unknown): void => {
    if (typeof raw === "number" && Number.isFinite(raw) && raw >= 0) {
      const secs = Math.round(raw);
      if (minOutboundTorpedoTtiS === null || secs < minOutboundTorpedoTtiS) {
        minOutboundTorpedoTtiS = secs;
      }
    }
  };

  const contactsArr = Array.isArray(root["contacts"])
    ? root["contacts"]
    : Array.isArray(root["blips"])
      ? root["blips"]
      : [];

  let obsXKm = 0;
  let obsYKm = 0;
  let obsZKm = 0;
  let obsVxKms = 0;
  let obsVyKms = 0;
  let obsVzKms = 0;
  for (const item of contactsArr) {
    const c = asObj(item);
    if (!c || c["you"] !== true) continue;
    if (typeof c["x_km"] === "number" && Number.isFinite(c["x_km"])) obsXKm = c["x_km"];
    if (typeof c["y_km"] === "number" && Number.isFinite(c["y_km"])) obsYKm = c["y_km"];
    if (typeof c["z_km"] === "number" && Number.isFinite(c["z_km"])) obsZKm = c["z_km"];
    if (typeof c["vx_kms"] === "number" && Number.isFinite(c["vx_kms"])) obsVxKms = c["vx_kms"];
    if (typeof c["vy_kms"] === "number" && Number.isFinite(c["vy_kms"])) obsVyKms = c["vy_kms"];
    if (typeof c["vz_kms"] === "number" && Number.isFinite(c["vz_kms"])) obsVzKms = c["vz_kms"];
    break;
  }

  const seenTorpedoIds = new Set<string>();
  const recordTorpedo = (tp: Record<string, unknown>, fallbackIdx: number, fromContacts: boolean): void => {
    const rawId =
      typeof tp["id"] === "string" || typeof tp["id"] === "number"
        ? String(tp["id"]).trim()
        : typeof tp["designator"] === "string"
          ? tp["designator"].trim()
          : "";
    if (rawId) {
      const dedupeKey = rawId.toLowerCase();
      if (seenTorpedoIds.has(dedupeKey)) return;
      seenTorpedoIds.add(dedupeKey);
    }
    const hasTarget =
      typeof tp["target_x_km"] === "number" &&
      typeof tp["target_y_km"] === "number" &&
      Number.isFinite(tp["target_x_km"]) &&
      Number.isFinite(tp["target_y_km"]);
    const targetZ =
      typeof tp["target_z_km"] === "number" && Number.isFinite(tp["target_z_km"])
        ? tp["target_z_km"]
        : obsZKm;
    const isOutbound = isOutboundTorpedoRecord(tp, obsXKm, obsYKm, obsZKm);
    if (isOutbound) {
      if (fromContacts) contactOutboundCount += 1;
      else listOutboundCount += 1;
      recordOutboundTti(tp["tti_s"]);
      const outId = rawId || String((fromContacts ? contactOutboundCount : listOutboundCount) || fallbackIdx);
      const outTti =
        typeof tp["tti_s"] === "number" && Number.isFinite(tp["tti_s"]) && tp["tti_s"] >= 0
          ? Math.round(tp["tti_s"])
          : null;
      let outRangeKm: number | null = null;
      if (
        hasTarget &&
        typeof tp["x_km"] === "number" &&
        typeof tp["y_km"] === "number" &&
        Number.isFinite(tp["x_km"]) &&
        Number.isFinite(tp["y_km"])
      ) {
        const tz =
          typeof tp["z_km"] === "number" && Number.isFinite(tp["z_km"]) ? tp["z_km"] : obsZKm;
        const distToTgt = Math.hypot(
          (tp["target_x_km"] as number) - tp["x_km"],
          (tp["target_y_km"] as number) - tp["y_km"],
          targetZ - tz,
        );
        if (Number.isFinite(distToTgt)) {
          outRangeKm = Number(distToTgt.toFixed(1));
        }
      }
      outboundTorpedoes.push({
        id: outId,
        rangeKm: outRangeKm,
        ttiS: outTti,
        inPdc: false,
      });
    } else {
      if (fromContacts) contactInboundCount += 1;
      else listInboundCount += 1;
      recordIncomingTti(tp["tti_s"]);
      const tpId = rawId || String((fromContacts ? contactInboundCount : listInboundCount) || fallbackIdx);
      const tpTti =
        typeof tp["tti_s"] === "number" && Number.isFinite(tp["tti_s"]) && tp["tti_s"] >= 0
          ? Math.round(tp["tti_s"])
          : null;
      let tpRangeKm: number | null = null;
      let tpInPdc = false;
      if (
        typeof tp["x_km"] === "number" &&
        typeof tp["y_km"] === "number" &&
        Number.isFinite(tp["x_km"]) &&
        Number.isFinite(tp["y_km"])
      ) {
        const tz =
          typeof tp["z_km"] === "number" && Number.isFinite(tp["z_km"]) ? tp["z_km"] : obsZKm;
        const distKm = Math.hypot(tp["x_km"] - obsXKm, tp["y_km"] - obsYKm, tz - obsZKm);
        if (Number.isFinite(distKm)) {
          const roundedKm = Number(distKm.toFixed(1));
          tpRangeKm = roundedKm;
          if (minIncomingTorpedoKm === null || roundedKm < minIncomingTorpedoKm) {
            minIncomingTorpedoKm = roundedKm;
          }
          if (pdcRangeKm !== null && distKm <= pdcRangeKm) {
            inPdcEnvelopeCount += 1;
            tpInPdc = true;
          }
        }
      }
      inboundTorpedoes.push({
        id: tpId,
        rangeKm: tpRangeKm,
        ttiS: tpTti,
        inPdc: tpInPdc,
      });
    }
  };

  if (Array.isArray(root["torpedoes"])) {
    for (let i = 0; i < root["torpedoes"].length; i += 1) {
      const tp = asObj(root["torpedoes"][i]);
      if (!tp) continue;
      recordTorpedo(tp, i + 1, false);
    }
  }

  const readRangeKm = (obj: Record<string, unknown>): number | null => {
    if (typeof obj["range_km"] === "number" && Number.isFinite(obj["range_km"])) {
      return Math.max(0, Number(obj["range_km"].toFixed(1)));
    }
    if (typeof obj["range_m"] === "number" && Number.isFinite(obj["range_m"])) {
      return Math.max(0, Number((obj["range_m"] / 1000).toFixed(1)));
    }
    if (
      typeof obj["x_km"] === "number" &&
      typeof obj["y_km"] === "number" &&
      Number.isFinite(obj["x_km"]) &&
      Number.isFinite(obj["y_km"])
    ) {
      const z = typeof obj["z_km"] === "number" && Number.isFinite(obj["z_km"]) ? obj["z_km"] : 0;
      return Math.max(
        0,
        Number(Math.hypot(obj["x_km"] - obsXKm, obj["y_km"] - obsYKm, z - obsZKm).toFixed(1)),
      );
    }
    return null;
  };

  const readClosingMps = (obj: Record<string, unknown>): number | null => {
    if (
      typeof obj["x_km"] !== "number" ||
      typeof obj["y_km"] !== "number" ||
      !Number.isFinite(obj["x_km"]) ||
      !Number.isFinite(obj["y_km"])
    ) {
      return null;
    }
    const hasVel =
      (typeof obj["vx_kms"] === "number" && Number.isFinite(obj["vx_kms"])) ||
      (typeof obj["vy_kms"] === "number" && Number.isFinite(obj["vy_kms"])) ||
      (typeof obj["vz_kms"] === "number" && Number.isFinite(obj["vz_kms"]));
    if (!hasVel && obsVxKms === 0 && obsVyKms === 0 && obsVzKms === 0) return null;
    const z = typeof obj["z_km"] === "number" && Number.isFinite(obj["z_km"]) ? obj["z_km"] : 0;
    const vx = typeof obj["vx_kms"] === "number" && Number.isFinite(obj["vx_kms"]) ? obj["vx_kms"] : 0;
    const vy = typeof obj["vy_kms"] === "number" && Number.isFinite(obj["vy_kms"]) ? obj["vy_kms"] : 0;
    const vz = typeof obj["vz_kms"] === "number" && Number.isFinite(obj["vz_kms"]) ? obj["vz_kms"] : 0;
    return computeClosingSpeedMps(
      obj["x_km"] - obsXKm,
      obj["y_km"] - obsYKm,
      z - obsZKm,
      vx - obsVxKms,
      vy - obsVyKms,
      vz - obsVzKms,
    );
  };

  const readAccelMps2 = (obj: Record<string, unknown>): number | null => {
    const ax = typeof obj["ax_mps2"] === "number" && Number.isFinite(obj["ax_mps2"]) ? obj["ax_mps2"] : 0;
    const ay = typeof obj["ay_mps2"] === "number" && Number.isFinite(obj["ay_mps2"]) ? obj["ay_mps2"] : 0;
    const az = typeof obj["az_mps2"] === "number" && Number.isFinite(obj["az_mps2"]) ? obj["az_mps2"] : 0;
    const mag = Math.hypot(ax, ay, az);
    return mag >= 0.05 ? Number(mag.toFixed(2)) : null;
  };

  const readBearingPitch = (
    obj: Record<string, unknown>,
  ): { bearingDeg: number; pitchDeg: number } | null => {
    if (
      typeof obj["x_km"] !== "number" ||
      typeof obj["y_km"] !== "number" ||
      !Number.isFinite(obj["x_km"]) ||
      !Number.isFinite(obj["y_km"])
    ) {
      return null;
    }
    const z = typeof obj["z_km"] === "number" && Number.isFinite(obj["z_km"]) ? obj["z_km"] : 0;
    return computeBearingPitchDeg(obj["x_km"] - obsXKm, obj["y_km"] - obsYKm, z - obsZKm);
  };

  for (let i = 0; i < contactsArr.length; i += 1) {
    const c = asObj(contactsArr[i]);
    if (!c || c["you"] === true) continue;
    const kind = typeof c["kind"] === "string" ? c["kind"].trim().toLowerCase() : "";
    if (c["torpedo"] === true || kind === "torpedo" || kind === "missile") {
      recordTorpedo(c, i + 1, true);
      continue;
    }
    const rawId =
      typeof c["designator"] === "string" && c["designator"].trim().length > 0
        ? c["designator"].trim()
        : typeof c["id"] === "string"
          ? c["id"].trim()
          : "";
    if (!rawId) continue;
    const isRock = kind === "rock" || kind === "asteroid";
    const isDerelict = kind === "derelict" || c["derelict"] === true || c["disabled"] === true;
    if (isDerelict) derelictCount += 1;
    const id = isRock ? rawId.toUpperCase() : rawId;
    const key = id.toLowerCase();
    if (seen.has(key)) continue;
    seen.add(key);

    const relation = readHolotankRelation(c);
    const isHostile = c["hostile"] === true || relation === "hostile" || relation === "enemy";
    const isFriendly = isFriendlyHolotankRecord(c, relation);
    if (isHostile && !isDerelict) hostileCount += 1;

    const label =
      typeof c["name"] === "string" && c["name"].trim().length > 0
        ? c["name"].trim()
        : typeof c["label"] === "string" && c["label"].trim().length > 0
          ? c["label"].trim()
          : id;

    const aim = isRock ? null : readBearingPitch(c);
    const rawZ = typeof c["z_km"] === "number" && Number.isFinite(c["z_km"]) ? c["z_km"] : null;
    const deltaZKm = !isRock && rawZ !== null ? Number((rawZ - obsZKm).toFixed(1)) : null;
    contacts.push({
      id,
      label,
      isRock,
      isHostile,
      isFriendly,
      isDerelict,
      rangeKm: readRangeKm(c),
      closingMps: isRock ? null : readClosingMps(c),
      accelMps2: isRock ? null : readAccelMps2(c),
      bearingDeg: aim ? aim.bearingDeg : null,
      pitchDeg: aim ? aim.pitchDeg : null,
      deltaZKm,
    });
  }

  const clusterObj = asObj(root["cluster"]);
  const rocksArr = Array.isArray(root["rocks"])
    ? root["rocks"]
    : clusterObj && Array.isArray(clusterObj["rocks"])
      ? clusterObj["rocks"]
      : [];
  for (const item of rocksArr) {
    const rk = asObj(item);
    if (!rk) continue;
    const rawId =
      typeof rk["id"] === "string"
        ? rk["id"].trim()
        : typeof rk["letter"] === "string"
          ? rk["letter"].trim()
          : "";
    if (!rawId) continue;
    const id = rawId.toUpperCase();
    const key = id.toLowerCase();
    if (seen.has(key)) continue;
    seen.add(key);
    const label =
      typeof rk["label"] === "string" && rk["label"].trim().length > 0
        ? rk["label"].trim()
        : typeof rk["spectral"] === "string" && rk["spectral"].trim().length > 0
          ? `Rock ${id} [${rk["spectral"].trim()}]`
          : `Rock ${id}`;
    contacts.push({
      id,
      label,
      isRock: true,
      isHostile: false,
      isFriendly: false,
      rangeKm: readRangeKm(rk),
    });
  }

  inboundTorpedoes.sort((a, b) => {
    const ta = a.ttiS ?? Number.POSITIVE_INFINITY;
    const tb = b.ttiS ?? Number.POSITIVE_INFINITY;
    if (ta !== tb) return ta - tb;
    const ra = a.rangeKm ?? Number.POSITIVE_INFINITY;
    const rb = b.rangeKm ?? Number.POSITIVE_INFINITY;
    return ra - rb;
  });
  outboundTorpedoes.sort((a, b) => {
    const ta = a.ttiS ?? Number.POSITIVE_INFINITY;
    const tb = b.ttiS ?? Number.POSITIVE_INFINITY;
    if (ta !== tb) return ta - tb;
    const ra = a.rangeKm ?? Number.POSITIVE_INFINITY;
    const rb = b.rangeKm ?? Number.POSITIVE_INFINITY;
    return ra - rb;
  });

  let liveTorpedoCount = Math.max(listInboundCount, contactInboundCount);
  if (typeof root["live_torpedoes"] === "number" && Number.isFinite(root["live_torpedoes"])) {
    liveTorpedoCount = Math.max(liveTorpedoCount, Math.max(0, Math.trunc(root["live_torpedoes"])));
  }
  const outboundTorpedoCount = Math.max(listOutboundCount, contactOutboundCount);

  return {
    contacts,
    liveTorpedoCount,
    minTorpedoTtiS,
    inPdcEnvelopeCount,
    minIncomingTorpedoKm,
    inboundTorpedoes: inboundTorpedoes.slice(0, 4),
    outboundTorpedoCount,
    minOutboundTorpedoTtiS,
    outboundTorpedoes: outboundTorpedoes.slice(0, 4),
    pdcRangeKm,
    bubbleTitle,
    derelictCount,
    hostileCount,
  };
}

/** Builds a `+tac/torp` launch command respecting target lock and salvo count (`1..=8`). */
export function buildTorpedoSalvoCommand(lockId: string | null, salvoCount: number): string {
  const count = Math.max(1, Math.min(8, Math.trunc(salvoCount) || 1));
  const cleanLock = lockId?.trim() ?? "";
  if (cleanLock.length > 0) {
    return count === 1 ? `+tac/torp ${cleanLock}` : `+tac/torp ${cleanLock}=${count}`;
  }
  return count === 1 ? "+tac/torp" : `+tac/torp =${count}`;
}

/** Builds the primary fire or activation command when clicking a space mount chip. */
export function buildMountPrimaryCommand(
  mount: SpaceMountRow,
  lockId: string | null,
  salvoCount: number,
): string {
  const cleanLock = lockId?.trim() ?? "";
  const lockSuffix = cleanLock.length > 0 ? ` ${cleanLock}` : "";
  if (mount.family === "tubes") {
    return buildTorpedoSalvoCommand(lockId, salvoCount);
  }
  if (mount.family === "spinal") {
    return `+tac/railgun${lockSuffix}`;
  }
  if (mount.family === "point_defence") {
    return "+tac/pdc auto";
  }
  if (mount.mode === "defense") {
    return buildLaserModeToggleCommand(mount) ?? "+tac/pdc offense";
  }
  return `+tac/beam${lockSuffix}`;
}

/** Builds a per-laser mode switch command (`+tac/pdc <id>=point|offense`), or `null` for non-lasers. */
export function buildLaserModeToggleCommand(mount: SpaceMountRow): string | null {
  if (mount.family !== "laser" || !mount.id.trim()) return null;
  const nextMode = mount.mode === "defense" ? "offense" : "point";
  return `+tac/pdc ${mount.id.trim()}=${nextMode}`;
}

/** Builds a `+helm/roll <deg>` armor-band rotation command clamped to `-180..=180`. */
export function buildRollManeuverCommand(rollDeg: number): string {
  const clamped = Math.max(-180, Math.min(180, Math.round(rollDeg)));
  return `+helm/roll ${clamped}`;
}

/** One push button of the ship's bridge, named along the ship's own nose, side and top. */
export type SpaceManeuver = "ahead" | "brake" | "port" | "starboard" | "up" | "down";

/** The ship's own velocity from `space.holotank` in m/s along the axes of the map. */
function ownShipVelocityMps(holotankData: unknown): [number, number, number] {
  const contacts = asObj(holotankData)?.["contacts"];
  const own = (Array.isArray(contacts) ? contacts : []).map(asObj).find((c) => c?.["you"] === true);
  const mps = (key: string): number => {
    const v = own?.[key];
    return typeof v === "number" && Number.isFinite(v) ? v * 1000 : 0;
  };
  return [mps("vx_kms"), mps("vy_kms"), mps("vz_kms")];
}

/**
 * B-006: the order for one push button. The Unity client builds the same one
 * (`TacSimSpaceCombatTactics.BuildSpaceManeuverBurnCommand`), and both read
 * `fixtures/space/maneuver_orders.json` in their tests.
 *
 * The server turns the word with the ship (Q-53-15), and `brake` against her course. It refuses
 * `+helm/burn` in a bubble, so there the push is a throttle order, and Brake pushes against the
 * velocity that the holotank shows.
 */
export function buildSpaceManeuverCommand(
  maneuver: SpaceManeuver,
  inFreeFlight: boolean,
  holotankData: unknown,
): string {
  if (inFreeFlight) return `+helm/burn 5,${maneuver} 10`;
  if (maneuver !== "brake") return `+helm/thrust 500,${maneuver}`;
  const velocity = ownShipVelocityMps(holotankData);
  const speed = Math.hypot(...velocity);
  if (speed < 1) return "+helm/thrust 0";
  return `+helm/thrust 500,${velocity.map((v) => Math.round((-v * 1000) / speed)).join(",")}`;
}

/** Builds a salvage tow attach or release command (`+helm/tow [<id>|release]`). */
export function buildSalvageTowCommand(targetId: string | null, release = false): string {
  if (release) return "+helm/tow release";
  const clean = targetId?.trim() ?? "";
  return clean.length > 0 ? `+helm/tow ${clean}` : "+helm/tow";
}

/** Builds a `+helm/heading <yaw>,<pitch>` attitude alignment command. */
export function buildAttitudeSlewCommand(yawDeg: number, pitchDeg: number): string {
  const yaw = ((Math.round(yawDeg) % 360) + 360) % 360;
  const pitch = Math.max(-90, Math.min(90, Math.round(pitchDeg)));
  return `+helm/heading ${yaw},${pitch}`;
}

export interface SpaceCombatReadiness {
  readyOffense: number;
  totalMounts: number;
  defenseLasers: number;
  torpedoRounds: number;
  spinalRounds: number;
  nextReadyMs?: number;
  summary: string;
}

/** Summarizes ready offensive mounts, defense lasers, shortest reload countdown when all offensive mounts are cycling, and remaining torpedo/spinal ordnance. */
export function summarizeSpaceCombatReadiness(mounts: readonly SpaceMountRow[]): SpaceCombatReadiness {
  let readyOffense = 0;
  let defenseLasers = 0;
  let torpedoRounds = 0;
  let spinalRounds = 0;
  let minCycleMs: number | null = null;
  for (const m of mounts) {
    if (m.family === "laser" && m.mode === "defense") {
      defenseLasers += 1;
    } else if (m.family !== "point_defence" && m.state === "ready" && (m.rounds === null || m.rounds > 0)) {
      readyOffense += 1;
    } else if (m.family !== "point_defence" && m.state === "cycling" && (m.rounds === null || m.rounds > 0) && m.readyInMs > 0) {
      if (minCycleMs === null || m.readyInMs < minCycleMs) {
        minCycleMs = m.readyInMs;
      }
    }
    if (m.family === "tubes" && m.rounds !== null && m.rounds > 0) {
      torpedoRounds += m.rounds;
    } else if (m.family === "spinal" && m.rounds !== null && m.rounds > 0) {
      spinalRounds += m.rounds;
    }
  }
  const parts: string[] =
    mounts.length > 0 ? [`${readyOffense}/${mounts.length} ready`] : ["Unarmed"];
  if (readyOffense === 0 && minCycleMs !== null) {
    parts.push(`next ${(minCycleMs / 1000).toFixed(1)}s`);
  }
  if (defenseLasers > 0) parts.push(`${defenseLasers} def`);
  if (torpedoRounds > 0) parts.push(`${torpedoRounds} torps`);
  if (spinalRounds > 0) parts.push(`${spinalRounds} slugs`);
  return {
    readyOffense,
    totalMounts: mounts.length,
    defenseLasers,
    torpedoRounds,
    spinalRounds,
    ...(readyOffense === 0 && minCycleMs !== null ? { nextReadyMs: minCycleMs } : {}),
    summary: parts.join(" · "),
  };
}

/** Builds the 5-band ship hull aspect strike diagram descriptor for a held lock facet. */
export function evaluateSpaceBandDiagram(activeFacet: string | null): SpaceBandDiagramItem[] {
  const norm = (activeFacet ?? "front").trim().toLowerCase();
  const labels: Record<SpaceStrikeBand, string> = {
    front: "Bow",
    left: "Port",
    right: "Stbd",
    rear: "Aft",
    top: "Dorsal",
  };
  return SPACE_STRIKE_BANDS.map((key) => ({
    key,
    label: labels[key],
    active: key === norm,
    exposed: key === "rear",
  }));
}

export interface SpaceStrikeBandDescription {
  code: string;
  callout: string;
  exposed: boolean;
}

/** Describes tactical armor/drive exposure for a held space target strike facet. */
export function describeSpaceStrikeBand(activeFacet: string | null): SpaceStrikeBandDescription {
  const norm = (activeFacet ?? "front").trim().toLowerCase();
  switch (norm) {
    case "rear":
    case "aft":
      return { code: "Aft", callout: "Drive / Aft Exposed", exposed: true };
    case "left":
    case "port":
      return { code: "Port", callout: "Port Flank", exposed: false };
    case "right":
    case "starboard":
    case "stbd":
      return { code: "Stbd", callout: "Starboard Flank", exposed: false };
    case "top":
    case "dorsal":
      return { code: "Top", callout: "Dorsal Hull", exposed: false };
    default:
      return { code: "Bow", callout: "Bow Armor", exposed: false };
  }
}

/**
 * Formats an authoritative target strike band (`front`/`rear`/`left`/`right`/`top`) into a
 * concise orbital radar badge (`Bow`/`Aft`/`Port`/`Stbd`/`Top`), or `null` when unknown.
 */
export function formatSpaceStrikeBandTag(facet: string | null | undefined): string | null {
  const norm = (facet ?? "").trim().toLowerCase();
  if (!norm) return null;
  if (norm === "rear" || norm === "aft") return "Aft";
  if (norm === "front" || norm === "bow") return "Bow";
  if (norm === "left" || norm === "port") return "Port";
  if (norm === "right" || norm === "starboard" || norm === "stbd") return "Stbd";
  if (norm === "top" || norm === "dorsal") return "Top";
  return null;
}

export type SpaceCombatEventKind =
  | "beam"
  | "railgun"
  | "torpedo"
  | "pdc"
  | "impact"
  | "report"
  | "lock"
  | "picket"
  | "warning"
  | "helm";

export type SpaceCombatEventTone = "fire" | "hit" | "defense" | "warn" | "info";

export interface SpaceCombatEvent {
  seq: number;
  kind: SpaceCombatEventKind;
  tone: SpaceCombatEventTone;
  tag: string;
  summary: string;
  targetId: string | null;
  /** On an `impact`: the shot put the target out of the fight. */
  isKill?: boolean;
}

/** A ship that a combat row names. */
export interface SpaceCombatShip {
  id: string;
  name: string;
  /** Whether it is the player's own ship. */
  you: boolean;
}

/** A row of `space.cockpit.combat`: what the crew was told of one shot (Q-53-16). */
export interface SpaceCombatRow {
  seq: number;
  kind: "launch" | "hit" | "intercept" | "disabled";
  arm: "torpedo" | "laser" | "railgun" | null;
  count: number;
  shooter: SpaceCombatShip | null;
  target: SpaceCombatShip | null;
  /** What of the player's own ship stopped the torpedo. */
  stoppedBy: string | null;
  text: string;
}

function readCombatShip(value: unknown): SpaceCombatShip | null {
  const ship = asObj(value);
  if (typeof ship?.["id"] !== "string" || typeof ship["name"] !== "string") return null;
  return { id: ship["id"], name: ship["name"], you: ship["you"] === true };
}

/** The combat rows of a `space.cockpit` frame, oldest first. */
export function readCombatRows(frame: unknown): SpaceCombatRow[] {
  const rows = asObj(frame)?.["combat"];
  if (!Array.isArray(rows)) return [];
  return rows.flatMap((value: unknown) => {
    const row = asObj(value);
    const kind = row?.["kind"];
    if (!row || typeof row["seq"] !== "number" || typeof row["text"] !== "string") return [];
    if (kind !== "launch" && kind !== "hit" && kind !== "intercept" && kind !== "disabled") return [];
    const arm = row["arm"];
    return [
      {
        seq: row["seq"],
        kind,
        arm: arm === "torpedo" || arm === "laser" || arm === "railgun" ? arm : null,
        count: typeof row["count"] === "number" ? row["count"] : 1,
        shooter: readCombatShip(row["shooter"]),
        target: readCombatShip(row["target"]),
        stoppedBy: typeof row["stopped_by"] === "string" ? row["stopped_by"] : null,
        text: row["text"],
      } satisfies SpaceCombatRow,
    ];
  });
}

/**
 * The log's event of a combat row. `beam` (a laser shot that landed), `railgun`, `torpedo`, `impact` and
 * `pdc` are what the player's own ship did, `warning` is what was done to it, and `report` is what the
 * crew saw besides.
 */
export function combatRowEvent(row: SpaceCombatRow, seq: number): SpaceCombatEvent {
  const mine = row.shooter?.you === true;
  const mark = (kind: SpaceCombatEventKind, tone: SpaceCombatEventTone, tag: string): SpaceCombatEvent => ({
    seq,
    kind,
    tone,
    tag,
    summary: row.text,
    targetId: (row.target?.you ? row.shooter : row.target)?.id ?? null,
  });
  switch (row.kind) {
    case "launch":
      if (!mine) return mark("report", "warn", row.target?.you ? "Incoming" : "Launch");
      return row.arm === "railgun" ? mark("railgun", "fire", "Railgun") : mark("torpedo", "fire", "Torpedo");
    case "intercept":
      return row.stoppedBy ? mark("pdc", "defense", "Point Def") : mark("report", "info", "Stopped");
    case "hit":
      if (row.target?.you) return mark("warning", "warn", "Hit Taken");
      if (!mine) return mark("report", "info", "Hit");
      return row.arm === "laser" ? mark("beam", "hit", "Laser Hit") : mark("impact", "hit", "Hit");
    case "disabled":
      if (row.target?.you) return mark("warning", "warn", "Disabled");
      return mine
        ? { ...mark("impact", "hit", "Disabled"), isKill: true }
        : mark("report", "info", "Disabled");
  }
}

function extractBacktickToken(text: string): string | null {
  const m = /`([^`]+)`/.exec(text);
  return m?.[1]?.trim() || null;
}

function truncateEventText(text: string, maxLen = 58): string {
  const clean = text.replace(/`/g, "").trim();
  return clean.length <= maxLen ? clean : `${clean.slice(0, maxLen - 1).trimEnd()}…`;
}

/** What the server says of a customs picket or an interdiction. From the start of the line, because
 * another ship's hail may carry any words. */
const PICKET_LINE =
  /^\[SPACE\] (?:Interdiction contact |Drive offline; hull adrift|Backup mind: heaving to for the customs picket)|^(?:\d\d:\d\d UTC )?\[PICKET\] |^\[RADIO [^\]]*\] Republic Customs Corvette: "Heave-to under |^Must heave-to under .* before submitting to customs inspection|^Republic Customs /;

/**
 * Makes the log row of a customs or interdiction line. The banner does not read it: it follows
 * `space.cockpit.picket` (B-116). Unity's `TryParsePicketEvent` holds the same rule.
 */
export function parsePicketEvent(rawLine: string, seq: number): SpaceCombatEvent | null {
  const line = rawLine.trim();
  if (!PICKET_LINE.test(line)) return null;
  return {
    seq,
    kind: "picket",
    tone: /heave-to under|not cleared/i.test(line) ? "warn" : "info",
    tag: /^\[SPACE\] (?:Interdiction|Drive offline)/.test(line) ? "Contact" : "Picket",
    summary: truncateEventText(line.replace(/^\[[^\]]*\] /, "")),
    targetId: /Corvette `([^`]+)`/.exec(line)?.[1] ?? null,
  };
}

/** The words of the customs banner for a ship that a picket holds. */
export function formatPicketBanner(picket: SpacePicketState): string {
  if (picket.pending === "submit") return "Inspection ordered: hold your heave-to for the ruling";
  if (picket.pending === "run") return "Run ordered: the corvette is logging it";
  return "Heave to under 10 m/s and submit for inspection";
}

/** Why the server would refuse `+helm/submit` and `+helm/run` now, or null. */
export function picketOrderBlock(picket: SpacePicketState | null | undefined): string | null {
  if (!picket) return null;
  if (!picket.hailed) return "No customs picket is hailing this ship";
  return picket.pending ? "Customs is still recording your last order" : null;
}

/**
 * Makes the log's event of a line that answers an order: a refused shot, a lock, a point defense mode,
 * a guidance mode. No line says what a shot did. The rows of the frame do ({@link combatRowEvent}).
 */
export function parseSpaceCombatEvent(rawLine: string, seq: number): SpaceCombatEvent | null {
  const line = rawLine.trim();
  if (!line) return null;
  const low = line.toLowerCase();
  const targetId = extractBacktickToken(line);

  if (low.includes("pdc auto-intercept")) {
    return {
      seq,
      kind: "pdc",
      tone: "defense",
      tag: "Point Def",
      summary: truncateEventText(line),
      targetId,
    };
  }
  if (/^no (?:torpedo left|round left|laser fired)/.test(low)) {
    return {
      seq,
      kind: "warning",
      tone: "warn",
      tag: "Hold",
      summary: truncateEventText(line),
      targetId,
    };
  }
  if (low.includes("target lock acquired") || low.includes("target lock cleared")) {
    return {
      seq,
      kind: "lock",
      tone: "info",
      tag: "Lock",
      summary: truncateEventText(line),
      targetId,
    };
  }
  const picket = parsePicketEvent(line, seq);
  if (picket) return picket;
  if (low.startsWith("emcon posture set:") || low.startsWith("helm guidance mode set:")) {
    return {
      seq,
      kind: "helm",
      tone: "info",
      tag: "Helm",
      summary: truncateEventText(line),
      targetId: null,
    };
  }
  return null;
}

export interface DockingHudTelemetry {
  targetLabel: string;
  dxMm: number;
  dyMm: number;
  dzMm: number;
  vxMmps: number;
  vyMmps: number;
  vzMmps: number;
  pitchDeg: number;
  yawDeg: number;
  rollDeg: number;
  dampenersOn: boolean;
  lateralOk: boolean;
  attitudeOk: boolean;
  rollOk: boolean;
  closureOk: boolean;
  rangeOk: boolean;
  closureDanger: boolean;
  collarScrapeDanger: boolean;
  collarScrapeBounce: boolean;
  greenCount: number;
  allGreen: boolean;
  touchdownEtaS: number | null;
  coachHint: string;
}

/**
 * Evaluates live 60 Hz 6-DOF Bow Docking gate status and collar-scrape danger
 * strictly matching `crates/tacsim/src/space/docking.rs` (`D-35-14`).
 */
export function evaluateDockingTelemetry(rawFeed: unknown): DockingHudTelemetry | null {
  const root = asObj(rawFeed);
  if (!root) return null;
  const pose = asObj(root["start_pose"]) && root["dx_mm"] == null && root["lateral_x_mm"] == null
    ? asObj(root["start_pose"])!
    : root;

  const num = (a: string, b?: string, fallback = 0): number => {
    const v1 = pose[a];
    if (typeof v1 === "number" && Number.isFinite(v1)) return v1;
    if (b) {
      const v2 = pose[b];
      if (typeof v2 === "number" && Number.isFinite(v2)) return v2;
    }
    return fallback;
  };

  const hasPose =
    pose["dx_mm"] != null ||
    pose["lateral_x_mm"] != null ||
    pose["dz_mm"] != null ||
    pose["range_z_mm"] != null;
  if (!hasPose) return null;

  const dxMm = Math.round(num("dx_mm", "lateral_x_mm", 0));
  const dyMm = Math.round(num("dy_mm", "lateral_y_mm", 0));
  const dzMm = Math.round(num("dz_mm", "range_z_mm", 0));
  const vxMmps = Math.round(num("vx_mmps", "vel_x_mmps", 0));
  const vyMmps = Math.round(num("vy_mmps", "vel_y_mmps", 0));
  const vzMmps = Math.round(num("vz_mmps", "closure_mmps", 0));
  const pitchMdeg = Math.round(num("pitch_mdeg", "pitch_err_mdeg", 0));
  const yawMdeg = Math.round(num("yaw_mdeg", "yaw_err_mdeg", 0));
  const rollMdeg = Math.round(num("roll_mdeg", "roll_err_mdeg", 0));
  const pitchRate = Math.round(num("pitch_rate_mdeg_s", undefined, 0));
  const yawRate = Math.round(num("yaw_rate_mdeg_s", undefined, 0));
  const rollRate = Math.round(num("roll_rate_mdeg_s", undefined, 0));

  const lateralOk =
    Math.abs(dxMm) <= 250 &&
    Math.abs(dyMm) <= 250 &&
    Math.abs(vxMmps) <= 300 &&
    Math.abs(vyMmps) <= 300;
  const attitudeOk =
    Math.abs(pitchMdeg) <= 2000 &&
    Math.abs(yawMdeg) <= 2000 &&
    Math.abs(pitchRate) <= 500 &&
    Math.abs(yawRate) <= 500;
  const rollOk = Math.abs(rollMdeg) <= 3000 && Math.abs(rollRate) <= 500;
  const closureOk = vzMmps >= 100 && vzMmps <= 800;
  const rangeOk = dzMm >= 0 && dzMm <= 500;
  const closureDanger = vzMmps > 800;
  const collarScrapeDanger = closureDanger && dzMm <= 1200;
  const greenCount =
    (lateralOk ? 1 : 0) +
    (attitudeOk ? 1 : 0) +
    (rollOk ? 1 : 0) +
    (closureOk ? 1 : 0) +
    (rangeOk ? 1 : 0);

  const targetLabel =
    typeof root["target_label"] === "string" && root["target_label"].trim().length > 0
      ? root["target_label"].trim()
      : typeof root["target_name"] === "string" && root["target_name"].trim().length > 0
        ? root["target_name"].trim()
        : "Docking Collar";

  const dampenersOn =
    typeof root["dampeners"] === "boolean"
      ? root["dampeners"]
      : typeof root["dampeners_on"] === "boolean"
        ? root["dampeners_on"]
        : typeof pose["dampeners"] === "boolean"
          ? pose["dampeners"]
          : typeof pose["dampeners_on"] === "boolean"
            ? pose["dampeners_on"]
            : true;

  const allGreen = greenCount === 5;
  const collarScrapeBounce = dzMm === 0 && vzMmps > 0 && !allGreen;
  const touchdownEtaS =
    vzMmps > 20 && dzMm > 0 ? Number((dzMm / vzMmps).toFixed(1)) : null;

  const coachHint = closureDanger
    ? "Brake Closure (F)"
    : !lateralOk
      ? "Center Lateral (W/A/S/D)"
      : !attitudeOk
        ? "Align Attitude (Arrows)"
        : !rollOk
          ? "Level Roll (Q/E)"
          : vzMmps < 100
            ? "Add Closure (R)"
            : allGreen
              ? "Ready for Capture!"
              : "Hold Alignment";

  return {
    targetLabel,
    dxMm,
    dyMm,
    dzMm,
    vxMmps,
    vyMmps,
    vzMmps,
    pitchDeg: Math.round((pitchMdeg / 1000) * 10) / 10,
    yawDeg: Math.round((yawMdeg / 1000) * 10) / 10,
    rollDeg: Math.round((rollMdeg / 1000) * 10) / 10,
    dampenersOn,
    lateralOk,
    attitudeOk,
    rollOk,
    closureOk,
    rangeOk,
    closureDanger,
    collarScrapeDanger,
    collarScrapeBounce,
    greenCount,
    allGreen,
    touchdownEtaS,
    coachHint,
  };
}

/** Builds a `+helm/autopilot <dest>` command for plotting a free-flight return or cluster jump. */
export function buildAutopilotCommand(dest: string | null | undefined): string {
  const clean = (dest ?? "ceres").trim().toLowerCase().replace(/[^a-z0-9._-]/g, "");
  return `+helm/autopilot ${clean || "ceres"}`;
}

/** Builds a `+mine/contest <rock>` command to contest a Registry asteroid claim within its 30-day window. */
export function buildMineContestCommand(rockId: string | null | undefined): string {
  const clean = (rockId ?? "").trim().toUpperCase().replace(/[^A-Z0-9._-]/g, "");
  return clean ? `+mine/contest ${clean}` : "+mine/status";
}

/** Wave LW: Builds a `+mine/stake <rock>` command to stake a Registry claim on an orbital rock. */
export function buildMineStakeCommand(
  rockId: string | null | undefined,
  family?: string | null,
): string {
  const clean = (rockId ?? "").trim().toUpperCase().replace(/[^A-Z0-9._-]/g, "");
  const cleanFam = (family ?? "").trim().toLowerCase().replace(/[^a-z0-9_]/g, "");
  if (!clean) return "+mine/status";
  return cleanFam ? `+mine/stake ${clean} ${cleanFam}` : `+mine/stake ${clean}`;
}

/** Wave MQ: Builds a `+mine/laser <rock> [<family>]` command to start a 60s extraction cycle. */
export function buildMineLaserCommand(
  rockId: string | null | undefined,
  family?: string | null,
): string {
  const clean = (rockId ?? "").trim().toUpperCase().replace(/[^A-Z0-9._-]/g, "");
  const cleanFam = (family ?? "").trim().toLowerCase().replace(/[^a-z0-9_]/g, "");
  if (!clean) return "+mine/status";
  return cleanFam ? `+mine/laser ${clean} ${cleanFam}` : `+mine/laser ${clean}`;
}

/** Wave LW + MQ: Builds a `+mine/drones <rock> <count> [<family>]` command to deploy collector drones on a matched rock. */
export function buildMineDronesCommand(
  rockId: string | null | undefined,
  count = 1,
  family?: string | null,
): string {
  const clean = (rockId ?? "").trim().toUpperCase().replace(/[^A-Z0-9._-]/g, "");
  const qty = Math.max(1, Math.min(4, Math.trunc(count || 1)));
  const cleanFam = (family ?? "").trim().toLowerCase().replace(/[^a-z0-9_]/g, "");
  if (!clean) return "+mine/status";
  return cleanFam ? `+mine/drones ${clean} ${qty} ${cleanFam}` : `+mine/drones ${clean} ${qty}`;
}

export interface NextOrbitalRockTarget {
  rockId: string;
  rockLabel: string;
  rangeM: number | null;
  totalRocks: number;
  approachCmd: string;
}

/**
 * Wave LW: Collects unique orbital asteroid rocks from holotank & cockpit radar contacts,
 * sorted nearest first, and returns the next rock to cycle past `currentRockId`.
 */
export function pickNextOrbitalRock(
  spaceFire: SpaceFireSnapshot,
  holotankData: unknown,
  currentRockId: string | null | undefined,
): NextOrbitalRockTarget | null {
  const byId = new Map<string, { id: string; label: string; rangeM: number | null }>();

  const root = asObj(holotankData);
  const clusterObj = asObj(root?.["cluster"]);
  const rocksArr = Array.isArray(root?.["rocks"])
    ? root["rocks"]
    : clusterObj && Array.isArray(clusterObj["rocks"])
      ? clusterObj["rocks"]
      : [];
  const contactsArr = Array.isArray(root?.["contacts"])
    ? root["contacts"]
    : Array.isArray(root?.["blips"])
      ? root["blips"]
      : [];
  // Review B-91: Server sends own ship (`you: true`) and rocks (`kind: "rock"`) in `contacts[]`
  // with bubble-origin coordinates; subtract own `(obsX, obsY, obsZ)` for true ship-relative range.
  let obsX = 0;
  let obsY = 0;
  let obsZ = 0;
  for (const item of contactsArr) {
    const rec = asObj(item);
    if (rec?.["you"] === true) {
      obsX = typeof rec["x_km"] === "number" && Number.isFinite(rec["x_km"]) ? rec["x_km"] : 0;
      obsY = typeof rec["y_km"] === "number" && Number.isFinite(rec["y_km"]) ? rec["y_km"] : 0;
      obsZ = typeof rec["z_km"] === "number" && Number.isFinite(rec["z_km"]) ? rec["z_km"] : 0;
      break;
    }
  }
  const addRockItem = (item: unknown, forceRock: boolean): void => {
    const rk = asObj(item);
    if (!rk || rk["you"] === true || rk["torpedo"] === true) return;
    const kind = typeof rk["kind"] === "string" ? rk["kind"].trim().toLowerCase() : "";
    if (!forceRock && kind !== "rock" && kind !== "asteroid") return;
    const rawId =
      typeof rk["id"] === "string"
        ? rk["id"]
        : typeof rk["letter"] === "string"
          ? rk["letter"]
          : typeof rk["designator"] === "string"
            ? rk["designator"]
            : "";
    const id = rawId.trim().toUpperCase();
    if (!id || byId.has(id)) return;
    const label =
      typeof rk["label"] === "string" && rk["label"].trim().length > 0
        ? rk["label"].trim()
        : `Rock ${id}`;
    let rangeM: number | null = null;
    if (typeof rk["range_m"] === "number" && Number.isFinite(rk["range_m"])) {
      rangeM = Math.max(0, Math.round(rk["range_m"]));
    } else if (typeof rk["range_km"] === "number" && Number.isFinite(rk["range_km"])) {
      rangeM = Math.max(0, Math.round(rk["range_km"] * 1000));
    } else if (
      typeof rk["x_km"] === "number" &&
      typeof rk["y_km"] === "number" &&
      Number.isFinite(rk["x_km"]) &&
      Number.isFinite(rk["y_km"])
    ) {
      const zKm = typeof rk["z_km"] === "number" && Number.isFinite(rk["z_km"]) ? rk["z_km"] : obsZ;
      rangeM = Math.max(0, Math.round(Math.hypot(rk["x_km"] - obsX, rk["y_km"] - obsY, zKm - obsZ) * 1000));
    }
    byId.set(id, { id, label, rangeM });
  };
  for (const item of rocksArr) addRockItem(item, true);
  for (const item of contactsArr) addRockItem(item, false);

  for (const c of spaceFire.cockpitContacts ?? []) {
    if (c.kind !== "rock" || !c.id) continue;
    const id = c.id.trim().toUpperCase();
    if (!id || byId.has(id)) continue;
    byId.set(id, { id, label: c.label || `Rock ${id}`, rangeM: null });
  }

  const rocks = [...byId.values()].sort((a, b) => {
    const ra = a.rangeM ?? Number.MAX_SAFE_INTEGER;
    const rb = b.rangeM ?? Number.MAX_SAFE_INTEGER;
    if (ra !== rb) return ra - rb;
    return a.id.localeCompare(b.id);
  });

  if (rocks.length === 0) return null;
  const cur = (currentRockId ?? "").trim().toUpperCase();
  if (rocks.length === 1) {
    if (rocks[0]!.id === cur) return null;
    const only = rocks[0]!;
    return {
      rockId: only.id,
      rockLabel: only.label,
      rangeM: only.rangeM,
      totalRocks: 1,
      approachCmd: `+helm/approach ${only.id}`,
    };
  }
  const idx = rocks.findIndex((r) => r.id === cur);
  const next = rocks[idx >= 0 ? (idx + 1) % rocks.length : 0]!;
  return {
    rockId: next.id,
    rockLabel: next.label,
    rangeM: next.rangeM,
    totalRocks: rocks.length,
    approachCmd: `+helm/approach ${next.id}`,
  };
}

export type OrbitalContactFilter = "all" | "hostile" | "ships" | "rocks" | "derelicts";
export type OrbitalContactSort = "range" | "threat";

/** Filters orbital holotank contacts by category for the bridge quick-lock strip. */
export function filterOrbitalContacts(
  contacts: readonly OrbitalContactDetail[],
  filter: OrbitalContactFilter,
): OrbitalContactDetail[] {
  switch (filter) {
    case "hostile":
      return contacts.filter((c) => !c.isRock && !c.isDerelict && c.isHostile);
    case "ships":
      return contacts.filter((c) => !c.isRock);
    case "rocks":
      return contacts.filter((c) => c.isRock);
    case "derelicts":
      return contacts.filter((c) => c.isDerelict === true);
    default:
      return [...contacts];
  }
}

/**
 * Sorts orbital holotank contacts either by ascending range (`"range"`) or tactical threat
 * priority (`"threat"` — hostiles first, then fastest positive closing speed, then nearest range).
 */
export function sortOrbitalContacts(
  contacts: readonly OrbitalContactDetail[],
  mode: OrbitalContactSort,
): OrbitalContactDetail[] {
  const list = [...contacts];
  if (mode === "threat") {
    list.sort((a, b) => {
      const ha = !a.isRock && !a.isDerelict && a.isHostile ? 1 : 0;
      const hb = !b.isRock && !b.isDerelict && b.isHostile ? 1 : 0;
      if (ha !== hb) return hb - ha;
      const ca = typeof a.closingMps === "number" ? a.closingMps : Number.NEGATIVE_INFINITY;
      const cb = typeof b.closingMps === "number" ? b.closingMps : Number.NEGATIVE_INFINITY;
      if (ca !== cb) return cb - ca;
      const ra = a.rangeKm ?? Number.POSITIVE_INFINITY;
      const rb = b.rangeKm ?? Number.POSITIVE_INFINITY;
      if (ra !== rb) return ra - rb;
      return a.id.localeCompare(b.id);
    });
    return list;
  }
  list.sort((a, b) => {
    const ra = a.rangeKm ?? Number.POSITIVE_INFINITY;
    const rb = b.rangeKm ?? Number.POSITIVE_INFINITY;
    if (ra !== rb) return ra - rb;
    return a.id.localeCompare(b.id);
  });
  return list;
}

/** Picks the nearest hostile ship contact (falling back to nearest ship if none flagged hostile). */
export function pickNearestHostileOrbitalContact(
  contacts: readonly OrbitalContactDetail[],
): OrbitalContactDetail | null {
  let bestHostile: OrbitalContactDetail | null = null;
  for (const c of contacts) {
    if (c.isRock || c.isDerelict || !c.isHostile) continue;
    if (
      bestHostile === null ||
      (c.rangeKm ?? Number.POSITIVE_INFINITY) < (bestHostile.rangeKm ?? Number.POSITIVE_INFINITY)
    ) {
      bestHostile = c;
    }
  }
  return bestHostile;
}

/** Picks the nearest disabled derelict ship contact for immediate salvage lock / tractor tow. */
export function pickNearestDerelictOrbitalContact(
  contacts: readonly OrbitalContactDetail[],
): OrbitalContactDetail | null {
  let bestDerelict: OrbitalContactDetail | null = null;
  for (const c of contacts) {
    if (c.isRock || c.isDerelict !== true) continue;
    if (
      bestDerelict === null ||
      (c.rangeKm ?? Number.POSITIVE_INFINITY) < (bestDerelict.rangeKm ?? Number.POSITIVE_INFINITY)
    ) {
      bestDerelict = c;
    }
  }
  return bestDerelict;
}

/**
 * Returns remaining magazine fill percentage (`0..100`) for ordnance mounts with a finite
 * magazine capacity, or `null` for energy/unbounded mounts.
 */
export function computeMountMagazinePct(mount: SpaceMountRow): number | null {
  if (mount.rounds === null || mount.roundsMax === null || mount.roundsMax <= 0) {
    return null;
  }
  return Math.max(0, Math.min(100, Math.round((mount.rounds * 100) / mount.roundsMax)));
}

const DEFAULT_MOUNT_CYCLE_MS: Readonly<Record<SpaceMountFamily, number>> = {
  laser: 4000,
  tubes: 8000,
  spinal: 10000,
  point_defence: 3000,
};

/**
 * Returns remaining cooldown sweep percentage (`1..100`) while a space weapon mount is
 * `cycling` with `readyInMs > 0`, or `null` when ready/idle/offline.
 */
export function computeMountCooldownPct(
  mount: SpaceMountRow,
  referenceCycleMs?: number,
): number | null {
  if (
    (mount.rounds !== null && mount.rounds <= 0) ||
    mount.state !== "cycling" ||
    mount.readyInMs <= 0
  ) {
    return null;
  }
  const baseMs =
    referenceCycleMs && referenceCycleMs > 0
      ? referenceCycleMs
      : DEFAULT_MOUNT_CYCLE_MS[mount.family];
  const denom = Math.max(baseMs, mount.readyInMs);
  return Math.max(1, Math.min(100, Math.round((mount.readyInMs * 100) / denom)));
}

export interface CombinedTorpedoThreat {
  count: number;
  minTtiS: number | null;
  inPdcCount: number;
  nearestInboundKm: number | null;
  imminent: boolean;
  pdcManualWarning: boolean;
  offenseLasersIdleCount: number;
  outboundCount: number;
  minOutboundTtiS: number | null;
}

/**
 * Merges incoming hostile torpedo count/TTI and friendly outbound salvo count/TTI
 * across both `space.holotank` and `space.cockpit.contacts[]` so inbound klaxons never
 * false-trigger on the player's own outgoing salvos, flags `pdcManualWarning` when
 * incoming torpedoes arrive while point defense is in manual mode, and flags
 * `offenseLasersIdleCount` when incoming torpedoes arrive with zero lasers assigned to defense.
 */
export function summarizeCombinedTorpedoThreat(
  holoSummary: Pick<
    OrbitalHolotankTacticalSummary,
    | "liveTorpedoCount"
    | "minTorpedoTtiS"
    | "inPdcEnvelopeCount"
    | "minIncomingTorpedoKm"
    | "outboundTorpedoCount"
    | "minOutboundTorpedoTtiS"
  >,
  cockpitContacts: readonly SpaceCockpitContactRow[] | null | undefined,
  pdcMode?: SpacePdcMode | null,
  mounts?: readonly SpaceMountRow[] | null,
): CombinedTorpedoThreat {
  let cockpitCount = 0;
  let cockpitMinTti: number | null = null;
  let cockpitOutboundCount = 0;
  let cockpitOutboundMinTti: number | null = null;
  if (Array.isArray(cockpitContacts)) {
    for (const c of cockpitContacts) {
      if (c.kind !== "torpedo") continue;
      const isFriendly =
        c.relation === "friend" ||
        c.relation === "friendly" ||
        c.relation === "own" ||
        c.relation === "ally";
      if (isFriendly) {
        cockpitOutboundCount += 1;
        if (typeof c.ttiS === "number" && Number.isFinite(c.ttiS) && c.ttiS >= 0) {
          if (cockpitOutboundMinTti === null || c.ttiS < cockpitOutboundMinTti) {
            cockpitOutboundMinTti = c.ttiS;
          }
        }
      } else {
        cockpitCount += 1;
        if (typeof c.ttiS === "number" && Number.isFinite(c.ttiS) && c.ttiS >= 0) {
          if (cockpitMinTti === null || c.ttiS < cockpitMinTti) {
            cockpitMinTti = c.ttiS;
          }
        }
      }
    }
  }
  const count = Math.max(holoSummary.liveTorpedoCount, cockpitCount);
  let minTtiS: number | null = holoSummary.minTorpedoTtiS;
  if (cockpitMinTti !== null && (minTtiS === null || cockpitMinTti < minTtiS)) {
    minTtiS = cockpitMinTti;
  }
  const outboundCount = Math.max(holoSummary.outboundTorpedoCount ?? 0, cockpitOutboundCount);
  let minOutboundTtiS: number | null = holoSummary.minOutboundTorpedoTtiS ?? null;
  if (
    cockpitOutboundMinTti !== null &&
    (minOutboundTtiS === null || cockpitOutboundMinTti < minOutboundTtiS)
  ) {
    minOutboundTtiS = cockpitOutboundMinTti;
  }
  const inPdcCount = holoSummary.inPdcEnvelopeCount ?? 0;
  const nearestInboundKm = holoSummary.minIncomingTorpedoKm ?? null;
  let offenseLasersIdleCount = 0;
  if (count > 0 && Array.isArray(mounts) && mounts.length > 0) {
    let defLasers = 0;
    let offLasers = 0;
    for (const m of mounts) {
      if (m.family !== "laser" || m.state === "down") continue;
      if (m.mode === "defense") defLasers += 1;
      else if (m.mode === "offense") offLasers += 1;
    }
    if (defLasers === 0 && offLasers > 0) {
      offenseLasersIdleCount = offLasers;
    }
  }
  return {
    count,
    minTtiS,
    inPdcCount,
    nearestInboundKm,
    imminent: count > 0 && ((minTtiS !== null && minTtiS <= 10) || inPdcCount > 0),
    pdcManualWarning: count > 0 && pdcMode === "MAN",
    offenseLasersIdleCount,
    outboundCount,
    minOutboundTtiS,
  };
}

export type SpaceDoctrinePreset = "combat_ready" | "silent_running";

/**
 * Returns the ordered authoritative `+helm/*` and `+tac/*` command sequence for a
 * 1-click Space Ship-to-Ship tactical doctrine preset.
 */
export function buildSpaceDoctrinePresetCommands(preset: SpaceDoctrinePreset): string[] {
  if (preset === "silent_running") {
    return ["+helm/emcon ghost", "+helm/thrust 0"];
  }
  return ["+helm/emcon combat", "+tac/pdc auto", "+tac/scan"];
}

export interface SpaceAlphaStrikeSummary {
  readyOffensiveCount: number;
  totalDamage: number;
  minFlightMs: number | null;
  commands: string[];
  label: string;
}

/**
 * Evaluates all currently ready offensive ship mounts (excluding defense-mode lasers
 * and automatic point-defense mounts) to build a 1-click coordinated Alpha Strike volley
 * against `lockId` and compute total instant damage / shortest flight time.
 */
export function evaluateSpaceAlphaStrike(
  mounts: readonly SpaceMountRow[],
  lockId: string | null,
  salvoCount = 1,
): SpaceAlphaStrikeSummary {
  let readyOffensiveCount = 0;
  let totalDamage = 0;
  let minFlightMs: number | null = null;
  const commands: string[] = [];
  const seen = new Set<string>();

  for (const m of mounts) {
    if (m.state !== "ready") continue;
    if (m.family === "point_defence") continue;
    if (m.family === "laser" && m.mode === "defense") continue;
    if (m.rounds !== null && m.rounds <= 0) continue;

    readyOffensiveCount += 1;
    if (typeof m.damage === "number" && m.damage > 0) {
      totalDamage += m.damage;
    }
    if (typeof m.flightMs === "number" && m.flightMs > 0) {
      if (minFlightMs === null || m.flightMs < minFlightMs) {
        minFlightMs = m.flightMs;
      }
    }
    const cmd = buildMountPrimaryCommand(m, lockId, salvoCount);
    if (cmd && !seen.has(cmd)) {
      seen.add(cmd);
      commands.push(cmd);
    }
  }

  const label =
    totalDamage > 0
      ? `Alpha (${readyOffensiveCount} · ${totalDamage} dmg)`
      : `Alpha (${readyOffensiveCount})`;

  return {
    readyOffensiveCount,
    totalDamage,
    minFlightMs,
    commands,
    label,
  };
}

/**
 * Builds a 1-click `+helm/heading <brg>,<pit>` slew command to align the ship's nose
 * directly onto its current prograde or retrograde velocity vector (returns `null` when
 * velocity telemetry is absent or speed is below 5 m/s).
 */
export function buildProgradeSlewCommand(
  snap: SpaceFireSnapshot,
  retrograde: boolean,
): string | null {
  if (
    snap.progradeBearingDeg === null ||
    snap.progradePitchDeg === null ||
    (snap.speedMps !== null && snap.speedMps < 5)
  ) {
    return null;
  }
  const bearing = retrograde
    ? (snap.progradeBearingDeg + 180) % 360
    : snap.progradeBearingDeg;
  const pitch = retrograde ? -snap.progradePitchDeg : snap.progradePitchDeg;
  return buildAttitudeSlewCommand(bearing, pitch);
}

export interface SpaceBridgeHotkeyAction {
  commands: string[];
  isTactical: boolean;
}

/**
 * Resolves single-key Space Bridge combat shortcuts (1:1 parity with Unity Helm/Fire
 * hotkeys): `Space` Beam, `G` Alpha Strike, `T` Torpedo Salvo, `F` Railgun, `R` Scan,
 * `P` PDC Auto/Manual toggle, and `X` Cut Thrust (`0%`).
 */
export function resolveSpaceBridgeHotkey(
  key: string,
  snap: SpaceFireSnapshot,
  salvoCount = 1,
  aimOrLeadCmd?: string | null,
  lockedIsNonThreat = false,
  dockingActive = false,
  collar?: Pick<OrbitalMiningCollarState, "rockId" | "matched"> | null,
  seat?: string | null,
): SpaceBridgeHotkeyAction | null {
  if (isSpaceHullDisabled(snap)) {
    return null;
  }
  const lockId = snap.lock?.id ?? snap.lockId ?? null;
  const dryDv = snap.deltaVMps !== null && snap.deltaVMps <= 0;
  const low = key.toLowerCase();
  const channel = ["r", "k"].includes(low)
    ? "sensors"
    : [" ", "f1", "t", "f2", "f", "f3", "p", "g"].includes(low)
      ? "fire"
      : "movement";
  if (!spaceSeatHasChannel(seat, channel)) return null;
  if (key === " " || low === "f1") {
    if (dockingActive || lockedIsNonThreat || summarizeBeamReadiness(snap.mounts).isBlocked) return null;
    return { commands: [lockId ? `+tac/beam ${lockId}` : "+tac/beam"], isTactical: true };
  }
  if (low === "r") {
    return { commands: ["+tac/scan"], isTactical: true };
  }
  if (low === "t" || low === "f2") {
    if (dockingActive || lockedIsNonThreat || summarizeTorpedoInventory(snap.mounts).isBlocked) return null;
    return { commands: [buildTorpedoSalvoCommand(lockId, salvoCount)], isTactical: true };
  }
  if (low === "f" || low === "f3") {
    if (dockingActive || lockedIsNonThreat || summarizeSpinalInventory(snap.mounts).isBlocked) return null;
    return { commands: [lockId ? `+tac/railgun ${lockId}` : "+tac/railgun"], isTactical: true };
  }
  if (low === "p") {
    // Review B-04: Server leaves PDC auto only on `manual` or `off`, not `point`.
    return {
      commands: [snap.pdcMode === "AUTO" ? "+tac/pdc manual" : "+tac/pdc auto"],
      isTactical: true,
    };
  }
  if (low === "k") {
    return {
      commands: [`+helm/emcon ${nextSpaceEmconPosture(snap.emcon)}`],
      isTactical: false,
    };
  }
  if (low === "x") {
    if (dockingActive) return null;
    return { commands: ["+helm/thrust 0"], isTactical: false };
  }
  if (low === "u") {
    if (dockingActive) return null;
    return { commands: ["+helm/decouple"], isTactical: false };
  }
  if (low === "b") {
    if (dockingActive) return null;
    const retro = buildProgradeSlewCommand(snap, true);
    if (!retro) return null;
    return { commands: [retro], isTactical: false };
  }
  if (low === "h") {
    // Review B-09: Server `+helm/match` accepts only asteroid pockets A/B/C inside a cluster.
    // B-005: with no approach under way, the key matches the rock the collar panel shows.
    const collarRock = collar && !collar.matched ? collar.rockId : "";
    const rockId = (snap.mining?.approachingRock ?? collarRock).trim().toUpperCase();
    if (dockingActive || dryDv || !/^[ABC]$/.test(rockId)) return null;
    return { commands: [`+helm/match ${rockId}`], isTactical: false };
  }
  if (low === "y") {
    if (dockingActive || !lockId || dryDv) return null;
    return { commands: [`+helm/approach ${lockId}`], isTactical: false };
  }
  if (low === "o") {
    if (dockingActive) return null;
    const pro = buildProgradeSlewCommand(snap, false);
    if (!pro) return null;
    return { commands: [pro], isTactical: false };
  }
  if (low === "j") {
    if (dockingActive || !aimOrLeadCmd) return null;
    return { commands: [aimOrLeadCmd], isTactical: false };
  }
  if (low === "g") {
    if (dockingActive || !lockId || lockedIsNonThreat) return null;
    const alpha = evaluateSpaceAlphaStrike(snap.mounts, lockId, salvoCount);
    if (alpha.commands.length === 0) return null;
    return { commands: alpha.commands, isTactical: true };
  }
  return null;
}

/**
 * Formats the nearest celestial landmark from `space.cockpit.bodies[]` (preferring planets
 * and moons over distant Sol when both are present) as a concise bridge nav reference pill.
 */
export function formatNearestCanopyBodyBadge(
  bodies: readonly SpaceCanopyBody[] | null | undefined,
): string | null {
  if (!bodies || bodies.length === 0) return null;
  let best: SpaceCanopyBody | null = null;
  const nonSun = bodies.filter((b) => b.id.toLowerCase() !== "sun" && b.label.toLowerCase() !== "sol");
  const pool = nonSun.length > 0 ? nonSun : bodies;
  for (const b of pool) {
    if (best === null || (b.distanceKm > 0 && (best.distanceKm <= 0 || b.distanceKm < best.distanceKm))) {
      best = b;
    }
  }
  if (!best) return null;
  const brg = String(best.bearingDeg).padStart(3, "0");
  const pit = best.pitchDeg >= 0 ? `+${best.pitchDeg}` : `${best.pitchDeg}`;
  const distPart =
    best.distanceKm >= 1_000_000
      ? ` · ${(best.distanceKm / 1_000_000).toFixed(1)}M km`
      : best.distanceKm >= 1_000
        ? ` · ${Math.round(best.distanceKm / 1_000)}k km`
        : best.distanceKm > 0
          ? ` · ${best.distanceKm} km`
          : "";
  return `Ref: ${best.label} ${brg}° ${pit}°${distPart}`;
}

export type SpaceEngagementSolutionKind =
  | "weapons_hot"
  | "cycling"
  | "past_reach"
  | "thermal_hold"
  | "defense_only"
  | "ordnance_dry"
  | "mounts_offline"
  | "no_weapons";

export interface SpaceEngagementSolution {
  kind: SpaceEngagementSolutionKind;
  label: string;
  actionLabel?: string;
  actionCommand?: string;
  /** The guidance order that answers it. */
  order?: SpaceLockGuidance;
}

/**
 * Classifies the live firing solution across ship mounts against the active target lock,
 * diagnosing why weapons are ready, cycling (shortest countdown), past reach, thermally held,
 * or locked in point-defense laser screen mode (`+tac/pdc offense` 1-click switch).
 */
export function evaluateSpaceEngagementSolution(
  snap: SpaceFireSnapshot,
  lockedIsNonThreat = false,
): SpaceEngagementSolution | null {
  if (isSpaceHullDisabled(snap)) {
    return null;
  }
  const lockId = snap.lock?.id ?? snap.lockId ?? null;
  if (!lockId || snap.mounts.length === 0) return null;

  const alpha = evaluateSpaceAlphaStrike(snap.mounts, lockId, 1);
  if (alpha.readyOffensiveCount > 0) {
    if (lockedIsNonThreat) return null;
    if (alpha.totalDamage > 0) {
      return {
        kind: "weapons_hot",
        label: `Solution: ${alpha.readyOffensiveCount} Ready · ${alpha.totalDamage} dmg`,
      };
    }
    if (alpha.minFlightMs !== null && alpha.minFlightMs > 0) {
      return {
        kind: "weapons_hot",
        label: `Solution: ${alpha.readyOffensiveCount} Ready · ${(alpha.minFlightMs / 1000).toFixed(1)}s flight`,
      };
    }
    return {
      kind: "weapons_hot",
      label: `Solution: ${alpha.readyOffensiveCount} Ready`,
    };
  }

  let minCycleMs: number | null = null;
  let hasPastReach = false;
  let hasTooHot = false;
  let hasDefenseLaser = false;
  let hasEmpty = false;
  let hasDown = false;
  let offensiveCapableCount = 0;

  for (const m of snap.mounts) {
    if (m.family === "point_defence") continue;
    offensiveCapableCount += 1;
    if (m.state === "empty" || m.rounds === 0) {
      hasEmpty = true;
      continue;
    }
    if (m.state === "down") {
      hasDown = true;
      continue;
    }
    if (m.family === "laser" && m.mode === "defense" && m.state === "ready") {
      hasDefenseLaser = true;
      continue;
    }
    if (m.state === "cycling" && m.readyInMs > 0) {
      if (minCycleMs === null || m.readyInMs < minCycleMs) {
        minCycleMs = m.readyInMs;
      }
    } else if (m.state === "past_reach") {
      hasPastReach = true;
    } else if (m.state === "too_hot") {
      hasTooHot = true;
    }
  }

  if (offensiveCapableCount === 0) {
    return lockedIsNonThreat ? null : { kind: "no_weapons", label: "No Offensive Mounts" };
  }
  if (hasDefenseLaser) {
    return lockedIsNonThreat
      ? null
      : {
          kind: "defense_only",
          label: "Lasers on Defense Screen",
          actionLabel: "Switch Offense",
          actionCommand: "+tac/pdc offense",
        };
  }
  if (minCycleMs !== null) {
    return lockedIsNonThreat
      ? null
      : {
          kind: "cycling",
          label: `Cycling · Ready in ${(minCycleMs / 1000).toFixed(1)}s`,
        };
  }
  if (hasTooHot) {
    return lockedIsNonThreat
      ? null
      : {
          kind: "thermal_hold",
          label: "Thermal Hold · Cool Mounts",
          actionLabel: "Cut Thrust",
          actionCommand: "+helm/thrust 0",
        };
  }
  if (hasPastReach) {
    return lockedIsNonThreat
      ? null
      : {
          kind: "past_reach",
          label: "Past Reach · Close Range",
          order: "intercept",
        };
  }
  if (hasEmpty) {
    return { kind: "ordnance_dry", label: "Ordnance Dry" };
  }
  if (hasDown) {
    return { kind: "mounts_offline", label: "Mounts Offline" };
  }
  return lockedIsNonThreat ? null : { kind: "no_weapons", label: "No Mounts Ready" };
}

export interface SpaceForceTally {
  allies: number;
  hostiles: number;
  neutral: number;
  derelicts: number;
  rocks: number;
  summary: string;
}

/**
 * Counts perceived space contacts in the local bubble by tactical role
 * (`Ally`, `Foe`, `Neut`, `Derelict`, `Rock`) for instant bridge-level situational awareness.
 */
export function summarizeSpaceForces(
  contacts: readonly OrbitalContactDetail[] | null | undefined,
): SpaceForceTally | null {
  if (!contacts || contacts.length === 0) return null;
  let allies = 0;
  let hostiles = 0;
  let neutral = 0;
  let derelicts = 0;
  let rocks = 0;

  for (const c of contacts) {
    if (c.isRock) {
      rocks += 1;
    } else if (c.isDerelict) {
      derelicts += 1;
    } else if (c.isHostile) {
      hostiles += 1;
    } else if (c.isFriendly) {
      allies += 1;
    } else {
      neutral += 1;
    }
  }

  const parts: string[] = [];
  if (allies > 0) parts.push(`${allies} Ally`);
  if (hostiles > 0) parts.push(`${hostiles} Foe`);
  if (neutral > 0) parts.push(`${neutral} Neut`);
  if (derelicts > 0) parts.push(`${derelicts} Derelict`);
  if (rocks > 0) parts.push(`${rocks} Rock`);
  if (parts.length === 0) return null;

  return {
    allies,
    hostiles,
    neutral,
    derelicts,
    rocks,
    summary: `Bubble: ${parts.join(" · ")}`,
  };
}

export type SpaceInterceptAdvisoryKind = "overshoot" | "opening" | "weak_band";

export interface SpaceInterceptAdvisory {
  kind: SpaceInterceptAdvisoryKind;
  label: string;
  /** The guidance order that answers it. */
  order?: SpaceLockGuidance;
}

/** The two guidance orders that steer against the lock in an encounter (Q-53-15). */
export type SpaceLockGuidance = "intercept" | "match";

/** Whether the server takes an order now, and the line with which it would refuse. */
export interface SpaceOrderGate {
  can: boolean;
  why: string | null;
}

/** Reads the gates of both orders from the `bridge` of a frame. What no frame allows is shut. */
export function readGuidanceGates(
  bridge: Record<string, unknown> | null | undefined,
): Record<SpaceLockGuidance, SpaceOrderGate> {
  const gate = (order: SpaceLockGuidance): SpaceOrderGate => {
    const why = bridge?.[`${order}_blocked_text`];
    return { can: bridge?.[`can_${order}`] === true, why: typeof why === "string" ? why : null };
  };
  return { intercept: gate("intercept"), match: gate("match") };
}

/**
 * Evaluates live range-rate and 5-band strike-aspect tactical advice against the active
 * space target lock: warns on close-range overshoot (`>= 150 m/s` within `15 km`), warns
 * when target is opening (`<= -25 m/s`), or highlights exposed `rear` / `top` weak hull bands.
 * The first two name the guidance order that answers them (B-007, Q-53-15).
 */
export function evaluateSpaceInterceptAdvisory(
  snap: SpaceFireSnapshot,
  lockedClosingMps?: number | null,
  lockedIsNonThreat = false,
): SpaceInterceptAdvisory | null {
  const hasLock = Boolean(snap.lock || snap.lockId);
  if (!hasLock) return null;

  const rangeM = snap.lock?.rangeM ?? null;
  if (
    typeof lockedClosingMps === "number" &&
    Number.isFinite(lockedClosingMps) &&
    lockedClosingMps >= 150 &&
    rangeM !== null &&
    rangeM <= 15_000
  ) {
    return {
      kind: "overshoot",
      label: `Overshoot Risk (+${Math.round(lockedClosingMps)} m/s)`,
      order: "match",
    };
  }
  if (
    typeof lockedClosingMps === "number" &&
    Number.isFinite(lockedClosingMps) &&
    lockedClosingMps <= -25
  ) {
    return {
      kind: "opening",
      label: `Target Opening (${Math.round(lockedClosingMps)} m/s)`,
      order: "intercept",
    };
  }
  if (!lockedIsNonThreat) {
    const facet = (snap.lock?.facet ?? "").trim().toLowerCase();
    if (facet === "rear" || facet === "top") {
      return {
        kind: "weak_band",
        label: facet === "rear" ? "Weak Band: Rear" : "Weak Band: Top",
      };
    }
  }
  return null;
}

export interface SpaceEmconAdvisory {
  kind: "sensors_cold" | "hot_signature";
  label: string;
  actionLabel: string;
  actionCommand: string;
}

/**
 * Flags EMCON sensor posture mismatches during naval operations: warns when fighting or under
 * torpedo attack while in stealth (`ghost` / `passive`) EMCON, or when broadcasting `combat`
 * emissions in a clear bubble with no hostiles or lock.
 */
export function evaluateSpaceEmconAdvisory(
  snap: SpaceFireSnapshot,
  hostileCount: number,
  incomingTorpedoCount: number,
  lockedIsNonThreat = false,
): SpaceEmconAdvisory | null {
  const mode = (snap.emcon || "standard").trim().toLowerCase();
  const inCombat = hostileCount > 0 || incomingTorpedoCount > 0;
  if ((mode === "ghost" || mode === "passive") && inCombat) {
    return {
      kind: "sensors_cold",
      label: "Stealth Emcon in Combat",
      actionLabel: "Combat Sensors",
      actionCommand: "+helm/emcon combat",
    };
  }
  const hasThreatLock = Boolean(snap.lock || snap.lockId) && !lockedIsNonThreat;
  if (mode === "combat" && !inCombat && !hasThreatLock) {
    return {
      kind: "hot_signature",
      label: "High Radar Signature",
      actionLabel: "Standard Emcon",
      actionCommand: "+helm/emcon standard",
    };
  }
  return null;
}

export type OrbitalRadarBlipKind =
  | "hostile"
  | "friendly"
  | "derelict"
  | "rock"
  | "neutral"
  | "torpedo_in"
  | "torpedo_out";

export interface OrbitalRadarBlipPlot {
  id: string;
  label: string;
  x: number;
  y: number;
  vxPx: number | null;
  vyPx: number | null;
  targetX: number | null;
  targetY: number | null;
  kind: OrbitalRadarBlipKind;
  locked: boolean;
  clamped?: boolean;
  deltaZKm?: number | null;
  command: string | null;
}

export interface OrbitalBallisticLeadPip {
  x: number;
  y: number;
  bearingDeg: number;
  pitchDeg: number;
  flightSec: number;
  command: string;
}

export interface OrbitalRadarPlot {
  rangeKm: number;
  pdcRangeKm: number;
  pdcRadiusPx: number | null;
  pdcAlert: boolean;
  hostileCount: number;
  derelictCount: number;
  incomingTorpedoCount: number;
  minIncomingTorpedoTtiS: number | null;
  outgoingTorpedoCount: number;
  minOutgoingTorpedoTtiS: number | null;
  shipYawDeg: number;
  ownVelTip: { x: number; y: number } | null;
  ownAccelTip: { x: number; y: number } | null;
  ownBurnG: number | null;
  lockedBlip: { x: number; y: number; kind: OrbitalRadarBlipKind } | null;
  lockedInPdc: boolean;
  leadPip: OrbitalBallisticLeadPip | null;
  spinalConePoints: string;
  spinalOnBore: boolean;
  blips: OrbitalRadarBlipPlot[];
}

/** Returns the shortest positive ballistic slug/salvo flight time (ms) among mounts (preferring ready mounts). */
export function pickBestBallisticFlightMs(
  mounts: readonly SpaceMountRow[] | null | undefined,
): number | null {
  if (!mounts || mounts.length === 0) return null;
  let bestReady: number | null = null;
  let bestAny: number | null = null;
  for (const m of mounts) {
    if (typeof m.flightMs !== "number" || !Number.isFinite(m.flightMs) || m.flightMs <= 0) continue;
    if (m.state === "down" || m.state === "empty" || (m.rounds !== null && m.rounds <= 0)) continue;
    if (bestAny === null || m.flightMs < bestAny) bestAny = m.flightMs;
    if (m.state === "ready" && (bestReady === null || m.flightMs < bestReady)) bestReady = m.flightMs;
  }
  return bestReady ?? bestAny;
}

/**
 * Projects live `space.holotank` contacts, asteroids, PDC envelope, relative velocity vectors,
 * ballistic railgun lead pip, and inbound/outbound torpedoes into a 180x180 SVG orbital tactical
 * radar plot centered on the player's hull with optional zoom magnification (`0.5x`–`4x`).
 */
export function computeOrbitalRadarPlot(
  holotankData: unknown,
  lockId?: string | null,
  shipYawDeg?: number | null,
  zoom = 1,
  leadFlightMs?: number | null,
): OrbitalRadarPlot | null {
  const root = asObj(holotankData);
  if (!root || root["refused"] === true || root["closed"] === true) return null;
  const contactsArr = Array.isArray(root["contacts"]) ? root["contacts"] : [];
  const torpsArr = Array.isArray(root["torpedoes"]) ? root["torpedoes"] : [];
  const clusterObj = asObj(root["cluster"]);
  const rocksArr = Array.isArray(root["rocks"])
    ? root["rocks"]
    : clusterObj && Array.isArray(clusterObj["rocks"])
      ? clusterObj["rocks"]
      : [];
  if (contactsArr.length === 0 && torpsArr.length === 0 && rocksArr.length === 0) return null;

  const clampedZoom = typeof zoom === "number" && Number.isFinite(zoom) ? Math.max(0.5, Math.min(4, zoom)) : 1;
  const rawRangeKm =
    typeof root["range_km"] === "number" && Number.isFinite(root["range_km"]) && root["range_km"] > 0
      ? root["range_km"]
      : 250;
  const rangeKm = Math.max(1, Math.round(rawRangeKm / clampedZoom));
  const pdcRangeKm =
    typeof root["pdc_range_km"] === "number" && Number.isFinite(root["pdc_range_km"]) && root["pdc_range_km"] > 0.05
      ? root["pdc_range_km"]
      : 0;

  let obsX = 0;
  let obsY = 0;
  let obsZ = 0;
  let obsVx = 0;
  let obsVy = 0;
  let obsVz = 0;
  let obsAx = 0;
  let obsAy = 0;
  let obsAz = 0;
  for (const raw of contactsArr) {
    const rec = asObj(raw);
    if (rec?.["you"] === true) {
      obsX = typeof rec["x_km"] === "number" && Number.isFinite(rec["x_km"]) ? rec["x_km"] : 0;
      obsY = typeof rec["y_km"] === "number" && Number.isFinite(rec["y_km"]) ? rec["y_km"] : 0;
      obsZ = typeof rec["z_km"] === "number" && Number.isFinite(rec["z_km"]) ? rec["z_km"] : 0;
      obsVx = typeof rec["vx_kms"] === "number" && Number.isFinite(rec["vx_kms"]) ? rec["vx_kms"] : 0;
      obsVy = typeof rec["vy_kms"] === "number" && Number.isFinite(rec["vy_kms"]) ? rec["vy_kms"] : 0;
      obsVz = typeof rec["vz_kms"] === "number" && Number.isFinite(rec["vz_kms"]) ? rec["vz_kms"] : 0;
      obsAx = typeof rec["ax_mps2"] === "number" && Number.isFinite(rec["ax_mps2"]) ? rec["ax_mps2"] : 0;
      obsAy = typeof rec["ay_mps2"] === "number" && Number.isFinite(rec["ay_mps2"]) ? rec["ay_mps2"] : 0;
      obsAz = typeof rec["az_mps2"] === "number" && Number.isFinite(rec["az_mps2"]) ? rec["az_mps2"] : 0;
      break;
    }
  }

  const lockNorm = (
    lockId ??
    (typeof root["lock"] === "string" ? root["lock"] : typeof root["locked_id"] === "string" ? root["locked_id"] : "")
  )
    .trim()
    .toLowerCase();

  const MAX_R = 78;
  const project = (dxKm: number, dyKm: number): [number, number, boolean] => {
    // Bubble +x = bearing 0° (up, -SVG y), +y = bearing 90° (right, +SVG x)
    let nx = dyKm / rangeKm;
    let ny = -dxKm / rangeKm;
    const mag = Math.hypot(nx, ny);
    const clamped = mag > 0.96;
    if (clamped) {
      nx = (nx / mag) * 0.96;
      ny = (ny / mag) * 0.96;
    }
    return [Number((90 + nx * MAX_R).toFixed(1)), Number((90 + ny * MAX_R).toFixed(1)), clamped];
  };

  const blips: OrbitalRadarBlipPlot[] = [];
  let lockedBlip: { x: number; y: number; kind: OrbitalRadarBlipKind } | null = null;
  let lockedIsNonThreat = false;
  let lockedInPdc = false;
  let leadPip: OrbitalBallisticLeadPip | null = null;
  let pdcAlert = false;
  let hostileCount = 0;
  let derelictCount = 0;
  let incomingTorpedoCount = 0;
  let minIncomingTorpedoTtiS: number | null = null;
  let outgoingTorpedoCount = 0;
  let minOutgoingTorpedoTtiS: number | null = null;
  const seenIds = new Set<string>();
  const seenTorpedoIds = new Set<string>();

  for (const raw of contactsArr) {
    const rec = asObj(raw);
    if (!rec || rec["you"] === true) continue;
    const id =
      typeof rec["id"] === "string"
        ? rec["id"].trim()
        : typeof rec["designator"] === "string"
          ? rec["designator"].trim()
          : "";
    if (!id) continue;
    const dx = (typeof rec["x_km"] === "number" && Number.isFinite(rec["x_km"]) ? rec["x_km"] : 0) - obsX;
    const dy = (typeof rec["y_km"] === "number" && Number.isFinite(rec["y_km"]) ? rec["y_km"] : 0) - obsY;
    const dz = (typeof rec["z_km"] === "number" && Number.isFinite(rec["z_km"]) ? rec["z_km"] : 0) - obsZ;
    const [x, y, clamped] = project(dx, dy);
    const rawKind = typeof rec["kind"] === "string" ? rec["kind"].trim().toLowerCase() : "ship";
    const rel = readHolotankRelation(rec) || "neutral";
    const label =
      typeof rec["label"] === "string" && rec["label"].trim().length > 0
        ? rec["label"].trim()
        : typeof rec["name"] === "string" && rec["name"].trim().length > 0
          ? rec["name"].trim()
          : id;
    const isTorp = rec["torpedo"] === true || rawKind === "torpedo" || rawKind === "missile";
    if (isTorp) {
      const torpKey = id.toLowerCase();
      if (seenTorpedoIds.has(torpKey)) continue;
      seenTorpedoIds.add(torpKey);
    }
    const isHostile = rec["hostile"] === true || rel === "hostile" || rel === "enemy";
    const isFriendly = isFriendlyHolotankRecord(rec, rel);
    const isRock = rawKind === "rock" || rawKind === "asteroid";
    const isDerelict =
      rawKind === "derelict" || rec["derelict"] === true || rec["disabled"] === true;
    const kind: OrbitalRadarBlipKind = isTorp
      ? isOutboundTorpedoRecord(rec, obsX, obsY, obsZ)
        ? "torpedo_out"
        : "torpedo_in"
      : isDerelict
        ? "derelict"
        : isRock
          ? "rock"
          : isHostile
            ? "hostile"
            : isFriendly
              ? "friendly"
              : "neutral";
    if (kind === "hostile") {
      hostileCount += 1;
    } else if (kind === "derelict") {
      derelictCount += 1;
    }
    if (kind === "torpedo_in") {
      incomingTorpedoCount += 1;
      const rawTti = rec["tti_s"];
      if (typeof rawTti === "number" && Number.isFinite(rawTti) && rawTti >= 0) {
        const tti = Math.round(rawTti);
        if (minIncomingTorpedoTtiS === null || tti < minIncomingTorpedoTtiS) {
          minIncomingTorpedoTtiS = tti;
        }
      }
      if (pdcRangeKm > 0 && Math.hypot(dx, dy, dz) <= pdcRangeKm) {
        pdcAlert = true;
      }
    } else if (kind === "torpedo_out") {
      outgoingTorpedoCount += 1;
      const rawTti = rec["tti_s"];
      if (typeof rawTti === "number" && Number.isFinite(rawTti) && rawTti >= 0) {
        const tti = Math.round(rawTti);
        if (minOutgoingTorpedoTtiS === null || tti < minOutgoingTorpedoTtiS) {
          minOutgoingTorpedoTtiS = tti;
        }
      }
    }
    const locked =
      !isTorp &&
      (lockNorm.length > 0 ? id.toLowerCase() === lockNorm : rec["locked"] === true);
    if (locked) {
      lockedBlip = { x, y, kind };
      // Review B-07: Only hostile contacts are fireable threats; neutral/unknown contacts are non-threats.
      lockedIsNonThreat = isRock || kind === "friendly" || kind === "derelict" || kind === "neutral";
      if (!lockedIsNonThreat && pdcRangeKm > 0) {
        const distKm = Math.hypot(dx, dy, dz);
        if (distKm > 0.001 && distKm <= pdcRangeKm) {
          lockedInPdc = true;
        }
      }
    }
    let vxPx: number | null = null;
    let vyPx: number | null = null;
    if (!isTorp && !isRock) {
      const rvx = (typeof rec["vx_kms"] === "number" && Number.isFinite(rec["vx_kms"]) ? rec["vx_kms"] : 0) - obsVx;
      const rvy = (typeof rec["vy_kms"] === "number" && Number.isFinite(rec["vy_kms"]) ? rec["vy_kms"] : 0) - obsVy;
      const rvz = (typeof rec["vz_kms"] === "number" && Number.isFinite(rec["vz_kms"]) ? rec["vz_kms"] : 0) - obsVz;
      const vMag = Math.hypot(rvx, rvy);
      if (vMag > 0.005) {
        const lenPx = Math.min(16, Math.max(6, Math.log10(1 + vMag * 20) * 11));
        vxPx = Number((x + (rvy / vMag) * lenPx).toFixed(1));
        vyPx = Number((y - (rvx / vMag) * lenPx).toFixed(1));
      }
      if (
        locked &&
        kind === "hostile" &&
        typeof leadFlightMs === "number" &&
        Number.isFinite(leadFlightMs) &&
        leadFlightMs > 0
      ) {
        const tSec = Math.max(0.1, Math.min(60, leadFlightMs / 1000));
        const shiftX = rvx * tSec;
        const shiftY = rvy * tSec;
        const shiftZ = rvz * tSec;
        if (Math.hypot(shiftX, shiftY, shiftZ) >= 0.3) {
          const leadXKm = dx + shiftX;
          const leadYKm = dy + shiftY;
          const leadZKm = dz + shiftZ;
          const [lx, ly] = project(leadXKm, leadYKm);
          const aim = computeBearingPitchDeg(leadXKm, leadYKm, leadZKm);
          if (aim) {
            leadPip = {
              x: lx,
              y: ly,
              bearingDeg: aim.bearingDeg,
              pitchDeg: aim.pitchDeg,
              flightSec: Number(tSec.toFixed(1)),
              command: buildAttitudeSlewCommand(aim.bearingDeg, aim.pitchDeg),
            };
          }
        }
      }
    }
    let targetX: number | null = kind === "torpedo_in" ? 90 : null;
    let targetY: number | null = kind === "torpedo_in" ? 90 : null;
    if (
      isTorp &&
      typeof rec["target_x_km"] === "number" &&
      typeof rec["target_y_km"] === "number" &&
      Number.isFinite(rec["target_x_km"]) &&
      Number.isFinite(rec["target_y_km"])
    ) {
      const [txPx, tyPx] = project(rec["target_x_km"] - obsX, rec["target_y_km"] - obsY);
      targetX = txPx;
      targetY = tyPx;
    }
    seenIds.add(id.toLowerCase());
    blips.push({
      id,
      label,
      x,
      y,
      vxPx,
      vyPx,
      targetX,
      targetY,
      kind,
      locked,
      ...(clamped ? { clamped: true } : {}),
      deltaZKm: !isTorp && !isRock ? Number(dz.toFixed(1)) : null,
      command: isTorp ? null : isRock ? `+helm/approach ${id}` : `+tac/lock ${id}`,
    });
  }

  for (const raw of rocksArr) {
    const rk = asObj(raw);
    if (!rk) continue;
    const id =
      typeof rk["id"] === "string"
        ? rk["id"].trim()
        : typeof rk["letter"] === "string"
          ? rk["letter"].trim()
          : "";
    if (!id || seenIds.has(id.toLowerCase())) continue;
    const dx = (typeof rk["x_km"] === "number" && Number.isFinite(rk["x_km"]) ? rk["x_km"] : 0) - obsX;
    const dy = (typeof rk["y_km"] === "number" && Number.isFinite(rk["y_km"]) ? rk["y_km"] : 0) - obsY;
    const [x, y, clamped] = project(dx, dy);
    const label = typeof rk["label"] === "string" && rk["label"].trim().length > 0 ? rk["label"].trim() : `Rock ${id}`;
    seenIds.add(id.toLowerCase());
    blips.push({
      id,
      label,
      x,
      y,
      vxPx: null,
      vyPx: null,
      targetX: null,
      targetY: null,
      kind: "rock",
      locked: false,
      ...(clamped ? { clamped: true } : {}),
      command: `+helm/approach ${id}`,
    });
  }

  for (let i = 0; i < torpsArr.length; i += 1) {
    const tp = asObj(torpsArr[i]);
    if (!tp) continue;
    const tid = typeof tp["id"] === "string" || typeof tp["id"] === "number" ? String(tp["id"]).trim() : String(i);
    if (seenTorpedoIds.has(tid.toLowerCase())) continue;
    seenTorpedoIds.add(tid.toLowerCase());
    const tx = typeof tp["x_km"] === "number" && Number.isFinite(tp["x_km"]) ? tp["x_km"] : 0;
    const ty = typeof tp["y_km"] === "number" && Number.isFinite(tp["y_km"]) ? tp["y_km"] : 0;
    const tz = typeof tp["z_km"] === "number" && Number.isFinite(tp["z_km"]) ? tp["z_km"] : obsZ;
    const hasTgt =
      typeof tp["target_x_km"] === "number" &&
      typeof tp["target_y_km"] === "number" &&
      Number.isFinite(tp["target_x_km"]) &&
      Number.isFinite(tp["target_y_km"]);
    const ttz = typeof tp["target_z_km"] === "number" && Number.isFinite(tp["target_z_km"]) ? tp["target_z_km"] : obsZ;
    const isOutbound = isOutboundTorpedoRecord(tp, obsX, obsY, obsZ);
    const dx = tx - obsX;
    const dy = ty - obsY;
    const dz = tz - obsZ;
    if (!isOutbound) {
      incomingTorpedoCount += 1;
      const rawTti = tp["tti_s"];
      if (typeof rawTti === "number" && Number.isFinite(rawTti) && rawTti >= 0) {
        const tti = Math.round(rawTti);
        if (minIncomingTorpedoTtiS === null || tti < minIncomingTorpedoTtiS) {
          minIncomingTorpedoTtiS = tti;
        }
      }
      if (pdcRangeKm > 0 && Math.hypot(dx, dy, dz) <= pdcRangeKm) {
        pdcAlert = true;
      }
    } else {
      outgoingTorpedoCount += 1;
      const rawTti = tp["tti_s"];
      if (typeof rawTti === "number" && Number.isFinite(rawTti) && rawTti >= 0) {
        const tti = Math.round(rawTti);
        if (minOutgoingTorpedoTtiS === null || tti < minOutgoingTorpedoTtiS) {
          minOutgoingTorpedoTtiS = tti;
        }
      }
    }
    const [x, y] = project(dx, dy);
    let targetX: number | null = isOutbound ? null : 90;
    let targetY: number | null = isOutbound ? null : 90;
    if (hasTgt) {
      const [txPx, tyPx] = project((tp["target_x_km"] as number) - obsX, (tp["target_y_km"] as number) - obsY);
      targetX = txPx;
      targetY = tyPx;
    }
    blips.push({
      id: `torp.${tid}`,
      label: `Torp ${tid}`,
      x,
      y,
      vxPx: null,
      vyPx: null,
      targetX,
      targetY,
      kind: isOutbound ? "torpedo_out" : "torpedo_in",
      locked: false,
      command: null,
    });
  }

  const pdcRadiusPx =
    pdcRangeKm > 0
      ? Number(Math.max(10, Math.min(MAX_R, (pdcRangeKm / rangeKm) * MAX_R)).toFixed(1))
      : null;

  const ownVMag = Math.hypot(obsVx, obsVy);
  const ownVelTip =
    ownVMag > 0.005
      ? (() => {
          const lenPx = Math.min(26, Math.max(12, Math.log10(1 + ownVMag * 20) * 18));
          return {
            x: Number((90 + (obsVy / ownVMag) * lenPx).toFixed(1)),
            y: Number((90 - (obsVx / ownVMag) * lenPx).toFixed(1)),
          };
        })()
      : null;

  const ownAMag3d = Math.hypot(obsAx, obsAy, obsAz);
  const ownBurnG = ownAMag3d >= 0.5 ? Number((ownAMag3d / 9.80665).toFixed(1)) : null;
  const ownAPlanar = Math.hypot(obsAx, obsAy);
  const ownAccelTip =
    ownAPlanar >= 0.5
      ? (() => {
          const lenPx = Math.min(28, Math.max(12, Math.log10(1 + ownAPlanar) * 16));
          return {
            x: Number((90 + (obsAy / ownAPlanar) * lenPx).toFixed(1)),
            y: Number((90 - (obsAx / ownAPlanar) * lenPx).toFixed(1)),
          };
        })()
      : null;

  const normYawDeg =
    typeof shipYawDeg === "number" && Number.isFinite(shipYawDeg)
      ? ((Math.round(shipYawDeg) % 360) + 360) % 360
      : 0;
  const leftConeRad = ((normYawDeg - 6) * Math.PI) / 180;
  const rightConeRad = ((normYawDeg + 6) * Math.PI) / 180;
  const coneX1 = (90 + Math.sin(leftConeRad) * MAX_R).toFixed(1);
  const coneY1 = (90 - Math.cos(leftConeRad) * MAX_R).toFixed(1);
  const coneX2 = (90 + Math.sin(rightConeRad) * MAX_R).toFixed(1);
  const coneY2 = (90 - Math.cos(rightConeRad) * MAX_R).toFixed(1);
  const spinalConePoints = `90,90 ${coneX1},${coneY1} ${coneX2},${coneY2}`;
  let spinalOnBore = false;
  if (lockedBlip !== null && !lockedIsNonThreat) {
    const ldx = lockedBlip.x - 90;
    const ldy = -(lockedBlip.y - 90);
    if (Math.hypot(ldx, ldy) > 0.5) {
      const lockBrg = ((Math.atan2(ldx, ldy) * 180) / Math.PI + 360) % 360;
      const diff = Math.abs((((lockBrg - normYawDeg + 540) % 360) + 360) % 360 - 180);
      spinalOnBore = diff <= 6;
    }
  }

  return {
    rangeKm,
    pdcRangeKm,
    pdcRadiusPx,
    pdcAlert,
    hostileCount,
    derelictCount,
    incomingTorpedoCount,
    minIncomingTorpedoTtiS,
    outgoingTorpedoCount,
    minOutgoingTorpedoTtiS,
    shipYawDeg: normYawDeg,
    ownVelTip,
    ownAccelTip,
    ownBurnG,
    lockedBlip,
    lockedInPdc,
    leadPip,
    spinalConePoints,
    spinalOnBore,
    blips,
  };
}

/** The count of the player's own fight, from the combat rows and from nothing else. */
export interface SpaceCombatTally {
  /** Laser shots and railgun rounds. */
  fired: number;
  /** Torpedo salvos. */
  salvos: number;
  hits: number;
  /** Torpedoes that the ship stopped. */
  stopped: number;
  /** Ships that a shot of the player's own ship put out of the fight. */
  disabled: number;
  /** Hits on the player's own ship. */
  taken: number;
  summary: string;
}

/**
 * Review B-52: adds one row to the totals, which outlast the 24-event ring. A laser shot lands at once,
 * so its hit row is also the row of its launch.
 */
export function accumulateSpaceCombatTally(
  prev: SpaceCombatTally | null,
  row: SpaceCombatRow,
): SpaceCombatTally | null {
  const sum = { ...(prev ?? { fired: 0, salvos: 0, hits: 0, stopped: 0, disabled: 0, taken: 0 }) };
  const mine = row.shooter?.you === true;
  if (row.kind === "intercept" && row.stoppedBy) sum.stopped += row.count;
  else if (row.kind === "hit" && row.target?.you) sum.taken += row.count;
  else if (row.kind === "hit" && mine) {
    sum.hits += row.count;
    if (row.arm === "laser") sum.fired += row.count;
  } else if (row.kind === "launch" && mine) {
    if (row.arm === "torpedo") sum.salvos += 1;
    else sum.fired += row.count;
  } else if (row.kind === "disabled" && mine && !row.target?.you) sum.disabled += 1;
  else return prev;
  const parts: [number, string][] = [
    [sum.fired, "Fired"],
    [sum.salvos, sum.salvos === 1 ? "Salvo" : "Salvos"],
    [sum.hits, sum.hits === 1 ? "Hit" : "Hits"],
    [sum.stopped, "Stopped"],
    [sum.disabled, "Disabled"],
    [sum.taken, "Taken"],
  ];
  const summary = parts.flatMap(([n, word]) => (n > 0 ? [`${n} ${word}`] : [])).join(" · ");
  return { ...sum, summary };
}

export interface SpaceCenterReticleState {
  tone: "danger" | "aligned" | "caution" | "nominal";
  label: string;
}

/**
 * Evaluates the 3D Orbital Flight center boresight reticle state (`Incoming Torp`,
 * `Spinal On Bore`, `Slew 14°`, `Off-Bore`, or `Hdg 090° · 120 m/s`), matching Unity's
 * `TacSimTacticalBrackets.SyncSpaceCenterReticle`.
 */
export function evaluateSpaceCenterReticle(
  snap: SpaceFireSnapshot,
  lockedAim: { bearingDeg: number; pitchDeg: number } | null,
  torpThreat: {
    count?: number;
    inPdcCount: number;
    minTtiS: number | null;
    nearestInboundKm?: number | null;
    outboundCount?: number;
    minOutboundTtiS?: number | null;
  },
  ownBurnG?: number | null,
  lockedClosingMps?: number | null,
  lockedDeltaZKm?: number | null,
  lockedBurnBadge?: string | null,
  pdcRangeKm?: number | null,
  nearestHostile?: { label: string; rangeKm: number | null } | null,
  lockedIsNonThreat = false,
  lockedNonThreatRole?: "derelict" | "friendly" | "neutral" | null,
): SpaceCenterReticleState | null {
  if (isSpaceHullDisabled(snap)) {
    return {
      tone: "danger",
      label: "Hull Wrecked · Systems Offline",
    };
  }
  if (torpThreat.inPdcCount > 0) {
    const pdcNorm = (snap.pdcMode ?? "").trim().toUpperCase();
    const pdcStr =
      pdcNorm === "MAN" || pdcNorm === "MANUAL"
        ? " · PDC Manual!"
        : pdcNorm === "AUTO"
          ? " · PDC Auto"
          : "";
    const distStr =
      typeof torpThreat.nearestInboundKm === "number" &&
      Number.isFinite(torpThreat.nearestInboundKm) &&
      torpThreat.nearestInboundKm > 0.05
        ? ` · ${torpThreat.nearestInboundKm.toFixed(1)} km`
        : "";
    return {
      tone: "danger",
      label:
        torpThreat.minTtiS !== null
          ? `Incoming Torp (T-${torpThreat.minTtiS}s)!${pdcStr}${distStr}`
          : `Incoming Torpedo Alert!${pdcStr}${distStr}`,
    };
  }
  const heatPct =
    snap.heatPermille !== null && Number.isFinite(snap.heatPermille) && snap.heatPermille >= 850
      ? Math.max(0, Math.min(100, Math.round(snap.heatPermille / 10)))
      : 0;
  const heatStr = heatPct >= 85 ? ` · Heat ${heatPct}%!` : "";
  const zeroDv = snap.deltaVMps !== null && Number.isFinite(snap.deltaVMps) && snap.deltaVMps <= 0;
  const lowDv =
    snap.deltaVMps !== null && Number.isFinite(snap.deltaVMps) && snap.deltaVMps > 0 && snap.deltaVMps < 100;
  const dvStr = zeroDv ? " · 0 dV!" : lowDv ? " · Low dV!" : "";
  const longRangeTorpCount =
    typeof torpThreat.count === "number" && Number.isFinite(torpThreat.count) ? torpThreat.count : 0;
  const inboundTorpCue =
    longRangeTorpCount > 0
      ? ` · ${longRangeTorpCount} In${torpThreat.minTtiS !== null ? ` T-${torpThreat.minTtiS}s` : ""}`
      : "";
  const emconLow = (snap.emcon ?? "").trim().toLowerCase();
  const emconStr =
    emconLow === "ghost"
      ? " · Ghost"
      : emconLow === "passive"
        ? " · Passive"
        : emconLow === "silent" || emconLow === "quiet"
          ? " · Silent"
          : "";
  const salvoStr =
    typeof torpThreat.outboundCount === "number" && torpThreat.outboundCount > 0
      ? ` · ${torpThreat.outboundCount} ${torpThreat.outboundCount === 1 ? "Salvo" : "Salvos"}${typeof torpThreat.minOutboundTtiS === "number" && Number.isFinite(torpThreat.minOutboundTtiS) ? ` T-${torpThreat.minOutboundTtiS}s` : ""}`
      : "";
  if ((snap.lock !== null || snap.lockId !== null) && lockedAim !== null && snap.yawDeg !== null && snap.pitchDeg !== null) {
    const offDeg = computeProgradeAngleDeg(
      snap.yawDeg,
      snap.pitchDeg,
      lockedAim.bearingDeg,
      lockedAim.pitchDeg,
    );
    const rngM = snap.lock?.rangeM ?? 0;
    const rngStr = rngM > 0 ? (rngM >= 1000 ? ` · ${(rngM / 1000).toFixed(1)} km` : ` · ${rngM} m`) : "";
    let closeStr = "";
    if (
      typeof lockedClosingMps === "number" &&
      Number.isFinite(lockedClosingMps) &&
      Math.abs(lockedClosingMps) >= 5
    ) {
      const roundedClose = Math.round(lockedClosingMps);
      const eta = roundedClose > 5 && rngM > 0 ? formatClosureEtaBadge(rngM, roundedClose) : null;
      const etaPart = eta ? ` (${eta})` : "";
      closeStr = ` · ${roundedClose > 0 ? `+${roundedClose}` : roundedClose} m/s${etaPart}`;
    }
    const altBadge = formatAltitudeDeltaBadge(lockedDeltaZKm);
    const altStr = altBadge ? ` · ${altBadge}` : "";
    const burnStr =
      typeof lockedBurnBadge === "string" && lockedBurnBadge.trim().length > 0
        ? ` · ${lockedBurnBadge.trim()}`
        : "";
    const nonThreatActive =
      lockedIsNonThreat ||
      lockedNonThreatRole === "derelict" ||
      lockedNonThreatRole === "friendly" ||
      lockedNonThreatRole === "neutral";
    const rawFacet = (snap.lock?.facet ?? "").trim().toLowerCase();
    const exposedStr = nonThreatActive
      ? ""
      : rawFacet === "rear" || rawFacet === "aft"
        ? " · [Aft]"
        : rawFacet === "top" || rawFacet === "dorsal"
          ? " · [Top]"
          : "";
    const pdcInStr =
      !nonThreatActive &&
      rngM > 0 &&
      typeof pdcRangeKm === "number" &&
      Number.isFinite(pdcRangeKm) &&
      pdcRangeKm > 0 &&
      rngM <= pdcRangeKm * 1000
        ? " · [In PDC]"
        : "";
    let cycleStr = "";
    if (snap.mounts.length > 0) {
      let hasOffensive = false;
      let hasDefLaser = false;
      let anyReady = false;
      let anyHot = false;
      let anyFar = false;
      let anyDown = false;
      let allDry = true;
      let minCycleMs = Number.POSITIVE_INFINITY;
      for (const m of snap.mounts) {
        if (m.family === "point_defence") continue;
        if (m.mode === "defense") {
          if (m.family === "laser") hasDefLaser = true;
          continue;
        }
        hasOffensive = true;
        const isEmpty = m.state === "empty" || m.rounds === 0;
        if (isEmpty) continue;
        allDry = false;
        if (m.state === "ready") {
          anyReady = true;
          break;
        }
        if (m.state === "cycling" && m.readyInMs > 0 && m.readyInMs < minCycleMs) {
          minCycleMs = m.readyInMs;
        } else if (m.state === "too_hot") {
          anyHot = true;
        } else if (m.state === "past_reach") {
          anyFar = true;
        } else if (m.state === "down") {
          anyDown = true;
        }
      }
      if (hasOffensive && !anyReady) {
        if (Number.isFinite(minCycleMs)) {
          cycleStr = ` · Cycle ${(minCycleMs / 1000).toFixed(1)}s`;
        } else if (anyHot) {
          cycleStr = " · Wpn Hot";
        } else if (anyFar && !nonThreatActive) {
          cycleStr = " · Past Reach";
        } else if (allDry) {
          cycleStr = " · Wpn Dry";
        } else if (anyDown) {
          cycleStr = " · Wpn Down";
        }
      } else if (!hasOffensive && hasDefLaser && !nonThreatActive) {
        cycleStr = " · Def Screen";
      }
    }
    const baseTone: SpaceCenterReticleState["tone"] =
      offDeg <= 5 ? "aligned" : offDeg <= 20 ? (nonThreatActive ? "nominal" : "caution") : "nominal";
    const tone: SpaceCenterReticleState["tone"] =
      heatPct >= 95 || zeroDv || longRangeTorpCount > 0
        ? "danger"
        : (heatPct >= 85 || lowDv) && baseTone === "nominal"
          ? "caution"
          : baseTone;
    if (nonThreatActive) {
      const roleWord =
        lockedNonThreatRole === "friendly"
          ? "Ally"
          : lockedNonThreatRole === "derelict"
            ? "Hulk"
            : lockedNonThreatRole === "neutral"
              ? "Neutral"
              : "Safe";
      const leadPrefix = offDeg <= 5 ? `Aligned ${roleWord}` : `${roleWord} ${offDeg}°`;
      return {
        tone,
        label: `${leadPrefix}${rngStr}${closeStr}${altStr}${burnStr}${inboundTorpCue}${salvoStr}${cycleStr}${heatStr}${dvStr}${emconStr}`,
      };
    }
    if (offDeg <= 5) {
      return { tone, label: `Spinal On Bore${rngStr}${closeStr}${altStr}${burnStr}${exposedStr}${pdcInStr}${inboundTorpCue}${salvoStr}${cycleStr}${heatStr}${dvStr}${emconStr}` };
    }
    if (offDeg <= 20) {
      return { tone, label: `Slew ${offDeg}°${rngStr}${closeStr}${altStr}${burnStr}${exposedStr}${pdcInStr}${inboundTorpCue}${salvoStr}${cycleStr}${heatStr}${dvStr}${emconStr}` };
    }
    return { tone, label: `Off-Bore ${offDeg}°${rngStr}${closeStr}${altStr}${burnStr}${exposedStr}${pdcInStr}${inboundTorpCue}${salvoStr}${cycleStr}${heatStr}${dvStr}${emconStr}` };
  }
  if (snap.yawDeg !== null || snap.speedMps !== null) {
    const hdg = snap.yawDeg !== null ? String(snap.yawDeg).padStart(3, "0") : "---";
    const spd = snap.speedMps !== null ? `${snap.speedMps} m/s` : "0 m/s";
    const burnStr =
      typeof ownBurnG === "number" && Number.isFinite(ownBurnG) && ownBurnG >= 0.1
        ? ` · ${ownBurnG.toFixed(1)}G`
        : "";
    const torpCue = inboundTorpCue;
    let foeCue = "";
    if (!torpCue && nearestHostile && nearestHostile.label.trim().length > 0) {
      const distTxt =
        typeof nearestHostile.rangeKm === "number" && Number.isFinite(nearestHostile.rangeKm)
          ? nearestHostile.rangeKm >= 1
            ? ` ${nearestHostile.rangeKm.toFixed(1)} km`
            : ` ${Math.round(nearestHostile.rangeKm * 1000)} m`
          : "";
      foeCue = ` · Foe ${nearestHostile.label.trim()}${distTxt} [Tab]`;
    }
    const tone: SpaceCenterReticleState["tone"] =
      heatPct >= 95 || zeroDv || longRangeTorpCount > 0
        ? "danger"
        : heatPct >= 85 || lowDv || foeCue.length > 0
          ? "caution"
          : "nominal";
    return { tone, label: `Hdg ${hdg}° · ${spd}${burnStr}${torpCue}${foeCue}${heatStr}${dvStr}${emconStr}` };
  }
  return null;
}

/** Formats a shareable plain-text naval engagement after-action log for 1-click clipboard copy. */
export function formatSpaceEngagementReport(
  bubbleTitle: string | null | undefined,
  tally: SpaceCombatTally | null,
  events: readonly { tag: string; summary: string }[],
): string {
  const sector = bubbleTitle && bubbleTitle.trim().length > 0 ? ` (${bubbleTitle.trim()})` : "";
  const head = tally?.summary
    ? `Naval Engagement${sector} · ${tally.summary}`
    : `Naval Engagement${sector}`;
  const evParts = events
    .slice(0, 6)
    .filter((e) => e.summary.trim().length > 0)
    .map((e) => `[${e.tag || "TAC"}] ${e.summary.trim()}`);
  return evParts.length > 0 ? `${head} | ${evParts.join("; ")}` : head;
}

/** Formats 3D ecliptic vertical altitude delta (`▲8.0k` above, `▼4.5k` below) when `|dz| >= 1.0 km`. */
export function formatAltitudeDeltaBadge(deltaZKm: number | null | undefined): string | null {
  if (typeof deltaZKm !== "number" || !Number.isFinite(deltaZKm) || Math.abs(deltaZKm) < 1) {
    return null;
  }
  return `${deltaZKm > 0 ? "▲" : "▼"}${Math.abs(deltaZKm).toFixed(1)}k`;
}

export interface SpaceBurnEndurance {
  gLoad: number;
  burnSec: number | null;
  stopSec?: number;
  low: boolean;
  label: string;
}

/**
 * Computes live own-ship thrust G-load, remaining reaction-mass burn endurance (`dV / accel`),
 * and retro-stop time estimate (`speed / accel` when moving >= 20 m/s) from authoritative
 * `space.holotank` own acceleration (`ax/ay/az`), velocity (`vx/vy/vz`), and `space.cockpit` `delta_v_mps`.
 */
export function evaluateSpaceBurnEndurance(
  holotankData: unknown,
  deltaVMps: number | null | undefined,
  hullWrecked = false,
): SpaceBurnEndurance | null {
  if (hullWrecked) return null;
  if (typeof deltaVMps === "number" && Number.isFinite(deltaVMps) && deltaVMps <= 0) {
    return null;
  }
  const root = asObj(holotankData);
  if (!root) return null;
  const contactsArr = Array.isArray(root["contacts"]) ? root["contacts"] : [];
  let ax = 0;
  let ay = 0;
  let az = 0;
  let vx = 0;
  let vy = 0;
  let vz = 0;
  let found = false;
  for (const raw of contactsArr) {
    const rec = asObj(raw);
    if (rec?.["you"] === true) {
      ax = typeof rec["ax_mps2"] === "number" && Number.isFinite(rec["ax_mps2"]) ? rec["ax_mps2"] : 0;
      ay = typeof rec["ay_mps2"] === "number" && Number.isFinite(rec["ay_mps2"]) ? rec["ay_mps2"] : 0;
      az = typeof rec["az_mps2"] === "number" && Number.isFinite(rec["az_mps2"]) ? rec["az_mps2"] : 0;
      vx = typeof rec["vx_kms"] === "number" && Number.isFinite(rec["vx_kms"]) ? rec["vx_kms"] : 0;
      vy = typeof rec["vy_kms"] === "number" && Number.isFinite(rec["vy_kms"]) ? rec["vy_kms"] : 0;
      vz = typeof rec["vz_kms"] === "number" && Number.isFinite(rec["vz_kms"]) ? rec["vz_kms"] : 0;
      found = true;
      break;
    }
  }
  if (!found) return null;
  const accel = Math.hypot(ax, ay, az);
  if (accel < 0.5) return null;
  const gLoad = Number((accel / 9.80665).toFixed(1));
  const speedMps = Math.hypot(vx, vy, vz) * 1000;
  const stopSec = speedMps >= 20 ? Math.max(1, Math.round(speedMps / accel)) : null;
  const stopPart = stopSec !== null ? ` · Stop ~${stopSec}s` : "";
  if (typeof deltaVMps === "number" && Number.isFinite(deltaVMps) && deltaVMps > 0) {
    const burnSec = Math.max(1, Math.round(deltaVMps / accel));
    const low = burnSec <= 15 || (stopSec !== null && speedMps > deltaVMps);
    return {
      gLoad,
      burnSec,
      ...(stopSec !== null ? { stopSec } : {}),
      low,
      label: `Burn ${gLoad.toFixed(1)}G · ${burnSec}s dV${stopPart}`,
    };
  }
  return {
    gLoad,
    burnSec: null,
    ...(stopSec !== null ? { stopSec } : {}),
    low: false,
    label: `Burn ${gLoad.toFixed(1)}G${stopPart}`,
  };
}

export type SpaceEmconPosture = "ghost" | "passive" | "standard" | "combat";

const SPACE_EMCON_ORDER: readonly SpaceEmconPosture[] = ["ghost", "passive", "standard", "combat"];

/** Cycles canonical ship EMCON posture (`ghost -> passive -> standard -> combat -> ghost`). */
export function nextSpaceEmconPosture(current: string | null | undefined): SpaceEmconPosture {
  const raw = (current ?? "").trim().toLowerCase();
  // Review B-24: Server emits `"STD"` for standard emission posture.
  const norm = raw === "std" ? "standard" : raw;
  const idx = SPACE_EMCON_ORDER.indexOf(norm as SpaceEmconPosture);
  if (idx < 0) return "combat";
  return SPACE_EMCON_ORDER[(idx + 1) % SPACE_EMCON_ORDER.length]!;
}

export interface SpaceTorpedoInventorySummary {
  hasTubes: boolean;
  tubeCount: number;
  readyTubeCount: number;
  totalRounds: number | null;
  totalRoundsMax: number | null;
  isDry: boolean;
  isLow: boolean;
  isBlocked: boolean;
  statusSuffix: string | null;
  badgeLabel: string | null;
}

/** Summarizes total torpedo tube inventory across all `tubes` mounts for live salvo launch controls. */
export function summarizeTorpedoInventory(
  mounts: readonly SpaceMountRow[],
): SpaceTorpedoInventorySummary {
  let tubeCount = 0;
  let readyTubeCount = 0;
  let emptyTubeCount = 0;
  let hotTubeCount = 0;
  let farTubeCount = 0;
  let minCycle = Number.POSITIVE_INFINITY;
  let hasRounds = false;
  let totalRounds = 0;
  let totalRoundsMax = 0;

  for (const m of mounts) {
    if (m.family !== "tubes") continue;
    tubeCount += 1;
    if (m.state === "ready" && m.rounds !== 0) readyTubeCount += 1;
    else if (m.state === "empty" || m.rounds === 0) emptyTubeCount += 1;
    else if (m.state === "too_hot") hotTubeCount += 1;
    else if (m.state === "past_reach") farTubeCount += 1;
    else if (m.state === "cycling" && m.readyInMs > 0 && m.readyInMs < minCycle) {
      minCycle = m.readyInMs;
    }
    if (m.rounds !== null && Number.isFinite(m.rounds)) {
      hasRounds = true;
      totalRounds += Math.max(0, Math.round(m.rounds));
    }
    if (m.roundsMax !== null && Number.isFinite(m.roundsMax) && m.roundsMax > 0) {
      totalRoundsMax += Math.round(m.roundsMax);
    }
  }

  if (tubeCount === 0) {
    return {
      hasTubes: false,
      tubeCount: 0,
      readyTubeCount: 0,
      totalRounds: null,
      totalRoundsMax: null,
      isDry: false,
      isLow: false,
      isBlocked: false,
      statusSuffix: null,
      badgeLabel: null,
    };
  }

  const roundsOut = hasRounds ? totalRounds : null;
  const maxOut = totalRoundsMax > 0 ? totalRoundsMax : null;
  const isDry =
    (roundsOut !== null && roundsOut === 0) ||
    (roundsOut === null && emptyTubeCount === tubeCount);
  const isLow =
    !isDry && roundsOut !== null && maxOut !== null && roundsOut * 4 <= maxOut;
  const isBlocked = isDry || (readyTubeCount === 0 && !Number.isFinite(minCycle));
  let statusSuffix: string | null = null;
  if (!isDry && readyTubeCount === 0) {
    if (Number.isFinite(minCycle)) statusSuffix = `${(minCycle / 1000).toFixed(1)}s`;
    else if (hotTubeCount > 0) statusSuffix = "Hot";
    else if (farTubeCount > 0) statusSuffix = "Far";
    else statusSuffix = "Down";
  }
  const baseMag =
    roundsOut !== null
      ? maxOut !== null
        ? `${roundsOut}/${maxOut}`
        : `${roundsOut}`
      : null;
  const badgeLabel = isDry
    ? "Dry"
    : baseMag !== null
      ? statusSuffix !== null
        ? `${baseMag} · ${statusSuffix}`
        : baseMag
      : statusSuffix;

  return {
    hasTubes: true,
    tubeCount,
    readyTubeCount,
    totalRounds: roundsOut,
    totalRoundsMax: maxOut,
    isDry,
    isLow,
    isBlocked,
    statusSuffix,
    badgeLabel,
  };
}

export interface SpaceLaserPostureSummary {
  totalLasers: number;
  offenseCount: number;
  defenseCount: number;
  allOffense: boolean;
  allDefense: boolean;
  badgeLabel: string | null;
}

/** Summarizes dual-mode laser allocation (`offense` vs `defense`) for Fire Control controls. */
export function summarizeLaserPosture(
  mounts: readonly SpaceMountRow[],
): SpaceLaserPostureSummary {
  let totalLasers = 0;
  let offenseCount = 0;
  let defenseCount = 0;

  for (const m of mounts) {
    if (m.family !== "laser") continue;
    totalLasers += 1;
    if (m.mode === "defense") defenseCount += 1;
    else offenseCount += 1;
  }

  if (totalLasers === 0) {
    return {
      totalLasers: 0,
      offenseCount: 0,
      defenseCount: 0,
      allOffense: false,
      allDefense: false,
      badgeLabel: null,
    };
  }

  const allOffense = offenseCount === totalLasers;
  const allDefense = defenseCount === totalLasers;
  const badgeLabel =
    offenseCount > 0 && defenseCount > 0
      ? `${offenseCount} Off / ${defenseCount} Def`
      : allDefense
        ? `${defenseCount} Def`
        : `${offenseCount} Off`;

  return {
    totalLasers,
    offenseCount,
    defenseCount,
    allOffense,
    allDefense,
    badgeLabel,
  };
}

export interface SpaceSpinalInventorySummary {
  hasSpinal: boolean;
  mountCount: number;
  readyMountCount: number;
  totalRounds: number | null;
  totalRoundsMax: number | null;
  isDry: boolean;
  isLow: boolean;
  isBlocked: boolean;
  statusSuffix: string | null;
  badgeLabel: string | null;
}

/** Summarizes spinal railgun slug magazine inventory across all `spinal` mounts. */
export function summarizeSpinalInventory(
  mounts: readonly SpaceMountRow[],
): SpaceSpinalInventorySummary {
  let mountCount = 0;
  let readyMountCount = 0;
  let emptyCount = 0;
  let hotCount = 0;
  let farCount = 0;
  let minCycle = Number.POSITIVE_INFINITY;
  let hasRounds = false;
  let totalRounds = 0;
  let totalRoundsMax = 0;

  for (const m of mounts) {
    if (m.family !== "spinal") continue;
    mountCount += 1;
    if (m.state === "ready" && m.rounds !== 0) readyMountCount += 1;
    else if (m.state === "empty" || m.rounds === 0) emptyCount += 1;
    else if (m.state === "too_hot") hotCount += 1;
    else if (m.state === "past_reach") farCount += 1;
    else if (m.state === "cycling" && m.readyInMs > 0 && m.readyInMs < minCycle) {
      minCycle = m.readyInMs;
    }
    if (m.rounds !== null && Number.isFinite(m.rounds)) {
      hasRounds = true;
      totalRounds += Math.max(0, Math.round(m.rounds));
    }
    if (m.roundsMax !== null && Number.isFinite(m.roundsMax) && m.roundsMax > 0) {
      totalRoundsMax += Math.round(m.roundsMax);
    }
  }

  if (mountCount === 0) {
    return {
      hasSpinal: false,
      mountCount: 0,
      readyMountCount: 0,
      totalRounds: null,
      totalRoundsMax: null,
      isDry: false,
      isLow: false,
      isBlocked: false,
      statusSuffix: null,
      badgeLabel: null,
    };
  }

  const roundsOut = hasRounds ? totalRounds : null;
  const maxOut = totalRoundsMax > 0 ? totalRoundsMax : null;
  const isDry =
    (roundsOut !== null && roundsOut === 0) ||
    (roundsOut === null && emptyCount === mountCount);
  const isLow =
    !isDry && roundsOut !== null && maxOut !== null && roundsOut * 4 <= maxOut;
  const isBlocked = isDry || (readyMountCount === 0 && !Number.isFinite(minCycle));
  let statusSuffix: string | null = null;
  if (!isDry && readyMountCount === 0) {
    if (Number.isFinite(minCycle)) statusSuffix = `${(minCycle / 1000).toFixed(1)}s`;
    else if (hotCount > 0) statusSuffix = "Hot";
    else if (farCount > 0) statusSuffix = "Far";
    else statusSuffix = "Down";
  }
  const baseMag =
    roundsOut !== null
      ? maxOut !== null
        ? `${roundsOut}/${maxOut}`
        : `${roundsOut}`
      : null;
  const badgeLabel = isDry
    ? "Dry"
    : baseMag !== null
      ? statusSuffix !== null
        ? `${baseMag} · ${statusSuffix}`
        : baseMag
      : statusSuffix;

  return {
    hasSpinal: true,
    mountCount,
    readyMountCount,
    totalRounds: roundsOut,
    totalRoundsMax: maxOut,
    isDry,
    isLow,
    isBlocked,
    statusSuffix,
    badgeLabel,
  };
}

export interface SpacePointDefenseInventorySummary {
  hasPointDefense: boolean;
  mountCount: number;
  totalRounds: number | null;
  totalRoundsMax: number | null;
  isDry: boolean;
  isLow: boolean;
  badgeLabel: string | null;
}

/** Summarizes rotary point-defense gun drum ammo across all `point_defence` mounts. */
export function summarizePointDefenseInventory(
  mounts: readonly SpaceMountRow[],
): SpacePointDefenseInventorySummary {
  let mountCount = 0;
  let emptyCount = 0;
  let hasRounds = false;
  let totalRounds = 0;
  let totalRoundsMax = 0;

  for (const m of mounts) {
    if (m.family !== "point_defence") continue;
    mountCount += 1;
    if (m.state === "empty") emptyCount += 1;
    if (m.rounds !== null && Number.isFinite(m.rounds)) {
      hasRounds = true;
      totalRounds += Math.max(0, Math.round(m.rounds));
    }
    if (m.roundsMax !== null && Number.isFinite(m.roundsMax) && m.roundsMax > 0) {
      totalRoundsMax += Math.round(m.roundsMax);
    }
  }

  if (mountCount === 0) {
    return {
      hasPointDefense: false,
      mountCount: 0,
      totalRounds: null,
      totalRoundsMax: null,
      isDry: false,
      isLow: false,
      badgeLabel: null,
    };
  }

  const roundsOut = hasRounds ? totalRounds : null;
  const maxOut = totalRoundsMax > 0 ? totalRoundsMax : null;
  const isDry =
    (roundsOut !== null && roundsOut === 0) ||
    (roundsOut === null && emptyCount === mountCount);
  const isLow =
    !isDry &&
    roundsOut !== null &&
    ((maxOut !== null && roundsOut * 4 <= maxOut) || (maxOut === null && roundsOut <= 100));
  const badgeLabel = isDry
    ? "Dry"
    : roundsOut !== null
      ? maxOut !== null
        ? `${roundsOut}/${maxOut}`
        : `${roundsOut}`
      : null;

  return {
    hasPointDefense: true,
    mountCount,
    totalRounds: roundsOut,
    totalRoundsMax: maxOut,
    isDry,
    isLow,
    badgeLabel,
  };
}

export interface SpaceBeamReadinessSummary {
  totalLasers: number;
  offenseLasers: number;
  readyOffenseCount: number;
  hotOffenseCount: number;
  minCycleMs: number;
  isBlocked: boolean;
  tone: "ready" | "cycling" | "warn" | "danger";
  badgeLabel: string | null;
}

/** Summarizes offensive dual-mode beam laser readiness (ready count, cycling countdown, hot, or defense-only). */
export function summarizeBeamReadiness(
  mounts: readonly SpaceMountRow[],
): SpaceBeamReadinessSummary {
  let totalLasers = 0;
  let offenseLasers = 0;
  let readyOffenseCount = 0;
  let hotOffenseCount = 0;
  let farOffenseCount = 0;
  let minCycle = Number.POSITIVE_INFINITY;

  for (const m of mounts) {
    if (m.family !== "laser") continue;
    totalLasers += 1;
    if (m.mode === "defense") continue;
    offenseLasers += 1;
    if (m.state === "ready") readyOffenseCount += 1;
    else if (m.state === "too_hot") hotOffenseCount += 1;
    else if (m.state === "past_reach") farOffenseCount += 1;
    else if (m.state === "cycling" && m.readyInMs > 0 && m.readyInMs < minCycle) {
      minCycle = m.readyInMs;
    }
  }

  if (totalLasers === 0) {
    return {
      totalLasers: 0,
      offenseLasers: 0,
      readyOffenseCount: 0,
      hotOffenseCount: 0,
      minCycleMs: 0,
      isBlocked: false,
      tone: "ready",
      badgeLabel: null,
    };
  }

  const minCycleMs = Number.isFinite(minCycle) ? minCycle : 0;
  if (offenseLasers === 0) {
    return {
      totalLasers,
      offenseLasers,
      readyOffenseCount,
      hotOffenseCount,
      minCycleMs,
      isBlocked: true,
      tone: "warn",
      badgeLabel: "Def Only",
    };
  }
  if (readyOffenseCount > 0) {
    return {
      totalLasers,
      offenseLasers,
      readyOffenseCount,
      hotOffenseCount,
      minCycleMs,
      isBlocked: false,
      tone: "ready",
      badgeLabel: `${readyOffenseCount} Rdy`,
    };
  }
  if (minCycleMs > 0) {
    return {
      totalLasers,
      offenseLasers,
      readyOffenseCount,
      hotOffenseCount,
      minCycleMs,
      isBlocked: false,
      tone: "cycling",
      badgeLabel: `${(minCycleMs / 1000).toFixed(1)}s`,
    };
  }
  if (hotOffenseCount > 0) {
    return {
      totalLasers,
      offenseLasers,
      readyOffenseCount,
      hotOffenseCount,
      minCycleMs,
      isBlocked: true,
      tone: "danger",
      badgeLabel: "Hot",
    };
  }
  if (farOffenseCount > 0) {
    return {
      totalLasers,
      offenseLasers,
      readyOffenseCount,
      hotOffenseCount,
      minCycleMs,
      isBlocked: true,
      tone: "warn",
      badgeLabel: "Far",
    };
  }
  return {
    totalLasers,
    offenseLasers,
    readyOffenseCount,
    hotOffenseCount,
    minCycleMs,
    isBlocked: true,
    tone: "danger",
    badgeLabel: "Down",
  };
}

/** Formats live asteroid-belt mining telemetry (`Laser R1 · 2 Drones`, `Matched R1`, etc.) for the Space Fire Control header. */
export function formatSpaceMiningTelemetryBadge(
  mining: SpaceMiningState | null | undefined,
): string | null {
  if (!mining) return null;
  const parts: string[] = [];
  const laser = mining.laserRock?.trim() ?? "";
  const matched = mining.matchedRock?.trim() ?? "";
  const approaching = mining.approachingRock?.trim() ?? "";
  if (laser.length > 0) parts.push(`Laser ${laser}`);
  else if (matched.length > 0) parts.push(`Matched ${matched}`);
  else if (approaching.length > 0) parts.push(`Approach ${approaching}`);
  if (Number.isFinite(mining.activeDrones) && mining.activeDrones > 0) {
    const n = Math.round(mining.activeDrones);
    parts.push(`${n} ${n === 1 ? "Drone" : "Drones"}`);
  }
  return parts.length > 0 ? parts.join(" · ") : null;
}

// ── Wave MD: Asteroid Cluster Interactive Rock Selector & Spectral Telemetry ─

export interface OrbitalClusterRockSummary {
  rockId: string;
  label: string;
  spectral: string | null;
  rangeM: number | null;
  isMatched: boolean;
  isApproaching: boolean;
  isLaserActive: boolean;
  approachCmd: string;
  pinged?: boolean | null;
  tenureKind?: OrbitalRockTenureKind | null;
  tenureHolder?: string | null;
  contestable?: boolean | null;
  reservesTonnes?: Record<string, number> | null;
}

/**
 * Wave MD: Extracts every detected asteroid rock from `space.holotank` (`rocks[]` and rock-kind
 * `contacts[]`), resolving observer-relative range, spectral class, and active mining state
 * sorted nearest-first for 1-click rock targeting inside the Bridge Visor.
 */
export function extractOrbitalClusterRocks(
  spaceFire: SpaceFireSnapshot,
  holotankData: unknown,
): OrbitalClusterRockSummary[] {
  const root = asObj(holotankData);
  if (!root || root["refused"] === true || root["closed"] === true) {
    return [];
  }

  let obsX = 0;
  let obsY = 0;
  let obsZ = 0;
  const contactsArr = Array.isArray(root["contacts"])
    ? root["contacts"]
    : Array.isArray(root["blips"])
      ? root["blips"]
      : [];
  for (const item of contactsArr) {
    const c = asObj(item);
    if (c && c["you"] === true) {
      obsX = typeof c["x_km"] === "number" && Number.isFinite(c["x_km"]) ? c["x_km"] : 0;
      obsY = typeof c["y_km"] === "number" && Number.isFinite(c["y_km"]) ? c["y_km"] : 0;
      obsZ = typeof c["z_km"] === "number" && Number.isFinite(c["z_km"]) ? c["z_km"] : 0;
      break;
    }
  }

  const mining = spaceFire.mining;
  const matchedId = mining?.matchedRock?.trim().toUpperCase() ?? "";
  const approachId = mining?.approachingRock?.trim().toUpperCase() ?? "";
  const laserId = mining?.laserRock?.trim().toUpperCase() ?? "";

  const seen = new Set<string>();
  const out: OrbitalClusterRockSummary[] = [];

  const pushRock = (rk: Record<string, unknown>, forceRock: boolean): void => {
    if (rk["you"] === true || rk["torpedo"] === true) return;
    const kind = typeof rk["kind"] === "string" ? rk["kind"].trim().toLowerCase() : "";
    if (!forceRock && kind !== "rock" && kind !== "asteroid") return;
    const rawId =
      typeof rk["id"] === "string"
        ? rk["id"]
        : typeof rk["letter"] === "string"
          ? rk["letter"]
          : typeof rk["designator"] === "string"
            ? rk["designator"]
            : "";
    const rockId = rawId.trim().toUpperCase();
    if (!rockId || seen.has(rockId)) return;
    seen.add(rockId);

    let spectral: string | null =
      typeof rk["spectral"] === "string" && rk["spectral"].trim().length > 0
        ? rk["spectral"].trim().toUpperCase()
        : null;
    const rawLabel =
      typeof rk["label"] === "string" && rk["label"].trim().length > 0
        ? rk["label"].trim()
        : typeof rk["name"] === "string" && rk["name"].trim().length > 0
          ? rk["name"].trim()
          : `Rock ${rockId}`;
    if (!spectral) {
      const up = rawLabel.toUpperCase();
      if (up.includes("M-TYPE")) spectral = "M-TYPE";
      else if (up.includes("C-TYPE")) spectral = "C-TYPE";
      else if (up.includes("S-TYPE")) spectral = "S-TYPE";
    }

    let rangeM: number | null = null;
    if (typeof rk["range_m"] === "number" && Number.isFinite(rk["range_m"])) {
      rangeM = Math.max(0, Math.round(rk["range_m"]));
    } else if (typeof rk["range_km"] === "number" && Number.isFinite(rk["range_km"])) {
      rangeM = Math.max(0, Math.round(rk["range_km"] * 1000));
    } else if (
      typeof rk["x_km"] === "number" &&
      typeof rk["y_km"] === "number" &&
      Number.isFinite(rk["x_km"]) &&
      Number.isFinite(rk["y_km"])
    ) {
      const dx = rk["x_km"] - obsX;
      const dy = rk["y_km"] - obsY;
      const dz = (typeof rk["z_km"] === "number" && Number.isFinite(rk["z_km"]) ? rk["z_km"] : obsZ) - obsZ;
      rangeM = Math.max(0, Math.round(Math.hypot(dx, dy, dz) * 1000));
    }

    const pinged = typeof rk["pinged"] === "boolean" ? rk["pinged"] : null;
    let tenureKind: OrbitalRockTenureKind | null = null;
    if (typeof rk["tenure_kind"] === "string") {
      const tk = rk["tenure_kind"].trim().toLowerCase();
      if (tk === "commons" || tk === "open" || tk === "yours" || tk === "held") {
        tenureKind = tk;
      }
    }
    const tenureHolder =
      typeof rk["tenure_holder"] === "string" && rk["tenure_holder"].trim().length > 0
        ? rk["tenure_holder"].trim()
        : null;
    const contestable = typeof rk["contestable"] === "boolean" ? rk["contestable"] : null;
    let reservesTonnes: Record<string, number> | null = null;
    const rawRes = asObj(rk["reserves_t"]);
    if (rawRes) {
      const parsedRes: Record<string, number> = {};
      for (const [k, v] of Object.entries(rawRes)) {
        if (typeof v === "number" && Number.isFinite(v) && v >= 0) {
          parsedRes[k] = Math.trunc(v);
        }
      }
      if (Object.keys(parsedRes).length > 0) reservesTonnes = parsedRes;
    }

    out.push({
      rockId,
      label: rawLabel,
      spectral,
      rangeM,
      isMatched: matchedId === rockId,
      isApproaching: approachId === rockId,
      isLaserActive: laserId === rockId,
      approachCmd: `+helm/approach ${rockId}`,
      ...(pinged !== null ? { pinged } : {}),
      ...(tenureKind !== null ? { tenureKind } : {}),
      ...(tenureHolder !== null ? { tenureHolder } : {}),
      ...(contestable !== null ? { contestable } : {}),
      ...(reservesTonnes !== null ? { reservesTonnes } : {}),
    });
  };

  const clusterObj = asObj(root["cluster"]);
  const rocksArr = Array.isArray(root["rocks"])
    ? root["rocks"]
    : clusterObj && Array.isArray(clusterObj["rocks"])
      ? clusterObj["rocks"]
      : [];
  for (const item of rocksArr) {
    const rk = asObj(item);
    if (rk) pushRock(rk, true);
  }
  for (const item of contactsArr) {
    const rk = asObj(item);
    if (rk) pushRock(rk, false);
  }

  out.sort((a, b) => {
    const ra = a.rangeM ?? Number.MAX_SAFE_INTEGER;
    const rb = b.rangeM ?? Number.MAX_SAFE_INTEGER;
    if (ra !== rb) return ra - rb;
    return a.rockId.localeCompare(b.rockId);
  });
  return out;
}

export type OrbitalRockTenureKind = "unknown" | "commons" | "open" | "yours" | "held";

export interface OrbitalRockReserve {
  goodId: string;
  tonnes: number;
  specificVolumeLPerT: number;
}

export interface OrbitalRockAssay {
  rockId: string;
  alias: string;
  spectralCode: string;
  rangeM: number;
  relSpeedMps: number;
  reserves: OrbitalRockReserve[];
  totalReserveTonnes: number;
  tenureKind: OrbitalRockTenureKind;
  tenureLabel: string;
  tenureRaw: string;
}

export interface OrbitalMiningStatusInfo {
  clusterName: string;
  clusterId: string;
  matchedRock: string | null;
  laserActive: boolean;
  laserRock: string | null;
  laserFamily: string | null;
  laserYieldTonnes: number;
  activeDrones: number;
  maxDrones: number;
  frontierBloomHeat: number;
  holdUsedTonnes: number;
  holdCapTonnes: number;
}

export interface OrbitalClusterAssayState {
  clusterName: string | null;
  zone: string | null;
  rocks: Record<string, OrbitalRockAssay>;
  status: OrbitalMiningStatusInfo | null;
}

export function emptyOrbitalClusterAssayState(): OrbitalClusterAssayState {
  return {
    clusterName: null,
    zone: null,
    rocks: {},
    status: null,
  };
}

const ORBITAL_PING_HEAD_RE = /^Prospecting\s+ping\s+in\s+(.+?)\s*\((Core|Frontier)\s+zone\):?$/i;
const ORBITAL_PING_ROCK_RE =
  /^Block\s+([A-Z])\s+\(`([^`]+)`\s+(C-TYPE|S-TYPE|M-TYPE)\):\s*range\s+(\d+)\s*m,\s*rel\s+speed\s+([0-9.]+)\s*m\/s,\s*reserves\s+\[([^\]]*)\],\s*tenure:\s*(.+?)\.?$/i;
const ORBITAL_RESERVE_ENTRY_RE = /([a-z0-9_]+)\s*=\s*(\d+)\s*t(?:\s*\((\d+)\s*L\/t\))?/gi;
const ORBITAL_MINE_STATUS_RE =
  /^Mining\s+status\s+aboard\s+.+?\s+in\s+(.+?)\s*\(`([^`]+)`\):.*?matched=([^,]+),\s*laser=([^,]+(?:\([^)]*\))?),\s*active\s+drones=(\d+)\/(\d+),\s*frontier\s+bloom\s+heat=(\d+),\s*`stow\.ore`\s+hold=(\d+)\/(\d+)\s*t/i;
const ORBITAL_MINE_STATUS_LASER_RE = /^Block\s+([A-Z])\s*\(([^,]+),\s*(\d+)\s*t/i;

function classifyOrbitalRockTenure(raw: string): { kind: OrbitalRockTenureKind; label: string } {
  const s = raw.trim();
  const low = s.toLowerCase();
  if (low.startsWith("commons")) {
    return { kind: "commons", label: "Commons" };
  }
  if (low.startsWith("your claim")) {
    return { kind: "yours", label: "Your Claim" };
  }
  if (low.startsWith("held by ")) {
    const holder = s.slice("held by ".length).trim();
    return { kind: "held", label: holder ? `Held: ${holder}` : "Held" };
  }
  if (low.startsWith("open")) {
    return { kind: "open", label: "Open" };
  }
  return { kind: "unknown", label: s };
}

function shortOreReserveLabel(goodId: string): string {
  switch (goodId.trim().toLowerCase()) {
    case "ice_ore":
      return "Ice";
    case "carbon_ore":
      return "Carbon";
    case "metal_ore":
      return "Metal";
    case "strategic_ore":
      return "Strategic";
    default:
      return goodId;
  }
}

export function formatOrbitalRockReservesShort(rock: OrbitalRockAssay): string {
  if (!rock.reserves || rock.reserves.length === 0) return "";
  return rock.reserves
    .map((r) => `${r.tonnes}t ${shortOreReserveLabel(r.goodId)}`)
    .join(" + ");
}

/** What the rock's reserves fetch, each good by `saleMinor`: the value of that many tonnes of it. */
export function evaluateOrbitalRockAssayValueMinor(
  rock: OrbitalRockAssay,
  saleMinor: (goodId: string, tonnes: number) => number,
): number {
  let totalMinor = 0;
  for (const r of rock.reserves) {
    if (r.tonnes > 0) totalMinor += saleMinor(r.goodId, r.tonnes);
  }
  return totalMinor;
}

// ── Wave ND: Live +mine/ping Cluster Assay Ranker & Depletion Guard ──────────

export interface OrbitalRankedAssayRock {
  assay: OrbitalRockAssay;
  rockId: string;
  estValueMinor: number;
  estValueCr: number;
  isDepleted: boolean;
  isBloomRisk: boolean;
}

export interface OrbitalClusterAssayRanking {
  ranked: OrbitalRankedAssayRock[];
  bestPick: OrbitalRankedAssayRock | null;
  depletedIds: string[];
}

/**
 * Review B-141: Check depletion for the specifically targeted ore family (or total reserves when
 * no family is selected), matching `crates/tacsim/src/space/commands.rs` laser/drone draw checks.
 */
export function isOrbitalRockFamilyDepleted(
  assay: OrbitalRockAssay | null | undefined,
  familyToken: string | null | undefined,
): boolean {
  if (!assay) return false;
  if (assay.totalReserveTonnes <= 0) return true;
  const fam = (familyToken ?? "").trim().toLowerCase();
  if (!fam || !assay.reserves || assay.reserves.length === 0) return false;
  let goodId: string | null = null;
  if (fam === "metals" || fam === "metal_ore") goodId = "metal_ore";
  else if (fam === "volatiles" || fam === "ice_ore") goodId = "ice_ore";
  else if (fam === "carbon_feedstock" || fam === "carbon" || fam === "carbon_ore") goodId = "carbon_ore";
  else if (fam === "strategic_elements" || fam === "strategic" || fam === "strategic_ore") goodId = "strategic_ore";
  if (!goodId) return false;
  const entry = assay.reserves.find((r) => r.goodId.trim().toLowerCase() === goodId);
  return !entry || entry.tonnes <= 0;
}

/**
 * Review B-93: Server adds +18 Frontier bloom heat on ANY Frontier-zone rock whose tenure is NOT
 * `commons` and NOT `yours` (including `open`, `held`, and `unknown`), as well as any `held` rock.
 */
export function isOrbitalRockBloomRisk(
  zone: string | null | undefined,
  tenureKind: OrbitalRockTenureKind,
): boolean {
  if (tenureKind === "held") return true;
  const z = (zone ?? "").trim().toLowerCase();
  if (z === "frontier") {
    return tenureKind !== "commons" && tenureKind !== "yours";
  }
  return false;
}

export function rankOrbitalClusterAssays(
  clusterAssay: OrbitalClusterAssayState | null | undefined,
  saleMinor: (goodId: string, tonnes: number) => number,
): OrbitalClusterAssayRanking | null {
  const rocks = clusterAssay?.rocks;
  if (!rocks) return null;
  const entries = Object.values(rocks);
  if (entries.length === 0) return null;

  const ranked: OrbitalRankedAssayRock[] = entries.map((assay) => {
    const estValueMinor = evaluateOrbitalRockAssayValueMinor(assay, saleMinor);
    const isDepleted = assay.totalReserveTonnes <= 0;
    const isBloomRisk = isOrbitalRockBloomRisk(clusterAssay?.zone, assay.tenureKind);
    return {
      assay,
      rockId: assay.rockId.trim().toUpperCase(),
      estValueMinor,
      estValueCr: estValueMinor > 0 ? Math.round(estValueMinor / 100) : 0,
      isDepleted,
      isBloomRisk,
    };
  });

  ranked.sort((a, b) => {
    if (a.isDepleted !== b.isDepleted) return a.isDepleted ? 1 : -1;
    if (a.isBloomRisk !== b.isBloomRisk) return a.isBloomRisk ? 1 : -1;
    if (b.estValueMinor !== a.estValueMinor) return b.estValueMinor - a.estValueMinor;
    if (b.assay.totalReserveTonnes !== a.assay.totalReserveTonnes) {
      return b.assay.totalReserveTonnes - a.assay.totalReserveTonnes;
    }
    if (a.assay.rangeM !== b.assay.rangeM) return a.assay.rangeM - b.assay.rangeM;
    return a.rockId.localeCompare(b.rockId);
  });

  const bestPick = ranked.find((r) => !r.isDepleted) ?? null;
  const depletedIds = ranked.filter((r) => r.isDepleted).map((r) => r.rockId);

  return { ranked, bestPick, depletedIds };
}

export function foldOrbitalMiningAssayLine(
  current: OrbitalClusterAssayState,
  rawLine: string,
): OrbitalClusterAssayState | null {
  const sublines = rawLine
    .split(/\r?\n/)
    .map((l) => l.trim())
    .filter(Boolean);
  if (sublines.length === 0) return null;

  let next = current;
  let changed = false;

  for (const line of sublines) {
    const headM = ORBITAL_PING_HEAD_RE.exec(line);
    if (headM) {
      next = {
        ...next,
        clusterName: (headM[1] ?? "").trim(),
        zone: (headM[2] ?? "").trim(),
        rocks: {},
      };
      changed = true;
      continue;
    }

    const rockM = ORBITAL_PING_ROCK_RE.exec(line);
    if (rockM) {
      const rockId = (rockM[1] ?? "").trim().toUpperCase();
      const alias = (rockM[2] ?? "").trim();
      const spectralCode = (rockM[3] ?? "").trim().toUpperCase();
      const rangeM = Number.parseInt(rockM[4] ?? "0", 10) || 0;
      const relSpeedMps = Number.parseFloat(rockM[5] ?? "0") || 0;
      const reservesRaw = rockM[6] ?? "";
      const tenureRaw = (rockM[7] ?? "").trim().replace(/\.$/, "");
      const reserves: OrbitalRockReserve[] = [];
      let totalReserveTonnes = 0;
      ORBITAL_RESERVE_ENTRY_RE.lastIndex = 0;
      let rm: RegExpExecArray | null;
      while ((rm = ORBITAL_RESERVE_ENTRY_RE.exec(reservesRaw)) !== null) {
        const goodId = (rm[1] ?? "").trim().toLowerCase();
        const tonnes = Number.parseInt(rm[2] ?? "0", 10) || 0;
        const specificVolumeLPerT = rm[3] ? Number.parseInt(rm[3], 10) || 0 : 0;
        if (goodId) {
          reserves.push({ goodId, tonnes, specificVolumeLPerT });
          totalReserveTonnes += Math.max(0, tonnes);
        }
      }
      const { kind: tenureKind, label: tenureLabel } = classifyOrbitalRockTenure(tenureRaw);
      const assay: OrbitalRockAssay = {
        rockId,
        alias,
        spectralCode,
        rangeM,
        relSpeedMps,
        reserves,
        totalReserveTonnes,
        tenureKind,
        tenureLabel,
        tenureRaw,
      };
      next = {
        ...next,
        rocks: { ...next.rocks, [rockId]: assay },
      };
      changed = true;
      continue;
    }

    const statusM = ORBITAL_MINE_STATUS_RE.exec(line);
    if (statusM) {
      const matchedRaw = (statusM[3] ?? "").trim();
      const matchedRock = /^Block\s+([A-Z])/i.test(matchedRaw)
        ? matchedRaw.slice(6, 7).toUpperCase()
        : null;
      const laserRaw = (statusM[4] ?? "").trim();
      const laserActive = laserRaw.toLowerCase() !== "idle";
      let laserRock: string | null = null;
      let laserFamily: string | null = null;
      let laserYieldTonnes = 0;
      if (laserActive) {
        const lm = ORBITAL_MINE_STATUS_LASER_RE.exec(laserRaw);
        if (lm) {
          laserRock = (lm[1] ?? "").trim().toUpperCase();
          laserFamily = (lm[2] ?? "").trim().toLowerCase();
          laserYieldTonnes = Number.parseInt(lm[3] ?? "0", 10) || 0;
        }
      }
      next = {
        ...next,
        status: {
          clusterName: (statusM[1] ?? "").trim(),
          clusterId: (statusM[2] ?? "").trim().toLowerCase(),
          matchedRock,
          laserActive,
          laserRock,
          laserFamily,
          laserYieldTonnes,
          activeDrones: Number.parseInt(statusM[5] ?? "0", 10) || 0,
          maxDrones: Math.max(1, Number.parseInt(statusM[6] ?? "4", 10) || 4),
          frontierBloomHeat: Number.parseInt(statusM[7] ?? "0", 10) || 0,
          holdUsedTonnes: Number.parseInt(statusM[8] ?? "0", 10) || 0,
          holdCapTonnes: Number.parseInt(statusM[9] ?? "0", 10) || 0,
        },
      };
      changed = true;
      continue;
    }

    if (/^Mining\s+status\s+aboard\s+.+:\s*not\s+in\s+an\s+orbital\s+cluster/i.test(line)) {
      next = emptyOrbitalClusterAssayState();
      changed = true;
    }
  }

  return changed ? next : null;
}

// ── Wave NI: Collector Drone Bay Capacity, 250m Standoff Guard & Station-Hold ──

export const MAX_COLLECTOR_DRONES = 4;
export const DRONE_LAUNCH_STANDOFF_M = 250;

export interface OrbitalDroneBayGuard {
  activeDrones: number;
  maxDrones: number;
  freeSlots: number;
  bayFull: boolean;
  tooCloseStandoff: boolean;
  stationHeld: boolean;
  prospectorRequired?: boolean;
  canLaunchOne: boolean;
  canLaunchBulk: boolean;
  bulkLaunchCount: number;
  bulkLabel: string;
  blockReason: string | null;
  stationHoldReason: string | null;
  resetStandoffCommand: string | null;
}

/**
 * Wave OC: Clamps a player-selected collector drone count (`1..4`) against available bay slots.
 */
export function resolveCollectorDroneLaunchCount(
  requestedCount: number,
  freeSlots: number,
  maxDrones = MAX_COLLECTOR_DRONES,
): number {
  const cap = Math.max(1, Math.min(MAX_COLLECTOR_DRONES, Math.trunc(maxDrones)));
  const avail = Math.max(1, Math.min(cap, Math.trunc(freeSlots) > 0 ? Math.trunc(freeSlots) : 1));
  const req = Number.isFinite(requestedCount) ? Math.trunc(requestedCount) : 1;
  return Math.max(1, Math.min(avail, req));
}

/**
 * Wave NI + Wave OC: Mirrors the server's authentic collector drone bay cap (`MAX_EXCURSIONS_PER_OPERATOR = 4`),
 * Dray-P prospector hull gate (`is_prospector`), launch standoff floor (`DRONE_LAUNCH_STANDOFF_M = 250 m`),
 * and active-drone station-hold advisory so bridge controls adapt launches to remaining bay slots
 * and prevent predictable refusals.
 */
export function evaluateOrbitalDroneBayGuard(
  collar: Pick<OrbitalMiningCollarState, "rockId" | "matched" | "rangeM" | "activeDrones"> | null | undefined,
  maxDrones = MAX_COLLECTOR_DRONES,
  isProspector?: boolean | null,
): OrbitalDroneBayGuard {
  const cap = Math.max(1, Math.trunc(maxDrones));
  const activeDrones = Math.max(0, Math.trunc(collar?.activeDrones ?? 0));
  const freeSlots = Math.max(0, cap - activeDrones);
  const bayFull = freeSlots <= 0;
  const prospectorRequired = isProspector === false;
  const tooCloseStandoff = Boolean(
    collar?.matched &&
      collar.rangeM !== null &&
      Number.isFinite(collar.rangeM) &&
      collar.rangeM >= 0 &&
      collar.rangeM < DRONE_LAUNCH_STANDOFF_M,
  );
  const stationHeld = activeDrones > 0;
  const canLaunchOne = !prospectorRequired && !bayFull && !tooCloseStandoff;
  const canLaunchBulk = !prospectorRequired && !bayFull && !tooCloseStandoff;
  const bulkLaunchCount = freeSlots > 0 ? freeSlots : cap;

  let bulkLabel: string;
  let blockReason: string | null = null;
  if (prospectorRequired) {
    bulkLabel = "Dray-P Required";
    blockReason = "Collector drones require a Dray-P prospector hull (+coop/refit prospector)";
  } else if (tooCloseStandoff) {
    bulkLabel = "Stand Off <250m";
    blockReason = `Too close to Block ${collar?.rockId ?? ""} (${Math.round(collar?.rangeM ?? 0)} m) — stand off ${DRONE_LAUNCH_STANDOFF_M} m or more (+helm/approach ${collar?.rockId ?? ""})`;
  } else if (bayFull) {
    bulkLabel = `Bay Full (${activeDrones}/${cap})`;
    blockReason = `Drone bay full (${activeDrones}/${cap} collector drones already in flight)`;
  } else if (activeDrones > 0) {
    bulkLabel = `${freeSlots}x Remaining`;
  } else {
    bulkLabel = `${cap}x Drones`;
  }

  const stationHoldReason = stationHeld
    ? `Collector drones out (${activeDrones}/${cap}) — hold station until drones return (+mine/status)`
    : null;

  const resetStandoffCommand =
    tooCloseStandoff && collar?.rockId ? `+helm/approach ${collar.rockId}` : null;

  return {
    activeDrones,
    maxDrones: cap,
    freeSlots,
    bayFull,
    tooCloseStandoff,
    stationHeld,
    prospectorRequired,
    canLaunchOne,
    canLaunchBulk,
    bulkLaunchCount,
    bulkLabel,
    blockReason,
    stationHoldReason,
    resetStandoffCommand,
  };
}

// ── Wave NK: Live Orbital Mining Laser Cycle Yield & Collector Drone Wing ────

export interface OrbitalExtractionTelemetry {
  laserActive: boolean;
  laserPillText: string;
  laserYieldTonnes: number;
  laserEstValueMinor: number;
  laserCycleSec: number;
  droneWingSummary: string;
}

/**
 * Wave NK: Summarizes live `mining.laser` cycle yield/duration/valuation and `mining.drones[]`
 * per-slot collector wing assignments sent by `crates/tacsim` in `space.cockpit`.
 */
export function evaluateOrbitalExtractionTelemetry(
  mining: SpaceMiningState | null | undefined,
  resolveFamilyBid?: (familyLabel: string) => { bidMinor: number; portLabel: string } | null,
): OrbitalExtractionTelemetry {
  const laserActive = Boolean(mining?.laserRock);
  const laserYieldTonnes = Math.max(0, Math.trunc(mining?.laserYieldTonnes ?? 0));
  const laserFamily = (mining?.laserFamily ?? "").trim();
  const startedIc = mining?.laserStartedIc ?? 0;
  const dueIc = mining?.laserDueIc ?? 0;
  const laserCycleSec = startedIc > 0 && dueIc > startedIc ? dueIc - startedIc : 0;

  let laserEstValueMinor = 0;
  let portPart = "";
  if (laserActive && laserYieldTonnes > 0 && laserFamily && resolveFamilyBid) {
    const q = resolveFamilyBid(laserFamily);
    if (q && q.bidMinor > 0) {
      laserEstValueMinor = q.bidMinor * laserYieldTonnes;
      if (q.portLabel) portPart = ` @ ${q.portLabel}`;
    }
  }

  let laserPillText = "Laser On";
  if (laserActive && (laserYieldTonnes > 0 || laserFamily)) {
    const yieldPart = laserYieldTonnes > 0 ? `${laserYieldTonnes}t` : "Active";
    const famPart = laserFamily ? ` ${laserFamily}` : "";
    const valPart =
      laserEstValueMinor > 0 ? ` (~${Math.round(laserEstValueMinor / 100)}cr${portPart})` : "";
    const durPart = laserCycleSec > 0 ? ` · ${laserCycleSec}s` : "";
    laserPillText = `Laser On: ${yieldPart}${famPart}${valPart}${durPart}`;
  }

  const wingParts: string[] = [];
  for (const d of mining?.drones ?? []) {
    if (!d.rock) continue;
    const shortFam = d.family ? `·${d.family.split(" ")[0]}` : "";
    wingParts.push(`#${d.slot} ${d.rock}${shortFam}`);
  }
  const droneWingSummary = wingParts.length > 0 ? `Wing: ${wingParts.join(", ")}` : "";

  return {
    laserActive,
    laserPillText,
    laserYieldTonnes,
    laserEstValueMinor,
    laserCycleSec,
    droneWingSummary,
  };
}
