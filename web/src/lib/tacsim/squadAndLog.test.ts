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
  emptySquadAndLogState,
  foldSquadAndLogOutput,
} from "./squadAndLog";

describe("squadAndLog parsers, safe command builders, and silent query hygiene", () => {
  it("parses +party active rosters, member roles, pending invites, and invitations", () => {
    let state = emptySquadAndLogState();
    state =
      foldSquadAndLogOutput(
        state,
        [
          "Parties you are in:",
          "  4 Stickney Escort — forming, led by Nadia (#10)",
          "      Nadia (#10) [Lead], Mitya (#12) [Gunner]",
          "      invited: Leila (#15), Dov (#18)",
          "  5 Belt Survey — locked to a job, led by Mitya (#12)",
          "      Mitya (#12), Nadia (#10)",
          "Invitations:",
          "  9 Isidis Run — from Ilse (#20) (+party/accept 9 or +party/decline 9)",
        ].join("\n"),
      ).next;

    expect(state.parties).toHaveLength(2);
    expect(state.parties[0]).toMatchObject({
      id: "4",
      name: "Stickney Escort",
      status: "forming",
      isLocked: false,
      leader: "Nadia (#10)",
      members: [
        { name: "Nadia (#10)", role: "Lead" },
        { name: "Mitya (#12)", role: "Gunner" },
      ],
      invited: ["Leila (#15)", "Dov (#18)"],
    });
    expect(state.parties[1]!.isLocked).toBe(true);
    expect(state.invitations).toEqual([
      { partyId: "9", partyName: "Isidis Run", fromLeader: "Ilse (#20)" },
    ]);

    // Review B-13: Kick, uninvite, and role commands extract `#id` from real `Name (#id)` actor format
    expect(buildPartyKickCommand("Mitya (#12)", "4")).toBe("+party/kick 4 #12");
    expect(buildPartyUninviteCommand("Leila (#15)", "4")).toBe("+party/uninvite 4 #15");
    expect(buildPartyRoleCommand("Mitya (#12)", "Gunner", "4")).toBe("+party/role 4 #12=Gunner");

    // Review B-13: Fresh +party reply omitting empty Invitations clears stale invitation cards
    state =
      foldSquadAndLogOutput(
        state,
        [
          "Parties you are in:",
          "  4 Stickney Escort — forming, led by Nadia (#10)",
          "      Nadia (#10) [Lead], Mitya (#12) [Gunner]",
        ].join("\n"),
      ).next;
    expect(state.parties).toHaveLength(1);
    expect(state.invitations).toHaveLength(0);

    // Fresh +party reply with only Invitations clears stale party cards
    state =
      foldSquadAndLogOutput(
        state,
        [
          "Invitations:",
          "  11 Ceres Convoy — from Ilse (#20) (+party/accept 11 or +party/decline 11)",
        ].join("\n"),
      ).next;
    expect(state.parties).toHaveLength(0);
    expect(state.invitations).toHaveLength(1);
  });

  it("builds the commands", () => {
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

  it("silences only read-only squad/log queries and never silences mutating switches", () => {
    expect(isBackgroundUiQuery("+party")).toBe(true);
    expect(isBackgroundUiQuery("+hull/box #91 24")).toBe(false);
    // Their windows read feeds, so what a player asks for shows in the log.
    expect(isBackgroundUiQuery("+law")).toBe(false);
    expect(isBackgroundUiQuery("+notes")).toBe(false);

    expect(isBackgroundUiQuery("+party/create Alpha")).toBe(false);
    expect(isBackgroundUiQuery("+party/invite Mitya")).toBe(false);
    expect(isBackgroundUiQuery("+party/accept 4")).toBe(false);
    expect(isBackgroundUiQuery("+law/report 104 go")).toBe(false);
    expect(isBackgroundUiQuery("+note me/route=hi")).toBe(false);
  });
});
