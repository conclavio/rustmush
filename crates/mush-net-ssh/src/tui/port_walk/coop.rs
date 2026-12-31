//! **The Co-op tab of the port drawer** (doc 53 unit CL.39): the player's charter in a line, what the Co-op
//! offers, and the key that signs a captain on, from `coop` and `coop_offer` of `port.finance`. The
//! [Treasury desk](super::super::treasury_desk) has the charter whole, with its two acts.

use super::super::exchange_desk::FINANCE_FEED;
use super::super::port_feeds::{
    Gate, Params, PortFeedStore, PortSections, SectionView, section_lines,
};
use super::super::treasury_desk::{charter_words, offer_lines, sign_on};
use super::*;

const SECTIONS: &[&str] = &["coop", "coop_offer"];
const NO_ROOM: &str = "The terms do not fit here. Make the window larger to sign on.";

#[derive(Clone, Debug, Default)]
pub(super) struct CoopTab {
    /// The charter in a line, or why there is none to show.
    charter: String,
    /// The offer as it was read last, `None` before that.
    offer: Option<Value>,
    /// What stands in place of the offer.
    trouble: String,
    /// The player has signed on, and the offer may not have been read again since.
    sent: bool,
    /// The terms of the first press were on the screen whole.
    terms_shown: std::cell::Cell<bool>,
}

/// The sections that the tab shows.
pub(super) fn shows() -> PortSections {
    PortSections::new(FINANCE_FEED, SECTIONS)
}

fn why(view: &SectionView) -> String {
    let lines = section_lines(view, "r", |_| Vec::new());
    let texts = lines.iter().map(Line::to_string);
    texts.collect::<Vec<_>>().join(" ")
}

impl CoopTab {
    fn observe(&mut self, feeds: &PortFeedStore) {
        let view = |section| feeds.view(FINANCE_FEED, section, &Params::new());
        self.charter = match view("coop") {
            SectionView::NotHere => "You hold no charter.".to_owned(),
            SectionView::Data(section) if section.data()["record_unreadable"] == true => {
                "Your charter cannot be read.".to_owned()
            }
            SectionView::Data(section) => {
                let row = section.data();
                let ship = word(row, "hull_name");
                let words = charter_words(row);
                format!("Your charter: {ship} ({}) — {words}", word(row, "mark"))
            }
            view => why(view),
        };
        let offer = view("coop_offer");
        self.trouble = match offer {
            SectionView::NotHere => "The Co-op has no program here.".to_owned(),
            view => why(view),
        };
        self.offer = match offer {
            SectionView::Data(section) => Some(section.data().clone()),
            SectionView::Loading | SectionView::NotHere | SectionView::Failed(_) => None,
        };
        // An older trouble is no answer to the command.
        self.sent &= feeds.is_asking(FINANCE_FEED, "coop_offer", &Params::new());
    }
}

impl PortWalkState {
    pub(super) fn observe_coop(&mut self, feeds: &PortFeedStore) {
        if self.drawer == Some(PortDrawerKind::Coop) {
            self.coop.observe(feeds);
            self.drop_stale_terms();
        }
    }

    /// An offer that no longer gives the terms of the first press asks anew.
    fn drop_stale_terms(&mut self) {
        let Some(terms) = self.armed_sign_on() else {
            return;
        };
        let offer = self.coop.offer.as_ref();
        let now = offer.and_then(|offer| sign_on(offer, &self.custom_hull_input).ok());
        if now.is_none_or(|(_, now)| now != terms) {
            self.armed_drawer_action.disarm();
            self.push_drawer_log(
                "[Co-op] The offer has changed. Press Enter to read it.".to_owned(),
            );
        }
    }

    /// The terms that the first press on Sign On has shown, until the second one or another key.
    pub(super) fn armed_sign_on(&self) -> Option<&str> {
        let armed = self.armed_drawer_action.waiting()?;
        let (command, terms) = armed.split_once('\n')?;
        command.starts_with("+coop/enroll ").then_some(terms)
    }

    /// Takes the terms off the screen when the time for the second press is over. True when the drawer has to be painted
    /// again.
    pub fn disarm_sign_on(&mut self, now: Instant) -> bool {
        let Some(armed) = self.armed_drawer_action.waiting() else {
            return false;
        };
        let over = self.armed_sign_on().is_some() && !self.is_armed(armed, now);
        if over {
            self.armed_drawer_action.disarm();
        }
        over
    }

    /// The tab in this many rows, with the `banner` of a quest. Under a picture there are only five or six,
    /// so what the player signs, the name of the ship and the keys come first. The offer has the rows that
    /// remain, and stands whole on the Treasury desk.
    pub(super) fn coop_lines(
        &self,
        banner: Vec<Line<'static>>,
        width: usize,
        rows: usize,
    ) -> Vec<Line<'static>> {
        let gray = Style::default().fg(Color::Gray);
        let yellow = Style::default().fg(Color::Yellow);
        let wrapped = |text: &str, style: Style| {
            let wrapped = wrap_spans(&[Span::styled(text.to_owned(), style)], width);
            wrapped.into_iter().map(Line::from).collect::<Vec<_>>()
        };
        let mut lines = Vec::new();
        if let Some(terms) = self.armed_sign_on() {
            // Nobody agrees to what they cannot read.
            let asks = wrapped(&format!("Press Enter again to send: {terms}."), yellow);
            let fits = asks.len() <= rows;
            self.coop.terms_shown.set(fits);
            lines.extend(if fits { asks } else { wrapped(NO_ROOM, yellow) });
        }
        let edit_tag = if self.editing_hull_name {
            " [TYPING: Enter=ok Esc=cancel]"
        } else {
            " (r:next  n:edit  Enter:enroll)"
        };
        let hull_line = format!("Hull: {}{edit_tag}", self.custom_hull_input);
        lines.push(Line::from(Span::styled(
            truncate_str(&hull_line, width),
            yellow.add_modifier(Modifier::BOLD),
        )));
        let first = lines.len();
        lines.push(Line::from(Span::styled(
            truncate_str(
                "Keys: Enter:sign on  s:charter, license, treasury  t:+coop  p:+coop/refit prospector",
                width,
            ),
            Style::default().fg(Color::Green),
        )));
        lines.extend(banner);
        lines.extend(wrapped(
            &self.coop.charter,
            Style::default().fg(Color::Cyan),
        ));
        if !self.coop.trouble.is_empty() {
            lines.extend(wrapped(&self.coop.trouble, yellow));
        }
        if let Some(offer) = &self.coop.offer {
            if let Gate::Shut(why) = Gate::of(offer, "can_enroll") {
                lines.extend(wrapped(&format!("Sign On: {why}"), yellow));
            }
            for line in offer_lines(offer) {
                lines.extend(wrapped(&line, gray));
            }
        }
        if lines.len() > rows && first < rows {
            lines.truncate(rows - 1);
            lines.push(Line::from(Span::styled("... s: all of it", gray)));
        }
        lines
    }

    /// The key that signs on with the name in the box: the first press says on what terms, the second one
    /// sends it, and it goes out once.
    pub(super) fn press_sign_on(&mut self, now: Instant, out: &mut WalkKeyOutcome) {
        if self.coop.sent {
            self.push_drawer_log("[Co-op] Sent, waiting for the game.".to_owned());
            return;
        }
        // As on a desk: a key that is held down is no second press.
        if self.spending.key.repeats(now) {
            return;
        }
        let Some(offer) = &self.coop.offer else {
            // The log has no rows while a press waits.
            self.armed_drawer_action.disarm();
            self.push_drawer_log(format!("[Co-op] Sign On: {}", self.coop.trouble));
            return;
        };
        match sign_on(offer, &self.custom_hull_input) {
            Err(why) => {
                self.armed_drawer_action.disarm();
                self.push_drawer_log(format!("[Co-op] Sign On: {why}"));
            }
            Ok((command, terms)) => {
                let second = self.is_armed(&format!("{command}\n{terms}"), now);
                if !self.coop.terms_shown.replace(false) && second {
                    self.armed_drawer_action.disarm();
                    self.push_drawer_log(format!("[Co-op] {NO_ROOM}"));
                    return;
                }
                if self.confirms(&command, &terms, &[], now) {
                    self.push_drawer_log(format!("> {command}"));
                    out.commands.push(command);
                    out.refresh = vec![shows()];
                    self.coop.sent = true;
                } else {
                    self.spending.key.press(now);
                }
            }
        }
    }
}

#[cfg(test)]
mod tests;
