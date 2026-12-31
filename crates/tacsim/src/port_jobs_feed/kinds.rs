//! What a job of each kind is about, for the `board` and the `work` of `port.jobs`.

use std::collections::BTreeSet;

use mush_core::{CanonicalId, ObjId, World};
use serde_json::{Value, json};

use crate::definitions::logistics::{MASS_KG, VOLUME_L};
use crate::detachment::crew::CrewDuty;
use crate::detachment::crew::wages::duty_word;
use crate::port::coop::name_of;
use crate::port::survey::SurveyOffer;
use crate::port_feed_wire::{merged, port_of_entry, port_of_venue_word, site_fields};
use crate::services::escort::{EscortJob, Journey, UNBOUND};
use crate::services::haul::{self, HaulJob};
use crate::store::TacsimStore;
use crate::surface::retrieval::{Lies, RetrievalOrder, RetrievalStage, lies};

/// A haul: the goods with what they weigh and the room they take, and the way they go.
pub(super) fn haul_json(w: &World, job: &HaulJob) -> Value {
    let good = w
        .module_state::<TacsimStore>()
        .and_then(TacsimStore::goods)
        .and_then(|goods| goods.good(&job.good));
    let whole = |measure: &str| {
        let each = good?.per_unit(&CanonicalId::new(measure).ok()?)?;
        Some(each.saturating_mul(job.quantity))
    };
    let mass_kg = whole(MASS_KG);
    let per_tonne = mass_kg
        .and_then(|kg| i64::try_from(kg).ok())
        .and_then(|kg| job.fee_minor.saturating_mul(1_000).checked_div(kg));
    json!({
        "good": job.good.as_str(),
        "good_label": haul::label(w, &job.good),
        "qty": job.quantity,
        "mass_kg": mass_kg,
        "volume_l": whole(VOLUME_L),
        "pay_per_tonne_minor": per_tonne,
        "from": port_of_venue_word(w, Some(&job.origin)),
        "to": port_of_venue_word(w, Some(&job.destination)),
    })
}

/// An escort: whom to stay near, and on what journey. Until somebody takes the haul that it was
/// posted for, nobody knows her.
pub(super) fn escort_json(w: &World, job: &EscortJob) -> Value {
    let journey = match &job.journey {
        Journey::Passage { from, to } => json!({
            "kind": "passage",
            "from": port_of_venue_word(w, Some(from)),
            "to": port_of_venue_word(w, Some(to)),
        }),
        Journey::Field { site } => {
            let site = CanonicalId::new(site.as_str()).ok();
            merged(json!({ "kind": "field" }), site_fields(w, site.as_ref()))
        }
    };
    json!({
        "hull_name": (job.protected != UNBOUND).then(|| name_of(w, job.protected)),
        "journey": journey,
    })
}

/// A survey: the block to sound.
pub(super) fn survey_json(w: &World, offer: &SurveyOffer) -> Value {
    let site = CanonicalId::new(offer.site).ok();
    merged(
        site_fields(w, site.as_ref()),
        json!({
            "block": char::from(b'A'.saturating_add(offer.block)).to_string(),
            "pocket_count": crate::port::survey::block_pocket_count(w, offer),
        }),
    )
}

/// A retrieval: which hull, where the board says that she lies, and the port that wants her.
///
/// The commands tell where she lies while the job is open or taken, and not once Tycho Mutual has it:
/// she can be aboard somebody's ship then.
pub(super) fn retrieval_json(w: &World, order: &RetrievalOrder) -> Value {
    let is_told = matches!(order.stage, RetrievalStage::Open | RetrievalStage::Accepted);
    let lies = is_told.then(|| match lies(w, order.hull) {
        Lies::Site(site) => merged(json!({ "kind": "site" }), site_fields(w, Some(&site))),
        Lies::Aboard(carrier) => json!({ "kind": "aboard", "carrier_name": name_of(w, carrier) }),
        Lies::Elsewhere => json!({ "kind": "elsewhere" }),
    });
    json!({
        "hull_id": order.hull.to_string(),
        "hull_name": name_of(w, order.hull),
        "lies": lies,
        "to": port_of_entry(w, Some(&order.destination)),
    })
}

/// The duties of somebody who works for a wage, by the words that `+sortie/available` takes.
pub(super) fn duties_json(duties: &BTreeSet<CrewDuty>) -> Value {
    json!(
        duties
            .iter()
            .map(|duty| duty_word(*duty))
            .collect::<Vec<_>>()
    )
}

/// A person whom the section names.
pub(super) fn person_json(w: &World, who: ObjId) -> Value {
    json!({ "id": who.to_string(), "name": name_of(w, who) })
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::port_feed_wire::test_rig::wired_world;
    use crate::surface::retrieval::RETRIEVAL_SCHEMA;
    use mush_org::PrincipalId;

    /// Where a lost hull lies is told as long as `+salvage/jobs` tells it. The ship that Tycho
    /// Mutual's job is about can be aboard another player's.
    #[test]
    fn where_a_hull_lies_is_told_only_while_the_command_tells_it() {
        let mut tw = wired_world();
        let hull = tw.spawn_player("Hull");
        for (stage, is_told) in [
            (RetrievalStage::Open, true),
            (RetrievalStage::Accepted, true),
            (RetrievalStage::House, false),
            (RetrievalStage::Delivered, false),
        ] {
            let order = RetrievalOrder {
                schema: RETRIEVAL_SCHEMA,
                hull,
                contract: 1,
                serial: 1,
                poster: PrincipalId::Object(hull),
                poster_account: 1,
                destination: CanonicalId::new("ceres_port").expect("a port"),
                fee_minor: 100,
                floor_minor: 0,
                posted_ic: 0,
                accept_by_ic: 0,
                acceptor: None,
                perform_by_ic: None,
                delivered: None,
                stage,
            };
            let lies = &retrieval_json(tw.world(), &order)["lies"];
            assert_eq!(!lies.is_null(), is_told, "{stage:?}: {lies}");
        }
    }
}
