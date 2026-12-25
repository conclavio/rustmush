// The trade window, with its works, its jobs and its sailing plan, and the cargo and Co-op windows that it leads to.
import type { Capture, Hand } from "../hand";

const works = (at: string | RegExp, open?: string) => async (hand: Hand) => {
  await hand.window("trade", "Works & Yard");
  if (open) await hand.press(open);
  await hand.show(hand.region(at));
};
const jobs = (at: string) => async (hand: Hand) => {
  await hand.window("trade", "Jobs & Crew");
  await hand.show(hand.region(at));
};
const coop = (at: string) => async (hand: Hand) => {
  await hand.window("coop");
  await hand.show(hand.region(at));
};

export const TRADE: Capture[] = [
  { id: "trade-exchange", go: (hand) => hand.window("trade") },
  { id: "trade-exchange-loading", soon: true, before: () => void (window.screens.silent = true), go: (hand) => hand.window("trade") },
  { id: "trade-exchange-no-answer", before: () => void (window.screens.silent = true), go: (hand) => hand.window("trade") },
  {
    id: "trade-exchange-empty",
    before: () => {
      const { frames } = window.screens;
      Object.assign(frames["port.trade"]!, { listings: [], open_quotes: [], market_bulletins: [], ship: null });
      for (const key of ["my_listings", "my_orders"]) frames["port.finance"]![key] = { rows: [], total: 0, truncated: false };
    },
    go: (hand) => hand.window("trade"),
  },
  { id: "trade-listings", go: async (hand) => {
    await hand.window("trade", "Post Listing");
    await hand.show(hand.region("my listings and open quotes"));
  } },
  { id: "trade-listings-confirm", soon: true, go: async (hand) => {
    await hand.window("trade", "Withdraw");
    await hand.show(hand.region("my listings and open quotes"));
  } },
  { id: "trade-listings-refused", before: () => void (window.screens.refusal = "Too many requests. Wait a moment."), go: async (hand) => {
    await hand.window("trade");
    await hand.show(hand.region("my listings and open quotes"));
  } },
  { id: "trade-history", go: (hand) => hand.window("trade", "24-Week History") },
  { id: "trade-depth", go: async (hand) => {
    await hand.window("trade", "24-Week History", "Public Depth");
    await hand.show(hand.region("public market depth ladder"));
  } },
  { id: "trade-debts", go: async (hand) => {
    await hand.window("trade", "Arrears & Debts");
    await hand.show(hand.region("open debts cards"));
  } },
  { id: "trade-help", go: async (hand) => {
    await hand.window("trade", /^Help:/);
    await hand.show(hand.region("help page"));
  } },
  { id: "trade-jobs", go: (hand) => hand.window("trade", "Jobs & Crew") },
  { id: "trade-jobs-work", go: jobs("your work") },
  { id: "trade-jobs-crew", before: () => window.screens.take("port.jobs", "port_jobs_crew.json", "crew_for_hire", "crew"), go: jobs("crew for hire") },
  { id: "trade-jobs-passengers", go: jobs("your passengers") },
  { id: "trade-jobs-salvage", before: () => {
    window.screens.take("port.operations", "port_operations_salvage.json", "salvage");
    window.screens.take("port.operations", "port_operations_used_hulls.json", "used_hulls");
  }, go: jobs("salvage claims and restored hulls") },
  { id: "trade-bay", before: () => window.screens.take("port.industry", "port_industry_bay.json", "bay", "orders"), go: works("ship bay and ordnance") },
  { id: "trade-bay-workshop", before: () => {
    window.screens.named["hull_id"] = window.screens.sample("port_industry_workshop.json");
    window.screens.take("port.industry", "port_industry_workshop.json", "bay");
  }, go: works("ship bay and ordnance") },
  { id: "trade-works", go: works("works and yard") },
  { id: "trade-works-quote", before: () => void (window.screens.named["recipe"] = window.screens.sample("port_industry_recipe.json")), go: async (hand) => {
    await hand.window("trade", "Works & Yard");
    await hand.click(hand.page.getByRole("button", { name: "Quote", exact: true }).first());
    await hand.show(hand.region("works and yard"));
  } },
  { id: "trade-cores", before: () => {
    window.screens.take("port.industry", "port_industry_core_shop.json", "core_shop");
    window.screens.take("port.operations", "port_operations_end_user.json", "end_user");
  }, go: works("governed core shop", "Core Shop") },
  { id: "trade-mind-berth", before: () => window.screens.take("port.fleet", "port_fleet_held.json", "hulls"), go: works("mind aboard", "Ship Mind") },
  { id: "trade-refit", go: works("coop yard") },
  { id: "trade-posture", go: works(/^The posture of the/, "Posture & Captives") },
  { id: "trade-captives", before: () => window.screens.take("port.fleet", "port_fleet_captives.json", "captives"), go: works("captives aboard", "Posture & Captives") },
  { id: "trade-atlas", go: works("corridor atlas, world clock and rules packs", "Corridor Atlas") },
  { id: "trade-bench", go: async (hand) => {
    await hand.window("trade", "Works & Yard", "Mind Bench", "Report");
    await hand.show(hand.region("proving run report"));
    await hand.show(hand.region("proving bench"));
  } },
  { id: "trade-contacts", go: works("sensor contacts desk", "Contacts") },
  { id: "trade-operations", go: works("declared operations", "Declared Operations") },
  { id: "trade-advisors", go: works("refining profit analyzer and corridor risk trade matrix", "Smelt & Route Advisor") },
  { id: "sailing-route", go: (hand) => hand.window("sailing") },
  { id: "sailing-plan", before: () => window.screens.take("port.fleet", "port_fleet_plan.json", "hulls"), go: sailing },
  { id: "sailing-plan-held", before: () => window.screens.take("port.fleet", "port_fleet_held.json", "hulls"), go: sailing },
  { id: "sailing-under-way", room: "underWay", before: () => window.screens.atSea("port_fleet_under_way.json", "The Salt Moth is under way; a passage is planned at a berth."), go: sailing },
  { id: "sailing-stopped", before: () => window.screens.atSea("port_fleet_stopped.json", "The Salt Moth is not at a berth."), go: sailing },
  { id: "trade-journeys", before: () => {
    const { frames, sample } = window.screens;
    const [ships, stopped] = ["port_fleet_under_way.json", "port_fleet_stopped.json"].map((file) => sample(file)["hulls"] as { rows: object[]; total: number });
    ships!.rows.push(...stopped!.rows);
    ships!.total = ships!.rows.length;
    frames["port.fleet"]!["hulls"] = ships;
    window.screens.take("port.fleet", "port_fleet_under_way.json");
  }, go: async (hand) => {
    await sailing(hand);
    await hand.show(hand.page.getByText("Her passage stopped"));
    await hand.show(hand.region(/^The passage of the Passenger Moth/));
  } },
  { id: "sailing-draft", go: draft("port_plan.json") },
  { id: "sailing-draft-refused", go: draft("port_plan_refused.json") },
  { id: "cargo-hold", go: (hand) => hand.window("inventory") },
  { id: "cargo-locker", go: async (hand) => {
    await hand.window("inventory", /^Port Locker/);
    await hand.show(hand.region("ship hold and port locker transfer"));
  } },
  { id: "coop-charter", go: (hand) => hand.window("coop") },
  { id: "coop-treasury", go: coop("treasury") },
  { id: "coop-vaults", before: () => window.screens.take("port.finance", "port_finance_lost_ship.json", "vaults", "lots"), go: coop("vaults") },
  { id: "coop-assets", before: () => window.screens.take("port.finance", "port_finance_assets.json", "assets"), go: coop("assets") },
  { id: "coop-loans", before: () => window.screens.take("port.fleet", "port_fleet_grants.json", "unit_grants"), go: coop("unit grants") },
];

async function sailing(hand: Hand): Promise<void> {
  await hand.window("sailing");
  await hand.show(hand.region("filed sailing plan orders"));
}

/** A run of orders that the player is about to file, and the server's check of it. */
function draft(file: string) {
  return async (hand: Hand) => {
    await hand.window("sailing");
    await hand.page.evaluate((from) => window.screens.draft(from), file);
    await hand.settle();
    await hand.show(hand.region("sailing plan to file"));
  };
}
