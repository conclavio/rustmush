import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { describe, expect, it } from "vitest";

import {
  buildBayBulkOrder,
  buildBayStripVsRepairPlan,
  buildBayTriagePlan,
  buildFacilityWorkOrderRouter,
  foldBayLines,
  foldRecoveryAndContactsLines,
  parseBayLines,
  parseFacilityWorkOrderLines,
  parseRecoveryAndContactsLines,
} from "./economy";

/** The server's own source, so a sentence that changes there fails here. */
const rust = (path: string) => readFileSync(resolve(process.cwd(), "../crates", path), "utf8");
const one = (source: string, pattern: RegExp): string => {
  const found = pattern.exec(source)?.[1];
  if (!found) throw new Error(`the server no longer says ${pattern}`);
  return found;
};

const COMMAND = rust("tacsim/src/port/bay_work/command.rs");
const JOBS = rust("tacsim/src/port/bay_work/jobs.rs");
const MOD = rust("tacsim/src/port/bay_work/mod.rs");

/** `show`'s heading for a hull in a facility, and for one that no facility works on. */
const STANDS = one(COMMAND, /"(\{name\} \(#\{\}\) stands in a \{\}\{factor\}\.)"/);
const REASON = one(COMMAND, /format!\("(\{name\} \(#\{\}\): \{why\})", hull\.0\)/);
const WORKSHOP = one(JOBS, /Self::Workshop => "([^"]+)"/);
const CARRIER_BAY = one(JOBS, /Self::CarrierBay => "([^"]+)"/);
const FACTOR = one(COMMAND, /format!\("( \(at \{\}x the workshop's time\))"/).replace("{}", "2");
const AWAY = one(COMMAND, /"( away from port \(at \{\}x the workshop's time, from her hold; no fee\))"/).replace("{}", "2");

const stands = (name: string, id: number, word: string, factor = "") =>
  STANDS.replace("{name}", name).replace("{}", String(id)).replace("{}", word).replace("{factor}", factor);
const reason = (name: string, id: number, why: string) =>
  REASON.replace("{name}", name).replace("{}", String(id)).replace("{why}", why);

describe("the bay report", () => {
  it("starts again at a hull that no bay and no workshop works on (B-058)", () => {
    // Every sentence that `facility_of` gives, and what a hull off the bay's books says.
    const body = MOD.slice(MOD.indexOf("pub fn facility_of("), MOD.indexOf("fn field_over("));
    const reasons = [...body.matchAll(/ok_or\(\s*"([^"]+)"/g)].map((m) => m[1]!);
    expect(reasons).toContain("That hull is in no bay and no workshop.");
    expect(reasons.length).toBeGreaterThanOrEqual(3);
    const old = [`${stands("Phoenix", 88, WORKSHOP)}\n  Condition: damaged.\n    hull                         damaged       40/100`];
    for (const why of reasons) {
      const report = `${reason("Salt Moth", 99, why)}\n  Condition: operational.\n    hull                         intact       100/100\n  Your right: title (everything).`;
      const lines = foldBayLines(old, report);
      expect(lines, why).toEqual([report]);
      const bay = parseBayLines(lines!);
      expect(bay).toMatchObject({ hullName: "Salt Moth", hullRef: "#99", facilitySummary: why, inWorkshop: false });
      expect(bay.sections).toHaveLength(1);
    }
    // A crew list names people the same way, and is no report.
    expect(foldBayLines(old, "Mitya (#801): gunner, in the turret\n  Anya (#802): driver")).toBeNull();
  });

  it("offers a workshop's work only in a workshop, not where a carrier's bay is compared with one (B-059)", () => {
    const at = (word: string, factor = "") =>
      parseBayLines([
        `${stands("Phoenix", 88, word, factor)}\n  Condition: operational.\n    hull                         intact       100/100\n      cannon                     intact`,
      ]);
    expect(at(WORKSHOP)).toMatchObject({ inWorkshop: true, inCarrierBay: false, awayFromPort: false });
    expect(at(CARRIER_BAY, FACTOR)).toMatchObject({ inWorkshop: false, inCarrierBay: true, awayFromPort: false });
    expect(at(CARRIER_BAY, AWAY)).toMatchObject({ inWorkshop: false, inCarrierBay: true, awayFromPort: true });
    const strips = (bay: ReturnType<typeof parseBayLines>) => buildBayStripVsRepairPlan(bay, null).parts.map((p) => p.stripCommand);
    expect(strips(at(WORKSHOP))).toEqual(["+bay/strip #88=cannon"]);
    expect(strips(at(CARRIER_BAY, FACTOR))).toEqual([null]);
    expect(strips(at(CARRIER_BAY, AWAY))).toEqual([null]);
  });

  it("orders one recharge by its part, and only the kinds of work that the quote has (B-090, B-071)", () => {
    expect(one(JOBS, /format!\("(recharge) \{\} \(\{rounds\} rounds\)"/)).toBe("recharge");
    expect(one(JOBS, /Self::Rearm \{ \.\. \} \| Self::Magazine \{ \.\. \} => "([^"]+)"/)).toBe("rearm");
    const bay = parseBayLines([
      `${stands("Phoenix", 88, WORKSHOP)}\n  Condition: operational.\n` +
        "  unjam machine_gun                       15.00cr  0h30\n" +
        "  recharge laser (4 rounds)               20.00cr  0h30\n" +
        "  rearm cannon (10 rounds, 10 ammo_he_105)   30.00cr  0h30",
    ]);
    expect(bay.quotedJobs.map((job) => job.orderToken)).toEqual(["machine_gun", "laser", "cannon"]);
    const plan = buildBayTriagePlan(bay, 1_000_000, ["laser"]);
    expect(plan.selected).toMatchObject({ jobCount: 1, estimatedCostMinor: 2_000, orderCommand: "+bay/order #88=laser" });
    expect(plan.fullOverhaul.orderCommand).toBe("+bay/order #88=machine_gun,laser,cannon");

    const bulk = (...kinds: string[]) => buildBayBulkOrder(bay, "#88", kinds).command;
    expect(bulk("mend", "unjam")).toBe("+bay/order #88=unjam");
    expect(bulk("armor")).toBeNull();
    expect(bulk("rearm")).toBe("+bay/order #88=rearm");
    const charged = { ...bay, quotedJobs: bay.quotedJobs.filter((job) => job.kind === "recharge") };
    expect(buildBayBulkOrder(charged, "#88", ["rearm"]).command).toBe("+bay/order #88=rearm");
    // A report with no work in it has nothing to order.
    expect(buildBayBulkOrder({ ...bay, quotedJobs: [] }, "#88").command).toBeNull();
  });
});

describe("the work-order desk (B-078)", () => {
  const WORKORDER = rust("mush-industry/src/workorder.rs");
  const PROVIDER = rust("mush-industry/src/provider.rs");
  const states = [...one(WORKORDER, /pub enum WorkOrderState \{([\s\S]*?)\n\}/).matchAll(/^ {4}([A-Z][A-Za-z]+)( \{)?/gm)].map((m) =>
    // `@wo/list` prints the state as Rust writes it, with the fields that some carry.
    m[2] ? `${m[1]} { cause: TimelineChanged }` : m[1]!,
  );
  const names = (source: string) => [...source.matchAll(/WorkOrderState::([A-Za-z]+)/g)].map((m) => m[1]!).sort();
  const desk = (state: string) => parseFacilityWorkOrderLines([`wo#1111222233334444: ${state} at facility #43, quantity 2.`]);
  const where = (rule: (row: ReturnType<typeof desk>["workOrders"][number]) => boolean) =>
    states.filter((state) => rule(desk(state).workOrders[0]!)).map((state) => state.split(" ")[0]!).sort();

  it("delivers, cancels and closes an order as the server does", () => {
    expect(states.length).toBe(9);
    const deliver = PROVIDER.slice(PROVIDER.indexOf("fn wo_deliver("));
    expect(where((row) => row.isDeliverable)).toEqual(names(one(deliver, /match order\.state\(\) \{\s*([^=]+)=> \{\}/)));
    const terminal = names(one(WORKORDER, /fn is_terminal[\s\S]*?matches!\(([\s\S]*?)\)\s*\}/));
    expect(where((row) => row.isTerminal)).toEqual(terminal);
    const done = names(one(PROVIDER, /fn cancel_cutoff\([^{]*\{\s*if \*order\.state\(\) == ([^{]+)\{/));
    expect(where((row) => !row.isCancelable)).toEqual([...terminal, ...done].sort());
    expect(where((row) => row.isDraft)).toEqual(["Draft"]);
    expect(where((row) => row.isInterrupted)).toEqual(["Interrupted"]);
  });

  it("puts a finished order's delivery first, and not one that still runs", () => {
    expect(buildFacilityWorkOrderRouter(desk("AwaitingDelivery")).priorityActionCommand).toBe("@wo/deliver wo#1111222233334444");
    for (const state of ["Running", "Ready", "Completed { commit: 1 }"])
      expect(buildFacilityWorkOrderRouter(desk(state)).priorityActionCommand, state).toBeNull();
  });
});

describe("the recovery desk (B-066)", () => {
  it("reads each refusal as the server words it, and starts again at each status", () => {
    const body = one(rust("mush-campaign/src/recovery.rs"), /pub const fn public\(self\)[^{]*\{([\s\S]*?)\n {4}\}/);
    const refusals = [...body.matchAll(/"([^"]+)"/g)].map((m) => m[1]!).filter((line) => !line.startsWith("Recovery is not enabled"));
    expect(refusals).toHaveLength(3);
    const status = "Recovery: 0 waiting, 1 loaners out, tiers [scout].";
    const eligible = "You are eligible (0 accessible operational assets).";
    for (const refusal of refusals) {
      let lines: string[] = [];
      for (const line of [status, eligible, status, refusal]) {
        const next = foldRecoveryAndContactsLines(lines, line);
        expect(next, line).not.toBeNull();
        lines = next!;
      }
      expect(parseRecoveryAndContactsLines(lines)).toMatchObject({ eligible: false, eligibilityText: refusal, accessibleAssets: null });
    }
    expect(parseRecoveryAndContactsLines([status, eligible, status])).toMatchObject({ eligible: null, eligibilityText: null });
    expect(parseRecoveryAndContactsLines([status, refusals[0]!, status, eligible])).toMatchObject({ eligible: true, eligibilityText: eligible });
  });
});
