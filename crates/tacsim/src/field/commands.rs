//! **`+field`** — the leader's mark and the surface fire order (doc 32 cut CF.2; Q-CF-7, Q-CF-14,
//! Q-CF-15, §4a).
//!
//! - `+field` — what the actor's own parties stand in: the field open on their site, their
//!   party's letter in it, the letters of the parties they mark Hostile or Friendly. Never anybody
//!   else's marks (Q-CF-7).
//! - `+field/mark <bearing> [<band>]=hostile` on the unpromoted surface — the leader's Hostile
//!   mark on the party of the flight seen there on the presence picture: it promotes the site.
//! - `+field/mark <letter>=hostile|friendly|clear` inside a field — the mark the leader's party
//!   holds on another party, private (it reaches only the kernel's book of the marking party).
//! - `+field/mark <site>#<n>/<letter>=…` and `+field/mark bearing <bearing> [<band>]=hostile` — the
//!   same two marks as the clients send them. A lone `N`, `E`, `S` or `W` is a party inside a field
//!   and a bearing outside, and a letter says nothing of its field, so a line that was written before
//!   a field opened or ended could mark somebody else. These have one meaning each, and one that does
//!   not fit where the leader stands does nothing. Fields are counted by site, so the number alone
//!   would not name one.
//! - `+field/fire <bearing> [<band>]` on the unpromoted surface — the pilot's fire order at a
//!   presence row: it promotes the site, and the shot resolves in the field's first pulses under
//!   the normal lock rules (the host's [`super::FIRE_WINDOW_MS`]).
//! - `+field/void` after a field (doc 36 cut GC.10, Q-36-11) — the leader cancels the standing
//!   their party's fire on a friendly party cost ([`super::standing`]).
//!
//! **How a presence row is named** (CF.1 left no stable token, and the picture must not hand
//! one out): by what the viewer reads — its octant and, when two flights share it, its band — and
//! the flight meant is the nearest one that matches, seen from the nearest of the viewer's own
//! units. Nothing about a row's identity is ever printed back.
//!
//! **Who leads** (doc 32 §4a): the roster's leader (doc 26), the pilot of a one-unit party —
//! read now, from the operation's command roster, so a succession moves the mark with it (doc
//! 36a §11 row 6, `parties::led_now`). **Who fires** (Q-CF-14; doc 36a §11 row 7): the pilot
//! seated in a unit on the ground, leader or not; the fire door is the flown unit's, the mark
//! door the leader's. Doctrine never opens a field by itself; CF.6 hands a delivered `ENGAGE`
//! received on the surface to [`mark_from_order`] as its leader's mark.

use std::collections::BTreeSet;

use mush_core::{CanonicalId, CmdError, Ctx, ObjId, PerceivedRef};
use serde_json::json;

use super::parties;
use super::record::PartyKey;
use crate::arena::PartyId;
use crate::arena::party::Mark;
use crate::port_tick::Reads;
use crate::surface::address::Octant;
use crate::surface::excursion::cells_apart;
use crate::surface::presence::Band;

/// The verb's switches.
pub const SWITCHES: [&str; 3] = ["mark", "fire", "void"];

/// The verb's help.
pub const HELP: &str = "+field shows the field your party stands in. On a site's surface, \
+field/mark <bearing> [near|far|close|distant]=hostile marks the party of the flight you see there \
Hostile, and +field/fire <bearing> [band] orders the unit you fly to fire at it: either opens a \
field on the site. Inside a field, +field/mark <letter>=hostile|friendly|clear sets your party's \
own mark on another party. A client sends +field/mark bearing <bearing> [band]=hostile and \
+field/mark <site>#<field number>/<letter>=<mark>, which are refused where they do not fit. Only a party's leader marks; marks are private. After a field, +field/void cancels the standing your party's fire on a friendly party cost, until your next command or ten IC minutes.";

/// `Usage`.
const USAGE: &str = "Usage: +field | +field/mark <bearing> [<band>]=hostile | \
+field/mark <party letter>=hostile|friendly|clear | +field/fire <bearing> [<band>] | +field/void";

/// **The units `actor` leads on one site's ground**, with the site, for every lane site where
/// there are any.
fn led(ctx: &Ctx<'_>, actor: ObjId) -> Vec<(CanonicalId, Vec<parties::Entrant>, Vec<ObjId>)> {
    let mut out = Vec::new();
    for site in crate::surface::chart::lane_sites(ctx.w) {
        let Some(domain) = parties::site_domain(ctx.w, &site.entry) else {
            continue;
        };
        let units = parties::on_ground(ctx.w, domain);
        let entrants = parties::entrants(ctx, &site.entry, &units);
        if entrants.iter().any(|entrant| entrant.leader == Some(actor)) {
            out.push((site.entry, entrants, units));
        }
    }
    out
}

/// **The unit `actor` flies on a site's ground** (doc 36a §11 row 7; Q-CF-14: "a unit firing"
/// opens a field, whoever leads its party), with the site, its entrants and its units: the fire
/// door's own. The first lane site where a unit on the ground seats the actor.
fn flown(
    ctx: &Ctx<'_>,
    actor: ObjId,
) -> Option<(CanonicalId, Vec<parties::Entrant>, Vec<ObjId>, ObjId)> {
    for site in crate::surface::chart::lane_sites(ctx.w) {
        let Some(domain) = parties::site_domain(ctx.w, &site.entry) else {
            continue;
        };
        let units = parties::on_ground(ctx.w, domain);
        let Some(unit) = units
            .iter()
            .copied()
            .find(|unit| parties::seated(ctx.w, *unit).is_some_and(|(pilot, _)| pilot == actor))
        else {
            continue;
        };
        let entrants = parties::entrants(ctx, &site.entry, &units);
        return Some((site.entry, entrants, units, unit));
    }
    None
}

/// A unit's cell on the site grid.
fn cell_of(ctx: &Ctx<'_>, unit: ObjId) -> Option<(i64, i64)> {
    mush_sim::pose_of(ctx.w, unit)
        .map(|(_, pose)| crate::surface::excursion::site_cell(pose.x_cm, pose.y_cm))
}

/// **The flight a presence row names** (this module's head): `bearing` and an optional `band`
/// from the nearest of `own`, the nearest match, ties to the lower object number (never shown).
#[allow(dead_code)]
pub(crate) fn resolve_row(
    ctx: &Ctx<'_>,
    own: &[ObjId],
    others: &[ObjId],
    bearing: Octant,
    band: Option<Band>,
) -> Option<(ObjId, ObjId)> {
    resolve_row_visible(ctx, own, others, bearing, band, |_, _| true)
}

/// [`resolve_row`] restricted to `(from, other)` pairs accepted by `visible` (`P2-TSC-11`).
pub(crate) fn resolve_row_visible(
    ctx: &Ctx<'_>,
    own: &[ObjId],
    others: &[ObjId],
    bearing: Octant,
    band: Option<Band>,
    visible: impl Fn(ObjId, ObjId) -> bool,
) -> Option<(ObjId, ObjId)> {
    let own_cells: Vec<(ObjId, (i64, i64))> = own
        .iter()
        .filter_map(|unit| cell_of(ctx, *unit).map(|cell| (*unit, cell)))
        .collect();
    let mut best: Option<(u64, ObjId, ObjId)> = None;
    for other in others {
        let Some(at) = cell_of(ctx, *other) else {
            continue;
        };
        let Some((from, from_cell)) = own_cells
            .iter()
            .filter(|(unit, _)| visible(*unit, *other))
            .min_by_key(|(unit, cell)| (cells_apart(*cell, at), *unit))
        else {
            continue;
        };
        let cells = cells_apart(*from_cell, at);
        if Octant::of(at.0 - from_cell.0, at.1 - from_cell.1) != Some(bearing)
            || band.is_some_and(|band| Band::of(cells) != band)
        {
            continue;
        }
        if best.is_none_or(|(d, o, _)| (cells, *other) < (d, o)) {
            best = Some((cells, *other, *from));
        }
    }
    best.map(|(_, other, from)| (from, other))
}

/// `NE` / `n` / `sw` → the octant.
pub(crate) fn octant(word: &str) -> Option<Octant> {
    [
        Octant::N,
        Octant::NE,
        Octant::E,
        Octant::SE,
        Octant::S,
        Octant::SW,
        Octant::W,
        Octant::NW,
    ]
    .into_iter()
    .find(|octant| octant.abbrev().eq_ignore_ascii_case(word))
}

/// `close` / `near` / `far` / `distant` → the band.
pub(crate) fn band(word: &str) -> Option<Band> {
    [Band::Close, Band::Near, Band::Far, Band::Distant]
        .into_iter()
        .find(|band| band.word().eq_ignore_ascii_case(word))
}

/// **`+field`**.
///
/// # Errors
///
/// The refusal line.
pub(crate) fn command(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    if !ctx
        .w
        .module_state::<crate::TacsimStore>()
        .is_some_and(crate::TacsimStore::enabled)
    {
        return Err(CmdError::msg("The tactical simulation is not enabled."));
    }
    // Doc 42 cut CR.0 (Q-42-2): `/mark`, `/fire` and `/void` are the held gate's; the read passes.
    if ctx.switches.iter().next().is_some() {
        crate::field::crew::gate(ctx, crate::field::crew::Gate::Operate)?;
    }
    let raw = ctx.args.raw().trim().to_owned();
    if ctx.switches.has("mark") {
        return mark(ctx, &raw);
    }
    if ctx.switches.has("fire") {
        return fire(ctx, &raw);
    }
    // Doc 36 cut GC.10 (Q-36-11): the leader's void of friendly fire's standing.
    if ctx.switches.has("void") {
        if !raw.is_empty() {
            return Err(CmdError::msg(USAGE));
        }
        super::standing::void(ctx);
        return Ok(());
    }
    if !raw.is_empty() {
        return Err(CmdError::msg(USAGE));
    }
    status(ctx)
}

/// `+field`: the field the actor's parties stand in.
fn status(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let actor = ctx.actor;
    let lines: Vec<String> = ctx
        .w
        .module_state::<super::FieldBook>()
        .map(|book| {
            book.running()
                .filter_map(|(site, hosted)| {
                    let party = parties::led_now(ctx, &hosted.live, actor).or_else(|| {
                        hosted
                            .live
                            .units
                            .iter()
                            .find(|row| row.pilot.as_ref().is_some_and(|(p, _)| *p == actor))
                            .map(|row| row.party)
                    })?;
                    Some(
                        super::FIELD_STATUS
                            .replace("{n}", &hosted.live.field.ordinal.to_string())
                            .replace("{site}", &crate::surface::act::site_name(ctx.w, site))
                            .replace("{party}", &party.letter().to_string())
                            .replace("{parties}", &hosted.live.parties.len().to_string()),
                    )
                })
                .collect()
        })
        .unwrap_or_default();
    if lines.is_empty() {
        ctx.out.info(ctx.actor, super::NO_FIELD.to_owned());
    }
    for line in lines {
        ctx.out.sys_to_actor(ctx.actor, "tacsim.field", line);
    }
    Ok(())
}

/// `+field/mark …`.
fn mark(ctx: &mut Ctx<'_>, raw: &str) -> Result<(), CmdError> {
    let (target, word) = raw
        .split_once('=')
        .map(|(a, b)| (a.trim(), b.trim()))
        .ok_or_else(|| CmdError::msg(USAGE))?;
    let mark = match word.to_ascii_lowercase().as_str() {
        "hostile" => Some(Mark::Hostile),
        "friendly" => Some(Mark::Friendly),
        "clear" => None,
        _ => return Err(CmdError::msg(USAGE)),
    };
    let actor = ctx.actor;
    if let Some((field, letter)) = target.split_once('/') {
        let (site, ordinal) = field
            .split_once('#')
            .and_then(|(site, ordinal)| Some((site, ordinal.parse().ok()?)))
            .ok_or_else(|| CmdError::msg(USAGE))?;
        let party = party_letter(letter)?;
        marks_in(ctx, actor, site, ordinal)?;
        return mark_in_field(ctx, actor, party, mark);
    }
    let bearing_words = target
        .split_once(char::is_whitespace)
        .filter(|(word, _)| word.eq_ignore_ascii_case("bearing"))
        .map(|(_, words)| words);
    if bearing_words.is_some() && stands_in_field(ctx, actor) {
        return Err(CmdError::msg(BEARING_IN_FIELD));
    }
    // Inside a field: a party letter. On open ground a lone `N`, `E`, `S` or `W` is an octant
    // (doc 32 cut CF.6: the two readings of one letter split on where the leader stands).
    if target.len() == 1 && in_field(ctx, actor).is_some() {
        return mark_in_field(ctx, actor, party_letter(target)?, mark);
    }
    if mark != Some(Mark::Hostile) {
        return Err(CmdError::msg(
            "A Friendly mark or a clear lives in a field's books; on the open surface only a \
             Hostile mark means anything, and it opens a field.",
        ));
    }
    let (bearing, band) = row_words(bearing_words.unwrap_or(target))?;
    open_by(ctx, actor, "mark", bearing, band)
}

/// `B` → the party.
fn party_letter(text: &str) -> Result<PartyId, CmdError> {
    let mut letters = text.chars();
    match (letters.next(), letters.next()) {
        (Some(letter), None) => PartyId::from_letter(letter.to_ascii_uppercase()),
        _ => None,
    }
    .ok_or_else(|| CmdError::msg(USAGE))
}

/// Whether a mark of `actor`'s goes to field `ordinal` on `site`, or the refusal. It says nothing of a
/// field that they lead nothing in, not even whether there is one.
fn marks_in(ctx: &Ctx<'_>, actor: ObjId, site: &str, ordinal: u32) -> Result<(), CmdError> {
    let led = in_field(ctx, actor).map(|(site, _)| site);
    if let Some(other) = led.as_ref().filter(|led| led.as_str() != site) {
        let name = crate::surface::act::site_name(ctx.w, other);
        return Err(CmdError::msg(MARKS_ELSEWHERE.replace("{site}", &name)));
    }
    let hosted = led.and_then(|site| {
        ctx.w
            .module_state::<super::FieldBook>()
            .and_then(|book| book.hosted(&site))
    });
    if hosted.is_some_and(|hosted| hosted.live.field.ordinal == ordinal) {
        Ok(())
    } else {
        Err(CmdError::msg("You lead no party in that field."))
    }
}

/// `+field/fire …`.
fn fire(ctx: &mut Ctx<'_>, raw: &str) -> Result<(), CmdError> {
    let actor = ctx.actor;
    if stands_in_field(ctx, actor) {
        return Err(CmdError::msg(
            "You are in a field: fire from your cockpit (LOCK, then FIRE).",
        ));
    }
    let (bearing, band) = row_words(raw)?;
    open_by(ctx, actor, "fire", bearing, band)
}

/// `<bearing> [<band>]`.
fn row_words(text: &str) -> Result<(Octant, Option<Band>), CmdError> {
    let mut words = text.split_whitespace();
    let bearing = words
        .next()
        .and_then(octant)
        .ok_or_else(|| CmdError::msg(USAGE))?;
    let band = match words.next() {
        None => None,
        Some(word) => Some(band(word).ok_or_else(|| CmdError::msg(USAGE))?),
    };
    if words.next().is_some() {
        return Err(CmdError::msg(USAGE));
    }
    Ok((bearing, band))
}

/// The running field the actor leads a party in now (doc 36a §11 row 6: a roster's current
/// leader, `parties::led_now`), as its site and party.
fn in_field(reads: &impl Reads, actor: ObjId) -> Option<(CanonicalId, PartyId)> {
    let book = reads.world().module_state::<super::FieldBook>()?;
    book.running().find_map(|(site, hosted)| {
        parties::led_now(reads, &hosted.live, actor).map(|party| (site.clone(), party))
    })
}

/// **The parties whose books a mark of `actor`'s reaches in `live`**: `by`, which they lead first,
/// every other they lead (the 38b review's F-08) and the unit parties they seat ([`seated_parties`]).
/// They are the actor's own, and take no mark from them.
fn own_books(
    reads: &impl Reads,
    live: &super::record::FieldLive,
    actor: ObjId,
    by: PartyId,
) -> BTreeSet<PartyId> {
    let led = parties::led_all(reads, live, actor);
    let seated = seated_parties(reads.world(), live, actor);
    std::iter::once(by).chain(led).chain(seated).collect()
}

/// **`+field/mark` names a party of another field than the one that it marks in**: `{site}`, the first in
/// which the actor leads a party. The short form names no field, so it never says it.
const MARKS_ELSEWHERE: &str = "+field/mark marks from your party in the field on {site} now.";

/// `+field/mark bearing …` inside a field.
const BEARING_IN_FIELD: &str = "You are in a field: mark a party by its letter, not by a bearing.";

/// **One party of a field, as the leader of another reads it**: their own party's mark on it, and
/// never anybody else's (Q-CF-7).
pub(crate) struct PartyRow {
    /// Its letter.
    pub party: PartyId,
    /// Whether it is the leader's own ([`own_books`]).
    pub own: bool,
    /// The leader's mark on it, from whichever of their own parties' books has one.
    pub mark: Option<Mark>,
    /// Whether a clear returns to a standing Hostile ([`super::PARTY_CLEARED_TO_STANDING`]).
    pub standing: bool,
    /// Whether `+field/mark` would be taken for it, `None` for their own.
    pub may_mark: Option<Result<(), String>>,
}

/// **The parties in `site`'s field, for `actor` who leads one of them**, and for nobody else: the
/// letters and the marks are what `+field/mark` tells a leader. `None` for whoever leads none.
pub(crate) fn party_rows(
    reads: &impl Reads,
    site: &CanonicalId,
    actor: ObjId,
) -> Option<Vec<PartyRow>> {
    let w = reads.world();
    let book = w.module_state::<super::FieldBook>()?;
    let live = &book.hosted(site)?.live;
    let by = parties::led_now(reads, live, actor)?;
    let own = own_books(reads, live, actor, by);
    let held = super::crew::refusal(w, actor, super::crew::Gate::Operate);
    let marks_in = in_field(reads, actor).map(|(site, _)| site);
    let may = match (held, marks_in) {
        (Some(line), _) => Err(line),
        (None, Some(other)) if other != *site => {
            let name = crate::surface::act::site_name(w, &other);
            Err(MARKS_ELSEWHERE.replace("{site}", &name))
        }
        (None, _) => Ok(()),
    };
    let rows = live.parties.iter().map(|row| {
        let of = row.party;
        // The mark that opened the field is in the book of the party that saw the other, which need
        // not be the first that the leader leads. Each later one goes to all of them.
        let mut books = own.iter().copied();
        let mark = books.clone().find_map(|by| book.mark_of(site, (by, of)));
        let standing = books.any(|by| live.stands_hostile(by, of));
        let own = own.contains(&of);
        PartyRow {
            party: of,
            own,
            mark: mark.filter(|_| !own),
            standing: standing && !own,
            may_mark: (!own).then(|| may.clone()),
        }
    });
    Some(rows.collect())
}

/// Whether `actor` leads a party or sits in a unit in a running field.
fn stands_in_field(ctx: &Ctx<'_>, actor: ObjId) -> bool {
    in_field(ctx, actor).is_some() || seated_in_field(ctx, actor)
}

/// Whether a running field holds a unit `actor` sits in (doc 36a §11 row 7): a seated
/// subordinate is told to fire from the cockpit, as a leader is, never that they lead nothing.
fn seated_in_field(ctx: &Ctx<'_>, actor: ObjId) -> bool {
    ctx.w
        .module_state::<super::FieldBook>()
        .is_some_and(|book| {
            book.running().any(|(_, hosted)| {
                hosted.live.units.iter().any(|row| {
                    row.pilot.as_ref().is_some_and(|(pilot, _)| *pilot == actor)
                        || parties::seated(ctx.w, row.unit).is_some_and(|(pilot, _)| pilot == actor)
                })
            })
        })
}

/// **A mark inside a field** (Q-CF-7): private, the marking party's book only.
///
/// **The owner's ruling of 2026-11-04** (doc 40's FR.5 cut note): the mark also goes to the books of
/// the unit parties whose hulls the leader seats in that field ([`seated_parties`]), so one mark
/// covers every hull they command. A hull that is its own party (a seated pilot with no roster)
/// was fired on in its own book and would otherwise keep the tempo Engaged after its leader
/// stood down.
fn mark_in_field(
    ctx: &mut Ctx<'_>,
    actor: ObjId,
    of: PartyId,
    mark: Option<Mark>,
) -> Result<(), CmdError> {
    let (site, by) =
        in_field(ctx, actor).ok_or_else(|| CmdError::msg("You lead no party in a field."))?;
    // Doc 40 cut FR.1 (§4.2, round 2's 40-3): a standing Hostile mark (a declared stance, a
    // raider's) outlives the clear, in each marking book by its own row.
    let (task, books, own) = ctx
        .w
        .module_state::<super::FieldBook>()
        .and_then(|book| book.hosted(&site))
        .filter(|hosted| hosted.live.parties.iter().any(|party| party.party == of))
        .map(|hosted| {
            let books = own_books(ctx, &hosted.live, actor, by);
            let own = books.contains(&of);
            let books: Vec<(PartyId, bool)> = books
                .into_iter()
                .map(|book| (book, hosted.live.stands_hostile(book, of)))
                .collect();
            (hosted.task, books, own)
        })
        .ok_or_else(|| CmdError::msg("No party in your field has that letter."))?;
    if own {
        return Err(CmdError::msg("That is your own party."));
    }
    let tasks = ctx
        .w
        .module_state::<crate::arena_bridge::ArenaRegistry>()
        .map(|registry| registry.tasks().clone())
        .ok_or_else(|| CmdError::msg("The field host is unavailable."))?;
    let mut cleared_to_standing = false;
    let asked = mark;
    let mut mark = mark;
    for (book, standing) in books {
        let to_standing = asked.is_none() && standing;
        let marked = if to_standing {
            Some(Mark::Hostile)
        } else {
            asked
        };
        if book == by {
            cleared_to_standing = to_standing;
            mark = marked;
        }
        tasks
            .offer(
                task,
                crate::arena_task::ArenaMsg::Mark {
                    by: book,
                    of,
                    mark: marked,
                },
            )
            .map_err(|_| CmdError::msg("The field is busy; try the mark again."))?;
        if let Some(field) = ctx.w.module_state_mut::<super::FieldBook>() {
            field.note_mark(&site, (book, of), marked);
        }
    }
    crate::port_operations_feed::field_written(ctx, &site);
    let word = match mark {
        Some(Mark::Hostile) => "Hostile",
        Some(Mark::Friendly) => "Friendly",
        None => "unmarked",
    };
    let line = if cleared_to_standing {
        super::PARTY_CLEARED_TO_STANDING
    } else {
        super::PARTY_MARKED
    };
    ctx.out.sys_to_actor(
        actor,
        "tacsim.field",
        line.replace("{party}", &of.letter().to_string())
            .replace("{word}", word),
    );
    Ok(())
}

/// **The unit parties whose hulls `actor` currently seats in a field** (the owner's ruling of
/// 2026-11-04; HIGH-59): strictly `PartyKey::Unit` parties whose hull `actor` actively sits in
/// now (`parties::seated`), never another party's `PartyKey::Operation` or `PartyKey::Fixture`
/// book and never a stale admission-time seat.
fn seated_parties(
    w: &mush_core::World,
    live: &super::record::FieldLive,
    actor: ObjId,
) -> Vec<PartyId> {
    live.units
        .iter()
        .filter(|row| {
            live.parties.iter().any(|party| {
                party.party == row.party && party.key == PartyKey::Unit { unit: row.unit }
            }) && parties::seated(w, row.unit).is_some_and(|(pilot, _)| pilot == actor)
        })
        .map(|row| row.party)
        .collect()
}

/// **A door onto the surface**: resolve the row, refuse what cannot open, and submit the
/// promotion. The mark door is the leader's ([`led`]); the fire door is the flown unit's
/// ([`flown`]; doc 36a §11 row 7): the shooter's party is its own, whoever leads it.
fn open_by(
    ctx: &mut Ctx<'_>,
    actor: ObjId,
    door: &str,
    bearing: Octant,
    band: Option<Band>,
) -> Result<(), CmdError> {
    let (site, entrants, units, own_keys, own_for_door): (
        CanonicalId,
        Vec<parties::Entrant>,
        Vec<ObjId>,
        BTreeSet<PartyKey>,
        Vec<ObjId>,
    ) = if door == "fire" {
        // A fire order is the flown unit's: the actor must sit in a unit on the ground.
        let (site, entrants, units, unit) = flown(ctx, actor)
            .ok_or_else(|| CmdError::msg("You are not flying a unit on a site's ground."))?;
        let key = entrants
            .iter()
            .find(|entrant| entrant.unit == unit)
            .map(|entrant| entrant.key)
            .ok_or_else(|| CmdError::msg("You are not flying a unit on a site's ground."))?;
        (site, entrants, units, BTreeSet::from([key]), vec![unit])
    } else {
        let mut sites = led(ctx, actor);
        let (site, entrants, units) = match sites.len() {
            0 => {
                return Err(CmdError::msg(
                    "You lead no party on a site's ground.".to_owned(),
                ));
            }
            1 => sites.remove(0),
            _ => {
                return Err(CmdError::msg(
                    "You lead parties on more than one site's ground; recover all but one first.",
                ));
            }
        };
        let own_keys: BTreeSet<PartyKey> = entrants
            .iter()
            .filter(|entrant| entrant.leader == Some(actor))
            .map(|entrant| entrant.key)
            .collect();
        let own: Vec<ObjId> = entrants
            .iter()
            .filter(|entrant| own_keys.contains(&entrant.key))
            .map(|entrant| entrant.unit)
            .collect();
        if own.is_empty() {
            return Err(CmdError::msg(
                "You are not flying a unit on that site's ground.",
            ));
        }
        (site, entrants, units, own_keys, own)
    };
    let own: Vec<ObjId> = entrants
        .iter()
        .filter(|entrant| own_keys.contains(&entrant.key))
        .map(|entrant| entrant.unit)
        .collect();
    let site_rec = super::close::site_record(ctx, &site);
    let domain = parties::site_domain(ctx.w, &site);
    let is_fire = door == "fire";
    let own_eligible: Vec<ObjId> = own_for_door
        .into_iter()
        .filter(|unit| super::provider::open_unit_eligible(ctx.w, site_rec.as_ref(), *unit))
        .collect();
    let others: Vec<ObjId> = units
        .iter()
        .copied()
        .filter(|unit| {
            !own.contains(unit)
                && super::provider::open_unit_eligible(ctx.w, site_rec.as_ref(), *unit)
        })
        .collect();
    let (from, at) = resolve_row_visible(ctx, &own_eligible, &others, bearing, band, |from, at| {
        domain.is_some_and(|dom| {
            if is_fire {
                super::provider::surface_sighting_valid(
                    ctx.w,
                    &site,
                    dom,
                    site_rec.as_ref(),
                    from,
                    at,
                    true,
                )
            } else {
                super::provider::party_surface_sighting_valid(
                    ctx.w,
                    &site,
                    dom,
                    site_rec.as_ref(),
                    &own_eligible,
                    from,
                    at,
                )
            }
        })
    })
    .ok_or_else(|| CmdError::msg("You see no flight there."))?;
    open_site(ctx, actor, &site, door, (from, at))
}

/// **Submit the promotion** (`tacsim_field open`) for `site` by `door` from `from` at `at`.
fn open_site(
    ctx: &mut Ctx<'_>,
    actor: ObjId,
    site: &CanonicalId,
    door: &str,
    (from, at): (ObjId, ObjId),
) -> Result<(), CmdError> {
    let handles = ctx
        .w
        .module_state::<crate::port::families::PortHandles>()
        .cloned()
        .ok_or_else(|| CmdError::msg("The site records are unavailable."))?;
    if let Some(field) = crate::surface::site_record::open_field(
        |key| {
            ctx.action_state(&handles.families.sites, key)
                .map(|found| found.cloned())
        },
        site,
    )
    .ok()
    .flatten()
    {
        return Err(CmdError::msg(
            crate::surface::site_record::promoted_refusal(
                &field,
                &crate::surface::act::site_name(ctx.w, site),
            ),
        ));
    }
    let action = handles
        .field
        .clone()
        .ok_or_else(|| CmdError::msg("The field host is unavailable."))?;
    let now = ctx.w.world_ic_now().at;
    let ordinal = crate::field::close::site_record(ctx, site).map_or(0, |record| record.ordinal);
    let key = super::provider::field_key(actor, site, "open", ordinal.saturating_add(1), now)
        .ok_or_else(|| CmdError::msg("The field key is unavailable."))?;
    ctx.submit_authoritative(
        action,
        PerceivedRef::SelfActor,
        Vec::new(),
        json!({
            "site": site.to_string(),
            "op": "open",
            "by": door,
            "from": from.0,
            "at": at.0,
        }),
        key,
    );
    let said = if door == "fire" {
        "Fire order given. The ground goes tactical; the shot is taken as soon as your sensors hold the target."
    } else {
        "Marked Hostile. The ground goes tactical."
    };
    ctx.out.sys_to_actor(actor, "tacsim.field", said.to_owned());
    Ok(())
}

/// **CF.6's hook** (doc 32 §4a): a delivered `ENGAGE` received on the unpromoted surface is its
/// leader's Hostile mark on the party of `at`, seen from `from`. Answers whether a promotion was
/// submitted.
///
/// # Errors
///
/// The refusal line, as the verb would have said it.
pub fn mark_from_order(
    ctx: &mut Ctx<'_>,
    leader: ObjId,
    site: &CanonicalId,
    (from, at): (ObjId, ObjId),
) -> Result<(), CmdError> {
    let saved = ctx.actor;
    ctx.actor = leader;
    let result = open_site(ctx, leader, site, "mark", (from, at));
    ctx.actor = saved;
    result
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::detachment::sortie::OperationId;
    use crate::field::record::{FIELD_LIVE_FORMAT, FieldLive, FieldParty, FieldUnit};
    use crate::surface::site_record::FieldId;
    use mush_tactics::detachment::planning::PlanId;
    use smol_str::SmolStr;

    fn seat(spatial: &mut mush_sim::SpatialState, hull: ObjId, pilot: ObjId) {
        spatial.assignments.insert(
            hull,
            mush_sim::data::HostAssignments {
                host: hull,
                seats: [(
                    mush_sim::data::StationId::new("cockpit").expect("station"),
                    mush_sim::data::StationAssignment {
                        actor: pilot,
                        assigned_at: 0,
                        granted: None,
                    },
                )]
                .into_iter()
                .collect(),
            },
        );
    }

    #[test]
    fn high59_seated_parties_restricts_to_actively_seated_unit_parties_only() {
        struct SpatialSeed(Option<mush_sim::SpatialState>);
        impl mush_core::GameModule for SpatialSeed {
            fn name(&self) -> &'static str {
                "sim"
            }
            fn register(
                &mut self,
                reg: &mut mush_core::Registrar<'_>,
            ) -> Result<(), mush_core::ModError> {
                if let Some(spatial) = self.0.take() {
                    reg.state(spatial);
                }
                Ok(())
            }
        }
        let leader = ObjId(10);
        let other_leader = ObjId(20);
        let own_hull = ObjId(100);
        let vacated_hull = ObjId(101);
        let op_hull = ObjId(102);
        let fixture_hull = ObjId(103);

        let mut spatial = mush_sim::SpatialState::default();
        seat(&mut spatial, own_hull, leader);
        // `leader` sits in another party's `PartyKey::Operation` hull AND a `PartyKey::Fixture`
        // hull, and has vacated `vacated_hull` (which still has a stale admission-time `pilot`).
        seat(&mut spatial, op_hull, leader);
        seat(&mut spatial, fixture_hull, leader);
        let w = mush_core::Engine::with_modules(
            mush_core::World::new_minimal(),
            mush_core::Registry::new(),
            vec![Box::new(SpatialSeed(Some(spatial)))],
        )
        .expect("engine")
        .world;

        let p_unit_active = PartyId::nth(0).expect("party A");
        let p_unit_vacated = PartyId::nth(1).expect("party B");
        let p_operation = PartyId::nth(2).expect("party C");
        let p_fixture = PartyId::nth(3).expect("party D");

        let live = FieldLive {
            format: FIELD_LIVE_FORMAT,
            field: FieldId {
                site: CanonicalId::new("ahuna_flank").expect("site"),
                ordinal: 1,
            },
            opened_ic: 100,
            segment: 1,
            at_ms: 0,
            parties: vec![
                FieldParty {
                    party: p_unit_active,
                    key: PartyKey::Unit { unit: own_hull },
                    leader: Some(leader),
                    stance_hostile: Vec::new(),
                    director: false,
                },
                FieldParty {
                    party: p_unit_vacated,
                    key: PartyKey::Unit { unit: vacated_hull },
                    leader: Some(leader),
                    stance_hostile: Vec::new(),
                    director: false,
                },
                FieldParty {
                    party: p_operation,
                    key: PartyKey::Operation {
                        operation: OperationId {
                            organizer: other_leader,
                            draft: PlanId(1),
                            activation: 1,
                        },
                    },
                    leader: Some(other_leader),
                    stance_hostile: Vec::new(),
                    director: false,
                },
                FieldParty {
                    party: p_fixture,
                    key: PartyKey::Fixture {
                        leader: other_leader,
                    },
                    leader: Some(other_leader),
                    stance_hostile: Vec::new(),
                    director: false,
                },
            ],
            units: vec![
                FieldUnit {
                    unit: own_hull,
                    party: p_unit_active,
                    pilot: Some((leader, SmolStr::new("cockpit"))),
                    epoch: None,
                    aboard: Vec::new(),
                    arrived: false,
                    away: None,
                },
                FieldUnit {
                    unit: vacated_hull,
                    party: p_unit_vacated,
                    pilot: Some((leader, SmolStr::new("cockpit"))),
                    epoch: None,
                    aboard: Vec::new(),
                    arrived: false,
                    away: None,
                },
                FieldUnit {
                    unit: op_hull,
                    party: p_operation,
                    pilot: Some((leader, SmolStr::new("cockpit"))),
                    epoch: None,
                    aboard: Vec::new(),
                    arrived: false,
                    away: None,
                },
                FieldUnit {
                    unit: fixture_hull,
                    party: p_fixture,
                    pilot: Some((leader, SmolStr::new("cockpit"))),
                    epoch: None,
                    aboard: Vec::new(),
                    arrived: false,
                    away: None,
                },
            ],
            homes: Vec::new(),
            fire: None,
            owed_exits: Vec::new(),
            held: Vec::new(),
            tally: Vec::new(),
            carried: Vec::new(),
        };

        assert_eq!(
            seated_parties(&w, &live, leader),
            vec![p_unit_active],
            "only actively seated PartyKey::Unit hulls are included; Operation, Fixture, and vacated seats are excluded"
        );
    }
}
