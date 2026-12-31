//! The `assets` section of `port.finance`: what the reader owns, what somebody lets them use, and what
//! their organizations own, with what is owed on it for whoever may read that.

use std::collections::BTreeMap;

use mush_core::{HookReadContext, ObjId, World};
use mush_economy::{
    AssetAct, AssetAssignment, AssetLifecycle, ContractId, EconomicAsset, EconomySnapshot,
    EconomyStore, Encumbrance, StolenReport, Vault, VaultId,
};
use mush_org::PrincipalId;
use serde_json::{Value, json};

use super::vaults::vaults_in_view;
use crate::port::bay_work::is_rig;
use crate::port::coop::name_of;
use crate::port::facility_sale;
use crate::port::ship::hull_view;
use crate::port_feed_wire::{
    Reader, Share, capped, gate_json, known_principal_json, marked, merged,
};
use crate::port_trade_feed::format_price;

/// Maximum assets included in one frame.
const MAX_ASSETS: usize = 48;
/// Why a thing goes into no vault for somebody who has none.
const DEPOSIT_NO_VAULT: &str =
    "You have no vault that it could go into. +locker/open gives you one at a market.";
/// Why it does not go into the vault that a contract asks for it in.
const DEPOSIT_NOT_AT_HAND: &str = "You do not have it in your hands, and it is not beside you.";

/// Whose asset it is to the reader: their own when they hold the title or have it assigned, `None` when
/// it is not theirs to see. The commands ask the same function (`mush_economy::may_view_asset`), and let
/// staff see every asset beside.
fn share_of_asset(w: &World, reader: Reader, asset: &EconomicAsset) -> Option<Share> {
    let views = || mush_economy::views_asset_by_right(w, reader.actor, asset);
    match &asset.title_owner {
        PrincipalId::Organization(_) if !is_lent_to(reader.actor, asset) => {
            reader.of_organization(views)
        }
        _ => views().then_some(Share::Own),
    }
}

fn is_lent_to(who: ObjId, asset: &EconomicAsset) -> bool {
    let to = asset.assignment.as_ref().map(|lent| &lent.assigned_to);
    to == Some(&PrincipalId::Object(who))
}

fn is_listed(asset: &EconomicAsset) -> bool {
    asset.lifecycle != AssetLifecycle::WrittenOff
}

/// The assets that the reader may see: what they hold title to, what is assigned to them, and what the
/// organizations hold that let them assign or transfer it. Without what is written off.
fn assets_in_view<'a>(
    w: &World,
    economy: &'a EconomySnapshot,
    reader: Reader,
) -> Vec<(Share, &'a EconomicAsset)> {
    let assets: Vec<&EconomicAsset> = match reader.parties(w) {
        Some(parties) => {
            let of = |party| economy.assets_with(party);
            parties.iter().flat_map(of).collect()
        }
        None => economy.assets().filter(|asset| is_listed(asset)).collect(),
    };
    let mut seen: Vec<(Share, &EconomicAsset)> = assets
        .into_iter()
        .filter_map(|asset| Some((share_of_asset(w, reader, asset)?, asset)))
        .collect();
    let me = PrincipalId::Object(reader.actor);
    seen.sort_by_key(|(share, asset)| (*share, asset.title_owner != me, asset.object));
    // One that an organization lets its own officer use came from both.
    seen.dedup_by_key(|(_, asset)| asset.object);
    seen
}

/// What the thing is, in one word.
fn kind_of(w: &World, object: ObjId) -> &'static str {
    let economy = w.module_state::<EconomyStore>();
    if hull_view(w, object).is_some() {
        "ship"
    } else if is_rig(w, object) {
        "rig"
    } else if economy.is_some_and(|economy| economy.snapshot().is_governed_core(object)) {
        "core"
    } else if facility_sale::kind_of(w, object).is_some() {
        "facility"
    } else {
        "other"
    }
}

fn assignment_json(w: &World, who: ObjId, lent: &AssetAssignment) -> Value {
    json!({
        "to": known_principal_json(w, who, &lent.assigned_to),
        "purpose": lent.purpose.as_str(),
        "until_utc": lent.valid_until,
    })
}

fn stolen_json(w: &World, who: ObjId, report: &StolenReport) -> Value {
    json!({
        "visibility": report.visibility.label(),
        "reported_by": known_principal_json(w, who, &report.by),
        "reported_utc": report.at,
        "reason": report.reason,
    })
}

/// One claim on an asset, as `@asset/show` prints it.
fn claim_json(w: &World, who: ObjId, claim: &Encumbrance) -> Value {
    let (kind, to, amount, contract, reason) = match claim {
        Encumbrance::Lien {
            creditor,
            amount,
            instrument,
        } => (
            "lien",
            Some(creditor),
            Some((*amount, instrument)),
            None,
            None,
        ),
        Encumbrance::Disputed { claimant, reason } => {
            ("dispute", Some(claimant), None, None, Some(reason))
        }
        Encumbrance::Lease { lessor, contract } => {
            ("lease", Some(lessor), None, Some(contract), None)
        }
        Encumbrance::Collateral { contract } => ("collateral", None, None, Some(contract), None),
    };
    json!({
        "kind": kind,
        "to": to.map(|to| known_principal_json(w, who, to)),
        "amount_minor": amount.map(|(amount, _)| amount.minor()),
        "amount_text": amount.map(|(amount, of)| format_price(w, Some(of), amount)),
        "contract_id": contract.map(|contract| contract.0),
        "reason": reason,
    })
}

/// **What `who` may read of the record of `asset`**, which is what `@asset/show` tells them. A theft
/// report that is hidden from them is not in the count of the claims either. Nobody but staff is told
/// why an asset is frozen, and `None` in the place of the claims says that they are not for them.
fn record_json(w: &World, who: ObjId, asset: &EconomicAsset) -> Value {
    let claims = mush_economy::visible_encumbrances(w, who, asset);
    let report = asset.stolen.as_ref();
    let report = report.filter(|r| mush_economy::may_view_stolen_report(w, who, asset, r));
    let owed: Option<Vec<Value>> = mush_economy::may_view_claims(w, who, asset).then(|| {
        claims
            .iter()
            .map(|claim| claim_json(w, who, claim))
            .collect()
    });
    json!({
        "object_id": asset.object.to_string(),
        "object_name": name_of(w, asset.object),
        "kind": kind_of(w, asset.object),
        "owner": known_principal_json(w, who, &asset.title_owner),
        "is_personal": asset.title_owner == PrincipalId::Object(who),
        "lifecycle": match asset.lifecycle {
            AssetLifecycle::Active => "active",
            AssetLifecycle::Abandoned => "abandoned",
            AssetLifecycle::WrittenOff => "written_off",
        },
        "is_frozen": asset.frozen,
        "assignment": asset.assignment.as_ref().map(|lent| assignment_json(w, who, lent)),
        "stolen": report.map(|report| stolen_json(w, who, report)),
        "encumbrance_count": claims.len(),
        "encumbrances": owed,
    })
}

/// **Whether the row of an asset reads differently to `who` now**, one that is new to their list or gone
/// from it too. Somebody from whom a change is hidden is not to hear that there was one.
pub(super) fn reads_differently(
    w: &World,
    who: ObjId,
    asset: &EconomicAsset,
    before: Option<&EconomicAsset>,
) -> bool {
    let row = |asset: &EconomicAsset| {
        let is_theirs = is_listed(asset) && mush_economy::views_asset_by_right(w, who, asset);
        is_theirs.then(|| record_json(w, who, asset))
    };
    row(asset) != before.and_then(row)
}

/// **Where `@vault/deposit` puts `object` for the reader now**: those of their `vaults` that take it, and
/// that of another party which a contract of theirs asks for it in. Each has that contract beside it.
/// The reason when there is none, which is what the command says of the first of theirs.
fn deposit_into(
    ctx: &HookReadContext<'_>,
    economy: &EconomySnapshot,
    reader: Reader,
    vaults: &[(Share, &Vault)],
    object: ObjId,
) -> Result<Vec<Value>, String> {
    let (w, who) = (ctx.world(), reader.actor);
    let is_theirs = |id: &ContractId| {
        economy.contract(*id).is_some_and(|contract| {
            let mut parties = contract.consent.parties.iter();
            parties.any(|party| mush_economy::acts_for_by_right(w, who, party))
        })
    };
    let asked = economy.deposits_asked_of(object);
    let asked: BTreeMap<VaultId, ContractId> = asked.filter(|(_, id)| is_theirs(id)).collect();
    let is_at_hand = mush_economy::may_put_in(w, who, object);
    // What is out of reach goes into none of them, for the same reason.
    let ask = if is_at_hand { vaults.len() } else { 1 };
    let (mut into, mut why) = (Vec::new(), None);
    for (_, vault) in vaults.iter().take(ask) {
        match mush_economy::may_deposit(ctx, who, object, vault.id) {
            Ok(()) => into.push(json!({
                "vault_id": vault.id.0,
                "vault_name": vault.name.as_str(),
                "contract_id": asked.get(&vault.id).map(|id| id.0),
            })),
            Err(line) => why = why.or(Some(line)),
        }
    }
    for (vault, contract) in asked {
        let is_others = vaults.iter().all(|(_, own)| own.id != vault);
        if is_others && mush_economy::may_deposit(ctx, who, object, vault).is_ok() {
            // Whose it is and what they call it is not the reader's to know.
            into.push(json!({
                "vault_id": vault.0, "vault_name": Value::Null, "contract_id": contract.0,
            }));
        }
    }
    if into.is_empty() {
        let none = if is_at_hand {
            DEPOSIT_NO_VAULT
        } else {
            DEPOSIT_NOT_AT_HAND
        };
        return Err(why.unwrap_or_else(|| none.to_owned()));
    }
    Ok(into)
}

/// What the reader owns and may use, and what their organizations own, by [`Share`], as `@asset/list` has
/// it, without what is written off.
pub(super) fn build_assets_json(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    reader: Reader,
) -> Value {
    let (Some(ctx), Some(economy)) = (ctx, w.module_state::<EconomyStore>()) else {
        return marked(capped(Vec::new(), MAX_ASSETS, |(): ()| Value::Null), true);
    };
    let economy = economy.snapshot();
    let assets = assets_in_view(w, economy, reader);
    let mut vaults = if assets.is_empty() {
        Vec::new()
    } else {
        vaults_in_view(w, economy, reader)
    };
    vaults.sort_by_key(|(share, vault)| (*share, vault.id));
    let list = capped(assets, MAX_ASSETS, |(_, asset)| {
        let may = |act| mush_economy::may_act_on_asset(w, reader.actor, asset.object, act);
        let into = deposit_into(ctx, economy, reader, &vaults, asset.object);
        let unassign = asset.assignment.as_ref().map(|_| may(AssetAct::Unassign));
        [
            gate_json("assign", Some(may(AssetAct::Assign))),
            gate_json("unassign", unassign),
            gate_json("deposit", Some(into.as_ref().map(drop))),
            json!({ "deposit_into": into.unwrap_or_default() }),
        ]
        .into_iter()
        .fold(record_json(w, reader.actor, asset), merged)
    });
    marked(list, false)
}
