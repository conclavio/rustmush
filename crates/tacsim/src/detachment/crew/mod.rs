//! Port hiring records for real NPCs. Boarding remains ordinary movement.
pub(crate) mod boarding;
mod commands;
pub mod content;
pub mod discharge;
pub(crate) mod hires;
pub(crate) mod personnel;
mod runtime;
pub mod wages;

pub(crate) use commands::describe as describe_terms;
pub(crate) use commands::{SWITCHES, command, handles};

use crate::port_tick::{Read, Reads};
use mush_core::{CanonicalHash, CanonicalId, ClockRef, ClockStamp, GOD, ObjId, ObjKind, World};
pub use mush_tactics::field_ops::NpcMissionScope;
pub use runtime::{
    CAPTURED_ACTION, CapturedHandles, CrewHandles, action_descriptor, captured_action_descriptor,
    captured_outcome_descriptor, outcome_descriptor, register, register_captured,
};
pub(crate) use runtime::{FAMILY, shown_offer, submit_captured, was_shown_any};
use serde::{Deserialize, Serialize};
use std::collections::{BTreeMap, BTreeSet};

/// Staff-authored standing offer, representing the NPC's consent to these terms.
pub const OFFER_ATTR: &str = "crew:offer";
pub const MAX_CONTRACT_BYTES: usize = 4096;
const MAX_ROOM_CONTENTS: usize = 256;
const MAX_OFFERS: usize = 32;

#[derive(Clone, Copy, Debug, PartialEq, Eq, PartialOrd, Ord, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum CrewDuty {
    Mining,
    Combat,
    Recovery,
    /// Doc 48 cut EX.7 (Q-48-14, doc 38 Q-38-15): the technician, a crew-hire kind. No sortie
    /// activates for it; it is hired and paid like the others.
    Technician,
}

#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct HireTerms {
    pub schema: u16,
    pub port: CanonicalId,
    pub mission_scope: NpcMissionScope,
    pub duties: BTreeSet<CrewDuty>,
}
impl HireTerms {
    pub fn validate(&self) -> Result<(), String> {
        if self.schema != 1 || self.duties.is_empty() || self.duties.len() > 4 {
            return Err("Invalid NPC crew terms.".into());
        }
        Ok(())
    }
    pub fn digest(&self) -> Result<CanonicalHash, String> {
        self.validate()?;
        let value = serde_json::to_value(self).map_err(|_| "Invalid NPC crew terms.")?;
        CanonicalHash::for_canonical_value("tacsim.crew_terms.v1", 1, &value, 2048)
            .map_err(|_| "Invalid NPC crew terms.".into())
    }
}

#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct CrewContract {
    pub schema: u16,
    pub npc: ObjId,
    pub employer: ObjId,
    pub hired_at: ClockStamp,
    pub terms: HireTerms,
    pub terms_hash: CanonicalHash,
}
impl CrewContract {
    pub fn validate(&self) -> Result<(), String> {
        if self.schema != 1
            || self.npc.0 == 0
            || self.employer.0 == 0
            || self.npc == self.employer
            || !matches!(self.hired_at.clock, ClockRef::WorldIc { generation } if generation > 0)
            || self.terms.digest()? != self.terms_hash
        {
            return Err("Invalid NPC crew contract.".into());
        }
        Ok(())
    }
}

#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub(crate) struct HireOffer {
    pub(crate) npc: ObjId,
    room: ObjId,
    pub(crate) terms: HireTerms,
    pub(crate) terms_hash: CanonicalHash,
}
fn present(world: &World, actor: ObjId, kind: ObjKind) -> Option<ObjId> {
    let object = world.get(actor)?;
    if object.kind != kind
        || !crate::marks::in_the_open(world, actor)
        || mush_sim::deployed::is_custodied(world, actor)
    {
        return None;
    }
    let room = object.location?;
    world
        .get(room)
        .filter(|room| room.kind == ObjKind::Room && room.contents.contains(&actor))?;
    Some(room)
}

/// **The offer `npc` stands behind in `room`**, or `None` while they are not for hire: they must
/// be present there, at a hangar port, on staff's own terms, owed no exit, and under no contract
/// (`contracted`, asked last). The one check `+sortie/crew` and the `#` mark over a person share.
fn standing_offer(
    world: &World,
    room: ObjId,
    npc: ObjId,
    contracted: impl FnOnce(ObjId) -> Result<bool, String>,
) -> Result<Option<HireOffer>, String> {
    if present(world, npc, ObjKind::Npc) != Some(room) {
        return Ok(None);
    }
    let Some(value) = world
        .get(npc)
        .and_then(|npc| npc.attrs.get(OFFER_ATTR))
        .filter(|attr| attr.owner == GOD)
        .and_then(mush_core::Attr::as_json)
        .filter(|value| mush_core::canonical_json_bytes_with_limit(value, 2048).is_ok())
    else {
        return Ok(None);
    };
    let Ok(terms) = serde_json::from_value::<HireTerms>(value.clone()) else {
        return Ok(None);
    };
    let Ok(terms_hash) = terms.digest() else {
        return Ok(None);
    };
    let at_port = crate::port::market::ports(world)
        .iter()
        .any(|(_, port, _)| {
            port.venue == terms.port
                && crate::port::ship::is_hangar_port(port)
                && world
                    .module_state::<mush_atlas::AtlasState>()
                    .is_some_and(|atlas| {
                        atlas
                            .records
                            .roomgeo
                            .get(&room)
                            .is_some_and(|geo| geo.key.pack == port.area)
                    })
        });
    if !at_port || crate::field::npc_exit_of(world, npc).is_some() || contracted(npc)? {
        return Ok(None);
    }
    Ok(Some(HireOffer {
        npc,
        room,
        terms,
        terms_hash,
    }))
}

/// Inspect only the current port room, never all NPCs or an embarkation log.
fn offers(
    world: &World,
    actor: ObjId,
    mut contracted: impl FnMut(ObjId) -> Result<bool, String>,
) -> Result<Vec<HireOffer>, String> {
    if world
        .module_state::<crate::TacsimStore>()
        .is_none_or(|s| !s.enabled())
    {
        return Err("NPC hiring unavailable.".into());
    }
    let room = present(world, actor, ObjKind::Player).ok_or("No crew available here.")?;
    let contents = &world.get(room).ok_or("No crew available here.")?.contents;
    if contents.len() > MAX_ROOM_CONTENTS {
        return Err("Crew hiring room is too busy.".into());
    }
    let mut result = Vec::new();
    for npc in contents {
        let Some(offer) = standing_offer(world, room, *npc, &mut contracted)? else {
            continue;
        };
        result.push(offer);
        if result.len() > MAX_OFFERS {
            return Err("Crew hiring pool is too large.".into());
        }
    }
    result.sort_by_key(|offer| offer.npc);
    Ok(result)
}

/// **The offers that `+sortie/crew` shows `viewer` where they stand**, and whether some of them cannot
/// be read.
pub(crate) fn offers_to(ctx: &impl Reads, viewer: ObjId, read: Read) -> (Vec<HireOffer>, bool) {
    let world = ctx.world();
    if present(world, viewer, ObjKind::Player).is_none() {
        return (Vec::new(), false);
    }
    let Some(handles) = world.module_state::<CrewHandles>() else {
        return (Vec::new(), true);
    };
    let found = offers_seen(ctx, handles, viewer, read);
    let dark = found.is_err();
    (found.unwrap_or_default(), dark)
}

/// [`offers`] of those whom `viewer` sees: a person whom a `Perceive` hook hides from them has none.
fn offers_seen(
    ctx: &impl Reads,
    handles: &CrewHandles,
    viewer: ObjId,
    read: Read,
) -> Result<Vec<HireOffer>, String> {
    let world = ctx.world();
    let mut found = offers(world, viewer, |npc| match read {
        Read::Current => {
            let contract = ctx
                .record(&handles.contracts, &npc)
                .map_err(|error| error.to_string())?;
            runtime::check_contract(npc, contract)
        }
        Read::Conversation => hires::is_hired(world, npc),
    })?;
    found.retain(|offer| ctx.perceives(viewer, offer.npc));
    Ok(found)
}

/// **Who is for hire where `viewer` stands**, each with the line their `#` mark carries.
/// It is the list that `+sortie/crew` prints, so where the command refuses there is nobody.
pub(crate) fn for_hire(ctx: &impl Reads, viewer: ObjId, read: Read) -> BTreeMap<ObjId, String> {
    offers_to(ctx, viewer, read)
        .0
        .into_iter()
        .map(|offer| {
            (
                offer.npc,
                format!("Available for crew ({})", describe_terms(&offer.terms)),
            )
        })
        .collect()
}

#[cfg(test)]
mod tests;
