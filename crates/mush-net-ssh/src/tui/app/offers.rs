//! The bar with what is offered to the player (doc 53 unit CL.10b), on the scene screen and under the station walk.

use super::*;
use crate::tui::exchange_desk::offers::OfferButton;
use crate::tui::render::truncate_chars;

/// The row of the bar, and what lies where on it: an offer by its id, or the way to dismiss them.
pub(super) type OfferBarHits = (Rect, Vec<(u16, u16, Option<String>)>);

const DISMISS: &str = "[Alt+Shift+X Dismiss]";

impl TuiApp {
    /// The buttons of the offers that stand, the newest first.
    pub(in crate::tui) fn offer_buttons(&self) -> Vec<OfferButton> {
        self.offers.buttons(&self.port_feeds)
    }

    /// A frame of `panel.offers`.
    pub fn observe_offers(&mut self, frame: &Value) {
        let were = self.offer_buttons();
        self.offers.observe(frame, &mut self.port_feeds);
        let now = self.offer_buttons();
        // One with other terms has another id, and can have the same command.
        let ended = |offer: &&OfferButton| now.iter().all(|other| other.id != offer.id);
        for offer in were.iter().filter(ended) {
            let press = (offer.command.clone(), offer.names.clone());
            // What waited for its second press is over.
            if self.asks.waiting() == Some(&press) {
                self.asks.disarm();
            }
        }
        if let Some(offer) = self.offers.take_ended_fill() {
            self.drop_filled_line(&offer);
        }
    }

    /// The line that Ctrl+Y put in the box is over with its offer, also when it is kept as the draft or behind the
    /// history. One that the player changed is their own.
    fn drop_filled_line(&mut self, offer: &OfferButton) {
        let mut is_dropped = self.line.drop_set_aside(&offer.command);
        if self.draft.as_ref() == Some(&offer.command) {
            self.draft = None;
            is_dropped = true;
        }
        if self.line.text() == offer.command {
            self.line.clear();
            is_dropped = true;
        }
        if is_dropped {
            self.push_local_line(&format!("This offer is over: {}", offer.names));
        }
    }

    /// The first offer on the bar that can be taken, for Ctrl+Y. A key only prepares a line (Q-53-7), so it puts the
    /// command in the box, and says what Enter does then.
    pub(super) fn fill_from_offer(&mut self) {
        let shown = self.shown_offer_ids();
        let mut open = self.offer_buttons().into_iter();
        let open = open.find(|offer| offer.gate == Gate::Open && shown.contains(&offer.id));
        if let Some(offer) = open
            && !self.is_answering()
        {
            self.push_local_line(&format!("Enter sends: {}", offer.names));
            self.fill_with_command(offer.command.clone());
            self.offers.filled(offer);
        }
    }

    /// A click on the bar.
    pub(super) fn click_offer(&mut self, id: Option<&str>, r: &mut InputResult) {
        let Some(id) = id else {
            return self.dismiss_offers();
        };
        let mut offers = self.offer_buttons().into_iter();
        let Some(offer) = offers.find(|offer| offer.id == id) else {
            return;
        };
        if let Gate::Shut(reason) = &offer.gate {
            self.push_local_line(reason);
        } else if !self.is_answering()
            && (!offer.twice || self.is_second_press(&offer.command, &offer.names))
        {
            r.push_submit(offer.command);
        }
    }

    /// Whether the box holds an answer, perhaps a password.
    fn is_answering(&mut self) -> bool {
        let answers = self.answering.is_some() || self.input_mode != InputMode::Normal;
        if answers {
            self.push_local_line("Answer the prompt first. The offer stays.");
        }
        answers
    }

    fn shown_offer_ids(&self) -> Vec<String> {
        let hits = self.last_offer_bar_hits.iter().flat_map(|(_, hits)| hits);
        hits.filter_map(|(_, _, id)| id.clone()).collect()
    }

    /// Takes the offers on the bar away. Those that had no room there come up.
    pub(super) fn dismiss_offers(&mut self) {
        let shown = self.shown_offer_ids();
        self.offers.dismiss(shown);
    }

    pub(super) fn draw_offer_bar(
        &mut self,
        frame: &mut Frame<'_>,
        area: Rect,
        offers: &[OfferButton],
    ) {
        let prefix = " Offers: ";
        let bold = Style::default().add_modifier(Modifier::BOLD);
        let mut spans = vec![Span::styled(prefix, bold.fg(Color::Yellow))];
        let mut hits = Vec::new();
        let width_of = |text: &str| u16::try_from(Line::from(text).width()).unwrap_or(u16::MAX);
        let mut x = area.x.saturating_add(width_of(prefix));
        // Room for how many more there are, and for the way to dismiss them.
        let kept = width_of(DISMISS).saturating_add(9);
        let end = area.right().saturating_sub(kept);
        let key_goes_to = offers.iter().position(|offer| offer.gate == Gate::Open);
        for (at, offer) in offers.iter().enumerate() {
            let tag = match &offer.gate {
                Gate::Shut(reason) => format!("[{}: {reason}]", offer.label),
                _ if Some(at) == key_goes_to => format!("[Ctrl+Y: {}]", offer.label),
                _ => format!("[{}]", offer.label),
            };
            let room = end.saturating_sub(x);
            if width_of(&tag) > room && at > 0 {
                spans.push(Span::raw(format!(
                    "+{} more ",
                    offers.len().saturating_sub(at)
                )));
                break;
            }
            // The first one is cut, so that a long one hides no offer.
            let tag = truncate_chars(&tag, usize::from(room));
            let next = x.saturating_add(width_of(&tag));
            let style = if offer.gate == Gate::Open {
                bold.fg(Color::Black).bg(Color::Green)
            } else {
                Style::default().fg(Color::Gray)
            };
            spans.extend([Span::styled(tag, style), Span::raw(" ")]);
            hits.push((x, next, Some(offer.id.clone())));
            x = next.saturating_add(1);
        }
        let at = Line::from(spans.clone()).width();
        let at = area.x.saturating_add(u16::try_from(at).unwrap_or(u16::MAX));
        spans.push(Span::styled(DISMISS, Style::default().fg(Color::DarkGray)));
        hits.push((at, at.saturating_add(width_of(DISMISS)), None));
        frame.render_widget(Paragraph::new(Line::from(spans)), area);
        self.last_offer_bar_hits = Some((area, hits));
    }
}
