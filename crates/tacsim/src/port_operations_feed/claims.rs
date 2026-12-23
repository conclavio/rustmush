//! The `claims` section of `port.operations`: who holds each block.

use mush_core::{CanonicalId, HookReadContext, ObjId, World};
use mush_org::PrincipalId;
use serde_json::{Value, json};

use crate::port::def::BLOCK_LETTERS;
use crate::port::families::PortHandles;
use crate::port_feed_wire::{
    capped, is_active_member, marked, merged, principal_json, site_fields,
};
use crate::surface::claims::{BlockKey, BlockTenure, PaperState};

/// Maximum public mining claims returned per frame.
const MAX_CLAIMS: usize = 64;

fn paper_state_label(state: PaperState) -> &'static str {
    match state {
        PaperState::Contested => "contested",
        PaperState::Suspended => "suspended",
    }
}

/// Whether `holder` is the reader or an organization they are an active member of.
fn is_own(w: &World, actor: ObjId, holder: &PrincipalId) -> bool {
    match holder {
        PrincipalId::Object(id) => *id == actor,
        PrincipalId::Organization(org) => is_active_member(w, actor, *org),
        PrincipalId::System(_) => false,
    }
}

/// One block's public tenure. A lapsed claim is null unless `include_lapsed`, which leaves the row
/// to the other issuer's paper.
fn build_claim_json(
    w: &World,
    tenure: &BlockTenure,
    now_ic: i64,
    actor: ObjId,
    include_lapsed: bool,
) -> Value {
    let claim = tenure
        .claim
        .as_ref()
        .filter(|c| include_lapsed || c.lapsed_ic.is_none());
    let claim_json = claim.map(|c| {
        let is_own = is_own(w, actor, &c.holder);
        let remaining = if c.live(now_ic) {
            c.term_end_ic.saturating_sub(now_ic).max(0)
        } else {
            0
        };
        json!({
            "holder": principal_json(w, &c.holder),
            "is_own": is_own,
            "player_held": c.player_held(),
            "epoch": c.epoch,
            "registered_ic": c.registered_ic,
            "term_start_ic": c.term_start_ic,
            "term_end_ic": c.term_end_ic,
            "remaining_ic_secs": remaining,
            "live": c.live(now_ic),
            "lapsing": c.lapsing(now_ic),
            "lapsed_ic": c.lapsed_ic,
            "declared_ore": c.declared.map(|f| f.id()),
            // Only on the player's own claims: `+registry` does not print it (B-497).
            "fee_contract_id": c.fee.filter(|_| is_own),
        })
    });
    let paper_json = tenure.paper.as_ref().map(|p| {
        json!({
            "issuer": p.issuer.as_str(),
            "row": p.row.as_str(),
            "contract_id": p.contract,
            "state": paper_state_label(p.state),
            "suspended_ic": p.suspended_ic,
        })
    });
    let row = json!({
        "block": tenure.letter.as_str(),
        "record_unreadable": false,
        "place_id": tenure.place.to_string(),
        "claim": claim_json,
        "paper": paper_json,
    });
    merged(row, site_fields(w, Some(&tenure.site)))
}

/// A block whose tenure does not read. It may be anybody's, so it is sent and named: left out, it
/// would read as open ground.
fn build_dark_claim_json(w: &World, key: &BlockKey) -> Value {
    let row = json!({
        "block": key.letter.to_string(),
        "record_unreadable": true,
        "place_id": Value::Null,
        "claim": Value::Null,
        "paper": Value::Null,
    });
    merged(row, site_fields(w, Some(&key.site)))
}

/// The public tenure of every block that is held or papered: standing before run out, the reader's own
/// before the rest, then by site and block.
pub(super) fn build_claims_json(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    actor: ObjId,
    now_ic: i64,
    sites: &[CanonicalId],
    own_claims_only: bool,
    include_lapsed: bool,
) -> Value {
    // A tenure that does not read is kept as a key alone.
    let mut seen: Vec<(BlockKey, Option<&BlockTenure>)> = Vec::new();
    let reads = ctx.zip(w.module_state::<PortHandles>());
    for site in sites {
        let Some((hook, handles)) = reads else {
            break;
        };
        for letter in BLOCK_LETTERS {
            let key = BlockKey {
                site: site.clone(),
                letter,
            };
            match hook.action_state(&handles.families.claims, &key) {
                Ok(Some(tenure)) => seen.push((key, Some(tenure))),
                Ok(None) => {}
                Err(error) => {
                    tracing::warn!(site = site.as_str(), %error, "tacsim: a claim cannot be read");
                    seen.push((key, None));
                }
            }
        }
    }
    let own = |tenure: &BlockTenure| {
        tenure
            .claim
            .as_ref()
            .is_some_and(|c| is_own(w, actor, &c.holder))
    };
    let shown = |tenure: &BlockTenure| {
        tenure
            .claim
            .as_ref()
            .is_some_and(|c| include_lapsed || c.lapsed_ic.is_none())
    };
    seen.retain(|(_, tenure)| {
        tenure.is_none_or(|tenure| {
            if own_claims_only {
                shown(tenure) && own(tenure)
            } else {
                shown(tenure) || tenure.paper.is_some()
            }
        })
    });
    seen.sort_by_cached_key(|(_, tenure)| {
        tenure.map_or((false, true), |tenure| {
            let live = tenure.claim.as_ref().is_some_and(|c| c.live(now_ic));
            (!live && tenure.paper.is_none(), !own(tenure))
        })
    });
    let list = capped(seen, MAX_CLAIMS, |(key, tenure)| {
        tenure.map_or_else(
            || build_dark_claim_json(w, &key),
            |tenure| build_claim_json(w, tenure, now_ic, actor, include_lapsed),
        )
    });
    marked(list, reads.is_none())
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::port_feed_wire::test_rig::{
        commit, foreign_handles, handles_mut, name_faults, rows, stage_lane, wired_world,
    };
    use crate::port_operations_feed::collect_site_entries;
    use crate::port_operations_feed::tests::{TestResult, enabled_world, pull};
    use crate::store::TacsimStore;

    /// **B-552**: a block whose tenure does not read is not open ground. It has a row that says so,
    /// also when the reader asks for their own claims, for it may be theirs.
    #[test]
    fn a_block_whose_tenure_does_not_read_is_not_left_out() -> TestResult {
        let mut tw = wired_world();
        stage_lane(tw.world_mut())?;
        let alice = tw.spawn_player("Alice");
        let store = tw.world().module_state::<TacsimStore>().ok_or("a store")?;
        let site = collect_site_entries(tw.world(), store, None)
            .into_iter()
            .next()
            .ok_or("a site")?;
        let args = json!({ "site": site.as_str(), "own_claims_only": true });
        let open = pull(&mut tw, alice, args.clone()).ok_or("the feed answers")?;
        check_eq!(open["claims"]["total"], json!(0));

        handles_mut(&mut tw)?.families.claims = foreign_handles()?.families.claims;
        let dark = pull(&mut tw, alice, args).ok_or("the feed answers")?;
        let list = rows(&dark["claims"])?;
        check_eq!(list.len(), BLOCK_LETTERS.len());
        check_eq!(dark["claims"]["record_unreadable"], json!(false));
        for row in list {
            check_eq!(row["record_unreadable"], json!(true));
            check_eq!(row["site"], json!(site.as_str()));
            for unknown in ["claim", "paper", "place_id"] {
                check_eq!((unknown, &row[unknown]), (unknown, &Value::Null));
            }
        }
        Ok(())
    }

    /// **B-497**: the fee contract's number goes with the player's own claim only.
    #[test]
    fn a_claims_fee_contract_is_its_holders_to_read() -> TestResult {
        let (alice, bob) = (ObjId(7), ObjId(8));
        let tw = enabled_world();
        let tenure = BlockTenure {
            schema: crate::surface::claims::CLAIM_SCHEMA,
            site: CanonicalId::new("occator_port")?,
            letter: "A".to_owned(),
            place: ObjId(70),
            claim: Some(crate::surface::claims::BlockClaim {
                holder: PrincipalId::Object(alice),
                account: None,
                epoch: 0,
                opened_ic: None,
                registered_ic: 100,
                term_start_ic: 100,
                term_end_ic: 200,
                worked_at_term_start: 0,
                discovered_ic: Some(90),
                declared: None,
                fee: Some(4),
                refund: None,
                lapsed_ic: None,
            }),
            paper: None,
        };
        let w = tw.world();
        let row = |reader| build_claim_json(w, &tenure, 150, reader, false);
        check_eq!(row(alice)["claim"]["fee_contract_id"], json!(4));
        check_eq!(row(bob)["claim"]["is_own"], json!(false));
        check_eq!(row(bob)["claim"]["fee_contract_id"], Value::Null);
        Ok(())
    }

    /// **B-553**: a lapsed claim is left out unless asked for, and past the cap the reader's own go
    /// last, then the standing ones. A paper keeps its block's row, without the lapsed claim under it.
    #[test]
    fn a_cut_claim_list_keeps_the_readers_own_and_the_standing_claims() -> TestResult {
        let mut tw = wired_world();
        stage_lane(tw.world_mut())?;
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");
        let claims = tw
            .world()
            .module_state::<PortHandles>()
            .ok_or("port handles")?
            .families
            .claims
            .clone();
        let now = tw.world().world_ic_now().at;
        let account = mush_core::AccountId::mint("holder", 1)?;
        let store = tw.world().module_state::<TacsimStore>().ok_or("a store")?;
        let sites = collect_site_entries(tw.world(), store, None);
        let mut blocks: Vec<(CanonicalId, char)> = sites
            .iter()
            .flat_map(|site| BLOCK_LETTERS.map(|letter| (site.clone(), letter)))
            .collect();
        check!(blocks.len() > MAX_CLAIMS + 4, "{} blocks", blocks.len());
        let mut hold = |(site, letter): (CanonicalId, char), holder, lapsed: bool, paper: bool| {
            let mut tenure = BlockTenure::new(site.clone(), letter, ObjId(70));
            tenure.claim = Some(crate::surface::claims::BlockClaim {
                holder: PrincipalId::Object(holder),
                account: Some(account),
                epoch: 0,
                opened_ic: None,
                registered_ic: now - 100,
                term_start_ic: now - 100,
                term_end_ic: now + 100,
                worked_at_term_start: 0,
                discovered_ic: Some(now - 200),
                declared: None,
                fee: Some(4),
                refund: None,
                lapsed_ic: lapsed.then_some(now - 1),
            });
            if paper {
                tenure.paper = Some(crate::surface::claims::BlockPaper {
                    issuer: CanonicalId::new("pallas_syndicate")?,
                    row: CanonicalId::new("occator_outer")?,
                    contract: 9,
                    state: PaperState::Contested,
                    suspended_ic: None,
                });
            }
            commit(&mut tw, &claims, &BlockKey { site, letter }, tenure)
        };
        // Hers is the last block of all; the two before it have lapsed, one with a paper over it.
        let hers = blocks.pop().ok_or("a block")?;
        let papered = blocks.pop().ok_or("a block")?;
        let lapsed = blocks.pop().ok_or("a block")?;
        let standing = blocks.len();
        hold(hers.clone(), alice, false, false)?;
        hold(papered.clone(), bob, true, true)?;
        hold(lapsed, bob, true, false)?;
        for block in blocks {
            hold(block, bob, false, false)?;
        }

        let frame = pull(&mut tw, alice, json!({})).ok_or("the feed answers")?;
        let list = &frame["claims"];
        check_eq!(rows(list)?.len(), MAX_CLAIMS);
        check_eq!(list["truncated"], json!(true));
        check_eq!(list["total"], json!(standing + 2));
        check_eq!(list["rows"][0]["block"], json!(hers.1.to_string()));
        check!(list["rows"][0]["port_name"].is_string(), "{list}");
        check_eq!(
            list["rows"][0]["claim"]["holder"],
            json!({ "kind": "object", "id": alice.to_string(), "name": "Alice" })
        );
        check_eq!(name_faults(&frame), Vec::<String>::new());

        let site = json!({ "site": papered.0.as_str() });
        let frame = pull(&mut tw, alice, site.clone()).ok_or("the feed answers")?;
        let under = rows(&frame["claims"])?
            .iter()
            .find(|row| row["block"] == json!(papered.1.to_string()))
            .ok_or("the papered block")?;
        check_eq!(under["claim"], Value::Null);
        check_eq!(under["paper"]["contract_id"], json!(9));

        let mut asked = site;
        asked["include_lapsed_claims"] = json!(true);
        let frame = pull(&mut tw, alice, asked).ok_or("the feed answers")?;
        let list = rows(&frame["claims"])?;
        check_eq!(list.len(), BLOCK_LETTERS.len());
        let last = list.last().ok_or("a row")?;
        check_eq!(last["claim"]["live"], json!(false));
        check_eq!(last["claim"]["lapsed_ic"], json!(now - 1));
        Ok(())
    }
}
