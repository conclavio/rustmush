//! **The offers of this game that a feed has a row for** (`panel.offers`, doc 53 unit CL.10a): the
//! prices that the market quoted, the people for hire and the survey that a player last read about,
//! and the cores that others offer to them.
//!
//! The rules are in [`mush_core::panel_offers`]. Each function here reads the list that its feed
//! reads, so it never names a row that the player could not ask for. The fares of travelers and the
//! quests are beside their commands, which know the terms they last said.

use std::collections::BTreeMap;

use mush_core::{
    HookReadContext, ObjId, OfferBody, OfferEnd, OfferVerb, PanelOffer, Registrar, World,
};
use serde_json::json;

use crate::detachment::crew::{offers_to, shown_offer};
use crate::hardware::sale::resale::{self, ResaleHost};
use crate::port::survey;
use crate::port_tick::Read;

/// How long the terms of a commission stand as an offer after they were read, as those of a quest do.
const SURVEY_SECONDS: i64 = 600;

/// The commission whose terms each player last read, and when that ends as an offer. RAM only, so a
/// restart empties it.
#[derive(Clone, Debug, Default)]
pub(crate) struct ReadSurveys(BTreeMap<ObjId, (&'static str, i64)>);

pub(crate) fn register(reg: &mut Registrar<'_>) {
    reg.state(ReadSurveys::default());
    reg.panel_offers(quotes);
    reg.panel_offers(people_for_hire);
    reg.panel_offers(commission);
    reg.panel_offers(cores);
}

/// `reader` was told the terms of the open commission `id`.
pub(crate) fn survey_read(ctx: &mut mush_core::Ctx<'_>, id: &'static str) {
    let reader = ctx.actor;
    let now = ctx.w.now();
    if let Some(read) = ctx.state_mut::<ReadSurveys>() {
        read.0.retain(|_, (_, until)| *until > now);
        read.0
            .insert(reader, (id, now.saturating_add(SURVEY_SECONDS)));
    }
    mush_core::panel_offers::look(ctx.w, reader);
}

/// `who` came into the room `to`. The quests and the people for hire that stand depend on who is beside
/// whom, so those of the one who came are read again, or of the players whom an NPC came to.
pub(crate) fn moved(w: &mut World, who: ObjId, to: ObjId) {
    let concerned: Vec<ObjId> = if w.is_connected(who) {
        vec![who]
    } else {
        let there = w.contents_of(to).iter().copied();
        there.filter(|&id| w.is_connected(id)).collect()
    };
    for reader in concerned {
        mush_core::panel_offers::look(w, reader);
    }
}

fn quotes(hook: &HookReadContext<'_>, reader: ObjId) -> Vec<PanelOffer> {
    let quotes = crate::port_finance_feed::open_quotes(hook.world(), reader);
    let offers = quotes.into_iter().map(|quote| PanelOffer {
        verb: OfferVerb::AcceptQuote,
        key: quote.id.0.to_string(),
        command: format!("+market/accept {}", quote.id.0),
        ends: Some(OfferEnd::Utc(quote.expires.at)),
        body: OfferBody::Row {
            feed: "port.finance",
            section: Some("my_orders"),
            params: json!({}),
            list: "my_orders",
            row: json!({ "id": quote.id.0 }),
        },
    });
    offers.collect()
}

/// Those whom `+sortie/crew` showed the reader and still offers them, on the terms that it showed.
fn people_for_hire(hook: &HookReadContext<'_>, reader: ObjId) -> Vec<PanelOffer> {
    let w = hook.world();
    if !crate::detachment::crew::was_shown_any(w, reader) {
        return Vec::new();
    }
    let (offers, _) = offers_to(hook, reader, Read::Current);
    offers
        .into_iter()
        .filter(|offer| shown_offer(w, reader, offer.npc) == Some(offer.terms_hash))
        .map(|offer| {
            let terms = offer.terms_hash.to_hex();
            PanelOffer {
                verb: OfferVerb::HireCrew,
                key: format!("{}.{}", offer.npc, terms.get(..12).unwrap_or_default()),
                command: format!("+sortie/hire {}={terms}", offer.npc),
                ends: None,
                body: OfferBody::Row {
                    feed: "port.jobs",
                    section: Some("crew_for_hire"),
                    params: json!({}),
                    list: "crew_for_hire",
                    row: json!({ "person.id": offer.npc.to_string() }),
                },
            }
        })
        .collect()
}

/// The commission that the reader last read about, while it is on its board.
fn commission(hook: &HookReadContext<'_>, reader: ObjId) -> Vec<PanelOffer> {
    let w = hook.world();
    let read = w.module_state::<ReadSurveys>();
    let Some((id, until)) = read.and_then(|read| read.0.get(&reader).copied()) else {
        return Vec::new();
    };
    if until <= w.now() {
        return Vec::new();
    }
    let Some(venue) = survey::board_of(w, id) else {
        return Vec::new();
    };
    vec![PanelOffer {
        verb: OfferVerb::AcceptSurvey,
        // Reading it again offers it again, also to a player who dismissed it.
        key: format!("{id}.{until}"),
        command: format!("+survey/accept {id} go"),
        ends: Some(OfferEnd::Utc(until)),
        body: OfferBody::Row {
            feed: "port.jobs",
            section: Some("board"),
            params: json!({ "venue": venue, "kind": "survey" }),
            list: "board",
            row: json!({ "job": id }),
        },
    }]
}

/// The cores, and the ships with one, that somebody offers to the reader alone.
fn cores(hook: &HookReadContext<'_>, reader: ObjId) -> Vec<PanelOffer> {
    let Some(host) = ResaleHost::of(hook.world()) else {
        return Vec::new();
    };
    let (offers, _) = resale::offers_of(hook, host, reader);
    offers
        .into_iter()
        .filter(|offer| offer.buyer == reader)
        .map(|offer| {
            let object = offer.hull.as_ref().map_or(offer.core, |hull| hull.hull);
            PanelOffer {
                verb: OfferVerb::BuyCore,
                // The owner can offer it again at another price.
                key: format!("{object}.{}.{}", offer.made_ic, offer.price_minor),
                command: format!("+core/accept {object}=go"),
                ends: Some(OfferEnd::Ic(offer.lapses_ic)),
                body: OfferBody::Row {
                    feed: "port.industry",
                    section: Some("core_shop"),
                    params: json!({}),
                    list: "core_shop.offers",
                    row: json!({ "object_id": object.to_string() }),
                },
            }
        })
        .collect()
}
