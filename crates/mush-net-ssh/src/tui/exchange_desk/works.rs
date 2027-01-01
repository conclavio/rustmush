//! **The works and the yard** (doc 53 unit CL.36): what `facilities`, `orders` and `recipes` of
//! `port.industry` say, and what the player may do there, as `docs/interface/08-panel-feeds.md` describes
//! it. The twins are `worksDesk.ts` on the web and Unity's `TacSimWorksDesk`. All three make the same rows
//! with the same words, and `web/src/lib/fixtures/works_desk_words.json` holds them to that. The rules are
//! those of [`super::bay`].
//!
//! Enter on a recipe shows what an order of it takes, with its price, and the player books it there. An
//! order for an organization takes the command in the box.

use super::super::desk::UNKNOWN_LIST;
use super::bay::{
    BayAct, BayLine, INDUSTRY_FEED, act_line, deed, draw, ic_time, is_null, line, list_of, price,
    priced, said,
};
use super::*;

/// The most finished orders that the desk shows.
const FINISHED_SHOWN: usize = 8;
const FRONTS: [&str; 2] = ["works", "yard"];
const DAY: i64 = 86_400;

/// A title and the lines under it.
pub(super) type Group = (String, Vec<BayLine>);

/// An order is closed by the time that the yard hands its hull over.
pub(in crate::tui) fn every_order() -> Params {
    Params::from_iter([("include_closed".to_owned(), Value::from(true))])
}

/// The one recipe with what so many runs of it take.
fn of_recipe(recipe: &str, quantity: u64) -> Params {
    Params::from_iter([
        ("recipe".to_owned(), Value::from(recipe)),
        ("quantity".to_owned(), Value::from(quantity)),
    ])
}

/// The recipe and the runs in the name of an opened row, such as `metals 3`.
fn opened_recipe(opened: Option<&str>) -> Option<(&str, u64)> {
    let (recipe, quantity) = opened?.rsplit_once(' ')?;
    Some((recipe, quantity.parse().ok()?))
}

pub(super) fn shows(opened: Option<&str>) -> Vec<PortSections> {
    let mut shown = vec![
        PortSections {
            params: every_order(),
            ..PortSections::new(INDUSTRY_FEED, &["orders"])
        },
        PortSections::new(INDUSTRY_FEED, &["facilities", "recipes"]),
    ];
    shown.extend(
        opened_recipe(opened).map(|(recipe, quantity)| PortSections {
            params: of_recipe(recipe, quantity),
            ..PortSections::new(INDUSTRY_FEED, &["recipes"])
        }),
    );
    shown
}

pub(super) fn lines<'a>(feeds: DeskFeeds<'a>, opened: Option<&str>) -> Vec<DeskLine<'a>> {
    let whole = Params::new();
    let (title, fronts) = ("The works and the yard", "facilities");
    let fronts = feeds.port.view(INDUSTRY_FEED, fronts, &whole);
    let mut lines = match fronts {
        SectionView::Data(section) => {
            // What is held may be old, and then it says so.
            let mut lines = section_rows(title, fronts, |_| Vec::new());
            let (_, says) = fronts_desk(section.data(), section.frame());
            lines.extend(
                says.into_iter()
                    .map(|says| DeskLine::Note(Line::raw(says.text))),
            );
            lines
        }
        _ => section_rows(title, fronts, |_| Vec::new()),
    };
    let orders = feeds.port.view(INDUSTRY_FEED, "orders", &every_order());
    lines.extend(match orders {
        SectionView::Data(section) => {
            let mut lines = section_rows("Orders", orders, |_| Vec::new());
            let groups = orders_desk(section.data()).into_iter();
            lines.extend(groups.flat_map(|(title, lines)| draw(title, lines)));
            lines
        }
        _ => section_rows("Orders", orders, |_| Vec::new()),
    });
    let recipes = feeds.port.view(INDUSTRY_FEED, "recipes", &whole);
    lines.extend(section_rows("What is made here", recipes, |section| {
        let mut lines = Vec::new();
        for front in FRONTS {
            let list = &section.data()[front];
            if section.data().get(front).is_none() {
                lines.push(DeskLine::Note(note(UNKNOWN_LIST)));
            }
            for row in rows_of(list) {
                lines.push(DeskLine::Row(recipe_row(front, row)));
                let asked = opened_recipe(opened).filter(|(recipe, _)| row["recipe"] == *recipe);
                if let Some((recipe, quantity)) = asked {
                    lines.extend(takes(feeds, front, row, recipe, quantity));
                }
            }
            lines.extend(cut_note(list).map(DeskLine::Note));
        }
        lines
    }));
    lines
}

fn recipe_row<'a>(front: &str, row: &'a Value) -> FeedRow<'a> {
    let recipe = said(row, "recipe", "");
    let days = ic_time(row["ic_days"].as_i64(), "day");
    // Commands take the recipe by its id, and the catalog names what it makes.
    let makes = row["outputs"].as_array().into_iter().flatten();
    let makes: Vec<String> = makes.map(|good| said(good, "good_label", "")).collect();
    let name = if makes.is_empty() {
        recipe.clone()
    } else {
        makes.join(", ")
    };
    FeedRow {
        key: format!("recipe {recipe}"),
        label: format!(
            "{} at the {front}: fee {}, {days}",
            column(&name, 36),
            price(row, "fee", false)
        ),
        title: format!("{name} ({recipe})"),
        act: RowAct::Open {
            id: format!("{recipe} 1"),
            what: "Show what an order takes",
        },
        detail: Box::new(|| {
            vec![Line::raw(format!(
                "One run takes {} and makes {}.",
                goods(&row["inputs"], "units"),
                goods(&row["outputs"], "units")
            ))]
        }),
    }
}

/// What an order of the opened recipe takes, below its row, and rows that change how many runs it has.
fn takes<'a>(
    feeds: DeskFeeds<'a>,
    front: &str,
    row: &Value,
    recipe: &str,
    quantity: u64,
) -> Vec<DeskLine<'a>> {
    let view = feeds
        .port
        .view(INDUSTRY_FEED, "recipes", &of_recipe(recipe, quantity));
    let SectionView::Data(section) = view else {
        return section_rows(TAKES, view, |_| Vec::new());
    };
    let fronts = feeds.port.view(INDUSTRY_FEED, "facilities", &Params::new());
    let facility = match fronts {
        SectionView::Data(section) => &section.data()[front],
        _ => &Value::Null,
    };
    let asked = list_of(&section.data()[front]).and_then(|rows| rows.first());
    let mut lines = section_lines(view, "r", |_| Vec::new())
        .into_iter()
        .map(DeskLine::Note)
        .collect::<Vec<_>>();
    let (title, group) = quote_desk(asked, front, facility, "");
    lines.extend(draw(title, group));
    let most = row["max_order_qty"].as_u64().unwrap_or(1);
    let runs = [
        ("One run more", quantity.saturating_add(1)),
        ("Ten runs more", quantity.saturating_add(10)),
        ("One run fewer", quantity.saturating_sub(1)),
    ];
    let runs = runs
        .into_iter()
        .filter(|(_, runs)| (1..=most).contains(runs));
    lines.extend(runs.map(|(label, runs)| {
        DeskLine::Row(FeedRow {
            key: label.to_owned(),
            label: label.to_owned(),
            title: format!("{recipe} x{runs}"),
            act: RowAct::Open {
                id: format!("{recipe} {runs}"),
                what: "Show what they take",
            },
            detail: Box::new(Vec::new),
        })
    }));
    let runs = if quantity == 1 {
        String::new()
    } else {
        format!(" {quantity}")
    };
    lines.push(DeskLine::Row(FeedRow {
        key: "for an organization".to_owned(),
        label: "Book it for an organization, by its name".to_owned(),
        title: format!("{recipe} x{quantity}"),
        act: RowAct::Fill {
            gate: Gate::of(facility, "may_order"),
            act: "Write the order",
            line: format!("+{front}/order {recipe}{runs}=org:"),
        },
        detail: Box::new(Vec::new),
    }));
    lines
}

const TAKES: &str = "What an order takes";

fn front_of(row: &Value) -> &'static str {
    if row["front"] == "yard" {
        "yard"
    } else {
        "works"
    }
}

/// `5 of structural alloy stock, 1 of carbon ore`
fn goods(list: &Value, units: &str) -> String {
    list_of(list).map_or_else(|| UNKNOWN.to_owned(), |rows| goods_in(rows.iter(), units))
}

fn goods_in<'a>(rows: impl Iterator<Item = &'a Value>, units: &str) -> String {
    let goods = rows.map(|row| {
        format!(
            "{} of {}",
            said(row, units, ""),
            said(row, "good_label", "")
        )
    });
    goods.collect::<Vec<_>>().join(", ")
}

// ---- The fronts ----------------------------------------------------------------------------------

/// The works and the yard of the port, and how many orders the player may have. `frame` is the whole answer.
fn fronts_desk(facilities: &Value, frame: &Value) -> Group {
    let mut lines = Vec::new();
    for front in FRONTS {
        if is_null(facilities, front) {
            continue;
        }
        let Some(row) = facilities.get(front) else {
            lines.push(line(format!("Whether there is a {front} here is unknown.")));
            continue;
        };
        let kind = if row["is_heavy_yard"] == true {
            ", a heavy yard"
        } else {
            ""
        };
        lines.push(line(format!(
            "The {front}: {}{kind}, {} of {} slots free, booking fee {}.",
            said(row, "name", ""),
            said(row, "free_slots", UNKNOWN),
            said(row, "max_slots", ""),
            price(row, "booking_fee", false),
        )));
        if let Gate::Shut(reason) = Gate::of(row, "may_order") {
            lines.push(line(reason));
        }
    }
    if lines.is_empty() {
        lines.push(line("There is no works and no yard here."));
    }
    lines.push(line(format!(
        "Your open orders: {} of the {} that you may have.",
        said(frame, "open_contract_count", UNKNOWN),
        said(frame, "max_open_contracts", ""),
    )));
    ("The works and the yard".to_owned(), lines)
}

// ---- The player's orders -------------------------------------------------------------------------

/// `Order 169: fittings x1 at the works`
fn order_title(order: &Value) -> String {
    format!(
        "Order {}: {} x{} at the {}",
        said(order, "id", ""),
        said(order, "recipe", ""),
        said(order, "quantity", ""),
        said(order, "front", ""),
    )
}

/// The orders of the player and of the organizations that they act for: one group for each open one.
fn orders_desk(orders: &Value) -> Vec<Group> {
    let yours = || "Your orders".to_owned();
    let Some(rows) = list_of(orders) else {
        return vec![(yours(), vec![line(UNKNOWN_LIST)])];
    };
    let (open, closed): (Vec<&Value>, Vec<&Value>) =
        rows.iter().partition(|order| order["closed"].is_null());
    let mut groups: Vec<Group> = open
        .iter()
        .map(|order| (order_title(order), order_lines(order)))
        .collect();
    let mut notes = Vec::new();
    if open.is_empty() {
        notes.push(line("You have no open order."));
    }
    if orders["record_unreadable"] == true {
        notes.push(line("A record cannot be read, so there can be more."));
    }
    notes.extend(cut_note(orders).map(|cut| line(cut.to_string())));
    if !notes.is_empty() {
        groups.push((yours(), notes));
    }
    if !closed.is_empty() {
        let shown = closed.iter().take(FINISHED_SHOWN).map(|order| {
            let how = said(order, "closed", "");
            line(format!(
                "{}: {how}.{}",
                order_title(order),
                commission(order)
            ))
        });
        let mut lines: Vec<BayLine> = shown.collect();
        if let Some(left) = closed.len().checked_sub(FINISHED_SHOWN).filter(|n| *n > 0) {
            lines.push(line(format!("{left} more not shown.")));
        }
        groups.push(("Finished orders".to_owned(), lines));
    }
    groups
}

/// The hull that a finished order made. The bay tab has her, once she is there.
fn commission(order: &Value) -> String {
    let hull = match order.get("commission") {
        Some(Value::Null) => return String::new(),
        None => return " Which hull it made is unknown.".to_owned(),
        Some(hull) => hull,
    };
    if hull["record_unreadable"] == true {
        return " The record of its hull cannot be read.".to_owned();
    }
    let mark = said(hull, "mark", "");
    if hull["is_done"] != true {
        return format!(" The yard is laying up {mark}.");
    }
    if is_null(hull, "hull_id") {
        return format!(" It made {mark}.");
    }
    let (name, id) = (said(hull, "hull_name", ""), said(hull, "hull_id", ""));
    format!(" It made {mark}: {name} ({id}).")
}

/// Whether the work is done or over, so that there is something to collect and nothing to cancel.
fn is_over(order: &Value) -> bool {
    matches!(
        order["phase"].as_str(),
        Some("delivered" | "canceled" | "failed")
    )
}

fn order_lines(order: &Value) -> Vec<BayLine> {
    let id = said(order, "id", "");
    let verb = format!("+{}", front_of(order));
    let mut lines = vec![line(format!(
        "{}: {}.",
        said(order, "facility_name", ""),
        said(order, "phase_text", UNKNOWN)
    ))];
    if order["is_requester"] == false {
        let who = if is_null(order, "requester") {
            "A colleague".to_owned()
        } else {
            said(&order["requester"], "name", "")
        };
        lines.push(line(format!("{who} booked it.")));
    }
    if order["beneficiary"]["kind"] == "organization" {
        let whose = said(&order["beneficiary"], "name", "");
        lines.push(line(format!("What it makes goes to {whose}.")));
    }
    lines.push(line(format!(
        "Fee {}, booking fee {}.",
        price(order, "pinned_fee", false),
        price(order, "booking", false)
    )));
    if order["fee_risen"] == true {
        // With all of its materials there, the works cancels it at its next step.
        let when = if order["phase"] == "supplied" {
            ""
        } else {
            " once it has its materials"
        };
        let back = if order["booking_minor"] == 0 {
            "the materials"
        } else {
            "the booking fee and the materials"
        };
        lines.push(line(format!(
            "The fee is {} now. For that the order will be canceled{when}, and {back} come back.",
            price(order, "live_fee", false)
        )));
    }
    if order["settling"] == true {
        lines.push(line("The counter is still settling its last step."));
    }
    let here = order["at_current_port"] != false;
    let bill = list_of(&order["bill"]);
    if bill.is_none() {
        lines.push(line("What it needs is unknown."));
    }
    let short: Vec<&Value> = bill
        .into_iter()
        .flatten()
        .filter(|good| good["shortfall"] != 0)
        .collect();
    let bill = short.iter().map(|good| bill_line(good, &verb, &id, here));
    lines.extend(bill);
    if !here {
        let there = "Its counter is at another port, and what you do with it is done there.";
        lines.push(line(there));
        return lines;
    }
    if is_over(order) {
        lines.extend(collection(order, &verb, &id));
        return lines;
    }
    if !short.is_empty() {
        lines.push(delivery(order, &short, &verb, &id));
    }
    lines.push(cancel(order, &verb, &id));
    lines
}

/// A line of the bill that is short, and what the next purchase for it takes, from whom and for how much.
fn bill_line(good: &Value, verb: &str, id: &str, here: bool) -> BayLine {
    let label = said(good, "good_label", "");
    let text = format!(
        "{label}: {} of {} delivered",
        said(good, "delivered", UNKNOWN),
        said(good, "required", "")
    );
    if !here {
        return line(text);
    }
    let next = &good["next_purchase"];
    let cost = price(next, "total", false);
    let gate = priced(Gate::of(good, "can_buy"), &cost);
    let command = format!("{verb}/buy {id}={}", said(good, "good", ""));
    let (units, seller) = (said(next, "quantity", ""), said(next, "seller_name", ""));
    let (text, names) = if gate != Gate::Open {
        (text, format!("Buy {label}"))
    } else if next["offer"] == "unlisted" {
        // The port lists it for the player alone, and nobody pays before the next press.
        let each = said(next, "unit_text", "");
        (
            format!("{text}. {seller} can list {units} for you, for {cost}"),
            format!("Have {seller} list {units} of {label} for you at {each} each"),
        )
    } else {
        (
            format!("{text}. Next: {units} from {seller} for {cost}"),
            format!("Buy {units} of {label} from {seller} for {cost}"),
        )
    };
    act_line(
        text,
        BayAct {
            names,
            command,
            gate,
        },
    )
}

fn delivery(order: &Value, short: &[&Value], verb: &str, id: &str) -> BayLine {
    let gate = Gate::of(order, "can_deliver");
    let brings = if gate == Gate::Open {
        let held = short.iter().filter(|good| good["deliverable_units"] != 0);
        format!(": {}", goods_in(held.copied(), "deliverable_units"))
    } else {
        String::new()
    };
    let deliver = BayAct {
        names: deed(
            &format!("Deliver what order {id} still needs"),
            &brings,
            &gate,
        ),
        command: format!("{verb}/deliver {id}=all"),
        gate,
    };
    act_line(format!("What you hold for it{brings}"), deliver)
}

fn collection(order: &Value, verb: &str, id: &str) -> Vec<BayLine> {
    let made = order["phase"] == "delivered";
    let hull = made && front_of(order) == "yard";
    let what = if hull {
        "the hull that it made"
    } else if made {
        "what it made"
    } else {
        "the materials that are left"
    };
    let names = if hull {
        format!("Take over the hull of order {id}")
    } else {
        format!("Collect {what} for order {id} into your docked hold")
    };
    let collect = BayAct {
        names,
        command: format!("{verb}/collect {id}"),
        gate: Gate::of(order, "can_collect"),
    };
    let mut lines = vec![act_line(format!("Ready to collect: {what}"), collect)];
    let free = order["storage_grace_remaining_ic_secs"].as_i64();
    lines.extend(free.map(|free| {
        line(if free > 0 {
            let days = ic_time(Some(free / DAY), "day");
            format!("Storage is free for {days} more.")
        } else {
            let (booking, front) = (price(order, "booking", false), front_of(order));
            format!("Storage costs {booking} an hour now (one game day). When the account is empty, the {front} keeps the goods.")
        })
    }));
    lines
}

fn cancel(order: &Value, verb: &str, id: &str) -> BayLine {
    let booking = price(order, "booking", false);
    let forfeit = price(order, "cancel_forfeit", false);
    // Null while it cannot be canceled, and then the gate says why.
    let gate = priced(Gate::of(order, "can_cancel"), &booking);
    let gate = priced(gate, &forfeit);
    let work = if order["cancel_forfeit_minor"] == 0 {
        String::new()
    } else {
        format!(", and {forfeit} for the work done")
    };
    let loses = format!(" and lose the booking fee of {booking}{work}");
    let cancel = BayAct {
        names: deed(&format!("Cancel order {id}"), &loses, &gate),
        command: format!("{verb}/cancel {id}"),
        gate,
    };
    act_line("Its cancellation".to_owned(), cancel)
}

// ---- What an order takes -------------------------------------------------------------------------

/// What one recipe takes, with its price, before the player books it. `row` is the recipe's row in the
/// answer to [`of_recipe`], none when the port does not make it, and `facility` the row of the `front` that
/// has it. `organization` is whom the player books it for, empty for themself.
fn quote_desk(row: Option<&Value>, front: &str, facility: &Value, organization: &str) -> Group {
    let Some(row) = row else {
        let lines = vec![line("This port does not make it.")];
        return (TAKES.to_owned(), lines);
    };
    let recipe = said(row, "recipe", "");
    let quote = match row.get("quote") {
        None => {
            let lines = vec![line("What an order takes is unknown.")];
            return (format!("{TAKES}: {recipe}"), lines);
        }
        Some(Value::Null) => {
            let why = "No such order is taken here.";
            let mut lines = vec![line(said(row, "quote_blocked_text", why))];
            lines.extend(fund(row, &recipe));
            return (format!("{TAKES}: {recipe}"), lines);
        }
        Some(quote) => quote,
    };
    let named = format!("{recipe} x{}", said(quote, "quantity", ""));
    let mut lines = vec![
        line(format!("It takes {}.", goods(&quote["bill"], "units"))),
        line(format!(
            "Each run makes {}.",
            goods(&row["outputs"], "units")
        )),
        book(quote, &recipe, &named, front, facility, organization),
    ];
    lines.extend(fund(row, &recipe));
    (format!("{TAKES}: {named}"), lines)
}

fn book(
    quote: &Value,
    recipe: &str,
    named: &str,
    front: &str,
    facility: &Value,
    organization: &str,
) -> BayLine {
    let fee = price(quote, "fee", false);
    let booking = price(quote, "booking_fee", false);
    let days = ic_time(quote["ic_days"].as_i64(), "day");
    let gate = priced(Gate::of(facility, "may_order"), &fee);
    let gate = priced(gate, &booking);
    let runs = if front == "works" && quote["quantity"] != 1 {
        format!(" {}", said(quote, "quantity", ""))
    } else {
        String::new()
    };
    let (whom, on) = if organization.is_empty() {
        (String::new(), String::new())
    } else {
        // The command takes the prefix. The player types a name or a number, with or without it.
        let name = organization.strip_prefix("org:").unwrap_or(organization);
        (format!(" for {organization}"), format!("=org:{name}"))
    };
    let figures = format!(
        ": a booking fee of {booking} now and a fee of {fee} when the work starts, in {days}"
    );
    let book = BayAct {
        names: deed(&format!("Book {named}{whom}"), &figures, &gate),
        command: format!("+{front}/order {recipe}{runs}{on}"),
        gate,
    };
    let work = said(quote, "work_units", "");
    let text = format!("Fee {fee}, booking fee {booking}, {days}, {work} units of work");
    act_line(text, book)
}

/// What a hull costs an organization that orders her for itself, for those that the player may spend for.
fn fund(row: &Value, recipe: &str) -> Vec<BayLine> {
    let terms = match row.get("fund") {
        // At a yard that takes no such order, and for one who acts for no organization.
        Some(Value::Null) => return Vec::new(),
        None => {
            let unknown = "Whether an organization can order it for itself is unknown.";
            return vec![line(unknown)];
        }
        Some(terms) => terms,
    };
    let cost = price(terms, "price", false);
    let days = ic_time(terms["ic_days"].as_i64(), "day");
    let Some(rows) = list_of(&terms["organizations"]) else {
        let unknown = "Which organizations can order it for themselves is unknown.";
        return vec![line(unknown)];
    };
    let rows = rows.iter().map(|org| {
        let name = said(org, "organization_name", "");
        let gate = priced(Gate::of(org, "can_fund"), &cost);
        let figures = format!(" from its treasury for {cost}, in {days}");
        let fund = BayAct {
            names: deed(&format!("Order {recipe} for {name}"), &figures, &gate),
            command: format!(
                "+yard/fund {recipe}=org:{}",
                said(org, "organization_id", "")
            ),
            gate,
        };
        act_line(format!("For {name}, from its treasury: {cost}"), fund)
    });
    rows.collect()
}

#[cfg(test)]
pub(super) mod tests;
