//! **The void that the server offers after friendly fire** (doc 53 unit CL.38a). The server drops it at the
//! player's next command (Q-53-9), and a question that a desk sends by itself is one, so while an offer is
//! open the client sends none. To ask for a feed is no command. The twins are `voidOffer.svelte.ts` and
//! Unity's `TacSimVoidOffer.cs`.

use std::sync::Arc;

use serde_json::Value;

use super::port_feeds::{Params, PortFeedStore, PortSections, Section, SectionView};

const FEED: &str = "port.operations";
const SECTIONS: &[&str] = &["active_fields"];
/// The game's clock runs this much faster than the real one.
pub const IC_RATE: i64 = 24;

/// What the request layer has to watch for it, whatever is on the screen.
#[must_use]
pub fn watched() -> PortSections {
    PortSections::new(FEED, SECTIONS)
}

#[derive(Debug, Default)]
pub struct VoidOffer {
    /// The answer whose offer a command has ended.
    over: Option<Arc<Value>>,
    /// The `until_ic` that has passed. The game may still tell of that offer, because its clock differs.
    ran_out: Option<i64>,
}

impl VoidOffer {
    /// The `void_offer` that is open at `now`, in Unix seconds.
    #[must_use]
    pub fn open<'a>(&self, feeds: &'a PortFeedStore, now: i64) -> Option<&'a Value> {
        self.held(feeds)
            .filter(|section| !has_run_out(section, now))
            .map(|section| &section.data()["void_offer"])
    }

    /// The player has sent a command.
    pub fn command_sent(&mut self, feeds: &mut PortFeedStore) {
        if let Some(section) = self.held(feeds) {
            self.over = Some(Arc::clone(section.answer()));
            feeds.refresh(FEED, SECTIONS);
        }
    }

    /// Asks again once when the time of an offer has passed.
    pub fn tick(&mut self, feeds: &mut PortFeedStore, now: i64) {
        let held = self.held(feeds);
        let passed = held.filter(|section| has_run_out(section, now));
        let until = passed.and_then(|section| section.data()["void_offer"]["until_ic"].as_i64());
        if until.is_some() && until != self.ran_out {
            self.ran_out = until;
            feeds.refresh(FEED, SECTIONS);
        }
    }

    /// The last answer, when it has an offer that no command has ended.
    fn held<'a>(&self, feeds: &'a PortFeedStore) -> Option<&'a Section> {
        let SectionView::Data(section) = feeds.view(FEED, SECTIONS[0], &Params::new()) else {
            return None;
        };
        let ended = |over: &Arc<Value>| Arc::ptr_eq(over, section.answer());
        (section.data()["void_offer"].is_object() && !self.over.as_ref().is_some_and(ended))
            .then_some(section)
    }
}

/// Whether the time of the offer has passed at `now`. Never when the server did not say when it does. The
/// server still takes the void at `until_ic` itself, so in the last second the offer is open.
fn has_run_out(section: &Section, now: i64) -> bool {
    let (offer, header) = (&section.data()["void_offer"], section.frame());
    let until = offer["until_ic"].as_i64().zip(header["now_ic"].as_i64());
    let until = until.zip(header["now_utc"].as_i64());
    until.is_some_and(|((until, now_ic), read)| {
        now.saturating_sub(read).saturating_mul(IC_RATE) > until.saturating_sub(now_ic)
    })
}

#[cfg(test)]
mod tests {
    use serde_json::json;

    use super::super::app::InputResult;
    use super::super::recorded_server::{ANSWERED, RecordedServer, sample};
    use super::*;

    const OFFERED: &[&str] = &["port.operations/active_fields"];

    /// The server offers a void at 0 by both clocks, until 600 IC, and its hint says so.
    fn offered() -> RecordedServer {
        let mut server = RecordedServer::new();
        server.app.set_clock(|| 0);
        let field = sample("port_operations_field.json");
        let operations = server.frames.get_mut(FEED).unwrap();
        for key in ["active_fields", "now_ic", "now_utc"] {
            operations[key] = field[key].clone();
        }
        server.change(OFFERED);
        server.pass(ANSWERED);
        assert_eq!(server.asked.len(), 1);
        server.asked.clear();
        server
    }

    #[test]
    fn nobody_asks_for_an_offer_before_a_hint_names_it() {
        let mut server = RecordedServer::new();
        server.change(&["port.operations/license"]);
        server.pass(ANSWERED);
        assert_eq!(server.asked, []);
    }

    /// 53c §5.11: opening a tab no longer ends the offer, whichever tab it is.
    #[test]
    fn a_player_goes_through_every_tab_and_the_offer_stays_open() {
        let mut server = offered();
        server.press(b"\x02");
        server.pass(ANSWERED);
        assert!(server.screen().contains("Void the friendly fire"));
        for keys in [b"1", b"2", b"3", b"4", b"5", b"6", b"r"] {
            server.press(keys);
            server.pass(ANSWERED);
        }
        assert_eq!(server.commands, [""; 0]);
        let query = |server: &mut RecordedServer| {
            let mut result = InputResult::default();
            server
                .app
                .submit_ui_command("+claim/list".to_owned(), &mut result);
            result.submit
        };
        assert_eq!(query(&mut server), [""; 0], "a query waits");
        assert!(server.screen().contains("Void the friendly fire"));

        server.press(b"\r\r");
        assert_eq!(server.commands, ["+field/void"]);
        assert!(!server.screen().contains("Void the friendly fire"));
        assert_eq!(query(&mut server), ["+claim/list"], "nothing waits now");
    }

    /// The clocks count whole seconds. The last one of an offer is the player's.
    #[test]
    fn the_last_second_of_an_offer_is_open() {
        let mut server = offered();
        server.app.set_clock(|| 100);
        let operations = server.frames.get_mut(FEED).unwrap();
        operations["now_utc"] = json!(100);
        operations["now_ic"] = json!(577);
        server.change(OFFERED);
        server.pass(ANSWERED);
        server.press(b"\x02");
        server.pass(ANSWERED);
        let offer = "Void the friendly fire";
        assert!(server.screen().contains(offer), "23 IC seconds are left");
        server.app.set_clock(|| 101);
        assert!(!server.screen().contains(offer));
    }

    #[test]
    fn it_ends_with_the_next_command_and_by_the_clock_and_asks_once() {
        let mut server = offered();
        server.frames.get_mut(FEED).unwrap()["active_fields"]["void_offer"] = json!(null);
        server.press(b"+who\r");
        server.pass(ANSWERED);
        assert_eq!(server.commands, ["+who"]);
        assert_eq!(server.asked.len(), 1, "after the command");

        let mut server = offered();
        server.app.set_clock(|| 25);
        server.pass(ANSWERED);
        assert_eq!(server.asked, []);
        server.app.set_clock(|| 26);
        for _ in 0..4 {
            server.pass(ANSWERED);
        }
        // Another clock than the server's does not make it ask again and again.
        assert_eq!(server.asked.len(), 1);
        // The same offer to another character is one that has not run out yet for them.
        server.log_in("#8", "Ben");
        server.asked.clear();
        server.change(OFFERED);
        for _ in 0..4 {
            server.pass(ANSWERED);
        }
        assert_eq!(server.asked.len(), 2, "for the hint, and when it ran out");
    }
}
