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
  prepareFreshBlackBox,
  prepareLawReportPreview,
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
      ) ?? state;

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
      ) ?? state;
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
      ) ?? state;
    expect(state.parties).toHaveLength(0);
    expect(state.invitations).toHaveLength(1);
  });

  it("parses +law receipts and preview confirmation banner", () => {
    let state = emptySquadAndLogState();
    state =
      foldSquadAndLogOutput(
        state,
        [
          "Your receipts of private sales of restricted goods:",
          "  sale 104: bought 5 munitions at stickney",
          "  sale 98: sold 2 explosives at ceres (reported)",
        ].join("\n"),
      ) ?? state;

    expect(state.lawReceipts).toEqual([
      {
        quoteId: "104",
        side: "bought",
        units: "5",
        good: "munitions",
        venue: "stickney",
        reported: false,
      },
      {
        quoteId: "98",
        side: "sold",
        units: "2",
        good: "explosives",
        venue: "ceres",
        reported: true,
      },
    ]);

    // Review B-17: Real server preview prints literal `<quote>`, resolved via prepareLawReportPreview
    state = prepareLawReportPreview(state, "104");
    state =
      foldSquadAndLogOutput(
        state,
        "Report Smuggler for that sale. You hand over the goods you bought. To file the report, type: +law/report <quote> go",
      ) ?? state;
    expect(state.pendingReportPreviewQuote).toBe("104");
    expect(state.pendingReportPreviewText).toContain("You hand over the goods you bought.");
    expect(buildLawReportCommand("104", false)).toBe("+law/report 104");
    expect(buildLawReportCommand("104", true)).toBe("+law/report 104 go");
  });

  it("parses +hull/box flight recorder trips with real MM-DD HH:MM stamps, seal lines, and sealed archive footers", () => {
    let state = prepareFreshBlackBox(emptySquadAndLogState());
    state =
      foldSquadAndLogOutput(
        state,
        [
          "06-01 08:00 out · surface from the bay of Phoenix",
          "  Valkyrie · Class I · ungoverned · license active · seal 9f8e7d6c",
          "06-01 11:30 in · returned",
          "06-02 04:15 out · port from Ceres Freeport · no seal",
          "… and 12 earlier lines are sealed in the box.",
        ].join("\n"),
      ) ?? state;

    expect(state.blackBoxTrips).toHaveLength(3);
    expect(state.blackBoxTrips[0]).toMatchObject({
      timestamp: "06-01 08:00",
      direction: "out",
      ungoverned: true,
      hasNoSeal: false,
    });
    expect(state.blackBoxTrips[0]!.sealDetail).toContain("seal 9f8e7d6c");
    expect(state.blackBoxTrips[1]!.direction).toBe("in");
    expect(state.blackBoxTrips[2]!.hasNoSeal).toBe(true);
    expect(state.blackBoxFooter).toContain("12 earlier lines");
  });

  it("parses +notes list with approval/staff markers and builds safe commands", () => {
    let state = emptySquadAndLogState();
    state =
      foldSquadAndLogOutput(
        state,
        [
          "Your notes:",
          "  route           [approved]  Stickney propellant run pays best on Tuesday.",
          "  contacts        [unapproved]  Ask Ilse about Dray-P lease.",
        ].join("\n"),
      ) ?? state;

    expect(state.notes).toEqual([
      {
        category: "route",
        approved: true,
        staffOnly: false,
        text: "Stickney propellant run pays best on Tuesday.",
      },
      {
        category: "contacts",
        approved: false,
        staffOnly: false,
        text: "Ask Ilse about Dray-P lease.",
      },
    ]);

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
    expect(buildNoteWriteCommand("me", "route_1", "Buy water ice")).toBe(
      "+note me/route_1=Buy water ice",
    );
    expect(buildNoteDeleteCommand("me", "route_1")).toBe("+note me/route_1=");
    expect(buildNoteWriteCommand("me", "bad/cat", "nope")).toBeNull();
  });

  it("silences only read-only squad/log queries and never silences mutating switches", () => {
    expect(isBackgroundUiQuery("+party")).toBe(true);
    expect(isBackgroundUiQuery("+law")).toBe(true);
    expect(isBackgroundUiQuery("+hull/box #91 24")).toBe(true);
    expect(isBackgroundUiQuery("+notes")).toBe(true);

    expect(isBackgroundUiQuery("+party/create Alpha")).toBe(false);
    expect(isBackgroundUiQuery("+party/invite Mitya")).toBe(false);
    expect(isBackgroundUiQuery("+party/accept 4")).toBe(false);
    expect(isBackgroundUiQuery("+law/report 104 go")).toBe(false);
    expect(isBackgroundUiQuery("+note me/route=hi")).toBe(false);
  });
});
