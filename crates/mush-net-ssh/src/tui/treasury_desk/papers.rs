//! The accounts, the approvals, the holds, the debts and the contracts.

use super::*;

pub(super) fn account(row: &Value) -> Vec<DeskLine<'_>> {
    let id = word(row, "id");
    let mut lines = vec![format!(
        "{} to spend, {} set aside, {} in all.",
        word(row, "available_text"),
        word(row, "held_text"),
        word(row, "posted_text"),
    )];
    let pay = match row["may_spend"].as_bool() {
        Some(true) => number(row).map(|id| Act {
            label: "Pay From".to_owned(),
            does: RowAct::Fill {
                gate: Gate::Open,
                act: "Say in the input box: the account to pay into, and how many hundredths of a credit",
                line: format!("@econ/pay #{id}=#"),
            },
        }),
        Some(false) => {
            lines.push("You may not pay from it.".to_owned());
            None
        }
        None => {
            lines.push(format!("Whether you may pay from it is {UNKNOWN}."));
            None
        }
    };
    let of = whose(row, "", |name| format!(", of {name}"));
    let title = format!("#{id} {}{of} — {}", word(row, "name"), word(row, "status"));
    card(&format!("account {id}"), title, lines, pay)
}

pub(super) fn approval(row: &Value, clock: Clock) -> Vec<DeskLine<'_>> {
    let id = word(row, "id");
    let accounts = row["accounts"].as_array();
    let payees = row["payees"].as_array();
    let kept = "an amount that was not kept";
    let names: Vec<String> = payees.into_iter().flatten().map(party).collect();
    let names = names.join(", ");
    let mut lines: Vec<String> = accounts
        .into_iter()
        .flatten()
        .map(|account| {
            format!(
                "Account #{} is to pay {}: {} of {} signatures.",
                word(account, "id"),
                said(account, "amount_text", kept),
                word(account, "approved_count"),
                word(account, "needed_count"),
            )
        })
        .collect();
    if accounts.is_none() {
        lines.push(format!("Who is to pay: {UNKNOWN}"));
    }
    let paid_to = match (payees, names.as_str()) {
        (None, _) => UNKNOWN,
        (Some(_), "") => "it was not kept",
        (Some(_), names) => names,
    };
    lines.push(format!("Who is paid: {paid_to}"));
    if row["requested_by_you"] == true {
        lines.push("You asked for it, so your own signature does not count.".to_owned());
    }
    if row["approved_by_you"] == true {
        lines.push("You have signed it.".to_owned());
    }
    let lapses = clock.when(Some("utc"), &row["expires_utc"]);
    lines.push(format!("It lapses {lapses}."));
    let paid = accounts.into_iter().flatten().map(|account| {
        let amount = said(account, "amount_text", kept);
        format!("{amount} from account #{}", word(account, "id"))
    });
    let paid = paid.collect::<Vec<_>>().join(" and ");
    let or_unknown = |words: String| {
        if words.is_empty() {
            UNKNOWN.to_owned()
        } else {
            words
        }
    };
    let complete = !names.is_empty()
        && accounts.is_some_and(|all| {
            !all.is_empty() && all.iter().all(|account| account["amount_text"].is_string())
        });
    let what = format!("{} to {}", or_unknown(paid), or_unknown(names));
    let command = |verb: &str| number(row).map(|id| format!("@econ/{verb} #{id}"));
    let acts = [
        act(
            "Approve",
            Gate::of(row, "can_approve"),
            command("approve"),
            format!("Sign for {what}"),
            complete,
        ),
        act(
            "Deny",
            Gate::of(row, "can_deny"),
            command("deny"),
            format!("End the request for {what}"),
            true,
        ),
    ];
    let from = party(&row["requested_by"]);
    let of = whose(row, "", |name| format!(", for {name}"));
    let title = format!("Request #{id} from {from}{of}");
    let acts = acts.into_iter().flatten();
    card(&format!("request {id}"), title, lines, acts)
}

/// `accounts` are those that a hold for the player can be taken into.
pub(super) fn hold<'a>(
    row: &'a Value,
    clock: Clock,
    accounts: Option<&Value>,
) -> Vec<DeskLine<'a>> {
    let (id, amount) = (word(row, "id"), word(row, "amount_text"));
    let on = if is_null(row, "account_id") {
        "an account that you may not look at".to_owned()
    } else {
        format!("account #{}", word(row, "account_id"))
    };
    let role = row["role"].as_str();
    let mut lines = vec![match role {
        Some("payer") => {
            let whose = whose(row, "your account", |name| format!("an account of {name}"));
            format!("It lies on {whose}.")
        }
        Some("payee") => format!("It is for {}.", whose(row, "you", str::to_owned)),
        Some("placer") => whose(row, "You set it aside.", |name| {
            format!("{name} set it aside.")
        }),
        _ => format!("Your side of it is {UNKNOWN}."),
    }];
    let is_contract = row["purpose"] == "contract";
    let escrow = is_contract || is_null(row, "purpose");
    if is_contract {
        let contract = word(row, "contract_id");
        lines.push(format!(
            "It is the escrow of contract #{contract}, which alone pays it out or gives it back."
        ));
    } else if escrow {
        lines.push("It is the escrow of a contract that you may not read.".to_owned());
    } else {
        lines.push(format!("What it is for: {}", word(row, "reason")));
        if !is_null(row, "beneficiary") {
            let who = party(&row["beneficiary"]);
            lines.push(format!("Who is to have it: {who}"));
        }
    }
    if !is_null(row, "expires") {
        let when = clock.deadline(&row["expires"]);
        lines.push(format!("It is given back by itself {when}."));
    }
    let mut acts = Vec::new();
    // An escrow has no act at all: its contract moves it.
    if !escrow {
        let known = row["amount_text"].is_string();
        acts.push(act(
            "Release",
            Gate::of(row, "can_release"),
            number(row).map(|id| format!("@hold/release #{id}")),
            format!("Give {amount} back to {on}"),
            known,
        ));
        let capture = Gate::of(row, "can_capture");
        if role == Some("payee") || capture == Gate::Open {
            acts.extend(captures(row, &capture, accounts, &amount));
        }
    }
    let title = format!("Hold #{id}: {amount} on {on}");
    let acts = acts.into_iter().flatten();
    card(&format!("hold {id}"), title, lines, acts)
}

/// Taking a hold whole, into each account of the one whom it is for.
fn captures(row: &Value, gate: &Gate, accounts: Option<&Value>, amount: &str) -> Vec<Option<Act>> {
    let same = |account: &Value, key: &str, of: &str| account.get(key) == row.get(of);
    let theirs = |account: &&Value| {
        same(account, "is_personal", "is_personal")
            && same(account, "organization_id", "organization_id")
            && !same(account, "id", "account_id")
    };
    let accounts = accounts.into_iter().flat_map(rows_of).filter(theirs);
    let into: Vec<u64> = accounts.filter_map(number).collect();
    if into.is_empty() {
        let gate = match gate {
            Gate::Open => Gate::Shut("No account to take it into is known.".to_owned()),
            gate => gate.clone(),
        };
        return vec![act("Take It", gate, None, String::new(), true)];
    }
    let known = row["amount_text"].is_string();
    let of = number(row).zip(row["amount_minor"].as_i64());
    into.into_iter()
        .map(|to| {
            let command = of.map(|(id, minor)| format!("@hold/capture #{id}=#{to} {minor}"));
            let names = format!("Take {amount} into account #{to}");
            act(
                format!("Take It into #{to}"),
                gate.clone(),
                command,
                names,
                known,
            )
        })
        .collect()
}

pub(super) fn debt(row: &Value, clock: Clock) -> Vec<DeskLine<'_>> {
    let (id, amount) = (word(row, "id"), word(row, "amount_text"));
    let other = if is_null(row, "counterparty") {
        "somebody who is not named to you".to_owned()
    } else {
        party(&row["counterparty"])
    };
    let owes = row["role"] == "debtor";
    let direction = match row["role"].as_str() {
        Some("debtor") => whose(row, &format!("You owe it to {other}."), |name| {
            format!("{name} owes it to {other}.")
        }),
        Some("creditor") => format!(
            "{} owes it to {}.",
            capital(&other),
            whose(row, "you", str::to_owned)
        ),
        _ => format!("Who owes it is {UNKNOWN}."),
    };
    let every = row["repeat_ic_secs"].as_i64().map(|secs| (secs, " (IC)"));
    let every = every.or_else(|| row["repeat_utc_secs"].as_i64().map(|secs| (secs, "")));
    let again = match (row["repeats"].as_bool(), every) {
        (Some(false), _) => String::new(),
        (Some(true), Some((secs, by))) => format!(" every {}{by}", span_words(secs)),
        _ => ", again and again".to_owned(),
    };
    let due = if is_null(row, "due") {
        "No payment is due to be taken.".to_owned()
    } else {
        format!("The next payment is due {}.", clock.deadline(&row["due"]))
    };
    let lines = vec![
        direction,
        format!(
            "What it is for: {}. Missed payments: {}.",
            word(row, "cause").replace('_', " "),
            word(row, "missed_total"),
        ),
        due,
    ];
    let known = row["amount_text"].is_string();
    let one = |label: &str, gate: &str, verb: &str, names: String| {
        let command = number(row).map(|id| format!("@obligation/{verb} #{id}"));
        act(label, Gate::of(row, gate), command, names, known)
    };
    // The three are for the one who is owed, and the server says no to the one who owes.
    let acts = (!owes).then(|| {
        [
            one(
                "Advance",
                "can_advance",
                "advance",
                format!("Make one payment of {amount} fall due"),
            ),
            one(
                "Reinstate",
                "can_reinstate",
                "reinstate",
                format!("Take payments of {amount} again, without those that were missed"),
            ),
            one(
                "Forgive",
                "can_cancel",
                "cancel",
                format!("Forgive the debt of {amount}"),
            ),
        ]
    });
    let acts = acts.into_iter().flatten().flatten();
    let title = format!("Debt #{id}: {amount}{again} — {}", word(row, "status"));
    card(&format!("debt {id}"), title, lines, acts)
}

pub(super) fn contract(row: &Value, clock: Clock) -> Vec<DeskLine<'_>> {
    let (id, pays) = (word(row, "id"), word(row, "you_pay_text"));
    let yes_no = |row: &Value, key: &str, yes: &str, no: &str| match row[key].as_bool() {
        Some(true) => yes.to_owned(),
        Some(false) => no.to_owned(),
        None => UNKNOWN.to_owned(),
    };
    let parties = row["parties"].as_array().map(|parties| {
        let one = |who: &Value| {
            let yours = if who["is_yours"] == true {
                " (your side)"
            } else {
                ""
            };
            let has = yes_no(who, "has_accepted", "has accepted", "has not accepted");
            format!("{}{yours} — {has}", party(who))
        };
        parties.iter().map(one).collect::<Vec<_>>().join("; ")
    });
    let mut lines = vec![
        format!(
            "Who is in it: {}",
            parties.unwrap_or_else(|| UNKNOWN.to_owned())
        ),
        format!(
            "{} in {pays}.",
            whose(row, "You put", |name| format!("{name} puts"))
        ),
    ];
    let outcomes = row["outcomes"].as_array();
    if outcomes.is_none() {
        lines.push(format!("What it pays: {UNKNOWN}"));
    }
    for end in outcomes.into_iter().flatten() {
        let how = said(end, "name", "When it ends well").replace('_', " ");
        let gets = whose(row, "you get", |name| format!("{name} gets"));
        let sum = word(end, "you_get_text");
        lines.push(format!("{}: {gets} {sum}.", capital(&how)));
    }
    let conditions = row["conditions"].as_array();
    if conditions.is_none() {
        lines.push(format!("Its conditions: {UNKNOWN}"));
    }
    let conditions: Vec<&Value> = conditions.into_iter().flatten().collect();
    for condition in &conditions {
        lines.push(format!(
            "Condition {}: {} — {}",
            word(condition, "number"),
            word(condition, "text"),
            yes_no(condition, "is_met", "met", "not met"),
        ));
    }
    if !is_null(row, "deadline") {
        lines.push(format!("It closes {}.", clock.deadline(&row["deadline"])));
    }
    let state = word(row, "state");
    let title = format!(
        "Contract #{id} \"{}\"{} — {}",
        word(row, "name"),
        whose(row, "", |name| format!(", of {name}")),
        state.replace('_', " "),
    );
    let acts = contract_acts(row, &state, &conditions, outcomes, &pays);
    let acts = acts.into_iter().flatten();
    card(&format!("contract {id}"), title, lines, acts)
}

fn contract_acts(
    row: &Value,
    state: &str,
    conditions: &[&Value],
    outcomes: Option<&Vec<Value>>,
    pays: &str,
) -> Vec<Option<Act>> {
    let id = word(row, "id");
    let command =
        |verb: &str, tail: &str| number(row).map(|id| format!("@contract/{verb} #{id}{tail}"));
    // An act of another state than this one is not there, unless the server allows it.
    let one = |states: &[&str], gate: &str, label: &str, line, names: String, complete| {
        let hidden = row[gate] == false && state != UNKNOWN && !states.contains(&state);
        if hidden {
            None
        } else {
            act(label, Gate::of(row, gate), line, names, complete)
        }
    };
    let sums = |all: &Vec<Value>| all.iter().all(|end| end["you_get_text"].is_string());
    let priced = row["you_pay_text"].is_string() && outcomes.is_some_and(sums);
    // Whoever speaks for more than one party accepts for the one of this row, and reads which that is.
    let named = match row["is_personal"].as_bool() {
        Some(personal) => personal || row["organization_name"].is_string(),
        None => false,
    };
    let mut acts = vec![one(
        &["offered"],
        "can_accept",
        "Accept",
        command("accept", &format!(" as={}", word(row, "accept_as"))),
        format!(
            "Accept contract #{id} for {} and put in {pays}",
            whose(row, "yourself", str::to_owned)
        ),
        priced && named && row["accept_as"].is_string(),
    )];
    for condition in conditions.iter().filter(|c| c["is_met"] != true) {
        let Some(n) = condition["number"].as_u64() else {
            continue;
        };
        let text = word(condition, "text");
        acts.push(act(
            format!("Attest {n}"),
            Gate::of(condition, "can_attest"),
            command("attest", &format!("={n}")),
            format!("Say that condition {n} of contract #{id} is true: {text}"),
            condition["text"].is_string(),
        ));
    }
    acts.push(one(
        &["active", "ready_to_settle"],
        "can_dispute",
        "Dispute",
        command("dispute", ""),
        format!("Freeze contract #{id} until everybody in it agrees how it ends"),
        true,
    ));
    acts.push(one(
        &["disputed"],
        "can_agree",
        "Agree to Settle",
        command("agree", "=settle"),
        format!("Agree that contract #{id} pays out by its terms"),
        true,
    ));
    acts.push(one(
        &["disputed"],
        "can_agree",
        "Agree to Refund",
        command("agree", "=refund"),
        format!("Agree that contract #{id} gives back what was put in"),
        true,
    ));
    acts.push(one(
        &["draft", "offered"],
        "can_cancel",
        "Cancel",
        command("cancel", ""),
        format!("Cancel contract #{id}"),
        true,
    ));
    acts
}
