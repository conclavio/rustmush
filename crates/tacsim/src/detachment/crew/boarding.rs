//! A hired person uses the passenger service's existing physical boarding path.
use super::{CrewContract, CrewHandles, runtime::check_contract};
use mush_core::{Ctx, Flags, ObjId, ObjKind, World};

/// A hire who has nowhere to board: they are there.
const ABOARD: &str = "That crew member is already aboard your ship.";

/// **Whether `contract` is a standing hire of `actor`'s**, both of them in the world. A hire whose
/// exit is already owed has ended and cannot be re-boarded (P2-TSC-13).
fn own_hire(
    w: &World,
    actor: ObjId,
    npc: ObjId,
    contract: Option<&CrewContract>,
) -> Result<(), String> {
    let contract = contract
        .filter(|contract| {
            contract.employer == actor && !crate::field::crew::exit_applies(w, contract)
        })
        .ok_or("Crew or contract unavailable.")?;
    check_contract(npc, Some(contract))?;
    if w.module_state::<crate::TacsimStore>()
        .is_none_or(|store| !store.enabled())
        || w.get(actor)
            .is_none_or(|o| o.kind != ObjKind::Player || o.flags.contains(Flags::GOING))
        || w.get(npc)
            .is_none_or(|o| o.kind != ObjKind::Npc || o.flags.contains(Flags::GOING))
    {
        return Err("Crew or contract unavailable.".into());
    }
    Ok(())
}

/// The ship that `actor`'s hire `npc` would board now and the port she lies at, or none when they
/// are aboard her already.
fn alongside(w: &World, actor: ObjId, npc: ObjId) -> Result<Option<(ObjId, String)>, String> {
    let hull = crate::port::coop::helm_of(w, actor)
        .ok_or("You need a current ship to arrange crew boarding.")?
        .hull;
    let crate::port::ship::Berth::Docked { def, .. } = crate::port::ship::berth_of(w, hull) else {
        return Err("Arrange crew boarding at a port with your ship alongside.".into());
    };
    let port = def.venue.as_str().to_owned();
    if crate::port::voyage::voyage_blocks(w, hull)
        || !(crate::port::passenger::at_station(w, actor, &port)
            || crate::port::voyage::aboard(w, hull, actor))
    {
        return Err(
            "Arrange crew boarding from this port or aboard your ship, before filing clearance."
                .into(),
        );
    }
    if crate::detachment::planning::projection::physically_aboard(w, npc, hull) {
        return Ok(None);
    }
    if !crate::port::passenger::at_station(w, npc, &port) {
        return Err("That crew member is not at this departure port.".into());
    }
    Ok(Some((hull, port)))
}

/// **Whether `+sortie/board` brings `npc` aboard `actor`'s ship now.** Only the walk there is asked
/// when they go.
///
/// # Errors
///
/// The line the verb would answer.
pub(crate) fn may_board(
    w: &World,
    actor: ObjId,
    npc: ObjId,
    contract: &CrewContract,
) -> Result<(), String> {
    own_hire(w, actor, npc, Some(contract))?;
    let (hull, _) = alongside(w, actor, npc)?.ok_or(ABOARD)?;
    crate::port::passenger::has_bunk(w, npc, hull)
}

pub(super) fn board(
    ctx: &mut Ctx<'_>,
    npc: ObjId,
    handles: &CrewHandles,
) -> Result<String, String> {
    // Establish the caller's own agreement before consulting whereabouts.
    let contract = ctx
        .action_state(&handles.contracts, &npc)
        .map_err(|_| "Crew or contract unavailable.")?;
    own_hire(ctx.w, ctx.actor, npc, contract)?;
    if ctx.authoritative_pending(ctx.actor) || ctx.authoritative_commit_pending() {
        return Err("An authoritative request is already pending.".into());
    }
    let Some((hull, port)) = alongside(ctx.w, ctx.actor, npc)? else {
        return Ok(ABOARD.into());
    };
    crate::port::passenger::board_person(ctx, npc, hull, &port)?;
    mush_npc::notify_role_event(
        ctx,
        npc,
        "Your employer has arranged boarding. You have boarded their ship under your crew agreement; settle into the crew compartment.",
    );
    Ok(format!(
        "{} has come aboard {} under your crew contract.",
        crate::port::coop::name_of(ctx.w, npc),
        crate::port::coop::name_of(ctx.w, hull)
    ))
}
