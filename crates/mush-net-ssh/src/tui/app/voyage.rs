//! The voyage of the ship that the player is aboard (doc 53 unit CL.32), as the app follows it.

use std::time::Instant;

use mush_pixel::space_cockpit::SPACE_COCKPIT_FEED;
use mush_proto::{PanelFrameKind, SmolStr};

use super::TuiApp;
use crate::tui::pixel::PictureKind;
use crate::tui::port_feeds::Params;
use crate::tui::port_walk::PORT_TRADE_FEED;
use crate::tui::sailing_plan::{FLEET_FEED, HULLS};
use crate::tui::screen::CHART_SCREEN;
use crate::tui::voyage_strip::cockpit_at_berth;

impl TuiApp {
    /// Nothing tells that something on the way holds her, so when the time of her arrival has passed she
    /// is asked for once. True when the time on the screen has counted down.
    pub(super) fn follow_voyage(&mut self, now: Instant) -> bool {
        let (ask, counts) = self.port_walk.voyage_tick(now);
        if ask {
            self.port_feeds.refresh(PORT_TRADE_FEED, &["ship"]);
        }
        let walks = self.pixel.is_active() && self.pixel.kind() == PictureKind::StationWalk;
        counts && (walks || self.active == CHART_SCREEN)
    }

    /// The same for the legs on the Sailing tab, from the ships of the player.
    pub(super) fn follow_legs(&mut self, utc: i64) -> bool {
        let view = self.port_feeds.view(FLEET_FEED, "hulls", &Params::new());
        let (ask, reads_anew) = self.port_walk.legs_tick(view, utc);
        if ask {
            self.port_feeds.refresh(FLEET_FEED, HULLS);
        }
        reads_anew
    }

    /// When she has come to a berth, nothing in the last frame of her bridge flies her any more.
    pub(super) fn end_flight_at_berth(&mut self, was_flying: bool, now: i64) {
        if !was_flying || self.port_walk.is_flying() || self.port_walk.ship_place().is_none() {
            return;
        }
        if let Some(frame) = self.panels.get(SPACE_COCKPIT_FEED).map(cockpit_at_berth) {
            let feed = SmolStr::new_static(SPACE_COCKPIT_FEED);
            let _ = self
                .panels
                .apply_panel(&feed, PanelFrameKind::Keyframe, &frame, now);
        }
    }
}

#[cfg(test)]
mod tests;
