// What the client says while the ship stands on the pad of a landing site: the next act of the mining quest, and the words
// at the lock, which is sealed there. The tracker, the quick bar, the palette, the helm strip, the bay window and the
// quarry all read them here. The terminal's twin is `tui/pad.rs`.

import type { SiteReading } from "../quarry";
import { doingWords, type RigDoing } from "./rigDoing";

/** One of the ship's rigs, in the words of `tv.status`: `bay`, `out`, `held` or `parked`. */
export interface ShipRig {
  readonly slot: number;
  readonly state: string;
}

/** What a rig does, and the kind of the last act that it is known to have begun. */
export interface RigWork {
  readonly doing: RigDoing | null;
  readonly last: string | null;
}

/** What the server has said of the player's ship. The quest store fills it; no quest frame holds it. */
export interface QuestShip {
  /** At a station, on a pad, or between them. */
  readonly at: "station" | "pad" | "way";
  /** Her rigs by slot. Null while nobody has said. */
  readonly rigs: readonly ShipRig[] | null;
  readonly work: ReadonlyMap<number, RigWork>;
  /** The readings around the rig of the ore that the quest wants. Null before the first map. */
  readonly readings: readonly SiteReading[] | null;
}

/** The steps of a mining quest that are done, and the family of ore that it wants. */
export interface PadQuest {
  readonly family: string;
  readonly scanned: boolean;
  readonly sounded: boolean;
  readonly mined: boolean;
}

/** The next act on a pad. While a rig works there is only the line. The bar of the rig says how long that takes. */
export interface PadStep {
  readonly label: string;
  readonly command: string | null;
  readonly line: string;
  /** She flies home, which is done from the bridge. */
  readonly home: boolean;
}

/** From how near a field is worked, and a pocket, in meters. A map cell is 10 m. */
const FIELD_M = 40;
const POCKET_M = 10;
const isPocket = (r: SiteReading): boolean => /\d$/.test(r.target);
const isHere = (r: SiteReading): boolean => r.m <= (isPocket(r) ? POCKET_M : FIELD_M);
const GRADES = ["lean", "fair", "rich"];
const gradeOf = (r: SiteReading): number => GRADES.indexOf(r.grade ?? "");
const byDistance = (a: SiteReading, b: SiteReading): number => a.m - b.m;

const HOME = "+ship/plan ceres";

/** The rule of the pad: the first line that fits wins. */
export function padStep(quest: PadQuest, ship: QuestShip): PadStep {
  const { rigs } = ship;
  const away = rigs?.find((r) => r.state === "out") ?? rigs?.find((r) => r.state !== "bay");
  const rig = rigs?.find((r) => r.state === "out") ?? rigs?.find((r) => r.state === "bay") ?? away;
  // She does not lift while any rig works.
  const busy = quest.mined ? [...ship.work].find(([, { doing }]) => doing)?.[0] : undefined;
  const n = busy ?? (quest.mined && away ? away : rig)?.slot ?? 1;
  const work = ship.work.get(n);
  const go = (label: string, act: string): PadStep => ({ label, command: `+tv/${n} ${act} go`, line: "", home: false });
  const home = (label: string, line = ""): PadStep => ({ label, command: HOME, line, home: true });

  if (rigs?.length === 0 && !quest.mined) return home("Fly Home for a Rig", "No rig aboard. Lease one in the Exchange Hall at Ceres.");
  if (work?.doing) return { label: "", command: null, line: `Rig ${n}: ${doingWords(work.doing)}.`, home: false };
  if (quest.mined) return away ? go("Recover Rig", "recover") : home("Fly Home");
  if (!quest.scanned) return go(rig?.state === "bay" ? "Launch and Scan" : "Scan Site", "scan");
  if (!ship.readings) return go("Sound Pockets", "sound");

  const ore = ship.readings.filter((r) => r.family === quest.family && r.grade !== "barren" && r.target);
  if (!quest.sounded) {
    const best = [...ore].sort((a, b) => gradeOf(b) - gradeOf(a) || byDistance(a, b))[0];
    if (best) return isHere(best) ? go("Sound Pockets", "sound") : go(`Drive to ${title(quest.family)}`, `drive ${best.target}`);
    return work?.last === "drive" ? go("Scan Site", "scan") : go("Drive On and Scan", "drive ne 300");
  }
  const pocket = ore.filter(isPocket).sort(byDistance)[0];
  if (pocket) return isHere(pocket) ? go(`Mine ${title(quest.family)}`, `mine ${quest.family} 1`) : go(`Drive to ${pocket.target}`, `drive ${pocket.target}`);
  return work?.last === "drive" ? go("Sound Pockets", "sound") : go("Drive On and Sound", "drive ne 300");
}

const title = (word: string): string => word.charAt(0).toUpperCase() + word.slice(1);

/** The short reason on a button that would lead ashore. */
export const PAD_LOCK_REASON = "ON A PAD: LOCK SEALED";
export const GO_TO_BAY = { label: "Go to Vehicle Bay", action: "ui:goto_bay" } as const;
export const GO_TO_BRIDGE = { label: "Go to Bridge", action: "ui:goto_bridge" } as const;

/** What the lock says on a pad, and where one can go instead. */
export function sealedLock(port: string, hasBay: boolean) {
  return {
    title: "Outer lock sealed",
    line: `You are on the pad at ${port}. The crew stays aboard.${hasBay ? " Work the rig from the vehicle bay." : ""}`,
    ways: hasBay ? [GO_TO_BAY, GO_TO_BRIDGE] : [GO_TO_BRIDGE],
  };
}
