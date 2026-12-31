//! **The billets of one person**, as `+stations` lists them and as a panel feed sends them, with
//! what `+focus`, `@station/handoff` and `@station/release` would answer that person now.

use mush_core::{CmdError, MatchErr, ObjId, World};
use smol_str::SmolStr;

use crate::commands::{
    can_see_station_unit, console_in_reach, focused_station_of, is_admin, may_focus,
};
use crate::data::{SpatialState, StationId};
use crate::focus::{MAX_BILLETS_LISTED, proxy_drive_of};
use crate::station::{NO_SUCH_STATION, may_hand_off, may_release};

/// One station that a person has a seat at.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Billet {
    /// The unit it is on.
    pub unit: ObjId,
    /// The station.
    pub station: StationId,
    /// What the station is for, `None` when the unit no longer has it.
    pub role: Option<SmolStr>,
    /// The crew member whom the person directs from it (E7 cut 11, D8). The seat is then that crew
    /// member's, and `+seat/leave` gives it up.
    pub directs: Option<ObjId>,
    /// Whether the person drives it now.
    pub focused: bool,
}

/// A person's billets: their own, then the seat of the crew member they direct.
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct Billets {
    /// At most [`MAX_BILLETS_LISTED`] of their own, and the seat.
    pub rows: Vec<Billet>,
    /// How many there are.
    pub total: usize,
}

/// **The billets of `actor`.** The walk is bounded by their own seats (`seats_by_actor`), never by
/// every unit's.
#[must_use]
pub fn billets_of(w: &World, actor: ObjId) -> Billets {
    let state = w.module_state::<SpatialState>();
    let own = state.and_then(|state| state.derived.seats_by_actor.get(&actor));
    let role = |unit: ObjId, station: &StationId| {
        let stations = &state?.stations.get(&unit)?.stations;
        stations.get(station).map(|spec| spec.role.clone())
    };
    let focused = focused_station_of(w, actor);
    let mut rows: Vec<Billet> = own
        .into_iter()
        .flatten()
        .take(MAX_BILLETS_LISTED)
        .map(|(unit, station)| Billet {
            unit: *unit,
            station: station.clone(),
            role: role(*unit, station),
            directs: None,
            focused: focused.as_ref() == Some(&(*unit, station.clone())),
        })
        .collect();
    let mut total = own.map_or(0, std::collections::BTreeSet::len);
    if let Some(drive) = proxy_drive_of(w, actor) {
        total = total.saturating_add(1);
        rows.push(Billet {
            role: role(drive.unit, &drive.station),
            unit: drive.unit,
            station: drive.station,
            directs: Some(drive.npc),
            focused: true,
        });
    }
    Billets { rows, total }
}

/// What the three commands on one billet would answer now: taken, or refused in these words.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct BilletGates {
    /// `+focus <unit>/<station>`.
    pub focus: Result<(), String>,
    /// `@station/handoff <unit>/<station>`.
    pub hand_off: Result<(), String>,
    /// `@station/release <unit>/<station>`.
    pub release: Result<(), String>,
}

/// **The gates of `actor`'s `billet`.** `perceives` answers whether the first may perceive the
/// second, by the live hooks.
#[must_use]
pub fn gates_of(
    w: &World,
    perceives: &dyn Fn(ObjId, ObjId) -> bool,
    actor: ObjId,
    billet: &Billet,
) -> BilletGates {
    let (unit, station) = (billet.unit, &billet.station);
    let held = crate::journey::operator_restraint(w, actor);
    let staff = is_admin(w, actor);
    let seen = !staff && can_see_station_unit(w, perceives, actor, unit, station);
    let gate = |check: &dyn Fn() -> Result<(), CmdError>| match &held {
        Some(why) => Err(why.clone()),
        None => check().map_err(|refusal| refusal.to_string()),
    };
    let known = || {
        if seen || (staff && perceives(actor, unit)) {
            return Ok(());
        }
        Err(CmdError::msg(NO_SUCH_STATION))
    };
    BilletGates {
        focus: gate(&|| {
            may_focus(w, actor)?;
            if !seen && !staff {
                return Err(MatchErr::NoMatch.into());
            }
            console_in_reach(w, actor, unit, station).map(drop)
        }),
        hand_off: gate(&|| {
            known()?;
            may_hand_off(w, actor, unit, station).map(drop)
        }),
        release: gate(&|| {
            known()?;
            may_release(w, actor, unit, station).map(drop)
        }),
    }
}
