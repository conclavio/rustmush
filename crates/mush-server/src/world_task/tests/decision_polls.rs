//! What a decision poll may carry over to the next one: nothing that a wake can change.
#![cfg(test)]

use super::*;

/// Commit the lease that `drive` staged, as the world loop does on its receipt.
async fn commit_driven_lease(
    engine: &mut Engine,
    store: &dyn AuthoritativeStore,
    drive: Result<DurableDecisionDrive, String>,
) {
    let DurableDecisionDrive::Staged(_dispatch) = drive.expect("decision drive") else {
        panic!("ready decision did not stage a lease")
    };
    let (bundle, installation) = engine
        .take_staged_action()
        .expect("lease admission")
        .expect("staged lease action")
        .into_parts();
    store
        .reserve_authoritative_intent((*bundle).clone())
        .await
        .expect("lease intent");
    store
        .reconcile_authoritative(bundle.token(), bundle.bundle_hash())
        .await
        .expect("lease reconcile");
    engine
        .install_composed_action(installation)
        .expect("the fixture installs");
}

/// A poll that sees two Ready decisions leases one of them; a wake may lease the other
/// before the next poll. That poll must not act on what the first one saw: the finished
/// lease preflights as `Finalized`, and the driver's error freezes the decision owner.
#[tokio::test]
async fn a_wake_between_polls_does_not_replay_a_stale_decision_candidate() {
    let (mut engine, registration, capture_plan, keys) = decision_harness(30);
    let deadline = engine.world.now() + 60;
    let store = InMemoryStore::new();
    let mut armed = Vec::new();
    for salt in [0x36_u8, 0x37] {
        armed.push(arm_decision_capture(
            &engine,
            &keys,
            &registration,
            &capture_plan,
            salt,
            deadline,
        ));
        commit_armed_capture(&mut engine, &store, &registration, salt + 0x10).await;
    }
    let mut providers = DecisionProviderRegistry::new();
    providers
        .register(Arc::new(RecordingDecisionProvider {
            owner: OwnerId::new(DECISION_HARNESS_OWNER).expect("static harness owner"),
            calls: Arc::new(AtomicUsize::new(0)),
            called: Arc::new(tokio::sync::Notify::new()),
        }))
        .expect("decision provider registration");
    let (completion_tx, _completion_rx) = mpsc::channel(MAX_DECISION_COMPLETIONS);
    let dispatcher = Arc::new(
        DecisionDispatcher::new(Arc::new(providers), 1, completion_tx)
            .expect("decision dispatcher"),
    );
    let mut driver = DurableDecisionDriver::new(1, dispatcher);

    let polled = driver.drive_one(&mut engine, &store, None).await;
    commit_driven_lease(&mut engine, &store, polled).await;

    let is_ready = |engine: &Engine, pending: &PendingDecision| {
        matches!(
            engine
                .action_state()
                .get(&registration.families.pending, &pending.id)
                .expect("pending decision read")
                .expect("pending decision")
                .status,
            PendingDecisionStatus::Ready { .. }
        )
    };
    let mut woken = 0;
    for pending in &armed {
        if !is_ready(&engine, pending) {
            continue;
        }
        let wake = DecisionWakeDispatch::for_test(
            OwnerId::new(DECISION_HARNESS_OWNER).expect("static harness owner"),
            mush_core::DecisionWake {
                id: pending.id,
                revision: pending.revision,
                prompt_digest: pending.prompt_digest,
            },
        );
        let driven = driver.drive_one(&mut engine, &store, Some(&wake)).await;
        commit_driven_lease(&mut engine, &store, driven).await;
        woken += 1;
    }
    assert_eq!(woken, 1, "the poll leases exactly one of the two");

    for _ in 0..4 {
        let drive = driver.drive_one(&mut engine, &store, None).await;
        assert!(
            matches!(drive, Ok(DurableDecisionDrive::Idle)),
            "a leased decision was driven again: {:?}",
            drive.err()
        );
    }
}
