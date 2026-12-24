//! The `coop` section of `port.finance`: the reader's First Captain statement.

use mush_core::{ObjId, World};
use mush_economy::{Account, Amount};
use serde_json::{Value, json};

use crate::port::board::money;
use crate::port::coop::{Books, Enrolment, EnrolmentStatus, account_books, share_words};
use crate::port::credit::own_account;
use crate::port_feed_wire::{merged, port_of_entry};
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
fn buyout_gap_minor(w: &World, actor: ObjId, enrolment: &Enrolment) -> Option<i64> {
    let available = own_account(w, actor)
        .filter(|account| account.id.0 == enrolment.credit_account)
        .and_then(Account::available)?;
    crate::port::recall::live(w, enrolment).then(|| {
        enrolment
            .buyout_minor
            .saturating_sub(available.minor())
            .max(0)
    })
}

fn build_coop_json(w: &World, actor: ObjId, enrolment: &Enrolment) -> Value {
    let buyout_gap_minor = buyout_gap_minor(w, actor, enrolment);
    let coop = json!({
        "record_unreadable": false,
        "status": enrolment_status_label(enrolment.status),
        "in_force": crate::port::recall::live(w, enrolment),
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
    });
    merged(coop, port_of_entry(w, Some(&enrolment.entry)))
}

/// The `coop` section.
pub(super) fn build_coop_section(w: &World, store: &TacsimStore, actor: ObjId) -> Value {
    // The reader's own enrolment, or that the account's books do not read, which `+coop` says
    // too. Never another character's enrolment on the account.
    let own = store.enrolment_of(actor);
    match (own, account_books(w, actor, own)) {
        (Some(enrolment), _) => build_coop_json(w, actor, enrolment),
        (None, Books::Unreadable) => json!({ "record_unreadable": true }),
        (None, Books::Absent | Books::Present(_)) => Value::Null,
    }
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
        let alice_frame = build_port_finance_frame(w, own_reader(w, alice)?, &coop, None);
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
        let bob_frame = build_port_finance_frame(w, own_reader(w, bob)?, &coop, None);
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
