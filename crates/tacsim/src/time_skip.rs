//! **`@tacsim/time skip`: staff let the game's clock run ahead.** Everything that waits for the clock
//! (a voyage, a work order, a rig's plan) is told in real hours, and a play test cannot sit them out.
//!
//! The kernel moves the clock ([`mush_core::WorldTimeline::step_skip`]): one IC hour in a real second,
//! before the ticks of that second, so that every charge, arrival and turn of a day happens as it does
//! at the rate the tests run at. The rate and the generation stay, so no work order becomes stale, and
//! a restart ends the skip. What is here is the command, what it refuses, what it warns of, and the
//! lines when a skip begins and ends.
//!
//! **A fight runs on real time.** A skip does not begin while a player is in one, and ends when a
//! player gets into one: a field's orders and supplies are dated by the clock that would jump. The same
//! goes for an escort that is under way: ship and escort set out seconds apart, which would be hours.

use std::sync::Arc;
use std::time::Duration;

use mush_core::module::{EventHook, HookPoint, ModError, Registrar, SceneId, TickCadence};
use mush_core::{
    CivilDate, CmdError, Ctx, MAX_SKIP_IC_SECS, ObjId, SKIP_IC_SECS_PER_STEP, World,
    WorldTimelineChangeError, WorldTimelineError,
};

use crate::people::is_player;
use crate::port::coop::name_of;
use crate::port::stock::IC_DAY;
use crate::port::voyage::{ic_days, real_span};
use crate::store::TacsimStore;

const USAGE: &str = "Usage: @tacsim/time skip=<span> [go], or @tacsim/time skip=stop. A span is real \
     waiting time to save (90m, 6h, 2d) or game time (12 ic hours, 6 ic days).";
const TICK: &str = "tacsim_time_skip";
/// Most names of players the preview lists.
const MAX_NAMES: usize = 8;

/// Who began the skip that runs, or that ended and has not been told of.
#[derive(Clone, Copy, Debug, Default)]
struct Skipping(Option<Begun>);

#[derive(Clone, Copy, Debug)]
struct Begun {
    by: ObjId,
    from_ic: i64,
}

/// Register what ends a skip early, the tick that tells of the end, and the line at a login.
///
/// # Errors
///
/// [`ModError`] if the name is taken.
pub(crate) fn register(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    reg.state(Skipping::default());
    reg.before_skip_step(end_early);
    reg.hook(HookPoint::Connected, Arc::new(LoginLine));
    reg.tick(
        TICK,
        TickCadence::Coarse(Duration::from_secs(1)),
        Arc::new(|ctx: &mut Ctx<'_>, _: &str, _: Option<SceneId>| tell_of_the_end(ctx)),
    )
}

/// Whoever logs in while a skip runs has not heard it begin.
struct LoginLine;

impl EventHook for LoginLine {
    fn connected(&self, ctx: &mut Ctx<'_>, actor: ObjId) {
        if let Some((left, takes)) = left(ctx.w) {
            let line = format!(
                "GAME: Staff move the game's clock ahead: {left} are left, which takes {takes}."
            );
            ctx.out.sys_to_actor(actor, "tacsim", line);
        }
    }
}

/// `@tacsim/time skip=<rhs>`.
pub(crate) fn command(ctx: &mut Ctx<'_>, rhs: Option<&str>) -> Result<(), CmdError> {
    if !crate::commands::is_staff(ctx.w, ctx.actor) {
        return Err(CmdError::msg("Only staff skip the world's time."));
    }
    let typed = rhs.unwrap_or_default().trim();
    if typed.eq_ignore_ascii_case("stop") {
        ctx.stop_world_time_skip().map_err(|e| refusal(&e))?;
        end(ctx, None);
        return Ok(());
    }
    let (span, go) = match typed.rsplit_once(char::is_whitespace) {
        Some((span, word)) if word.eq_ignore_ascii_case("go") => (span.trim(), true),
        _ => (typed, false),
    };
    let rate = i64::from(ctx.w.world_timeline().current().rate);
    let ic_secs = parse_span(span, rate).ok_or_else(|| CmdError::msg(USAGE))?;
    if let Some(why) = in_the_way(ctx.w) {
        return Err(CmdError::msg(format!("The clock cannot skip now. {why}")));
    }
    let (now, real) = (ctx.w.world_ic_now().at, ctx.w.now());
    // The preview asks the rule that the start asks, on a copy.
    let skip = if go {
        ctx.start_world_time_skip(ic_secs)
    } else {
        let mut copy = ctx.w.world_timeline().clone();
        copy.start_skip(real, ic_secs).map_err(Into::into)
    };
    let skip = skip.map_err(|error| refusal(&error))?;
    let (span_text, takes) = (ic_text(ic_secs), real_span(real_secs_of(ic_secs)));
    if go {
        let by = ctx.actor;
        if let Some(skipping) = ctx.w.module_state_mut::<Skipping>() {
            skipping.0 = Some(Begun { by, from_ic: now });
        }
        tell_everybody(
            ctx,
            &format!(
                "GAME: Staff move the game's clock ahead by {span_text}. It takes {takes}, and you \
                 can go on playing."
            ),
        );
        return Ok(());
    }
    let mut rows = vec![
        format!(
            "A skip of {span_text} saves {} of waiting and takes {takes}.",
            real_span(ic_secs / rate.max(1))
        ),
        format!(
            "The clock reads {} now and {} at the end.",
            CivilDate::from_ic_seconds(now),
            CivilDate::from_ic_seconds(skip.until_ic_unix)
        ),
        online_row(ctx.w, ctx.actor),
    ];
    let within = |ends: &i64| (now + 1..=skip.until_ic_unix).contains(ends);
    let due = [work_orders(ctx), voyages(ctx.w)];
    rows.push(
        count_row("Comes due", due, now, within)
            .unwrap_or_else(|| "No work order and no voyage comes due.".to_owned()),
    );
    rows.push(
        count_row("Runs out for players", player_windows(ctx), now, within).unwrap_or_else(|| {
            "No player's goods to collect, haul, license or rig lease runs out.".to_owned()
        }),
    );
    rows.push(format!("Type @tacsim/time skip={span} go to begin."));
    for row in rows {
        say(ctx, row);
    }
    Ok(())
}

/// The line of `@tacsim/time show` while a skip runs.
pub(crate) fn show_row(w: &World) -> Option<String> {
    let skip = w.world_timeline().skip()?;
    let (left, takes) = left(w)?;
    Some(format!(
        "  skip: the clock runs ahead to {}; {left} left, which takes {takes}",
        CivilDate::from_ic_seconds(skip.until_ic_unix),
    ))
}

/// How far the skip that runs still goes, and how long it takes.
fn left(w: &World) -> Option<(String, String)> {
    let until = w.world_timeline().skip()?.until_ic_unix;
    let left = until.saturating_sub(w.world_ic_now().at);
    Some((ic_text(left), real_span(real_secs_of(left))))
}

/// Before each step: end the skip when something has begun that it may not run through.
fn end_early(ctx: &mut Ctx<'_>) {
    let Some(why) = in_the_way(ctx.w) else {
        return;
    };
    match ctx.stop_world_time_skip() {
        Ok(_) => end(ctx, Some(&why)),
        Err(error) => tracing::error!(%error, %why, "the skip did not stop"),
    }
}

/// The tick: tell of a skip that came to its end by itself.
fn tell_of_the_end(ctx: &mut Ctx<'_>) {
    let skipping = ctx.w.module_state::<Skipping>();
    if skipping.is_some_and(|skipping| skipping.0.is_some())
        && ctx.w.world_timeline().skip().is_none()
    {
        end(ctx, None);
    }
}

/// Tell everybody that the skip is over, and whoever began it how far it went.
fn end(ctx: &mut Ctx<'_>, early: Option<&str>) {
    let begun = ctx
        .w
        .module_state_mut::<Skipping>()
        .and_then(|skipping| skipping.0.take());
    let now = ctx.w.world_ic_now().at;
    let date = CivilDate::from_ic_seconds(now);
    tell_everybody(
        ctx,
        &format!("GAME: The game's clock runs at its usual pace again. It is {date}."),
    );
    if let Some(Begun { by, from_ic }) = begun {
        let why = early.map_or(String::new(), |why| format!(" It ended early. {why}"));
        let passed = ic_text(now.saturating_sub(from_ic));
        let line = format!("Your skip is over: {passed} have passed.{why}");
        ctx.out.sys_to_actor(by, "tacsim", line);
    }
}

fn say(ctx: &mut Ctx<'_>, line: String) {
    let actor = ctx.actor;
    ctx.out.sys_to_actor(actor, "tacsim", line);
}

fn tell_everybody(ctx: &mut Ctx<'_>, line: &str) {
    let connected: Vec<ObjId> = ctx.w.connected().collect();
    for who in connected {
        ctx.out.sys_to_actor(who, "tacsim", line.to_owned());
    }
}

fn refusal(error: &WorldTimelineChangeError) -> CmdError {
    CmdError::msg(match error {
        WorldTimelineChangeError::Timeline(WorldTimelineError::SkipOutOfBand { .. }) => {
            format!("A skip is at most {}.", ic_text(MAX_SKIP_IC_SECS))
        }
        error => format!("Nothing was changed: {error}."),
    })
}

/// The IC seconds of a span as typed, at `rate` IC seconds in a real one.
fn parse_span(text: &str, rate: i64) -> Option<i64> {
    let words: Vec<String> = text.split_whitespace().map(str::to_lowercase).collect();
    let words: Vec<&str> = words.iter().map(String::as_str).collect();
    let (number, unit) = match words[..] {
        [number, "ic", "day" | "days"] => (number, IC_DAY),
        [number, "ic", "hour" | "hours"] => (number, 3_600),
        [word] => {
            let secs = match word.chars().last()? {
                'm' => 60,
                'h' => 3_600,
                'd' => 86_400,
                _ => return None,
            };
            (&word[..word.len() - 1], rate.checked_mul(secs)?)
        }
        _ => return None,
    };
    let number = crate::port::families::strict_decimal_u32(number).filter(|n| *n > 0)?;
    i64::from(number).checked_mul(unit)
}

/// The real seconds that a skip of `ic_secs` takes.
fn real_secs_of(ic_secs: i64) -> i64 {
    ic_secs.saturating_add(SKIP_IC_SECS_PER_STEP - 1) / SKIP_IC_SECS_PER_STEP
}

fn ic_text(secs: i64) -> String {
    if secs < IC_DAY {
        let tenths = secs.max(0) / 360;
        return format!("{}.{} IC hours", tenths / 10, tenths % 10);
    }
    format!("{} IC days", ic_days(secs))
}

fn online_row(w: &World, actor: ObjId) -> String {
    let others: Vec<ObjId> = w.connected().filter(|who| *who != actor).collect();
    if others.is_empty() {
        return "Nobody else is online.".to_owned();
    }
    let names: Vec<String> = others
        .iter()
        .take(MAX_NAMES)
        .map(|who| name_of(w, *who))
        .collect();
    let more = match others.len().saturating_sub(MAX_NAMES) {
        0 => String::new(),
        more => format!(" and {more} more"),
    };
    format!(
        "Online besides you ({}): {}{more}.",
        others.len(),
        names.join(", ")
    )
}

/// Things of one kind, by the IC second at which each ends.
struct Ending {
    one: &'static str,
    many: &'static str,
    ends: Vec<i64>,
}

/// How many of each kind end `within` the skip, and which is first. `None` for none.
fn count_row(
    head: &str,
    kinds: impl IntoIterator<Item = Ending>,
    now: i64,
    within: impl Fn(&i64) -> bool,
) -> Option<String> {
    let mut counts = Vec::new();
    let mut first: Option<(i64, &str)> = None;
    for Ending { one, many, ends } in kinds {
        let ends: Vec<i64> = ends.into_iter().filter(|end| within(end)).collect();
        let Some(soonest) = ends.iter().min() else {
            continue;
        };
        first = [first, Some((*soonest, one))].into_iter().flatten().min();
        let noun = if ends.len() == 1 { one } else { many };
        counts.push(format!("{} {noun}", ends.len()));
    }
    let (soonest, one) = first?;
    Some(format!(
        "{head}: {}; the first ({one}) in {}.",
        counts.join(", "),
        ic_text(soonest.saturating_sub(now))
    ))
}

/// The work orders under way at a works or a yard.
fn work_orders(ctx: &Ctx<'_>) -> Ending {
    let store = ctx.w.module_state::<TacsimStore>();
    let ends = store
        .into_iter()
        .flat_map(|store| store.works.open())
        .filter_map(|c| crate::port::works::bound_order(ctx, c).ok().flatten())
        .filter(|order| *order.state() == mush_industry::WorkOrderState::Running)
        .filter_map(|order| {
            let schedule = order.schedule()?;
            let secs = i64::try_from(schedule.total_units())
                .ok()?
                .checked_mul(mush_industry::PRODUCTION_CADENCE_SECS)?;
            schedule.started().at.checked_add(secs)
        })
        .collect();
    Ending {
        one: "work order",
        many: "work orders",
        ends,
    }
}

fn voyages(w: &World) -> Ending {
    let book = w.module_state::<mush_sim::JourneyBook>();
    let ends = book
        .into_iter()
        .flat_map(|book| book.journeys.values())
        .filter(|journey| journey.state().is_under_way())
        .filter_map(mush_sim::CarrierJourney::arrival_at)
        .collect();
    Ending {
        one: "voyage",
        many: "voyages",
        ends,
    }
}

/// What a player loses, or pays for, when its time runs out while they are away.
fn player_windows(ctx: &Ctx<'_>) -> Vec<Ending> {
    let w: &World = ctx.w;
    let Some(store) = w.module_state::<TacsimStore>() else {
        return Vec::new();
    };
    let now = w.world_ic_now().at;
    let goods = store
        .works
        .open()
        .filter(|c| !c.house)
        .filter_map(|c| c.delivered_ic)
        .map(|at| at.saturating_add(crate::port::works::STORAGE_GRACE_SECS));
    let hauls = crate::services::haul::live_hauls(w)
        .filter(|job| job.pilot.is_some_and(|pilot| is_player(w, pilot)))
        .filter_map(|job| job.due_ic);
    let licenses = store.licences.values().filter_map(|license| {
        Some(license.expires_ic)
            .filter(|end| *end > now)
            .or_else(|| license.lapses_ic())
    });
    let leases = store
        .tv_leases_live()
        .filter(|lease| lease.status == crate::port::tv::TvLeaseStatus::Active)
        .filter(|lease| is_player(w, lease.pilot))
        .map(|lease| lease.term_ends_ic);
    let ending = |one, many, ends| Ending { one, many, ends };
    vec![
        ending("free storage", "free storages", goods.collect()),
        ending("haul", "hauls", hauls.collect()),
        ending("license", "licenses", licenses.collect()),
        ending("rig lease", "rig leases", leases.collect()),
    ]
}

/// Why the clock may not skip now, as a sentence.
fn in_the_way(w: &World) -> Option<String> {
    if let Some(fight) = fight_with_a_player(w) {
        return Some(format!("A player is in {fight}."));
    }
    let job = crate::services::escort::under_way(w)?;
    Some(format!(
        "The escort of the {} is under way.",
        name_of(w, job.protected)
    ))
}

/// The first fight that a player is in, by name: a field, an encounter in space or a match.
fn fight_with_a_player(w: &World) -> Option<String> {
    let book = w.module_state::<crate::field::FieldBook>();
    let field = book.and_then(|book| {
        book.running().find(|(_, hosted)| {
            hosted.live.units.iter().any(|unit| {
                let pilot = unit.pilot.iter().map(|(pilot, _)| pilot);
                pilot.chain(&unit.aboard).any(|who| is_player(w, *who))
            })
        })
    });
    if let Some((site, _)) = field {
        let site = crate::surface::act::site_name(w, site);
        return Some(format!("the field on {site}"));
    }
    if let Some(hull) = crate::space::commands::encounter_of_a_player(w) {
        return Some(format!("the encounter in space of {}", name_of(w, hull)));
    }
    let arenas = w.module_state::<crate::arena_bridge::ArenaRegistry>()?;
    arenas
        .tracked()
        .filter(|(id, _)| !crate::field::hosts(w, *id))
        .find(|(id, _)| arenas.pilots_of(*id).iter().any(|who| is_player(w, *who)))
        .map(|(id, _)| format!("match {}", id.0))
}

#[cfg(test)]
mod tests {
    use mush_core::GOD;
    use mush_testkit::TestWorld;
    use serde_json::json;

    use super::*;
    use crate::arena_bridge::ArenaRegistry;
    use crate::arena_task::MatchId;
    use crate::field::{FieldBook, FieldLive};
    use crate::port_feed_wire::test_rig::wired_world;

    type TestResult = Result<(), Box<dyn std::error::Error>>;

    #[test]
    fn a_span_is_real_waiting_time_or_game_time() {
        for (typed, ic_secs) in [
            ("6h", 6 * IC_DAY),
            ("90m", 36 * 3_600),
            ("1D", 24 * IC_DAY),
            ("6 ic days", 6 * IC_DAY),
            ("1 IC day", IC_DAY),
            ("12 ic hours", 12 * 3_600),
        ] {
            assert_eq!(parse_span(typed, 24), Some(ic_secs), "{typed}");
        }
        for typed in [
            "", "6", "h", "0h", "-6h", "6 h", "6 days", "ic days", "6s", "+6h", "6é",
        ] {
            assert_eq!(parse_span(typed, 24), None, "{typed:?}");
        }
        assert_eq!(real_secs_of(6 * IC_DAY), 144);
        assert_eq!(real_secs_of(1), 1);
    }

    #[test]
    fn the_count_names_the_first_of_what_ends_inside_the_span() {
        let kinds = |a: Vec<i64>, b: Vec<i64>| {
            let ending = |one, many, ends| Ending { one, many, ends };
            [
                ending("work order", "work orders", a),
                ending("voyage", "voyages", b),
            ]
        };
        let row = |a, b| {
            count_row("Comes due", kinds(a, b), 0, |end| {
                (1..=IC_DAY).contains(end)
            })
        };
        assert_eq!(row(vec![0], vec![IC_DAY + 1]), None);
        assert_eq!(
            row(vec![7_200, IC_DAY], vec![3_600]).as_deref(),
            Some("Comes due: 2 work orders, 1 voyage; the first (voyage) in 1.0 IC hours.")
        );
    }

    /// **A skip is refused while a player is in a fight, and ends when they get into one**, whether they
    /// are on or not. A fight among houses holds nobody up.
    #[test]
    fn a_fight_with_a_player_in_it_stops_a_skip() -> TestResult {
        let mut tw = wired_world();
        let (ann, npc) = (tw.spawn_player("Ann"), {
            let w = tw.world_mut();
            w.create(mush_core::ObjKind::Npc, "Guard", GOD, None)?
        });
        tw.world_mut().set_game_clock(mush_core::GameClock {
            ic_ratio: 24,
            epoch_offset: 0,
        });
        let field = |pilot| -> Result<FieldLive, Box<dyn std::error::Error>> {
            let party = crate::arena::PartyId::nth(0).ok_or("party A")?;
            let live = json!({
                "format": crate::field::record::FIELD_LIVE_FORMAT,
                "field": { "site": "occator_port", "ordinal": 1 },
                "opened_ic": 100,
                "segment": 1,
                "at_ms": 0,
                "parties": [],
                "units": [{ "unit": 77, "party": party, "pilot": [pilot, "pilot"] }],
            });
            Ok(serde_json::from_value(live)?)
        };
        let host = |tw: &mut TestWorld, live| {
            let book = tw.world_mut().module_state_mut::<FieldBook>();
            book.map(|book| book.host_for_test(live)).ok_or("a book")
        };
        let say = |tw: &mut TestWorld, line: &str| -> String {
            let events = tw.run(GOD, line);
            tw.seen_by(&events, GOD).join("\n")
        };
        host(&mut tw, field(npc)?)?;
        let said = say(&mut tw, "@tacsim/time skip=6h");
        check!(said.contains("6.0 IC days saves 6 h 0 min"), "{said}");
        host(&mut tw, field(ann)?)?;
        let said = say(&mut tw, "@tacsim/time skip=6h");
        check!(
            said.contains("cannot skip now. A player is in the field on "),
            "{said}"
        );
        host(&mut tw, field(npc)?)?;

        let seat = |tw: &mut TestWorld, who: Option<ObjId>| {
            let arenas = tw.world_mut().module_state_mut::<ArenaRegistry>();
            let arenas = arenas.ok_or("the registry")?;
            arenas.track(MatchId(9));
            match who {
                Some(who) => arenas.bind_pilot(who, MatchId(9), ObjId(77)),
                None => drop(arenas.unbind_pilot(ann)),
            }
            Ok::<(), &str>(())
        };
        seat(&mut tw, Some(npc))?;
        seat(&mut tw, Some(ann))?;
        let said = say(&mut tw, "@tacsim/time skip=6h go");
        check!(said.contains("A player is in match 9."), "{said}");
        seat(&mut tw, None)?;
        let said = say(&mut tw, "@tacsim/time skip=6h go");
        check!(
            said.contains("move the game's clock ahead by 6.0 IC days"),
            "{said}"
        );
        let second = |tw: &mut TestWorld| {
            let now = tw.world().now() + 1;
            tw.set_now(now);
            let events = tw.fire_due(now * 1_000);
            tw.seen_by(&events, GOD).join("\n")
        };
        let mut told = String::new();
        for _ in 0..5 {
            told += &second(&mut tw);
        }
        check_eq!(told, "");
        check!(tw.world().world_timeline().skip().is_some());
        seat(&mut tw, Some(ann))?;
        let clock = tw.world().world_ic_now().at;
        let told = second(&mut tw);
        check_eq!(tw.world().world_ic_now().at, clock + 24);
        check!(told.contains("Your skip is over: "), "{told}");
        check!(
            told.contains("ended early. A player is in match 9."),
            "{told}"
        );
        check_eq!(tw.world().world_timeline().skip(), None);
        Ok(())
    }
}
