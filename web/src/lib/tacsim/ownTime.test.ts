// The hours in the player's own time (doc 54 unit DP.2). Unity's `TacSimPassageTests` reads the same file.
import { afterEach, describe, expect, it, vi } from "vitest";

import words from "../fixtures/passage.json";
import { inOwnTime, ownHourAsUtc } from "./ownTime";

const at = (zone: number | undefined) => vi.spyOn(Date.prototype, "getTimezoneOffset").mockReturnValue(-(zone ?? words.zone_minutes));
afterEach(() => void vi.restoreAllMocks());

describe("the player's own time", () => {
  it.each(words.lines as { now_utc: number; zone_minutes?: number; line: string; own: string }[])("says $line", ({ now_utc, zone_minutes, line, own }) => {
    at(zone_minutes);
    expect(inOwnTime(line, now_utc)).toBe(own);
  });

  it.each(words.typed_hours as { typed: string; now_utc: number; zone_minutes?: number; arrive: string | null }[])(
    "sends $typed as $arrive",
    ({ typed, now_utc, zone_minutes, arrive }) => {
      at(zone_minutes);
      expect(ownHourAsUtc(typed, now_utc)).toBe(arrive);
    },
  );
});
