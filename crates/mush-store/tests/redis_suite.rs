//! The shared behavior suite (plus Redis-only tests: index bootstrap +
//! search, native TTL bans) against a **live Redis 8**, gated on the
//! `REDIS_URL` env var.
//!
//! Every test is explicitly ignored during an ordinary local run so the test
//! harness reports the missing live dependency as `ignored`, never as a
//! passing Lua proof. Linux CI runs this target with `--ignored` and a
//! `REDIS_URL`; explicitly running it without that variable is an error.
//!
//! **WARNING:** these tests delete every `obj:*`, `account:*`, `ban:*`,
//! `token:*`, `meta:*`, `mod:*`, and `auth:*` key in the configured database
//! between phases — module data (channels, mail, jobs) and retained
//! authoritative intents are wiped along with the world. Point `REDIS_URL`
//! at a disposable database.
//!
//! Tests in this file share one database, so they serialize on a static
//! async mutex (cargo runs `#[tokio::test]`s in one process concurrently).

use mush_core::{
    AuthoritativeBundle, AuthoritativeBundleDraft, AuthoritativeKey, CanonicalHash, CanonicalId,
    CommitToken, DefinitionDescriptor, DefinitionId, DefinitionKind, DefinitionRegistryBuilder,
    DurableOutboxIntent, GOD, IdempotencyKey, IdempotencyScope, Ledger, Obj, ObjId, ObjKind,
    OwnerId, PreparedCausalRef, PrincipalId, ReplayWrite, RequestUid, RulesValue,
    ScopedIdempotencyKey, World,
};
use mush_store::{
    AuthoritativeOutboxAttemptResult, AuthoritativeReadbackPhase, AuthoritativeRetentionUsage,
    AuthoritativeScanCursor, AuthoritativeStore, BundleStatus, IdempotencyStatus, ObjectStore,
    RedisStore, StoreError, WriteBatch, suite,
};
use tokio::sync::Mutex;

static REDIS_LOCK: Mutex<()> = Mutex::const_new(());

/// Connect and wipe. These tests only run when explicitly included, at which
/// point a missing URL is a configuration failure rather than a silent skip.
async fn fresh_store(test: &str) -> RedisStore {
    let url = std::env::var("REDIS_URL")
        .ok()
        .filter(|s| !s.is_empty())
        .unwrap_or_else(|| panic!("cannot run {test}: REDIS_URL is not set"));
    let store = RedisStore::connect(&url)
        .await
        .unwrap_or_else(|e| panic!("REDIS_URL set but connect failed: {e}"));
    store.wipe_namespaces().await.expect("wipe test namespaces");
    store
}

async fn seed_minimal_world(store: &RedisStore) {
    let world = World::new_minimal();
    store
        .write(WriteBatch {
            serial: 1,
            upserts: world.iter().cloned().collect(),
            next_id: Some(world.next_id()),
            durable: true,
            ..WriteBatch::default()
        })
        .await
        .expect("seed minimal world");
}

fn authoritative_bundle(token_byte: u8, request_byte: u8) -> AuthoritativeBundle {
    authoritative_bundle_for_epoch(token_byte, request_byte, 0)
}

fn authoritative_bundle_for_epoch(
    token_byte: u8,
    request_byte: u8,
    epoch: u64,
) -> AuthoritativeBundle {
    authoritative_bundle_for_epoch_and_outbox(token_byte, request_byte, epoch, vec![])
}

fn authoritative_bundle_for_epoch_and_outbox(
    token_byte: u8,
    request_byte: u8,
    epoch: u64,
    durable_outbox: Vec<DurableOutboxIntent>,
) -> AuthoritativeBundle {
    authoritative_bundle_for_epoch_outbox_and_writes(
        token_byte,
        request_byte,
        epoch,
        durable_outbox,
        vec![],
    )
}

fn authoritative_bundle_for_epoch_outbox_and_writes(
    token_byte: u8,
    request_byte: u8,
    epoch: u64,
    durable_outbox: Vec<DurableOutboxIntent>,
    extra_writes: Vec<ReplayWrite>,
) -> AuthoritativeBundle {
    let owner = OwnerId::new("redis_toy").unwrap();
    let mut definitions = DefinitionRegistryBuilder::new();
    let action = definitions
        .register(
            owner.clone(),
            DefinitionDescriptor::new(
                DefinitionKind::new("action").unwrap(),
                DefinitionId::new("brace").unwrap(),
                1,
                serde_json::json!({}),
            )
            .unwrap(),
        )
        .unwrap();
    let outcome_definition = definitions
        .register(
            owner.clone(),
            DefinitionDescriptor::new(
                DefinitionKind::new("outcome").unwrap(),
                DefinitionId::new("braced").unwrap(),
                1,
                serde_json::json!({}),
            )
            .unwrap(),
        )
        .unwrap();
    let request = RequestUid::from_bytes([request_byte; 16]);
    let principal = PrincipalId::Object { id: GOD };
    let mut writes = vec![
        ReplayWrite::ObjectSet {
            object: Obj::new(ObjId(2), ObjKind::Thing, "guard", GOD, 0),
        },
        ReplayWrite::ObjectAllocatorSet { next_id: 3 },
        ReplayWrite::ModuleJsonSet {
            namespace: owner.clone(),
            key: AuthoritativeKey::parse_canonical("action-state/v1/guarded/2").unwrap(),
            value: serde_json::json!({ "amount": 1 }),
        },
    ];
    writes.extend(extra_writes);
    AuthoritativeBundle::new(AuthoritativeBundleDraft {
        token: CommitToken::from_bytes([token_byte; 16]),
        request,
        idempotency: ScopedIdempotencyKey::new(
            IdempotencyScope {
                principal: principal.clone(),
                owner: owner.clone(),
                namespace: CanonicalId::new("brace").unwrap(),
            },
            epoch,
            IdempotencyKey::Request(request),
        ),
        ingress_hash: CanonicalHash::from_bytes([request_byte; 32]),
        request_hash: CanonicalHash::from_bytes([3; 32]),
        plan_hash: CanonicalHash::from_bytes([4; 32]),
        action: action.clone(),
        provider: owner.clone(),
        cause: PreparedCausalRef::new(request, None, 0).unwrap(),
        definitions: vec![action.clone(), outcome_definition.clone()],
        writes,
        outcome: RulesValue::new(
            outcome_definition.clone(),
            serde_json::json!({ "ok": true }),
        )
        .unwrap(),
        resolution: None,
        semantic_events: vec![
            mush_core::AuthoritativeSemanticEvent::root(
                PreparedCausalRef::new(request, None, 0).unwrap(),
                &action,
                RulesValue::new(outcome_definition, serde_json::json!({ "ok": true })).unwrap(),
                vec![principal.clone()],
            )
            .unwrap(),
        ],
        eligible_witnesses: vec![principal],
        durable_outbox,
    })
    .unwrap()
}

fn authoritative_ledger_bundle(token_byte: u8, request_byte: u8) -> AuthoritativeBundle {
    let ledger = Ledger::with_chunk_target(0);
    let prepared = ledger
        .prepare_append("economy", serde_json::json!({ "amount": 7 }))
        .expect("prepare sealed Ledger append");
    let replay = prepared
        .authoritative_replay_write(OwnerId::new("redis_toy").unwrap())
        .expect("build authoritative Ledger replay");
    authoritative_bundle_for_epoch_outbox_and_writes(
        token_byte,
        request_byte,
        0,
        vec![],
        vec![replay],
    )
}

/// The deepest document `serde_json` will decode, and therefore the deepest
/// one RedisJSON's own `JSON.SET` parser will store: its recursion budget is
/// 128 containers and entering the 128th spends the last of it.
const DEEPEST_STORABLE_DOC: usize = 127;

/// One object doc at exactly `depth` JSON levels, all of the depth inside
/// `locks` — the shape a hostile lock key takes once it is sitting in a store.
fn deep_lock_obj_doc(id: u32, depth: usize) -> String {
    // The `Obj` and its `locks` map spend the first two levels.
    let arrays = depth - 2;
    format!(
        r#"{{"id":{id},"name":"deep","locks":{{"Enter":{}}}}}"#,
        "[".repeat(arrays) + &"]".repeat(arrays)
    )
}

/// A `MakeWriter` collecting everything a `fmt` layer writes, so a test can
/// assert on the diagnostic an operator would actually read.
#[derive(Clone, Default)]
struct Capture(std::sync::Arc<std::sync::Mutex<Vec<u8>>>);

impl Capture {
    fn text(&self) -> String {
        String::from_utf8_lossy(&self.0.lock().expect("capture buffer")).into_owned()
    }
}

impl std::io::Write for Capture {
    fn write(&mut self, buf: &[u8]) -> std::io::Result<usize> {
        self.0
            .lock()
            .expect("capture buffer")
            .extend_from_slice(buf);
        Ok(buf.len())
    }
    fn flush(&mut self) -> std::io::Result<()> {
        Ok(())
    }
}

impl<'a> tracing_subscriber::fmt::MakeWriter<'a> for Capture {
    type Writer = Capture;
    fn make_writer(&'a self) -> Self::Writer {
        self.clone()
    }
}

macro_rules! redis_gated {
    ($name:ident, $store:ident, $body:block) => {
        #[tokio::test]
        #[ignore = "requires live Redis; CI runs this suite explicitly"]
        async fn $name() {
            let _serialize = REDIS_LOCK.lock().await;
            let $store = fresh_store(stringify!($name)).await;
            $body
        }
    };
}

redis_gated!(empty_seed_load_round_trip, store, {
    suite::empty_seed_load_round_trip(&store).await;
});
redis_gated!(batch_atomicity, store, {
    suite::batch_atomicity(&store).await;
});
redis_gated!(next_id_persistence, store, {
    suite::next_id_persistence(&store).await;
});
redis_gated!(account_reserve_race, store, {
    suite::account_reserve_race(&store).await;
});

redis_gated!(first_account_reserve_race, store, {
    suite::first_account_reserve_race(&store).await;
});

redis_gated!(ordinary_account_blocks_bootstrap, store, {
    suite::ordinary_account_blocks_bootstrap(&store).await;
});
redis_gated!(account_lifecycle, store, {
    suite::account_lifecycle(&store).await;
});
redis_gated!(account_password_update, store, {
    suite::account_password_update(&store).await;
});
redis_gated!(account_ssh_keys_update, store, {
    suite::account_ssh_keys_update(&store).await;
});
redis_gated!(account_discord_link, store, {
    suite::account_discord_link(&store).await;
});
redis_gated!(account_id_round_trips_and_is_immutable, store, {
    suite::account_id_round_trips_and_is_immutable(&store).await;
});
redis_gated!(account_id_backfill_is_idempotent, store, {
    suite::account_id_backfill_is_idempotent(&store).await;
});
redis_gated!(ban_expiry, store, {
    suite::ban_expiry(&store).await;
});
redis_gated!(tempban_lifts, store, {
    suite::tempban_lifts(&store).await;
});
redis_gated!(token_lifecycle, store, {
    suite::token_lifecycle(&store).await;
});
redis_gated!(token_sliding_ttl, store, {
    suite::token_sliding_ttl(&store).await;
});
redis_gated!(token_del_account, store, {
    suite::token_del_account(&store).await;
});
redis_gated!(migration_version_bump, store, {
    suite::migration_version_bump(&store).await;
});
redis_gated!(serde_obj_round_trip, store, {
    suite::serde_obj_round_trip(&store).await;
});

// Module persistence twins (M3): same shared suite functions as
// tests/memory_suite.rs, against live Redis. The wipe between phases
// covers `mod:*` too.
redis_gated!(module_batch_atomicity, store, {
    suite::module_batch_atomicity(&store).await;
});
redis_gated!(over_deep_module_doc_refuses_the_whole_batch, store, {
    suite::over_deep_module_doc_refuses_the_whole_batch(&store).await;
});
redis_gated!(authoritative_module_prefix_is_store_owned, store, {
    suite::authoritative_module_prefix_is_store_owned(&store).await;
});
redis_gated!(authoritative_contract_exact_lifecycle, store, {
    suite::authoritative_exact_lifecycle(&store).await;
});
redis_gated!(authoritative_contract_mixed_ledger_lifecycle, store, {
    suite::authoritative_mixed_ledger_lifecycle(&store).await;
});
redis_gated!(authoritative_contract_resolution_checkpoint, store, {
    suite::authoritative_resolution_checkpoint(&store).await;
});
redis_gated!(authoritative_contract_single_pending_admission, store, {
    suite::authoritative_single_pending_admission(&store).await;
});
redis_gated!(authoritative_contract_quarantine_lifecycle, store, {
    suite::authoritative_quarantine_lifecycle(&store).await;
});
redis_gated!(authoritative_contract_outbox_lifecycle, store, {
    suite::authoritative_outbox_lifecycle(&store).await;
});
redis_gated!(authoritative_contract_epoch_lifecycle, store, {
    suite::authoritative_epoch_lifecycle(&store).await;
});
redis_gated!(authoritative_contract_conflicts, store, {
    suite::authoritative_conflict_contract(&store).await;
});
redis_gated!(authoritative_contract_retention_generation, store, {
    suite::authoritative_retention_generation_contract(&store).await;
});
// The live half of the RedisJSON re-serialization probe. Both authoritative
// scripts compare readback *bytes*, so this is the only place that can answer
// whether a real RedisJSON echoes serde_json's output verbatim.
redis_gated!(authoritative_contract_number_shaped_post_images, store, {
    suite::authoritative_number_shaped_post_image_round_trips(&store).await;
});
// The live half of the finalize relaxation: a bundle whose post-images a real
// RedisJSON may respell must finalize, keep its receipt and keep its retained
// intent. Against the old byte compare this is the test that would strand.
redis_gated!(
    authoritative_contract_finalize_survives_renormalisation,
    store,
    {
        suite::authoritative_finalize_survives_a_renormalised_post_image(&store).await;
        // Zero says RedisJSON echoed serde_json's bytes; anything else says the
        // relaxed arm is load-bearing on this server. Both are legal, and the
        // counter is the only place either fact is visible.
        assert!(store.renormalised_finalize_readbacks() <= 2);
    }
);
// The live half of the checkpoint re-verification: a bundle whose post-images
// a real RedisJSON may respell must checkpoint and release its retained
// intent. Against the byte compare alone this is the test that would strand
// the repair witness forever.
redis_gated!(
    authoritative_contract_checkpoint_accepts_renormalisation,
    store,
    {
        suite::authoritative_checkpoint_accepts_a_renormalised_post_image(&store).await;
        // One re-verification per checkpoint at most, and none at all on a
        // server whose JSON.GET echoes serde_json's bytes.
        assert!(store.reverified_checkpoint_readbacks() <= 1);
    }
);
redis_gated!(module_kv_round_trip, store, {
    suite::module_kv_round_trip(&store).await;
});
redis_gated!(module_docs_splits_the_ledger_family, store, {
    suite::module_docs_splits_the_ledger_family(&store).await;
});
redis_gated!(module_keys_text_and_purge, store, {
    suite::module_keys_text_and_purge(&store).await;
});
redis_gated!(module_docs_from_narrows_to_the_floors, store, {
    suite::module_docs_from_narrows_to_the_floors(&store).await;
});
redis_gated!(module_stream_ordering, store, {
    suite::module_stream_ordering(&store).await;
});
redis_gated!(module_empty_namespace_list, store, {
    suite::module_empty_namespace_list(&store).await;
});

redis_gated!(module_list_rejects_type_clobbered_key, store, {
    use fred::interfaces::KeysInterface;
    use mush_store::StoreError;

    // JSON.GET reports the same wrong-type family for a legitimate stream
    // and an arbitrary Redis string. The listing must inspect TYPE and fail
    // closed instead of silently classifying this corrupt document as a
    // stream. module_empty_namespace_list above separately proves that a
    // real stream remains an accepted, skipped sibling.
    let _: () = store
        .client()
        .set(
            "mod:clobbered:authoritative-doc",
            "not a RedisJSON document",
            None,
            None,
            false,
        )
        .await
        .expect("clobber module document with a string");

    let err = store
        .module_json_list("clobbered")
        .await
        .expect_err("a non-JSON, non-stream module key must fail closed");
    assert!(
        matches!(err, StoreError::Corrupt(ref message) if message.contains("unexpected Redis type \"string\"")),
        "expected a corruption error naming the unexpected Redis type, got {err:?}"
    );
});

// ---------------------------------------------------------------------
// Redis-only behavior
// ---------------------------------------------------------------------

redis_gated!(host_power_loss_receipt_policy_validates_live_aof, store, {
    store
        .require_host_power_loss_receipts()
        .await
        .expect("test Redis uses AOF with fsync always");
});

redis_gated!(authoritative_exact_round_trip_and_discovery, store, {
    use fred::interfaces::SetsInterface;

    seed_minimal_world(&store).await;
    let bundle = authoritative_bundle(11, 21);

    assert_eq!(
        store
            .authoritative_idempotency_status(bundle.idempotency(), bundle.ingress_hash())
            .await
            .expect("empty idempotency lookup"),
        IdempotencyStatus::Vacant
    );

    let reservation = store
        .reserve_authoritative_intent(bundle.clone())
        .await
        .expect("reserve exact intent");
    assert_eq!(reservation.token, bundle.token());
    assert_eq!(reservation.bundle_hash, bundle.bundle_hash());
    assert!(!reservation.resumed);
    assert_eq!(
        store
            .pending_authoritative_intents()
            .await
            .expect("pending index"),
        vec![mush_store::PendingAuthoritativeIntent {
            token: bundle.token(),
            bundle_hash: bundle.bundle_hash(),
        }]
    );

    // SCAN's count is a work hint rather than a strict result limit. Walk
    // every cursor anyway: boot recovery must never treat one page as the
    // complete retained-intent keyspace.
    let mut cursor: Option<AuthoritativeScanCursor> = None;
    let mut discovered = Vec::new();
    loop {
        let page = store
            .scan_authoritative_intents(cursor, 1)
            .await
            .expect("scan retained intents");
        discovered.extend(page.intents);
        let Some(next) = page.next_cursor else { break };
        cursor = Some(next);
    }
    assert_eq!(discovered, vec![bundle.clone()]);

    let receipt = store
        .reconcile_authoritative(bundle.token(), bundle.bundle_hash())
        .await
        .expect("replay, read back, and finalize");
    assert!(receipt.matches_bundle(&bundle));
    assert_eq!(
        store
            .authoritative_status(bundle.token(), bundle.bundle_hash())
            .await
            .expect("final status"),
        BundleStatus::FinalizedExact(Box::new(receipt.clone()))
    );
    assert_eq!(
        store
            .authoritative_idempotency_status(bundle.idempotency(), bundle.ingress_hash())
            .await
            .expect("final idempotency lookup"),
        IdempotencyStatus::FinalizedExact(Box::new(receipt.clone()))
    );
    assert!(
        store
            .pending_authoritative_intents()
            .await
            .expect("empty pending index")
            .is_empty()
    );

    let resumed = store
        .reserve_authoritative_intent(bundle.clone())
        .await
        .expect("exact retry joins prior result");
    assert!(resumed.resumed);
    assert_eq!(
        store
            .reconcile_authoritative(bundle.token(), bundle.bundle_hash())
            .await
            .expect("finalization retry returns exact witness"),
        receipt
    );

    // Either exact retry path repairs a stale accelerator member left beside
    // an already-finalized witness.
    let added: i64 = store
        .client()
        .sadd("auth:pending", bundle.token().to_string())
        .await
        .expect("install stale pending accelerator member");
    assert_eq!(added, 1);
    assert!(
        store
            .reserve_authoritative_intent(bundle.clone())
            .await
            .expect("exact retry repairs stale accelerator")
            .resumed
    );
    assert!(
        store
            .pending_authoritative_intents()
            .await
            .expect("stale accelerator removed")
            .is_empty()
    );
    let added: i64 = store
        .client()
        .sadd("auth:pending", bundle.token().to_string())
        .await
        .expect("reinstall stale pending accelerator member");
    assert_eq!(added, 1);
    assert_eq!(
        store
            .reconcile_authoritative(bundle.token(), bundle.bundle_hash())
            .await
            .expect("exact reconciliation repairs stale accelerator"),
        receipt
    );
    assert!(
        store
            .pending_authoritative_intents()
            .await
            .expect("reconciliation removed stale accelerator")
            .is_empty()
    );

    let world = store
        .load_world()
        .await
        .expect("load materialized world")
        .expect("world exists");
    assert_eq!(world.next_id, 3);
    assert!(world.objects.iter().any(|object| object.id == ObjId(2)));
    assert_eq!(
        store
            .module_json_get("redis_toy", "action-state/v1/guarded/2")
            .await
            .expect("load materialized module value"),
        Some(serde_json::json!({ "amount": 1 }))
    );
});

redis_gated!(authoritative_checkpoint_is_atomic_and_retryable, store, {
    use fred::interfaces::KeysInterface;

    seed_minimal_world(&store).await;
    let bundle = authoritative_bundle(12, 22);
    let token = bundle.token();
    let hash = bundle.bundle_hash();
    let intent_key = format!("auth:intent:{token}");
    let receipt_key = format!("auth:receipt:{token}");
    let intent_bytes = serde_json::to_string(&bundle).unwrap().len();

    store
        .reserve_authoritative_intent(bundle.clone())
        .await
        .expect("reserve checkpoint candidate");
    assert!(matches!(
        store.checkpoint_authoritative(token, hash).await,
        Err(StoreError::AuthoritativeNotFinalized)
    ));
    let receipt = store
        .reconcile_authoritative(token, hash)
        .await
        .expect("finalize checkpoint candidate");
    let checkpoint = store
        .checkpoint_authoritative(token, hash)
        .await
        .expect("checkpoint finalized intent");
    assert_eq!(checkpoint.receipt, receipt);
    assert_eq!(checkpoint.released_intent_bytes, intent_bytes);
    assert!(!checkpoint.resumed);
    assert_eq!(
        store.client().exists::<i64, _>(intent_key).await.unwrap(),
        0
    );
    assert_eq!(
        store.client().exists::<i64, _>(receipt_key).await.unwrap(),
        1
    );
    assert_eq!(
        store
            .client()
            .get::<usize, _>("auth:retained_count")
            .await
            .unwrap(),
        0
    );
    assert_eq!(
        store
            .client()
            .get::<usize, _>("auth:retained_bytes")
            .await
            .unwrap(),
        0
    );
    assert!(
        store
            .scan_authoritative_intents(None, 1)
            .await
            .unwrap()
            .intents
            .is_empty()
    );
    assert_eq!(
        store.authoritative_status(token, hash).await.unwrap(),
        BundleStatus::FinalizedExact(Box::new(receipt.clone()))
    );
    assert_eq!(
        store
            .authoritative_idempotency_status(bundle.idempotency(), bundle.ingress_hash())
            .await
            .unwrap(),
        IdempotencyStatus::FinalizedExact(Box::new(receipt.clone()))
    );
    assert!(
        store
            .reserve_authoritative_intent(bundle.clone())
            .await
            .expect("exact checkpoint retry")
            .resumed
    );
    assert_eq!(
        store.reconcile_authoritative(token, hash).await.unwrap(),
        receipt
    );
    let resumed = store.checkpoint_authoritative(token, hash).await.unwrap();
    assert!(resumed.resumed);
    assert_eq!(resumed.released_intent_bytes, 0);
});

redis_gated!(
    authoritative_checkpoint_retains_clobbered_post_image,
    store,
    {
        use fred::interfaces::KeysInterface;

        seed_minimal_world(&store).await;
        let bundle = authoritative_bundle(13, 23);
        let token = bundle.token();
        let hash = bundle.bundle_hash();
        let intent_key = format!("auth:intent:{token}");
        store
            .reserve_authoritative_intent(bundle)
            .await
            .expect("reserve checkpoint candidate");
        store
            .reconcile_authoritative(token, hash)
            .await
            .expect("finalize checkpoint candidate");
        store
            .client()
            .set::<(), _, _>("meta:next_id", "4", None, None, false)
            .await
            .expect("clobber one materialized post-image");

        assert!(matches!(
            store.checkpoint_authoritative(token, hash).await,
            Err(StoreError::AuthoritativeReadbackMismatch { ref key, phase })
                if key == "meta:next_id"
                    && phase == AuthoritativeReadbackPhase::Checkpoint
        ));
        assert_eq!(
            store.client().exists::<i64, _>(intent_key).await.unwrap(),
            1,
            "failed checkpoint must retain the exact repair witness"
        );
    }
);

// The negative proof for the diagnostic itself: a *JSON* replay target
// clobbered with a genuinely different document must be refused by name, not
// as one undifferentiated string for the whole bundle. It lives here rather
// than in the shared suite because naming the offending key needs a raw
// `JSON.SET` behind the store's back, and the suite has no backend-neutral
// escape for that.
redis_gated!(
    authoritative_checkpoint_readback_mismatch_names_the_clobbered_key,
    store,
    {
        use fred::interfaces::KeysInterface;

        seed_minimal_world(&store).await;
        let bundle = authoritative_bundle(37, 47);
        let token = bundle.token();
        let hash = bundle.bundle_hash();
        let intent_key = format!("auth:intent:{token}");
        // The contract bundle's typed document, addressed the way the store
        // addresses it.
        let clobbered = "mod:redis_toy:action-state/v1/guarded/2";
        store
            .reserve_authoritative_intent(bundle)
            .await
            .expect("reserve checkpoint candidate");
        store
            .reconcile_authoritative(token, hash)
            .await
            .expect("finalize checkpoint candidate");
        store
            .debug_plant_raw_doc(clobbered, r#"{"amount":99}"#)
            .await
            .expect("clobber one materialized JSON post-image");

        assert!(
            matches!(
                store.checkpoint_authoritative(token, hash).await,
                Err(StoreError::AuthoritativeReadbackMismatch { ref key, phase })
                    if key == clobbered && phase == AuthoritativeReadbackPhase::Checkpoint
            ),
            "the refusal must name the one clobbered key, not the whole bundle"
        );
        assert_eq!(
            store.client().exists::<i64, _>(intent_key).await.unwrap(),
            1,
            "failed checkpoint must retain the exact repair witness"
        );
    }
);

// ---------------------------------------------------------------------------
// The live half of the checkpoint re-verification (WS03-S10).
//
// `checkpoint_authoritative.lua` proves a write by comparing the bytes it reads
// back against the exact post-image, and on a checkpoint those bytes were
// written by an earlier script — so a disagreement is either a real clobber or
// a backend that respelled a document it stored perfectly. Telling those apart
// is a decode, and a decode inside the script would have to use `cjson`, which
// turns every number into a double and cannot tell `{}` from `[]`. These two
// tests are those exact false accepts, planted: a `cjson` deep compare would
// let both through, and the Rust re-verification must not.
// ---------------------------------------------------------------------------

/// The module post-image the plants doctor: every JSON shape a `json_set`
/// post-image can carry, written through the same `JSON.SET` path as any other
/// module document. (`suite::` carries the object route, in the same bundle
/// shape.)
fn number_shaped_document(
    beyond_double: u64,
    empty_object: serde_json::Value,
) -> serde_json::Value {
    serde_json::json!({
        "one_point_zero": 1.0,
        "negative_zero": -0.0,
        "big_exponent": 1e21,
        "float_residue": 0.30000000000000004,
        "beyond_double": beyond_double,
        "escaped": "\u{7}quote\"backslash\\ astral\u{1f600}",
        "empty_object": empty_object,
        "empty_array": [],
    })
}

fn number_shaped_bundle(token_byte: u8, request_byte: u8) -> AuthoritativeBundle {
    authoritative_bundle_for_epoch_outbox_and_writes(
        token_byte,
        request_byte,
        0,
        vec![],
        vec![ReplayWrite::ModuleJsonSet {
            namespace: OwnerId::new("redis_toy").unwrap(),
            key: AuthoritativeKey::parse_canonical("action-state/v1/shapes/1").unwrap(),
            value: number_shaped_document(9_007_199_254_740_993, serde_json::json!({})),
        }],
    )
}

/// The shapes document's key, and the typed document's, as the store addresses
/// them. The typed document comes first in the plan.
const GUARDED_KEY: &str = "mod:redis_toy:action-state/v1/guarded/2";
const SHAPES_KEY: &str = "mod:redis_toy:action-state/v1/shapes/1";

/// Reserve and finalize a number-shaped bundle, then hand back its identity so
/// the caller can clobber a materialized post-image under it.
async fn finalized_number_shaped(
    store: &RedisStore,
    token_byte: u8,
    request_byte: u8,
) -> (CommitToken, CanonicalHash) {
    seed_minimal_world(store).await;
    let bundle = number_shaped_bundle(token_byte, request_byte);
    let token = bundle.token();
    let hash = bundle.bundle_hash();
    store
        .reserve_authoritative_intent(bundle)
        .await
        .expect("reserve number-shaped intent");
    store
        .reconcile_authoritative(token, hash)
        .await
        .expect("finalize number-shaped intent");
    (token, hash)
}

redis_gated!(
    checkpoint_refuses_a_large_integer_that_differs_in_the_low_bits,
    store,
    {
        use fred::interfaces::KeysInterface;

        let (token, hash) = finalized_number_shaped(&store, 51, 61).await;
        let intent_key = format!("auth:intent:{token}");
        // Identical in every field but the low bit of an integer above 2^53 —
        // the ledger's and the idempotency epoch's own range, and one value to
        // cjson.
        store
            .debug_plant_raw_doc(
                SHAPES_KEY,
                &serde_json::to_string(&number_shaped_document(
                    9_007_199_254_740_992,
                    serde_json::json!({}),
                ))
                .unwrap(),
            )
            .await
            .expect("clobber the low bits of a large integer");

        assert!(
            matches!(
                store.checkpoint_authoritative(token, hash).await,
                Err(StoreError::AuthoritativeReadbackMismatch { ref key, phase })
                    if key == SHAPES_KEY && phase == AuthoritativeReadbackPhase::Checkpoint
            ),
            "a low-bit difference above 2^53 is a different document"
        );
        assert_eq!(
            store.client().exists::<i64, _>(intent_key).await.unwrap(),
            1,
            "failed checkpoint must retain the exact repair witness"
        );
        assert!(
            store.reverified_checkpoint_readbacks() <= 1,
            "the re-verification retry is one per checkpoint, ever"
        );
    }
);

redis_gated!(
    checkpoint_refuses_an_object_replaced_by_an_empty_array,
    store,
    {
        use fred::interfaces::KeysInterface;

        let (token, hash) = finalized_number_shaped(&store, 52, 62).await;
        let intent_key = format!("auth:intent:{token}");
        // The other value cjson cannot tell apart: it decodes `{}` and `[]`
        // into the same empty table.
        store
            .debug_plant_raw_doc(
                SHAPES_KEY,
                &serde_json::to_string(&number_shaped_document(
                    9_007_199_254_740_993,
                    serde_json::json!([]),
                ))
                .unwrap(),
            )
            .await
            .expect("clobber an empty object into an empty array");

        assert!(
            matches!(
                store.checkpoint_authoritative(token, hash).await,
                Err(StoreError::AuthoritativeReadbackMismatch { ref key, phase })
                    if key == SHAPES_KEY && phase == AuthoritativeReadbackPhase::Checkpoint
            ),
            "an empty object is not an empty array"
        );
        assert_eq!(
            store.client().exists::<i64, _>(intent_key).await.unwrap(),
            1,
            "failed checkpoint must retain the exact repair witness"
        );
    }
);

// A verified index excuses one replay write, and the retry that carries it
// happens once.
//
// Two JSON targets clobbered: the refusal must name the one the script reaches
// first, and repairing that one must leave the second refusing on its own
// account. Whether any index gets verified at all here depends on something no
// experiment before this one could answer — whether this RedisJSON respells
// what serde_json handed it — so the assertion that holds either way is the
// bound: at most one re-verified retry per checkpoint call, and a refusal that
// is judged per target rather than latched. The in-memory mirror
// (authoritative_checkpoint_reverification_is_per_target) plants the
// respelling directly and carries the positive half.
redis_gated!(checkpoint_verified_skip_applies_to_one_index_only, store, {
    use fred::interfaces::KeysInterface;

    let (token, hash) = finalized_number_shaped(&store, 53, 63).await;
    let intent_key = format!("auth:intent:{token}");
    store
        .debug_plant_raw_doc(GUARDED_KEY, r#"{"amount":99}"#)
        .await
        .expect("clobber the typed document");
    store
        .debug_plant_raw_doc(
            SHAPES_KEY,
            &serde_json::to_string(&number_shaped_document(
                9_007_199_254_740_992,
                serde_json::json!({}),
            ))
            .unwrap(),
        )
        .await
        .expect("clobber the shapes document");

    assert!(
        matches!(
            store.checkpoint_authoritative(token, hash).await,
            Err(StoreError::AuthoritativeReadbackMismatch { ref key, phase })
                if key == GUARDED_KEY && phase == AuthoritativeReadbackPhase::Checkpoint
        ),
        "the refusal names the clobbered target the script reaches first"
    );
    assert!(
        store.reverified_checkpoint_readbacks() <= 1,
        "one checkpoint call spends at most one re-verified retry"
    );

    // Repair the first, and the second still answers for itself.
    store
        .debug_plant_raw_doc(GUARDED_KEY, r#"{"amount":1}"#)
        .await
        .expect("restore the typed document");
    assert!(
        matches!(
            store.checkpoint_authoritative(token, hash).await,
            Err(StoreError::AuthoritativeReadbackMismatch { ref key, phase })
                if key == SHAPES_KEY && phase == AuthoritativeReadbackPhase::Checkpoint
        ),
        "each replay index is judged on its own document"
    );
    assert!(
        store.reverified_checkpoint_readbacks() <= 2,
        "two checkpoint calls spend at most two re-verified retries"
    );
    assert_eq!(
        store
            .client()
            .exists::<i64, _>(intent_key.clone())
            .await
            .unwrap(),
        1,
        "neither refusal may release the repair witness"
    );

    // And with both documents as the bundle wrote them, the checkpoint runs.
    store
        .debug_plant_raw_doc(
            SHAPES_KEY,
            &serde_json::to_string(&number_shaped_document(
                9_007_199_254_740_993,
                serde_json::json!({}),
            ))
            .unwrap(),
        )
        .await
        .expect("restore the shapes document");
    let checkpoint = store
        .checkpoint_authoritative(token, hash)
        .await
        .expect("a repaired keyspace checkpoints");
    assert!(!checkpoint.resumed);
    assert_eq!(
        store.client().exists::<i64, _>(intent_key).await.unwrap(),
        0,
        "a checkpoint that ran releases the intent"
    );
});

redis_gated!(
    authoritative_store_refuses_second_unresolved_intent,
    store,
    {
        seed_minimal_world(&store).await;
        let first = authoritative_bundle(14, 24);
        let second = authoritative_bundle(16, 26);
        store
            .reserve_authoritative_intent(first.clone())
            .await
            .expect("reserve first intent");
        assert!(matches!(
            store.reserve_authoritative_intent(second.clone()).await,
            Err(StoreError::AuthoritativeIntentInFlight { pending: 1 })
        ));
        store
            .reconcile_authoritative(first.token(), first.bundle_hash())
            .await
            .expect("resolve first intent");
        store
            .reserve_authoritative_intent(second)
            .await
            .expect("reservation proceeds after the first intent resolves");
    }
);

redis_gated!(
    authoritative_quarantine_discard_is_exact_and_non_replayable,
    store,
    {
        seed_minimal_world(&store).await;
        let bundle = authoritative_bundle(17, 27);
        let token = bundle.token();
        let hash = bundle.bundle_hash();
        let evidence_hash = CanonicalHash::from_bytes([0x1c; 32]);
        let intent_bytes = serde_json::to_string(&bundle).unwrap().len();
        store
            .reserve_authoritative_intent(bundle.clone())
            .await
            .expect("reserve poison candidate");
        let discarded = store
            .discard_quarantined_authoritative_intent(token, hash, evidence_hash)
            .await
            .expect("replace pending intent with quarantine tombstone");
        assert!(!discarded.resumed);
        assert_eq!(discarded.released_intent_bytes, intent_bytes);
        assert_eq!(
            store.authoritative_status(token, hash).await.unwrap(),
            BundleStatus::QuarantinedExact(Box::new(discarded.quarantine.clone()))
        );
        assert_eq!(
            store
                .authoritative_idempotency_status(bundle.idempotency(), bundle.ingress_hash())
                .await
                .unwrap(),
            IdempotencyStatus::QuarantinedExact(Box::new(discarded.quarantine.clone()))
        );
        assert!(matches!(
            store.reserve_authoritative_intent(bundle.clone()).await,
            Err(StoreError::AuthoritativeIntentQuarantined {
                evidence_hash: observed
            }) if observed == evidence_hash
        ));
        assert!(
            store
                .discard_quarantined_authoritative_intent(token, hash, evidence_hash)
                .await
                .unwrap()
                .resumed
        );
        assert!(
            !store
                .restore_quarantined_authoritative_intent(bundle, evidence_hash)
                .await
                .unwrap()
                .resumed
        );
        assert_eq!(
            store.authoritative_status(token, hash).await.unwrap(),
            BundleStatus::PendingExact
        );
    }
);

redis_gated!(authoritative_durable_outbox_round_trip, store, {
    seed_minimal_world(&store).await;
    let intent = DurableOutboxIntent::new(
        0,
        OwnerId::new("redis_toy").unwrap(),
        CanonicalId::new("webhook").unwrap(),
        serde_json::json!({"event": "braced"}),
    )
    .unwrap();
    let payload_hash = intent.payload_hash();
    let bundle = authoritative_bundle_for_epoch_and_outbox(15, 25, 0, vec![intent]);
    let token = bundle.token();
    let hash = bundle.bundle_hash();
    let scope = bundle.idempotency().scope().clone();
    store
        .reserve_authoritative_intent(bundle)
        .await
        .expect("reserve outbox parent");
    assert!(
        store
            .pending_authoritative_outbox()
            .await
            .unwrap()
            .is_empty()
    );
    store
        .reconcile_authoritative(token, hash)
        .await
        .expect("finalize and materialize outbox");

    let pending = store.pending_authoritative_outbox().await.unwrap();
    assert_eq!(pending.len(), 1);
    let item_id = pending[0].item_id();
    let unroutable = store
        .note_authoritative_outbox_unroutable(
            item_id,
            payload_hash,
            0,
            "adapter unavailable".to_owned(),
        )
        .await
        .expect("persist unroutable discovery pass");
    assert_eq!(unroutable.unroutable_passes(), 1);
    assert_eq!(unroutable.attempts(), 0);
    assert_eq!(
        store
            .note_authoritative_outbox_unroutable(
                item_id,
                payload_hash,
                0,
                "adapter unavailable".to_owned(),
            )
            .await
            .expect("join lost unroutable-pass acknowledgement"),
        unroutable
    );
    assert!(matches!(
        store.checkpoint_authoritative(token, hash).await,
        Err(StoreError::AuthoritativeOutboxPending)
    ));
    let attempt = store
        .begin_authoritative_outbox_attempt(item_id, payload_hash, 0)
        .await
        .expect("persist attempt before send");
    assert_eq!(attempt.attempts(), 1);
    assert_eq!(
        store
            .begin_authoritative_outbox_attempt(item_id, payload_hash, 0)
            .await
            .expect("join lost start acknowledgement"),
        attempt
    );
    store
        .complete_authoritative_outbox_attempt(
            item_id,
            payload_hash,
            1,
            AuthoritativeOutboxAttemptResult::Delivered,
        )
        .await
        .expect("mark delivered");
    assert!(
        store
            .pending_authoritative_outbox()
            .await
            .unwrap()
            .is_empty()
    );
    store
        .complete_authoritative_outbox_attempt(
            item_id,
            payload_hash,
            1,
            AuthoritativeOutboxAttemptResult::Delivered,
        )
        .await
        .expect("join lost delivery acknowledgement");
    store
        .checkpoint_authoritative(token, hash)
        .await
        .expect("terminal outbox permits compaction");
    store
        .retire_authoritative_epochs(&scope, 1)
        .await
        .expect("parent epoch and terminal delivery retire together");
    use fred::interfaces::KeysInterface;
    assert_eq!(
        store
            .client()
            .get::<Option<String>, _>(format!("auth:outbox:item:{item_id}"))
            .await
            .unwrap(),
        None
    );
    assert_eq!(
        store
            .client()
            .get::<Option<String>, _>(format!("auth:outbox:parent:{token}"))
            .await
            .unwrap(),
        None
    );
});

redis_gated!(authoritative_epoch_retirement_is_watermark_first, store, {
    use fred::interfaces::KeysInterface;

    seed_minimal_world(&store).await;
    let old = authoritative_bundle_for_epoch(13, 23, 0);
    let old_token = old.token();
    let old_hash = old.bundle_hash();
    let old_key = old.idempotency().clone();
    let scope = old_key.scope().clone();
    store
        .reserve_authoritative_intent(old.clone())
        .await
        .expect("reserve old epoch");
    store
        .reconcile_authoritative(old_token, old_hash)
        .await
        .expect("finalize old epoch");
    store
        .checkpoint_authoritative(old_token, old_hash)
        .await
        .expect("checkpoint old epoch");

    // Force a deterministic failure after the epoch watermark advances but
    // before this compact witness can be purged. The old idempotency address
    // must remain closed throughout the interruption, and retry must resume
    // cleanup rather than regress or require a one-shot transaction.
    let parent_key = format!("auth:outbox:parent:{old_token}");
    let parent_doc: String = store.client().get(&parent_key).await.unwrap();
    store
        .client()
        .set::<(), _, _>(&parent_key, "not-json", None, None, false)
        .await
        .unwrap();
    assert!(matches!(
        store.retire_authoritative_epochs(&scope, 1).await,
        Err(StoreError::AuthoritativeCorrupt(_))
    ));
    assert_eq!(
        store
            .authoritative_idempotency_status(&old_key, old.ingress_hash())
            .await
            .unwrap(),
        IdempotencyStatus::Retired {
            minimum_accepted_epoch: 1
        }
    );
    store
        .client()
        .set::<(), _, _>(&parent_key, parent_doc, None, None, false)
        .await
        .unwrap();

    let retirement = store
        .retire_authoritative_epochs(&scope, 1)
        .await
        .expect("retire old epoch");
    assert_eq!(retirement.retired_tombstones, 1);
    assert!(retirement.resumed);
    assert_eq!(
        store
            .authoritative_idempotency_status(&old_key, old.ingress_hash())
            .await
            .unwrap(),
        IdempotencyStatus::Retired {
            minimum_accepted_epoch: 1
        }
    );
    assert!(matches!(
        store.reserve_authoritative_intent(old.clone()).await,
        Err(StoreError::AuthoritativeEpochRetired {
            requested_epoch: 0,
            minimum_accepted_epoch: 1,
        })
    ));
    assert_eq!(
        store
            .authoritative_status(old_token, old_hash)
            .await
            .unwrap(),
        BundleStatus::Absent
    );
    assert_eq!(
        store.authoritative_bundle_status(&old).await.unwrap(),
        BundleStatus::Retired {
            minimum_accepted_epoch: 1
        }
    );

    let current = authoritative_bundle_for_epoch(14, 24, 1);
    let current_token = current.token();
    let current_hash = current.bundle_hash();
    store
        .reserve_authoritative_intent(current)
        .await
        .expect("reserve current epoch");
    assert!(matches!(
        store.retire_authoritative_epochs(&scope, 2).await,
        Err(StoreError::AuthoritativeEpochPending {
            requested_minimum_epoch: 2,
            retained_intents: 1,
        })
    ));
    store
        .reconcile_authoritative(current_token, current_hash)
        .await
        .expect("finalize current epoch");
    assert!(matches!(
        store.retire_authoritative_epochs(&scope, 2).await,
        Err(StoreError::AuthoritativeEpochPending { .. })
    ));
    store
        .checkpoint_authoritative(current_token, current_hash)
        .await
        .expect("checkpoint current epoch");
    assert_eq!(
        store
            .retire_authoritative_epochs(&scope, 2)
            .await
            .expect("retire current epoch")
            .retired_tombstones,
        1
    );

    // P2-CORE-23: quarantined intents block epoch retirement, and restoring a
    // quarantined intent whose epoch is already below the minimum watermark is
    // refused atomically by restore_authoritative.lua.
    let quarantined = authoritative_bundle_for_epoch(15, 25, 2);
    let q_token = quarantined.token();
    let q_hash = quarantined.bundle_hash();
    let evidence_hash = CanonicalHash::from_bytes([0x7d; 32]);
    store
        .reserve_authoritative_intent(quarantined.clone())
        .await
        .expect("reserve quarantined bundle");
    store
        .discard_quarantined_authoritative_intent(q_token, q_hash, evidence_hash)
        .await
        .expect("discard to quarantine");
    assert!(matches!(
        store.retire_authoritative_epochs(&scope, 3).await,
        Err(StoreError::AuthoritativeEpochPending {
            requested_minimum_epoch: 3,
            retained_intents: 1,
        })
    ));
    let scope_digest = CanonicalHash::for_canonical_value(
        "authoritative_idempotency_scope.v1",
        1,
        &serde_json::to_value(&scope).unwrap(),
        64 * 1024,
    )
    .unwrap();
    let min_key = format!("auth:min_epoch:{scope_digest}");
    store
        .client()
        .set::<(), _, _>(&min_key, "3", None, None, false)
        .await
        .unwrap();
    assert!(matches!(
        store
            .restore_quarantined_authoritative_intent(quarantined.clone(), evidence_hash)
            .await,
        Err(StoreError::AuthoritativeEpochRetired {
            requested_epoch: 2,
            minimum_accepted_epoch: 3,
        })
    ));
    store
        .client()
        .set::<(), _, _>(&min_key, "2", None, None, false)
        .await
        .unwrap();
    store
        .restore_quarantined_authoritative_intent(quarantined, evidence_hash)
        .await
        .expect("restore when epoch >= minimum_accepted_epoch");
    store
        .reconcile_authoritative(q_token, q_hash)
        .await
        .expect("finalize restored bundle");
    store
        .checkpoint_authoritative(q_token, q_hash)
        .await
        .expect("checkpoint restored bundle");
    assert_eq!(
        store
            .retire_authoritative_epochs(&scope, 3)
            .await
            .expect("retire epoch 2 after quarantine resolved")
            .retired_tombstones,
        1
    );
});

redis_gated!(
    authoritative_retention_rebuilds_wrong_typed_counters,
    store,
    {
        use fred::interfaces::{KeysInterface, SetsInterface};

        seed_minimal_world(&store).await;
        let bundle = authoritative_bundle(31, 41);
        store
            .reserve_authoritative_intent(bundle.clone())
            .await
            .expect("reserve exact intent");
        let usage = AuthoritativeRetentionUsage {
            count: 1,
            bytes: serde_json::to_string(&bundle).unwrap().len(),
        };
        let generation = store
            .authoritative_retention_generation()
            .await
            .expect("capture pre-scan generation");

        let _: i64 = store
            .client()
            .del("auth:retained_count")
            .await
            .expect("remove count string");
        let _: i64 = store
            .client()
            .sadd("auth:retained_count", "wrong-type")
            .await
            .expect("replace count with set");
        let _: () = store
            .client()
            .set("auth:retained_bytes", "17", None, None, false)
            .await
            .expect("install stale byte count");

        assert!(
            store
                .repair_authoritative_retention(generation, usage)
                .await
                .expect("repair derivative counters")
        );
        assert_eq!(
            store
                .client()
                .get::<usize, _>("auth:retained_count")
                .await
                .unwrap(),
            usage.count
        );
        assert_eq!(
            store
                .client()
                .get::<usize, _>("auth:retained_bytes")
                .await
                .unwrap(),
            usage.bytes
        );
        assert!(
            !store
                .repair_authoritative_retention(generation, usage)
                .await
                .expect("exact counters are an idempotent no-op")
        );
        store
            .reconcile_authoritative(bundle.token(), bundle.bundle_hash())
            .await
            .expect("finalize retained intent");
        store
            .checkpoint_authoritative(bundle.token(), bundle.bundle_hash())
            .await
            .expect("change retained generation");
        assert!(matches!(
            store
                .repair_authoritative_retention(generation, usage)
                .await,
            Err(StoreError::AuthoritativeRetentionContention)
        ));
    }
);

redis_gated!(
    authoritative_token_and_idempotency_conflicts_are_closed,
    store,
    {
        seed_minimal_world(&store).await;
        let first = authoritative_bundle(14, 24);
        store
            .reserve_authoritative_intent(first.clone())
            .await
            .expect("reserve first intent");

        let same_token_different_bundle = authoritative_bundle(14, 25);
        let token_error = store
            .reserve_authoritative_intent(same_token_different_bundle)
            .await
            .expect_err("one token cannot name different bytes");
        assert!(matches!(
            token_error,
            StoreError::AuthoritativeTokenConflict
        ));

        let same_idempotency_different_token = authoritative_bundle(15, 24);
        let idempotency_error = store
            .reserve_authoritative_intent(same_idempotency_different_token)
            .await
            .expect_err("one scoped idempotency key cannot name another token");
        assert!(matches!(
            idempotency_error,
            StoreError::AuthoritativeIdempotencyConflict
        ));

        let wrong_hash = CanonicalHash::from_bytes([99; 32]);
        assert_eq!(
            store
                .authoritative_status(first.token(), wrong_hash)
                .await
                .expect("hash-aware status"),
            BundleStatus::Conflict {
                stored_bundle_hash: first.bundle_hash(),
            }
        );
        assert!(matches!(
            store
                .reconcile_authoritative(first.token(), wrong_hash)
                .await
                .expect_err("reconcile must require the expected bundle hash"),
            StoreError::AuthoritativeTokenConflict
        ));
    }
);

redis_gated!(
    authoritative_unindexed_intent_is_found_by_full_scan,
    store,
    {
        use fred::interfaces::SetsInterface;

        seed_minimal_world(&store).await;
        let bundle = authoritative_bundle(12, 22);
        store
            .reserve_authoritative_intent(bundle.clone())
            .await
            .expect("reserve intent");

        // Simulate loss of the accelerator update. The immutable full intent is
        // still authoritative and exhaustive boot discovery must find it.
        let removed: i64 = store
            .client()
            .srem("auth:pending", bundle.token().to_string())
            .await
            .expect("remove pending accelerator member");
        assert_eq!(removed, 1);
        assert!(
            store
                .pending_authoritative_intents()
                .await
                .expect("pending accelerator")
                .is_empty()
        );

        let page = store
            .scan_authoritative_intents(None, 256)
            .await
            .expect("exhaustive intent scan");
        assert_eq!(page.intents, vec![bundle.clone()]);
        assert!(page.next_cursor.is_none());
        assert_eq!(
            store
                .authoritative_status(bundle.token(), bundle.bundle_hash())
                .await
                .expect("intent status"),
            BundleStatus::PendingExact
        );
    }
);

redis_gated!(
    authoritative_wrong_type_partial_execution_keeps_exact_intent,
    store,
    {
        use fred::interfaces::KeysInterface;

        seed_minimal_world(&store).await;
        let bundle = authoritative_bundle(13, 23);
        store
            .reserve_authoritative_intent(bundle.clone())
            .await
            .expect("reserve intent");

        let module_key = "mod:redis_toy:action-state/v1/guarded/2";
        let _: () = store
            .client()
            .set(module_key, "wrong type", None, None, false)
            .await
            .expect("install deterministic poison");
        let error = store
            .reconcile_authoritative(bundle.token(), bundle.bundle_hash())
            .await
            .expect_err("RedisJSON must reject a string target");
        assert!(matches!(error, StoreError::Redis(_)), "got {error:?}");
        assert!(
            !error.is_transient(),
            "a deterministic WRONGTYPE must not enter an unbounded retry loop"
        );
        assert_eq!(
            store
                .authoritative_status(bundle.token(), bundle.bundle_hash())
                .await
                .expect("intent survives partial execution"),
            BundleStatus::PendingExact
        );
        assert_eq!(
            store
                .pending_authoritative_intents()
                .await
                .expect("pending intent remains indexed")
                .len(),
            1
        );

        // Object and allocator precede module targets in canonical order, so
        // this proves the protocol can recover after a partially materialized
        // attempt without recomputing action logic.
        let world = store
            .load_world()
            .await
            .expect("load partially materialized world")
            .expect("world exists");
        assert_eq!(world.next_id, 3);
        assert!(world.objects.iter().any(|object| object.id == ObjId(2)));

        let deleted: i64 = store
            .client()
            .del(module_key)
            .await
            .expect("remove deterministic poison");
        assert_eq!(deleted, 1);
        let receipt = store
            .reconcile_authoritative(bundle.token(), bundle.bundle_hash())
            .await
            .expect("resume exact replay after repair");
        assert!(receipt.matches_bundle(&bundle));
    }
);

redis_gated!(
    authoritative_ledger_wrong_type_survives_partial_replay_and_reconnect,
    store,
    {
        use fred::interfaces::KeysInterface;

        seed_minimal_world(&store).await;
        let bundle = authoritative_ledger_bundle(14, 24);
        let token = bundle.token();
        let hash = bundle.bundle_hash();
        store
            .reserve_authoritative_intent(bundle.clone())
            .await
            .expect("reserve mixed Ledger intent");

        let ledger_key = "mod:redis_toy:log:economy:0";
        let _: () = store
            .client()
            .set(ledger_key, "wrong type", None, None, false)
            .await
            .expect("install deterministic Ledger poison");
        let error = store
            .reconcile_authoritative(token, hash)
            .await
            .expect_err("RedisJSON must reject the poisoned Ledger target");
        assert!(matches!(error, StoreError::Redis(_)), "got {error:?}");
        assert!(!error.is_transient());
        assert_eq!(
            store
                .authoritative_status(token, hash)
                .await
                .expect("mixed intent survives partial replay"),
            BundleStatus::PendingExact
        );
        assert_eq!(
            store
                .module_json_get("redis_toy", "action-state/v1/guarded/2")
                .await
                .expect("typed post-image precedes Ledger target"),
            Some(serde_json::json!({ "amount": 1 }))
        );
        let deleted: i64 = store
            .client()
            .del(ledger_key)
            .await
            .expect("remove deterministic Ledger poison");
        assert_eq!(deleted, 1);
        drop(store);

        let url = std::env::var("REDIS_URL").expect("checked earlier");
        let store = RedisStore::connect(&url).await.expect("reconnect");
        let receipt = store
            .reconcile_authoritative(token, hash)
            .await
            .expect("resume exact mixed replay after reconnect");
        assert!(receipt.matches_bundle(&bundle));
        assert_eq!(
            store
                .module_json_get("redis_toy", "log:economy:0")
                .await
                .expect("read recovered Ledger chunk"),
            Some(serde_json::json!({
                "chunk": 0,
                "sealed": true,
                "entries": [{ "seq": 0, "value": { "amount": 7 } }]
            }))
        );
        let checkpoint = store
            .checkpoint_authoritative(token, hash)
            .await
            .expect("checkpoint recovered mixed replay");
        assert_eq!(checkpoint.receipt, receipt);
    }
);

redis_gated!(index_bootstrap_and_search, store, {
    // ensure_index already ran in connect(); running it again must be a
    // clean no-op ("Index already exists" is swallowed).
    store.ensure_index().await;

    // Write a distinctively named object and find it through FT.SEARCH.
    let mut obj = mush_core::Obj::new(
        mush_core::ObjId(7),
        mush_core::ObjKind::Thing,
        "Xyzzyplugh",
        mush_core::GOD,
        100,
    );
    obj.location = Some(mush_core::LIMBO);
    store
        .write(WriteBatch {
            serial: 1,
            upserts: vec![obj],
            next_id: Some(8),
            ..WriteBatch::default()
        })
        .await
        .expect("write searchable object");

    // Indexing is near-synchronous for JSON docs, but give it a moment.
    let mut found = Vec::new();
    for _ in 0..20 {
        found = store.search_names("Xyzzyplugh").await.expect("ft_search");
        if !found.is_empty() {
            break;
        }
        tokio::time::sleep(std::time::Duration::from_millis(100)).await;
    }
    assert_eq!(
        found,
        vec![mush_core::ObjId(7)],
        "FT index must resolve the object by name"
    );
});

redis_gated!(search_special_characters_are_literal, store, {
    // A query full of RediSearch syntax must be escaped into a literal
    // term: no syntax error, just no matches.
    let found = store
        .search_names("no)such|name* -neg @field:(x)")
        .await
        .expect("escaped query must not be a syntax error");
    assert!(found.is_empty());
});

redis_gated!(link_character_rejects_non_array_characters, store, {
    use fred::interfaces::RedisJsonInterface;
    use mush_store::{AccountRec, StoreError};

    store
        .create_account(AccountRec {
            id: None,
            name: "Mangled".into(),
            argon2_hash: "h".into(),
            created: 1,
            characters: vec![],
            ssh_keys: vec![],
            discord: None,
        })
        .await
        .expect("create account");
    // Clobber the characters field with a non-array. JSON.ARRAPPEND then
    // replies [nil] for the matched path — which must surface as Corrupt,
    // not silently link nothing.
    let _: Option<String> = store
        .client()
        .json_set("account:mangled", "$.characters", "\"oops\"", None)
        .await
        .expect("clobber characters");
    let err = store
        .link_character("mangled", mush_core::ObjId(7), "Ghost")
        .await
        .expect_err("linking into a non-array must fail");
    assert!(
        matches!(err, StoreError::Corrupt(_)),
        "expected Corrupt, got {err:?}"
    );
});

redis_gated!(set_account_ssh_keys_on_legacy_doc, store, {
    use fred::interfaces::RedisJsonInterface;
    use mush_store::SshKeyRec;

    // Simulate an account doc that predates the ssh_keys field: write the
    // root JSON with no `ssh_keys` key at all. set_account_ssh_keys must
    // still place the array (its `$.ssh_keys` path does not yet exist, so
    // an XX set would have failed — the whole point of the create-or-replace
    // gate).
    let _: Option<String> = store
        .client()
        .json_set(
            "account:legacy",
            "$",
            r#"{"name":"Legacy","argon2_hash":"$argon2id$x","created":1,"characters":[]}"#,
            None,
        )
        .await
        .expect("write legacy account doc");

    // It deserializes (additive #[serde(default)]) with an empty key list.
    let rec = store
        .get_account("legacy")
        .await
        .expect("get")
        .expect("exists");
    assert!(rec.ssh_keys.is_empty(), "legacy doc has no keys");

    let keys = vec![SshKeyRec {
        openssh: "ssh-ed25519 AAAAlegacy nick@box".into(),
        fingerprint: "SHA256:legacy".into(),
        added: 42,
    }];
    assert!(
        store
            .set_account_ssh_keys("legacy", &keys)
            .await
            .expect("set on legacy doc must succeed"),
        "existing legacy account must report true"
    );
    let rec = store
        .get_account("legacy")
        .await
        .expect("get")
        .expect("exists");
    assert_eq!(rec.ssh_keys, keys, "keys written onto a pre-field doc");
    assert_eq!(rec.name, "Legacy", "rest of the doc intact");
});

redis_gated!(ban_native_ttl, store, {
    // Bans expire server-side via EXAT — no client filtering. Two bans, two
    // claims: a long-TTL ban proves visibility (immune to client/server clock
    // skew and WAN latency, both real when REDIS_URL crosses an SSH tunnel),
    // and a short-TTL ban proves per-key server-side expiry, polled with a
    // deadline rather than a fixed sleep for the same reason.
    let now = std::time::SystemTime::now()
        .duration_since(std::time::UNIX_EPOCH)
        .unwrap()
        .as_secs() as i64;
    store
        .set_ban("10.0.0.1", Some(now + 60), "long enough to observe")
        .await
        .expect("set long ban");
    store
        .set_ban("10.0.0.2", Some(now + 2), "blink and it's gone")
        .await
        .expect("set short ban");
    let bans = store.get_bans().await.expect("get_bans");
    assert!(
        bans.iter().any(|b| b.ip == "10.0.0.1"),
        "long ban visible before expiry: {bans:?}"
    );
    let deadline = std::time::Instant::now() + std::time::Duration::from_secs(15);
    loop {
        let bans = store.get_bans().await.expect("get_bans while polling");
        if !bans.iter().any(|b| b.ip == "10.0.0.2") {
            assert!(
                bans.iter().any(|b| b.ip == "10.0.0.1"),
                "expiry must be per-key: long ban vanished with the short one"
            );
            break;
        }
        assert!(
            std::time::Instant::now() < deadline,
            "Redis TTL never expired the short ban: {bans:?}"
        );
        tokio::time::sleep(std::time::Duration::from_millis(250)).await;
    }
});

redis_gated!(token_native_ttl, store, {
    // Tokens expire server-side via EXAT — same claims as ban_native_ttl:
    // a long-TTL token proves visibility despite clock skew/WAN latency,
    // a short-TTL token proves per-key server-side expiry (polled).
    use mush_store::TokenRecord;
    let now = std::time::SystemTime::now()
        .duration_since(std::time::UNIX_EPOCH)
        .unwrap()
        .as_secs() as i64;
    let rec = |expires: i64| TokenRecord {
        account: "Nick".into(),
        created: now,
        expires,
    };
    store
        .token_put("longhash".into(), rec(now + 60))
        .await
        .expect("put long token");
    store
        .token_put("shorthash".into(), rec(now + 2))
        .await
        .expect("put short token");
    assert!(
        store
            .token_get("longhash")
            .await
            .expect("get long")
            .is_some(),
        "long token visible before expiry"
    );
    let deadline = std::time::Instant::now() + std::time::Duration::from_secs(15);
    loop {
        if store
            .token_get("shorthash")
            .await
            .expect("get short while polling")
            .is_none()
        {
            assert!(
                store
                    .token_get("longhash")
                    .await
                    .expect("get long after short expired")
                    .is_some(),
                "expiry must be per-key: long token vanished with the short one"
            );
            break;
        }
        assert!(
            std::time::Instant::now() < deadline,
            "Redis TTL never expired the short token"
        );
        tokio::time::sleep(std::time::Duration::from_millis(250)).await;
    }
});

redis_gated!(kill9_equivalent_reconnect_load, store, {
    // The store-side half of the M2 exit criterion: write a world, drop the
    // client (a kill -9'd server never says goodbye), reconnect fresh, and
    // load an identical world including the last acked batch.
    suite::empty_seed_load_round_trip(&store).await;
    store
        .write(WriteBatch {
            serial: 99,
            upserts: vec![{
                let mut o = mush_core::Obj::new(
                    mush_core::ObjId(2),
                    mush_core::ObjKind::Thing,
                    "last acked command",
                    mush_core::GOD,
                    100,
                );
                o.location = Some(mush_core::LIMBO);
                o
            }],
            next_id: Some(3),
            durable: true,
            ..WriteBatch::default()
        })
        .await
        .expect("last write");
    drop(store); // no quit(), no drain(): simulated hard kill

    let url = std::env::var("REDIS_URL").expect("checked earlier");
    let store = RedisStore::connect(&url).await.expect("reconnect");
    let snap = store
        .load_world()
        .await
        .expect("load after hard kill")
        .expect("world survived");
    assert_eq!(snap.next_id, 3);
    assert!(
        snap.objects.iter().any(|o| o.name == "last acked command"),
        "the last acked batch must be present after restart"
    );
    store.wipe_namespaces().await.expect("cleanup");
    store.close().await.expect("close");
});

// One undecodable object doc must not take the whole world load with it.
//
// This is a Redis-only failure and belongs to a live server: `load_world`
// used to call a helper that did transport *and* decode in one step, and
// propagated the decode error with `?` **outside** the per-key match that
// already skips a corrupt doc. So a single object whose `locks` nested past
// what `serde_json` will read back made the entire world unloadable, naming
// no key. The in-memory store never had the bug (it decodes inside the
// loop), which is why the same test there proves nothing — the parity case
// lives in `memory.rs` as a pin, this one is the regression.
//
// The knife edge is real rather than contrived: RedisJSON parses `JSON.SET`
// with the same `serde_json`, so it happily stores a document one level
// under the limit — and then `JSON.GET key $` hands it back wrapped in a
// one-element path-match array, which spends that last level.
redis_gated!(
    one_undecodable_object_doc_does_not_abort_the_world_load,
    store,
    {
        let doc = deep_lock_obj_doc(9, DEEPEST_STORABLE_DOC);
        // Prove the fixture before spending a round trip on it: storable,
        // and undecodable only once the reply wrapper is around it. If either
        // half stops holding, this test is vacuous and must say so.
        assert_eq!(
            mush_core::depth_of_json_text(&doc),
            DEEPEST_STORABLE_DOC,
            "the fixture is built to an exact depth"
        );
        serde_json::from_str::<serde_json::Value>(&doc)
            .expect("a doc at the limit must still be storable, or nothing can be planted");
        serde_json::from_str::<Vec<serde_json::Value>>(&format!("[{doc}]")).expect_err(
            "the JSON.GET wrapper must push the fixture past the decode limit, or this              test proves nothing",
        );

        let sound = |id: u32| Obj::new(ObjId(id), ObjKind::Thing, "keep", ObjId(1), 0);
        store
            .write(WriteBatch {
                serial: 1,
                upserts: vec![sound(1), sound(2)],
                next_id: Some(10),
                durable: true,
                ..WriteBatch::default()
            })
            .await
            .expect("seed two sound objects");
        store
            .debug_plant_raw_doc("obj:9", &doc)
            .await
            .expect("RedisJSON stores a document at its own parser's limit");

        let capture = Capture::default();
        let subscriber = tracing_subscriber::fmt()
            .with_ansi(false)
            .with_writer(capture.clone())
            .finish();
        let guard = tracing::subscriber::set_default(subscriber);
        let snapshot = store
            .load_world()
            .await
            .expect("one undecodable doc must not abort the load")
            .expect("a seeded store is not empty");
        drop(guard);

        assert_eq!(
            snapshot.corrupt_docs, 1,
            "the bad doc is counted, not fatal"
        );
        let mut ids: Vec<u32> = snapshot.objects.iter().map(|o| o.id.0).collect();
        ids.sort_unstable();
        assert_eq!(ids, vec![1, 2], "the sound objects still load");
        assert_eq!(snapshot.next_id, 10);

        let log = capture.text();
        assert!(
            log.contains("obj:9"),
            "the skipped key must be named or the operator cannot find it: {log}"
        );
        assert!(
            log.contains("undecodable object doc"),
            "the diagnostic must say what happened: {log}"
        );

        store.wipe_namespaces().await.expect("cleanup");
        store.close().await.expect("close");
    }
);

redis_gated!(
    ban_index_seeds_out_of_band_keys_on_fresh_connect_and_prunes_stale,
    store,
    {
        use fred::prelude::{ClientLike as _, KeysInterface as _, SetsInterface as _};

        // Seed an ordinary ban through the indexed path first, so the index
        // exists on Redis, then connect a second RedisStore instance to model
        // a process restart after an older rolled-back build (or operator)
        // wrote a raw `ban:{ip}` key without updating `meta:index:bans`.
        store
            .set_ban("198.51.100.1", None, "indexed ban")
            .await
            .expect("set indexed ban");

        let legacy_rec = mush_store::BanRec {
            ip: "198.51.100.2".to_owned(),
            reason: "legacy rollback ban".to_owned(),
            until_unix: None,
        };
        let legacy_doc = serde_json::to_string(&legacy_rec).expect("encode legacy ban");
        let url = std::env::var("REDIS_URL").expect("checked earlier");
        let raw_client: fred::clients::Client = fred::types::Builder::from_config(
            fred::types::config::Config::from_url(&url).expect("redis config"),
        )
        .build()
        .expect("build raw client");
        raw_client.init().await.expect("init raw client");
        let _: () = raw_client
            .set("ban:198.51.100.2", legacy_doc, None, None, false)
            .await
            .expect("plant out-of-band ban key");
        // Also plant a stale member in `meta:index:bans` whose key is absent.
        let _: i64 = raw_client
            .sadd(mush_store::redis::BAN_INDEX_KEY, "ban:198.51.100.99")
            .await
            .expect("plant stale index member");

        // Fresh process startup must scan once, discover the out-of-band ban,
        // return both bans, and prune the stale index member.
        let fresh = RedisStore::connect(&url).await.expect("fresh connect");
        let bans = fresh.get_bans().await.expect("get_bans on fresh connect");
        let ips: Vec<&str> = bans.iter().map(|b| b.ip.as_str()).collect();
        assert!(
            ips.contains(&"198.51.100.1") && ips.contains(&"198.51.100.2"),
            "expected both indexed and out-of-band bans after fresh connect, got {ips:?}"
        );
        let members: Vec<String> = raw_client
            .smembers(mush_store::redis::BAN_INDEX_KEY)
            .await
            .expect("smembers ban index");
        assert!(
            !members.iter().any(|m| m == "ban:198.51.100.99"),
            "stale ban member should be pruned from index: {members:?}"
        );
        assert!(
            members.iter().any(|m| m == "ban:198.51.100.2"),
            "out-of-band ban should be seeded into index: {members:?}"
        );

        let _ = raw_client.quit().await;
        fresh.close().await.expect("close fresh");
        store.wipe_namespaces().await.expect("cleanup");
        store.close().await.expect("close");
    }
);

// `JSON.MGET` answers a key of the wrong type with the null it gives a key that is gone.
// The load must not take the one for the other: the object would be lost without a word.
redis_gated!(
    a_wrong_typed_object_or_account_key_fails_the_load_and_never_vanishes,
    store,
    {
        use fred::prelude::KeysInterface as _;

        store.wipe_namespaces().await.expect("clean start");
        let mut batch = mush_store::WriteBatch::default();
        batch
            .upserts
            .push(Obj::new(ObjId(2), ObjKind::Thing, "whole", GOD, 0));
        batch.next_id = Some(100);
        store.write(batch).await.expect("seed the world");
        assert!(store.load_world().await.is_ok(), "a whole world loads");
        assert!(store.list_accounts().await.is_ok());

        for key in ["obj:77", "account:clobbered"] {
            let _: () = store
                .client()
                .set(key, "not a document", None, None, false)
                .await
                .expect("clobber a key");
        }
        let load = store.load_world().await.map(|_| ());
        assert!(load.is_err(), "obj:77 vanished from the load in silence");
        let accounts = store.list_accounts().await.map(|_| ());
        assert!(accounts.is_err(), "account:clobbered vanished in silence");

        store.wipe_namespaces().await.expect("cleanup");
        store.close().await.expect("close");
    }
);

// A Redis restored under a running gateway may hold bans that its index set lacks. The
// gateway sees that as a reconnect, and must enforce them on its next refresh.
redis_gated!(
    bans_missing_from_the_index_are_found_again_after_a_reconnect,
    store,
    {
        use fred::prelude::{ClientLike as _, KeysInterface as _};

        store.wipe_namespaces().await.expect("clean start");
        store
            .set_ban("198.51.100.1", None, "indexed")
            .await
            .expect("set a ban");
        assert_eq!(store.get_bans().await.expect("first read").len(), 1);

        let restored = mush_store::BanRec {
            ip: "198.51.100.2".to_owned(),
            reason: "in the restored backup".to_owned(),
            until_unix: None,
        };
        let _: () = store
            .client()
            .set(
                "ban:198.51.100.2",
                serde_json::to_string(&restored).expect("encode the ban"),
                None,
                None,
                false,
            )
            .await
            .expect("plant a ban that no index names");
        let mut reconnected = fred::prelude::EventInterface::reconnect_rx(store.client());
        store
            .client()
            .force_reconnection()
            .await
            .expect("drop the connection");
        reconnected.recv().await.expect("the client reconnects");

        let bans = store.get_bans().await.expect("read after the reconnect");
        assert!(
            bans.iter().any(|ban| ban.ip == "198.51.100.2"),
            "the restored ban is not enforced: {bans:?}"
        );

        store.wipe_namespaces().await.expect("cleanup");
        store.close().await.expect("close");
    }
);
