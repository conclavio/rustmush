//! **Doc 18 cut IC2 — the goods table's validator and the capacity function**
//! (doc 18 §4.3 "The validator" and "The capacity function", §4.2
//! "Compartments"; D-18-28 as replaced by R7; doc 18 §3-R corrections (3) and
//! (4) are the arithmetic).
//!
//! Every test reads the shipped `goods_table()` and the Dray's three
//! compartments as the fielded catalog holds them, through
//! `Compartment::from_stowage`. The quantities below test the limits — mass and
//! packed volume binding apart and together — and assert nothing about which
//! load is best (D-18-39: IC8's LP test derives the optimum from the posted
//! prices).

use std::collections::BTreeMap;

use crate::vertex;

use mush_core::CanonicalId;
use tacsim::definitions::content::DRAY;
use tacsim::definitions::goods::{GOODS_JSON, GOODS_PACK, goods_table};
use tacsim::definitions::{Catalog, GoodsTable, LogisticsDef, StowageDef};
use tacsim::port::capacity::{
    Admission, CapacityError, CapacityRefusal, Compartment, admits, format_m3, format_tonnes, load,
    max_more,
};

fn cid(word: &str) -> CanonicalId {
    CanonicalId::new(word).expect("a canonical id")
}

fn mass() -> CanonicalId {
    cid("si.mass_kg")
}

fn volume() -> CanonicalId {
    cid("si.volume_l")
}

fn table() -> GoodsTable {
    goods_table().expect("the shipped goods table loads")
}

/// The Dray's logistics, as the fielded catalog holds them.
fn dray() -> LogisticsDef {
    Catalog::build_fielded(&[], tacsim::NS)
        .expect("the fielded content binds")
        .specs
        .get(&cid(DRAY))
        .and_then(|spec| spec.logistics.clone())
        .expect("the Dray's logistics")
}

fn compartment(id: &str) -> Compartment {
    let logistics = dray();
    let def = logistics
        .stowage
        .get(&cid(id))
        .unwrap_or_else(|| panic!("the {id} compartment"));
    Compartment::from_stowage(&cid(id), def)
}

fn contents(rows: &[(&str, u64)]) -> BTreeMap<CanonicalId, u64> {
    rows.iter().map(|(good, qty)| (cid(good), *qty)).collect()
}

fn loaded(kg: u64, litres: u64) -> BTreeMap<CanonicalId, u64> {
    BTreeMap::from([(mass(), kg), (volume(), litres)])
}

/// The goods table with one row's JSON changed, decoded (or refused) by `load`.
fn edited(change: impl Fn(&mut serde_json::Value)) -> Result<GoodsTable, String> {
    let mut doc: serde_json::Value = serde_json::from_str(GOODS_JSON).expect("goods.json");
    change(&mut doc);
    GoodsTable::load("goods.json", &doc.to_string()).map_err(|error| error.to_string())
}

/// The row of `id` in the goods document.
fn row<'a>(doc: &'a mut serde_json::Value, id: &str) -> &'a mut serde_json::Value {
    doc.get_mut("goods")
        .and_then(serde_json::Value::as_array_mut)
        .and_then(|rows| {
            rows.iter_mut()
                .find(|row| row.get("id").and_then(serde_json::Value::as_str) == Some(id))
        })
        .unwrap_or_else(|| panic!("the {id} row"))
}

// ---------------------------------------------------------------------------
// The validator
// ---------------------------------------------------------------------------

/// **A trade good names its family** (doc 18 §4.3).
#[test]
fn ic2_goods_refuses_a_family_less_trade_row() {
    let refused = edited(|doc| row(doc, "metals")["family"] = serde_json::Value::Null)
        .expect_err("a family-less trade row is refused");
    assert!(
        refused.contains("metals: a trade good names its family"),
        "{refused}"
    );
}

/// **A bulk row without packed volume loads, and is refused against the hull**
/// (doc 18 §4.3 "The validator": every good a compartment accepts carries every
/// measure it limits).
#[test]
fn ic2_goods_refuses_a_bulk_row_without_volume() {
    let table = edited(|doc| {
        if let Some(measures) = row(doc, "volatiles")
            .get_mut("measures")
            .and_then(serde_json::Value::as_object_mut)
        {
            measures.remove("si.volume_l");
        }
    })
    .expect("a row without volume is a legal row");
    let refused = table
        .check_stowage(DRAY, &dray())
        .err()
        .map(|error| error.to_string())
        .expect("the Dray's hold limits packed volume");
    assert!(
        refused.contains(
            "volatiles is stowed in cargo, which limits si.volume_l, and declares no si.volume_l"
        ),
        "{refused}"
    );
}

/// **A row names only registered measures.**
#[test]
fn ic2_goods_refuses_an_unregistered_measure() {
    let refused = edited(|doc| {
        if let Some(measures) = row(doc, "metals")
            .get_mut("measures")
            .and_then(serde_json::Value::as_object_mut)
        {
            measures.insert("si.reefer_slots".to_owned(), serde_json::json!(1));
        }
    })
    .expect_err("an unregistered measure is refused");
    assert!(
        refused.contains("measure `si.reefer_slots` is not registered"),
        "{refused}"
    );
}

/// **The locker's two limits agree on crew-days** (doc 18 §4.3: 480 / 4 =
/// 1,200 / 10 = 120); a locker at 480 kg and 1,300 L does not.
#[test]
fn ic2_the_locker_limits_agree_on_crew_days() {
    let table = table();
    table
        .check_stowage(DRAY, &dray())
        .expect("the shipped locker agrees");
    let mut skewed = dray();
    skewed.stowage.insert(
        cid("provisions"),
        StowageDef {
            accepts: [cid("stow.provisions")].into_iter().collect(),
            limits: BTreeMap::from([(mass(), 480), (volume(), 1_300)]),
        },
    );
    let refused = table
        .check_stowage(DRAY, &skewed)
        .err()
        .map(|error| error.to_string())
        .expect("a skewed locker is refused");
    assert!(
        refused.contains(
            "compartment `provisions` holds 120 units of provisions by si.mass_kg and 130 by \
             si.volume_l; the limits agree on the unit count"
        ),
        "{refused}"
    );
}

/// **The market rows derive from the table** (lead ruling R12): six entries,
/// each one the market's own check admits, coded by the good's id, lot-
/// represented, under pack `tacsim.goods`, its baseline the reference in minor
/// units.
#[test]
fn ic2_the_catalog_rows_derive_from_the_goods_table() {
    let table = table();
    let entries = table.catalog_entries().expect("the rows derive");
    // Doc 20 cut SM.3a: and its four ores (was 8). Doc 36 cut GC.7: and its four munitions.
    // Doc 39 cut IN.1: and its thirteen parts. Doc 39 cut IN.9: and its five hull kits. Doc 41
    // cut RS.6a: and Tycho's two. Doc 47 unit CO.10b: and the wrecker's kit. Doc 48 unit PL.7:
    // and the three core modules. Doc 48 unit PL.3: and the three space munitions. Doc 48 unit
    // PL.2b: and the relay blank. Doc 53 unit CL.13b: and the decoy canister. The lode test: and
    // its 18 minerals and four finds.
    assert_eq!(
        entries.len(),
        76,
        "six rows, doc 19 cut A.8's two, doc 20 cut SM.3a's four, doc 36 cut GC.7's four and          doc 39 cut IN.1's thirteen"
    );
    for (entry, good) in entries.iter().zip(&table.goods) {
        mush_market::check_entry(entry).unwrap_or_else(|error| panic!("{}: {error:?}", good.id));
        assert_eq!(entry.catalog.code.as_str(), good.id.as_str());
        assert_eq!(entry.catalog.ruleset.as_str(), "tacsim");
        assert_eq!(entry.pack.as_str(), GOODS_PACK);
        assert_eq!(entry.definition_version, table.version);
        assert_eq!(entry.name.as_str(), good.label);
        assert_eq!(entry.representation, mush_market::Representation::Lot);
        assert!(entry.stackable);
        let reference = i64::try_from(good.reference_major).expect("in range");
        assert_eq!(
            entry.baseline.map(|amount| amount.minor()),
            Some(reference * 100),
            "{}",
            good.id
        );
        assert!(
            entry
                .tags
                .iter()
                .any(|tag| tag.as_str() == good.class.as_str())
        );
    }
}

// ---------------------------------------------------------------------------
// The capacity function
// ---------------------------------------------------------------------------

/// **Packed volume binds on ice and the fittings, mass on the dense goods**
/// (doc 18 §3-R corrections (3)/(4)): from an empty hold.
#[test]
fn ic2_volume_binds_on_ice_and_mass_on_alloys() {
    let (goods, cargo, empty) = (table(), compartment("cargo"), contents(&[]));
    let more = |good: &str| max_more(&goods, &cargo, &empty, &cid(good)).expect("a known good");
    assert_eq!(more("volatiles"), (85, vec![volume()]));
    assert_eq!(more("structural_alloys"), (100, vec![mass()]));
    assert_eq!(more("metals"), (100, vec![mass()]));
    assert_eq!(more("industrial_parts"), (52, vec![volume()]));
}

/// **86 t of water ice is refused on packed volume** (doc 18 §4.3: 120.4 m³
/// against 120 m³; 85 t fits).
#[test]
fn ic2_86_t_of_ice_is_refused_on_packed_volume() {
    let (goods, cargo) = (table(), compartment("cargo"));
    assert_eq!(
        admits(&goods, &cargo, &contents(&[]), (&cid("volatiles"), 86)),
        Admission::Refused(CapacityRefusal {
            compartment: cid("cargo"),
            bound: vec![volume()],
            fits: 85,
            room: loaded(100_000, 120_000),
        })
    );
}

/// **19 t of concentrate and 81 t of ice is refused on packed volume alone**:
/// the mass is exactly the rating and not in `bound`.
#[test]
fn ic2_19_plus_81_is_refused_on_packed_volume_alone() {
    let (goods, cargo) = (table(), compartment("cargo"));
    let aboard = contents(&[("metals", 19)]);
    let Admission::Refused(refusal) = admits(&goods, &cargo, &aboard, (&cid("volatiles"), 81))
    else {
        panic!("19 + 81 fitted");
    };
    assert_eq!(
        refusal.bound,
        vec![volume()],
        "mass at exactly 100,000 kg binds nothing"
    );
    assert_eq!(refusal.fits, 80);
    assert_eq!(refusal.room, loaded(81_000, 112_400));
}

/// **101 t of alloy stock is refused on mass** (30.3 m³; 100 t fits).
#[test]
fn ic2_101_t_of_alloys_is_refused_on_mass() {
    let (goods, cargo) = (table(), compartment("cargo"));
    let Admission::Refused(refusal) = admits(
        &goods,
        &cargo,
        &contents(&[]),
        (&cid("structural_alloys"), 101),
    ) else {
        panic!("101 t fitted");
    };
    assert_eq!(refusal.bound, vec![mass()]);
    assert_eq!(refusal.fits, 100);
}

/// **One tonne past the both-limits vertex is refused on both** (doc 18 cut IC8
/// re-derived this from data, D-18-39): with the vertex's concentrate aboard, one
/// tonne more ice than the vertex carries breaks mass and packed volume together (mass
/// first), and the vertex's own ice is where both bind.
#[test]
fn ic2_one_past_the_vertex_is_refused_on_both() {
    let (goods, cargo) = (table(), compartment("cargo"));
    let (d, b) = vertex::both_limits_vertex(&goods, &cargo, &cid("metals"), &cid("volatiles"))
        .expect("an integral vertex");
    let aboard = BTreeMap::from([(cid("metals"), d)]);
    let Admission::Refused(refusal) = admits(&goods, &cargo, &aboard, (&cid("volatiles"), b + 1))
    else {
        panic!("one past the vertex fitted");
    };
    assert_eq!(refusal.bound, vec![mass(), volume()], "mass before volume");
    assert_eq!(
        max_more(&goods, &cargo, &aboard, &cid("volatiles")).expect("a known good"),
        (b, vec![mass(), volume()])
    );
}

/// **Two loads that meet both limits exactly** are admitted at the hold's mass and
/// volume limits, after which no bulk good fits. Each is solved from the goods table
/// and the hold (`both_limits_vertex`), never typed. (Limits, not a recommended mix.)
#[test]
fn ic2_a_balanced_load_meets_both_limits_exactly() {
    let (goods, cargo) = (table(), compartment("cargo"));
    let limits = loaded(
        cargo.limits.get(&mass()).copied().expect("a mass limit"),
        cargo
            .limits
            .get(&volume())
            .copied()
            .expect("a volume limit"),
    );
    for (dense, bulky) in [
        ("metals", "volatiles"),
        ("structural_alloys", "industrial_parts"),
    ] {
        let (d, b) = vertex::both_limits_vertex(&goods, &cargo, &cid(dense), &cid(bulky))
            .expect("an integral vertex");
        let first = (dense, d);
        let second = (bulky, b);
        let aboard = contents(&[first]);
        assert_eq!(
            admits(&goods, &cargo, &aboard, (&cid(second.0), second.1)),
            Admission::Admitted(limits.clone()),
            "{first:?} + {second:?}"
        );
        let full = contents(&[first, second]);
        assert_eq!(load(&goods, &cargo, &full).expect("a load"), limits);
        for good in [
            "metals",
            "volatiles",
            "structural_alloys",
            "industrial_parts",
        ] {
            assert_eq!(
                max_more(&goods, &cargo, &full, &cid(good))
                    .expect("a known good")
                    .0,
                0,
                "{good} after {first:?} + {second:?}"
            );
        }
    }
}

/// **No more ice fits by packed volume** once 19 t of concentrate and 80 t of ice
/// are aboard (1 t of room by mass, 0.4 m³ by volume).
#[test]
fn ic2_no_more_ice_fits_by_packed_volume() {
    let (goods, cargo) = (table(), compartment("cargo"));
    let aboard = contents(&[("metals", 19)]);
    assert!(matches!(
        admits(&goods, &cargo, &aboard, (&cid("volatiles"), 80)),
        Admission::Admitted(_)
    ));
    let full = contents(&[("metals", 19), ("volatiles", 80)]);
    assert_eq!(
        max_more(&goods, &cargo, &full, &cid("volatiles")).expect("a known good"),
        (0, vec![volume()])
    );
}

/// **The tank limits mass alone; the locker binds on both at once.**
#[test]
fn ic2_the_tank_and_the_locker() {
    let goods = table();
    let (tank, locker, empty) = (
        compartment("propellant"),
        compartment("provisions"),
        contents(&[]),
    );
    assert!(matches!(
        admits(&goods, &tank, &empty, (&cid("propellant"), 80)),
        Admission::Admitted(_)
    ));
    let Admission::Refused(refusal) = admits(&goods, &tank, &empty, (&cid("propellant"), 81))
    else {
        panic!("81 t of reaction mass fitted the tank");
    };
    assert_eq!(refusal.bound, vec![mass()], "the tank limits mass only");
    assert!(matches!(
        admits(&goods, &locker, &empty, (&cid("provisions"), 120)),
        Admission::Admitted(_)
    ));
    let Admission::Refused(refusal) = admits(&goods, &locker, &empty, (&cid("provisions"), 121))
    else {
        panic!("121 crew-days fitted the locker");
    };
    assert_eq!(refusal.bound, vec![mass(), volume()]);
    assert_eq!(refusal.fits, 120);
}

/// **A malformed question is an error, never a refusal.**
#[test]
fn ic2_capacity_errors_are_not_refusals() {
    let (goods, cargo, empty) = (table(), compartment("cargo"), contents(&[]));
    assert_eq!(
        admits(&goods, &cargo, &empty, (&cid("propellant"), 1)),
        Admission::Error(CapacityError::NotAccepted {
            good: cid("propellant"),
            compartment: cid("cargo"),
        })
    );
    assert_eq!(
        admits(&goods, &cargo, &empty, (&cid("munitions"), 1)),
        Admission::Error(CapacityError::UnknownGood {
            good: cid("munitions"),
        })
    );
    let thin = edited(|doc| {
        if let Some(measures) = row(doc, "volatiles")
            .get_mut("measures")
            .and_then(serde_json::Value::as_object_mut)
        {
            measures.remove("si.volume_l");
        }
    })
    .expect("a row without volume loads");
    assert_eq!(
        admits(&thin, &cargo, &empty, (&cid("volatiles"), 1)),
        Admission::Error(CapacityError::MissingMeasure {
            good: cid("volatiles"),
            measure: volume(),
        })
    );
    assert_eq!(
        admits(&goods, &cargo, &empty, (&cid("metals"), u64::MAX)),
        Admission::Error(CapacityError::Overflow)
    );
}

/// **Cubic metres to a tenth, truncated; tonnes whole, truncated** (doc 18 §4.3
/// UI rule).
#[test]
fn ic2_the_m3_formatter_truncates() {
    assert_eq!(format_m3(120_400), "120.4");
    assert_eq!(format_m3(118_700), "118.7");
    assert_eq!(format_m3(30_399), "30.3");
    assert_eq!(format_m3(99), "0.0");
    assert_eq!(format_m3(0), "0.0");
    assert_eq!(format_tonnes(100_999), "100");
}

// ---- doc 18 cut IC8 ------------------------------------------------------------

/// The lane's port entries, from the shipped lane pack.
fn lane_ports() -> BTreeMap<String, tacsim::port::PortDef> {
    let pack = tacsim::pack::load_pack(tacsim::definitions::content::LANE_JSON)
        .expect("the shipped lane loads");
    pack.entries()
        .iter()
        .filter_map(|(id, entry)| match entry {
            tacsim::pack::PackEntry::Port(def) => Some((id.to_string(), def.clone())),
            _ => None,
        })
        .collect()
}

/// **The posted prices make the both-limits load optimal** (doc 18 cut IC8; D-18-39,
/// the LP test). For each leg the trade goods are those the origin port asks and the
/// destination port bids that stow in the hold, each worth its bid less its ask. The
/// exhaustive best whole-tonne load is unique, meets both limits exactly, is the
/// both-limits vertex of the dense and the bulky good, strictly beats every
/// single-good load, and sits inside the band where that is so: the bulky good earns
/// more a tonne, and less a litre. **No quantity of a vertex is typed in this file.**
///
/// The pairs are the ones the lane's ports list (doc 19 cut A.8): every origin
/// port's `routes` key, its destination found by venue — so a route added to a
/// port is checked with no edit here. The one listed pair declared empty is the
/// Deimos → Phobos hop (`voltaire_stickney`), which trades no hold good; every
/// other pair trades exactly two.
#[test]
fn ic8_the_posted_prices_make_the_both_limits_load_optimal() {
    let (goods, cargo) = (table(), compartment("cargo"));
    let mut ports = lane_ports();
    // Doc 20 cut SM.2: the subject is the trade graph; a mining site trades no hold good
    // and is no trade port, so the six site ports (and Ceres's routes to them) are left out.
    let site_venues: Vec<CanonicalId> = ports
        .values()
        .filter(|def| def.site.is_some())
        .map(|def| def.venue.clone())
        .collect();
    // Doc 32 cut S.1: and Urvara Reach, the 512 site.
    assert_eq!(site_venues.len(), 7, "the seven sites");
    ports.retain(|_, def| def.site.is_none());
    let site_venues = &site_venues;
    let pairs: Vec<(&str, &str)> = ports
        .iter()
        .flat_map(|(from, origin)| {
            let ports = &ports;
            origin.routes.keys().filter_map(move |venue| {
                if site_venues.contains(venue) {
                    return None;
                }
                let to = ports
                    .iter()
                    .find(|(_, def)| &def.venue == venue)
                    .map(|(id, _)| id.as_str())
                    .unwrap_or_else(|| panic!("{from} lists {venue}, which no port is"));
                Some((from.as_str(), to))
            })
        })
        .collect();
    // The two shipped pairs, the five moon pairs that carry two hold goods, and
    // the hop.
    // Doc 50 cut OP.1: and Stickney and the Isidis Concession, both ways.
    assert_eq!(pairs.len(), 10, "the listed pairs: {pairs:?}");
    let mut trading = 0;
    let mut empty = Vec::new();
    for (from, to) in pairs {
        let origin = ports.get(from).expect("the origin port");
        let destination = ports.get(to).expect("the destination port");
        let mut margins: Vec<(CanonicalId, i64)> = Vec::new();
        for ask in origin.vendors.iter().flat_map(|v| v.asks.iter()) {
            let stows = goods
                .good(&ask.good)
                .is_some_and(|row| cargo.accepts.contains(&row.stowage));
            let bid = destination
                .vendors
                .iter()
                .flat_map(|v| v.bids.iter())
                .find(|bid| bid.good == ask.good);
            if let (true, Some(bid)) = (stows, bid) {
                let margin = i64::try_from(bid.price_major).expect("fits")
                    - i64::try_from(ask.price_major).expect("fits");
                margins.push((ask.good.clone(), margin));
            }
        }
        // Doc 50 cut OP.1: the Isidis hop carries no hold good either way (its one line is the
        // tank farm's propellant bid, a tank good).
        if (from, to) == ("deimos_port", "stickney_port")
            || from == "isidis_port"
            || to == "isidis_port"
        {
            assert!(
                margins.is_empty(),
                "{from} → {to}, the hop, trades no hold good: {margins:?}"
            );
            empty.push((from, to));
            continue;
        }
        assert_eq!(
            margins.len(),
            2,
            "{from} → {to} trades two hold goods: {margins:?}"
        );
        trading += 1;
        let litres = |good: &CanonicalId| {
            goods
                .good(good)
                .and_then(|row| row.measures.get(&volume()).copied())
                .expect("a packed volume")
        };
        let tonnes = |good: &CanonicalId| {
            goods
                .good(good)
                .and_then(|row| row.measures.get(&mass()).copied())
                .expect("a mass")
        };
        let mut sorted = margins.clone();
        sorted.sort_by_key(|(good, _)| litres(good));
        let ((dense, m_dense), (bulky, m_bulky)) = (sorted[0].clone(), sorted[1].clone());
        // The band (§4.3): the bulky good earns more a tonne and less a litre.
        assert!(m_dense < m_bulky, "{from}: {m_dense} < {m_bulky}");
        assert_eq!(
            tonnes(&dense),
            tonnes(&bulky),
            "{from}: both trade a tonne a unit"
        );
        assert!(
            i128::from(m_bulky) * i128::from(litres(&dense))
                < i128::from(m_dense) * i128::from(litres(&bulky)),
            "{from}: the bulky good earns less per litre"
        );
        // The exhaustive best, and it is unique.
        let (best, value) = vertex::best_integer_load(&goods, &cargo, &margins);
        let quantity = |good: &CanonicalId| {
            best.iter()
                .find(|(g, _)| g == good)
                .map(|(_, n)| *n)
                .expect("the good is in the load")
        };
        let mut ties = 0;
        let (cap_d, cap_b) = (
            max_more(&goods, &cargo, &BTreeMap::new(), &dense)
                .expect("known")
                .0,
            max_more(&goods, &cargo, &BTreeMap::new(), &bulky)
                .expect("known")
                .0,
        );
        for d in 0..=cap_d {
            for b in 0..=cap_b {
                let load_db = BTreeMap::from([(dense.clone(), d), (bulky.clone(), b)]);
                let fits = load(&goods, &cargo, &load_db).is_ok_and(|l| {
                    l.iter()
                        .all(|(m, used)| cargo.limits.get(m).is_none_or(|limit| used <= limit))
                });
                let worth = m_dense * i64::try_from(d).expect("small")
                    + m_bulky * i64::try_from(b).expect("small");
                if fits && worth == value {
                    ties += 1;
                }
            }
        }
        assert_eq!(ties, 1, "{from}: the best whole-tonne load is unique");
        // Both limits bind exactly there.
        let full = BTreeMap::from([
            (dense.clone(), quantity(&dense)),
            (bulky.clone(), quantity(&bulky)),
        ]);
        assert_eq!(
            load(&goods, &cargo, &full).expect("a load"),
            cargo.limits.clone(),
            "{from}: both limits bind at the optimum"
        );
        // It is the both-limits vertex.
        assert_eq!(
            vertex::both_limits_vertex(&goods, &cargo, &dense, &bulky),
            Some((quantity(&dense), quantity(&bulky))),
            "{from}: the optimum is the vertex"
        );
        // It strictly beats the best single-good load.
        let single = |good: &CanonicalId, margin: i64| {
            let n = max_more(&goods, &cargo, &BTreeMap::new(), good)
                .expect("known")
                .0;
            margin * i64::try_from(n).expect("small")
        };
        assert!(
            value > single(&dense, m_dense).max(single(&bulky, m_bulky)),
            "{from}: the mixed load beats either good alone"
        );
    }
    assert_eq!(trading, 7, "seven listed pairs trade two hold goods");
    assert_eq!(
        empty,
        vec![
            ("deimos_port", "stickney_port"),
            ("isidis_port", "stickney_port"),
            ("stickney_port", "isidis_port")
        ],
        "the hop is listed"
    );
}

/// **`compartment_for` maps each good to its one compartment** (doc 18 §4.3; cut IC8):
/// the bulk goods to the hold, reaction mass to the tank, provisions to the locker; an
/// unknown good, no accepting compartment and two accepting compartments to `None`.
#[test]
fn ic8_compartment_for_maps_each_good_to_its_one_compartment() {
    let goods = table();
    let compartments: Vec<Compartment> = ["cargo", "propellant", "provisions"]
        .iter()
        .map(|id| compartment(id))
        .collect();
    let for_good = |good: &str| {
        tacsim::port::capacity::compartment_for(&goods, &compartments, &cid(good))
            .map(|c| c.id.to_string())
    };
    for good in [
        "metals",
        "volatiles",
        "structural_alloys",
        "industrial_parts",
    ] {
        assert_eq!(for_good(good).as_deref(), Some("cargo"), "{good}");
    }
    assert_eq!(for_good("propellant").as_deref(), Some("propellant"));
    assert_eq!(for_good("provisions").as_deref(), Some("provisions"));
    assert_eq!(for_good("nonesuch"), None, "an unknown good");
    let no_tank: Vec<Compartment> = compartments
        .iter()
        .filter(|c| c.id.as_str() != "propellant")
        .cloned()
        .collect();
    assert_eq!(
        tacsim::port::capacity::compartment_for(&goods, &no_tank, &cid("propellant")),
        None,
        "no compartment accepts it"
    );
    let mut twice = compartments.clone();
    twice.push(Compartment {
        id: cid("second_hold"),
        ..compartment("cargo")
    });
    assert_eq!(
        tacsim::port::capacity::compartment_for(&goods, &twice, &cid("metals")),
        None,
        "two compartments accept it"
    );
}
