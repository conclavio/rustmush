import { describe, expect, it } from "vitest";
import { isBackgroundUiQuery } from "./chatOffers";
import {
  buildBlackBoxCommand,
  buildLawReportCommand,
  buildNoteDeleteCommand,
  buildNoteWriteCommand,
  buildPartyAcceptCommand,
  buildPartyCreateCommand,
  buildPartyDeclineCommand,
  buildPartyDisbandCommand,
  buildPartyInviteCommand,
  buildPartyKickCommand,
  buildPartyLeaveCommand,
  buildPartyRoleCommand,
  buildPartyUninviteCommand,
} from "./squadAndLog";

describe("the commands of the parties, the receipts and the notes", () => {
  it("are safe, and name their party", () => {
    // Somebody can paste the name as `+party` prints it.
    expect(buildPartyKickCommand("Mitya (#12)", "4")).toBe("+party/kick 4 #12");
    for (const build of [buildPartyInviteCommand, buildPartyUninviteCommand, buildPartyKickCommand]) {
      expect(build("Mitya", "unknown")).toBeNull();
    }
    expect([buildPartyLeaveCommand(""), buildPartyDisbandCommand("x"), buildPartyRoleCommand("Mitya", "Gunner", "")]).toEqual([null, null, null]);
    expect(buildPartyCreateCommand("Stickney Escort")).toBe("+party/create Stickney Escort");
    expect(buildPartyCreateCommand("Bad\n@shutdown")).toBeNull();
    expect(buildPartyInviteCommand("Mitya", "4")).toBe("+party/invite 4 Mitya");
    expect(buildPartyUninviteCommand("Leila", "4")).toBe("+party/uninvite 4 Leila");
    expect(buildPartyAcceptCommand("#9")).toBe("+party/accept 9");
    expect(buildPartyDeclineCommand("9")).toBe("+party/decline 9");
    expect(buildPartyLeaveCommand("4")).toBe("+party/leave 4");
    expect(buildPartyDisbandCommand("4")).toBe("+party/disband 4");
    expect(buildPartyKickCommand("Dov", "4")).toBe("+party/kick 4 Dov");
    expect(buildPartyRoleCommand("Mitya", "Gunner", "4")).toBe("+party/role 4 Mitya=Gunner");
    expect(buildBlackBoxCommand("#91", 24)).toBe("+hull/box #91 24");
    expect(buildLawReportCommand("104")).toBe("+law/report 104 go");
    expect(buildLawReportCommand("104 go")).toBeNull();
    // The server's own rule for a category, and its lower case.
    expect(buildNoteWriteCommand(" Route.Plan-1 ", "Buy\r\nwater ice ")).toBe("+note me/route.plan-1=Buy water ice");
    expect(buildNoteWriteCommand("route", "x".repeat(2_000))).toHaveLength("+note me/route=".length + 2_000);
    expect(buildNoteDeleteCommand("route_1")).toBe("+note me/route_1=");
    // Without a text it would delete the note.
    expect(buildNoteWriteCommand("route", " \n")).toBeNull();
    for (const bad of ["bad/cat", "a=b", "two words", "", "x".repeat(65)]) expect(buildNoteDeleteCommand(bad), bad).toBeNull();
  });

  it("show in the log, since the windows read feeds", () => {
    expect(isBackgroundUiQuery("+party")).toBe(false);
    expect(isBackgroundUiQuery("+hull/box #91 24")).toBe(false);
    expect(isBackgroundUiQuery("+law")).toBe(false);
    expect(isBackgroundUiQuery("+notes")).toBe(false);

    expect(isBackgroundUiQuery("+party/create Alpha")).toBe(false);
    expect(isBackgroundUiQuery("+party/invite Mitya")).toBe(false);
    expect(isBackgroundUiQuery("+party/accept 4")).toBe(false);
    expect(isBackgroundUiQuery("+law/report 104 go")).toBe(false);
    expect(isBackgroundUiQuery("+note me/route=hi")).toBe(false);
  });
});
