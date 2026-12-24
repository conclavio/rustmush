import { describe, expect, it } from "vitest";
import { isBackgroundUiQuery } from "./chatOffers";
import {
  buildGuestAddCommand,
  buildGuestRemoveCommand,
  buildHomeLeaveCommand,
  buildStationCommand,
} from "./quartersAndRelay";

describe("the commands of a home and of a station", () => {
  it("names the home, and a guest who goes, by number", () => {
    expect(buildGuestAddCommand(" Ilse ", "14")).toBe("+guest add Ilse home=#14");
    expect(buildGuestAddCommand("Bad\n@shutdown", "14")).toBeNull();
    expect(buildGuestRemoveCommand("#11", "14")).toBe("+guest remove #11 home=#14");
    expect(buildHomeLeaveCommand("14")).toBe("+home/leave #14");
    // The game would take the only home, and a word for a name.
    expect(buildGuestAddCommand("Ilse", "unknown")).toBeNull();
    expect(buildGuestRemoveCommand("unknown", "14")).toBeNull();
    expect(buildGuestRemoveCommand("#11", "unknown")).toBeNull();
    expect(buildHomeLeaveCommand("unknown")).toBeNull();
  });

  it("names a unit by its number", () => {
    // The server finds it by that alone from inside it, and "Rig 1" names no number (53a B-080).
    expect(buildStationCommand("+focus", "Rig 1 (#88)", "drill")).toBe("+focus #88/drill");
    expect(buildStationCommand("@station/handoff", "#88", "drill")).toBe("@station/handoff #88/drill");
    expect(buildStationCommand("+focus", "Rig 1", "drill")).toBeNull();
    expect(buildStationCommand("+focus", "Rig 1 (#88)", "drill/x")).toBeNull();
  });

  it("hides no command whose desk reads a feed", () => {
    // The trade window still asks for it.
    expect(isBackgroundUiQuery("+stations")).toBe(true);
    for (const typed of ["+home", "+guest", "+home/leave #14", "+focus", "+focus/release", "+relay", "+relay/receipts", "+relay/buy 9"]) {
      expect(isBackgroundUiQuery(typed), typed).toBe(false);
    }
  });
});
