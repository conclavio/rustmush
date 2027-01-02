//! **The orders of the bridge, as `space.cockpit` lists them** (doc 53 unit CL.8d, Q-53-1).
//!
//! Each reader gets a row for every order that makes sense in the ship's present mode, with the
//! answer of the command's own check. The checks stand beside their commands in
//! [`super::commands`], which ask them too, so a row and its command cannot disagree. A row judges
//! what the reader has not typed yet, and of what is around her only what her sensors hold. The
//! command judges the rest. The rules for a client author are in `docs/interface/08-panel-feeds.md`.

use std::cell::OnceCell;

use mush_core::{CmdError, Ctx, ObjId, World};
use serde::Serialize;

use super::cockpit_frame::{CockpitFrame, FlightMode};
use super::commands as cmd;
use super::tick::SpaceBubbleBook;
use super::view::{FirePicture, MountFamily, MountState, fire_picture};
use crate::field::crew;

/// One order, for one reader.
#[derive(Clone, Debug, PartialEq, Eq, Serialize)]
pub struct OrderRow {
    /// The line that gives it, up to what the player picks.
    pub order: &'static str,
    /// Whether the command takes it from the reader now. `None` when this frame could not read
    /// what the command reads.
    pub can_give: Option<bool>,
    /// The place in [`OrderList::order_refusals`] of the line with which the command would refuse.
    #[serde(skip_serializing_if = "Option::is_none")]
    pub refusal: Option<usize>,
}

/// The orders of one reader.
#[derive(Clone, Debug, Default, PartialEq, Eq, Serialize)]
pub struct OrderList {
    /// A row for each order that makes sense in this mode.
    pub orders: Vec<OrderRow>,
    /// Each line that a row points to, once.
    pub order_refusals: Vec<String>,
}

impl OrderList {
    fn row(&mut self, order: &'static str, answer: Result<(), CmdError>) {
        let refusal = answer.err().map(|refusal| {
            let line = refusal.to_string();
            let known = self.order_refusals.iter().position(|told| *told == line);
            known.unwrap_or_else(|| {
                self.order_refusals.push(line);
                self.order_refusals.len() - 1
            })
        });
        self.orders.push(OrderRow {
            order,
            can_give: Some(refusal.is_none()),
            refusal,
        });
    }

    /// A row whose last check, `rest`, may be out of this frame's reach.
    fn row_with(
        &mut self,
        order: &'static str,
        answer: Result<(), CmdError>,
        rest: impl FnOnce() -> Option<Result<(), CmdError>>,
    ) {
        match answer.map(|()| rest()) {
            Ok(None) => self.orders.push(OrderRow {
                order,
                can_give: None,
                refusal: None,
            }),
            Ok(Some(rest)) => self.row(order, rest),
            Err(refusal) => self.row(order, Err(refusal)),
        }
    }
}

/// An answer that several rows share.
type Once = OnceCell<Option<String>>;

/// The answer in `kept`, or `ask`'s, which it then keeps.
fn once(kept: &Once, ask: impl FnOnce() -> Result<(), CmdError>) -> Result<(), CmdError> {
    let refusal = kept.get_or_init(|| ask().err().map(|refusal| refusal.to_string()));
    refusal
        .as_ref()
        .map_or(Ok(()), |line| Err(CmdError::msg(line.clone())))
}

/// The reader at the bridge of `hull`, and what many of their orders ask first.
struct Bridge<'w> {
    w: &'w World,
    hull: ObjId,
    reader: ObjId,
    /// The station they give orders from, or the line with which every order is refused.
    station: Result<cmd::BridgeRole, String>,
    drive: Once,
    licence: Once,
}

impl Bridge<'_> {
    /// Whether their station controls one of `channels`.
    fn may(&self, channels: &[&str]) -> Result<(), CmdError> {
        match &self.station {
            Ok(role) => cmd::require_channel(*role, channels),
            Err(line) => Err(CmdError::msg(line.clone())),
        }
    }

    /// Whether they may move a ship that can be moved.
    fn may_steer(&self) -> Result<(), CmdError> {
        self.may(&["movement"])?;
        once(&self.drive, || {
            cmd::ensure_hull_can_maneuver(self.w, self.hull)
        })
    }

    fn may_prospect(&self, channels: &[&str]) -> Result<(), CmdError> {
        self.may(channels)?;
        once(&self.licence, || {
            cmd::require_prospecting_licence(self.w, self.reader)
        })
    }
}

/// The orders of `hull` for `reader`, who is aboard her. `frame` is their frame, finished but for
/// this list, and says what is there to give an order about. Only `ctx` reads what a hold and a
/// rock are filled with.
pub(crate) fn orders_for(
    w: &World,
    hull: ObjId,
    reader: ObjId,
    frame: &CockpitFrame,
    ctx: Option<&Ctx<'_>>,
) -> OrderList {
    // What every order but a status read asks first.
    let every = crew::refusal(w, reader, crew::Gate::Operate)
        .map_or(Ok(()), |held| Err(CmdError::msg(held)))
        .and_then(|()| cmd::require_space_state_healthy(w));
    let mut list = OrderList::default();
    let every = every.map_err(|refusal| refusal.to_string());
    let answer = every.clone().map_err(CmdError::msg);
    let answer = answer.and_then(|()| cmd::may_assign_stations(w, hull, reader));
    list.row("+helm/station", answer);
    // A person with no station gives no other order.
    if frame.bridge.is_none() {
        return list;
    }
    let bridge = Bridge {
        w,
        hull,
        reader,
        station: every
            .and_then(|()| cmd::station_of(w, hull, reader).map_err(|refusal| refusal.to_string())),
        drive: Once::new(),
        licence: Once::new(),
    };
    if frame.mode != FlightMode::Adrift {
        list.row("+helm/emcon", bridge.may(&["sensors"]));
    }
    match frame.mode {
        FlightMode::Docked | FlightMode::Adrift => {}
        FlightMode::Passage => {
            let answer = bridge
                .may_steer()
                .and_then(|()| cmd::decouple_gate(w, hull));
            list.row("+helm/decouple", answer);
        }
        FlightMode::FreeFlight => free_flight_orders(&bridge, &mut list),
        FlightMode::Cluster => cluster_orders(&bridge, ctx, &mut list),
        FlightMode::Bubble => bubble_orders(&bridge, frame, &mut list),
    }
    let session = w
        .module_state::<SpaceBubbleBook>()
        .is_some_and(|book| book.docking_sessions.contains_key(&hull));
    if matches!(frame.mode, FlightMode::Passage | FlightMode::FreeFlight) {
        let answer = bridge
            .may_steer()
            .and_then(|()| cmd::refuse_second_docking(w, hull));
        list.row("+helm/dock", answer);
    }
    if session {
        list.row("+helm/dock abort", bridge.may_steer());
    }
    if frame.tow.is_none() && (frame.clamp.is_some() || holds_derelict(frame)) {
        let answer = bridge.may(&["movement"]).and_then(|()| {
            let derelict = cmd::derelict_to_tow(w, hull)?;
            cmd::tow_masses(w, hull, derelict).map(|_| ())
        });
        list.row("+helm/tow", answer);
    }
    if frame.tow.is_some() || frame.clamp.is_some() {
        list.row("+helm/tow release", bridge.may(&["movement"]));
    }
    list
}

/// Whether her sensors hold a derelict. One that they have not seen makes no row.
fn holds_derelict(frame: &CockpitFrame) -> bool {
    let mut contacts = frame.contacts.iter();
    contacts.any(|contact| contact["kind"] == "derelict")
}

fn free_flight_orders(bridge: &Bridge<'_>, list: &mut OrderList) {
    let (w, hull) = (bridge.w, bridge.hull);
    for order in ["+helm/heading", "+helm/roll", "+helm/guidance"] {
        list.row(order, bridge.may(&["movement"]));
    }
    for order in ["+helm/thrust", "+helm/burn"] {
        let answer = bridge
            .may_steer()
            .and_then(|()| cmd::refuse_while_docking(w, hull));
        list.row(order, answer);
    }
    list.row("+helm/thrust 0", bridge.may_steer());
    leg_orders(bridge, list);
}

/// The orders to a place that is far off: from free flight or from a cluster.
fn leg_orders(bridge: &Bridge<'_>, list: &mut OrderList) {
    let (w, hull) = (bridge.w, bridge.hull);
    let answer = bridge
        .may_steer()
        .and_then(|()| cmd::autopilot_gate(w, hull));
    list.row("+helm/autopilot", answer);
    let answer = bridge
        .may(&[])
        .and_then(|()| cmd::refuse_busy_channel(w, hull));
    list.row("+tac/hail", answer);
}

fn cluster_orders(bridge: &Bridge<'_>, ctx: Option<&Ctx<'_>>, list: &mut OrderList) {
    let (w, hull) = (bridge.w, bridge.hull);
    leg_orders(bridge, list);
    for order in ["+helm/approach", "+helm/match"] {
        let answer = bridge
            .may_steer()
            .and_then(|()| cmd::refuse_while_drones_are_out(w, hull, None));
        list.row(order, answer);
    }
    list.row("+mine/ping", bridge.may(&["sensors", "flight_ops"]));
    for order in ["+mine/stake", "+mine/contest"] {
        list.row(order, bridge.may_prospect(&[]));
    }

    let Some(session) = w
        .module_state::<SpaceBubbleBook>()
        .and_then(|book| book.cluster_sessions.get(&hull))
    else {
        return;
    };
    // The rock that both work on is the one that she is matched to.
    let cluster = session
        .matched_rock
        .and_then(|_| super::mining::cluster_by_id(w, &session.cluster));
    let rock = cluster.as_ref().zip(session.matched_rock);
    let rock = rock.and_then(|(cluster, letter)| cluster.rock(&letter.to_string()));
    let matched = |before: &str| {
        let rock = rock.ok_or_else(|| cmd::not_matched("<rock>", before))?;
        cmd::require_match(session, rock, before)?;
        Ok(rock)
    };
    let site = w
        .module_state::<SpaceBubbleBook>()
        .and_then(|book| book.cluster_sites.get(&session.cluster));
    // What both ask last: room in the hold, and ore in the rock, of whichever family.
    let ore = Once::new();
    let ore = || {
        let (ctx, rock) = (ctx?, rock?);
        let rock_vault = *site?.vaults.get(&rock.letter)?;
        let left = |family| cmd::refuse_empty_deposit(ctx, rock_vault, rock, family).map(|_| ());
        Some(once(&ore, || {
            let _ = cmd::refuse_full_hold(ctx, hull)?;
            let main = left(rock.spectral.primary_family());
            let mut families = rock.spectral.families().iter();
            if main.is_err() && families.any(|&family| left(family).is_ok()) {
                return Ok(());
            }
            main
        }))
    };
    let answer = bridge
        .may_prospect(&["flight_ops", "fire"])
        .and_then(|()| cmd::require_prospector(w, hull, cmd::LASER_REQUIRES))
        .and_then(|()| matched(cmd::BEFORE_LASER))
        .and_then(|_| cmd::refuse_second_laser(session));
    list.row_with("+mine/laser", answer, ore);
    let answer = bridge
        .may_prospect(&["flight_ops"])
        .and_then(|()| cmd::require_prospector(w, hull, cmd::DRONES_REQUIRE))
        .and_then(|()| matched(cmd::BEFORE_DRONES))
        .and_then(|rock| cmd::drone_slots(session, rock, 1).map(|_| ()));
    list.row_with("+mine/drones", answer, ore);
}

fn bubble_orders(bridge: &Bridge<'_>, frame: &CockpitFrame, list: &mut OrderList) {
    let (w, hull) = (bridge.w, bridge.hull);
    let Ok((active, ship)) = cmd::own_ship_in_bubble(w, hull) else {
        return;
    };
    for order in ["+helm/heading", "+helm/roll"] {
        list.row(order, bridge.may(&["movement"]));
    }
    let answer = bridge
        .may_steer()
        .and_then(|()| cmd::ensure_encounter_burn(w, hull))
        .and_then(|()| {
            if ship.at_return_reserve() {
                let (left, reserve) = (ship.delta_v_mps, ship.return_reserve_dv_mps);
                return Err(cmd::reserve_warning(left, reserve));
            }
            Ok(())
        });
    list.row("+helm/thrust", answer);
    list.row("+helm/thrust 0", bridge.may_steer());

    if holds_derelict(frame) {
        let answer = bridge
            .may_steer()
            .and_then(|()| cmd::validate_derelict_approach_gates(w, hull, cmd::Judged::Held));
        list.row("+helm/approach derelict", answer);
        let answer = bridge.may_steer().and_then(|()| {
            cmd::refuse_second_docking(w, hull)?;
            let target = cmd::resolve_docking_target(w, hull, "derelict")?;
            let now = w.world_ic_now().at;
            cmd::validate_docking_initiation_gates(w, hull, &target, now, cmd::Judged::Held)
        });
        list.row("+helm/dock derelict", answer);
    }
    if super::wreck_wait::stays(w, hull) {
        let answer = bridge.may(&["movement"]);
        let answer = answer.and_then(|()| super::wreck_wait::resume_gate(w, hull));
        list.row("+helm/resume", answer);
    }
    if frame.picket["hailed"] == true {
        for (order, gate) in [
            ("+helm/submit", cmd::submit_gate as fn(&World, ObjId) -> _),
            ("+helm/run", cmd::run_gate),
        ] {
            let answer = bridge.may(&["movement"]).and_then(|()| gate(w, hull));
            list.row(order, answer.map(|_| ()));
        }
    }
    let answer = bridge
        .may(&["damage_control"])
        .and_then(|()| cmd::next_repair(ship).map(|_| ()));
    list.row("+helm/repair", answer);
    let answer = bridge
        .may(&["damage_control", "movement"])
        .and_then(|()| cmd::coolant_gate(ship));
    list.row("+helm/coolant", answer);

    list.row("+tac/scan", bridge.may(&["sensors"]));
    let answer = bridge.may(&["sensors"]);
    let answer = answer.and_then(|()| cmd::ship_that_can_lock(w, hull).map(|_| ()));
    list.row("+tac/lock", answer);
    if ship.locked_target_id.is_some() {
        list.row("+tac/lock off", bridge.may(&["sensors"]));
    }
    list.row("+tac/hail", bridge.may(&[]));

    // Her lock as a mark, asked once for the three kinds of mount.
    let aim = bridge.may(&["fire"]).and_then(|()| {
        let (shooter, target) = cmd::resolve_detected_contact(w, hull, None)?;
        cmd::verify_hostile_fire_allowed(w, hull, &shooter, &target)?;
        fire_picture(&active.bubble, &shooter).ok_or_else(|| CmdError::msg(cmd::NO_SUCH_CONTACT))
    });
    let aim = aim.map_err(|refusal| refusal.to_string());
    for (order, family) in [
        ("+tac/beam", MountFamily::Laser),
        ("+tac/torp", MountFamily::Tubes),
        ("+tac/railgun", MountFamily::Spinal),
    ] {
        let answer = match &aim {
            Ok(picture) => may_fire(picture, family),
            Err(line) => Err(CmdError::msg(line.clone())),
        };
        list.row(order, answer);
    }
    list.row("+tac/pdc", bridge.may(&["fire"]));
    let answer = bridge.may(&["fire", "sensors"]);
    let answer = answer.and_then(|()| {
        let refusal = ship.decoy_refusal();
        refusal.map_or(Ok(()), |line| Err(CmdError::msg(line)))
    });
    list.row("+tac/decoy", answer);
}

/// Whether a mount of `family` answers an order to fire at her lock.
fn may_fire(picture: &FirePicture, family: MountFamily) -> Result<(), CmdError> {
    if cmd::mounts_to_fire(picture, family).any(|mount| mount.state == MountState::Ready) {
        return Ok(());
    }
    let held = cmd::first_hold(picture, family);
    Err(CmdError::msg(cmd::not_fired(family, held)))
}
