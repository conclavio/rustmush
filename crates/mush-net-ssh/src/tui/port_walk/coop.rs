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
            SectionView::Data(section) => {
                self.sent &= section.old && section.trouble.is_none();
                Some(section.data().clone())
            }
            SectionView::Loading => None,
            SectionView::NotHere | SectionView::Failed(_) => {
                self.sent = false;
                None
            }
        };
    }
}

impl PortWalkState {
    pub(super) fn observe_coop(&mut self, feeds: &PortFeedStore) {
        if self.drawer == Some(PortDrawerKind::Coop) {
            self.coop.observe(feeds);
        }
    }

    /// The rows of the tab below the banner of a quest.
    pub(super) fn coop_lines(&self, width: usize) -> Vec<Line<'static>> {
        let gray = Style::default().fg(Color::Gray);
        let mut rows = vec![(self.coop.charter.clone(), Style::default().fg(Color::Cyan))];
        if !self.coop.trouble.is_empty() {
            rows.push((
                self.coop.trouble.clone(),
                Style::default().fg(Color::Yellow),
            ));
        }
        if let Some(offer) = &self.coop.offer {
            rows.extend(offer_lines(offer).into_iter().map(|line| (line, gray)));
            if let Gate::Shut(why) = Gate::of(offer, "can_enroll") {
                rows.push((
                    format!("Sign On: {why}"),
                    Style::default().fg(Color::Yellow),
                ));
            }
        }
        // The log cuts a long line, and nobody agrees to what they cannot read.
        let armed = self.armed_drawer_action.as_deref();
        if let Some((command, terms)) = armed.and_then(|armed| armed.split_once('\n'))
            && command.starts_with("+coop/enroll ")
        {
            let asks = format!("Press Enter again to send: {terms}.");
            rows.push((asks, Style::default().fg(Color::Yellow)));
        }
        rows.into_iter()
            .flat_map(|(text, style)| {
                let wrapped = wrap_spans(&[Span::styled(text, style)], width);
                wrapped.into_iter().map(Line::from)
            })
            .collect()
    }

    /// The key that signs on with the name in the box: the first press says on what terms, the second one
    /// sends it, and it goes out once.
    pub(super) fn press_sign_on(&mut self, now: Instant, out: &mut WalkKeyOutcome) {
        if self.coop.sent {
            self.push_drawer_log("[Co-op] Sent, waiting for the game.".to_owned());
            return;
        }
        let Some(offer) = &self.coop.offer else {
            self.push_drawer_log(format!("[Co-op] Sign On: {}", self.coop.trouble));
            return;
        };
        match sign_on(offer, &self.custom_hull_input) {
            Err(why) => self.push_drawer_log(format!("[Co-op] Sign On: {why}")),
            Ok((command, terms)) => {
                if self.confirms(&command, &terms, &[], now) {
                    self.push_drawer_log(format!("> {command}"));
                    out.commands.push(command);
                    out.refresh = vec![shows()];
                    self.coop.sent = true;
                }
            }
        }
    }
}

#[cfg(test)]
mod tests;
