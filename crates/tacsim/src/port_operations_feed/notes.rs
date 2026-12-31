//! The `notes` section of `port.operations`: the reader's own character notes.

use mush_core::{ObjId, World};
use mush_jobs::{OwnNote, own_notes};
use serde_json::{Value, json};

use crate::port_feed_wire::{NO_CAP, capped};

/// The text is whole, because a client gives it back to the reader to edit.
fn build_note_json(own: &OwnNote<'_>) -> Value {
    let (note, blocked) = (own.note, &own.blocked);
    json!({
        "category": note.category.as_str(),
        "text": note.text,
        "is_approved": note.approved.is_some(),
        "can_edit": blocked.is_none(),
        "edit_blocked_text": blocked,
        "can_delete": blocked.is_none(),
        "delete_blocked_text": blocked,
    })
}

pub(super) fn build_notes_json(w: &World, actor: ObjId) -> Value {
    capped(own_notes(w, actor), NO_CAP, |own| build_note_json(&own))
}

#[cfg(test)]
mod tests {
    use super::*;

    use crate::port_feed_wire::test_rig::{name_faults, rows};
    use crate::port_operations_feed::tests::{TestResult, enabled_world, pull};

    /// The notes of a player go to them alone, by category, whole and with whether staff approved them.
    /// A note that is for staff only leaves no trace in what they are sent.
    #[test]
    fn a_player_reads_their_own_notes_and_no_sign_of_what_staff_keep() -> TestResult {
        let mut tw = enabled_world();
        let [alice, bob] = ["Alice", "Bob"].map(|name| tw.spawn_player(name));
        let staff = ObjId(1);
        let long = "\u{2014}".repeat(2_000);
        let _ = tw.run(alice, &format!("+note me/route={long}"));
        let _ = tw.run(alice, "+note me/goals=A ship of my own.");
        let _ = tw.run(staff, "+note/approve Alice/goals");
        let notes = |tw: &mut mush_testkit::TestWorld, who| {
            let args = json!({ "sections": ["notes"] });
            pull(tw, who, args).ok_or("the feed answers")
        };
        let frame = notes(&mut tw, alice)?;
        check_eq!(name_faults(&frame), Vec::<String>::new());
        let hers = &frame["notes"];
        let open = json!({
            "can_edit": true,
            "edit_blocked_text": null,
            "can_delete": true,
            "delete_blocked_text": null,
        });
        let row = |category: &str, text: &str, approved: bool| {
            crate::port_feed_wire::merged(
                json!({ "category": category, "text": text, "is_approved": approved }),
                open.clone(),
            )
        };
        check_eq!(
            hers,
            &json!({
                "rows": [row("goals", "A ship of my own.", true), row("route", &long, false)],
                "total": 2,
                "truncated": false,
            })
        );
        for other in [bob, staff] {
            check_eq!(notes(&mut tw, other)?["notes"]["total"], json!(0));
        }

        for line in ["watch=Keep an eye on her.", "route=She lies about it."] {
            let _ = tw.run(staff, &format!("+note/staff Alice/{line}"));
        }
        check_eq!(&notes(&mut tw, alice)?["notes"], hers);
        Ok(())
    }

    /// Notes that do not fit in a frame are cut whole, and the list says so.
    #[test]
    fn too_many_long_notes_lose_whole_rows_and_say_so() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let long = "x".repeat(mush_jobs::MAX_NOTE_TEXT_BYTES);
        for n in 1..=9 {
            let _ = tw.run(alice, &format!("+note me/part{n}={long}"));
        }
        let frame = pull(&mut tw, alice, json!({})).ok_or("the feed answers")?;
        let list = &frame["notes"];
        let kept = rows(list)?;
        check!((1..9).contains(&kept.len()), "{}", kept.len());
        check!(kept.iter().all(|row| row["text"] == json!(long)));
        check_eq!(list["total"], json!(9));
        check_eq!(list["truncated"], json!(true));
        check!(frame["license"].is_object());
        Ok(())
    }
}
