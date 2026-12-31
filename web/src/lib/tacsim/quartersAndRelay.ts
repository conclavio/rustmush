/** The commands of a home, its guests and a station. What the Squad window shows of them is in `squadFeeds.ts`. */

import { stripNumericId } from "./squadAndLog";

const SAFE_ACTOR_RE = /^[#A-Za-z0-9][A-Za-z0-9 .,'_-]{0,47}$/;
/** A unit's number: alone, or after its name as `+stations` prints it. */
const UNIT_NUMBER_RE = /^#?(\d+)$|\(#(\d+)\)$/;
const SAFE_STATION_RE = /^[A-Za-z0-9_.-]{1,32}$/;

/** Without the number of a home the game takes the only one that the player has, so each of these names it. */
export function buildGuestAddCommand(rawPlayer: string, tenancyId: string): string | null {
  const who = (rawPlayer ?? "").trim();
  const home = stripNumericId(tenancyId);
  return home && SAFE_ACTOR_RE.test(who) ? `+guest add ${who} home=#${home}` : null;
}

/** By the guest's number: that finds them wherever they are, and also when they are gone from the game. */
export function buildGuestRemoveCommand(guestId: string, tenancyId: string): string | null {
  const [who, home] = [stripNumericId(guestId), stripNumericId(tenancyId)];
  return who && home ? `+guest remove #${who} home=#${home}` : null;
}

export function buildHomeLeaveCommand(tenancyId: string): string | null {
  const home = stripNumericId(tenancyId);
  return home ? `+home/leave #${home}` : null;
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
