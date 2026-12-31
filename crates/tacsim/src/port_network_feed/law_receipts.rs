//! The `law_receipts` section of `port.network`: the reader's receipts of private sales of restricted
//! goods. `panel.changed` counts it.

use mush_core::module::{ModError, Registrar};
use mush_core::{ObjId, PanelSectionHandle, World};
use serde_json::{Value, json};

use crate::port::law_report::{SaleReceipt, receipts_of, report_terms};
use crate::port_feed_wire::{NO_CAP, capped, merged, port_of_venue_word, principal_json};

#[derive(Clone)]
struct Counted(PanelSectionHandle);

pub(super) fn register(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    let section = reg.panel_section("port.network/law_receipts")?;
    reg.state(Counted(section));
    Ok(())
}

/// The receipts of `party` were written.
pub(crate) fn changed(w: &mut World, party: ObjId) {
    if let Some(Counted(section)) = w.module_state::<Counted>().cloned() {
        section.mark(w, party);
    }
}

/// `+law` prints no names. `+law/report` gives the other party's in its preview, so a sale that it
/// refuses to report names nobody here.
fn build_receipt_json(w: &World, actor: ObjId, r: &SaleReceipt) -> Value {
    let terms = report_terms(w, actor, r);
    let (told, blocked) = match &terms {
        Ok(terms) => (Some(terms), terms.filing.as_ref().err()),
        Err(line) => (None, Some(line)),
    };
    let row = json!({
        "quote_id": r.quote,
        "role": if r.is_buyer(actor) { "buyer" } else { "seller" },
        "counterparty": told.map(|terms| {
            merged(principal_json(w, &terms.other), json!({ "name": terms.other_name }))
        }),
        "good": r.good.as_str(),
        "quantity": r.units,
        "at_ic": r.at_ic,
        "is_reported": r.reported,
        "can_report": blocked.is_none(),
        "report_blocked_text": blocked,
        "hands_over_goods": told.map(|terms| terms.hands_over_goods),
    });
    merged(row, port_of_venue_word(w, Some(r.venue.as_str())))
}

/// The reader's receipts, the newest first. Nobody reads another's, and staff do not either.
pub(super) fn build_law_receipts_json(w: &World, actor: ObjId) -> Value {
    let book = receipts_of(w, actor);
    let receipts = book.iter().flat_map(|book| book.receipts.iter().rev());
    capped(receipts.collect(), NO_CAP, |r| {
        build_receipt_json(w, actor, r)
    })
}
