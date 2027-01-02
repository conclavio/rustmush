//! **Who is told that a section of a port feed changed** (doc 53, unit CL.19b): the marks of
//! `port.trade`, of `hulls` in `port.fleet` and of the credit line.
//!
//! The rules for a mark are in [`mush_core::panel_changes`]. A writer of this crate calls a
//! function here after its write. For the records of a crate below, this module listens: to
//! [`WorldEvent::ActionStateChanged`] for goods and to the economy's word on its records for money and
//! deals.
//! Who gets a mark is asked of the functions that the feeds themselves ask who reads the row.
//!
//! A section with no mark is in the list "Sections with no number" of
//! `docs/interface/08-panel-feeds.md`, and a test here holds that list to the feeds.

use std::collections::BTreeSet;
use std::sync::Arc;

use mush_core::{
    Ctx, ModError, ObjId, PanelSectionHandle, Registrar, World, WorldEvent, WorldEventKind,
};
use mush_economy::{EconomicEvent, EconomyObserver, EconomyStore, ObligationId, VaultId, Written};
use mush_inventory::{EndpointRef, InventoryHandles};

use crate::port::berth::{berth_billed, berth_debtor_for, locker_billed};
use crate::port::credit::own_account_of;
use crate::port::epoch::EpochKey;
use crate::port::families::PortHandles;
use crate::port::locker::{Locker, locker_of};
use crate::port::market::governed_hold;
use crate::port::ship::{Berth, Sails, berth_of, command_refusal, gallery_names, gallery_port};
use crate::port::voyage::Voyage;
use crate::port_trade_feed::resolve_actor_venue;
use crate::store::TacsimStore;

/// The sections with a mark.
#[derive(Clone, Debug)]
struct Marks {
    /// What the player can spend, which every answer of `port.trade` has in its header.
    balance: PanelSectionHandle,
    open_quotes: PanelSectionHandle,
    ship: PanelSectionHandle,
    locker: PanelSectionHandle,
    berth: PanelSectionHandle,
    hulls: PanelSectionHandle,
    credit: PanelSectionHandle,
}

/// Register the sections and listen for the goods. The composition wires [`PanelMoney`].
///
/// # Errors
///
/// The registrar's, for a section that is already taken.
pub(crate) fn register(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    let marks = Marks {
        balance: reg.panel_section("port.trade/balance")?,
        open_quotes: reg.panel_section("port.trade/open_quotes")?,
        ship: reg.panel_section("port.trade/ship")?,
        locker: reg.panel_section("port.trade/locker")?,
        berth: reg.panel_section("port.trade/berth")?,
        hulls: reg.panel_section("port.fleet/hulls")?,
        credit: reg.panel_section("port.finance/credit")?,
    };
    reg.state(marks);
    reg.subscribe(WorldEventKind::ActionStateChanged, Arc::new(commit_landed));
    Ok(())
}

/// Call `each` for those of `readers` who are on, with what they sail.
fn tell(w: &mut World, readers: Vec<ObjId>, each: impl Fn(&Marks, &mut World, &Sails)) {
    let Some(marks) = w.module_state::<Marks>().cloned() else {
        return;
    };
    for reader in readers {
        if w.is_connected(reader) {
            let sails = Sails::of(w, reader);
            each(&marks, w, &sails);
        }
    }
}

fn everybody(w: &World) -> Vec<ObjId> {
    w.connected().collect()
}

// ---- voyages ----------------------------------------------------------------

/// Who reads the voyage of a ship.
#[derive(Default)]
pub(crate) struct VoyageReaders {
    /// Those who may see her in `port.fleet`.
    hulls: BTreeSet<ObjId>,
    /// Those who may have her as their ship in `port.trade`, a guest aboard too.
    ship: BTreeSet<ObjId>,
}

/// Who of those who are on reads `hull`'s voyage as it is now.
pub(crate) fn voyage_readers(w: &World, hull: ObjId) -> VoyageReaders {
    let mut readers = VoyageReaders::default();
    for reader in w.connected() {
        let sails = Sails::of(w, reader);
        if sails.may_see(w, hull) {
            readers.hulls.insert(reader);
        }
        if sails.may_have_active(w, hull) {
            readers.ship.insert(reader);
        }
    }
    readers
}

fn tell_voyage(w: &mut World, readers: &VoyageReaders) {
    let Some(marks) = w.module_state::<Marks>().cloned() else {
        return;
    };
    for reader in &readers.hulls {
        marks.hulls.mark(w, *reader);
    }
    for reader in &readers.ship {
        marks.ship.mark(w, *reader);
    }
}

/// **`hull`'s voyage changed, or where she is, or her launch is held, or the yard refitted her**: for
/// whoever reads it now. Her class stands in both rows. The other sections that change with a refit
/// are not told: `docs/interface/08-panel-feeds.md` says when to ask for them.
pub(crate) fn voyage_changed(w: &mut World, hull: ObjId) {
    let readers = voyage_readers(w, hull);
    tell_voyage(w, &readers);
}

/// **The voyage record `now` was written over `before`**, which `readers` read. While one officer
/// of an organization flies its ship, she is in no other's list, so the record decides who reads her:
/// those who did are told, and those who do.
///
/// A new departure in it says that she left a berth. A clearance alone changes nothing that a
/// gallery shows, except to those whose ship she was or now is.
pub(crate) fn voyage_written(
    w: &mut World,
    readers: VoyageReaders,
    before: Option<&Voyage>,
    now: &Voyage,
) {
    let gained_or_lost = tell_both(w, now.hull, readers);
    own_ship_changed(w, gained_or_lost, None);
    let last = before.and_then(|voyage| voyage.departed.as_ref());
    let Some(left) = &now.departed else { return };
    if last.is_none_or(|last| last.seq != left.seq) {
        let store = w.module_state::<TacsimStore>();
        let port = store.and_then(|store| store.port_maps().find(|map| map.entry == left.from));
        let gallery = port.and_then(|map| map.presentation);
        gallery_changed(w, now.hull, gallery);
    }
}

/// Tell those who read `hull`'s voyage before, `readers`, and those who read it now. Gives back those
/// for whom she became their ship in `port.trade`, or is it no longer.
fn tell_both(w: &mut World, hull: ObjId, mut readers: VoyageReaders) -> Vec<ObjId> {
    let mut after = voyage_readers(w, hull);
    let gained_or_lost = readers.ship.symmetric_difference(&after.ship);
    let gained_or_lost = gained_or_lost.copied().collect();
    readers.hulls.append(&mut after.hulls);
    readers.ship.append(&mut after.ship);
    tell_voyage(w, &readers);
    gained_or_lost
}

/// Who reads a ship's voyage, and the gallery of the berth where she is.
pub(crate) struct Whereabouts {
    readers: VoyageReaders,
    gallery: Option<u32>,
}

/// The [`Whereabouts`] of `hull` now, for [`moved`].
pub(crate) fn whereabouts(w: &World, hull: ObjId) -> Whereabouts {
    Whereabouts {
        readers: voyage_readers(w, hull),
        gallery: berth_gallery(w, hull),
    }
}

fn berth_gallery(w: &World, hull: ObjId) -> Option<u32> {
    match berth_of(w, hull) {
        Berth::Docked { map, .. } => map.presentation,
        Berth::UnderWay | Berth::Elsewhere => None,
    }
}

/// **`hull`'s voyage stopped or goes on, or staff put her somewhere else**, and `before` was so until
/// then. Those who read her then are told, and those who do now. When she left a berth or came to
/// one, so are those in its gallery.
pub(crate) fn moved(w: &mut World, hull: ObjId, before: Whereabouts) {
    let gained_or_lost = tell_both(w, hull, before.readers);
    let gallery = berth_gallery(w, hull);
    if gallery != before.gallery {
        gallery_changed(w, hull, before.gallery);
        gallery_changed(w, hull, gallery);
    }
    own_ship_changed(w, gained_or_lost, gallery);
}

/// **`hull` came to a berth**: [`voyage_changed`], and for those in its gallery. An organization's
/// ship is then every officer's again, so those of them who stand in another gallery are told too.
pub(crate) fn docked(w: &mut World, hull: ObjId) {
    let readers = voyage_readers(w, hull);
    tell_voyage(w, &readers);
    if let Berth::Docked { map, .. } = berth_of(w, hull) {
        let gallery = map.presentation;
        gallery_changed(w, hull, gallery);
        own_ship_changed(w, readers.ship.into_iter().collect(), gallery);
    }
}

/// For each of `readers` who stands in a gallery, which ship is theirs may have changed. The roster
/// of every gallery names it, wherever she is. Those in the gallery `told` know already.
fn own_ship_changed(w: &mut World, readers: Vec<ObjId>, told: Option<u32>) {
    tell(w, readers, |marks, w, sails| {
        let room = w.get(sails.actor).and_then(|person| person.location);
        let store = w.module_state::<TacsimStore>();
        let port = room
            .zip(store)
            .and_then(|(room, store)| gallery_port(store, room));
        if port.is_some_and(|map| map.presentation != told) {
            marks.berth.mark(w, sails.actor);
        }
    });
}

/// `hull` came to the berths of `gallery` or left them. The roster names a dark ship to few, and
/// nobody else is told of her.
fn gallery_changed(w: &mut World, hull: ObjId, gallery: Option<u32>) {
    let Some(gallery) = gallery.map(ObjId) else {
        return;
    };
    let there = w.contents_of(gallery).to_vec();
    tell(w, there, |marks, w, sails| {
        let own = sails.active(w, Some(gallery), None).map(|ship| ship.hull);
        if gallery_names(w, sails.actor, own, &sails.trade, hull) {
            marks.berth.mark(w, sails.actor);
        }
    });
}

/// **`hull`'s sailing plan was written.** Only the author of a plan reads it, so only `authors` are
/// told: whose it was, and whose it is. The hour at which she leaves is in her status line too, so
/// with `new_hour` everybody who may see her is.
pub(crate) fn plan_written(w: &mut World, hull: ObjId, authors: BTreeSet<ObjId>, new_hour: bool) {
    let readers = if new_hour {
        everybody(w)
    } else {
        authors.into_iter().collect()
    };
    tell(w, readers, |marks, w, sails| {
        if sails.may_see(w, hull) {
            marks.hulls.mark(w, sails.actor);
        }
    });
}

/// **`hull`'s posture was set.** `port.fleet` tells it of the ship that the reader commands alone, so
/// nobody else is told.
pub(crate) fn posture_changed(w: &mut World, hull: ObjId) {
    tell(w, everybody(w), |marks, w, sails| {
        if sails.helm.is_some_and(|helm| helm.hull == hull) {
            marks.hulls.mark(w, sails.actor);
        }
    });
}

/// The ships of which `ev` says that a record of their mind was written: the epoch record, which has
/// the claim that was asked for, or the claim itself, as the Registry opened or closed it.
fn minds_written(w: &World, ev: &WorldEvent) -> Vec<ObjId> {
    let WorldEvent::ActionStateChanged {
        owner,
        family,
        keys,
    } = ev
    else {
        return Vec::new();
    };
    let epochs = w
        .module_state::<PortHandles>()
        .map(|handles| &handles.families.epochs);
    if epochs.is_some_and(|epochs| owner == epochs.owner() && family == epochs.descriptor().id()) {
        let ships = keys.iter().filter_map(|key| EpochKey::parse(key));
        return ships.map(|key| key.0).collect();
    }
    crate::surface::mind_claim::host_of(w)
        .map_or_else(Vec::new, |host| host.units_written(w, owner, family, keys))
}

/// **What is written of a mind aboard `hull` changed.** `port.fleet` tells it as `+ship/mind` does,
/// to the one whose `+ship` commands go to her, so nobody else is told.
fn mind_changed(w: &mut World, hull: ObjId) {
    tell(w, everybody(w), |marks, w, sails| {
        if command_refusal(w, sails, hull).is_none() {
            marks.hulls.mark(w, sails.actor);
        }
    });
}

/// **The debt `id` was made, paid or ended.** When it is for the berth of a ship, those who may see her
/// and read what is owed for her are told, and when it is the rent of a locker, its owner while they
/// stand at its port. The charge itself, which repeats, is in no row of either.
fn port_debt_changed(w: &mut World, id: ObligationId) {
    let economy = w.module_state::<EconomyStore>();
    let debt = economy.and_then(|economy| economy.snapshot().obligation(id));
    let Some(debt) = debt.filter(|debt| debt.schedule.cadence.is_none()) else {
        return;
    };
    if let Some((venue, player)) = locker_billed(debt) {
        let store = w.module_state::<TacsimStore>();
        let locker = store.and_then(|store| store.lockers.get(&(player, venue.into())));
        if let Some(vault) = locker.map(|locker| VaultId(locker.vault)) {
            locker_changed(w, vault);
        }
        return;
    }
    let Some((_, hull)) = berth_billed(debt) else {
        return;
    };
    let debtor = debt.debtor.clone();
    tell(w, everybody(w), |marks, w, sails| {
        if sails.may_see(w, hull)
            && berth_debtor_for(w, sails.actor, hull).as_ref() == Some(&debtor)
        {
            marks.hulls.mark(w, sails.actor);
        }
    });
}

// ---- goods and money --------------------------------------------------------

/// A commit is live: what it did to goods, and to the mind aboard a ship.
fn commit_landed(ctx: &mut Ctx<'_>, ev: &WorldEvent) {
    for ship in minds_written(ctx.w, ev) {
        mind_changed(ctx.w, ship);
    }
    let places = match ctx.w.module_state::<InventoryHandles>() {
        Some(handles) => mush_inventory::changed_places(ctx, &handles.0, ev),
        None => return,
    };
    if !places.is_empty() {
        goods_changed(ctx.w, &places);
        crate::port_finance_feed::goods_changed(ctx.w, &places);
    }
}

/// A locker was opened, or a debt for its rent changed: its owner has a row with both, while they
/// stand at its port.
pub(crate) fn locker_changed(w: &mut World, vault: VaultId) {
    goods_changed(w, &BTreeSet::from([EndpointRef(vault)]));
}

/// Goods came to `places` or went: in the hold of a ship, for whoever reads what is in it, and in
/// a locker, for its owner while they stand at its port. Most commits touch neither, and cost
/// nobody a look.
fn goods_changed(w: &mut World, places: &BTreeSet<EndpointRef>) {
    let there = |locker: &Locker| places.contains(&EndpointRef(VaultId(locker.vault)));
    let owners = w.module_state::<TacsimStore>().map_or_else(Vec::new, |s| {
        let lockers = s.lockers.values().filter(|locker| there(locker));
        lockers.map(|locker| locker.player).collect()
    });
    tell(w, owners, |marks, w, sails| {
        let (venue, _) = resolve_actor_venue(w, sails.actor);
        let locker = venue.and_then(|venue| locker_of(w, sails.actor, &venue));
        if locker.is_some_and(there) {
            marks.locker.mark(w, sails.actor);
        }
    });
    let ships: Vec<ObjId> = places
        .iter()
        .filter_map(|place| governed_hold(w, *place))
        .map(|view| view.hull())
        .collect();
    if ships.is_empty() {
        return;
    }
    tell(w, everybody(w), |marks, w, sails| {
        if hold_read(w, sails).is_some_and(|ship| ships.contains(&ship)) {
            marks.ship.mark(w, sails.actor);
        }
    });
}

/// The ship whose hold `port.trade` shows to whoever sails `sails`.
fn hold_read(w: &World, sails: &Sails) -> Option<ObjId> {
    let (venue, _) = resolve_actor_venue(w, sails.actor);
    let room = w.get(sails.actor).and_then(|person| person.location);
    let ship = sails.active(w, room, venue.as_ref())?.hull;
    sails.may_view_stowage(w, ship).then_some(ship)
}

/// `bid` was posted, sold into or taken down: `bid_here` of the cargo goes by it, for those at its
/// port who may see it and read the hold of a ship that is docked there.
pub(crate) fn bid_changed(w: &mut World, bid: &mush_market::Listing) {
    let sees = |reader: &ObjId| {
        resolve_actor_venue(w, *reader).0.as_ref() == Some(&bid.market)
            && mush_market::may_view_listing(w, *reader, bid)
    };
    let readers = w.connected().filter(sees).collect();
    tell(w, readers, |marks, w, sails| {
        let docked = hold_read(w, sails).and_then(|ship| crate::services::docked_venue(w, ship));
        if docked.as_ref() == Some(&bid.market) {
            marks.ship.mark(w, sails.actor);
        }
    });
}

/// `buyer`'s orders on the market changed: the open quotes are some of them.
pub(crate) fn open_quotes_changed(w: &mut World, buyer: ObjId) {
    if let Some(marks) = w.module_state::<Marks>().cloned() {
        marks.open_quotes.mark(w, buyer);
    }
}

/// **The economy's word on a player's money and what they owe a port.**
#[derive(Clone, Copy, Debug, Default)]
pub struct PanelMoney;

impl EconomyObserver for PanelMoney {
    fn on_economic_event(&self, ctx: &mut Ctx<'_>, ev: &EconomicEvent) {
        match ev {
            EconomicEvent::ObligationChanged { id, .. } => port_debt_changed(ctx.w, *id),
            EconomicEvent::ContractChanged { .. }
            | EconomicEvent::TransactionPosted { .. }
            | EconomicEvent::HoldChanged { .. }
            | EconomicEvent::AssetTitleChanged { .. }
            | EconomicEvent::EscalationOpened { .. } => {}
        }
    }

    /// **The player's own credit account was written**, also by a composed commit, as the price of a
    /// refit or of a mind is: both sections that show it are told here and nowhere else.
    fn on_written(&self, w: &mut World, record: Written<'_>) {
        let Written::Account(account) = record else {
            return;
        };
        let (Some(owner), Some(marks)) = (
            own_account_of(w, account),
            w.module_state::<Marks>().cloned(),
        ) else {
            return;
        };
        marks.balance.mark(w, owner);
        marks.credit.mark(w, owner);
    }
}

#[cfg(test)]
mod tests {
    use mush_org::PrincipalId;
    use mush_testkit::TestWorld;

    use super::*;
    use crate::port::orders::{ORDERS_SCHEMA, Orders, PlanState};
    use crate::port_feed_wire::test_rig;

    type TestResult = Result<(), Box<dyn std::error::Error>>;

    /// The sections that a table of the page names, as `feed/section`: from the line `from` to the
    /// next heading, each code word of a row that begins with a feed.
    fn on_the_page(page: &str, from: &str) -> BTreeSet<String> {
        let lines = page.lines().skip_while(|line| *line != from).skip(1);
        let mut named = BTreeSet::new();
        for line in lines.take_while(|line| !line.starts_with('#')) {
            let mut words = line.split('`').skip(1).step_by(2);
            let row = line.starts_with("| `port.").then(|| words.next()).flatten();
            match row {
                Some(section) if section.contains('/') => {
                    named.insert(section.to_owned());
                }
                Some(feed) => named.extend(words.map(|section| format!("{feed}/{section}"))),
                None => {}
            }
        }
        named
    }

    /// **Every section has a number or is on the page's list of those that have none**, and the page
    /// says of every number when it goes up.
    #[test]
    fn a_section_is_marked_or_the_page_says_that_it_is_not() -> TestResult {
        let root = std::path::Path::new(env!("CARGO_MANIFEST_DIR")).join("../..");
        let page = std::fs::read_to_string(root.join("docs/interface/08-panel-feeds.md"))?;
        let tw = test_rig::wired_world();
        let marked: BTreeSet<String> = tw
            .registry()
            .panel_sections()
            .iter()
            .map(|(section, _)| section.to_string())
            .filter(|section| section.starts_with("port."))
            .collect();
        let feeds: [(&str, &[&str]); 8] = [
            ("port.trade", &crate::port_trade_feed::TRADE_SECTIONS),
            ("port.trade", &crate::port_trade_feed::NAMED_SECTIONS),
            ("port.industry", &crate::port_industry_feed::SECTIONS),
            ("port.finance", &crate::port_finance_feed::SECTIONS),
            ("port.fleet", &crate::port_fleet_feed::SECTIONS),
            ("port.operations", &crate::port_operations_feed::SECTIONS),
            ("port.network", &crate::port_network_feed::SECTIONS),
            ("port.jobs", &crate::port_jobs_feed::SECTIONS),
        ];
        // The header of `port.trade` holds the balance.
        let mut every = BTreeSet::from(["port.trade/balance".to_owned()]);
        for (feed, sections) in feeds {
            every.extend(sections.iter().map(|section| format!("{feed}/{section}")));
        }
        let unmarked: BTreeSet<String> = every.difference(&marked).cloned().collect();
        let counted = on_the_page(&page, "## When to ask again: `panel.changed`");
        check_eq!(counted, marked, "the table of the numbers");
        let not_counted = on_the_page(&page, "### Sections with no number");
        check_eq!(not_counted, unmarked, "the list of those without one");
        check_eq!(marked.difference(&every).count(), 0, "a section of no feed");
        Ok(())
    }

    fn number(tw: &TestWorld, who: ObjId, section: &str) -> u64 {
        mush_core::panel_changes::revision(tw.world(), who, section)
    }

    /// **A write of the player's own credit account is told once, and no other account of theirs is.** The
    /// announcement of the commit adds nothing. A frozen one is told too: they have none to spend from
    /// then.
    #[test]
    fn a_write_of_the_own_credit_account_is_told_once() -> TestResult {
        let mut tw = TestWorld::with_modules(vec![
            Box::new(mush_org::OrgModule::new()),
            Box::new(mush_economy::EconomyModule::new().with_observers(vec![Arc::new(PanelMoney)])),
            Box::new(crate::TacsimRuleset::with_config(crate::TacsimConfig {
                enabled: true,
                ..crate::TacsimConfig::default()
            })),
        ]);
        let [payee, other] = ["Payee", "Other"].map(|name| tw.spawn_player(name));
        let kinds = [
            (crate::economy::CREDIT, "test.mint"),
            ("test.scrip", "test.press"),
        ];
        for (code, mint) in kinds {
            mush_testkit::funding::Funding::instrument(code, 2)
                .system(mint)
                .open(payee)
                .open(other)
                .run(&mut tw)?;
        }
        let numbers = |tw: &TestWorld| {
            [payee, other].map(|who| {
                ["port.trade/balance", "port.finance/credit"].map(|s| number(tw, who, s))
            })
        };
        // The opening of the one in credits is told to its owner.
        check_eq!(numbers(&tw), [[1, 1]; 2]);
        let mut told = Vec::new();
        for (code, _) in kinds {
            let economy = tw.world().module_state::<EconomyStore>();
            let accounts = economy.ok_or("the economy")?.snapshot().accounts();
            let (mut from, mut to) = (None, None);
            for account in accounts.filter(|a| a.instrument.as_str() == code) {
                match account.owner {
                    PrincipalId::System(_) => from = Some(account.id),
                    PrincipalId::Object(who) if who == payee => to = Some(account.id),
                    PrincipalId::Object(_) | PrincipalId::Organization(_) => {}
                }
            }
            let (from, to) = from.zip(to).ok_or("the accounts")?;
            let before = numbers(&tw)[0];
            tw.exec_ok(
                mush_core::GOD,
                &format!("@econ/mint {}={} 500", from.0, to.0),
            );
            let paid = numbers(&tw)[0];
            let (mut out, mut fx) = (mush_core::Outbox::new(), mush_core::Effects::new());
            let commit = WorldEvent::ActionStateChanged {
                owner: mush_core::mechanics::OwnerId::new("industry")?,
                family: mush_core::action_state::StateFamilyId::new("industry_work_orders")?,
                keys: Vec::new(),
            };
            tw.engine_mut().emit_world_event(&commit, &mut out, &mut fx);
            let announced = numbers(&tw)[0];
            let status = mush_economy::AccountStatus::Frozen;
            check!(test_rig::with_ctx(&mut tw, |ctx| {
                mush_economy::set_account_status(ctx, to, status)
            }));
            let frozen = numbers(&tw)[0];
            told.push(
                [(before, paid), (paid, announced), (announced, frozen)]
                    .map(|(was, is)| [0, 1].map(|section| is[section] - was[section])),
            );
        }
        check_eq!(told, [[[1, 1], [0, 0], [1, 1]], [[0, 0]; 3]]);
        check_eq!(numbers(&tw)[1], [1, 1]);
        Ok(())
    }

    /// **Whose plan it was is told that it is gone.** A new captain's plan is written over it, and
    /// `port.fleet` then has none for the old one, who may still see the ship.
    #[test]
    fn the_author_of_the_plan_before_is_told() -> TestResult {
        let mut tw = test_rig::wired_world();
        let [before, now, clerk] = ["Before", "Now", "Clerk"].map(|name| tw.spawn_player(name));
        // Staff may see every ship.
        for who in [before, now, clerk] {
            let person = tw.world_mut().get_mut(who).ok_or("a player")?;
            person.powers.insert(mush_core::Powers::SIM_ADMIN);
        }
        let hull = test_rig::yard_ship(&mut tw, 1, "Quiet Finch", PrincipalId::Object(now))?;
        let mut write = |author: ObjId| -> Result<[u64; 3], String> {
            let plan = Orders {
                schema: ORDERS_SCHEMA,
                hull,
                author,
                rev: 1,
                state: PlanState::Running,
                next_id: 1,
                cursor: None,
                orders: Vec::new(),
                hold: None,
                inflight: None,
                log: Vec::new(),
            };
            test_rig::with_ctx(&mut tw, |ctx| crate::store::put_orders(ctx, &plan))?;
            Ok([before, now, clerk].map(|who| number(&tw, who, "port.fleet/hulls")))
        };
        check_eq!(write(before)?, [1, 0, 0]);
        check_eq!(write(now)?, [2, 1, 0]);
        Ok(())
    }

    /// **A ship that somebody else tows into a port docks as any other**: whoever may see her is told,
    /// and so is the pilot who has a haul's goods aboard her. She had no journey, so no arrival told
    /// them. Whose tug it is learns nothing by it.
    #[test]
    fn a_ship_that_is_towed_in_is_told_of_as_docked() -> TestResult {
        use crate::services::haul::{HaulJob, HaulStage, tests::job};
        use crate::space::{docking::SalvageTowRecord, tick};

        let mut tw = test_rig::wired_world();
        test_rig::port_map_at_ceres(&mut tw)?;
        let [owner, tugs] = ["Owner", "Tugs"].map(|name| tw.spawn_player(name));
        let hull = test_rig::yard_ship(&mut tw, 1, "Quiet Finch", PrincipalId::Object(owner))?;
        let tug = test_rig::yard_ship(&mut tw, 2, "Grey Tern", PrincipalId::Object(tugs))?;
        let room = mush_core::ObjKind::Room;
        let hold = tw.world_mut().create(room, "Stowage", ObjId(1), None)?;
        test_rig::lay_room(tw.world_mut(), hull, "stowage", hold)?;
        let dock = tw
            .world_mut()
            .create(mush_core::ObjKind::Room, "Dock", ObjId(1), None)?;
        let posture = mush_sim::passive_rules_value(serde_json::json!({}))?;
        test_rig::with_ctx(&mut tw, |ctx| -> Result<(), String> {
            let hold = mush_economy::Vault {
                id: VaultId(700),
                owner: PrincipalId::Object(owner),
                scope: None,
                name: "her hold".into(),
                backing: mush_economy::CustodyRef::SpatialInterior(hold),
                status: mush_economy::VaultStatus::Active,
                revision: 1,
            };
            mush_economy::create_vault(ctx, hold);
            let domain =
                mush_sim::open_passive_domain(ctx, dock, dock).map_err(|e| e.to_string())?;
            mush_sim::place(ctx, tug, domain, mush_sim::data::Pose::passive(posture))
                .map_err(|e| e.to_string())?;
            let store = ctx.w.module_state_mut::<TacsimStore>().ok_or("the store")?;
            for map in store.port_maps.values_mut() {
                map.domain = Some(domain.0);
            }
            let haul = HaulJob {
                stage: HaulStage::Aboard,
                pilot: Some(owner),
                hull: Some(hull),
                ..job()
            };
            let row = crate::port::owned::Held::Present(Box::new(haul));
            store.services.hauls.insert(7, row);
            store.services.live_hauls.insert(7);
            let book = ctx.w.module_state_mut::<tick::SpaceBubbleBook>();
            let tow = SalvageTowRecord {
                tug_hull: tug,
                derelict_hull: hull,
                tug_dry_mass_t: 1,
                derelict_dry_mass_t: 1,
            };
            book.ok_or("the book")?.active_tows.insert(tug, tow);
            let now = ctx.w.world_ic_now();
            tick::deliver_active_tow_at_port(ctx, tug, &now);
            Ok(())
        })?;
        check!(matches!(berth_of(tw.world(), hull), Berth::Docked { .. }));
        let told = [owner, tugs].map(|who| {
            // Her hold was opened, and is that of a ship in port now (doc 53c, CL.48a).
            let hold = number(&tw, who, "port.finance/vaults");
            let seen = ["port.fleet/hulls", "port.trade/ship", "port.jobs/work"];
            (seen.map(|s| number(&tw, who, s)), hold)
        });
        check_eq!(told, [([1, 1, 1], 2), ([0, 0, 0], 0)]);
        Ok(())
    }
}
