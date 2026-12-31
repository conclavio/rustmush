//! The `end_user` section of `port.operations`: whether the Registry lists the reader as a Class III
//! end user, as `+enduser` says it.

use mush_core::{ObjId, World};
use mush_economy::core_integration::EndUserStanding;
use serde_json::{Value, json};

use crate::launch::end_user::{END_USER_FEE_MINOR, Register, register_of};
use crate::port::board::money;

/// The reader's standing, null where the Registry takes no registrations.
pub(super) fn build_end_user_json(w: &World, actor: ObjId) -> Value {
    let Some(Register {
        standing,
        text,
        apply,
    }) = register_of(w, actor)
    else {
        return Value::Null;
    };
    let (status, account) = match standing {
        EndUserStanding::Unlisted => ("unlisted", None),
        EndUserStanding::Registered { account } => ("registered", Some(account.0)),
        EndUserStanding::Suspended { account } => ("suspended", Some(account.0)),
    };
    let fee = mush_economy::Amount::from_minor(END_USER_FEE_MINOR);
    json!({
        "status": status,
        "status_text": text,
        "entitlement_account_id": account,
        "fee_minor": END_USER_FEE_MINOR,
        "fee_text": money(w, fee),
        "can_apply": apply.is_ok(),
        "apply_blocked_text": apply.err(),
    })
}
