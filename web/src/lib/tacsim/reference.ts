/**
 * The server's own figures: goods, recipes, hulls, the ports' posted prices, routes and named constants (doc 53, CL.6).
 * A Rust test writes `reference.json` from the packs and constants of the server, and Unity reads the same file. A figure
 * of the server that is typed here or in another client file is a copy that nothing compares, so take it from here.
 *
 * A posted price is the authored one. The live one is in `port.trade`: use a posted price only where there is no live one.
 */
import reference from "./reference.json";

export type GoodId = keyof typeof reference.goods;
export type RecipeId = keyof typeof reference.recipes;
export type UnitId = keyof typeof reference.units;
export type PortId = keyof typeof reference.ports;
export type RouteId = keyof typeof reference.routes;
export type BodyId = keyof typeof reference.bodies;

export interface GoodRef {
  readonly label: string;
  readonly class: string;
  readonly unit: string;
  readonly mass_kg: number;
  readonly volume_l: number;
  readonly stowage: string;
  readonly consumable: boolean;
  readonly reference_minor: number;
  /** How many rounds a unit of ammunition holds. */
  readonly rounds_per_unit: number | null;
  /** What a drill stopped on that is no ore: a thing to keep or to sell by itself. */
  readonly is_find: boolean;
}

export interface RecipeRef {
  readonly label: string;
  /** What makes it: the works, any shipyard, the heavy yard alone, or the relay foundry. */
  readonly shop: string;
  readonly work_units: number;
  readonly inputs: readonly { readonly good: string; readonly qty: number }[];
  /** A good, or the hull's own id for a hull. */
  readonly output: string;
  readonly output_qty: number;
}

export interface UnitRef {
  readonly label: string;
  readonly dry_mass_kg: number;
  readonly tow_kg: number;
  readonly bay_volume_l: number;
  readonly berths: number;
  readonly occupant_kg: number;
  readonly payload_ceiling_kg: number;
  readonly cargo_kg: number;
  readonly cargo_l: number;
  readonly stores_kg: number;
  readonly stores_l: number;
  readonly service_reach_cm: number;
  readonly hopper_kg: number;
  readonly hopper_l: number;
  readonly propellant_kg: number;
  readonly provisions_kg: number;
  readonly landing_accel_mg: number;
  readonly walkable_rooms: number;
  readonly bay: { readonly slots: number; readonly mass_kg: number; readonly volume_l: number } | null;
  /** A full magazine, in units of the good that fills it. */
  readonly rounds: Readonly<Record<string, number>>;
}

export interface PostedBid {
  readonly org: string;
  readonly buyer: string;
  readonly good: string;
  readonly price_minor: number;
  readonly cap: number;
  readonly per_ic_day: number;
}

export interface FacilityRef {
  readonly operator: string;
  readonly slots: number;
  readonly multiplier_permille: number | null;
  readonly capital_major: number;
  readonly lifetime_years: number;
  readonly upkeep_permille: number;
  readonly staff: number;
  readonly wage_major: number;
  readonly margin_permille: number;
}

export type FacilityKind = "workshop" | "refinery" | "works" | "yard" | "recovery";

export interface PortRef {
  readonly name: string;
  readonly role: string;
  readonly body: string;
  readonly authority: string | null;
  readonly release_fee_minor: number | null;
  readonly medical_beds: number;
  readonly fixed_relay: boolean;
  readonly orgs: readonly { readonly id: string; readonly name: string; readonly capital_major: number }[];
  readonly asks: Readonly<Record<string, number>>;
  readonly bids: readonly PostedBid[];
  readonly exports: readonly {
    readonly org: string;
    readonly good: string;
    readonly per_ic_day: number;
    readonly export_minor_per_ic_day: number;
  }[];
  readonly mills: readonly {
    readonly org: string;
    readonly takes: string;
    readonly makes: string;
    readonly in_qty: number;
    readonly out_qty: number;
    readonly with: string | null;
    readonly with_qty: number;
    readonly batch_t: number;
    readonly per_ic_day: number;
  }[];
  readonly facilities: Readonly<Partial<Record<FacilityKind, FacilityRef>>>;
  readonly premium: { readonly k_permille: number; readonly cap_permille: number } | null;
  readonly emergency: {
    readonly org: string;
    readonly ratio_permille: number;
    readonly goods: readonly string[];
    readonly intake: number;
  } | null;
  readonly shops: readonly {
    readonly id: string;
    readonly name: string;
    readonly keeper: string;
    readonly keeper_name: string;
    /** The entries of the rooms with a counter. The first is the keeper's. */
    readonly rooms: readonly string[];
    readonly goods: readonly string[];
    readonly parts: boolean;
  }[];
  readonly site: {
    readonly zone: string;
    readonly tenure: string;
    readonly worked_permille: number;
    readonly paper: string | null;
    readonly paper_bond_minor: number;
  } | null;
}

export interface RouteRef {
  readonly from: string;
  readonly to: string;
  readonly legs: number;
  readonly hazard: number;
  readonly interdiction: number;
}

export interface BodyRef {
  readonly parent: string | null;
  readonly orbit_au: number;
  readonly period_days: number;
  readonly surface_mg: number | null;
  readonly radius_km: number | null;
  readonly ascent_mps: number | null;
  readonly outer_kind: string | null;
  readonly zone: string | null;
  readonly ore_goods: readonly string[] | null;
}

export const GOODS: Readonly<Record<GoodId, GoodRef>> = reference.goods;
export const RECIPES: Readonly<Record<RecipeId, RecipeRef>> = reference.recipes;
export const UNITS: Readonly<Record<UnitId, UnitRef>> = reference.units;
export const PORTS: Readonly<Record<PortId, PortRef>> = reference.ports;
export const ROUTES: Readonly<Record<RouteId, RouteRef>> = reference.routes;
export const BODIES: Readonly<Record<BodyId, BodyRef>> = reference.bodies;
export const WEAPONS = reference.weapons;
export const SENSORS = reference.sensors;
export const TOOLS = reference.tools;
export const LEASES = reference.leases;
export const COOP = reference.coop;
export const RELIEF = reference.relief;
export const CORES = reference.cores;
export const CORE_INTEGRATION = reference.core_integration_permille;
export const CORE_FITTING = reference.core_fitting_minor;
export const TARIFF = reference.tariff;
export const SPACE_FITS = reference.space_fits;
export const SPACE_MOUNTS = reference.space_mounts;
export const CLUSTERS = reference.clusters;
export const TRAVELERS = reference.travelers;
export const CREW = reference.crew;
export const SURVEYS = reference.surveys;
export const RAIDERS = reference.raiders;
export const PICKETS = reference.pickets;
export const RELAYS = reference.relays;
export const TRANSIT_DUTY = reference.transit_duty;
export const IMPORT_DUTY = reference.import_duty;
export const HAULER = reference.hauler;
export const CONSTANTS = reference.constants;

export const PORT_IDS = Object.keys(PORTS) as PortId[];
/** The six ports with a market. The other venues are mining sites. */
export const MARKET_PORT_IDS: readonly PortId[] = PORT_IDS.filter((id) => PORTS[id].role === "port");

/** The row of any good, or undefined: for a slug that a player or a feed names. */
export const goodRef = (slug: string): GoodRef | undefined => (GOODS as Readonly<Record<string, GoodRef>>)[slug];
/** A line that names goods by their ids, such as `5 metals + 1 carbon_ore`, with the catalog's names. */
export const withGoodNames = (line: string): string => line.replace(/[a-z][\w.]*/g, (word) => goodRef(word)?.label ?? word);
/** What the works make, by the id of the recipe. */
export const WORKS_RECIPES: readonly [string, RecipeRef][] = Object.entries(RECIPES).filter(([, { shop }]) => shop === "works");
/** The row of any port or site, or undefined. */
export const portRef = (id: string): PortRef | undefined => (PORTS as Readonly<Record<string, PortRef>>)[id];

/** How much of `good` one batch of `recipe` takes: 0 when it takes none. */
export const inputQty = (recipe: RecipeId, good: GoodId): number =>
  RECIPES[recipe].inputs.find((input) => input.good === good)?.qty ?? 0;

/** The best posted bid for `good` at `port`. */
export function postedBid(port: PortId, good: string): PostedBid | null {
  const bids = PORTS[port].bids.filter((bid) => bid.good === good);
  return bids.reduce<PostedBid | null>((best, bid) => (best && best.price_minor >= bid.price_minor ? best : bid), null);
}

/** What `qty` units bring at a posted bid: no more of them than the house takes. */
export const postedWorth = (bid: PostedBid, qty: number): number => bid.price_minor * Math.min(qty, bid.cap);

/** The posted bid, at any port, that pays the most for `qty` units of `good`. */
export function bestPostedBid(good: string, qty: number): { port: PortId; bid: PostedBid } | null {
  let best: { port: PortId; bid: PostedBid } | null = null;
  for (const port of PORT_IDS) {
    for (const bid of PORTS[port].bids) {
      if (bid.good === good && postedWorth(bid, qty) > (best ? postedWorth(best.bid, qty) : 0)) best = { port, bid };
    }
  }
  return best;
}

/** The lowest posted ask for `good` at any port. */
export function bestPostedAsk(good: string): { port: PortId; minor: number } | null {
  let best: { port: PortId; minor: number } | null = null;
  for (const port of PORT_IDS) {
    const minor = PORTS[port].asks[good];
    if (minor !== undefined && (!best || minor < best.minor)) best = { port, minor };
  }
  return best;
}

/** Whole credits, with a comma between the thousands: `1,500cr`. */
export const wholeCredits = (minor: number): string => `${(minor / 100).toLocaleString("en-US")}cr`;

/** The crew-days of stores that a hull's locker holds. */
export const lockerCrewDays = (hull: UnitId): number => UNITS[hull].provisions_kg / GOODS.provisions.mass_kg;
