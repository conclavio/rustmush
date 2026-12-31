//! **The Exchange desk** (doc 53 unit CL.31), which the port drawer opens (`e` on its Trade tab, and rows
//! of its Jobs and Works tabs): what the port's houses paid in the last weeks, the order book, the
//! player's own listings and orders, what they owe, with their credit line, the bay, the works and the yard,
//! and the shop for cores. The Sailing tab opens it on the filed sailing plan (`o`, CL.33).
//!
//! Every row is from `port.finance`, `port.industry` or `port.operations`, and the plan from `port.fleet`, and
//! the desk sends a command only for an act of the player.

use ratatui::style::Color;
use ratatui::text::Line;
use serde_json::Value;

use super::desk::{
    DeskAction, DeskFeeds, DeskLine, DeskState, DeskTab, FeedRow, RowAct, UNKNOWN, column,
    cut_note, list_rows, note, rows_of, section_rows, span_words, word,
};
use super::port_feeds::{
    Gate, Params, PortFeedStore, PortSections, Section, SectionView, section_lines,
};
use super::render::clean;
use super::rig_doing::ic_rate;
use super::sailing_plan::{self, FLEET_FEED, HULLS, SailingPlan};
use super::trade_desk::{format_minor_credits, render_sparkline};
use super::world_desk::WorldDeskTab;

mod bay;
mod cores;
mod jobs;
pub(super) mod offers;
mod works;

pub(super) use bay::INDUSTRY_FEED;
pub use cores::{register_lines, register_shows};
pub use jobs::{JobsDeskState, JobsTab};
pub(super) use works::every_order;

/// The Exchange desk.
pub type ExchangeDeskState = DeskState<ExchangeTab>;

pub const FINANCE_FEED: &str = "port.finance";
/// The most weeks of a sparkline, which is as many as the server keeps.
const WEEKS: usize = 24;
const NO_MARKET: &str = "You are not at a market here.";

/// A tab of the Exchange desk.
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub enum ExchangeTab {
    #[default]
    History,
    Depth,
    Listings,
    Orders,
    Debts,
    Bay,
    Works,
    Cores,
    Plan,
}

impl ExchangeTab {
    const fn sections(self) -> &'static [&'static str] {
        match self {
            Self::History => &["market_history"],
            Self::Depth => &["order_depth"],
            Self::Listings => &["my_listings"],
            Self::Orders => &["my_orders", "my_sales"],
            Self::Debts => &["credit", "obligations"],
            Self::Bay | Self::Works | Self::Cores => &[],
            Self::Plan => HULLS,
        }
    }
}

impl DeskTab for ExchangeTab {
    const ALL: &'static [Self] = &[
        Self::History,
        Self::Depth,
        Self::Listings,
        Self::Orders,
        Self::Debts,
        Self::Bay,
        Self::Works,
        Self::Cores,
        Self::Plan,
    ];
    const DESK: &'static str = "Exchange";
    const COLOR: Color = Color::Green;
    const ANSWERS: &'static str = "Answers";

    fn label(self) -> &'static str {
        match self {
            Self::History => "Prices",
            Self::Depth => "Public Depth",
            Self::Listings => "My Listings",
            Self::Orders => "My Orders",
            Self::Debts => "Debts & Credit",
            Self::Bay => "Ship Bay",
            Self::Works => "Works",
            Self::Cores => "Cores",
            Self::Plan => "Plan",
        }
    }

    fn actions(self) -> &'static [DeskAction] {
        &[]
    }

    fn shows(self, opened: Option<&str>) -> Vec<PortSections> {
        let feed = match self {
            Self::Bay => return bay::shows(opened),
            Self::Works => return works::shows(opened),
            Self::Cores => return cores::shows(),
            Self::Plan => FLEET_FEED,
            _ => FINANCE_FEED,
        };
        vec![PortSections::new(feed, self.sections())]
    }

    fn lines<'a>(self, feeds: DeskFeeds<'a>, opened: Option<&str>) -> Vec<DeskLine<'a>> {
        match self {
            Self::History => history(finance(feeds, "market_history")),
            Self::Depth => depth(finance(feeds, "order_depth")),
            Self::Listings => listings(finance(feeds, "my_listings"), feeds.now),
            Self::Orders => {
                let mut lines = orders(finance(feeds, "my_orders"), feeds.now);
                lines.extend(sales(finance(feeds, "my_sales")));
                lines
            }
            Self::Debts => {
                let mut lines = credit(finance(feeds, "credit"));
                lines.extend(debts(feeds));
                lines
            }
            Self::Bay => bay::lines(feeds, opened),
            Self::Works => works::lines(feeds, opened),
            Self::Cores => cores::lines(feeds),
            Self::Plan => sailing_plan::lines(plan_view(feeds), opened),
        }
    }

    fn ran_out(self, feeds: DeskFeeds<'_>) -> Option<i64> {
        let open: fn(&Value) -> bool = match self {
            Self::Listings => |row| row["is_open"] == true,
            Self::Orders => |row| row["state"] == "open",
            Self::Debts => return last_charge(finance(feeds, "obligations"), feeds.now),
            // Who asked too often gets the forecasts again from then on.
            Self::Plan => {
                let from = SailingPlan::read(plan_view(feeds)).forecasts_from;
                return from.filter(|from| *from <= feeds.now);
            }
            _ => return None,
        };
        let SectionView::Data(section) = finance(feeds, self.sections().first()?) else {
            return None;
        };
        let rows = rows_of(section.data()).filter(|row| open(row) && is_over(row, feeds.now));
        rows.filter_map(|row| row["expires_utc"].as_i64()).max()
    }
}

fn plan_view(feeds: DeskFeeds<'_>) -> &SectionView {
    feeds.port.view(FLEET_FEED, "hulls", &Params::new())
}

fn finance<'a>(feeds: DeskFeeds<'a>, section: &str) -> &'a SectionView {
    feeds.port.view(FINANCE_FEED, section, &Params::new())
}

fn good_key(good: &str) -> String {
    format!("good {good}")
}

/// For a desk that opens on a good: the key of its row, and what the list says without that row.
#[must_use]
pub fn row_of_good(good: &str) -> (String, String) {
    let missing = format!("No house here has a price for {}.", good.replace('_', " "));
    (good_key(good), missing)
}

/// Whether its time has passed. The server drops an order then and closes a listing, and says so only
/// when it is asked.
fn is_over(row: &Value, now: i64) -> bool {
    row["expires_utc"].as_i64().is_some_and(|end| end <= now)
}

/// The server takes what is due every half minute, so the answer is new one minute after the date.
const CHARGE_TAKEN_SECS: i64 = 60;

/// When the last charge was taken or missed that fell due after the answer: no hint says that one which
/// repeats was. The twins are `nextCharge` in `tradeFeeds.ts` and Unity's `NextTimeIn`.
fn last_charge(view: &SectionView, now: i64) -> Option<i64> {
    let SectionView::Data(section) = view else {
        return None;
    };
    let read = section.frame()["now_utc"].as_i64()?;
    let taken = rows_of(section.data()).filter_map(|debt| {
        let (from, rate) = match debt["due"]["clock"].as_str()? {
            "ic" => (
                section.frame()["now_ic"].as_i64()?,
                ic_rate(section.frame()),
            ),
            "utc" => (read, 1),
            _ => return None,
        };
        let left = debt["due"]["at"].as_i64()?.saturating_sub(from);
        let passes = left.div_euclid(rate).saturating_add(CHARGE_TAKEN_SECS);
        Some(read.saturating_add(passes))
    });
    taken.filter(|at| *at > read && *at <= now).max()
}

/// An amount that comes without its text: "none" when there is none.
fn money(row: &Value, key: &str) -> String {
    match row[key].as_i64() {
        Some(minor) => format_minor_credits(minor),
        None => word(row, key),
    }
}

/// How long until the moment in `row[key]`, or "now".
fn left(row: &Value, key: &str, now: i64) -> String {
    match row[key].as_i64() {
        Some(at) if at > now => format!("in {}", span_words(at - now)),
        Some(_) => "now".to_owned(),
        None => word(row, key),
    }
}

/// `20 × structural alloy stock, grade 4`, or the ship or facility that is for sale.
fn wares(row: &Value) -> String {
    if row["object_name"].is_string() {
        return word(row, "object_name");
    }
    format!(
        "{} × {}{}",
        word(row, "quantity"),
        word(row, "good_label"),
        grade(row)
    )
}

fn grade(row: &Value) -> String {
    let grade = row["grade"].as_u64();
    grade.map_or_else(String::new, |grade| format!(", grade {grade}"))
}

/// The heading of a list of a port. What is held may still be that of the last port, so it names its own.
fn at_port(what: &str, view: &SectionView) -> String {
    let port = match view {
        SectionView::Data(section) => section.frame()["port_name"].as_str(),
        _ => None,
    };
    port.map_or_else(
        || format!("{what} here"),
        |port| format!("{what} at {}", clean(port)),
    )
}

/// What the lists of the port's own goods say when they have no row.
fn no_goods(section: &Section, here: &'static str) -> &'static str {
    if section.frame()["port"].is_null() {
        NO_MARKET
    } else {
        here
    }
}

// ---- The port's prices ---------------------------------------------------------------------------

/// The prices of the port's houses. **The latest price is what they post now**, and "none" when nobody
/// has that side on the board, whatever a past week had.
fn history(view: &SectionView) -> Vec<DeskLine<'_>> {
    let title = at_port("House prices by IC week", view);
    section_rows(title, view, |section| {
        let empty = no_goods(section, "No price history is kept here yet.");
        list_rows(section.data(), empty, |good| {
            let side = |latest: &str, week: &str| {
                let weeks = good["periods"].as_array().into_iter().flatten();
                let mut prices: Vec<i64> = weeks.filter_map(|w| w[week].as_i64()).collect();
                let line = prices.split_off(prices.len().saturating_sub(WEEKS));
                format!(
                    "{} {}",
                    column(&money(good, latest), 11),
                    column(&render_sparkline(&line), WEEKS)
                )
            };
            Some(FeedRow {
                key: good_key(&word(good, "good")),
                label: format!(
                    "{} Ask {} Bid {}",
                    column(&word(good, "good_label"), 32),
                    side("latest_ask_minor", "ask_minor"),
                    side("latest_bid_minor", "bid_minor"),
                ),
                title: word(good, "good_label"),
                act: RowAct::Read,
                detail: Box::new(move || weeks(good, section.frame())),
            })
        })
    })
}

/// The weeks of a good, the newest first, as `+market/history` prints them.
fn weeks(good: &Value, header: &Value) -> Vec<Line<'static>> {
    let mut lines = vec![Line::raw(format!(
        "On the board now: ask {}, bid {}",
        money(good, "latest_ask_minor"),
        money(good, "latest_bid_minor"),
    ))];
    let Some(periods) = good["periods"].as_array() else {
        lines.push(note(UNKNOWN));
        return lines;
    };
    let length = header["history_period_ic_secs"].as_i64().filter(|l| *l > 0);
    let week_of = |moment: &Value| Some(moment.as_i64()?.div_euclid(length?));
    let this = week_of(&header["now_ic"]);
    lines.extend(periods.iter().rev().map(|period| {
        let when = match this.zip(week_of(&period["start_ic"])) {
            None => UNKNOWN.to_owned(),
            Some((this, week)) => match this.saturating_sub(week) {
                n if n <= 0 => "this IC week".to_owned(),
                1 => "last IC week".to_owned(),
                n => format!("{n} IC weeks ago"),
            },
        };
        let (ask, bid) = (money(period, "ask_minor"), money(period, "bid_minor"));
        Line::raw(format!("{when}: ask {ask}, bid {bid}"))
    }));
    lines
}

/// The order book of the port. A private offer is not in it.
fn depth(view: &SectionView) -> Vec<DeskLine<'_>> {
    section_rows(at_port("Public depth", view), view, |section| {
        let empty = no_goods(section, "Nobody offers or wants anything here now.");
        let window = section.data()["window_utc_secs"].as_i64();
        let window = window.map_or_else(|| UNKNOWN.to_owned(), span_words);
        list_rows(section.data(), empty, move |good| {
            let window = window.clone();
            Some(FeedRow {
                key: good_key(&word(good, "good")),
                label: format!(
                    "{} Ask {} Bid {} Last trade {}",
                    column(&word(good, "good_label"), 32),
                    column(&money(good, "best_ask_minor"), 14),
                    column(&money(good, "best_bid_minor"), 14),
                    money(good, "last_trade_minor"),
                ),
                title: word(good, "good_label"),
                act: RowAct::Read,
                detail: Box::new(move || book(good, &window)),
            })
        })
    })
}

fn book(good: &Value, window: &str) -> Vec<Line<'static>> {
    let mut lines = vec![Line::raw(format!(
        "Last trade: {}   Band: {}..{}   Volume ({window}): {}",
        money(good, "last_trade_minor"),
        money(good, "band_low_minor"),
        money(good, "band_high_minor"),
        money(good, "traded_minor"),
    ))];
    let mut side = |title: &str, key: &str, row: &dyn Fn(&Value) -> String| {
        let list = &good[key];
        lines.push(note(title));
        if !list["rows"].is_array() {
            lines.push(Line::raw(format!("  {UNKNOWN}")));
        } else if rows_of(list).next().is_none() {
            lines.push(Line::raw("  none"));
        }
        lines.extend(rows_of(list).map(|r| Line::raw(format!("  {}", row(r)))));
        lines.extend(cut_note(list));
    };
    side("Asks", "asks", &|row| {
        format!(
            "{} × {}{} (cumulative {})",
            word(row, "price_text"),
            word(row, "qty"),
            grade(row),
            word(row, "cumulative_qty"),
        )
    });
    side("Sold only whole", "whole_lots", &|row| {
        let price = word(row, "price_text");
        format!("{price} × {}{}", word(row, "qty"), grade(row))
    });
    side("Bids", "bids", &|row| {
        let mut line = format!(
            "{} × {} (cumulative {})",
            word(row, "price_text"),
            word(row, "funded_qty"),
            word(row, "cumulative_qty"),
        );
        // What the buyers ask for beyond what they can pay for now.
        if row["unfunded_qty"] != 0 {
            line.push_str(&format!(", {} more unfunded", word(row, "unfunded_qty")));
        }
        // The port takes a part of some sales.
        if row["net_unit_minor"] != row["unit_price_minor"] {
            line.push_str(&format!(", {} to the seller", money(row, "net_unit_minor")));
        }
        line
    });
    lines
}

// ---- The player's own ----------------------------------------------------------------------------

/// The listings and bids of the player, and of the organizations they act for, at every port.
fn listings(view: &SectionView, now: i64) -> Vec<DeskLine<'_>> {
    section_rows("Your listings", view, |section| {
        let list = section.data();
        let mut lines = list_rows(list, "You have nothing listed.", |row| {
            let id = word(row, "id");
            let side = match row["side"].as_str() {
                Some("ask") => "for sale".to_owned(),
                Some("bid") => "wanted".to_owned(),
                _ => word(row, "side"),
            };
            let state = match row["is_open"].as_bool() {
                Some(true) if is_over(row, now) => "closed".to_owned(),
                Some(true) => format!("ends {}", left(row, "expires_utc", now)),
                Some(false) => "closed".to_owned(),
                None => UNKNOWN.to_owned(),
            };
            let owner = row["organization_name"].as_str();
            let owner = owner.map(|_| format!(", as {}", word(row, "organization_name")));
            let withdraw = |id: u64| RowAct::Send {
                gate: Gate::of(row, "can_withdraw"),
                act: "Withdraw".to_owned(),
                command: format!("+market/withdraw {id}"),
                terms: String::new(),
            };
            Some(FeedRow {
                key: format!("listing {id}"),
                label: format!(
                    "{} {} {} {} {} {state}{}",
                    column(&format!("#{id}"), 8),
                    column(&side, 8),
                    column(&wares(row), 36),
                    column(&word(row, "price_text"), 14),
                    column(&word(row, "port_name"), 18),
                    owner.unwrap_or_default(),
                ),
                title: format!("Listing #{id}"),
                act: row["id"].as_u64().map_or(RowAct::Read, withdraw),
                detail: Box::new(move || {
                    let mut lines = vec![Line::raw(format!(
                        "{} at {} each",
                        wares(row),
                        word(row, "price_text")
                    ))];
                    if row["organization_name"].is_string() {
                        let owner = word(row, "organization_name");
                        lines.push(Line::raw(format!("Listed for: {owner}")));
                    }
                    if !row["private_to"].is_null() {
                        let who = match row.get("private_to") {
                            Some(who) => word(who, "name"),
                            None => UNKNOWN.to_owned(),
                        };
                        lines.push(Line::raw(format!("Offered only to: {who}")));
                    }
                    if row["can_withdraw"] == true {
                        let fee = "Withdrawing ends the listing and forfeits its fee.";
                        lines.push(note(fee));
                    }
                    lines
                }),
            })
        });
        lines.push(DeskLine::Note(note(&format!(
            "You hold {} of the {} listings a seller may.",
            word(list, "open_listing_count"),
            word(list, "max_listings"),
        ))));
        lines
    })
}

/// What the player buys: an order whose price still stands, one that is paid and whose goods are on
/// their way, and one that is done.
fn orders(view: &SectionView, now: i64) -> Vec<DeskLine<'_>> {
    section_rows("Your orders", view, |section| {
        list_rows(section.data(), "You have no orders.", |row| {
            let id = word(row, "id");
            let total = word(row, "total_text");
            let state = match row["state"].as_str() {
                Some("open") if is_over(row, now) => "run out".to_owned(),
                Some("open") => format!("open, ends {}", left(row, "expires_utc", now)),
                Some("paid") => "paid, the goods are on their way".to_owned(),
                _ => word(row, "state"),
            };
            // Its price can be taken up while the order is open, and at no other time.
            let accept = |id: u64| RowAct::Send {
                gate: match row.get("total_text") {
                    Some(_) if is_over(row, now) => {
                        Gate::Shut("This price has run out. Ask for a new one.".to_owned())
                    }
                    Some(_) => Gate::Open,
                    None => Gate::Shut("The server did not say how much it is.".to_owned()),
                },
                act: format!("Accept for {total}"),
                command: format!("+market/accept {id}"),
                terms: String::new(),
            };
            let act = row["id"].as_u64().filter(|_| row["state"] == "open");
            Some(FeedRow {
                key: format!("order {id}"),
                label: format!(
                    "{} {} {} {} {state}",
                    column(&format!("#{id}"), 8),
                    column(&wares(row), 36),
                    column(&total, 14),
                    column(&word(row, "port_name"), 18),
                ),
                title: format!("Order #{id}"),
                act: act.map_or(RowAct::Read, accept),
                detail: Box::new(move || {
                    let (wares, each) = (wares(row), word(row, "price_text"));
                    let mut lines = vec![Line::raw(format!("{wares} at {each} each: {total}"))];
                    if !row["contract_id"].is_null() {
                        let contract = word(row, "contract_id");
                        lines.push(Line::raw(format!("Contract #{contract}")));
                    }
                    if let Some(at) = row["settled_utc"].as_i64() {
                        let ago = span_words(now.saturating_sub(at));
                        lines.push(Line::raw(format!("Settled {ago} ago")));
                    }
                    lines
                }),
            })
        })
    })
}

/// What the player sold into a bid and whose goods are still to be handed over. The twins are `mySales` in
/// `tradeFeeds.ts` and Unity's `SalesOf`.
fn sales(view: &SectionView) -> Vec<DeskLine<'_>> {
    section_rows("Sales that wait for their goods", view, |section| {
        list_rows(
            section.data(),
            "No sale of yours waits for its goods.",
            |row| {
                let id = word(row, "id");
                // The command is on the list of the acts, since it pays for a quote. So this one asks again too.
                let ask = |command: &str| RowAct::Told {
                    gate: Gate::of(row, "can_ask_again"),
                    act: format!("Ask again for the hand-over of sale #{id}. It pays nothing"),
                    command: command.to_owned(),
                };
                let total = word(row, "total_text");
                Some(FeedRow {
                    key: format!("sale {id}"),
                    label: format!(
                        "{} {} {} {}",
                        column(&format!("#{id}"), 8),
                        column(&wares(row), 36),
                        column(&total, 14),
                        word(row, "port_name"),
                    ),
                    title: format!("Sale #{id}"),
                    act: row["ask_again_command"].as_str().map_or(RowAct::Read, ask),
                    detail: Box::new(move || {
                        let (wares, each) = (wares(row), word(row, "price_text"));
                        vec![Line::raw(format!("{wares} at {each} each: {total}"))]
                    }),
                })
            },
        )
    })
}

/// The account that pays for everything the player buys.
fn credit(view: &SectionView) -> Vec<DeskLine<'_>> {
    section_rows("Credit Line", view, |section| {
        let account = section.data();
        vec![DeskLine::Note(Line::raw(format!(
            "{} (#{}): {} to spend, {} held, {} in all — {}",
            word(account, "name"),
            word(account, "id"),
            word(account, "available_text"),
            word(account, "held_text"),
            word(account, "posted_text"),
            word(account, "status"),
        )))]
    })
}

/// What the player owes. The World Affairs desk has these rows too, above its tickets, and draws them.
fn debts(feeds: DeskFeeds<'_>) -> Vec<DeskLine<'_>> {
    let mut lines = WorldDeskTab::Compliance.lines(feeds, None).into_iter();
    let title = lines.next();
    let rows = lines.take_while(|line| !matches!(line, DeskLine::Heading(_)));
    title.into_iter().chain(rows).collect()
}

#[cfg(test)]
mod tests;
