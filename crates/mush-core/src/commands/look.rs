//! Looking and examining: `look` (rooms, objects, `detail:` keywords) and
//! `examine` (full attribute dump, gated by [`perm::can_examine`]).

use std::sync::Arc;

use mush_proto::{OutputEvent, RichText, Span};

use crate::attr::{AttrFlags, AttrValue};
use crate::cmd::{CmdError, CommandSpec, Ctx, Registry, RegistryError};
use crate::flags::{Flags, Powers, Role};
use crate::matchit::{MatchErr, is_nearby, match_object, match_object_visible};
use crate::module::{HookPoint, appearance_line, perceives_via};
use crate::obj::{ObjId, ObjKind};
use crate::output::{Outbox, name_span, obj_ref};
use crate::perm;
use crate::world::World;

use super::{attr_text, show_room};

/// Whether `target` may be resolved by `look` for `observer` (P2-CORE-13):
/// filters `GOING` husks, `Perceive`-cloaked subjects, unreachable `#dbref`/
/// `*name` spellings, `Flags::DARK` non-room targets, and uncarried occupants
/// of uncontrolled `DARK` rooms BEFORE ambiguity/ordinal matching.
fn look_target_visible(
    reg: &Registry,
    w: &World,
    observer: ObjId,
    target: ObjId,
    global_spelling: bool,
    lens: crate::action_state::TypedStateLens<'_>,
) -> bool {
    let Some(o) = w.get(target) else {
        return false;
    };
    if o.flags.contains(Flags::GOING) {
        return false;
    }
    if target == observer {
        return true;
    }
    if !perceives_via(reg.hooks(HookPoint::Perceive), w, observer, target, lens) {
        return false;
    }
    if global_spelling && !is_nearby(w, observer, target) && !perm::can_examine(w, observer, target)
    {
        return false;
    }
    if o.kind == ObjKind::Room || o.location == Some(observer) {
        return true;
    }
    let see_hidden = perm::has_power(w, observer, Powers::SEE_HIDDEN);
    let controls_target = perm::controls(w, observer, target);
    if o.flags.contains(Flags::DARK) && !see_hidden && !controls_target {
        return false;
    }
    if o.kind != ObjKind::Exit && !see_hidden && !controls_target {
        let in_dark_room = o.location.is_some_and(|loc| {
            w.get(loc).is_some_and(|r| r.flags.contains(Flags::DARK))
                && !perm::controls(w, observer, loc)
        });
        if in_dark_room {
            return false;
        }
    }
    true
}

fn look_cmd(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let q = ctx.args.raw().to_string();
    let loc = ctx.w.get(ctx.actor).and_then(|o| o.location);
    if q.is_empty() {
        let loc = loc.ok_or_else(|| CmdError::msg("You are nowhere."))?;
        if ctx.w.get(loc).is_none() {
            return Err(CmdError::msg("You are nowhere."));
        }
        ctx.show_room(ctx.actor, loc);
        return Ok(());
    }
    // `#123` and `*name` resolve globally in `match_object`; the name pools it
    // searches are already local. Only those two spellings need the locality
    // test, and they get it here rather than in the resolver, which must stay
    // global for `@tel`/`@link`.
    let global_spelling = {
        let t = q.trim();
        t.starts_with('#') || t.starts_with('*')
    };
    let lens = ctx.typed_state.lens();
    match match_object_visible(ctx.w, ctx.actor, &q, |id| {
        look_target_visible(ctx.reg, ctx.w, ctx.actor, id, global_spelling, lens)
    }) {
        Ok(target) => {
            look_at(ctx.reg, ctx.w, ctx.actor, target, ctx.out, lens);
            Ok(())
        }
        // A matched-but-imperceptible, DARK, GOING, or distant target falls
        // through exactly like a name that matched nothing: the `detail:`
        // keyword fallback, then the byte-identical NoMatch refusal. No
        // existence, ambiguity, or ordinal oracle either way.
        Err(MatchErr::NoMatch) => {
            // `look <keyword>`: room details stored as `detail:<keyword>`
            // attributes on the room (inheritable), then on the looker.
            let attr = format!("detail:{}", q.trim());
            let detail = loc
                .and_then(|l| attr_text(ctx.w, l, &attr))
                .or_else(|| attr_text(ctx.w, ctx.actor, &attr))
                // 16b cut D.5 (16c `B-12`): then each detail prefix a module
                // registered for a namespace it owns, room first and looker
                // second again, in registration order. A pack writes its
                // details under its own namespace (`atlas:detail:sign`), so
                // without this arm the Welcome Hall's sign — the thing that
                // tells a new player how to reach the simulator — could not
                // be read at all. The keyword is folded the way the writer
                // folded it, through the one shared fold, so a keyword
                // authored with a space is found as typed.
                //
                // The room and the looker, and deliberately nothing else: a
                // detail a pack writes onto an ITEM standing in the room (13
                // of the 36 keywords the shipped packs author, the Simulator
                // Selector's `screen` among them) is still unreadable.
                // Whether a room's contents are as public as the room's own
                // prose — and what that would mean for a DARK or a carried
                // thing — is a decision and not an oversight, so 16c's `B-12`
                // stays open for that half.
                .or_else(|| {
                    let folded = crate::attr::fold_detail_keyword(&q);
                    ctx.reg.detail_prefixes().find_map(|prefix| {
                        let attr = format!("{prefix}{folded}");
                        loc.and_then(|l| attr_text(ctx.w, l, &attr))
                            .or_else(|| attr_text(ctx.w, ctx.actor, &attr))
                    })
                });
            match detail {
                Some(text) => {
                    // A player can write a detail on their own room or object.
                    ctx.out
                        .player_text_to_actor(ctx.actor, "system", "", &text, "", None);
                    Ok(())
                }
                None => Err(MatchErr::NoMatch.into()),
            }
        }
        Err(e) => Err(e.into()),
    }
}

/// What `look <target>` lists inside a target that is no room: the contents of a **thing** that is not
/// `OPAQUE` (a shop shelf), and an actor's carry only for whoever controls them.
fn contents_in_view(
    reg: &Registry,
    w: &World,
    looker: ObjId,
    target: ObjId,
    lens: crate::action_state::TypedStateLens<'_>,
) -> Vec<ObjId> {
    let Some(o) = w.get(target) else {
        return Vec::new();
    };
    let shown = !o.contents.is_empty()
        && !o.flags.contains(Flags::OPAQUE)
        && (o.kind == ObjKind::Thing || perm::controls(w, looker, target));
    if !shown {
        return Vec::new();
    }
    let see_hidden = perm::has_power(w, looker, Powers::SEE_HIDDEN);
    o.contents
        .iter()
        .copied()
        .filter(|&c| {
            w.get(c).is_some_and(|co| {
                !co.flags.contains(Flags::GOING)
                    && (!co.flags.contains(Flags::DARK)
                        || see_hidden
                        || perm::controls(w, looker, c))
            }) && perceives_via(reg.hooks(HookPoint::Perceive), w, looker, c, lens)
        })
        .collect()
}

/// Whether `looker` finds `item` by looking at `holder`, a thing near them: `look <holder>` takes it and
/// lists the item.
pub(crate) fn look_shows(
    reg: &Registry,
    w: &World,
    looker: ObjId,
    holder: ObjId,
    item: ObjId,
    lens: crate::action_state::TypedStateLens<'_>,
) -> bool {
    is_nearby(w, looker, holder)
        && look_target_visible(reg, w, looker, holder, false, lens)
        && contents_in_view(reg, w, looker, holder, lens).contains(&item)
}

/// Show one object to a looker: rooms render as a full [`mush_proto::RoomView`];
/// everything else shows its desc plus (for non-`OPAQUE` **things**)
/// contents. A player with a saved look shows the game's line about it first
/// ([`appearance_line`]), and the desc they wrote on a line of its own below.
/// That line starts with the game's words, or a player could write one that
/// reads as the game's. An actor's carry is private — `look <player>` never lists
/// another character's inventory unless the looker controls them
/// (`inventory` is how you see your own).
fn look_at(
    reg: &Registry,
    w: &World,
    looker: ObjId,
    target: ObjId,
    out: &mut Outbox,
    lens: crate::action_state::TypedStateLens<'_>,
) {
    let Some(o) = w.get(target) else { return };
    if o.kind == ObjKind::Room {
        show_room(reg, w, looker, target, out, lens);
        return;
    }
    let head = RichText::new().span(name_span(w, target)).text(" -- ");
    // Whoever is looked at wrote it. Of a thing nobody is named.
    let author = (o.kind == ObjKind::Player).then(|| obj_ref(w, target));
    let desc = attr_text(w, target, "desc");
    if let Some(line) = appearance_line(reg, w, target, lens) {
        out.to_actor(looker, OutputEvent::Sys(head.text(line)));
        if let Some(desc) = desc {
            out.player_text_to_actor(looker, "system", "In their own words: ", &desc, "", author);
        }
    } else {
        let desc = desc.unwrap_or_else(|| "You see nothing special.".to_string());
        out.to_actor(
            looker,
            OutputEvent::Sys(head.span(Span::player_text(desc, author))),
        );
    }
    let contents = contents_in_view(reg, w, looker, target, lens);
    if !contents.is_empty() {
        let mut text = RichText::plain("Contents:");
        for c in contents {
            text = text.text(" ").span(name_span(w, c));
        }
        out.to_actor(looker, OutputEvent::Sys(text));
    }
}

fn examine_cmd(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let q = ctx.args.raw().to_string();
    let target = match_object(ctx.w, ctx.actor, if q.is_empty() { "me" } else { &q })?;
    // M11 per-observer projection: a concealed target the examiner cannot
    // perceive is unresolvable — the same NoMatch a non-existent name gives, so
    // `examine <name>`/`examine #dbref` cannot confirm a cloaked subject's
    // presence (even for a controller with no piercing sense). Self is always
    // perceivable; free pass with no Perceive hook registered.
    if target != ctx.actor && !ctx.can_perceive(ctx.actor, target) {
        return Err(MatchErr::NoMatch.into());
    }
    let w = &*ctx.w;
    let o = w.get(target).ok_or(MatchErr::NoMatch)?;
    let header = RichText::new()
        .span(name_span(w, target))
        .text(format!("({target})"));

    if !perm::can_examine(w, ctx.actor, target) {
        // CORE-M4: prevent non-controllers from using `examine #dbref` /
        // `*name` as a global database or `DARK` presence oracle. Same-room
        // visible objects keep the classic public owner line.
        if o.flags.contains(Flags::GOING) || !is_nearby(w, ctx.actor, target) {
            return Err(MatchErr::NoMatch.into());
        }
        let see_hidden = perm::has_power(w, ctx.actor, Powers::SEE_HIDDEN);
        if !see_hidden && o.kind != ObjKind::Room {
            if o.flags.contains(Flags::DARK) {
                return Err(MatchErr::NoMatch.into());
            }
            // In a DARK room the actor does not control, uncarried room
            // occupants are hidden (matching `room_view`).
            let carried = w.contents_of(ctx.actor).contains(&target);
            let in_dark_room = !carried
                && w.get(ctx.actor)
                    .and_then(|a| a.location)
                    .is_some_and(|loc| {
                        w.get(loc).is_some_and(|r| r.flags.contains(Flags::DARK))
                            && !perm::controls(w, ctx.actor, loc)
                    });
            if in_dark_room {
                return Err(MatchErr::NoMatch.into());
            }
        }
        // Classic public view: name and owner only.
        let owner = w.get(o.owner).map_or_else(
            || o.owner.to_string(),
            |ow| format!("{}({})", ow.name, o.owner),
        );
        ctx.out.to_actor(
            ctx.actor,
            OutputEvent::Sys(header.text(format!(" is owned by {owner}."))),
        );
        return Ok(());
    }

    ctx.out.to_actor(ctx.actor, OutputEvent::Sys(header));
    let mut flag_names: Vec<&str> = o.flags.iter_names().map(|(n, _)| n).collect();
    flag_names.extend(o.markers.iter().map(smol_str::SmolStr::as_str));
    ctx.out.info(
        ctx.actor,
        format!(
            "Type: {:?}  Flags: {}",
            o.kind,
            if flag_names.is_empty() {
                "(none)".to_string()
            } else {
                flag_names.join(" ")
            }
        ),
    );
    // A privilege is a deliberate grant, never implied by rank, so `examine`
    // shows it (the grant is not private; what it unlocks may be).
    if !o.privileges.is_empty() {
        let names: Vec<&str> = o.privileges.iter_names().map(|(n, _)| n).collect();
        ctx.out
            .info(ctx.actor, format!("Privileges: {}", names.join(" ")));
    }
    ctx.out.info(
        ctx.actor,
        format!(
            "Owner: {}  Zone: {}  Parent: {}",
            fmt_ref(w, Some(o.owner)),
            fmt_ref(w, o.zone),
            fmt_ref(w, o.parent)
        ),
    );
    ctx.out.info(
        ctx.actor,
        format!(
            "Location: {}  Home: {}  Destination: {}",
            fmt_ref(w, o.location),
            fmt_ref(w, o.home),
            fmt_ref(w, o.destination)
        ),
    );
    if !o.locks.is_empty() {
        for (lt, expr) in &o.locks {
            ctx.out.info(ctx.actor, format!("Lock/{lt}: {expr}"));
        }
    }
    let examiner_is_wizard = perm::has_role(w, ctx.actor, Role::Wizard);
    let show_hidden = ctx.switches.has("all");
    for (name, attr) in o.attrs.iter() {
        if attr.flags.contains(AttrFlags::WIZARD_ONLY) && !examiner_is_wizard {
            continue;
        }
        // Module-owned namespaces (and internal `sheet:*` documents even on
        // worlds where no ruleset has registered the `sheet` namespace) hold
        // structured state and staff-only fields: withhold them from examiners
        // who lack that namespace's write role (`Builder+` for `script:`,
        // `Wizard+` for all other module namespaces).
        let name_str = name.as_str();
        if !examiner_is_wizard
            && (!ctx.reg.may_write_attr(w, ctx.actor, None, name_str)
                || name_str
                    .split_once(':')
                    .is_some_and(|(ns, _)| ns.eq_ignore_ascii_case("sheet")))
        {
            continue;
        }
        // SELF_ONLY: readable only by the object itself and staff.
        if attr.flags.contains(AttrFlags::SELF_ONLY) && ctx.actor != target && !examiner_is_wizard {
            continue;
        }
        // HIDDEN: withheld from the normal dump; examine/all shows it.
        if attr.flags.contains(AttrFlags::HIDDEN) && !show_hidden {
            continue;
        }
        let value = match &attr.value {
            AttrValue::Text(s) => s.clone(),
            AttrValue::Json(v) => v.to_string(),
        };
        // The setter, then whatever flags the attribute carries — the
        // examiner has to be able to see that `@set/flag` landed.
        let flags = attr.flags.names();
        let flags = if flags.is_empty() {
            String::new()
        } else {
            format!(" {}", flags.join(" "))
        };
        ctx.out.info(
            ctx.actor,
            format!("{name} [{}{flags}]: {value}", attr.owner),
        );
    }
    // M11 per-observer projection: `examine` dumps raw contents (offline
    // players included), so it must also drop occupants the examiner cannot
    // perceive, or a concealed subject would leak here. Free pass — hence
    // byte-identical output — with no Perceive hook registered.
    let visible: Vec<ObjId> = o
        .contents
        .iter()
        .copied()
        .filter(|&c| ctx.can_perceive(ctx.actor, c))
        .collect();
    if !visible.is_empty() {
        let mut text = RichText::plain("Contents:");
        for c in visible {
            text = text.text(" ").span(name_span(w, c));
        }
        ctx.out.to_actor(ctx.actor, OutputEvent::Sys(text));
    }
    Ok(())
}

fn fmt_ref(w: &World, id: Option<ObjId>) -> String {
    match id {
        None => "*NOTHING*".to_string(),
        Some(id) => w
            .get(id)
            .map_or_else(|| id.to_string(), |o| format!("{}({id})", o.name)),
    }
}

/// Register `look` and `examine`.
pub(super) fn register(reg: &mut Registry) -> Result<(), RegistryError> {
    reg.register_read_only(
        CommandSpec {
            name: "look".into(),
            aliases: vec!["l".into()],
            help: "look [<target>]  --  With no argument, show your current room: \
                   description, visible contents, and exits (DARK and OPAQUE are \
                   honored). With a target, show that object's description. For \
                   a player with a saved look, a line from the game about the \
                   look comes first, and the player's own words below it. \
                   \"look <keyword>\" also finds room details stored in \
                   detail:<keyword> attributes."
                .into(),
            ..CommandSpec::default()
        },
        Arc::new(look_cmd),
    )?;
    reg.register_read_only(
        CommandSpec {
            name: "examine".into(),
            aliases: vec!["ex".into()],
            switches: vec!["all".into()],
            help: "examine[/all] [<target>]  --  Full technical view of an object \
                   you control (or may examine): id, type, flags, owner, zone, \
                   parent, locks, and attributes. Defaults to yourself. Each \
                   attribute shows its setter and its flags in brackets \
                   (`@set/flag` writes those). HIDDEN attributes only show with \
                   /all; SELF_ONLY attributes show only to the object itself and \
                   staff; WIZARD_ONLY ones only to staff. On objects you may not \
                   examine, only the owner is shown."
                .into(),
            ..CommandSpec::default()
        },
        Arc::new(examine_cmd),
    )?;
    Ok(())
}
