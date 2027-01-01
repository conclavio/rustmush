// `port.passage` for the tests of the cards that draw a made-up app (doc 53 unit CL.34). It answers for the hold that the
// app has, as the server does, and what a voyage takes is what the test says.

import { render as draw } from "@testing-library/svelte";

import { PlanDraftStore } from "../stores/planDraft.svelte";
import type { PortFeedStore, SectionView } from "../stores/portFeeds.svelte";
import { type Passage, passageOfView } from "../tacsim/passage";
import { PORT_IDS, portRef } from "../tacsim/reference";
import { heldFeeds } from "./heldFeeds";

type Row = Record<string, unknown>;

export interface Need {
  burn_t: number;
  crew_days: number;
  total_ic_secs?: number;
}

/** What each voyage takes, or the line with which it is refused. */
export type Needs = Readonly<Record<string, Need | string>>;

/** A short hop: only an empty tank and an empty locker are not enough for it. */
const HOP: Need = { burn_t: 1, crew_days: 1, total_ic_secs: 86_400 };

interface Hold {
  propellantKg?: number;
  provisionsCrewDays?: number;
}

interface MadeUpApp {
  chart?: { frame?: { chart?: { routes?: { venue: string; loaded?: { burn_t: number; crew_days: number; total_s: number } | null }[] } } | null } | null;
  portFeeds?: PortFeedStore;
  planDraft?: PlanDraftStore;
  /** What the test says that the voyages take. */
  needs?: Needs;
  /** The ports that she can clear for, when the test does not mean all of them. */
  clears?: readonly string[];
  /** What the server says of the places. */
  places?: Readonly<Record<string, unknown>>;
  tacsim?: {
    ambient?: { port?: string | null; settledPad?: boolean; ownStowage?: Hold | null; stowage?: Hold | null } | null;
    trade?: { stowage?: Hold; hullPort?: string | null; venueId?: string | null } | null;
  } | null;
}

/** An answer of the server for the voyage to `to`. */
export function passageFrame(to: string | undefined, need: Need | string, tank: number, stores: number, from = "ceres", clears: readonly string[] = PORT_IDS): Row {
  const ports = PORT_IDS.filter((id) => id !== from && clears.includes(id));
  const refused = !to ? null : to === from ? "She lies there already." : typeof need === "string" ? need : null;
  const it = typeof need === "string" ? HOP : need;
  const [tankShort, storesShort] = [Math.max(0, it.burn_t + 1 - tank), Math.max(0, it.crew_days - stores)];
  const blocked = tankShort > 0 ? "The tank is short." : storesShort > 0 ? "The locker is short." : null;
  return {
    from: { venue: from }, refused_text: refused, ask_again_utc: null,
    destinations: ports.map((id) => ({
      venue: id, port_name: portRef(id)!.name, is_site: Boolean(portRef(id)!.site),
      via_options: [from, id].sort().join() === "ceres,stickney" ? [{ via: "kirkwood_depot", via_label: "Kirkwood Depot" }] : [],
    })),
    passage: !to || refused !== null ? null : {
      to: { venue: to, port_name: portRef(to)?.name ?? to },
      burn_t: it.burn_t, crew_days: it.crew_days, total_ic_secs: it.total_ic_secs ?? 86_400,
      maneuver_t: 1, tank_t: tank, tank_needed_t: it.burn_t + 1, tank_short_t: tankShort,
      stores_crew_days: stores, stores_needed_crew_days: it.crew_days, stores_short_crew_days: storesShort,
      throttle_that_fits: null, duty_estimate_text: null, plan_blocked_text: null,
      can_depart: blocked === null, depart_blocked_text: blocked,
    },
  };
}

/** The same as the clients read it. */
export function passageOf(to: string, need: Need, tank: number, stores: number): Passage {
  const frame = passageFrame(to, need, tank, stores);
  return passageOfView({ state: "data", data: frame, frame, old: false, trouble: null });
}

/** What the made-up sky chart says of each route: a test with no `needs` of its own takes one figure for both. */
const chartNeeds = (app: MadeUpApp): Needs =>
  Object.fromEntries(
    (app.chart?.frame?.chart?.routes ?? []).flatMap(({ venue, loaded }) =>
      loaded ? [[venue, { burn_t: loaded.burn_t, crew_days: loaded.crew_days, total_ic_secs: loaded.total_s }]] : [],
    ),
  );

/** Puts passages into the request layer of a made-up app, for the ship and the hold that it has. */
export function answerPassages(app: MadeUpApp): void {
  const feeds = (app.portFeeds ??= heldFeeds());
  const others = feeds.view.bind(feeds);
  const view = (feed: string, section: string, params: Row = {}): SectionView => {
    if (feed !== "port.passage") return others(feed, section, params as never);
    const { ambient, trade } = app.tacsim ?? {};
    const hold = ambient?.ownStowage ?? ambient?.stowage ?? trade?.stowage;
    const at = (ambient?.port || trade?.hullPort || trade?.venueId || "elsewhere").toLowerCase();
    const from = ambient?.settledPad ? "a pad" : (PORT_IDS.find((id) => at.includes(id)) ?? at);
    const to = params["to"] as string | undefined;
    const need = (to ? (app.needs ?? chartNeeds(app))[to] : null) ?? HOP;
    const tank = Math.floor((hold?.propellantKg ?? 0) / 1_000);
    const frame = passageFrame(to, need, tank, Math.floor(hold?.provisionsCrewDays ?? 0), from, app.clears);
    for (const row of app.places ? (frame["destinations"] as Row[]) : []) row["about"] = app.places![row["venue"] as string] ?? null;
    return { state: "data", data: frame, frame, old: false, trouble: null };
  };
  Object.assign(feeds, { view });
}

const answered = new WeakSet<object>();

/** `render` of a window, with an app that has passages. */
export const render: typeof draw = ((component: never, options: never, ...rest: never[]) => {
  const { props, app = props?.app } = (options ?? {}) as { props?: { app?: MadeUpApp; onCmd?: (cmd: string) => void }; app?: MadeUpApp };
  if (app && !answered.has(app)) {
    answered.add(app);
    answerPassages(app);
    app.planDraft ??= new PlanDraftStore(props?.onCmd ?? (() => {}));
  }
  return draw(component, options, ...rest);
}) as never;
