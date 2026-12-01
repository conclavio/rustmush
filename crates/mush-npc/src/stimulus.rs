//! [`Stimulus`] — what wakes an NPC (design 03 §6.2). The module's world-event
//! observers translate [`WorldEvent`](mush_core::module::WorldEvent)s into
//! stimuli and enqueue them on the target NPC's runtime mailbox; the tick
//! coalesces a batch into one LLM turn.
//!
//! **No players, no stimuli.** The observers only enqueue when a connected
//! player shares the NPC's room, so an NPC alone in a room receives nothing and
//! burns zero tokens. The one stimulus no player causes is
//! [`Stimulus::AmbientTimer`], which the agent tick queues for an enabled major
//! NPC whose room holds a present player (doc 44 cut MW.18).

use mush_core::ObjId;
use serde::{Deserialize, Serialize};

/// The flavor of a room speech stimulus (mirrors
//  the subset of `NarrativeKind` an NPC reacts to).
#[derive(Copy, Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "lowercase")]
pub enum SpeechKind {
    /// Plain `say`.
    Say,
    /// A `pose`/emote.
    Pose,
    /// A semipose.
    SemiPose,
    /// A room `@emit`.
    Emit,
}

/// One thing that happened near the NPC, awaiting deliberation.
///
/// Speech carries the speaker and text; arrivals/departures carry only who.
/// [`Stimulus::is_low_value`] marks the ones that are safe to drop when they
/// go stale mid-turn (arrivals/departures/ambient), so rapid churn never
/// forces a wasted turn.
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
pub enum Stimulus {
    /// Speech addressed to the NPC (its name appears in the line).
    SpokenTo {
        /// The speaker.
        by: ObjId,
        /// What they said (plain text; escaped at prompt-assembly time).
        text: String,
        /// The speech flavor.
        kind: SpeechKind,
    },
    /// Ambient room speech the NPC merely overheard.
    HeardInRoom {
        /// The speaker.
        by: ObjId,
        /// What they said.
        text: String,
    },
    /// A single-hop referral from another enabled NPC in the same room on behalf
    /// of a player (`handoff_depth = 1`). The recipient may answer `for_player`
    /// directly, and is mechanically prevented from triggering any further NPC
    /// handoff.
    NpcHandoff {
        /// The colleague NPC who handed the question off.
        from_npc: ObjId,
        /// The live player whose question is being referred.
        for_player: ObjId,
        /// What the colleague said aloud.
        text: String,
        /// The speech flavor.
        kind: SpeechKind,
    },
    /// A player entered the NPC's room.
    PlayerArrived {
        /// The arriver.
        who: ObjId,
    },
    /// A player left the NPC's room.
    PlayerLeft {
        /// The leaver.
        who: ObjId,
    },
    /// A scheduled ambient beat: the NPC speaks unprompted, if it chooses to.
    /// Only ever queued for an enabled major NPC while a present player shares
    /// the room, at most once a room in a window of real time (MW.18).
    AmbientTimer,
    /// A digested ruleset/game event (combat, weather change, …).
    GameEvent {
        /// A short human-readable digest.
        digest: String,
    },
    /// A staff out-of-band prod (`@agent/poke`).
    StaffPoke {
        /// The staffer.
        by: ObjId,
        /// The note handed to the NPC.
        note: String,
    },
}

impl Stimulus {
    /// The subject actor this stimulus is about, if any (used to key memory
    /// recall on present players).
    #[must_use]
    pub fn subject(&self) -> Option<ObjId> {
        match self {
            Stimulus::SpokenTo { by, .. }
            | Stimulus::HeardInRoom { by, .. }
            | Stimulus::StaffPoke { by, .. } => Some(*by),
            Stimulus::NpcHandoff { for_player, .. } => Some(*for_player),
            Stimulus::PlayerArrived { who } | Stimulus::PlayerLeft { who } => Some(*who),
            Stimulus::AmbientTimer | Stimulus::GameEvent { .. } => None,
        }
    }

    /// A short staff-facing word for this stimulus's kind (doc 44 cut MW.17): what
    /// `@agent/show` prints for what woke a turn. Never the stimulus's text.
    #[must_use]
    pub fn kind_name(&self) -> &'static str {
        match self {
            Stimulus::SpokenTo { .. } => "spoken to",
            Stimulus::HeardInRoom { .. } => "overheard",
            Stimulus::NpcHandoff { .. } => "a colleague's referral",
            Stimulus::PlayerArrived { .. } => "an arrival",
            Stimulus::PlayerLeft { .. } => "a departure",
            Stimulus::AmbientTimer => "the ambient timer",
            Stimulus::GameEvent { .. } => "a game event",
            Stimulus::StaffPoke { .. } => "a staff poke",
        }
    }

    /// Whether this stimulus is a direct address (shortens cooldown; never
    /// dropped as stale).
    #[must_use]
    pub fn is_direct(&self) -> bool {
        matches!(
            self,
            Stimulus::SpokenTo { .. } | Stimulus::NpcHandoff { .. } | Stimulus::StaffPoke { .. }
        )
    }

    /// Whether this stimulus is low value — safe to drop when it goes stale
    /// while a turn is in flight (arrivals/departures/ambient beats). Speech
    /// is always kept.
    #[must_use]
    pub fn is_low_value(&self) -> bool {
        matches!(
            self,
            Stimulus::PlayerArrived { .. } | Stimulus::PlayerLeft { .. } | Stimulus::AmbientTimer
        )
    }
}
