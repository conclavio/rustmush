//! **Structured port finance, credit, co-op, contracts, price history & order-book depth feed**
//! (`port.finance`).
//!
//! Pull-only panel feed for graphical and TUI clients (Web, Unity URP, SSH TUI),
//! served exclusively over authenticated `PanelSubscribe` queries so clients can
//! render personal & authorized org credit accounts, Co-op First Captain
//! statements/buyout progress, live obligations/debts, active contracts, 24-week
//! market price history series, and venue order-book depth tiers without
//! regex-scraping prose from `+credit`, `+coop`, `+debt`, `+market/history`, or
//! `+market/depth`.
//!
//! Does not end in any auto-subscribed suffix (`.vitals`, `.view`, `.unit`,
//! `.sheet`, `.roll`, `.chart`, `.map`, `.market`), so existing clients ignore
//! it until they explicitly query `port.finance`.

mod accounts;
mod approvals;
mod assets;
mod changes;
mod contracts;
mod coop;
mod credit;
mod holds;
mod lots;
mod market_history;
mod my_listings;
mod my_orders;
mod my_sales;
mod obligations;
mod order_depth;
mod vaults;

use std::sync::Arc;

use mush_core::module::{ModError, Registrar};
use mush_core::{CanonicalId, HookReadContext, ObjId, QueryHandler, World};
use mush_economy::CatalogRef;
use mush_market::{HISTORY_PERIODS, MarketStore, PERIOD_IC_SECS};
use mush_org::PrincipalId;
use mush_proto::{OutputEvent, RichText};
use serde::Deserialize;
use serde_json::{Value, json};

use self::accounts::build_accounts_json;
use self::approvals::build_approvals_json;
use self::assets::build_assets_json;
pub use self::changes::FinanceWatch;
pub(crate) use self::changes::{coop_changed, goods_changed, ship_lost_or_found};
use self::contracts::build_contracts_json;
use self::coop::{build_coop_offer_section, build_coop_section};
use self::credit::build_credit_section;
use self::holds::build_holds_json;
use self::lots::build_lots_json;
use self::market_history::build_market_history_json;
use self::my_listings::build_my_listings_json;
use self::my_orders::build_my_orders_json;
pub(crate) use self::my_orders::open_quotes;
use self::my_sales::build_my_sales_json;
use self::obligations::build_obligations_json;
use self::order_depth::build_order_depth_json;
use self::vaults::build_vaults_json;
use crate::port_feed_wire::{
    Reader, Sections, decode_closed_params, disabled_frame, enabled_store, hides_org, merged,
    open_port_frame, organization_name, panel_reply,
};
use crate::store::TacsimStore;

/// Pulled panel feed returning live credit accounts, assets, vaults and the lots in them, Co-op statement, obligations, contracts, the
/// reader's own listings, orders and sales, 24-week price history, and venue order-book depth.
pub const PORT_FINANCE_FEED: &str = "port.finance";

/// Schema version for `port.finance`.
pub const PORT_FINANCE_SCHEMA_VERSION: u32 = 1;

/// The sections a client may ask for by name.
pub(crate) const SECTIONS: [&str; 16] = [
    "credit",
    "accounts",
    "approvals",
    "holds",
    "assets",
    "vaults",
    "lots",
    "coop",
    "coop_offer",
    "obligations",
    "contracts",
    "my_listings",
    "my_orders",
    "my_sales",
    "market_history",
    "order_depth",
];
/// Maximum goods in the price history, and in the order book. Twice what the largest shipped port
/// prices, so that no port has goods a client cannot learn of (B-491).
const MAX_GOODS: usize = 64;
/// Maximum UTF-8 bytes in the optional `good` query filter.
const MAX_GOOD_QUERY_BYTES: usize = 64;

#[derive(Debug, Default, Deserialize)]
#[serde(deny_unknown_fields)]
struct PortFinanceParams {
    #[serde(default)]
    good: Option<String>,
    #[serde(default)]
    include_closed_accounts: Option<bool>,
    #[serde(default)]
    include_terminal_contracts: Option<bool>,
    #[serde(default)]
    include_every_organization: Option<bool>,
    #[serde(default)]
    sections: Sections,
}

/// Register the `port.finance` pulled panel feed and query handler.
///
/// # Errors
///
/// [`ModError`] if the feed or query handler name is already taken.
pub fn register(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    changes::register(reg)?;
    drop(reg.panel_feed(PORT_FINANCE_FEED)?);
    reg.query_handler(PORT_FINANCE_FEED, Arc::new(PortFinanceQuery))?;
    Ok(())
}

struct PortFinanceQuery;

fn validate_good_filter(raw: Option<String>, err_msg: &str) -> Result<Option<String>, RichText> {
    let Some(s) = raw else {
        return Ok(None);
    };
    let trimmed = s.trim();
    if trimmed.is_empty() || s.len() > MAX_GOOD_QUERY_BYTES || s.chars().any(char::is_control) {
        return Err(RichText::plain(err_msg));
    }
    Ok(Some(trimmed.to_owned()))
}

/// **The good that `word` names** (B-534): as the commands take it, `tacsim:metals`, or by its code
/// alone, as the rows here have it. `None` for one that the market's catalog does not have.
fn good_named(w: &World, word: &str) -> Option<CatalogRef> {
    let mut goods = w.module_state::<MarketStore>()?.entries();
    goods
        .find(|entry| match word.split_once(':') {
            Some((ruleset, code)) => entry.catalog.ruleset == ruleset && entry.catalog.code == code,
            None => entry.catalog.code == word,
        })
        .map(|entry| entry.catalog.clone())
}

fn answer(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    actor: ObjId,
    params: &Value,
) -> Result<OutputEvent, RichText> {
    const BAD_QUERY: &str = "Invalid port finance query.";
    let mut parsed: PortFinanceParams = decode_closed_params(w, actor, params, BAD_QUERY)?;
    parsed.sections.check(&SECTIONS, BAD_QUERY)?;
    let word = validate_good_filter(parsed.good.take(), BAD_QUERY)?;
    let good = match word.filter(|_| enabled_store(w).is_some()) {
        Some(word) => Some(good_named(w, &word).ok_or_else(|| RichText::plain(BAD_QUERY))?),
        None => None,
    };
    let reader = Reader::of(w, actor, parsed.include_every_organization, BAD_QUERY)?;
    let data = build_port_finance_frame(ctx, w, reader, &parsed, good.as_ref());
    panel_reply(
        PORT_FINANCE_FEED,
        params,
        data,
        "Port finance payload too large.",
    )
}

impl QueryHandler for PortFinanceQuery {
    fn query(&self, w: &World, actor: ObjId, params: &Value) -> Result<OutputEvent, RichText> {
        answer(None, w, actor, params)
    }

    fn query_with_context(
        &self,
        context: &HookReadContext<'_>,
        actor: ObjId,
        params: &Value,
    ) -> Result<OutputEvent, RichText> {
        answer(Some(context), context.world(), actor, params)
    }
}

fn good_label(store: &TacsimStore, code: &str) -> String {
    store
        .goods()
        .and_then(|g| CanonicalId::new(code).ok().and_then(|cid| g.good(&cid)))
        .map_or_else(|| code.to_owned(), |row| row.label.clone())
}

/// **Whose business a row is** (B-496): the reader's own, or that of the organization they act for,
/// by its own name, which `@contract/show` gives them.
fn whose_json(w: &World, party: &PrincipalId) -> Value {
    let organization = match party {
        PrincipalId::Organization(id) => Some(*id),
        PrincipalId::Object(_) | PrincipalId::System(_) => None,
    };
    let name = organization.map(|id| organization_name(w, id));
    json!({
        "is_personal": matches!(party, PrincipalId::Object(_)),
        "organization_id": organization.map(|id| id.0),
        "organization_name": name,
    })
}

/// [`whose_json`] where `party` can be somebody that `reader` does not act for: one who only signs for an
/// account. It may be another person's, and an organization's that is hidden from them has no name.
fn known_whose_json(w: &World, reader: ObjId, party: &PrincipalId) -> Value {
    let whose = if hides_org(w, reader, party) {
        json!({ "organization_id": Value::Null, "organization_name": Value::Null })
    } else {
        whose_json(w, party)
    };
    let is_personal = *party == PrincipalId::Object(reader);
    merged(whose, json!({ "is_personal": is_personal }))
}

/// Build the structured `port.finance` keyframe JSON for `actor`.
#[must_use]
fn build_port_finance_frame(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    reader: Reader,
    params: &PortFinanceParams,
    good: Option<&CatalogRef>,
) -> Value {
    let actor = reader.actor;
    let Some(store) = enabled_store(w) else {
        return disabled_frame(PORT_FINANCE_FEED, PORT_FINANCE_SCHEMA_VERSION);
    };
    let (mut frame, venue) = open_port_frame(
        w,
        actor,
        PORT_FINANCE_FEED,
        PORT_FINANCE_SCHEMA_VERSION,
        &params.sections,
    );
    frame.put("history_window_periods", json!(HISTORY_PERIODS));
    frame.put("history_period_ic_secs", json!(PERIOD_IC_SECS));

    frame.section("credit", || build_credit_section(w, actor));
    frame.section("accounts", || {
        build_accounts_json(w, reader, params.include_closed_accounts.unwrap_or(false))
    });
    frame.section("approvals", || build_approvals_json(w, reader));
    frame.section("holds", || build_holds_json(w, reader));
    frame.section("assets", || build_assets_json(ctx, w, reader));
    frame.section("vaults", || build_vaults_json(ctx, w, reader));
    frame.section("lots", || build_lots_json(ctx, w, store, reader));
    frame.section("coop", || build_coop_section(ctx, w, store, actor));
    frame.section("coop_offer", || {
        build_coop_offer_section(ctx, w, store, actor)
    });
    frame.section("obligations", || build_obligations_json(w, reader));
    frame.section("contracts", || {
        build_contracts_json(
            w,
            reader,
            params.include_terminal_contracts.unwrap_or(false),
        )
    });
    frame.section("my_listings", || build_my_listings_json(w, store, reader));
    frame.section("my_orders", || build_my_orders_json(w, store, actor));
    frame.section("my_sales", || build_my_sales_json(ctx, w, store, actor));
    frame.section("market_history", || {
        build_market_history_json(w, store, venue.as_ref(), good)
    });
    frame.section("order_depth", || {
        build_order_depth_json(w, store, venue.as_ref(), good)
    });
    frame.finish()
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::collections::BTreeSet;

    use mush_core::{Flags, ObjKind};
    use mush_economy::{
        Account, AccountId, Amount, ContractState, EconomicContract, EconomicVisibility, Obligation,
    };
    use mush_proto::PanelFrameKind;
    use smol_str::SmolStr;

    use crate::port_feed_wire::test_rig::{pull, rows, wired_world};
    use crate::port_finance_feed::accounts::MAX_ACCOUNTS;
    use crate::port_finance_feed::accounts::tests::account_of;
    use crate::port_finance_feed::contracts::MAX_CONTRACTS;
    use crate::port_finance_feed::contracts::tests::contract_of;
    use crate::port_finance_feed::obligations::MAX_OBLIGATIONS;
    use crate::port_finance_feed::obligations::tests::debt_of;

    pub(crate) type TestResult = Result<(), Box<dyn std::error::Error>>;

    pub(crate) fn enabled_world() -> mush_testkit::TestWorld {
        let cfg = crate::config::TacsimConfig {
            enabled: true,
            ..Default::default()
        };
        mush_testkit::TestWorld::with_modules(vec![Box::new(crate::TacsimRuleset::with_config(
            cfg,
        ))])
    }

    /// The reader of their own business.
    pub(crate) fn own_reader(w: &World, actor: ObjId) -> Result<Reader, &'static str> {
        Reader::of(w, actor, None, "no").map_err(|_| "a reader")
    }

    #[test]
    fn disabled_world_returns_enabled_false_schema_v1() -> TestResult {
        let mut tw = mush_testkit::TestWorld::new();
        let alice = tw.spawn_player("Alice");
        let w = &tw.engine().world;
        let handler = PortFinanceQuery;
        let Ok(OutputEvent::Panel { feed, kind, data }) = handler.query(w, alice, &json!({}))
        else {
            return crate::test_checks::failed("expected Panel output event");
        };
        check_eq!(feed.as_str(), PORT_FINANCE_FEED);
        check_eq!(kind, PanelFrameKind::Keyframe);
        check_eq!(data["schema"]["id"], json!(PORT_FINANCE_FEED));
        check_eq!(
            data["schema"]["version"],
            json!(PORT_FINANCE_SCHEMA_VERSION)
        );
        check_eq!(data["enabled"], json!(false));
        Ok(())
    }

    #[test]
    fn rejects_unknown_params_bad_good_filters_and_non_players() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let thing = tw
            .world_mut()
            .create(ObjKind::Thing, "Ledger", ObjId(1), None)?;
        let going_player = tw.spawn_player("GoingPlayer");
        if let Some(obj) = tw.world_mut().get_mut(going_player) {
            obj.flags.insert(Flags::GOING);
        }
        let w = &tw.engine().world;
        let handler = PortFinanceQuery;

        for bad in [
            json!({ "extra": 1 }),
            json!({ "good": "" }),
            json!({ "good": "metals\n" }),
            json!({ "good": "a".repeat(80) }),
            // This world's market knows no good at all (B-534).
            json!({ "good": "metals" }),
        ] {
            check!(handler.query(w, alice, &bad).is_err());
        }
        check!(handler.query(w, thing, &json!({})).is_err());
        check!(handler.query(w, going_player, &json!({})).is_err());
        check!(handler.query(w, alice, &Value::Null).is_ok());
        check!(
            handler
                .query(w, alice, &json!({ "include_terminal_contracts": true }))
                .is_ok()
        );
        Ok(())
    }

    /// **B-491**: no shipped port prices more goods than the lists carry.
    #[test]
    fn the_goods_caps_are_above_the_largest_shipped_port() -> TestResult {
        fn goods(v: &Value, into: &mut BTreeSet<String>) {
            match v {
                Value::Array(items) => items.iter().for_each(|item| goods(item, into)),
                Value::Object(fields) => {
                    into.extend(
                        fields
                            .get("good")
                            .and_then(Value::as_str)
                            .map(str::to_owned),
                    );
                    fields.values().for_each(|field| goods(field, into));
                }
                _ => {}
            }
        }
        let lane: Value = serde_json::from_str(crate::definitions::content::LANE_JSON)?;
        let entries = lane["entries"].as_object().ok_or("the lane's entries")?;
        let largest = entries
            .values()
            .filter(|entry| entry["kind"] == "port")
            .map(|entry| {
                let mut found = BTreeSet::new();
                goods(entry, &mut found);
                found.len()
            })
            .max()
            .unwrap_or(0);
        check!(largest >= 29, "Stickney prices 29 goods, not {largest}");
        check!(largest < MAX_GOODS, "{largest} goods against {MAX_GOODS}");
        Ok(())
    }

    pub(crate) const GUILD: PrincipalId = PrincipalId::Organization(mush_org::OrgId(7));

    /// Each list of the reader's business has its cap. **B-533**: a contract of staff's visibility is
    /// in its parties' lists, as `@contract/show` has it, and in no count of anybody else's. The
    /// economy's records are loaded as at a boot and read through the engine.
    #[test]
    fn business_lists_are_cut_at_their_caps_and_a_party_reads_a_staff_contract() -> TestResult {
        let mut tw = wired_world();
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");
        let own = PrincipalId::Object(alice);
        let staff = PrincipalId::Object(ObjId(1));
        let (mut accounts, mut debts, mut jobs) = (Vec::new(), Vec::new(), Vec::new());
        for id in 1_001..=1_050 {
            accounts.push(account_of(id, own.clone())?);
            debts.push(Obligation {
                debit_account: AccountId(1_001),
                credit_account: AccountId(1_002),
                ..debt_of(id, own.clone())
            });
            jobs.push(contract_of(id, own.clone(), ContractState::Active));
        }
        for (id, party) in [(1_051, own), (1_052, staff)] {
            let mut secret = contract_of(id, party, ContractState::Active);
            secret.name = SmolStr::new("an inquiry");
            secret.consent.visibility = EconomicVisibility::Staff;
            jobs.push(secret);
        }
        load_economy(&mut tw, &accounts, &debts, &jobs)?;

        let mut pull = |who| pull(&mut tw, who, PORT_FINANCE_FEED, json!({})).ok_or("answers");
        let frame = pull(alice)?;
        for (name, cap, total) in [
            ("accounts", MAX_ACCOUNTS, 50),
            ("obligations", MAX_OBLIGATIONS, 50),
            ("contracts", MAX_CONTRACTS, 51),
        ] {
            let list = &frame[name];
            check_eq!((name, rows(list)?.len()), (name, cap));
            check_eq!((name, &list["total"]), (name, &json!(total)));
            check_eq!((name, &list["truncated"]), (name, &json!(true)));
        }
        let inquiry = &frame["contracts"]["rows"][0];
        check_eq!(inquiry["name"], json!("an inquiry"));
        check_eq!(inquiry["visibility"], json!("staff"));
        let stranger = pull(bob)?;
        check!(!stranger.to_string().contains("an inquiry"), "{stranger}");
        for name in ["accounts", "obligations", "contracts"] {
            check_eq!((name, &stranger[name]["total"]), (name, &json!(0)));
        }
        let staffs = pull(ObjId(1))?;
        check_eq!(staffs["contracts"]["rows"][0]["name"], json!("an inquiry"));
        Ok(())
    }

    /// The business of an organization is found for each of those who may follow it and for nobody
    /// else, and a row that is theirs twice over is there once. Whoever is named to sign for an
    /// account, an organization's or a person's, finds it while a request waits for them.
    #[test]
    fn an_officer_and_a_signer_find_the_business_of_an_organization_once() -> TestResult {
        let mut tw = wired_world();
        let [officer, signer, stranger] =
            ["Officer", "Signer", "Stranger"].map(|name| tw.spawn_player(name));
        let mut run = |line: &str| drop(tw.run(ObjId(1), line));
        run("@org/create Guild");
        run("@org/status Guild=active hidden=yes");
        for power in ["post", "view"] {
            run(&format!(
                "@org/grant #{}=Guild economy.account.{power}",
                officer.0
            ));
        }
        let guild = tw
            .world()
            .module_state::<mush_org::OrgStore>()
            .and_then(|orgs| orgs.state().orgs().find(|org| org.name == "Guild"))
            .ok_or("the guild")?;
        let (org, scope) = (PrincipalId::Organization(guild.id), guild.root_scope);
        let own = PrincipalId::Object(officer);
        let between = |id: u64, parties: Vec<PrincipalId>| {
            let mut job = contract_of(id, parties[0].clone(), ContractState::Active);
            job.consent.parties = parties;
            job.consent_hash = mush_economy::consent_hash(&job.issuer, &job.consent);
            job
        };
        let contracts = [
            between(1_001, vec![own.clone(), org.clone()]),
            between(1_002, vec![org.clone()]),
            between(1_003, vec![PrincipalId::Object(signer)]),
        ];
        let debts = [
            Obligation {
                creditor: org.clone(),
                ..debt_of(1_001, own.clone())
            },
            debt_of(1_002, org.clone()),
            debt_of(1_003, PrincipalId::Object(signer)),
        ]
        .map(|debt| Obligation {
            debit_account: AccountId(1_001),
            credit_account: AccountId(1_002),
            ..debt
        });
        let mut treasury = account_of(1_001, org)?;
        treasury.scope = Some(scope);
        treasury.approval = Some(mush_economy::ApprovalRule {
            threshold: Amount::ZERO,
            policy: mush_org::ApprovalPolicy::NamedSet {
                approvals: 1,
                actors: [signer].into(),
            },
            window: None,
        });
        let mut purse = account_of(1_002, own)?;
        purse.approval = treasury.approval.clone();
        let mut docs = economy_docs(&[treasury, purse], &debts, &contracts)?;
        boot_economy(&mut tw, docs.clone())?;
        let request = mush_economy::ApprovalRequest {
            id: mush_economy::ApprovalRequestId(1),
            plan_hash: [7; 32],
            accounts: vec![AccountId(1_001)],
            requested_by: PrincipalId::Object(officer),
            approvals: Vec::new(),
            decisions: Vec::new(),
            created_at: 0,
            expires_at: i64::MAX,
            status: mush_economy::ApprovalStatus::Pending,
            revision: 1,
            debits: Vec::new(),
            payees: Vec::new(),
        };

        let ids = |tw: &mut mush_testkit::TestWorld,
                   who,
                   list: &str|
         -> Result<Vec<u64>, Box<dyn std::error::Error>> {
            let args = json!({ "sections": [list] });
            let frame = pull(tw, who, PORT_FINANCE_FEED, args).ok_or("answers")?;
            let mut ids: Vec<u64> = rows(&frame[list])?
                .iter()
                .filter_map(|row| row["id"].as_u64())
                .collect();
            ids.sort_unstable();
            Ok(ids)
        };
        for (who, list, told) in [
            (officer, "contracts", &[1_001, 1_002][..]),
            (officer, "obligations", &[1_001, 1_002]),
            (officer, "accounts", &[1_001, 1_002]),
            (signer, "contracts", &[1_003]),
            (signer, "obligations", &[1_003]),
            // Nothing waits for their signature yet.
            (signer, "accounts", &[]),
            (stranger, "contracts", &[]),
            (stranger, "obligations", &[]),
            (stranger, "accounts", &[]),
        ] {
            check_eq!(
                (who, list, &ids(&mut tw, who, list)?[..]),
                (who, list, told)
            );
        }
        let of_the_purse = mush_economy::ApprovalRequest {
            id: mush_economy::ApprovalRequestId(2),
            plan_hash: [8; 32],
            accounts: vec![AccountId(1_002)],
            ..request.clone()
        };
        for request in [request, of_the_purse] {
            let key = mush_economy::approval_key(request.id);
            docs.push((key, serde_json::to_value(&request)?));
        }
        boot_economy(&mut tw, docs)?;
        check_eq!(ids(&mut tw, signer, "accounts")?, [1_001, 1_002]);
        check_eq!(ids(&mut tw, officer, "accounts")?, [1_001, 1_002]);
        check_eq!(ids(&mut tw, stranger, "accounts")?, Vec::<u64>::new());
        // The guild is hidden: its officer reads its name, and one who only signs for it does not.
        for (who, list, name) in [
            (officer, "accounts", json!("Guild")),
            (signer, "accounts", Value::Null),
            (signer, "approvals", Value::Null),
        ] {
            let args = json!({ "sections": [list] });
            let frame = pull(&mut tw, who, PORT_FINANCE_FEED, args).ok_or("answers")?;
            let mut rows = rows(&frame[list])?.iter();
            let row = rows.find(|row| row["is_personal"] == false);
            let row = row.ok_or("the guild's")?;
            check_eq!((list, &row["organization_name"]), (list, &name));
            check_eq!(row["organization_id"].is_null(), name.is_null());
        }
        // Whom it was to pay was not kept when it was asked for.
        let asked = json!({ "sections": ["approvals"] });
        let frame = pull(&mut tw, signer, PORT_FINANCE_FEED, asked).ok_or("answers")?;
        let waiting = rows(&frame["approvals"])?;
        // The officer's purse is as little the signer's own as the guild's treasury.
        let own: Vec<&Value> = waiting.iter().map(|row| &row["is_personal"]).collect();
        check_eq!(own, [&json!(false); 2]);
        let row = &waiting[0];
        check_eq!(row["payees"], json!([]));
        check_eq!(row["accounts"][0]["amount_minor"], Value::Null);
        check_eq!(row["accounts"][0]["needed_count"], json!(1));
        Ok(())
    }

    /// Load the economy's records as at a boot.
    pub(crate) fn load_economy(
        tw: &mut mush_testkit::TestWorld,
        accounts: &[Account],
        debts: &[Obligation],
        contracts: &[EconomicContract],
    ) -> TestResult {
        boot_economy(tw, economy_docs(accounts, debts, contracts)?)
    }

    type Docs = Vec<(SmolStr, Value)>;

    /// The documents of those records.
    fn economy_docs(
        accounts: &[Account],
        debts: &[Obligation],
        contracts: &[EconomicContract],
    ) -> Result<Docs, serde_json::Error> {
        let mut kv = Docs::new();
        for account in accounts {
            let key = mush_economy::account_key(account.id);
            kv.push((key, serde_json::to_value(account)?));
        }
        for debt in debts {
            let key = mush_economy::obligation_doc_key(debt.id);
            kv.push((key, serde_json::to_value(debt)?));
        }
        for contract in contracts {
            let key = mush_economy::contract_key(contract.id);
            kv.push((key, serde_json::to_value(contract)?));
        }
        Ok(kv)
    }

    fn boot_economy(tw: &mut mush_testkit::TestWorld, kv: Docs) -> TestResult {
        let boot = mush_core::ModuleBootData {
            kv,
            ..Default::default()
        };
        let (mut out, mut fx) = (mush_core::Outbox::new(), mush_core::Effects::new());
        tw.engine_mut()
            .module_loaded(mush_economy::NS, boot, &mut out, &mut fx)?;
        Ok(())
    }

    /// **B-496**: business of an organization's says so, and by which.
    #[test]
    fn an_organizations_business_is_not_called_the_readers_own() -> TestResult {
        let mut tw = wired_world();
        let staff = ObjId(1);
        let own = PrincipalId::Object(staff);
        let debts = [(1, own.clone()), (2, GUILD)].map(|(id, debtor)| debt_of(id, debtor));
        let contracts = [(1, own.clone()), (2, GUILD)]
            .map(|(id, party)| contract_of(id, party, ContractState::Active));
        let accounts = [account_of(1, own.clone())?, account_of(2, own)?];
        load_economy(&mut tw, &accounts, &debts, &contracts)?;
        let every = json!({ "include_every_organization": true });
        let frame = pull(&mut tw, staff, PORT_FINANCE_FEED, every).ok_or("answers")?;
        for list in ["obligations", "contracts"] {
            let whose: Vec<Value> = rows(&frame[list])?
                .iter()
                .map(|row| {
                    let keys = ["id", "is_personal", "organization_id", "organization_name"];
                    json!(keys.map(|key| &row[key]))
                })
                .collect();
            let told = [
                json!([1, true, null, null]),
                json!([2, false, 7, "organization 7"]),
            ];
            check_eq!((list, whose), (list, told.to_vec()));
        }
        Ok(())
    }
}
