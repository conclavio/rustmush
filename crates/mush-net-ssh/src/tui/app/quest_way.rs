//! Where the tracked quest leads from here, and the desk and the line of its order at the works (plan PT9).

use super::{InputResult, PortSections, TuiApp};
use crate::tui::exchange_desk::{ExchangeTab, INDUSTRY_FEED, every_order};
use crate::tui::port_feeds::SectionView;
use crate::tui::quests::{
    ActiveQuest, LEASE_COMMAND, LICENSE_COMMAND, QuestStowageTelemetry, QuestSuggestedAction,
    WORKS_COMMAND, WorksFacts,
};

impl TuiApp {
    /// The room that the tracked quest leads to, and whether it is turned in there. The room where the player stands
    /// is right when the step can be done there too.
    pub(super) fn quest_room(
        &self,
        tracked: Option<&str>,
        stowage: Option<&QuestStowageTelemetry>,
    ) -> Option<(String, bool)> {
        let port = self.port_walk.current_port_slug();
        let (room, turn_in) = self
            .quests_snap
            .active_objective_room_with_stowage(tracked, stowage, port)?;
        let room = if self.serves_too(tracked, &room) {
            self.port_walk.active_location_key().to_owned()
        } else {
            room
        };
        Some((room, turn_in))
    }

    /// Whether the player stands in another room that serves the step of the room `entry`.
    fn serves_too(&self, tracked: Option<&str>, entry: &str) -> bool {
        let here = self.room.as_ref().map_or("", |room| room.id.as_str());
        !self.port_walk.is_aboard_ship() && self.quests_snap.serves_too(tracked, entry, here)
    }

    /// The room that the player came to when it leads on: to the ship, or to a desk that comes first. Many rooms can
    /// serve a step, and only its own is told as the one where it is done.
    pub(super) fn arrives_on_the_way(
        &self,
        stowage: Option<&QuestStowageTelemetry>,
    ) -> Option<(String, bool)> {
        let tracked = self.quests_overlay.tracked_key.as_deref();
        let port = self.port_walk.current_port_slug();
        let step = self
            .quests_snap
            .active_objective_room_with_stowage(tracked, stowage, port);
        let target = self.port_walk.resolved_station_quest_target()?;
        let is_beside = step.is_some_and(|(room, _)| self.serves_too(tracked, &room));
        (!is_beside).then_some(target)
    }

    /// Whether the one key of the walk does this act of the quest: the works only where the player can order.
    pub(super) fn does_from_the_walk(&self, act: &QuestSuggestedAction) -> bool {
        match act.command.as_str() {
            LICENSE_COMMAND | LEASE_COMMAND => true,
            WORKS_COMMAND => {
                !self.port_walk.is_aboard_ship() && self.port_walk.next_quest_hop().is_none()
            }
            _ => false,
        }
    }

    /// The tracked quest while it waits for an order at the works of this port.
    fn quest_at_the_works(&self) -> Option<&ActiveQuest> {
        let tracked = self.quests_overlay.tracked_key.as_deref();
        let quest = self
            .quests_snap
            .ordered_active(tracked)
            .into_iter()
            .next()?;
        let market = &quest.works_step()?.objective.as_ref()?.market;
        let port = self.port_walk.current_port_slug()?;
        port.contains(market.as_str()).then_some(quest)
    }

    /// The player's orders, for the line of the rail. The works desk reads the same.
    pub(super) fn works_shows(&self) -> Vec<PortSections> {
        let orders = || PortSections {
            params: every_order(),
            ..PortSections::new(INDUSTRY_FEED, &["orders"])
        };
        self.quest_at_the_works()
            .map(|_| orders())
            .into_iter()
            .collect()
    }

    /// What the order of the tracked quest needs now, by what the works say of it.
    pub(super) fn works_line(&self) -> Option<String> {
        let quest = self.quest_at_the_works()?;
        let view = self
            .port_feeds
            .view(INDUSTRY_FEED, "orders", &every_order());
        let SectionView::Data(section) = view else {
            return None;
        };
        quest.works_line(WorksFacts {
            orders: section.data(),
            answered_ic: section.frame()["now_ic"].as_i64(),
            now_ic: self.game_clock.at(self.now()),
            rate: self.game_clock.rate(),
        })
    }

    /// Whether the line of the works has a time that runs on.
    pub(super) fn works_run_on(&self) -> bool {
        let step = self.quest_at_the_works().and_then(ActiveQuest::works_step);
        let progress = step.and_then(|step| step.progress.as_ref());
        progress.is_some_and(|it| it.stage == "working")
    }

    /// Opens the works desk, with what the order of the tracked quest takes.
    pub(super) fn open_works(&mut self, r: &mut InputResult) {
        if !self.room_for_a_desk() {
            return;
        }
        let tracked = self.quests_overlay.tracked_key.as_deref();
        let quest = self.quests_snap.ordered_active(tracked).into_iter().next();
        let asked = quest.and_then(ActiveQuest::works_asks);
        self.close_desks();
        let out = self.exchange_desk.open_opened(ExchangeTab::Works, asked);
        self.desk_outcome(out, r);
    }
}
