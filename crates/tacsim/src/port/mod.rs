//! **The trade run's port code** (doc 18 cut IC2; doc 18 §4.2 "Compartments",
//! §4.3 "The capacity function", §4.4, §4.7).
//!
//! [`crate::port::capacity`] is the one pure function a hull's stowage compartments are
//! checked through, everywhere a load is asked about: the market lot leg's
//! pre-check and the Draw prepare (cuts IC7/IC8), `+ship/plan` and
//! `+ship/hold`, the room gauges (IC6) and the queue's buy clamp and `fill`
//! (IC11). The port tick (cut IC5, [`crate::port_tick`], at the crate root per
//! doc 18 §5's lane note) and the passage planner (cut IC9, `passage.rs`) are
//! separate files (doc 18 §5).
//!
//! **Doc 18 cut IC3** binds the corridor's ports into the world:
//!
//! - [`crate::port::def`] — the `port` pack entry ([`crate::port::PortDef`]) and its checks;
//! - [`crate::port::map`] — the applier's fail-closed record of what it made, one
//!   `tacsim:port:{pack}/{entry}` document per port entry;
//! - [`crate::port::apply`] — the `PortApplier`: the domain, the treasury, the orgs and
//!   their capital (doc 18 §4.7 parts a–c), once, under the content latch;
//! - [`mod@crate::port::readiness`] — the readiness report `@tacsim/port status` renders and
//!   cut IC6 gates `+coop/enrol` on;
//! - [`crate::port::credit`] — `+credit`, the pilot's own account.
//!
//! **Doc 18 cut IC4** makes the programme's hulls places people stand in:
//!
//! - [`crate::port::hull`] — `PortApplier` part (f): each hull Thing, its unit, its seven
//!   rooms and five exit pairs from the Dray's `interior` template, the store
//!   and airlock spaces with the airlock's member rooms and berths, the laid-up
//!   placement and the title under `tacsim.registry`; and the readiness
//!   report's hulls line.
//!
//! Doc 18 cut IC5 — [`crate::port::families`]: the stock-issue receipt and the departure
//! ticket, with the `PassagePlan` they freeze; [`crate::port_tick`] is the tick.
//!
//! **Doc 18 cut IC6** — the Co-op's First Captain programme and boarding:
//!
//! - [`crate::port::coop`] — `+coop`, `+coop/enrol` and `+coop/statement`; the enrolment
//!   document (one per gateway account, ever, D-18-25), the operate gate
//!   ([`crate::port::live_charter`]: the live lease, never the document, D-18-23), the
//!   free-hull rule and the observer that folds a staff-ended lease;
//! - [`crate::port::gauges`] — the pure gauge renders over the capacity function (no pack
//!   text carries a load, D-18-39);
//! - [`crate::port::ship`] — `+ship`, `+ship/hold`, `+ship/board` and `+ship/leave`
//!   (D-18-34), and the hull rooms' status line and gauges on `look`.
//!
//! **Doc 18 cut IC8** — finite stock and port commerce:
//!
//! - [`crate::port::vendor`] — the `PortApplier`'s parts d–e helpers: the authored storefront
//!   and signatory resolved by name in their room at first apply, the clerk, the
//!   storefront vaults, the market vendors, the clerk's grants, the stock plan rows,
//!   the boards and the standing bids;
//! - [`crate::port::stock`] — `tacsim_port_stock` (mint + receipt), the stock arm and the
//!   lapsed-hold release arm the port tick drives;
//! - [`crate::port::market`] — the TacSim implementations of the market's seams: the presence
//!   gate, the hull capacity provider and the port institutions' party caps;
//! - [`crate::port::board`] — the boards 18a names, room by room: what is left, SOLD OUT and
//!   "not buying".
//!
//! **Doc 18 cut IC9** — undock and fly, the first player-runnable flight:
//!
//! - [`crate::port::passage`] — the passage planner over the sky at departure (§4.4, §4.8):
//!   `plan_passage`, `choose_route`, the intercept passes, the Coast burn, the
//!   crew-day rule and the payload;
//! - [`crate::port::burn`] — `tacsim_port_burn`: the burn's prepare recomputes the payload,
//!   the burn and the crew-days from the filed plan and the drive table it holds,
//!   debits the tank and the locker and writes the ticket, matter first, in one
//!   bundle (D-18-11, D-18-46);
//! - [`crate::port::voyage`] — the filed sailing plan (`tacsim:voyage:{hull}`), `+ship/plan`,
//!   `+ship/undock`, the launch arm the port tick drives, the staff terminal for a
//!   held launch and the passage renders.
//!
//! **Doc 18 cut IC10** — selling and the Co-op share:
//!
//! - [`crate::port::proceeds`] — [`crate::port::CoopProceeds`], the market's proceeds policy: the share of the
//!   margin over the programme's live reference ask paid to the Trust out of a sale
//!   from an enrolled hold, the sale line, and the enrolment's sale counters folded
//!   once per settled sale.
//!
//! **Doc 18 cut IC11** — captain's orders, the first cut with the full daily loop:
//!
//! - [`crate::port::when`] — the UTC time helper: `at=`, `until=`, the one rule for when a
//!   depart is due (resolved at its reach) and the OOC departure clock;
//! - [`crate::port::orders`] — the queued sailing plan (`tacsim:orders:{hull}`, D-18-31), its
//!   closed vocabulary, its hold shapes and the verbs `+ship/orders` and
//!   `+ship/order`;
//! - [`crate::port::executor`] — the planning core `+ship/plan` and the order arm share (the
//!   venue's asks and bids, the clamps and their bound words, the projection,
//!   `fill` and the reserve, D-18-41) and the order arm the port tick drives
//!   (D-18-32).
//!
//! **Doc 18 cut IC13** — buyout, graduation and dormancy:
//!
//! - [`buyout`] — `+coop/buyout`: the pilot-issued asset-purchase contract
//!   (`TitleHeld{hull, Trust}` + `Before`, `TitleTransfer` Trust → pilot), the
//!   pilot's escrow, the charter closed with `end_lease` and the Trust's
//!   acceptance last (lead ruling L1); the observer's verdict that graduates on
//!   settlement and re-charters the pilot on a refund (L7);
//! - [`recall`] — the recall in two halves (end the charter; return the hull,
//!   L4): `+coop/release`, staff `@coop/revoke`, and the port tick's recall arm
//!   (dormancy after `dormancy_real_days` without a departure, L3, and the
//!   return of a hull whose charter ended elsewhere); the hold vault is re-homed
//!   to the Trust, never closed (L5).
//!
//! **Doc 20 cut SM.3a** — the terrain vehicle and its carrier (doc 20 §4.1–§4.3):
//!
//! - [`vehicle`] — `PortApplier` part (h): Occator's rig pool laid up in a
//!   staff-only shed, each rig's unit, cab and hopper spaces, its hopper vault
//!   (owned by the system principal `tacsim.vehicles`), its placement and its
//!   title; the readiness report's (ungated) vehicles line and the bay queries;
//! - [`tv`] — `+tv` and `+tv/lease`: the lease record (`tacsim:tvlease:{lease}`),
//!   the lease and the return at Occator's counter, the term settle and the
//!   repossession a charter's end makes;
//! - [`refit`] — `+coop/refit prospector|standard`: the Co-op's yard re-binds a
//!   chartered hull's unit, in place, between the Dray and the Dray-P.
//!
//! **Doc 20 cut SM.5** — legal and market plumbing (doc 20 §7.2–§7.4, §9.1):
//!
//! - [`licence`] — `+licence`, `+licence/buy [go]`: the Freeport Registry's
//!   prospecting licence, an entitlement account plus one `tacsim:licence:{account}`
//!   record, bought through a Public fee contract; [`licence::licence_gate`] is what
//!   every licence-gated act reads first;
//! - the Ceres ore bids' intake drip is a step of [`stock`]'s arm, and the fixed
//!   reference for the Co-op's share on ore is [`proceeds`]'s.
//!
//! **Doc 20 cut SM.10** — claims (doc 20 §9):
//!
//! - [`claims`] — `+claim/stake|renew|release|contest|list` and `+registry <site>`: the
//!   player's own tenure acts under the site's issuer, each ONE `industry_claim_tenure` the
//!   composed authority vouches for, with its fee as a Public contract into the Registry;
//!   the one public word of a block's tenure (`claims::block_tenure_now`).

/// The arrival or the fuel that a captain names (doc 54 unit DP.2).
pub mod aim;
pub mod apply;
// Doc 50 unit LW.3: the port audit.
pub mod audit;
/// Doc 36 cut GC.8a: the bay's repair order, its facility classes and rights, berth and stow,
/// and `+bay`.
pub mod bay_work;
pub mod berth;
/// Doc 39 cut IN.9: the design's bill — §4.8's partition and §4.7's bill (Q-39-14).
pub mod bill;
pub mod board;
pub mod bulletin;
pub mod burn;
pub mod buyout;
pub mod capacity;
/// A haul's leg through a house's storefront, and its ask (doc 50 cut OP.3).
pub mod carried;
/// Doc 19 cut A.3: `+chart` — the sky from where you stand, the passages now and
/// the window over the next IC year (doc 19 §5).
/// Doc 39 cut IN.11: `@industry/census`, the matter census.
pub mod census;
pub mod chart;
/// Doc 19 cut A.3b: the `sky.chart` panel — one frame, three renders (doc 19 §5).
pub mod chart_panel;
/// Doc 20 cut SM.10: the Registry's mining claims (doc 20 §9).
pub mod claims;
/// Doc 39 cut IN.9: the yard commission — a kit lot to a hull somebody can sail (§4.13).
pub mod commission;
pub mod consume;
pub mod coop;
pub mod credit;
pub mod def;
/// A sailing plan filed whole, and the frame that answers it (doc 53c §3.4).
pub mod draft;
/// Doc 23 cut S.2: the ship's seal epoch on the port voyage — the `tacsim.port` tick's epoch
/// arm and the `tacsim_voyage_epoch` action (doc 23 §6, §7).
pub mod epoch;
pub(crate) mod equipment;
pub mod executor;
pub mod facility_sale;
pub mod families;
pub mod gauges;
/// Doc 20 cut SM.9: the `body.ground` panel and `+chart/ground` — the Registry's survey of a
/// body as a list and a flat map (doc 20 §3.1, §10).
pub mod ground_chart;
pub mod hauler;
pub mod house;
pub mod house_arm;
pub mod house_sale;
pub mod house_sweep;
pub mod hull;
pub mod hull_sale;
pub mod import_duty;
pub mod interface;
pub mod jobs;
// Doc 50 unit LW.1: the law asked for a venue and a good, and the papers that lift it.
pub mod law;
// Doc 50 unit LW.3: the receipt of a private sale, and the party who reports it.
pub mod law_report;
/// Doc 53c §3.2: the table of the rig leases, by the rig each is on.
pub(crate) mod lease_table;
pub mod licence;
pub mod locker;
pub mod map;
pub mod market;
/// Doc 36 cut GC.13: a port's medical room, opened as a `medical` facility crew treatment reads.
pub mod medical;
/// Doc 20 cut SM.12a: the Exchange's and Occator's mills — the batch, its ledger
/// and the restock of the house's drawn ask (doc 20 §7.3 "The mill").
pub mod mill;
pub mod orders;
/// Doc 39 cut IN.9: the owned-hull register and the provenance (§4.13, Q-39-33).
pub mod owned;
pub mod passage;
pub mod passenger;
/// What each place of the lane is, and why a pilot goes there.
pub(crate) mod places;
/// Doc 39 cut IN.5: a port's refinery and works rooms, opened as their operators' facilities.
pub mod plant;
/// Doc 39 cut IN.10: the pools — the houses' floors, their funded yard orders and the ferry.
pub mod pools;
/// Doc 19 cut A.4: the reach premium on a port's demand-side bids (doc 19 §6).
pub mod price;
pub mod proceeds;
pub mod readiness;
pub mod recall;
// Doc 50 unit LW.4: the standing loss, the trading restriction and `+record`.
pub mod record;
pub mod refit;
/// Doc 53c §3.2: the table of the yard-built craft, by room.
pub(crate) mod register;
pub(crate) mod relationships;
// Doc 50 unit LW.5 (Q-50-44): seized goods go to the enforcing authority, which offers them.
pub mod seized;
pub mod ship;
/// Doc 44 unit MW.13 (Q-44-26): a player-held mind sealed aboard a ship.
pub mod ship_mind;
pub mod shops;
/// Doc 20 cut SM.2: a mining site's pure reads, its lay-up and its stores line
/// (doc 20 §3.1, §3.3, §3.4).
pub mod site;
/// Doc 20 cut SM.4b: the `site.map` feed and `+tv/map` (doc 20 §10).
pub mod site_map;
pub mod stock;
/// Doc 39 cut IN.5: a works' house purchases, from another house of the port into its stores.
pub mod supply;
pub mod survey;
mod traffic;
pub mod tv;
pub mod upkeep;
/// Doc 53c §3.19: what keeps a vault from being closed, beside the goods in it.
pub mod vault_use;
pub mod vehicle;
pub mod vendor;
pub mod voyage;
pub mod when;
/// Doc 39 cut IN.3: the order contract: `+works` and `+yard` over `@wo`, the escrow, the arm.
pub mod works;
/// Doc 53c §3.2: the table of the order contracts, by whom each is for.
pub(crate) mod works_table;
/// Doc 36 cut GC.7: a port's workshop room, opened as a `bay_refit` facility, and its quote.
pub mod workshop;
/// Doc 20 cut SM.12b: a house's yard at a site — its lay-up, its dispatcher, its seeds and its
/// deliveries (doc 20 §12.3 "Occator's drones").
pub mod yard;

pub use burn::{BURN_ACTION, BURN_KEY_PREFIX, BURN_OUTCOME};
pub use chart::{
    CHART_HELP, CHART_NO_BODY, CHART_NO_LANE, CHART_NO_ROUTE, CHART_NOWHERE, CHART_VERB,
    PLAN_WINDOW_DAYS, WINDOW_DAYS,
};
pub use chart_panel::{
    GRID_HEIGHT, GRID_WIDTH, SKY_CHART_FEED, chart_frame, expand_rows, flat_lines, radial_fraction,
    rasterize,
};
pub use coop::{
    Charter, EndCause, Enrolment, EnrolmentState, EnrolmentStatus, Helm, ProgrammePort, Standing,
    charter_tenant, enrol_gate, gated, helm_holder, helm_of, live_charter, programme_port, shuts,
};
pub use def::{
    AskDef, BLOCK_LETTERS, BidDef, BlockDef, BlockTerms, Design, DesignTerms, EmergencyDef,
    LeaseDesignDef, LeaseGate, LicenceDef, MAX_CAPITAL_RAISES, MAX_EMERGENCY_GOODS,
    MAX_EMERGENCY_RATIO_PERMILLE, MAX_LICENCE_FEE_MAJOR, MAX_LICENCE_TERM_IC_DAYS, MAX_MILL_RATIO,
    MAX_PREMIUM_PERMILLE, MAX_TRANCHE_MAJOR, MAX_VENDOR_MILLS, MAX_YARD_REARM_IC_SECS, MillDef,
    MillRatio, PORT_MINT_CAP_MAJOR, PORT_ROOM_ROLES, PortDef, PortOrgDef, ProgrammeDef,
    ReachPremiumDef, RefreshDef, SITE_BLOCK_COUNT, SiteDef, SiteTenureDef, StockRowDef, Tenure,
    VehiclesDef, VendorDef, YardDef, Zone, capital_schedule, check_ports, room_key, tranches,
};
pub use epoch::{
    EPOCH_ACTION, EPOCH_FAMILY, EPOCH_OUTCOME, EpochKey, EpochLast, EpochOp, ShipEpoch,
    ShipEpochRecord, epoch_pages,
};
pub use executor::{
    Ask, Bid, Bound, FILL_ITERATIONS, FillError, FillTargets, MAX_ORDER_ATTEMPTS,
    MAX_ORDER_REFUSALS, MAX_ORDER_VERIFY_PER_FIRE, ORDER_RESTAGE_SECS, ORDER_RETRY_SECS,
    ORDER_SETTLE_GRACE_SECS, ask_at, bid_at, clamp_buy, clamp_sell, fill_targets, funds_units,
    join_bounds, project_cargo, reserve_for, room_for,
};
pub use families::{
    AskedPassage, LegPlan, Manifest, PassagePlan, PortFamilies, PortHandles, StockIssueId,
    StockReceipt, Ticket, TicketId,
};
pub use licence::{
    LICENCE_PREFIX, LICENCE_SCHEMA, LICENCE_SETTLE_WINDOW_SECS, LICENCE_VERB, Licence,
    LicenceStanding, LicenceState, ic_stamp, licence_gate, licence_key, licence_standing,
    standing_at,
};
pub use map::{
    BidRow, ClerkRow, DesignRow, HouseLicence, HullRow, PORT_MAP_PREFIX, PortMap, PortMapState,
    PortOrgRow, RigRow, SiteRow, StockRow, TrancheRow, VehiclesRow, VendorRow, YardRow,
    port_map_key,
};
pub use market::{
    HOLD_CLEARED, HOLD_ELSEWHERE, HOLD_NOT_HERE, HOLD_PAPERS_DARK, HOLD_UNDER_WAY, HoldPlan,
    NOT_IN_PORT, NOT_YOUR_CHARTER, PlanCompartment, PortCapacity, PortPartyCaps, PortVenueGate,
    capacity_line, governed_hold,
};
pub use mill::{
    MAX_MILL_ATTEMPTS, MAX_RECENT_BATCHES, MILL_ACTION, MILL_FAMILY, MILL_KEY_PREFIX, MILL_OUTCOME,
    MillBatch, MillId, MillLedger, Milled, batch, conserves, ic_day, room_today,
};
pub use orders::{
    HoldNote, Inflight, InflightRefs, LogLine, MAX_DEPART_CREW, MAX_ORDER_LOG_BYTES,
    MAX_ORDER_LOG_LINES, MAX_ORDERS, MAX_PRICE_MAJOR, ORDERS_PREFIX, ORDERS_SCHEMA,
    ORDERS_SHOWN_LOG, OnShort, Order, OrderState, Orders, OrdersState, PlanState, Qty, Reached,
    What, orders_key, orders_key_owner, orders_state,
};
pub use passage::{
    CarriedRig, DAY_SECS, DEFAULT_THROTTLE_PERMILLE, DriveLaw, FlipProfile, G0_MPS2, HomeReserve,
    HullDrive, INTERCEPT_PASSES, KEEP_OUT_AU, LANDING_TWR_PERMILLE, MAX_THROTTLE_PERMILLE,
    MIN_THROTTLE_PERMILLE, PlanError, ReturnReserve, RoutePolicy, SITE_MIN_BURN_T, Spend,
    ascent_mps, burn_kg_for_dv, burn_seconds, carried_kg, choose_route, choose_route_aimed,
    crew_days, detour_km, flip_accel_mps2, flip_profile, free_flight_velocity_dv_mps, home_reserve,
    intercept_passes, landing_twr_permille, least_landing_throttle, leg_distance_km, leg_seconds,
    passage_burn, payload_kg, phases, plan_passage, plan_passage_from,
    remaining_dv_mps_for_propellant, return_reserve_from, route_landing_floor,
};
pub use price::{
    DAY_S, EMERGENCY_CHECK_SECS, EmergencyReading, MAX_SCAN_DAYS, MAX_SCAN_SAMPLES, Reach,
    bid_price_major, emergency_crossed, emergency_readings, emergency_reference_major, median_of,
    premium_permille, priced, reach_for, reach_ratio_permille, scan_days, synodic_days,
};
pub use proceeds::{
    BASELINE_MEMO, CoopProceeds, REFERENCE_DARK, SALE_BOOKS_DARK, SALE_LINE, SALE_LINE_NO_SHARE,
    SALE_NOT_PILOT, SHARE_LABEL, share_of,
};
pub use readiness::{Binding, LineState, Readiness, ReadinessLine, readiness, readiness_in};
pub use stock::{
    DISSOLVE_KEY_PREFIX, MAX_CLERK_ROWS, STOCK_ACTION, STOCK_KEY_PREFIX, STOCK_OUTCOME,
    STOCK_SOURCE_KIND,
};
pub use voyage::{
    Departed, LAUNCH_GRACE_FIRES, LAUNCH_WATCH_FIRES, POLICY_USAGE, PassageOptions, PendingVoyage,
    THROTTLE_USAGE, VIA_UNKNOWN, VOYAGE_PREFIX, VOYAGE_SCHEMA, Voyage, VoyageState, voyage_key,
    voyage_key_owner,
};
pub use when::{MAX_AHEAD_SECS, MAX_WINDOW_SECS, NotBefore};
pub use yard::{
    DISPATCH_ACTION, DISPATCH_FAMILY, DISPATCH_KEY_PREFIX, DISPATCH_OUTCOME, DISPATCHER_NAME,
    Delivery, DispatchKey, DispatchLedger, HOUSE_LICENCE_NAME, HOUSE_RIG_LINE, HOUSE_RIG_SLOT,
    MAX_DISPATCH_ATTEMPTS, MAX_RECENT_DELIVERIES, YARD_STAYS, YardView, deliverable, dispatchers,
    house_rigs, is_dispatcher_of, operates, operating_hull, operator_principal, rig_lease,
    yard_of_dispatcher, yard_of_hull, yards,
};

pub(crate) mod boarding;
