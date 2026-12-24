//! The `crew_for_hire` section of `port.jobs`: the people that `+sortie/crew` offers the reader in the
//! room where they stand.

use mush_core::{HookReadContext, ObjId};
use mush_economy::Amount;
use mush_org::PrincipalId;
use serde_json::{Value, json};

use super::gate_json;
use super::kinds::{duties_json, person_json};
use crate::detachment::crew::{offers_to, wages};
use crate::port::board::money;
use crate::port_feed_wire::{NO_CAP, capped, marked, merged, principal_json};
use crate::port_tick::Read;

pub(super) fn build_crew_for_hire_json(hook: &HookReadContext<'_>, actor: ObjId) -> Value {
    let w = hook.world();
    let (offers, dark) = offers_to(hook, actor, Read::Current);
    let allowed = wages::hiring_gate(w, actor);
    let list = capped(offers, NO_CAP, |offer| {
        let wage = wages::daily_wage(w, &offer.terms);
        let payee = wages::payee(w, &offer.terms)
            .map(|(org, _)| principal_json(w, &PrincipalId::Organization(org)));
        let row = json!({
            "person": person_json(w, offer.npc),
            "rank": wages::rank(wages::officer(&offer.terms)),
            "duties": duties_json(&offer.terms.duties),
            "daily_wage_minor": wage.map(Amount::minor),
            "daily_wage_text": wage.map(|wage| money(w, wage)),
            "payee": payee,
            "terms_hash": offer.terms_hash.to_hex(),
        });
        merged(row, gate_json("hire", Some(allowed(&offer.terms))))
    });
    marked(list, dark)
}
