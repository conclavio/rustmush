import { describe, expect, it } from "vitest";

import { sample } from "../fixtures/recordedServer";
import {
  interceptedBy,
  isBusy,
  journeyCard,
  lookoutCards,
  secondsSince,
  stopCards,
  watchingCard,
} from "./travelFeeds";
import type { Row } from "./worldFeeds";

const watcher = sample("atlas_travel.json");
const passenger = sample("atlas_travel_passenger.json");
const frame: Row = { now_ic: 1_000, now_utc: 500 };
/** Somebody on their own feet, before the first checkpoint. */
const walker: Row = {
  ...(passenger["journey"] as Row),
  kind: "road", vehicle: null, way: "North Ridge Road", at: "Depot", next: { name: "Gate Seven", due_ic: 1_000 + 24 * 125 },
  arrival_ic: 1_000 + 24 * 600, held: null, destination: "Rim Camp", can_cancel: true, cancel_blocked_text: null, turns_back: true,
};
const watch = (values: Row): Row => ({ ...(watcher["watch"] as Row), ...values });
const none = { rows: [], total: 0, truncated: false };

describe("a journey", () => {
  it("says of a passenger what stopped the vehicle, and has no button for them", () => {
    expect(journeyCard(passenger["journey"], passenger, 0)).toEqual({
      title: "Aboard the Studio Tour Bus, on the Studio Tour",
      lines: ["Stopped at Water Tower by Watcher, 0s ago.", "Next is Forecourt & Bus Stop."],
      act: null,
    });
    expect(journeyCard(passenger["journey"], passenger, 61).lines[0]).toBe("Stopped at Water Tower by Watcher, 1m ago.");
  });

  it("counts down in real time from the clock of the server", () => {
    const card = (passed: number) => journeyCard(walker, frame, passed);
    expect(card(0)).toMatchObject({
      title: "On the North Ridge Road",
      lines: [
        "Past Depot.",
        "Next is Gate Seven, in about 2m.",
        "Arrives in about 10m.",
        "You go to Rim Camp.",
        "Turn Back takes you to the room you left.",
      ],
      act: { label: "Turn Back", command: "+travel/cancel", disabled: false },
    });
    expect(card(100).lines.slice(1, 3)).toEqual(["Next is Gate Seven, in about 25s.", "Arrives in about 8m."]);
    expect(card(200).lines[1]).toBe("Next is Gate Seven, now.");

    const answer = { ...frame };
    expect([secondsSince(answer, 5_000), secondsSince(answer, 9_000), secondsSince(answer, 4_000)]).toEqual([0, 4, 0]);
  });

  it("says before the press that somebody stays on the road, and is off while the server does not say", () => {
    const later = journeyCard({ ...walker, turns_back: false }, frame, 0);
    expect(later.act).toMatchObject({ label: "Stop Here", command: "+travel/cancel" });
    expect(later.lines.at(-1)).toBe("Stop Here leaves you on the road, where you are.");
    const { turns_back: _, ...blind } = walker;
    const card = journeyCard(blind, frame, 0);
    expect(card.act).toMatchObject({ disabled: true, command: null, reason: expect.stringContaining("did not say whether it takes you back") });
    expect(card.lines.join()).not.toContain("Turn Back");
  });

  it("has a ship, a road that they are stranded on, and a way without a name", () => {
    const at = (values: Row) => journeyCard({ ...walker, can_cancel: false, ...values }, frame, 0);
    expect(at({ kind: "ship", vehicle: "Phoenix" })).toEqual({
      title: "Aboard the Phoenix, under way",
      lines: ["+travel/status says where she is bound and when she arrives.", "She may have docked since. Refresh looks again."],
      act: null,
    });
    const ends = "+travel lists the ends of the road that you can go to.";
    expect(at({ kind: "stranded" })).toEqual({ title: "Stopped on the North Ridge Road", lines: ["At Depot.", ends], act: null });
    // A restart forgets where they were.
    expect(at({ kind: "stranded", at: null }).lines).toEqual(["Where on the road is not known any more.", ends]);
    expect(at({ way: null }).title).toBe("On the way");
  });

  it("calls what is not there unknown", () => {
    expect(journeyCard({}, {}, 0)).toMatchObject({ title: "Your journey: unknown", lines: [], act: { disabled: true } });
    expect(journeyCard({ kind: "road" }, {}, 0)).toMatchObject({
      title: "On the unknown",
      lines: [
        "Past unknown. Whether somebody stopped it: unknown",
        "Next: unknown",
        "Arrives at an unknown time.",
        "Where you go: unknown",
      ],
      act: { disabled: true, reason: "The server did not say whether you can." },
    });
  });
});

describe("a watch", () => {
  it("ends, and another waits for that", () => {
    expect(watchingCard(watcher["watch"])).toMatchObject({
      title: "You watch Water Tower",
      lines: ["On the Studio Tour.", "Whatever comes along stops in front of you."],
      act: { label: "End Watch", command: "+stakeout/end" },
    });
    expect(lookoutCards(watcher["watch"]).map((card) => [card.title, card.lines[0], card.act?.command, card.act?.reason])).toEqual(
      ["Security Gate", "Water Tower"].map((name) => [
        name, "On the Studio Tour.", null, "You are already staking a checkpoint out (+stakeout/end first).",
      ]),
    );
    expect(watchingCard(watch({ watching: null }))).toMatchObject({ title: "You watch no checkpoint", act: null });
    expect(watchingCard({})).toMatchObject({ title: "What you watch: unknown", act: null });
  });

  it("goes to a checkpoint by its whole name, and names every road past it", () => {
    const rows = [{ name: "Gate", ways: ["Ridge Road", "Rim Way"], can_watch: true, watch_blocked_text: null }, {}];
    const [gate, blind] = lookoutCards(watch({ checkpoints: { ...none, rows } }));
    expect(gate).toMatchObject({ lines: ["On the Ridge Road, the Rim Way."], act: { command: "+stakeout Gate" } });
    expect(blind).toMatchObject({ title: "unknown", lines: ["On: unknown"], act: { disabled: true } });
  });
});

describe("whom the player stops", () => {
  const cards = (values: Row, passed = 0) => stopCards(watch(values), { ...watcher }, passed);

  it("goes by number, and a hold says when it ends", () => {
    expect(cards({}).map(({ title, lines, act }) => [title, lines, act?.command ?? act?.reason])).toEqual([
      [
        "Studio Tour Bus stands here",
        ["Board it and it will take you.", "It may have left since. Refresh looks again."],
        "The Studio Tour Bus is already stopped here.",
      ],
      ["You wait for Ann", ["If they come to where you are, you stop them."], "+intercept/release #92"],
      ["You hold Studio Tour Bus at Water Tower", ["It lasts as long as somebody stays at the checkpoint."], "+intercept/release #2"],
    ]);
    const hold = (values: Row, passed = 0) =>
      cards({ holding: { ...none, rows: [{ id: "#2", name: "Bus", at: "Gate", by: "intercept", ends_utc: 1_218 + 600, ...values }] } }, passed)[2]!.lines;
    expect(hold({})).toEqual(["It ends by itself in about 10m."]);
    expect(hold({}, 300)).toEqual(["It ends by itself in about 5m."]);
    expect(hold({}, 700)).toEqual(["It ends by itself now."]);
    expect(hold({ ends_utc: null })).toEqual(["It ends by itself at an unknown time."]);
    expect(hold({ by: undefined })).toEqual(["It ends by itself at an unknown time."]);
  });

  it("holds the vehicle that stands here from its gate", () => {
    const here = { id: "#2", name: "Bus", can_hold: true, hold_blocked_text: null };
    expect(cards({ vehicle_here: here })[0]!.act).toMatchObject({ label: "Hold Vehicle", command: "+intercept #2" });
    // Without its number it is another one, or none.
    expect(cards({ vehicle_here: { ...here, id: "Bus" } })[0]!.act).toMatchObject({ disabled: true, command: null });
  });

  // 53c §3.15: that the other is under way is not to be learned here.
  it("says the same of whom they wait for, whatever the other does", () => {
    const words = (values: Row) => JSON.stringify(cards(values)[1]);
    const ann = { id: "#92", name: "Ann" };
    expect(words({ waiting_for: { ...ann, at: "Water Tower", next: { name: "Gate" }, is_under_way: true } })).toBe(words({ waiting_for: ann }));
    expect(words({ waiting_for: ann })).not.toMatch(/way|travel|arriv|near/i);
    expect(cards({ waiting_for: null })[1]).toEqual({ title: "You wait for nobody", lines: [], act: null });
  });

  it("calls what is not there unknown", () => {
    expect(stopCards({}, {}, 0).map((card) => card.title)).toEqual(["A vehicle here: unknown", "Whom you wait for: unknown"]);
    expect(stopCards({ vehicle_here: null, waiting_for: {}, holding: { rows: [{}] } }, {}, 0)).toMatchObject([
      { title: "No vehicle stands here", lines: ["Refresh looks again."] },
      { title: "You wait for unknown", act: { disabled: true } },
      { title: "You hold unknown at unknown", act: { disabled: true } },
    ]);
  });

  it("knows what goes on, and what a typed name got", () => {
    const idle = watch({ watching: null, waiting_for: null, holding: none });
    expect([isBusy(null, idle), isBusy(walker, idle), isBusy(null, watcher["watch"])]).toEqual([false, true, true]);
    expect(isBusy(null, watch({ watching: null, waiting_for: null }))).toBe(true);
    expect(interceptedBy("ann", watcher["watch"])).toEqual(["#92"]);
    expect(interceptedBy("tour bus", watcher["watch"])).toEqual(["#2"]);
    expect(interceptedBy("#2", watcher["watch"])).toEqual(["#2"]);
    expect([interceptedBy("own", {}), interceptedBy("Gil", watcher["watch"])]).toEqual([[], []]);
  });
});
