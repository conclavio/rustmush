//! The `contracts` section of `port.finance`.

use std::cmp::Reverse;

use mush_core::World;
use mush_economy::{
    AccountId, Amount, ContractAct, ContractState, EconomicContract, EconomicVisibility,
    EconomySnapshot, EconomyStore, TypedCondition,
};
use mush_org::PrincipalId;
use serde_json::{Value, json};

use super::{organization_name, whose_json};
use crate::port_feed_wire::{
    Reader, Share, capped, deadline_json, gate_json, hides_org, known_principal_json, merged,
    principal_json,
};
use crate::port_trade_feed::format_price;

/// Maximum contracts included in one frame.
pub(super) const MAX_CONTRACTS: usize = 48;

fn contract_state_label(state: &ContractState) -> &'static str {
    match state {
        ContractState::Draft => "draft",
        ContractState::Offered => "offered",
        ContractState::Active => "active",
        ContractState::ReadyToSettle => "ready_to_settle",
        ContractState::Settled { .. } => "settled",
        ContractState::Disputed => "disputed",
        ContractState::Cancelled => "canceled",
        ContractState::Expired => "expired",
    }
}

fn visibility_label(vis: &EconomicVisibility) -> &'static str {
    match vis {
        EconomicVisibility::Parties => "parties",
        EconomicVisibility::Staff => "staff",
        EconomicVisibility::Public => "public",
        EconomicVisibility::Audience { .. } => "audience",
    }
}

/// Every contract the reader is a party to, with the party they are or act for: live before
/// finished, then by [`Share`], the newest first. A party may always view their contract, one of
/// staff's visibility too (B-533).
pub(super) fn contracts_in_view<'a>(
    w: &World,
    economy: &'a EconomySnapshot,
    reader: Reader,
    include_terminal: bool,
) -> Vec<(&'a PrincipalId, &'a EconomicContract)> {
    let contracts: Vec<&EconomicContract> = match reader.parties(w) {
        Some(parties) => parties
            .iter()
            .flat_map(|party| economy.contracts_of(party, include_terminal))
            .collect(),
        None if include_terminal => economy.contracts().collect(),
        None => economy.live_contracts().collect(),
    };
    let mut seen: Vec<(Share, &PrincipalId, &EconomicContract)> = contracts
        .into_iter()
        .filter(|c| include_terminal || !c.state.is_terminal())
        .filter_map(|c| {
            let parties = c.consent.parties.iter();
            let (share, party) = parties
                .filter_map(|p| Some((reader.share(w, p)?, p)))
                .min_by_key(|(share, _)| *share)?;
            Some((share, party, c))
        })
        .collect();
    seen.sort_by_key(|(share, _, c)| (c.state.is_terminal(), *share, Reverse(c.id.0)));
    // One between two that are both the reader's came from both.
    seen.dedup_by_key(|(_, _, c)| c.id);
    seen.into_iter().map(|(_, party, c)| (party, c)).collect()
}

/// **The parties of `c`**, each with whether they have accepted it as it stands, as
/// `@contract/show` tells every party. Of an organization that is hidden from the reader it says only
/// "an organization".
fn parties_json(w: &World, reader: Reader, c: &EconomicContract) -> Vec<Value> {
    let party = |party: &PrincipalId| {
        let is_yours = reader.share(w, party).is_some();
        let who = match party {
            PrincipalId::Organization(id) if !hides_org(w, reader.actor, party) => merged(
                principal_json(w, party),
                json!({ "name": organization_name(w, *id) }),
            ),
            _ => known_principal_json(w, reader.actor, party),
        };
        let stands = json!({ "is_yours": is_yours, "has_accepted": c.accepted_by(party) });
        merged(who, stands)
    };
    c.consent.parties.iter().map(party).collect()
}

/// **What has to be true before `c` pays**, in the words of `@contract/show`. The number is that of
/// `@contract/attest`, whose answer is null for a condition that nobody attests.
fn conditions_json(w: &World, reader: Reader, c: &EconomicContract) -> Vec<Value> {
    let condition = |(n, condition): (usize, &TypedCondition)| {
        let is_attested = matches!(condition, TypedCondition::Attestation { .. });
        let act = ContractAct::Attest(n);
        let may =
            is_attested.then(|| mush_economy::may_act_on_contract(w, reader.actor, c.id, act));
        let row = json!({
            "number": n,
            "text": mush_economy::condition_text(w, reader.actor, c, n),
            "is_met": c.satisfied.get(n).is_some_and(Option::is_some),
        });
        merged(row, gate_json("attest", may))
    };
    let conditions = c.consent.conditions.iter().enumerate();
    conditions.map(condition).collect()
}

fn sum(amounts: impl IntoIterator<Item = Amount>) -> Option<Amount> {
    let mut amounts = amounts.into_iter();
    amounts.try_fold(Amount::ZERO, |sum, amount| sum.checked_add(amount))
}

/// **What `party` gives and gets by the terms of `c`** (B-536): the money they put in when they
/// accept, and, for each way that the contract can end well, what comes to an account of theirs. A
/// contract with one such end has no name for it. An amount is null while the terms do not add up,
/// which a draft's may not.
fn stake_json(
    w: &World,
    economy: &EconomySnapshot,
    party: &PrincipalId,
    c: &EconomicContract,
) -> Value {
    let terms = &c.consent.terms;
    let paid_in = || terms.consideration.iter();
    let instrument = paid_in().find_map(|x| economy.account(x.account));
    let instrument = instrument.map(|account| &account.instrument);
    let text = |amount: Option<Amount>| amount.map(|amount| format_price(w, instrument, amount));
    let is_theirs = |id| economy.account(id).is_some_and(|a| a.owner == *party);
    let end = |name: Option<&str>, payouts: Option<Vec<(AccountId, Amount)>>| {
        let gets = payouts.and_then(|payouts| {
            let theirs = payouts.into_iter().filter(|(to, _)| is_theirs(*to));
            sum(theirs.map(|(_, amount)| amount))
        });
        json!({
            "name": name,
            "you_get_minor": gets.map(Amount::minor),
            "you_get_text": text(gets),
        })
    };
    let pot = sum(paid_in().map(|x| x.amount));
    let ends: Vec<Value> = if terms.outcomes.is_empty() {
        let split = pot.and_then(|pot| mush_economy::apply_split(pot, terms).ok());
        vec![end(None, split)]
    } else {
        let paid = |payouts| pot.and_then(|pot| mush_economy::apply_outcome(pot, payouts).ok());
        let outcomes = terms.outcomes.iter();
        outcomes
            .map(|o| end(Some(o.name.as_str()), paid(&o.payouts)))
            .collect()
    };
    let pays = sum(paid_in().filter(|x| x.from == *party).map(|x| x.amount));
    json!({
        "you_pay_minor": pays.map(Amount::minor),
        "you_pay_text": text(pays),
        "outcomes": ends,
    })
}

pub(super) fn build_contracts_json(w: &World, reader: Reader, include_terminal: bool) -> Value {
    let Some(economy) = w.module_state::<EconomyStore>() else {
        return capped(Vec::new(), MAX_CONTRACTS, |(): ()| Value::Null);
    };
    let economy = economy.snapshot();
    let seen = contracts_in_view(w, economy, reader, include_terminal);
    capped(seen, MAX_CONTRACTS, |(party, c)| {
        let parties = c.consent.parties.iter();
        let accepted = parties.filter(|party| c.accepted_by(party)).count();
        let conditions_satisfied = c.satisfied.iter().filter(|s| s.is_some()).count();
        let contract = json!({
            "id": c.id.0,
            "name": c.name.as_str(),
            "state": contract_state_label(&c.state),
            "is_terminal": c.state.is_terminal(),
            "visibility": visibility_label(&c.consent.visibility),
            "accepted_count": accepted,
            "party_count": c.consent.parties.len(),
            "accepted_by_you": c.accepted_by(party),
            "parties": parties_json(w, reader, c),
            "conditions": conditions_json(w, reader, c),
            "conditions_total": c.consent.conditions.len(),
            "conditions_satisfied": conditions_satisfied,
            "escrow_hold_count": c.escrow.len(),
            "deadline": c.effective_deadline().map(deadline_json),
        });
        let may = |act| {
            Some(mush_economy::may_act_on_contract(
                w,
                reader.actor,
                c.id,
                act,
            ))
        };
        [
            stake_json(w, economy, party, c),
            gate_json("accept", may(ContractAct::Accept)),
            gate_json("dispute", may(ContractAct::Dispute)),
            gate_json("agree", may(ContractAct::Agree)),
            gate_json("cancel", may(ContractAct::Cancel)),
            whose_json(w, party),
        ]
        .into_iter()
        .fold(contract, merged)
    })
}

#[cfg(test)]
pub(super) mod tests {
    use super::*;
    use mush_economy::{
        Acceptance, Consideration, EconomicDeadline, OutcomeTerms, PayoutShare, Share,
    };
    use smol_str::SmolStr;

    use crate::port_feed_wire::test_rig::{name_faults, pull, rows, wired_world};
    use crate::port_finance_feed::PORT_FINANCE_FEED;
    use crate::port_finance_feed::accounts::tests::account_of;
    use crate::port_finance_feed::tests::{GUILD, TestResult, load_economy};

    /// **B-536, B-537**: a contract says who is in it and who has accepted it as it stands now, what the
    /// reader puts in and what each of its ends pays them, and when it closes with an outage added on.
    /// A hidden organization in it is not named to the others.
    #[test]
    fn a_contract_says_who_agreed_and_what_it_pays_the_reader() -> TestResult {
        let mut tw = wired_world();
        let [alice, bob] = ["Alice", "Bob"].map(|name| tw.spawn_player(name));
        let (own, other) = (PrincipalId::Object(alice), PrincipalId::Object(bob));
        let mut job = contract_of(1_001, own.clone(), ContractState::Offered);
        job.consent.parties = vec![own.clone(), other.clone(), GUILD];
        let pays = |from: &PrincipalId, account, minor| Consideration {
            from: from.clone(),
            account: AccountId(account),
            amount: Amount::from_minor(minor),
        };
        job.consent.terms.consideration = vec![pays(&own, 1_001, 700), pays(&other, 1_002, 300)];
        let to = |account, share| PayoutShare {
            to: AccountId(account),
            share,
        };
        let outcome = |name: &str, payouts| OutcomeTerms {
            name: SmolStr::new(name),
            when: Vec::new(),
            payouts,
            expense_treatment: mush_economy::ExpenseTreatment::default(),
            asset_consequences: Vec::new(),
        };
        job.consent.terms.outcomes = vec![
            outcome("she returns", vec![to(1_002, Share::Permille(1_000))]),
            outcome(
                "she is lost",
                vec![
                    to(1_001, Share::Exact(Amount::from_minor(400))),
                    to(1_002, Share::Permille(1_000)),
                ],
            ),
        ];
        job.consent.deadline = Some(EconomicDeadline::real(5_000));
        job.real_deadline_extension_secs = 600;
        job.consent_hash = mush_economy::consent_hash(&job.issuer, &job.consent);
        let accepts = |party: &PrincipalId, consent_hash| Acceptance {
            party: party.clone(),
            at: 200,
            consent_hash,
        };
        // Bob agreed to terms that have changed since.
        job.acceptances = vec![accepts(&own, job.consent_hash), accepts(&other, [7; 32])];
        // And one that splits all of its money one way.
        let mut plain = contract_of(1_002, own.clone(), ContractState::Active);
        plain.consent.terms.consideration = vec![pays(&own, 1_001, 90)];
        plain.consent.terms.remainder_to = AccountId(1_001);
        plain.consent.terms.split = vec![to(1_002, Share::Exact(Amount::from_minor(60)))];
        plain.consent_hash = mush_economy::consent_hash(&plain.issuer, &plain.consent);
        let accounts = [account_of(1_001, own)?, account_of(1_002, other)?];
        load_economy(&mut tw, &accounts, &[], &[job, plain])?;

        let mut read = |who| -> Result<Vec<Value>, Box<dyn std::error::Error>> {
            let frame = pull(&mut tw, who, PORT_FINANCE_FEED, json!({})).ok_or("answers")?;
            check_eq!(name_faults(&frame), Vec::<String>::new());
            Ok(rows(&frame["contracts"])?.clone())
        };
        let hers = read(alice)?;
        let [plain, job] = &hers[..] else {
            return crate::test_checks::failed("two contracts");
        };
        // This world has no currency to write an amount in.
        let end = |name: Value, minor: i64| json!({ "name": name, "you_get_minor": minor, "you_get_text": minor.to_string() });
        check_eq!(plain["you_pay_minor"], json!(90));
        check_eq!(plain["outcomes"], json!([end(Value::Null, 30)]));
        let party = |id: Value, name: Value, is_yours: bool, has_accepted: bool| {
            json!({
                "kind": if id.is_null() { "organization" } else { "object" },
                "id": id, "name": name, "is_yours": is_yours, "has_accepted": has_accepted,
            })
        };
        for (key, value) in [
            ("accepted_count", json!(1)),
            ("party_count", json!(3)),
            ("accepted_by_you", json!(true)),
            (
                "parties",
                json!([
                    party(json!(alice.to_string()), json!("Alice"), true, true),
                    party(json!(bob.to_string()), json!("Bob"), false, false),
                    party(Value::Null, Value::Null, false, false),
                ]),
            ),
            ("you_pay_minor", json!(700)),
            ("you_pay_text", json!("700")),
            (
                "outcomes",
                json!([end(json!("she returns"), 0), end(json!("she is lost"), 400),]),
            ),
            ("deadline", json!({ "clock": "utc", "at": 5_600 })),
        ] {
            check_eq!((key, &job[key]), (key, &value));
        }
        let his = read(bob)?;
        check_eq!(his.len(), 1);
        check_eq!(his[0]["accepted_by_you"], json!(false));
        check_eq!(his[0]["you_pay_minor"], json!(300));
        check_eq!(his[0]["outcomes"][1]["you_get_minor"], json!(600));
        Ok(())
    }

    pub(crate) fn contract_of(
        id: u64,
        party: PrincipalId,
        state: ContractState,
    ) -> EconomicContract {
        let consent = mush_economy::ConsentSurface {
            fact_consent: None,
            managed: None,
            parties: vec![party.clone()],
            terms: mush_economy::ContractTerms {
                consideration: Vec::new(),
                deliverables: Vec::new(),
                split: Vec::new(),
                remainder_to: AccountId(1),
                on_expiry: mush_economy::Expiry::Refund,
                outcomes: Vec::new(),
            },
            conditions: Vec::new(),
            deadline: None,
            visibility: EconomicVisibility::Parties,
            scope: None,
            adjudicator: None,
            evidence: Vec::new(),
        };
        EconomicContract {
            id: mush_economy::ContractId(id),
            issuer: party.clone(),
            name: SmolStr::new("a job"),
            consent_hash: mush_economy::consent_hash(&party, &consent),
            consent,
            acceptances: Vec::new(),
            satisfied: Vec::new(),
            escrow: Vec::new(),
            state,
            settle_attempts: 0,
            created_at: 100,
            amendments: 0,
            generation_started_at: 100,
            disputed_at: None,
            canon_published: None,
            roster_locked: true,
            deposits: Vec::new(),
            agreements: Vec::new(),
            pending: None,
            roles: mush_economy::ContractRoles::default(),
            real_deadline_extension_secs: 0,
            paused_real_remaining_secs: None,
            revision: 1,
        }
    }
}
