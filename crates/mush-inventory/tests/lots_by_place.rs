//! **Which lots lie where** (doc 53c CL.18): the index by place gives what a walk of every lot
//! finds, after moves, deletes and a restart, and a reader is never told less because it is behind.
//! Whoever listens is told of each place whose lots a commit changed (CL.28d). The pools have an index
//! too, which says whether any goods lie in a place (CL.48a).

use std::collections::{BTreeMap, BTreeSet, HashMap};
use std::sync::{Arc, Mutex};
use std::time::Duration;

use mush_core::{
    ActionStateBootRecord, ActionTxn, CanonicalId, Ctx, GameModule, ModError, ModuleWrite,
    Registrar, SceneId, TickCadence, WorldEvent, WorldEventKind, read_count,
};
use mush_economy::{ExternalRef, VaultId};
use mush_inventory::{
    EndpointRef, Grade, InventoryError, InventoryFamilies, InventoryHandleCell, InventoryModule,
    InventoryStore, Lineage, Lot, LotCensus, LotId, LotWatch, changed_places, holds_goods,
    indexed_lots_at, lots_at,
};
use mush_testkit::TestWorld;
use serde_json::Value;
use smol_str::SmolStr;

const PLACES: [u64; 4] = [1, 2, 3, 4];

fn at(vault: u64) -> EndpointRef {
    EndpointRef(VaultId(vault))
}

/// A module that asks [`lots_at`] of every place each second, and notes the places that each commit
/// changed.
struct Asker {
    cell: InventoryHandleCell,
    told: Arc<Mutex<BTreeMap<u64, Vec<u64>>>>,
    holding: Arc<Mutex<Holding>>,
    changed: Arc<Mutex<BTreeSet<u64>>>,
}

/// Which places hold goods, and how many records it took to say so of the first.
type Holding = (BTreeSet<u64>, u64);

impl GameModule for Asker {
    fn name(&self) -> &'static str {
        "asker"
    }

    fn register(&mut self, reg: &mut Registrar<'_>) -> Result<(), ModError> {
        let families = self.cell.get().expect("inventory registers first").clone();
        let (told, holding) = (Arc::clone(&self.told), Arc::clone(&self.holding));
        let (changed, of) = (Arc::clone(&self.changed), families.clone());
        reg.subscribe(
            WorldEventKind::ActionStateChanged,
            Arc::new(move |ctx: &mut Ctx<'_>, ev: &WorldEvent| {
                let places = changed_places(ctx, &of, ev);
                let mut changed = changed.lock().expect("nobody panicked");
                changed.extend(places.into_iter().map(|place| place.vault().0));
            }),
        );
        reg.tick(
            "asker.ask",
            TickCadence::Coarse(Duration::from_secs(1)),
            Arc::new(move |ctx: &mut Ctx<'_>, _: &str, _: Option<SceneId>| {
                let mut told = told.lock().expect("nobody panicked");
                for vault in PLACES {
                    let lots = lots_at(ctx, &families, at(vault)).expect("the lots read");
                    told.insert(vault, lots.iter().map(|lot| lot.id().0).collect());
                }
                let read = ctx.hook_read_context("asker");
                let full = |vault: &u64| holds_goods(&read, at(*vault)).expect("the goods read");
                let _ = read_count::take();
                let _ = full(&1);
                let cost = read_count::take();
                *holding.lock().expect("nobody panicked") =
                    (PLACES.into_iter().filter(full).collect(), cost);
            }),
        )
    }
}

/// Keeps each place that it is told of.
#[derive(Clone, Debug, Default)]
struct Ear(Arc<Mutex<Vec<u64>>>);

impl LotWatch for Ear {
    fn lots_changed(&self, _: &mut mush_core::World, endpoint: EndpointRef) {
        let mut heard = self.0.lock().expect("nobody panicked");
        heard.push(endpoint.vault().0);
    }
}

struct Rig {
    ear: Ear,
    tw: TestWorld,
    families: InventoryFamilies,
    told: Arc<Mutex<BTreeMap<u64, Vec<u64>>>>,
    holding: Arc<Mutex<Holding>>,
    changed: Arc<Mutex<BTreeSet<u64>>>,
    /// Every typed document written, for the restart.
    typed: BTreeMap<(SmolStr, SmolStr), Value>,
}

fn boot(typed: BTreeMap<(SmolStr, SmolStr), Value>) -> Rig {
    let cell = InventoryHandleCell::default();
    let told = Arc::default();
    let holding = Arc::default();
    let changed = Arc::default();
    let ear = Ear::default();
    let inventory = InventoryModule::new()
        .with_lot_watch(Arc::new(ear.clone()))
        .with_handle_cell(Arc::clone(&cell))
        .with_quantity_delegates(["asker"]);
    let asker = Asker {
        cell: Arc::clone(&cell),
        told: Arc::clone(&told),
        holding: Arc::clone(&holding),
        changed: Arc::clone(&changed),
    };
    let mut tw = TestWorld::with_modules(vec![Box::new(inventory), Box::new(asker)]);
    let records = typed
        .iter()
        .map(|((ns, key), v)| ActionStateBootRecord::new(ns.clone(), key.clone(), v.clone()));
    tw.engine_mut()
        .hydrate_action_state(records.collect::<Vec<_>>())
        .expect("the records load");
    tw.modules_loaded(HashMap::new());
    Rig {
        ear,
        tw,
        families: cell.get().expect("registered").clone(),
        told,
        holding,
        changed,
        typed,
    }
}

impl Rig {
    /// Commit one bundle, as the world task does when `announce`, or without a word.
    fn commit(
        &mut self,
        announce: bool,
        body: impl FnOnce(&InventoryFamilies, &mut ActionTxn<'_>) -> Result<(), InventoryError>,
    ) {
        let engine = self.tw.engine_mut();
        let mut txn = engine
            .action_transaction(&self.families.pools)
            .expect("a transaction");
        body(&self.families, &mut txn).expect("the verb");
        let (ops, installation) = txn.prepare().expect("a bundle").into_parts();
        for op in ops {
            match op.op {
                ModuleWrite::JsonSet { key, value } => {
                    self.typed.insert((op.ns, key), value);
                }
                ModuleWrite::Del { key } => {
                    self.typed.remove(&(op.ns, key));
                }
                ModuleWrite::StreamAppend { .. } => {}
            }
        }
        if announce {
            let _ = self.tw.install_prepared_action_announcing(installation);
        } else {
            self.tw
                .engine_mut()
                .install_prepared_action(installation)
                .expect("installs");
        }
    }

    /// `ids` come into being at `vault`.
    fn make(&mut self, announce: bool, vault: u64, ids: impl IntoIterator<Item = u64>) {
        let ids: Vec<u64> = ids.into_iter().collect();
        self.commit(announce, |families, txn| {
            let before = txn.get(&families.lot_census, &at(vault))?.copied();
            let delta = i64::try_from(ids.len()).expect("a few");
            let after = before.unwrap_or_default().checked_move(delta)?;
            if before.is_some() {
                txn.replace(&families.lot_census, &at(vault), after)?;
            } else {
                txn.insert(&families.lot_census, &at(vault), after)?;
            }
            for id in ids {
                txn.insert(&families.lots, &LotId(id), a_lot(id, vault))?;
            }
            Ok(())
        });
    }

    /// What the index says lies at `vault`, `None` when it is behind.
    fn indexed(&self, vault: u64) -> Option<Vec<u64>> {
        let state = self.tw.engine().action_state();
        let count = state
            .get(&self.families.lot_census, &at(vault))
            .expect("the count reads")
            .map_or(0, |census: &LotCensus| census.get());
        let get = |id| state.get(&self.families.lots, &id);
        indexed_lots_at(self.tw.world(), at(vault), count, get)
            .expect("the lots read")
            .map(|lots| lots.iter().map(|lot| lot.id().0).collect())
    }

    /// What a walk of every lot finds there.
    fn walked(&self, vault: u64) -> Vec<u64> {
        let state = self.tw.engine().action_state();
        let page = state
            .scan_family(&self.families.lots, None, 1_000)
            .expect("the lots read");
        assert!(page.next_after().is_none(), "one page holds them all");
        let lots = page.entries().iter().map(|entry| entry.value());
        lots.filter(|lot| lot.endpoint() == at(vault))
            .map(|lot| lot.id().0)
            .collect()
    }

    /// Everywhere the index, a walk and what a module is told are the same.
    fn check(&mut self, when: &str) {
        self.ask();
        for vault in PLACES {
            let walked = self.walked(vault);
            assert_eq!(self.indexed(vault), Some(walked.clone()), "{when}: {vault}");
            assert_eq!(self.told(vault), walked, "{when}: told of {vault}");
        }
    }

    /// Let the asker ask once.
    fn ask(&mut self) {
        let t = self.tw.world().now() + 1;
        self.tw.set_now(t);
        let _ = self.tw.fire_due(t * 1_000);
    }

    fn told(&self, vault: u64) -> Vec<u64> {
        let told = self.told.lock().expect("nobody panicked");
        told.get(&vault).cloned().unwrap_or_default()
    }
}

/// **A commit says whose goods it changed**: a pool by its book, because the key of a pool names no
/// place, a lot where it came to, and the place that a lot left by its count of them.
#[test]
fn a_commit_names_the_places_whose_goods_it_changed() {
    let mut rig = boot(BTreeMap::new());
    let metals = CanonicalId::new("metals").expect("a good");
    let changed = |rig: &Rig| std::mem::take(&mut *rig.changed.lock().expect("nobody panicked"));
    rig.commit(true, |families, txn| {
        families.credit(txn, at(1), &metals, 30).map(|_| ())
    });
    assert_eq!(changed(&rig), [1].into(), "goods came to a pool");
    rig.commit(true, |families, txn| {
        families
            .transfer(txn, at(1), at(2), &metals, 10)
            .map(|_| ())
    });
    assert_eq!(changed(&rig), [1, 2].into(), "from pool to pool");
    rig.make(true, 3, [5]);
    assert_eq!(changed(&rig), [3].into(), "a lot was made");
    rig.commit(true, |families, txn| {
        families
            .relocate_lots(txn, &[LotId(5)], at(3), at(4))
            .map(|_| ())
    });
    assert_eq!(changed(&rig), [3, 4].into(), "it was moved");
    rig.commit(true, |families, txn| {
        families.dissolve(txn, at(4), LotId(5)).map(|_| ())
    });
    assert_eq!(changed(&rig), [4].into(), "and went into the pool there");
}

fn a_lot(id: u64, vault: u64) -> Lot {
    Lot::new(
        LotId(id),
        at(vault),
        CanonicalId::new("metals").expect("a good"),
        10,
        Grade::new(1).expect("a grade"),
        Lineage::Origin {
            source: ExternalRef {
                provider: "test".into(),
                kind: "seed".into(),
                id: id.to_string().into(),
                revision: None,
            },
        },
        0,
    )
    .expect("a lot")
}

/// **Each place that a commit touched is told of once** (doc 53c §4): the one that a lot left and the
/// one that it came to, and where a lot begins or ceases to be held. A change of a pool alone is
/// none.
#[test]
fn a_change_of_lots_is_told_with_the_places_that_it_touched() {
    let mut rig = boot(BTreeMap::new());
    let heard = |rig: &Rig| std::mem::take(&mut *rig.ear.0.lock().expect("nobody panicked"));
    rig.make(true, 1, [5, 3]);
    rig.make(true, 2, [4]);
    assert_eq!(heard(&rig), [1, 2]);
    rig.commit(true, |families, txn| {
        families
            .relocate_lots(txn, &[LotId(3), LotId(5)], at(1), at(3))
            .map(drop)
    });
    assert_eq!(heard(&rig), [1, 3]);
    rig.commit(true, |families, txn| {
        families
            .hold_lot(txn, at(3), LotId(5), "listing/7")
            .map(drop)
    });
    assert_eq!(heard(&rig), [3]);
    rig.commit(true, |families, txn| {
        families.release_lot(txn, LotId(5), "listing/7")
    });
    assert_eq!(heard(&rig), [3]);
    rig.commit(true, |families, txn| {
        families.dissolve(txn, at(3), LotId(3)).map(drop)
    });
    assert_eq!(heard(&rig), [3]);
    rig.commit(true, |families, txn| {
        let metals = CanonicalId::new("metals").expect("a good");
        families.transfer(txn, at(3), at(4), &metals, 2).map(drop)
    });
    assert_eq!(heard(&rig), [0; 0]);
}

#[test]
fn the_lots_of_a_place_are_those_a_walk_finds_after_moves_deletes_and_a_restart() {
    let mut rig = boot(BTreeMap::new());
    rig.check("empty");
    rig.make(true, 1, [5, 3, 9]);
    rig.make(true, 2, [4]);
    rig.check("made");
    rig.commit(true, |families, txn| {
        families
            .relocate_lots(txn, &[LotId(3), LotId(9)], at(1), at(3))
            .map(|_| ())
    });
    rig.check("moved");
    rig.commit(true, |families, txn| {
        families.dissolve(txn, at(2), LotId(4)).map(|_| ())
    });
    assert_eq!(rig.walked(2), Vec::<u64>::new());
    rig.check("deleted");
    rig.make(true, 2, [6]);
    let before: Vec<_> = PLACES.map(|vault| rig.walked(vault)).into();
    let mut rig = boot(rig.typed);
    let after: Vec<_> = PLACES.map(|vault| rig.walked(vault)).into();
    assert_eq!(before, after);
    rig.check("restarted");
}

/// A commit is live before the index hears of it. Until then nobody is told that a place holds what
/// left it, or that it does not hold what came: the reader walks.
#[test]
fn an_index_that_is_behind_is_never_believed() {
    let mut rig = boot(BTreeMap::new());
    rig.make(true, 1, [5, 3]);
    // As many lots as before, and one of them another.
    rig.commit(false, |families, txn| {
        families.dissolve(txn, at(1), LotId(3)).map(|_| ())
    });
    rig.make(false, 1, [7]);
    // And one that came where there was none.
    rig.make(false, 4, [8]);
    assert_eq!((rig.indexed(1), rig.indexed(4)), (None, None));
    rig.ask();
    assert_eq!((rig.told(1), rig.told(4)), (vec![5, 7], vec![8]));
    // The next boot puts the index right.
    rig.tw.modules_loaded(HashMap::new());
    rig.check("built again");
}

/// The sweep comes each minute, so it must not cost more with every lot that is made. It keeps the
/// index as it found it.
#[test]
fn a_sweep_does_not_read_the_lots() {
    let mut rig = boot(BTreeMap::new());
    rig.make(true, 1, [5, 3]);
    let sweep = |rig: &mut Rig| {
        let sweeps = |rig: &Rig| {
            let store = rig.tw.world().module_state::<InventoryStore>();
            store.expect("the store").reconciliations()
        };
        let before = sweeps(rig);
        let t = rig.tw.world().now() + 60;
        rig.tw.set_now(t);
        let _ = read_count::take();
        let _ = rig.tw.fire_due(t * 1_000);
        let read = read_count::take();
        assert_eq!(sweeps(rig), before + 1);
        read
    };
    let few = sweep(&mut rig);
    rig.make(true, 7, 100..500);
    assert_eq!(sweep(&mut rig), few);
    assert_eq!(rig.indexed(7).map(|lots| lots.len()), Some(400));
    rig.check("after a sweep");
}

/// **Whether goods lie in a place** is told by its lots and its pools, by the index: after moves, after
/// a restart, and when a commit was not announced. An emptied pool holds nothing, and what lies
/// elsewhere costs nothing.
#[test]
fn a_place_holds_goods_while_a_lot_or_a_pool_in_it_is_not_empty() {
    let mut rig = boot(BTreeMap::new());
    let good = |n: u64| CanonicalId::new(format!("good_{n}")).expect("a good");
    let ask = |rig: &mut Rig| {
        rig.ask();
        rig.holding.lock().expect("nobody panicked").clone()
    };
    assert_eq!(ask(&mut rig).0, [].into());
    rig.commit(true, |families, txn| {
        families.credit(txn, at(1), &good(1), 30).map(drop)
    });
    rig.make(true, 3, [5]);
    assert_eq!(ask(&mut rig).0, [1, 3].into());
    rig.commit(true, |families, txn| {
        families.transfer(txn, at(1), at(2), &good(1), 30).map(drop)
    });
    let (full, cost) = ask(&mut rig);
    assert_eq!(full, [2, 3].into(), "the pool at 1 is empty");
    for place in 100..160 {
        rig.commit(true, |families, txn| {
            families.credit(txn, at(place), &good(1), 1).map(drop)
        });
    }
    let after = ask(&mut rig);
    assert_eq!(
        after,
        (full.clone(), cost),
        "it reads what lies there alone"
    );

    let mut rig = boot(rig.typed);
    assert_eq!(ask(&mut rig), after, "restarted");
    // The index hears of no commit from here on, and is not believed.
    rig.commit(false, |families, txn| {
        families.credit(txn, at(1), &good(2), 1).map(drop)
    });
    let (full, walked) = ask(&mut rig);
    assert_eq!(full, [1, 2, 3].into());
    assert!(walked > cost + 60, "{walked} records and not {cost}");
}

/// What lies elsewhere costs a reader nothing.
#[test]
fn a_place_is_read_without_the_lots_of_the_others() {
    let mut rig = boot(BTreeMap::new());
    rig.make(true, 1, [5, 3]);
    let read = |rig: &Rig| {
        let _ = read_count::take();
        assert_eq!(rig.indexed(1), Some(vec![3, 5]));
        read_count::take()
    };
    let alone = read(&rig);
    rig.make(true, 2, 100..500);
    assert_eq!(read(&rig), alone);
}
