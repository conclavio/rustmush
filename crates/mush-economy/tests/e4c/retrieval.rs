//! **Doc 41 cut RS.5** — the retrieval contract (Q-41-8) and the one-term debt (Q-41-13), driven
//! through a stand-in ruleset's commands over the real dispatch.
//!
//! - A retrieval is posted with its fee escrowed from the poster, joined by one acceptor (never
//!   the poster, never a second), and settles to the acceptor when its delivery fact holds; a
//!   cancelled one refunds the poster.
//! - A debt is due now; unpaid at its first sweep it is `Delinquent` and out of the due pool;
//!   `reinstate_debt` makes it due again (a reinstated one-shot is not due "never"), and
//!   `pay_debt` settles it in one post, refusing an account that cannot cover it.
use std::sync::atomic::{AtomicBool, Ordering};

use super::*;

/// Whether the delivery fact holds (one test at a time touches it: the file's own tests run
/// under nextest, one process each).
static DELIVERED: AtomicBool = AtomicBool::new(false);

/// The host's delivery fact, toggled by the test.
#[derive(Debug)]
struct Delivery;

impl FactProvider for Delivery {
    fn provider(&self) -> &str {
        "rs5"
    }
    fn resolve(
        &self,
        _w: &World,
        kind: &str,
        _id: &str,
        _revision: Option<u64>,
    ) -> Option<FactState> {
        (kind == "rs5.delivered" && DELIVERED.load(Ordering::SeqCst)).then_some(FactState {
            satisfied: true,
            actor: None,
            at: 0,
        })
    }
}

/// The ruleset standing in for tacsim: each command one seam.
struct RetrievalRuleset;

/// A dbref argument.
fn obj(word: &str) -> Result<ObjId, CmdError> {
    word.trim()
        .trim_start_matches('#')
        .parse()
        .map(ObjId)
        .map_err(|_| CmdError::msg("bad dbref"))
}

/// A number argument.
fn num(word: Option<&str>) -> Result<u64, CmdError> {
    word.unwrap_or("")
        .trim()
        .parse()
        .map_err(|_| CmdError::msg("bad number"))
}

impl GameModule for RetrievalRuleset {
    fn name(&self) -> &'static str {
        "rs5testruleset"
    }
    #[allow(clippy::too_many_lines)] // one command per seam
    fn register(&mut self, reg: &mut Registrar<'_>) -> Result<(), ModError> {
        reg.classify_commands(mush_core::CommandCompatibility::EconomyCarveOut);
        // `@rpost <hull>=<account> <fee>`: the actor posts.
        reg.command(
            CommandSpec {
                name: "@rpost".into(),
                shape: ArgShape::EqPair,
                help: "test".into(),
                ..CommandSpec::default()
            },
            Arc::new(|ctx: &mut Ctx<'_>| -> Result<(), CmdError> {
                let hull = obj(ctx.args.lhs())?;
                let rhs = ctx.args.rhs().unwrap_or_default().to_owned();
                let mut words = rhs.split_whitespace();
                let account = AccountId(num(words.next())?);
                let fee = i64::try_from(num(words.next())?).unwrap_or(i64::MAX);
                let deadline_ic = ctx.w.world_ic_now().at + 56 * 86_400;
                let id = mush_economy::post_retrieval(
                    ctx,
                    mush_economy::RetrievalSpec {
                        name: "Retrieval".into(),
                        poster: PrincipalId::Object(ctx.actor),
                        title_holder: None,
                        poster_account: account,
                        hull,
                        fee: mush_economy::Amount::from_minor(fee),
                        delivered: mush_economy::ExternalRef {
                            provider: "rs5".into(),
                            kind: "rs5.delivered".into(),
                            id: hull.0.to_string().into(),
                            revision: Some(1),
                        },
                        deadline_ic,
                    },
                )
                .map_err(|e| CmdError::msg(e.to_string()))?;
                ctx.out
                    .sys_to_actor(ctx.actor, "test", format!("posted {}", id.0));
                Ok(())
            }),
        )?;
        // `@raccept <contract>=<account>`: the actor accepts.
        reg.command(
            CommandSpec {
                name: "@raccept".into(),
                shape: ArgShape::EqPair,
                help: "test".into(),
                ..CommandSpec::default()
            },
            Arc::new(|ctx: &mut Ctx<'_>| -> Result<(), CmdError> {
                let id = ContractId(num(Some(ctx.args.lhs()))?);
                let account = AccountId(num(ctx.args.rhs())?);
                mush_economy::accept_retrieval(ctx, id, &PrincipalId::Object(ctx.actor), account)
                    .map_err(|e| CmdError::msg(e.to_string()))
            }),
        )?;
        // `@rjoin <contract>=<account> <bond> <term> [org]` (doc 48 cut EX.5): the actor joins
        // for themselves, or for the org named; a zero bond or term is none.
        reg.command(
            CommandSpec {
                name: "@rjoin".into(),
                shape: ArgShape::EqPair,
                help: "test".into(),
                ..CommandSpec::default()
            },
            Arc::new(|ctx: &mut Ctx<'_>| -> Result<(), CmdError> {
                let id = ContractId(num(Some(ctx.args.lhs()))?);
                let rhs = ctx.args.rhs().unwrap_or_default().to_owned();
                let mut words = rhs.split_whitespace();
                let account = AccountId(num(words.next())?);
                let bond = i64::try_from(num(words.next())?).unwrap_or(i64::MAX);
                let term = i64::try_from(num(words.next())?).unwrap_or(i64::MAX);
                let acceptor = match words.next() {
                    Some(org) => PrincipalId::Organization(mush_org::OrgId(num(Some(org))?)),
                    None => PrincipalId::Object(ctx.actor),
                };
                let terms = mush_economy::JoinTerms {
                    acceptor,
                    account,
                    bond: (bond > 0).then(|| mush_economy::Amount::from_minor(bond)),
                    term_ic: (term > 0).then_some(term),
                };
                // The gate that a panel asks says what the join then does (doc 53c CL.24).
                let gate = mush_economy::may_join_job(ctx.w, ctx.actor, id, &terms);
                let joined = mush_economy::join_job(ctx, id, terms);
                assert_eq!(gate, joined, "the gate and the join");
                joined.map_err(|e| CmdError::msg(e.to_string()))
            }),
        )?;
        // `@rcancel <contract>`.
        reg.command(
            CommandSpec {
                name: "@rcancel".into(),
                shape: ArgShape::Raw,
                help: "test".into(),
                ..CommandSpec::default()
            },
            Arc::new(|ctx: &mut Ctx<'_>| -> Result<(), CmdError> {
                let id = ContractId(num(Some(ctx.args.raw()))?);
                mush_economy::cancel_retrieval(ctx, id)
                    .map(|_| ())
                    .map_err(|e| CmdError::msg(e.to_string()))
            }),
        )?;
        // `@debt <debtor account>=<creditor account> <amount>`.
        reg.command(
            CommandSpec {
                name: "@debt".into(),
                shape: ArgShape::EqPair,
                help: "test".into(),
                ..CommandSpec::default()
            },
            Arc::new(|ctx: &mut Ctx<'_>| -> Result<(), CmdError> {
                let debit = AccountId(num(Some(ctx.args.lhs()))?);
                let rhs = ctx.args.rhs().unwrap_or_default().to_owned();
                let mut words = rhs.split_whitespace();
                let credit = AccountId(num(words.next())?);
                let amount = i64::try_from(num(words.next())?).unwrap_or(i64::MAX);
                let id = mush_economy::create_debt(
                    ctx,
                    debit,
                    credit,
                    mush_economy::Amount::from_minor(amount),
                    "rs5.debt",
                )
                .map_err(|e| CmdError::msg(e.to_string()))?;
                ctx.out
                    .sys_to_actor(ctx.actor, "test", format!("debt {}", id.0));
                Ok(())
            }),
        )?;
        // `@debtpay <id>` and `@debtback <id>`.
        reg.command(
            CommandSpec {
                name: "@debtpay".into(),
                shape: ArgShape::Raw,
                help: "test".into(),
                ..CommandSpec::default()
            },
            Arc::new(|ctx: &mut Ctx<'_>| -> Result<(), CmdError> {
                let id = mush_economy::ObligationId(num(Some(ctx.args.raw()))?);
                mush_economy::pay_debt(ctx, id, "rs5.debt")
                    .map(|_| ())
                    .map_err(|e| CmdError::msg(e.to_string()))
            }),
        )?;
        reg.command(
            CommandSpec {
                name: "@debtback".into(),
                shape: ArgShape::Raw,
                help: "test".into(),
                ..CommandSpec::default()
            },
            Arc::new(|ctx: &mut Ctx<'_>| -> Result<(), CmdError> {
                let id = mush_economy::ObligationId(num(Some(ctx.args.raw()))?);
                mush_economy::reinstate_debt(ctx, id, "rs5.debt")
                    .map(|_| ())
                    .map_err(|e| CmdError::msg(e.to_string()))
            }),
        )?;
        Ok(())
    }
}

/// The world: the economy with the delivery provider and a title issuer, and the ruleset.
fn boot() -> TestWorld {
    TestWorld::with_modules(vec![
        Box::new(
            mush_org::OrgModule::new()
                .with_capabilities(vocabulary())
                .with_scope_use(vec![Arc::new(mush_economy::EconomyScopeUse)]),
        ),
        Box::new(
            mush_economy::EconomyModule::with_custody(vec![])
                .with_facts(vec![Arc::new(Delivery)])
                .with_title_issuers(vec![SystemPrincipalId::new("wod.housing").expect("valid")]),
        ),
        Box::new(TitleIssuingRuleset),
        Box::new(RetrievalRuleset),
    ])
}

/// The number at the end of a reply (`posted 4`).
fn tail_number(reply: &str) -> u64 {
    reply
        .split_whitespace()
        .last()
        .and_then(|n| n.parse().ok())
        .unwrap_or_else(|| panic!("no number in {reply:?}"))
}

#[test]
fn rs5_a_retrieval_escrows_at_posting_takes_one_acceptor_and_pays_on_delivery() {
    DELIVERED.store(false, Ordering::SeqCst);
    let mut tw = boot();
    let r = run_rig(&mut tw, 10_000);
    let hull = thing(&mut tw, "Prospector");
    ok(
        &mut tw,
        GOD,
        &format!("@titleissue #{}=wod.housing #{}", hull.0, r.johnson.0),
    );
    // The fee escrowed at posting, from the poster's own account.
    let id = ContractId(tail_number(&ok(
        &mut tw,
        r.johnson,
        &format!("@rpost #{}={} 5250", hull.0, r.j_acct.0),
    )));
    let c = snap(&tw).contract(id).expect("posted").clone();
    assert_eq!(mush_economy::retrieval_contract_hull(&c), Some(hull));
    assert!(mush_economy::retrieval_acceptor(&c).is_none());
    assert_eq!(c.state, ContractState::Active, "in force at once");
    assert_eq!(
        snap(&tw)
            .account(r.j_acct)
            .expect("acct")
            .held_amount
            .minor(),
        5_250,
        "the fee is held"
    );
    // A stranger who does not own the account named, and the poster themself, are refused.
    err(
        &mut tw,
        r.runner,
        &format!("@raccept {}={}", id.0, r.j_acct.0),
    );
    err(
        &mut tw,
        r.johnson,
        &format!("@raccept {}={}", id.0, r.j_acct.0),
    );
    // The runner accepts; a second acceptor is refused.
    ok(
        &mut tw,
        r.runner,
        &format!("@raccept {}={}", id.0, r.r_acct.0),
    );
    let watcher_acct = account_of(&tw, r.watcher);
    err(
        &mut tw,
        r.watcher,
        &format!("@raccept {}={}", id.0, watcher_acct.0),
    );
    let c = snap(&tw).contract(id).expect("accepted").clone();
    assert_eq!(
        mush_economy::retrieval_acceptor(&c),
        Some(&PrincipalId::Object(r.runner))
    );
    assert!(c.fully_accepted(), "both bound to the joined consent");
    // No delivery, no pay.
    let now = tw.world().now();
    sweep_at(&mut tw, now + 120);
    assert_eq!(state(&tw, id), ContractState::Active);
    assert_eq!(bal(&tw, r.r_acct), 0);
    // Delivered: the sweep settles to the acceptor.
    DELIVERED.store(true, Ordering::SeqCst);
    sweep_at(&mut tw, now + 240);
    assert!(
        matches!(state(&tw, id), ContractState::Settled { .. }),
        "{:?}",
        state(&tw, id)
    );
    assert_eq!(bal(&tw, r.r_acct), 5_250, "the acceptor is paid the fee");
    assert_eq!(bal(&tw, r.j_acct), 10_000 - 5_250);
    DELIVERED.store(false, Ordering::SeqCst);
}

#[test]
fn rs5_a_cancelled_retrieval_refunds_the_poster_and_a_poor_poster_posts_nothing() {
    DELIVERED.store(false, Ordering::SeqCst);
    let mut tw = boot();
    let r = run_rig(&mut tw, 3_000);
    let hull = thing(&mut tw, "Prospector");
    ok(
        &mut tw,
        GOD,
        &format!("@titleissue #{}=wod.housing #{}", hull.0, r.johnson.0),
    );
    // Short of the fee: nothing stands.
    err(
        &mut tw,
        r.johnson,
        &format!("@rpost #{}={} 5250", hull.0, r.j_acct.0),
    );
    assert!(
        snap(&tw).contracts().all(|c| c.state.is_terminal()),
        "no live retrieval"
    );
    assert_eq!(
        snap(&tw).account(r.j_acct).expect("a").held_amount.minor(),
        0
    );
    // Not the title holder: refused.
    err(
        &mut tw,
        r.runner,
        &format!("@rpost #{}={} 100", hull.0, r.r_acct.0),
    );
    let id = ContractId(tail_number(&ok(
        &mut tw,
        r.johnson,
        &format!("@rpost #{}={} 2000", hull.0, r.j_acct.0),
    )));
    ok(
        &mut tw,
        r.runner,
        &format!("@raccept {}={}", id.0, r.r_acct.0),
    );
    ok(&mut tw, GOD, &format!("@rcancel {}", id.0));
    assert_eq!(state(&tw, id), ContractState::Cancelled);
    let now = tw.world().now();
    sweep_at(&mut tw, now + 120);
    assert_eq!(
        snap(&tw).account(r.j_acct).expect("a").held_amount.minor(),
        0
    );
    assert_eq!(bal(&tw, r.j_acct), 3_000, "the escrow came back");
    assert_eq!(bal(&tw, r.r_acct), 0);
}

#[test]
fn rs5_a_debt_goes_delinquent_unpaid_is_reinstated_due_now_and_paid_in_one_post() {
    let mut tw = boot();
    let r = run_rig(&mut tw, 0);
    // The runner owes Johnson 700, opened by the runner's own act (their own debit authority).
    let id = tail_number(&ok(
        &mut tw,
        r.runner,
        &format!("@debt {}={} 700", r.r_acct.0, r.j_acct.0),
    ));
    let debtor = PrincipalId::Object(r.runner);
    assert_eq!(
        mush_economy::debts_of(tw.world(), &debtor, &["rs5.debt"]).len(),
        1
    );
    // A stranger cannot open a debt on another's wallet.
    err(
        &mut tw,
        r.watcher,
        &format!("@debt {}={} 700", r.r_acct.0, r.j_acct.0),
    );
    // The first sweep finds nothing to take: a one-shot goes straight to Delinquent.
    let now = tw.world().now();
    sweep_at(&mut tw, now + 120);
    let o = snap(&tw)
        .obligation(mush_economy::ObligationId(id))
        .expect("the debt")
        .clone();
    assert_eq!(o.status, mush_economy::ObligationStatus::Delinquent);
    // Paying while short refuses with nothing written.
    err(&mut tw, r.runner, &format!("@debtpay {id}"));
    // Reinstated, it is due again now (not "never"), and the next sweep tries it once more.
    ok(&mut tw, r.runner, &format!("@debtback {id}"));
    let o = snap(&tw)
        .obligation(mush_economy::ObligationId(id))
        .expect("the debt")
        .clone();
    assert_eq!(o.status, mush_economy::ObligationStatus::Active);
    assert!(o.schedule.next_due <= tw.world().world_ic_now().at);
    // Funded, it is paid in one post.
    let faucet = snap(&tw)
        .accounts()
        .find(|x| matches!(x.owner, PrincipalId::System(_)))
        .expect("faucet")
        .id;
    ok(
        &mut tw,
        GOD,
        &format!("@econ/mint {faucet}={} 1000", r.r_acct.0),
    );
    ok(&mut tw, r.runner, &format!("@debtpay {id}"));
    let o = snap(&tw)
        .obligation(mush_economy::ObligationId(id))
        .expect("the debt")
        .clone();
    assert_eq!(o.status, mush_economy::ObligationStatus::Satisfied);
    assert_eq!(bal(&tw, r.r_acct), 300);
    assert_eq!(bal(&tw, r.j_acct), 700);
    assert!(mush_economy::debts_of(tw.world(), &debtor, &["rs5.debt"]).is_empty());
    // Paid once: a second pay is refused.
    err(&mut tw, r.runner, &format!("@debtpay {id}"));
}

/// A fresh poster with `funds` minted, and its account.
fn poster(tw: &mut TestWorld, name: &str, funds: i64) -> (ObjId, AccountId) {
    let who = tw.spawn_player(name);
    ok(tw, GOD, &format!("@account/open #{}=nuyen", who.0));
    let account = account_of(tw, who);
    let faucet = snap(tw)
        .accounts()
        .find(|x| matches!(x.owner, PrincipalId::System(_)))
        .expect("faucet")
        .id;
    ok(tw, GOD, &format!("@econ/mint {faucet}={account} {funds}"));
    (who, account)
}

/// A hull titled to `who`, and `who`'s retrieval of it for a fee of 1; the contract.
fn posted(tw: &mut TestWorld, who: ObjId, account: AccountId, n: usize) -> ContractId {
    let hull = thing(tw, &format!("Wreck {n}"));
    ok(
        tw,
        GOD,
        &format!("@titleissue #{}=wod.housing #{}", hull.0, who.0),
    );
    ContractId(tail_number(&ok(
        tw,
        who,
        &format!("@rpost #{}={} 1", hull.0, account.0),
    )))
}

/// **Doc 48 §4.3** (the second review, doc 48b), as doc 48 cut EX.5 splits the caps (Q-48-44): a
/// poster holding the sixteen open trade contracts §9 allows still posts a retrieval, because a
/// job counts against its own budget; a poster at the job budget posts no seventeenth job, and
/// nothing is written or held.
#[test]
fn rs5_a_poster_at_the_job_budget_posts_no_retrieval() {
    DELIVERED.store(false, Ordering::SeqCst);
    let mut tw = boot();
    let r = run_rig(&mut tw, 10_000);
    for n in 0..mush_economy::MAX_OPEN_CONTRACTS_PER_ISSUER {
        ok(&mut tw, r.johnson, &format!("@contract/draft Draft {n}"));
    }
    for n in 0..mush_economy::MAX_LIVE_JOBS_PER_PRINCIPAL {
        posted(&mut tw, r.johnson, r.j_acct, n);
    }
    let contracts = snap(&tw).contracts().count();
    let held = snap(&tw)
        .account(r.j_acct)
        .expect("acct")
        .held_amount
        .minor();
    let hull = thing(&mut tw, "One too many");
    ok(
        &mut tw,
        GOD,
        &format!("@titleissue #{}=wod.housing #{}", hull.0, r.johnson.0),
    );
    let refused = err(
        &mut tw,
        r.johnson,
        &format!("@rpost #{}={} 1", hull.0, r.j_acct.0),
    );
    assert!(
        refused.contains("that principal is already on the most live jobs allowed"),
        "{refused}"
    );
    assert_eq!(snap(&tw).contracts().count(), contracts, "nothing posted");
    assert_eq!(
        snap(&tw)
            .account(r.j_acct)
            .expect("acct")
            .held_amount
            .minor(),
        held,
        "nothing held"
    );
}

/// **Doc 48 §4.3** (the second review, doc 48b), as doc 48 cut EX.5 splits the caps (Q-48-44): an
/// acceptor already on the sixteen live jobs the budget allows joins no seventeenth, and the job
/// stays open for anyone else. (§9's party cap of a hundred is still asked at the join; jobs
/// alone no longer reach it.)
#[test]
fn rs5_an_acceptor_at_the_job_budget_joins_no_retrieval() {
    DELIVERED.store(false, Ordering::SeqCst);
    let mut tw = boot();
    let r = run_rig(&mut tw, 0);
    let cap = mush_economy::MAX_LIVE_JOBS_PER_PRINCIPAL;
    let mut jobs = Vec::new();
    for p in 0..2 {
        let (who, account) = poster(&mut tw, &format!("Poster{p}"), 1_000);
        for n in 0..cap / 2 + 1 {
            jobs.push(posted(&mut tw, who, account, p * cap + n));
        }
    }
    for id in &jobs[..cap] {
        ok(
            &mut tw,
            r.runner,
            &format!("@raccept {}={}", id.0, r.r_acct.0),
        );
    }
    let next = jobs[cap];
    let refused = err(
        &mut tw,
        r.runner,
        &format!("@raccept {}={}", next.0, r.r_acct.0),
    );
    assert!(
        refused.contains("that principal is already on the most live jobs allowed"),
        "{refused}"
    );
    let c = snap(&tw).contract(next).expect("the job").clone();
    assert!(
        mush_economy::retrieval_acceptor(&c).is_none(),
        "the job is still open"
    );
    // Anyone else may still take it.
    let watcher_acct = account_of(&tw, r.watcher);
    ok(
        &mut tw,
        r.watcher,
        &format!("@raccept {}={}", next.0, watcher_acct.0),
    );
}

// ---- Doc 48 cut EX.5: the generalised join ----------------------------------------------------

/// The faucet's account, to fund an acceptor.
fn faucet(tw: &TestWorld) -> AccountId {
    snap(tw)
        .accounts()
        .find(|x| matches!(x.owner, PrincipalId::System(_)))
        .expect("faucet")
        .id
}

/// A titled hull, Johnson's, and a retrieval on it for `fee`.
fn job(tw: &mut TestWorld, r: &Run, name: &str, fee: i64) -> ContractId {
    let hull = thing(tw, name);
    ok(
        tw,
        GOD,
        &format!("@titleissue #{}=wod.housing #{}", hull.0, r.johnson.0),
    );
    ContractId(tail_number(&ok(
        tw,
        r.johnson,
        &format!("@rpost #{}={} {fee}", hull.0, r.j_acct.0),
    )))
}

fn held(tw: &TestWorld, account: AccountId) -> i64 {
    snap(tw).account(account).expect("acct").held_amount.minor()
}

/// **The bond follows Q-48-13**: 20% of a fee above 10,000 cr, and none at or under it.
#[test]
fn ex5_a_job_asks_a_bond_of_a_fifth_above_ten_thousand_credits() {
    let bond = |minor| mush_economy::job_bond(mush_economy::Amount::from_minor(minor));
    assert_eq!(bond(1_000_000), None, "at 10,000 cr, no bond");
    assert_eq!(bond(1_000_001).map(|b| b.minor()), Some(200_000));
    assert_eq!(bond(2_000_000).map(|b| b.minor()), Some(400_000));
}

/// **A stranger joins a job, the join escrowing the bond; performance pays the fee and the
/// bond back.**
#[test]
fn ex5_a_bonded_join_escrows_the_bond_and_performance_pays_fee_and_bond() {
    DELIVERED.store(false, Ordering::SeqCst);
    let mut tw = boot();
    let r = run_rig(&mut tw, 3_000_000);
    let id = job(&mut tw, &r, "Prospector", 2_000_000);
    let tap = faucet(&tw);
    ok(
        &mut tw,
        GOD,
        &format!("@econ/mint {tap}={} 500000", r.r_acct),
    );
    ok(
        &mut tw,
        r.runner,
        &format!("@rjoin {}={} 400000 0", id.0, r.r_acct.0),
    );
    assert_eq!(held(&tw, r.r_acct), 400_000, "the bond is escrowed");
    let c = snap(&tw).contract(id).expect("joined").clone();
    let shape = mush_economy::job_shape(&c).expect("still a job");
    assert_eq!(shape.bond.map(|b| b.minor()), Some(400_000));
    assert_eq!(
        mush_economy::job_acceptor(&c),
        Some(&PrincipalId::Object(r.runner))
    );
    assert!(c.fully_accepted(), "both bound to the joined consent");
    assert_eq!(c.escrow.len(), 2, "the fee's hold and the bond's");
    DELIVERED.store(true, Ordering::SeqCst);
    let now = tw.world().now();
    sweep_at(&mut tw, now + 240);
    assert!(
        matches!(state(&tw, id), ContractState::Settled { .. }),
        "{:?}",
        state(&tw, id)
    );
    assert_eq!(held(&tw, r.r_acct), 0);
    assert_eq!(
        bal(&tw, r.r_acct),
        500_000 + 2_000_000,
        "the fee, and the bond back"
    );
    assert_eq!(bal(&tw, r.j_acct), 3_000_000 - 2_000_000);
    DELIVERED.store(false, Ordering::SeqCst);
}

/// **A job's term runs from acceptance, and a bonded job that is never performed forfeits the
/// bond to the poster.**
#[test]
fn ex5_a_term_runs_from_acceptance_and_an_unperformed_bond_is_forfeit() {
    DELIVERED.store(false, Ordering::SeqCst);
    let mut tw = boot();
    let r = run_rig(&mut tw, 3_000_000);
    let id = job(&mut tw, &r, "Prospector", 2_000_000);
    let tap = faucet(&tw);
    ok(
        &mut tw,
        GOD,
        &format!("@econ/mint {tap}={} 500000", r.r_acct),
    );
    // A term past the posted deadline (56 IC days) is refused, and writes nothing.
    err(
        &mut tw,
        r.runner,
        &format!("@rjoin {}={} 400000 {}", id.0, r.r_acct.0, 57 * 86_400),
    );
    assert!(mush_economy::job_acceptor(snap(&tw).contract(id).expect("c")).is_none());
    assert_eq!(held(&tw, r.r_acct), 0);
    let joined_at = tw.world().world_ic_now().at;
    ok(
        &mut tw,
        r.runner,
        &format!("@rjoin {}={} 400000 {}", id.0, r.r_acct.0, 28 * 86_400),
    );
    let deadline = snap(&tw)
        .contract(id)
        .and_then(|c| c.consent.deadline)
        .expect("a deadline");
    assert_eq!(
        deadline.at,
        joined_at + 28 * 86_400,
        "28 IC days from the acceptance, not from the posting"
    );
    // Past it, unperformed: the fee comes back and the bond goes with it.
    let now = tw.world().now();
    sweep_at(&mut tw, now + 29 * 86_400);
    assert!(
        state(&tw, id).is_terminal(),
        "expired: {:?}",
        state(&tw, id)
    );
    assert_eq!(
        bal(&tw, r.j_acct),
        3_000_000 + 400_000,
        "the fee back, and the bond"
    );
    assert_eq!(bal(&tw, r.r_acct), 500_000 - 400_000, "the bond is forfeit");
}

/// **A bond the acceptor cannot cover writes no join**: the job stays open for another.
#[test]
fn ex5_an_unfunded_bond_writes_no_join() {
    let mut tw = boot();
    let r = run_rig(&mut tw, 3_000_000);
    let id = job(&mut tw, &r, "Prospector", 2_000_000);
    err(
        &mut tw,
        r.runner,
        &format!("@rjoin {}={} 400000 0", id.0, r.r_acct.0),
    );
    let c = snap(&tw).contract(id).expect("c").clone();
    assert!(mush_economy::job_acceptor(&c).is_none(), "nobody joined");
    assert_eq!(c.escrow.len(), 1, "the fee's hold alone");
    let watcher = account_of(&tw, r.watcher);
    let tap = faucet(&tw);
    ok(&mut tw, GOD, &format!("@econ/mint {tap}={watcher} 400000"));
    ok(
        &mut tw,
        r.watcher,
        &format!("@rjoin {}={} 400000 0", id.0, watcher.0),
    );
}

/// **Org members with the spending capability accept for their org** (Q-48-58); a member
/// without it, or a stranger, is refused.
#[test]
fn ex5_an_org_member_with_the_spending_grant_accepts_for_the_org() {
    let mut tw = boot();
    let r = run_rig(&mut tw, 30_000);
    let id = job(&mut tw, &r, "Prospector", 20_000);
    ok(&mut tw, GOD, "@org/create Ironhold");
    let org = tw
        .world()
        .module_state::<mush_org::OrgStore>()
        .expect("orgs")
        .state()
        .orgs()
        .next()
        .expect("the org")
        .id;
    ok(&mut tw, GOD, "@account/open org:Ironhold=nuyen");
    let org_acct = snap(&tw)
        .accounts()
        .find(|a| a.owner == PrincipalId::Organization(org))
        .expect("the org's account")
        .id;
    // No grant: refused.
    err(
        &mut tw,
        r.runner,
        &format!("@rjoin {}={} 0 0 {}", id.0, org_acct.0, org.0),
    );
    ok(
        &mut tw,
        GOD,
        &format!("@org/grant #{}=Ironhold economy.account.post", r.runner.0),
    );
    // The watcher still holds nothing.
    err(
        &mut tw,
        r.watcher,
        &format!("@rjoin {}={} 0 0 {}", id.0, org_acct.0, org.0),
    );
    ok(
        &mut tw,
        r.runner,
        &format!("@rjoin {}={} 0 0 {}", id.0, org_acct.0, org.0),
    );
    let c = snap(&tw).contract(id).expect("c").clone();
    assert_eq!(
        mush_economy::job_acceptor(&c),
        Some(&PrincipalId::Organization(org)),
        "the org is the acceptor"
    );
    assert_eq!(
        c.consent.terms.remainder_to, org_acct,
        "paid to its own account"
    );
}

/// **Both caps on both paths** (Q-48-44, doc 48b G-5): a poster's live jobs count against the
/// job budget, apart from the trade issuer cap, and an acceptor's joins count against it too.
#[test]
fn ex5_the_job_budget_binds_post_and_join_apart_from_the_trade_cap() {
    let mut tw = boot();
    let r = run_rig(&mut tw, 10_000_000);
    let max = mush_economy::MAX_LIVE_JOBS_PER_PRINCIPAL;
    let ids: Vec<ContractId> = (0..max)
        .map(|i| job(&mut tw, &r, &format!("Hull {i}"), 1_000))
        .collect();
    // The seventeenth post is refused by the job budget.
    let hull = thing(&mut tw, "One too many");
    ok(
        &mut tw,
        GOD,
        &format!("@titleissue #{}=wod.housing #{}", hull.0, r.johnson.0),
    );
    let refused = err(
        &mut tw,
        r.johnson,
        &format!("@rpost #{}={} 1000", hull.0, r.j_acct.0),
    );
    assert!(refused.contains("most live jobs"), "{refused}");
    // Sixteen standing jobs leave the trade cap untouched: Johnson still drafts a contract.
    ok(&mut tw, r.johnson, "@contract/draft Extraction");
    // The runner joins all sixteen; the watcher's job would be the runner's seventeenth.
    for id in &ids {
        ok(
            &mut tw,
            r.runner,
            &format!("@rjoin {}={} 0 0", id.0, r.r_acct.0),
        );
    }
    let w_acct = account_of(&tw, r.watcher);
    let tap = faucet(&tw);
    ok(&mut tw, GOD, &format!("@econ/mint {tap}={w_acct} 10000"));
    let other = thing(&mut tw, "The watcher's");
    ok(
        &mut tw,
        GOD,
        &format!("@titleissue #{}=wod.housing #{}", other.0, r.watcher.0),
    );
    let theirs = ContractId(tail_number(&ok(
        &mut tw,
        r.watcher,
        &format!("@rpost #{}={} 1000", other.0, w_acct.0),
    )));
    let refused = err(
        &mut tw,
        r.runner,
        &format!("@rjoin {}={} 0 0", theirs.0, r.r_acct.0),
    );
    assert!(refused.contains("most live jobs"), "{refused}");
}
