//! **Doc 53c §3.19: a vault with goods in it does not close**, over the composed world.
//!
//! `@vault/close` saw the objects in a vault and not the goods, so two presses closed a full locker
//! or a ship's hold, and only staff could open it again. Each story here has goods that the game
//! put where they are: bought on the board, or carried there by a command.
//!
//! - A locker: its owner cannot close it, empty or not; staff cannot while a purchase is on its way
//!   to it or lies in it, and can once it is empty.
//! - A ship's hold: the same, and the propellant in her tank alone keeps it open, as does a sale
//!   whose goods have not left it.
//! - A person's own vault: a bid that buys into it keeps it open; then its owner closes it, and a
//!   move that was asked for before the close leaves its goods where they were. A listing that sells
//!   out of a vault is named.
//! - An organization's storefront, and a facility's stores that belong to a person.
//! - An order's escrow, while the bill is on its way and while it lies there; and a person's empty
//!   vault that an order of theirs delivers into, from its draft to its delivery, or an extraction
//!   run.
//! - An organization's vault that a member's order delivers into: staff cancel the draft, and an
//!   order in work ends by itself.
//!
//! The scrap vault is in `in8_mass_scrap`'s story, an organization's haul in `op3_hauls`'.

use mush_core::{GOD, ObjId};
use mush_economy::{EconomyStore, VaultId, VaultStatus};
use mush_inventory::LotId;
use mush_org::PrincipalId;
use tacsim::port::vault_use::{
    CLOSE_BID, CLOSE_COMING, CLOSE_ESCROW, CLOSE_EXTRACTION, CLOSE_HOLD, CLOSE_LEAVING,
    CLOSE_LISTING, CLOSE_LOCKER, CLOSE_ORDER, CLOSE_ORDER_BOOKED, CLOSE_ORDER_DONE,
    CLOSE_ORDER_LATE, CLOSE_ORDER_THEIRS, CLOSE_ORDER_WORK, CLOSE_OWED, CLOSE_STORES,
};

use crate::driving_rig::{
    Rig, cid, drain, hold_pool, hold_vault_of, land_all, land_quietly, port_map, run, seed_hold,
    seed_lot, sweep,
};
use crate::hull_resale_ex2::{exchange, market, newest, owner_of_her};
use crate::in5_production::{buy, fire_landing, storefront};

const CERES: &str = "ceres_port";
const HOUSE: &str = "freeport_exchange";
const METALS: &str = "metals";

fn status(rig: &Rig, vault: VaultId) -> VaultStatus {
    rig.tw
        .world()
        .module_state::<EconomyStore>()
        .and_then(|e| e.snapshot().vault(vault).map(|v| v.status))
        .expect("the vault")
}

/// `who` is told `line`, and the vault stays open.
pub(crate) fn stays_open(rig: &mut Rig, who: ObjId, vault: VaultId, line: &str) {
    let out = run(&mut rig.tw, who, &format!("@vault/close {}", vault.0));
    assert!(out.contains(line), "wanted `{line}`: {out}");
    assert_eq!(status(rig, vault), VaultStatus::Active, "{out}");
}

/// Goods lie in the vault, and staff are told so.
pub(crate) fn full(rig: &mut Rig, vault: VaultId) {
    let line = mush_inventory::VAULT_HOLDS_GOODS.replace("{vault}", &vault.0.to_string());
    stays_open(rig, GOD, vault, &line);
}

pub(crate) fn closes(rig: &mut Rig, who: ObjId, vault: VaultId) {
    let out = run(&mut rig.tw, who, &format!("@vault/close {}", vault.0));
    assert_eq!(status(rig, vault), VaultStatus::Closed, "{out}");
}

/// A person with an account and money, standing on Ceres' exchange.
fn at_ceres(rig: &mut Rig, who: &str, seed: i64) -> ObjId {
    let (person, _) = crate::pl5_escrow::buyer(rig, who, seed);
    exchange(rig, person);
    person
}

fn locker(rig: &mut Rig, who: ObjId) -> VaultId {
    let out = run(&mut rig.tw, who, "+locker/open");
    let venue = mush_market::MarketId::new("ceres").expect("Ceres");
    tacsim::port::locker::locker_of(rig.tw.world(), who, &venue)
        .map(|l| VaultId(l.vault))
        .unwrap_or_else(|| panic!("a locker: {out}"))
}

fn move_goods(rig: &mut Rig, who: ObjId, good: &str, n: u64, from: VaultId, to: VaultId) {
    let out = run(
        &mut rig.tw,
        who,
        &format!("@inv/move {}/{good}:{n}={}", from.0, to.0),
    );
    let queued = drain(&mut rig.tw);
    land_all(rig, &queued);
    assert!(hold_pool(&mut rig.tw, to, good) >= n, "{out}");
}

/// A thing on Ceres' exchange that backs a vault of `owner`'s, made by staff.
fn vault_on_the_exchange(rig: &mut Rig, name: &str, owner: ObjId) -> (ObjId, VaultId) {
    vault_owned_by(rig, name, &format!("#{}", owner.0))
}

/// The same, the owner as `@vault/create` reads it.
fn vault_owned_by(rig: &mut Rig, name: &str, owner: &str) -> (ObjId, VaultId) {
    let made = run(&mut rig.tw, GOD, &format!("@create {name}"));
    let thing = made
        .split("(#")
        .nth(1)
        .and_then(|rest| rest.split(|c: char| !c.is_ascii_digit()).next())
        .and_then(|n| n.parse().ok())
        .map(ObjId)
        .unwrap_or_else(|| panic!("a thing: {made}"));
    let room = crate::driving_rig::station_room(&rig.tw, CERES, "room.c07_exchange");
    rig.tw
        .world_mut()
        .move_to(thing, room)
        .expect("onto the exchange");
    let out = run(
        &mut rig.tw,
        GOD,
        &format!("@vault/create {name}=container:#{} owner={owner}", thing.0),
    );
    let vault = rig
        .tw
        .world()
        .module_state::<EconomyStore>()
        .and_then(|e| {
            e.snapshot()
                .vault_by_backing(&mush_economy::CustodyRef::Container(thing))
                .map(|v| v.id)
        })
        .unwrap_or_else(|| panic!("a vault: {out}"));
    (thing, vault)
}

#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn cl48_a_locker_does_not_close_over_the_goods_bought_into_it() {
    let mut rig = crate::driving_rig::stocked();
    let walker = at_ceres(&mut rig, "Walker", 41);
    let vault = locker(&mut rig, walker);
    stays_open(&mut rig, walker, vault, CLOSE_LOCKER);

    // Paid for, and not here yet: a closed locker would take nothing in.
    let endpoint = mush_inventory::EndpointRef(storefront(&rig, CERES, HOUSE));
    let listing = market(&rig)
        .lot_listing_of(endpoint, &cid(METALS))
        .expect("the exchange lists metals");
    let _ = run(&mut rig.tw, walker, &format!("+market/quote {listing}=3"));
    let quote = newest(&rig, walker).expect("a quote");
    let accepted = run(&mut rig.tw, walker, &format!("+market/accept {quote}"));
    let draw = drain(&mut rig.tw);
    assert!(!draw.is_empty(), "{accepted}");
    assert_eq!(hold_pool(&mut rig.tw, vault, METALS), 0);
    let coming = CLOSE_COMING.replace("{quote}", &quote.to_string());
    stays_open(&mut rig, GOD, vault, &coming);

    land_all(&mut rig, &draw);
    for _ in 0..30 {
        if market(&rig)
            .quote(quote)
            .is_some_and(|q| q.drawn_at.is_some())
        {
            break;
        }
        fire_landing(&mut rig);
    }
    assert_eq!(hold_pool(&mut rig.tw, vault, METALS), 3);
    full(&mut rig, vault);
    stays_open(&mut rig, walker, vault, CLOSE_LOCKER);

    // Emptied, staff close it.
    let store = storefront(&rig, CERES, HOUSE);
    move_goods(&mut rig, GOD, METALS, 3, vault, store);
    closes(&mut rig, GOD, vault);
}

#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn cl48_a_ships_hold_does_not_close_and_her_tank_is_in_it() {
    let mut rig = crate::driving_rig::stocked();
    let (owner, row) = owner_of_her(&mut rig, "Owner", 71, "Grey Tern");
    exchange(&mut rig, owner);
    let hold = hold_vault_of(&rig.tw, &row);
    let hers = CLOSE_HOLD.replace("{name}", "Grey Tern");
    stays_open(&mut rig, owner, hold, &hers);

    let before = hold_pool(&mut rig.tw, hold, "propellant");
    buy(&mut rig, owner, CERES, "occator", "propellant", 4);
    let tank = hold_pool(&mut rig.tw, hold, "propellant");
    assert_eq!(tank, before + 4);
    stays_open(&mut rig, owner, hold, &hers);
    full(&mut rig, hold);

    // Sold, and not handed over yet.
    let alloys = "structural_alloys";
    seed_hold(&mut rig, &row, alloys, 1, 0x000c_1482);
    let bid = port_map(&rig.tw, CERES).vendors[&cid(HOUSE)].bids[&cid(alloys)].listing;
    let said = run(&mut rig.tw, owner, &format!("+market/sell {bid}=1"));
    let sale = market(&rig)
        .quotes_of_seller(&PrincipalId::Object(owner))
        .map(|q| q.id)
        .max()
        .unwrap_or_else(|| panic!("a sale: {said}"));
    let line = CLOSE_LEAVING.replace("{quote}", &sale.to_string());
    stays_open(&mut rig, GOD, hold, &line);
    for _ in 0..12 {
        let queued = drain(&mut rig.tw);
        land_quietly(&mut rig, &queued);
        if market(&rig)
            .quote(sale)
            .is_some_and(|q| q.settled.is_some())
        {
            break;
        }
        sweep(&mut rig.tw, 31);
    }

    let vault = locker(&mut rig, owner);
    move_goods(&mut rig, owner, "propellant", tank, hold, vault);
    stays_open(&mut rig, owner, hold, &hers);
    closes(&mut rig, GOD, hold);
}

#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn cl48_a_persons_own_vault_closes_once_nothing_is_due_in_it() {
    let mut rig = crate::driving_rig::stocked();
    let keeper = at_ceres(&mut rig, "Keeper", 47);
    let (_, vault) = vault_on_the_exchange(&mut rig, "strongbox", keeper);

    // A bid that buys into it would find it closed.
    let said = run(
        &mut rig.tw,
        keeper,
        &format!(
            "+market/bid tacsim:{METALS} qty=1 price=100 into={}",
            vault.0
        ),
    );
    assert!(said.contains(" is held from your account."), "{said}");
    let queued = drain(&mut rig.tw);
    land_all(&mut rig, &queued);
    stays_open(&mut rig, keeper, vault, CLOSE_BID);
    let bid = market(&rig)
        .personal_listings_of(&PrincipalId::Object(keeper))
        .find(|l| l.source.is_wanted())
        .map(|l| l.id)
        .expect("the bid");
    let _ = run(&mut rig.tw, keeper, &format!("+market/withdraw {bid}"));

    // A move asked for, and the vault closed before it lands: the goods stay where they were.
    let from = locker(&mut rig, keeper);
    buy(&mut rig, keeper, CERES, HOUSE, METALS, 2);
    assert_eq!(hold_pool(&mut rig.tw, from, METALS), 2);
    let _ = run(
        &mut rig.tw,
        keeper,
        &format!("@inv/move {}/{METALS}:2={}", from.0, vault.0),
    );
    let queued = drain(&mut rig.tw);
    assert_eq!(queued.len(), 1, "the move is asked for");
    closes(&mut rig, keeper, vault);
    land_quietly(&mut rig, &queued);
    assert_eq!(
        (
            hold_pool(&mut rig.tw, from, METALS),
            hold_pool(&mut rig.tw, vault, METALS)
        ),
        (2, 0)
    );

    // Goods that are for sale cannot be moved out: the refusal names the listing.
    let part = LotId(0x000c_1481);
    seed_lot(&mut rig, from, "tacsim.part.sensor.visual_mk1", 1, part);
    let said = run(
        &mut rig.tw,
        keeper,
        &format!("+market/post {part} price=500"),
    );
    let queued = drain(&mut rig.tw);
    land_all(&mut rig, &queued);
    let ask = market(&rig)
        .personal_listings_of(&PrincipalId::Object(keeper))
        .map(|l| l.id)
        .next()
        .unwrap_or_else(|| panic!("a listing: {said}"));
    let line = CLOSE_LISTING.replace("{listing}", &ask.to_string());
    stays_open(&mut rig, GOD, from, &line);
}

#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn cl48_an_organizations_storefront_and_a_persons_facility_keep_their_vaults() {
    let mut rig = crate::driving_rig::stocked();
    // The lane stocks each house's storefront. An organization's vault is staff's to close: while
    // it buys, its bid stands in the way, and a house that only sells has its listings.
    let buying = storefront(&rig, CERES, HOUSE);
    stays_open(&mut rig, GOD, buying, CLOSE_BID);
    // Freeport Works only sells once its bids for the dark minerals are withdrawn.
    let works = port_map(&rig.tw, CERES)
        .vendors
        .get(&cid("freeport_works"))
        .cloned()
        .expect("Freeport Works");
    for bid in works.bids.values() {
        crate::support::with_ctx(&mut rig.tw, |ctx| {
            mush_market::withdraw_listing(ctx, mush_market::ListingId(bid.listing))
        })
        .expect("the bid is withdrawn");
    }
    let selling = VaultId(works.vault);
    let sold: Vec<_> = market(&rig)
        .live_listings()
        .filter_map(|listing| match market(&rig).lot_matter(listing) {
            Some(mush_market::LotMatter::Draw { source, commodity })
                if source.vault() == selling =>
            {
                Some((listing.id, commodity))
            }
            _ => None,
        })
        .collect();
    let (first, good) = sold.first().expect("a listing").clone();
    let listed = CLOSE_LISTING.replace("{listing}", &first.to_string());
    stays_open(&mut rig, GOD, selling, &listed);

    // A sale is paid, and staff clear the shelf before its goods are drawn. The house still sells.
    let shopper = at_ceres(&mut rig, "Shopper", 46);
    let _ = locker(&mut rig, shopper);
    let _ = run(&mut rig.tw, shopper, &format!("+market/quote {first}=1"));
    let quote = newest(&rig, shopper).expect("a quote");
    let accepted = run(&mut rig.tw, shopper, &format!("+market/accept {quote}"));
    assert!(!drain(&mut rig.tw).is_empty(), "{accepted}");
    let (_, skip) = vault_on_the_exchange(&mut rig, "skip", GOD);
    for (_, good) in &sold {
        let stock = hold_pool(&mut rig.tw, selling, good.as_str());
        if stock > 0 {
            move_goods(&mut rig, GOD, good.as_str(), stock, selling, skip);
        }
    }
    let leaving = CLOSE_LEAVING.replace("{quote}", &quote.to_string());
    stays_open(&mut rig, GOD, selling, &leaving);
    let contract = market(&rig).quote(quote).and_then(|q| q.contract);
    let cancel = format!("@contract/cancel #{}", contract.expect("the contract"));
    let _ = run(&mut rig.tw, GOD, &cancel);
    assert_eq!(hold_pool(&mut rig.tw, selling, good.as_str()), 0);
    stays_open(&mut rig, GOD, selling, &listed);

    let miller = at_ceres(&mut rig, "Miller", 48);
    let (mill, stores) = vault_on_the_exchange(&mut rig, "mill", miller);
    for line in [
        format!("@facility/open {}=1", mill.0),
        format!("@facility/owner {}=#{}", mill.0, miller.0),
    ] {
        let out = run(&mut rig.tw, GOD, &line);
        assert!(!out.contains("Usage"), "{line}: {out}");
    }
    stays_open(
        &mut rig,
        miller,
        stores,
        &CLOSE_STORES.replace("{name}", "mill"),
    );
    closes(&mut rig, GOD, stores);
}

#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn cl48_an_orders_escrow_does_not_close() {
    use crate::in3_order_contract::{
        booked, captain_with_a_bill, contract, money, order_of, pump, settle, typed_in,
    };

    let (mut rig, captain, hold) = captain_with_a_bill();
    let id = booked(&mut rig, captain, "+works/order hauler_plant");
    let escrow = VaultId(id);
    stays_open(&mut rig, captain, escrow, CLOSE_ESCROW);

    // The bill on its way from the hold, then in the escrow.
    let deliver = format!("+works/deliver {id}=structural_alloys 24");
    let out = run(&mut rig.tw, captain, &deliver);
    assert!(contract(&rig, id).owed.is_some(), "{out}");
    stays_open(&mut rig, GOD, escrow, CLOSE_OWED);
    let _ = pump(&mut rig);
    settle(&mut rig, 1);
    assert_eq!(hold_pool(&mut rig.tw, escrow, "structural_alloys"), 24);
    let order = order_of(&mut rig, id).id().to_string();
    let line = CLOSE_ORDER_BOOKED.replace("{order}", &order);
    stays_open(&mut rig, GOD, escrow, &line);
    stays_open(&mut rig, captain, escrow, CLOSE_ESCROW);

    // Canceled by staff, as they are told: the bill goes back to her hold, the booking fee does
    // not come back, and the escrow closes.
    let booking = contract(&rig, id);
    let account = mush_economy::AccountId(booking.account);
    let before = money(&rig, account).0;
    let _ = typed_in(&mut rig, GOD, &format!("@wo/cancel {order}"), 4);
    assert_eq!(hold_pool(&mut rig.tw, hold, "structural_alloys"), 24);
    let fee = i64::try_from(booking.booking_minor).expect("a fee");
    assert!(fee > 0);
    assert_eq!(money(&rig, account).0, before - fee);
    assert_eq!(status(&rig, escrow), VaultStatus::Closed);
}

/// The orders `@wo/list` names to `who`.
fn orders(rig: &mut Rig, who: ObjId) -> std::collections::BTreeSet<String> {
    run(&mut rig.tw, who, "@wo/list")
        .split_whitespace()
        .filter(|word| word.starts_with("wo#"))
        .map(|word| {
            word.trim_end_matches(|c: char| !c.is_ascii_hexdigit())
                .to_owned()
        })
        .collect()
}

/// What the captain types to draft six hours of work: its bill from her hold, and what it makes
/// into `into`.
fn fittings(rig: &mut Rig, captain: ObjId, hold: VaultId, into: VaultId) -> String {
    use crate::in3_order_contract::{booked, contract};

    let booking = booked(rig, captain, "+works/order hauler_plant");
    let c = contract(rig, booking);
    format!(
        "@wo/draft {}/fittings_batch/{}={} 1 {} {} {}",
        c.pack, c.version, c.facility.0, c.account, hold.0, into.0
    )
}

/// `who` drafts an order with `line`: its id.
fn drafted(rig: &mut Rig, who: ObjId, line: &str) -> String {
    let before = orders(rig, who);
    let said = crate::in3_order_contract::typed_in(rig, who, line, 0);
    orders(rig, who)
        .into_iter()
        .find(|order| !before.contains(order))
        .unwrap_or_else(|| panic!("a new order: {said}"))
}

/// An order of the captain's own, its bill in her hold: what it makes comes into a vault of hers
/// that has nothing in it until then. The refusal names what ends the order as it stands.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn cl48_a_vault_that_an_order_delivers_into_does_not_close() {
    use crate::in3_order_contract::{captain_with_a_bill, ic_to, typed_in};

    let (mut rig, captain, hold) = captain_with_a_bill();
    let (coffer, vault) = vault_on_the_exchange(&mut rig, "coffer", captain);
    let draft = fittings(&mut rig, captain, hold, vault);

    // Nothing after the draft asks whether the vault is live, so the draft keeps it open.
    let order = drafted(&mut rig, captain, &draft);
    let line = CLOSE_ORDER.replace("{order}", &order);
    stays_open(&mut rig, captain, vault, &line);
    let _ = typed_in(&mut rig, captain, &format!("@wo/cancel {order}"), 0);
    closes(&mut rig, captain, vault);
    let _ = run(&mut rig.tw, GOD, &format!("@vault/unfreeze {}", vault.0));

    let order = drafted(&mut rig, captain, &draft);
    let start = crate::driving_rig::ic_now(&rig.tw);
    let _ = typed_in(&mut rig, captain, &format!("@wo/submit {order}"), 0);
    // Canceling costs money from here on.
    let line = CLOSE_ORDER_WORK.replace("{order}", &order);
    stays_open(&mut rig, captain, vault, &line);
    ic_to(&mut rig, start + 4 * 3_600);
    let line = CLOSE_ORDER_LATE.replace("{order}", &order);
    stays_open(&mut rig, captain, vault, &line);
    ic_to(&mut rig, start + 7 * 3_600);
    let line = CLOSE_ORDER_DONE.replace("{order}", &order);
    stays_open(&mut rig, captain, vault, &line);
    let _ = typed_in(&mut rig, captain, &format!("@wo/deliver {order}"), 0);
    full(&mut rig, vault);

    // A vault of a thing of hers: she drafts into it, and the thing cannot end her order.
    let _ = run(
        &mut rig.tw,
        GOD,
        &format!("@chown #{}=#{}", coffer.0, captain.0),
    );
    let (_, bin) = vault_on_the_exchange(&mut rig, "bin", coffer);
    let into_it = draft.replace(&format!(" {}", vault.0), &format!(" {}", bin.0));
    let order = drafted(&mut rig, captain, &into_it);
    let line = CLOSE_ORDER_THEIRS
        .replace("{order}", &order)
        .replace("{who}", "somebody else");
    stays_open(&mut rig, coffer, bin, &line);
}

/// The captain may take from a vault of an organization, so her order may deliver into it, and
/// staff alone close it. They cancel her draft. Her order in work they cannot, and it ends by itself.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn cl48_a_members_order_does_not_keep_an_organizations_vault_open_for_ever() {
    use crate::in3_order_contract::{captain_with_a_bill, ic_to, typed_in};

    let (mut rig, captain, hold) = captain_with_a_bill();
    let _ = run(&mut rig.tw, GOD, "@org/create Carriers");
    let root = rig
        .tw
        .world()
        .module_state::<mush_org::OrgStore>()
        .and_then(|s| s.state().orgs().find(|o| o.name.as_str() == "Carriers"))
        .map(|org| org.root_scope)
        .expect("the organization");
    let owner = format!("org:Carriers scope=#{root}");
    let (_, vault) = vault_owned_by(&mut rig, "depot", &owner);
    let grant = format!("@org/grant #{}=Carriers vault.withdraw", captain.0);
    let said = run(&mut rig.tw, GOD, &grant);
    assert!(said.contains("Granted "), "{said}");
    let draft = fittings(&mut rig, captain, hold, vault);

    let order = drafted(&mut rig, captain, &draft);
    let line = CLOSE_ORDER.replace("{order}", &order);
    stays_open(&mut rig, GOD, vault, &line);
    let _ = typed_in(&mut rig, GOD, &format!("@wo/cancel {order}"), 0);
    closes(&mut rig, GOD, vault);
    let _ = run(&mut rig.tw, GOD, &format!("@vault/unfreeze {}", vault.0));

    let order = drafted(&mut rig, captain, &draft);
    let start = crate::driving_rig::ic_now(&rig.tw);
    let _ = typed_in(&mut rig, captain, &format!("@wo/submit {order}"), 0);
    let name = &rig.tw.world().get(captain).expect("the captain").name;
    let line = CLOSE_ORDER_THEIRS
        .replace("{order}", &order)
        .replace("{who}", &format!("{name} (#{})", captain.0));
    stays_open(&mut rig, GOD, vault, &line);
    ic_to(&mut rig, start + 7 * 3_600);
    stays_open(&mut rig, GOD, vault, &line);
    ic_to(
        &mut rig,
        start + 7 * 3_600 + mush_inventory::RESERVATION_TTL_SECS,
    );
    closes(&mut rig, GOD, vault);
}

/// An ore body that staff opened, and a run of its holder's that has not made anything yet.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn cl48_a_vault_that_an_extraction_delivers_into_does_not_close() {
    use crate::in3_order_contract::typed_in;

    let mut rig = crate::driving_rig::stocked();
    let miner = at_ceres(&mut rig, "Miner", 49);
    crate::support::licence::buy_licence(&mut rig.tw, miner);
    let (rock, ore) = vault_on_the_exchange(&mut rig, "ledge", GOD);
    let (_, vault) = vault_on_the_exchange(&mut rig, "bin", miner);
    let room = rig.tw.world().get(rock).and_then(|o| o.location);
    let place = room.expect("the ledge lies in a room").0;
    let open = format!(
        "@deposit/open {place}={METALS}/10/100/high/rich/0:50/{}/500",
        ore.0
    );
    let said = typed_in(&mut rig, GOD, &open, 0);
    let listed = run(&mut rig.tw, GOD, &format!("@deposit/list {place}"));
    let body = listed
        .split_whitespace()
        .find(|word| word.starts_with("deposit#"))
        .map(|word| word.trim_end_matches(|c: char| !c.is_ascii_hexdigit()))
        .unwrap_or_else(|| panic!("an ore body: {said}\n{listed}"))
        .to_owned();
    let issuer = port_map(&rig.tw, CERES).orgs[&cid("freeport_registry")].org;
    let term = crate::driving_rig::ic_now(&rig.tw) + 86_400;
    let claim = format!(
        "@claim/file {body}=org:{issuer}/obj:{}/exclusive/1/{term}/transferable",
        miner.0
    );
    let _ = typed_in(&mut rig, GOD, &claim, 0);

    let start = format!("@extract/start {body}={}", vault.0);
    let _ = typed_in(&mut rig, miner, &start, 0);
    let line = CLOSE_EXTRACTION.replace("{body}", &body);
    stays_open(&mut rig, miner, vault, &line);
    let _ = typed_in(&mut rig, miner, &format!("@extract/stop {body}"), 0);
    closes(&mut rig, miner, vault);
}
