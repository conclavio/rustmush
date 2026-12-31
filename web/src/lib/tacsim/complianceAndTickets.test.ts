import { describe, expect, it } from "vitest";
import {
  buildNewRequestCommand,
  buildPayFineCommand,
  buildTicketCommentCommand,
} from "./complianceAndTickets";

describe("the commands of the fines and the tickets", () => {
  it("builds the commands for a fine, a request and a reply", () => {
    expect(buildPayFineCommand("44")).toBe("+debts/pay #44");
    expect(buildNewRequestCommand("Berth issue", "Clamps stuck at Stickney")).toBe(
      "+request Berth issue=Clamps stuck at Stickney",
    );
    expect(buildTicketCommentCommand("12", "Still stuck")).toBe("+job/comment #12=Still stuck");
    expect(buildNewRequestCommand("", "no title")).toBeNull();
  });
});
