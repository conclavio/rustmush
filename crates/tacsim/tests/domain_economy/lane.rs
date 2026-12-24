//! **Doc 18 cut IC2 acceptance — the lane and the sky seam** (doc 18 §4.4, §4.8;
//! D-18-43, D-18-45, D-18-48; lead rulings R1–R5 of the IC2 brief).
//!
//! `tacsim.lane.ceres_phobos@3` places Ceres, Mars and Pallas at their true
//! heliocentric longitudes and distances on one real date (2351-05-13 on the
//! game calendar, fetched by `content/sky/fetch_horizons.py`) and Kirkwood on
//! the Ceres–Mars chord at 2.06 AU; its two routes' `base_s` are the legs that
//! sky derives at the Dray's 226 km/s (doc 18 cut IC3's re-fitted cruise, lead
//! ruling L0a). This file pins the pack, derives its legs
//! back from the sky (retired with lane v1 at P-A), checks the circular sky's
//! two readings against each other, holds a body at its own epoch, proves the
//! optional sky field moves no fixture, holds one drive class to one law, keeps
//! an operator file off the lane's id, and boots the lane on the production
//! composition and reads it through `@corridor/show`.
//!
//! **The version rule (doc 18 cut IC3, lead ruling L0b).** A published version
//! is never mutated (the store's rule, `boot_reconcile`): IC2's v1 was published
//! to every enabled world that booted it, so IC3 publishes v2 (the routes
//! re-timed for 226 km/s, and the two `port` entries) and IC8 will publish v3
//! (the vendors). A world that latched v1 keeps v1's ledger row and takes v2 by
//! `@atlas/pack plan tacsim.lane.ceres_phobos` / `@atlas/pack apply` — the boot
//! pass applies only never-latched packs. Lane symbols are addressed by
//! (`LANE_PACK`, version), never by bare id. Only v2 is a game source.
//!
//! No test here asserts a passage duration (D-18-50): the legs are the sky's
//! output, never an invariant.

use crate::support;

use std::collections::BTreeMap;
use std::path::{Path, PathBuf};

use mush_content::ContentState;
use mush_core::{CanonicalId, GOD, ObjId, ObjKind};
use mush_testkit::{TestWorld, fold_module_ops};
use tacsim::config::{LoadedPack, PackSource};
use tacsim::definitions::content::{
    DRAY_JSON, LANE_JSON, LANE_PACK, LANE_ROUTE_BACK, LANE_ROUTE_OUT, LANE_VERSION,
    game_seed_sources,
};
use tacsim::definitions::{Catalog, DriveLaw};
use tacsim::pack::{PackEntry, RouteEntry, RulesPack, load_pack};
use tacsim::{
    AU_KM, BodyDef, Ephemeris, EphemerisConfig, Sky, TacsimConfig, TacsimStore, epoch_date,
    fixture, verify_sources, verify_sources_with,
};

use support::ground::{UNSIGNED, sign};

/// **The lane's pin**, v4 (doc 19 cut A.1: the twelve bodies with element tables,
/// the legs re-timed to the three-dimensional chords): a new version beside the
/// v1, v2 and v3 ledger rows, never an earlier version re-signed in place (lead
/// ruling L0b).
///
/// Doc 20 cut SM.2: v9, the six mining sites (re-signed with
/// `TACSIM_WRITE_CONTENT=1 cargo test -p tacsim --test domain_economy lane::ic2_the_lane_pack_is_pinned`).
/// Doc 20 cut SM.3a: v10, the programme's `refits` row and Occator's rig pool (was
/// `cce73a4c…` at v9).
/// Doc 20 cut SM.5: v11, the Ceres ore bids with their daily refresh, the programme's
/// fixed `reference_minor`, Occator's appended raise and the Registry's licence block
/// (was `3f49d176…` at v10).
/// Doc 20 cut SM.10: v12, the claim fees beside the licence's, the Pallas Syndicate and Occator
/// Rim's paper (was `c7239b0a…` at v11).
/// Doc 20 cut SM.12a: v14, the Exchange's and Occator's mills (was `34d47907…` at v13, relay R9b).
/// Doc 20 cut SM.12b: v15, Occator's yard (was `c507f74c…` at v14).
/// Doc 39 cut IN.1: v20, the ladder (Kasei's alloys at 450, the Yards' fittings at 520, the
/// Co-op's fittings bid at 600) and
/// cut IN.4 (the workshops' cost model and Tycho Mutual's recovery row; was `10fcdaa6…` at v19).
/// Doc 39 cut IN.6: v22, the seeded part rows at Occator and Stickney Yards (was `790ab79b…` at
/// v21).
/// Doc 42 cut CR.2: v23, the IC ports' `authority` and `release_fee_cr` (was `af3f150a…` at v22).
/// Doc 39 cut IN.5: v24, Stickney's refinery and works, the Ceres works and Freeport Works with its
/// carbon ask (was `ed543059…` at v23).
/// Doc 39 cut IN.7: v26, Stickney Yards' strategic-ore bid and the seeded part rows retired (was
/// `0d07927c…` at v24, IN.9's v25 between).
/// Doc 39 cut IN.9: v27, Stickney Yards' yard (was `cea6221c…` at v26).
/// Doc 47 unit CO.10: v34, Occator's wrecker design (was `f645d378…` at v33).
/// Doc 48 unit PL.1: v35, Occator's propellant refine and the Ceres refinery (was `9e78ca9a…` at
/// v34).
/// Doc 48 unit PL.2: v36, the farms, the fab and Titan's carbon mill (was `4db678a2…` at v35).
/// Doc 48 unit PL.3: v37, Stickney Yards' munitions processes (was `a38bdfa0…` at v36).
/// Doc 48 unit EX.3: v38, the port orgs' market roles (was `f668f711…` at v37).
/// Doc 48 unit PL.8: v41, the workshops' part bids (was `80a752d6…` at v40; `622abacb…` at v39;
/// `3e569568…` at v38).
/// Doc 48 unit EX.9: v42, the consumers' rows (was `3ba2ea9d…` at v41).
/// Doc 48 unit EX.10: v43, the hauling house and Deimos's consumers (was `7c9b9614…` at v42).
/// Doc 48e lane L4: v44, the consumers' refresh and Titan's ice (was `8a4361c4…` at v43).
/// Doc 50 cut KC.0: v45, the regions block (was `c8e6fd26…` at v44).
/// Doc 50 cut OP.1: v46, the Isidis Concession (was `ecb08a2c…` at v45).
/// Doc 50 cut KC.2: v47, the Kirkwood terms row and the Republic customs office (was `865dd33d…` at v46).
/// Doc 50 cut KC.4: v48, the Republic row's Co-op share (was `4b67bcae…` at v47).
/// Doc 50 cut OP.4: v49, the tank farm's drain and its bid's refresh (was `117842fb…` at v48).
/// Doc 50 cut OP.5: v50, the Isidis import duty under the Republic (was `3a9a5f7f…` at v49).
/// Doc 50 cut OP.7b: v51, the Republic Customs store at Stickney, its capital and its acceptor role (was `c9bcd33c…` at v50).
/// Doc 50b item 9: v52, Meridiani Security Group at Isidis (was `137c9144…` at v51).
/// Doc 50 cut OP.8's retune: v53, the tank farm's drain at a tonne an IC day (was `4cc4a823…` at
/// v52).
/// Doc 50 cut OP.8's second Ceres hull: v54, VCC-03 in Ceres' hauling house (was `24b611e5…` at
/// v53).
/// Wave 168: v55, direct Ceres↔Stickney routes `ceres_stickney_direct` & `stickney_ceres_direct`
/// (was `beb80901…` at v54).
/// Doc 53 unit CL.13b: v56, Stickney Yards' decoy canisters (was `3c3acf6c…` at v55).
const LANE_DIGEST: &str = "ef69c03e58c4f699918fcb3832c40d19e0912546340736c556590548fa0449b1";

/// The date the lane's bodies stand at (the script's chord minimum, R4).
const LANE_DATE: &str = "2351-05-13";

/// The three fixture pins of E7 cut 1 and E7r2 (`e7r1.rs`, `e7r2.rs`).
const CORE_DIGEST: &str = "db2702631983de33bf61e3018b7cede2add8c5aa127ae49ca26e0256bd1a6049";
const CORRIDOR_DIGEST: &str = "6ad21275d8ba59a6b742cf354e2efafe840cacaa34f8e6c84ac057b9997f8d69";
const CORRIDOR_V2_DIGEST: &str = "f89b7310b1d30e7b38a5a6cf9fe3e22330065c797dcf750e9cb8dc8554177041";

/// Doc 19 cut A.8: the six direct moon routes, `(id, from, to)`.
const MOON_ROUTES: [(&str, &str, &str); 6] = [
    ("ceres_aitken", "ceres_freeport", "aitken_highport"),
    ("aitken_voltaire", "aitken_highport", "voltaire_anchorage"),
    ("aitken_ligeia", "aitken_highport", "ligeia_terminal"),
    ("ligeia_aitken", "ligeia_terminal", "aitken_highport"),
    ("ligeia_voltaire", "ligeia_terminal", "voltaire_anchorage"),
    ("voltaire_stickney", "voltaire_anchorage", "stickney_yards"),
];
/// Doc 20 cut SM.2: the twelve site routes — the five Ceres hops (authored `base_s`, a
/// same-body leg the sky does not time, §3.3) and the Rheasilvia passage, each both ways; doc 32
/// cut S.1: and Urvara Reach's hop, both ways.
const SITE_ROUTES: [&str; 14] = [
    "ceres_commons",
    "commons_ceres",
    "ceres_kerwan",
    "kerwan_ceres",
    "ceres_ahuna",
    "ahuna_ceres",
    "ceres_juling",
    "juling_ceres",
    "ceres_occator",
    "occator_ceres",
    "ceres_rheasilvia",
    "rheasilvia_ceres",
    "ceres_urvara",
    "urvara_ceres",
];
/// Every route of lane v8: the shipped pair and the six.
const ALL_ROUTES: [&str; 10] = [
    LANE_ROUTE_OUT,
    LANE_ROUTE_BACK,
    "ceres_aitken",
    "aitken_voltaire",
    "aitken_ligeia",
    "ligeia_aitken",
    "ligeia_voltaire",
    "voltaire_stickney",
    // Doc 50 cut OP.1: the Isidis Concession's hop, both ways.
    "stickney_isidis",
    "isidis_stickney",
];

fn content_dir() -> PathBuf {
    Path::new(env!("CARGO_MANIFEST_DIR")).join("content")
}

fn writing() -> bool {
    std::env::var("TACSIM_WRITE_CONTENT").is_ok_and(|v| v == "1")
}

fn cid(word: &str) -> CanonicalId {
    CanonicalId::new(word).expect("a canonical id")
}

fn lane() -> RulesPack {
    load_pack(LANE_JSON).expect("the lane verifies")
}

fn route_of<'a>(pack: &'a RulesPack, id: &str) -> &'a RouteEntry {
    match pack.entry(&cid(id)) {
        Some(PackEntry::Route(route)) => route,
        other => panic!("{id} is a route: {other:?}"),
    }
}

/// The body a symbolic place stands on, or `None`.
fn body_of(pack: &RulesPack, place: &CanonicalId) -> Option<CanonicalId> {
    match pack.entry(place) {
        Some(PackEntry::Location(def)) => def.body.clone(),
        _ => None,
    }
}

/// The lane's bodies, in id order, with their authored numbers.
fn bodies(pack: &RulesPack) -> Vec<(CanonicalId, BodyDef)> {
    pack.entries()
        .iter()
        .filter_map(|(id, entry)| match entry {
            PackEntry::Body(def) => Some((id.clone(), def.clone())),
            _ => None,
        })
        .collect()
}

/// Kilometres as AU to three decimals, as `@corridor/show` prints them.
fn au_text(km: u64) -> String {
    let milli = (u128::from(km) * 1_000 + u128::from(AU_KM) / 2) / u128::from(AU_KM);
    format!("{}.{:03}", milli / 1_000, milli % 1_000)
}

/// **The legs a route's sky derives**: the route walked as body pairs (the
/// origin's body, then each leg's destination's), the distance between each pair
/// at the origin body's epoch through [`Sky::distance_km`], and
/// `ceil(km / kms)`. Refuses, naming the place, when a place has no body.
/// Retired with lane v1 at P-A, when the passage planner replaces it.
fn derived_legs(pack: &RulesPack, route: &RouteEntry, kms: u32) -> Result<Vec<u64>, String> {
    let sky = Sky::from_pack(pack, &EphemerisConfig::default());
    let body =
        |place: &CanonicalId| body_of(pack, place).ok_or_else(|| format!("{place} has no body"));
    let mut from = body(&route.from)?;
    let mut out = Vec::with_capacity(route.legs.len());
    for leg in &route.legs {
        let to = body(&leg.to)?;
        let t = sky
            .epoch_of(&from)
            .ok_or_else(|| format!("{from} is not in the sky"))?;
        let km = sky
            .distance_km(&from, t, &to, t)
            .ok_or_else(|| format!("{from} to {to} has no distance"))?;
        out.push(km.div_ceil(u64::from(kms)));
        from = to;
    }
    Ok(out)
}

/// **The documentary cruise a lane leg's `base_s` is timed at**, km/s (doc 19 cut
/// A.2): the slice's coast Dray cruised at 226 km/s (lane v3/v4's legs); since the
/// Dray flies the flip law, `base_s` is a pin of the chord at that cruise and
/// nothing reads it for a cross-body leg — the planner derives every leg from the
/// sky and the law. The fielded drive table is checked to fly the class under a
/// law (whichever it is).
fn coast_kms(class: &CanonicalId) -> u32 {
    let catalog = Catalog::build_fielded(&[], tacsim::NS).expect("the fielded content binds");
    match catalog.drive_for_class(class) {
        Some(DriveLaw::Coast { kms, .. }) => *kms,
        Some(DriveLaw::Flip { .. }) => 226,
        None => panic!("no drive flies {class}"),
    }
}

// ---------------------------------------------------------------------------
// The pin
// ---------------------------------------------------------------------------

/// **The lane is pinned** (doc 18 cut IC2; R4; cut IC3, L0a/L0b; doc 19 cut A.1):
/// a campaign seed at version 8 requiring nothing, exactly the thirty-six entries —
/// the `sol` region, sixteen bodies on element tables (the four moons about their
/// parents), six places, eight routes timed to the Kepler sky's three-dimensional
/// chords at the epoch for 226 km/s (doc 19 cut A.8: the six direct moon routes) and
/// the five ports; every body carries the same `epoch_ic`, which is 2351-05-13 on
/// the game calendar.
/// **Doc 39 cut IN.5: `strip_industry` rebuilds the published v23** — the shipped v24 stripped
/// of the refinery, the works and Freeport Works, re-signed at 23, is CR.2's lane digest for
/// digest, and the strip is idempotent; `strip_release_authority` over it, re-signed at 22, is
/// IN.6's.
#[test]
fn in5_strip_industry_rebuilds_the_published_v23() {
    let mut doc: serde_json::Value = serde_json::from_str(LANE_JSON).expect("the lane is JSON");
    doc["manifest"]["version"] = 23.into();
    doc["manifest"]["digest"] = UNSIGNED.into();
    support::lane_chain::strip_industry(&mut doc);
    let once = doc.clone();
    support::lane_chain::strip_industry(&mut doc);
    assert_eq!(doc, once, "the strip is idempotent");
    let signed = sign(&serde_json::to_string_pretty(&doc).expect("serializes"));
    let pack = load_pack(&signed).expect("v23 verifies");
    assert_eq!(
        pack.manifest().digest().to_hex(),
        "ed54305983ce323431574b703decc15f72741acbd030567de9927e732aa24c19"
    );
    doc["manifest"]["version"] = 22.into();
    support::lane_chain::strip_release_authority(&mut doc);
    let signed = sign(&serde_json::to_string_pretty(&doc).expect("serializes"));
    let pack = load_pack(&signed).expect("v22 verifies");
    assert_eq!(
        pack.manifest().digest().to_hex(),
        "af3f150ab9d9bf17107155944f94f6dba9297e8ceadb181a6c28f90f70a849d6"
    );
}

/// **Doc 39 cut IN.7's strip** (`lane_chain::strip_part_recipes`): the shipped lane without
/// Stickney Yards' strategic-ore bid and with IN.6's seeded part stock put back, re-signed at 24,
/// is IN.5's lane digest for v24, and the strip is idempotent.
#[test]
fn in7_strip_part_recipes_rebuilds_the_published_v24() {
    let mut doc: serde_json::Value = serde_json::from_str(LANE_JSON).expect("the lane is JSON");
    doc["manifest"]["version"] = 24.into();
    doc["manifest"]["digest"] = UNSIGNED.into();
    support::lane_chain::strip_part_recipes(&mut doc);
    let once = doc.clone();
    support::lane_chain::strip_part_recipes(&mut doc);
    assert_eq!(doc, once, "the strip is idempotent");
    let signed = sign(&serde_json::to_string_pretty(&doc).expect("serializes"));
    let pack = load_pack(&signed).expect("v24 verifies");
    assert_eq!(
        pack.manifest().digest().to_hex(),
        "0d07927c914abdf61b7cc32304e4aa1b396c767e2128ef8136f0da8bc4370caa"
    );
}

/// **Doc 39 cut IN.9: `strip_yard` rebuilds the published v26** — the shipped v27 stripped of
/// Stickney Yards' yard, re-signed at 26, is IN.7's lane digest, and the strip is idempotent.
#[test]
fn in9_strip_yard_rebuilds_the_published_v26() {
    let mut doc: serde_json::Value = serde_json::from_str(LANE_JSON).expect("the lane is JSON");
    doc["manifest"]["version"] = 26.into();
    doc["manifest"]["digest"] = UNSIGNED.into();
    support::lane_chain::strip_yard(&mut doc);
    let once = doc.clone();
    support::lane_chain::strip_yard(&mut doc);
    assert_eq!(doc, once, "the strip is idempotent");
    let signed = sign(&serde_json::to_string_pretty(&doc).expect("serializes"));
    let pack = load_pack(&signed).expect("v26 verifies");
    assert_eq!(
        pack.manifest().digest().to_hex(),
        "cea6221c2e4e82718289182d8784c2a1ed6b3bb3e61d9ce0f587c01c85cc80d7"
    );
}

/// **Doc 41 cut RS.6a: `strip_tycho_house` rebuilds the published v27** — the shipped v28 without
/// Tycho's house and its raise, re-signed at 27, is IN.9's lane digest, and the
/// strip is idempotent.
#[test]
fn rs6a_strip_tycho_house_rebuilds_the_published_v27() {
    let mut doc: serde_json::Value = serde_json::from_str(LANE_JSON).expect("the lane is JSON");
    doc["manifest"]["version"] = 27.into();
    doc["manifest"]["digest"] = UNSIGNED.into();
    support::lane_chain::strip_tycho_house(&mut doc);
    let once = doc.clone();
    support::lane_chain::strip_tycho_house(&mut doc);
    assert_eq!(doc, once, "the strip is idempotent");
    let signed = sign(&serde_json::to_string_pretty(&doc).expect("serializes"));
    let pack = load_pack(&signed).expect("v27 verifies");
    assert_eq!(
        pack.manifest().digest().to_hex(),
        "ef0b16923cc7df7475d4961a774e4396e9dcdc2100601b024cb36fe35bd30d9c"
    );
}

/// **Doc 39 cut IN.10: `strip_trust_raise` rebuilds the published v28** — the shipped v29 less
/// the Trust's raise, re-signed at 28, is RS.6a's lane digest, and the strip is idempotent.
#[test]
fn in10_strip_trust_raise_rebuilds_the_published_v28() {
    let mut doc: serde_json::Value = serde_json::from_str(LANE_JSON).expect("the lane is JSON");
    doc["manifest"]["version"] = 28.into();
    doc["manifest"]["digest"] = UNSIGNED.into();
    support::lane_chain::strip_trust_raise(&mut doc);
    let once = doc.clone();
    support::lane_chain::strip_trust_raise(&mut doc);
    assert_eq!(doc, once, "the strip is idempotent");
    let signed = sign(&serde_json::to_string_pretty(&doc).expect("serializes"));
    let pack = load_pack(&signed).expect("v28 verifies");
    assert_eq!(
        pack.manifest().digest().to_hex(),
        "0b68e8119f909344d16fbe38dd3af3696a9efc5c4dd0aca39c60ea9b87e4bea4"
    );
}

/// **The player-response floor: `strip_licence_grace` rebuilds the published v29** — the shipped
/// v31 with the licence's grace put back to 3, re-signed at 29, is IN.10's lane digest, and the
/// strip is idempotent.
#[test]
fn floor_strip_licence_grace_rebuilds_the_published_v29() {
    let mut doc: serde_json::Value = serde_json::from_str(LANE_JSON).expect("the lane is JSON");
    assert_eq!(
        doc["entries"]["ceres_port"]["def"]["licence"]["grace_ic_days"], 28,
        "owner rule, 2026-11-04: the license's grace is 28 IC days"
    );
    doc["manifest"]["version"] = 29.into();
    doc["manifest"]["digest"] = UNSIGNED.into();
    support::lane_chain::strip_licence_grace(&mut doc);
    let once = doc.clone();
    support::lane_chain::strip_licence_grace(&mut doc);
    assert_eq!(doc, once, "the strip is idempotent");
    let signed = sign(&serde_json::to_string_pretty(&doc).expect("serializes"));
    let pack = load_pack(&signed).expect("v29 verifies");
    assert_eq!(
        pack.manifest().digest().to_hex(),
        "7c1b822fa8379a4b26bcb552cc25718dc656896ffb623694e7e09418b3aba9ba"
    );
}

/// **Doc 48e lane L4 (lane v44)**: every consumer's bid refreshes at most at its intake (exchange
/// G19: a filled consumer bid reopens), and the Titan Concession buys ice and mills it into the
/// volatiles its provisions farm draws (production G21).
#[test]
fn e48_consumers_refresh_and_titan_makes_its_volatiles() {
    let doc: serde_json::Value = serde_json::from_str(LANE_JSON).expect("the lane is JSON");
    let mut consumers = 0;
    for (entry, body) in doc["entries"].as_object().expect("entries") {
        for vendor in body["def"]["vendors"].as_array().into_iter().flatten() {
            if vendor.get("consume").is_none() {
                continue;
            }
            consumers += 1;
            for bid in vendor["bids"].as_array().into_iter().flatten() {
                let refresh = &bid["refresh"];
                assert!(
                    refresh["per_ic_day"].as_u64().is_some_and(|n| n > 0)
                        && refresh["cap"] == bid["intake"],
                    "{entry} {}: {bid}",
                    vendor["org"]
                );
            }
        }
    }
    assert_eq!(
        consumers, 5,
        "the Board, the Reserve, Syrtis Bonded, the Selk Townships and (doc 50 cut OP.4) the          Isidis tank farm"
    );
    let titan = doc["entries"]["titan_port"]["def"]["vendors"]
        .as_array()
        .and_then(|vendors| vendors.iter().find(|v| v["org"] == "titan_concession"))
        .expect("the Titan Concession");
    assert!(
        titan["bids"]
            .as_array()
            .into_iter()
            .flatten()
            .any(|bid| bid["good"] == "ice_ore" && bid.get("refresh").is_some()),
        "{titan}"
    );
    assert!(
        titan["mill"]
            .as_array()
            .into_iter()
            .flatten()
            .any(|mill| mill["ore"] == "ice_ore" && mill["into"] == "volatiles"),
        "{titan}"
    );
}

/// **Doc 50 cut OP.1: `strip_isidis` rebuilds the published v45** — the shipped v46 less the
/// Isidis Concession's place, routes, port, Stickney's `isidis` key and its regions row,
/// re-signed at 45, is doc 50 cut KC.0's digest.
#[test]
fn op1_strip_isidis_rebuilds_the_published_v45() {
    let mut doc: serde_json::Value = serde_json::from_str(LANE_JSON).expect("the lane is JSON");
    doc["manifest"]["version"] = 45.into();
    doc["manifest"]["digest"] = UNSIGNED.into();
    support::lane_chain::strip_isidis(&mut doc);
    let once = doc.clone();
    support::lane_chain::strip_isidis(&mut doc);
    assert_eq!(doc, once, "the strip is idempotent");
    let signed = sign(&serde_json::to_string_pretty(&doc).expect("serializes"));
    let pack = load_pack(&signed).expect("v45 verifies");
    assert_eq!(
        pack.manifest().digest().to_hex(),
        "ecb08a2c9c609d82649291ad597b4cde33793545f542b6e659ee6d984efb04e2"
    );
}

/// **Doc 53 unit CL.13b: `strip_decoy_canisters` rebuilds the published v55**: the shipped v56
/// less Stickney Yards' decoy canisters, re-signed at 55, is Wave 168's digest.
#[test]
fn cl13b_strip_decoy_canisters_rebuilds_the_published_v55() {
    let mut doc: serde_json::Value = serde_json::from_str(LANE_JSON).expect("the lane is JSON");
    doc["manifest"]["version"] = 55.into();
    doc["manifest"]["digest"] = UNSIGNED.into();
    support::lane_chain::strip_decoy_canisters(&mut doc);
    let once = doc.clone();
    support::lane_chain::strip_decoy_canisters(&mut doc);
    assert_eq!(doc, once, "the strip is idempotent");
    let signed = sign(&serde_json::to_string_pretty(&doc).expect("serializes"));
    let pack = load_pack(&signed).expect("v55 verifies");
    assert_eq!(
        pack.manifest().digest().to_hex(),
        "3c3acf6c94f01536d8c1b630c1027f9bb25988425230e2d99262f4a7af23ba55"
    );
}

/// **Wave 168's direct Ceres↔Stickney routes: `strip_direct_ceres_stickney` rebuilds the published
/// v54**: the shipped v55 less `ceres_stickney_direct` and `stickney_ceres_direct`, re-signed at
/// 54, is OP.8's second-hull digest.
#[test]
fn wave168_strip_direct_ceres_stickney_rebuilds_the_published_v54() {
    let mut doc: serde_json::Value = serde_json::from_str(LANE_JSON).expect("the lane is JSON");
    doc["manifest"]["version"] = 54.into();
    doc["manifest"]["digest"] = UNSIGNED.into();
    support::lane_chain::strip_direct_ceres_stickney(&mut doc);
    let once = doc.clone();
    support::lane_chain::strip_direct_ceres_stickney(&mut doc);
    assert_eq!(doc, once, "the strip is idempotent");
    let signed = sign(&serde_json::to_string_pretty(&doc).expect("serializes"));
    let pack = load_pack(&signed).expect("v54 verifies");
    assert_eq!(
        pack.manifest().digest().to_hex(),
        "beb80901461134b9a995631908ea54948073ecc33d46edc32fa52b0f68fdff09"
    );
}

/// **Doc 50 cut OP.8's second Ceres hull: `strip_second_hull` rebuilds the published v53**: the
/// shipped v54 less VCC-03's row in Ceres' hauling house, re-signed at 53, is the retune's digest.
#[test]
fn op8_strip_second_hull_rebuilds_the_published_v53() {
    let mut doc: serde_json::Value = serde_json::from_str(LANE_JSON).expect("the lane is JSON");
    doc["manifest"]["version"] = 53.into();
    doc["manifest"]["digest"] = UNSIGNED.into();
    support::lane_chain::strip_second_hull(&mut doc);
    let once = doc.clone();
    support::lane_chain::strip_second_hull(&mut doc);
    assert_eq!(doc, once, "the strip is idempotent");
    let signed = sign(&serde_json::to_string_pretty(&doc).expect("serializes"));
    let pack = load_pack(&signed).expect("v53 verifies");
    assert_eq!(
        pack.manifest().digest().to_hex(),
        "24b611e5bfe38d68ee1a95eb5da608efd2cf26f2852171f53956e33c083f02f3"
    );
}

/// **Doc 50 cut OP.8's retune: `strip_farm_drain` rebuilds the published v52**: the shipped v53
/// with the tank farm's drain back at 20 t an IC day, re-signed at 52, is doc 50b item 9's digest.
#[test]
fn op8_strip_farm_drain_rebuilds_the_published_v52() {
    let mut doc: serde_json::Value = serde_json::from_str(LANE_JSON).expect("the lane is JSON");
    doc["manifest"]["version"] = 52.into();
    doc["manifest"]["digest"] = UNSIGNED.into();
    support::lane_chain::strip_farm_drain(&mut doc);
    let once = doc.clone();
    support::lane_chain::strip_farm_drain(&mut doc);
    assert_eq!(doc, once, "the strip is idempotent");
    let signed = sign(&serde_json::to_string_pretty(&doc).expect("serializes"));
    let pack = load_pack(&signed).expect("v52 verifies");
    assert_eq!(
        pack.manifest().digest().to_hex(),
        "4cc4a8235b8996663cc78d8d1e2d8e98fb6b6632857bb263e484b22efa6fdeff"
    );
}

/// **Doc 50b item 9: `strip_meridiani` rebuilds the published v51**: the shipped v52 less
/// Meridiani Security Group's row at Isidis, re-signed at 51, is OP.7b's digest.
#[test]
fn b50_strip_meridiani_rebuilds_the_published_v51() {
    let mut doc: serde_json::Value = serde_json::from_str(LANE_JSON).expect("the lane is JSON");
    doc["manifest"]["version"] = 51.into();
    doc["manifest"]["digest"] = UNSIGNED.into();
    support::lane_chain::strip_meridiani(&mut doc);
    let once = doc.clone();
    support::lane_chain::strip_meridiani(&mut doc);
    assert_eq!(doc, once, "the strip is idempotent");
    let signed = sign(&serde_json::to_string_pretty(&doc).expect("serializes"));
    let pack = load_pack(&signed).expect("v51 verifies");
    assert_eq!(
        pack.manifest().digest().to_hex(),
        "137c914476449eeb21b4ec7bdf902a806073c70f45e5b7ac6507ad46689ff9d6"
    );
}

/// **Doc 50 cut OP.7b: `strip_customs_store` rebuilds the published v50**: the shipped v51 less
/// the Republic Customs Office's vendor row at Stickney, its capital back at 10,000, re-signed at
/// 50, is OP.5's digest.
#[test]
fn op7b_strip_customs_store_rebuilds_the_published_v50() {
    let mut doc: serde_json::Value = serde_json::from_str(LANE_JSON).expect("the lane is JSON");
    doc["manifest"]["version"] = 50.into();
    doc["manifest"]["digest"] = UNSIGNED.into();
    support::lane_chain::strip_customs_store(&mut doc);
    let once = doc.clone();
    support::lane_chain::strip_customs_store(&mut doc);
    assert_eq!(doc, once, "the strip is idempotent");
    let signed = sign(&serde_json::to_string_pretty(&doc).expect("serializes"));
    let pack = load_pack(&signed).expect("v50 verifies");
    assert_eq!(
        pack.manifest().digest().to_hex(),
        "c9bcd33c242141950bd558ca5554a4dade10660e1219ecf7725171fffe8823d6"
    );
}

/// **Doc 50 cut OP.5: `strip_import_duty` rebuilds the published v49**: the shipped v50 less the
/// Isidis row's terms, re-signed at 49, is OP.4's digest.
#[test]
fn op5_strip_import_duty_rebuilds_the_published_v49() {
    let mut doc: serde_json::Value = serde_json::from_str(LANE_JSON).expect("the lane is JSON");
    doc["manifest"]["version"] = 49.into();
    doc["manifest"]["digest"] = UNSIGNED.into();
    support::lane_chain::strip_import_duty(&mut doc);
    let once = doc.clone();
    support::lane_chain::strip_import_duty(&mut doc);
    assert_eq!(doc, once, "the strip is idempotent");
    let signed = sign(&serde_json::to_string_pretty(&doc).expect("serializes"));
    let pack = load_pack(&signed).expect("v49 verifies");
    assert_eq!(
        pack.manifest().digest().to_hex(),
        "3a9a5f7fe312de69d9e448a36d4cd3f9d8bbc5b7d0c47d8cfa52a24b8819c32f"
    );
}

/// **Doc 50 cut OP.4: `strip_tank_farm` rebuilds the published v48**: the shipped v49 less the
/// tank farm's `consume` row and its bid's `refresh`, re-signed at 48, is KC.4's digest.
#[test]
fn op4_strip_tank_farm_rebuilds_the_published_v48() {
    let mut doc: serde_json::Value = serde_json::from_str(LANE_JSON).expect("the lane is JSON");
    doc["manifest"]["version"] = 48.into();
    doc["manifest"]["digest"] = UNSIGNED.into();
    support::lane_chain::strip_tank_farm(&mut doc);
    let once = doc.clone();
    support::lane_chain::strip_tank_farm(&mut doc);
    assert_eq!(doc, once, "the strip is idempotent");
    let signed = sign(&serde_json::to_string_pretty(&doc).expect("serializes"));
    let pack = load_pack(&signed).expect("v48 verifies");
    assert_eq!(
        pack.manifest().digest().to_hex(),
        "117842fb4e4d12016639fe88180d59b39e646759eff185b04862f1e46b9fcde6"
    );
}

/// **Doc 50 cut KC.4: `strip_coop_share` rebuilds the published v47**: the shipped v48 less the
/// terms rows' `coop_share_permille`, re-signed at 47, is KC.2's digest.
#[test]
fn kc4_strip_coop_share_rebuilds_the_published_v47() {
    let mut doc: serde_json::Value = serde_json::from_str(LANE_JSON).expect("the lane is JSON");
    doc["manifest"]["version"] = 47.into();
    doc["manifest"]["digest"] = UNSIGNED.into();
    support::lane_chain::strip_coop_share(&mut doc);
    let once = doc.clone();
    support::lane_chain::strip_coop_share(&mut doc);
    assert_eq!(doc, once, "the strip is idempotent");
    let signed = sign(&serde_json::to_string_pretty(&doc).expect("serializes"));
    let pack = load_pack(&signed).expect("v47 verifies");
    assert_eq!(
        pack.manifest().digest().to_hex(),
        "4b67bcaef90858c36bc95ac28f0bc30facf90509d3c57c5063a2dee9d65f4334"
    );
}

/// **Doc 50 cut KC.2: `strip_terms` rebuilds the published v46**: the shipped v47 less the
/// Kirkwood row's terms and the Republic's customs office, re-signed at 46, is OP.1's digest.
#[test]
fn kc2_strip_terms_rebuilds_the_published_v46() {
    let mut doc: serde_json::Value = serde_json::from_str(LANE_JSON).expect("the lane is JSON");
    doc["manifest"]["version"] = 46.into();
    doc["manifest"]["digest"] = UNSIGNED.into();
    support::lane_chain::strip_terms(&mut doc);
    let once = doc.clone();
    support::lane_chain::strip_terms(&mut doc);
    assert_eq!(doc, once, "the strip is idempotent");
    let signed = sign(&serde_json::to_string_pretty(&doc).expect("serializes"));
    let pack = load_pack(&signed).expect("v46 verifies");
    assert_eq!(
        pack.manifest().digest().to_hex(),
        "865dd33de775289963bbb476faf4ffb18a45cdf6a5e25ddb92e987774ac2f233"
    );
}

/// **Doc 50 cut KC.0: `strip_regions` rebuilds the published v44** — the shipped v45 less its
/// `regions` block, re-signed at 44, is doc 48e lane L4's digest.
#[test]
fn kc0_strip_regions_rebuilds_the_published_v44() {
    let mut doc: serde_json::Value = serde_json::from_str(LANE_JSON).expect("the lane is JSON");
    doc["manifest"]["version"] = 44.into();
    doc["manifest"]["digest"] = UNSIGNED.into();
    support::lane_chain::strip_regions(&mut doc);
    let once = doc.clone();
    support::lane_chain::strip_regions(&mut doc);
    assert_eq!(doc, once, "the strip is idempotent");
    let signed = sign(&serde_json::to_string_pretty(&doc).expect("serializes"));
    let pack = load_pack(&signed).expect("v44 verifies");
    assert_eq!(
        pack.manifest().digest().to_hex(),
        "c8e6fd26b4759a8c02fff8cf8fbb62691dcc73d408ca9d518d4f35b8865ca3fd"
    );
}

/// **Doc 48e lane L4: `strip_refresh_and_ice` rebuilds the published v43** — the shipped v44
/// less the consumers' `refresh` rows (exchange G19) and Titan's ice bid and ice mill
/// (production G21), re-signed at 43, is EX.10's lane digest.
#[test]
fn e48_strip_refresh_and_ice_rebuilds_the_published_v43() {
    let mut doc: serde_json::Value = serde_json::from_str(LANE_JSON).expect("the lane is JSON");
    doc["manifest"]["version"] = 43.into();
    doc["manifest"]["digest"] = UNSIGNED.into();
    support::lane_chain::strip_refresh_and_ice(&mut doc);
    let once = doc.clone();
    support::lane_chain::strip_refresh_and_ice(&mut doc);
    assert_eq!(doc, once, "the strip is idempotent");
    let signed = sign(&serde_json::to_string_pretty(&doc).expect("serializes"));
    let pack = load_pack(&signed).expect("v43 verifies");
    assert_eq!(
        pack.manifest().digest().to_hex(),
        "8a4361c420f12d99bfe8368043ba2e0ec5d03337ea3d87cc87d7a38cf14b77b9"
    );
}

/// **Doc 48 unit EX.10: `strip_hauling` rebuilds the published v42** — the shipped v43 less
/// the Vesta Carrying Company (its org and its `hauler` block) and the Deimos reserve's `consume`
/// rows, re-signed at 42, is EX.9's lane digest.
#[test]
fn ex10_strip_hauling_rebuilds_the_published_v42() {
    let mut doc: serde_json::Value = serde_json::from_str(LANE_JSON).expect("the lane is JSON");
    doc["manifest"]["version"] = 42.into();
    doc["manifest"]["digest"] = UNSIGNED.into();
    support::lane_chain::strip_hauling(&mut doc);
    let once = doc.clone();
    support::lane_chain::strip_hauling(&mut doc);
    assert_eq!(doc, once, "the strip is idempotent");
    let signed = sign(&serde_json::to_string_pretty(&doc).expect("serializes"));
    let pack = load_pack(&signed).expect("v42 verifies");
    assert_eq!(
        pack.manifest().digest().to_hex(),
        "7c9b96141cb0557f36182630c5be161ca9a132778441e36ab9278ee33b2a91aa"
    );
}

/// **Doc 48 unit EX.9: `strip_consumption` rebuilds the published v41** — the shipped v42 less
/// the consumers' `consume` rows, re-signed at 41, is PL.8's lane digest.
#[test]
fn ex9_strip_consumption_rebuilds_the_published_v41() {
    let mut doc: serde_json::Value = serde_json::from_str(LANE_JSON).expect("the lane is JSON");
    doc["manifest"]["version"] = 41.into();
    doc["manifest"]["digest"] = UNSIGNED.into();
    support::lane_chain::strip_consumption(&mut doc);
    let once = doc.clone();
    support::lane_chain::strip_consumption(&mut doc);
    assert_eq!(doc, once, "the strip is idempotent");
    let signed = sign(&serde_json::to_string_pretty(&doc).expect("serializes"));
    let pack = load_pack(&signed).expect("v41 verifies");
    assert_eq!(
        pack.manifest().digest().to_hex(),
        "3ba2ea9d1fb4c83daf19a0ef1d9044a9bc95edcf7cdee9cf0d726b8b1c20036a"
    );
}

/// **Doc 48 unit PL.8: `strip_parts_market` rebuilds the published v40** — the shipped v41 less
/// the workshops' part bids (Stickney Yards' light plant back at 4,000), re-signed at 40, is
/// PL.6's lane digest.
#[test]
fn pl8_strip_parts_market_rebuilds_the_published_v40() {
    let mut doc: serde_json::Value = serde_json::from_str(LANE_JSON).expect("the lane is JSON");
    doc["manifest"]["version"] = 40.into();
    doc["manifest"]["digest"] = UNSIGNED.into();
    support::lane_chain::strip_parts_market(&mut doc);
    let once = doc.clone();
    support::lane_chain::strip_parts_market(&mut doc);
    assert_eq!(doc, once, "the strip is idempotent");
    let signed = sign(&serde_json::to_string_pretty(&doc).expect("serializes"));
    let pack = load_pack(&signed).expect("v40 verifies");
    assert_eq!(
        pack.manifest().digest().to_hex(),
        "80a752d67beb2de7c7d15e14d2a5f69c7c95fbd64eedf2db9bec3d03ab7bc178"
    );
}

/// **Doc 48 unit PL.6: `strip_ceres_yard` rebuilds the published v39** — the shipped lane less
/// the part bids (v41), Ceres's yard and Stickney's heavy-yard capability, re-signed at 39, is
/// PL.5's lane digest.
#[test]
fn pl6_strip_ceres_yard_rebuilds_the_published_v39() {
    let mut doc: serde_json::Value = serde_json::from_str(LANE_JSON).expect("the lane is JSON");
    doc["manifest"]["version"] = 39.into();
    doc["manifest"]["digest"] = UNSIGNED.into();
    support::lane_chain::strip_ceres_yard(&mut doc);
    let once = doc.clone();
    support::lane_chain::strip_ceres_yard(&mut doc);
    assert_eq!(doc, once, "the strip is idempotent");
    let signed = sign(&serde_json::to_string_pretty(&doc).expect("serializes"));
    let pack = load_pack(&signed).expect("v39 verifies");
    assert_eq!(
        pack.manifest().digest().to_hex(),
        "622abacb89a45844f1c5b0ceef26dbc58edd361e38e817544fac8682fb3dd145"
    );
}

/// **Doc 48 unit PL.5: `strip_escrow_asks` rebuilds the published v38** — the shipped lane less
/// Ceres's yard (v40) and Kasei's strategic-ore and Stickney Yards' instrument-board stock rows
/// and asks, re-signed at 38, is EX.3's lane digest.
#[test]
fn pl5_strip_escrow_asks_rebuilds_the_published_v38() {
    let mut doc: serde_json::Value = serde_json::from_str(LANE_JSON).expect("the lane is JSON");
    doc["manifest"]["version"] = 38.into();
    doc["manifest"]["digest"] = UNSIGNED.into();
    support::lane_chain::strip_escrow_asks(&mut doc);
    let once = doc.clone();
    support::lane_chain::strip_escrow_asks(&mut doc);
    assert_eq!(doc, once, "the strip is idempotent");
    let signed = sign(&serde_json::to_string_pretty(&doc).expect("serializes"));
    let pack = load_pack(&signed).expect("v38 verifies");
    assert_eq!(
        pack.manifest().digest().to_hex(),
        "3e569568d289eb5ccf2523d418a7d545d5b7ff5ac5aec2978f56e83e8a308ff8"
    );
}

/// **Doc 48 unit EX.3: `strip_roles` rebuilds the published v37** — the shipped lane less
/// Stickney's escrow asks (v39) and the port orgs' market roles, re-signed at 37, is PL.3's lane
/// digest.
#[test]
fn ex3_strip_roles_rebuilds_the_published_v37() {
    let mut doc: serde_json::Value = serde_json::from_str(LANE_JSON).expect("the lane is JSON");
    doc["manifest"]["version"] = 37.into();
    doc["manifest"]["digest"] = UNSIGNED.into();
    support::lane_chain::strip_roles(&mut doc);
    let once = doc.clone();
    support::lane_chain::strip_roles(&mut doc);
    assert_eq!(doc, once, "the strip is idempotent");
    let signed = sign(&serde_json::to_string_pretty(&doc).expect("serializes"));
    let pack = load_pack(&signed).expect("v37 verifies");
    assert_eq!(
        pack.manifest().digest().to_hex(),
        "f668f7110fc7b406dfa529033a39999bbfdde3c354de58980695bc7f76dc02a3"
    );
}

/// **Doc 48 unit PL.3: `strip_munitions` rebuilds the published v36** — the shipped lane less the
/// orgs' roles (v38) and Stickney Yards' munitions processes, its two new bids and its space
/// munitions rows, re-signed at 36, is PL.2's lane digest.
#[test]
fn pl3_strip_munitions_rebuilds_the_published_v36() {
    let mut doc: serde_json::Value = serde_json::from_str(LANE_JSON).expect("the lane is JSON");
    doc["manifest"]["version"] = 36.into();
    doc["manifest"]["digest"] = UNSIGNED.into();
    support::lane_chain::strip_munitions(&mut doc);
    let once = doc.clone();
    support::lane_chain::strip_munitions(&mut doc);
    assert_eq!(doc, once, "the strip is idempotent");
    let signed = sign(&serde_json::to_string_pretty(&doc).expect("serializes"));
    let pack = load_pack(&signed).expect("v36 verifies");
    assert_eq!(
        pack.manifest().digest().to_hex(),
        "a38bdfa0eadb11746c2089c5aac9186128433d4029c8a1a14c0d55cea74a6f92"
    );
}

/// **Doc 48 unit PL.2: `strip_producers` rebuilds the published v35** — the shipped lane less the
/// munitions (v37), the farms, the fab and Titan's carbon mill (their rows, bids and provisions
/// asks), re-signed at 35, is PL.1's lane digest.
#[test]
fn pl2_strip_producers_rebuilds_the_published_v35() {
    let mut doc: serde_json::Value = serde_json::from_str(LANE_JSON).expect("the lane is JSON");
    doc["manifest"]["version"] = 35.into();
    doc["manifest"]["digest"] = UNSIGNED.into();
    support::lane_chain::strip_producers(&mut doc);
    let once = doc.clone();
    support::lane_chain::strip_producers(&mut doc);
    assert_eq!(doc, once, "the strip is idempotent");
    let signed = sign(&serde_json::to_string_pretty(&doc).expect("serializes"));
    let pack = load_pack(&signed).expect("v35 verifies");
    assert_eq!(
        pack.manifest().digest().to_hex(),
        "4db678a2745606ec8744f161a31e04554a95af3a3a2b29d774792b5cafba0720"
    );
}

/// **Doc 48 unit PL.1: `strip_refine` rebuilds the published v34** — the shipped lane less the
/// house processes (v36), Occator's propellant refine row and the Ceres refinery, re-signed at
/// 34, is CO.10's lane digest.
#[test]
fn pl1_strip_refine_rebuilds_the_published_v34() {
    let mut doc: serde_json::Value = serde_json::from_str(LANE_JSON).expect("the lane is JSON");
    doc["manifest"]["version"] = 34.into();
    doc["manifest"]["digest"] = UNSIGNED.into();
    support::lane_chain::strip_refine(&mut doc);
    let once = doc.clone();
    support::lane_chain::strip_refine(&mut doc);
    assert_eq!(doc, once, "the strip is idempotent");
    let signed = sign(&serde_json::to_string_pretty(&doc).expect("serializes"));
    let pack = load_pack(&signed).expect("v34 verifies");
    assert_eq!(
        pack.manifest().digest().to_hex(),
        "9e78ca9aa85cbeaaffebfec711ed9ca2c41d95c9bac799b2f8c4ed61e8c41430"
    );
}

/// **Doc 47 unit CO.10: `strip_wrecker` rebuilds the published v33** — the shipped lane less
/// the refine (v35) and Occator's wrecker design, re-signed at 33, is the IN.11 house-restock
/// ruling's lane digest.
#[test]
fn co10_strip_wrecker_rebuilds_the_published_v33() {
    let mut doc: serde_json::Value = serde_json::from_str(LANE_JSON).expect("the lane is JSON");
    doc["manifest"]["version"] = 33.into();
    doc["manifest"]["digest"] = UNSIGNED.into();
    support::lane_chain::strip_wrecker(&mut doc);
    let once = doc.clone();
    support::lane_chain::strip_wrecker(&mut doc);
    assert_eq!(doc, once, "the strip is idempotent");
    let signed = sign(&serde_json::to_string_pretty(&doc).expect("serializes"));
    let pack = load_pack(&signed).expect("v33 verifies");
    assert_eq!(
        pack.manifest().digest().to_hex(),
        "f645d3788f3a71622b2c8eb2180aad62c82097a87890fb1d3139bce62d70dedc"
    );
}

/// **The owner's IN.11 house-restock ruling: `strip_stickney_carbon` rebuilds the published
/// v32** — the shipped lane less the wrecker (v34) and Stickney Yards' carbon stock, ask and
/// bid, re-signed at 32, is IN.11's lane digest.
#[test]
fn in11_strip_stickney_carbon_rebuilds_the_published_v32() {
    let mut doc: serde_json::Value = serde_json::from_str(LANE_JSON).expect("the lane is JSON");
    doc["manifest"]["version"] = 32.into();
    doc["manifest"]["digest"] = UNSIGNED.into();
    support::lane_chain::strip_stickney_carbon(&mut doc);
    let once = doc.clone();
    support::lane_chain::strip_stickney_carbon(&mut doc);
    assert_eq!(doc, once, "the strip is idempotent");
    let signed = sign(&serde_json::to_string_pretty(&doc).expect("serializes"));
    let pack = load_pack(&signed).expect("v32 verifies");
    assert_eq!(
        pack.manifest().digest().to_hex(),
        "aa5d90fbac2bf2247008dc2a020d6002ddd1bdf018d81ab14ae41840457d8c00"
    );
}

/// **Doc 39 cut IN.11: `strip_strategic_ask` rebuilds the published v31** — the shipped lane
/// less Stickney's carbon (v33), Freeport Works' strategic ore and the Yards' part bid,
/// re-signed at 31, is the player-response floor's lane digest.
#[test]
fn in11_strip_strategic_ask_rebuilds_the_published_v31() {
    let mut doc: serde_json::Value = serde_json::from_str(LANE_JSON).expect("the lane is JSON");
    doc["manifest"]["version"] = 31.into();
    doc["manifest"]["digest"] = UNSIGNED.into();
    support::lane_chain::strip_strategic_ask(&mut doc);
    let once = doc.clone();
    support::lane_chain::strip_strategic_ask(&mut doc);
    assert_eq!(doc, once, "the strip is idempotent");
    let signed = sign(&serde_json::to_string_pretty(&doc).expect("serializes"));
    let pack = load_pack(&signed).expect("v31 verifies");
    assert_eq!(
        pack.manifest().digest().to_hex(),
        "2d2bf02c9191a8df3494ee730586d71946dc6bad7de1d361e699585b354124e4"
    );
}

#[test]
fn ic2_the_lane_pack_is_pinned() {
    let relative = "lane/ceres_phobos.json";
    if writing() {
        let path = content_dir().join(relative);
        let raw = std::fs::read_to_string(&path).expect("the content file exists");
        let declared = mush_content::parse_pack(&raw)
            .expect("the pack parses")
            .manifest()
            .digest()
            .to_hex();
        let signed = sign(&raw.replace(&declared, UNSIGNED));
        std::fs::write(&path, &signed).expect("the content file is writable");
        let digest = mush_content::parse_pack(&signed)
            .expect("the signed pack parses")
            .manifest()
            .digest()
            .to_hex();
        println!("    const LANE_DIGEST: &str = \"{digest}\";");
        let relay_path = content_dir().join("relays/luna_ceres.json");
        let relay_raw = std::fs::read_to_string(&relay_path).expect("the relay file exists");
        let relay_declared = mush_content::parse_pack(&relay_raw)
            .expect("the relay pack parses")
            .manifest()
            .digest()
            .to_hex();
        let relay_signed = sign(&relay_raw.replace(&relay_declared, UNSIGNED));
        std::fs::write(&relay_path, &relay_signed).expect("the relay file is writable");
        let relay_digest = mush_content::parse_pack(&relay_signed)
            .expect("the signed relay pack parses")
            .manifest()
            .digest()
            .to_hex();
        println!("    const RELAY_DIGEST: &str = \"{relay_digest}\";");
        return;
    }
    let pack = lane();
    let manifest = pack.manifest();
    assert_eq!(manifest.id().as_str(), LANE_PACK);
    assert_eq!(manifest.version(), LANE_VERSION);
    assert_eq!(
        manifest.version(),
        56,
        "lane v56 since doc 53 unit CL.13b's decoy canisters (v55 at Wave 168's direct Ceres↔Stickney routes, v54 at doc 50 cut OP.8's second Ceres hull, v53 at doc 50 cut OP.8, v52 at doc 50b item 9, v51 at doc 50 cut OP.7b, v50 at doc 50 cut OP.5, v49 at doc 50 cut OP.4, v48 at doc 50 cut KC.4, v47 at doc 50 cut KC.2, v46 at doc 50 cut OP.1, v45 at doc 50 cut KC.0, v44 at doc 48e lane L4, v43 at doc 48 unit EX.10, v42 at doc 48 unit EX.9, v41 at doc 48 unit PL.8, v40 at doc 48 unit PL.6, v39 at doc 48 unit PL.5, v38 at doc 48 unit EX.3, v37 at doc 48 unit PL.3, v36 at doc 48 unit PL.2, v35 at doc 48 unit PL.1, v34 at doc 47 unit CO.10, v33 at the owner's IN.11 house-restock ruling, v32 at doc 39 cut IN.11, v31 at the player-response floor, v29 at doc 39 cut IN.10, v28 at doc 41 cut RS.6a, v27 at doc 39 cut IN.9, v26 at doc 39 cut IN.7, v24 at doc 39 cut IN.5, v23 at doc 42 cut CR.2, v22 at doc 39 cut IN.6, v21 at doc 41 cut RS.1, v20 at doc 39 cuts IN.1 and IN.4, v19 at GC.13, v18 at GC.7, v17 at S.1, v16 at CF.6c, v15 at SM.12b, v14 at SM.12a, v13 at relay R9b, v12 at doc 20 cut SM.10) (v11 \
         at SM.5, v10 at SM.3a, v9 at SM.2, v8 at A.8, v7 at A.7, v6 at A.4b, v5 at A.4, v4 at A.1)"
    );
    assert_eq!(manifest.kind(), tacsim::PackKind::CampaignSeed);
    assert!(manifest.requires().is_empty(), "the lane requires nothing");
    assert_eq!(
        manifest.digest().to_hex(),
        LANE_DIGEST,
        "the lane's digest moved; re-review the content and re-pin it"
    );
    // The production content latch reads raw authored values; its digest must
    // agree with the typed lane loader even for sub-micro-AU moon data.
    let raw = mush_content::load_pack(LANE_JSON).expect("the production content pack verifies");
    assert_eq!(raw.manifest().digest().to_hex(), LANE_DIGEST);
    let mut kinds: Vec<(String, String)> = raw
        .entries()
        .iter()
        .map(|(id, entry)| (id.to_string(), entry.kind().to_string()))
        .collect();
    kinds.sort();
    assert_eq!(
        kinds,
        [
            ("ahuna_ceres", "route"),
            ("ahuna_flank", "location"),
            ("ahuna_port", "port"),
            ("aitken_highport", "location"),
            ("aitken_ligeia", "route"),
            ("aitken_voltaire", "route"),
            ("ceres", "body"),
            ("ceres_ahuna", "route"),
            ("ceres_aitken", "route"),
            ("ceres_commons", "route"),
            ("ceres_freeport", "location"),
            ("ceres_juling", "route"),
            ("ceres_kerwan", "route"),
            ("ceres_occator", "route"),
            ("ceres_port", "port"),
            ("ceres_rheasilvia", "route"),
            ("ceres_stickney", "route"),
            ("ceres_stickney_direct", "route"),
            ("ceres_urvara", "route"),
            ("commons_ceres", "route"),
            ("commons_port", "port"),
            ("deimos", "body"),
            ("deimos_port", "port"),
            ("earth", "body"),
            ("freeport_commons", "location"),
            ("hygiea", "body"),
            ("isidis_concession", "location"),
            ("isidis_port", "port"),
            ("isidis_stickney", "route"),
            ("juling_ceres", "route"),
            ("juling_port", "port"),
            ("juling_shadow", "location"),
            ("juno", "body"),
            ("jupiter", "body"),
            ("kerwan_ceres", "route"),
            ("kerwan_floor", "location"),
            ("kerwan_port", "port"),
            ("kirkwood", "body"),
            ("kirkwood_depot", "location"),
            ("ligeia_aitken", "route"),
            ("ligeia_terminal", "location"),
            ("ligeia_voltaire", "route"),
            ("luna", "body"),
            ("luna_port", "port"),
            ("mars", "body"),
            ("mercury", "body"),
            ("occator_ceres", "route"),
            ("occator_port", "port"),
            ("occator_rim", "location"),
            ("pallas", "body"),
            ("phobos", "body"),
            ("regions", "regions"),
            ("rheasilvia_ceres", "route"),
            ("rheasilvia_commons", "location"),
            ("rheasilvia_port", "port"),
            ("saturn", "body"),
            ("sol", "region"),
            ("stickney_ceres", "route"),
            ("stickney_ceres_direct", "route"),
            ("stickney_isidis", "route"),
            ("stickney_port", "port"),
            ("stickney_yards", "location"),
            ("titan", "body"),
            ("titan_port", "port"),
            ("urvara_ceres", "route"),
            ("urvara_port", "port"),
            ("urvara_reach", "location"),
            ("venus", "body"),
            ("vesta", "body"),
            ("voltaire_anchorage", "location"),
            ("voltaire_stickney", "route"),
        ]
        .iter()
        .map(|(id, kind)| ((*id).to_owned(), (*kind).to_owned()))
        .collect::<Vec<_>>(),
        "the sixty-nine entries: v3's twelve, doc 19 cut A.1's eight more bodies, cut A.7's four moons, cut A.8's three places, six routes and three ports, doc 20 cut SM.2's six sites, twelve routes and six site ports, doc 32 cut S.1's 512 site, its two routes and its port, doc 50 cut KC.0's regions block, and doc 50 cut OP.1's Isidis place, its two routes and its port"
    );
    let epochs: Vec<Option<i64>> = bodies(&pack).iter().map(|(_, def)| def.epoch_ic).collect();
    assert_eq!(epochs.len(), 16);
    let first = epochs
        .first()
        .copied()
        .flatten()
        .expect("every body carries epoch_ic");
    assert!(epochs.iter().all(|e| *e == Some(first)), "{epochs:?}");
    assert_eq!(epoch_date(first), LANE_DATE);
    let places: Vec<(String, String, String, Option<String>)> = pack
        .entries()
        .iter()
        .filter_map(|(id, entry)| match entry {
            PackEntry::Location(def) => Some((
                id.to_string(),
                def.label.clone(),
                def.role.to_string(),
                def.body.as_ref().map(ToString::to_string),
            )),
            _ => None,
        })
        .collect();
    let site = |id: &str, label: &str, body: &str| -> (String, String, String, Option<String>) {
        (
            id.into(),
            label.into(),
            "extraction".into(),
            Some(body.into()),
        )
    };
    assert_eq!(
        places,
        vec![
            site("ahuna_flank", "Ahuna Flank", "ceres"),
            (
                "aitken_highport".into(),
                "Aitken Highport".into(),
                "port".into(),
                Some("luna".into())
            ),
            (
                "ceres_freeport".into(),
                "Ceres Freeport".into(),
                "port".into(),
                Some("ceres".into())
            ),
            site("freeport_commons", "Freeport Commons", "ceres"),
            // Doc 50 cut OP.1: the Isidis Concession, a port on Mars (Q-50-17).
            (
                "isidis_concession".into(),
                "Isidis Concession".into(),
                "port".into(),
                Some("mars".into())
            ),
            site("juling_shadow", "Juling Shadow", "ceres"),
            site("kerwan_floor", "Kerwan Floor", "ceres"),
            (
                "kirkwood_depot".into(),
                "Kirkwood Depot".into(),
                "depot".into(),
                Some("kirkwood".into())
            ),
            (
                "ligeia_terminal".into(),
                "Ligeia Terminal".into(),
                "port".into(),
                Some("titan".into())
            ),
            site("occator_rim", "Occator Rim", "ceres"),
            site("rheasilvia_commons", "Rheasilvia Commons", "vesta"),
            (
                "stickney_yards".into(),
                "Stickney Yards".into(),
                "port".into(),
                Some("phobos".into())
            ),
            // Doc 32 cut S.1: the 512 site.
            site("urvara_reach", "Urvara Reach", "ceres"),
            (
                "voltaire_anchorage".into(),
                "Voltaire Anchorage".into(),
                "port".into(),
                Some("deimos".into())
            ),
        ]
    );
    // The four leg seconds, `ceil(km / 226)` of the Kepler sky's three-dimensional
    // chords at the epoch (doc 19 cut A.1; doc 18 cut IC3, L0a): the 2° hop to
    // Kirkwood and the Kirkwood–Phobos chord (doc 19 cut A.7: Stickney on Phobos,
    // 27 s inside the Kirkwood–Mars chord).
    let seconds = |id: &str| -> Vec<(String, u32)> {
        route_of(&pack, id)
            .legs
            .iter()
            .map(|leg| (leg.to.to_string(), leg.base_s))
            .collect()
    };
    assert_eq!(
        seconds(LANE_ROUTE_OUT),
        vec![
            ("kirkwood_depot".to_owned(), 61_776),
            ("stickney_yards".to_owned(), 942_997)
        ]
    );
    assert_eq!(
        seconds(LANE_ROUTE_BACK),
        vec![
            ("kirkwood_depot".to_owned(), 942_997),
            ("ceres_freeport".to_owned(), 61_776)
        ]
    );
    // Doc 19 cut A.8: the six direct moon routes, one leg each to the destination.
    for (id, from, to) in MOON_ROUTES {
        let route = route_of(&pack, id);
        assert_eq!(route.from.as_str(), from, "{id}");
        assert_eq!(route.to.as_str(), to, "{id}");
        assert_eq!(route.legs.len(), 1, "{id}");
        assert_eq!(route.legs[0].to.as_str(), to, "{id}");
        assert!(route.legs[0].base_s > 0, "{id}");
    }
    for id in ALL_ROUTES.iter().chain(SITE_ROUTES.iter()) {
        let route = route_of(&pack, id);
        assert_eq!(route.drive_class.as_str(), "coast_hauler", "{id}");
        assert_eq!(route.propellant, 0, "{id}");
        assert!(route.controller.is_none(), "{id}");
        if *id == LANE_ROUTE_OUT {
            assert_eq!(
                (route.legs[0].hazard, route.legs[0].interdiction),
                (4, 3),
                "{id} leg 0"
            );
            assert_eq!(
                (route.legs[1].hazard, route.legs[1].interdiction),
                (0, 0),
                "{id} leg 1"
            );
        } else {
            assert!(
                route
                    .legs
                    .iter()
                    .all(|leg| leg.hazard == 0 && leg.interdiction == 0),
                "{id}"
            );
        }
    }
}

/// **Every number in the lane is spelled as `serde_json` prints it** (doc 19 cut
/// A.8): the canonical digest writes each number with `Number`'s `Display`, and a
/// build with `serde_json`'s `arbitrary_precision` feature (mush-bot's, unified into
/// any workspace-wide build) keeps the authored text instead of re-spelling the
/// parsed value. So an authored `6.2686e-05` — Python's spelling, which A.7's
/// element tables carried — digests differently there than the `6.2686e-5` every
/// other build prints, and the pin refuses the lane. Each numeric token of the file
/// is checked against the spelling of its own value.
#[test]
fn a8_every_number_in_the_lane_is_spelled_as_serde_json_prints_it() {
    let text = LANE_JSON;
    let bytes = text.as_bytes();
    let (mut i, mut in_string, mut numbers) = (0, false, 0);
    while i < bytes.len() {
        let c = bytes[i];
        if in_string {
            match c {
                b'\\' => i += 1,
                b'"' => in_string = false,
                _ => {}
            }
            i += 1;
            continue;
        }
        if c == b'"' {
            in_string = true;
            i += 1;
            continue;
        }
        if c == b'-' || c.is_ascii_digit() {
            let start = i;
            while i < bytes.len()
                && matches!(bytes[i], b'0'..=b'9' | b'.' | b'e' | b'E' | b'+' | b'-')
            {
                i += 1;
            }
            let token = &text[start..i];
            let spelled = if token.contains(['.', 'e', 'E']) {
                let value: f64 = token.parse().expect("a float");
                serde_json::Number::from_f64(value)
                    .expect("a finite float")
                    .to_string()
            } else {
                let value: i64 = token.parse().expect("an integer");
                value.to_string()
            };
            assert_eq!(
                token, spelled,
                "the lane spells {token} as {spelled} would digest"
            );
            numbers += 1;
            continue;
        }
        i += 1;
    }
    assert!(numbers > 1_000, "{numbers} numbers checked");
}

// ---------------------------------------------------------------------------
// The sky
// ---------------------------------------------------------------------------

/// **Every authored leg is the leg the sky derives** (doc 18 §4.8, D-18-42; doc
/// 19 cut A.1 kept it: the sky is now Kepler's, the chords three-dimensional):
/// every route of the lane (the shipped pair and doc 19 cut A.8's six moon
/// routes) walked body to body at the origin's epoch, `ceil(km / kms)` with
/// `kms` from the fielded drive table, within 100 s of the authored `base_s`;
/// and a place without a body is refused by name. The Titan legs are measured
/// against their own propagated 2249 row (Horizons ends at 2250): the check is
/// the pack's self-consistency with the engine's table, not accuracy against
/// Horizons.
#[test]
fn lane_legs_derive_at_epoch() {
    let pack = lane();
    // Doc 20 cut SM.2: the Rheasilvia passage is timed from the chord; the five Ceres hops
    // are same-body legs whose `base_s` is authored (§3.3: 3,600 s through the laden
    // step), which the sky does not time — their chord is 0.
    for id in SITE_ROUTES {
        let route = route_of(&pack, id);
        let derived = derived_legs(&pack, route, coast_kms(&route.drive_class))
            .unwrap_or_else(|why| panic!("{id}: {why}"));
        if id.contains("rheasilvia") {
            continue;
        }
        assert_eq!(derived, vec![0], "{id}: a same-body leg");
        assert_eq!(route.legs[0].base_s, 3_600, "{id}: authored");
    }
    for id in ALL_ROUTES
        .iter()
        .copied()
        .chain(["ceres_rheasilvia", "rheasilvia_ceres"])
    {
        let route = route_of(&pack, id);
        let kms = coast_kms(&route.drive_class);
        let derived = derived_legs(&pack, route, kms).unwrap_or_else(|why| panic!("{id}: {why}"));
        assert_eq!(derived.len(), route.legs.len());
        println!(
            "{id}: authored {:?}, derived {derived:?}",
            route.legs.iter().map(|leg| leg.base_s).collect::<Vec<_>>()
        );
        for (leg, want) in route.legs.iter().zip(&derived) {
            assert!(
                u64::from(leg.base_s).abs_diff(*want) <= 100,
                "{id} -> {}: authored {}s, derived {want}s",
                leg.to,
                leg.base_s
            );
        }
    }
    // The same pack in memory with Kirkwood Depot unanchored: the helper names it.
    let mut entries: BTreeMap<CanonicalId, PackEntry> = pack.entries().clone();
    if let Some(PackEntry::Location(def)) = entries.get_mut(&cid("kirkwood_depot")) {
        def.body = None;
    }
    let bare = RulesPack::new(pack.manifest().clone(), entries).expect("the pack builds");
    let route = route_of(&bare, LANE_ROUTE_OUT);
    let refused = derived_legs(&bare, route, 226).expect_err("a bodiless place is refused");
    assert!(refused.contains("kirkwood_depot"), "{refused}");
}

/// The lane with every element table stripped: the slice's circular sky over
/// the same twelve bodies (doc 19 cut A.1 keeps the circular model as the
/// e = i = 0 case).
fn circular_lane() -> RulesPack {
    let mut doc: serde_json::Value = serde_json::from_str(LANE_JSON).expect("the lane is JSON");
    for (_, entry) in doc["entries"].as_object_mut().expect("entries") {
        if entry["kind"] == "body" {
            entry["def"]
                .as_object_mut()
                .expect("a def")
                .remove("elements");
        }
    }
    doc["manifest"]["digest"] = serde_json::json!(UNSIGNED);
    load_pack(&sign(
        &serde_json::to_string_pretty(&doc).expect("serializes"),
    ))
    .expect("the circular lane verifies")
}

/// **The circular sky's two readings agree** (D-18-43): on the lane with its
/// element tables stripped (the slice's sky; doc 19 keeps it as the e = i = 0
/// case), under rate 1000 and rate 0, a year either side of the lane's epoch
/// and at it, the distance between every pair of the twelve bodies is the
/// Euclidean distance between their positions to within 2 km, every `z` is 0,
/// and so is one mixed-instant pair. The shipped lane itself is the Kepler sky
/// (`tests/sky.rs` carries its properties).
#[test]
fn sky_circular_agrees_with_the_law_of_cosines() {
    assert_eq!(
        Sky::from_pack(&lane(), &EphemerisConfig::default()).model(),
        "kepler",
        "the shipped lane moves on element tables"
    );
    let pack = circular_lane();
    let ids: Vec<CanonicalId> = bodies(&pack).into_iter().map(|(id, _)| id).collect();
    assert_eq!(ids.len(), 16, "the twelve bodies and the four moons");
    let year = 365 * 86_400;
    for rate in [1_000, 0] {
        let sky = Sky::from_pack(&pack, &EphemerisConfig { epoch: 0, rate });
        assert_eq!(sky.model(), "circular");
        let e = sky.epoch_of(&cid("ceres")).expect("ceres is in the sky");
        let euclid = |a: &CanonicalId, ta: i64, b: &CanonicalId, tb: i64| -> f64 {
            let (pa, pb) = (
                sky.position_km(a, ta).expect("a position"),
                sky.position_km(b, tb).expect("a position"),
            );
            assert_eq!((pa.z, pb.z), (0, 0), "the circular sky is coplanar");
            #[allow(clippy::cast_precision_loss)]
            let (dx, dy) = ((pa.x - pb.x) as f64, (pa.y - pb.y) as f64);
            (dx * dx + dy * dy).sqrt()
        };
        for t in [e - year, e, e + year] {
            for (i, a) in ids.iter().enumerate() {
                for b in ids.iter().skip(i + 1) {
                    let km = sky.distance_km(a, t, b, t).expect("a distance");
                    #[allow(clippy::cast_precision_loss)]
                    let gap = (km as f64 - euclid(a, t, b, t)).abs();
                    assert!(gap <= 2.0, "rate {rate}, t {t}, {a}-{b}: {gap} km apart");
                }
            }
        }
        let (a, b) = (cid("ceres"), cid("mars"));
        let km = sky.distance_km(&a, e, &b, e + year).expect("a distance");
        #[allow(clippy::cast_precision_loss)]
        let gap = (km as f64 - euclid(&a, e, &b, e + year)).abs();
        assert!(gap <= 2.0, "rate {rate}, the mixed pair: {gap} km apart");
    }
}

/// **A body holds its phase at its own epoch** (D-18-48): under rate 1000 with
/// the config epoch at 0, every lane body reads its authored phase at its
/// `epoch_ic` and again (within 1 mdeg) one period later; a fixture body
/// without `epoch_ic` (`tacsim.corridor@1`'s Mars) still advances from the
/// config epoch.
#[test]
fn body_epoch_holds_its_phase_at_that_instant() {
    let cfg = EphemerisConfig {
        epoch: 0,
        rate: 1_000,
    };
    let pack = lane();
    let sky = Ephemeris::from_pack(&pack, &cfg);
    let turn = 360_000_i64;
    for (id, def) in bodies(&pack) {
        let epoch = def.epoch_ic.expect("a lane body carries epoch_ic");
        assert_eq!(
            sky.phase_mdeg_at(&id, epoch),
            Some(def.phase_mdeg),
            "{id} at its own epoch"
        );
        // 125 periods on: a whole number of seconds for any milli-day period
        // (86,400 / 1,000 × 125 = 10,800), so a moon's 319-milli-day period
        // (doc 19 cut A.7) rounds nothing away.
        let period_s = i64::try_from(def.period_mdays * 10_800).expect("in range");
        let later = sky.phase_mdeg_at(&id, epoch + period_s).expect("a phase");
        let off = (later - def.phase_mdeg).rem_euclid(turn);
        assert!(
            off.min(turn - off) <= 1,
            "{id} 125 periods on: {later} against {}",
            def.phase_mdeg
        );
    }
    let corridor = load_pack(fixture::CORRIDOR_JSON).expect("the corridor verifies");
    let fixture_sky = Ephemeris::from_pack(&corridor, &cfg);
    let mars = cid("mars");
    assert_eq!(
        fixture_sky.body(&mars).map(|b| b.epoch_ic),
        Some(None),
        "a fixture body has no epoch of its own"
    );
    assert_eq!(fixture_sky.phase_mdeg_at(&mars, 0), Some(130_000));
    assert_ne!(
        fixture_sky.phase_mdeg_at(&mars, 100 * 86_400),
        Some(130_000),
        "it advances from the config epoch"
    );
}

/// **The optional sky field moves no fixture** (doc 18 cut IC2; reviewer F6).
///
/// The re-encode property was checked on the base tree first (07232d09): the
/// two corridor fixtures rebuild from their typed entries to their authored
/// digest, and `tacsim.core@1` does **not** — its `formation` entries re-encode
/// `allowed` and `required_support`, which are serialized defaults unrelated to
/// bodies — so this is the brief's branch B: every fixture `body` entry,
/// decoded to `BodyDef` and re-serialized, is its authored JSON object exactly
/// (no `epoch_ic` key), the three declared digests are the e7r1/e7r2 pins, and
/// the corridors' rebuild — the packs that carry bodies — still holds.
#[test]
fn fixture_digests_unmoved_by_optional_sky_fields() {
    use tacsim::pack::RulesPackWire;

    for (name, json, pinned, rebuilds) in [
        ("tacsim.core@1", fixture::CORE_JSON, CORE_DIGEST, false),
        (
            "tacsim.corridor@1",
            fixture::CORRIDOR_JSON,
            CORRIDOR_DIGEST,
            true,
        ),
        (
            "tacsim.corridor@2",
            fixture::CORRIDOR_V2_JSON,
            CORRIDOR_V2_DIGEST,
            true,
        ),
    ] {
        let pack = load_pack(json).unwrap_or_else(|error| panic!("{name}: {error}"));
        assert_eq!(pack.manifest().digest().to_hex(), pinned, "{name}'s pin");
        assert_eq!(
            pack.computed_digest().expect("digests").to_hex(),
            pinned,
            "{name}: the declared digest is the computed one"
        );
        let raw: serde_json::Value = serde_json::from_str(json).expect("JSON");
        let entries = raw
            .get("entries")
            .and_then(serde_json::Value::as_object)
            .expect("entries");
        for (id, entry) in entries {
            if entry.get("kind").and_then(serde_json::Value::as_str) != Some("body") {
                continue;
            }
            let authored = entry.get("def").expect("a def").clone();
            let def: BodyDef = serde_json::from_value(authored.clone()).expect("a body");
            assert_eq!(def.epoch_ic, None, "{name}.{id}");
            let again = serde_json::to_value(def).expect("encodes");
            assert_eq!(again, authored, "{name}.{id} re-encodes as authored");
            assert!(again.get("epoch_ic").is_none());
        }
        if rebuilds {
            let wire = RulesPackWire::from(pack.clone());
            let rebuilt = RulesPack::with_foreign(
                pack.manifest().clone(),
                pack.entries().clone(),
                &wire.entries.foreign,
            )
            .expect("rebuilds");
            assert_eq!(
                rebuilt.computed_digest().expect("digests").to_hex(),
                pinned,
                "{name} rebuilds from its typed entries to its authored digest"
            );
        }
    }
    let with = BodyDef::from_authored(2.0, 1_000.0, 10.0, Some(74_152_540_800))
        .expect("a body with an epoch");
    let encoded = serde_json::to_value(with).expect("encodes");
    assert_eq!(
        encoded.get("epoch_ic"),
        Some(&serde_json::json!(74_152_540_800_i64))
    );
    let without = BodyDef::from_authored(2.0, 1_000.0, 10.0, None).expect("a body");
    assert!(
        serde_json::to_value(without)
            .expect("encodes")
            .get("epoch_ic")
            .is_none()
    );
    assert!(
        BodyDef::from_authored(2.0, 1_000.0, 10.0, Some(1_000_000_000_001)).is_err(),
        "an epoch past the bound is refused"
    );
}

// ---------------------------------------------------------------------------
// The drive table and the game-packs list
// ---------------------------------------------------------------------------

/// The Dray's JSON as another operator pack: its id, its entry and its rated
/// acceleration changed (the flip law since doc 19 cut A.2), re-signed so the
/// digest is not what refuses it.
fn dray_copy(accel_mg: u32) -> LoadedPack {
    let mut doc: serde_json::Value = serde_json::from_str(DRAY_JSON).expect("the Dray is JSON");
    let manifest = doc.get_mut("manifest").expect("a manifest");
    manifest["id"] = serde_json::json!("test.pack.dray_b");
    manifest["digest"] = serde_json::json!(UNSIGNED);
    let entries = doc
        .get_mut("entries")
        .and_then(serde_json::Value::as_object_mut)
        .expect("entries");
    let mut def = entries
        .remove("tacsim.unit.dray")
        .expect("the Dray's entry");
    def["def"]["logistics"]["drive"]["law"]["flip"]["accel_mg"] = serde_json::json!(accel_mg);
    entries.insert("test.unit.dray_b".to_owned(), def);
    let signed = sign(&serde_json::to_string_pretty(&doc).expect("serializes"));
    LoadedPack {
        pack: load_pack(&signed).expect("the copy verifies"),
        source: "<test dray_b>".to_owned(),
    }
}

/// **One drive class, one law** (Q-18-5, D-18-45): the fielded catalog answers
/// the Dray's flip law (doc 19 cut A.2) for `coast_hauler` and nothing for a class no hull
/// declares; a second hull flying `coast_hauler` at another speed is refused
/// naming the class and both units; at the same law it is accepted and the
/// table is unchanged.
#[test]
fn one_drive_class_one_law() {
    let fielded = Catalog::build_fielded(&[], tacsim::NS).expect("the fielded content binds");
    assert_eq!(
        fielded.drive_for_class(&cid("coast_hauler")),
        Some(&DriveLaw::Flip {
            accel_mg: 1_000,
            exhaust_kms: 26_833,
            landing_accel_mg: Some(50),
        })
    );
    assert_eq!(fielded.drive_for_class(&cid("fusion_torch")), None);

    let refused = Catalog::build_fielded(&[dray_copy(1_200)], tacsim::NS)
        .err()
        .map(|error| error.to_string())
        .expect("a second law for one class is refused");
    for word in ["coast_hauler", "tacsim.unit.dray", "test.unit.dray_b"] {
        assert!(refused.contains(word), "{word}: {refused}");
    }
    assert!(refused.contains("one class, one law"), "{refused}");

    let same = Catalog::build_fielded(&[dray_copy(1_000)], tacsim::NS)
        .expect("the same law twice is one law");
    assert_eq!(same.drives, fielded.drives);
}

/// **An operator seed cannot claim the lane's id** (lead ruling R2; reviewer
/// F3): the lane's own bytes, re-signed, as an operator file `ops/lane.json`
/// load alone (no game sources, no collision), and are refused once the game's
/// seed sources are read first, by the existing collision message naming the
/// operator file as the offender and the built-in lane as the holder.
#[test]
fn ic2_an_operator_seed_cannot_claim_the_lane_id() {
    let mut doc: serde_json::Value = serde_json::from_str(LANE_JSON).expect("the lane is JSON");
    doc["manifest"]["digest"] = serde_json::json!(UNSIGNED);
    let signed = sign(&serde_json::to_string_pretty(&doc).expect("serializes"));
    let mut cfg: TacsimConfig = fixture::config();
    cfg.seeds.push(PackSource {
        name: "ops/lane.json".to_owned(),
        bytes: signed,
    });
    verify_sources(&cfg).expect("alone, the operator file collides with nothing");
    let refused = verify_sources_with(&cfg, &game_seed_sources())
        .expect_err("the operator file collides with the lane");
    assert!(
        refused.starts_with(&format!(
            "[tacsim] ops/lane.json: declares tacsim.lane.ceres_phobos@{LANE_VERSION}, which "
        )),
        "{refused}"
    );
    assert!(
        refused.contains("<built-in tacsim/content/lane/ceres_phobos.json> already declares"),
        "{refused}"
    );
}

// ---------------------------------------------------------------------------
// The lane on the production composition
// ---------------------------------------------------------------------------

/// The production roster as `mush_server::boot` composes it with the game on —
/// `tacsim_module_wired(cfg, true, inventory)` (doc 18 cut IC5) and
/// `content_module_with(true, true)` — a copy
/// of `tests/stations.rs`'s `production_roster_with_starter` (an integration test
/// cannot import another).
fn production_roster(cfg: TacsimConfig) -> Vec<Box<dyn mush_core::GameModule>> {
    use tacsim::composition as comp;

    let game = tacsim::GameEconomyConfig::default();
    let (mut mods, inventory) = comp::domain_modules_with_economy(
        mush_economy::EconomyConfig::default(),
        mush_atlas::AtlasConfig::default(),
        &game,
    );
    mods.push(comp::npc_module(comp::npc_agent_adapter()));
    mods.push(comp::tacsim_module_wired(cfg, true, inventory));
    mods.push(comp::content_module_with(true, true).expect("the content module composes"));
    mods
}

/// `fixture::config()` with both corridor versions as operator seeds, under an
/// ephemeris configuration.
fn lane_config(ephemeris: EphemerisConfig) -> TacsimConfig {
    let mut cfg = fixture::config();
    cfg.seeds = vec![
        PackSource {
            name: "<built-in tacsim.corridor>".to_owned(),
            bytes: fixture::CORRIDOR_JSON.to_owned(),
        },
        PackSource {
            name: "<built-in tacsim.corridor@2>".to_owned(),
            bytes: fixture::CORRIDOR_V2_JSON.to_owned(),
        },
    ];
    cfg.time.ephemeris = ephemeris;
    cfg
}

fn store(tw: &TestWorld) -> &TacsimStore {
    tw.world()
        .module_state::<TacsimStore>()
        .expect("tacsim state")
}

/// The chord the lane's sky derives between Ceres and Mars at the lane epoch.
fn lane_chord() -> u64 {
    let sky = Sky::from_pack(&lane(), &EphemerisConfig::default());
    // Doc 19 cut A.7: Stickney Yards stands on Phobos, so the route's chord is
    // Ceres to Phobos (Mars plus the moon's own 9,400 km).
    let (ceres, phobos) = (cid("ceres"), cid("phobos"));
    let e = sky.epoch_of(&ceres).expect("ceres");
    sky.distance_km(&ceres, e, &phobos, e).expect("a chord")
}

fn latches(tw: &TestWorld) -> BTreeMap<String, (u32, String)> {
    tw.world()
        .module_state::<ContentState>()
        .expect("content")
        .latches
        .all()
        .map(|l| (l.pack().to_string(), (l.version(), l.digest().to_hex())))
        .collect()
}

fn live_objects(tw: &TestWorld) -> usize {
    tw.world()
        .iter()
        .filter(|o| !o.flags.contains(mush_core::Flags::GOING))
        .count()
}

/// What `@corridor/show <route>` should print for a lane route, derived here
/// from the pack, its sky and the rooms the content latch placed (never typed
/// in): the header's two endpoint rooms and one whole line per leg — its
/// number, the room it reaches, its authored seconds and its AU at the origin
/// body's epoch — so each leg's figures are tied to that leg's own line.
fn expected_lines(id: &str, placed: &BTreeMap<CanonicalId, ObjId>) -> Vec<String> {
    let pack = lane();
    let route = route_of(&pack, id);
    let sky = Sky::from_pack(&pack, &EphemerisConfig::default());
    let room = |place: &CanonicalId| placed.get(place).expect("a placed room").0;
    let last = route.legs.last().expect("a leg");
    let mut out = vec![format!(
        "Corridor {id}: #{} -> #{}, 2 legs, drive class coast_hauler, propellant 0.",
        room(&route.from),
        room(&last.to)
    )];
    let mut from = body_of(&pack, &route.from).expect("a body");
    for (index, leg) in route.legs.iter().enumerate() {
        let to = body_of(&pack, &leg.to).expect("a body");
        let t = sky.epoch_of(&from).expect("an epoch");
        let km = sky.distance_km(&from, t, &to, t).expect("a distance");
        out.push(format!(
            "  leg {}: -> #{} ({}s unladen); {from} to {to}, {} AU at the epoch.",
            index + 1,
            room(&leg.to),
            leg.base_s,
            au_text(km)
        ));
        from = to;
    }
    out
}

/// **The lane boots and `@corridor/show` reads the constant sky** (doc 18 cut
/// IC2; §4.8, D-18-45; reviewer F4).
///
/// On the production composition with the game on and both corridor fixtures as
/// operator seeds: the content latch holds the lane at version 2 with three
/// placed rooms (doc 18 cut IC3: the ports place no object); `@corridor/show` on both lane routes, as a player, prints two
/// legs, the drive class and propellant, the chord line ending
/// `the kepler sky at epoch 2351-05-13 (doc 19).` and each leg's authored seconds and
/// derived AU, and never "frozen"; GOD's `@tacsim/pack list` lists the lane
/// beside the untouched fixtures; the lane route's pinned chord is the sky's
/// chord at the lane epoch on this world and on one booted at rate 1000 (the pin
/// is taken at the body's own epoch, never the config epoch); the corridor@1
/// route still pins exactly `pinned_km`; and a second boot over the folded store
/// creates no object and changes no latch.
#[test]
fn ic2_the_lane_boots_and_corridor_show_reads_the_constant_sky() {
    let mut tw =
        TestWorld::with_modules(production_roster(lane_config(EphemerisConfig::default())));

    // The content latch holds the lane, three places made rooms.
    let applied = tw
        .world()
        .module_state::<ContentState>()
        .and_then(|c| c.latches.applied(&cid(LANE_PACK)))
        .expect("the lane is latched");
    assert_eq!(applied.version(), LANE_VERSION);
    let placed = applied.placed();
    // Six ports and depots, and (doc 20 cut SM.2) the six sites; doc 32 cut S.1: and the 512 site.
    // Doc 50 cut OP.1: and the Isidis Concession.
    assert_eq!(placed.len(), 14, "{placed:?}");
    for (symbol, room) in &placed {
        let kind = tw.world().get(*room).map(|o| o.kind);
        assert_eq!(kind, Some(ObjKind::Room), "{symbol}");
    }

    // The chord pin, at the lane epoch.
    let chord = lane_chord();
    let route = store(&tw)
        .route_in_world(tw.world(), &cid(LANE_ROUTE_OUT))
        .expect("the lane route materializes");
    assert_eq!(route.distance_km(), Some(chord));
    assert_eq!(
        route.bodies(),
        Some(&(cid("ceres"), cid("phobos"))),
        "the chord's body pair"
    );

    // The route's source is the lane itself (reviewer F1): `@corridor/show`
    // reads its bodies and sky from the pack that materialized the route, and
    // names no pack for a route no loaded pack materializes.
    let (source, entry) = store(&tw)
        .route_source(tw.world(), &route)
        .expect("the lane route has a source");
    assert_eq!(source.manifest().id(), &cid(LANE_PACK));
    assert_eq!(entry.from, cid("ceres_freeport"));
    let mut forged = serde_json::to_value(&route).expect("a route encodes");
    let first = forged["legs"][0]["base_s"]
        .as_u64()
        .expect("a leg's seconds");
    forged["legs"][0]["base_s"] = serde_json::json!(first + 1);
    let forged: mush_sim::RouteDef = serde_json::from_value(forged).expect("a route decodes");
    assert!(
        store(&tw).route_source(tw.world(), &forged).is_none(),
        "a route no loaded pack materialized has no source"
    );

    // `@corridor/show` as a player.
    let pilot = tw.spawn_player("Pilot");
    for id in [LANE_ROUTE_OUT, LANE_ROUTE_BACK] {
        let events = tw.run(pilot, &format!("@corridor/show {id}"));
        let out = tw.seen_by(&events, pilot).join("\n");
        assert!(
            out.contains("2 legs, drive class coast_hauler, propellant 0."),
            "{out}"
        );
        assert!(
            out.contains(&format!(
                "direct chord at the epoch: {chord} km ({} AU) between ",
                au_text(chord)
            )),
            "{out}"
        );
        assert!(
            out.contains(&format!("; the kepler sky at epoch {LANE_DATE} (doc 19).")),
            "{out}"
        );
        // Whole lines: the header starts with its line (the holder follows), and
        // every leg line is one line of the output exactly.
        let shown: Vec<&str> = out.lines().collect();
        for line in expected_lines(id, &placed) {
            if line.starts_with("Corridor ") {
                assert!(shown.iter().any(|l| l.starts_with(&line)), "{line}\n{out}");
            } else {
                assert!(shown.contains(&line.as_str()), "{line}\n{out}");
            }
        }
        assert!(!out.contains("frozen"), "{out}");
    }

    // The pack list, as staff.
    let events = tw.run(GOD, "@tacsim/pack list");
    let out = tw.seen_by(&events, GOD).join("\n");
    let lane_line = format!("tacsim.lane.ceres_phobos@{LANE_VERSION} [seed]");
    for (line, digest) in [
        (lane_line.as_str(), lane().manifest().digest().to_hex()),
        ("tacsim.core@1 [rules]", CORE_DIGEST.to_owned()),
        ("tacsim.corridor@1 [seed]", CORRIDOR_DIGEST.to_owned()),
        ("tacsim.corridor@2 [seed]", CORRIDOR_V2_DIGEST.to_owned()),
    ] {
        assert!(out.contains(line), "{line}\n{out}");
        assert!(
            out.contains(&format!("digest {}", &digest[..12])),
            "{line}\n{out}"
        );
    }

    // A second boot over the folded store makes nothing and moves no latch.
    let before_objects = live_objects(&tw);
    let before_latches = latches(&tw);
    let folded = fold_module_ops(tw.take_module_ops());
    let mut tw = tw
        .reboot_into(
            production_roster(lane_config(EphemerisConfig::default())),
            folded,
        )
        .expect("the second boot boots");
    assert_eq!(
        live_objects(&tw),
        before_objects,
        "a second boot creates no object"
    );
    assert_eq!(
        latches(&tw),
        before_latches,
        "a second boot changes no latch"
    );

    // The fixture still pins bit-identically: seed corridor@1 through the content
    // latch, and its cross-body route carries exactly the old `pinned_km`.
    let events = tw.run(GOD, "@tacsim/seed tacsim.corridor@1 commit");
    let seeded = tw.seen_by(&events, GOD).join("\n");
    let corridor = load_pack(fixture::CORRIDOR_JSON).expect("the corridor verifies");
    let fixture_route = store(&tw)
        .route_in_world(tw.world(), &cid(fixture::ROUTE))
        .unwrap_or_else(|| panic!("the corridor route materializes:\n{seeded}"));
    let pinned = Ephemeris::from_pack(&corridor, &EphemerisConfig::default())
        .pinned_km(&cid("ceres"), &cid("mars"))
        .expect("a pinned distance");
    assert_eq!(fixture_route.distance_km(), Some(pinned));
    // Its source is the corridor's own pack, never the lane's (reviewer F1).
    let (source, _) = store(&tw)
        .route_source(tw.world(), &fixture_route)
        .expect("the corridor route has a source");
    assert_eq!(source.manifest().id(), corridor.manifest().id());
    assert_eq!(source.manifest().version(), 1);

    // And a world whose sky moves pins the lane at the same chord: the pin is
    // taken at the body's own epoch, never at the config epoch.
    let moving = TestWorld::with_modules(production_roster(lane_config(EphemerisConfig {
        epoch: 0,
        rate: 1_000,
    })));
    let route = store(&moving)
        .route_in_world(moving.world(), &cid(LANE_ROUTE_OUT))
        .expect("the lane route materializes");
    assert_eq!(route.distance_km(), Some(chord));
}

/// **Doc 18 cut IC14 row 47: `@corridor/show <id>@<version>` honours the version on
/// the latch fallback.** The lane's routes live only in the content latch (no legacy
/// index entry), so a named version is answered from the latched route of exactly
/// that version: `@9` (a version this world never applied) is `NO_SUCH_CORRIDOR`,
/// never the newest-applied route, and `@3` (the applied lane) is the v3 route.
#[test]
fn ic14_corridor_show_at_an_unapplied_version_is_no_such_corridor() {
    let mut tw =
        TestWorld::with_modules(production_roster(lane_config(EphemerisConfig::default())));
    let pilot = tw.spawn_player("Pilot");
    let id = LANE_ROUTE_OUT;
    assert!(
        store(&tw)
            .route_in_world_at(tw.world(), &cid(id), LANE_VERSION + 6)
            .is_none()
    );
    let events = tw.run(pilot, &format!("@corridor/show {id}@{}", LANE_VERSION + 6));
    let out = tw.seen_by(&events, pilot).join("\n");
    assert_eq!(out.trim(), tacsim::commands::NO_SUCH_CORRIDOR, "{out}");
    let events = tw.run(pilot, &format!("@corridor/show {id}@{LANE_VERSION}"));
    let at = tw.seen_by(&events, pilot).join("\n");
    let events = tw.run(pilot, &format!("@corridor/show {id}"));
    let newest = tw.seen_by(&events, pilot).join("\n");
    assert!(
        at.contains("2 legs, drive class coast_hauler, propellant 0."),
        "{at}"
    );
    assert_eq!(
        at, newest,
        "the applied version is the route shown unversioned"
    );
    assert_eq!(
        store(&tw).route_in_world_at(tw.world(), &cid(id), LANE_VERSION),
        store(&tw).route_in_world(tw.world(), &cid(id))
    );
}

/// The atlas records a pack's entries made, by kind, as `(kind, entry)` pairs.
fn atlas_rows(tw: &TestWorld, pack: &str) -> Vec<(String, String)> {
    let atlas = tw
        .world()
        .module_state::<mush_atlas::AtlasState>()
        .expect("atlas");
    let pack = cid(pack);
    let r = &atlas.records;
    let mut rows: Vec<(String, String)> = Vec::new();
    rows.extend(
        r.regions
            .keys()
            .filter(|k| k.pack == pack)
            .map(|k| ("region".to_owned(), k.entry.to_string())),
    );
    rows.extend(
        r.localities
            .keys()
            .filter(|k| k.pack == pack)
            .map(|k| ("locality".to_owned(), k.entry.to_string())),
    );
    rows.extend(
        r.neighborhoods
            .keys()
            .filter(|k| k.pack == pack)
            .map(|k| ("neighborhood".to_owned(), k.entry.to_string())),
    );
    rows.extend(
        r.sites
            .keys()
            .filter(|k| k.pack == pack)
            .map(|k| ("site".to_owned(), k.entry.to_string())),
    );
    rows.extend(
        r.connections
            .keys()
            .filter(|k| k.pack == pack)
            .map(|k| ("connection".to_owned(), k.entry.to_string())),
    );
    rows.extend(
        r.roomgeo
            .values()
            .filter(|g| g.key.pack == pack)
            .map(|g| ("room".to_owned(), g.key.entry.to_string())),
    );
    rows.sort();
    rows
}

/// **Doc 18 cut IC14 row 48 (lead ruling L28): a staff seed survives a fold and a
/// reboot.** `@tacsim/seed tacsim.corridor@1 commit` on the production composition;
/// the module ops folded and the world rebooted from them: the content latch's row
/// for the corridor (version, digest and placed objects) and the atlas records its
/// entries made are present on the rebooted world exactly as before, the corridor
/// route still materializes, and no cross-namespace write was refused on either
/// boot (`World::refused_namespace_writes` is empty).
#[test]
fn ic14_a_staff_seed_survives_a_fold_and_reboot() {
    let mut tw =
        TestWorld::with_modules(production_roster(lane_config(EphemerisConfig::default())));
    let events = tw.run(GOD, "@tacsim/seed tacsim.corridor@1 commit");
    let seeded = tw.seen_by(&events, GOD).join("\n");
    let corridor = cid(fixture::CORRIDOR_PACK);
    let row = |tw: &TestWorld| {
        tw.world()
            .module_state::<ContentState>()
            .and_then(|c| c.latches.applied(&corridor))
            .map(|a| (a.version(), a.digest().to_hex(), a.placed()))
    };
    let before = row(&tw).unwrap_or_else(|| panic!("the corridor is latched:\n{seeded}"));
    assert_eq!(before.0, 1);
    assert!(!before.2.is_empty(), "the seed placed objects");
    let atlas_before = atlas_rows(&tw, fixture::CORRIDOR_PACK);
    assert!(!atlas_before.is_empty(), "the seed made atlas records");
    assert!(
        tw.world().refused_namespace_writes().is_empty(),
        "{:?}",
        tw.world().refused_namespace_writes()
    );
    let folded = fold_module_ops(tw.take_module_ops());
    let tw = tw
        .reboot_into(
            production_roster(lane_config(EphemerisConfig::default())),
            folded,
        )
        .expect("the reboot boots");
    assert_eq!(row(&tw), Some(before), "the latch row survived the reboot");
    assert_eq!(
        atlas_rows(&tw, fixture::CORRIDOR_PACK),
        atlas_before,
        "the atlas records survived the reboot"
    );
    assert!(
        store(&tw)
            .route_in_world(tw.world(), &cid(fixture::ROUTE))
            .is_some(),
        "the corridor route materializes after the reboot"
    );
    assert!(
        tw.world().refused_namespace_writes().is_empty(),
        "{:?}",
        tw.world().refused_namespace_writes()
    );
}

// ---------------------------------------------------------------------------
// Doc 20 cut SM.3a — the refit row and Occator's rigs (lane v10)
// ---------------------------------------------------------------------------

/// The shipped lane with `edit`, re-signed and decoded through `rules_pack_of`: the
/// refusal's text, or "accepted".
fn decoded_variant(edit: impl FnOnce(&mut serde_json::Value)) -> String {
    let mut doc: serde_json::Value = serde_json::from_str(LANE_JSON).expect("the lane is JSON");
    doc["manifest"]["digest"] = serde_json::json!(UNSIGNED);
    edit(&mut doc);
    let json = sign(&serde_json::to_string_pretty(&doc).expect("serializes"));
    match mush_content::parse_pack(&json) {
        Err(error) => error.to_string(),
        Ok(pack) => match tacsim::pack::rules_pack_of(pack) {
            Ok(_) => "accepted".to_owned(),
            Err(error) => error.to_string(),
        },
    }
}

/// **The lane carries the refit row and Occator's rigs** (doc 20 cut SM.3a; §4.3,
/// Q-20-6): the two blocks decode with the shipped numbers, and the Dray-P is
/// `refit_compatible` with the fielded Dray.
#[test]
fn sm3a_the_lane_carries_the_refit_row_and_occators_rigs() {
    let pack = lane();
    let Some(PackEntry::Port(ceres)) = pack.entry(&cid("ceres_port")) else {
        panic!("ceres_port is a port entry");
    };
    let programme = ceres.programme.as_ref().expect("the program");
    assert_eq!(
        programme.refits,
        BTreeMap::from([(cid("prospector"), cid("tacsim.unit.dray_p"))])
    );
    let vehicles = ceres.vehicles.as_ref().expect("Occator's rig pool");
    assert_eq!(vehicles.id.as_str(), "occator.rig_lease");
    assert_eq!(
        vehicles.org.as_str(),
        "occator",
        "one lessor, Occator (D17)"
    );
    assert_eq!(vehicles.unit.as_str(), "tacsim.unit.tv_prospector");
    assert_eq!(vehicles.issuer, "tacsim.registry");
    assert_eq!(vehicles.counter.as_str(), "exchange");
    assert_eq!(vehicles.shed, "Occator Vehicle Shed");
    assert_eq!(vehicles.pool, 8);
    assert_eq!(vehicles.registry_prefix, "OWP-TV-");
    assert_eq!(
        (
            vehicles.fee_major,
            vehicles.deposit_major,
            vehicles.term_ic_days
        ),
        (1_400, 5_000, 168)
    );
    assert_eq!(
        vehicles.tools,
        vec![
            cid("tacsim.tool.drill_core_mk1"),
            cid("tacsim.tool.scanner_mk1"),
            cid("tacsim.tool.battery_mk1"),
        ]
    );
    // Occator's capital is untouched: SM.5's tranche raise is lane v11's.
    let occator = ceres
        .orgs
        .iter()
        .find(|org| org.id.as_str() == "occator")
        .expect("Occator");
    assert_eq!(occator.capital_major, 50_000);
    let fielded = Catalog::build_fielded(&[], tacsim::NS).expect("the fielded content binds");
    let spec = |id: &str| fielded.specs.get(&cid(id)).expect("a fielded unit");
    assert_eq!(
        tacsim::port::hull::refit_compatible(spec("tacsim.unit.dray"), spec("tacsim.unit.dray_p")),
        Ok(())
    );
}

/// An edit to the lane's JSON.
type Edit = Box<dyn FnOnce(&mut serde_json::Value)>;

/// **A vehicles block out of bounds is refused** (doc 20 cut SM.3a; reviewer F11):
/// mutated lane JSON through `rules_pack_of`, each refused with its sentence.
#[test]
fn sm3a_a_vehicles_block_out_of_bounds_is_refused() {
    use serde_json::json;
    assert_eq!(decoded_variant(|_| {}), "accepted");
    let vehicles =
        |doc: &serde_json::Value| doc["entries"]["ceres_port"]["def"]["vehicles"].clone();
    let cases: Vec<(&str, Edit)> = vec![
        (
            "vehicles occator.rig_lease: org kasei is not one of this port's orgs",
            Box::new(|doc| doc["entries"]["ceres_port"]["def"]["vehicles"]["org"] = json!("kasei")),
        ),
        (
            "vehicles occator.rig_lease: counter `yard` is not one of this port's rooms",
            Box::new(|doc| {
                doc["entries"]["ceres_port"]["def"]["vehicles"]["counter"] = json!("yard");
            }),
        ),
        (
            "vehicles occator.rig_lease: tool tacsim.tool.laser_mk9 is not a shipped tool",
            Box::new(|doc| {
                doc["entries"]["ceres_port"]["def"]["vehicles"]["tools"][0] =
                    json!("tacsim.tool.laser_mk9");
            }),
        ),
        (
            "vehicles occator.rig_lease: pool must be 1..=64, not 0",
            Box::new(|doc| doc["entries"]["ceres_port"]["def"]["vehicles"]["pool"] = json!(0)),
        ),
        (
            "vehicles occator.rig_lease: registry_prefix must be 1..=16 bytes of [A-Z0-9-], not `owp`",
            Box::new(|doc| {
                doc["entries"]["ceres_port"]["def"]["vehicles"]["registry_prefix"] = json!("owp");
            }),
        ),
        (
            // Doc 20 cut SM.5: the sentence names the licence block too; doc 36 cut GC.7: and
            // the workshop block; doc 36 cut GC.13: and the medical block.
            "site: a site authors no orgs, rooms, program, vendors, premium or emergency, and no \
             vehicles, license, workshop or medical block; its pad is its gallery",
            Box::new(move |doc| {
                let block = vehicles(doc);
                doc["entries"]["ahuna_port"]["def"]["vehicles"] = block;
            }),
        ),
        (
            "program coop.first_captain: refit `standard` is the program's own unit and is \
             never authored",
            Box::new(|doc| {
                doc["entries"]["ceres_port"]["def"]["programme"]["refits"] =
                    json!({ "standard": "tacsim.unit.dray_p" });
            }),
        ),
        (
            "vehicles: port stickney_port also authors a vehicles block (port ceres_port's); a \
             lane has one rig lessor",
            Box::new(move |doc| {
                let mut block = vehicles(doc);
                block["id"] = json!("kasei.rig_lease");
                block["org"] = json!("kasei");
                block["counter"] = json!("exchange");
                doc["entries"]["stickney_port"]["def"]["vehicles"] = block;
            }),
        ),
        (
            "vehicles kasei.rig_lease: port stickney_port authors no program; rigs are leased \
             into the program's hulls",
            Box::new(move |doc| {
                let mut block = vehicles(doc);
                block["id"] = json!("kasei.rig_lease");
                block["org"] = json!("kasei");
                block["counter"] = json!("exchange");
                if let Some(def) = doc["entries"]["ceres_port"]["def"].as_object_mut() {
                    def.remove("vehicles");
                }
                doc["entries"]["stickney_port"]["def"]["vehicles"] = block;
            }),
        ),
    ];
    for (want, edit) in cases {
        let got = decoded_variant(edit);
        assert!(got.contains(want), "want {want:?}, got {got:?}");
    }
}

// ---------------------------------------------------------------------------
// Doc 20 cut SM.10: the claim fees, the Syndicate and Occator Rim's paper (lane v12)
// ---------------------------------------------------------------------------

/// **Lane v12 carries the fees, the Syndicate and the paper** (doc 20 cut SM.10; lead rulings 3
/// and 10): the licence block's claim fees are 2,000 and 2,000 beside the licence's own; one
/// Pallas Syndicate org (Ceres's last); Occator Rim's twelve outer blocks papered under
/// `occator_outer`, its four held blocks Occator's, none commons; the v11 shape `strip_claims`
/// rebuilds is the published v11.
#[test]
fn sm10_lane_v12_carries_the_fees_the_syndicate_and_the_paper() {
    let pack = lane();
    let Some(PackEntry::Port(ceres)) = pack.entry(&cid("ceres_port")) else {
        panic!("ceres_port is a port entry");
    };
    let licence = ceres.licence.as_ref().expect("the license block");
    assert_eq!(
        (
            licence.fee_major,
            licence.claim_stake_major,
            licence.claim_term_major
        ),
        (2_500, 2_000, 2_000)
    );
    let syndicate: Vec<_> = pack
        .entries()
        .values()
        .filter_map(|entry| match entry {
            PackEntry::Port(port) => Some(port.orgs.iter()),
            _ => None,
        })
        .flatten()
        .filter(|org| org.id.as_str() == "pallas_syndicate")
        .collect();
    assert_eq!(syndicate.len(), 1, "one Syndicate");
    assert_eq!(syndicate[0].name, "Pallas Syndicate");
    assert_eq!(syndicate[0].capital_major, 50_000);
    assert_eq!(syndicate[0].faction.as_str(), "syndicate");
    // Appended last, and doc 39 cut IN.5's Freeport Works after it (doc 48 unit EX.10's Vesta
    // Carrying Company after both).
    let tail: Vec<&str> = ceres
        .orgs
        .iter()
        .rev()
        .take(3)
        .map(|org| org.id.as_str())
        .collect();
    assert_eq!(
        tail,
        ["vesta_carriers", "freeport_works", "pallas_syndicate"],
        "appended last"
    );
    let Some(PackEntry::Port(occator)) = pack.entry(&cid("occator_port")) else {
        panic!("occator_port is a port entry");
    };
    let site = occator.site.as_ref().expect("Occator Rim");
    assert_eq!(
        site.papers
            .get(&cid("occator_outer"))
            .map(|paper| paper.bond_major),
        Some(5_000)
    );
    let mut papered = 0;
    let mut held = 0;
    for letter in tacsim::port::def::BLOCK_LETTERS {
        let terms = site.block(letter);
        let paper = site
            .blocks
            .get(letter.to_string().as_str())
            .and_then(|row| row.paper.as_ref());
        assert_ne!(terms.tenure, tacsim::port::def::Tenure::Commons, "{letter}");
        match terms.tenure {
            tacsim::port::def::Tenure::Held => {
                held += 1;
                assert!(paper.is_none(), "{letter}: a held block carries no paper");
                assert_eq!(terms.holder.map(CanonicalId::as_str), Some("occator"));
            }
            _ => {
                papered += 1;
                let paper = paper.unwrap_or_else(|| panic!("{letter} is papered"));
                assert_eq!(paper.issuer.as_str(), "pallas_syndicate");
                assert_eq!(paper.contract.as_str(), "occator_outer");
            }
        }
    }
    assert_eq!((papered, held), (12, 4));
    // The v11 shape is the published v11.
    let mut doc: serde_json::Value = serde_json::from_str(LANE_JSON).expect("the lane is JSON");
    doc["manifest"]["version"] = serde_json::json!(11);
    doc["manifest"]["digest"] = serde_json::json!(UNSIGNED);
    support::claims::strip_claims(&mut doc);
    let v11 = sign(&serde_json::to_string_pretty(&doc).expect("serializes"));
    assert_eq!(
        mush_content::parse_pack(&v11)
            .expect(
                "the v11 shape parses (its license block predates the claim fees, so only its \
                 bytes are compared)",
            )
            .manifest()
            .digest()
            .to_hex(),
        "c7239b0ae61645657e9be2bb5dab56f9041e5a608c872f15c2865efb10668744",
        "strip_claims rebuilds the published v11"
    );
}

/// **A paper on a held or a commons block is refused** (doc 20 cut SM.10): the validator names
/// the block.
#[test]
fn sm10_a_paper_on_a_held_or_commons_block_is_refused() {
    use serde_json::json;
    let paper = json!({ "issuer": "pallas_syndicate", "contract": "occator_outer" });
    let on_held = paper.clone();
    let got = decoded_variant(move |doc| {
        doc["entries"]["occator_port"]["def"]["site"]["blocks"]["F"]["paper"] = on_held;
    });
    assert!(
        got.contains("site: block F: a paper stands only over an open block"),
        "{got}"
    );
    let on_commons = paper;
    let got = decoded_variant(move |doc| {
        doc["entries"]["occator_port"]["def"]["site"]["blocks"]["A"]["tenure"] = json!("commons");
        doc["entries"]["occator_port"]["def"]["site"]["blocks"]["A"]["paper"] = on_commons;
    });
    assert!(
        got.contains("site: block A: a paper stands only over an open block"),
        "{got}"
    );
}

/// **A paper naming no row, the site's own issuer or no org is refused; a row no block names is
/// refused; a bond out of bounds is refused** (doc 20 cut SM.10).
#[test]
fn sm10_a_paper_naming_no_row_or_the_sites_own_issuer_is_refused() {
    use serde_json::json;
    let cases: Vec<(&str, Edit)> = vec![
        (
            "site: block A: paper contract nowhere is not a row of the site's papers",
            Box::new(|doc| {
                doc["entries"]["occator_port"]["def"]["site"]["blocks"]["A"]["paper"]["contract"] =
                    json!("nowhere");
            }),
        ),
        (
            "site: block A: a paper's issuer is never the site's own issuer freeport_registry",
            Box::new(|doc| {
                doc["entries"]["occator_port"]["def"]["site"]["blocks"]["A"]["paper"]["issuer"] =
                    json!("freeport_registry");
            }),
        ),
        (
            "site: block A: paper issuer nobody is not an org of any port of this pack",
            Box::new(|doc| {
                doc["entries"]["occator_port"]["def"]["site"]["blocks"]["A"]["paper"]["issuer"] =
                    json!("nobody");
            }),
        ),
        (
            "site: papers row spare is named by no block",
            Box::new(|doc| {
                doc["entries"]["occator_port"]["def"]["site"]["papers"]["spare"] =
                    json!({ "bond_major": 1 });
            }),
        ),
        (
            "site: papers row occator_outer: bond_major must be 1..=1000000, not 0",
            Box::new(|doc| {
                doc["entries"]["occator_port"]["def"]["site"]["papers"]["occator_outer"]["bond_major"] =
                    json!(0);
            }),
        ),
        (
            "license: claim_stake_major must be 1..=1000000, not 0",
            Box::new(|doc| {
                doc["entries"]["ceres_port"]["def"]["licence"]["claim_stake_major"] = json!(0);
            }),
        ),
        (
            "license: claim_term_major must be 1..=1000000, not 1000001",
            Box::new(|doc| {
                doc["entries"]["ceres_port"]["def"]["licence"]["claim_term_major"] =
                    json!(1_000_001);
            }),
        ),
    ];
    for (want, edit) in cases {
        let got = decoded_variant(edit);
        assert!(got.contains(want), "want {want:?}, got {got:?}");
    }
}

/// **Doc 50b: a pack carries one regions block** (KC.0's validation). Every read takes the first
/// block it finds, so a second one would be silently ignored; the decode refuses it instead.
#[test]
fn kc0b_a_second_regions_block_is_refused() {
    let got = decoded_variant(|doc| {
        let block = doc["entries"]["regions"].clone();
        doc["entries"]["regions_again"] = block;
    });
    assert!(got.contains("a pack carries one regions block"), "{got}");
}
