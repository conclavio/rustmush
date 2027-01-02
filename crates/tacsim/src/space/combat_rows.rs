//! **What a crew is told about the shots of a fight** (doc 53 unit CL.8, Q-53-16).
//!
//! The kernel makes a [`SpaceCombatEvent`] for each shot of every ship in the bubble. This module
//! turns the events into rows for one crew, and gives that crew only what their own sensors held
//! when it happened (`Tracks`). The frame carries a crew's last rows, and each row's own `text` is
//! the line that they read once, so the two cannot differ. Both go to the same people (`tell`).
//!
//! What the sensors hold is asked of the functions that fill the frame's `contacts`. A crew reads:
//!
//! - of a torpedo that they hold, that it was launched and that it was stopped;
//! - of a hit on their own ship, the section;
//! - of a hit on a ship that they hold, that she was hit, and by what only when they hold the shot;
//! - of a ship that they hold, that she is disabled.
//!
//! No sensor holds a railgun round in flight, so only the crew that fired it is told of the shot.

use std::collections::{BTreeMap, BTreeSet};

use mush_core::{Ctx, ObjId};
use serde::{Deserialize, Serialize};

use super::bubble::{LocalSpaceBubble, SpaceCombatEvent};
use super::commands::{crew_to_tell, is_bubble_ship_detected, is_bubble_torpedo_detected};
use super::tick::{ActiveInterdictionBubble, SpaceBubbleBook};

/// How many rows a frame carries. A client that misses some frames still finds each row in a later
/// one.
pub const COMBAT_ROWS_KEPT: usize = 12;

/// What a row tells.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum CombatKind {
    /// Torpedoes or a railgun round left a ship. A laser has no launch: its shot lands at once.
    Launch,
    /// Shots landed on `target`.
    Hit,
    /// Torpedoes were stopped short of `target`.
    Intercept,
    /// `target` is out of the fight.
    Disabled,
}

/// What was fired.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum CombatArm {
    /// A torpedo.
    Torpedo,
    /// A laser shot.
    Laser,
    /// A railgun round.
    Railgun,
}

/// What of the crew's own ship stopped a torpedo.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum CombatStop {
    /// A laser in point defense.
    Laser,
    /// The point defense guns.
    PointDefense,
    /// A decoy.
    Decoy,
}

/// A ship that a row names.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
pub struct CombatShip {
    /// Her `id` among the frame's `contacts`.
    pub id: String,
    /// Her name there.
    pub name: String,
    /// Whether she is the crew's own ship.
    pub you: bool,
}

/// One row of a crew's fight.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
pub struct CombatRow {
    /// The row's number, higher than that of each row before it, also over the hull's fights.
    pub seq: u64,
    /// What it tells.
    pub kind: CombatKind,
    /// What was fired. `None` when the crew cannot know it.
    pub arm: Option<CombatArm>,
    /// How many: the torpedoes of a salvo, or the shots that landed together.
    pub count: u32,
    /// Whose shot it was. `None` when the crew cannot know it.
    pub shooter: Option<CombatShip>,
    /// The ship that it was fired at, that was hit or that is disabled. `None` for a torpedo at a
    /// ship that the crew does not hold.
    pub target: Option<CombatShip>,
    /// The section that was hit, when it is the crew's own ship.
    pub section: Option<String>,
    /// What of the crew's own ship stopped the torpedo. `None` when she did not stop it.
    pub stopped_by: Option<CombatStop>,
    /// The row in words, as the crew was told.
    pub text: String,
}

/// The words of `count` shots, with "A" when `first` in the sentence.
fn shots(arm: CombatArm, count: u32, first: bool) -> String {
    let word = match arm {
        CombatArm::Torpedo if count > 1 => "torpedoes",
        CombatArm::Torpedo => "torpedo",
        CombatArm::Laser if count > 1 => "laser shots",
        CombatArm::Laser => "laser shot",
        CombatArm::Railgun if count > 1 => "railgun rounds",
        CombatArm::Railgun => "railgun round",
    };
    match (count, first) {
        (0 | 1, true) => format!("A {word}"),
        (0 | 1, false) => format!("a {word}"),
        _ => format!("{count} {word}"),
    }
}

impl CombatRow {
    /// The row in words, read from its other fields and from nothing else.
    fn words(&self) -> String {
        let name = |ship: &CombatShip| {
            if ship.you {
                "your ship".to_owned()
            } else {
                ship.name.clone()
            }
        };
        let start = |ship: &CombatShip| {
            if ship.you {
                "Your ship".to_owned()
            } else {
                ship.name.clone()
            }
        };
        let part = |word: &str, ship: &Option<CombatShip>| {
            ship.as_ref()
                .map(|ship| format!(" {word} {}", name(ship)))
                .unwrap_or_default()
        };
        let from = part("from", &self.shooter);
        let at = part("at", &self.target);
        let arm = self.arm.unwrap_or(CombatArm::Torpedo);
        let target = self.target.as_ref().map(start).unwrap_or_default();
        match self.kind {
            CombatKind::Launch => match &self.shooter {
                Some(shooter) => {
                    let verb = if arm == CombatArm::Torpedo {
                        "launched"
                    } else {
                        "fired"
                    };
                    let fired = shots(arm, self.count, false);
                    format!("{} {verb} {fired}{at}.", start(shooter))
                }
                None => {
                    let are = if self.count > 1 { "are" } else { "is" };
                    let fired = shots(arm, self.count, true);
                    format!("{fired} {are} in flight{at}.")
                }
            },
            CombatKind::Hit => {
                let Some(arm) = self.arm else {
                    return format!("{target} was hit.");
                };
                let hit = shots(arm, self.count, true);
                let struck = self.target.as_ref().map(name).unwrap_or_default();
                let section = self
                    .section
                    .as_ref()
                    .map(|section| format!(" in the {section} section"))
                    .unwrap_or_default();
                format!("{hit}{from} hit {struck}{section}.")
            }
            CombatKind::Intercept => {
                let stopped = shots(arm, self.count, false);
                match self.stopped_by {
                    Some(CombatStop::Laser) => {
                        format!("Your ship's laser stopped {stopped}{from}.")
                    }
                    Some(CombatStop::PointDefense) => {
                        format!("Your ship's point defense stopped {stopped}{from}.")
                    }
                    Some(CombatStop::Decoy) => {
                        format!("Your ship's decoy drew off {stopped}{from}.")
                    }
                    None => {
                        let were = if self.count > 1 { "were" } else { "was" };
                        let stopped = shots(arm, self.count, true);
                        let short = part("short of", &self.target);
                        format!("{stopped}{from} {were} stopped{short}.")
                    }
                }
            }
            CombatKind::Disabled => format!("{target} is disabled."),
        }
    }
}

/// One crew's rows of one encounter: the last of them, and how far they have been told.
#[derive(Clone, Debug, Default, PartialEq, Eq, Serialize, Deserialize)]
pub struct CombatLog {
    /// The rows, oldest first.
    pub rows: Vec<CombatRow>,
    /// The number of the last row that was told in text.
    pub told: u64,
}

impl CombatLog {
    /// The lines not told yet, each given once. The rows above [`COMBAT_ROWS_KEPT`] go then, so none
    /// goes untold.
    fn take_untold(&mut self) -> Vec<String> {
        let lines = self
            .rows
            .iter()
            .filter(|row| row.seq > self.told)
            .map(|row| row.text.clone())
            .collect();
        self.told = self.rows.last().map_or(self.told, |row| row.seq);
        let over = self.rows.len().saturating_sub(COMBAT_ROWS_KEPT);
        self.rows.drain(..over);
        lines
    }
}

/// What one crew's sensors hold.
struct CrewTracks {
    hull: ObjId,
    ship_id: String,
    ships: BTreeSet<String>,
    torpedoes: BTreeSet<u64>,
}

/// **What each crew of a bubble holds at one moment**, and whose torpedo is flown at whom. It is
/// taken before the kernel acts, because a torpedo that lands or is stopped is gone after it, and a
/// ship that is disabled can go dark.
pub(super) struct Tracks {
    torpedoes: BTreeMap<u64, (String, String)>,
    crews: Vec<CrewTracks>,
}

impl Tracks {
    /// What the crews of `active` hold now.
    pub(super) fn of(active: &ActiveInterdictionBubble) -> Self {
        let bubble = &active.bubble;
        let crews = active
            .all_carrier_hulls()
            .into_iter()
            .filter_map(|(hull, ship_id, _, _)| {
                let own = bubble.ships.get(&ship_id)?;
                Some(CrewTracks {
                    hull,
                    ships: bubble
                        .ships
                        .values()
                        .filter(|ship| is_bubble_ship_detected(own, ship, bubble.ic_timestamp_s))
                        .map(|ship| ship.id.clone())
                        .collect(),
                    torpedoes: bubble
                        .torpedoes
                        .iter()
                        .filter(|torp| is_bubble_torpedo_detected(own, torp, bubble.ic_timestamp_s))
                        .map(|torp| torp.id)
                        .collect(),
                    ship_id,
                })
            })
            .collect();
        Self {
            torpedoes: bubble
                .torpedoes
                .iter()
                .map(|torp| {
                    let ends = (torp.shooter_id.clone(), torp.target_id.clone());
                    (torp.id, ends)
                })
                .collect(),
            crews,
        }
    }
}

/// The rows of `events` for one crew, not numbered yet. Like events of one moment make one row.
fn rows_for(
    crew: &CrewTracks,
    before: &Tracks,
    bubble: &LocalSpaceBubble,
    events: &[SpaceCombatEvent],
) -> Vec<CombatRow> {
    let you = |id: &str| id == crew.ship_id;
    let ship = |id: &str| {
        let held = you(id) || crew.ships.contains(id);
        let state = bubble.ships.get(id).filter(|_| held)?;
        Some(CombatShip {
            id: id.to_owned(),
            name: state.callsign.clone(),
            you: you(id),
        })
    };
    let row = |kind, arm, shooter, target| CombatRow {
        seq: 0,
        kind,
        arm,
        count: 1,
        shooter,
        target,
        section: None,
        stopped_by: None,
        text: String::new(),
    };
    // A hit on a ship that this crew holds. `seen` is whether they hold the shot too.
    let hit = |arm, seen: bool, shooter_id: Option<&str>, target_id: &str, section: &str| {
        let target = ship(target_id)?;
        let own = target.you;
        Some(CombatRow {
            section: own.then(|| section.to_owned()),
            ..row(
                CombatKind::Hit,
                (seen || own).then_some(arm),
                shooter_id.filter(|_| seen).and_then(ship),
                Some(target),
            )
        })
    };
    let stopped = |torpedo_id: &u64, defender_id: &str, by| {
        let own = you(defender_id);
        if !own && !crew.torpedoes.contains(torpedo_id) {
            return None;
        }
        let ends = before.torpedoes.get(torpedo_id);
        Some(CombatRow {
            stopped_by: own.then_some(by),
            ..row(
                CombatKind::Intercept,
                Some(CombatArm::Torpedo),
                ends.and_then(|(shooter, _)| ship(shooter)),
                ends.and_then(|(_, target)| ship(target)),
            )
        })
    };

    let mut rows: Vec<CombatRow> = Vec::new();
    let mut last_hit: Option<CombatRow> = None;
    for event in events {
        let told = match event {
            SpaceCombatEvent::TorpedoLaunched {
                torpedo_id,
                shooter_id,
                target_id,
                ..
            } => {
                let own = bubble.ships.get(&crew.ship_id);
                let torpedo = bubble.torpedoes.iter().find(|torp| torp.id == *torpedo_id);
                own.zip(torpedo)
                    .filter(|(own, torp)| {
                        is_bubble_torpedo_detected(own, torp, bubble.ic_timestamp_s)
                    })
                    .map(|_| {
                        row(
                            CombatKind::Launch,
                            Some(CombatArm::Torpedo),
                            ship(shooter_id),
                            ship(target_id),
                        )
                    })
            }
            SpaceCombatEvent::RailgunFired {
                shooter_id,
                target_id,
                ..
            } => you(shooter_id).then(|| {
                row(
                    CombatKind::Launch,
                    Some(CombatArm::Railgun),
                    ship(shooter_id),
                    ship(target_id),
                )
            }),
            SpaceCombatEvent::TorpedoHit {
                torpedo_id,
                target_id,
                section,
                ..
            } => hit(
                CombatArm::Torpedo,
                crew.torpedoes.contains(torpedo_id),
                before.torpedoes.get(torpedo_id).map(|(s, _)| s.as_str()),
                target_id,
                section.id_str(),
            ),
            // A laser shot shows where it came from.
            SpaceCombatEvent::LaserHit {
                shooter_id,
                target_id,
                section,
                ..
            } => hit(
                CombatArm::Laser,
                ship(shooter_id).is_some(),
                Some(shooter_id),
                target_id,
                section.id_str(),
            ),
            SpaceCombatEvent::RailgunHit {
                shooter_id,
                target_id,
                section,
                ..
            } => hit(
                CombatArm::Railgun,
                you(shooter_id),
                Some(shooter_id),
                target_id,
                section.id_str(),
            ),
            SpaceCombatEvent::TorpedoInterceptedByLaser {
                torpedo_id,
                defender_id,
                ..
            } => stopped(torpedo_id, defender_id, CombatStop::Laser),
            SpaceCombatEvent::TorpedoInterceptedByPdc {
                torpedo_id,
                defender_id,
                ..
            } => stopped(torpedo_id, defender_id, CombatStop::PointDefense),
            SpaceCombatEvent::TorpedoSpoofedByDecoy {
                torpedo_id,
                defender_id,
                ..
            } => stopped(torpedo_id, defender_id, CombatStop::Decoy),
            // The kernel says this right after the hit that did it.
            SpaceCombatEvent::ShipDisabledDerelict { ship_id, .. } => ship(ship_id).map(|target| {
                let by = last_hit
                    .take()
                    .filter(|hit| hit.target.as_ref() == Some(&target));
                row(
                    CombatKind::Disabled,
                    by.as_ref().and_then(|hit| hit.arm),
                    by.and_then(|hit| hit.shooter),
                    Some(target),
                )
            }),
            SpaceCombatEvent::TorpedoExhaustedDeltaV { .. }
            | SpaceCombatEvent::RailgunDodgedByJink { .. }
            | SpaceCombatEvent::TankReserveWarning { .. }
            | SpaceCombatEvent::CoolantBlowdown { .. }
            | SpaceCombatEvent::SubsystemPatched { .. }
            | SpaceCombatEvent::SubsystemPatchLost { .. } => None,
        };
        let Some(told) = told else { continue };
        if told.kind == CombatKind::Hit {
            last_hit = Some(told.clone());
        }
        let same = |row: &&mut CombatRow| {
            CombatRow {
                count: told.count,
                ..(**row).clone()
            } == told
        };
        match rows.iter_mut().find(same) {
            Some(row) => row.count = row.count.saturating_add(1),
            None => rows.push(told),
        }
    }
    for row in &mut rows {
        row.text = row.words();
    }
    rows
}

/// The number that the rows of a fight entered at `ic_s` start above. It is the time in ms, so it is
/// higher than the numbers of the hull's fights before it.
fn floor_at(ic_s: i64) -> u64 {
    u64::try_from(ic_s).unwrap_or(0).saturating_mul(1_000)
}

/// Begin the rows of `hull`, who joins the open encounter `active` at `ic_s`. Another ship may have
/// opened it before this hull's last fight, so its own time is no floor for her numbers.
pub(super) fn join(active: &mut ActiveInterdictionBubble, hull: ObjId, ic_s: i64) {
    let log = CombatLog {
        rows: Vec::new(),
        told: floor_at(ic_s),
    };
    active.combat.insert(hull, log);
}

/// File `events` for each crew of `active`, by what `before` says they held.
pub(super) fn file(
    active: &mut ActiveInterdictionBubble,
    before: &Tracks,
    events: &[SpaceCombatEvent],
) {
    let floor = floor_at(active.opened_ic_s);
    for crew in &before.crews {
        let rows = rows_for(crew, before, &active.bubble, events);
        if rows.is_empty() {
            continue;
        }
        let log = active.combat.entry(crew.hull).or_default();
        let mut last = log.rows.last().map_or(log.told, |row| row.seq).max(floor);
        for mut row in rows {
            last = last.saturating_add(1);
            row.seq = last;
            log.rows.push(row);
        }
    }
}

/// Tell each crew the rows that they have not been told: one line each, to the people who get the
/// frame that carries them. Answers the hulls it told: the caller sends each of them that frame now,
/// because the next tick may close the encounter before it sends one.
pub(super) fn tell(ctx: &mut Ctx<'_>) -> BTreeSet<ObjId> {
    let Some(book) = ctx.w.module_state_mut::<SpaceBubbleBook>() else {
        return BTreeSet::new();
    };
    let untold: Vec<(ObjId, Vec<String>)> = book
        .by_domain
        .values_mut()
        .flat_map(|active| active.combat.iter_mut())
        .map(|(&hull, log)| (hull, log.take_untold()))
        .filter(|(_, lines)| !lines.is_empty())
        .collect();
    for (hull, lines) in &untold {
        for actor in crew_to_tell(ctx, *hull) {
            for line in lines {
                ctx.out
                    .sys_to_actor(actor, "tacsim.space", format!("[COMBAT] {line}"));
            }
        }
    }
    untold.into_iter().map(|(hull, _)| hull).collect()
}

#[cfg(test)]
mod tests {
    use super::super::bubble::{
        BubbleInputCommand, EmconPosture, FacetBand, HullStatus, ShipSectionId,
    };
    use super::super::tick::interdictor_tests::{INTERDICTOR, interdiction};
    use super::*;
    use crate::arena::party::PartyId;

    /// A ship close to the interdictor.
    const NEAR: ObjId = ObjId(20);
    const NEAR_SHIP: &str = "hull.20";
    /// A ship of the same fight, too far off to see the interdictor or its torpedoes.
    const FAR: ObjId = ObjId(21);
    const FAR_SHIP: &str = "hull.21";

    /// The two ships and the interdictor. `lit` is whether the interdictor radiates.
    fn fight(lit: bool) -> ActiveInterdictionBubble {
        let party = |n| PartyId::nth(n).expect("a party");
        let mut active = interdiction(&[
            (NEAR, party(0), [60_000, 0, 0], [0, 0, 0]),
            (FAR, party(3), [9_000_000, 0, 0], [0, 0, 0]),
        ]);
        let ship = |active: &mut ActiveInterdictionBubble, id: &str, name: &str| {
            let ship = active.bubble.ships.get_mut(id).expect("a ship");
            name.clone_into(&mut ship.callsign);
            ship.emcon = EmconPosture::Standard;
        };
        ship(&mut active, NEAR_SHIP, "Near");
        ship(&mut active, FAR_SHIP, "Far");
        ship(&mut active, INTERDICTOR, "Raider");
        if !lit {
            go_dark(&mut active);
        }
        active
    }

    fn go_dark(active: &mut ActiveInterdictionBubble) {
        let ship = active.bubble.ships.get_mut(INTERDICTOR).expect("the foe");
        ship.emcon = EmconPosture::Ghost;
        ship.heat_permille = 0;
    }

    /// Do `cmd` as the server does it, and file what each crew is told.
    fn act(active: &mut ActiveInterdictionBubble, cmd: BubbleInputCommand) -> usize {
        let held = Tracks::of(active);
        let events = active.tape.record_and_apply(&mut active.bubble, cmd);
        file(active, &held, &events);
        events.len()
    }

    /// Step until no torpedo is left, and give every event.
    fn fly(active: &mut ActiveInterdictionBubble) -> Vec<SpaceCombatEvent> {
        let mut all = Vec::new();
        for _ in 0..200 {
            if active.bubble.torpedoes.is_empty() {
                break;
            }
            let held = Tracks::of(active);
            let events = active.bubble.step_wall_ms_at(1_000, 1_000).events;
            file(active, &held, &events);
            all.extend(events);
        }
        all
    }

    fn told(active: &ActiveInterdictionBubble, hull: ObjId) -> Vec<&str> {
        active.combat.get(&hull).map_or_else(Vec::new, |log| {
            log.rows.iter().map(|row| row.text.as_str()).collect()
        })
    }

    fn salvo(shooter: &str, target: &str, count: u8) -> BubbleInputCommand {
        BubbleInputCommand::FireTorpedoSalvo {
            shooter_id: shooter.to_owned(),
            target_id: target.to_owned(),
            count,
        }
    }

    /// The near ship with the interdictor's own mounts, so she can answer it.
    fn arm(active: &mut ActiveInterdictionBubble) {
        let foe = active.bubble.ships[INTERDICTOR].clone();
        let ship = active.bubble.ships.get_mut(NEAR_SHIP).expect("the ship");
        ship.torpedo_tubes = foe.torpedo_tubes;
        ship.railguns = foe.railguns;
    }

    /// Nobody stops a torpedo.
    fn drop_screens(active: &mut ActiveInterdictionBubble) {
        for ship in active.bubble.ships.values_mut() {
            ship.pdc_auto = false;
            ship.lasers.clear();
        }
    }

    /// Q-53-16: two ships of one fight. One sees the shots and the ship that fires them, and the
    /// other sees neither and is told nothing.
    #[test]
    fn a_crew_that_does_not_see_the_fight_is_told_nothing() {
        let mut active = fight(true);
        drop_screens(&mut active);
        assert_eq!(act(&mut active, salvo(INTERDICTOR, NEAR_SHIP, 2)), 2);
        assert_eq!(
            told(&active, NEAR),
            ["Raider launched 2 torpedoes at your ship."]
        );
        let events = fly(&mut active);
        let landed = events
            .iter()
            .filter(|event| matches!(event, SpaceCombatEvent::TorpedoHit { .. }))
            .count();
        assert_eq!(landed, 2, "{events:?}");
        let near = told(&active, NEAR);
        assert!(
            near.iter()
                .any(|line| line.contains("from Raider hit your ship in the ")),
            "{near:?}"
        );
        assert_eq!(told(&active, FAR), Vec::<&str>::new());

        // The far crew is told of a hit on themselves, and not whose shot it was. The near crew holds
        // the ship that fired and not the ship that was hit, and is told nothing.
        let near = near.len();
        let held = Tracks::of(&active);
        file(&mut active, &held, &[laser_hit(INTERDICTOR, FAR_SHIP)]);
        assert_eq!(
            told(&active, FAR),
            ["A laser shot hit your ship in the drive section."]
        );
        let row = &active.combat[&FAR].rows[0];
        assert_eq!(row.shooter, None);
        assert_eq!(row.section.as_deref(), Some("drive"));
        assert_eq!(told(&active, NEAR).len(), near);
    }

    fn laser_hit(shooter: &str, target: &str) -> SpaceCombatEvent {
        SpaceCombatEvent::LaserHit {
            shooter_id: shooter.to_owned(),
            target_id: target.to_owned(),
            distance_m: 1,
            facet: FacetBand::Front,
            section: ShipSectionId::Drive,
            armor_damage: 1,
            internal_damage: 0,
            shooter_heat_permille: 0,
        }
    }

    fn round_hit(shooter: &str, target: &str) -> SpaceCombatEvent {
        SpaceCombatEvent::RailgunHit {
            slug_id: 1,
            shooter_id: shooter.to_owned(),
            target_id: target.to_owned(),
            facet: FacetBand::Front,
            section: ShipSectionId::Drive,
            armor_damage: 1,
            internal_damage: 0,
        }
    }

    /// A dark ship's torpedo is seen and she is not, so the crew does not learn whose it is.
    #[test]
    fn a_dark_ship_is_not_named() {
        let mut active = fight(false);
        drop_screens(&mut active);
        act(&mut active, salvo(INTERDICTOR, NEAR_SHIP, 1));
        fly(&mut active);
        let rows = &active.combat[&NEAR].rows;
        assert_eq!(rows[0].text, "A torpedo is in flight at your ship.");
        assert!(rows.len() > 1, "{rows:?}");
        assert!(rows.iter().all(|row| row.shooter.is_none()), "{rows:?}");
        let words = serde_json::to_string(rows).expect("rows");
        assert!(
            !words.contains("Raider") && !words.contains(INTERDICTOR),
            "{words}"
        );
    }

    /// A crew learns that their torpedo landed only while they hold the ship it was fired at, and
    /// never what section it hit.
    #[test]
    fn the_result_of_a_shot_needs_the_track_of_its_target() {
        for dark in [false, true] {
            let mut active = fight(true);
            arm(&mut active);
            drop_screens(&mut active);
            assert_eq!(act(&mut active, salvo(NEAR_SHIP, INTERDICTOR, 1)), 1);
            if dark {
                go_dark(&mut active);
            }
            let events = fly(&mut active);
            assert!(
                events
                    .iter()
                    .any(|event| matches!(event, SpaceCombatEvent::TorpedoHit { .. })),
                "{events:?}"
            );
            let launched = "Your ship launched a torpedo at Raider.";
            if dark {
                assert_eq!(told(&active, NEAR), [launched]);
            } else {
                assert_eq!(
                    told(&active, NEAR),
                    [launched, "A torpedo from your ship hit Raider."]
                );
                assert_eq!(active.combat[&NEAR].rows[1].section, None);
            }
        }
    }

    /// The crew whose ship stops a torpedo is told what stopped it. The crew who fired it is told
    /// only that it was stopped.
    #[test]
    fn a_stopped_torpedo_is_told_to_both_sides() {
        let mut active = fight(true);
        arm(&mut active);
        act(&mut active, salvo(NEAR_SHIP, INTERDICTOR, 1));
        act(&mut active, salvo(INTERDICTOR, NEAR_SHIP, 1));
        let held = Tracks::of(&active);
        let ids: Vec<u64> = active.bubble.torpedoes.iter().map(|torp| torp.id).collect();
        let events = [
            SpaceCombatEvent::TorpedoInterceptedByLaser {
                torpedo_id: ids[0],
                defender_id: INTERDICTOR.to_owned(),
                laser_id: "laser".to_owned(),
            },
            SpaceCombatEvent::TorpedoInterceptedByPdc {
                torpedo_id: ids[1],
                defender_id: NEAR_SHIP.to_owned(),
                pdc_id: "pdc".to_owned(),
            },
        ];
        file(&mut active, &held, &events);
        let rows = &active.combat[&NEAR].rows[2..];
        assert_eq!(
            rows[0].text,
            "A torpedo from your ship was stopped short of Raider."
        );
        assert_eq!(rows[0].stopped_by, None);
        assert_eq!(
            rows[1].text,
            "Your ship's point defense stopped a torpedo from Raider."
        );
        assert_eq!(rows[1].stopped_by, Some(CombatStop::PointDefense));
        assert!(told(&active, FAR).is_empty());
    }

    /// No sensor holds a railgun round in flight. The crew it hits is told that, and not who fired.
    #[test]
    fn a_railgun_round_is_known_to_the_crew_that_fired_it() {
        let mut active = fight(true);
        arm(&mut active);
        let gun = |shooter: &str, target: &str| BubbleInputCommand::FireRailgun {
            shooter_id: shooter.to_owned(),
            target_id: target.to_owned(),
        };
        assert_eq!(act(&mut active, gun(INTERDICTOR, NEAR_SHIP)), 1);
        assert!(told(&active, NEAR).is_empty());
        assert_eq!(act(&mut active, gun(NEAR_SHIP, INTERDICTOR)), 1);
        let held = Tracks::of(&active);
        let events = [
            round_hit(INTERDICTOR, NEAR_SHIP),
            round_hit(NEAR_SHIP, INTERDICTOR),
            round_hit(FAR_SHIP, INTERDICTOR),
        ];
        file(&mut active, &held, &events);
        assert_eq!(
            told(&active, NEAR),
            [
                "Your ship fired a railgun round at Raider.",
                "A railgun round hit your ship in the drive section.",
                "A railgun round from your ship hit Raider.",
                "Raider was hit.",
            ]
        );
    }

    /// Shots that land together make one row, and the ship they disable is told of after them,
    /// also when she goes dark by it.
    #[test]
    fn hits_of_one_moment_are_one_row_and_a_disabled_ship_is_told() {
        let mut active = fight(true);
        let held = Tracks::of(&active);
        go_dark(&mut active);
        let foe = active.bubble.ships.get_mut(INTERDICTOR).expect("the foe");
        foe.status = HullStatus::DisabledDerelict {
            epoch_open: true,
            life_support_remaining_s: 1,
        };
        let events = [
            laser_hit(NEAR_SHIP, INTERDICTOR),
            laser_hit(NEAR_SHIP, INTERDICTOR),
            SpaceCombatEvent::ShipDisabledDerelict {
                ship_id: INTERDICTOR.to_owned(),
                epoch_open: true,
                life_support_remaining_s: 1,
            },
        ];
        file(&mut active, &held, &events);
        assert_eq!(
            told(&active, NEAR),
            [
                "2 laser shots from your ship hit Raider.",
                "Raider is disabled."
            ]
        );
        let rows = &active.combat[&NEAR].rows;
        assert_eq!(rows[0].count, 2);
        assert!(rows[1].shooter.as_ref().is_some_and(|ship| ship.you));
        assert!(told(&active, FAR).is_empty());
    }

    /// Each row has a number of its own that only grows, each is told once, and the list stays
    /// short. Both come back from the saved record.
    #[test]
    fn rows_are_numbered_and_told_once() {
        let mut active = fight(true);
        let hit = [laser_hit(NEAR_SHIP, INTERDICTOR)];
        for _ in 0..=COMBAT_ROWS_KEPT {
            let held = Tracks::of(&active);
            file(&mut active, &held, &hit);
        }
        let log = active.combat.get_mut(&NEAR).expect("a log");
        assert_eq!(log.take_untold().len(), COMBAT_ROWS_KEPT + 1);
        assert_eq!(log.rows.len(), COMBAT_ROWS_KEPT);
        assert!(log.take_untold().is_empty());
        let last = log.told;

        let saved = serde_json::to_value(&active).expect("saves");
        let mut active: ActiveInterdictionBubble = serde_json::from_value(saved).expect("reads");
        let held = Tracks::of(&active);
        file(&mut active, &held, &hit);
        let log = active.combat.get_mut(&NEAR).expect("a log");
        assert_eq!(log.rows.last().map(|row| row.seq), Some(last + 1));
        assert_eq!(log.take_untold().len(), 1);

        // The hull's next encounter counts on from higher.
        let mut next = fight(true);
        next.opened_ic_s = active.opened_ic_s + 1;
        let held = Tracks::of(&next);
        file(&mut next, &held, &hit);
        assert!(next.combat[&NEAR].rows[0].seq > last + 1);

        // So does one that another ship opened before the hull's last fight, and that she joins after it.
        let last = next.combat[&NEAR].rows[0].seq;
        let mut older = fight(true);
        older.opened_ic_s = active.opened_ic_s - 1;
        join(&mut older, NEAR, next.opened_ic_s + 1);
        let held = Tracks::of(&older);
        file(&mut older, &held, &hit);
        assert!(older.combat[&NEAR].rows[0].seq > last);
    }

    /// An encounter holds up a player who is aboard, on or not, and until it is over.
    #[test]
    fn an_encounter_is_a_players_while_one_is_aboard() {
        use crate::space::commands::encounter_of_a_player;

        let mut tw = crate::port_feed_wire::test_rig::wired_world();
        let ann = tw.spawn_player("Ann");
        let w = tw.world_mut();
        let hull = w.create(mush_core::ObjKind::Thing, "Salt Moth", mush_core::GOD, None);
        let hull = hull.expect("a hull");
        let party = PartyId::nth(0).expect("a party");
        let mut active = interdiction(&[(hull, party, [60_000, 0, 0], [0, 0, 0])]);
        let open = |w: &mut mush_core::World, active: &ActiveInterdictionBubble| {
            let book = w.module_state_mut::<crate::space::SpaceBubbleBook>();
            let book = book.expect("the book");
            book.by_domain.insert(active.domain, active.clone());
        };
        open(w, &active);
        assert_eq!(encounter_of_a_player(w), None, "nobody aboard");
        w.move_to(ann, hull).expect("aboard");
        assert_eq!(encounter_of_a_player(w), Some(hull));
        active.cleared = true;
        open(w, &active);
        assert_eq!(encounter_of_a_player(w), None, "it is over");
        active.begin_approach(hull, "a wreck".to_owned(), 60);
        open(w, &active);
        assert_eq!(encounter_of_a_player(w), Some(hull), "she is held there");
    }
}
