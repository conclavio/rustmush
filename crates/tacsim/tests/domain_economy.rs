//! tacsim's integration tests: the `domain_economy` binary, the surface, ports, market, claims, plans, mining, drones and industry.
//!
//! One of four domain binaries (doc 43 cut TS.12, adopted by D-43-5 on 2026-11-04). Each module
//! below was a `tests/<name>.rs` target of its own until test-strategy cut T.3 merged them (every
//! integration binary links the whole engine), and it lives at `tests/domain_economy/<name>.rs`. The CI's ten
//! `tacsim-integration-N` cells build all four binaries and each runs its share of their tests,
//! planned by measured time (scripts/tacsim-cells.py, since 2026-11-18), so nothing is ever
//! resharded: **a new test is a `mod` line here**, in the domain it belongs to (rule 2.3 #3). A module imports only from its
//! own binary; the field helpers are the `*_rig` modules under tests/support/field/, declared in
//! every root.
//!
//! One module: `cargo nextest run -p tacsim --test domain_economy -E 'test(/^<module>::/)'` or
//! `cargo test -p tacsim --test domain_economy <module>::` (a substring filter, so no module here may be a
//! suffix of another's name; `ci_tacsim_shards` refuses that). One test: `... --test domain_economy
//! <module>::<fn> -- --exact`. Sweeps run under nextest, one process per test; under plain
//! multi-threaded `cargo test` these modules share one process and its statics.

#[path = "support/bay_gates.rs"]
mod bay_gates;
#[path = "support/field/claim_rig.rs"]
mod claim_rig;
#[path = "support/field/custody_rig.rs"]
mod custody_rig;
#[path = "support/field/driving_rig.rs"]
mod driving_rig;
#[path = "support/error_log.rs"]
mod error_log;
#[path = "support/field/field_host_rig.rs"]
mod field_host_rig;
#[path = "support/field/field_raiders_rig.rs"]
mod field_raiders_rig;
#[path = "support/gate_names.rs"]
mod gate_names;
#[path = "support/gate_table.rs"]
mod gate_table;
#[path = "support/geology_keyed.rs"]
mod geology_keyed;
#[path = "support/field/grounds_rig.rs"]
mod grounds_rig;
#[path = "support/operations_gates.rs"]
mod operations_gates;
#[path = "support/people_gates.rs"]
mod people_gates;
#[path = "support/port_sample.rs"]
mod port_sample;
#[path = "support/field/site_record_rig.rs"]
mod site_record_rig;
mod support;
#[path = "support/vertex.rs"]
mod vertex;
#[path = "support/field/works_rig.rs"]
mod works_rig;

#[path = "domain_economy/claims.rs"]
mod claims;
#[path = "domain_economy/co9_house_hulls.rs"]
mod co9_house_hulls;
#[path = "domain_economy/commerce.rs"]
mod commerce;
#[path = "domain_economy/consent_rs10.rs"]
mod consent_rs10;
#[path = "domain_economy/coop.rs"]
mod coop;
#[path = "domain_economy/deposits.rs"]
mod deposits;
#[path = "domain_economy/drones.rs"]
mod drones;
#[path = "domain_economy/e48_l4_yard.rs"]
mod e48_l4_yard;
#[path = "domain_economy/e7c1.rs"]
mod e7c1;
#[path = "domain_economy/e7r1.rs"]
mod e7r1;
#[path = "domain_economy/e7r2.rs"]
mod e7r2;
#[path = "domain_economy/economy.rs"]
mod economy;
#[path = "domain_economy/ex10_haulers.rs"]
mod ex10_haulers;
#[path = "domain_economy/ex1b_venue.rs"]
mod ex1b_venue;
#[path = "domain_economy/ex3_board.rs"]
mod ex3_board;
#[path = "domain_economy/ex4_charges.rs"]
mod ex4_charges;
#[path = "domain_economy/ex5_jobs.rs"]
mod ex5_jobs;
#[path = "domain_economy/ex6_escort_passage.rs"]
mod ex6_escort_passage;
#[path = "domain_economy/ex6_haul.rs"]
mod ex6_haul;
#[path = "domain_economy/ex7_wages.rs"]
mod ex7_wages;
#[path = "domain_economy/ex7b_discharge.rs"]
mod ex7b_discharge;
#[path = "domain_economy/ex8_prices.rs"]
mod ex8_prices;
#[path = "domain_economy/ex9_balance.rs"]
mod ex9_balance;
#[path = "domain_economy/held_lots_48e.rs"]
mod held_lots_48e;
#[path = "domain_economy/house_arm_rs6b.rs"]
mod house_arm_rs6b;
#[path = "domain_economy/house_resale_rs6c2.rs"]
mod house_resale_rs6c2;
#[path = "domain_economy/house_sweep_rs6c.rs"]
mod house_sweep_rs6c;
#[path = "domain_economy/hull_resale_ex2.rs"]
mod hull_resale_ex2;
#[path = "domain_economy/in10_pools.rs"]
mod in10_pools;
#[path = "domain_economy/in11_matter.rs"]
mod in11_matter;
#[path = "domain_economy/in1_accounting.rs"]
mod in1_accounting;
#[path = "domain_economy/in2_lifecycle.rs"]
mod in2_lifecycle;
#[path = "domain_economy/in3_order_contract.rs"]
mod in3_order_contract;
#[path = "domain_economy/in5_production.rs"]
mod in5_production;
#[path = "domain_economy/in6_part_lot.rs"]
mod in6_part_lot;
#[path = "domain_economy/in7_part_recipes.rs"]
mod in7_part_recipes;
#[path = "domain_economy/in8_mass_scrap.rs"]
mod in8_mass_scrap;
#[path = "domain_economy/l2_title.rs"]
mod l2_title;
#[path = "domain_economy/landing.rs"]
mod landing;
#[path = "domain_economy/lane.rs"]
mod lane;
#[path = "domain_economy/lw1_restricted_goods.rs"]
mod lw1_restricted_goods;
#[path = "domain_economy/lw2_offense_record.rs"]
mod lw2_offense_record;
#[path = "domain_economy/lw3_law_audit.rs"]
mod lw3_law_audit;
#[path = "domain_economy/lw4_record.rs"]
mod lw4_record;
#[path = "domain_economy/market_cl12.rs"]
mod market_cl12;
#[path = "domain_economy/mill.rs"]
mod mill;
#[path = "domain_economy/mining.rs"]
mod mining;
#[path = "domain_economy/move_policy_48e.rs"]
mod move_policy_48e;
#[path = "domain_economy/op3_hauls.rs"]
mod op3_hauls;
#[path = "domain_economy/op4_stockpile.rs"]
mod op4_stockpile;
#[path = "domain_economy/op5_import_duty.rs"]
mod op5_import_duty;
#[path = "domain_economy/op7_operation.rs"]
mod op7_operation;
#[path = "domain_economy/orders.rs"]
mod orders;
#[path = "domain_economy/pl2_producers.rs"]
mod pl2_producers;
#[path = "domain_economy/pl4_works_mills.rs"]
mod pl4_works_mills;
#[path = "domain_economy/pl5_escrow.rs"]
mod pl5_escrow;
#[path = "domain_economy/pl6_ceres_yard.rs"]
mod pl6_ceres_yard;
#[path = "domain_economy/pl8_parts_market.rs"]
mod pl8_parts_market;
#[path = "domain_economy/plans.rs"]
mod plans;
#[path = "domain_economy/plumbing.rs"]
mod plumbing;
#[path = "domain_economy/port_feed_gates_bay.rs"]
mod port_feed_gates_bay;
#[path = "domain_economy/port_feed_gates_finance.rs"]
mod port_feed_gates_finance;
#[path = "domain_economy/port_feed_gates_grants.rs"]
mod port_feed_gates_grants;
#[path = "domain_economy/port_feed_gates_jobs.rs"]
mod port_feed_gates_jobs;
#[path = "domain_economy/port_feed_gates_law.rs"]
mod port_feed_gates_law;
#[path = "domain_economy/port_feed_gates_operations.rs"]
mod port_feed_gates_operations;
#[path = "domain_economy/port_feed_gates_ship.rs"]
mod port_feed_gates_ship;
#[path = "domain_economy/port_feed_gates_works.rs"]
mod port_feed_gates_works;
#[path = "domain_economy/port_feed_rules.rs"]
mod port_feed_rules;
#[path = "domain_economy/port_security_rs7.rs"]
mod port_security_rs7;
#[path = "domain_economy/port_tick.rs"]
mod port_tick;
#[path = "domain_economy/ports.rs"]
mod ports;
#[path = "domain_economy/price.rs"]
mod price;
#[path = "domain_economy/quarry.rs"]
mod quarry;
#[path = "domain_economy/reset.rs"]
mod reset;
#[path = "domain_economy/sale.rs"]
mod sale;
#[path = "domain_economy/salvage_recover_cl48.rs"]
mod salvage_recover_cl48;
#[path = "domain_economy/security_t1b_port.rs"]
mod security_t1b_port;
#[path = "domain_economy/shops.rs"]
mod shops;
#[path = "domain_economy/sites.rs"]
mod sites;
#[path = "domain_economy/stations.rs"]
mod stations;
#[path = "domain_economy/time_skip.rs"]
mod time_skip;
#[path = "domain_economy/tycho_house_rs6a.rs"]
mod tycho_house_rs6a;
#[path = "domain_economy/unloading.rs"]
mod unloading;
#[path = "domain_economy/vault_close_cl48.rs"]
mod vault_close_cl48;
#[path = "domain_economy/yard_in9.rs"]
mod yard_in9;
