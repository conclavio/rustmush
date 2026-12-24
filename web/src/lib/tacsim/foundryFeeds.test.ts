import { describe, expect, it } from "vitest";
import { sample } from "../fixtures/recordedServer";
import { fleetCard, type FoundryCard, foundryCard, mountCards, pairCards, refitCards } from "./foundryFeeds";
import { asRow, type Row } from "./worldFeeds";

/** To an official of the foundry who stands there, owns three pairs and commands the cruiser. */
const official = sample("port_network_foundry.json");
/** To anybody else. */
const stranger = sample("port_network.json");
const foundry = (more: Row = {}) => ({ ...asRow(official["relay_foundry"]), ...more });
const fleet = (more: Row = {}) => ({ ...asRow(official["relay_fleet"]), ...more });
/** The halves of the player's pairs, in the order of the list. */
const HALVES = (asRow(foundry()["pairs"])["rows"] as Row[]).flatMap((pair) => (pair["halves"] as Row[]).map((half) => half["id"]));
const sends = ({ acts }: FoundryCard) => acts.map(({ label, command, reason, names }) => [label, command, reason, names]);

describe("the relay foundry", () => {
  it("shows its counts to an official who stands there, and to nobody else", () => {
    const full =
      "The relay registry can host 13 private pairs, and the foundry has issued 8 blanks for them; it takes no more.";
    const card = foundryCard(official["relay_foundry"]);
    expect(card).toMatchObject({ title: "Lunar entanglement foundry", state: "in service", tone: "accent" });
    expect(card.lines).toEqual([
      "It stands at Visiting Berth Gallery, and Concord Orbital Access runs it.",
      "Blanks: 0 received, 8 of 13 issued.",
      "Pairs made: 3 of 13.",
      "The starting blanks are issued.",
    ]);
    expect(sends(card)).toEqual([["Issue Stock", null, full, "the foundry issues its starting blanks once"]]);
    // No count and no zero, and no button.
    const other = foundryCard(stranger["relay_foundry"]);
    expect(other.lines).toEqual(["It stands at Visiting Berth Gallery, and Concord Orbital Access runs it."]);
    expect(other.acts).toEqual([]);
  });

  it("says that it is not there yet, that it needs repair, that its book does not read, and guesses nothing", () => {
    expect(foundryCard({ is_commissioned: false, facility_name: null, blanks: null, can_issue_stock: null })).toEqual({
      title: "The lunar relay foundry",
      state: "not commissioned yet",
      tone: "warn",
      lines: [],
      acts: [],
    });
    expect(foundryCard(foundry({ is_ready: false }))).toMatchObject({ state: "needs repair", tone: "warn" });
    expect(foundryCard(foundry({ blanks: { record_unreadable: true } })).lines.slice(1)).toEqual([
      "The counts of the foundry cannot be read.",
    ]);
    const bare = foundryCard({});
    expect(bare.state).toBe("state: unknown");
    expect(bare.lines).toEqual([
      "It stands at unknown, and unknown runs it.",
      "Blanks: unknown received, unknown of unknown issued.",
      "Pairs made: unknown of unknown.",
      "Whether the starting blanks are issued: unknown",
    ]);
    expect(sends(bare)[0]!.slice(0, 3)).toEqual(["Issue Stock", null, "The server did not say whether you can."]);
  });

  it("lists the player's pairs with their own halves, each with the one act of where it is", () => {
    const cards = pairCards(official["relay_foundry"]);
    expect(cards.map((card) => [card.title, card.state, card.lines[0], sends(card)[0]?.slice(0, 2)])).toEqual([
      ["Pair wo#00000000000000d1", "waits for you at the foundry", undefined, ["Collect", "+relaypair/collect wo#00000000000000d1"]],
      ["Pair wo#00000000000000d2", "collected", undefined, undefined],
      [`Your half ${HALVES[0]}`, "installed", "At Visiting Berth Gallery.", undefined],
      [`Your half ${HALVES[1]}`, "not installed", "At Visiting Berth Gallery.", ["Load", `+relaypair/load ${HALVES[1]}`]],
      ["Pair wo#00000000000000d3", "collected", undefined, undefined],
      [`Your half ${HALVES[2]}`, "not installed", "At Visiting Berth Gallery.", ["Load", `+relaypair/load ${HALVES[2]}`]],
      [`Your half ${HALVES[3]}`, "not installed", "At Visiting Berth Gallery.", ["Load", `+relaypair/load ${HALVES[3]}`]],
    ]);
    expect(pairCards(stranger["relay_foundry"])).toEqual([]);

    const half = (more: Row) => {
      const row = { id: "#5", place_name: "Long Vigil", is_aboard: true, is_installed: false, can_load: false, can_unload: true };
      return pairCards({ pairs: { rows: [{ halves: [{ ...row, ...more }] }] } })[1]!;
    };
    expect(half({})).toMatchObject({ state: "aboard", lines: ["Aboard the Long Vigil."] });
    expect(sends(half({}))).toEqual([["Unload", "+relaypair/unload #5", null, ""]]);
    const shut = "Stand at the carrier's dock gallery";
    expect(sends(half({ can_unload: false, unload_blocked_text: shut }))).toEqual([["Unload", null, shut, ""]]);
    expect(half({ is_installed: true })).toMatchObject({ state: "installed", acts: [] });
    expect(half({ is_installed: undefined, is_aboard: undefined, place_name: null })).toMatchObject({
      state: "installed: unknown",
      lines: ["At a place that is gone."],
    });
  });

  it("says nothing of a half that is not the player's", () => {
    const rows = asRow(foundry()["pairs"])["rows"] as Row[];
    const one = { ...rows[1]!, halves: (rows[1]!["halves"] as Row[]).slice(1) };
    const said = JSON.stringify(pairCards(foundry({ pairs: { rows: [one] } })));
    expect(said).toContain(HALVES[1]);
    expect(said).not.toMatch(/other|missing|lost|one of|half 1/i);
    expect(said).not.toContain(HALVES[0]);
  });

  it("discovers what stands installed here, and says neither whose it is nor where its mate is", () => {
    expect(mountCards(official["relay_foundry"])).toEqual([
      {
        title: "Relay pair 00000000000000d2 half 1 (5 tonnes)",
        state: "installed here",
        tone: "",
        lines: [
          "Discover files what you see here as intelligence.",
          "The first discovery of a pair also puts it in the public chronicle for good, with your name, and advances the Concord's campaign against private pairs.",
        ],
        acts: [
          {
            offered: true,
            disabled: false,
            reason: null,
            label: "Discover",
            command: `+relaypair/discover ${HALVES[0]}`,
            names: "puts this pair in the public chronicle for good, with your name",
          },
        ],
      },
    ]);
    expect(mountCards(stranger["relay_foundry"])).toEqual([]);
  });
});

describe("the relief cruiser", () => {
  it("says how far the program is, and what the player may do for it", () => {
    const card = fleetCard(official["relay_fleet"], official);
    expect(card).toMatchObject({ title: "A Half Afloat: the relief cruiser Long Vigil", state: "0 of 8 steps" });
    expect(card.lines).toEqual([
      "Payments: 0 of 6, 10000.00cr each.",
      "The Postmaster has not consented yet.",
      "No relay pair has been fitted to her yet.",
      "She does not relay now.",
    ]);
    expect(sends(card)).toEqual([
      ["Fund Fleet", "+relayfleet/fund", null, "pledges 6 payments of 10000.00cr from the Fleet treasury, the first one now"],
      ["Postmaster Consent", null, "The Postmaster's Exchange authority is required", "records the Postmaster's consent for good"],
      ["Remove Pair", null, "Fleet refit absent", "takes the relay pair out of the Long Vigil, and she cannot relay until it is fitted again"],
    ]);
    expect(sends(fleetCard(fleet({ can_consent: true, can_remove: true }), official)).map(([, command]) => command)).toEqual([
      "+relayfleet/fund",
      "+relayfleet/consent yes",
      "+relayfleet/remove",
    ]);
  });

  it("tells when the next payment is due to those who read it, in their own hours", () => {
    const line = (next_ic: unknown) =>
      fleetCard(fleet({ payments: { ...asRow(fleet()["payments"]), next_ic } }), official).lines[0]!;
    const now = official["now_ic"] as number;
    expect(line(now + 30 * 86_400)).toBe("Payments: 0 of 6, 10000.00cr each. The next one is due in 1d.");
    expect(line(now)).toContain("The next one is due now.");
    expect(line(null)).not.toContain("next");
  });

  it("says why it stands still, and whether she relays only to those who may know", () => {
    const lines = (more: Row) => fleetCard(fleet(more), official).lines.slice(1);
    expect(lines({ consent_given: true, is_refitted: true, is_mounted: true, is_relaying: null, repair_text: "Fleet front missing" })).toEqual([
      "The Postmaster has consented.",
      "Her relay pair is mounted.",
      "The program stands still: Fleet front missing",
    ]);
    expect(lines({ is_refitted: true, is_relaying: true }).slice(1)).toEqual([
      "Her relay pair has been taken out, and only that one can go back.",
      "She relays now.",
    ]);
    const bare = fleetCard({}, {});
    expect(bare.state).toBe("unknown of unknown steps");
    expect(bare.lines).toEqual([
      "Payments: unknown of unknown, unknown each.",
      "Whether the Postmaster has consented: unknown",
      "Whether a relay pair has been fitted to her: unknown",
      "Whether she relays: unknown",
      "The program stands still: unknown",
    ]);
    expect(bare.acts.every((act) => act.disabled)).toBe(true);
  });

  it("asks before the first pair is bound to her, and not when that one goes back", () => {
    const [first, second] = refitCards(official["relay_fleet"]);
    expect(first!.acts[0]).toMatchObject({ command: null, reason: expect.stringContaining("Refit needs both titled") });
    expect(sends(second!)).toEqual([
      ["Refit", "+relayfleet/refit wo#00000000000000d3", null, "binds pair wo#00000000000000d3 to the Long Vigil for good"],
    ]);
    expect(refitCards(fleet({ is_refitted: true }))[1]!.acts[0]!.names).toBe("");
    expect(refitCards(stranger["relay_fleet"])).toEqual([]);
  });
});
