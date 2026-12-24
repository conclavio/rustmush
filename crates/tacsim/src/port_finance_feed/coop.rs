//! The `coop` and `coop_offer` sections of `port.finance`: the reader's First Captain statement, and
//! what the Co-op offers to one who signs now.

use mush_core::{HookReadContext, ObjId, World};
use mush_economy::{Account, Amount};
use mush_org::PrincipalId;
use serde_json::{Value, json};

use crate::definitions::logistics::MASS_KG;
use crate::port::board::money;
use crate::port::coop::{
    Books, Enrolment, EnrolmentStatus, account_books, enrol_answer, free_hulls, offer_of,
    office_of, programme_port, share_words, titled_to,
};
use crate::port::credit::own_account;
use crate::port::recall;
use crate::port_feed_wire::{gate_json, merged, port_of_entry};
use crate::store::TacsimStore;

fn enrolment_status_label(status: EnrolmentStatus) -> &'static str {
    match status {
        EnrolmentStatus::Active => "active",
        EnrolmentStatus::BuyoutPending => "buyout_pending",
        EnrolmentStatus::Graduated => "graduated",
        EnrolmentStatus::Revoked => "revoked",
    }
}

/// What the pilot still has to save for the buyout (B-499). `None` when there is nothing to save
/// for, because it is filed or done or the charter is not in force, and when the account that would
/// pay does not read.
fn buyout_gap_minor(w: &World, actor: ObjId, enrolment: &Enrolment, in_force: bool) -> Option<i64> {
    let available = own_account(w, actor)
        .filter(|account| account.id.0 == enrolment.credit_account)
        .and_then(Account::available)?;
    in_force.then(|| {
        enrolment
            .buyout_minor
            .saturating_sub(available.minor())
            .max(0)
    })
}

/// What the pilot leaves aboard when they hand her back. Her hold is somebody else's once the charter
/// is over, so there is nothing to tell then.
fn release_forfeits_json(ctx: &HookReadContext<'_>, enrolment: &Enrolment) -> Value {
    let (reaction_mass, crew_days) = recall::consumables(ctx, enrolment);
    json!({ "reaction_mass_t": reaction_mass, "crew_days": crew_days })
}

fn build_coop_json(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    actor: ObjId,
    enrolment: &Enrolment,
) -> Value {
    let in_force = recall::live(w, enrolment);
    let buyout_gap_minor = buyout_gap_minor(w, actor, enrolment, in_force);
    let forfeits = ctx.filter(|_| in_force);
    let buy_out = crate::port::buyout::buyout_answer(w, actor);
    let release = ctx.map(|ctx| recall::plan_release(ctx, actor).map(drop));
    let coop = json!({
        "record_unreadable": false,
        "status": enrolment_status_label(enrolment.status),
        "in_force": in_force,
        "title_is_own": titled_to(w, enrolment.hull, &PrincipalId::Object(actor)),
        "hull_id": enrolment.hull.to_string(),
        "hull_name": enrolment.name.as_str(),
        "mark": enrolment.mark.as_str(),
        "lease_contract_id": enrolment.lease,
        "vault_id": enrolment.vault,
        "credit_account_id": enrolment.credit_account,
        "stake_minor": enrolment.stake_minor,
        "stake_text": money(w, Amount::from_minor(enrolment.stake_minor)),
        "share_permille": enrolment.share_permille,
        "share_words": share_words(enrolment.share_permille),
        "buyout_minor": enrolment.buyout_minor,
        "buyout_text": money(w, Amount::from_minor(enrolment.buyout_minor)),
        "buyout_gap_minor": buyout_gap_minor,
        "buyout_gap_text": buyout_gap_minor.map(|gap| money(w, Amount::from_minor(gap))),
        "sales": enrolment.sales,
        "margin_minor": enrolment.margin_minor,
        "margin_text": money(w, Amount::from_minor(enrolment.margin_minor)),
        "shares_minor": enrolment.shares_minor,
        "shares_text": money(w, Amount::from_minor(enrolment.shares_minor)),
        "enrolled_utc": enrolment.enrolled_at,
        "leased_utc": enrolment.leased_at,
        "buyout_contract_id": enrolment.buyout,
        "ended_utc": enrolment.ended_at,
        "release_forfeits": forfeits.map(|ctx| release_forfeits_json(ctx, enrolment)),
    });
    let coop = merged(coop, gate_json("buy_out", Some(buy_out)));
    let coop = merged(coop, gate_json("release", release));
    merged(coop, port_of_entry(w, Some(&enrolment.entry)))
}

/// The `coop` section.
pub(super) fn build_coop_section(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    store: &TacsimStore,
    actor: ObjId,
) -> Value {
    // The reader's own enrolment, or that the account's books do not read, which `+coop` says
    // too. Never another character's enrolment on the account.
    let own = store.enrolment_of(actor);
    match (own, account_books(w, actor, own)) {
        (Some(enrolment), _) => build_coop_json(ctx, w, actor, enrolment),
        (None, Books::Unreadable) => json!({ "record_unreadable": true }),
        (None, Books::Absent | Books::Present(_)) => Value::Null,
    }
}

/// The `coop_offer` section: what `+coop` tells anybody of its terms, and whether the reader may sign.
/// Null where the program is not open.
pub(super) fn build_coop_offer_section(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    store: &TacsimStore,
    actor: ObjId,
) -> Value {
    let Some(port) = programme_port(w) else {
        return Value::Null;
    };
    let Some(offer) = offer_of(w, port.programme) else {
        return Value::Null;
    };
    let free = free_hulls(w, &port);
    let next = free.first();
    let next = next.and_then(|row| crate::port::ship::hull_view(w, ObjId(row.hull)));
    let cargo_limit_kg = next.as_ref().and_then(|view| {
        let mut holds = view.logistics.stowage.iter();
        let (_, hold) = holds.find(|(id, _)| id.as_str() == "cargo")?;
        let mut limits = hold.limits.iter();
        let (_, limit) = limits.find(|(measure, _)| measure.as_str() == MASS_KG)?;
        Some(*limit)
    });
    // The Co-op stakes an account once, whichever of its characters signed.
    let pays_stake = match account_books(w, actor, store.enrolment_of(actor)) {
        Books::Absent => Some(true),
        Books::Present(_) => Some(false),
        Books::Unreadable => None,
    };
    let (_, office_name, _) = office_of(w, &port);
    let dormancy = recall::dormancy_span(w, port.programme.dormancy_real_days);
    let terms = json!({
        "office_name": office_name,
        "stake_minor": offer.stake_minor,
        "stake_text": money(w, Amount::from_minor(offer.stake_minor)),
        "pays_stake": pays_stake,
        "share_permille": offer.share_permille,
        "share_words": share_words(offer.share_permille),
        "buyout_minor": offer.buyout_minor,
        "buyout_text": money(w, Amount::from_minor(offer.buyout_minor)),
        "dormancy_utc_secs": dormancy,
        "free_ship_count": free.len(),
        "ship_count": port.programme.pool,
        "ship_class": next.as_ref().map(|view| view.class_word()),
        "cargo_limit_kg": cargo_limit_kg,
    });
    let answer = ctx.map(|ctx| enrol_answer(ctx, actor));
    let terms = merged(terms, gate_json("enroll", answer));
    merged(terms, port_of_entry(w, Some(&port.entry)))
}

#[cfg(test)]
mod tests {
    use super::*;
    use mush_core::{AccountId as GatewayAccountId, CanonicalId};

    use crate::port::coop::ENROLMENT_SCHEMA;
    use crate::port_feed_wire::Sections;
    use crate::port_feed_wire::test_rig::{name_faults, pull, wired_world};
    use crate::port_finance_feed::tests::{TestResult, enabled_world, own_reader};
    use crate::port_finance_feed::{
        PORT_FINANCE_FEED, PortFinanceParams, build_port_finance_frame,
    };

    #[test]
    fn isolates_coop_enrolment_by_actor() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");

        let acct_id = GatewayAccountId::mint("alice", 1_000)?;
        let enrolment = Enrolment {
            schema: ENROLMENT_SCHEMA,
            account: acct_id,
            pilot: alice,
            programme: CanonicalId::new("coop.first_captain")?,
            pack: CanonicalId::new("tacsim.lane.ceres_phobos")?,
            entry: CanonicalId::new("ceres_port")?,
            hull: ObjId(901),
            mark: "FPC-D-0401".to_owned(),
            laid_up_name: "Slack Water".to_owned(),
            name: "Salt Moth".to_owned(),
            lease: 55,
            vault: 66,
            credit_account: 77,
            stake_minor: 2_500_000,
            share_permille: 250,
            buyout_minor: 12_000_000,
            enrolled_at: 1_000,
            status: EnrolmentStatus::Active,
            leased_at: 1_000,
            buyout: None,
            ended_at: None,
            ended: None,
            sales: 4,
            margin_minor: 800_000,
            shares_minor: 200_000,
        };

        if let Some(store) = tw.world_mut().module_state_mut::<TacsimStore>() {
            store.enrolments.insert(acct_id, enrolment);
        }

        let w = &tw.engine().world;
        let coop = PortFinanceParams {
            sections: Sections::default().or_all(&["coop"]),
            ..Default::default()
        };
        let alice_frame = build_port_finance_frame(None, w, own_reader(w, alice)?, &coop, None);
        check_eq!(alice_frame["enabled"], json!(true));
        check_eq!(alice_frame["history_window_periods"], json!(24));
        check_eq!(alice_frame["coop"]["status"], json!("active"));
        // **B-532**: the lease decides, and it is not there.
        check_eq!(alice_frame["coop"]["in_force"], json!(false));
        check_eq!(alice_frame["coop"]["hull_name"], json!("Salt Moth"));
        check_eq!(alice_frame["coop"]["share_words"], json!("a quarter"));
        check_eq!(alice_frame["coop"]["buyout_minor"], json!(12_000_000));
        // No account and no lease in force, so nobody can say what is missing (B-499).
        check_eq!(alice_frame["coop"]["buyout_gap_minor"], Value::Null);
        check_eq!(alice_frame["coop"]["buyout_gap_text"], Value::Null);
        check_eq!(alice_frame["coop"]["sales"], json!(4));
        check_eq!(alice_frame["coop"]["shares_minor"], json!(200_000));

        check_eq!(alice_frame["coop"]["port"], json!("ceres_port"));
        check_eq!(alice_frame["coop"]["enrolled_utc"], json!(1_000));
        check_eq!(name_faults(&alice_frame), Vec::<String>::new());

        // Bob must never see Alice's enrollment.
        let bob_frame = build_port_finance_frame(None, w, own_reader(w, bob)?, &coop, None);
        check_eq!(bob_frame.get("coop"), Some(&Value::Null));
        Ok(())
    }

    /// Alice's characters are one account's, and nobody else has one.
    #[derive(Debug)]
    struct Accounts(Vec<ObjId>, GatewayAccountId);

    impl mush_core::AccountIdentity for Accounts {
        fn account_of(&self, character: ObjId) -> Option<GatewayAccountId> {
            self.0.contains(&character).then_some(self.1)
        }
    }

    /// **B-552**: books that do not read are not "never enrolled", which would have the account sign
    /// up again. Only that account's characters are told.
    #[test]
    fn coop_books_that_do_not_read_say_so_to_their_own_account() -> TestResult {
        let mut tw = wired_world();
        let alice = tw.spawn_player("Alice");
        let alt = tw.spawn_player("Alt");
        let bob = tw.spawn_player("Bob");
        let account = GatewayAccountId::mint("alice", 1_000)?;
        let oracle = Accounts(vec![alice, alt], account);
        *tw.world_mut()
            .module_state_mut::<mush_sim::AccountOracle>()
            .ok_or("the oracle's slot")? =
            mush_sim::AccountOracle::new(std::sync::Arc::new(oracle));
        let coop = |tw: &mut mush_testkit::TestWorld, reader| {
            pull(tw, reader, PORT_FINANCE_FEED, json!({})).map(|frame| frame["coop"].clone())
        };
        check_eq!(coop(&mut tw, alice), Some(Value::Null));
        tw.world_mut()
            .module_state_mut::<TacsimStore>()
            .ok_or("the store")?
            .enrolment_keys
            .insert(crate::port::coop::enrolment_key(account));
        for (reader, told) in [
            (alice, json!({ "record_unreadable": true })),
            (alt, json!({ "record_unreadable": true })),
            (bob, Value::Null),
        ] {
            check_eq!(coop(&mut tw, reader), Some(told));
        }
        Ok(())
    }
}
