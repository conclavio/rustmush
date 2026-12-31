//! The charter, what the Co-op offers, and the prospecting license.

use super::*;

const NO_CHARTER: &str = "You hold no charter.";
const NO_OFFER: &str = "The Co-op has no program here.";
const DAY: i64 = 86_400;

pub(super) fn lines(feeds: DeskFeeds<'_>) -> Vec<DeskLine<'_>> {
    let mut lines = one("Your Charter", feeds, "coop", NO_CHARTER, charter);
    lines.extend(one("The Co-op", feeds, "coop_offer", NO_OFFER, offer));
    let license = view(feeds, OPERATIONS_FEED, "license");
    lines.extend(section_rows("Prospecting License", license, |section| {
        license_card(section.data())
    }));
    lines
}

/// A section that is one row, and `none` where it is not for the player.
fn one<'a>(
    title: &'static str,
    feeds: DeskFeeds<'a>,
    section: &str,
    none: &str,
    card: fn(&'a Value) -> Vec<DeskLine<'a>>,
) -> Vec<DeskLine<'a>> {
    match view(feeds, FINANCE_FEED, section) {
        SectionView::NotHere => vec![DeskLine::Heading(title.into()), DeskLine::Note(note(none))],
        view => section_rows(title, view, |section| card(section.data())),
    }
}

/// `in force`, or what else became of the charter.
pub fn charter_words(row: &Value) -> &'static str {
    match row["status"].as_str() {
        Some("active") => match row["in_force"].as_bool() {
            Some(true) => "in force",
            Some(false) => "not in force",
            None => UNKNOWN,
        },
        Some("buyout_pending") => "the buyout is being entered",
        Some("graduated") => match row["title_is_own"].as_bool() {
            Some(true) => "bought out, and the ship is yours",
            Some(false) => "bought out, and the ship is not yours any more",
            None => "bought out",
        },
        Some("revoked") => "ended",
        _ => UNKNOWN,
    }
}

fn charter(row: &Value) -> Vec<DeskLine<'_>> {
    if row["record_unreadable"] == true {
        let title = "Your charter cannot be read.".to_owned();
        return card("charter", title, Vec::new(), None);
    }
    let (ship, buyout) = (word(row, "hull_name"), word(row, "buyout_text"));
    let left = &row["release_forfeits"];
    let unread = "an amount that cannot be read";
    let stores = format!(
        "{} t of reaction mass and {} crew-days of stores",
        said(left, "reaction_mass_t", unread),
        said(left, "crew_days", unread),
    );
    let mut lines = vec![
        format!(
            "The Co-op takes {} of the trading margin. The buyout is {buyout}.",
            word(row, "share_words"),
        ),
        format!(
            "Sales: {}, with a margin of {}. The Co-op has had {} of it.",
            word(row, "sales"),
            word(row, "margin_text"),
            word(row, "shares_text"),
        ),
    ];
    if row["buyout_gap_minor"] == 0 {
        lines.push("You have enough for the buyout.".to_owned());
    } else if !is_null(row, "buyout_gap_minor") {
        let gap = word(row, "buyout_gap_text");
        lines.push(format!("You still have to save {gap}."));
    } else if row["in_force"] == true {
        lines.push("What you still have to save cannot be read.".to_owned());
    }
    if !is_null(row, "release_forfeits") {
        lines.push(format!("Handing her back leaves aboard: {stores}."));
    }
    let known = row["hull_name"].is_string()
        && left["reaction_mass_t"].is_number()
        && left["crew_days"].is_number();
    let acts = [
        act(
            "Buy Her Out",
            Gate::of(row, "can_buy_out"),
            Some("+coop/buyout".to_owned()),
            format!("Pay {buyout} and take the ship's title"),
            row["buyout_text"].is_string(),
        ),
        act(
            "Hand Her Back",
            Gate::of(row, "can_release"),
            Some("+coop/release".to_owned()),
            format!("Give up the {ship}, with {stores}"),
            known,
        ),
    ];
    let title = format!("{ship} ({}) — {}", word(row, "mark"), charter_words(row));
    card("charter", title, lines, acts.into_iter().flatten())
}

/// How long a ship may lie idle.
fn idle(row: &Value) -> String {
    let secs = row["dormancy_utc_secs"].as_i64();
    secs.map_or_else(|| UNKNOWN.to_owned(), span_words)
}

/// What the Co-op offers to one who signs now.
pub fn offer_lines(row: &Value) -> Vec<String> {
    let stake = word(row, "stake_text");
    let pays = match row.get("pays_stake") {
        Some(Value::Bool(true)) => format!("It pays you a stake of {stake}."),
        Some(Value::Bool(false)) => {
            format!("It pays an account its stake of {stake} once, and yours has had it.")
        }
        Some(Value::Null) => {
            format!("Its stake is {stake}. Whether it pays it to you cannot be read.")
        }
        _ => format!("Its stake is {stake}. Whether it pays it to you is {UNKNOWN}."),
    };
    let next = if is_null(row, "ship_class") {
        String::new()
    } else {
        let hold = row["cargo_limit_kg"].as_u64();
        let hold = hold.map_or_else(|| UNKNOWN.to_owned(), |kg| format!("{} t", kg / 1_000));
        let class = word(row, "ship_class");
        format!(" The next one is a {class} with a hold of {hold}.")
    };
    vec![
        pays,
        format!(
            "It takes {} of the trading margin until you buy the ship out for {}.",
            word(row, "share_words"),
            word(row, "buyout_text"),
        ),
        format!(
            "Free ships: {} of {}.{next}",
            word(row, "free_ship_count"),
            word(row, "ship_count"),
        ),
        format!(
            "A charter ends after {} without a departure, and the Co-op takes the ship back.",
            idle(row),
        ),
        format!(
            "One signs at the {} in {}.",
            word(row, "office_name"),
            word(row, "port_name"),
        ),
    ]
}

/// Signing on with a ship of this name: the command with what it binds the player to, or why not.
pub fn sign_on(row: &Value, name: &str) -> Result<(String, String), String> {
    let name = name.trim();
    if let Gate::Shut(why) = Gate::of(row, "can_enroll") {
        return Err(why);
    }
    if name.is_empty() {
        return Err("Give the ship a name first.".to_owned());
    }
    let known = row["share_words"].is_string()
        && row["buyout_text"].is_string()
        && row["dormancy_utc_secs"].is_number();
    if !known {
        return Err("The server did not say all of its terms.".to_owned());
    }
    let terms = format!(
        "Sign on with the {name}: the Co-op takes {} of the trading margin, the buyout is {}, and it takes \
         the ship back after {} without a departure",
        word(row, "share_words"),
        word(row, "buyout_text"),
        idle(row),
    );
    Ok((format!("+coop/enroll {name}"), terms))
}

/// The name of the ship is typed in the drawer, so this row only says what the Co-op offers.
fn offer(row: &Value) -> Vec<DeskLine<'_>> {
    let mut lines = offer_lines(row);
    lines.push(match Gate::of(row, "can_enroll") {
        Gate::Shut(why) => format!("Sign On: {why}"),
        _ => "Sign on from the Co-op tab of the drawer, where the ship gets her name.".to_owned(),
    });
    let title = "What the Co-op offers".to_owned();
    card("offer", title, lines, None)
}

fn license_words(row: &Value) -> String {
    let days = row["remaining_ic_secs"].as_i64().map(|secs| secs / DAY);
    let days = days.map_or_else(|| UNKNOWN.to_owned(), |days| days.to_string());
    match row["status"].as_str() {
        _ if row["record_unreadable"] == true => "cannot be read".to_owned(),
        Some("in_force") => format!("in force, {days} IC days left"),
        Some("grace") => format!("it has ended, and its grace has {days} IC days left"),
        Some("unlicensed") => "none".to_owned(),
        Some(status @ ("lapsed" | "suspended")) => status.to_owned(),
        Some("other_character") => "held by another character of your account".to_owned(),
        _ => UNKNOWN.to_owned(),
    }
}

fn license_card(row: &Value) -> Vec<DeskLine<'_>> {
    let (fee, term) = (word(row, "fee_text"), word(row, "term_ic_days"));
    let more = matches!(row["status"].as_str(), Some("in_force" | "grace"));
    let buy = act(
        if more {
            "Extend License"
        } else {
            "Buy License"
        },
        Gate::of(row, "can_buy"),
        Some("+license/buy go".to_owned()),
        format!("Pay {fee} for {term} IC days of the prospecting license"),
        row["fee_text"].is_string() && row["term_ic_days"].is_number(),
    );
    let grace = word(row, "grace_ic_days");
    let costs = format!(
        "It costs {fee} for {term} IC days, and has a grace of {grace} IC days after them."
    );
    let title = format!("Prospecting license: {}", license_words(row));
    card("license", title, vec![costs], buy)
}
