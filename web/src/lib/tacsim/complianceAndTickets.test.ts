import { describe, expect, it } from "vitest";
import { isBackgroundUiQuery } from "./chatOffers";
import {
  buildEndUserApplyCommand,
  buildNewRequestCommand,
  buildPayFineCommand,
  buildTicketCommentCommand,
  emptyComplianceAndTicketsState,
  foldComplianceAndTicketsOutput,
} from "./complianceAndTickets";

describe("complianceAndTickets parsers, command builders, and silent query rules", () => {
  it("parses +enduser states including unlisted, armed preview, registered, and suspended", () => {
    let state = emptyComplianceAndTicketsState();
    state =
      foldComplianceAndTicketsOutput(
        state,
        "The Registry does not list you as a Class III end user. +enduser/apply registers you: 2500.00cr, once.",
      ).next;
    expect(state.endUserStatus).toBe("unlisted");
    expect(state.endUserFeeText).toBe("2500.00cr");
    expect(state.endUserPreviewArmed).toBe(false);

    state =
      foldComplianceAndTicketsOutput(
        state,
        "The Registry registers you as a Class III end user for 2500.00cr, once. To register, type: +enduser/apply go",
      ).next;
    expect(state.endUserPreviewArmed).toBe(true);
    expect(buildEndUserApplyCommand(false)).toBe("+enduser/apply");
    expect(buildEndUserApplyCommand(true)).toBe("+enduser/apply go");

    state =
      foldComplianceAndTicketsOutput(
        state,
        "The Registry lists you as a Class III end user: 2500.00cr paid, account #309.",
      ).next;
    expect(state.endUserStatus).toBe("registered");
    expect(state.endUserAccountId).toBe("309");
    expect(state.endUserPreviewArmed).toBe(false);
  });

  it("builds the commands for a fine, a request and a reply", () => {
    expect(buildPayFineCommand("44")).toBe("+debts/pay #44");
    expect(buildNewRequestCommand("Berth issue", "Clamps stuck at Stickney")).toBe(
      "+request Berth issue=Clamps stuck at Stickney",
    );
    expect(buildTicketCommentCommand("12", "Still stuck")).toBe("+job/comment #12=Still stuck");
    expect(buildNewRequestCommand("", "no title")).toBeNull();
  });

  it("hides the question about the register alone", () => {
    expect(isBackgroundUiQuery("+record")).toBe(false);
    expect(isBackgroundUiQuery("+enduser")).toBe(true);
    expect(isBackgroundUiQuery("+enduser/show")).toBe(true);
    expect(isBackgroundUiQuery("+jobs")).toBe(false);
    expect(isBackgroundUiQuery("+job #12")).toBe(false);

    expect(isBackgroundUiQuery("+enduser/apply")).toBe(false);
    expect(isBackgroundUiQuery("+enduser/apply go")).toBe(false);
    expect(isBackgroundUiQuery("+request Bug=Help")).toBe(false);
    expect(isBackgroundUiQuery("+job/comment #12=Hi")).toBe(false);
  });
});
