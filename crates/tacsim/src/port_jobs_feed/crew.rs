//! The `crew` section of `port.jobs`: the people whom the reader has hired, as `+sortie/contract` tells
//! their employer of each.
//!
//! [`super::crew_changed`] is told of a hire that begins or ends by the index of the hires
//! (`detachment::crew::hires`), and of a wage by [`super::JobEconomyObserver`].

use mush_core::{HookReadContext, ObjId, World};
use mush_economy::Amount;
use mush_org::PrincipalId;
use serde_json::{Value, json};

use super::gate_json;
use super::kinds::{duties_json, person_json};
use crate::detachment::crew::discharge::{Standing, may_discharge, standing};
use crate::detachment::crew::{CrewContract, boarding, hires, wages};
use crate::port::board::money;
use crate::port::boarding::may_unseat;
use crate::port::coop::name_of;
use crate::port_feed_wire::{NO_CAP, capped, marked, merged, port_of_venue_word, principal_json};
use crate::services::escort::holds;

pub(super) fn build_crew_json(hook: &HookReadContext<'_>, actor: ObjId) -> Value {
    let (contracts, dark) = hires::of(hook, actor);
    let list = capped(contracts, NO_CAP, |contract| {
        hire_json(hook, actor, &contract)
    });
    marked(list, dark)
}

fn hire_json(hook: &HookReadContext<'_>, actor: ObjId, contract: &CrewContract) -> Value {
    let w = hook.world();
    let (npc, terms) = (contract.npc, &contract.terms);
    let wage = wages::wage_of(w, contract);
    let payee = wage
        .and(wages::payee(w, terms))
        .map(|(org, _)| principal_json(w, &PrincipalId::Organization(org)));
    let arrears = wages::arrears_of(w, actor, npc);
    let row = json!({
        "person": person_json(w, npc),
        "rank": wages::rank(wages::officer(terms)),
        "duties": duties_json(&terms.duties),
        "hired_ic": contract.hired_at.at,
        "hired_in": port_of_venue_word(w, Some(terms.port.as_str())),
        "daily_wage_minor": wage.map(Amount::minor),
        "daily_wage_text": wage.map(|wage| money(w, wage)),
        "payee": payee,
        "arrears_minor": arrears,
        "arrears_text": money(w, Amount::from_minor(arrears)),
        "location": location_json(w, actor, npc),
    });
    [
        gate_json("board", Some(boarding::may_board(w, actor, npc, contract))),
        gate_json("unseat", Some(may_unseat(hook, actor, npc, contract))),
        gate_json("discharge", Some(may_discharge(hook, actor, npc, contract))),
    ]
    .into_iter()
    .fold(row, merged)
}

/// Where `npc` is, as far as their employer may know it: a ship or a unit goes by name only when the
/// employer answers for her, and nobody says who holds a captive.
fn location_json(w: &World, employer: ObjId, npc: ObjId) -> Value {
    if crate::field::crew_of(w, npc).is_some_and(|record| record.hold().is_some()) {
        return json!({ "kind": "captured" });
    }
    match standing(w, npc) {
        Standing::Ship(hull) if holds(w, employer, hull) => {
            json!({ "kind": "ship", "hull_id": hull.to_string(), "hull_name": name_of(w, hull) })
        }
        Standing::Unit(unit) if holds(w, employer, unit) => {
            json!({ "kind": "unit", "unit_id": unit.to_string(), "unit_name": name_of(w, unit) })
        }
        Standing::Ashore => match wages::port_here(w, npc) {
            Some(venue) => merged(
                json!({ "kind": "port" }),
                port_of_venue_word(w, Some(&venue)),
            ),
            None => json!({ "kind": "elsewhere" }),
        },
        Standing::Ship(_) | Standing::Unit(_) => json!({ "kind": "elsewhere" }),
    }
}
