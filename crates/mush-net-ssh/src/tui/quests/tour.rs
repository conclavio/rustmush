//! The steps of the guided tour: which are done, which one is next, and whether it comes before the other quests.

use super::*;

impl QuestsSnapshot {
    /// Whether a step of the tour is done. The fit-out counts as done for a player who is past it.
    pub(super) fn tour_step_done(&self, key: &str) -> bool {
        let done = |key: &str| self.completed.iter().any(|c| c.key == key);
        let under_way = |key: &str| self.active.iter().any(|q| q.key == key);
        let mut after = GUIDED_TOUR_KEYS
            .iter()
            .skip_while(|it| **it != FIT_OUT_STEP);
        done(key)
            || (key == FIT_OUT_STEP && after.any(|it| *it != key && (done(it) || under_way(it))))
    }

    /// The step of the tour that is active.
    pub(super) fn guided_key(&self) -> Option<&str> {
        let mut active = self.active.iter();
        let guided = active.find(|q| is_guided_quest(&q.key, &q.category));
        guided.map(|q| q.key.as_str())
    }

    /// The tour comes first, also between two of its steps: then no other quest is tracked by itself.
    #[must_use]
    pub fn default_tracked_key(&self) -> Option<&str> {
        self.guided_key().or_else(|| {
            let other = self.active.first().map(|q| q.key.as_str());
            other.filter(|_| self.next_tour_step().is_none())
        })
    }

    /// The step of the tour that comes next for a player who has begun it, unless they are on one.
    pub(super) fn next_tour_step(&self) -> Option<GuidedTourRoadmapStep> {
        let roadmap = self.guided_tour_roadmap();
        let first = |status| roadmap.iter().find(|s| s.status == status);
        if first(GuidedTourStepStatus::Active).is_some() {
            return None;
        }
        first(GuidedTourStepStatus::Completed)?;
        first(GuidedTourStepStatus::Available)
            .or_else(|| first(GuidedTourStepStatus::Upcoming))
            .cloned()
    }

    /// What the tracker can go through: the active quests, and `None` for the next step of the tour when it
    /// is none of them.
    #[must_use]
    pub fn trackable(&self) -> Vec<Option<&ActiveQuest>> {
        let waits = !self.active.is_empty() && self.next_tour_step().is_some();
        let active = self.active.iter().map(Some);
        active.chain(waits.then_some(None)).collect()
    }

    /// The place among [`Self::trackable`] of what the tracker shows.
    #[must_use]
    pub fn tracked_place(&self, tracked_key: Option<&str>) -> usize {
        let shown = self.ordered_active(tracked_key).first().map(|q| &q.key);
        let all = self.trackable();
        let place = all.iter().position(|q| q.map(|q| &q.key) == shown);
        place.unwrap_or(0)
    }

    /// The tab that F11 opens. As on the badge, what can be turned in here comes before an offer, and an offer
    /// comes before quests that the tracker does not follow.
    #[must_use]
    pub fn opens_on(&self, tracked_key: Option<&str>) -> QuestTab {
        let follows = !self.ordered_active(tracked_key).is_empty();
        if follows || self.active.iter().any(|q| q.can_finish_now) {
            QuestTab::Active
        } else if !self.available.is_empty() {
            QuestTab::Available
        } else if !self.active.is_empty() {
            QuestTab::Active
        } else {
            QuestTab::Completed
        }
    }

    /// The keys that accept the offer that the tracker names.
    pub(super) fn offer_keys(&self, tracked_key: Option<&str>) -> &'static str {
        match self.opens_on(tracked_key) {
            QuestTab::Available => "F11 -> a",
            _ => "F11 -> Tab -> a",
        }
    }

    /// Compute guided onboarding progress across active, available, and completed quests.
    #[must_use]
    pub fn guided_tour_progress(&self) -> Option<GuidedTourProgress> {
        let step_of = |key: &str| {
            GUIDED_TOUR_KEYS
                .iter()
                .position(|&k| k == key)
                .map(|i| i + 1)
        };
        let done = GUIDED_TOUR_KEYS
            .iter()
            .filter(|key| self.tour_step_done(key));
        let completed = done.count();
        let active_step = self.active.iter().find_map(|q| step_of(&q.key));
        let avail_step = self.available.iter().find_map(|q| step_of(&q.key));
        if completed == 0 && active_step.is_none() && avail_step.is_none() {
            return None;
        }
        let total = GUIDED_TOUR_KEYS.len();
        Some(GuidedTourProgress {
            completed,
            total,
            current_step: active_step.or(avail_step),
            all_done: completed >= total,
        })
    }

    /// Build the Guided Corridor Tour roadmap with live completed / active /
    /// available / upcoming status for each step.
    #[must_use]
    pub fn guided_tour_roadmap(&self) -> Vec<GuidedTourRoadmapStep> {
        GUIDED_TOUR_ROADMAP_META
            .iter()
            .enumerate()
            .map(
                |(
                    idx,
                    &(
                        key,
                        short_label,
                        giver_label,
                        giver_room_entry,
                        giver_room_name,
                        location_label,
                    ),
                )| {
                    let active_match = self.active.iter().find(|q| q.key == key);
                    let status = if self.tour_step_done(key) {
                        GuidedTourStepStatus::Completed
                    } else if active_match.is_some() {
                        GuidedTourStepStatus::Active
                    } else if self.available.iter().any(|a| a.key == key) {
                        GuidedTourStepStatus::Available
                    } else {
                        GuidedTourStepStatus::Upcoming
                    };
                    GuidedTourRoadmapStep {
                        step: idx + 1,
                        key,
                        short_label,
                        giver_label,
                        giver_room_entry,
                        giver_room_name,
                        location_label,
                        status,
                        ready_to_turn_in: active_match
                            .is_some_and(|q| q.can_finish_now || q.ready_to_finish),
                    }
                },
            )
            .collect()
    }

    /// Between-steps guided tour locator: the next step of a player who has begun the tour, is on none
    /// of its steps and is not offered it in the current room. Other quests, active or offered, do not
    /// hold it back.
    #[must_use]
    pub fn next_guided_offer(&self) -> Option<GuidedTourRoadmapStep> {
        self.next_tour_step()
            .filter(|step| step.status == GuidedTourStepStatus::Upcoming)
    }

    /// The same, unless the player has picked another quest to follow.
    #[must_use]
    pub fn next_guided_offer_after(
        &self,
        tracked_key: Option<&str>,
    ) -> Option<GuidedTourRoadmapStep> {
        self.next_guided_offer()
            .filter(|_| self.ordered_active(tracked_key).is_empty())
    }

    /// Where that step is, for a player at `port`.
    #[must_use]
    pub fn next_guided_destination_after(
        &self,
        tracked_key: Option<&str>,
        port: Option<&str>,
    ) -> Option<QuestDestinationHint> {
        self.next_guided_offer_after(tracked_key)?;
        self.next_guided_offer_destination(port)
    }

    /// Resolve a corridor destination hint for the between-steps Next Guided Offer when the
    /// pilot is viewing the Sky Chart from a different station/body than the next giver's port.
    #[must_use]
    pub fn next_guided_offer_destination(
        &self,
        current_port_or_body: Option<&str>,
    ) -> Option<QuestDestinationHint> {
        let next = self.next_guided_offer()?;
        let port_slug = infer_station_port_from_room_entry(next.giver_room_entry)?;
        let (id, label, _) = KNOWN_DESTINATIONS
            .iter()
            .find(|(id, _, _)| *id == port_slug)?;
        if let Some(cur) = current_port_or_body {
            let cur_low = cur.trim().to_ascii_lowercase();
            let label_low = label.to_ascii_lowercase();
            if !cur_low.is_empty()
                && (cur_low == *id || cur_low.contains(id) || cur_low.contains(&label_low))
            {
                return None;
            }
        }
        Some(QuestDestinationHint {
            quest_title: format!(
                "Next Guided ({}): {} — {}",
                tour_step(next.step),
                next.short_label,
                next.giver_label
            ),
            port_id: (*id).to_string(),
            port_label: (*label).to_string(),
        })
    }
}
