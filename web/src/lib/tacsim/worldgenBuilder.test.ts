import { describe, expect, it } from "vitest";
import { isBackgroundUiQuery } from "./chatOffers";
import {
  buildProposalAnswerCommand,
  buildProposalFeedbackCommand,
  buildProposalGoCommand,
  buildProposalPlaceCommand,
  buildProposalShowCommand,
  buildProposalWithdrawCommand,
  emptyWorldgenBuilderState,
  foldWorldgenBuilderOutput,
} from "./worldgenBuilder";

describe("worldgenBuilder (Wave W)", () => {
  it("folds +build/status and +build/show proposals, questions, and findings", () => {
    let state = emptyWorldgenBuilderState();
    state = foldWorldgenBuilderOutput(
      state,
      [
        "2 proposal(s):",
        "  14 — needs answers — a cantina (Dim dockside noodle bar)",
        "  11 — ready — a shop (Tool crib near Bay 4)",
      ].join("\n"),
    ).next;

    expect(state.proposals).toHaveLength(2);
    expect(state.proposals[0]).toMatchObject({ id: "14", status: "needs answers" });

    state = foldWorldgenBuilderOutput(
      state,
      [
        "Proposal 14 — ready — by Nick — $0.12 over 2 call(s) (gemini)",
        "  request 7: a cantina — Dim dockside noodle bar",
        "  pack site.noodle@1 (site): 2 room, 1 npc",
        "  findings (0 blocking):",
        "    warn: narrow exit",
        "  questions:",
        "    1. What is the house special? — (unanswered)",
        "    2. Is smoking allowed? — No",
        "  next: +build/go 14",
      ].join("\n"),
    ).next;

    expect(state.selected).not.toBeNull();
    expect(state.selected?.id).toBe("14");
    expect(state.selected?.questions).toHaveLength(2);
    expect(state.selected?.questions[0]?.unanswered).toBe(true);
    expect(state.selected?.questions[1]?.unanswered).toBe(false);
    expect(state.selected?.findings).toEqual(["warn: narrow exit"]);
  });

  it("B-330: opens the proposal of an author with a hyphen in their name", () => {
    const { next } = foldWorldgenBuilderOutput(
      emptyWorldgenBuilderState(),
      "Proposal 14 — ready — by Mary-Ann — $0.12 over 2 call(s) (gemini-2)\n  request 7: a cantina — Noodle bar",
    );
    expect(next.selected).toMatchObject({
      id: "14",
      status: "ready",
      author: "Mary-Ann",
      meta: "$0.12 over 2 call(s) (gemini-2)",
    });
  });

  it("builds safe commands and respects silent read-only allowlist", () => {
    expect(buildProposalPlaceCommand("cantina", null, "Warm\nramen stall")).toBe(
      "+build/place cantina=Warm ramen stall",
    );
    expect(buildProposalPlaceCommand("shop", "Ceres=", "Parts shop")).toBe(
      "+build/place shop Ceres=Parts shop",
    );
    expect(buildProposalShowCommand("#14")).toBe("+build/show 14");
    expect(buildProposalAnswerCommand("14", 1, "Spicy miso")).toBe("+build/answer 14/1=Spicy miso");
    expect(buildProposalFeedbackCommand("14", "Add a back alley")).toBe(
      "+build/feedback 14=Add a back alley",
    );
    expect(buildProposalGoCommand("14")).toBe("+build/go 14");
    expect(buildProposalWithdrawCommand("14")).toBe("+build/withdraw 14");
    expect(buildProposalAnswerCommand("14", 0, "bad")).toBeNull();

    expect(isBackgroundUiQuery("+build")).toBe(true);
    expect(isBackgroundUiQuery("+build/status")).toBe(true);
    expect(isBackgroundUiQuery("+build/show 14")).toBe(true);
    expect(isBackgroundUiQuery("+build/place shop=Hi")).toBe(false);
    expect(isBackgroundUiQuery("+build/go 14")).toBe(false);
  });
});
