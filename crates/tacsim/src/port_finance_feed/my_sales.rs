//! The `my_sales` section of `port.finance`: what the reader sold into a bid and whose goods are still
//! to be handed over, so that they can ask for them again.

use mush_core::{HookReadContext, ObjId, World};
use mush_market::MarketStore;
use mush_org::PrincipalId;
use serde_json::{Value, json};

use super::good_label;
use crate::port_feed_wire::{capped, merged, port_of_venue_word};
use crate::port_trade_feed::format_price;
use crate::store::TacsimStore;

/// Maximum sales included in one frame.
const MAX_SALES: usize = 48;

/// The reader's own sales that wait for their goods, by the gate of the command that asks again. **Who
/// buys is not here.** Without a read context, as only a test asks, there is none.
pub(super) fn build_my_sales_json(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    store: &TacsimStore,
    actor: ObjId,
) -> Value {
    let me = PrincipalId::Object(actor);
    let waiting: Vec<_> = ctx
        .zip(w.module_state::<MarketStore>())
        .into_iter()
        .flat_map(|(hook, market)| {
            let sales = market.quotes_of_seller(&me);
            sales.filter_map(move |q| Some((q, mush_market::may_ask_again(hook, actor, q)?)))
        })
        .collect();
    capped(waiting, MAX_SALES, |(q, may)| {
        let code = q.catalog.code.as_str();
        let blocked = may.err().map(|why| why.to_string());
        let sale = json!({
            "id": q.id.0,
            "good": code,
            "good_label": good_label(store, code),
            "quantity": q.quantity,
            "unit_price_minor": q.price.minor(),
            "price_text": format_price(w, None, q.price),
            "total_minor": q.total().minor(),
            "total_text": format_price(w, None, q.total()),
            "can_ask_again": blocked.is_none(),
            "ask_again_blocked_text": blocked,
            "ask_again_command": format!("+market/accept {}", q.id.0),
        });
        merged(sale, port_of_venue_word(w, Some(q.market.as_str())))
    })
}
