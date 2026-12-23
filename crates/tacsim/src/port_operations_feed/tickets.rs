//! The `tickets` section of `port.operations`: the reader's requests to staff.

use std::cmp::Reverse;

use mush_core::output::display_name;
use mush_core::{ObjId, World};
use mush_jobs::{Job, JobStatus, jobs_for_actor};
use serde_json::{Value, json};
use smol_str::SmolStr;

use crate::port_feed_wire::{capped, preview};

/// Maximum actor-scoped tickets returned per frame.
const MAX_TICKETS: usize = 32;

fn job_status_label(status: JobStatus) -> &'static str {
    match status {
        JobStatus::Open => "open",
        JobStatus::InProgress => "in_progress",
        JobStatus::Resolved => "resolved",
        JobStatus::Denied => "denied",
    }
}

/// The names and the comments are those `+jobs` and `+job` print to the opener and the assignee.
fn build_ticket_json(w: &World, actor: ObjId, job: &Job) -> Value {
    let latest_comment = job.comments.last().map(|c| {
        let (text, text_truncated) = preview(&c.text);
        json!({
            "who_id": c.who.to_string(),
            "who_name": display_name(w, c.who),
            "at_utc": c.ts,
            "text": text,
            "text_truncated": text_truncated,
        })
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
        "opened_utc": job.opened_at,
        "updated_utc": job.updated_at,
    })
}

/// The reader's tickets: open before closed, the last touched first.
pub(super) fn build_tickets_json(w: &World, actor: ObjId, include_closed: bool) -> Value {
    let mut jobs = jobs_for_actor(w, actor, include_closed);
    jobs.sort_by_key(|j| (j.status.is_terminal(), Reverse((j.updated_at, j.id))));
    capped(jobs, MAX_TICKETS, |j| build_ticket_json(w, actor, j))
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

        // **B-558**: a closed ticket is sent to its own, and only when they ask for it.
        let closed = alice_tickets[0]["id"].clone();
        let _ = tw.run(ObjId(1), &format!("+job/approve {closed}=done"));
        for (reader, asked, sent) in [(alice, false, 0), (alice, true, 1), (bob, true, 1)] {
            let args = json!({ "sections": ["tickets"], "include_closed_tickets": asked });
            let frame = pull(&mut tw, reader, args).ok_or("the feed answers")?;
            let list = rows(&frame["tickets"])?;
            check_eq!((reader, asked, list.len()), (reader, asked, sent));
            let hers = list.iter().any(|row| row["id"] == closed);
            check_eq!(
                (reader, asked, hers),
                (reader, asked, reader == alice && asked)
            );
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
