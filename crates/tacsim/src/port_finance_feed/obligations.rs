//! The `obligations` section of `port.finance`: live debts.

use std::cmp::Reverse;

use mush_core::{ObjId, World};
use mush_economy::{
    AccountId, EconomicClock, EconomicDeadline, EconomySnapshot, EconomyStore, Obligation,
    ObligationAct, ObligationCause, ObligationStatus,
};
use mush_org::PrincipalId;
use serde_json::{Value, json};

use super::whose_json;
use crate::port_feed_wire::{
    Reader, Share, capped, deadline_json, gate_json, merged, principal_json,
};
use crate::port_trade_feed::format_price;
use crate::surface::retrieval::{owed, payable};

/// Maximum obligations included in one frame.
pub(super) const MAX_OBLIGATIONS: usize = 48;

fn obligation_status_fields(status: &ObligationStatus) -> (&'static str, u8, Option<Value>) {
    match status {
        ObligationStatus::Active => ("active", 0, None),
        ObligationStatus::Grace { missed, deadline } => {
            ("grace", *missed, Some(deadline_json(*deadline)))
        }
        ObligationStatus::Delinquent => ("delinquent", 0, None),
        ObligationStatus::Suspended { .. } => ("suspended", 0, None),
        ObligationStatus::Satisfied => ("satisfied", 0, None),
        ObligationStatus::Cancelled => ("canceled", 0, None),
    }
}

/// An account number, when `actor` may view the account; `@obligation/list` prints "an account"
/// otherwise. Being a party to a debt gives no standing over the other side's account (B-497).
fn shown_account(w: &World, actor: ObjId, id: AccountId) -> Option<u64> {
    mush_economy::may_view_account(w, actor, id).then_some(id.0)
}

/// One debt as its reader stands to it.
struct DebtInView<'a> {
    share: Share,
    /// `debtor` or `creditor`: the side of `party`.
    role: &'static str,
    /// The reader, or the organization they act for.
    party: &'a PrincipalId,
    /// The other side.
    other: &'a PrincipalId,
    debt: &'a Obligation,
}

/// The reader's side of a debt and their share in it. Between two that are both theirs it is the
/// nearer one, and what is owed before what is due. `None` when the debt is not shown to them.
fn debt_in_view<'a>(w: &World, reader: Reader, debt: &'a Obligation) -> Option<DebtInView<'a>> {
    let side = |role, party: &'a PrincipalId, other: &'a PrincipalId| {
        reader.share(w, party).map(|share| DebtInView {
            share,
            role,
            party,
            other,
            debt,
        })
    };
    let owes = side("debtor", &debt.debtor, &debt.creditor);
    let due = side("creditor", &debt.creditor, &debt.debtor);
    owes.into_iter().chain(due).min_by_key(|side| side.share)
}

/// Whether nothing ever fell due under `o` or will: a charter's lease and a rig's carry a
/// placeholder rent, set to the end of the clock (B-495). A debt whose one payment was missed, or
/// fell due while it was suspended, has the same date and is still owed.
fn never_falls_due(o: &Obligation) -> bool {
    o.schedule.next_due == i64::MAX && o.missed_total == 0 && o.forgiven_total == 0
}

/// Every live debt the reader is a party to: by [`Share`], then one that has missed a payment, then
/// the newest.
fn obligations_in_view<'a>(
    w: &World,
    economy: &'a EconomySnapshot,
    reader: Reader,
) -> Vec<DebtInView<'a>> {
    let debts: Vec<&Obligation> = match reader.parties(w) {
        Some(parties) => parties
            .iter()
            .flat_map(|party| economy.open_obligations_of(party))
            .collect(),
        None => economy.obligations().collect(),
    };
    let mut seen: Vec<DebtInView<'a>> = debts
        .into_iter()
        .filter(|o| {
            !matches!(
                o.status,
                ObligationStatus::Satisfied | ObligationStatus::Cancelled
            ) && !never_falls_due(o)
        })
        .filter_map(|o| debt_in_view(w, reader, o))
        .collect();
    seen.sort_by_key(|row| {
        let missed = matches!(
            row.debt.status,
            ObligationStatus::Grace { .. } | ObligationStatus::Delinquent
        );
        (row.share, !missed, Reverse(row.debt.id.0))
    });
    // One between two that are both the reader's came from both.
    seen.dedup_by_key(|row| row.debt.id);
    seen
}

/// Whether a command names the other side of a debt to its reader: `+debts` and the help name who
/// levies a charge of the game's, and `@contract/show` gives the parties of a contract each other's
/// names, unless one is hidden. `@obligation/show` says only "an account".
fn names_the_other(w: &World, row: &DebtInView<'_>) -> bool {
    if matches!(row.other, PrincipalId::Organization(id) if mush_market::is_hidden_org(w, *id)) {
        return false;
    }
    match &row.debt.cause {
        ObligationCause::Ruleset { .. } | ObligationCause::Sanction { .. } => row.role == "debtor",
        ObligationCause::Contract(id) => w
            .module_state::<EconomyStore>()
            .and_then(|economy| economy.snapshot().contract(*id))
            .is_some_and(|c| {
                let parties = &c.consent.parties;
                parties.contains(row.party) && parties.contains(row.other)
            }),
        ObligationCause::Staff { .. } => false,
    }
}

/// What a debt is for, in a word.
fn cause_word(cause: &ObligationCause) -> &'static str {
    match cause {
        ObligationCause::Contract(_) => "contract",
        ObligationCause::Sanction { inspection } if inspection.starts_with("release:") => {
            "release_fee"
        }
        ObligationCause::Sanction { .. } => "fine",
        ObligationCause::Ruleset { namespace } => [
            (crate::port::berth::BERTH_NS_PREFIX, "berth"),
            (crate::port::berth::LOCKER_NS_PREFIX, "locker"),
            (crate::detachment::crew::wages::WAGE_NS_PREFIX, "wage"),
            (crate::relay_billing::OWNER, "relay"),
            (crate::surface::retrieval::FINE_NAMESPACE, "port_fine"),
            (crate::surface::retrieval::DEBT_NAMESPACE, "charge"),
        ]
        .into_iter()
        .find(|(prefix, _)| namespace.starts_with(prefix))
        .map_or("other", |(_, word)| word),
        ObligationCause::Staff { .. } => "other",
    }
}

pub(super) fn build_obligations_json(w: &World, reader: Reader) -> Value {
    let actor = reader.actor;
    let economy = w.module_state::<EconomyStore>().map(EconomyStore::snapshot);
    let seen = economy.map_or_else(Vec::new, |economy| obligations_in_view(w, economy, reader));
    let me = PrincipalId::Object(actor);
    let owed = owed(w, &me);
    capped(seen, MAX_OBLIGATIONS, |row| {
        let o = row.debt;
        let (status, grace_missed, grace_deadline) = obligation_status_fields(&o.status);
        let schedule = &o.schedule;
        let due = (o.status.in_due_pool() && schedule.next_due != i64::MAX).then(|| {
            deadline_json(EconomicDeadline {
                clock: schedule.clock,
                at: schedule.next_due,
            })
        });
        let every = |clock| schedule.cadence.filter(|_| schedule.clock == clock);
        let blocked = payable(w, &me, &owed, o.id.0).err();
        // In the currency of the account it is taken from, as `@obligation/list` writes it.
        let payer = economy.and_then(|economy| economy.account(o.debit_account));
        let instrument = payer.map(|account| &account.instrument);
        let debt = json!({
            "id": o.id.0,
            "role": row.role,
            "counterparty": names_the_other(w, &row).then(|| principal_json(w, row.other)),
            "cause": cause_word(&o.cause),
            "status": status,
            "amount_minor": o.amount.minor(),
            "amount_text": format_price(w, instrument, o.amount),
            "debit_account_id": shown_account(w, actor, o.debit_account),
            "credit_account_id": shown_account(w, actor, o.credit_account),
            "due": due,
            "repeats": schedule.cadence.is_some(),
            "repeat_ic_secs": every(EconomicClock::WorldIc),
            "repeat_utc_secs": every(EconomicClock::RealUtc),
            "in_debts": owed.iter().any(|debt| debt.id == o.id),
            "missed_total": o.missed_total,
            "grace_missed": grace_missed,
            "grace_deadline": grace_deadline,
            "can_pay": blocked.is_none(),
            "pay_blocked_text": blocked,
        });
        let may = |act| Some(mush_economy::may_act_on_obligation(w, actor, o.id, act));
        [
            gate_json("advance", may(ObligationAct::Advance)),
            gate_json("reinstate", may(ObligationAct::Reinstate)),
            gate_json("cancel", may(ObligationAct::Cancel)),
            whose_json(w, row.party),
        ]
        .into_iter()
        .fold(debt, merged)
    })
}

#[cfg(test)]
pub(super) mod tests {
    use super::*;
    use std::collections::{BTreeMap, BTreeSet};

    use mush_economy::{Amount, ContractState, EconomicContract};
    use smol_str::SmolStr;

    use crate::port_feed_wire::test_rig::{name_faults, pull, rows, wired_world};
    use crate::port_finance_feed::PORT_FINANCE_FEED;
    use crate::port_finance_feed::accounts::tests::account_of;
    use crate::port_finance_feed::contracts::contracts_in_view;
    use crate::port_finance_feed::contracts::tests::contract_of;
    use crate::port_finance_feed::tests::{
        GUILD, TestResult, enabled_world, load_economy, own_reader,
    };

    /// Staff, who ask for every organization's.
    fn every(w: &World, actor: ObjId) -> Result<Reader, &'static str> {
        Reader::of(w, actor, Some(true), "no").map_err(|_| "staff")
    }

    /// **B-553**: a live contract goes before a finished one, the reader's own before an
    /// organization's, and the newest first. Of the debts their own go before an organization's, then
    /// one that has missed a payment, then the newest.
    #[test]
    fn the_readers_own_live_business_comes_first() -> TestResult {
        let tw = enabled_world();
        let staff = ObjId(1);
        let own = PrincipalId::Object(staff);
        let mut economy = EconomySnapshot::default();
        for (id, party, state) in [
            (1, own.clone(), ContractState::Active),
            (2, own.clone(), ContractState::Active),
            (3, GUILD, ContractState::Active),
            (4, own.clone(), ContractState::Cancelled),
        ] {
            economy.put_contract(contract_of(id, party, state));
        }
        let (mine, all) = (own_reader(tw.world(), staff)?, every(tw.world(), staff)?);
        let ids = |reader, finished| -> Vec<u64> {
            contracts_in_view(tw.world(), &economy, reader, finished)
                .iter()
                .map(|(_, c)| c.id.0)
                .collect()
        };
        check_eq!(ids(all, true), [2, 1, 3, 4]);
        check_eq!(ids(all, false), [2, 1, 3]);
        // Staff who do not ask read their own (B-501).
        check_eq!(ids(mine, false), [2, 1]);

        for (id, debtor, status) in [
            (1, own.clone(), ObligationStatus::Active),
            (2, own.clone(), ObligationStatus::Delinquent),
            (3, own.clone(), ObligationStatus::Active),
            (4, GUILD, ObligationStatus::Delinquent),
            (5, GUILD, ObligationStatus::Active),
        ] {
            economy.put_obligation(Obligation {
                status,
                ..debt_of(id, debtor)
            });
        }
        // The guild's claim on them is a debt of theirs, not money they are due.
        economy.put_obligation(Obligation {
            creditor: GUILD,
            ..debt_of(6, own)
        });
        economy.put_obligation(Obligation {
            creditor: PrincipalId::Object(staff),
            ..debt_of(7, GUILD)
        });
        let debts = |reader| -> Vec<(u64, &str)> {
            obligations_in_view(tw.world(), &economy, reader)
                .iter()
                .map(|row| (row.debt.id.0, row.role))
                .collect()
        };
        let theirs = [
            (2, "debtor"),
            (7, "creditor"),
            (6, "debtor"),
            (3, "debtor"),
            (1, "debtor"),
        ];
        check_eq!(debts(mine), theirs);
        let guilds = [(4, "debtor"), (5, "debtor")];
        check_eq!(debts(all), [&theirs[..], &guilds].concat());
        Ok(())
    }

    /// **B-496, B-502**: a debt says whose it is, who is on the other side where a command says so,
    /// what it is for, when it falls due and whether it repeats, and how often it was missed. The
    /// placeholder rent of a lease is no debt (B-495), and one whose date passed while it was
    /// suspended is.
    #[test]
    fn a_debt_says_whose_it_is_what_for_and_when() -> TestResult {
        let mut tw = wired_world();
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");
        let (own, other) = (PrincipalId::Object(alice), PrincipalId::Object(bob));
        // Alice's contract with Bob, and hers with an organization that is hidden from her.
        let contracts: Vec<EconomicContract> = [(1_001, other.clone()), (1_002, GUILD)]
            .into_iter()
            .map(|(id, party)| {
                let mut job = contract_of(id, own.clone(), ContractState::Active);
                job.consent.parties.push(party);
                job.consent_hash = mush_economy::consent_hash(&job.issuer, &job.consent);
                job
            })
            .collect();
        let daily =
            |clock, next_due, every| mush_economy::EconomicSchedule::new(clock, next_due, every, 1);
        let contract = |id| ObligationCause::Contract(mush_economy::ContractId(id));
        let ruleset = |ns: &str| ObligationCause::Ruleset {
            namespace: SmolStr::new(ns),
        };
        let never = daily(EconomicClock::Manual, i64::MAX, None);
        let day = Some(86_400);
        let debts: Vec<Obligation> = [
            (
                1,
                other.clone(),
                contract(1_001),
                daily(EconomicClock::WorldIc, 9_000, day),
            ),
            (
                2,
                GUILD,
                contract(1_002),
                daily(EconomicClock::Manual, 9_000, day),
            ),
            (
                3,
                other.clone(),
                ObligationCause::Staff {
                    reason: SmolStr::new("a fix"),
                },
                daily(EconomicClock::WorldIc, 9_000, None),
            ),
            (
                4,
                other.clone(),
                ruleset("tacsim.berth.ceres_port.12"),
                daily(EconomicClock::RealUtc, 9_000, day),
            ),
            (
                5,
                other.clone(),
                ObligationCause::Sanction {
                    inspection: SmolStr::new("release:7:100"),
                },
                never,
            ),
            (6, other.clone(), contract(1_001), never),
            (7, other.clone(), contract(1_001), never),
            // Charges that repeat and are out of the due pool (§1.3).
            (
                8,
                other.clone(),
                ruleset("tacsim.locker.ceres_port.12"),
                daily(EconomicClock::WorldIc, 9_000, day),
            ),
            (
                9,
                other.clone(),
                contract(1_001),
                daily(EconomicClock::WorldIc, 9_000, day),
            ),
            (
                10,
                other.clone(),
                contract(1_001),
                daily(EconomicClock::WorldIc, 9_000, day),
            ),
            // A port's fine, and one from before it had a name of its own.
            (
                11,
                other.clone(),
                ruleset(crate::surface::retrieval::FINE_NAMESPACE),
                daily(EconomicClock::WorldIc, 9_000, None),
            ),
            (
                12,
                other.clone(),
                ruleset("tacsim.debt"),
                daily(EconomicClock::WorldIc, 9_000, None),
            ),
        ]
        .into_iter()
        .map(|(id, creditor, cause, schedule)| Obligation {
            creditor,
            cause,
            schedule,
            debit_account: AccountId(1_001),
            credit_account: AccountId(1_002),
            // The release fee was missed, which leaves it no date.
            status: match id {
                5 | 8 | 9 => ObligationStatus::Delinquent,
                10 => ObligationStatus::Suspended {
                    reason: mush_economy::SuspendReason::Staff {
                        reason: SmolStr::new("a check"),
                    },
                },
                _ => ObligationStatus::Active,
            },
            arrears: (id == 8).then(|| mush_economy::Arrears {
                namespace: SmolStr::new("tacsim.locker.ceres_port.12"),
                debt: None,
                accrued: Amount::ZERO,
            }),
            missed_total: u32::from(id == 5),
            forgiven_total: u32::from(id == 7),
            ..debt_of(id, own.clone())
        })
        .collect();
        let accounts = [account_of(1_001, own)?, account_of(1_002, other)?];
        load_economy(&mut tw, &accounts, &debts, &contracts)?;

        let mut debts = |who| -> Result<BTreeMap<u64, Value>, Box<dyn std::error::Error>> {
            let frame = pull(&mut tw, who, PORT_FINANCE_FEED, json!({})).ok_or("answers")?;
            check_eq!(name_faults(&frame), Vec::<String>::new());
            Ok(rows(&frame["obligations"])?
                .iter()
                .filter_map(|row| Some((row["id"].as_u64()?, row.clone())))
                .collect())
        };
        let hers = debts(alice)?;
        let person =
            |who: ObjId, name| json!({ "kind": "object", "id": who.to_string(), "name": name });
        let bobs = person(bob, "Bob");
        let due = |clock| json!({ "clock": clock, "at": 9_000 });
        let short = json!("Your account cannot cover 1000; nothing was paid.");
        let not_one = |id: u64| json!(format!("You owe no debt #{id}; +debts lists yours."));
        let taken = |id: u64| {
            json!(format!(
                "#{id} is taken from your account when it falls due."
            ))
        };
        let waits = "#8 was missed too often. It is taken again once your account covers it.";
        let stopped = |id: u64| format!("#{id} is stopped, and nothing is taken for it now.");
        for (id, told) in [
            (
                1,
                json!([bobs, "contract", due("ic"), true, 86_400, null, 0, taken(1)]),
            ),
            (
                2,
                json!([
                    null,
                    "contract",
                    due("manual"),
                    true,
                    null,
                    null,
                    0,
                    taken(2)
                ]),
            ),
            (
                3,
                json!([null, "other", due("ic"), false, null, null, 0, not_one(3)]),
            ),
            (
                4,
                json!([bobs, "berth", due("utc"), true, null, 86_400, 0, taken(4)]),
            ),
            (
                5,
                json!([bobs, "release_fee", null, false, null, null, 1, short]),
            ),
            (
                7,
                json!([bobs, "contract", null, false, null, null, 0, not_one(7)]),
            ),
            (
                8,
                json!([bobs, "locker", null, true, 86_400, null, 0, waits]),
            ),
            (
                9,
                json!([bobs, "contract", null, true, 86_400, null, 0, stopped(9)]),
            ),
            (
                10,
                json!([bobs, "contract", null, true, 86_400, null, 0, stopped(10)]),
            ),
            (
                11,
                json!([bobs, "port_fine", due("ic"), false, null, null, 0, short]),
            ),
            (
                12,
                json!([bobs, "charge", due("ic"), false, null, null, 0, short]),
            ),
        ] {
            let row = hers.get(&id).ok_or(format!("debt {id}"))?;
            let said: Vec<&Value> = [
                "counterparty",
                "cause",
                "due",
                "repeats",
                "repeat_ic_secs",
                "repeat_utc_secs",
                "missed_total",
                "pay_blocked_text",
            ]
            .into_iter()
            .map(|key| &row[key])
            .collect();
            check_eq!((id, json!(said)), (id, told));
            check_eq!(
                (id, &row["in_debts"]),
                (id, &json!([5, 11, 12].contains(&id)))
            );
            check_eq!((id, &row["role"]), (id, &json!("debtor")));
            check_eq!((id, &row["is_personal"]), (id, &json!(true)));
            check_eq!((id, &row["organization_id"]), (id, &Value::Null));
        }
        check_eq!(hers.len(), 11);

        // The one who is owed reads who owes it where a contract between them says so.
        let his = debts(bob)?;
        let from = |id| his.get(&id).map(|row| (&row["role"], &row["counterparty"]));
        let creditor = json!("creditor");
        check_eq!(from(1), Some((&creditor, &person(alice, "Alice"))));
        check_eq!(from(4), Some((&creditor, &Value::Null)));
        check_eq!(from(6), None);
        // What is taken from another is nothing of his to pay.
        check_eq!(
            his.get(&1).map(|row| &row["pay_blocked_text"]),
            Some(&not_one(1))
        );
        Ok(())
    }

    pub(crate) fn debt_of(id: u64, debtor: PrincipalId) -> Obligation {
        Obligation {
            id: mush_economy::ObligationId(id),
            debtor,
            creditor: PrincipalId::Object(ObjId(999)),
            debit_account: AccountId(1),
            credit_account: AccountId(2),
            amount: Amount::from_minor(1_000),
            schedule: mush_economy::EconomicSchedule::new(
                mush_economy::EconomicClock::WorldIc,
                100,
                None,
                mush_economy::MAX_CATCH_UP_CAP,
            ),
            grace: mush_economy::GracePolicy::new(mush_economy::PLAYER_OWED_MIN_GRACE),
            status: ObligationStatus::Active,
            minted_by: None,
            periods_settled: 0,
            history: Vec::new(),
            missed_total: 0,
            settled_total: 0,
            service_terms: None,
            forgiven_total: 0,
            suspensions: BTreeSet::new(),
            notify_on_success: false,
            cause: mush_economy::ObligationCause::Ruleset {
                namespace: SmolStr::new("test"),
            },
            arrears: None,
            revision: 1,
        }
    }

    #[test]
    fn a_debt_in_grace_says_which_clock_its_deadline_is_on() -> TestResult {
        let grace = ObligationStatus::Grace {
            missed: 2,
            deadline: mush_economy::EconomicDeadline::real(500),
        };
        check_eq!(
            obligation_status_fields(&grace),
            ("grace", 2, Some(json!({ "clock": "utc", "at": 500 })))
        );
        Ok(())
    }
}
