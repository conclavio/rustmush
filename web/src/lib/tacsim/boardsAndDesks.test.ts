// The boards, the desks and the planners (review 53a, unit TD-3). The words come from the server's own source,
// so a sentence that changes there fails here.

import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { describe, expect, it, vi } from "vitest";

import { parseChartFrame } from "../chart";
import { TacsimPortStore } from "../stores/tacsim.svelte";
import {
  buildCoopDormancyAndReleaseGuard,
  buildInterplanetaryCorridorMatrixPlanner,
  buildJobAndTradeStackPlan,
  buildLandingTwrAndThrottleOptimizer,
  buildOuterSystemArbitragePlanner,
  buildPortServicesAndReleaseFeeAdvisor,
  buildShipyardHullCommissionScheduler,
  buildSpaceInterdictionThreatAdvisor,
  buildSurfaceRaiderThreatAdvisor,
  buildWorkshopLaborScheduleAdvisor,
  evaluateAndRankJobBoardCards,
  parseActiveContractsLines,
  parseJobBoardLines,
  parseSortiePlanningAndStationLines,
  parseTreasuryGovernanceLines,
  parseFacilityWorkOrderLines,
  parseWreckAndLedgerLines,
  planLabel,
  SequentialBatchDispatcher,
} from "./economy";
import { CORRIDOR_DESTINATIONS, venueNamed } from "./trade";

const rust = (path: string) => readFileSync(resolve(process.cwd(), "../crates", path), "utf8");
const one = (source: string, pattern: RegExp): string => {
  const found = pattern.exec(source)?.[1];
  if (!found) throw new Error(`the server no longer says ${pattern}`);
  return found.replaceAll("\\n", "\n");
};
const say = (words: string, values: Record<string, string>): string =>
  Object.entries(values).reduce((line, [name, value]) => line.replaceAll(`{${name}}`, value), words);

type LaneEntry = { kind: string; def: { label: string; location: string; venue: string; routes: Record<string, string[]> } };
const LANE = (
  JSON.parse(rust("tacsim/content/lane/ceres_phobos.json")) as { entries: Record<string, LaneEntry> }
).entries;
const PORTS = Object.entries(LANE)
  .filter(([, entry]) => entry.kind === "port")
  .map(([id, { def }]) => ({ id, venue: def.venue, name: LANE[def.location]!.def.label, clears: Object.keys(def.routes) }));

function store() {
  const asked: string[] = [];
  const port = new TacsimPortStore({
    hasPanel: () => true,
    subscribePanel: (feed: string) => {
      asked.push(feed);
      return true;
    },
    sendCommand: vi.fn(),
    selfCharacterId: () => "#7",
  } as unknown as ConstructorParameters<typeof TacsimPortStore>[0]);
  return { port, asked };
}
/** The store after the player sent `command` and the server answered with `lines`. */
function answer(port: TacsimPortStore, command: string, ...lines: string[]) {
  port.recordOutboundCommand(command);
  for (const line of lines) port.observeSys(line);
}

describe("the job board", () => {
  const SERVICES = rust("mush-market/src/services.rs");
  const WAGES = rust("tacsim/src/detachment/crew/wages.rs");
  const JOB = one(SERVICES, /JOB_LINE: &str = "([^"]+)"/);
  const TAKE = one(SERVICES, /JOB_TAKE: &str = "([^"]+)"/);
  const HIRE = say(one(WAGES, /BOARD_SUBJECT: &str = "([^"]+)"/), { rank: "rating", duties: "mining, technician" });
  const listing = (name: string) => [
    say(JOB, { kind: "Crew", subject: HIRE, pay: "10.00cr to open", bond: "" }),
    say(TAKE, {
      term: one(SERVICES, /TERM_DAILY: &str = "([^"]+)"/),
      poster: name,
      take: say(one(WAGES, /BOARD_TAKE: &str = "([^"]+)"/), { name }),
    }),
  ];

  it("shows a card with a page button for each person who lists themselves for hire (B-060)", () => {
    const { port } = store();
    answer(port, "+market/jobs crew", "Jobs on this board (2):", ...listing("Mara Vale"), ...listing("Mara Quint"));
    const cards = parseJobBoardLines(port.jobBoardLines);
    expect(cards.map((c) => [c.kind, c.subject, c.poster, c.primaryLabel, c.primaryCommand])).toEqual([
      ["Crew", HIRE, "Mara Vale", "Page", "page Mara Vale="],
      ["Crew", HIRE, "Mara Quint", "Page", "page Mara Quint="],
    ]);
    // The page keys the row, and two people can share a first name.
    expect(new Set(cards.map((c) => c.id)).size).toBe(2);
    // The server marks no page as its offer. A command it did not mark still draws no card.
    port.recordOutboundCommand("+market/jobs");
    const before = port.jobBoardLines.length;
    port.observeSys(say(TAKE, { term: "due today", poster: "Mara", take: "+haul/accept 1" }));
    expect(port.jobBoardLines).toHaveLength(before);
  });

  it("knows a port by its whole name, for a contract, a job and the planner (B-082)", () => {
    expect(PORTS).toHaveLength(CORRIDOR_DESTINATIONS.length);
    for (const { id, venue, name } of PORTS) {
      for (const words of [venue, name, id, name.toUpperCase()]) expect(venueNamed(words)?.id, words).toBe(venue);
      const [contract] = parseActiveContractsLines([
        `job7 10 metal concentrate on hire from Stickney Yards to ${name}: yours: due in 3 IC days`,
      ]).contracts;
      expect(contract?.destinationPortId, name).toBe(venue);
      const [job] = evaluateAndRankJobBoardCards({
        cards: parseJobBoardLines([
          `Haul: carry 10 metal concentrate to ${name} (duty 5%). Pays 100.00cr, bond 10.00cr.`,
          "  due today; posted by Station. Take it: +haul/accept 7",
        ]),
        hasHoldCapacity: false,
        availCreditsMinor: 0,
      }).cards;
      expect(job?.economics.destinationPortId, name).toBe(venue);
      expect(job?.economics.destinationPortLabel, name).toBe(name);
      const origin = venue === "stickney" ? "ceres" : "stickney";
      const plan = buildJobAndTradeStackPlan([job!.card], { venueId: origin, creditsMinor: 1_000_000 }, venue);
      expect(plan.matchedJobCount, name).toBe(1);
    }
    for (const part of ["freeport", "commons", "Vesta", ""]) expect(venueNamed(part === "commons" ? "The Commons" : part)).toBeNull();
  });
});

describe("a plan button", () => {
  const cards = (venueId: string, clearedVenues: string[] | null) => {
    const trade = { venueId, clearedVenues, creditsMinor: 1_000_000 };
    const landing = buildLandingTwrAndThrottleOptimizer(trade);
    return [
      buildPortServicesAndReleaseFeeAdvisor(trade).planWorkshopPortCommand,
      buildWorkshopLaborScheduleAdvisor(trade, null).planWorkshopCommand,
      buildCoopDormancyAndReleaseGuard(trade).planCeresCommand,
      buildSurfaceRaiderThreatAdvisor(trade).planSafeSiteCommand,
      buildSpaceInterdictionThreatAdvisor(trade).planDirectCommand,
      buildShipyardHullCommissionScheduler(trade).planHeavyYardCommand,
      buildInterplanetaryCorridorMatrixPlanner(trade).planCoreLegCommand,
      buildOuterSystemArbitragePlanner(trade).planTopRunCommand,
      landing.planCeresSafeCommand,
      landing.planEcoOrbitalCommand,
    ];
  };

  it("names only a port that the port here clears for, and is not there when it clears for none (B-063)", () => {
    for (const { venue, clears } of PORTS) {
      for (const command of cards(venue, clears).filter(Boolean)) {
        expect(clears, `${venue}: ${command}`).toContain(/^\+ship\/plan (\w+)/.exec(command)?.[1]);
      }
      // Before the chart of this port is read, no button guesses.
      expect(cards(venue, null).filter(Boolean), venue).toEqual([]);
    }
    expect(cards("stickney", ["ceres", "isidis"])[0]).toBe("+ship/plan ceres");
    expect(cards("luna", ["deimos", "titan"])[0]).toBe("");
    expect(planLabel("+ship/plan luna throttle=250")).toBe("Plan Aitken Highport");
  });

  it("reads the cleared ports from the sky chart, and asks for the chart again at the next port (B-063)", () => {
    const { port, asked } = store();
    const chart = (venue: string) => {
      const at = PORTS.find((p) => p.venue === venue)!;
      const shipped = JSON.parse(readFileSync(resolve(process.cwd(), "src/lib/fixtures/chart/sky_chart.json"), "utf8")) as {
        chart: { routes: object[]; vantage: object };
      };
      const frame = parseChartFrame({
        ...shipped,
        chart: {
          ...shipped.chart,
          vantage: { ...shipped.chart.vantage, port: at.name },
          routes: at.clears.map((to) => ({ ...shipped.chart.routes[0], venue: to })),
        },
      });
      if (!frame) throw new Error("the chart did not read");
      port.observeSkyChart(frame);
    };
    const docked = (id: string) =>
      port.observePortTrade({ venue: null, ship: { hull_id: 7, name: "Lark", docked: true, port: id } });
    docked("ceres_port");
    expect(port.trade.clearedVenues).toBeNull();
    expect(asked).toEqual(["sky.chart"]);
    chart("ceres");
    expect(port.trade.clearedVenues).toEqual(PORTS.find((p) => p.venue === "ceres")!.clears);
    docked("luna_port");
    expect(port.trade.clearedVenues).toBeNull();
    docked("luna_port");
    expect(asked).toEqual(["sky.chart", "sky.chart"]);
    chart("luna");
    expect(port.trade.clearedVenues).toEqual(["deimos", "titan"]);
  });
});

describe("the desks", () => {
  it("read a ship's mind from the server's own two lines (B-079)", () => {
    const ABOARD = one(rust("tacsim/src/port/ship_mind.rs"), /MIND_ABOARD: &str = "([^"]+)"/);
    expect(ABOARD).toContain("\n");
    const { port } = store();
    answer(port, "+ship/mind", say(ABOARD, { mind: "Line Sentry", name: "Slack Water", licence: "42", class: "II" }));
    expect(parseWreckAndLedgerLines(port.wreckAndLedgerLines).shipMind).toMatchObject({
      state: "sealed", mindName: "Line Sentry", hullName: "Slack Water", licenseId: "42", coreClass: "II", refitBlocked: true,
    });
  });

  it("build the station commands from the unit's name, which is all that the server prints (B-080)", () => {
    const COMMANDS = rust("mush-sim/src/commands.rs");
    const row = one(COMMANDS, /"(  \{\} — `\{station\}` \(\{role\}\)\{mark\})"/)
      .replace("{}", "Slack Water").replace("{station}", "helm").replace("{role}", "operator").replace("{mark}", "");
    const seat = one(COMMANDS, /"(  \{\} — `\{\}` \(seat: you are directing \{\}\) \[FOCUSED\])"/)
      .replace("{}", "Tally Ho").replace("{}", "gun").replace("{}", "Anya");
    const STATION = rust("mush-sim/src/station.rs");
    const driving = one(STATION, /"(You are driving `\{station\}` on \{\}\.)"/).replace("{station}", "helm").replace("{}", "Slack Water");
    const { port } = store();
    answer(port, "+stations", "Your billets:", row, seat);
    // The desk also shows what \`@station/show\` says.
    answer(port, "@station/show", driving);
    const desk = parseSortiePlanningAndStationLines([...port.sortiePlanningLines, "Your billets:", row, seat, driving]);
    expect(desk.billets).toMatchObject([
      {
        unitLabel: "Slack Water",
        focusCommand: "+focus Slack Water/helm",
        releaseCommand: "@station/release Slack Water/helm",
        cancelCommand: "@station/cancel Slack Water/helm",
      },
      // A crew member's seat is left with \`+seat/leave\`: the server refuses these there.
      { unitLabel: "Tally Ho", focusCommand: null, releaseCommand: null, cancelCommand: null },
    ]);
    expect(desk).toMatchObject({ drivingUnit: "Slack Water", drivingStation: "helm" });
    const directing = one(STATION, /"(You are directing \{\} at `\{station\}` on \{\}\.)"/)
      .replace("{}", "Anya").replace("{station}", "gun").replace("{}", "Tally Ho");
    expect(parseSortiePlanningAndStationLines([directing]).drivingUnit).toBeNull();
  });

  it("drop a list's old rows and its old page mark when the new answer starts (B-081)", () => {
    const { port } = store();
    const approval = (id: number) => `#${id} — requested by Mara, 1 approval(s) so far, account(s) #3`;
    const approvals = () => parseTreasuryGovernanceLines(port.treasuryDeskLines).approvals.map((a) => a.id);
    answer(port, "@account/list", "#3 Till tacsim:credit = 100.00cr [active]");
    answer(port, "@econ/approvals", approval(7), approval(8));
    expect(approvals()).toEqual(["7", "8"]);
    // Nothing goes before the answer does, and no other list goes with it.
    port.recordOutboundCommand("@econ/approvals");
    expect(approvals()).toEqual(["7", "8"]);
    port.observeSys(approval(8));
    expect(approvals()).toEqual(["8"]);
    expect(parseTreasuryGovernanceLines(port.treasuryDeskLines).accounts).toHaveLength(1);

    const order = (digit: string, state = "running") => `wo#${digit.repeat(16)}: ${state}`;
    const orders = () => {
      const desk = parseFacilityWorkOrderLines(port.facilityWorkOrderLines);
      return [desk.workOrders.map((o) => o.id.slice(3, 4)), desk.workOrdersNextAfter];
    };
    const more = "(more: @wo/list =cursor1)";
    answer(port, "@wo/list", order("a"), order("b"), more);
    expect(orders()).toEqual([["a", "b"], "cursor1"]);
    // The next page keeps the first, and the last page has no mark of its own.
    answer(port, "@wo/list =cursor1", order("c"));
    expect(orders()).toEqual([["a", "b", "c"], null]);
    answer(port, "@wo/list", order("c"));
    expect(orders()).toEqual([["c"], null]);
    answer(port, "@wo/list", "(no work orders)");
    expect(orders()).toEqual([[], null]);
  });
});

describe("a paced run of commands", () => {
  const WITHDRAWN = one(rust("mush-market/src/seller.rs"), /BID_WITHDRAWN: &str = "([^"]+)"/);
  const LISTING = one(rust("mush-market/src/seller.rs"), /pub const WITHDRAWN: &str = "([^"]+)"/);

  it("goes on after a withdrawn bid, which the server only tells (B-089)", () => {
    const sent: string[] = [];
    const done = vi.fn();
    const run = new SequentialBatchDispatcher(0);
    run.enqueue(["+market/withdraw 1", "+market/withdraw 2", "+market/withdraw 3"], (c) => sent.push(c), done);
    run.observeServerLine(say(WITHDRAWN, { listing: "1" }));
    expect(sent).toEqual(["+market/withdraw 1", "+market/withdraw 2"]);
    // An ask gives its goods back through the queue, so its own line is not the end of it.
    run.observeServerLine(say(LISTING, { listing: "2" }));
    expect(sent).toHaveLength(2);
    run.observeServerLine("Queued.");
    run.observeServerLine("Done.");
    expect(sent).toHaveLength(3);
    run.observeServerLine(say(WITHDRAWN, { listing: "3" }));
    expect(done).toHaveBeenCalledTimes(1);
  });

  it("says how many commands were not sent (B-089)", () => {
    const { port } = store();
    port.activeModal = "trade";
    port.logStoppedBatch("That is not yours to sell.", 2);
    port.logStoppedBatch("Nothing was left.", 0);
    expect(port.modalLog).toEqual(["That is not yours to sell. 2 more commands were not sent."]);
  });
});
