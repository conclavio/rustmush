import { describe, expect, it } from "vitest";
import { isBackgroundUiQuery } from "./chatOffers";
import {
  buildEndUserApplyCommand,
  buildNewRequestCommand,
  buildPayFineCommand,
  buildTicketCommentCommand,
  buildTicketReadCommand,
  emptyComplianceAndTicketsState,
  foldComplianceAndTicketsOutput,
  prepareFreshRecord,
} from "./complianceAndTickets";

describe("complianceAndTickets parsers, command builders, and silent query rules", () => {
  it("parses +record offenses, restrictions with unpaid fine IDs, standing loss, and impounded hulls", () => {
    let state = prepareFreshRecord(emptyComplianceAndTicketsState());
    state =
      foldComplianceAndTicketsOutput(
        state,
        [
          "Proven offenses:",
          "  Martian Republic: restricted sale, proven by witness, 2142-06-01 IC; fine #44 unpaid.",
          "Restrictions in force:",
          "  Martian Republic: its boards refuse your trade in restricted goods, and its Registry issues your account no new license. It lifts on paying fine #44, #45 and your standing rising above -10 (it is -15) through lawful work for it.",
          "Your standing where an offense is proven (paying a fine restores none of it):",
          "  Martian Republic: -15.",
          "The Registry holds the core fitted on the Phoenix impounded.",
        ].join("\n"),
      ) ?? state;

    expect(state.hasRecordData).toBe(true);
    expect(state.offenses).toHaveLength(1);
    expect(state.restrictions).toHaveLength(1);
    expect(state.restrictions[0]!.unpaidFineIds).toEqual(["44", "45"]);
    expect(state.standingLosses).toEqual([{ polity: "Martian Republic", score: -15 }]);
    expect(state.impoundedHulls).toEqual(["Phoenix"]);
    expect(buildPayFineCommand("44")).toBe("+debts/pay #44");
  });

  it("parses +enduser states including unlisted, armed preview, registered, and suspended", () => {
    let state = emptyComplianceAndTicketsState();
    state =
      foldComplianceAndTicketsOutput(
        state,
        "The Registry does not list you as a Class III end user. +enduser/apply registers you: 2500.00cr, once.",
      ) ?? state;
    expect(state.endUserStatus).toBe("unlisted");
    expect(state.endUserFeeText).toBe("2500.00cr");
    expect(state.endUserPreviewArmed).toBe(false);

    state =
      foldComplianceAndTicketsOutput(
        state,
        "The Registry registers you as a Class III end user for 2500.00cr, once. To register, type: +enduser/apply go",
      ) ?? state;
    expect(state.endUserPreviewArmed).toBe(true);
    expect(buildEndUserApplyCommand(false)).toBe("+enduser/apply");
    expect(buildEndUserApplyCommand(true)).toBe("+enduser/apply go");

    state =
      foldComplianceAndTicketsOutput(
        state,
        "The Registry lists you as a Class III end user: 2500.00cr paid, account #309.",
      ) ?? state;
    expect(state.endUserStatus).toBe("registered");
    expect(state.endUserAccountId).toBe("309");
    expect(state.endUserPreviewArmed).toBe(false);
  });

  it("parses +jobs list, +job detail + comments, and sanitizes request/comment commands", () => {
    let state = emptyComplianceAndTicketsState();
    state =
      foldComplianceAndTicketsOutput(
        state,
        [
          " Job  Queue    Status       Title                          Opener / Assignee",
          "  12  REQ      Open         Stuck at Stickney dock         Nadia / -",
          "  15  REQ      In progress  Charter name typo              Nadia / Staffer",
        ].join("\n"),
      ) ?? state;

    expect(state.tickets).toHaveLength(2);
    expect(state.tickets[0]).toMatchObject({
      id: "12",
      queue: "REQ",
      status: "Open",
      title: "Stuck at Stickney dock",
      opener: "Nadia",
      assignee: "-",
    });
    expect(state.tickets[1]!.status).toBe("In progress");

    state =
      foldComplianceAndTicketsOutput(
        state,
        [
          "Job 12 [REQ] -- Stuck at Stickney dock",
          "Status: Open   Opener: Nadia   Assignee: (none)",
          "Opened: 10m ago   Updated: 5m ago",
          "Comments:",
          "  1. Nadia (10m ago): Airlock door did not release.",
          "  2. Staffer (5m ago): Checking berth clamps now.",
        ].join("\n"),
      ) ?? state;

    expect(state.selectedTicket).toMatchObject({
      id: "12",
      queue: "REQ",
      title: "Stuck at Stickney dock",
      status: "Open",
      opener: "Nadia",
      assignee: "(none)",
    });
    expect(state.selectedTicket!.comments).toHaveLength(2);
    expect(state.selectedTicket!.comments[1]!.text).toContain("berth clamps");

    expect(buildTicketReadCommand("12")).toBe("+job #12");
    expect(buildNewRequestCommand("Berth issue", "Clamps stuck at Stickney")).toBe(
      "+request Berth issue=Clamps stuck at Stickney",
    );
    expect(buildTicketCommentCommand("12", "Still stuck")).toBe("+job/comment #12=Still stuck");
    expect(buildNewRequestCommand("", "no title")).toBeNull();
  });

  it("silences read-only record, enduser, jobs, and bare +job queries while preserving mutations", () => {
    expect(isBackgroundUiQuery("+record")).toBe(true);
    expect(isBackgroundUiQuery("+enduser")).toBe(true);
    expect(isBackgroundUiQuery("+enduser/show")).toBe(true);
    expect(isBackgroundUiQuery("+jobs")).toBe(true);
    expect(isBackgroundUiQuery("+job #12")).toBe(true);

    expect(isBackgroundUiQuery("+enduser/apply")).toBe(false);
    expect(isBackgroundUiQuery("+enduser/apply go")).toBe(false);
    expect(isBackgroundUiQuery("+request Bug=Help")).toBe(false);
    expect(isBackgroundUiQuery("+job/comment #12=Hi")).toBe(false);
  });
});
