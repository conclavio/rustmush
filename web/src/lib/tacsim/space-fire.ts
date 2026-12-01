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

export interface SpaceMiningState {
  matchedRock: string | null;
  approachingRock: string | null;
  activeDrones: number;
  laserRock: string | null;
}

export interface SpaceFireSnapshot {
  mounts: SpaceMountRow[];
  lockId: string | null;
  lock: SpaceHeldLock | null;
  emcon: string;
  thrustPermille: number;
  siteId: string | null;
  mining: SpaceMiningState | null;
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

export function decodeSpaceFireFeed(cockpitData: unknown): SpaceFireSnapshot {
  const root = asObj(cockpitData);
  if (!root || root["active"] === false || root["seated"] === false) {
    return emptySpaceFireSnapshot();
  }

  const emcon =
    typeof root["emcon"] === "string" && root["emcon"].trim().length > 0
      ? root["emcon"].trim()
      : "standard";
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

  let mining: SpaceMiningState | null = null;
  const miningObj = asObj(root["mining"]);
  if (miningObj) {
    const laserObj = asObj(miningObj["laser"]);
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
    return `${familyWord} · ${m.rounds}/${m.roundsMax}`;
  }
  if (m.rounds !== null) {
    return `${familyWord} · ${m.rounds} left`;
  }
  return familyWord;
}

export function formatMountStateLabel(m: SpaceMountRow): string {
  switch (m.state) {
    case "cycling":
      return `Cycling ${(m.readyInMs / 1000).toFixed(1)}s`;
    case "empty":
      return "Empty";
    case "too_hot":
      return "Too Hot";
    case "past_reach":
      return "Past Reach";
    case "down":
      return "Down";
    case "ready":
      return m.mode === "defense" ? "Defense Screen" : "Ready";
  }
}

export function formatMountAtLockEffect(m: SpaceMountRow): string | null {
  if (m.damage !== null && m.damage >= 0) {
    return `${m.damage} dmg`;
  }
  if (m.flightMs !== null && m.flightMs >= 0) {
    return `${(m.flightMs / 1000).toFixed(1)}s flight`;
  }
  return null;
}

export function formatHeldLockSummary(snap: SpaceFireSnapshot): string {
  if (snap.lock) {
    const dist =
      snap.lock.rangeM >= 1000
        ? `${(snap.lock.rangeM / 1000).toFixed(1)} km`
        : `${snap.lock.rangeM} m`;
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
): { target: OrbitalCycleTarget; index: number; total: number } | null {
  const targets = extractOrbitalTargets(holotankData);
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
