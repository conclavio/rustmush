//! **Doc 18 cut IC6 acceptance — the Co-op programme and boarding** (doc 18
//! §4.1, §4.2 "The airlock and the berth" and "Compartments", §4.7; D-18-6,
//! D-18-21, D-18-23, D-18-24, D-18-25, D-18-34, D-18-39; 18a §1.3 C01/C05 and
//! §3; lead rulings L1–L21 of the IC6 brief).
//!
//! A pilot at the Registry & Co-op Desk types `+coop/enrol Salt Moth` and, in
//! one command and one batch, becomes a First Captain: an account opened by
//! Ceres Clearing, the Trust's lowest-id free Dray leased (1 minor on the
//! Manual clock), the stake posted by the Trust keyed by the lease, the hold
//! vault on the hull's stowage, the hull renamed with its mark kept, and one
//! enrolment document per gateway account, ever. The operate gate is the live
//! lease: a staff cancel revokes the charter and every verb reads it. The
//! tenant boards from the gallery where the hull is cradled and leaves by the
//! airlock while docked; the hull rooms' `look` names the hull and the port and
//! reads the hold's pools at look time.
//!
//! Composed on the composition root (`server_modules_with_tacsim` and the
//! wired test-world layer; `Roster::bare`, no sheet, so a spawned player types
//! and walks). No test here asserts a passage duration (D-18-50).

use std::collections::{BTreeMap, HashMap};

use crate::vertex;
use std::sync::{Arc, Mutex};

use mush_core::{
    AccountId, AccountIdentity, ActionStateBootRecord, Audience, CanonicalId, GOD, LIMBO,
    ModuleWrite, ObjId,
};
use mush_economy::{
    ContractId, ContractState, CustodyRef, Deliverable, EconomicClock, EconomyConfig, EconomyStore,
    Encumbrance, EscalationSubject, ObligationCause, ObligationStatus,
};
use mush_inventory::{EndpointRef, Grade, InventoryHandles, LotId};
use mush_org::{OrgId, PrincipalId};
use mush_proto::OutputEvent;
use mush_testkit::{TestWorld, fold_module_ops_into};
use smol_str::SmolStr;
use tacsim::definitions::content::{LANE_JSON, LANE_PACK};
use tacsim::pack::{PackEntry, load_pack};
use tacsim::port::apply::room_by_key;
use tacsim::port::coop::{
    BAD_NAME, BOOKS_UNREADABLE, CHARTER_NOT_IN_FORCE, ENROLLED_ONCE, EndCause, EnrolmentState,
    EnrolmentStatus, FAILED, NAME_TAKEN, NAME_USAGE, NO_ACCOUNT_MATCH, NO_CAPITAL, NO_HULL,
    NOT_OPEN, RECHARTER_HINT, RECHARTER_WAIT, RECHARTERED_TERMS, enrol_gate, enrolment_key,
    stake_key,
};
use tacsim::port::{HullRow, PortDef, PortMap, PortMapState, readiness, room_key};
use tacsim::port_tick::pending_notices;
use tacsim::{TacsimConfig, TacsimStore};

// ---------------------------------------------------------------------------
// The rig (hulls.rs's, one file-local copy)
// ---------------------------------------------------------------------------

fn cid(word: &str) -> CanonicalId {
    CanonicalId::new(word).expect("a canonical id")
}

fn lane_id() -> CanonicalId {
    cid(LANE_PACK)
}

/// How a test roster is composed.
#[derive(Clone)]
struct Roster {
    /// The test world's layer (`tacsim_test_world_module_wired`), or the
    /// production one (`tacsim_module_wired`).
    test_world: bool,
    /// `[tacsim].enabled`.
    enabled: bool,
    /// Compose the test-only [`Latch`] (the whole-economy freeze seam).
    freezable: bool,
}

impl Roster {
    /// No sheet, the test world's layer.
    fn bare() -> Roster {
        Roster {
            test_world: true,
            enabled: true,
            freezable: false,
        }
    }

    /// No sheet, the production layer (the rate refusal).
    fn bare_real() -> Roster {
        Roster {
            test_world: false,
            enabled: true,
            freezable: false,
        }
    }

    /// The same roster with the layer switched off by config.
    fn disabled(mut self) -> Roster {
        self.enabled = false;
        self
    }

    /// The same roster with the test-only freeze seam.
    fn freezable(mut self) -> Roster {
        self.freezable = true;
        self
    }

    fn modules(&self) -> Vec<Box<dyn mush_core::GameModule>> {
        use tacsim::composition as comp;

        let game = tacsim::GameEconomyConfig::default();
        let cfg = TacsimConfig {
            enabled: self.enabled,
            ..TacsimConfig::default()
        };
        let (mut mods, inventory) = comp::domain_modules_with_economy(
            EconomyConfig::default(),
            mush_atlas::AtlasConfig::default(),
            &game,
        );
        mods.push(comp::npc_module(comp::npc_agent_adapter()));
        if self.test_world {
            mods.push(comp::tacsim_test_world_module_wired(cfg, true, inventory));
        } else {
            mods.push(comp::tacsim_module_wired(cfg, true, inventory));
        }
        mods.push(comp::content_module_with(true, true).expect("the content module composes"));
        if self.freezable {
            mods.push(Box::new(Latch));
        }
        mods
    }
}

/// A test-only module carrying the seam `e4c` and `e7c9` use for the same job:
/// the whole-economy latch has a staff CLEAR (`@econ/unfreeze`) and no staff
/// set, so this drives it the way boot's recovery pass does. It impersonates no
/// production module.
#[derive(Default)]
struct Latch;

impl mush_core::GameModule for Latch {
    fn name(&self) -> &'static str {
        "tacsim_test_latch"
    }
    fn register(
        &mut self,
        reg: &mut mush_core::module::Registrar<'_>,
    ) -> Result<(), mush_core::module::ModError> {
        reg.classify_commands(mush_core::CommandCompatibility::LegacyPostImage);
        reg.command(
            mush_core::CommandSpec {
                name: "@econfreeze".into(),
                shape: mush_core::ArgShape::Raw,
                help: "test: set the whole-economy latch".into(),
                ..mush_core::CommandSpec::default()
            },
            Arc::new(
                |ctx: &mut mush_core::Ctx<'_>| -> Result<(), mush_core::CmdError> {
                    mush_economy::set_economy_frozen(ctx, true);
                    Ok(())
                },
            ),
        )?;
        Ok(())
    }
}

/// A fixed gateway-account oracle (`match_lifecycle.rs`'s precedent).
#[derive(Default)]
struct MapOracle(Mutex<BTreeMap<ObjId, AccountId>>);

impl AccountIdentity for MapOracle {
    fn account_of(&self, character: ObjId) -> Option<AccountId> {
        self.0.lock().ok()?.get(&character).copied()
    }
}

/// A booted world and its oracle.
struct Rig {
    tw: TestWorld,
    oracle: Arc<MapOracle>,
    roster: Roster,
    /// The cumulative store: every module write since the first boot, folded
    /// the way the store folds them.
    store: HashMap<SmolStr, mush_core::ModuleBootData>,
    /// The typed-state documents the seeded pools wrote (`(ns, key)` → value),
    /// hydrated into the engine after a reboot as the server's boot does.
    typed: BTreeMap<(SmolStr, SmolStr), serde_json::Value>,
    /// The number that `panel.changed` last gave each player for `port.finance/coop`.
    coop_heard: BTreeMap<ObjId, u64>,
}

fn no_refused_writes(tw: &TestWorld) {
    let refused = tw.world().refused_namespace_writes();
    assert!(refused.is_empty(), "refused namespace writes: {refused:?}");
}

fn install_oracle(tw: &mut TestWorld, oracle: &Arc<MapOracle>) {
    *tw.world_mut()
        .module_state_mut::<mush_sim::AccountOracle>()
        .expect("the simulation is composed") = mush_sim::AccountOracle::new(oracle.clone());
}

/// Boot `roster` without settling the capital.
fn boot_unsettled(roster: Roster) -> Rig {
    let mut tw = TestWorld::with_modules(roster.modules());
    with_offer_keys(&mut tw);
    no_refused_writes(&tw);
    let oracle = Arc::new(MapOracle::default());
    install_oracle(&mut tw, &oracle);
    Rig {
        tw,
        oracle,
        roster,
        store: HashMap::new(),
        typed: BTreeMap::new(),
        coop_heard: BTreeMap::new(),
    }
}

/// One economy sweep `secs` on (`ports.rs`'s).
fn sweep(tw: &mut TestWorld, secs: i64) {
    let t = tw.world().now().saturating_add(secs);
    tw.set_now(t);
    let _ = tw.fire_due(t.saturating_mul(1000));
}

/// Boot `roster` and sweep once so the capital settles; the desk is open.
fn boot(roster: Roster) -> Rig {
    let mut rig = boot_unsettled(roster);
    sweep(&mut rig.tw, 120);
    assert!(
        enrol_gate(&readiness(rig.tw.world())).is_ok(),
        "the desk is not open after the first sweep:\n{}",
        readiness(rig.tw.world()).render().join("\n")
    );
    // Doc 18 cut IC8: the gate also reads the ports' stock (Pools, Listings and
    // MarketFacts, `readiness_in`), so the port tick is fired and landed until the
    // stock clerks have seeded and listed every ask.
    ensure_stocked(&mut rig);
    rig
}

/// Fold every write since boot and reboot `rig` into its roster (or
/// `roster`), re-installing the oracle.
fn reboot_with(
    rig: Rig,
    roster: Roster,
    edit: impl FnOnce(&mut HashMap<SmolStr, mush_core::ModuleBootData>),
) -> Rig {
    let Rig {
        mut tw,
        oracle,
        mut store,
        typed,
        ..
    } = rig;
    fold_module_ops_into(&mut store, tw.take_module_ops());
    edit(&mut store);
    let mut tw = tw
        .reboot_into(roster.modules(), store.clone())
        .expect("the reboot boots");
    no_refused_writes(&tw);
    tw.engine_mut()
        .hydrate_action_state(
            typed
                .iter()
                .map(|((ns, key), value)| {
                    ActionStateBootRecord::new(ns.clone(), key.clone(), value.clone())
                })
                .collect::<Vec<_>>(),
        )
        .expect("the typed state hydrates");
    with_offer_keys(&mut tw);
    install_oracle(&mut tw, &oracle);
    Rig {
        tw,
        oracle,
        roster,
        store,
        typed,
        coop_heard: BTreeMap::new(),
    }
}

fn said(tw: &TestWorld, events: &[(Audience, OutputEvent)], who: ObjId) -> String {
    tw.seen_by(events, who).join("\n")
}

fn run(tw: &mut TestWorld, who: ObjId, line: &str) -> String {
    let events = tw.run(who, line);
    said(tw, &events, who)
}

fn store(tw: &TestWorld) -> &TacsimStore {
    tw.world()
        .module_state::<TacsimStore>()
        .expect("tacsim state")
}

fn economy(tw: &TestWorld) -> &EconomyStore {
    tw.world()
        .module_state::<EconomyStore>()
        .expect("economy state")
}

fn port_map(tw: &TestWorld, entry: &str) -> PortMap {
    match store(tw).port_map(&lane_id(), &cid(entry)) {
        PortMapState::Present(map) => map.clone(),
        other => panic!("{entry}'s map: {other:?}"),
    }
}

fn ceres_map(tw: &TestWorld) -> PortMap {
    port_map(tw, "ceres_port")
}

fn port_def(entry: &str) -> PortDef {
    let pack = load_pack(LANE_JSON).expect("the lane verifies");
    match pack.entry(&cid(entry)) {
        Some(PackEntry::Port(def)) => def.clone(),
        other => panic!("{entry} is a port entry: {other:?}"),
    }
}

/// A station room by its pack-local name, in `entry`'s area.
fn station_room(tw: &TestWorld, entry: &str, local: &str) -> ObjId {
    let def = port_def(entry);
    let key = room_key(&def.area, &format!("{}.{local}", def.area)).expect("a room key");
    room_by_key(tw.world(), &key).expect("the room is on this world")
}

fn c01(tw: &TestWorld) -> ObjId {
    station_room(tw, "ceres_port", "room.c01_berth_gallery")
}

fn c03(tw: &TestWorld) -> ObjId {
    station_room(tw, "ceres_port", "room.c03_arrivals")
}

fn c05(tw: &TestWorld) -> ObjId {
    station_room(tw, "ceres_port", "room.c05_registry")
}

fn p01(tw: &TestWorld) -> ObjId {
    station_room(tw, "stickney_port", "room.p01_berth_gallery")
}

fn hull_rooms(row: &HullRow) -> BTreeMap<&str, ObjId> {
    row.rooms
        .iter()
        .map(|(id, obj)| (id.as_str(), ObjId(*obj)))
        .collect()
}

fn location(tw: &TestWorld, obj: ObjId) -> Option<ObjId> {
    tw.world().get(obj).and_then(|o| o.location)
}

fn name(tw: &TestWorld, obj: ObjId) -> String {
    tw.world()
        .get(obj)
        .map(|o| o.name.clone())
        .expect("an object")
}

fn attr_text(tw: &TestWorld, obj: ObjId, attr: &str) -> Option<String> {
    tw.world()
        .attr(obj, attr)
        .and_then(|a| a.as_text().map(str::to_owned))
}

/// A gateway account.
fn account(name: &str, seed: i64) -> AccountId {
    AccountId::mint(name, seed).expect("an account id")
}

/// `@teleport` (as GOD) `who` to `room`.
fn teleport(tw: &mut TestWorld, who: ObjId, room: ObjId) {
    let _ = run(tw, GOD, &format!("@teleport #{}=#{}", who.0, room.0));
    assert_eq!(location(tw, who), Some(room), "the teleport landed");
}

/// A pilot on `account`, standing at the Registry & Co-op Desk.
fn pilot_on(rig: &mut Rig, who: &str, account: AccountId) -> ObjId {
    let pilot = rig.tw.spawn_player(who);
    if let Ok(mut map) = rig.oracle.0.lock() {
        map.insert(pilot, account);
    }
    let desk = c05(&rig.tw);
    teleport(&mut rig.tw, pilot, desk);
    pilot
}

/// A pilot on an account of their own (`{who}Acct`, `seed`).
fn pilot(rig: &mut Rig, who: &str, seed: i64) -> ObjId {
    pilot_on(rig, who, account(&format!("{who}Acct"), seed))
}

/// The Trust's programme account.
fn trust_account(tw: &TestWorld) -> mush_economy::AccountId {
    let def = port_def("ceres_port");
    let org = def.programme.expect("a program").org;
    mush_economy::AccountId(
        ceres_map(tw).orgs[&org]
            .account
            .expect("the Trust has an account"),
    )
}

fn trust(tw: &TestWorld) -> PrincipalId {
    let def = port_def("ceres_port");
    let org = def.programme.expect("a program").org;
    PrincipalId::Organization(OrgId(ceres_map(tw).orgs[&org].org))
}

fn balance(tw: &TestWorld, account: mush_economy::AccountId) -> i64 {
    economy(tw)
        .snapshot()
        .account(account)
        .expect("the account")
        .posted_balance
        .minor()
}

/// The pilot's own tacsim.credit account.
fn own_account(tw: &TestWorld, pilot: ObjId) -> Option<mush_economy::AccountId> {
    tacsim::port::credit::own_account(tw.world(), pilot).map(|a| a.id)
}

/// What one enrolment wrote, counted.
#[derive(Debug, PartialEq, Eq)]
struct Counts {
    contracts: usize,
    accounts: usize,
    vaults: usize,
    transactions: usize,
    enrolments: usize,
}

fn counts(tw: &TestWorld) -> Counts {
    let snap = economy(tw).snapshot();
    Counts {
        contracts: snap.contracts().count(),
        accounts: snap.accounts().count(),
        vaults: snap.vaults().count(),
        transactions: economy(tw).transactions().count(),
        enrolments: store(tw).enrolments().count(),
    }
}

/// The pilot's live lease.
fn lease_of(tw: &TestWorld, pilot: ObjId) -> ContractId {
    tacsim::port::live_charter(tw.world(), pilot)
        .expect("a live charter")
        .contract
}

/// Enrol `pilot` (at the desk) as `ship`; the reply. (The desk opens only once the
/// ports' stock is seeded and listed — doc 18 cut IC8 — which [`boot`] sees to.)
fn enrol(rig: &mut Rig, pilot: ObjId, ship: &str) -> String {
    run(&mut rig.tw, pilot, &format!("+coop/enroll {ship}"))
}

/// A fresh request/commit token per landing, across every test in the process.
fn next_token() -> [u8; 16] {
    static NEXT: std::sync::atomic::AtomicU32 = std::sync::atomic::AtomicU32::new(1);
    let n = NEXT.fetch_add(1, std::sync::atomic::Ordering::Relaxed);
    let mut bytes = [0xc0_u8; 16];
    bytes[..4].copy_from_slice(&n.to_be_bytes());
    bytes
}

/// Drive one queued submission the way the world task does (`port_tick.rs`'s
/// `land_one`), keeping its typed post-images for a later reboot.
fn land_typed(rig: &mut Rig, submit: &mush_core::AuthoritativeSubmit) -> Result<(), String> {
    use mush_core::{
        CommitToken, IdempotencyKey, IdempotencyScope, OfferExecutionContext, OfferSubmission,
        RequestUid, ScopedIdempotencyKey,
    };
    let token = next_token();
    let tw = &mut rig.tw;
    let (action, resolved) = {
        let engine = tw.engine();
        let query = engine
            .legal_action_query(
                mush_core::PrincipalId::Object { id: submit.actor },
                submit.actor,
                submit.subject.clone(),
            )
            .map_err(|error| error.to_string())?;
        let offers = engine
            .project_legal_actions(&query)
            .map_err(|error| error.to_string())?;
        let projected = offers
            .projected_for_action(&submit.action)
            .ok_or_else(|| "that action is not currently offered".to_owned())?;
        let submission = OfferSubmission {
            offer: projected.offer(),
            subject: projected.subject().clone(),
            targets: Vec::new(),
            parameters: submit.parameters.clone(),
        };
        let execution = OfferExecutionContext {
            request: RequestUid::from_bytes(token),
            principal: mush_core::PrincipalId::Object { id: submit.actor },
            actor: submit.actor,
            idempotency: ScopedIdempotencyKey::new(
                IdempotencyScope {
                    principal: mush_core::PrincipalId::Object { id: submit.actor },
                    owner: submit.action.key().owner.clone(),
                    namespace: CanonicalId::new(submit.action.key().id.as_str())
                        .map_err(|_| "namespace".to_owned())?,
                },
                1,
                IdempotencyKey::Request(RequestUid::from_bytes(token)),
            ),
            viewer_scope: query.viewer_scope(),
            now: None,
        };
        let resolved = engine
            .resolve_legal_action(&offers, execution, submission)
            .map_err(|error| format!("{error:?}"))?;
        let (action, resolved, _guards) = resolved.into_authoritative_parts();
        (action, resolved)
    };
    let (prepared, _) = tw
        .engine_mut()
        .prepare_registered_resolved_authoritative_action(
            &action,
            &resolved,
            CommitToken::from_bytes(token),
        )
        .map_err(|error| format!("{error:?}"))?;
    let (ops, install) = prepared.into_parts();
    tw.engine_mut()
        .install_prepared_action(install)
        .map_err(|error| format!("{error:?}"))?;
    for op in ops {
        match op.op {
            ModuleWrite::JsonSet { key, value } => {
                rig.typed.insert((op.ns, key), value);
            }
            ModuleWrite::Del { key } => {
                rig.typed.remove(&(op.ns, key));
            }
            ModuleWrite::StreamAppend { .. } => {}
        }
    }
    Ok(())
}

/// The commerce lines of `@tacsim/port status` (doc 18 cut IC8): every Pools,
/// Listings and MarketFacts line — and, since cut IC10, the InventoryFacts line —
/// with whether it reads `[ready]`.
fn commerce_ready(tw: &mut TestWorld) -> (bool, String) {
    let out = run(tw, GOD, "@tacsim/port status");
    let gated: Vec<&str> = out
        .lines()
        // Doc 18 cut IC12: the gate is every report line but the sky (D-18-50).
        // doc 20 SM.1: the geology line is reported and never gated
        .filter(|line| {
            line.ends_with(']') && !line.starts_with("sky: ") && !line.starts_with("geology: ")
        })
        .collect();
    let ready = !gated.is_empty() && gated.iter().all(|line| line.ends_with("[ready]"));
    (ready, out)
}

/// Fires a rig waits for every port to read ready (doc 48 unit PL.5: lane v39's two Stickney
/// stock rows and asks put the yard past forty).
const STOCK_FIRES: usize = 60;

/// **Fire and land the port tick until the gate's commerce lines are ready**
/// (doc 18 cut IC8): the stock clerks mint, dissolve and list, one step a fire.
/// Bounded; panics with the last report.
fn ensure_stocked(rig: &mut Rig) {
    for _ in 0..STOCK_FIRES {
        let (ready, _) = commerce_ready(&mut rig.tw);
        if ready {
            return;
        }
        let t = rig.tw.world().now().saturating_add(6);
        rig.tw.set_now(t);
        let _ = rig.tw.fire_due(t.saturating_mul(1_000));
        let mut queued = Vec::new();
        while let Some(submit) = rig.tw.engine_mut().take_authoritative_submit() {
            let owner = submit.action.key().owner.as_str();
            if owner == tacsim::NS || owner == "inventory" {
                assert_ne!(submit.actor, GOD, "GOD never submits from the port tick");
                queued.push(*submit);
            }
        }
        for submit in &queued {
            land_typed(rig, submit).expect("a port-tick submission lands");
        }
    }
    let (_, out) = commerce_ready(&mut rig.tw);
    panic!("the ports were not stocked within {STOCK_FIRES} fires:\n{out}");
}

/// Seed `qty` of `good` into `vault`'s pool through `lot` (`port_tick.rs`'s
/// mint-origin-then-dissolve, the lot a parameter).
fn seed_pool(rig: &mut Rig, vault: mush_economy::VaultId, good: &str, qty: u64, lot: LotId) {
    let endpoint = EndpointRef(vault);
    let good = cid(good);
    let tw = &mut rig.tw;
    let families = tw
        .world()
        .module_state::<InventoryHandles>()
        .expect("inventory handles")
        .0
        .clone();
    for step in 0..2 {
        let engine = tw.engine_mut();
        let prepared = {
            let mut txn = engine
                .action_transaction(&families.pools)
                .expect("inventory transaction");
            if step == 0 {
                families
                    .mint_origin(
                        &mut txn,
                        endpoint,
                        &good,
                        qty,
                        Grade::new(2).expect("grade"),
                        mush_economy::ExternalRef {
                            provider: "test".into(),
                            kind: "seed".into(),
                            id: lot.0.to_string().into(),
                            revision: None,
                        },
                        lot,
                    )
                    .map(|_| ())
                    .expect("seed mints one origin lot");
            } else {
                families
                    .dissolve(&mut txn, endpoint, lot)
                    .map(|_| ())
                    .expect("the seed lot dissolves");
            }
            txn.prepare().expect("prepares")
        };
        let (ops, install) = prepared.into_parts();
        engine.install_prepared_action(install).expect("installs");
        // The typed post-images a server would persist and hydrate at boot.
        for op in ops {
            match op.op {
                ModuleWrite::JsonSet { key, value } => {
                    rig.typed.insert((op.ns, key), value);
                }
                ModuleWrite::Del { key } => {
                    rig.typed.remove(&(op.ns, key));
                }
                ModuleWrite::StreamAppend { .. } => {}
            }
        }
    }
}

/// The hold vault on a row's stowage.
fn hold_vault(tw: &TestWorld, row: &HullRow) -> mush_economy::VaultId {
    let stowage = hull_rooms(row)["stowage"];
    economy(tw)
        .snapshot()
        .vault_by_backing(&CustodyRef::SpatialInterior(stowage))
        .expect("the hold vault")
        .id
}

/// The Dray's cargo hold and the goods table, as the capacity function reads them.
fn cargo_and_goods() -> (
    tacsim::port::capacity::Compartment,
    tacsim::definitions::GoodsTable,
) {
    let goods = tacsim::definitions::goods::goods_table().expect("the goods table");
    let pack = load_pack(tacsim::definitions::content::DRAY_JSON).expect("the Dray pack");
    let Some(PackEntry::Unit(spec)) = pack.entry(&cid(tacsim::definitions::content::DRAY)) else {
        panic!("the Dray unit");
    };
    let logistics = spec.logistics.as_ref().expect("the Dray's logistics");
    let cargo = cid("cargo");
    let def = logistics.stowage.get(&cargo).expect("the cargo hold");
    (
        tacsim::port::capacity::Compartment::from_stowage(&cargo, def),
        goods,
    )
}

/// The outbound load of lens 7 (doc 18 cut IC8 re-derived it, D-18-39): the
/// metals/ice load at both of the hold's limits, solved from the goods table, never
/// typed — and 53 t propellant, 19 crew-days of provisions (the flip law since doc 19
/// cut A.2; 42 t and 21 crew-days in the slice).
fn outbound() -> (u64, u64) {
    let (cargo, goods) = cargo_and_goods();
    vertex::both_limits_vertex(&goods, &cargo, &cid("metals"), &cid("volatiles"))
        .expect("an integral vertex")
}

fn seed_outbound(rig: &mut Rig, row: &HullRow) {
    let vault = hold_vault(&rig.tw, row);
    let (metals, ice) = outbound();
    seed_pool(rig, vault, "metals", metals, LotId(1));
    seed_pool(rig, vault, "volatiles", ice, LotId(2));
    seed_pool(rig, vault, "propellant", 53, LotId(3));
    seed_pool(rig, vault, "provisions", 19, LotId(4));
}

/// `{t} t · {m³} m³` for `qty` tonnes of `good`.
fn cell(good: &str, qty: u64) -> String {
    let (_, goods) = cargo_and_goods();
    let litres = goods
        .good(&cid(good))
        .and_then(|row| row.measures.get(&cid("si.volume_l")).copied())
        .expect("a packed volume");
    format!(
        "{qty} t · {} m³",
        tacsim::port::capacity::format_m3(qty * litres)
    )
}

/// The hold's load cells over the outbound load, `indent` before each line.
fn load_cells(indent: &str) -> Vec<String> {
    let (metals, ice) = outbound();
    vec![
        format!("{indent}metal concentrate: {}", cell("metals", metals)),
        format!("{indent}water ice: {}", cell("volatiles", ice)),
        format!("{indent}structural alloy stock: 0 t · 0.0 m³"),
        format!("{indent}yard fittings, crated: 0 t · 0.0 m³"),
        // Doc 19 cut A.8: the moon goods, two more zero cells.
        format!("{indent}instrument boards, crated: 0 t · 0.0 m³"),
        format!("{indent}carbon billet, pressed: 0 t · 0.0 m³"),
        // Doc 36 cut GC.7: the munitions, four more zero cells.
        format!("{indent}30 mm AP rounds: 0 t · 0.0 m³"),
        format!("{indent}7.62 mm ball, boxed: 0 t · 0.0 m³"),
        format!("{indent}105 mm HE rounds: 0 t · 0.0 m³"),
        format!("{indent}anti-armor missiles, canistered: 0 t · 0.0 m³"),
        // Doc 48 unit PL.3: the space munitions, three more zero cells.
        format!("{indent}space torpedoes, canistered: 0 t · 0.0 m³"),
        format!("{indent}spinal gun rounds: 0 t · 0.0 m³"),
        format!("{indent}point-defense rounds, boxed: 0 t · 0.0 m³"),
        // Doc 53 unit CL.13b: the decoy canister.
        format!("{indent}decoy canister, crated: 0 t · 0.0 m³"),
        format!("{indent}TOTAL: 100 t · 120.0 m³"),
        format!("{indent}LIMIT: 100 t · 120 m³"),
        format!("{indent}FULL: mass and packed volume"),
    ]
}

/// The Cargo Hold's gauge block.
fn load_cells_block() -> Vec<String> {
    let mut out = vec!["Load cells:".to_owned()];
    out.extend(load_cells("  "));
    out
}

/// The passage's and the bridge's summary body.
fn summary_body() -> Vec<String> {
    let (metals, ice) = outbound();
    vec![
        format!(
            "  HOLD {metals} t metal concentrate, {ice} t water ice; 100/100 t · 120.0/120 m³ · \
             FULL: mass and packed volume"
        ),
        "  TANKAGE 53/80 t".to_owned(),
        "  STORES 19/120 crew-days".to_owned(),
    ]
}

/// `out` contains `block`, line for line, contiguously.
fn has_block(out: &str, block: &[&str]) -> bool {
    out.contains(&block.join("\n"))
}

/// A fresh rig with one enrolled pilot (`Pilot`, *Salt Moth*, FPC-D-0401).
fn enrolled() -> (Rig, ObjId) {
    let mut rig = boot(Roster::bare());
    let who = pilot(&mut rig, "Pilot", 1);
    let out = enrol(&mut rig, who, "Salt Moth");
    assert!(out.contains("now the Salt Moth"), "{out}");
    (rig, who)
}

// ---------------------------------------------------------------------------
// 1. Enrol once
// ---------------------------------------------------------------------------

#[test]
fn ic6_enrol_once_opens_the_account_charters_stakes_and_names_the_hull() {
    let mut rig = boot(Roster::bare());
    let trust_acct = trust_account(&rig.tw);
    let trust_before = balance(&rig.tw, trust_acct);
    assert_eq!(
        trust_before, 50_000_000,
        "the Trust holds its 250,000.00cr and its 250,000.00cr raise (doc 39 cut IN.10)"
    );
    let who = pilot(&mut rig, "Pilot", 1);
    assert_eq!(own_account(&rig.tw, who), None);
    let out = enrol(&mut rig, who, "Salt Moth");
    let acct = own_account(&rig.tw, who).expect("an account was opened");
    for line in [
        format!("Ceres Clearing opens account #{} in your name.", acct.0),
        "The Co-op charters you FPC-D-0401, laid up as the Slack Water, now the Salt Moth, \
         cradled at the Visiting Berth Gallery."
            .to_owned(),
        "25000.00cr staked to you. Buyout 90000.00cr. Ilse Oduya-Brandt countersigns.".to_owned(),
    ] {
        assert!(out.contains(&line), "missing {line:?} in:\n{out}");
    }
    // +credit.
    let credit = run(&mut rig.tw, who, "+credit");
    assert!(
        credit.contains("Credit: 25000.00cr posted, 0.00cr held, 25000.00cr available."),
        "{credit}"
    );
    // The lease.
    let row = ceres_map(&rig.tw).hulls[0].clone();
    let hull = ObjId(row.hull);
    let lease = lease_of(&rig.tw, who);
    let trust = trust(&rig.tw);
    let contract = economy(&rig.tw)
        .snapshot()
        .contract(lease)
        .expect("the lease")
        .clone();
    assert_eq!(contract.state, ContractState::Active);
    assert_eq!(contract.issuer, trust);
    assert_eq!(
        contract.consent.parties,
        vec![trust.clone(), PrincipalId::Object(who)]
    );
    let deliverables = &contract.consent.terms.deliverables;
    assert_eq!(deliverables.len(), 2);
    assert!(matches!(
        &deliverables[0],
        Deliverable::Collateral { object, from } if *object == hull && *from == trust
    ));
    let Deliverable::Obligation { template } = &deliverables[1] else {
        panic!("the second deliverable is the rent: {deliverables:?}");
    };
    assert_eq!(template.amount.minor(), 1);
    assert_eq!(template.schedule.clock, EconomicClock::Manual);
    assert_eq!(template.schedule.next_due, i64::MAX);
    let rent = economy(&rig.tw)
        .snapshot()
        .obligations()
        .find(|o| o.cause == ObligationCause::Contract(lease))
        .expect("the rent obligation")
        .clone();
    assert_eq!(rent.status, ObligationStatus::Active);
    assert_eq!(rent.amount.minor(), 1);
    // The hull's asset carries the Lease.
    let asset = economy(&rig.tw)
        .snapshot()
        .asset(hull)
        .expect("the hull's asset")
        .clone();
    assert_eq!(asset.title_owner, trust, "the title stays the Trust's");
    assert!(
        asset
            .encumbrances
            .iter()
            .any(|e| matches!(e, Encumbrance::Lease { contract, .. } if *contract == lease)),
        "{:?}",
        asset.encumbrances
    );
    // The stake: one transaction under the lease's key, 2,500,000 minor.
    let key = stake_key(lease);
    assert_eq!(key.namespace, "tacsim.backer.stake");
    assert_eq!(key.key, lease.0.to_string());
    let stakes: Vec<_> = economy(&rig.tw)
        .transactions()
        .filter(|t| t.idempotency == key)
        .collect();
    assert_eq!(stakes.len(), 1, "one stake transaction");
    assert_eq!(balance(&rig.tw, acct), 2_500_000);
    assert_eq!(balance(&rig.tw, trust_acct), trust_before - 2_500_000);
    // The hold vault.
    let stowage = hull_rooms(&row)["stowage"];
    let vault = economy(&rig.tw)
        .snapshot()
        .vault_by_backing(&CustodyRef::SpatialInterior(stowage))
        .expect("the hold vault")
        .clone();
    assert_eq!(vault.owner, PrincipalId::Object(who));
    assert_eq!(vault.name, "FPC-D-0401 hold");
    // The hull: renamed, the mark kept, described under its own owner.
    assert_eq!(name(&rig.tw, hull), "Salt Moth");
    assert!(
        tw_aliases(&rig.tw, hull).iter().any(|a| a == "FPC-D-0401"),
        "{:?}",
        tw_aliases(&rig.tw, hull)
    );
    assert_eq!(
        attr_text(&rig.tw, hull, "desc").as_deref(),
        Some(
            "A Dray-class bulk hauler, FPC-D-0401, cradled with its umbilicals slack: blunt, \
             gray and webbed with reaction-mass hoses."
        )
    );
    let hull_owner = rig.tw.world().get(hull).expect("the hull").owner;
    assert_eq!(
        rig.tw.world().attr(hull, "desc").expect("a desc").owner,
        hull_owner,
        "the description is the hull owner's, never the pilot's"
    );
    assert_ne!(hull_owner, who);
    // The enrolment document.
    let account_id = account("PilotAcct", 1);
    let e = match store(&rig.tw).enrolment_state(account_id) {
        EnrolmentState::Present(e) => e.clone(),
        other => panic!("the enrollment: {other:?}"),
    };
    assert_eq!(e.pilot, who);
    assert_eq!(e.hull, hull);
    assert_eq!(e.mark, "FPC-D-0401");
    assert_eq!(e.laid_up_name, "Slack Water");
    assert_eq!(e.name, "Salt Moth");
    assert_eq!(e.lease, lease.0);
    assert_eq!(e.vault, vault.id.0);
    assert_eq!(e.credit_account, acct.0);
    assert_eq!(e.stake_minor, 2_500_000);
    assert_eq!(e.share_permille, 250);
    assert_eq!(e.buyout_minor, 9_000_000);
    assert_eq!(e.status, EnrolmentStatus::Active);
    assert_eq!((e.sales, e.margin_minor, e.shares_minor), (0, 0, 0));
    assert_eq!(e.programme, cid("coop.first_captain"));
    assert_eq!(e.entry, cid("ceres_port"));
    // `+coop` now.
    let terms = run(&mut rig.tw, who, "+coop");
    let registrar = format!(
        "The registrar says, \"{}\"",
        tacsim::port::coop::registrar_line(250)
    );
    assert!(
        has_block(
            &terms,
            &[
                registrar.as_str(),
                "Terms: a 25000.00cr stake; 250‰ of trading margin over the Co-op's reference \
                 prices; buyout 90000.00cr, fixed at signing (a new Dray from the Yard is \
                 120000.00cr); one stake per pilot, and one Dray at a time.",
                "Drays free: 7 of 8.",
                "Your charter: the Salt Moth (FPC-D-0401); buyout 90000.00cr. +coop/statement \
                 reads your lay.",
            ]
        ),
        "{terms}"
    );
    // `+coop/statement`, in force: the frozen terms, zero counters and the
    // staked cash.
    let statement = run(&mut rig.tw, who, "+coop/statement");
    assert!(
        has_block(
            &statement,
            &[
                "Statement: the Salt Moth (FPC-D-0401), First Captain program.",
                "  Terms: stake 25000.00cr; 250‰ of trading margin; buyout 90000.00cr.",
                "  Sales: 0; margin 0.00cr; Co-op share paid 0.00cr.",
                "  Cash: 25000.00cr available; the buyout is 90000.00cr.",
                "  Charter: in force.",
            ]
        ),
        "{statement}"
    );
    // The readiness hulls line learns the leased arm and stays ready.
    let report = run(&mut rig.tw, GOD, "@tacsim/port status");
    assert!(
        report.contains(
            "ceres_port hulls: 8 of 8 made and titled to Co-op First Captain Trust; 7 laid up and \
             free, 1 leased (FPC-D-0401 to Pilot). [ready]"
        ),
        "{report}"
    );
    assert!(enrol_gate(&readiness(rig.tw.world())).is_ok());
}

/// The aliases of `obj`.
fn tw_aliases(tw: &TestWorld, obj: ObjId) -> Vec<String> {
    tw.world()
        .get(obj)
        .map(|o| o.aliases.iter().map(ToString::to_string).collect())
        .unwrap_or_default()
}

// ---------------------------------------------------------------------------
// 2. One enrolment per gateway account, ever
// ---------------------------------------------------------------------------

#[test]
fn ic6_a_second_enrolment_from_the_same_account_is_refused_for_ever() {
    let (mut rig, who) = enrolled();
    let before = counts(&rig.tw);
    let again = enrol(&mut rig, who, "Second Wind");
    assert!(again.contains(ENROLLED_ONCE), "{again}");
    assert_eq!(counts(&rig.tw), before);
    // A second character on the same gateway account.
    let alt = pilot_on(&mut rig, "Alt", account("PilotAcct", 1));
    let alt_out = enrol(&mut rig, alt, "Second Wind");
    assert!(alt_out.contains(ENROLLED_ONCE), "{alt_out}");
    assert_eq!(counts(&rig.tw), before);
    assert_eq!(own_account(&rig.tw, alt), None, "nothing was opened");
    // `+coop` reads the books by gateway account: the alt is told the account
    // is on them, never invited to an enrolment the desk refuses.
    let alt_terms = run(&mut rig.tw, alt, "+coop");
    assert!(alt_terms.contains(ENROLLED_ONCE), "{alt_terms}");
    assert!(!alt_terms.contains("Enroll at"), "{alt_terms}");
    // A pilot on another account is chartered the next hull.
    let other = pilot(&mut rig, "Other", 2);
    let out = enrol(&mut rig, other, "Second Wind");
    assert!(
        out.contains(
            "The Co-op charters you FPC-D-0402, laid up as the Cold Comfort, now the \
                      Second Wind"
        ),
        "{out}"
    );
}

// ---------------------------------------------------------------------------
// 3. The refusals before any write
// ---------------------------------------------------------------------------

#[test]
fn ic6_enrol_refuses_away_from_the_desk_and_without_its_prerequisites() {
    // Before the first sweep the capital is pending: the desk is not open.
    let mut rig = boot_unsettled(Roster::bare());
    let early = pilot(&mut rig, "Early", 9);
    let before = counts(&rig.tw);
    let out = enrol(&mut rig, early, "Salt Moth");
    assert!(out.contains(NOT_OPEN), "{out}");
    assert_eq!(counts(&rig.tw), before);

    let mut rig = boot(Roster::bare());
    let who = pilot(&mut rig, "Pilot", 1);
    let before = counts(&rig.tw);
    // Away from the desk.
    let gallery = c01(&rig.tw);
    teleport(&mut rig.tw, who, gallery);
    let out = enrol(&mut rig, who, "Salt Moth");
    assert!(
        out.contains("Enrollment is signed at the Registry & Co-op Desk in Ceres Freeport."),
        "{out}"
    );
    // `+coop` anywhere invites the unenrolled to the desk.
    let terms = run(&mut rig.tw, who, "+coop");
    assert!(
        terms.contains(
            "Enroll at the Registry & Co-op Desk in Ceres Freeport: +coop/enroll <a name for your \
             ship>."
        ),
        "{terms}"
    );
    let desk = c05(&rig.tw);
    teleport(&mut rig.tw, who, desk);
    // No name.
    let out = run(&mut rig.tw, who, "+coop/enroll");
    assert!(out.contains(NAME_USAGE), "{out}");
    // A bad name.
    for bad in [
        "2nd Wind",
        "Salt/Moth",
        "A name far too long for any registry",
    ] {
        let out = enrol(&mut rig, who, bad);
        assert!(out.contains(BAD_NAME), "{bad}: {out}");
    }
    // A taken name: a laid-up hull's, any case; and a mark.
    for taken in ["Cold Comfort", "cold comfort", "FPC-D-0405"] {
        let out = enrol(&mut rig, who, taken);
        assert!(out.contains(NAME_TAKEN), "{taken}: {out}");
    }
    // An unmapped character.
    let stranger = rig.tw.spawn_player("Stranger");
    teleport(&mut rig.tw, stranger, desk);
    let out = enrol(&mut rig, stranger, "Salt Moth");
    assert!(out.contains(NO_ACCOUNT_MATCH), "{out}");
    assert_eq!(counts(&rig.tw), before, "a refusal wrote something");
    assert_eq!(own_account(&rig.tw, who), None);
}

// ---------------------------------------------------------------------------
// 4. The rate gate on a production layer
// ---------------------------------------------------------------------------

/// The live world rate.
fn world_rate(tw: &TestWorld) -> u32 {
    tw.world()
        .world_timeline()
        .epochs()
        .last()
        .map(|epoch| epoch.rate)
        .expect("a world-time generation")
}

/// Open one rate generation at `rate` when the live one differs (`ports.rs`'s).
fn set_rate(tw: &mut TestWorld, rate: u32) {
    if world_rate(tw) != rate {
        let out = run(tw, GOD, &format!("@tacsim/time rate={rate}"));
        assert_eq!(world_rate(tw), rate, "{out}");
    }
}

#[test]
fn ic6_the_desk_closes_at_a_play_world_rate_other_than_24() {
    let mut rig = boot_unsettled(Roster::bare_real());
    sweep(&mut rig.tw, 120);
    // Doc 18 cut IC8: the ports stocked BEFORE the rate moves, so the rate is the one
    // binding that closes the desk (fixer T1: an unstocked port would close it too).
    // Doc 18 cut IC12: the stocking helper waits for the whole gate (every line but
    // the sky), which a real world reads only at the play rate — so the world is put
    // at 24 first, as dev1's deploy step puts it, and then moved off it.
    set_rate(&mut rig.tw, 24);
    ensure_stocked(&mut rig);
    set_rate(&mut rig.tw, 4);
    let report = run(&mut rig.tw, GOD, "@tacsim/port status");
    let closed: Vec<&str> = report
        .lines()
        .filter(|line| line.ends_with(']') && !line.ends_with("[ready]"))
        // doc 20 SM.1: the geology line is reported and never gated
        .filter(|line| !line.starts_with("geology: "))
        .collect();
    assert!(
        !closed.is_empty() && closed.iter().all(|line| line.contains("world rate")),
        "only the rate line is not ready:\n{report}"
    );
    let who = pilot(&mut rig, "Pilot", 1);
    let before = counts(&rig.tw);
    let out = enrol(&mut rig, who, "Salt Moth");
    assert!(out.contains(NOT_OPEN), "{out}");
    assert_eq!(counts(&rig.tw), before);
    set_rate(&mut rig.tw, 24);
    let out = enrol(&mut rig, who, "Salt Moth");
    assert!(out.contains("now the Salt Moth"), "{out}");
}

/// **The desk stays closed while the ports are unstocked** (doc 18 cut IC8, lead
/// ruling L8; §4.7 "IC8 adds pools seeded and listings equal to pools"): with the
/// capital settled and the rate at play, an enrol before the port tick has seeded and
/// listed the stock is refused `NOT_OPEN` and writes nothing, and the report names
/// the pending stock lines; once the clerks have stocked both ports it succeeds.
#[test]
fn ic8_the_desk_stays_closed_until_the_ports_are_stocked() {
    let mut rig = boot_unsettled(Roster::bare());
    sweep(&mut rig.tw, 120);
    assert!(
        enrol_gate(&readiness(rig.tw.world())).is_ok(),
        "the world-only bindings are open:\n{}",
        readiness(rig.tw.world()).render().join("\n")
    );
    let report = run(&mut rig.tw, GOD, "@tacsim/port status");
    let closed: Vec<&str> = report
        .lines()
        .filter(|line| line.ends_with(']') && !line.ends_with("[ready]"))
        // doc 20 SM.1: the geology line is reported and never gated
        .filter(|line| !line.starts_with("geology: "))
        .collect();
    assert!(
        !closed.is_empty()
            && closed
                .iter()
                .all(|line| line.contains(" vendor ") || line.contains(" ask ")),
        "only stock lines hold the desk:\n{report}"
    );
    assert!(
        closed.iter().any(|line| line.contains(" vendor ")),
        "a Pools line is pending:\n{report}"
    );
    let who = pilot(&mut rig, "Pilot", 1);
    let before = counts(&rig.tw);
    let out = enrol(&mut rig, who, "Salt Moth");
    assert!(out.contains(NOT_OPEN), "{out}");
    assert_eq!(counts(&rig.tw), before, "a refused enroll wrote something");
    ensure_stocked(&mut rig);
    let out = enrol(&mut rig, who, "Salt Moth");
    assert!(out.contains("now the Salt Moth"), "{out}");
}

// ---------------------------------------------------------------------------
// 5–6. The pool and the capital
// ---------------------------------------------------------------------------

#[test]
fn ic6_the_ninth_pilot_finds_no_dray_free() {
    let mut rig = boot(Roster::bare());
    let names = [
        "Salt Moth",
        "Grey Heron",
        "Iron Kettle",
        "Blue Tern",
        "Late Lark",
        "Red Vane",
        "Low Tide",
        "Night Owl",
    ];
    for (n, ship) in names.iter().enumerate() {
        let seed = i64::try_from(n).expect("small") + 1;
        let who = pilot(&mut rig, &format!("Pilot{seed}"), seed);
        let out = enrol(&mut rig, who, ship);
        let mark = format!("FPC-D-04{seed:02}");
        assert!(
            out.contains(&format!("The Co-op charters you {mark},")),
            "{ship}: {out}"
        );
    }
    let trust_acct = trust_account(&rig.tw);
    assert_eq!(
        balance(&rig.tw, trust_acct),
        30_000_000,
        "the Trust is its floor and its raise over (doc 39 cut IN.10)"
    );
    let before = counts(&rig.tw);
    let ninth = pilot(&mut rig, "Ninth", 99);
    let out = enrol(&mut rig, ninth, "Last Chance");
    assert!(out.contains(NO_HULL), "{out}");
    assert_eq!(counts(&rig.tw), before);
    assert_eq!(balance(&rig.tw, trust_acct), 30_000_000);
    let terms = run(&mut rig.tw, ninth, "+coop");
    assert!(terms.contains("Drays free: 0 of 8."), "{terms}");
}

#[test]
fn ic6_capital_at_the_floor_refuses_the_stake() {
    let mut rig = boot(Roster::bare());
    let trust_acct = trust_account(&rig.tw);
    let treasury =
        mush_economy::AccountId(ceres_map(&rig.tw).treasury.expect("the treasury account"));
    // Leave 74,999.99cr: one stake would breach the 50,000.00cr floor.
    let drain = balance(&rig.tw, trust_acct) - 7_499_999;
    let out = run(
        &mut rig.tw,
        GOD,
        &format!("@econ/pay {}={} {drain}", trust_acct.0, treasury.0),
    );
    assert_eq!(balance(&rig.tw, trust_acct), 7_499_999, "{out}");
    let who = pilot(&mut rig, "Pilot", 1);
    let before = counts(&rig.tw);
    let out = enrol(&mut rig, who, "Salt Moth");
    assert!(out.contains(NO_CAPITAL), "{out}");
    assert_eq!(counts(&rig.tw), before);
    assert_eq!(own_account(&rig.tw, who), None);
}

// ---------------------------------------------------------------------------
// 7–8. Boarding and leaving
// ---------------------------------------------------------------------------

/// The domain a port map records.
fn domain_of(tw: &TestWorld, entry: &str) -> u64 {
    port_map(tw, entry).domain.expect("a domain")
}

/// GOD re-places `hull` onto domain `domain`.
fn replace_hull(tw: &mut TestWorld, hull: ObjId, domain: u64) {
    let out = run(
        tw,
        GOD,
        &format!("@spatial/place/domain #{}={domain}", hull.0),
    );
    assert!(out.contains("Placed"), "{out}");
}

fn placement(tw: &TestWorld, obj: ObjId) -> mush_sim::data::SpatialParent {
    tw.world()
        .module_state::<mush_sim::data::SpatialState>()
        .expect("sim state")
        .parent_of(obj)
}

#[test]
fn ic6_board_and_leave_only_by_the_tenant_and_only_docked() {
    let (mut rig, who) = enrolled();
    let row = ceres_map(&rig.tw).hulls[0].clone();
    let hull = ObjId(row.hull);
    let rooms = hull_rooms(&row);
    let gallery = c01(&rig.tw);
    // An onlooker in the gallery, and a visitor GOD placed in the Airlock.
    let other = pilot(&mut rig, "Other", 2);
    teleport(&mut rig.tw, other, gallery);
    let visitor = rig.tw.spawn_player("Visitor");
    let out = run(
        &mut rig.tw,
        GOD,
        &format!("@behavior/add #{}=sim.participant", visitor.0),
    );
    assert!(!out.contains("denied"), "{out}");
    let out = run(
        &mut rig.tw,
        GOD,
        &format!(
            "@spatial/place/interior #{}=#{},berths",
            visitor.0, rooms["airlock"].0
        ),
    );
    assert!(out.contains("Placed"), "{out}");
    assert_eq!(location(&rig.tw, visitor), Some(rooms["airlock"]));
    // The tenant boards from C01; each side of the lock sees its own line.
    teleport(&mut rig.tw, who, gallery);
    let events = rig.tw.run(who, "+ship/board");
    let out = said(&rig.tw, &events, who);
    assert!(
        out.contains("You cycle the lock into the Salt Moth."),
        "{out}"
    );
    assert!(
        !out.contains("Pilot cycles"),
        "the actor is excluded:\n{out}"
    );
    let seen = said(&rig.tw, &events, other);
    assert!(
        seen.contains("Pilot cycles through the lock into the Salt Moth."),
        "the gallery:\n{seen}"
    );
    assert!(!seen.contains("comes aboard"), "the gallery:\n{seen}");
    let seen = said(&rig.tw, &events, visitor);
    assert!(
        seen.contains("Pilot comes aboard through the outer door."),
        "the Airlock:\n{seen}"
    );
    assert!(!seen.contains("cycles through"), "the Airlock:\n{seen}");
    assert_eq!(location(&rig.tw, who), Some(rooms["airlock"]));
    assert!(matches!(
        placement(&rig.tw, who),
        mush_sim::data::SpatialParent::Interior { space, slot: Some(ref slot) }
            if space == rooms["airlock"] && slot.as_str() == "berths"
    ));
    let out = run(&mut rig.tw, who, "+ship/board");
    assert!(out.contains("You are already aboard."), "{out}");
    // A non-tenant in C01 is refused.
    let out = run(&mut rig.tw, other, "+ship/board");
    assert!(out.contains("You hold no charter."), "{out}");
    assert_eq!(location(&rig.tw, other), Some(gallery));
    // Leave from the Central Passage is refused, naming the room.
    let _ = run(&mut rig.tw, who, "in");
    assert_eq!(location(&rig.tw, who), Some(rooms["passage"]));
    let out = run(&mut rig.tw, who, "+ship/leave");
    assert!(out.contains("You can only leave by the Airlock."), "{out}");
    assert_eq!(location(&rig.tw, who), Some(rooms["passage"]));
    let _ = run(&mut rig.tw, who, "airlock");
    assert_eq!(location(&rig.tw, who), Some(rooms["airlock"]));
    // Leave from the Airlock lands in C01, unplaced; each side of the lock
    // sees its own line.
    let events = rig.tw.run(who, "+ship/leave");
    let out = said(&rig.tw, &events, who);
    assert!(
        out.contains("You cycle the lock out into the Visiting Berth Gallery."),
        "{out}"
    );
    assert!(
        !out.contains("Pilot comes ashore"),
        "the actor is excluded:\n{out}"
    );
    let seen = said(&rig.tw, &events, visitor);
    assert!(
        seen.contains("Pilot cycles out through the outer door."),
        "the Airlock:\n{seen}"
    );
    assert!(!seen.contains("comes ashore"), "the Airlock:\n{seen}");
    let seen = said(&rig.tw, &events, other);
    assert!(
        seen.contains("Pilot comes ashore from the Salt Moth."),
        "the gallery:\n{seen}"
    );
    assert!(!seen.contains("cycles out"), "the gallery:\n{seen}");
    assert_eq!(location(&rig.tw, who), Some(gallery));
    assert!(matches!(
        placement(&rig.tw, who),
        mush_sim::data::SpatialParent::Unplaced
    ));
    let out = run(&mut rig.tw, who, "+ship/leave");
    assert!(out.contains("You are not aboard a Dray."), "{out}");
    // The tenant's board from C03 is refused.
    let arrivals = c03(&rig.tw);
    teleport(&mut rig.tw, who, arrivals);
    let out = run(&mut rig.tw, who, "+ship/board");
    assert!(
        out.contains("You board from the berth gallery where your Dray is cradled."),
        "{out}"
    );
    // The hull at Stickney: C01 refuses, P01 boards.
    let stickney = domain_of(&rig.tw, "stickney_port");
    replace_hull(&mut rig.tw, hull, stickney);
    teleport(&mut rig.tw, who, gallery);
    let out = run(&mut rig.tw, who, "+ship/board");
    assert!(
        out.contains("The Salt Moth is not cradled at this gallery."),
        "{out}"
    );
    let stickney_gallery = p01(&rig.tw);
    teleport(&mut rig.tw, who, stickney_gallery);
    let out = run(&mut rig.tw, who, "+ship/board");
    assert!(
        out.contains("You cycle the lock into the Salt Moth."),
        "{out}"
    );
    assert_eq!(location(&rig.tw, who), Some(rooms["airlock"]));
    // The hull on a non-port domain: leave refused, the tenant still aboard.
    let field = rig
        .tw
        .world_mut()
        .create(mush_core::ObjKind::Room, "Open Field", GOD, None)
        .expect("a room");
    let out = run(
        &mut rig.tw,
        GOD,
        &format!("@behavior/add #{}=sim.domain", field.0),
    );
    assert!(!out.contains("denied"), "{out}");
    let out = run(
        &mut rig.tw,
        GOD,
        &format!("@domain/create #{}=sim.passive", field.0),
    );
    let domain = rig
        .tw
        .world()
        .module_state::<mush_sim::data::SpatialState>()
        .expect("sim")
        .domain_of_host(field)
        .map(|d| d.id.0)
        .unwrap_or_else(|| panic!("a domain on the field: {out}"));
    replace_hull(&mut rig.tw, hull, domain);
    let out = run(&mut rig.tw, who, "+ship/leave");
    assert!(
        out.contains("The Salt Moth is not at a berth; the lock stays sealed."),
        "{out}"
    );
    assert_eq!(location(&rig.tw, who), Some(rooms["airlock"]));
}

#[test]
fn ic6_the_stamp_follows_leave_and_the_ceres_door() {
    let (mut rig, who) = enrolled();
    let row = ceres_map(&rig.tw).hulls[0].clone();
    let hull = ObjId(row.hull);
    let gallery = c01(&rig.tw);
    let stickney_gallery = p01(&rig.tw);
    let marks = |tw: &TestWorld| {
        (
            tw.world().has_marker(who, "tacsim.last_port.ceres"),
            tw.world().has_marker(who, "tacsim.last_port.stickney"),
        )
    };
    // Boarding is a `Moved` out of a port room into a room in no port, so
    // IC1's `IcReturnStamp` stamps the boarder: Ceres.
    teleport(&mut rig.tw, who, gallery);
    let _ = run(&mut rig.tw, who, "+ship/board");
    assert_eq!(
        marks(&rig.tw),
        (true, false),
        "IC1's observer stamped the board"
    );
    // The hull re-placed onto Stickney with the tenant aboard: no `Moved` out
    // of a port room happens on the leave (its `from` is the airlock), so only
    // `+ship/leave`'s own stamp can set Stickney and clear Ceres.
    let stickney = domain_of(&rig.tw, "stickney_port");
    replace_hull(&mut rig.tw, hull, stickney);
    let _ = run(&mut rig.tw, who, "+ship/leave");
    assert_eq!(location(&rig.tw, who), Some(stickney_gallery));
    assert_eq!(
        marks(&rig.tw),
        (false, true),
        "+ship/leave stamped Stickney"
    );
    // The reverse. First carry a Ceres stamp into P01 (the C03 door pass,
    // IC1's observer; a teleport between port rooms, or out of Limbo, stamps
    // nothing), so the board at P01 has something to flip.
    let arrivals = c03(&rig.tw);
    teleport(&mut rig.tw, who, arrivals);
    assert_eq!(
        marks(&rig.tw),
        (false, true),
        "a port-to-port move stamps nothing"
    );
    let _ = run(&mut rig.tw, who, "+ooc");
    assert_eq!(location(&rig.tw, who), Some(LIMBO));
    assert_eq!(marks(&rig.tw), (true, false), "the door pass stamped Ceres");
    teleport(&mut rig.tw, who, stickney_gallery);
    assert_eq!(
        marks(&rig.tw),
        (true, false),
        "a move out of Limbo stamps nothing"
    );
    let _ = run(&mut rig.tw, who, "+ship/board");
    assert_eq!(location(&rig.tw, who), Some(hull_rooms(&row)["airlock"]));
    assert_eq!(
        marks(&rig.tw),
        (false, true),
        "IC1's observer stamped the board out of P01"
    );
    let ceres = domain_of(&rig.tw, "ceres_port");
    replace_hull(&mut rig.tw, hull, ceres);
    let _ = run(&mut rig.tw, who, "+ship/leave");
    assert_eq!(location(&rig.tw, who), Some(gallery));
    assert_eq!(marks(&rig.tw), (true, false), "+ship/leave stamped Ceres");
    // The door pass: out of C03 to Limbo stamps Ceres (IC1's observer).
    let _ = run(&mut rig.tw, who, "+ship/board");
    replace_hull(&mut rig.tw, hull, stickney);
    let _ = run(&mut rig.tw, who, "+ship/leave");
    assert_eq!(marks(&rig.tw), (false, true));
    let arrivals = c03(&rig.tw);
    teleport(&mut rig.tw, who, arrivals);
    let _ = run(&mut rig.tw, who, "+ooc");
    assert_eq!(location(&rig.tw, who), Some(LIMBO));
    assert_eq!(marks(&rig.tw), (true, false), "the door pass stamped Ceres");
}

// ---------------------------------------------------------------------------
// 9–10. The lease over time, and a staff cancel
// ---------------------------------------------------------------------------

#[test]
fn ic6_eight_simulated_days_raise_no_stale_contract_page() {
    let (mut rig, who) = enrolled();
    let lease = lease_of(&rig.tw, who);
    // Doc 18 cut IC13: eight idle days are past the programme's seven, so a docked,
    // empty Dray at Ceres would be taken back by the port tick's dormancy recall in
    // the same drain as the stale scan — and a Cancelled lease is never scanned, which
    // would make this guard vacuous. The hull is re-placed at Stickney, where the
    // recall is blocked (`RecallBlock::NotAtPort`), so the lease is still live and
    // eight days quiet when the economy's stale scan reads it.
    let hull = ObjId(ceres_map(&rig.tw).hulls[0].hull);
    let stickney = domain_of(&rig.tw, "stickney_port");
    replace_hull(&mut rig.tw, hull, stickney);
    sweep(&mut rig.tw, 8 * 86_400 + 1);
    let paged = economy(&rig.tw)
        .escalations()
        .filter(|e| e.subject == EscalationSubject::Contract(lease))
        .count();
    assert_eq!(paged, 0, "the live lease was paged as stale");
    assert_eq!(
        economy(&rig.tw)
            .snapshot()
            .contract(lease)
            .expect("the lease")
            .state,
        ContractState::Active
    );
    let e = store(&rig.tw).enrolment_of(who).expect("the enrollment");
    assert_eq!(e.status, EnrolmentStatus::Active);
    assert_eq!(e.ended, None);
    // The recall arm did judge her dormant (the eight days were real to it) and was
    // blocked where she lies: its page names the hull.
    assert_eq!(
        tacsim::port_tick::recall_pages(rig.tw.world()),
        vec![hull.0],
        "the dormant hull away from Ceres is paged by the recall arm"
    );
}

#[test]
fn ic6_staff_cancel_revokes_the_charter_and_the_gate_reads_the_lease() {
    let (mut rig, who) = enrolled();
    let lease = lease_of(&rig.tw, who);
    let events = rig.tw.run(GOD, &format!("@contract/cancel #{}", lease.0));
    let told = said(&rig.tw, &events, who);
    let notice = "The Co-op has ended your charter of the Salt Moth (FPC-D-0401).";
    assert!(
        told.contains(notice)
            || pending_notices(rig.tw.world(), who)
                .iter()
                .any(|n| n == notice),
        "the pilot was not told: {told}"
    );
    assert_eq!(
        economy(&rig.tw)
            .snapshot()
            .contract(lease)
            .expect("the lease")
            .state,
        ContractState::Cancelled
    );
    let e = store(&rig.tw)
        .enrolment_of(who)
        .expect("the enrollment")
        .clone();
    assert_eq!(e.status, EnrolmentStatus::Revoked);
    assert_eq!(tacsim::port::live_charter(rig.tw.world(), who), None);
    let gallery = c01(&rig.tw);
    teleport(&mut rig.tw, who, gallery);
    let out = run(&mut rig.tw, who, "+ship/board");
    assert!(out.contains("You hold no charter."), "{out}");
    let ended = "Your charter of the Salt Moth (FPC-D-0401) has ended.";
    let out = run(&mut rig.tw, who, "+ship");
    assert!(out.contains(ended), "{out}");
    let out = run(&mut rig.tw, who, "+coop");
    assert!(out.contains(ended), "{out}");
    // The revoked hull's hold still stands (L9): seven free.
    assert!(out.contains("Drays free: 7 of 8."), "{out}");
    let statement = run(&mut rig.tw, who, "+coop/statement");
    assert!(statement.contains("Charter: ended."), "{statement}");
    // With the rent cancelled, staff empty and close the pilot's account: the
    // statement's cash line says so in a sentence of its own.
    let acct = own_account(&rig.tw, who).expect("the pilot's account");
    let trust_acct = trust_account(&rig.tw);
    let out = run(
        &mut rig.tw,
        GOD,
        &format!("@econ/pay {}={} 2500000", acct.0, trust_acct.0),
    );
    assert_eq!(balance(&rig.tw, acct), 0, "{out}");
    let out = run(&mut rig.tw, GOD, &format!("@account/close {}", acct.0));
    assert_eq!(own_account(&rig.tw, who), None, "{out}");
    let statement = run(&mut rig.tw, who, "+coop/statement");
    assert!(
        statement.contains("  Cash: no account is open; the buyout is 90000.00cr."),
        "{statement}"
    );
    // The owner's 2026-11-17 ruling: a charter ended by a lease ended elsewhere may be
    // renewed, but only once its hull is back in the pool (here the hold is still the pilot's).
    let desk = c05(&rig.tw);
    teleport(&mut rig.tw, who, desk);
    let out = enrol(&mut rig, who, "Second Wind");
    let wait = RECHARTER_WAIT
        .replace("{name}", "Salt Moth")
        .replace("{mark}", "FPC-D-0401");
    assert!(out.contains(&wait), "{out}");
}

/// The way back, filled as the game fills it, and held to the template.
fn recharter_hint(tw: &TestWorld) -> String {
    let hint = tacsim::port::coop::recharter_hint(tw.world()).expect("the way back");
    let office = name(tw, c05(tw));
    assert_eq!(
        hint,
        RECHARTER_HINT
            .replace("{office}", &office)
            .replace("{port}", "Ceres Freeport")
    );
    hint
}

/// **The owner's 2026-11-17 ruling, the whole story**: a docked, empty Dray idle for a real week
/// less an hour (167 IC days at 24:1) is kept; past the real week (168 IC days) the dormancy
/// recall takes her back and tells the pilot the way back; the same pilot then charters the
/// next free Dray at the desk, with no second stake.
#[test]
fn coop_a_real_week_idle_recalls_the_dray_and_the_pilot_charters_again() {
    const WEEK: i64 = 7 * 86_400;
    let (mut rig, who) = enrolled();
    let first_lease = lease_of(&rig.tw, who);
    let first = store(&rig.tw)
        .enrolment_of(who)
        .expect("the enrollment")
        .clone();
    let acct = own_account(&rig.tw, who).expect("the pilot's account");
    let staked = balance(&rig.tw, acct);
    assert_eq!(staked, first.stake_minor, "the first charter's stake");

    // The live clock: 24 IC hours to the real hour (the rig boots at 1).
    set_rate(&mut rig.tw, 24);
    assert_eq!(
        world_rate(&rig.tw),
        24,
        "the story runs at the live 24:1 clock"
    );
    // Whole IC days since the signing (the IC clock is anchored to the real one).
    let signed_ic = rig.tw.world().world_ic_now().at;
    let ic_days = |tw: &TestWorld| (tw.world().world_ic_now().at - signed_ic) / 86_400;

    // Seven IC days (seven real hours), the window the owner feared: the charter stands.
    let now = rig.tw.world().now();
    sweep(&mut rig.tw, first.leased_at + 7 * 3_600 - now);
    assert_eq!(ic_days(&rig.tw), 7, "seven IC days on");
    let e = store(&rig.tw).enrolment_of(who).expect("the enrollment");
    assert_eq!(e.status, EnrolmentStatus::Active, "kept at seven IC days");

    // A real week less an hour (167 IC days): the charter stands.
    let now = rig.tw.world().now();
    sweep(&mut rig.tw, first.leased_at + WEEK - 3_600 - now);
    assert_eq!(ic_days(&rig.tw), 167, "167 IC days on");
    let e = store(&rig.tw).enrolment_of(who).expect("the enrollment");
    assert_eq!(e.status, EnrolmentStatus::Active, "kept at 167 IC days");
    assert!(tacsim::port::live_charter(rig.tw.world(), who).is_some());

    // Past the real week: the recall, and the pilot told the way back.
    let t = first.leased_at + WEEK + 60;
    rig.tw.set_now(t);
    let events = rig.tw.fire_due(t.saturating_mul(1000));
    let told = said(&rig.tw, &events, who);
    assert_eq!(ic_days(&rig.tw), 168, "past 168 IC days");
    let e = store(&rig.tw)
        .enrolment_of(who)
        .expect("the enrollment")
        .clone();
    assert_eq!(
        e.status,
        EnrolmentStatus::Revoked,
        "recalled past 168 IC days"
    );
    assert_eq!(e.ended, Some(EndCause::Dormant));
    assert!(tacsim::port::live_charter(rig.tw.world(), who).is_none());
    let hint = recharter_hint(&rig.tw);
    let dormant = tacsim::port::recall::DORMANT_NOTICE
        .replace("{name}", "Salt Moth")
        .replace("{mark}", "FPC-D-0401");
    let notices = pending_notices(rig.tw.world(), who);
    for line in [&dormant, &hint] {
        assert!(
            told.contains(line.as_str()) || notices.iter().any(|n| n == line),
            "not told {line:?}: {told}
{notices:?}"
        );
    }
    let terms = run(&mut rig.tw, who, "+coop");
    assert!(
        terms.contains(&format!(
            "Your charter of the Salt Moth (FPC-D-0401) has ended. {hint}"
        )),
        "{terms}"
    );

    // The same pilot charters again at the desk: a new lease, no second stake.
    let desk = c05(&rig.tw);
    teleport(&mut rig.tw, who, desk);
    let out = enrol(&mut rig, who, "Second Wind");
    assert!(out.contains("now the Second Wind"), "{out}");
    let buyout = "90000.00cr";
    let terms_line = RECHARTERED_TERMS
        .replace("{buyout}", buyout)
        .replace("{countersign}", tacsim::port::coop::COUNTERSIGN);
    assert!(out.contains(&terms_line), "{out}");
    assert!(!out.contains("staked to you"), "{out}");
    assert!(
        !out.contains("opens account"),
        "the account is the pilot's own: {out}"
    );
    let again = store(&rig.tw)
        .enrolment_of(who)
        .expect("the enrollment")
        .clone();
    assert_eq!(again.status, EnrolmentStatus::Active);
    assert_eq!(again.name, "Second Wind");
    assert_eq!(
        again.stake_minor, first.stake_minor,
        "the first stake, recorded"
    );
    assert_ne!(lease_of(&rig.tw, who), first_lease, "a new lease");
    assert!(tacsim::port::live_charter(rig.tw.world(), who).is_some());
    assert_eq!(balance(&rig.tw, acct), staked, "no second stake");
    // A live charter: a third enrolment is refused.
    let out = enrol(&mut rig, who, "Third Time");
    assert!(out.contains(ENROLLED_ONCE), "{out}");
}

/// The readiness report's Ceres hulls line.
fn hulls_line(rig: &mut Rig) -> String {
    let report = run(&mut rig.tw, GOD, "@tacsim/port status");
    report
        .lines()
        .map(str::trim)
        .find(|l| l.starts_with("ceres_port hulls: "))
        .unwrap_or_else(|| {
            panic!(
                "a hulls line:
{report}"
            )
        })
        .to_owned()
}

/// Doc 18 cut IC13 item 3 (lead ruling L2): the operate gate is the live charter, else
/// the title; `helm_holder` names the charter's tenant or the title holder, and nobody
/// for a laid-up Trust hull. The title arm is reached here through a staff
/// `@asset/transfer` of a laid-up unleased hull; the readiness line counts it as a
/// graduate and stays Ready.
#[test]
fn ic13_the_helm_is_the_charter_or_the_title() {
    use tacsim::port::{Helm, Standing, helm_holder, helm_of};
    let (mut rig, who) = enrolled();
    let charter = tacsim::port::live_charter(rig.tw.world(), who).expect("a charter");
    assert_eq!(
        helm_of(rig.tw.world(), who),
        Some(Helm {
            hull: charter.hull,
            standing: Standing::Charter(charter.contract),
        })
    );
    assert_eq!(helm_holder(rig.tw.world(), charter.hull), Some(who));
    let map = ceres_map(&rig.tw);
    let mut laid_up = map
        .hulls
        .iter()
        .map(|row| ObjId(row.hull))
        .filter(|hull| *hull != charter.hull);
    let titled = laid_up.next().expect("a second hull");
    let idle = laid_up.next().expect("a third hull");
    // A Trust-titled unleased hull has no holder.
    assert_eq!(helm_holder(rig.tw.world(), titled), None);
    assert_eq!(helm_holder(rig.tw.world(), idle), None);
    let other = pilot(&mut rig, "Other", 2);
    assert_eq!(helm_of(rig.tw.world(), other), None);
    let out = run(
        &mut rig.tw,
        GOD,
        &format!("@asset/transfer #{}=#{}", titled.0, other.0),
    );
    assert_eq!(
        economy(&rig.tw)
            .snapshot()
            .asset(titled)
            .map(|a| a.title_owner.clone()),
        Some(PrincipalId::Object(other)),
        "{out}"
    );
    assert_eq!(
        helm_of(rig.tw.world(), other),
        Some(Helm {
            hull: titled,
            standing: Standing::Title,
        })
    );
    assert_eq!(helm_holder(rig.tw.world(), titled), Some(other));
    assert_eq!(helm_holder(rig.tw.world(), idle), None);
    // The chartered pilot's helm is unchanged.
    assert_eq!(
        helm_of(rig.tw.world(), who).map(|h| h.standing),
        Some(Standing::Charter(charter.contract))
    );
    // The hulls line counts the title holder's hull as graduated, and stays Ready.
    let mark = map
        .hulls
        .iter()
        .find(|row| row.hull == titled.0)
        .map(|row| row.mark.clone())
        .expect("the mark");
    assert_eq!(
        hulls_line(&mut rig),
        format!(
            "ceres_port hulls: 8 of 8 made, 7 titled to Co-op First Captain Trust; 6 laid up and free, 1 leased (FPC-D-0401 to Pilot), 1 graduated ({mark} to Other). [ready]"
        )
    );
    assert!(enrol_gate(&readiness(rig.tw.world())).is_ok());
}

/// Doc 18 cut IC13 items 7–8 (lead ruling L4; closes IC6's residual 3): a staff-cancelled
/// charter leaves its hull "recalled, not yet returned" on the hulls line (Ready, never
/// free), until the port tick's Return arm, finding her docked at Ceres with an empty
/// hold, re-homes the hold vault to the Trust, restores the laid-up name and puts her
/// back in the pool.
#[test]
fn ic13_a_staff_cancelled_hull_reads_recalled_until_the_return_arm_takes_it_back() {
    let (mut rig, who) = enrolled();
    let lease = lease_of(&rig.tw, who);
    let row = ceres_map(&rig.tw).hulls[0].clone();
    let hull = ObjId(row.hull);
    let vault = hold_vault(&rig.tw, &row);
    let _ = rig.tw.run(GOD, &format!("@contract/cancel #{}", lease.0));
    let e = store(&rig.tw)
        .enrolment_of(who)
        .expect("the enrollment")
        .clone();
    assert_eq!(e.status, EnrolmentStatus::Revoked);
    assert_eq!(e.ended, Some(tacsim::port::EndCause::LeaseEnded));
    assert!(e.ended_at.is_some());
    assert_eq!(
        hulls_line(&mut rig),
        "ceres_port hulls: 8 of 8 made and titled to Co-op First Captain Trust; 7 laid up and free, 0 leased, 1 recalled, not yet returned (FPC-D-0401). [ready]"
    );
    assert!(enrol_gate(&readiness(rig.tw.world())).is_ok());
    // The Return arm on the next port-tick fire.
    let t = rig.tw.world().now().saturating_add(6);
    rig.tw.set_now(t);
    let events = rig.tw.fire_due(t.saturating_mul(1_000));
    let told = said(&rig.tw, &events, who);
    let v = economy(&rig.tw)
        .snapshot()
        .vault(vault)
        .expect("the hold vault")
        .clone();
    assert_eq!(v.owner, trust(&rig.tw));
    assert_eq!(v.status, mush_economy::VaultStatus::Active);
    assert_eq!(name(&rig.tw, hull), "Slack Water");
    let returned = "The Co-op has taken the Salt Moth (FPC-D-0401) back into its pool.";
    assert!(
        told.contains(returned)
            || pending_notices(rig.tw.world(), who)
                .iter()
                .any(|n| n == returned),
        "the pilot was not told: {told}"
    );
    assert_eq!(
        hulls_line(&mut rig),
        "ceres_port hulls: 8 of 8 made, titled to Co-op First Captain Trust and laid up. [ready]"
    );
    let out = run(&mut rig.tw, who, "+coop");
    assert!(out.contains("Drays free: 8 of 8."), "{out}");
}

// ---------------------------------------------------------------------------
// 11–12. The look hook and the gauges
// ---------------------------------------------------------------------------

#[test]
fn ic6_look_names_the_hull_and_the_port() {
    let (mut rig, who) = enrolled();
    let row = ceres_map(&rig.tw).hulls[0].clone();
    let rooms = hull_rooms(&row);
    let gallery = c01(&rig.tw);
    teleport(&mut rig.tw, who, gallery);
    let _ = run(&mut rig.tw, who, "+ship/board");
    let status = "Aboard the Salt Moth (FPC-D-0401), docked at Ceres Freeport.";
    // Walk every walkable room and look.
    for (step, room) in [
        (None, "airlock"),
        (Some("in"), "passage"),
        (Some("bridge"), "bridge"),
        (Some("passage"), "passage"),
        (Some("crew"), "crew"),
        (Some("passage"), "passage"),
        (Some("hold"), "hold"),
        (Some("eng"), "engineering"),
    ] {
        if let Some(step) = step {
            let _ = run(&mut rig.tw, who, step);
        }
        assert_eq!(location(&rig.tw, who), Some(rooms[room]), "{room}");
        let out = run(&mut rig.tw, who, "look");
        assert_eq!(out.matches(status).count(), 1, "{room}:\n{out}");
        // The status line precedes every gauge line.
        let at = out.find(status).expect("the status line");
        for label in [
            "Load cells:",
            "Manifest slate:",
            "Displays:",
            "Locker tally:",
            "Tank gauges:",
        ] {
            if let Some(gauge) = out.find(label) {
                assert!(at < gauge, "{room}: {label} before the status line:\n{out}");
            }
        }
    }
    // A laid-up hull: *Cold Comfort*, GOD placed in its airlock.
    let laid_up = ceres_map(&rig.tw).hulls[1].clone();
    let cold = hull_rooms(&laid_up);
    let other = rig.tw.spawn_player("Visitor");
    let out = run(
        &mut rig.tw,
        GOD,
        &format!("@behavior/add #{}=sim.participant", other.0),
    );
    assert!(!out.contains("denied"), "{out}");
    let out = run(
        &mut rig.tw,
        GOD,
        &format!(
            "@spatial/place/interior #{}=#{},berths",
            other.0, cold["airlock"].0
        ),
    );
    assert!(out.contains("Placed"), "{out}");
    let out = run(&mut rig.tw, other, "look");
    assert!(
        out.contains("Aboard the Cold Comfort (FPC-D-0402), docked at Ceres Freeport."),
        "{out}"
    );
    for label in [
        "Load cells:",
        "Manifest slate:",
        "Displays:",
        "Locker tally:",
        "Tank gauges:",
    ] {
        assert!(!out.contains(label), "the Airlock shows a gauge:\n{out}");
    }
    let _ = run(&mut rig.tw, other, "in");
    let _ = run(&mut rig.tw, other, "bridge");
    assert_eq!(location(&rig.tw, other), Some(cold["bridge"]));
    let out = run(&mut rig.tw, other, "look");
    assert!(
        has_block(
            &out,
            &[
                "Aboard the Cold Comfort (FPC-D-0402), docked at Ceres Freeport.",
                "Displays:",
                "  HOLD empty; 0/100 t · 0.0/120 m³",
                "  TANKAGE 0/80 t",
                // Doc 18 cut IC14 row 54: the burn gauge under the tank line.
                "  Burn for the filed plan: none filed.",
                "  STORES 0/120 crew-days",
            ]
        ),
        "{out}"
    );
    // A kept world that turns the layer off keeps its hull rooms, and the
    // hook says nothing.
    let bridge = cold["bridge"];
    let roster = rig.roster.clone().disabled();
    let mut rig = reboot_with(rig, roster, |_| {});
    assert!(rig.tw.world().get(bridge).is_some(), "the hull room stands");
    teleport(&mut rig.tw, GOD, bridge);
    let out = run(&mut rig.tw, GOD, "look");
    // The look rendered the room itself ...
    let bridge_name = name(&rig.tw, bridge);
    assert!(out.contains(&bridge_name), "the Bridge rendered:\n{out}");
    let desc = attr_text(&rig.tw, bridge, "desc").expect("the Bridge has a description");
    assert!(
        out.contains(&desc),
        "the Bridge's description rendered:\n{out}"
    );
    // ... and only the hook went quiet.
    assert!(!out.contains("Aboard the"), "{out}");
    assert!(!out.contains("Displays:"), "{out}");
}

#[test]
fn ic6_the_gauges_read_the_hold_pools() {
    let (mut rig, who) = enrolled();
    let row = ceres_map(&rig.tw).hulls[0].clone();
    let rooms = hull_rooms(&row);
    seed_outbound(&mut rig, &row);
    let gallery = c01(&rig.tw);
    teleport(&mut rig.tw, who, gallery);
    let _ = run(&mut rig.tw, who, "+ship/board");
    let status = "Aboard the Salt Moth (FPC-D-0401), docked at Ceres Freeport.";
    // The Airlock: the status line and no gauge.
    let out = run(&mut rig.tw, who, "look");
    assert!(out.contains(status), "{out}");
    for label in [
        "Load cells:",
        "Manifest slate:",
        "Displays:",
        "Locker tally:",
        "Tank gauges:",
    ] {
        assert!(!out.contains(label), "the Airlock shows a gauge:\n{out}");
    }
    let summary = summary_body();
    let cells = load_cells_block();
    let mut passage: Vec<&str> = vec![status, "Manifest slate:"];
    passage.extend(summary.iter().map(String::as_str));
    // Doc 18 cut IC14 row 54: the Bridge's displays carry the burn gauge under the
    // TANKAGE line; the passage's manifest slate does not.
    let burn_none = format!("  {}", tacsim::port::ship::BURN_GAUGE_NONE);
    let mut bridge: Vec<&str> = vec![status, "Displays:"];
    for line in &summary {
        bridge.push(line.as_str());
        if line.starts_with("  TANKAGE ") {
            bridge.push(burn_none.as_str());
        }
    }
    let mut hold: Vec<&str> = vec![status];
    hold.extend(cells.iter().map(String::as_str));
    for (step, room, block) in [
        ("in", "passage", passage),
        ("bridge", "bridge", bridge),
        ("passage", "passage", Vec::new()),
        (
            "crew",
            "crew",
            vec![
                status,
                "Locker tally: voyage provisions, 19 of 120 crew-days.",
            ],
        ),
        ("passage", "passage", Vec::new()),
        ("hold", "hold", hold),
        (
            "eng",
            "engineering",
            vec![
                status,
                "Tank gauges: reaction mass, 53 of 80 t.",
                tacsim::port::ship::BURN_GAUGE_NONE,
            ],
        ),
    ] {
        let _ = run(&mut rig.tw, who, step);
        assert_eq!(location(&rig.tw, who), Some(rooms[room]), "{room}");
        if block.is_empty() {
            continue;
        }
        let out = run(&mut rig.tw, who, "look");
        assert!(has_block(&out, &block), "{room}:\n{out}");
    }
    // `+ship` and `+ship/hold`.
    let out = run(&mut rig.tw, who, "+ship");
    assert!(
        has_block(
            &out,
            &[
                "Salt Moth (Dray): docked Ceres Freeport, Visiting Berth Gallery.",
                "Hold: cargo 100/100 t · 120.0/120 m³ · tank 53/80 t · locker 19/120 crew-days.",
                "Radio: about 1 IC seconds one way to an Exchange endpoint; queue time and returning acknowledgements are additional.",
                "Program: 0 sales; buyout 90000.00cr.",
            ]
        ),
        "{out}"
    );
    let out = run(&mut rig.tw, who, "+ship/hold");
    let mut want = vec![
        "Hold of the Salt Moth (FPC-D-0401):".to_owned(),
        "  HOLD".to_owned(),
    ];
    want.extend(load_cells("    "));
    want.push("  TANKAGE reaction mass, 53 of 80 t".to_owned());
    want.push("  STORES voyage provisions, 19 of 120 crew-days".to_owned());
    let want: Vec<&str> = want.iter().map(String::as_str).collect();
    assert!(has_block(&out, &want), "{out}");
}

// ---------------------------------------------------------------------------
// 13. A reboot, and an unreadable enrolment
// ---------------------------------------------------------------------------

#[test]
fn ic6_the_charter_survives_a_reboot() {
    let (mut rig, who) = enrolled();
    let row = ceres_map(&rig.tw).hulls[0].clone();
    let rooms = hull_rooms(&row);
    let hull = ObjId(row.hull);
    seed_outbound(&mut rig, &row);
    let roster = rig.roster.clone();
    let mut rig = reboot_with(rig, roster, |_| {});
    let _ = rig.tw.connect(who);
    assert!(matches!(
        store(&rig.tw).enrolment_state(account("PilotAcct", 1)),
        EnrolmentState::Present(e) if e.pilot == who
    ));
    assert_eq!(name(&rig.tw, hull), "Salt Moth");
    let gallery = c01(&rig.tw);
    teleport(&mut rig.tw, who, gallery);
    let out = run(&mut rig.tw, who, "+ship/board");
    assert!(
        out.contains("You cycle the lock into the Salt Moth."),
        "{out}"
    );
    let _ = run(&mut rig.tw, who, "in");
    let _ = run(&mut rig.tw, who, "hold");
    assert_eq!(location(&rig.tw, who), Some(rooms["hold"]));
    let out = run(&mut rig.tw, who, "look");
    assert!(
        has_block(
            &out,
            &load_cells_block()
                .iter()
                .map(String::as_str)
                .collect::<Vec<_>>()
        ),
        "the goods cache did not survive:\n{out}"
    );
    let _ = run(&mut rig.tw, who, "passage");
    let _ = run(&mut rig.tw, who, "airlock");
    let _ = run(&mut rig.tw, who, "+ship/leave");
    assert_eq!(location(&rig.tw, who), Some(gallery));

    // Corrupt the chartered pilot's enrolment document and reboot.
    let key = enrolment_key(account("PilotAcct", 1));
    let roster = rig.roster.clone();
    let mut rig = reboot_with(rig, roster, |folded| {
        let doc = folded
            .get_mut(tacsim::NS)
            .and_then(|data| data.kv.iter_mut().find(|(k, _)| *k == key))
            .expect("the enrollment document");
        doc.1 = serde_json::json!({ "schema": 1, "nonsense": true });
    });
    let _ = rig.tw.connect(who);
    assert!(matches!(
        store(&rig.tw).enrolment_state(account("PilotAcct", 1)),
        EnrolmentState::Unreadable
    ));
    // The gate is the lease: `+ship` renders its first two lines, then dark.
    let out = run(&mut rig.tw, who, "+ship");
    assert!(
        has_block(
            &out,
            &[
                "Salt Moth (Dray): docked Ceres Freeport, Visiting Berth Gallery.",
                "Hold: cargo 100/100 t · 120.0/120 m³ · tank 53/80 t · locker 19/120 crew-days.",
                "Program: the Co-op's books cannot be read.",
            ]
        ),
        "{out}"
    );
    let out = run(&mut rig.tw, who, "+ship/board");
    assert!(
        out.contains("You cycle the lock into the Salt Moth."),
        "{out}"
    );
    let _ = run(&mut rig.tw, who, "+ship/leave");
    let out = run(&mut rig.tw, who, "+coop");
    assert!(
        out.contains(
            "Your charter: the Salt Moth (FPC-D-0401); the Co-op's books for your account cannot \
             be read right now."
        ),
        "{out}"
    );
    let out = run(&mut rig.tw, who, "+coop/statement");
    assert!(out.contains(BOOKS_UNREADABLE), "{out}");
    let desk = c05(&rig.tw);
    teleport(&mut rig.tw, who, desk);
    let out = enrol(&mut rig, who, "Second Wind");
    assert!(out.contains(BOOKS_UNREADABLE), "{out}");
    // Another account still enrols.
    let other = pilot(&mut rig, "Other", 2);
    let out = enrol(&mut rig, other, "Second Wind");
    assert!(out.contains("now the Second Wind"), "{out}");
}

// ---------------------------------------------------------------------------
// 14. Retirement refused while a hull is leased
// ---------------------------------------------------------------------------

#[test]
fn ic6_a_port_with_a_leased_hull_refuses_retirement() {
    let (mut rig, _who) = enrolled();
    let out = run(&mut rig.tw, GOD, &format!("@atlas/pack retire {LANE_PACK}"));
    assert!(
        out.contains(
            "ceres_port: hull FPC-D-0401 is chartered to a pilot; a port with a leased hull \
             cannot be retired"
        ),
        "{out}"
    );
    assert!(
        store(&rig.tw)
            .applied_in(rig.tw.world(), &lane_id())
            .is_some()
    );
    // The control: with no hull leased, the port's own retire check refuses
    // nothing.
    let mut idle = boot(Roster::bare());
    let out = run(
        &mut idle.tw,
        GOD,
        &format!("@atlas/pack retire {LANE_PACK}"),
    );
    assert!(!out.contains("chartered to a pilot"), "{out}");
    // Doc 48 cut EX.3: the works' first purchase on the board, Kasei's sale to Stickney's clerk,
    // is a deal in progress until it settles, which this rig's landing never brings about; it
    // is the one other refusal the control may meet.
    assert!(
        out.contains(&format!("Retired {LANE_PACK}"))
            || (tacsim::port::supply::purchase_on_board(idle.tw.world())
                && out.contains("vendor kasei has a deal in progress")),
        "{out}"
    );
}

// ---------------------------------------------------------------------------
// 15. A frozen economy refuses enrolment before any write
// ---------------------------------------------------------------------------

#[test]
fn ic6_a_frozen_economy_refuses_enrolment_before_any_write() {
    let mut rig = boot(Roster::bare().freezable());
    let who = pilot(&mut rig, "Pilot", 1);
    let _ = run(&mut rig.tw, GOD, "@econfreeze");
    assert!(economy(&rig.tw).is_frozen(), "the latch is set");
    let before = counts(&rig.tw);
    let out = enrol(&mut rig, who, "Salt Moth");
    assert!(out.contains(FAILED), "{out}");
    // No account was opened in RAM ahead of the offer's frozen refusal.
    assert_eq!(counts(&rig.tw), before, "a frozen refusal wrote something");
    assert_eq!(own_account(&rig.tw, who), None);
    assert!(!out.contains("Ceres Clearing opens account"), "{out}");
    // After the thaw the same pilot enrols, and the account is opened then.
    let out = run(&mut rig.tw, GOD, "@econ/unfreeze");
    assert!(!economy(&rig.tw).is_frozen(), "{out}");
    let out = enrol(&mut rig, who, "Salt Moth");
    let acct = own_account(&rig.tw, who).expect("an account was opened");
    assert!(
        out.contains(&format!(
            "Ceres Clearing opens account #{} in your name.",
            acct.0
        )),
        "{out}"
    );
}

// ---------------------------------------------------------------------------
// 16. A disputed lease is not in force, whatever the document says
// ---------------------------------------------------------------------------

#[test]
fn ic6_a_disputed_lease_is_not_in_force() {
    let (mut rig, who) = enrolled();
    let lease = lease_of(&rig.tw, who);
    let out = run(&mut rig.tw, who, &format!("@contract/dispute #{}", lease.0));
    assert_eq!(
        economy(&rig.tw)
            .snapshot()
            .contract(lease)
            .expect("the lease")
            .state,
        ContractState::Disputed,
        "{out}"
    );
    // The observer folds only an ended lease: the document stays Active.
    assert_eq!(
        store(&rig.tw).enrolment_of(who).map(|e| e.status),
        Some(EnrolmentStatus::Active)
    );
    assert_eq!(tacsim::port::live_charter(rig.tw.world(), who), None);
    // `+coop` and `+coop/statement` read the lease, not the document.
    let terms = run(&mut rig.tw, who, "+coop");
    assert!(
        terms.contains(
            &CHARTER_NOT_IN_FORCE
                .replace("{name}", "Salt Moth")
                .replace("{mark}", "FPC-D-0401")
        ),
        "{terms}"
    );
    assert!(!terms.contains("Enroll at"), "{terms}");
    let statement = run(&mut rig.tw, who, "+coop/statement");
    assert!(
        statement.contains("  Charter: not in force."),
        "{statement}"
    );
    assert!(!statement.contains("Charter: in force."), "{statement}");
    // The operate gate agrees.
    let gallery = c01(&rig.tw);
    teleport(&mut rig.tw, who, gallery);
    let out = run(&mut rig.tw, who, "+ship/board");
    assert!(out.contains("You hold no charter."), "{out}");
}

// ---------------------------------------------------------------------------
// Doc 18 cut IC8: the enrolment checks its document before writing
// ---------------------------------------------------------------------------

/// **The enrolment checks its document before writing** (doc 18 cut IC8, lead 2d;
/// lead ruling L18): a staff rename leaves the lowest free hull with a 130-byte name;
/// enrolment still succeeds, with the laid-up name clamped to the document's 120-byte
/// bound on a char boundary, and the document reloads Present after a reboot.
#[test]
fn ic8_enrolment_checks_its_document_before_writing() {
    let mut rig = boot(Roster::bare());
    let row = ceres_map(&rig.tw).hulls[0].clone();
    let hull = ObjId(row.hull);
    // 119 ASCII bytes, then a two-byte `Å` across the 120-byte bound (bytes 119–120),
    // so a clamp that is not on a char boundary would split it.
    let long = format!("{}Ånd Moré Laid Up", "L".repeat(119));
    assert!(long.len() >= 130, "{}", long.len());
    assert!(!long.is_char_boundary(120), "the bound falls inside a char");
    rig.tw
        .world_mut()
        .set_name(hull, &long)
        .expect("staff rename the hull");
    let who = pilot(&mut rig, "Pilot", 1);
    let out = enrol(&mut rig, who, "Salt Moth");
    assert!(out.contains("now the Salt Moth"), "{out}");
    let laid_up = match store(&rig.tw).enrolment_state(account("PilotAcct", 1)) {
        EnrolmentState::Present(e) => e.laid_up_name.clone(),
        other => panic!("the enrollment is not present: {other:?}"),
    };
    assert_eq!(
        laid_up.len(),
        119,
        "cut at the last char boundary at or below 120 bytes"
    );
    assert!(long.starts_with(&laid_up), "a prefix of the long name");
    let roster = rig.roster.clone();
    let rig = reboot_with(rig, roster, |_| {});
    assert!(matches!(
        store(&rig.tw).enrolment_state(account("PilotAcct", 1)),
        EnrolmentState::Present(e) if e.laid_up_name == laid_up && e.pilot == who
    ));
}

/// The durable offer-key ring a legal-action offer is signed with — the world task
/// installs it at boot; doc 18 cut IC8's rig lands the port tick's submissions, so it
/// installs one too (`port_tick.rs`'s rig).
fn with_offer_keys(tw: &mut TestWorld) {
    tw.engine_mut().set_offer_keys(
        mush_core::OfferKeyRing::new(
            mush_core::OfferSecret::new(1, [0x41; 32]).expect("an offer secret"),
            [],
        )
        .expect("an offer key ring"),
    );
}

/// **A refused move leaves the person placed** (doc 18 cut IC14 row 19; lead ruling
/// L12): `put_ashore` moves first and unplaces only once the move landed, so a gallery
/// the person cannot be moved into (here a cycle: the gallery room carried in the
/// pilot's own inventory) refuses `+ship/leave` with the person still in the Airlock
/// and still placed aboard — never unplaced and left behind.
#[test]
fn ic14_a_refused_move_leaves_the_person_placed() {
    let (mut rig, who) = enrolled();
    let row = ceres_map(&rig.tw).hulls[0].clone();
    let rooms = hull_rooms(&row);
    let gallery = c01(&rig.tw);
    teleport(&mut rig.tw, who, gallery);
    let out = run(&mut rig.tw, who, "+ship/board");
    assert!(out.contains("You cycle the lock into"), "{out}");
    assert_eq!(location(&rig.tw, who), Some(rooms["airlock"]));
    rig.tw
        .world_mut()
        .move_to(gallery, who)
        .expect("the gallery is carried");
    let out = run(&mut rig.tw, who, "+ship/leave");
    assert!(out.contains(tacsim::port::ship::LOCK_STUCK), "{out}");
    assert_eq!(
        location(&rig.tw, who),
        Some(rooms["airlock"]),
        "still aboard"
    );
    assert!(
        matches!(
            placement(&rig.tw, who),
            mush_sim::data::SpatialParent::Interior { space, .. } if space == rooms["airlock"]
        ),
        "still placed"
    );
}

// ---------------------------------------------------------------------------
// Doc 18 cut IC14 row 35: the IC6 test gaps
// ---------------------------------------------------------------------------

/// **A failed stake post leaves the recorded residue** (doc 18 cut IC14 row 35; IC6
/// L16). Staff put an approval rule on the Trust's programme account (a real staff
/// act), so `+coop/enrol`'s stake post — the last fallible step, after the lease offer
/// and the pilot's acceptance — answers `NeedsApproval`: the desk answers `FAILED`, and
/// **after a reboot** the durable residue is exactly what IC6 records — the pilot's
/// opened, empty `tacsim.credit` account and a Cancelled lease — and no enrolment.
#[test]
fn ic14_a_failed_stake_post_leaves_the_recorded_residue() {
    let mut rig = boot(Roster::bare());
    let trust_acct = trust_account(&rig.tw);
    let out = run(
        &mut rig.tw,
        GOD,
        &format!("@account/approval {}=100 threshold:1", trust_acct.0),
    );
    assert!(!out.contains("Usage"), "{out}");
    let who = pilot(&mut rig, "Pilot", 1);
    assert_eq!(
        own_account(&rig.tw, who),
        None,
        "no account before the desk"
    );
    let out = enrol(&mut rig, who, "Salt Moth");
    assert!(out.contains(tacsim::port::coop::FAILED), "{out}");
    let rig = reboot_with(rig, Roster::bare(), |_| {});
    let opened = own_account(&rig.tw, who).expect("the opened account survives");
    assert_eq!(balance(&rig.tw, opened), 0, "empty: the stake never posted");
    let leases: Vec<ContractState> = economy(&rig.tw)
        .snapshot()
        .contracts()
        .filter(|c| c.consent.parties.contains(&PrincipalId::Object(who)))
        .map(|c| c.state)
        .collect();
    assert_eq!(
        leases,
        vec![ContractState::Cancelled],
        "one lease, Canceled"
    );
    assert!(
        store(&rig.tw).enrolment_of(who).is_none(),
        "no enrollment document"
    );
}

/// **A revocation survives a reboot** (doc 18 cut IC14 row 35): the IC6 staff cancel
/// revokes the charter; folded and rebooted, the enrolment reads Revoked from the
/// store and `+ship/board` still refuses.
#[test]
fn ic14_a_revocation_survives_a_reboot() {
    let (mut rig, who) = enrolled();
    let lease = lease_of(&rig.tw, who);
    let _ = rig.tw.run(GOD, &format!("@contract/cancel #{}", lease.0));
    let before = store(&rig.tw)
        .enrolment_of(who)
        .expect("the enrollment")
        .clone();
    assert_eq!(before.status, EnrolmentStatus::Revoked);
    let mut rig = reboot_with(rig, Roster::bare(), |_| {});
    let after = store(&rig.tw)
        .enrolment_of(who)
        .expect("the enrollment after the reboot")
        .clone();
    assert_eq!(after, before, "the revocation is durable");
    let gallery = c01(&rig.tw);
    teleport(&mut rig.tw, who, gallery);
    let out = run(&mut rig.tw, who, "+ship/board");
    assert!(out.contains("You hold no charter."), "{out}");
    assert_eq!(location(&rig.tw, who), Some(gallery));
}

/// Call the registered provider with a deliberately independent context actor.
/// A read must produce neither ambient output nor deferred writes.
fn coop_reply(
    tw: &mut TestWorld,
    context_actor: ObjId,
    asker: ObjId,
    ability: &str,
    input: serde_json::Value,
) -> Result<mush_core::InterfaceReply, mush_core::InterfaceError> {
    let provider = tw
        .engine()
        .registry
        .interface_provider("coop")
        .expect("the Co-op provider is registered");
    let engine = tw.engine_mut();
    let mut out = mush_core::Outbox::new();
    let mut ctx = mush_core::Ctx {
        w: &mut engine.world,
        actor: context_actor,
        switches: mush_core::SwitchSet::default(),
        args: mush_core::ParsedArgs::default(),
        out: &mut out,
        reg: &engine.registry,
        module: Some("npc".into()),
        typed_state: mush_core::ModuleActionState::unavailable(),
    };
    let reply = provider.invoke(
        &mut ctx,
        mush_core::AbilityCall {
            npc: context_actor,
            asker,
        },
        ability,
        &input,
    );
    assert_eq!(ctx.actor, context_actor, "the caller's context is restored");
    assert!(
        out.take().is_empty(),
        "a projection emits no ambient output"
    );
    assert!(
        out.take_deferred().is_empty(),
        "a projection queues no writes"
    );
    reply
}

#[test]
fn npc_coop_reads_match_commands_use_the_asker_and_write_nothing() {
    let (mut rig, who) = enrolled();
    let other = pilot(&mut rig, "Other", 2);
    let expected_terms = run(&mut rig.tw, who, "+coop");
    let expected_statement = run(&mut rig.tw, who, "+coop/statement");
    let expected_other = run(&mut rig.tw, other, "+coop");
    let before = counts(&rig.tw);
    let cash = own_account(&rig.tw, who).expect("the pilot account");
    let cash_before = balance(&rig.tw, cash);
    let record = store(&rig.tw).enrolment_of(who).unwrap().clone();
    let _ = rig.tw.take_module_ops();
    for (ability, expected) in [
        ("coop.terms", expected_terms),
        ("coop.statement", expected_statement),
    ] {
        let reply = coop_reply(&mut rig.tw, other, who, ability, serde_json::json!({}))
            .expect("an enrolled asker's read");
        assert_eq!(reply.text, expected);
        assert_eq!(reply.audience, mush_core::ReplyAudience::Asker);
    }
    let reply = coop_reply(&mut rig.tw, who, other, "coop.terms", serde_json::json!({}))
        .expect("the other pilot's own terms");
    assert_eq!(reply.text, expected_other);
    assert!(!reply.text.contains("Salt Moth"));
    assert!(matches!(
        coop_reply(&mut rig.tw, who, other, "coop.statement", serde_json::json!({})),
        Err(mush_core::InterfaceError::Refused(line)) if line == tacsim::port::coop::NO_CHARTER
    ));
    assert_eq!(counts(&rig.tw), before);
    assert_eq!(balance(&rig.tw, cash), cash_before);
    assert_eq!(store(&rig.tw).enrolment_of(who), Some(&record));
    assert!(rig.tw.take_module_ops().is_empty());
    no_refused_writes(&rig.tw);
}

#[test]
fn npc_coop_rejects_arguments_actor_overrides_and_unregistered_mutations() {
    let (mut rig, who) = enrolled();
    let before = counts(&rig.tw);
    let _ = rig.tw.take_module_ops();
    for ability in ["coop.terms", "coop.statement"] {
        for input in [
            serde_json::Value::Null,
            serde_json::json!([]),
            serde_json::json!({"actor": GOD}),
            serde_json::json!({"asker": GOD}),
            serde_json::json!({"go": true}),
        ] {
            assert!(matches!(
                coop_reply(&mut rig.tw, GOD, who, ability, input),
                Err(mush_core::InterfaceError::Invalid(_))
            ));
        }
    }
    for ability in ["coop.enrol", "coop.buyout", "coop.release"] {
        assert!(matches!(
            coop_reply(&mut rig.tw, GOD, who, ability, serde_json::json!({})),
            Err(mush_core::InterfaceError::Unknown(_))
        ));
    }
    assert_eq!(counts(&rig.tw), before);
    assert!(rig.tw.take_module_ops().is_empty());
}

#[test]
fn npc_coop_obeys_the_same_disabled_and_missing_programme_gates() {
    let mut disabled = boot_unsettled(Roster::bare().disabled());
    let modules = Roster::bare()
        .modules()
        .into_iter()
        .filter(|module| module.name() != "content")
        .collect();
    let mut absent = TestWorld::with_modules(modules);
    assert!(tacsim::port::coop::programme_port(absent.world()).is_none());
    for tw in [&mut disabled.tw, &mut absent] {
        for (ability, command) in [
            ("coop.terms", "+coop"),
            ("coop.statement", "+coop/statement"),
        ] {
            let expected = run(tw, GOD, command);
            let Err(mush_core::InterfaceError::Refused(line)) =
                coop_reply(tw, GOD, GOD, ability, serde_json::json!({}))
            else {
                panic!("{ability} must refuse on an unavailable program");
            };
            assert_eq!(line, expected);
        }
    }
}

#[test]
fn npc_coop_statement_reaches_only_the_asker_not_other_people_or_memories() {
    let (mut rig, who) = enrolled();
    let other = pilot(&mut rig, "Other", 2);
    let desk = c05(&rig.tw);
    let clerk = rig
        .tw
        .world_mut()
        .create(mush_core::ObjKind::Npc, "Clerk", GOD, Some(desk))
        .unwrap();
    let profile = mush_npc::AgentProfile {
        interfaces: vec!["coop".into()],
        ..mush_npc::AgentProfile::default()
    };
    rig.tw
        .world_mut()
        .set_attr(
            clerk,
            mush_npc::PROFILE_ATTR,
            mush_core::Attr::json(serde_json::to_value(profile).unwrap(), GOD),
        )
        .unwrap();
    rig.tw
        .world_mut()
        .module_state_mut::<mush_npc::NpcHostState>()
        .unwrap()
        .begin_turn(clerk, 1, 91);
    let payload = serde_json::json!({
        "status": "ok", "npc": clerk, "asker": who,
        "actions": [{ "action": { "action": "use_ability", "name": "coop.statement", "input": {} } }]
    })
    .to_string();
    let mut out = mush_core::Outbox::new();
    rig.tw.engine_mut().step(
        mush_core::Inbound::Apply(mush_core::WorldCommand::ModuleAsyncDone {
            module: "npc".into(),
            actor: clerk,
            correlation: 91,
            payload,
        }),
        &mut out,
        &mut mush_core::Effects::new(),
    );
    let events = out.take();
    let private = said(&rig.tw, &events, who);
    assert!(private.contains("Statement: the Salt Moth"), "{private}");
    assert!(private.contains("25000.00cr available"), "{private}");
    let bystander = said(&rig.tw, &events, other);
    let host = rig
        .tw
        .world()
        .module_state::<mush_npc::NpcHostState>()
        .unwrap();
    let memory = host.runtime(clerk).unwrap().memory.transcript(100_000);
    for text in [bystander, memory] {
        assert!(!text.contains("Salt Moth"), "{text}");
        assert!(!text.contains("25000.00cr"), "{text}");
    }
}

#[test]
fn npc_coop_graduate_statement_tracks_current_title_after_a_transfer() {
    let (mut rig, who) = enrolled();
    let other = pilot(&mut rig, "Other", 2);
    let account = own_account(&rig.tw, who).unwrap();
    let treasury = ceres_map(&rig.tw).treasury.unwrap();
    let minted = run(
        &mut rig.tw,
        GOD,
        &format!("@econ/mint {treasury}={} 10000000", account.0),
    );
    assert!(!minted.contains("Usage"), "{minted}");
    let bought = run(&mut rig.tw, who, "+coop/buyout");
    assert!(
        bought.contains("The Registry writes the title transfer"),
        "{bought}"
    );
    sweep(&mut rig.tw, 31);
    let record = store(&rig.tw).enrolment_of(who).unwrap().clone();
    assert_eq!(record.status, EnrolmentStatus::Graduated);
    for (ability, current) in [
        ("coop.terms", "Your hull: the Salt Moth"),
        ("coop.statement", "the hull is yours"),
    ] {
        let reply = coop_reply(&mut rig.tw, GOD, who, ability, serde_json::json!({})).unwrap();
        assert!(reply.text.contains(current), "{}", reply.text);
    }
    let _ = run(
        &mut rig.tw,
        GOD,
        &format!("@asset/transfer #{}=#{}", record.hull.0, other.0),
    );
    assert_eq!(
        economy(&rig.tw)
            .snapshot()
            .asset(record.hull)
            .unwrap()
            .title_owner,
        PrincipalId::Object(other)
    );
    for (ability, command) in [
        ("coop.terms", "+coop"),
        ("coop.statement", "+coop/statement"),
    ] {
        let expected = run(&mut rig.tw, who, command);
        let reply = coop_reply(&mut rig.tw, GOD, who, ability, serde_json::json!({})).unwrap();
        assert_eq!(reply.text, expected);
        assert!(reply.text.contains("bought out"), "{}", reply.text);
        assert!(!reply.text.contains("Your hull:"), "{}", reply.text);
        assert!(!reply.text.contains("hull is yours"), "{}", reply.text);
    }
    assert_eq!(store(&rig.tw).enrolment_of(who), Some(&record));
}

#[test]
fn room_ambient_publishes_berth_gallery_and_ship_interior_metadata() {
    let (mut rig, who) = enrolled();
    let gallery = c01(&rig.tw);
    teleport(&mut rig.tw, who, gallery);

    let lens = mush_core::TypedStateLens::Detached(mush_core::DetachedTypedState::Test);
    let gallery_view =
        mush_core::output::room_view(rig.tw.registry(), rig.tw.world(), who, gallery, lens)
            .expect("gallery renders");
    let gal_tac = gallery_view
        .ambient
        .get("tacsim")
        .expect("berth gallery emits ambient['tacsim']");
    assert_eq!(
        gal_tac.get("mode").and_then(|v| v.as_str()),
        Some("berth_gallery")
    );
    assert_eq!(
        gal_tac.get("port_entry").and_then(|v| v.as_str()),
        Some("ceres_port")
    );
    assert_eq!(
        gal_tac
            .get("own_hull_docked_here")
            .and_then(|v| v.as_bool()),
        Some(true)
    );
    assert!(
        gallery_view.ambient.contains_key("atlas"),
        "berth gallery also carries ambient['atlas']"
    );
    assert!(
        gallery_view.ambient.contains_key("ic_time"),
        "core ic_time remains intact"
    );

    let _ = run(&mut rig.tw, who, "+ship/board");
    let airlock = location(&rig.tw, who).expect("aboard in airlock");
    let airlock_view =
        mush_core::output::room_view(rig.tw.registry(), rig.tw.world(), who, airlock, lens)
            .expect("airlock renders");
    let ship_tac = airlock_view
        .ambient
        .get("tacsim")
        .expect("hull room emits ambient['tacsim']");
    assert_eq!(
        ship_tac.get("mode").and_then(|v| v.as_str()),
        Some("interior")
    );
    assert_eq!(
        ship_tac.get("room").and_then(|v| v.as_str()),
        Some("airlock")
    );
    assert_eq!(
        ship_tac.get("hull_name").and_then(|v| v.as_str()),
        Some("Salt Moth")
    );
    assert_eq!(ship_tac.get("docked").and_then(|v| v.as_bool()), Some(true));
    assert_eq!(
        ship_tac.get("port").and_then(|v| v.as_str()),
        Some("ceres_port")
    );
    assert!(
        gal_tac.get("docked_hulls").is_none() && ship_tac.get("stowage").is_none(),
        "RoomView.ambient['tacsim'] remains scalar-only without roster/stowage arrays"
    );
}

#[test]
fn port_trade_feed_enforces_venue_gate_post_spread_prices_open_quotes_and_stores_days() {
    let (mut rig, who) = enrolled();
    let gallery = c01(&rig.tw);
    teleport(&mut rig.tw, who, gallery);

    let query_trade = |tw: &mut mush_testkit::TestWorld, actor: ObjId| -> serde_json::Value {
        let (mut out, mut fx) = (mush_core::Outbox::new(), mush_core::Effects::new());
        tw.engine_mut().step(
            mush_core::Inbound::Query {
                conn: 1,
                actor,
                id: 1,
                name: smol_str::SmolStr::new_static(tacsim::client_sync::PORT_TRADE_FEED),
                args: serde_json::json!({}),
            },
            &mut out,
            &mut fx,
        );
        out.events()
            .iter()
            .find_map(|(_, event)| match event {
                mush_proto::OutputEvent::Reply { event, .. } => match event.as_ref() {
                    mush_proto::OutputEvent::Panel { data, .. } => Some(data.clone()),
                    _ => None,
                },
                _ => None,
            })
            .expect("port.trade reply panel")
    };

    let station_frame = query_trade(&mut rig.tw, who);
    assert!(
        station_frame["venue"].as_str().is_some(),
        "station port room exposes market venue: {station_frame}"
    );
    assert_eq!(
        station_frame["ship"]["stowage"]["stores_limit_days"].as_u64(),
        Some(120),
        "Dray provisions limit is reported in crew-days (120), not kg (480)"
    );
    assert!(
        station_frame["berth"]["docked_hulls"]
            .as_array()
            .is_some_and(|a| !a.is_empty()),
        "berth gallery roster is served over port.trade"
    );
    let listings = station_frame["listings"]
        .as_array()
        .expect("listings array");
    let first_ask = listings
        .iter()
        .find(|row| {
            // Doc 50 unit LW.1: strategic ore is restricted on the Ceres board.
            row["side"].as_str() == Some("ask")
                && row["good"].as_str() != Some("strategic_ore")
                && row["available_qty"].as_u64().unwrap_or(0) >= 10
        })
        .expect("at least one live ask at Ceres with >= 10 units");
    let ask_id = first_ask["id"].as_u64().expect("ask id");
    let ask_price = first_ask["unit_price_minor"]
        .as_i64()
        .expect("ask unit_price_minor");

    // Verify canonical `=` right-hand-side quantity syntax (`+market/quote #<id>=10`).
    let quote_out = run(&mut rig.tw, who, &format!("+market/quote #{ask_id}=10"));
    assert!(
        quote_out.contains("Quote #"),
        "expected quote confirmation, got: {quote_out}"
    );

    let after_quote = query_trade(&mut rig.tw, who);
    let open_quotes = after_quote["open_quotes"]
        .as_array()
        .expect("open_quotes array");
    let matching_quote = open_quotes
        .iter()
        .find(|q| q["listing_id"].as_u64() == Some(ask_id) && q["quantity"].as_u64() == Some(10))
        .expect("open_quotes records correlated 10-unit buyer quote");
    assert_eq!(
        matching_quote["unit_price_minor"].as_i64(),
        Some(ask_price),
        "displayed listing price matches actual quote execution price"
    );
    assert_eq!(matching_quote["total_minor"].as_i64(), Some(ask_price * 10));

    // Verify live-world `tacsim.content` omits non-OOC Limbo neighborhoods for regular players,
    // includes them for staff, and passes full secret/lore/vendor/reserve stripping on the live path!
    let live_bundle = tacsim::client_sync::world_content_bundle(rig.tw.world(), who);
    tacsim::client_sync::validate_projected_bundle_cleanliness(&live_bundle)
        .expect("live world bundle strips secrets, lore, hidden exits, and lane vendor stock");
    let ceres_live = live_bundle
        .find("neighborhood.ceres_freeport")
        .expect("ceres_freeport present on live path");
    for hidden in ["secret.slowdown", "exit.c14_c15", "exit.c05_c16"] {
        assert!(
            !ceres_live.json.contains(hidden),
            "hidden entry `{hidden}` leaked in live ceres_freeport"
        );
    }
    for required_id in [
        "neighborhood.ceres_freeport",
        "goods",
        "tacsim.goods",
        "ceres_phobos",
        "dray",
        "dray_p",
        "arena.proving_ground",
        "arena.mars_canyon",
        "arena.winter_valley",
        "arena_atlas.proving_ground",
        "arena_atlas.mars_canyon",
        "arena_atlas.winter_valley",
    ] {
        assert!(
            live_bundle.find(required_id).is_some(),
            "live world bundle must serve `{required_id}`"
        );
    }
    assert!(
        live_bundle.find("neighborhood.staff_lobby").is_none(),
        "live world bundle structurally omits non-OOC Limbo neighborhoods for non-staff players"
    );
    let staff_bundle = tacsim::client_sync::world_content_bundle(rig.tw.world(), mush_core::GOD);
    assert!(
        staff_bundle.find("neighborhood.staff_lobby").is_some(),
        "staff bundle retains staff_lobby"
    );

    // Boarding the docked hull must clear `venue` so hull-room trades refused by
    // `PortVenueGate` are never advertised as executable in place.
    let _ = run(&mut rig.tw, who, "+ship/board");
    let aboard_frame = query_trade(&mut rig.tw, who);
    assert!(
        aboard_frame["venue"].is_null(),
        "hull interior must not advertise an executable market venue: {aboard_frame}"
    );
    assert_eq!(
        aboard_frame["aboard_docked_port"].as_str(),
        Some("Ceres Freeport")
    );
}

/// A JSON value's shape: every object key and every value's type, with an array
/// reduced to its first element's shape. Two frames of the same shape decode the
/// same way, whatever their numbers and names.
fn frame_shape(v: &serde_json::Value) -> serde_json::Value {
    use serde_json::Value;
    match v {
        Value::Object(map) => Value::Object(
            map.iter()
                .map(|(k, child)| (k.clone(), frame_shape(child)))
                .collect(),
        ),
        Value::Array(items) => Value::Array(items.first().map(frame_shape).into_iter().collect()),
        Value::Null => Value::from("null"),
        Value::Bool(_) => Value::from("bool"),
        Value::Number(_) => Value::from("number"),
        Value::String(_) => Value::from("string"),
    }
}

/// **48e L8 (clients:G2, G3, G12): the clients' `port.trade` fixture is a real frame.**
/// The web (`web/src/lib/tacsim/tacsim.test.ts`) and the SSH TUI (`port_walk.rs`)
/// decode `web/src/lib/fixtures/port/port_trade.json`. This test holds that file
/// to the shape the server sends today: a docked First Captain at the gallery with
/// one open quote, so `listings`, `open_quotes`, `ship.stowage.items`, `berth`
/// and the balance are all present. A key the server renames or drops fails here
/// before a client reads a key that is no longer sent. Run with
/// `TACSIM_BLESS=1` to rewrite the fixture from the live frame.
#[test]
fn port_trade_frame_matches_the_clients_shared_fixture() {
    let (mut rig, who) = enrolled();
    let gallery = c01(&rig.tw);
    teleport(&mut rig.tw, who, gallery);
    let query_trade = |tw: &mut mush_testkit::TestWorld, actor: ObjId| -> serde_json::Value {
        let (mut out, mut fx) = (mush_core::Outbox::new(), mush_core::Effects::new());
        tw.engine_mut().step(
            mush_core::Inbound::Query {
                conn: 1,
                actor,
                id: 1,
                name: smol_str::SmolStr::new_static(tacsim::client_sync::PORT_TRADE_FEED),
                args: serde_json::json!({}),
            },
            &mut out,
            &mut fx,
        );
        out.events()
            .iter()
            .find_map(|(_, event)| match event {
                mush_proto::OutputEvent::Reply { event, .. } => match event.as_ref() {
                    mush_proto::OutputEvent::Panel { data, .. } => Some(data.clone()),
                    _ => None,
                },
                _ => None,
            })
            .expect("port.trade reply panel")
    };
    // The sample is a page of the board as the clients' own tests know it, without the bids for the
    // goods of the lode test: those are counted in cases, or are finds, and they alone would fill the page.
    let goods = store(&rig.tw).goods().expect("the goods table").clone();
    let in_cases = |good: &str| {
        goods
            .goods
            .iter()
            .any(|row| row.id.as_str() == good && (row.ledger_unit == "case" || row.is_find))
    };
    let cases: Vec<_> = ceres_map(&rig.tw)
        .vendors
        .values()
        .flat_map(|vendor| vendor.bids.clone())
        .filter(|(good, _)| {
            goods
                .good(good)
                .is_some_and(|good| good.ledger_unit == "case" || good.is_find)
        })
        .map(|(_, bid)| mush_market::ListingId(bid.listing))
        .collect();
    assert_eq!(cases.len(), 22);
    for listing in cases {
        crate::support::with_ctx(&mut rig.tw, |ctx| {
            mush_market::withdraw_listing(ctx, listing)
        })
        .expect("the bid is withdrawn");
    }
    let first = query_trade(&mut rig.tw, who);
    let ask_id = first["listings"]
        .as_array()
        .and_then(|rows| {
            rows.iter().find(|row| {
                // Doc 50 unit LW.1: strategic ore is restricted on the Ceres board.
                row["side"].as_str() == Some("ask")
                    && row["good"].as_str() != Some("strategic_ore")
                    && row["available_qty"].as_u64().unwrap_or(0) >= 10
            })
        })
        .and_then(|row| row["id"].as_u64())
        .expect("a live ask at Ceres with at least 10 units");
    let quoted = run(&mut rig.tw, who, &format!("+market/quote #{ask_id}=2"));
    assert!(quoted.contains("Quote #"), "the quote stands: {quoted}");
    let mut frame = query_trade(&mut rig.tw, who);
    if let Some(prices) = frame["market_bulletins"]["by_good"].as_object_mut() {
        prices.retain(|good, _| !in_cases(good));
    }
    assert!(
        frame["open_quotes"]
            .as_array()
            .is_some_and(|q| !q.is_empty()),
        "the fixture frame carries an open quote: {frame}"
    );
    assert!(
        frame["listings"]
            .as_array()
            .is_some_and(|rows| rows.iter().any(|r| r["side"] == "bid")),
        "the fixture frame carries a bid: {frame}"
    );
    // The fixture's cargo line: the hold holds nothing at enrolment, so one
    // enriched `items` row is planted matching the exact shape `hull_stowage_json` emits.
    if frame["ship"]["stowage"]["items"]
        .as_array()
        .is_some_and(Vec::is_empty)
    {
        frame["ship"]["stowage"]["items"] = serde_json::json!([{
            "good": "metals",
            "label": "metal concentrate",
            "category": "metals",
            "unit": "t",
            "stowage": "stow.bulk",
            "qty": 3,
            "movable_qty": 3,
            "bid_here": null,
            "handing_over_qty": 0,
            "unit_mass_kg": 1000,
            "unit_volume_l": 400,
            "total_mass_kg": 3000,
            "total_volume_l": 1200,
            "reference_minor": 20000,
            "note": "Ceres's export and the Kasei refinery's input.",
            "avg_cost_minor": 20000,
            "avg_cost_text": "200.00cr",
            "total_cost_minor": 60000,
            "total_cost_text": "600.00cr",
            "cost_source": "purchased"
        }]);
    }
    let path = std::path::Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("../../web/src/lib/fixtures/port/port_trade.json");
    if std::env::var_os("TACSIM_BLESS").is_some() {
        let text = serde_json::to_string_pretty(&frame).expect("frame serialises");
        std::fs::write(
            &path,
            format!(
                "{text}
"
            ),
        )
        .expect("fixture written");
    }
    let fixture: serde_json::Value = serde_json::from_str(
        &std::fs::read_to_string(&path).expect("the shared port.trade fixture exists"),
    )
    .expect("the fixture parses");
    assert_eq!(
        frame_shape(&fixture),
        frame_shape(&frame),
        "port_trade.json no longer has the live port.trade shape: rerun with TACSIM_BLESS=1, fix the decoders"
    );
}

/// Daily public port market bulletins & per-hold weighted-average cost basis over `port.trade`:
/// 1. `port.trade` publishes a system-wide daily bulletin covering both Ceres and Stickney public
///    bids/asks without requiring the pilot to have visited Stickney.
/// 2. Mid-day changes do NOT republish until the next IC day ticks; advancing 1 IC day refreshes
///    the daily bulletin cleanly.
/// 3. Buying cargo settles through `CoopProceeds::settled_purchase` and populates enriched
///    `ship.stowage.items` with unit/total mass, volume, `avg_cost_minor`, `total_cost_minor`,
///    and `cost_source == "purchased"`.
#[test]
fn port_trade_emits_daily_market_bulletins_and_cost_basis_after_purchase() {
    let (mut rig, who) = enrolled();
    let gallery = c01(&rig.tw);
    teleport(&mut rig.tw, who, gallery);

    let query_trade = |tw: &mut mush_testkit::TestWorld, actor: ObjId| -> serde_json::Value {
        let (mut out, mut fx) = (mush_core::Outbox::new(), mush_core::Effects::new());
        tw.engine_mut().step(
            mush_core::Inbound::Query {
                conn: 1,
                actor,
                id: 1,
                name: smol_str::SmolStr::new_static(tacsim::client_sync::PORT_TRADE_FEED),
                args: serde_json::json!({}),
            },
            &mut out,
            &mut fx,
        );
        out.events()
            .iter()
            .find_map(|(_, event)| match event {
                mush_proto::OutputEvent::Reply { event, .. } => match event.as_ref() {
                    mush_proto::OutputEvent::Panel { data, .. } => Some(data.clone()),
                    _ => None,
                },
                _ => None,
            })
            .expect("port.trade reply panel")
    };

    // Fire port tick so today's daily bulletin is persisted into TacsimStore.
    sweep(&mut rig.tw, 65);
    let before = query_trade(&mut rig.tw, who);
    let bulletin = &before["market_bulletins"];
    assert_eq!(bulletin["cadence"], serde_json::json!("daily"));
    let published_day_0 = bulletin["published_ic_day"]
        .as_i64()
        .expect("published_ic_day is integer");
    let metals_quotes = bulletin["by_good"]["metals"]
        .as_array()
        .expect("daily bulletin includes metals across ports");
    assert!(
        metals_quotes
            .iter()
            .any(|q| q["venue"].as_str() == Some("stickney")
                && q["best_bid_minor"].as_i64().unwrap_or(0) > 0),
        "daily bulletin exposes Stickney's public metals bid while pilot is still at Ceres: {metals_quotes:?}"
    );
    assert!(
        metals_quotes
            .iter()
            .any(|q| q["venue"].as_str() == Some("ceres")
                && q["is_current_port"] == serde_json::json!(true)),
        "daily bulletin flags pilot's current port: {metals_quotes:?}"
    );

    // Mid-day port tick does NOT republish the daily bulletin.
    let published_secs_0 = bulletin["published_ic_secs"].as_i64().unwrap_or(0);
    sweep(&mut rig.tw, 65);
    let midday = query_trade(&mut rig.tw, who);
    assert_eq!(
        midday["market_bulletins"]["published_ic_secs"].as_i64(),
        Some(published_secs_0),
        "daily bulletin stays pinned within the same IC day"
    );

    // Advancing past 1 IC day (86_400 IC seconds on the test clock) publishes the next day's bulletin.
    sweep(&mut rig.tw, 86_400 + 65);
    let next_day = query_trade(&mut rig.tw, who);
    assert!(
        next_day["market_bulletins"]["published_ic_day"]
            .as_i64()
            .unwrap_or(published_day_0)
            > published_day_0,
        "daily bulletin republishes on the next IC day"
    );

    // Buy 2t of metals at Ceres and let economy + market settle it into the Dray's hold.
    let metals_ask = before["listings"]
        .as_array()
        .and_then(|rows| {
            rows.iter().find(|r| {
                r["side"].as_str() == Some("ask")
                    && r["good"].as_str() == Some("metals")
                    && r["available_qty"].as_u64().unwrap_or(0) >= 2
            })
        })
        .expect("live metals ask at Ceres");
    let ask_id = metals_ask["id"].as_u64().expect("ask id");
    let unit_price_minor = metals_ask["unit_price_minor"].as_i64().expect("unit price");
    let buy_out = run(
        &mut rig.tw,
        who,
        &format!("+market/buy #{ask_id}=2 go max={}", unit_price_minor * 2),
    );
    assert!(
        buy_out.contains("Agreed") || buy_out.contains("Contract #"),
        "atomic buy succeeded: {buy_out}"
    );
    // Land the staged Draw + settle through market/economy sweeps into the hold vault.
    for _ in 0..8 {
        let mut submits = Vec::new();
        while let Some(submit) = rig.tw.engine_mut().take_authoritative_submit() {
            submits.push(*submit);
        }
        for submit in &submits {
            land_typed(&mut rig, submit).expect("staged market lot draw lands");
        }
        sweep(&mut rig.tw, 65);
    }

    let after = query_trade(&mut rig.tw, who);
    let items = after["ship"]["stowage"]["items"]
        .as_array()
        .expect("stowage items array");
    let metals_item = items
        .iter()
        .find(|it| it["good"].as_str() == Some("metals"))
        .unwrap_or_else(|| panic!("expected metals in stowage items after buy: {after}"));
    assert_eq!(metals_item["qty"].as_u64(), Some(2));
    assert_eq!(metals_item["unit_mass_kg"].as_u64(), Some(1000));
    assert_eq!(metals_item["unit_volume_l"].as_u64(), Some(400));
    assert_eq!(metals_item["total_mass_kg"].as_u64(), Some(2000));
    assert_eq!(metals_item["total_volume_l"].as_u64(), Some(800));
    assert_eq!(
        metals_item["avg_cost_minor"].as_i64(),
        Some(unit_price_minor)
    );
    assert_eq!(
        metals_item["total_cost_minor"].as_i64(),
        Some(unit_price_minor * 2)
    );
    assert_eq!(metals_item["cost_source"].as_str(), Some("purchased"));
}

/// The share frozen on `who`'s enrollment (`{who}Acct`, `seed`).
fn share_of(rig: &Rig, who: &str, seed: i64) -> u32 {
    match store(&rig.tw).enrolment_state(account(&format!("{who}Acct"), seed)) {
        EnrolmentState::Present(e) => e.share_permille,
        other => panic!("{who}'s enrollment: {other:?}"),
    }
}

/// **Doc 50 cut KC.4: the Co-op's share by control** (Q-50-7). Under the Co-op's own hold of the
/// Kirkwood approach a new captain signs at the programme's quarter (250‰). Once the Republic
/// holds it, `+coop` offers three tenths (300‰), in the registrar's line and the terms line, and a
/// new captain signs at it; the first captain's enrollment keeps the quarter it was signed at.
#[test]
fn kc4_new_enrollments_sign_at_the_holders_share_and_standing_ones_keep_theirs() {
    let mut rig = boot(Roster::bare());
    let first = pilot(&mut rig, "First", 41);
    let terms = run(&mut rig.tw, first, "+coop");
    assert!(
        terms.contains("a quarter of your trading margin")
            && terms.contains("250‰ of trading margin"),
        "{terms}"
    );
    let out = enrol(&mut rig, first, "Early Bird");
    assert!(out.contains("Early Bird"), "{out}");
    assert_eq!(share_of(&rig, "First", 41), 250);

    let depot = cid("kirkwood_depot");
    let region = tacsim::polity::control_at(rig.tw.world(), &depot)
        .expect("Kirkwood is seeded")
        .region;
    let republic = tacsim::polity::polity(rig.tw.world(), "republic").expect("the Republic");
    crate::support::with_ctx(&mut rig.tw, |ctx| {
        mush_faction::write_control(
            ctx,
            mush_faction::ControlWrite::new(region, republic, mush_faction::ControlKind::DeFacto),
        )
    })
    .expect("the flip");

    let second = pilot(&mut rig, "Second", 42);
    let terms = run(&mut rig.tw, second, "+coop");
    assert!(
        terms.contains("three tenths of your trading margin")
            && terms.contains("300‰ of trading margin"),
        "{terms}"
    );
    let out = enrol(&mut rig, second, "Late Bird");
    assert!(out.contains("Late Bird"), "{out}");
    assert_eq!(
        share_of(&rig, "Second", 42),
        300,
        "signs at the holder's share"
    );
    assert_eq!(
        share_of(&rig, "First", 41),
        250,
        "a standing enrollment keeps its terms"
    );
}

/// Review B-57 / T-6: the open-locker branch of `port.trade` (`locker_stowage_json`) projects
/// the opened locker vault id, stored item mass/volume, itemized lots, and daily rent using
/// the shared `locker::daily_rent_minor` helper.
#[test]
fn review_b57_port_trade_open_locker_branch_projects_vault_items_and_daily_rent() {
    let mut rig = crate::driving_rig::stocked();
    let (owner, row) =
        crate::hull_resale_ex2::owner_of_her(&mut rig, "LockerOwner", 77, "Iron Wren");
    let hold_vault = crate::driving_rig::hold_vault_of(&rig.tw, &row);
    crate::driving_rig::seed_hold(&mut rig, &row, "metals", 5, 4_899);
    crate::hull_resale_ex2::exchange(&mut rig, owner);

    let query_trade = |tw: &mut mush_testkit::TestWorld, actor: ObjId| -> serde_json::Value {
        let (mut out, mut fx) = (mush_core::Outbox::new(), mush_core::Effects::new());
        tw.engine_mut().step(
            mush_core::Inbound::Query {
                conn: 1,
                actor,
                id: 1,
                name: smol_str::SmolStr::new_static(tacsim::client_sync::PORT_TRADE_FEED),
                args: serde_json::json!({}),
            },
            &mut out,
            &mut fx,
        );
        out.events()
            .iter()
            .find_map(|(_, event)| match event {
                mush_proto::OutputEvent::Reply { event, .. } => match event.as_ref() {
                    mush_proto::OutputEvent::Panel { data, .. } => Some(data.clone()),
                    _ => None,
                },
                _ => None,
            })
            .expect("port.trade reply panel")
    };

    let closed_frame = query_trade(&mut rig.tw, owner);
    assert_eq!(closed_frame["locker"]["open"], serde_json::json!(false));

    let open_out = run(&mut rig.tw, owner, "+locker/open");
    assert!(
        open_out.contains("locker") || open_out.contains("open"),
        "locker open reply: {open_out}"
    );
    let opened_empty = query_trade(&mut rig.tw, owner);
    assert_eq!(opened_empty["locker"]["open"], serde_json::json!(true));
    let locker_vault = opened_empty["locker"]["vault_id"]
        .as_u64()
        .expect("opened locker exposes numeric vault_id");

    let move_out = run(
        &mut rig.tw,
        owner,
        &format!("@inv/move {}/metals:3={locker_vault}", hold_vault.0),
    );
    let queued = crate::driving_rig::drain(&mut rig.tw);
    assert!(
        !queued.is_empty(),
        "expected locker move to queue: {move_out}"
    );
    crate::driving_rig::land_quietly(&mut rig, &queued);

    let open_stocked = query_trade(&mut rig.tw, owner);
    assert_eq!(open_stocked["locker"]["open"], serde_json::json!(true));
    assert_eq!(
        open_stocked["locker"]["vault_id"].as_u64(),
        Some(locker_vault)
    );
    assert_eq!(open_stocked["locker"]["mass_kg"].as_u64(), Some(3_000));
    assert_eq!(open_stocked["locker"]["volume_l"].as_u64(), Some(1_200));
    assert_eq!(
        open_stocked["locker"]["rate_minor"].as_i64(),
        Some(tacsim::port::locker::daily_rent_minor(3_000))
    );
    let locker_items = open_stocked["locker"]["items"]
        .as_array()
        .expect("locker items array");
    assert!(
        locker_items
            .iter()
            .any(|it| it["good"].as_str() == Some("metals") && it["qty"].as_u64() == Some(3)),
        "open locker branch projects stored metals lot: {open_stocked}"
    );

    // B-432: while the goods do not read, nothing is said of the locker, as of the hold. It is not
    // shown as empty, with no rent.
    use crate::in3_order_contract::{families, read_through};
    let (_, dark) = families(&crate::driving_rig::stocked());
    let (industry, _) = families(&rig);
    read_through(&mut rig, &industry, &dark);
    let unread = query_trade(&mut rig.tw, owner);
    assert_eq!(unread["ship"]["stowage"], serde_json::Value::Null);
    assert_eq!(unread["locker"], serde_json::Value::Null, "{unread}");
}

fn finance(rig: &mut Rig, who: ObjId) -> serde_json::Value {
    crate::support::pull_feed(
        &mut rig.tw,
        who,
        tacsim::port_finance_feed::PORT_FINANCE_FEED,
        serde_json::json!({ "sections": ["coop", "obligations", "contracts"] }),
    )
}

/// Open a one-time debt of `minor` from `who` to the Trust, as a rig lease's charge is.
fn charge(rig: &mut Rig, who: ObjId, minor: i64) -> u64 {
    charge_due_in(rig, who, minor, 28 * 86_400)
}

/// [`charge`], due `ic_secs` from now.
fn charge_due_in(rig: &mut Rig, who: ObjId, minor: i64, ic_secs: i64) -> u64 {
    let own = own_account(&rig.tw, who).expect("the pilot's account");
    let trusts = trust_account(&rig.tw);
    crate::support::with_ctx(&mut rig.tw, |ctx| {
        let namespace = tacsim::surface::retrieval::DEBT_NAMESPACE;
        let amount = mush_economy::Amount::from_minor(minor);
        let due = ctx.w.world_ic_now().at + ic_secs;
        mush_economy::create_debt_due(ctx, (own, trusts), amount, namespace, due)
    })
    .expect("the debt")
    .0
}

/// **B-497: a debt row carries no account number its reader may not view.** The pilot owes the
/// Trust a charge. `@obligation/show` names the pilot's own account and prints "an account" for
/// the Trust's, and `port.finance` sends the one number and a null.
#[test]
fn b497_a_debt_names_only_the_accounts_its_reader_may_view() {
    let (mut rig, who) = enrolled();
    let own = own_account(&rig.tw, who).expect("the pilot's account");
    let debt = charge(&mut rig, who, 12_500);
    let shown = run(&mut rig.tw, who, &format!("@obligation/show {debt}"));
    assert!(shown.contains("an account"), "{shown}");

    let frame = finance(&mut rig, who);
    let row = &frame["obligations"]["rows"][0];
    assert_eq!(row["id"], debt, "{frame}");
    assert_eq!(row["role"], "debtor");
    assert_eq!(row["debit_account_id"], own.0);
    assert_eq!(
        row["credit_account_id"],
        serde_json::Value::Null,
        "the Trust's account #{} is not the pilot's to read",
        trust_account(&rig.tw).0
    );
}

/// **B-495, B-502: the debts of `port.finance` are those of `+debts`.** The charter's placeholder
/// rent is in neither. A charge is in both with its creditor, and the feed says of each debt what
/// `+debts/pay` does with it.
#[test]
fn b495_the_debts_are_those_that_the_debts_command_lists_and_pays() {
    let (mut rig, who) = enrolled();
    let lease = lease_of(&rig.tw, who);
    let rent = ObligationCause::Contract(lease);
    let snapshot = economy(&rig.tw).snapshot();
    assert!(snapshot.obligations().any(|o| o.cause == rent));
    let out = run(&mut rig.tw, who, "+debts");
    assert!(out.contains(tacsim::surface::retrieval::NO_DEBTS), "{out}");
    let frame = finance(&mut rig, who);
    assert_eq!(frame["obligations"]["total"], 0, "{frame}");
    assert_eq!(frame["contracts"]["rows"][0]["is_personal"], true);

    let small = charge(&mut rig, who, 12_500);
    let large = charge(&mut rig, who, 9_000_000_000);
    let listed = run(&mut rig.tw, who, "+debts");
    let frame = finance(&mut rig, who);
    let rows = frame["obligations"]["rows"].as_array().expect("the debts");
    assert_eq!(rows.len(), 2, "{frame}");
    let rows: Vec<serde_json::Value> = [small, large]
        .iter()
        .map(|id| rows.iter().find(|row| row["id"] == *id).cloned())
        .map(|row| row.unwrap_or_else(|| panic!("both charges: {frame}")))
        .collect();
    for row in &rows {
        let creditor = row["counterparty"]["name"].as_str().expect("the creditor");
        let line = format!(
            "#{}  {} to {creditor}",
            row["id"],
            row["amount_text"].as_str().expect("the amount")
        );
        assert!(listed.contains(&line), "{line} in {listed}");
        assert_eq!(row["cause"], "charge");
        assert_eq!(row["due"]["clock"], "ic");
        assert_eq!(row["repeats"], false);
    }
    let blocked = rows[1]["pay_blocked_text"].as_str().expect("a reason");
    assert_eq!(rows[1]["can_pay"], false);
    let out = run(&mut rig.tw, who, &format!("+debts/pay {large}"));
    assert!(out.contains(blocked), "{blocked}: {out}");
    assert_eq!(rows[0]["can_pay"], true, "{}", rows[0]);
    assert_eq!(rows[0]["pay_blocked_text"], serde_json::Value::Null);
    let out = run(&mut rig.tw, who, &format!("+debts/pay {small}"));
    assert!(out.contains(&format!("Debt #{small} paid")), "{out}");
    assert_eq!(finance(&mut rig, who)["obligations"]["total"], 1);
}

/// **B-495: a charge whose date passes while it is suspended is still a debt.** It has no next
/// date then, as the charter's placeholder rent has none, but once staff put it back `+debts` lists
/// it and `+debts/pay` takes it, and so the feed says.
#[test]
fn b495_a_charge_that_was_suspended_past_its_date_is_still_a_debt() {
    let (mut rig, who) = enrolled();
    let debt = charge_due_in(&mut rig, who, 12_500, 60);
    let told = |rig: &mut Rig| {
        let frame = finance(rig, who);
        assert_eq!(frame["obligations"]["total"], 1);
        let row = &frame["obligations"]["rows"][0];
        assert_eq!(row["id"], debt, "{frame}");
        assert_eq!(row["missed_total"], 0, "{frame}");
        let due = row["due"].is_null();
        (row["status"].clone(), due, row["can_pay"].clone())
    };
    let out = run(
        &mut rig.tw,
        GOD,
        &format!("@obligation/suspend {debt}=a check"),
    );
    assert!(out.contains("suspended"), "{out}");
    let suspended = (serde_json::json!("suspended"), true, false.into());
    assert_eq!(told(&mut rig), suspended);
    sweep(&mut rig.tw, 120);
    assert_eq!(told(&mut rig), suspended);

    let _ = run(&mut rig.tw, GOD, &format!("@obligation/resume {debt}"));
    let listed = run(&mut rig.tw, who, "+debts");
    assert!(listed.contains(&format!("#{debt}  ")), "{listed}");
    let owed = (serde_json::json!("active"), true, true.into());
    assert_eq!(told(&mut rig), owed);
    let out = run(&mut rig.tw, who, &format!("+debts/pay {debt}"));
    assert!(out.contains(&format!("Debt #{debt} paid")), "{out}");
    assert_eq!(finance(&mut rig, who)["obligations"]["total"], 0);
}

/// **B-496: an organization's debt is not called its officer's own.** `+debts` does not list it,
/// `+debts/pay` refuses it, and the feed says whose it is and puts the officer's own first.
#[test]
fn b496_an_organizations_debt_says_which_organizations_it_is() {
    let (mut rig, who) = enrolled();
    for line in [
        "@org/create Brask".to_owned(),
        format!("@account/open org:Brask={}", tacsim::CREDIT),
        format!("@org/grant #{}=Brask economy.account.post", who.0),
    ] {
        let out = run(&mut rig.tw, GOD, &line);
        assert!(!out.contains("Permission denied"), "{line}: {out}");
    }
    let own = charge(&mut rig, who, 100);
    let (org, account) = economy(&rig.tw)
        .snapshot()
        .accounts()
        .filter_map(|a| match a.owner {
            PrincipalId::Organization(org) => Some((org, a.id)),
            _ => None,
        })
        .last()
        .expect("the organization's account");
    let trusts = trust_account(&rig.tw);
    let line = format!("@obligation/create {account}={trusts} 4000000 every=ic:86400 start=86400");
    let out = run(&mut rig.tw, GOD, &line);
    assert!(out.contains("created"), "{out}");

    let frame = finance(&mut rig, who);
    let rows = &frame["obligations"]["rows"];
    assert_eq!(rows[0]["id"], own, "{frame}");
    assert_eq!(rows[0]["is_personal"], true);
    let theirs = &rows[1];
    assert_eq!(theirs["is_personal"], false, "{frame}");
    assert_eq!(theirs["organization_id"], org.0);
    assert_eq!(theirs["organization_name"], "Brask");
    // Staff made it by hand, and `@obligation/show` tells the officer only of "an account".
    assert_eq!(theirs["counterparty"], serde_json::Value::Null);
    assert_eq!(theirs["repeat_ic_secs"], 86_400);
    assert_eq!(theirs["can_pay"], false);
    let blocked = theirs["pay_blocked_text"].as_str().expect("a reason");
    let out = run(&mut rig.tw, who, &format!("+debts/pay {}", theirs["id"]));
    assert!(out.contains(blocked), "{blocked}: {out}");
}

/// **B-499: the buyout gap is there while the pilot can buy her, and at no other time.** It is
/// null once the buyout is filed, when she is theirs, and after the charter has ended.
#[test]
fn b499_the_buyout_gap_is_only_there_while_she_can_be_bought() {
    let gap = |rig: &mut Rig, who| {
        let coop = finance(rig, who)["coop"].clone();
        assert_eq!(
            coop["buyout_gap_text"].is_null(),
            coop["buyout_gap_minor"].is_null()
        );
        (coop["status"].clone(), coop["buyout_gap_minor"].clone())
    };
    let status = |word: &str| serde_json::json!(word);
    let null = serde_json::Value::Null;

    let (mut rig, who) = enrolled();
    let buyout = store(&rig.tw).enrolment_of(who).expect("hers").buyout_minor;
    let account = own_account(&rig.tw, who).expect("the pilot's account");
    let missing = buyout - balance(&rig.tw, account);
    assert!(missing > 0);
    assert_eq!(gap(&mut rig, who), (status("active"), missing.into()));
    let treasury = ceres_map(&rig.tw).treasury.expect("a treasury");
    let mint = format!("@econ/mint {treasury}={} {buyout}", account.0);
    let _ = run(&mut rig.tw, GOD, &mint);
    assert_eq!(gap(&mut rig, who), (status("active"), 0.into()));
    let out = run(&mut rig.tw, who, "+coop/buyout");
    assert!(
        out.contains("The Registry writes the title transfer"),
        "{out}"
    );
    assert_eq!(gap(&mut rig, who), (status("buyout_pending"), null.clone()));
    sweep(&mut rig.tw, 31);
    assert_eq!(gap(&mut rig, who), (status("graduated"), null.clone()));

    let (mut rig, who) = enrolled();
    let lease = lease_of(&rig.tw, who);
    let _ = rig.tw.run(GOD, &format!("@contract/cancel #{}", lease.0));
    assert_eq!(gap(&mut rig, who), (status("revoked"), null));
}

/// **B-491: the order book is whole at a shipped port.** Ceres prices 27 goods and the list stopped
/// at 24, so water ice, then the last by its code, never had a row. The last is now wire gold.
#[test]
fn b491_the_order_book_has_every_good_ceres_prices() {
    let (mut rig, who) = enrolled();
    let frame = crate::support::pull_feed(
        &mut rig.tw,
        who,
        tacsim::port_finance_feed::PORT_FINANCE_FEED,
        serde_json::json!({ "sections": ["order_depth"] }),
    );
    let book = &frame["order_depth"];
    let rows = book["rows"].as_array().expect("the order book");
    let last = rows.last().map(|row| &row["good_label"]);
    assert_eq!(last, Some(&serde_json::json!("wire gold")), "{book}");
    assert!(rows.iter().any(|row| row["good_label"] == "water ice"));
    assert_eq!(book["total"], serde_json::json!(rows.len()));
    assert_eq!(book["truncated"], false);
}

/// The gates of the Co-op's desk in `port.finance`: the section, the act and the command.
const COOP_GATES: [(&str, &str, &str); 3] = [
    ("coop", "buy_out", "+coop/buyout"),
    ("coop", "release", "+coop/release"),
    ("coop_offer", "enroll", "+coop/enroll Night Ferry"),
];

/// What `who` reads of the Co-op: their statement and what it offers. **Every act that the feed says
/// no to is refused with the text beside it**, and none of the refusals changes the feed.
fn coop_agrees(rig: &mut Rig, who: ObjId) -> (serde_json::Value, serde_json::Value) {
    let read = |rig: &mut Rig| {
        let asked = serde_json::json!({ "sections": ["coop", "coop_offer"] });
        let feed = tacsim::port_finance_feed::PORT_FINANCE_FEED;
        let frame = crate::support::pull_feed(&mut rig.tw, who, feed, asked);
        (frame["coop"].clone(), frame["coop_offer"].clone())
    };
    let shown = read(rig);
    for (section, act, command) in COOP_GATES {
        let row = if section == "coop" {
            &shown.0
        } else {
            &shown.1
        };
        if row.is_null() {
            continue;
        }
        let blocked = row[format!("{act}_blocked_text")].as_str();
        assert_eq!(row[format!("can_{act}")], blocked.is_none(), "{act}: {row}");
        if let Some(blocked) = blocked {
            assert_eq!(run(&mut rig.tw, who, command).trim(), blocked, "{command}");
        }
    }
    assert_eq!(read(rig), shown, "a refusal changed something");
    shown
}

/// The refusal of `act`, which the feed must refuse.
fn coop_refusal<'a>(row: &'a serde_json::Value, act: &str) -> &'a str {
    let blocked = row[format!("{act}_blocked_text")].as_str();
    blocked.unwrap_or_else(|| panic!("{act} is open: {row}"))
}

/// Who is told that their `coop` changed since the last time.
fn told_of_coop(rig: &mut Rig) -> Vec<ObjId> {
    let now = rig.tw.world().now().saturating_add(2);
    rig.tw.set_now(now);
    let mut out = mush_core::Outbox::new();
    let engine = rig.tw.engine_mut();
    mush_core::panel_changes::send_due(&mut engine.world, &engine.registry, &mut out);
    let numbers = out.events().iter().filter_map(|(audience, event)| {
        let (Audience::Actor(who), OutputEvent::Panel { feed, data, .. }) = (audience, event)
        else {
            return None;
        };
        let number = data["revisions"]["port.finance/coop"].as_u64();
        number
            .filter(|_| feed == "panel.changed")
            .map(|n| (*who, n))
    });
    let heard = rig.coop_heard.clone();
    rig.coop_heard.extend(numbers);
    let news = rig.coop_heard.iter();
    news.filter(|(who, n)| heard.get(who) != Some(n))
        .map(|(who, _)| *who)
        .collect()
}

/// **Every gate of the Co-op's desk is the answer of its command** (doc 53c CL.28b), from the terms to
/// a second charter, and the offer has the figures that `+coop` quotes. A change of the books is told
/// to the captain whose they are and to nobody else.
#[test]
fn the_coops_desk_answers_as_its_gates_say() {
    let mut rig = boot(Roster::bare());
    let who = pilot(&mut rig, "Pilot", 1);
    let desk = c05(&rig.tw);
    let gallery = c01(&rig.tw);
    let nobody = rig.tw.spawn_player("Nobody");
    teleport(&mut rig.tw, nobody, desk);
    let _ = told_of_coop(&mut rig);

    // ---- One who never signed ----
    let (statement, offer) = coop_agrees(&mut rig, who);
    assert!(statement.is_null(), "{statement}");
    assert_eq!(offer["can_enroll"], true, "{offer}");
    assert_eq!(offer["pays_stake"], true);
    assert_eq!(offer["ship_class"], "Dray");
    assert_eq!(offer["cargo_limit_kg"], 100_000);
    assert_eq!(offer["port"], "ceres_port");
    assert_eq!(offer["dormancy_utc_secs"], 7 * 24 * 60 * 60);
    let terms = run(&mut rig.tw, who, "+coop");
    let word = |key: &str| offer[key].as_str().expect("a word").to_owned();
    for quoted in [
        format!("Terms: a {} stake", word("stake_text")),
        format!("; {}‰ of trading margin", offer["share_permille"]),
        format!("and {} of your trading margin", word("share_words")),
        "Go a real week without a departure".to_owned(),
        format!("buyout {}, fixed at signing", word("buyout_text")),
        format!(
            "Drays free: {} of {}.",
            offer["free_ship_count"], offer["ship_count"]
        ),
        format!(
            "Enroll at the {} in {}",
            word("office_name"),
            word("port_name")
        ),
    ] {
        assert!(terms.contains(&quoted), "{quoted}: {terms}");
    }
    let (_, offer) = coop_agrees(&mut rig, nobody);
    assert_eq!(coop_refusal(&offer, "enroll"), NO_ACCOUNT_MATCH);
    teleport(&mut rig.tw, who, gallery);
    let (_, offer) = coop_agrees(&mut rig, who);
    assert!(coop_refusal(&offer, "enroll").contains("is signed at the"));
    teleport(&mut rig.tw, who, desk);
    assert_eq!(told_of_coop(&mut rig), [], "nobody signed");

    // ---- The charter ----
    let out = enrol(&mut rig, who, "Salt Moth");
    assert!(out.contains("now the Salt Moth"), "{out}");
    assert_eq!(told_of_coop(&mut rig), [who]);
    let row = ceres_map(&rig.tw).hulls[0].clone();
    let hold = hold_vault(&rig.tw, &row);
    seed_pool(&mut rig, hold, "propellant", 53, LotId(1));
    seed_pool(&mut rig, hold, "provisions", 19, LotId(2));
    let (statement, signed) = coop_agrees(&mut rig, who);
    assert_eq!(statement["stake_minor"], offer["stake_minor"]);
    assert_eq!(statement["buyout_minor"], offer["buyout_minor"]);
    assert_eq!(statement["share_permille"], offer["share_permille"]);
    assert_eq!(statement["in_force"], true, "{statement}");
    assert_eq!(statement["title_is_own"], false);
    assert!(coop_refusal(&statement, "buy_out").starts_with("The buyout is 90000.00cr"));
    assert_eq!(statement["can_release"], true);
    let forfeits = serde_json::json!({ "reaction_mass_t": 53, "crew_days": 19 });
    assert_eq!(statement["release_forfeits"], forfeits);
    assert_eq!(coop_refusal(&signed, "enroll"), ENROLLED_ONCE);
    assert_eq!(signed["free_ship_count"], 7);
    assert_eq!(signed["pays_stake"], false);
    // Another character of the account reads no statement, and may not sign.
    let alt = pilot_on(&mut rig, "Alt", account("PilotAcct", 1));
    let (statement, offer) = coop_agrees(&mut rig, alt);
    assert!(statement.is_null(), "{statement}");
    assert_eq!(coop_refusal(&offer, "enroll"), ENROLLED_ONCE);
    assert_eq!(offer["pays_stake"], false);
    teleport(&mut rig.tw, who, gallery);
    let (statement, _) = coop_agrees(&mut rig, who);
    let refused = coop_refusal(&statement, "release");
    assert!(
        refused.starts_with("A charter is handed back at"),
        "{refused}"
    );

    // ---- Handed back ----
    teleport(&mut rig.tw, who, desk);
    let out = run(&mut rig.tw, who, "+coop/release");
    let left = "The 53 t of reaction mass and 19 crew-days aboard stay with her.";
    assert!(out.contains(left), "{out}");
    assert_eq!(told_of_coop(&mut rig), [who]);
    let (statement, offer) = coop_agrees(&mut rig, who);
    assert_eq!(statement["status"], "revoked");
    assert_eq!(statement["in_force"], false);
    // Her hold is the Trust's now.
    assert_eq!(statement["release_forfeits"], serde_json::Value::Null);
    assert_eq!(statement["can_buy_out"], false);
    assert_eq!(statement["can_release"], false);
    assert_eq!(offer["can_enroll"], true, "{offer}");
    assert_eq!(offer["pays_stake"], false);

    // ---- The other character signs, and the first one's statement is gone ----
    let out = enrol(&mut rig, alt, "Second Wind");
    assert!(out.contains("No second stake"), "{out}");
    let mut told = told_of_coop(&mut rig);
    told.sort_unstable();
    assert_eq!(told, [who, alt]);
    let (statement, _) = coop_agrees(&mut rig, who);
    assert!(statement.is_null(), "{statement}");
    seed_pool(&mut rig, hold, "metals", 5, LotId(3));
    let (statement, _) = coop_agrees(&mut rig, alt);
    let refused = coop_refusal(&statement, "release");
    assert!(refused.contains("still carries cargo"), "{refused}");
}

/// **A captain who can pay may buy her out, once** (doc 53c CL.28b): the feed says so while the lease
/// stands and she lies at Ceres, and whose she is after it. While a lease is disputed nobody may buy
/// or release, and the captain is told of it though the books stay as they were.
#[test]
fn a_captain_who_can_pay_is_offered_the_buyout_once() {
    let (mut rig, who) = enrolled();
    let _ = told_of_coop(&mut rig);
    let purse = own_account(&rig.tw, who).expect("the pilot's account");
    let treasury = ceres_map(&rig.tw).treasury.expect("a treasury");
    let mint = format!("@econ/mint {treasury}={} 9000000", purse.0);
    let _ = run(&mut rig.tw, GOD, &mint);
    let (statement, _) = coop_agrees(&mut rig, who);
    assert_eq!(statement["can_buy_out"], true, "{statement}");
    let out = run(&mut rig.tw, who, "+coop/buyout");
    assert!(out.contains("writes the title transfer"), "{out}");
    assert_eq!(told_of_coop(&mut rig), [who]);
    let (statement, offer) = coop_agrees(&mut rig, who);
    assert_eq!(statement["status"], "buyout_pending");
    assert_eq!(statement["title_is_own"], false);
    assert_eq!(coop_refusal(&offer, "enroll"), ENROLLED_ONCE);
    sweep(&mut rig.tw, 31);
    assert_eq!(told_of_coop(&mut rig), [who]);
    let (statement, offer) = coop_agrees(&mut rig, who);
    assert_eq!(statement["status"], "graduated");
    assert_eq!(statement["title_is_own"], true, "{statement}");
    let hers = tacsim::port::buyout::ALREADY_GRADUATED
        .replace("{name}", "Salt Moth")
        .replace("{mark}", "FPC-D-0401");
    for act in ["buy_out", "release"] {
        assert_eq!(coop_refusal(&statement, act), hers);
    }
    let graduated = tacsim::port::coop::GRADUATED_ONCE;
    assert_eq!(coop_refusal(&offer, "enroll"), graduated);

    let (mut rig, who) = enrolled();
    let _ = told_of_coop(&mut rig);
    let lease = lease_of(&rig.tw, who);
    let _ = run(&mut rig.tw, who, &format!("@contract/dispute #{}", lease.0));
    assert_eq!(told_of_coop(&mut rig), [who]);
    let (statement, _) = coop_agrees(&mut rig, who);
    assert_eq!(statement["status"], "active");
    assert_eq!(statement["in_force"], false);
    let dark = CHARTER_NOT_IN_FORCE
        .replace("{name}", "Salt Moth")
        .replace("{mark}", "FPC-D-0401");
    for act in ["buy_out", "release"] {
        assert_eq!(coop_refusal(&statement, act), dark);
    }
}

/// **The desk signs no captain who is behind with a debt** (Q-41-13), and `can_enroll` says so with the
/// line that `+coop/enroll` gives.
#[test]
fn a_captain_behind_with_a_debt_is_not_offered_a_charter() {
    let (mut rig, who) = enrolled();
    let _ = run(&mut rig.tw, who, "+coop/release");
    let (_, offer) = coop_agrees(&mut rig, who);
    assert_eq!(offer["can_enroll"], true, "{offer}");
    let _ = charge_due_in(&mut rig, who, 9_000_000_000, 60);
    sweep(&mut rig.tw, 120);
    let (_, offer) = coop_agrees(&mut rig, who);
    let refused = coop_refusal(&offer, "enroll");
    assert!(refused.contains("in delinquent debts"), "{refused}");
}
