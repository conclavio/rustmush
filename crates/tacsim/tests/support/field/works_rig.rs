//! **Work at a port's works, driven** (doc 39 cut IN.5): the industry's schedules landed, and the port
//! tick that submits, delivers and settles an order.
#![allow(dead_code)]

use mush_core::{AuthoritativeSubmit, ModuleOp, ObjId};
use mush_testkit::TestWorld;
use tacsim::port::works::{WorksContract, WorksState};

use crate::driving_rig::{self, ic_now, run, store};

/// A rig whose works can be driven.
pub(crate) trait WorksRig {
    fn tw(&mut self) -> &mut TestWorld;
    fn land(&mut self, submit: &AuthoritativeSubmit) -> Result<(), String>;
    fn keep(&mut self, ops: Vec<ModuleOp>);
    fn token() -> [u8; 16];
}

impl WorksRig for driving_rig::Rig {
    fn tw(&mut self) -> &mut TestWorld {
        &mut self.tw
    }
    fn land(&mut self, submit: &AuthoritativeSubmit) -> Result<(), String> {
        driving_rig::land(self, submit)
    }
    fn keep(&mut self, ops: Vec<ModuleOp>) {
        driving_rig::keep(self, ops);
    }
    fn token() -> [u8; 16] {
        driving_rig::next_token()
    }
}

/// **Every due production occurrence**, landed as the server's schedule driver lands it (the
/// test world drives no schedule source of its own; IN.3's `produce`).
pub(crate) fn produce<R: WorksRig>(rig: &mut R) {
    for _ in 0..4_096 {
        let page = rig
            .tw()
            .engine()
            .discover_scheduled_actions(mush_core::ScheduleDriveCause::Live, None, 64)
            .expect("the due schedules");
        let Some(candidate) = page
            .candidates()
            .iter()
            .find(|c| c.action().key().owner.as_str() == "industry")
            .cloned()
        else {
            return;
        };
        let ingress =
            mush_core::scheduled_action_ingress(candidate.action(), candidate.advance(), 1)
                .expect("the schedule's ingress");
        let plan = rig
            .tw()
            .engine()
            .plan_scheduled_action(&candidate, &ingress)
            .expect("the schedule's plan");
        let (_, invocation, _) = plan.into_parts();
        let token = R::token();
        let (prepared, _) = rig
            .tw()
            .engine_mut()
            .prepare_registered_scheduled_authoritative_action(
                &candidate,
                &invocation,
                mush_core::CommitToken::from_bytes(token),
            )
            .expect("the occurrence prepares");
        let (ops, install) = prepared.into_parts();
        rig.tw()
            .engine_mut()
            .install_prepared_action(install)
            .expect("the occurrence installs");
        rig.keep(ops);
    }
}

/// Every submission staged, the industry's included (the rig's `drain` keeps tacsim's,
/// inventory's and the market's only), landed in order; the refusals.
pub(crate) fn pump<R: WorksRig>(rig: &mut R) -> Vec<String> {
    let mut queued = Vec::new();
    while let Some(submit) = rig.tw().engine_mut().take_authoritative_submit() {
        queued.push(*submit);
    }
    queued
        .iter()
        .filter_map(|submit| {
            rig.land(submit)
                .err()
                .map(|e| format!("{}: {e}", submit.action.key().id))
        })
        .collect()
}

/// One port fire (6 s on), production landed, everything staged landed.
pub(crate) fn works_fire<R: WorksRig>(rig: &mut R) -> Vec<String> {
    let t = rig.tw().world().now().saturating_add(6);
    rig.tw().set_now(t);
    let _ = rig.tw().fire_due(t.saturating_mul(1_000));
    produce(rig);
    pump(rig)
}

/// The IC clock to `target`, everything staged on the way landed (production included).
pub(crate) fn ic_to<R: WorksRig>(rig: &mut R, target: i64) {
    let rate = i64::from(driving_rig::world_rate(rig.tw()).max(1));
    let ahead = target.saturating_sub(ic_now(rig.tw())).max(0);
    let real = ((ahead + rate - 1) / rate).max(1);
    let t = rig.tw().world().now().saturating_add(real);
    rig.tw().set_now(t);
    let _ = rig.tw().fire_due(t.saturating_mul(1_000));
    let _ = pump(rig);
    produce(rig);
}

/// A `+works` command, its submissions landed and `fires` works fires after it.
pub(crate) fn works<R: WorksRig>(rig: &mut R, who: ObjId, line: &str, fires: usize) -> String {
    let out = run(rig.tw(), who, line);
    let refused = pump(rig);
    assert!(refused.is_empty(), "{line}: {refused:?}\n{out}");
    for _ in 0..fires {
        let _ = works_fire(rig);
    }
    out
}

/// Order `id`, as it stands.
pub(crate) fn contract(rig: &driving_rig::Rig, id: u64) -> WorksContract {
    match store(&rig.tw).works_contract(id) {
        Some(WorksState::Present(c)) => (**c).clone(),
        other => panic!("contract {id}: {other:?}"),
    }
}
