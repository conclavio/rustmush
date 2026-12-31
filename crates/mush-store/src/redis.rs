//! [`RedisStore`] — the authoritative [`ObjectStore`] over Redis 8 via
//! `fred` 10 (RESP3, auto-reconnect, RedisJSON, RediSearch).
//!
//! ## Key layout (PLAN.md "Redis data layout")
//!
//! | key                   | type        | contents                                  |
//! |-----------------------|-------------|-------------------------------------------|
//! | `obj:{id}`            | JSON doc    | one serialized [`mush_core::Obj`]         |
//! | `meta:next_id`        | string int  | id-allocator resume point                 |
//! | `meta:schema_version` | string int  | app-level schema version                  |
//! | `account:{lowername}` | JSON doc    | one [`AccountRec`] (display case inside)  |
//! | `ban:{ip}`            | string JSON | one [`BanRec`], native `EXAT` TTL         |
//! | `token:{hash}`        | string JSON | one [`TokenRecord`], native `EXAT` TTL    |
//! | `mod:{ns}:{key}`      | JSON/stream | module state ([`WriteBatch::module_ops`]) |
//! | `auth:intent:{token}` | string JSON | immutable full authoritative bundle       |
//! | `auth:receipt:{token}`| string JSON | immutable finalized exact witness         |
//! | `auth:idempotency:*`  | string JSON | scoped request-to-bundle binding           |
//! | `auth:pending`        | set         | recovery accelerator (not sole discovery) |
//! | `idx:objs`            | FT index    | see [`RedisStore::ensure_index`]          |
//!
//! Module ops ride the same `MULTI`/`EXEC` as the object writes:
//! `JsonSet` → `JSON.SET mod:{ns}:{key} $ <value>`, `Del` → `DEL`,
//! `StreamAppend` → `XADD mod:{ns}:{key} MAXLEN ~ {maxlen} * data <json>`
//! (approximate trimming: Redis keeps *at least* `maxlen` entries and trims
//! lazily by macro-node, so short streams may exceed the cap — callers read
//! back through [`ObjectStore::stream_range`], which bounds what they see).
//!
//! ## Write-through durability
//!
//! [`write`](ObjectStore::write) issues **one `MULTI`/`EXEC` transaction per
//! batch** — `JSON.SET` per upsert, `DEL` per delete, then the module ops in
//! queue order, `SET meta:next_id` last — and returns when `EXEC` succeeds. That reply *is* the ack: Redis
//! has applied the batch atomically. **Disk** durability is the server's
//! AOF policy (`appendfsync everysec` recommended, `always` for zero-loss),
//! configured server-side — there are no replicas, so `WAIT` adds nothing
//! and is not sent. `durable` batches are trace-tagged but acknowledged
//! identically.
//!
//! Atomicity caveat (Redis semantics, not ours): `MULTI`/`EXEC` aborts the
//! whole transaction on **queue-time** errors, but does **not** roll back a
//! command that fails at execution time (e.g. a `WRONGTYPE` after an
//! external client clobbered an `obj:*` key). Such a failure surfaces as an
//! `Err` from `write` with the batch possibly partially applied. Under this
//! crate's own key discipline that cannot happen; it takes outside
//! interference with the keyspace.
//!
//! Authoritative actions do not use that legacy transaction. A checked Lua
//! reservation stores the complete immutable intent, idempotency binding,
//! pending membership, retention counters, and object-allocation admission
//! before any post-image can materialize. A second checked Lua barrier
//! replays exact post-images, reads every target back without interleaving,
//! publishes the finalized witness, and removes pending membership. Redis
//! script errors are not rollback points, so an execution-time `WRONGTYPE`
//! may leave a prefix of post-images applied; the pre-existing full intent
//! deliberately remains discoverable and exactly replayable.
//!
//! ## Reconnects and outages
//!
//! The client is built with an exponential [`ReconnectPolicy`] (100ms → 30s,
//! unlimited attempts) **and a per-command timeout**
//! ([`COMMAND_TIMEOUT`]): fred does *not* fail commands while the
//! connection is down — it buffers them for replay after a reconnect — so
//! without the timeout an outage would hang callers forever instead of
//! erroring. With it, a command issued during an outage errors within
//! [`COMMAND_TIMEOUT`], which is what lets the world task's policy (pause
//! mutating commands, alert staff, reads continue from RAM) engage.
//! An unresponsive-connection watchdog ([`UNRESPONSIVE_TIMEOUT`]) also
//! force-closes black-holed TCP connections so the reconnect policy takes
//! over. Retrying a timed-out batch is safe even if it later lands anyway:
//! upserts are full-object snapshots and `SET meta:next_id` is absolute, so
//! a duplicate application is idempotent.
//!
//! ## Search index
//!
//! `idx:objs` (`FT.CREATE ... ON JSON PREFIX 1 obj:`) exists for staff
//! tooling and future features; the in-game `@find` walks RAM. Index
//! bootstrap is idempotent ("Index already exists" is success) and
//! **non-fatal**: a Redis build without the search module still boots the
//! game, and [`RedisStore::search_names`] simply errors.

use futures::TryStreamExt;
use futures::future::BoxFuture;
use mush_core::ledger::LOG_PREFIX;
use mush_core::{
    AuthoritativeBundle, CanonicalHash, CommitToken, IdempotencyScope, MAX_DURABLE_OUTBOX_INTENTS,
    Obj, ObjId, ReplayWrite, ScopedIdempotencyKey,
};
use serde::{Deserialize, Serialize};

use fred::clients::Client;
use fred::error::Error as FredError;
use fred::interfaces::{
    ClientLike, ConfigInterface, EventInterface, HashesInterface, KeysInterface, LuaInterface,
    RediSearchInterface, RedisJsonInterface, ServerInterface, SetsInterface, StreamsInterface,
    TransactionInterface,
};
use fred::prelude::{Builder, Config, Expiration, ReconnectPolicy, SetOptions};
use fred::types::redisearch::{
    FtCreateOptions, FtSearchOptions, IndexKind, SearchSchema, SearchSchemaKind,
};
use fred::types::{Key, MultipleKeys, MultipleValues, RespVersion, Value};

use crate::store::{AuthoritativeStore, ModuleDocs, ObjectStore};
use crate::types::{
    AccountRec, AuthoritativeCheckpointReceipt, AuthoritativeDiscardReceipt,
    AuthoritativeEpochRetirement, AuthoritativeIntentPage, AuthoritativeOutboxAttemptResult,
    AuthoritativeOutboxRecord, AuthoritativeQuarantineReceipt, AuthoritativeReadbackPhase,
    AuthoritativeReceipt, AuthoritativeRetentionUsage, AuthoritativeScanCursor, BanRec,
    BoundIdempotencyStatus, BundleStatus, CharacterRef, DiscordBanRec, DiscordCodeRecord,
    DiscordLinkRec, IdempotencyStatus, IntentReceipt, MAX_AUTHORITATIVE_DISCOVERY_PAGE,
    MAX_PENDING_AUTHORITATIVE_OUTBOX, MAX_RETAINED_AUTHORITATIVE_BYTES,
    MAX_RETAINED_AUTHORITATIVE_INTENTS, ModuleWrite, PendingAuthoritativeIntent, SshKeyRec,
    StoreError, TokenRecord, WorldSnapshot, WriteBatch, WriteReceipt, json_documents_agree,
    validate_module_key, validate_module_ns, validate_module_op, validate_token_hash,
};

/// Prefix of per-object JSON docs.
pub const OBJ_PREFIX: &str = "obj:";
/// Prefix of account JSON docs.
pub const ACCOUNT_PREFIX: &str = "account:";
/// Prefix of siteban keys.
pub const BAN_PREFIX: &str = "ban:";
/// Redis SET indexing active `ban:*` keys so periodic gateway siteban refreshes
/// read O(active_bans) via `SMEMBERS` + `MGET` instead of scanning the entire
/// keyspace with `SCAN ban:*`. `PrefixIndexSeed` scans again now and then, so
/// keys written out-of-band or by an older rolled-back build are always picked up.
pub const BAN_INDEX_KEY: &str = "meta:index:bans";
/// Redis SET indexing active `tempban-lift:*` keys so periodic gateway refreshes
/// read O(active_lifts) via `SMEMBERS` + `MGET` instead of full-DB `SCAN`.
pub const TEMPBAN_LIFT_INDEX_KEY: &str = "meta:index:tempban_lifts";
/// Maximum raw members scanned from [`TEMPBAN_LIFT_INDEX_KEY`] (live lifts are
/// still capped at 4,096; this bounds worst-case expired-member cleanup).
const MAX_TEMPBAN_INDEX_MEMBERS: usize = 65_536;

/// How long an index set is trusted before the keyspace is scanned again.
const PREFIX_INDEX_RESEED: std::time::Duration = std::time::Duration::from_secs(600);

/// When a process last folded a key prefix into its index set.
///
/// The set is only a shortcut: a ban it lacks would never be enforced. So the prefix is
/// scanned on the first read, again after every [`PREFIX_INDEX_RESEED`], and again after a
/// reconnect, because the Redis on the other end may be a restored one.
struct PrefixIndexSeed(std::sync::Mutex<PrefixIndexSeedState>);

struct PrefixIndexSeedState {
    seeded_at: Option<std::time::Instant>,
    reconnects: tokio::sync::broadcast::Receiver<fred::types::config::Server>,
}

impl PrefixIndexSeed {
    fn new(client: &Client) -> Self {
        Self(std::sync::Mutex::new(PrefixIndexSeedState {
            seeded_at: None,
            reconnects: client.reconnect_rx(),
        }))
    }

    fn state(&self) -> std::sync::MutexGuard<'_, PrefixIndexSeedState> {
        self.0
            .lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner)
    }

    /// Whether the prefix has to be scanned before the index set is read at `now`.
    fn due(&self, now: std::time::Instant) -> bool {
        use tokio::sync::broadcast::error::TryRecvError;
        let mut state = self.state();
        while let Ok(_) | Err(TryRecvError::Lagged(_)) = state.reconnects.try_recv() {
            state.seeded_at = None;
        }
        state
            .seeded_at
            .is_none_or(|at| now.saturating_duration_since(at) >= PREFIX_INDEX_RESEED)
    }

    /// The scan that began at `began` is in the index set.
    fn seeded(&self, began: std::time::Instant) {
        self.state().seeded_at = Some(began);
    }

    fn forget(&self) {
        self.state().seeded_at = None;
    }
}

/// Atomically write an expiring or permanent record and add its key to its
/// index set (`KEYS = [key, index_key]`, `ARGV = [doc, exat_or_empty]`).
const SET_INDEXED_LUA: &str = r#"
if ARGV[2] ~= '' then
    redis.call('SET', KEYS[1], ARGV[1], 'EXAT', ARGV[2])
else
    redis.call('SET', KEYS[1], ARGV[1])
end
redis.call('SADD', KEYS[2], KEYS[1])
return 1
"#;

/// Atomically delete a record and remove its key from its index set
/// (`KEYS = [key, index_key]`). Returns the number of deleted keys (0 or 1).
const DEL_INDEXED_LUA: &str = r#"
local n = redis.call('DEL', KEYS[1])
redis.call('SREM', KEYS[2], KEYS[1])
return n
"#;

/// Atomically prune expired members from an index set only if their key no
/// longer exists in Redis (`KEYS = [index_key]`, `ARGV = [key1, ...]`),
/// preventing a race where a concurrent re-write is removed by a stale read.
const PRUNE_STALE_INDEX_LUA: &str = r#"
local pruned = 0
for i = 1, #ARGV do
    if redis.call('EXISTS', ARGV[i]) == 0 then
        pruned = pruned + redis.call('SREM', KEYS[1], ARGV[i])
    end
end
return pruned
"#;
/// Prefix of web-session token keys (`token:{sha256-hex}`).
pub const TOKEN_PREFIX: &str = "token:";
/// Prefix of the Discord reverse index (`discord:user:{snowflake}` → lowercase
/// account name) — the link's uniqueness lock (D1).
pub const DISCORD_USER_PREFIX: &str = "discord:user:";
/// Prefix of pending Discord link codes (`discord:code:{sha256-hex}`, native TTL).
pub const DISCORD_CODE_PREFIX: &str = "discord:code:";
/// Prefix of Discord-scoped bans (`discord:ban:{snowflake}`).
pub const DISCORD_BAN_PREFIX: &str = "discord:ban:";
/// Prefix of module-state keys (`mod:{ns}:{key}`).
pub const MOD_PREFIX: &str = "mod:";
/// Id-allocator resume point.
pub const META_NEXT_ID: &str = "meta:next_id";
/// App-level schema version.
pub const META_SCHEMA_VERSION: &str = "meta:schema_version";
/// Name of the object search index.
pub const OBJ_INDEX: &str = "idx:objs";
/// Prefix of immutable full authoritative intents.
pub const AUTHORITATIVE_INTENT_PREFIX: &str = "auth:intent:";
/// Prefix of immutable finalized authoritative witnesses.
pub const AUTHORITATIVE_RECEIPT_PREFIX: &str = "auth:receipt:";
/// Prefix of compact never-finalized quarantine witnesses.
pub const AUTHORITATIVE_QUARANTINE_PREFIX: &str = "auth:quarantine:";
/// Prefix of scoped idempotency bindings addressed by canonical scope hash.
pub const AUTHORITATIVE_IDEMPOTENCY_PREFIX: &str = "auth:idempotency:";
/// Recovery accelerator; exhaustive intent scanning remains mandatory.
pub const AUTHORITATIVE_PENDING_INDEX: &str = "auth:pending";
/// Count of full intents retained until checkpoint compaction.
pub const AUTHORITATIVE_RETAINED_COUNT: &str = "auth:retained_count";
/// Encoded full-intent bytes retained until checkpoint compaction.
pub const AUTHORITATIVE_RETAINED_BYTES: &str = "auth:retained_bytes";
/// Prefix of durable per-scope minimum accepted idempotency epochs.
pub const AUTHORITATIVE_MINIMUM_EPOCH_PREFIX: &str = "auth:min_epoch:";
/// Changes whenever the set of retained full intents changes.
pub const AUTHORITATIVE_RETAINED_GENERATION: &str = "auth:retained_generation";
/// Prefix of stable durable-outbox item records.
pub const AUTHORITATIVE_OUTBOX_PREFIX: &str = "auth:outbox:item:";
/// Prefix of exact per-parent durable-outbox item manifests.
pub const AUTHORITATIVE_OUTBOX_PARENT_PREFIX: &str = "auth:outbox:parent:";
/// Independently enumerable non-terminal durable-outbox item ids.
pub const AUTHORITATIVE_OUTBOX_PENDING_INDEX: &str = "auth:outbox:pending";

const RESERVE_AUTHORITATIVE_LUA: &str = include_str!("lua/reserve_authoritative.lua");
const FINALIZE_AUTHORITATIVE_LUA: &str = include_str!("lua/finalize_authoritative.lua");
const CHECKPOINT_AUTHORITATIVE_LUA: &str = include_str!("lua/checkpoint_authoritative.lua");
const DISCARD_AUTHORITATIVE_LUA: &str = include_str!("lua/discard_authoritative.lua");
const RESTORE_AUTHORITATIVE_LUA: &str = include_str!("lua/restore_authoritative.lua");
const ADVANCE_AUTHORITATIVE_EPOCH_LUA: &str = include_str!("lua/advance_authoritative_epoch.lua");
const PURGE_AUTHORITATIVE_RECEIPT_LUA: &str = include_str!("lua/purge_authoritative_receipt.lua");
const TRANSITION_AUTHORITATIVE_OUTBOX_LUA: &str =
    include_str!("lua/transition_authoritative_outbox.lua");
const REPAIR_AUTHORITATIVE_RETENTION_LUA: &str =
    include_str!("lua/repair_authoritative_retention.lua");
const CREATE_FIRST_ACCOUNT_LUA: &str = include_str!("lua/create_first_account.lua");

/// Pre-hashed static Lua script executed via `EVALSHA`, falling back to
/// `SCRIPT LOAD` + `EVALSHA` only when Redis reports `NOSCRIPT`.
///
/// Avoids re-transmitting up to ~6.5 KB of raw Lua text and server-side SHA-1
/// hashing on every authoritative or indexed-key call.
struct CachedLuaScript {
    source: &'static str,
    sha1: String,
}

impl CachedLuaScript {
    fn from_lua(source: &'static str) -> Self {
        Self {
            source,
            sha1: sha1_hex(source.as_bytes()),
        }
    }

    async fn evalsha_with_reload<R, K, V>(
        &self,
        client: &Client,
        keys: K,
        args: V,
    ) -> Result<R, FredError>
    where
        R: fred::types::FromValue,
        K: Into<MultipleKeys> + Send,
        V: TryInto<MultipleValues> + Send,
        V::Error: Into<FredError> + Send,
    {
        let keys: MultipleKeys = keys.into();
        let args: MultipleValues = args.try_into().map_err(Into::into)?;
        match client
            .evalsha::<R, _, _, _>(self.sha1.as_str(), keys.clone(), args.clone())
            .await
        {
            Err(error) if error.details().starts_with("NOSCRIPT") => {
                let _: String = client.script_load(self.source).await?;
                client.evalsha(self.sha1.as_str(), keys, args).await
            }
            result => result,
        }
    }
}

/// FIPS 180-4 SHA-1 lowercase hex digest, matching Redis `SCRIPT LOAD` / `EVALSHA`
/// script hashes without pulling an extra crate into the workspace.
fn sha1_hex(input: &[u8]) -> String {
    let mut h0: u32 = 0x6745_2301;
    let mut h1: u32 = 0xEFCD_AB89;
    let mut h2: u32 = 0x98BA_DCFE;
    let mut h3: u32 = 0x1032_5476;
    let mut h4: u32 = 0xC3D2_E1F0;

    let bit_len = (input.len() as u64).wrapping_mul(8);
    let mut padded = Vec::with_capacity((input.len() + 9 + 63) & !63);
    padded.extend_from_slice(input);
    padded.push(0x80);
    while padded.len() % 64 != 56 {
        padded.push(0);
    }
    padded.extend_from_slice(&bit_len.to_be_bytes());

    for chunk in padded.as_chunks::<64>().0 {
        let mut w = [0u32; 80];
        for (slot, word_bytes) in w.iter_mut().take(16).zip(chunk.as_chunks::<4>().0) {
            *slot = u32::from_be_bytes(*word_bytes);
        }
        for i in 16..80 {
            let val = w[i - 3] ^ w[i - 8] ^ w[i - 14] ^ w[i - 16];
            w[i] = val.rotate_left(1);
        }
        let (mut a, mut b, mut c, mut d, mut e) = (h0, h1, h2, h3, h4);
        for (i, &word) in w.iter().enumerate() {
            let (f, k) = match i {
                0..=19 => ((b & c) | ((!b) & d), 0x5A82_7999u32),
                20..=39 => (b ^ c ^ d, 0x6ED9_EBA1u32),
                40..=59 => ((b & c) | (b & d) | (c & d), 0x8F1B_BCDC_u32),
                _ => (b ^ c ^ d, 0xCA62_C1D6_u32),
            };
            let temp = a
                .rotate_left(5)
                .wrapping_add(f)
                .wrapping_add(e)
                .wrapping_add(k)
                .wrapping_add(word);
            e = d;
            d = c;
            c = b.rotate_left(30);
            b = a;
            a = temp;
        }
        h0 = h0.wrapping_add(a);
        h1 = h1.wrapping_add(b);
        h2 = h2.wrapping_add(c);
        h3 = h3.wrapping_add(d);
        h4 = h4.wrapping_add(e);
    }

    format!("{h0:08x}{h1:08x}{h2:08x}{h3:08x}{h4:08x}")
}

fn cached_script(
    slot: &'static std::sync::OnceLock<CachedLuaScript>,
    source: &'static str,
) -> &'static CachedLuaScript {
    slot.get_or_init(|| CachedLuaScript::from_lua(source))
}

fn set_indexed_script() -> &'static CachedLuaScript {
    static SCRIPT: std::sync::OnceLock<CachedLuaScript> = std::sync::OnceLock::new();
    cached_script(&SCRIPT, SET_INDEXED_LUA)
}

fn del_indexed_script() -> &'static CachedLuaScript {
    static SCRIPT: std::sync::OnceLock<CachedLuaScript> = std::sync::OnceLock::new();
    cached_script(&SCRIPT, DEL_INDEXED_LUA)
}

fn prune_stale_index_script() -> &'static CachedLuaScript {
    static SCRIPT: std::sync::OnceLock<CachedLuaScript> = std::sync::OnceLock::new();
    cached_script(&SCRIPT, PRUNE_STALE_INDEX_LUA)
}

fn reserve_authoritative_script() -> &'static CachedLuaScript {
    static SCRIPT: std::sync::OnceLock<CachedLuaScript> = std::sync::OnceLock::new();
    cached_script(&SCRIPT, RESERVE_AUTHORITATIVE_LUA)
}

fn finalize_authoritative_script() -> &'static CachedLuaScript {
    static SCRIPT: std::sync::OnceLock<CachedLuaScript> = std::sync::OnceLock::new();
    cached_script(&SCRIPT, FINALIZE_AUTHORITATIVE_LUA)
}

fn checkpoint_authoritative_script() -> &'static CachedLuaScript {
    static SCRIPT: std::sync::OnceLock<CachedLuaScript> = std::sync::OnceLock::new();
    cached_script(&SCRIPT, CHECKPOINT_AUTHORITATIVE_LUA)
}

fn discard_authoritative_script() -> &'static CachedLuaScript {
    static SCRIPT: std::sync::OnceLock<CachedLuaScript> = std::sync::OnceLock::new();
    cached_script(&SCRIPT, DISCARD_AUTHORITATIVE_LUA)
}

fn restore_authoritative_script() -> &'static CachedLuaScript {
    static SCRIPT: std::sync::OnceLock<CachedLuaScript> = std::sync::OnceLock::new();
    cached_script(&SCRIPT, RESTORE_AUTHORITATIVE_LUA)
}

fn advance_authoritative_epoch_script() -> &'static CachedLuaScript {
    static SCRIPT: std::sync::OnceLock<CachedLuaScript> = std::sync::OnceLock::new();
    cached_script(&SCRIPT, ADVANCE_AUTHORITATIVE_EPOCH_LUA)
}

fn purge_authoritative_receipt_script() -> &'static CachedLuaScript {
    static SCRIPT: std::sync::OnceLock<CachedLuaScript> = std::sync::OnceLock::new();
    cached_script(&SCRIPT, PURGE_AUTHORITATIVE_RECEIPT_LUA)
}

fn transition_authoritative_outbox_script() -> &'static CachedLuaScript {
    static SCRIPT: std::sync::OnceLock<CachedLuaScript> = std::sync::OnceLock::new();
    cached_script(&SCRIPT, TRANSITION_AUTHORITATIVE_OUTBOX_LUA)
}

fn repair_authoritative_retention_script() -> &'static CachedLuaScript {
    static SCRIPT: std::sync::OnceLock<CachedLuaScript> = std::sync::OnceLock::new();
    cached_script(&SCRIPT, REPAIR_AUTHORITATIVE_RETENTION_LUA)
}

fn token_touch_cas_script() -> &'static CachedLuaScript {
    static SCRIPT: std::sync::OnceLock<CachedLuaScript> = std::sync::OnceLock::new();
    cached_script(&SCRIPT, TOKEN_TOUCH_CAS_LUA)
}

fn create_first_account_script() -> &'static CachedLuaScript {
    static SCRIPT: std::sync::OnceLock<CachedLuaScript> = std::sync::OnceLock::new();
    cached_script(&SCRIPT, CREATE_FIRST_ACCOUNT_LUA)
}

/// Atomic compare-and-swap sliding-TTL update for `token:{hash}` (P2-CORE-14):
/// updates the JSON payload and `EXAT` TTL only when the key still exists and
/// holds the exact snapshot observed before mutation. A concurrent `DEL`
/// (logout / `@newpassword`) or TTL expiry returns `0` and is never
/// resurrected; a concurrent `token_touch` returns `-1` so the caller retries.
const TOKEN_TOUCH_CAS_LUA: &str = r#"
local cur = redis.call('GET', KEYS[1])
if not cur then
  return 0
end
if cur ~= ARGV[1] then
  return -1
end
local res = redis.call('SET', KEYS[1], ARGV[2], 'EXAT', ARGV[3], 'XX')
if res then
  return 1
end
return 0
"#;

/// Bounded CAS retries when concurrent `token_touch` calls race on the same
/// live key.
const TOKEN_TOUCH_CAS_ATTEMPTS: usize = 8;

/// SCAN page size used for bulk key walks.
const SCAN_PAGE: u32 = 500;

/// Per-command timeout. Commands issued while the connection is down error
/// after this long instead of buffering until a reconnect (see the module
/// docs — the whole pause-on-outage policy depends on writes *failing*).
pub const COMMAND_TIMEOUT: std::time::Duration = std::time::Duration::from_secs(5);

/// How long a connection may sit with an unanswered frame before fred
/// force-closes it and reconnects (catches black-holed TCP).
pub const UNRESPONSIVE_TIMEOUT: std::time::Duration = std::time::Duration::from_secs(10);

fn obj_key(id: ObjId) -> String {
    format!("{OBJ_PREFIX}{}", id.0)
}

fn account_key(name: &str) -> String {
    format!("{ACCOUNT_PREFIX}{}", name.to_lowercase())
}

fn ban_key(ip: &str) -> String {
    format!("{BAN_PREFIX}{ip}")
}

fn token_key(hash: &str) -> String {
    format!("{TOKEN_PREFIX}{hash}")
}

fn discord_user_key(user_id: u64) -> String {
    format!("{DISCORD_USER_PREFIX}{user_id}")
}

fn discord_code_key(hash: &str) -> String {
    format!("{DISCORD_CODE_PREFIX}{hash}")
}

fn discord_ban_key(user_id: u64) -> String {
    format!("{DISCORD_BAN_PREFIX}{user_id}")
}

/// `mod:{ns}:{key}`. Callers validate `ns`/`key` first (see
/// [`crate::types::validate_module_ns`]): with a `:`-free namespace the key
/// is unambiguous.
fn module_key(ns: &str, key: &str) -> String {
    format!("{MOD_PREFIX}{ns}:{key}")
}

fn authoritative_intent_key(token: CommitToken) -> String {
    format!("{AUTHORITATIVE_INTENT_PREFIX}{token}")
}

fn authoritative_receipt_key(token: CommitToken) -> String {
    format!("{AUTHORITATIVE_RECEIPT_PREFIX}{token}")
}

fn authoritative_quarantine_key(token: CommitToken) -> String {
    format!("{AUTHORITATIVE_QUARANTINE_PREFIX}{token}")
}

fn authoritative_outbox_key(item_id: CanonicalHash) -> String {
    format!("{AUTHORITATIVE_OUTBOX_PREFIX}{item_id}")
}

fn authoritative_outbox_parent_key(token: CommitToken) -> String {
    format!("{AUTHORITATIVE_OUTBOX_PARENT_PREFIX}{token}")
}

fn authoritative_outbox_parent_doc(
    records: &[AuthoritativeOutboxRecord],
) -> Result<String, StoreError> {
    Ok(serde_json::to_string(
        &records
            .iter()
            .map(AuthoritativeOutboxRecord::item_id)
            .collect::<Vec<_>>(),
    )?)
}

fn decode_outbox_parent_doc(doc: &str) -> Result<Vec<CanonicalHash>, StoreError> {
    let ids: Vec<CanonicalHash> = serde_json::from_str(doc)
        .map_err(|error| StoreError::AuthoritativeCorrupt(error.to_string()))?;
    if ids.len() > MAX_DURABLE_OUTBOX_INTENTS {
        return Err(StoreError::AuthoritativeCorrupt(format!(
            "durable outbox parent manifest contains {} items; maximum is {MAX_DURABLE_OUTBOX_INTENTS}",
            ids.len()
        )));
    }
    let unique: std::collections::BTreeSet<_> = ids.iter().copied().collect();
    if unique.len() != ids.len() || serde_json::to_string(&ids)? != doc {
        return Err(StoreError::AuthoritativeCorrupt(
            "durable outbox parent manifest is duplicate or non-canonical".to_owned(),
        ));
    }
    Ok(ids)
}

fn authoritative_idempotency_key(key: &ScopedIdempotencyKey) -> Result<String, StoreError> {
    let value = serde_json::to_value(key)?;
    let digest = CanonicalHash::for_canonical_value(
        "authoritative_idempotency_address.v1",
        1,
        &value,
        64 * 1024,
    )
    .map_err(|error| StoreError::Invalid(format!("invalid idempotency identity: {error}")))?;
    Ok(format!("{AUTHORITATIVE_IDEMPOTENCY_PREFIX}{digest}"))
}

fn authoritative_minimum_epoch_key(scope: &IdempotencyScope) -> Result<String, StoreError> {
    let value = serde_json::to_value(scope)?;
    let digest = CanonicalHash::for_canonical_value(
        "authoritative_idempotency_scope.v1",
        1,
        &value,
        64 * 1024,
    )
    .map_err(|error| StoreError::Invalid(format!("invalid idempotency scope: {error}")))?;
    Ok(format!("{AUTHORITATIVE_MINIMUM_EPOCH_PREFIX}{digest}"))
}

#[derive(Clone, Debug, Deserialize, Eq, PartialEq, Serialize)]
#[serde(deny_unknown_fields)]
struct RedisIdempotencyBinding {
    key: ScopedIdempotencyKey,
    ingress_hash: CanonicalHash,
    token: CommitToken,
    bundle_hash: CanonicalHash,
}

impl RedisIdempotencyBinding {
    fn for_bundle(bundle: &AuthoritativeBundle) -> Self {
        Self {
            key: bundle.idempotency().clone(),
            ingress_hash: bundle.ingress_hash(),
            token: bundle.token(),
            bundle_hash: bundle.bundle_hash(),
        }
    }

    fn for_receipt(receipt: &AuthoritativeReceipt) -> Self {
        Self {
            key: receipt.idempotency().clone(),
            ingress_hash: receipt.ingress_hash(),
            token: receipt.token(),
            bundle_hash: receipt.bundle_hash(),
        }
    }

    fn for_quarantine(receipt: &AuthoritativeQuarantineReceipt) -> Self {
        Self {
            key: receipt.idempotency().clone(),
            ingress_hash: receipt.ingress_hash(),
            token: receipt.token(),
            bundle_hash: receipt.bundle_hash(),
        }
    }
}

fn decode_outbox_record(doc: &str) -> Result<AuthoritativeOutboxRecord, StoreError> {
    let record: AuthoritativeOutboxRecord = serde_json::from_str(doc)
        .map_err(|error| StoreError::AuthoritativeCorrupt(error.to_string()))?;
    record.validate()?;
    let canonical = serde_json::to_string(&record)
        .map_err(|error| StoreError::AuthoritativeCorrupt(error.to_string()))?;
    if canonical != doc {
        return Err(StoreError::AuthoritativeCorrupt(
            "Redis authoritative outbox record is not in canonical storage form".to_owned(),
        ));
    }
    Ok(record)
}

fn expected_outbox_records(
    bundle: &AuthoritativeBundle,
) -> Result<Vec<AuthoritativeOutboxRecord>, StoreError> {
    bundle
        .durable_outbox()
        .iter()
        .cloned()
        .map(|intent| AuthoritativeOutboxRecord::new(bundle.token(), bundle.bundle_hash(), intent))
        .collect()
}

enum LoadedAuthoritative {
    Retained {
        bundle: Box<AuthoritativeBundle>,
        receipt: Option<AuthoritativeReceipt>,
    },
    Checkpointed(AuthoritativeReceipt),
}

struct RedisReplayWrite {
    key: String,
    kind: &'static str,
    post_image: String,
}

fn plan_authoritative_replay(
    bundle: &AuthoritativeBundle,
) -> Result<Vec<RedisReplayWrite>, StoreError> {
    bundle
        .writes()
        .iter()
        .map(|write| {
            Ok(match write {
                ReplayWrite::ObjectSet { object } => RedisReplayWrite {
                    key: obj_key(object.id),
                    kind: "json_set",
                    post_image: serde_json::to_string(object)?,
                },
                ReplayWrite::ObjectDelete { id } => RedisReplayWrite {
                    key: obj_key(*id),
                    kind: "delete",
                    post_image: String::new(),
                },
                ReplayWrite::ObjectAllocatorSet { next_id } => RedisReplayWrite {
                    key: META_NEXT_ID.to_owned(),
                    kind: "string_set",
                    post_image: next_id.to_string(),
                },
                ReplayWrite::ModuleJsonSet {
                    namespace,
                    key,
                    value,
                } => RedisReplayWrite {
                    key: module_key(namespace.as_str(), key.as_str()),
                    kind: "json_set",
                    post_image: serde_json::to_string(value)?,
                },
                ReplayWrite::ModuleDelete { namespace, key } => RedisReplayWrite {
                    key: module_key(namespace.as_str(), key.as_str()),
                    kind: "delete",
                    post_image: String::new(),
                },
                ReplayWrite::LedgerChunkSet { write } => RedisReplayWrite {
                    key: module_key(write.namespace().as_str(), write.key().as_str()),
                    kind: "json_set",
                    post_image: serde_json::to_string(write.chunk())?,
                },
            })
        })
        .collect()
}

/// Resolve a script's `READBACK_MISMATCH:<index>` against the plan that was
/// sent, so the refusal names the one key whose post-image disagreed.
///
/// Both scripts walk their replay pairs 1-based in the exact order `planned`
/// was pushed into `ARGV`, so the index they report is a direct offset into
/// the same slice the caller still holds. This resolution is local to the
/// call sites that have a plan in scope; [`authoritative_script_error`] is
/// shared by ten of them and stays a plain code translator. Anything that is
/// not a readback mismatch — or an index the plan cannot explain — falls
/// through to it unchanged.
fn authoritative_readback_error(
    code: &str,
    planned: &[RedisReplayWrite],
    phase: AuthoritativeReadbackPhase,
) -> Option<StoreError> {
    let write = planned.get(readback_mismatch_index(code)?.checked_sub(1)?)?;
    Some(StoreError::AuthoritativeReadbackMismatch {
        key: write.key.clone(),
        phase,
    })
}

/// The 1-based replay index a `READBACK_MISMATCH:<index>` reports, or `None`
/// for any other code.
///
/// Unresolved against the plan on purpose: checkpoint has to decide what kind
/// of write the index names before it can decide whether the refusal is
/// re-verifiable, and [`authoritative_readback_error`] still owns turning an
/// index into the refusal itself.
fn readback_mismatch_index(code: &str) -> Option<usize> {
    code.strip_prefix("READBACK_MISMATCH:")?
        .parse::<usize>()
        .ok()
}

/// The prefix finalize returns when its own `JSON.SET` read back as different
/// bytes.
const FINALIZED_RENORMALISED: &str = "FINALIZED_RENORMALISED:";

/// Resolve finalize's renormalisation *observation*.
///
/// `finalize_authoritative.lua` applies its replay writes and re-reads them in
/// one script, so a `json_set` target that reads back as different bytes says
/// only that RedisJSON re-serialized the document the same script had just
/// handed it — the write landed. That is not a refusal (refusing would strand a
/// durably applied post-image), so the script finishes and reports the first
/// index it saw; the caller logs it and counts it.
///
/// `Some` means "this code is that observation", with the planned key the index
/// names, or `None` inside it when the index is not one this plan can explain.
/// An unexplained index is still an observation and never a refusal: the script
/// has already written the receipt by the time it returns this code, and a
/// retry would take the idempotent arm and answer `FINALIZED` anyway, so
/// refusing here would be a coin toss rather than a verdict.
fn finalize_renormalisation<'a>(
    code: &str,
    planned: &'a [RedisReplayWrite],
) -> Option<Option<&'a str>> {
    let index = code.strip_prefix(FINALIZED_RENORMALISED)?;
    Some(
        index
            .parse::<usize>()
            .ok()
            .and_then(|index| index.checked_sub(1))
            .and_then(|index| planned.get(index))
            .map(|write| write.key.as_str()),
    )
}

fn authoritative_script_error(code: &str) -> StoreError {
    if code == "TOKEN_CONFLICT" {
        return StoreError::AuthoritativeTokenConflict;
    }
    if code == "IDEMPOTENCY_CONFLICT" {
        return StoreError::AuthoritativeIdempotencyConflict;
    }
    if code == "MISSING_INTENT" {
        return StoreError::AuthoritativeIntentMissing;
    }
    if code == "NOT_FINALIZED" {
        return StoreError::AuthoritativeNotFinalized;
    }
    if code == "ALREADY_FINALIZED" {
        return StoreError::AuthoritativeIntentAlreadyFinalized;
    }
    if code == "OUTBOX_PENDING" {
        return StoreError::AuthoritativeOutboxPending;
    }
    if let Some(pending) = code.strip_prefix("OUTBOX_CAPACITY:")
        && let Ok(pending) = pending.parse::<usize>()
    {
        return StoreError::AuthoritativeOutboxCapacity {
            pending,
            max_pending: MAX_PENDING_AUTHORITATIVE_OUTBOX,
        };
    }
    if let Some(capacity) = code.strip_prefix("CAPACITY:") {
        let mut parts = capacity.split(':');
        if let (Some(count), Some(bytes), None) = (parts.next(), parts.next(), parts.next())
            && let (Ok(retained_count), Ok(retained_bytes)) =
                (count.parse::<usize>(), bytes.parse::<usize>())
        {
            return StoreError::AuthoritativeCapacity {
                retained_count,
                retained_bytes,
                max_count: MAX_RETAINED_AUTHORITATIVE_INTENTS,
                max_bytes: MAX_RETAINED_AUTHORITATIVE_BYTES,
            };
        }
    }
    if let Some(pending) = code.strip_prefix("INTENT_IN_FLIGHT:")
        && let Ok(pending) = pending.parse::<usize>()
    {
        return StoreError::AuthoritativeIntentInFlight { pending };
    }
    if matches!(code, "INVALID_ALLOCATOR" | "MISSING_ALLOCATOR" | "ID_REUSE") {
        return StoreError::Invalid(format!(
            "Redis refused authoritative object allocation: {code}"
        ));
    }
    StoreError::AuthoritativeCorrupt(format!("Redis authoritative script returned {code:?}"))
}

fn parse_redis_u64(kind: &str, value: Option<String>) -> Result<u64, StoreError> {
    value.map_or(Ok(0), |value| {
        value
            .parse::<u64>()
            .ok()
            .filter(|parsed| parsed.to_string() == value)
            .ok_or_else(|| {
                StoreError::AuthoritativeCorrupt(format!(
                    "Redis authoritative {kind} is not a canonical u64"
                ))
            })
    })
}

/// The `SCAN` pattern for one module namespace. Two safety properties:
/// the trailing `:` separator keeps `mod:a:*` from matching `mod:ab:...`,
/// and glob metacharacters in `ns` are escaped so a namespace named `a*`
/// scans literally instead of widening the match.
fn module_scan_pattern(ns: &str) -> String {
    let mut escaped = String::with_capacity(ns.len() * 2);
    for c in ns.chars() {
        if matches!(c, '*' | '?' | '[' | ']' | '\\') {
            escaped.push('\\');
        }
        escaped.push(c);
    }
    format!("{MOD_PREFIX}{escaped}:*")
}

fn now_unix() -> i64 {
    std::time::SystemTime::now()
        .duration_since(std::time::UNIX_EPOCH)
        .map_or(0, |d| i64::try_from(d.as_secs()).unwrap_or(i64::MAX))
}

/// Whether a Redis error means "that key holds a different type". Core
/// Redis says `WRONGTYPE ...`; RedisJSON (live Redis 8 verified) says
/// `Existing key has wrong Redis type` — match both phrasings.
fn is_wrong_type_err(e: &fred::error::Error) -> bool {
    let msg = e.to_string().to_ascii_lowercase();
    msg.contains("wrongtype") || msg.contains("wrong redis type")
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
enum NonJsonModuleKey {
    Stream,
    Gone,
}

/// Classify a module key after a JSON read returned no document or wrong type.
/// Only a positively identified stream may be omitted from the JSON listing;
/// every other live Redis type is authoritative corruption.
fn classify_non_json_module_key(
    full_key: &str,
    redis_type: &str,
) -> Result<NonJsonModuleKey, StoreError> {
    match redis_type {
        "stream" => Ok(NonJsonModuleKey::Stream),
        "none" => Ok(NonJsonModuleKey::Gone),
        unexpected => Err(StoreError::Corrupt(format!(
            "module key {full_key:?} has unexpected Redis type {unexpected:?}"
        ))),
    }
}

/// The **transport** half of [`json_doc`]: `JSON.GET key $`, the reply
/// verbatim — RedisJSON's one-element path-match array, still text.
/// `Ok(None)` when the key is gone.
///
/// Every error from here is a *read* failure (connection, timeout,
/// `WRONGTYPE`) and never a statement about what the document contains, which
/// is the whole point of the split: a caller reading a namespace key by key
/// can propagate a read failure and still attribute a bad document to the one
/// key that carries it.
async fn json_doc_reply(client: &Client, key: &str) -> Result<Option<String>, StoreError> {
    let raw: Option<String> = client
        .json_get::<Option<String>, _, &str, &str, &str, _>(key, None, None, None, "$")
        .await?;
    Ok(raw)
}

/// The **decode** half of [`json_doc`]: the path-match array parsed and
/// unwrapped. `Ok(None)` when the array is empty (the path matched nothing).
///
/// The error type is `serde_json`'s rather than [`StoreError`] so a caller
/// cannot accidentally treat "this one document is undecodable" as "the read
/// failed". That distinction is not theoretical: `serde_json` refuses at 128
/// container levels and the `JSON.GET` wrapper array spends one of them, so a
/// document RedisJSON itself accepted can still be undecodable here — one
/// stored object doc that must not take a whole world load down with it.
fn decode_json_doc(reply: &str) -> Result<Option<serde_json::Value>, serde_json::Error> {
    let mut matches: Vec<serde_json::Value> = serde_json::from_str(reply)?;
    if matches.is_empty() {
        return Ok(None);
    }
    Ok(Some(matches.swap_remove(0)))
}

/// `JSON.GET key $` → the raw doc, unwrapped from RedisJSON's one-element
/// path-match array. `Ok(None)` when the key is gone.
///
/// Transport and decode in one step, for the single-key reads where a bad
/// document *is* a failed read. A caller that must survive one bad document
/// among many uses [`json_doc_reply`] + [`decode_json_doc`] instead.
async fn json_doc(client: &Client, key: &str) -> Result<Option<serde_json::Value>, StoreError> {
    let Some(raw) = json_doc_reply(client, key).await? else {
        return Ok(None);
    };
    Ok(decode_json_doc(&raw)?)
}

/// [`json_doc`] without the decode: the document's **text**, unwrapped from
/// the path-match array by a borrowing scan (`RawValue`), so a ledger chunk
/// reaches boot as the bytes the store holds (J1). `Ok(None)` when the key is
/// gone.
async fn json_doc_text(client: &Client, key: &str) -> Result<Option<String>, StoreError> {
    let raw: Option<String> = client
        .json_get::<Option<String>, _, &str, &str, &str, _>(key, None, None, None, "$")
        .await?;
    let Some(raw) = raw else { return Ok(None) };
    let matches: Vec<&serde_json::value::RawValue> = serde_json::from_str(&raw)?;
    Ok(matches.first().map(|doc| doc.get().to_owned()))
}

/// Keys per `JSON.MGET` page in a namespace listing (J4).
const MGET_PAGE: usize = 256;
/// Best-effort Redis HASH mapping `ObjId` (decimal string) -> account name so
/// `account_for_character` resolves in 2 RTTs instead of scanning all accounts.
/// Every lookup verifies the target account still links that character.
const IDX_CHAR_ACCOUNT: &str = "idx:char_account";

/// Fetch raw `JSON.MGET keys... $` reply strings in one round trip without
/// parsing individual documents so callers can classify corrupt/over-deep docs
/// per key without aborting the whole page.
///
/// `None` means the key is gone. `JSON.MGET` answers a key of the wrong type with
/// the same null, so each null is read again on its own: a damaged key is the
/// error it always was, named here, and never a document that quietly vanished.
async fn json_mget_raw(
    client: &Client,
    keys: &[String],
) -> Result<Vec<Option<String>>, StoreError> {
    if keys.is_empty() {
        return Ok(Vec::new());
    }
    let raws: Vec<Option<String>> = client
        .json_mget::<Vec<Option<String>>, _, &str>(keys.to_vec(), "$")
        .await?;
    if raws.len() != keys.len() {
        return Err(StoreError::Corrupt(format!(
            "JSON.MGET answered {} of {} keys",
            raws.len(),
            keys.len()
        )));
    }
    let mut out = Vec::with_capacity(raws.len());
    for (key, raw) in keys.iter().zip(raws) {
        out.push(match raw {
            Some(raw) => Some(raw),
            None => json_doc_reply(client, key).await.inspect_err(|error| {
                tracing::error!(key, %error, "a key that should hold a JSON document does not");
            })?,
        });
    }
    Ok(out)
}

/// [`json_doc_text`] for a page of keys in one round trip: `JSON.MGET keys… $`,
/// each answer the root document's text or `None` for a key that is gone or
/// holds a non-JSON type. The caller must classify absent answers per key:
/// RedisJSON's `JSON.MGET` deliberately returns null for wrong-type keys.
async fn json_docs_text(
    client: &Client,
    keys: &[String],
) -> Result<Vec<Option<String>>, StoreError> {
    if keys.is_empty() {
        return Ok(Vec::new());
    }
    let raws: Vec<Option<String>> = client
        .json_mget::<Vec<Option<String>>, _, &str>(keys.to_vec(), "$")
        .await?;
    let mut out = Vec::with_capacity(keys.len());
    for raw in raws {
        let Some(raw) = raw else {
            out.push(None);
            continue;
        };
        let matches: Vec<&serde_json::value::RawValue> = serde_json::from_str(&raw)?;
        out.push(matches.first().map(|doc| doc.get().to_owned()));
    }
    if out.len() != keys.len() {
        return Err(StoreError::Corrupt(format!(
            "JSON.MGET answered {} of {} keys",
            out.len(),
            keys.len()
        )));
    }
    Ok(out)
}

/// [`json_doc_text`] with the non-JSON classification a namespace listing
/// needs: a stream or a key gone between SCAN and GET is `None`; a
/// type-clobbered key is the error it always was.
async fn json_doc_text_classified(
    client: &Client,
    full_key: &str,
) -> Result<Option<String>, StoreError> {
    // The namespace mixes JSON docs and streams under one prefix. JSON.GET on
    // either a legitimate stream *or* a type-clobbered key is a wrong-type
    // error, so the error by itself is not enough to decide that this key
    // belongs to stream_range. Positively identify the Redis type before
    // skipping it; otherwise corrupt authoritative state could silently
    // disappear during boot.
    match json_doc_text(client, full_key).await {
        Ok(Some(text)) => return Ok(Some(text)),
        Ok(None) => {}
        Err(StoreError::Redis(e)) if is_wrong_type_err(&e) => {}
        Err(e) => return Err(e),
    }
    let redis_type: String = client.r#type(full_key).await?;
    match classify_non_json_module_key(full_key, &redis_type)? {
        NonJsonModuleKey::Stream => {
            tracing::debug!(key = full_key, "skipping module stream key");
            Ok(None)
        }
        // The key may legitimately expire or be deleted between
        // SCAN/JSON.GET/TYPE. There is no state left to hydrate.
        NonJsonModuleKey::Gone => Ok(None),
    }
}

/// See the [module docs](self).
pub struct RedisStore {
    client: Client,
    /// The ledger archive tier, when attached (J5).
    archive: Option<std::sync::Arc<crate::archive::LedgerArchive>>,
    /// How many finalize readbacks have observed RedisJSON renormalizing a
    /// post-image the same script had just written. Not an error count: the
    /// write landed. It is the only witness that the relaxed `json_set` arm
    /// ever fires, so an operator can tell "provably cannot happen" from
    /// "happens on every write" without a live experiment.
    renormalised_finalize_readbacks: std::sync::atomic::AtomicU64,
    /// How many checkpoints have re-verified a refused readback as a document
    /// and retried the script once. Also not an error count: the write is
    /// there, spelled differently. It is the bound as much as the witness —
    /// one per checkpoint, ever, because the retry carries the verified
    /// indices and a second disagreement is a refusal.
    reverified_checkpoint_readbacks: std::sync::atomic::AtomicU64,
    /// When `ban:*` was last folded into [`BAN_INDEX_KEY`].
    ban_index_seed: PrefixIndexSeed,
    /// When `tempban-lift:*` was last folded into [`TEMPBAN_LIFT_INDEX_KEY`].
    tempban_index_seed: PrefixIndexSeed,
}

impl RedisStore {
    /// Connect to `url` (`redis://[user:pass@]host:port[/db]`), RESP3, with
    /// auto-reconnect and per-command timeouts, then bootstrap the search
    /// index (non-fatal).
    ///
    /// Fails fast if the server is unreachable — per PLAN, boot dies with a
    /// clear error rather than running without persistence.
    pub async fn connect(url: &str) -> Result<RedisStore, StoreError> {
        let store = RedisStore::connect_read_only(url).await?;
        store.ensure_index().await;
        Ok(store)
    }

    /// Connect without running any write-capable bootstrap.
    ///
    /// This narrow constructor exists for quarantine recovery: callers may
    /// issue authoritative reads before deciding whether ordinary writable
    /// boot is safe. In particular it does **not** call [`Self::ensure_index`]
    /// or run migrations. The returned type still implements [`ObjectStore`],
    /// so recovery code must expose it only through a read-only interface.
    pub async fn connect_read_only(url: &str) -> Result<RedisStore, StoreError> {
        let builder = RedisStore::configured_builder(url)?;
        let client = builder.build()?;
        client.init().await?;
        Ok(RedisStore {
            ban_index_seed: PrefixIndexSeed::new(&client),
            tempban_index_seed: PrefixIndexSeed::new(&client),
            client,
            archive: None,
            renormalised_finalize_readbacks: std::sync::atomic::AtomicU64::new(0),
            reverified_checkpoint_readbacks: std::sync::atomic::AtomicU64::new(0),
        })
    }

    /// Attach the ledger archive tier (J5): `log:` keys the primary lacks are
    /// served from it, and listings merge it in.
    #[must_use]
    pub fn with_archive(mut self, archive: std::sync::Arc<crate::archive::LedgerArchive>) -> Self {
        self.archive = Some(archive);
        self
    }

    /// The client [`Builder`] [`connect`](RedisStore::connect) uses: RESP3,
    /// fail-fast boot, unlimited exponential reconnects, and — critically —
    /// [`COMMAND_TIMEOUT`] / [`UNRESPONSIVE_TIMEOUT`] so a Redis outage
    /// surfaces as command errors instead of indefinite buffering (fred's
    /// default is to buffer commands while disconnected; see module docs).
    /// Factored out so the configuration is unit-testable without a server.
    pub fn configured_builder(url: &str) -> Result<Builder, StoreError> {
        let mut config = Config::from_url(url)?;
        config.version = RespVersion::RESP3;
        config.fail_fast = true;
        let mut builder = Builder::from_config(config);
        builder
            .set_policy(ReconnectPolicy::new_exponential(0, 100, 30_000, 2))
            .with_performance_config(|p| {
                p.default_command_timeout = COMMAND_TIMEOUT;
            })
            .with_connection_config(|c| {
                c.unresponsive.max_timeout = Some(UNRESPONSIVE_TIMEOUT);
            });
        Ok(builder)
    }

    /// Wrap an already-connected client (tests, pooling experiments).
    #[must_use]
    pub fn from_client(client: Client) -> RedisStore {
        RedisStore {
            ban_index_seed: PrefixIndexSeed::new(&client),
            tempban_index_seed: PrefixIndexSeed::new(&client),
            client,
            archive: None,
            renormalised_finalize_readbacks: std::sync::atomic::AtomicU64::new(0),
            reverified_checkpoint_readbacks: std::sync::atomic::AtomicU64::new(0),
        }
    }

    /// The underlying `fred` client, for subsystems that need raw commands
    /// (streams, tokens) until they grow their own store methods.
    #[must_use]
    pub fn client(&self) -> &Client {
        &self.client
    }

    /// How many finalize readbacks have observed a renormalized JSON
    /// post-image on this connection (see the field, and the readback loop in
    /// `lua/finalize_authoritative.lua`).
    ///
    /// Zero is the expected reading; a non-zero one says RedisJSON does not
    /// echo `serde_json`'s bytes, which is exactly the fact the byte compare
    /// used to hide behind a refusal.
    #[must_use]
    pub fn renormalised_finalize_readbacks(&self) -> u64 {
        self.renormalised_finalize_readbacks
            .load(std::sync::atomic::Ordering::Relaxed)
    }

    /// How many checkpoints on this connection have re-verified a refused
    /// readback as a document and re-issued the script once (see the field,
    /// and the readback loop in `lua/checkpoint_authoritative.lua`).
    ///
    /// It never exceeds one per checkpoint: the retry carries the indices this
    /// store proved, and any disagreement the retry still reports is the
    /// refusal it always was.
    #[must_use]
    pub fn reverified_checkpoint_readbacks(&self) -> u64 {
        self.reverified_checkpoint_readbacks
            .load(std::sync::atomic::Ordering::Relaxed)
    }

    /// Re-read every `json_set` target in `planned` and answer the 1-based
    /// replay indices whose stored document is the one the plan says it is —
    /// whatever the backend spelled it as.
    ///
    /// Called only after `checkpoint_authoritative.lua` has already refused on
    /// bytes, so the cost is paid only when the bytes already differ, and only
    /// on the json targets: `string_set` (`GET` after `SET`) and `delete`
    /// (`EXISTS` after `DEL`) are exact on both sides of the round trip and a
    /// disagreement there is a real clobber.
    ///
    /// Every json target is checked, not just the one the script named. The
    /// script reports the *first* index that disagreed and stops, so a backend
    /// that respells one post-image respells the others too; verifying only the
    /// named index would spend the single retry to reach the next one and then
    /// refuse — a bundle with two JSON writes could never checkpoint at all.
    /// One sweep of at most one `JSON.GET` per json write buys a retry that can
    /// actually succeed.
    ///
    /// The re-read is not atomic with the refused script. A key changed in that
    /// window can be verified as equal and let the checkpoint proceed against a
    /// state a concurrent writer produced — which the `OUTBOX`/CAS guards in the
    /// script still gate, and which boot reconcile re-verifies behind it.
    async fn reverified_json_post_images(
        &self,
        planned: &[RedisReplayWrite],
    ) -> Result<Vec<usize>, StoreError> {
        let json_entries: Vec<(usize, &RedisReplayWrite)> = planned
            .iter()
            .enumerate()
            .filter(|(_, write)| write.kind == "json_set")
            .collect();
        if json_entries.is_empty() {
            return Ok(Vec::new());
        }
        let keys: Vec<String> = json_entries
            .iter()
            .map(|(_, write)| write.key.clone())
            .collect();
        let observed_docs = json_docs_text(&self.client, &keys).await?;
        let mut verified = Vec::new();
        for ((slot, write), observed) in json_entries.into_iter().zip(observed_docs) {
            let Some(observed) = observed else {
                continue;
            };
            if json_documents_agree(&observed, &write.post_image) {
                // The script counts its replay pairs from one.
                verified.push(slot.saturating_add(1));
            }
        }
        Ok(verified)
    }

    /// Refuse the stronger host-power-loss receipt promise unless the live
    /// Redis server fsyncs every acknowledged AOF write, including while an
    /// AOF rewrite is running. CONFIG permission is therefore required only
    /// when this policy is selected.
    pub async fn require_host_power_loss_receipts(&self) -> Result<(), StoreError> {
        let appendonly: std::collections::HashMap<String, String> =
            self.client.config_get("appendonly").await?;
        let appendfsync: std::collections::HashMap<String, String> =
            self.client.config_get("appendfsync").await?;
        let no_fsync_on_rewrite: std::collections::HashMap<String, String> =
            self.client.config_get("no-appendfsync-on-rewrite").await?;
        let aof = appendonly
            .get("appendonly")
            .cloned()
            .unwrap_or_else(|| "<missing>".to_owned());
        let fsync = appendfsync
            .get("appendfsync")
            .cloned()
            .unwrap_or_else(|| "<missing>".to_owned());
        let skip_rewrite = no_fsync_on_rewrite
            .get("no-appendfsync-on-rewrite")
            .cloned()
            .unwrap_or_else(|| "<missing>".to_owned());
        if aof != "yes" || fsync != "always" || skip_rewrite != "no" {
            return Err(StoreError::Invalid(format!(
                "host-power-loss receipt policy requires Redis appendonly=yes, appendfsync=always, and no-appendfsync-on-rewrite=no (got {aof}, {fsync}, {skip_rewrite})"
            )));
        }
        Ok(())
    }

    async fn load_outbox_record(
        &self,
        item_id: CanonicalHash,
    ) -> Result<Option<(AuthoritativeOutboxRecord, String)>, StoreError> {
        let doc: Option<String> = self.client.get(authoritative_outbox_key(item_id)).await?;
        doc.map(|doc| {
            let record = decode_outbox_record(&doc)?;
            if record.item_id() != item_id {
                return Err(StoreError::AuthoritativeCorrupt(
                    "Redis authoritative outbox record is stored under the wrong item id"
                        .to_owned(),
                ));
            }
            Ok((record, doc))
        })
        .transpose()
    }

    async fn transition_outbox_record(
        &self,
        prior_doc: String,
        next: AuthoritativeOutboxRecord,
    ) -> Result<AuthoritativeOutboxRecord, StoreError> {
        let next_doc = serde_json::to_string(&next)?;
        let code: String = transition_authoritative_outbox_script()
            .evalsha_with_reload(
                &self.client,
                vec![
                    authoritative_outbox_key(next.item_id()),
                    AUTHORITATIVE_OUTBOX_PENDING_INDEX.to_owned(),
                ],
                vec![
                    prior_doc,
                    next_doc,
                    next.item_id().to_string(),
                    if next.state().is_terminal() { "0" } else { "1" }.to_owned(),
                ],
            )
            .await?;
        match code.as_str() {
            "UPDATED" | "RESUMED" => Ok(next),
            "OUTBOX_MISSING" => Err(StoreError::AuthoritativeOutboxMissing),
            "OUTBOX_CONFLICT" => Err(StoreError::AuthoritativeOutboxConflict),
            _ => Err(authoritative_script_error(&code)),
        }
    }

    async fn validate_outbox_parent(
        &self,
        record: &AuthoritativeOutboxRecord,
    ) -> Result<(), StoreError> {
        let Some(parent) = self
            .load_validated_authoritative(record.parent_token())
            .await?
        else {
            return Err(StoreError::AuthoritativeCorrupt(
                "Redis durable outbox item has no authoritative parent".to_owned(),
            ));
        };
        let parent_hash = match parent {
            LoadedAuthoritative::Retained {
                receipt: Some(receipt),
                ..
            }
            | LoadedAuthoritative::Checkpointed(receipt) => receipt.bundle_hash(),
            LoadedAuthoritative::Retained { receipt: None, .. } => {
                return Err(StoreError::AuthoritativeCorrupt(
                    "Redis durable outbox item belongs to an unfinalized parent".to_owned(),
                ));
            }
        };
        if parent_hash != record.parent_bundle_hash() {
            return Err(StoreError::AuthoritativeCorrupt(
                "Redis durable outbox item disagrees with its finalized parent".to_owned(),
            ));
        }
        Ok(())
    }

    async fn load_quarantine_receipt(
        &self,
        token: CommitToken,
    ) -> Result<Option<AuthoritativeQuarantineReceipt>, StoreError> {
        let doc: Option<String> = self.client.get(authoritative_quarantine_key(token)).await?;
        let Some(doc) = doc else {
            return Ok(None);
        };
        let receipt: AuthoritativeQuarantineReceipt = serde_json::from_str(&doc)
            .map_err(|error| StoreError::AuthoritativeCorrupt(error.to_string()))?;
        receipt.validate()?;
        if serde_json::to_string(&receipt)? != doc || receipt.token() != token {
            return Err(StoreError::AuthoritativeCorrupt(
                "Redis quarantine receipt is non-canonical or stored under the wrong token"
                    .to_owned(),
            ));
        }
        let binding_doc: Option<String> = self
            .client
            .get(authoritative_idempotency_key(receipt.idempotency())?)
            .await?;
        let binding: RedisIdempotencyBinding =
            serde_json::from_str(&binding_doc.ok_or_else(|| {
                StoreError::AuthoritativeCorrupt(
                    "Redis quarantine receipt is missing its idempotency binding".to_owned(),
                )
            })?)
            .map_err(|error| StoreError::AuthoritativeCorrupt(error.to_string()))?;
        if binding != RedisIdempotencyBinding::for_quarantine(&receipt) {
            return Err(StoreError::AuthoritativeCorrupt(
                "Redis quarantine receipt disagrees with its idempotency binding".to_owned(),
            ));
        }
        Ok(Some(receipt))
    }

    async fn load_validated_authoritative(
        &self,
        token: CommitToken,
    ) -> Result<Option<LoadedAuthoritative>, StoreError> {
        let intent_key = authoritative_intent_key(token);
        let receipt_key = authoritative_receipt_key(token);
        let mut pair: Vec<Option<String>> = self.client.mget(vec![intent_key, receipt_key]).await?;
        let receipt_doc = pair.pop().flatten();
        let intent_doc = pair.pop().flatten();
        let Some(intent_doc) = intent_doc else {
            let Some(receipt_doc) = receipt_doc else {
                return Ok(None);
            };
            let receipt: AuthoritativeReceipt = serde_json::from_str(&receipt_doc)
                .map_err(|error| StoreError::AuthoritativeCorrupt(error.to_string()))?;
            let canonical = serde_json::to_string(&receipt)
                .map_err(|error| StoreError::AuthoritativeCorrupt(error.to_string()))?;
            if canonical != receipt_doc {
                return Err(StoreError::AuthoritativeCorrupt(
                    "Redis checkpoint receipt is not in canonical storage form".to_owned(),
                ));
            }
            if receipt.token() != token {
                return Err(StoreError::AuthoritativeCorrupt(
                    "Redis checkpoint receipt is stored under the wrong token".to_owned(),
                ));
            }
            let binding_doc: Option<String> = self
                .client
                .get(authoritative_idempotency_key(receipt.idempotency())?)
                .await?;
            let binding_doc = binding_doc.ok_or_else(|| {
                StoreError::AuthoritativeCorrupt(
                    "Redis checkpoint receipt is missing its idempotency binding".to_owned(),
                )
            })?;
            let binding: RedisIdempotencyBinding = serde_json::from_str(&binding_doc)
                .map_err(|error| StoreError::AuthoritativeCorrupt(error.to_string()))?;
            if binding != RedisIdempotencyBinding::for_receipt(&receipt) {
                return Err(StoreError::AuthoritativeCorrupt(
                    "Redis checkpoint receipt disagrees with its idempotency binding".to_owned(),
                ));
            }
            return Ok(Some(LoadedAuthoritative::Checkpointed(receipt)));
        };
        let bundle: AuthoritativeBundle = serde_json::from_str(&intent_doc)
            .map_err(|error| StoreError::AuthoritativeCorrupt(error.to_string()))?;
        let canonical = serde_json::to_string(&bundle)
            .map_err(|error| StoreError::AuthoritativeCorrupt(error.to_string()))?;
        if canonical != intent_doc {
            return Err(StoreError::AuthoritativeCorrupt(
                "Redis retained intent is not in canonical storage form".to_owned(),
            ));
        }
        if bundle.token() != token {
            return Err(StoreError::AuthoritativeCorrupt(
                "Redis intent is stored under the wrong token".to_owned(),
            ));
        }
        let receipt = receipt_doc
            .map(|doc| {
                let receipt: AuthoritativeReceipt = serde_json::from_str(&doc)
                    .map_err(|error| StoreError::AuthoritativeCorrupt(error.to_string()))?;
                if !receipt.matches_bundle(&bundle) {
                    return Err(StoreError::AuthoritativeCorrupt(
                        "Redis receipt disagrees with its retained intent".to_owned(),
                    ));
                }
                Ok(receipt)
            })
            .transpose()?;
        let binding_key = authoritative_idempotency_key(bundle.idempotency())?;
        if receipt.is_some() {
            let expected_records = expected_outbox_records(&bundle)?;
            let expected_parent_doc = authoritative_outbox_parent_doc(&expected_records)?;
            let mut keys = Vec::with_capacity(2 + expected_records.len());
            keys.push(binding_key);
            keys.push(authoritative_outbox_parent_key(bundle.token()));
            keys.extend(
                expected_records
                    .iter()
                    .map(|expected| authoritative_outbox_key(expected.item_id())),
            );
            let docs: Vec<Option<String>> = self.client.mget(keys).await?;
            let mut docs_iter = docs.into_iter();
            let binding_doc = docs_iter.next().flatten().ok_or_else(|| {
                StoreError::AuthoritativeCorrupt(
                    "Redis intent is missing its idempotency binding".to_owned(),
                )
            })?;
            let binding: RedisIdempotencyBinding = serde_json::from_str(&binding_doc)
                .map_err(|error| StoreError::AuthoritativeCorrupt(error.to_string()))?;
            if binding != RedisIdempotencyBinding::for_bundle(&bundle) {
                return Err(StoreError::AuthoritativeCorrupt(
                    "Redis intent disagrees with its idempotency binding".to_owned(),
                ));
            }
            let parent_doc = docs_iter.next().flatten();
            if parent_doc.as_deref() != Some(expected_parent_doc.as_str()) {
                return Err(StoreError::AuthoritativeCorrupt(
                    "finalized action durable outbox parent manifest mismatch".to_owned(),
                ));
            }
            for (expected, doc) in expected_records.into_iter().zip(docs_iter) {
                let record = decode_outbox_record(&doc.ok_or_else(|| {
                    StoreError::AuthoritativeCorrupt(
                        "finalized action is missing a durable outbox record".to_owned(),
                    )
                })?)?;
                if record.parent_token() != expected.parent_token()
                    || record.parent_bundle_hash() != expected.parent_bundle_hash()
                    || record.intent() != expected.intent()
                {
                    return Err(StoreError::AuthoritativeCorrupt(
                        "durable outbox record disagrees with its parent action".to_owned(),
                    ));
                }
            }
        } else {
            let binding_doc: Option<String> = self.client.get(binding_key).await?;
            let binding_doc = binding_doc.ok_or_else(|| {
                StoreError::AuthoritativeCorrupt(
                    "Redis intent is missing its idempotency binding".to_owned(),
                )
            })?;
            let binding: RedisIdempotencyBinding = serde_json::from_str(&binding_doc)
                .map_err(|error| StoreError::AuthoritativeCorrupt(error.to_string()))?;
            if binding != RedisIdempotencyBinding::for_bundle(&bundle) {
                return Err(StoreError::AuthoritativeCorrupt(
                    "Redis intent disagrees with its idempotency binding".to_owned(),
                ));
            }
        }
        Ok(Some(LoadedAuthoritative::Retained {
            bundle: Box::new(bundle),
            receipt,
        }))
    }

    /// Idempotently create `idx:objs`:
    ///
    /// ```text
    /// FT.CREATE idx:objs ON JSON PREFIX 1 obj: SCHEMA
    ///   $.name  AS name  TEXT
    ///   $.kind  AS kind  TAG
    ///   $.owner AS owner NUMERIC
    ///   $.zone  AS zone  NUMERIC
    /// ```
    ///
    /// "Index already exists" is success; any other failure (e.g. no search
    /// module) is logged and swallowed — the index powers staff tooling,
    /// not gameplay.
    pub async fn ensure_index(&self) {
        let options = FtCreateOptions {
            on: Some(IndexKind::JSON),
            prefixes: vec![OBJ_PREFIX.into()],
            ..Default::default()
        };
        let schema = vec![
            SearchSchema {
                field_name: "$.name".into(),
                alias: Some("name".into()),
                kind: SearchSchemaKind::Text {
                    sortable: false,
                    unf: false,
                    nostem: false,
                    phonetic: None,
                    weight: None,
                    withsuffixtrie: false,
                    noindex: false,
                },
            },
            SearchSchema {
                field_name: "$.kind".into(),
                alias: Some("kind".into()),
                kind: SearchSchemaKind::Tag {
                    sortable: false,
                    unf: false,
                    separator: None,
                    casesensitive: false,
                    withsuffixtrie: false,
                    noindex: false,
                },
            },
            SearchSchema {
                field_name: "$.owner".into(),
                alias: Some("owner".into()),
                kind: SearchSchemaKind::Numeric {
                    sortable: false,
                    unf: false,
                    noindex: false,
                },
            },
            SearchSchema {
                field_name: "$.zone".into(),
                alias: Some("zone".into()),
                kind: SearchSchemaKind::Numeric {
                    sortable: false,
                    unf: false,
                    noindex: false,
                },
            },
        ];
        match self
            .client
            .ft_create::<(), _>(OBJ_INDEX, options, schema)
            .await
        {
            Ok(()) => tracing::info!(index = OBJ_INDEX, "search index created"),
            Err(e)
                if e.to_string()
                    .to_ascii_lowercase()
                    .contains("already exists") =>
            {
                tracing::debug!(index = OBJ_INDEX, "search index already exists");
            }
            Err(e) => {
                tracing::warn!(index = OBJ_INDEX, error = %e,
                    "search index unavailable (continuing without it)");
            }
        }
    }

    /// `FT.SEARCH idx:objs @name:(query)` → matching object ids. Proves the
    /// index works; staff tooling grows from here (in-game `@find` walks
    /// RAM and never calls this). The query is treated as a **literal
    /// term**: RediSearch syntax characters are escaped, so a name like
    /// `oddball)` or `a|b` searches for itself instead of erroring.
    pub async fn search_names(&self, name_query: &str) -> Result<Vec<ObjId>, StoreError> {
        let options = FtSearchOptions {
            nocontent: true,
            ..Default::default()
        };
        let escaped = escape_search_term(name_query);
        let raw: Value = self
            .client
            .ft_search(OBJ_INDEX, format!("@name:({escaped})"), options)
            .await?;
        // RESP2 replies [count, key, key, ...]; RESP3 replies a map with a
        // `results` array of per-doc maps. Rather than chase the shape, walk
        // the whole reply for `obj:{id}` strings.
        let json = raw.into_json()?;
        let mut ids = Vec::new();
        collect_obj_ids(&json, &mut ids);
        ids.sort_unstable();
        ids.dedup();
        Ok(ids)
    }

    /// Collect every key in the connected database matching `pattern`,
    /// deduplicated: SCAN may legally return a key more than once (keyspace
    /// rehash mid-scan), and a duplicated `obj:*` key would otherwise fail
    /// a boot-time load as a `DuplicateId`.
    async fn scan_keys(&self, pattern: &str) -> Result<Vec<String>, StoreError> {
        let keys: Vec<Key> = self
            .client
            .scan_buffered(pattern, Some(SCAN_PAGE), None)
            .try_collect()
            .await?;
        let unique: std::collections::BTreeSet<String> = keys
            .iter()
            .filter_map(|k| k.as_str().map(ToOwned::to_owned))
            .collect();
        Ok(unique.into_iter().collect())
    }

    /// Test/ops helper: delete every key in this crate's namespaces
    /// (`obj:*`, `account:*`, `ban:*`, `token:*`, `meta:*`, `mod:*`) in the
    /// connected database. Deliberately not `FLUSHDB` — it only touches
    /// what this crate owns.
    #[doc(hidden)]
    pub async fn wipe_namespaces(&self) -> Result<(), StoreError> {
        for pattern in [
            "obj:*",
            "account:*",
            "ban:*",
            "tempban-lift:*",
            "token:*",
            "discord:*",
            "meta:*",
            "mod:*",
            "auth:*",
        ] {
            let keys = self.scan_keys(pattern).await?;
            if !keys.is_empty() {
                let _: i64 = self.client.del(keys).await?;
            }
        }
        self.ban_index_seed.forget();
        self.tempban_index_seed.forget();
        Ok(())
    }

    /// Seed an indexed key prefix (`ban:*` or `tempban-lift:*`) when
    /// [`PrefixIndexSeed::due`] says so, so keys written out-of-band or by an
    /// older rolled-back build are always folded into `index_key`. Refreshes in
    /// between use `SMEMBERS` + `MGET`.
    ///
    /// If Redis refuses the best-effort `SADD` write (for example read-only
    /// mode after a failed background save), logs a warning and returns
    /// `Ok(Some(legacy))` so the caller still enforces every existing record
    /// without failing the read.
    async fn ensure_prefix_index(
        &self,
        seed: &PrefixIndexSeed,
        index_key: &str,
        pattern: &str,
    ) -> Result<Option<Vec<String>>, StoreError> {
        let began = std::time::Instant::now();
        if !seed.due(began) {
            return Ok(None);
        }
        let legacy = self.scan_keys(pattern).await?;
        for chunk in legacy.chunks(MGET_PAGE) {
            if let Err(error) = self
                .client
                .sadd::<i64, _, _>(index_key, chunk.to_vec())
                .await
            {
                tracing::warn!(
                    index_key,
                    pattern,
                    %error,
                    "failed to seed Redis prefix index; serving scanned keys without caching"
                );
                return Ok(Some(legacy));
            }
        }
        seed.seeded(began);
        Ok(None)
    }

    async fn prune_stale_index(&self, index_key: &str, stale: &[String]) -> Result<(), StoreError> {
        for chunk in stale.chunks(MGET_PAGE) {
            let _: i64 = prune_stale_index_script()
                .evalsha_with_reload(&self.client, vec![index_key.to_owned()], chunk.to_vec())
                .await?;
        }
        Ok(())
    }

    async fn finalize_authoritative_with_bundle(
        &self,
        bundle: &AuthoritativeBundle,
        allow_checkpointed_fallback: bool,
    ) -> Result<AuthoritativeReceipt, StoreError> {
        let token = bundle.token();
        let expected_bundle_hash = bundle.bundle_hash();
        let intent_doc = serde_json::to_string(bundle)?;
        let receipt = AuthoritativeReceipt::new(bundle);
        let receipt_doc = serde_json::to_string(&receipt)?;
        let binding_doc = serde_json::to_string(&RedisIdempotencyBinding::for_bundle(bundle))?;
        let planned = plan_authoritative_replay(bundle)?;
        let outbox = expected_outbox_records(bundle)?
            .into_iter()
            .map(|record| Ok((record.item_id(), serde_json::to_string(&record)?)))
            .collect::<Result<Vec<_>, StoreError>>()?;
        let outbox_parent_doc = serde_json::to_string(
            &outbox
                .iter()
                .map(|(item_id, _)| *item_id)
                .collect::<Vec<_>>(),
        )?;
        let mut keys = vec![
            authoritative_intent_key(token),
            authoritative_receipt_key(token),
            authoritative_idempotency_key(bundle.idempotency())?,
            AUTHORITATIVE_PENDING_INDEX.to_owned(),
            AUTHORITATIVE_OUTBOX_PENDING_INDEX.to_owned(),
            authoritative_outbox_parent_key(token),
        ];
        keys.extend(planned.iter().map(|write| write.key.clone()));
        keys.extend(
            outbox
                .iter()
                .map(|(item_id, _)| authoritative_outbox_key(*item_id)),
        );
        let mut args = vec![
            intent_doc,
            receipt_doc,
            binding_doc,
            token.to_string(),
            planned.len().to_string(),
            outbox.len().to_string(),
            MAX_PENDING_AUTHORITATIVE_OUTBOX.to_string(),
            outbox_parent_doc,
        ];
        for write in &planned {
            args.push(write.kind.to_owned());
            args.push(write.post_image.clone());
        }
        for (item_id, doc) in &outbox {
            args.push(item_id.to_string());
            args.push(doc.clone());
        }
        let code: String = finalize_authoritative_script()
            .evalsha_with_reload(&self.client, keys, args)
            .await?;
        if let Some(key) = finalize_renormalisation(&code, &planned) {
            // Not a fault: the script applied the write and then read its
            // own JSON.SET back as different bytes. Loud, counted, and
            // finalized — the alternative is stranding a post-image that
            // is durably on disk.
            let observed = self
                .renormalised_finalize_readbacks
                .fetch_add(1, std::sync::atomic::Ordering::Relaxed)
                .saturating_add(1);
            tracing::warn!(
                key = key.unwrap_or("<unresolved index>"),
                observed,
                "RedisJSON renormalized a finalize post-image; the write landed"
            );
            return Ok(receipt);
        }
        if code == "FINALIZED" {
            // Fresh atomic finalization: the Lua script just verified the
            // retained intent and binding, applied and read back every
            // replay write, wrote every outbox record and the receipt, and
            // cleared the pending index with no interleaving possible.
            return Ok(receipt);
        }
        if code == "MISSING_INTENT" && allow_checkpointed_fallback {
            // Already compacted to a checkpoint receipt (e.g. crash recovery).
            return self
                .reconcile_authoritative(token, expected_bundle_hash)
                .await;
        }
        if code != "FINALIZED_RESUMED" {
            return Err(authoritative_readback_error(
                &code,
                &planned,
                AuthoritativeReadbackPhase::Finalize,
            )
            .unwrap_or_else(|| authoritative_script_error(&code)));
        }
        let Some(stored) = self.load_validated_authoritative(token).await? else {
            return Err(StoreError::AuthoritativeCorrupt(
                "Redis finalization returned without a retained intent".to_owned(),
            ));
        };
        match stored {
            LoadedAuthoritative::Retained {
                bundle: stored,
                receipt,
            } => {
                if stored.bundle_hash() != expected_bundle_hash {
                    return Err(StoreError::AuthoritativeTokenConflict);
                }
                receipt.ok_or_else(|| {
                    StoreError::AuthoritativeCorrupt(
                        "Redis finalization returned without a finalized witness".to_owned(),
                    )
                })
            }
            LoadedAuthoritative::Checkpointed(receipt) => {
                if receipt.bundle_hash() != expected_bundle_hash {
                    return Err(StoreError::AuthoritativeTokenConflict);
                }
                Ok(receipt)
            }
        }
    }

    async fn checkpoint_authoritative_with_bundle(
        &self,
        bundle: &AuthoritativeBundle,
        receipt: &AuthoritativeReceipt,
        prior_receipt_doc: Option<String>,
    ) -> Result<AuthoritativeCheckpointReceipt, StoreError> {
        let token = bundle.token();
        let expected_bundle_hash = bundle.bundle_hash();
        if !receipt.matches_bundle(bundle) {
            return Err(StoreError::AuthoritativeCorrupt(
                "Redis finalized receipt disagrees with its retained intent".to_owned(),
            ));
        }
        let intent_doc = serde_json::to_string(bundle)?;
        let checkpoint_doc = serde_json::to_string(receipt)?;
        let prior_receipt_doc = match prior_receipt_doc {
            Some(doc) => doc,
            None => checkpoint_doc.clone(),
        };
        let binding_doc = serde_json::to_string(&RedisIdempotencyBinding::for_bundle(bundle))?;
        let planned = plan_authoritative_replay(bundle)?;
        let expected_outbox = expected_outbox_records(bundle)?;
        let mut outbox_docs = Vec::with_capacity(expected_outbox.len());
        if !expected_outbox.is_empty() {
            let outbox_keys: Vec<String> = expected_outbox
                .iter()
                .map(|expected| authoritative_outbox_key(expected.item_id()))
                .collect();
            let raw_docs: Vec<Option<String>> = self.client.mget(outbox_keys).await?;
            for doc in raw_docs {
                let doc = doc.ok_or_else(|| {
                    StoreError::AuthoritativeCorrupt(
                        "finalized action is missing a durable outbox record".to_owned(),
                    )
                })?;
                let record = decode_outbox_record(&doc)?;
                if !record.state().is_terminal() {
                    return Err(StoreError::AuthoritativeOutboxPending);
                }
                outbox_docs.push((record.item_id(), doc));
            }
        }
        let outbox_parent_doc = serde_json::to_string(
            &outbox_docs
                .iter()
                .map(|(item_id, _)| *item_id)
                .collect::<Vec<_>>(),
        )?;
        let idempotency_key = authoritative_idempotency_key(bundle.idempotency())?;
        // One EVALSHA's KEYS and ARGV, plus the `verified` tail: the replay
        // indices whose json post-image this store has already re-verified
        // as a document after the script refused it on bytes. Empty on the
        // first attempt, and there is only ever a second.
        let call = |verified: &[usize]| {
            let mut keys = vec![
                authoritative_intent_key(token),
                authoritative_receipt_key(token),
                idempotency_key.clone(),
                AUTHORITATIVE_PENDING_INDEX.to_owned(),
                AUTHORITATIVE_RETAINED_COUNT.to_owned(),
                AUTHORITATIVE_RETAINED_BYTES.to_owned(),
                AUTHORITATIVE_RETAINED_GENERATION.to_owned(),
                authoritative_outbox_parent_key(token),
            ];
            keys.extend(planned.iter().map(|write| write.key.clone()));
            keys.extend(
                outbox_docs
                    .iter()
                    .map(|(item_id, _)| authoritative_outbox_key(*item_id)),
            );
            let mut args = vec![
                intent_doc.clone(),
                prior_receipt_doc.clone(),
                checkpoint_doc.clone(),
                binding_doc.clone(),
                token.to_string(),
                intent_doc.len().to_string(),
                planned.len().to_string(),
                outbox_docs.len().to_string(),
                outbox_parent_doc.clone(),
            ];
            for write in &planned {
                args.push(write.kind.to_owned());
                args.push(write.post_image.clone());
            }
            args.extend(outbox_docs.iter().map(|(_, doc)| doc.clone()));
            args.push(verified.len().to_string());
            args.extend(verified.iter().map(usize::to_string));
            (keys, args)
        };
        // At most two evaluations, ever. The first compares bytes; if it
        // refuses a json target this store can prove is the right document,
        // the second runs with that proof and nothing else changed. A
        // disagreement the second one still reports is the deterministic
        // refusal it always was — never another round.
        let mut verified: Vec<usize> = Vec::new();
        let code = loop {
            let (keys, args) = call(&verified);
            let code: String = checkpoint_authoritative_script()
                .evalsha_with_reload(&self.client, keys, args)
                .await?;
            let Some(index) = readback_mismatch_index(&code) else {
                break code;
            };
            if !verified.is_empty() {
                break code;
            }
            let mismatched = index
                .checked_sub(1)
                .and_then(|slot| planned.get(slot))
                .map(|write| write.kind);
            if mismatched != Some("json_set") {
                // An exact arm, or an index this plan cannot explain:
                // nothing here is re-verifiable.
                break code;
            }
            let reverified = self.reverified_json_post_images(&planned).await?;
            if !reverified.contains(&index) {
                // The target the script named really is a different
                // document. Refuse by key, with no second round trip.
                break code;
            }
            let observed = self
                .reverified_checkpoint_readbacks
                .fetch_add(1, std::sync::atomic::Ordering::Relaxed)
                .saturating_add(1);
            tracing::warn!(
                key = planned
                    .get(index.saturating_sub(1))
                    .map(|write| write.key.as_str()),
                verified = reverified.len(),
                observed,
                "checkpoint readback disagreed on bytes but not on documents"
            );
            verified = reverified;
        };
        match code.as_str() {
            "CHECKPOINTED" => Ok(AuthoritativeCheckpointReceipt {
                receipt: receipt.clone(),
                released_intent_bytes: intent_doc.len(),
                resumed: false,
            }),
            "RESUMED" => {
                let Some(LoadedAuthoritative::Checkpointed(stored)) =
                    self.load_validated_authoritative(token).await?
                else {
                    return Err(StoreError::AuthoritativeCorrupt(
                        "Redis checkpoint returned without a compact witness".to_owned(),
                    ));
                };
                if stored != *receipt || stored.bundle_hash() != expected_bundle_hash {
                    return Err(StoreError::AuthoritativeTokenConflict);
                }
                Ok(AuthoritativeCheckpointReceipt {
                    receipt: stored,
                    released_intent_bytes: 0,
                    resumed: true,
                })
            }
            _ => Err(authoritative_readback_error(
                &code,
                &planned,
                AuthoritativeReadbackPhase::Checkpoint,
            )
            .unwrap_or_else(|| authoritative_script_error(&code))),
        }
    }

    /// Test/ops seam: write `text` as the whole document under
    /// `canonical_key` — the exact key this crate would have used (`obj:{id}`,
    /// `account:{lowername}`, `mod:{ns}:{key}`, …), no encoding, no
    /// validation, no id bookkeeping.
    ///
    /// This exists so a test can plant the documents a *store* can hold but
    /// this crate would never write: a body whose id disagrees with its key, a
    /// key whose suffix is not the lowercase form every read normalizes to, a
    /// document nested past [`mush_core::MAX_DOC_DEPTH`]. Refusals can only be
    /// proven against damage that can actually be planted, so the seam is a
    /// prerequisite for the tests, not a convenience.
    ///
    /// It is not quite the twin of [`InMemoryStore::debug_plant_raw_doc`]:
    /// this one goes through `JSON.SET`, which parses `text` and re-serializes
    /// it. So `text` must be JSON RedisJSON accepts — a document nested past
    /// its own `serde_json` recursion limit of 128 levels is refused here
    /// while the in-memory seam takes it verbatim — and a readback is a
    /// normalized re-serialization rather than the bytes handed in. Plants a
    /// shared suite runs on both backends must therefore stay inside
    /// (`mush_core::MAX_DOC_DEPTH`, 128) and compare decoded documents, not
    /// bytes.
    ///
    /// Never call this from production code: it is the one write path that
    /// bypasses every invariant this crate maintains.
    ///
    /// [`InMemoryStore::debug_plant_raw_doc`]: crate::InMemoryStore::debug_plant_raw_doc
    #[doc(hidden)]
    pub async fn debug_plant_raw_doc(
        &self,
        canonical_key: &str,
        text: &str,
    ) -> Result<(), StoreError> {
        let _: () = self.client.json_set(canonical_key, "$", text, None).await?;
        Ok(())
    }

    /// Test/ops seam: the document text stored under `canonical_key`, exactly
    /// as the store holds it, or `None` when the key is gone.
    ///
    /// The read half of [`debug_plant_raw_doc`](Self::debug_plant_raw_doc):
    /// a decode-free readback is what proves a read-only diagnostic left the
    /// bytes alone. "As the store holds it" is literal here — RedisJSON holds
    /// a parsed document and prints it back in its own normalization, so this
    /// answers the same *document* as was planted, not necessarily the same
    /// bytes (the in-memory seam does answer the same bytes).
    #[doc(hidden)]
    pub async fn debug_read_raw_doc(
        &self,
        canonical_key: &str,
    ) -> Result<Option<String>, StoreError> {
        json_doc_text(&self.client, canonical_key).await
    }
}

/// Escape a string so RediSearch treats it as a literal term: every
/// character outside `[A-Za-z0-9_]` is prefixed with `\` (the documented
/// RediSearch escape), neutralizing query syntax like `|`, `*`, `-`, `(`,
/// `)`, `@`, and separating punctuation.
fn escape_search_term(term: &str) -> String {
    let mut out = String::with_capacity(term.len() * 2);
    for c in term.chars() {
        if !(c.is_ascii_alphanumeric() || c == '_') {
            out.push('\\');
        }
        out.push(c);
    }
    out
}

/// Recursively collect `ObjId`s from any `"obj:{id}"` string in a search
/// reply.
fn collect_obj_ids(value: &serde_json::Value, out: &mut Vec<ObjId>) {
    match value {
        serde_json::Value::String(s) => {
            if let Some(rest) = s.strip_prefix(OBJ_PREFIX)
                && let Ok(n) = rest.parse::<u32>()
            {
                out.push(ObjId(n));
            }
        }
        serde_json::Value::Array(items) => {
            for item in items {
                collect_obj_ids(item, out);
            }
        }
        serde_json::Value::Object(map) => {
            for item in map.values() {
                collect_obj_ids(item, out);
            }
        }
        _ => {}
    }
}

impl AuthoritativeStore for RedisStore {
    fn reserve_authoritative_intent(
        &self,
        bundle: AuthoritativeBundle,
    ) -> BoxFuture<'_, Result<IntentReceipt, StoreError>> {
        Box::pin(async move {
            let token = bundle.token();
            let bundle_hash = bundle.bundle_hash();
            let intent_doc = serde_json::to_string(&bundle)?;
            let intent_bytes = intent_doc.len();
            let binding = RedisIdempotencyBinding::for_bundle(&bundle);
            let binding_doc = serde_json::to_string(&binding)?;
            let proposed_next_id = bundle.writes().iter().find_map(|write| match write {
                ReplayWrite::ObjectAllocatorSet { next_id } => Some(*next_id),
                _ => None,
            });
            let object_sets: Vec<_> = bundle
                .writes()
                .iter()
                .filter_map(|write| match write {
                    ReplayWrite::ObjectSet { object } => Some(object.id),
                    _ => None,
                })
                .collect();
            let mut keys = vec![
                authoritative_intent_key(token),
                authoritative_receipt_key(token),
                authoritative_idempotency_key(bundle.idempotency())?,
                AUTHORITATIVE_PENDING_INDEX.to_owned(),
                AUTHORITATIVE_RETAINED_COUNT.to_owned(),
                AUTHORITATIVE_RETAINED_BYTES.to_owned(),
                META_NEXT_ID.to_owned(),
                authoritative_minimum_epoch_key(bundle.idempotency().scope())?,
                AUTHORITATIVE_RETAINED_GENERATION.to_owned(),
            ];
            keys.extend(object_sets.iter().map(|id| obj_key(*id)));
            keys.push(authoritative_quarantine_key(token));
            let mut args = vec![
                intent_doc,
                binding_doc,
                token.to_string(),
                intent_bytes.to_string(),
                MAX_RETAINED_AUTHORITATIVE_INTENTS.to_string(),
                MAX_RETAINED_AUTHORITATIVE_BYTES.to_string(),
                proposed_next_id.map_or_else(String::new, |next_id| next_id.to_string()),
                object_sets.len().to_string(),
                bundle.idempotency().epoch().to_string(),
            ];
            args.extend(object_sets.iter().map(|id| id.0.to_string()));
            let code: String = reserve_authoritative_script()
                .evalsha_with_reload(&self.client, keys, args)
                .await?;
            let resumed = match code.as_str() {
                "NEW" => {
                    return Ok(IntentReceipt {
                        token,
                        bundle_hash,
                        resumed: false,
                    });
                }
                "RESUMED" => true,
                _ => {
                    if code == "QUARANTINED" {
                        let quarantine =
                            self.load_quarantine_receipt(token).await?.ok_or_else(|| {
                                StoreError::AuthoritativeCorrupt(
                                    "Redis reservation reported quarantine without its receipt"
                                        .to_owned(),
                                )
                            })?;
                        if !quarantine.matches_bundle(&bundle) {
                            return Err(StoreError::AuthoritativeTokenConflict);
                        }
                        return Err(StoreError::AuthoritativeIntentQuarantined {
                            evidence_hash: quarantine.evidence_hash(),
                        });
                    }
                    if let Some(minimum) = code.strip_prefix("EPOCH_RETIRED:")
                        && let Ok(minimum_accepted_epoch) = minimum.parse::<u64>()
                    {
                        return Err(StoreError::AuthoritativeEpochRetired {
                            requested_epoch: bundle.idempotency().epoch(),
                            minimum_accepted_epoch,
                        });
                    }
                    return Err(authoritative_script_error(&code));
                }
            };
            let Some(stored) = self.load_validated_authoritative(token).await? else {
                return Err(StoreError::AuthoritativeCorrupt(
                    "Redis reservation returned without a retained intent".to_owned(),
                ));
            };
            let exact = match stored {
                LoadedAuthoritative::Retained { bundle: stored, .. } => *stored == bundle,
                LoadedAuthoritative::Checkpointed(receipt) => receipt.matches_bundle(&bundle),
            };
            if !exact {
                return Err(StoreError::AuthoritativeTokenConflict);
            }
            Ok(IntentReceipt {
                token,
                bundle_hash,
                resumed,
            })
        })
    }

    fn authoritative_idempotency_status<'a>(
        &'a self,
        key: &'a ScopedIdempotencyKey,
        ingress_hash: CanonicalHash,
    ) -> BoxFuture<'a, Result<IdempotencyStatus, StoreError>> {
        Box::pin(async move {
            let min_epoch_key = authoritative_minimum_epoch_key(key.scope())?;
            let idempotency_key = authoritative_idempotency_key(key)?;
            let mut pair: Vec<Option<String>> = self
                .client
                .mget(vec![min_epoch_key, idempotency_key])
                .await?;
            let binding_doc = pair.pop().flatten();
            let minimum_accepted_epoch = parse_redis_u64("minimum epoch", pair.pop().flatten())?;
            if key.epoch() < minimum_accepted_epoch {
                return Ok(IdempotencyStatus::Retired {
                    minimum_accepted_epoch,
                });
            }
            let Some(binding_doc) = binding_doc else {
                return Ok(IdempotencyStatus::Vacant);
            };
            let binding: RedisIdempotencyBinding = serde_json::from_str(&binding_doc)
                .map_err(|error| StoreError::AuthoritativeCorrupt(error.to_string()))?;
            if &binding.key != key {
                return Err(StoreError::AuthoritativeCorrupt(
                    "Redis idempotency address contains a different scoped key".to_owned(),
                ));
            }
            if ingress_hash != binding.ingress_hash {
                return Ok(IdempotencyStatus::Conflict);
            }
            let Some(loaded) = self.load_validated_authoritative(binding.token).await? else {
                let quarantine = self
                    .load_quarantine_receipt(binding.token)
                    .await?
                    .ok_or_else(|| {
                        StoreError::AuthoritativeCorrupt(
                            "Redis idempotency binding names no intent, receipt, or quarantine"
                                .to_owned(),
                        )
                    })?;
                if binding != RedisIdempotencyBinding::for_quarantine(&quarantine) {
                    return Err(StoreError::AuthoritativeCorrupt(
                        "Redis idempotency binding disagrees with quarantine receipt".to_owned(),
                    ));
                }
                return Ok(IdempotencyStatus::QuarantinedExact(Box::new(quarantine)));
            };
            match loaded {
                LoadedAuthoritative::Retained { bundle, receipt } => {
                    if binding != RedisIdempotencyBinding::for_bundle(&bundle) {
                        return Err(StoreError::AuthoritativeCorrupt(
                            "Redis idempotency binding disagrees with its retained intent"
                                .to_owned(),
                        ));
                    }
                    Ok(receipt.map_or(
                        IdempotencyStatus::PendingExact {
                            token: binding.token,
                            bundle_hash: binding.bundle_hash,
                        },
                        |receipt| IdempotencyStatus::FinalizedExact(Box::new(receipt)),
                    ))
                }
                LoadedAuthoritative::Checkpointed(receipt) => {
                    if binding != RedisIdempotencyBinding::for_receipt(&receipt) {
                        return Err(StoreError::AuthoritativeCorrupt(
                            "Redis idempotency binding disagrees with its checkpoint receipt"
                                .to_owned(),
                        ));
                    }
                    Ok(IdempotencyStatus::FinalizedExact(Box::new(receipt)))
                }
            }
        })
    }

    fn bound_authoritative_idempotency_status<'a>(
        &'a self,
        key: &'a ScopedIdempotencyKey,
    ) -> BoxFuture<'a, Result<BoundIdempotencyStatus, StoreError>> {
        Box::pin(async move {
            let min_epoch_key = authoritative_minimum_epoch_key(key.scope())?;
            let idempotency_key = authoritative_idempotency_key(key)?;
            let mut pair: Vec<Option<String>> = self
                .client
                .mget(vec![min_epoch_key, idempotency_key])
                .await?;
            let binding_doc = pair.pop().flatten();
            let minimum_accepted_epoch = parse_redis_u64("minimum epoch", pair.pop().flatten())?;
            if key.epoch() < minimum_accepted_epoch {
                return Ok(BoundIdempotencyStatus::Retired {
                    minimum_accepted_epoch,
                });
            }
            let Some(binding_doc) = binding_doc else {
                return Ok(BoundIdempotencyStatus::Vacant);
            };
            let binding: RedisIdempotencyBinding = serde_json::from_str(&binding_doc)
                .map_err(|error| StoreError::AuthoritativeCorrupt(error.to_string()))?;
            if &binding.key != key {
                return Err(StoreError::AuthoritativeCorrupt(
                    "Redis idempotency address contains a different scoped key".to_owned(),
                ));
            }
            let Some(loaded) = self.load_validated_authoritative(binding.token).await? else {
                let quarantine = self
                    .load_quarantine_receipt(binding.token)
                    .await?
                    .ok_or_else(|| {
                        StoreError::AuthoritativeCorrupt(
                            "Redis idempotency binding names no intent, receipt, or quarantine"
                                .to_owned(),
                        )
                    })?;
                if binding != RedisIdempotencyBinding::for_quarantine(&quarantine) {
                    return Err(StoreError::AuthoritativeCorrupt(
                        "Redis idempotency binding disagrees with quarantine receipt".to_owned(),
                    ));
                }
                return Ok(BoundIdempotencyStatus::QuarantinedExact(Box::new(
                    quarantine,
                )));
            };
            match loaded {
                LoadedAuthoritative::Retained { bundle, receipt } => {
                    if binding != RedisIdempotencyBinding::for_bundle(&bundle) {
                        return Err(StoreError::AuthoritativeCorrupt(
                            "Redis idempotency binding disagrees with its retained intent"
                                .to_owned(),
                        ));
                    }
                    Ok(receipt.map_or(
                        BoundIdempotencyStatus::PendingExact {
                            token: binding.token,
                            bundle_hash: binding.bundle_hash,
                        },
                        |receipt| BoundIdempotencyStatus::FinalizedExact(Box::new(receipt)),
                    ))
                }
                LoadedAuthoritative::Checkpointed(receipt) => {
                    if binding != RedisIdempotencyBinding::for_receipt(&receipt) {
                        return Err(StoreError::AuthoritativeCorrupt(
                            "Redis idempotency binding disagrees with its checkpoint receipt"
                                .to_owned(),
                        ));
                    }
                    Ok(BoundIdempotencyStatus::FinalizedExact(Box::new(receipt)))
                }
            }
        })
    }

    fn reconcile_authoritative(
        &self,
        token: CommitToken,
        expected_bundle_hash: CanonicalHash,
    ) -> BoxFuture<'_, Result<AuthoritativeReceipt, StoreError>> {
        Box::pin(async move {
            let Some(loaded) = self.load_validated_authoritative(token).await? else {
                return Err(StoreError::AuthoritativeIntentMissing);
            };
            let (bundle, prior_receipt) = match loaded {
                LoadedAuthoritative::Checkpointed(receipt) => {
                    if receipt.bundle_hash() != expected_bundle_hash {
                        return Err(StoreError::AuthoritativeTokenConflict);
                    }
                    return Ok(receipt);
                }
                LoadedAuthoritative::Retained { bundle, receipt } => (bundle, receipt),
            };
            if bundle.bundle_hash() != expected_bundle_hash {
                return Err(StoreError::AuthoritativeTokenConflict);
            }
            if let Some(receipt) = prior_receipt {
                let _: i64 = self
                    .client
                    .srem(AUTHORITATIVE_PENDING_INDEX, token.to_string())
                    .await?;
                return Ok(receipt);
            }
            self.finalize_authoritative_with_bundle(&bundle, false)
                .await
        })
    }

    fn reconcile_authoritative_bundle<'a>(
        &'a self,
        bundle: &'a AuthoritativeBundle,
    ) -> BoxFuture<'a, Result<AuthoritativeReceipt, StoreError>> {
        Box::pin(async move { self.finalize_authoritative_with_bundle(bundle, true).await })
    }

    fn checkpoint_authoritative(
        &self,
        token: CommitToken,
        expected_bundle_hash: CanonicalHash,
    ) -> BoxFuture<'_, Result<AuthoritativeCheckpointReceipt, StoreError>> {
        Box::pin(async move {
            let Some(loaded) = self.load_validated_authoritative(token).await? else {
                return Err(StoreError::AuthoritativeIntentMissing);
            };
            let (bundle, receipt) = match loaded {
                LoadedAuthoritative::Checkpointed(receipt) => {
                    if receipt.bundle_hash() != expected_bundle_hash {
                        return Err(StoreError::AuthoritativeTokenConflict);
                    }
                    return Ok(AuthoritativeCheckpointReceipt {
                        receipt,
                        released_intent_bytes: 0,
                        resumed: true,
                    });
                }
                LoadedAuthoritative::Retained { bundle, receipt } => (
                    bundle,
                    receipt.ok_or(StoreError::AuthoritativeNotFinalized)?,
                ),
            };
            if bundle.bundle_hash() != expected_bundle_hash {
                return Err(StoreError::AuthoritativeTokenConflict);
            }
            let prior_receipt_doc: Option<String> =
                self.client.get(authoritative_receipt_key(token)).await?;
            let prior_receipt_doc =
                prior_receipt_doc.ok_or(StoreError::AuthoritativeNotFinalized)?;
            self.checkpoint_authoritative_with_bundle(&bundle, &receipt, Some(prior_receipt_doc))
                .await
        })
    }

    fn checkpoint_authoritative_bundle<'a>(
        &'a self,
        bundle: &'a AuthoritativeBundle,
        receipt: &'a AuthoritativeReceipt,
    ) -> BoxFuture<'a, Result<AuthoritativeCheckpointReceipt, StoreError>> {
        Box::pin(async move {
            self.checkpoint_authoritative_with_bundle(bundle, receipt, None)
                .await
        })
    }

    fn discard_quarantined_authoritative_intent(
        &self,
        token: CommitToken,
        expected_bundle_hash: CanonicalHash,
        evidence_hash: CanonicalHash,
    ) -> BoxFuture<'_, Result<AuthoritativeDiscardReceipt, StoreError>> {
        Box::pin(async move {
            if let Some(quarantine) = self.load_quarantine_receipt(token).await? {
                if quarantine.bundle_hash() != expected_bundle_hash
                    || quarantine.evidence_hash() != evidence_hash
                {
                    return Err(StoreError::AuthoritativeTokenConflict);
                }
                return Ok(AuthoritativeDiscardReceipt {
                    quarantine,
                    released_intent_bytes: 0,
                    resumed: true,
                });
            }
            let Some(loaded) = self.load_validated_authoritative(token).await? else {
                return Err(StoreError::AuthoritativeIntentMissing);
            };
            let LoadedAuthoritative::Retained { bundle, receipt } = loaded else {
                return Err(StoreError::AuthoritativeIntentAlreadyFinalized);
            };
            if bundle.bundle_hash() != expected_bundle_hash {
                return Err(StoreError::AuthoritativeTokenConflict);
            }
            if receipt.is_some() {
                return Err(StoreError::AuthoritativeIntentAlreadyFinalized);
            }
            let intent_doc = serde_json::to_string(&bundle)?;
            let binding_doc = serde_json::to_string(&RedisIdempotencyBinding::for_bundle(&bundle))?;
            let quarantine = AuthoritativeQuarantineReceipt::new(&bundle, evidence_hash);
            let quarantine_doc = serde_json::to_string(&quarantine)?;
            let code: String = discard_authoritative_script()
                .evalsha_with_reload(
                    &self.client,
                    vec![
                        authoritative_intent_key(token),
                        authoritative_receipt_key(token),
                        authoritative_idempotency_key(bundle.idempotency())?,
                        AUTHORITATIVE_PENDING_INDEX.to_owned(),
                        AUTHORITATIVE_RETAINED_COUNT.to_owned(),
                        AUTHORITATIVE_RETAINED_BYTES.to_owned(),
                        AUTHORITATIVE_RETAINED_GENERATION.to_owned(),
                        authoritative_quarantine_key(token),
                    ],
                    vec![
                        intent_doc.clone(),
                        binding_doc,
                        quarantine_doc,
                        token.to_string(),
                        intent_doc.len().to_string(),
                    ],
                )
                .await?;
            let resumed = match code.as_str() {
                "DISCARDED" => false,
                "RESUMED" => true,
                _ => return Err(authoritative_script_error(&code)),
            };
            let stored = self.load_quarantine_receipt(token).await?.ok_or_else(|| {
                StoreError::AuthoritativeCorrupt(
                    "Redis discard returned without a quarantine receipt".to_owned(),
                )
            })?;
            if stored != quarantine {
                return Err(StoreError::AuthoritativeTokenConflict);
            }
            Ok(AuthoritativeDiscardReceipt {
                quarantine: stored,
                released_intent_bytes: if resumed { 0 } else { intent_doc.len() },
                resumed,
            })
        })
    }

    fn restore_quarantined_authoritative_intent(
        &self,
        bundle: AuthoritativeBundle,
        evidence_hash: CanonicalHash,
    ) -> BoxFuture<'_, Result<IntentReceipt, StoreError>> {
        Box::pin(async move {
            let token = bundle.token();
            let bundle_hash = bundle.bundle_hash();
            let intent_doc = serde_json::to_string(&bundle)?;
            let binding_doc = serde_json::to_string(&RedisIdempotencyBinding::for_bundle(&bundle))?;
            let quarantine = AuthoritativeQuarantineReceipt::new(&bundle, evidence_hash);
            let quarantine_doc = serde_json::to_string(&quarantine)?;
            let code: String = restore_authoritative_script()
                .evalsha_with_reload(
                    &self.client,
                    vec![
                        authoritative_intent_key(token),
                        authoritative_receipt_key(token),
                        authoritative_idempotency_key(bundle.idempotency())?,
                        AUTHORITATIVE_PENDING_INDEX.to_owned(),
                        AUTHORITATIVE_RETAINED_COUNT.to_owned(),
                        AUTHORITATIVE_RETAINED_BYTES.to_owned(),
                        AUTHORITATIVE_RETAINED_GENERATION.to_owned(),
                        authoritative_quarantine_key(token),
                        authoritative_minimum_epoch_key(bundle.idempotency().scope())?,
                    ],
                    vec![
                        intent_doc.clone(),
                        binding_doc,
                        quarantine_doc,
                        token.to_string(),
                        intent_doc.len().to_string(),
                        MAX_RETAINED_AUTHORITATIVE_INTENTS.to_string(),
                        MAX_RETAINED_AUTHORITATIVE_BYTES.to_string(),
                        bundle.idempotency().epoch().to_string(),
                    ],
                )
                .await?;
            let resumed = match code.as_str() {
                "RESTORED" => false,
                "RESUMED" => true,
                _ => {
                    if let Some(minimum) = code.strip_prefix("EPOCH_RETIRED:")
                        && let Ok(minimum_accepted_epoch) = minimum.parse::<u64>()
                    {
                        return Err(StoreError::AuthoritativeEpochRetired {
                            requested_epoch: bundle.idempotency().epoch(),
                            minimum_accepted_epoch,
                        });
                    }
                    return Err(authoritative_script_error(&code));
                }
            };
            let Some(LoadedAuthoritative::Retained { bundle: stored, .. }) =
                self.load_validated_authoritative(token).await?
            else {
                return Err(StoreError::AuthoritativeCorrupt(
                    "Redis restore returned without the retained intent".to_owned(),
                ));
            };
            if *stored != bundle {
                return Err(StoreError::AuthoritativeTokenConflict);
            }
            Ok(IntentReceipt {
                token,
                bundle_hash,
                resumed,
            })
        })
    }

    fn pending_authoritative_outbox(
        &self,
    ) -> BoxFuture<'_, Result<Vec<AuthoritativeOutboxRecord>, StoreError>> {
        Box::pin(async move {
            let mut ids: Vec<String> = self
                .client
                .smembers(AUTHORITATIVE_OUTBOX_PENDING_INDEX)
                .await?;
            ids.sort();
            ids.dedup();
            if ids.len() > MAX_PENDING_AUTHORITATIVE_OUTBOX {
                return Err(StoreError::AuthoritativeCorrupt(format!(
                    "Redis durable outbox pending index contains {} items; maximum is {MAX_PENDING_AUTHORITATIVE_OUTBOX}",
                    ids.len()
                )));
            }
            let mut records = Vec::with_capacity(ids.len());
            for encoded in ids {
                let item_id = CanonicalHash::from_hex(&encoded).map_err(|error| {
                    StoreError::AuthoritativeCorrupt(format!(
                        "Redis durable outbox pending index contains invalid item id: {error}"
                    ))
                })?;
                let (record, _) = self.load_outbox_record(item_id).await?.ok_or_else(|| {
                    StoreError::AuthoritativeCorrupt(
                        "Redis durable outbox pending index names a missing item".to_owned(),
                    )
                })?;
                if record.state().is_terminal() {
                    return Err(StoreError::AuthoritativeCorrupt(
                        "Redis durable outbox pending index names a terminal item".to_owned(),
                    ));
                }
                self.validate_outbox_parent(&record).await?;
                records.push(record);
            }
            Ok(records)
        })
    }

    fn begin_authoritative_outbox_attempt(
        &self,
        item_id: CanonicalHash,
        expected_payload_hash: CanonicalHash,
        expected_attempts: u32,
    ) -> BoxFuture<'_, Result<AuthoritativeOutboxRecord, StoreError>> {
        Box::pin(async move {
            let (record, prior_doc) = self
                .load_outbox_record(item_id)
                .await?
                .ok_or(StoreError::AuthoritativeOutboxMissing)?;
            if record.intent().payload_hash() != expected_payload_hash
                || record.state().is_terminal()
            {
                return Err(StoreError::AuthoritativeOutboxConflict);
            }
            self.validate_outbox_parent(&record).await?;
            if expected_attempts < u32::MAX && record.attempts() == expected_attempts + 1 {
                return Ok(record);
            }
            let next = record.start_attempt(expected_attempts)?;
            self.transition_outbox_record(prior_doc, next).await
        })
    }

    fn complete_authoritative_outbox_attempt(
        &self,
        item_id: CanonicalHash,
        expected_payload_hash: CanonicalHash,
        expected_attempt: u32,
        result: AuthoritativeOutboxAttemptResult,
    ) -> BoxFuture<'_, Result<AuthoritativeOutboxRecord, StoreError>> {
        Box::pin(async move {
            let (record, prior_doc) = self
                .load_outbox_record(item_id)
                .await?
                .ok_or(StoreError::AuthoritativeOutboxMissing)?;
            if record.intent().payload_hash() != expected_payload_hash {
                return Err(StoreError::AuthoritativeOutboxConflict);
            }
            self.validate_outbox_parent(&record).await?;
            let terminal_retry = matches!(
                (record.state(), &result),
                (
                    crate::types::AuthoritativeOutboxState::Delivered,
                    AuthoritativeOutboxAttemptResult::Delivered
                )
            ) || matches!(
                (record.state(), &result),
                (
                    crate::types::AuthoritativeOutboxState::DeadLetter { error: stored },
                    AuthoritativeOutboxAttemptResult::DeadLetter { error }
                ) if stored == error
            );
            if terminal_retry && record.attempts() == expected_attempt {
                return Ok(record);
            }
            let next = record.complete_attempt(expected_attempt, result)?;
            self.transition_outbox_record(prior_doc, next).await
        })
    }

    fn note_authoritative_outbox_unroutable(
        &self,
        item_id: CanonicalHash,
        expected_payload_hash: CanonicalHash,
        expected_passes: u32,
        error: String,
    ) -> BoxFuture<'_, Result<AuthoritativeOutboxRecord, StoreError>> {
        Box::pin(async move {
            let (record, prior_doc) = self
                .load_outbox_record(item_id)
                .await?
                .ok_or(StoreError::AuthoritativeOutboxMissing)?;
            if record.intent().payload_hash() != expected_payload_hash {
                return Err(StoreError::AuthoritativeOutboxConflict);
            }
            self.validate_outbox_parent(&record).await?;
            if expected_passes < u32::MAX
                && record.unroutable_passes() == expected_passes + 1
                && matches!(
                    record.state(),
                    crate::types::AuthoritativeOutboxState::Pending {
                        last_error: Some(stored)
                    } if stored == &error
                )
            {
                return Ok(record);
            }
            let next = record.note_unroutable(expected_passes, error)?;
            self.transition_outbox_record(prior_doc, next).await
        })
    }

    fn retire_authoritative_epochs<'a>(
        &'a self,
        scope: &'a IdempotencyScope,
        minimum_accepted_epoch: u64,
    ) -> BoxFuture<'a, Result<AuthoritativeEpochRetirement, StoreError>> {
        Box::pin(async move {
            let minimum_key = authoritative_minimum_epoch_key(scope)?;
            let requested = minimum_accepted_epoch.to_string();
            let mut advance = None;

            // SCAN is deliberately independent of the pending accelerator.
            // The generation CAS makes the absence proof stable across a
            // concurrent reservation or checkpoint.
            for _ in 0..16 {
                let generation = parse_redis_u64(
                    "retained generation",
                    self.client
                        .get::<Option<String>, _>(AUTHORITATIVE_RETAINED_GENERATION)
                        .await?,
                )?;
                let mut cursor = None;
                let mut retained_intents = 0_usize;
                let mut seen_tokens = std::collections::BTreeSet::new();
                loop {
                    let page = self
                        .scan_authoritative_intents(cursor, MAX_AUTHORITATIVE_DISCOVERY_PAGE)
                        .await?;
                    for bundle in page.intents {
                        if seen_tokens.insert(bundle.token())
                            && bundle.idempotency().scope() == scope
                            && bundle.idempotency().epoch() < minimum_accepted_epoch
                        {
                            retained_intents =
                                retained_intents.checked_add(1).ok_or_else(|| {
                                    StoreError::AuthoritativeCorrupt(
                                        "retained epoch intent count overflowed".to_owned(),
                                    )
                                })?;
                        }
                    }
                    let Some(next) = page.next_cursor else { break };
                    cursor = Some(next);
                }
                let mut quarantine_cursor = "0".to_owned();
                loop {
                    let (next, keys): (String, Vec<Key>) = self
                        .client
                        .scan_page(
                            quarantine_cursor,
                            format!("{AUTHORITATIVE_QUARANTINE_PREFIX}*"),
                            u32::try_from(MAX_AUTHORITATIVE_DISCOVERY_PAGE).ok(),
                            None,
                        )
                        .await?;
                    let unique: std::collections::BTreeSet<String> = keys
                        .iter()
                        .filter_map(|key| key.as_str().map(ToOwned::to_owned))
                        .collect();
                    for quarantine_key in unique {
                        let token = quarantine_key
                            .strip_prefix(AUTHORITATIVE_QUARANTINE_PREFIX)
                            .ok_or_else(|| {
                                StoreError::AuthoritativeCorrupt(
                                    "Redis quarantine scan returned a key outside its prefix"
                                        .to_owned(),
                                )
                            })
                            .and_then(|token| {
                                CommitToken::from_hex(token).map_err(|error| {
                                    StoreError::AuthoritativeCorrupt(format!(
                                        "Redis authoritative quarantine key has invalid token: {error}"
                                    ))
                                })
                            })?;
                        if !seen_tokens.insert(token) {
                            continue;
                        }
                        let Some(quarantine) = self.load_quarantine_receipt(token).await? else {
                            continue;
                        };
                        if quarantine.idempotency().scope() == scope
                            && quarantine.idempotency().epoch() < minimum_accepted_epoch
                        {
                            retained_intents =
                                retained_intents.checked_add(1).ok_or_else(|| {
                                    StoreError::AuthoritativeCorrupt(
                                        "retained epoch intent count overflowed".to_owned(),
                                    )
                                })?;
                        }
                    }
                    if next == "0" {
                        break;
                    }
                    quarantine_cursor = next;
                }
                if retained_intents != 0 {
                    return Err(StoreError::AuthoritativeEpochPending {
                        requested_minimum_epoch: minimum_accepted_epoch,
                        retained_intents,
                    });
                }

                let code: String = advance_authoritative_epoch_script()
                    .evalsha_with_reload(
                        &self.client,
                        vec![
                            minimum_key.clone(),
                            AUTHORITATIVE_RETAINED_GENERATION.to_owned(),
                        ],
                        vec![generation.to_string(), requested.clone()],
                    )
                    .await?;
                if code == "RETRY" {
                    continue;
                }
                if let Some(previous) = code.strip_prefix("ADVANCED:") {
                    advance = Some((
                        parse_redis_u64("previous minimum epoch", Some(previous.to_owned()))?,
                        false,
                    ));
                    break;
                }
                if let Some(previous) = code.strip_prefix("RESUMED:") {
                    advance = Some((
                        parse_redis_u64("previous minimum epoch", Some(previous.to_owned()))?,
                        true,
                    ));
                    break;
                }
                if let Some(current) = code.strip_prefix("REGRESSION:") {
                    return Err(StoreError::AuthoritativeEpochRegression {
                        current_minimum_epoch: parse_redis_u64(
                            "minimum epoch",
                            Some(current.to_owned()),
                        )?,
                        requested_minimum_epoch: minimum_accepted_epoch,
                    });
                }
                return Err(authoritative_script_error(&code));
            }
            let Some((previous_minimum_epoch, resumed)) = advance else {
                return Err(StoreError::AuthoritativeEpochContention);
            };

            // Watermark is now durable. Delete compact exact tombstones one
            // at a time under byte-for-byte CAS. A crash or error can leave a
            // safe prefix behind; retrying this same retirement completes it.
            let mut retired_tombstones = 0_usize;
            let mut cursor = "0".to_owned();
            loop {
                let (next, keys): (String, Vec<Key>) = self
                    .client
                    .scan_page(
                        cursor,
                        format!("{AUTHORITATIVE_RECEIPT_PREFIX}*"),
                        Some(u32::try_from(MAX_AUTHORITATIVE_DISCOVERY_PAGE).unwrap()),
                        None,
                    )
                    .await?;
                let unique: std::collections::BTreeSet<String> = keys
                    .iter()
                    .filter_map(|key| key.as_str().map(ToOwned::to_owned))
                    .collect();
                for receipt_key in unique {
                    let token = receipt_key
                        .strip_prefix(AUTHORITATIVE_RECEIPT_PREFIX)
                        .ok_or_else(|| {
                            StoreError::AuthoritativeCorrupt(
                                "Redis receipt scan returned a key outside its prefix".to_owned(),
                            )
                        })
                        .and_then(|token| {
                            CommitToken::from_hex(token).map_err(|error| {
                                StoreError::AuthoritativeCorrupt(format!(
                                    "Redis authoritative receipt key has invalid token: {error}"
                                ))
                            })
                        })?;
                    let Some(loaded) = self.load_validated_authoritative(token).await? else {
                        continue;
                    };
                    let LoadedAuthoritative::Checkpointed(receipt) = loaded else {
                        continue;
                    };
                    if receipt.idempotency().scope() != scope
                        || receipt.idempotency().epoch() >= minimum_accepted_epoch
                    {
                        continue;
                    }
                    let receipt_doc = serde_json::to_string(&receipt)?;
                    let binding = RedisIdempotencyBinding::for_receipt(&receipt);
                    let binding_doc = serde_json::to_string(&binding)?;
                    let parent_key = authoritative_outbox_parent_key(token);
                    let parent_doc: Option<String> = self.client.get(&parent_key).await?;
                    // Receipts written before durable outbox materialization
                    // had no manifest and necessarily had no item records.
                    let parent_doc = parent_doc.unwrap_or_else(|| "[]".to_owned());
                    let item_ids = decode_outbox_parent_doc(&parent_doc)?;
                    let mut item_docs = Vec::with_capacity(item_ids.len());
                    for item_id in item_ids {
                        let doc: Option<String> =
                            self.client.get(authoritative_outbox_key(item_id)).await?;
                        let doc = doc.ok_or_else(|| {
                            StoreError::AuthoritativeCorrupt(
                                "durable outbox parent manifest names a missing item".to_owned(),
                            )
                        })?;
                        let record = decode_outbox_record(&doc)?;
                        if record.item_id() != item_id
                            || record.parent_token() != token
                            || record.parent_bundle_hash() != receipt.bundle_hash()
                            || !record.state().is_terminal()
                        {
                            return Err(StoreError::AuthoritativeCorrupt(
                                "durable outbox terminal record disagrees with its retired parent"
                                    .to_owned(),
                            ));
                        }
                        item_docs.push((item_id, doc));
                    }
                    let mut keys = vec![
                        receipt_key,
                        authoritative_idempotency_key(receipt.idempotency())?,
                        authoritative_intent_key(token),
                        minimum_key.clone(),
                        parent_key,
                        AUTHORITATIVE_OUTBOX_PENDING_INDEX.to_owned(),
                    ];
                    keys.extend(
                        item_docs
                            .iter()
                            .map(|(item_id, _)| authoritative_outbox_key(*item_id)),
                    );
                    let mut args = vec![
                        receipt_doc,
                        binding_doc,
                        requested.clone(),
                        parent_doc,
                        item_docs.len().to_string(),
                    ];
                    for (item_id, doc) in &item_docs {
                        args.push(item_id.to_string());
                        args.push(doc.clone());
                    }
                    let code: String = purge_authoritative_receipt_script()
                        .evalsha_with_reload(&self.client, keys, args)
                        .await?;
                    match code.as_str() {
                        "PURGED" => {
                            retired_tombstones =
                                retired_tombstones.checked_add(1).ok_or_else(|| {
                                    StoreError::AuthoritativeCorrupt(
                                        "retired tombstone count overflowed".to_owned(),
                                    )
                                })?;
                        }
                        "RESUMED" => {}
                        "RETAINED_INTENT" => {
                            return Err(StoreError::AuthoritativeEpochPending {
                                requested_minimum_epoch: minimum_accepted_epoch,
                                retained_intents: 1,
                            });
                        }
                        _ => return Err(authoritative_script_error(&code)),
                    }
                }
                if next == "0" {
                    break;
                }
                cursor = next;
            }

            Ok(AuthoritativeEpochRetirement {
                scope: scope.clone(),
                previous_minimum_epoch,
                minimum_accepted_epoch,
                retired_tombstones,
                resumed,
            })
        })
    }

    fn authoritative_status(
        &self,
        token: CommitToken,
        expected_bundle_hash: CanonicalHash,
    ) -> BoxFuture<'_, Result<BundleStatus, StoreError>> {
        Box::pin(async move {
            let Some(loaded) = self.load_validated_authoritative(token).await? else {
                if let Some(quarantine) = self.load_quarantine_receipt(token).await? {
                    if quarantine.bundle_hash() != expected_bundle_hash {
                        return Ok(BundleStatus::Conflict {
                            stored_bundle_hash: quarantine.bundle_hash(),
                        });
                    }
                    return Ok(BundleStatus::QuarantinedExact(Box::new(quarantine)));
                }
                return Ok(BundleStatus::Absent);
            };
            let stored_hash = match &loaded {
                LoadedAuthoritative::Retained { bundle, .. } => bundle.bundle_hash(),
                LoadedAuthoritative::Checkpointed(receipt) => receipt.bundle_hash(),
            };
            if stored_hash != expected_bundle_hash {
                return Ok(BundleStatus::Conflict {
                    stored_bundle_hash: stored_hash,
                });
            }
            Ok(match loaded {
                LoadedAuthoritative::Retained { receipt, .. } => receipt
                    .map_or(BundleStatus::PendingExact, |receipt| {
                        BundleStatus::FinalizedExact(Box::new(receipt))
                    }),
                LoadedAuthoritative::Checkpointed(receipt) => {
                    BundleStatus::FinalizedExact(Box::new(receipt))
                }
            })
        })
    }

    fn pending_authoritative_intents(
        &self,
    ) -> BoxFuture<'_, Result<Vec<PendingAuthoritativeIntent>, StoreError>> {
        Box::pin(async move {
            let mut tokens: Vec<String> = self.client.smembers(AUTHORITATIVE_PENDING_INDEX).await?;
            tokens.sort();
            tokens.dedup();
            if tokens.len() > MAX_RETAINED_AUTHORITATIVE_INTENTS {
                return Err(StoreError::AuthoritativeCorrupt(format!(
                    "Redis pending index contains {} entries; maximum is {}",
                    tokens.len(),
                    MAX_RETAINED_AUTHORITATIVE_INTENTS
                )));
            }
            let mut pending = Vec::with_capacity(tokens.len());
            for token in tokens {
                let token = CommitToken::from_hex(&token).map_err(|error| {
                    StoreError::AuthoritativeCorrupt(format!(
                        "Redis pending index contains invalid token: {error}"
                    ))
                })?;
                let Some(loaded) = self.load_validated_authoritative(token).await? else {
                    return Err(StoreError::AuthoritativeCorrupt(format!(
                        "Redis pending index token {token} has no retained intent"
                    )));
                };
                let LoadedAuthoritative::Retained { bundle, .. } = loaded else {
                    return Err(StoreError::AuthoritativeCorrupt(format!(
                        "Redis pending index token {token} names a checkpointed receipt"
                    )));
                };
                pending.push(PendingAuthoritativeIntent {
                    token,
                    bundle_hash: bundle.bundle_hash(),
                });
            }
            Ok(pending)
        })
    }

    fn scan_authoritative_intents(
        &self,
        cursor: Option<AuthoritativeScanCursor>,
        limit: usize,
    ) -> BoxFuture<'_, Result<AuthoritativeIntentPage, StoreError>> {
        Box::pin(async move {
            if limit == 0 || limit > MAX_AUTHORITATIVE_DISCOVERY_PAGE {
                return Err(StoreError::Invalid(format!(
                    "authoritative discovery page limit must be 1..={MAX_AUTHORITATIVE_DISCOVERY_PAGE}"
                )));
            }
            let cursor = cursor.map_or_else(|| "0".to_owned(), |cursor| cursor.as_str().to_owned());
            let count = u32::try_from(limit).map_err(|_| {
                StoreError::Invalid("authoritative discovery limit is out of range".to_owned())
            })?;
            let (next, keys): (String, Vec<Key>) = self
                .client
                .scan_page(
                    cursor,
                    format!("{AUTHORITATIVE_INTENT_PREFIX}*"),
                    Some(count),
                    None,
                )
                .await?;
            let unique: std::collections::BTreeSet<String> = keys
                .iter()
                .filter_map(|key| key.as_str().map(ToOwned::to_owned))
                .collect();
            if unique.len() > MAX_AUTHORITATIVE_DISCOVERY_PAGE {
                return Err(StoreError::AuthoritativeCorrupt(format!(
                    "Redis returned {} authoritative intents in one scan page; maximum is {}",
                    unique.len(),
                    MAX_AUTHORITATIVE_DISCOVERY_PAGE
                )));
            }
            let mut intents = Vec::with_capacity(unique.len());
            for key in unique {
                let token = key
                    .strip_prefix(AUTHORITATIVE_INTENT_PREFIX)
                    .ok_or_else(|| {
                        StoreError::AuthoritativeCorrupt(
                            "Redis authoritative scan returned a key outside its prefix".to_owned(),
                        )
                    })
                    .and_then(|token| {
                        CommitToken::from_hex(token).map_err(|error| {
                            StoreError::AuthoritativeCorrupt(format!(
                                "Redis authoritative intent key has invalid token: {error}"
                            ))
                        })
                    })?;
                if let Some(loaded) = self.load_validated_authoritative(token).await? {
                    match loaded {
                        LoadedAuthoritative::Retained { bundle, .. } => intents.push(*bundle),
                        LoadedAuthoritative::Checkpointed(_) => {
                            return Err(StoreError::AuthoritativeCorrupt(format!(
                                "Redis intent key {token} resolved to a checkpoint-only receipt"
                            )));
                        }
                    }
                }
            }
            let next_cursor = if next.as_str() == "0" {
                None
            } else {
                Some(AuthoritativeScanCursor::new(next.as_str())?)
            };
            Ok(AuthoritativeIntentPage {
                intents,
                next_cursor,
            })
        })
    }

    fn authoritative_retention_generation(&self) -> BoxFuture<'_, Result<u64, StoreError>> {
        Box::pin(async move {
            parse_redis_u64(
                "retention generation",
                self.client.get(AUTHORITATIVE_RETAINED_GENERATION).await?,
            )
        })
    }

    fn repair_authoritative_retention(
        &self,
        expected_generation: u64,
        usage: AuthoritativeRetentionUsage,
    ) -> BoxFuture<'_, Result<bool, StoreError>> {
        Box::pin(async move {
            if usage.count > MAX_RETAINED_AUTHORITATIVE_INTENTS
                || usage.bytes > MAX_RETAINED_AUTHORITATIVE_BYTES
            {
                return Err(StoreError::AuthoritativeCapacity {
                    retained_count: usage.count,
                    retained_bytes: usage.bytes,
                    max_count: MAX_RETAINED_AUTHORITATIVE_INTENTS,
                    max_bytes: MAX_RETAINED_AUTHORITATIVE_BYTES,
                });
            }
            let code: String = repair_authoritative_retention_script()
                .evalsha_with_reload(
                    &self.client,
                    vec![
                        AUTHORITATIVE_RETAINED_COUNT.to_owned(),
                        AUTHORITATIVE_RETAINED_BYTES.to_owned(),
                        AUTHORITATIVE_RETAINED_GENERATION.to_owned(),
                    ],
                    vec![
                        usage.count.to_string(),
                        usage.bytes.to_string(),
                        expected_generation.to_string(),
                    ],
                )
                .await?;
            match code.as_str() {
                "UNCHANGED" => Ok(false),
                "REPAIRED" => Ok(true),
                "GENERATION_CHANGED" => Err(StoreError::AuthoritativeRetentionContention),
                _ => Err(authoritative_script_error(&code)),
            }
        })
    }
}

impl ObjectStore for RedisStore {
    fn authoritative_store(&self) -> Option<&dyn AuthoritativeStore> {
        Some(self)
    }

    fn bootstrap_writable(&self) -> BoxFuture<'_, Result<(), StoreError>> {
        Box::pin(async move {
            self.ensure_index().await;
            Ok(())
        })
    }

    fn load_world(&self) -> BoxFuture<'_, Result<Option<WorldSnapshot>, StoreError>> {
        Box::pin(async move {
            let keys = self.scan_keys("obj:*").await?;
            let next_id: Option<i64> = self.client.get(META_NEXT_ID).await?;
            if keys.is_empty() && next_id.is_none() {
                return Ok(None);
            }
            let Some(next_id) = next_id else {
                return Err(StoreError::Corrupt(
                    "obj:* keys present but meta:next_id missing".into(),
                ));
            };
            let next_id = u32::try_from(next_id).map_err(|_| {
                StoreError::Corrupt(format!("meta:next_id out of range: {next_id}"))
            })?;

            let mut objects = Vec::with_capacity(keys.len());
            let mut corrupt = 0usize;
            for chunk in keys.chunks(MGET_PAGE) {
                // Transport and decode stay separate per key: a transport error
                // aborts the load, while an undecodable/over-deep JSON document
                // is counted and skipped naming that exact key.
                let replies = json_mget_raw(&self.client, chunk).await?;
                for (key, reply) in chunk.iter().zip(replies) {
                    let Some(reply) = reply else {
                        // Key vanished between SCAN and MGET: fine, skip.
                        continue;
                    };
                    let doc = match decode_json_doc(&reply) {
                        // The path matched nothing: same as gone.
                        Ok(None) => continue,
                        Ok(Some(doc)) => doc,
                        Err(e) => {
                            corrupt += 1;
                            tracing::error!(key, error = %e, "skipping undecodable object doc");
                            continue;
                        }
                    };
                    match serde_json::from_value::<Obj>(doc) {
                        Ok(obj) => {
                            if obj_key(obj.id) != *key {
                                tracing::warn!(key, id = %obj.id, "object doc id/key mismatch");
                            }
                            objects.push(obj);
                        }
                        Err(e) => {
                            corrupt += 1;
                            tracing::error!(key, error = %e, "skipping corrupt object doc");
                        }
                    }
                }
            }
            if corrupt > 0 {
                tracing::error!(corrupt, "corrupt object docs skipped during load");
            }
            let schema_version: Option<i64> = self.client.get(META_SCHEMA_VERSION).await?;
            let schema_version = match schema_version {
                Some(v) => u32::try_from(v).map_err(|_| {
                    StoreError::Corrupt(format!("meta:schema_version out of range: {v}"))
                })?,
                None => {
                    tracing::warn!("non-empty store without schema_version; assuming v1");
                    1
                }
            };
            Ok(Some(WorldSnapshot {
                objects,
                next_id,
                schema_version,
                corrupt_docs: corrupt,
            }))
        })
    }

    fn write(&self, batch: WriteBatch) -> BoxFuture<'_, Result<WriteReceipt, StoreError>> {
        Box::pin(async move {
            let serial = batch.serial;
            if batch.is_empty() {
                return Ok(WriteReceipt { serial });
            }
            // Validate + serialize everything up front; only then open the
            // MULTI — a refused op leaves the store untouched.
            let mut docs = Vec::with_capacity(batch.upserts.len());
            for obj in &batch.upserts {
                let doc = serde_json::to_string(obj)?;
                crate::types::refuse_over_deep_object_doc(obj.id, &doc)?;
                docs.push((obj_key(obj.id), doc));
            }
            enum Planned {
                JsonSet {
                    key: String,
                    doc: String,
                },
                Del {
                    key: String,
                },
                StreamAppend {
                    key: String,
                    doc: String,
                    maxlen: u32,
                },
            }
            let mut planned = Vec::with_capacity(batch.module_ops.len());
            for op in &batch.module_ops {
                validate_module_op(op)?;
                planned.push(match &op.op {
                    ModuleWrite::JsonSet { key, value } => Planned::JsonSet {
                        key: module_key(&op.ns, key),
                        doc: serde_json::to_string(value)?,
                    },
                    ModuleWrite::Del { key } => Planned::Del {
                        key: module_key(&op.ns, key),
                    },
                    ModuleWrite::StreamAppend { key, value, maxlen } => Planned::StreamAppend {
                        key: module_key(&op.ns, key),
                        doc: serde_json::to_string(value)?,
                        maxlen: *maxlen,
                    },
                });
            }
            let trx = self.client.multi();
            for (key, doc) in &docs {
                let _: () = trx.json_set(key.as_str(), "$", doc.as_str(), None).await?;
            }
            for id in &batch.deletes {
                let _: () = trx.del(obj_key(*id)).await?;
            }
            // Module ops after the object writes, in queue order.
            for op in &planned {
                match op {
                    Planned::JsonSet { key, doc } => {
                        let _: () = trx.json_set(key.as_str(), "$", doc.as_str(), None).await?;
                    }
                    Planned::Del { key } => {
                        let _: () = trx.del(key.as_str()).await?;
                    }
                    Planned::StreamAppend { key, doc, maxlen } => {
                        let _: () = trx
                            .xadd(
                                key.as_str(),
                                false,
                                ("MAXLEN", "~", i64::from(*maxlen)),
                                "*",
                                ("data", doc.as_str()),
                            )
                            .await?;
                    }
                }
            }
            if let Some(next_id) = batch.next_id {
                let _: () = trx
                    .set(META_NEXT_ID, i64::from(next_id), None, None, false)
                    .await?;
            }
            // EXEC. Its success is the ack; disk durability is the server's
            // AOF policy (see module docs — no replicas, so no WAIT).
            let _: Value = trx.exec(true).await?;
            if batch.durable {
                tracing::debug!(serial, "durable batch committed");
            }
            Ok(WriteReceipt { serial })
        })
    }

    fn create_account(&self, rec: AccountRec) -> BoxFuture<'_, Result<(), StoreError>> {
        Box::pin(async move {
            if rec.name.is_empty() {
                return Err(StoreError::Invalid("empty account name".into()));
            }
            let key = account_key(&rec.name);
            let doc = serde_json::to_string(&rec)?;
            // JSON.SET ... NX: atomic reserve — exactly one concurrent
            // creator sees OK, the rest see nil.
            let outcome: Option<String> = self
                .client
                .json_set(key, "$", doc, Some(SetOptions::NX))
                .await?;
            if outcome.is_none() {
                return Err(StoreError::AccountExists);
            }
            for ch in &rec.characters {
                let _ = self
                    .client
                    .hset::<i64, _, _>(IDX_CHAR_ACCOUNT, (ch.id.0.to_string(), rec.name.as_str()))
                    .await;
            }
            Ok(())
        })
    }

    fn create_first_account(&self, rec: AccountRec) -> BoxFuture<'_, Result<(), StoreError>> {
        Box::pin(async move {
            if rec.name.is_empty() {
                return Err(StoreError::Invalid("empty account name".into()));
            }
            // SCAN and JSON.SET execute without interleaving in this script,
            // including ordinary create_account calls from another process.
            // Inspect keys, not decoded records: corrupt accounts also block
            // taking ownership of God. This is a one-time offline operation.
            let created: i64 = create_first_account_script()
                .evalsha_with_reload(
                    &self.client,
                    vec![account_key(&rec.name)],
                    vec![serde_json::to_string(&rec)?],
                )
                .await?;
            if created == 0 {
                return Err(StoreError::AccountExists);
            }
            for ch in &rec.characters {
                let _ = self
                    .client
                    .hset::<i64, _, _>(IDX_CHAR_ACCOUNT, (ch.id.0.to_string(), rec.name.as_str()))
                    .await;
            }
            Ok(())
        })
    }

    fn get_account<'a>(
        &'a self,
        name: &'a str,
    ) -> BoxFuture<'a, Result<Option<AccountRec>, StoreError>> {
        Box::pin(async move {
            match json_doc(&self.client, &account_key(name)).await? {
                Some(doc) => Ok(Some(serde_json::from_value(doc)?)),
                None => Ok(None),
            }
        })
    }

    fn link_character<'a>(
        &'a self,
        account: &'a str,
        id: ObjId,
        char_name: &'a str,
    ) -> BoxFuture<'a, Result<(), StoreError>> {
        Box::pin(async move {
            let entry = serde_json::to_string(&CharacterRef {
                id,
                name: char_name.to_string(),
            })?;
            // JSON.ARRAPPEND is a single atomic server-side append. A
            // missing key errors; a present key with no matching path
            // returns an empty match set; a path that matches something
            // that is NOT an array returns nil for that path (an array of
            // nulls) — silently linking nothing, so treat it as corrupt too.
            let appended: Value = match self
                .client
                .json_arrappend(account_key(account), "$.characters", vec![entry])
                .await
            {
                Ok(v) => v,
                Err(e) => {
                    let exists: i64 = self.client.exists(account_key(account)).await?;
                    if exists == 0 {
                        return Err(StoreError::NoSuchAccount(account.to_string()));
                    }
                    return Err(e.into());
                }
            };
            if matches!(&appended, Value::Array(a)
                if a.is_empty() || a.iter().all(|v| matches!(v, Value::Null)))
            {
                return Err(StoreError::Corrupt(format!(
                    "account doc for {account:?} has no characters array"
                )));
            }
            let _ = self
                .client
                .hset::<i64, _, _>(IDX_CHAR_ACCOUNT, (id.0.to_string(), account))
                .await;
            Ok(())
        })
    }

    fn list_accounts(&self) -> BoxFuture<'_, Result<Vec<AccountRec>, StoreError>> {
        Box::pin(async move {
            let keys = self.scan_keys("account:*").await?;
            let mut out = Vec::with_capacity(keys.len());
            for chunk in keys.chunks(MGET_PAGE) {
                let replies = json_mget_raw(&self.client, chunk).await?;
                for (key, reply) in chunk.iter().zip(replies) {
                    let Some(reply) = reply else {
                        continue;
                    };
                    let doc = match decode_json_doc(&reply) {
                        Ok(None) => continue,
                        Ok(Some(doc)) => doc,
                        Err(e) => {
                            tracing::error!(key, error = %e, "skipping undecodable account doc");
                            continue;
                        }
                    };
                    match serde_json::from_value::<AccountRec>(doc) {
                        Ok(rec) => out.push(rec),
                        Err(e) => tracing::error!(key, error = %e, "skipping corrupt account doc"),
                    }
                }
            }
            Ok(out)
        })
    }

    fn account_for_character(
        &self,
        character: ObjId,
    ) -> BoxFuture<'_, Result<Option<AccountRec>, StoreError>> {
        Box::pin(async move {
            let field = character.0.to_string();
            if let Ok(Some(name)) = self
                .client
                .hget::<Option<String>, _, _>(IDX_CHAR_ACCOUNT, field.as_str())
                .await
                && let Some(rec) = self.get_account(&name).await?
                && rec.characters.iter().any(|c| c.id == character)
            {
                return Ok(Some(rec));
            }
            let accounts = self.list_accounts().await?;
            let found = accounts
                .into_iter()
                .find(|a| a.characters.iter().any(|c| c.id == character));
            if let Some(rec) = &found {
                let _ = self
                    .client
                    .hset::<i64, _, _>(IDX_CHAR_ACCOUNT, (field.as_str(), rec.name.as_str()))
                    .await;
            }
            Ok(found)
        })
    }

    fn set_account_password<'a>(
        &'a self,
        account: &'a str,
        argon2_hash: &'a str,
    ) -> BoxFuture<'a, Result<bool, StoreError>> {
        Box::pin(async move {
            let key = account_key(account);
            let value = serde_json::to_string(argon2_hash)?;
            // One atomic server-side field replace. XX = only set an
            // existing path, so a concurrent create/update never turns
            // into a partial doc. When the condition cannot be met the
            // reply is nil (Redis 8 answers nil for a missing key OR a
            // missing path; older builds errored on the missing key) — an
            // existence check then splits "no such account" (false) from a
            // doc missing its argon2_hash field (corrupt, never silently
            // "updated"), like link_character.
            let outcome: Result<Option<String>, _> = self
                .client
                .json_set(key.as_str(), "$.argon2_hash", value, Some(SetOptions::XX))
                .await;
            let unmet = match outcome {
                Ok(Some(_)) => return Ok(true),
                Ok(None) => Ok(()),
                Err(e) => Err(e),
            };
            let exists: i64 = self.client.exists(key.as_str()).await?;
            if exists == 0 {
                return Ok(false);
            }
            match unmet {
                Ok(()) => Err(StoreError::Corrupt(format!(
                    "account doc for {account:?} has no argon2_hash field"
                ))),
                Err(e) => Err(e.into()),
            }
        })
    }

    fn set_account_ssh_keys<'a>(
        &'a self,
        account: &'a str,
        keys: &'a [SshKeyRec],
    ) -> BoxFuture<'a, Result<bool, StoreError>> {
        Box::pin(async move {
            let key = account_key(account);
            // Unlike set_account_password, XX is wrong here: account docs
            // created before ssh_keys existed have no $.ssh_keys path, so an
            // XX set (path-must-exist) would fail on exactly the back-compat
            // case this method must serve. Instead confirm the account key
            // exists, then set the whole array WITHOUT XX — Redis creates the
            // path when its parent (the doc root) is present. serde_json emits
            // `[]` for an empty slice, clearing the keys.
            let exists: i64 = self.client.exists(key.as_str()).await?;
            if exists == 0 {
                return Ok(false);
            }
            let value = serde_json::to_string(keys)?;
            let _: Option<String> = self
                .client
                .json_set(key.as_str(), "$.ssh_keys", value, None)
                .await?;
            Ok(true)
        })
    }

    fn set_account_discord<'a>(
        &'a self,
        account: &'a str,
        link: Option<&'a DiscordLinkRec>,
    ) -> BoxFuture<'a, Result<bool, StoreError>> {
        Box::pin(async move {
            let key = account_key(account);
            // Same shape as set_account_ssh_keys: the path may not exist on a
            // doc that predates the field, so confirm the doc and set without
            // XX. `None` writes JSON null, which reads back as unlinked.
            let exists: i64 = self.client.exists(key.as_str()).await?;
            if exists == 0 {
                return Ok(false);
            }
            let value = serde_json::to_string(&link)?;
            let _: Option<String> = self
                .client
                .json_set(key.as_str(), "$.discord", value, None)
                .await?;
            Ok(true)
        })
    }

    fn discord_user_reserve<'a>(
        &'a self,
        user_id: u64,
        account: &'a str,
    ) -> BoxFuture<'a, Result<bool, StoreError>> {
        Box::pin(async move {
            let key = discord_user_key(user_id);
            let account_lc = account.to_lowercase();
            // SET NX: exactly one claimant wins under a race; the holder may
            // re-reserve (the reply is nil, then the GET matches).
            let set: Option<String> = self
                .client
                .set(
                    key.as_str(),
                    account_lc.as_str(),
                    None,
                    Some(SetOptions::NX),
                    false,
                )
                .await?;
            if set.is_some() {
                return Ok(true);
            }
            let holder: Option<String> = self.client.get(key.as_str()).await?;
            Ok(holder.as_deref() == Some(account_lc.as_str()))
        })
    }

    fn discord_user_release(&self, user_id: u64) -> BoxFuture<'_, Result<bool, StoreError>> {
        Box::pin(async move {
            let removed: i64 = self.client.del(discord_user_key(user_id)).await?;
            Ok(removed > 0)
        })
    }

    fn account_by_discord_user(
        &self,
        user_id: u64,
    ) -> BoxFuture<'_, Result<Option<AccountRec>, StoreError>> {
        Box::pin(async move {
            let name: Option<String> = self.client.get(discord_user_key(user_id)).await?;
            let Some(name) = name else {
                return Ok(None);
            };
            match json_doc(&self.client, &account_key(&name)).await? {
                Some(doc) => {
                    let rec: AccountRec = serde_json::from_value(doc)?;
                    // A reverse entry whose account carries no (or another
                    // user's) link is a stale reservation, not a link.
                    Ok(rec
                        .discord
                        .as_ref()
                        .is_some_and(|l| l.user_id == user_id)
                        .then_some(rec))
                }
                None => Ok(None),
            }
        })
    }

    fn set_ban<'a>(
        &'a self,
        ip: &'a str,
        until_unix: Option<i64>,
        reason: &'a str,
    ) -> BoxFuture<'a, Result<(), StoreError>> {
        Box::pin(async move {
            if ip.is_empty() {
                return Err(StoreError::Invalid("empty ban ip".into()));
            }
            let key = ban_key(ip);
            if let Some(until) = until_unix
                && until <= now_unix()
            {
                // Already lapsed: atomically remove key and index member.
                let _: i64 = del_indexed_script()
                    .evalsha_with_reload(
                        &self.client,
                        vec![key, BAN_INDEX_KEY.to_owned()],
                        Vec::<String>::new(),
                    )
                    .await?;
                return Ok(());
            }
            let rec = BanRec {
                ip: ip.to_string(),
                until_unix,
                reason: reason.to_string(),
            };
            let doc = serde_json::to_string(&rec)?;
            let exat = until_unix.map_or_else(String::new, |u| u.to_string());
            let _: i64 = set_indexed_script()
                .evalsha_with_reload(
                    &self.client,
                    vec![key, BAN_INDEX_KEY.to_owned()],
                    vec![doc, exat],
                )
                .await?;
            Ok(())
        })
    }

    fn get_bans(&self) -> BoxFuture<'_, Result<Vec<BanRec>, StoreError>> {
        Box::pin(async move {
            let fallback = self
                .ensure_prefix_index(&self.ban_index_seed, BAN_INDEX_KEY, "ban:*")
                .await?;
            let mut keys: Vec<String> = match fallback {
                Some(scanned) => scanned,
                None => self.client.smembers(BAN_INDEX_KEY).await?,
            };
            if keys.is_empty() {
                return Ok(Vec::new());
            }
            keys.sort_unstable();
            let mut out = Vec::with_capacity(keys.len());
            let mut stale: Vec<String> = Vec::new();
            for chunk in keys.chunks(MGET_PAGE) {
                let docs: Vec<Option<String>> = self.client.mget(chunk.to_vec()).await?;
                for (key, doc) in chunk.iter().zip(docs) {
                    // TTL may have fired; prune expired member from the index atomically.
                    let Some(doc) = doc else {
                        stale.push(key.clone());
                        continue;
                    };
                    match serde_json::from_str::<BanRec>(&doc) {
                        Ok(rec) => out.push(rec),
                        Err(e) => tracing::error!(key, error = %e, "skipping corrupt ban doc"),
                    }
                }
            }
            if !stale.is_empty()
                && let Err(error) = self.prune_stale_index(BAN_INDEX_KEY, &stale).await
            {
                tracing::warn!(
                    index_key = BAN_INDEX_KEY,
                    stale = stale.len(),
                    %error,
                    "failed to prune stale ban index entries; returning loaded bans"
                );
            }
            Ok(out)
        })
    }

    fn clear_ban<'a>(&'a self, ip: &'a str) -> BoxFuture<'a, Result<bool, StoreError>> {
        Box::pin(async move {
            let key = ban_key(ip);
            let removed: i64 = del_indexed_script()
                .evalsha_with_reload(
                    &self.client,
                    vec![key, BAN_INDEX_KEY.to_owned()],
                    Vec::<String>::new(),
                )
                .await?;
            Ok(removed > 0)
        })
    }

    fn put_tempban_lift(&self, lift: crate::TempbanLift) -> BoxFuture<'_, Result<(), StoreError>> {
        Box::pin(async move {
            lift.validate()?;
            if lift.expires_unix <= now_unix() {
                return Err(StoreError::Invalid("tempban lift already expired".into()));
            }
            let key = format!("tempban-lift:{}", lift.ip);
            let doc = serde_json::to_string(&lift)?;
            let _: i64 = set_indexed_script()
                .evalsha_with_reload(
                    &self.client,
                    vec![key, TEMPBAN_LIFT_INDEX_KEY.to_owned()],
                    vec![doc, lift.expires_unix.to_string()],
                )
                .await?;
            Ok(())
        })
    }

    fn get_tempban_lifts(&self) -> BoxFuture<'_, Result<Vec<crate::TempbanLift>, StoreError>> {
        Box::pin(async move {
            let fallback = self
                .ensure_prefix_index(
                    &self.tempban_index_seed,
                    TEMPBAN_LIFT_INDEX_KEY,
                    "tempban-lift:*",
                )
                .await?;
            let mut keys: Vec<String> = match fallback {
                Some(scanned) => scanned,
                None => self.client.smembers(TEMPBAN_LIFT_INDEX_KEY).await?,
            };
            if keys.len() > MAX_TEMPBAN_INDEX_MEMBERS {
                return Err(StoreError::Invalid("too many pending tempban lifts".into()));
            }
            if keys.is_empty() {
                return Ok(Vec::new());
            }
            keys.sort_unstable();
            let now = now_unix();
            let mut out = Vec::new();
            let mut stale: Vec<String> = Vec::new();
            for chunk in keys.chunks(MGET_PAGE) {
                let docs: Vec<Option<String>> = self.client.mget(chunk.to_vec()).await?;
                for (key, doc) in chunk.iter().zip(docs) {
                    let Some(doc) = doc else {
                        stale.push(key.clone());
                        continue;
                    };
                    let lift: crate::TempbanLift = serde_json::from_str(&doc)?;
                    lift.validate()?;
                    if lift.expires_unix > now {
                        out.push(lift);
                        if out.len() > 4_096 {
                            return Err(StoreError::Invalid(
                                "too many pending tempban lifts".into(),
                            ));
                        }
                    }
                }
            }
            if !stale.is_empty()
                && let Err(error) = self.prune_stale_index(TEMPBAN_LIFT_INDEX_KEY, &stale).await
            {
                tracing::warn!(
                    index_key = TEMPBAN_LIFT_INDEX_KEY,
                    stale = stale.len(),
                    %error,
                    "failed to prune stale tempban-lift index entries; returning loaded lifts"
                );
            }
            Ok(out)
        })
    }

    fn token_put(&self, hash: String, rec: TokenRecord) -> BoxFuture<'_, Result<(), StoreError>> {
        Box::pin(async move {
            validate_token_hash(&hash)?;
            let key = token_key(&hash);
            if rec.expires <= now_unix() {
                // Already lapsed: equivalent to the key expiring instantly.
                let _: i64 = self.client.del(key).await?;
                return Ok(());
            }
            let doc = serde_json::to_string(&rec)?;
            let _: () = self
                .client
                .set(key, doc, Some(Expiration::EXAT(rec.expires)), None, false)
                .await?;
            Ok(())
        })
    }

    fn token_get<'a>(
        &'a self,
        hash: &'a str,
    ) -> BoxFuture<'a, Result<Option<TokenRecord>, StoreError>> {
        Box::pin(async move {
            validate_token_hash(hash)?;
            // Expiry is the server's native TTL (EXAT stamped at put/touch):
            // an expired token is simply absent. No client-side clock check —
            // the server clock is authoritative, exactly as for bans.
            let doc: Option<String> = self.client.get(token_key(hash)).await?;
            match doc {
                Some(doc) => Ok(Some(serde_json::from_str(&doc)?)),
                None => Ok(None),
            }
        })
    }

    fn tokens_present_batch<'a>(
        &'a self,
        hashes: &'a [String],
    ) -> BoxFuture<'a, Result<Vec<bool>, StoreError>> {
        Box::pin(async move {
            if hashes.is_empty() {
                return Ok(Vec::new());
            }
            for hash in hashes {
                validate_token_hash(hash)?;
            }
            let keys: Vec<String> = hashes.iter().map(|h| token_key(h)).collect();
            let mut present = Vec::with_capacity(keys.len());
            for chunk in keys.chunks(MGET_PAGE) {
                let docs: Vec<Option<String>> = self.client.mget(chunk.to_vec()).await?;
                for doc in docs {
                    present.push(doc.is_some());
                }
            }
            Ok(present)
        })
    }

    fn token_touch<'a>(
        &'a self,
        hash: &'a str,
        new_expires: i64,
    ) -> BoxFuture<'a, Result<bool, StoreError>> {
        Box::pin(async move {
            validate_token_hash(hash)?;
            let key = token_key(hash);
            if new_expires <= now_unix() {
                // Sliding into the past is an atomic delete: report whether a
                // live token was actually removed, never resurrecting.
                let removed: i64 = self.client.del(key).await?;
                return Ok(removed > 0);
            }
            // Atomic CAS update (P2-CORE-14): update the record's `expires`
            // field and Redis `EXAT` TTL only if the key still exists. A
            // concurrent logout (`token_del`) or `@newpassword`
            // (`tokens_del_account`) deleting the key between GET and SET
            // causes the script to return `0` without resurrecting the token.
            let exp_arg = new_expires.to_string();
            for _ in 0..TOKEN_TOUCH_CAS_ATTEMPTS {
                let Some(doc): Option<String> = self.client.get(key.as_str()).await? else {
                    return Ok(false);
                };
                let mut rec: TokenRecord = serde_json::from_str(&doc)?;
                rec.expires = new_expires;
                let updated = serde_json::to_string(&rec)?;
                let status: i64 = token_touch_cas_script()
                    .evalsha_with_reload(
                        &self.client,
                        vec![key.as_str()],
                        vec![doc, updated, exp_arg.clone()],
                    )
                    .await?;
                match status {
                    1 => return Ok(true),
                    0 => return Ok(false),
                    _ => {}
                }
            }
            // High concurrent touch contention on the same live token: fall
            // back to conditional `SET ... EXAT ... XX`, which still refuses
            // to resurrect a deleted or expired key.
            let Some(doc): Option<String> = self.client.get(key.as_str()).await? else {
                return Ok(false);
            };
            let mut rec: TokenRecord = serde_json::from_str(&doc)?;
            rec.expires = new_expires;
            let updated = serde_json::to_string(&rec)?;
            let set: Option<String> = self
                .client
                .set(
                    key,
                    updated,
                    Some(Expiration::EXAT(new_expires)),
                    Some(SetOptions::XX),
                    false,
                )
                .await?;
            Ok(set.is_some())
        })
    }

    fn token_del<'a>(&'a self, hash: &'a str) -> BoxFuture<'a, Result<bool, StoreError>> {
        Box::pin(async move {
            validate_token_hash(hash)?;
            let removed: i64 = self.client.del(token_key(hash)).await?;
            Ok(removed > 0)
        })
    }

    fn tokens_del_account<'a>(
        &'a self,
        account: &'a str,
    ) -> BoxFuture<'a, Result<u64, StoreError>> {
        Box::pin(async move {
            let account_lc = account.to_lowercase();
            let keys = self.scan_keys("token:*").await?;
            let mut live = 0u64;
            for key in &keys {
                // TTL may have fired between SCAN and GET; None is fine.
                let doc: Option<String> = self.client.get(key.as_str()).await?;
                let Some(doc) = doc else { continue };
                match serde_json::from_str::<TokenRecord>(&doc) {
                    Ok(rec) if rec.account.to_lowercase() == account_lc => {
                        let removed: i64 = self.client.del(key.as_str()).await?;
                        live += u64::try_from(removed).unwrap_or(0);
                    }
                    Ok(_) => {}
                    Err(e) => tracing::error!(key, error = %e, "skipping corrupt token doc"),
                }
            }
            Ok(live)
        })
    }

    fn discord_code_put(
        &self,
        hash: String,
        rec: DiscordCodeRecord,
    ) -> BoxFuture<'_, Result<(), StoreError>> {
        Box::pin(async move {
            validate_token_hash(&hash)?;
            let key = discord_code_key(&hash);
            if rec.expires <= now_unix() {
                // Already lapsed: equivalent to the key expiring instantly.
                let _: i64 = self.client.del(key).await?;
                return Ok(());
            }
            let doc = serde_json::to_string(&rec)?;
            let _: () = self
                .client
                .set(key, doc, Some(Expiration::EXAT(rec.expires)), None, false)
                .await?;
            Ok(())
        })
    }

    fn discord_code_take<'a>(
        &'a self,
        hash: &'a str,
    ) -> BoxFuture<'a, Result<Option<DiscordCodeRecord>, StoreError>> {
        Box::pin(async move {
            validate_token_hash(hash)?;
            // GETDEL: fetch and delete in one server-side step, so two
            // concurrent redeems can never both succeed. Expiry is the
            // native TTL — an expired code is simply absent.
            let doc: Option<String> = self.client.getdel(discord_code_key(hash)).await?;
            match doc {
                Some(doc) => Ok(Some(serde_json::from_str(&doc)?)),
                None => Ok(None),
            }
        })
    }

    fn discord_ban_put(&self, rec: DiscordBanRec) -> BoxFuture<'_, Result<(), StoreError>> {
        Box::pin(async move {
            let doc = serde_json::to_string(&rec)?;
            let _: () = self
                .client
                .set(discord_ban_key(rec.user_id), doc, None, None, false)
                .await?;
            Ok(())
        })
    }

    fn discord_ban_get(
        &self,
        user_id: u64,
    ) -> BoxFuture<'_, Result<Option<DiscordBanRec>, StoreError>> {
        Box::pin(async move {
            let doc: Option<String> = self.client.get(discord_ban_key(user_id)).await?;
            match doc {
                Some(doc) => Ok(Some(serde_json::from_str(&doc)?)),
                None => Ok(None),
            }
        })
    }

    fn discord_ban_del(&self, user_id: u64) -> BoxFuture<'_, Result<bool, StoreError>> {
        Box::pin(async move {
            let removed: i64 = self.client.del(discord_ban_key(user_id)).await?;
            Ok(removed > 0)
        })
    }

    fn module_json_get<'a>(
        &'a self,
        ns: &'a str,
        key: &'a str,
    ) -> BoxFuture<'a, Result<Option<serde_json::Value>, StoreError>> {
        Box::pin(async move {
            validate_module_ns(ns)?;
            validate_module_key(key)?;
            let primary = json_doc(&self.client, &module_key(ns, key)).await?;
            if primary.is_some() || self.archive.is_none() || !key.starts_with(LOG_PREFIX) {
                return Ok(primary);
            }
            // J5: a `log:` key the primary lacks may be in the archive.
            match crate::archive::tiered_text(self.ledger_archive(), ns, key, None)? {
                Some(text) => Ok(Some(serde_json::from_str(&text)?)),
                None => Ok(None),
            }
        })
    }

    fn module_keys<'a>(&'a self, ns: &'a str) -> BoxFuture<'a, Result<Vec<String>, StoreError>> {
        Box::pin(async move {
            validate_module_ns(ns)?;
            let prefix = format!("{MOD_PREFIX}{ns}:");
            let keys = self.scan_keys(&module_scan_pattern(ns)).await?;
            Ok(keys
                .iter()
                .filter_map(|full| full.strip_prefix(&prefix).map(ToOwned::to_owned))
                .collect())
        })
    }

    fn module_doc_text<'a>(
        &'a self,
        ns: &'a str,
        key: &'a str,
    ) -> BoxFuture<'a, Result<Option<String>, StoreError>> {
        Box::pin(async move {
            validate_module_ns(ns)?;
            validate_module_key(key)?;
            let primary = json_doc_text(&self.client, &module_key(ns, key)).await?;
            crate::archive::tiered_text(self.ledger_archive(), ns, key, primary)
        })
    }

    fn module_purge_archived<'a>(
        &'a self,
        ns: &'a str,
        keys: Vec<String>,
    ) -> BoxFuture<'a, Result<usize, StoreError>> {
        Box::pin(async move {
            validate_module_ns(ns)?;
            let mut full: Vec<String> = Vec::with_capacity(keys.len());
            for key in &keys {
                validate_module_key(key)?;
                if !key.starts_with(LOG_PREFIX) {
                    return Err(StoreError::Invalid(format!(
                        "only ledger chunks may be purged, not {key:?}"
                    )));
                }
                full.push(module_key(ns, key));
            }
            if full.is_empty() {
                return Ok(0);
            }
            let removed: u64 = self.client.del(full).await?;
            Ok(usize::try_from(removed).unwrap_or(usize::MAX))
        })
    }

    fn ledger_archive(&self) -> Option<&crate::archive::LedgerArchive> {
        self.archive.as_deref()
    }

    fn module_json_list<'a>(
        &'a self,
        ns: &'a str,
    ) -> BoxFuture<'a, Result<Vec<(String, serde_json::Value)>, StoreError>> {
        Box::pin(async move { self.module_docs(ns).await?.into_json_list() })
    }

    fn module_docs<'a>(&'a self, ns: &'a str) -> BoxFuture<'a, Result<ModuleDocs, StoreError>> {
        self.module_docs_from(ns, &crate::store::NO_SKIP)
    }

    fn module_docs_from<'a>(
        &'a self,
        ns: &'a str,
        skip: &'a crate::store::BootSkip,
    ) -> BoxFuture<'a, Result<ModuleDocs, StoreError>> {
        Box::pin(async move {
            validate_module_ns(ns)?;
            let prefix = format!("{MOD_PREFIX}{ns}:");
            let keys = self.scan_keys(&module_scan_pattern(ns)).await?;
            // J4 / W1: a chunk below its floor, or a key under a skipped
            // prefix, is not fetched at all.
            let keys: Vec<String> = keys
                .into_iter()
                .filter(|full_key| {
                    full_key
                        .strip_prefix(&prefix)
                        .is_none_or(|key| !skip.skips(key))
                })
                .collect();
            let mut out = ModuleDocs::default();
            // J4: the fetch is pipelined — one JSON.MGET per page of keys
            // instead of one JSON.GET per key (the fetch cost of every
            // module's boot). A null answer may be a stream, a gone key, or a
            // type-clobbered document; classify it per key before skipping it.
            // Servers that report wrong type for the whole page use the same
            // per-key path for every answer.
            for page in keys.chunks(MGET_PAGE) {
                let texts = match json_docs_text(&self.client, page).await {
                    Ok(mut texts) => {
                        for (full_key, text) in page.iter().zip(&mut texts) {
                            if text.is_none() {
                                *text = json_doc_text_classified(&self.client, full_key).await?;
                            }
                        }
                        texts
                    }
                    Err(StoreError::Redis(e)) if is_wrong_type_err(&e) => {
                        let mut texts = Vec::with_capacity(page.len());
                        for full_key in page {
                            texts.push(json_doc_text_classified(&self.client, full_key).await?);
                        }
                        texts
                    }
                    Err(e) => return Err(e),
                };
                for (full_key, text) in page.iter().zip(texts) {
                    let Some(text) = text else { continue }; // proven stream or gone key
                    let Some(key) = full_key.strip_prefix(&prefix) else {
                        continue; // unreachable under the SCAN pattern
                    };
                    // J1: a ledger chunk stays text; everything else decodes here,
                    // and an undecodable ordinary document is the error it always was.
                    if key.starts_with(LOG_PREFIX) {
                        out.ledger.push((key.to_string(), text));
                    } else {
                        out.docs
                            .push((key.to_string(), serde_json::from_str(&text)?));
                    }
                }
            }
            // J5: what the primary has been purged of comes from the archive.
            crate::archive::merge_archived(self.ledger_archive(), ns, &mut out.ledger, skip)?;
            out.omitted = skip.floors.clone();
            out.skipped_prefixes = skip.prefixes.clone();
            Ok(out)
        })
    }

    fn stream_range<'a>(
        &'a self,
        ns: &'a str,
        key: &'a str,
        count_latest: u32,
    ) -> BoxFuture<'a, Result<Vec<(String, serde_json::Value)>, StoreError>> {
        Box::pin(async move {
            validate_module_ns(ns)?;
            validate_module_key(key)?;
            if count_latest == 0 {
                return Ok(Vec::new());
            }
            // XREVRANGE key + - COUNT n → newest-first; re-reverse below.
            let entries: Vec<(String, std::collections::HashMap<String, String>)> = self
                .client
                .xrevrange_values(
                    module_key(ns, key).as_str(),
                    "+",
                    "-",
                    Some(u64::from(count_latest)),
                )
                .await?;
            let mut out = Vec::with_capacity(entries.len());
            for (id, fields) in entries.into_iter().rev() {
                let Some(data) = fields.get("data") else {
                    // Written by something other than StreamAppend; skip.
                    tracing::error!(ns, key, id, "module stream entry without data field");
                    continue;
                };
                out.push((id, serde_json::from_str(data)?));
            }
            Ok(out)
        })
    }

    fn get_schema_version(&self) -> BoxFuture<'_, Result<Option<u32>, StoreError>> {
        Box::pin(async move {
            let v: Option<i64> = self.client.get(META_SCHEMA_VERSION).await?;
            match v {
                None => Ok(None),
                Some(v) => u32::try_from(v).map(Some).map_err(|_| {
                    StoreError::Corrupt(format!("meta:schema_version out of range: {v}"))
                }),
            }
        })
    }

    fn set_schema_version(&self, version: u32) -> BoxFuture<'_, Result<(), StoreError>> {
        Box::pin(async move {
            let _: () = self
                .client
                .set(META_SCHEMA_VERSION, i64::from(version), None, None, false)
                .await?;
            Ok(())
        })
    }

    fn bgsave(&self) -> BoxFuture<'_, Result<(), StoreError>> {
        Box::pin(async move {
            match self.client.bgsave::<String>().await {
                Ok(reply) => {
                    tracing::info!(reply, "BGSAVE triggered");
                    Ok(())
                }
                Err(e) if e.to_string().to_ascii_lowercase().contains("in progress") => {
                    tracing::info!("BGSAVE already in progress");
                    Ok(())
                }
                Err(e) => Err(e.into()),
            }
        })
    }

    fn drain(&self) -> BoxFuture<'_, Result<(), StoreError>> {
        Box::pin(async move {
            // Every write() has already been awaited to its EXEC ack, so
            // nothing pends client-side. One cheap round trip proves the
            // connection is live and has processed everything we sent.
            let _: Option<i64> = self.client.get(META_NEXT_ID).await?;
            Ok(())
        })
    }

    fn close(&self) -> BoxFuture<'_, Result<(), StoreError>> {
        Box::pin(async move { self.client.quit().await.map_err(FredError::into) })
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn module_listing_only_skips_proven_streams_or_gone_keys() {
        assert_eq!(
            classify_non_json_module_key("mod:m:history", "stream").expect("stream"),
            NonJsonModuleKey::Stream
        );
        assert_eq!(
            classify_non_json_module_key("mod:m:vanished", "none").expect("gone"),
            NonJsonModuleKey::Gone
        );

        for unexpected in ["string", "hash", "list", "set", "zset", "ReJSON-RL"] {
            let err = classify_non_json_module_key("mod:m:doc", unexpected)
                .expect_err("every other live type must fail closed");
            assert!(
                matches!(err, StoreError::Corrupt(ref message) if message.contains(unexpected)),
                "unexpected classification for {unexpected:?}: {err:?}"
            );
        }
    }

    /// The outage-detection settings must actually be on the builder: fred
    /// defaults to `default_command_timeout = 0` (commands buffer forever
    /// while disconnected), which would make the entire pause-on-outage
    /// policy unreachable. No live server needed to prove the config.
    #[test]
    fn builder_carries_outage_detection_config() {
        let builder =
            RedisStore::configured_builder("redis://127.0.0.1:6379/3").expect("builder from url");
        let perf = builder.get_performance_config();
        assert_eq!(perf.default_command_timeout, COMMAND_TIMEOUT);
        assert!(!COMMAND_TIMEOUT.is_zero(), "0 would mean 'wait forever'");
        let conn = builder.get_connection_config();
        assert_eq!(conn.unresponsive.max_timeout, Some(UNRESPONSIVE_TIMEOUT));
        let config = builder.get_config().expect("config present");
        assert_eq!(config.version, RespVersion::RESP3);
        assert!(config.fail_fast, "boot must fail fast when unreachable");
        assert!(builder.get_policy().is_some(), "reconnect policy set");
    }

    /// The one proof that WS01-S1's lock bound and `serde_json`'s recursion
    /// limit agree **at this seam**, wrapper included.
    ///
    /// `MAX_LOCK_EXPR_DEPTH` (48) is an AST bound; what this store decodes is
    /// text, and `JSON.GET key $` hands back the document inside a one-element
    /// path-match array, so the number that has to clear `serde_json`'s limit
    /// is the object's serialized depth **plus one**. A legal maximal lock is
    /// the deepest document this server can be made to write, so if anything
    /// legal were ever going to be undecodable on the way back in, it would be
    /// this one.
    #[test]
    fn a_maximal_lock_round_trips_through_the_path_match_wrapper() {
        use mush_core::{LockType, MAX_LOCK_EXPR_DEPTH, ObjKind, parse_lock};

        // A flat `&` chain left-nests one level per term, so a chain exactly
        // MAX_LOCK_EXPR_DEPTH long is the tallest tree the parser will build;
        // `sex:m*le` is an `AttrMatch`, the costliest leaf.
        let terms = usize::try_from(MAX_LOCK_EXPR_DEPTH).expect("bound fits");
        let src = vec!["sex:m*le"; terms].join(" & ");
        let expr = parse_lock(&src, |_| Some(ObjId(1))).expect("a maximal lock parses");
        let mut obj = Obj::new(ObjId(7), ObjKind::Thing, "deep", ObjId(1), 0);
        obj.locks.insert(LockType::Enter, expr);

        // The write path takes it: the backstop is under legal data, not on it.
        let doc = serde_json::to_string(&obj).expect("a maximal object serializes");
        crate::types::refuse_over_deep_object_doc(obj.id, &doc)
            .expect("the deepest legal object is not the poison path");

        // And the read path takes it back, through exactly the two decodes
        // `load_world` performs: the wrapper array, then the object.
        let reply = format!("[{doc}]");
        let decoded = decode_json_doc(&reply)
            .expect("the wrapper must not push a legal object past the recursion limit")
            .expect("a one-element path match is not empty");
        let back: Obj = serde_json::from_value(decoded).expect("the object decodes");
        assert_eq!(back, obj, "a maximal lock survives the store's round trip");
    }

    #[test]
    fn search_terms_are_escaped_literally() {
        assert_eq!(escape_search_term("Nick_42"), "Nick_42");
        assert_eq!(escape_search_term("a|b"), "a\\|b");
        assert_eq!(escape_search_term("odd)ball*"), "odd\\)ball\\*");
        assert_eq!(escape_search_term("@name:(x)"), "\\@name\\:\\(x\\)");
        assert_eq!(escape_search_term("two words"), "two\\ words");
        assert_eq!(escape_search_term("-neg"), "\\-neg");
    }
    /// The `READBACK_MISMATCH:<index>` resolution is the only new logic the
    /// named-key refusal adds, and its whole job is to name the *right* key.
    /// Both scripts count their replay pairs from 1, so the slice offset is
    /// one less; an off-by-one here would quietly blame the neighbouring
    /// write, which is precisely the fog this refusal exists to lift. The
    /// arithmetic needs no live server to prove.
    #[test]
    fn readback_mismatch_index_names_the_write_the_script_counted() {
        fn planned_write(key: &str) -> RedisReplayWrite {
            RedisReplayWrite {
                key: key.to_owned(),
                kind: "json_set",
                post_image: "{}".to_owned(),
            }
        }
        let planned = vec![
            planned_write("obj:1"),
            planned_write("mod:mail:inbox"),
            planned_write(META_NEXT_ID),
        ];

        for (code, expected) in [
            ("READBACK_MISMATCH:1", "obj:1"),
            ("READBACK_MISMATCH:2", "mod:mail:inbox"),
            ("READBACK_MISMATCH:3", META_NEXT_ID),
        ] {
            let err =
                authoritative_readback_error(code, &planned, AuthoritativeReadbackPhase::Finalize)
                    .expect("an index the plan explains resolves to a key");
            assert!(
                matches!(
                    &err,
                    StoreError::AuthoritativeReadbackMismatch { key, phase }
                        if key == expected && *phase == AuthoritativeReadbackPhase::Finalize
                ),
                "{code} named the wrong write: {err:?}"
            );
            assert!(
                !err.is_transient(),
                "a readback mismatch is deterministic, never a retry"
            );
        }

        // The phase belongs to the caller, not to the script: the same code
        // from the pre-release re-verification must say so.
        let err = authoritative_readback_error(
            "READBACK_MISMATCH:2",
            &planned,
            AuthoritativeReadbackPhase::Checkpoint,
        )
        .expect("the same index resolves in either phase");
        assert!(
            matches!(
                &err,
                StoreError::AuthoritativeReadbackMismatch {
                    phase: AuthoritativeReadbackPhase::Checkpoint,
                    ..
                }
            ),
            "the phase is not threaded through: {err:?}"
        );

        // Anything the plan cannot explain falls through to the shared code
        // translator rather than inventing a key: index 0 (which the scripts
        // never emit), an index past the plan, a bare or unparsable index, and
        // a refusal that is not a readback mismatch at all.
        for code in [
            "READBACK_MISMATCH:0",
            "READBACK_MISMATCH:4",
            "READBACK_MISMATCH:",
            "READBACK_MISMATCH",
            "READBACK_MISMATCH:two",
            "READBACK_MISMATCH:-1",
            "TOKEN_CONFLICT",
        ] {
            assert!(
                authoritative_readback_error(code, &planned, AuthoritativeReadbackPhase::Finalize)
                    .is_none(),
                "{code} must fall through to authoritative_script_error"
            );
        }
        assert!(matches!(
            authoritative_script_error("TOKEN_CONFLICT"),
            StoreError::AuthoritativeTokenConflict
        ));
    }

    /// Finalize's `json_set` readback is an observation, and an observation is
    /// never a refusal.
    ///
    /// The script applies its writes and re-reads them in one EVAL, so by the
    /// time this code comes back the post-image is durably stored and the
    /// receipt is written: the only question left is whether the caller says so
    /// out loud. Every shape of the code answers "finalized", including an
    /// index the plan cannot explain — a retry would take the script's
    /// idempotent arm and answer `FINALIZED` anyway, so refusing on one would
    /// be a coin toss rather than a verdict.
    #[test]
    fn a_renormalised_finalize_readback_is_observed_not_refused() {
        fn planned_write(key: &str) -> RedisReplayWrite {
            RedisReplayWrite {
                key: key.to_owned(),
                kind: "json_set",
                post_image: "{}".to_owned(),
            }
        }
        let planned = vec![planned_write("obj:1"), planned_write("mod:mail:inbox")];

        for (code, expected) in [
            ("FINALIZED_RENORMALISED:1", Some("obj:1")),
            ("FINALIZED_RENORMALISED:2", Some("mod:mail:inbox")),
            // Still an observation, just an unnameable one.
            ("FINALIZED_RENORMALISED:0", None),
            ("FINALIZED_RENORMALISED:3", None),
            ("FINALIZED_RENORMALISED:", None),
            ("FINALIZED_RENORMALISED:two", None),
        ] {
            assert_eq!(
                finalize_renormalisation(code, &planned),
                Some(expected),
                "{code} must be finalize's observation"
            );
        }

        // Everything else is somebody else's code: the plain success, the
        // refusals the string_set and delete arms still return, and the shared
        // translator's vocabulary.
        for code in [
            "FINALIZED",
            "FINALIZED_RENORMALISED",
            "READBACK_MISMATCH:1",
            "TOKEN_CONFLICT",
        ] {
            assert_eq!(
                finalize_renormalisation(code, &planned),
                None,
                "{code} is not an observation"
            );
        }
        assert!(
            authoritative_readback_error(
                "READBACK_MISMATCH:1",
                &planned,
                AuthoritativeReadbackPhase::Finalize
            )
            .is_some(),
            "relaxing the json arm must not disarm the refusal the other two arms still return"
        );
    }

    /// Checkpoint's `json_set` readback is skippable, one index at a time, and
    /// only by a proof made outside the script.
    ///
    /// The script cannot make that proof itself: Redis's `cjson` turns every
    /// number into a double and cannot tell `{}` from `[]`, so a deep compare
    /// there would accept a clobbered ledger amount and a collapsed object. The
    /// caller re-reads the key, compares with `serde_json`, and hands back the
    /// replay indices it proved — so the script text must consult that list in
    /// exactly one place, and never decode anything.
    #[test]
    fn checkpoints_json_readback_is_skipped_only_by_a_verified_index() {
        assert!(
            CHECKPOINT_AUTHORITATIVE_LUA
                .contains("if not verified[index] and redis.call('JSON.GET', key) ~= post_image"),
            "the json arm must consult the verified list before comparing bytes"
        );
        assert_eq!(
            CHECKPOINT_AUTHORITATIVE_LUA
                .matches("verified[index]")
                .count(),
            1,
            "only the json arm may be skipped: string_set and delete are exact"
        );
        assert_eq!(
            CHECKPOINT_AUTHORITATIVE_LUA
                .matches("verified[slot] = true")
                .count(),
            1,
            "the list is indices, one at a time, never a blanket flag"
        );
        for script in [CHECKPOINT_AUTHORITATIVE_LUA, FINALIZE_AUTHORITATIVE_LUA] {
            for call in ["cjson.decode", "cjson.encode"] {
                assert!(
                    !script.contains(call),
                    "no authoritative script may {call} a document to compare it"
                );
            }
        }
        assert!(
            !FINALIZE_AUTHORITATIVE_LUA.contains("verified"),
            "finalize re-reads its own write inside one EVAL and has nothing to verify"
        );
    }

    /// The index resolution both call sites start from.
    ///
    /// Checkpoint needs the raw index before the plan can be consulted, because
    /// what it does next depends on the *kind* of write the index names — a
    /// `json_set` may be re-verifiable, the exact arms never are.
    #[test]
    fn a_readback_mismatch_index_is_read_before_it_is_resolved() {
        assert_eq!(readback_mismatch_index("READBACK_MISMATCH:1"), Some(1));
        assert_eq!(readback_mismatch_index("READBACK_MISMATCH:42"), Some(42));
        // Zero is not a replay index; the resolution below rejects it. Reading
        // it is still unambiguous.
        assert_eq!(readback_mismatch_index("READBACK_MISMATCH:0"), Some(0));
        for code in [
            "READBACK_MISMATCH",
            "READBACK_MISMATCH:",
            "READBACK_MISMATCH:-1",
            "READBACK_MISMATCH:two",
            "FINALIZED_RENORMALISED:1",
            "CHECKPOINTED",
        ] {
            assert_eq!(
                readback_mismatch_index(code),
                None,
                "{code} names no replay index"
            );
        }
    }

    /// The relaxation is one arm wide.
    ///
    /// Only finalize's `json_set` readback observes; its `string_set` and
    /// `delete` arms are byte-exact (`GET` after `SET`, `EXISTS` after `DEL`)
    /// and still refuse, and checkpoint — the readback with a real clobber to
    /// catch, because other writers have had time to touch its targets — still
    /// refuses on all three. No live server can prove this: finalize writes and
    /// re-reads inside one script, so there is no seam to interpose a defeated
    /// `SET` through. The script text is the witness.
    #[test]
    fn only_the_finalize_json_readback_arm_was_relaxed() {
        assert_eq!(
            FINALIZE_AUTHORITATIVE_LUA
                .matches("return 'READBACK_MISMATCH:'")
                .count(),
            2,
            "finalize keeps exactly the string_set and delete refusals"
        );
        assert!(
            FINALIZE_AUTHORITATIVE_LUA.contains("return 'FINALIZED_RENORMALISED:'"),
            "finalize must report the observation it recorded"
        );
        assert_eq!(
            CHECKPOINT_AUTHORITATIVE_LUA
                .matches("return 'READBACK_MISMATCH:'")
                .count(),
            3,
            "checkpoint's three arms all still refuse"
        );
        assert!(
            !CHECKPOINT_AUTHORITATIVE_LUA.contains("FINALIZED_RENORMALISED"),
            "the observation belongs to finalize alone"
        );
    }

    /// P2-CORE-14: `RedisStore::token_touch` must perform an atomic CAS update
    /// that refuses to recreate a deleted or expired `token:{hash}` key (`XX`)
    /// and never uses `cjson` on `TokenRecord` timestamps.
    #[test]
    fn token_touch_cas_script_is_atomic_and_never_resurrects() {
        assert!(
            TOKEN_TOUCH_CAS_LUA.contains("if not cur then\n  return 0"),
            "missing key must return 0 without creating a record"
        );
        assert!(
            TOKEN_TOUCH_CAS_LUA.contains("if cur ~= ARGV[1] then\n  return -1"),
            "concurrently modified key must signal CAS retry"
        );
        assert!(
            TOKEN_TOUCH_CAS_LUA
                .contains("redis.call('SET', KEYS[1], ARGV[2], 'EXAT', ARGV[3], 'XX')"),
            "SET must require XX so a deleted token can never be resurrected"
        );
        assert!(
            !TOKEN_TOUCH_CAS_LUA.contains("cjson"),
            "JSON decoding/encoding stays in Rust serde_json"
        );
    }

    /// P2-CORE-23: `restore_authoritative.lua` must enforce the scope's
    /// `minimum_accepted_epoch` watermark (`KEYS[9]` vs `ARGV[8]`) before
    /// inspecting or mutating any retained/quarantine keys.
    #[test]
    fn restore_authoritative_lua_enforces_minimum_epoch_before_mutation() {
        let check_pos = RESTORE_AUTHORITATIVE_LUA
            .find("if decimal_less(ARGV[8], minimum_epoch) then\n  return 'EPOCH_RETIRED:' .. minimum_epoch")
            .expect("restore_authoritative.lua must reject epochs below minimum_epoch");
        assert!(
            RESTORE_AUTHORITATIVE_LUA.contains("key_type(KEYS[9])"),
            "restore_authoritative.lua must validate KEYS[9] type"
        );
        let first_write_pos = RESTORE_AUTHORITATIVE_LUA
            .find("redis.call('SET'")
            .into_iter()
            .chain(RESTORE_AUTHORITATIVE_LUA.find("redis.call('SADD'"))
            .chain(RESTORE_AUTHORITATIVE_LUA.find("redis.call('DEL'"))
            .min()
            .expect("restore script writes on restore");
        assert!(
            check_pos < first_write_pos,
            "minimum epoch check must precede all mutations in restore_authoritative.lua"
        );
    }

    #[tokio::test]
    async fn an_index_set_is_seeded_first_and_then_again_after_the_interval() {
        let client = Builder::default_centralized().build().unwrap();
        let seed = PrefixIndexSeed::new(&client);
        let began = std::time::Instant::now();
        assert!(seed.due(began), "nothing is trusted before the first scan");
        seed.seeded(began);
        assert!(!seed.due(began + PREFIX_INDEX_RESEED / 2));
        assert!(seed.due(began + PREFIX_INDEX_RESEED));
        seed.seeded(began + PREFIX_INDEX_RESEED);
        assert!(!seed.due(began + PREFIX_INDEX_RESEED));
        seed.forget();
        assert!(seed.due(began + PREFIX_INDEX_RESEED));
    }

    #[test]
    fn sha1_hex_matches_rfc3174_vectors_for_redis_evalsha() {
        assert_eq!(sha1_hex(b""), "da39a3ee5e6b4b0d3255bfef95601890afd80709");
        assert_eq!(sha1_hex(b"abc"), "a9993e364706816aba3e25717850c26c9cd0d89d");
        assert_eq!(
            sha1_hex(b"abcdbcdecdefdefgefghfghighijhijkijkljklmklmnlmnomnopnopq"),
            "84983e441c3bd26ebaae4aa1f95129e5e54670f1"
        );
        // Multi-block input (>64 bytes) matching real Lua scripts.
        assert_eq!(
            sha1_hex(&vec![b'a'; 1_000]),
            "291e9a6c66994949b57ba5e650361e98fc36b1ba"
        );
    }

    #[test]
    fn finalize_lua_distinguishes_resumed_from_fresh_finalization() {
        assert!(
            FINALIZE_AUTHORITATIVE_LUA.contains("return 'FINALIZED_RESUMED'"),
            "idempotent retry arm must return FINALIZED_RESUMED so Rust validates stored outbox"
        );
        assert!(
            FINALIZE_AUTHORITATIVE_LUA.ends_with("return 'FINALIZED'\n")
                || FINALIZE_AUTHORITATIVE_LUA.ends_with("return 'FINALIZED'"),
            "fresh finalization arm must return FINALIZED"
        );
    }
}
