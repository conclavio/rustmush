// The boards, the desks and the planners (review 53a, unit TD-3). The words come from the server's own source,
// so a sentence that changes there fails here.

import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { describe, expect, it, vi } from "vitest";

import { parseChartFrame } from "../chart";
import { TacsimPortStore } from "../stores/tacsim.svelte";
import {
  buildCoopDormancyAndReleaseGuard,
  buildFleetBayReadinessAdvisor,
  buildFuelBunkeringAdvisor,
  buildGovernedCoreDieChainAdvisor,
  buildHistoryPriceSignalAdvisor,
  buildLoopAutopilotSequencer,
  buildPersonalOrderBookAdvisor,
  buildPolityCustomsDutyAdvisor,
  buildRelayManufacturingAdvisor,
  buildRelayServiceTariffAdvisor,
  buildRoundTripCircuitPlan,
  buildVendorOreIntakeSaturationAdvisor,
  parseBayLines,
  parseMarketHistoryLines,
  parsePersonalMarketLines,
  PASSAGE_NOT_KNOWN,
  rankCorridorTradeOpportunities,
  salvageAuthorityEnd,
  buildInterplanetaryCorridorMatrixPlanner,
  buildJobAndTradeStackPlan,
  buildLandingTwrAndThrottleOptimizer,
  buildOuterSystemArbitragePlanner,
  buildPortServicesAndReleaseFeeAdvisor,
  buildShipyardHullCommissionScheduler,
  buildSpaceInterdictionThreatAdvisor,
  buildSurfaceRaiderThreatAdvisor,
  buildWorkshopLaborScheduleAdvisor,
  buildWorkshopTariffAuditor,
  evaluateAndRankJobBoardCards,
  formatStationReleaseCommand,
  parseActiveContractsLines,
  parseActiveRosterLines,
  parseJobBoardLines,
  parseJourneyAndMindWorkshopLines,
  parseSailingPlanLines,
  parseStationLines,
  parseTreasuryGovernanceLines,
  parseFleetCustodyLines,
  parseWreckAndLedgerLines,
  planLabel,
  SequentialBatchDispatcher,
} from "./economy";
import { CORRIDOR_DESTINATIONS, goodCodeNamed, parseGoodsJson, venueNamed } from "./trade";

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

/**
 * The `port.trade` frame in a room of a ship docked at `venue`, as `build_port_trade_frame` makes it: no venue, no
 * listings, and no bulletin row is of this port.
 */
const aboard = (venue: string, bulletins: Record<string, object[]> = {}, stowage: object = {}) => {
  const at = PORTS.find((p) => p.venue === venue)!;
  return {
    venue: null, port_name: null, aboard_docked_port: at.name, listings: [], next_after: null,
    market_bulletins: { by_good: bulletins },
    ship: { hull_id: "#77", hull_name: "Lark", docked: true, port: at.id, stowage },
  };
};
const bulletin = (venue: string, over: object) => ({
  venue, port_id: venue, port_name: venueNamed(venue)!.label, best_bid_minor: null, best_bid_qty: 0, bid_qty: 0,
  best_ask_minor: null, best_ask_qty: 0, ask_qty: 0, is_current_port: false, ...over,
});

function store() {
  const asked: string[] = [];
  const notice = vi.fn();
  const port = new TacsimPortStore({
    hasPanel: () => true,
    subscribePanel: (feed: string) => {
      asked.push(feed);
      return true;
    },
    sendCommand: vi.fn(),
    selfCharacterId: () => "#7",
    notice,
  } as unknown as ConstructorParameters<typeof TacsimPortStore>[0]);
  return { port, asked, notice };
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
          vantage: { ...shipped.chart.vantage, port: at.name, occupants: 2 },
          routes: at.clears.map((to) => ({ ...shipped.chart.routes[0], venue: to, loaded: { total_s: 356_451, burn_t: 50, crew_days: 10 } })),
        },
      });
      if (!frame) throw new Error("the chart did not read");
      port.observeSkyChart(frame);
    };
    const docked = (venue: string) => port.observePortTrade(aboard(venue));
    docked("ceres");
    expect(port.trade.clearedVenues).toBeNull();
    expect(asked).toEqual(["sky.chart"]);
    chart("ceres");
    expect(port.trade.clearedVenues).toEqual(PORTS.find((p) => p.venue === "ceres")!.clears);
    // The server counts the stores of both people aboard: 10 crew-days are 5 days each.
    expect(port.trade.passages).toMatchObject({ port: "ceres", to: { stickney: { secs: 356_451, soloDays: 5 } } });
    docked("luna");
    expect(port.trade.clearedVenues).toBeNull();
    expect(port.trade.passages).toBeNull();
    docked("luna");
    expect(asked).toEqual(["sky.chart", "sky.chart"]);
    // That question was lost. Another room asks again, once.
    port.observeRoom({ id: "#900", name: "Berth Gallery", contents: [], exits: [] } as never);
    docked("luna");
    docked("luna");
    expect(asked).toHaveLength(3);
    chart("luna");
    expect(port.trade.clearedVenues).toEqual(["deimos", "titan"]);
    port.observeRoom({ id: "#901", name: "Exchange", contents: [], exits: [] } as never);
    docked("luna");
    expect(asked).toHaveLength(3);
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

  it("build the station commands from the unit's number, which the server prints beside its name (B-080)", () => {
    const COMMANDS = rust("mush-sim/src/commands.rs");
    const row = one(COMMANDS, /"(  \{\} \(#\{\}\) — `\{station\}` \(\{role\}\)\{mark\})"/)
      .replace("{}", "Slack Water").replace("{}", "77").replace("{station}", "helm").replace("{role}", "operator").replace("{mark}", "");
    const seat = one(COMMANDS, /"(  \{\} — `\{\}` \(seat: you are directing \{\}\) \[FOCUSED\])"/)
      .replace("{}", "Tally Ho").replace("{}", "gun").replace("{}", "Anya");
    const STATION = rust("mush-sim/src/station.rs");
    const driving = one(STATION, /"(You are driving `\{station\}` on \{\} \(#\{\}\)\.)"/)
      .replace("{station}", "helm").replace("{}", "Slack Water").replace("{}", "77");
    const { port } = store();
    answer(port, "+stations", "Your billets:", row, seat);
    // The desk also shows what \`@station/show\` says.
    answer(port, "@station/show", driving);
    const desk = parseStationLines([...port.stationLines, "Your billets:", row, seat, driving]);
    expect(desk.billets).toMatchObject([
      {
        unitLabel: "Slack Water (#77)",
        focusCommand: "+focus #77/helm",
        releaseCommand: "@station/release #77/helm",
        cancelCommand: "@station/cancel #77/helm",
      },
      // A crew member's seat is left with \`+seat/leave\`: the server refuses these there.
      { unitLabel: "Tally Ho", focusCommand: null, releaseCommand: null, cancelCommand: null },
    ]);
    expect(desk).toMatchObject({ drivingUnit: "Slack Water (#77)", drivingStation: "helm" });
    expect(formatStationReleaseCommand(desk.drivingUnit!, desk.drivingStation!)).toBe("@station/release #77/helm");
    const directing = one(STATION, /"(You are directing \{\} at `\{station\}` on \{\}\.)"/)
      .replace("{}", "Anya").replace("{station}", "gun").replace("{}", "Tally Ho");
    expect(parseStationLines([directing]).drivingUnit).toBeNull();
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

    const asset = (id: number) => `#${id} Hauler ${id} — Mara [Active]`;
    const assets = () => {
      const desk = parseFleetCustodyLines(port.fleetCustodyLines);
      return [desk.assets.map((a) => a.id), desk.assetsNextAfter];
    };
    answer(port, "@asset/list", asset(1), asset(2), "(more — @asset/list after=#2)");
    expect(assets()).toEqual([["1", "2"], "2"]);
    // The next page keeps the first, and the last page has no mark of its own.
    answer(port, "@asset/list after=#2", asset(3));
    expect(assets()).toEqual([["1", "2", "3"], null]);
    answer(port, "@asset/list", asset(3));
    expect(assets()).toEqual([["3"], null]);
    answer(port, "@asset/list", "No assets.");
    expect(assets()).toEqual([[], null]);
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
    const { port, notice } = store();
    port.activeModal = "trade";
    port.logStoppedBatch("That is not yours to sell.", 2);
    port.logStoppedBatch("Nothing was left.", 0);
    expect(port.modalLog).toEqual(["That is not yours to sell. 2 more commands were not sent."]);
    // The run ends with its dialog too, so the scrollback has the line as well (B-229).
    expect(notice.mock.calls).toEqual([["That is not yours to sell. 2 more commands were not sent."]]);
    const run = new SequentialBatchDispatcher(0);
    run.enqueue(["+market/withdraw 1", "+market/withdraw 2", "+market/withdraw 3"], () => {});
    expect([run.clear(), run.clear()]).toEqual([2, 0]);
  });
});

describe("lists and buttons of the desks (unit T-2)", () => {
  const ECONOMY = rust("mush-economy/src/commands.rs");

  it("says that a treasury list was cut, and what came of an approval (B-246)", () => {
    const cut = one(ECONOMY, /info\(ctx, format!\("(\(\{extra\} more\))"\)\)/);
    const needed = one(ECONOMY, /"(Approval required: request #\{id\}\. Nothing has moved\.)"/);
    const approved = one(ECONOMY, /"(Approved request #\{id\}\.)"/);
    const denied = one(ECONOMY, /"(Denied request #\{id\}; it is canceled\.)"/);
    const { port } = store();
    const desk = () => parseTreasuryGovernanceLines(port.treasuryDeskLines);
    const hold = (n: number) => `#${n} #1 5.00cr [held]`;
    answer(port, "@hold/list", hold(1), say(cut, { extra: "3" }));
    answer(port, "@account/list", "#1 Ops cr = 9.00cr [Active]", say(cut, { extra: "12" }));
    expect(desk().notShown).toEqual({ holds: 3, accounts: 12 });
    answer(port, "@account/list", "#1 Ops cr = 9.00cr [Active]");
    expect(desk().notShown).toEqual({ holds: 3 });
    // The next answers are whole, and the end of the old one does not pass to the list before it.
    const next = store().port;
    answer(next, "@hold/list", hold(1));
    answer(next, "@account/list", "#1 Ops cr = 9.00cr [Active]", say(cut, { extra: "12" }));
    answer(next, "@account/list", "#1 Ops cr = 9.00cr [Active]");
    expect(parseTreasuryGovernanceLines(next.treasuryDeskLines).notShown).toEqual({});
    for (const words of [needed, approved, denied]) {
      answer(port, "@econ/approvals", say(words, { id: "9" }));
      expect(desk().latestNotice).toBe(say(words, { id: "9" }));
    }
  });

  it("offers no departure after a dry run of a lane route, and says why (B-242)", () => {
    const end = one(rust("mush-sim/src/commands.rs"), /"(Nothing was written\. \{end\})"/);
    const why = one(rust("tacsim/src/port/voyage.rs"), /LANE_UNPLANNED: &str =\s*"([^"]+)"/);
    const refused = say(end, { end: say(why, { route: "ceres_stickney" }) });
    const { port } = store();
    answer(port, "@journey/plan #77=ceres_stickney", "Planned journey #0 for Lark on route `ceres_stickney` — Cruising, leg 0/2.", refused);
    const desk = parseJourneyAndMindWorkshopLines(port.journeyWorkshopLines);
    expect([desk.journeyDetail?.isPlanned, desk.journeyDetail?.commitDepartCommand, desk.latestNotice]).toEqual([true, null, refused]);
  });

  it("keeps the reports of the last mind check only, with the draft that was checked (B-248)", () => {
    const queued = one(rust("tacsim/src/minds/workshop/commands.rs"), /format!\("(Authoring job \{\} queued\.)"/).replace("{}", "4");
    const report = (fault: string) => `Duel armed: ops 420; fees 0; 2 intents; fault ${fault}.`;
    const { port } = store();
    const reports = () => parseJourneyAndMindWorkshopLines(port.journeyWorkshopLines).checkReports.map((r) => r.fault);
    answer(port, "@mind/check scout", queued, report("line 3"));
    expect([port.mindCheckedDraft, reports()]).toEqual(["scout", ["line 3"]]);
    // A refused check is of no draft.
    answer(port, "@mind/check nobody", "You own no such mind.");
    expect(port.mindCheckedDraft).toBe("scout");
    answer(port, "@mind/check hunter two", queued, report("none"));
    expect([port.mindCheckedDraft, reports()]).toEqual(["hunter two", ["none"]]);
  });

  it("offers a cancel only for a run that can take one (B-249)", () => {
    const model = rust("tacsim/src/minds/bulk/model.rs");
    const words = (source: string) => [...source.matchAll(/\b([A-Z][A-Za-z]+)\b/g)].map((m) => m[1]!);
    const all = words(one(model, /enum Status \{([^}]+)\}/));
    const over = words(one(model, /fn terminal[\s\S]*?matches!\(\s*self,([^)]+)\)/)).filter((w) => w !== "Self");
    expect(all.length).toBeGreaterThan(over.length);
    for (const status of all) {
      const desk = parseJourneyAndMindWorkshopLines([`Run 4: ${status}; 32 games; 1.500 unit-minutes.`]);
      const takesOne = !over.includes(status) && status !== "CancelRequested";
      expect([status, desk.provingRuns[0]!.cancelCommand]).toEqual([status, takesOne ? "@mind/cancel 4" : null]);
    }
  });

  it("keeps the order that is being carried out when the plan is cleared (B-250)", () => {
    const ORDERS = rust("tacsim/src/port/orders.rs");
    const cleared = one(ORDERS, /pub const CLEARED: &str = "([^"]+)"/);
    const inflight = one(ORDERS, /pub const CLEARED_INFLIGHT: &str = "([^"]+)"/);
    const { port } = store();
    const ids = () => parseSailingPlanLines(port.sailingOrderLines).orders.map((o) => o.orderId);
    const plan = ["Sailing plan for Starling (rev 3, active):", "1. depart stickney — under way", "2. sell metals all — next", "12. stop — next"];
    answer(port, "+ship/orders", plan.join("\n"));
    expect(ids()).toEqual([1, 2, 12]);
    answer(port, "+ship/order clear", cleared + say(inflight, { n: "1" }));
    expect(ids()).toEqual([1]);
    answer(port, "+ship/order clear", cleared);
    expect(ids()).toEqual([]);
  });

  it("drops only the haul or the escort that ended (B-252)", () => {
    const HAUL = rust("tacsim/src/services/haul.rs");
    const ESCORT = rust("tacsim/src/services/escort.rs");
    const row = (words: string, job: string) => say(words, {
      job, qty: "7", good: "metals", origin: "Ceres", port: "Stickney 7", name: "Lark", journey: "leg 7", stage: "open",
    });
    const haul = (job: string) => row(one(HAUL, /pub const ROW: &str = "([^"]+)"/), job);
    const escort = (job: string) => row(one(ESCORT, /pub const ROW: &str = "([^"]+)"/), job);
    const { port } = store();
    const cards = () => parseActiveContractsLines(port.activeContractLines).contracts.map((c) => `${c.kind} ${c.contractId}`);
    answer(port, "+haul", ["Your hauls, posted and taken:", haul("7"), haul("17")].join("\n"));
    answer(port, "+escort", ["Your escorts:", escort("7"), escort("27")].join("\n"));
    answer(port, "+haul/withdraw 7 go", say(one(HAUL, /pub const WITHDRAWN: &str =\s*"([^"]+)"/), { job: "7" }));
    expect(cards()).toEqual(["Haul 17", "Escort 7", "Escort 27"]);
    answer(port, "+escort/withdraw 7 go", say(one(ESCORT, /pub const WITHDRAWN: &str =\s*"([^"]+)"/), { job: "7" }));
    expect(cards()).toEqual(["Haul 17", "Escort 27"]);
  });

  const SELLER = rust("mush-market/src/seller.rs");
  it("keeps every listing of the longest reply (B-253)", () => {
    const { port } = store();
    const ask = (n: number) => `#${n} Metals — 5 × 100cr [ceres]`;
    const own = Array.from({ length: Number(one(rust("mush-market/src/record.rs"), /MAX_LISTINGS_PER_SELLER: usize = (\d+)/)) }, (_, i) => ask(i + 1));
    const theirs = Array.from({ length: 32 }, (_, i) => ask(i + 101));
    const head = one(SELLER, /pub const MINE_HEAD: &str = "([^"]+)"/);
    const org = one(SELLER, /pub const MINE_AS_ORG: &str = "([^"]+)"/);
    answer(port, "+market/mine", head, ...own, ...["Acme", "Belt Co"].flatMap((o) => [say(org, { org: o }), ...theirs]));
    const desk = parsePersonalMarketLines(port.personalMarketLines);
    expect(desk.listings).toHaveLength(own.length + theirs.length);
    expect(desk.listings[0]!.listingId).toBe("1");
  });

  it("drops a quote and a crew contract that are over (B-254)", () => {
    const { port } = store();
    const quote = (n: number) => `#${n} 5 × 1.00cr = 5.00cr — open until 900`;
    const quotes = () => parsePersonalMarketLines(port.personalMarketLines).quotes.map((q) => q.quoteId);
    answer(port, "+market/orders", quote(4), quote(5));
    answer(port, "+market/orders", quote(5));
    expect(quotes()).toEqual(["5"]);
    answer(port, "+market/orders", "You have no orders.");
    expect(quotes()).toEqual([]);

    const DISCHARGE = rust("tacsim/src/detachment/crew/discharge.rs");
    const debt = one(DISCHARGE, /pub const STANDING_DEBT: &str = "([^"]+)"/);
    const returned = one(DISCHARGE, /pub const RETURNED: &str = "([^"]+)"/);
    const hire = (n: number, pay: number) => {
      answer(port, `+sortie/contract #${n}`, `Crew contract — NPC #${n}; employer #7; duties: pilot; hiring port: ceres.`, `Wage: ${pay}.00cr an IC day.`);
    };
    const crew = () => parseActiveRosterLines(port.activeRosterLines).crew.map((c) => [c.npcId, c.wageSummary]);
    for (const n of [12, 13, 14]) hire(n, n);
    answer(port, "+sortie/contract #13", say(debt, { npc: "13", owing: "5.00cr" }));
    expect(crew()).toEqual([["#12", "Wage: 12.00cr an IC day."], ["#14", "Wage: 14.00cr an IC day."]]);
    answer(port, "+sortie/discharge #12", say(returned, { name: "Sana", room: "the hall" }));
    expect(crew()).toEqual([["#14", "Wage: 14.00cr an IC day."]]);
  });

  it("reads an active extraction license (B-275)", () => {
    const words = one(rust("mush-industry/src/commands.rs"), /"(Extraction license in \{\}: \{status:\?\}\.)"/);
    const read = (status: string) =>
      buildPolityCustomsDutyAdvisor(null, words.replace("{}", "cr").replace("{status:?}", status)).licenseLabel;
    expect([read("Active"), read("Suspended"), read("Unknown")]).toEqual(["Active", "Suspended", "Unverified"]);
  });

  it("drops what left the rig bay at the next list of the whole bay (B-348)", () => {
    const TV = rust("tacsim/src/port/tv.rs");
    const unlisted = (mark: string) => say(one(TV, /pub const RIG_UNLISTED: &str = "([^"]+)"/), { mark });
    const empty = (n: string) => say(one(TV, /pub const RIG_EMPTY: &str = "([^"]+)"/), { n, counter: "Counter", port: "Ceres" });
    const cargo = "Relay cargo #501: 5 tonnes, one bay slot; unload with +relaypair/unload #501 at the dock.";
    expect(TV).toContain("Relay cargo #{}: 5 tonnes, one bay slot;");
    const { port } = store();
    const marks = () => port.fieldAndRigs.rigs.map((r) => r.mark);
    answer(port, "+tv", unlisted("OW-3"), unlisted("OW-4"), cargo);
    expect(marks()).toEqual(["OW-3", "OW-4", "Relay #501"]);
    // A question about one slot leaves the others.
    answer(port, "+tv/1", empty("1"));
    expect(marks()).toEqual(["", "OW-3", "OW-4", "Relay #501"]);
    answer(port, "+tv", empty("1"), unlisted("OW-4"));
    expect(marks()).toEqual(["", "OW-4"]);
  });

  it("goes on collecting after an order whose escrow is empty (B-260)", () => {
    const empty = one(rust("tacsim/src/port/works.rs"), /"(Order \{\} is closed; its escrow was empty\.)"/).replace("{}", "5");
    const sent: string[] = [];
    const run = new SequentialBatchDispatcher(0);
    run.enqueue(["+works/collect 5", "+works/collect 6"], (c) => sent.push(c));
    run.observeServerLine(empty);
    expect(sent).toEqual(["+works/collect 5", "+works/collect 6"]);
  });
});

describe("what a card says of a price", () => {
  const goods = parseGoodsJson(rust("tacsim/content/market/goods.json"));
  const quote = (portId: string, over: object) => ({
    venue: portId, portId, portName: venueNamed(portId)!.label, isCurrentPort: false,
    bestBidMinor: null, bidQty: 0, bestAskMinor: null, askQty: 0, ...over,
  });

  it("judges the ore of another port by no Ceres buyer, and names the best known bid (B-068)", () => {
    const hold = { cargoLines: [{ good: "metal_ore", qty: 86 }] };
    const bids = [quote("ceres", { bestBidMinor: 7_000, bidQty: 240 }), quote("stickney", { bestBidMinor: 6_000, bidQty: 40 })];
    const away = buildVendorOreIntakeSaturationAdvisor({
      venueId: "kerwan", portName: "Kerwan Floor", stowage: hold, marketBulletins: { byGood: { metal_ore: bids } },
    });
    expect(away).toMatchObject({ status: "sold_elsewhere", overflowCount: 0, saturatedCount: 0, totalOverflowTonnes: 0 });
    expect(away.advisoryNote).toBe("86t Metal Ore: Ceres Freeport pays 70cr/t for 240t.");
    expect(away.topAttentionRow).toMatchObject({ oreSlug: "metal_ore", depthCommand: "+market/depth tacsim:metal_ore market=ceres" });
    const unknown = buildVendorOreIntakeSaturationAdvisor({ venueId: "kerwan", stowage: hold });
    expect(unknown.advisoryNote).toBe("86t Metal Ore: no bid is known.");
    // At Ceres the card is about the buyers there, as before.
    expect(buildVendorOreIntakeSaturationAdvisor({ venueId: "ceres", stowage: hold }).status).toBe("overflow_blocked");
    // Aboard a ship docked at Ceres their board is not read, so a missing bid says nothing there either.
    const { port } = store();
    port.observePortTrade(
      aboard("ceres", { metal_ore: [bulletin("ceres", { best_bid_minor: 7_000, best_bid_qty: 240, bid_qty: 240 })] },
        { items: [{ good: "metal_ore", label: "metal ore", qty: 86, unit: "t" }] }),
    );
    expect(port.trade.portName).toBe("Ceres Freeport");
    const home = buildVendorOreIntakeSaturationAdvisor(port.trade);
    expect(home).toMatchObject({ status: "sold_elsewhere", overflowCount: 0, saturatedCount: 0, statusLabel: "86t Ore Aboard" });
    expect(home.advisoryNote).toBe("86t Metal Ore: Ceres Freeport pays 70cr/t for 240t.");
  });

  it("offers no fuel and no stores where nobody sells them, and says who does (B-075)", () => {
    const empty = { propellantKg: 0, propellantMaxKg: 80_000, provisionsCrewDays: 0, provisionsMaxCrewDays: 120 };
    const ahuna = {
      venueId: "ahuna", portName: "Ahuna Flank", clearedVenues: ["ceres"], stowage: empty,
      marketBulletins: {
        byGood: {
          propellant: [quote("luna", { bestAskMinor: 3_000, askQty: 90 }), quote("ceres", { bestAskMinor: 4_000, askQty: 90 })],
          provisions: [quote("ceres", { bestAskMinor: 1_000, askQty: 90 })],
        },
      },
    };
    const plan = buildFuelBunkeringAdvisor(ahuna);
    expect(plan).toMatchObject({
      verdict: "not_sold_here", buyFuelCommand: null, buyStoresCommand: null, planCheapestFuelPortCommand: "+ship/plan ceres",
    });
    // Ceres is one passage away, and Luna is cheaper but further off.
    expect(plan.advisoryNote).toBe(
      "No fuel is sold here. Ceres Freeport asks 40cr/t. No stores are sold here. Ceres Freeport asks 10cr/day.",
    );
    expect(buildFuelBunkeringAdvisor({ venueId: "ahuna", stowage: empty }).advisoryNote).toContain(
      "No bulletin names a port that sells it.",
    );
    const asks = [
      { listingId: 1, goodId: "propellant", quantity: 200, unitPriceMinor: 4_000 },
      { listingId: 2, goodId: "provisions", quantity: 200, unitPriceMinor: 1_000 },
    ];
    // A full tank gets no advice on fuel.
    const full = buildFuelBunkeringAdvisor({ venueId: "ceres", asks, stowage: { ...empty, propellantKg: 80_000 } });
    expect(full).toMatchObject({ verdict: "stores_short", buyFuelCommand: null, buyStoresCommand: "+market/buy provisions 120" });
    expect(full.advisoryNote).toBe("The tank is full (80/80t). Stores need 120 crew-days (1,200cr).");
    expect(buildFuelBunkeringAdvisor({ venueId: "ceres", asks, stowage: empty })).toMatchObject({
      verdict: "bunker_now", buyFuelCommand: "+market/buy propellant 80",
    });
  });

  it("reads the docked port's own bulletin aboard, and says when its prices are not read (B-075)", () => {
    const ask = (venue: string, price: number) => bulletin(venue, { best_ask_minor: price, best_ask_qty: 90, ask_qty: 90 });
    const plan = (venue: string, bulletins: Record<string, object[]>) => {
      const { port } = store();
      port.observePortTrade(aboard(venue, bulletins, { tank_kg: 0, tank_limit_kg: 80_000, stores_days: 0, stores_limit_days: 120, items: [], supplies: [] }));
      port.trade = { ...port.trade, clearedVenues: ["ceres", "stickney", "deimos"] };
      return buildFuelBunkeringAdvisor(port.trade);
    };
    for (const venue of ["ceres", "luna"]) {
      const sold = plan(venue, { propellant: [ask(venue, 4_000), ask("stickney", 4_100)], provisions: [ask(venue, 1_000)] });
      // Buying needs the exchange, and a ship's rooms have none.
      expect(sold, venue).toMatchObject({
        verdict: "bunker_now", buyFuelCommand: null, buyStoresCommand: null, planCheapestFuelPortCommand: null,
      });
      expect(sold.advisoryNote).toContain("Cheap local propellant (40cr/t)");
      expect(sold.advisoryNote).toContain("The exchange that sells it is ashore.");
    }
    const unread = plan("luna", { propellant: [ask("deimos", 3_000)] });
    expect(unread).toMatchObject({ verdict: "not_read", planCheapestFuelPortCommand: null });
    expect(unread.advisoryNote).toBe("The prices here are not read: only a port's exchange shows them.");
  });

  it("prices instrument boards and the pair's two more boards, the same on each card (B-076)", () => {
    const recipe = JSON.parse(rust("tacsim/content/relays/manufacture-v1.json")) as object;
    expect(JSON.stringify(recipe)).toContain("instrument_boards");
    const price = (id: string) => goods.get(id)!.referencePriceCr * 100;
    const blank = 2 * price("structural_alloys") + price("instrument_boards");
    const pair = blank + 2 * price("instrument_boards");
    expect(buildRelayServiceTariffAdvisor(null).pairInputBomMinor).toBe(pair);
    expect(buildRelayManufacturingAdvisor(null)).toMatchObject({ blankCraftInputMinor: blank, pairTotalChainInputMinor: pair });
    // The dies of a Class III core take 4 boards and 2 strategic ore.
    const classThree = buildGovernedCoreDieChainAdvisor(null).rows[2]!;
    expect(classThree.dieChainBomMinor).toBe(4 * price("instrument_boards") + 2 * price("strategic_ore"));
    // Every reference price is the goods table's own, and a good without one is not priced.
    const cargo = [...goods.keys()].map((good) => ({ good, qty: 1 }));
    const customs = buildPolityCustomsDutyAdvisor({ venueId: "ceres", stowage: { cargoLines: cargo } });
    for (const row of customs.rows) expect(row.catalogRefUnitMinor, row.goodSlug).toBe(price(row.goodSlug));
    expect(customs.advisoryNote).toContain("no catalog price here");
    expect(customs.advisoryNote).toContain("tacsim.hull_kit.dray");
    expect(customs.rows.length).toBe([...goods.keys()].filter((id) => !id.startsWith("tacsim.hull_kit.")).length);
  });

  it("counts the labor of a bay quote alone in the saving at another port (B-077)", () => {
    const bay = parseBayLines([
      "Phoenix (#77) stands in a workshop.",
      "  replace radar                          480.00cr  4h00",
      "    the part                             2500.00cr  from the workshop's stores",
      "  all                                    2980.00cr  4h00",
    ]);
    const card = buildPortServicesAndReleaseFeeAdvisor({ venueId: "ceres", creditsMinor: 10_000_000 }, bay);
    expect(card).toMatchObject({ laborQuoteMinor: 48_000, stickneyLaborMinor: 40_000, stickneyLaborSavingsMinor: 8_000 });
    expect(card.statusLabel).toBe("Save 80cr @ Stickney");
    expect(buildWorkshopTariffAuditor(bay, { venueId: "ceres" }, "#77").actualQuotedLaborMinor).toBe(48_000);
    // A site has no workshop of its own, so there is no rate to compare.
    expect(buildPortServicesAndReleaseFeeAdvisor({ venueId: "kerwan", creditsMinor: 10_000_000 }, bay).stickneyLaborSavingsMinor).toBe(0);
  });

  it("knows each shipped good by the name that the server prints (B-083)", () => {
    expect(goods.size).toBeGreaterThan(50);
    for (const good of goods.values()) expect(goodCodeNamed(good.label, goods), good.label).toBe(good.id);
    // Before the whole table is here the bulk goods are still known, and no name makes a code up.
    expect(goodCodeNamed("metal concentrate", null)).toBe("metals");
    expect(goodCodeNamed("line tank hull kit", null)).toBeNull();
    expect(goodCodeNamed("", goods)).toBeNull();

    const listing = parsePersonalMarketLines(["Your listings:", "#5 metal concentrate — 20 × 180.00cr [ceres]", "#6 Slack Water — 1 × 9,000.00cr [ceres]"]);
    const asks = [
      { listingId: 5, goodId: "metals", quantity: 20, unitPriceMinor: 18_000 },
      { listingId: 9, goodId: "metals", quantity: 50, unitPriceMinor: 16_000 },
    ];
    const book = buildPersonalOrderBookAdvisor(listing, { venueId: "ceres", asks }, goods);
    expect(book.rows.find((row) => row.listingId === "5")).toMatchObject({ status: "undercut", depthCommand: "+market/depth tacsim:metals" });
    expect(book.rows.find((row) => row.listingId === "6")).toMatchObject({ goodId: null, depthCommand: "+market/show 6" });

    // The list has the player's listings at every port. Another port's is not weighed against the board here.
    const away = parsePersonalMarketLines(["Your listings:", "#5 metal concentrate — 20 × 200.00cr [stickney]"]);
    for (const venueId of ["ceres", ""]) {
      const other = buildPersonalOrderBookAdvisor(away, { venueId, asks }, goods);
      expect(other, venueId).toMatchObject({ undercutCount: 0, notComparedCount: 1 });
      expect(other.rows[0]).toMatchObject({
        statusLabel: "Not Compared", bestCompetitorMinor: null, suggestedPriceMinor: null,
        depthCommand: "+market/depth tacsim:metals market=stickney",
      });
    }
    expect(buildPersonalOrderBookAdvisor(away, { venueId: "stickney", asks }, goods).rows[0]?.statusLabel).toBe("Undercut");
  });

  it("weighs a history against the prices here only when it is of the port here (B-083, B-097)", () => {
    const HISTORY = rust("mush-market/src/history.rs");
    const head = (name: string) => say(one(HISTORY, /HISTORY_HEAD: &str = "([^"]+)"/), { good: name, n: "2" });
    const row = one(HISTORY, /HISTORY_ROW: &str = "([^"]+)"/);
    const rows = ["this IC week", "last IC week"].map((when) => say(row, { when, ask: "200.00cr", bid: "180.00cr" }));
    const { port } = store();
    port.goodsById = goods;
    port.trade = {
      ...port.trade, venueId: "ceres",
      asks: [{ listingId: 9, side: "ask", goodId: "metals", itemName: "metal concentrate", quantity: 50, unitPriceMinor: 15_000 }] as never,
    };
    const card = () =>
      buildHistoryPriceSignalAdvisor(parseMarketHistoryLines(port.marketHistoryLines), port.trade, port.marketHistorySource, goods);
    answer(port, "+market/history tacsim:metals", head("metal concentrate"), ...rows);
    expect(card()).toMatchObject({
      goodId: "metals", liveAskMinor: 15_000, liveAskVsAvgPct: -25, verdict: "buy_dip", depthCommand: "+market/depth tacsim:metals",
    });
    answer(port, "+market/history tacsim:metals market=stickney", head("metal concentrate"), ...rows);
    expect(port.marketHistorySource).toEqual({ goodId: "metals", venueId: "stickney" });
    expect(card()).toMatchObject({
      goodLabel: "metal concentrate at Stickney Yards", verdict: "other_port", liveAskVsAvgPct: null, buyDipQuoteCommand: null,
      refreshHistoryCommand: "+market/history tacsim:metals",
    });
    // Two questions at once: each answer goes with its own, and the first can have none.
    port.recordOutboundCommand("+market/history tacsim:torpedo");
    port.recordOutboundCommand("+market/history tacsim:volatiles");
    port.observeSys(head("water ice"));
    expect(port.marketHistorySource).toEqual({ goodId: "volatiles", venueId: "ceres" });
    // A port that keeps no history of a good says so, and that question is not left for the next answer.
    port.recordOutboundCommand("+market/history tacsim:metals");
    port.recordOutboundCommand("+market/history tacsim:metals market=stickney");
    port.observeSys(say(one(HISTORY, /HISTORY_NONE: &str = "([^"]+)"/), { good: "metal concentrate" }));
    port.observeSys(head("metal concentrate"));
    expect(port.marketHistorySource).toEqual({ goodId: "metals", venueId: "stickney" });
    // A player gets another port's bulletin in place of its history, and the next answer is of the port here.
    port.recordOutboundCommand("+market/history tacsim:metals market=stickney");
    port.recordOutboundCommand("+market/history tacsim:metals");
    const bulletin = one(rust("tacsim/src/port/bulletin.rs"), /"(\{\}, from the daily bulletin, [^"]+)"/);
    port.observeSys(bulletin.replace("{}", "Stickney Yards").replace("{}", "5"));
    port.observeSys(head("metal concentrate"));
    expect(port.marketHistorySource).toEqual({ goodId: "metals", venueId: "ceres" });
    // An answer to no question names no venue.
    port.recordOutboundCommand("+market/history tacsim:metals");
    port.observeSys(head("water ice"));
    expect(port.marketHistorySource).toBeNull();
  });

  it("calls no hull ready before its bay report is read (B-098)", () => {
    const card = (bay: ReturnType<typeof parseBayLines> | null) => buildFleetBayReadinessAdvisor(null, bay, null);
    expect(card(null)).toMatchObject({ readinessScorePct: null, verdict: "not_inspected", verdictLabel: "Bay Not Inspected" });
    const sound = parseBayLines(["Phoenix (#77) stands in a workshop.", "  Condition: operational.", "  Nothing needs doing."]);
    expect(card(sound)).toMatchObject({ readinessScorePct: 100, verdict: "fleet_ready" });
  });
});

describe("the trade planners", () => {
  const stickney = { venue: "stickney", portId: "stickney", portName: "Stickney Yards", bestAskMinor: null, askQty: 0, isCurrentPort: false };
  const boards = {
    venueId: "ceres", portName: "Ceres Freeport", clearedVenues: ["stickney"], creditsMinor: 100_000_000, hasCreditBalance: true,
    stowage: { cargoKg: 0, cargoMaxKg: 100_000, cargoL: 0, cargoMaxL: 120_000 },
    asks: [
      { listingId: 1, goodId: "industrial_parts", itemName: "yard fittings, crated", quantity: 500, unitPriceMinor: 40_000 },
      { listingId: 2, goodId: "ammo_ap_30", itemName: "30 mm AP rounds", quantity: 500, unitPriceMinor: 1_000 },
    ],
    marketBulletins: {
      byGood: {
        industrial_parts: [
          { ...stickney, bestBidMinor: 52_000, bidQty: 500 },
        ],
        ammo_ap_30: [
          { ...stickney, bestBidMinor: 1_500, bidQty: 500 },
        ],
      },
    },
  };

  it("give no days, fuel, stores or profit for a passage that the server has not priced (B-105)", () => {
    for (const name of ["economy.ts", "economyLines.ts"]) {
      const source = readFileSync(resolve(process.cwd(), "src/lib/tacsim", name), "utf8");
      expect(source, name).not.toMatch(/roundTripDays|propTonnes|roundTripIcDays|estPropellantTonnes/);
    }
    const [circuit] = buildRoundTripCircuitPlan(boards);
    const figures = /days|fuel|propellant|provisions|operating|net|stores/i;
    expect(Object.keys(circuit!).filter((key) => figures.test(key))).toEqual([]);
    expect(circuit).toMatchObject({ destPortId: "stickney", grossLoopProfitMinor: 52 * 12_000 });
    const loop = buildLoopAutopilotSequencer(boards, null, [circuit!], []);
    expect(loop.advisoryNote).toContain(PASSAGE_NOT_KNOWN);
    expect(Object.keys(loop).filter((key) => figures.test(key))).toEqual([]);
  });

  it("recommend no more than the hold takes, by volume and by each good's own mass (B-106)", () => {
    const rank = (stowage = boards.stowage) =>
      rankCorridorTradeOpportunities({ ...boards, stowage }, 6, parseGoodsJson(rust("tacsim/content/market/goods.json")));
    // A yard fitting is 2,300 L, so 52 go in the 120,000 L of an empty Dray, not the 100 that its mass allows.
    expect(rank()[0]).toMatchObject({ goodId: "industrial_parts", recommendedQty: 52, tripProfitMinor: 624_000 });
    // A round is one kilogram and one liter: 500 of them are no 500 tonnes.
    expect(rank().find((row) => row.goodId === "ammo_ap_30")?.recommendedQty).toBe(500);
    expect(rank({ ...boards.stowage, cargoL: 118_000 }).map((row) => row.goodId)).toEqual(["ammo_ap_30"]);
    expect(rank({ ...boards.stowage, cargoKg: 100_000 })).toEqual([]);
  });
});

describe("a salvage authorization", () => {
  it("ends on the clock that the server reads for its kind (B-094)", () => {
    const CLAIM = rust("tacsim/src/surface/claim.rs");
    expect(CLAIM).toContain("+salvage/authorize <hull>=<who> [until=<UTC seconds>]");
    expect(CLAIM).toContain("+salvage/authorize <site>/<block>=<who> [until=<IC seconds>]");
    const clock = { nowMs: 1_800_000_000_000, icNow: 5_000 };
    expect(salvageAuthorityEnd("#801", 1, clock)).toBe(1_800_086_400);
    expect(salvageAuthorityEnd("occator/A", 1.5, clock)).toBe(5_000 + 129_600);
    expect(salvageAuthorityEnd("occator/A", 1, { ...clock, icNow: null })).toBeNull();
  });
});
