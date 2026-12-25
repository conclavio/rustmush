//! The `tickets` section of `port.operations`: the reader's requests to staff.

use std::cmp::Reverse;

use mush_core::output::display_name;
use mush_core::{ObjId, World};
use mush_jobs::{Job, JobComment, JobStatus, job_for_actor, jobs_for_actor};
use serde_json::{Value, json};
use smol_str::SmolStr;

use crate::port_feed_wire::{capped, merged, preview};

/// Maximum actor-scoped tickets returned per frame.
const MAX_TICKETS: usize = 32;
/// The most comments of the ticket that a client named.
const MAX_COMMENTS: usize = 32;

fn job_status_label(status: JobStatus) -> &'static str {
    match status {
        JobStatus::Open => "open",
        JobStatus::InProgress => "in_progress",
        JobStatus::Resolved => "resolved",
        JobStatus::Denied => "denied",
    }
}

/// One comment, with `text` as it is.
fn build_comment_json(w: &World, c: &JobComment, text: &str) -> Value {
    json!({
        "who_id": c.who.to_string(),
        "who_name": display_name(w, c.who),
        "at_utc": c.ts,
        "text": text,
    })
}

/// The whole comments of a ticket: the first, which is what its opener asked, and then the newest
/// first, because a cut takes the last rows.
fn build_thread_json(w: &World, job: &Job) -> Value {
    let mut thread: Vec<&JobComment> = job.comments.iter().rev().collect();
    if let Some(first) = thread.pop() {
        thread.insert(0, first);
    }
    capped(thread, MAX_COMMENTS, |c| build_comment_json(w, c, &c.text))
}

/// The names and the comments are those `+jobs` and `+job` print to the opener and the assignee. The
/// whole thread comes only with the ticket that the client `named`.
fn build_ticket_json(w: &World, actor: ObjId, job: &Job, named: bool) -> Value {
    let latest_comment = job.comments.last().map(|c| {
        let (text, text_truncated) = preview(&c.text);
        merged(
            build_comment_json(w, c, text),
            json!({ "text_truncated": text_truncated }),
        )
    });
    json!({
        "id": job.id,
        "queue": job.queue.as_str(),
        "title": job.title.as_str(),
        "status": job_status_label(job.status),
        "opener_name": display_name(w, job.opener),
        "assignee_name": job.assignee.map(|who| display_name(w, who)),
        "is_opener": job.opener == actor,
        "is_assignee": job.assignee == Some(actor),
        "tags": job.tags.iter().map(SmolStr::as_str).collect::<Vec<_>>(),
        "comment_count": job.comments.len(),
        "latest_comment": latest_comment,
        "comments": named.then(|| build_thread_json(w, job)),
        "opened_utc": job.opened_at,
        "updated_utc": job.updated_at,
    })
}

/// The reader's tickets: open before closed, the last touched first. With `ticket_id` that one alone,
/// and it is there when it is closed too, as in `+job`. Somebody else's is no ticket at all.
pub(super) fn build_tickets_json(
    w: &World,
    actor: ObjId,
    include_closed: bool,
    ticket_id: Option<u64>,
) -> Value {
    let named = ticket_id.is_some();
    let mut jobs = match ticket_id {
        Some(id) => job_for_actor(w, actor, id).into_iter().collect(),
        None => jobs_for_actor(w, actor, include_closed),
    };
    jobs.sort_by_key(|j| (j.status.is_terminal(), Reverse((j.updated_at, j.id))));
    capped(jobs, MAX_TICKETS, |j| build_ticket_json(w, actor, j, named))
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::port_feed_wire::test_rig::{name_faults, rows};
    use crate::port_operations_feed::tests::{TestResult, enabled_world, pull};

    #[test]
    fn isolates_actor_tickets_and_filters_closed_ones() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");

        let _ = tw.run(alice, "+request Need clearance check=please verify");
        let _ = tw.run(bob, "+request Bob private request=secret");

        let args = json!({ "sections": ["tickets"] });
        let alice_frame = pull(&mut tw, alice, args.clone()).ok_or("the feed answers")?;
        let bob_frame = pull(&mut tw, bob, args).ok_or("the feed answers")?;

        let alice_tickets = rows(&alice_frame["tickets"])?;
        let bob_tickets = rows(&bob_frame["tickets"])?;
        check_eq!(alice_tickets.len(), 1);
        check_eq!(bob_tickets.len(), 1);
        check_eq!(alice_tickets[0]["is_opener"], json!(true));
        check!(
            alice_tickets[0]["title"]
                .as_str()
                .is_some_and(|t| t.contains("Need clearance check"))
        );
        check!(
            bob_tickets[0]["title"]
                .as_str()
                .is_some_and(|t| t.contains("Bob private request"))
        );

        // A closed one is left out unless the reader asks for closed ones, or for that very one.
        let id = alice_tickets[0]["id"].clone();
        let _ = tw.run(ObjId(1), &format!("+job/approve {id}=done"));
        for (more, shown) in [
            (json!({}), 0),
            (json!({ "include_closed_tickets": false }), 0),
            (json!({ "include_closed_tickets": true }), 1),
            (json!({ "ticket_id": id }), 1),
        ] {
            let asked = merged(json!({ "sections": ["tickets"] }), more);
            let frame = pull(&mut tw, alice, asked.clone()).ok_or("the feed answers")?;
            let list = rows(&frame["tickets"])?;
            check_eq!((&asked, list.len()), (&asked, shown));
            check!(list.iter().all(|row| row["status"] == json!("resolved")));
        }
        // To name one reads no other (R1-10-03).
        let named = |tw: &mush_testkit::TestWorld, id: u64| {
            let _ = mush_core::read_count::take();
            let list = build_tickets_json(tw.world(), alice, false, Some(id));
            (list["total"].clone(), mush_core::read_count::take())
        };
        check_eq!(named(&tw, id.as_u64().ok_or("a number")?), (json!(1), 1));
        check_eq!(named(&tw, 99), (json!(0), 0));
        // Nobody else is sent it, whatever they ask for.
        for more in [
            json!({ "include_closed_tickets": true }),
            json!({ "ticket_id": id }),
        ] {
            let asked = merged(json!({ "sections": ["tickets"] }), more);
            let frame = pull(&mut tw, bob, asked).ok_or("the feed answers")?;
            let list = rows(&frame["tickets"])?;
            check!(list.iter().all(|row| row["id"] != id), "{list:?}");
        }
        Ok(())
    }

    /// The thread of a ticket goes to the one who opened it and to the staff who work on it, whole and
    /// only when they name it: what was asked first, and then the newest. To anybody else a ticket with
    /// that number is no ticket, and so it is to staff who do not work on it.
    #[test]
    fn the_thread_of_a_ticket_goes_to_its_author_and_the_staff_on_it() -> TestResult {
        let mut tw = enabled_world();
        let [alice, bob] = ["Alice", "Bob"].map(|name| tw.spawn_player(name));
        let staff = ObjId(1);
        let asked = "\u{2014}".repeat(1_000);
        let _ = tw.run(alice, &format!("+request Rig lamp={asked}"));
        let _ = tw.run(bob, "+request Another=elsewhere");
        let _ = tw.run(staff, "+job/comment 1=Which rig?");
        let _ = tw.run(alice, "+job/comment 1=The one in slot two.");
        let thread = |tw: &mut mush_testkit::TestWorld, who, id: u64| {
            let args = json!({ "sections": ["tickets"], "ticket_id": id });
            pull(tw, who, args).ok_or("the feed answers")
        };
        let frame = thread(&mut tw, alice, 1)?;
        check_eq!(name_faults(&frame), Vec::<String>::new());
        check_eq!(frame["tickets"]["total"], json!(1));
        let told = &frame["tickets"]["rows"][0]["comments"];
        let said: Vec<Value> = rows(told)?
            .iter()
            .map(|c| json!([c["who_name"], c["text"]]))
            .collect();
        let god = display_name(tw.world(), staff);
        check_eq!(
            said,
            [
                json!(["Alice", asked]),
                json!(["Alice", "The one in slot two."]),
                json!([god, "Which rig?"]),
            ]
        );
        // `+job` prints the same three to her.
        let events = tw.run(alice, "+job 1");
        let printed = tw.seen_by(&events, alice).join("\n");
        for comment in rows(told)? {
            let text = comment["text"].as_str().ok_or("a text")?;
            check!(printed.contains(text), "{text}: {printed}");
        }

        for (who, id) in [(bob, 1), (alice, 2), (staff, 1), (alice, 99)] {
            let frame = thread(&mut tw, who, id)?;
            check_eq!((who, id, &frame["tickets"]["total"]), (who, id, &json!(0)));
            check!(!frame.to_string().contains("slot two"), "{frame}");
        }
        let _ = tw.run(staff, &format!("+job/assign 1={staff}"));
        let theirs = thread(&mut tw, staff, 1)?;
        check_eq!(&theirs["tickets"]["rows"][0]["comments"], told);
        // The list has the latest comment and no thread.
        let list = pull(&mut tw, alice, json!({ "sections": ["tickets"] }));
        let list = list.ok_or("the feed answers")?;
        let row = &list["tickets"]["rows"][0];
        check_eq!(row.get("comments"), Some(&Value::Null));
        check_eq!(row["latest_comment"]["text"], json!("The one in slot two."));
        Ok(())
    }

    /// A thread that is too long loses its older replies and never what was asked, whether there are
    /// too many or they are too large for a frame.
    #[test]
    fn a_long_thread_keeps_what_was_asked_and_the_newest() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let long = "x".repeat(mush_jobs::MAX_JOB_COMMENT_BYTES - 8);
        for (ticket, tail) in [(1, String::new()), (2, long)] {
            let _ = tw.run(alice, &format!("+request Ticket {ticket}=asked{tail}"));
            for n in 1..=40 {
                let _ = tw.run(alice, &format!("+job/comment {ticket}=no {n:02} {tail}"));
            }
            let args = json!({ "sections": ["tickets"], "ticket_id": ticket });
            let frame = pull(&mut tw, alice, args).ok_or("the feed answers")?;
            let list = &frame["tickets"]["rows"][0]["comments"];
            let kept = rows(list)?;
            check!((3..=MAX_COMMENTS).contains(&kept.len()), "{}", kept.len());
            check_eq!(kept.len() == MAX_COMMENTS, tail.is_empty());
            check_eq!(list["total"], json!(41));
            check_eq!(list["truncated"], json!(true));
            for (row, start) in kept.iter().zip(["asked", "no 40", "no 39"]) {
                let text = row["text"].as_str().ok_or("a text")?;
                check!(text.starts_with(start), "{start}: {row}");
            }
        }
        Ok(())
    }

    /// **B-554**: sixteen tickets with comments at their limit used to refuse the whole frame. Each
    /// comment is now a preview that says so, and a ticket carries the names `+jobs` prints.
    #[test]
    fn long_tickets_do_not_cost_the_reader_the_frame() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let long = "\u{2014}".repeat(mush_jobs::MAX_JOB_COMMENT_BYTES / 3);
        for n in 1..=16 {
            let _ = tw.run(alice, &format!("+request Ticket {n}={long}"));
        }
        let _ = tw.run(ObjId(1), "+job/assign 1=#1");
        let frame = pull(&mut tw, alice, json!({})).ok_or("the feed answers")?;
        check!(frame["license"].is_object(), "{frame}");
        check_eq!(name_faults(&frame), Vec::<String>::new());
        let list = rows(&frame["tickets"])?;
        check_eq!(list.len(), 16);
        let find = |id: u64| list.iter().find(|row| row["id"] == json!(id));
        let waiting = find(2).ok_or("ticket 2")?;
        check_eq!(waiting["latest_comment"]["text_truncated"], json!(true));
        let text = waiting["latest_comment"]["text"].as_str().ok_or("a text")?;
        check!(text.len() <= 512 && long.starts_with(text), "{text}");
        check_eq!(waiting["opener_name"], json!("Alice"));
        check_eq!(waiting["assignee_name"], Value::Null);
        let taken = find(1).ok_or("ticket 1")?;
        let staff = display_name(tw.world(), ObjId(1));
        check_eq!(taken["assignee_name"], json!(staff));
        let events = tw.run(alice, "+jobs");
        let printed = tw.seen_by(&events, alice).join("\n");
        check!(printed.contains(&format!("Alice / {staff}")), "{printed}");
        Ok(())
    }

    /// **B-553**: forty open tickets do not fit. The frame says that there are forty, and a closed one
    /// takes no open one's place.
    #[test]
    fn a_cut_ticket_list_says_so_and_keeps_the_open_ones() -> TestResult {
        let mut tw = enabled_world();
        let staff = ObjId(1);
        for n in 1..=41 {
            let _ = tw.run(staff, &format!("+request Ticket {n}=please"));
        }
        let _ = tw.run(staff, "+job/approve 41=done");
        let all = json!({ "include_closed_tickets": true });
        let frame = pull(&mut tw, staff, all).ok_or("the feed answers")?;
        let list = &frame["tickets"];
        check_eq!(rows(list)?.len(), MAX_TICKETS);
        check_eq!(list["total"], json!(41));
        check_eq!(list["truncated"], json!(true));
        check!(
            rows(list)?.iter().all(|row| row["status"] == json!("open")),
            "{list}"
        );
        Ok(())
    }
}
