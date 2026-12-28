//! What the player is told when a quest moves on: accepted, a step done, ready, turned in or abandoned.

use super::*;

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum QuestMilestoneKind {
    Accepted,
    Checkpoint,
    RecoverRig,
    Ready,
    Completed,
    Abandoned,
}

#[derive(Clone, Debug, PartialEq, Eq)]
pub struct QuestMilestone {
    pub kind: QuestMilestoneKind,
    pub title: String,
    pub detail: Option<String>,
    pub step: Option<usize>,
    pub tour_all_done: bool,
    pub restartable: bool,
}

impl QuestMilestone {
    #[must_use]
    pub fn notice_text(&self) -> String {
        let step_tag = self
            .step
            .map(|n| format!(" [Step {n}/{}]", GUIDED_TOUR_KEYS.len()))
            .unwrap_or_default();
        match self.kind {
            QuestMilestoneKind::Accepted => format!("[QUEST]{step_tag} Accepted: {}", self.title),
            QuestMilestoneKind::Checkpoint => {
                let step = self.detail.as_deref().unwrap_or(&self.title);
                format!("[QUEST]{step_tag} Objective Complete: {step}")
            }
            QuestMilestoneKind::RecoverRig => {
                let cmd = self.detail.as_deref().unwrap_or(recover_rig_command(None));
                format!(
                    "[QUEST]{step_tag} Recover Rig First [!]: {} ({cmd})",
                    self.title
                )
            }
            QuestMilestoneKind::Ready => match self.detail.as_deref() {
                Some(who) if !who.is_empty() => {
                    format!(
                        "[QUEST]{step_tag} Ready to turn in: {} -> {who}",
                        self.title
                    )
                }
                _ => format!("[QUEST]{step_tag} Ready to turn in: {}", self.title),
            },
            QuestMilestoneKind::Completed => {
                if self.tour_all_done {
                    format!(
                        "[QUEST] ★ Corridor Captain ({}) — Guided Tour Complete: {} · Try +market/jobs",
                        tour_step(GUIDED_TOUR_KEYS.len()),
                        self.title
                    )
                } else if let Some(next_hint) = self.detail.as_deref().filter(|s| !s.is_empty()) {
                    format!("[QUEST]{step_tag} Completed: {} · {next_hint}", self.title)
                } else {
                    format!("[QUEST]{step_tag} Completed: {}", self.title)
                }
            }
            QuestMilestoneKind::Abandoned => {
                if let Some(where_hint) = self.detail.as_deref().filter(|s| !s.is_empty()) {
                    format!(
                        "[QUEST]{step_tag} Abandoned (restart with {where_hint}): {}",
                        self.title
                    )
                } else if self.restartable {
                    format!(
                        "[QUEST]{step_tag} Abandoned (restartable anytime): {}",
                        self.title
                    )
                } else {
                    format!("[QUEST]{step_tag} Abandoned: {}", self.title)
                }
            }
        }
    }
}

/// Tracks genuine post-hydration quest state transitions (accepted, checkpoint complete,
/// ready to turn in, completed + mastery, abandoned) so initial login/reconnect
/// keyframes never spam duplicate notices.
#[derive(Clone, Debug, Default)]
pub struct QuestMilestoneTracker {
    hydrated: bool,
    seen_active: HashSet<String>,
    seen_active_meta: BTreeMap<String, (String, bool, String)>,
    seen_recover_rig: HashSet<String>,
    seen_ready: HashSet<String>,
    seen_checkpoints: HashSet<String>,
    seen_completed: HashSet<String>,
    seen_tour_all_done: bool,
}

impl QuestMilestoneTracker {
    pub fn reset(&mut self) {
        self.hydrated = false;
        self.seen_active.clear();
        self.seen_active_meta.clear();
        self.seen_recover_rig.clear();
        self.seen_ready.clear();
        self.seen_checkpoints.clear();
        self.seen_completed.clear();
        self.seen_tour_all_done = false;
    }

    pub fn observe(&mut self, snap: &QuestsSnapshot) -> Vec<QuestMilestone> {
        self.observe_with_stowage(snap, None)
    }

    pub fn observe_with_stowage(
        &mut self,
        snap: &QuestsSnapshot,
        stowage: Option<&QuestStowageTelemetry>,
    ) -> Vec<QuestMilestone> {
        let mut out = Vec::new();
        let current_active_keys: HashSet<&str> =
            snap.active.iter().map(|q| q.key.as_str()).collect();
        let current_completed_keys: HashSet<&str> =
            snap.completed.iter().map(|c| c.key.as_str()).collect();
        let tour_all_done = snap.guided_tour_progress().is_some_and(|p| p.all_done);
        let newly_mastered = tour_all_done && !self.seen_tour_all_done;
        let step_of = |key: &str| {
            GUIDED_TOUR_KEYS
                .iter()
                .position(|&k| k == key)
                .map(|idx| idx + 1)
        };
        let needs_recovery = |q: &ActiveQuest| -> bool {
            stowage
                .and_then(|st| QuestsSnapshot::hold_readiness_line_for(q, st))
                .is_some_and(|(txt, _)| txt.starts_with("[RECOVER RIG FIRST]"))
        };

        if self.hydrated {
            for q in &snap.active {
                let was_active = self.seen_active.contains(&q.key);
                let needs_rec = needs_recovery(q);
                let is_ready = (q.ready_to_finish || q.can_finish_now) && !needs_rec;
                let became_ready = is_ready && !self.seen_ready.contains(&q.key);
                let became_recover = needs_rec && !self.seen_recover_rig.contains(&q.key);
                let step = step_of(&q.key);
                if !was_active {
                    out.push(QuestMilestone {
                        kind: QuestMilestoneKind::Accepted,
                        title: q.title.clone(),
                        detail: None,
                        step,
                        tour_all_done: false,
                        restartable: false,
                    });
                } else if became_recover {
                    out.push(QuestMilestone {
                        kind: QuestMilestoneKind::RecoverRig,
                        title: q.title.clone(),
                        detail: Some(recover_rig_command(q.rig_out).to_string()),
                        step,
                        tour_all_done: false,
                        restartable: false,
                    });
                } else if !became_ready {
                    for cp in &q.checkpoints {
                        if !(cp.checked || cp.live_ready) {
                            continue;
                        }
                        let cp_id = if cp.id.is_empty() { &cp.title } else { &cp.id };
                        let cp_key = format!("{}:{cp_id}", q.key);
                        if !self.seen_checkpoints.contains(&cp_key) {
                            out.push(QuestMilestone {
                                kind: QuestMilestoneKind::Checkpoint,
                                title: q.title.clone(),
                                detail: Some(cp.title.clone()),
                                step,
                                tour_all_done: false,
                                restartable: false,
                            });
                        }
                    }
                }
                if became_ready {
                    let turn_in_detail = if q.turn_in_name.is_empty() {
                        None
                    } else if q.next_room_name.is_empty() {
                        Some(q.turn_in_name.clone())
                    } else {
                        Some(format!("{} ({})", q.turn_in_name, q.next_room_name))
                    };
                    out.push(QuestMilestone {
                        kind: QuestMilestoneKind::Ready,
                        title: q.title.clone(),
                        detail: turn_in_detail,
                        step,
                        tour_all_done: false,
                        restartable: false,
                    });
                }
            }
            for (prev_key, (prev_title, prev_restartable, prev_giver)) in &self.seen_active_meta {
                if !current_active_keys.contains(prev_key.as_str())
                    && !current_completed_keys.contains(prev_key.as_str())
                {
                    let guided_meta = GUIDED_TOUR_ROADMAP_META
                        .iter()
                        .find(|m| m.0 == prev_key.as_str());
                    let restartable = *prev_restartable || guided_meta.is_some();
                    let restart_detail = if !restartable {
                        None
                    } else if let Some(meta) = guided_meta {
                        Some(format!("{} in {}", meta.2, meta.4))
                    } else if !prev_giver.is_empty() {
                        Some(prev_giver.clone())
                    } else {
                        None
                    };
                    out.push(QuestMilestone {
                        kind: QuestMilestoneKind::Abandoned,
                        title: prev_title.clone(),
                        detail: restart_detail,
                        step: step_of(prev_key),
                        tour_all_done: false,
                        restartable,
                    });
                }
            }
            for c in &snap.completed {
                if !self.seen_completed.contains(&c.key) {
                    let is_mastery = newly_mastered && GUIDED_TOUR_KEYS.contains(&c.key.as_str());
                    let next_detail = if is_mastery {
                        None
                    } else {
                        GUIDED_TOUR_KEYS
                            .iter()
                            .position(|&k| k == c.key.as_str())
                            .and_then(|idx| {
                                let next_meta = GUIDED_TOUR_ROADMAP_META.get(idx + 1)?;
                                if snap.tour_step_done(next_meta.0)
                                    || current_active_keys.contains(next_meta.0)
                                {
                                    return None;
                                }
                                let next_step = idx + 2;
                                let offered_here =
                                    snap.available.iter().any(|av| av.key == next_meta.0);
                                Some(if offered_here {
                                    format!(
                                        "Next ({next_step}/{}): Speak with {} here",
                                        GUIDED_TOUR_KEYS.len(),
                                        next_meta.2
                                    )
                                } else {
                                    format!(
                                        "Next ({next_step}/{}): {} in {}",
                                        GUIDED_TOUR_KEYS.len(),
                                        next_meta.2,
                                        next_meta.4
                                    )
                                })
                            })
                    };
                    out.push(QuestMilestone {
                        kind: QuestMilestoneKind::Completed,
                        title: c.title.clone(),
                        detail: next_detail,
                        step: step_of(&c.key),
                        tour_all_done: is_mastery,
                        restartable: false,
                    });
                }
            }
        }
        self.hydrated = true;
        self.seen_active.clear();
        self.seen_active_meta.clear();
        self.seen_recover_rig.clear();
        self.seen_ready.clear();
        self.seen_checkpoints.clear();
        for q in &snap.active {
            self.seen_active.insert(q.key.clone());
            self.seen_active_meta.insert(
                q.key.clone(),
                (q.title.clone(), q.allow_restart, q.giver_name.clone()),
            );
            let needs_rec = needs_recovery(q);
            if needs_rec {
                self.seen_recover_rig.insert(q.key.clone());
            } else if q.ready_to_finish || q.can_finish_now {
                self.seen_ready.insert(q.key.clone());
            }
            for cp in &q.checkpoints {
                if cp.checked || cp.live_ready {
                    let cp_id = if cp.id.is_empty() { &cp.title } else { &cp.id };
                    self.seen_checkpoints.insert(format!("{}:{cp_id}", q.key));
                }
            }
        }
        self.seen_completed.clear();
        for c in &snap.completed {
            self.seen_completed.insert(c.key.clone());
        }
        self.seen_tour_all_done = tour_all_done;
        out
    }

    /// Re-evaluates deferred Step 4 readiness when live ship stowage updates (e.g. after
    /// the recover command puts `1t carbon_ore` into the hold), firing the deferred `Ready`
    /// milestone immediately without waiting for another quest keyframe.
    pub fn observe_stowage(
        &mut self,
        snap: &QuestsSnapshot,
        stowage: Option<&QuestStowageTelemetry>,
    ) -> Vec<QuestMilestone> {
        let mut out = Vec::new();
        let Some(st) = stowage else {
            return out;
        };
        if !self.hydrated || snap.active.is_empty() {
            return out;
        }
        let step_of = |key: &str| {
            GUIDED_TOUR_KEYS
                .iter()
                .position(|&k| k == key)
                .map(|idx| idx + 1)
        };
        for q in &snap.active {
            let needs_rec = QuestsSnapshot::hold_readiness_line_for(q, st)
                .is_some_and(|(txt, _)| txt.starts_with("[RECOVER RIG FIRST]"));
            if needs_rec {
                self.seen_recover_rig.insert(q.key.clone());
            } else {
                self.seen_recover_rig.remove(&q.key);
                if (q.ready_to_finish || q.can_finish_now) && !self.seen_ready.contains(&q.key) {
                    self.seen_ready.insert(q.key.clone());
                    let turn_in_detail = if q.turn_in_name.is_empty() {
                        None
                    } else if q.next_room_name.is_empty() {
                        Some(q.turn_in_name.clone())
                    } else {
                        Some(format!("{} ({})", q.turn_in_name, q.next_room_name))
                    };
                    out.push(QuestMilestone {
                        kind: QuestMilestoneKind::Ready,
                        title: q.title.clone(),
                        detail: turn_in_detail,
                        step: step_of(&q.key),
                        tour_all_done: false,
                        restartable: false,
                    });
                }
            }
        }
        out
    }
}
