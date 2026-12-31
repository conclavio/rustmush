//! **What the port drawer and the walk view ask of `port.trade`** (doc 53 unit CL.31), and the rows that
//! open a list of the [Exchange desk or the Jobs desk](super::super::exchange_desk).
//!
//! The [`PortFeedStore`] asks for the sections named here, and again when `panel.changed` says that
//! one of them has changed. Each answer goes to [`PortWalkState::observe_port_trade`], which keeps what
//! an answer without a section leaves out.

use serde_json::json;

use super::super::exchange_desk::{ExchangeTab, JobsTab};
use super::super::port_feeds::{Params, PortFeedStore, PortSections, SectionView, section_lines};
use super::super::sailing_plan::{FLEET_FEED, HULLS};
use super::super::voyage_strip::ShipPlace;
use super::*;

/// The sections of `port.trade` that the drawer and the walk view read.
pub const TRADE_SECTIONS: [&str; 8] = [
    "listings",
    "open_quotes",
    "market_bulletins",
    "ship",
    "locker",
    "berth",
    "simulator",
    "simulator_history",
];

/// What a row of the Jobs or the Works tab does.
#[derive(Clone, Copy, Debug, PartialEq)]
pub(super) enum RowDoes {
    /// Opens this tab of the Jobs desk, the board with the jobs of this kind alone.
    Jobs(JobsTab, Option<&'static str>),
    /// Opens this list of the Exchange desk, on this good.
    List(ExchangeTab, Option<&'static str>),
    /// Shows the hold and the locker on the Trade tab.
    Locker,
}

impl RowDoes {
    /// What stands behind the row's name.
    pub(super) fn text(self) -> &'static str {
        match self {
            Self::Jobs(tab, _) => tab.label(),
            Self::List(tab, _) => tab.label(),
            Self::Locker => "Trade, Hold",
        }
    }
}

pub(super) const HAULAGE: RowDoes = RowDoes::Jobs(JobsTab::Board, Some("haul"));
pub(super) const SURVEYS: RowDoes = RowDoes::Jobs(JobsTab::Board, Some("survey"));

pub(super) const JOB_ROWS: [(&str, RowDoes); 11] = [
    ("All Open Port Jobs", RowDoes::Jobs(JobsTab::Board, None)),
    ("Haulage Contracts", HAULAGE),
    (
        "Armed Escort Contracts",
        RowDoes::Jobs(JobsTab::Board, Some("escort")),
    ),
    ("Survey Commissions", SURVEYS),
    (
        "Salvage Retrieval Jobs",
        RowDoes::Jobs(JobsTab::Board, Some("retrieval")),
    ),
    ("Your Own Jobs", RowDoes::Jobs(JobsTab::Work, None)),
    ("Crew & Crew For Hire", RowDoes::Jobs(JobsTab::Crew, None)),
    ("Your Passengers", RowDoes::Jobs(JobsTab::Passengers, None)),
    (
        "Salvage & Restored Hulls",
        RowDoes::Jobs(JobsTab::Salvage, None),
    ),
    ("Port Locker Status", RowDoes::Locker),
    (
        "Arrears & Obligations",
        RowDoes::List(ExchangeTab::Debts, None),
    ),
];

pub(super) const WORKS_ROWS: [(&str, RowDoes); 6] = [
    (
        "Port Works & Orders",
        RowDoes::List(ExchangeTab::Works, None),
    ),
    (
        "Core Shop & End-User Register",
        RowDoes::List(ExchangeTab::Cores, None),
    ),
    (
        "24-Week Volatiles Trend",
        RowDoes::List(ExchangeTab::History, Some("volatiles")),
    ),
    (
        "24-Week Metals Trend",
        RowDoes::List(ExchangeTab::History, Some("metals")),
    ),
    (
        "24-Week Alloys Trend",
        RowDoes::List(ExchangeTab::History, Some("structural_alloys")),
    ),
    ("Ship Bay & Repairs", RowDoes::List(ExchangeTab::Bay, None)),
];

/// Whether goods are bought and sold in the room with this key.
pub(super) fn is_market_room(key: &str) -> bool {
    let words = ["exchange", "chandlery", "commissary", "market"];
    words.iter().any(|word| key.contains(word))
}

fn trade(sections: &'static [&'static str]) -> PortSections {
    PortSections::new(PORT_TRADE_FEED, sections)
}

fn page_after(after: u64) -> Params {
    Params::from_iter([("after".to_owned(), json!(after))])
}

impl PortWalkState {
    /// The sections that the open tab of the drawer shows, none while it is closed.
    #[must_use]
    pub fn drawer_shows(&self) -> Vec<PortSections> {
        let board = self.drawer == Some(PortDrawerKind::Trade) && self.trade_subtab <= 1;
        let mut shown = match self.drawer {
            None => Vec::new(),
            Some(PortDrawerKind::Trade) if board => vec![trade(&["listings", "ship"])],
            Some(PortDrawerKind::Trade) if self.trade_subtab == 2 => {
                vec![trade(&["ship", "locker"])]
            }
            Some(PortDrawerKind::Trade) => vec![trade(&["ship", "market_bulletins"])],
            Some(PortDrawerKind::Sailing) => vec![
                trade(&["ship", "market_bulletins"]),
                PortSections::new(FLEET_FEED, HULLS),
            ],
            Some(PortDrawerKind::Sim) if self.matches.open => {
                vec![trade(&["simulator", "simulator_history"])]
            }
            Some(PortDrawerKind::Sim) => vec![trade(&["simulator"])],
            Some(PortDrawerKind::Coop) => vec![trade(&["ship"]), super::coop::shows()],
            Some(PortDrawerKind::Jobs | PortDrawerKind::Industry) => vec![trade(&["ship"])],
            // The shops that a person keeps come with the listings.
            Some(PortDrawerKind::Npc) => vec![trade(&["listings", "ship"])],
        };
        // A price that was asked for is taken up when it comes, also after the player has moved on.
        if board || self.pending_quote.is_some() {
            shown.push(trade(&["open_quotes"]));
        }
        // Without the ship a purchase goes into the locker, or has no place to go to.
        if board && self.buys_go_to_locker() {
            shown.push(trade(&["locker"]));
        }
        // Each sale waits for the last one to show in the hold.
        if self.hold_sale.is_on() {
            shown.push(trade(&["ship"]));
        }
        if board && let Some(after) = self.trade_page {
            shown.push(PortSections {
                params: page_after(after),
                ..trade(&["listings"])
            });
        }
        shown
    }

    /// The sections that the walk view shows: the gauges, the ships in their berths, the simulator, the shops of the
    /// port, which come with the listings, and under way what the hold would bring at the destination.
    #[must_use]
    pub fn walk_shows(&self) -> Vec<PortSections> {
        let mut shown = vec![trade(&["ship", "berth", "simulator"])];
        if !self.aboard_ship && self.current_port_slug().is_some() {
            shown.push(trade(&["listings"]));
        }
        if self.place.passage().is_some() {
            shown.push(trade(&["market_bulletins"]));
        }
        shown
    }

    /// Why the Trade tab has nothing new to show, for it to say, and whether it was read again since the
    /// last purchase.
    pub fn observe_trade_views(&mut self, feeds: &PortFeedStore, now: i64) {
        self.spending.settle(feeds);
        self.observe_coop(feeds);
        let whole = Params::new();
        self.matches
            .observe(feeds.view(PORT_TRADE_FEED, "simulator_history", &whole));
        self.filed
            .observe(feeds.view(FLEET_FEED, "hulls", &whole), now);
        let (section, held) = match self.trade_subtab {
            0 | 1 => ("listings", self.trade_row_count() > 0),
            2 if self.locker_pane_right => ("locker", self.locker.is_some()),
            2 => ("ship", self.stowage_loaded),
            _ => ("market_bulletins", self.bulletins.is_some()),
        };
        let page = self.trade_page.map(page_after);
        // The open board reads on by itself, and says so only when a page does not come.
        let comes = |page: &Params| {
            let view = feeds.view(PORT_TRADE_FEED, section, page);
            self.reads_on() && matches!(view, SectionView::Loading)
        };
        let page = page.filter(|page| section == "listings" && !comes(page));
        let views = [Some(&whole), page.as_ref()];
        let mut views = views
            .into_iter()
            .flatten()
            .map(|params| feeds.view(PORT_TRADE_FEED, section, params));
        self.trade_note = views.find_map(|view| match view {
            // What does not apply to the player is the tab's own to say.
            SectionView::NotHere => None,
            // The answer about the last port is no answer about this one.
            SectionView::Data(section) if section.old && !held => {
                section_lines(&SectionView::Loading, "r", |_| Vec::new()).pop()
            }
            view => section_lines(view, "r", |_| Vec::new()).pop(),
        });
    }

    /// The Trade tab opens on the bid that a quest needs, when all that is left to do is to sell here. Before
    /// the board is there, and while its next page comes by itself, this waits for that bid, as long as the player
    /// presses no key.
    pub(super) fn show_quest_bid(&mut self) {
        let Some(need) = self.effective_quest_trade_need() else {
            return;
        };
        let at = self.shown_bids().iter().position(|bid| bid.is_for(&need));
        self.quest_bid_due = self.bids.is_empty() || (at.is_none() && self.reads_on());
        let sells_elsewhere =
            self.sells_elsewhere(&need) || self.quest_trade_ready_to_sail_dest().is_some();
        if need.wants_buy || !need.wants_sell || sells_elsewhere {
            return;
        }
        // The board comes only while it is shown, and the tab may have been left on the hold.
        self.trade_subtab = usize::from(!self.shown_bids().is_empty());
        if let Some(at) = at {
            self.cursor_row = at;
        }
    }

    /// The next answer brings the board from its first page.
    pub fn first_trade_page(&mut self) {
        self.trade_page = None;
    }

    /// Another character: nothing that is held is theirs.
    pub fn forget_port_trade(&mut self) {
        self.credits_minor = None;
        self.balance_text.clear();
        self.own_hull_id = None;
        self.own_hull_name.clear();
        self.has_no_ship = false;
        self.quest_cargo = super::hold_stays::QuestCargo::default();
        self.reset_stowage();
        self.place = ShipPlace::default();
        self.berth_docked_hulls.clear();
        self.simulator = None;
        self.own_quotes.clear();
        self.pending_quote = None;
        self.spending = super::spending::Spending::default();
        self.hold_sale = super::hold_sale::HoldSale::default();
        self.coop = super::coop::CoopTab::default();
        self.armed_drawer_action.disarm();
        self.bulletins = None;
        self.flights = crate::tui::trade_desk::FullHoldFlights::default();
        self.forget_arrival();
        self.filed = super::plan::FiledPlan::default();
        self.forget_port();
        self.bump_scene();
    }

    /// What belongs to the port where the player stood.
    pub(super) fn forget_port(&mut self) {
        self.stop_hold_sale("You are no longer at the port.");
        self.asks.clear();
        self.bids.clear();
        self.shops.clear();
        self.shop = None;
        self.trade_next_after = None;
        self.trade_page = None;
        self.locker = None;
    }

    /// What the player can spend, and "--" while nobody has said.
    pub(super) fn wallet_text(&self) -> String {
        if self.balance_text.is_empty() {
            or_dashes(self.credits_minor, format_credits)
        } else {
            self.balance_text.clone()
        }
    }

    /// Enter on a row of the Jobs or the Works tab.
    pub(super) fn press_row(&mut self, does: RowDoes, out: &mut WalkKeyOutcome) {
        match does {
            RowDoes::Jobs(tab, kind) => out.open_jobs = Some((tab, kind.map(str::to_owned))),
            RowDoes::List(list, good) => out.open_list = Some((list, good.map(str::to_owned))),
            RowDoes::Locker => {
                self.drawer = Some(PortDrawerKind::Trade);
                self.show_whole_board();
                self.trade_subtab = 2;
                self.locker_pane_right = true;
                self.drawer_log_scroll = 0;
            }
        }
    }
}

#[cfg(test)]
mod tests;
