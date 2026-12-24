//! **What a player may do with their money, asked before they try** (doc 53c §3.11). Each answer is
//! that of the check which the command itself makes, in the command's own words.

use mush_core::{CmdError, Ctx, ObjId, World};

use crate::commands::note_refusal;

/// **Who asks, in the world as it is**: all that a check or a line reads. A command's [`Ctx`] is
/// one. A feed has no `Ctx`, and asks as an [`Asker`].
pub trait Asks {
    /// The world.
    fn world(&self) -> &World;
    /// The one who asks.
    fn asker(&self) -> ObjId;
}

impl Asks for Ctx<'_> {
    fn world(&self) -> &World {
        self.w
    }
    fn asker(&self) -> ObjId {
        self.actor
    }
}

/// **Why a command does not do what it is asked**: the line that it says, and whether
/// [`note_refusal`] counts it, as hidden or not.
#[derive(Clone, Debug)]
pub(crate) struct Refusal {
    pub(crate) line: String,
    pub(crate) counted: Option<bool>,
}

impl Refusal {
    /// The command's answer, counted against its actor.
    pub(crate) fn told(self, ctx: &mut Ctx<'_>) -> CmdError {
        if let Some(hidden) = self.counted {
            note_refusal(ctx, hidden);
        }
        CmdError::msg(self.line)
    }
}

impl<S: Into<String>> From<S> for Refusal {
    fn from(line: S) -> Self {
        Self {
            line: line.into(),
            counted: None,
        }
    }
}
