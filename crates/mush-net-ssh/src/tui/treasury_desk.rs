//! **The Treasury desk** (doc 53 unit CL.39), which the Co-op tab of the port drawer opens (`s`): the
//! player's charter, what the Co-op offers and the prospecting license, then the accounts, the payments
//! that wait for a signature, the money that is set aside, the debts, the contracts and the lots.
//!
//! Every row is from `port.finance` or `port.operations`, and the desk sends a command only for an act of
//! the player. The twins are the web's `treasury.ts` and Unity's `TacSimTreasury.cs`, and all three say the
//! same words.

use ratatui::style::Color;
use serde_json::Value;

use super::desk::{
    DeskAction, DeskFeeds, DeskLine, DeskState, DeskTab, FeedRow, RowAct, UNKNOWN, column,
    grouped_rows, note, prose, rows_of, section_rows, span_words, word,
};
use super::exchange_desk::FINANCE_FEED;
use super::port_feeds::{Gate, Params, PortSections, SectionView};
use super::void_offer::IC_RATE;

mod coop;
mod lots;
mod papers;

pub(super) use coop::{charter_words, offer_lines, sign_on};

/// The Treasury desk.
pub type TreasuryDeskState = DeskState<TreasuryTab>;

const OPERATIONS_FEED: &str = "port.operations";
/// The server looks for what has run out every half minute, so the answer is new one minute after.
const PASSED_SECS: i64 = 60;

/// A tab of the Treasury desk.
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub enum TreasuryTab {
    #[default]
    Coop,
    Accounts,
    Approvals,
    Holds,
    Debts,
    Contracts,
    Lots,
}

impl TreasuryTab {
    const fn sections(self) -> &'static [&'static str] {
        match self {
            Self::Coop => &["coop", "coop_offer"],
            Self::Accounts => &["accounts"],
            Self::Approvals => &["approvals"],
            // A hold is taken into one of the accounts.
            Self::Holds => &["holds", "accounts"],
            Self::Debts => &["obligations"],
            Self::Contracts => &["contracts"],
            Self::Lots => &["lots"],
        }
    }

    /// The title of a list, and what it says when it has no row.
    const fn words(self) -> (&'static str, &'static str) {
        match self {
            Self::Coop => ("Your Charter", ""),
            Self::Accounts => ("Accounts", "You have no account."),
            Self::Approvals => ("Approvals", "No payment waits for your signature."),
            Self::Holds => ("Money Set Aside", "No money is set aside."),
            Self::Debts => ("Debts", "Nobody owes anything here."),
            Self::Contracts => ("Contracts", "You have no contract."),
            Self::Lots => ("Lots in Your Vaults", "No lot lies in your vaults."),
        }
    }
}

impl DeskTab for TreasuryTab {
    const ALL: &'static [Self] = &[
        Self::Coop,
        Self::Accounts,
        Self::Approvals,
        Self::Holds,
        Self::Debts,
        Self::Contracts,
        Self::Lots,
    ];
    const DESK: &'static str = "Treasury";
    const COLOR: Color = Color::Yellow;
    const ANSWERS: &'static str = "Answers";

    fn label(self) -> &'static str {
        match self {
            Self::Coop => "Co-op",
            Self::Holds => "Set Aside",
            Self::Lots => "Lots",
            _ => self.words().0,
        }
    }

    fn refresh_queries(self) -> &'static [&'static str] {
        &[]
    }

    fn actions(self) -> &'static [DeskAction] {
        &[]
    }

    fn shows(self, _opened: Option<&str>) -> Vec<PortSections> {
        let mut shown = vec![PortSections::new(FINANCE_FEED, self.sections())];
        if self == Self::Coop {
            shown.push(PortSections::new(OPERATIONS_FEED, &["license"]));
        }
        shown
    }

    fn lines<'a>(self, feeds: DeskFeeds<'a>, _opened: Option<&str>) -> Vec<DeskLine<'a>> {
        if self == Self::Coop {
            return coop::lines(feeds);
        }
        let (title, empty) = self.words();
        let first = self.sections().first().copied().unwrap_or_default();
        section_rows(title, view(feeds, FINANCE_FEED, first), |section| {
            let (list, frame) = (section.data(), section.frame());
            let accounts = match view(feeds, FINANCE_FEED, "accounts") {
                SectionView::Data(accounts) => Some(accounts.data()),
                _ => None,
            };
            let clock = Clock::new(frame, feeds.now);
            grouped_rows(list, empty, |row| match self {
                Self::Accounts => papers::account(row),
                Self::Approvals => papers::approval(row, clock),
                Self::Holds => papers::hold(row, clock, accounts),
                Self::Debts => papers::debt(row, clock),
                Self::Contracts => papers::contract(row, clock),
                Self::Coop | Self::Lots => lots::lot(row, list),
            })
        })
    }

    fn ran_out(self, feeds: DeskFeeds<'_>) -> Option<i64> {
        let finance = self.sections().iter().map(|s| (FINANCE_FEED, *s));
        let license = (self == Self::Coop).then_some((OPERATIONS_FEED, "license"));
        finance
            .chain(license)
            .filter_map(|(feed, section)| last_passed(view(feeds, feed, section), feeds.now))
            .max()
    }
}

fn view<'a>(feeds: DeskFeeds<'a>, feed: &str, section: &str) -> &'a SectionView {
    feeds.port.view(feed, section, &Params::new())
}

/// The two clocks of an answer, as they stand now.
#[derive(Clone, Copy)]
struct Clock {
    utc: Option<i64>,
    ic: Option<i64>,
}

impl Clock {
    fn new(frame: &Value, now: i64) -> Clock {
        let read = frame["now_utc"].as_i64();
        let since = read.map_or(0, |read| now.saturating_sub(read).max(0));
        let ic = frame["now_ic"].as_i64();
        Clock {
            utc: read.map(|read| read.saturating_add(since)),
            ic: ic.map(|ic| ic.saturating_add(since.saturating_mul(IC_RATE))),
        }
    }

    /// When a moment comes, on the clock that it is on.
    fn when(self, clock: Option<&str>, at: &Value) -> String {
        let (now, by) = match clock {
            Some("manual") => return "when the one who is owed says so".to_owned(),
            Some("ic") => (self.ic, " (IC)"),
            Some("utc") => (self.utc, ""),
            _ => (None, ""),
        };
        match at.as_i64().zip(now) {
            None => format!("at an {UNKNOWN} time"),
            Some((at, now)) if at <= now => "now".to_owned(),
            Some((at, now)) => format!("in {}{by}", span_words(at.saturating_sub(now))),
        }
    }

    fn deadline(self, deadline: &Value) -> String {
        self.when(deadline["clock"].as_str(), &deadline["at"])
    }
}

/// The last time in these rows that has passed since the answer was made: no hint tells of one.
fn last_passed(view: &SectionView, now: i64) -> Option<i64> {
    let SectionView::Data(section) = view else {
        return None;
    };
    let (held, frame) = (section.data(), section.frame());
    let read = frame["now_utc"].as_i64()?;
    let passes = |clock: Option<&str>, at: &Value| {
        let (from, rate) = match clock? {
            "ic" => (frame["now_ic"].as_i64()?, IC_RATE),
            "utc" => (read, 1),
            _ => return None,
        };
        let left = at.as_i64()?.saturating_sub(from);
        let left = Some(left).filter(|left| *left > 0)?.div_euclid(rate);
        Some(read.saturating_add(left).saturating_add(PASSED_SECS))
    };
    let of_row = |row: &Value| {
        let deadlines = ["due", "expires", "deadline"].iter().map(|key| &row[*key]);
        let deadlines = deadlines.map(|d| passes(d["clock"].as_str(), &d["at"]));
        [
            passes(Some("utc"), &row["expires_utc"]),
            passes(Some("ic"), &row["expires_ic"]),
            passes(Some("ic"), &row["lapses_ic"]),
        ]
        .into_iter()
        .chain(deadlines)
        .flatten()
        .filter(|at| *at <= now)
        .max()
    };
    if held["rows"].is_array() {
        rows_of(held).filter_map(of_row).max()
    } else {
        of_row(held)
    }
}

// ---- Words -----------------------------------------------------------------------------------------

/// A field in one line, with `none` for a value that the server sent as `null`.
fn said(row: &Value, key: &str, none: &str) -> String {
    match row.get(key) {
        Some(Value::Null) => none.to_owned(),
        _ => word(row, key),
    }
}

fn is_null(row: &Value, key: &str) -> bool {
    row.get(key).is_some_and(Value::is_null)
}

/// `mine` for the reader's own, and `of` with the name of an organization that they act for.
fn whose(row: &Value, mine: &str, of: impl Fn(&str) -> String) -> String {
    match row["is_personal"].as_bool() {
        Some(true) => mine.to_owned(),
        Some(false) => {
            let hidden = "an organization that is hidden from you";
            of(&said(row, "organization_name", hidden))
        }
        None => of(UNKNOWN),
    }
}

/// Someone or something that a row names.
fn party(who: &Value) -> String {
    let id = word(who, "id");
    match who["kind"].as_str() {
        Some("account") if who["name"].is_string() => {
            format!("{} (account #{id})", word(who, "name"))
        }
        Some("account") if is_null(who, "id") => "an account that you may not look at".to_owned(),
        Some("account") => format!("account #{id}"),
        Some("contract") if is_null(who, "id") => "a contract that you may not read".to_owned(),
        Some("contract") => format!("contract #{id} \"{}\"", word(who, "name")),
        _ => said(who, "name", "somebody who is not named to you"),
    }
}

fn capital(words: &str) -> String {
    let mut chars = words.chars();
    let first = chars.next().into_iter().flat_map(char::to_uppercase);
    first.chain(chars).collect()
}

// ---- Rows ------------------------------------------------------------------------------------------

/// One act of a row: what its line says, and what Enter does.
struct Act {
    label: String,
    does: RowAct,
}

/// An act that spends or ends something. **Nobody agrees to what they were not told** (Q-53-7), so it is
/// off unless `complete` says that the server gave every figure of `names`.
fn act(
    label: impl Into<String>,
    gate: Gate,
    command: Option<String>,
    names: impl Into<String>,
    complete: bool,
) -> Option<Act> {
    let shut = |why: &str| Gate::Shut(why.to_owned());
    let (gate, command) = match (gate, command) {
        (Gate::NotOffered, _) => return None,
        (Gate::Open, None) => (
            shut("The server did not say which one it is."),
            String::new(),
        ),
        (Gate::Open, Some(_)) if !complete => (
            shut("The server did not say all of its terms."),
            String::new(),
        ),
        (gate, command) => (gate, command.unwrap_or_default()),
    };
    let (label, names) = (label.into(), names.into());
    // The reason stands after what the button is called on the other clients.
    let named = matches!(gate, Gate::Open).then_some(names);
    let does = RowAct::Send {
        gate,
        act: named.unwrap_or_else(|| label.clone()),
        command,
    };
    Some(Act { label, does })
}

/// A row of a list with all that it says, and below it a line for each act on it.
fn card<'a>(
    key: &str,
    title: String,
    lines: Vec<String>,
    acts: impl IntoIterator<Item = Act>,
) -> Vec<DeskLine<'a>> {
    let row = |key: String, label: String, act: RowAct| {
        let lines = lines.clone();
        DeskLine::Row(FeedRow {
            key,
            label,
            title: title.clone(),
            act,
            detail: Box::new(move || lines.iter().flat_map(|line| prose(line)).collect()),
        })
    };
    let head = row(key.to_owned(), column(&title, 110), RowAct::Read);
    let acts = acts.into_iter().map(|of| {
        let off = match &of.does {
            RowAct::Send {
                gate: Gate::Shut(_),
                ..
            } => " (off)",
            _ => "",
        };
        row(
            format!("{key} {}", of.label),
            format!("    {}{off}", of.label),
            of.does,
        )
    });
    std::iter::once(head).chain(acts).collect()
}

/// The number of a row as a command takes it.
fn number(row: &Value) -> Option<u64> {
    row["id"].as_u64()
}

#[cfg(test)]
mod tests;
