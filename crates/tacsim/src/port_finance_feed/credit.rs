//! The `credit` section of `port.finance`: the reader's own account.

use mush_core::{ObjId, World};
use serde_json::{Value, json};

use super::accounts::build_account_json;
use crate::port::credit::own_account;

/// The `credit` section: the reader's own account, as `accounts` has it.
pub(super) fn build_credit_section(w: &World, actor: ObjId) -> Value {
    json!(own_account(w, actor).map(|account| build_account_json(w, actor, account)))
}
