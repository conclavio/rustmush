//! **The fitting shop's counter and the end-user register** (doc 53 unit CL.36): what `core_shop` of
//! `port.industry` and `end_user` of `port.operations` say, and what the player may do there. The twins are
//! `coreDesk.ts` on the web and Unity's `TacSimCoreDesk`. All three make the same rows with the same words,
//! and `web/src/lib/fixtures/works_desk_words.json` holds them to that. The rules are those of
//! [`super::bay`].

use super::bay::{
    BayAct, BayLine, INDUSTRY_FEED, act_line, deed, draw, ic_time, is_null, line, list_of, price,
    priced, said,
};
use super::works::Group;
use super::*;

const OPERATIONS_FEED: &str = "port.operations";
const DAY: i64 = 86_400;

/// The section of the register, which the World Affairs desk shows too.
pub fn register_shows() -> PortSections {
    PortSections::new(OPERATIONS_FEED, &["end_user"])
}

pub(super) fn shows() -> Vec<PortSections> {
    let shop = PortSections::new(INDUSTRY_FEED, &["core_shop"]);
    vec![shop, register_shows()]
}

pub(super) fn lines(feeds: DeskFeeds<'_>) -> Vec<DeskLine<'_>> {
    let mut lines = register_lines(feeds);
    let whole = Params::new();
    let shop = feeds.port.view(INDUSTRY_FEED, "core_shop", &whole);
    let SectionView::Data(section) = shop else {
        lines.extend(section_rows("The shop", shop, |_| Vec::new()));
        return lines;
    };
    let said = section_lines(shop, "r", |_| Vec::new());
    lines.extend(said.into_iter().map(DeskLine::Note));
    let groups = core_desk(section.data(), section.frame()["now_ic"].as_i64());
    lines.extend(
        groups
            .into_iter()
            .flat_map(|(title, lines)| draw(title, lines)),
    );
    lines.push(DeskLine::Heading("Offer a core to one player".into()));
    let cores = list_of(&section.data()["cores"]).into_iter().flatten();
    let cores = cores.map(|core| {
        let id = self::said(core, "core_id", "");
        let name = self::said(core, "core_name", "");
        offer_row(&format!("{name} ({id})"), &id, Gate::of(core, "can_offer"))
    });
    lines.extend(cores.filter_map(|row| (row.act != RowAct::Read).then_some(DeskLine::Row(row))));
    let ship = "A ship with the core that is fitted in her";
    lines.push(DeskLine::Row(offer_row(ship, "", Gate::Open)));
    lines
}

/// The player writes to whom and for how much. The gate of a core is in its row. Of a ship the server
/// speaks when it is asked.
fn offer_row<'a>(what: &str, id: &str, gate: Gate) -> FeedRow<'a> {
    let act = match gate {
        Gate::NotOffered => RowAct::Read,
        gate => RowAct::Fill {
            gate,
            act: "Write the offer",
            line: match id {
                "" => "+core/offer #".to_owned(),
                id => format!("+core/offer {id}="),
            },
        },
    };
    FeedRow {
        key: format!("offer {what}"),
        label: what.to_owned(),
        title: "A private offer".to_owned(),
        act,
        detail: Box::new(|| {
            vec![
                Line::raw(OFFER_NOTE),
                Line::raw(
                    "Write <object>=<player> price=<hundredths of a credit>, as #902=Vex price=120050.",
                ),
            ]
        }),
    }
}

const OFFER_NOTE: &str =
    "The buyer pays the price. The venue's cut and the levy are taken from it.";

/// Where the player stands with the register, under its heading.
pub fn register_lines(feeds: DeskFeeds<'_>) -> Vec<DeskLine<'_>> {
    let whole = Params::new();
    let view = feeds.port.view(OPERATIONS_FEED, "end_user", &whole);
    let SectionView::Data(section) = view else {
        return section_rows(REGISTER, view, |_| Vec::new());
    };
    let (title, says) = register_desk(section.data());
    let mut lines = draw(title, says);
    let old = section_lines(view, "r", |_| Vec::new());
    lines.splice(1..1, old.into_iter().map(DeskLine::Note));
    lines
}

// ---- The shop ------------------------------------------------------------------------------------

/// The desk of `core_shop`. `now_ic` is that of the answer.
fn core_desk(shop: &Value, now_ic: Option<i64>) -> Vec<Group> {
    if shop["record_unreadable"] == true {
        let lines = vec![line("The shop's records cannot be read.")];
        return vec![("The shop".to_owned(), lines)];
    }
    vec![
        ("The shop".to_owned(), the_shop(shop)),
        ("Cores to order".to_owned(), classes(shop)),
        ("Cores in your hands".to_owned(), in_hand(shop)),
        ("Private offers".to_owned(), offers(shop, now_ic)),
    ]
}

fn the_shop(shop: &Value) -> Vec<BayLine> {
    let place = if is_null(shop, "place_name") {
        "nobody can go there".to_owned()
    } else {
        format!("at {}", said(shop, "place_name", ""))
    };
    let mut lines = vec![line(format!("{}, {place}.", said(shop, "shop_name", "")))];
    match shop.get("work_under_way") {
        Some(Value::Null) => {}
        None => lines.push(line("What the counter does for you now is unknown.")),
        Some(work) => lines.push(line(format!(
            "The counter works for you: {}, {}.",
            said(work, "work_text", ""),
            said(work, "stage_text", "")
        ))),
    }
    lines
}

fn classes(shop: &Value) -> Vec<BayLine> {
    let Some(rows) = list_of(&shop["classes"]) else {
        return vec![line("What the shop makes is unknown.")];
    };
    let rows = rows.iter().map(|row| {
        let (kind, cost) = (said(row, "class", ""), price(row, "price", false));
        let hours = ic_time(row["ic_hours"].as_i64(), "hour");
        let gate = priced(Gate::of(row, "can_buy"), &cost);
        let figures = format!(" for {cost}, made in {hours}");
        let order = BayAct {
            names: deed(&format!("Order a Class {kind} core"), &figures, &gate),
            command: format!("+core/buy {kind} go"),
            gate,
        };
        act_line(format!("Class {kind}: {cost}, made in {hours}"), order)
    });
    rows.collect()
}

fn in_hand(shop: &Value) -> Vec<BayLine> {
    let Some(cores) = list_of(&shop["cores"]) else {
        return vec![line("Which cores you hold is unknown.")];
    };
    if cores.is_empty() {
        return vec![line("You hold no core.")];
    }
    let cores = cores.iter();
    cores
        .flat_map(|core| std::iter::once(sale(core)).chain(fits(core, shop.get("fit"))))
        .collect()
}

fn sale(core: &Value) -> BayLine {
    let (id, credit) = (said(core, "core_id", ""), price(core, "sale_credit", false));
    let gate = priced(Gate::of(core, "can_sell"), &credit);
    // It is null while the shop would not buy it.
    let pays = if is_null(core, "sale_credit_minor") {
        "nothing now"
    } else {
        &credit
    };
    let text = format!(
        "{} ({id}), Class {}: the shop pays {pays}",
        said(core, "core_name", ""),
        said(core, "class", "")
    );
    let does = format!("Sell core {id} to the shop");
    let sell = BayAct {
        names: deed(&does, &format!(" for {credit}"), &gate),
        command: format!("+core/sell {id}=go"),
        gate,
    };
    act_line(text, sell)
}

fn fits(core: &Value, fit: Option<&Value>) -> Vec<BayLine> {
    let fit = match fit {
        None => return vec![line("What a fitting costs is unknown.")],
        Some(Value::Null) => return Vec::new(),
        Some(fit) => fit,
    };
    let (id, cost) = (said(core, "core_id", ""), price(fit, "fee", false));
    let time = ic_time(core["fit_ic_hours"].as_i64(), "hour");
    let Some(hulls) = list_of(&fit["hulls"]) else {
        return vec![line("Which of your hulls stand at the shop is unknown.")];
    };
    if hulls.is_empty() {
        // To one who does not stand there no hull is told, and the gate says why.
        let why = match Gate::of(fit, "can_fit") {
            Gate::Shut(why) => why,
            _ => "No hull of yours stands at the shop.".to_owned(),
        };
        return vec![line(format!(
            "A fitting costs {cost} and takes {time}. {why}"
        ))];
    }
    let hulls = hulls.iter().map(|hull| {
        let hull_id = said(hull, "hull_id", "");
        let name = format!("{} ({hull_id})", said(hull, "hull_name", ""));
        let gate = priced(Gate::of(hull, "can_fit"), &cost);
        let figures = format!(" for {cost}, in {time}");
        let does = format!("Fit core {id} to {name}");
        let fit = BayAct {
            names: deed(&does, &figures, &gate),
            command: format!("+core/fit {id}={hull_id} go"),
            gate,
        };
        act_line(format!("Fit it to {name}: {cost}, {time}"), fit)
    });
    hulls.collect()
}

fn offers(shop: &Value, now_ic: Option<i64>) -> Vec<BayLine> {
    let list = &shop["offers"];
    let Some(rows) = list_of(list) else {
        return vec![line("Which offers stand is unknown.")];
    };
    let mut lines: Vec<BayLine> = rows.iter().map(|row| offer_line(row, now_ic)).collect();
    if list["record_unreadable"] == true {
        lines.push(line("A record cannot be read, so there can be more."));
    } else if lines.is_empty() {
        lines.push(line("No offer stands to you or from you."));
    }
    lines.extend(cut_note(list).map(|cut| line(cut.to_string())));
    lines
}

fn offer_line(offer: &Value, now_ic: Option<i64>) -> BayLine {
    let id = said(offer, "object_id", "");
    let core = format!("core {}", said(offer, "core_id", ""));
    let what = if is_null(offer, "hull_id") {
        core
    } else {
        let (name, hull) = (said(offer, "hull_name", ""), said(offer, "hull_id", ""));
        format!("{name} ({hull}) with {core}")
    };
    let other = said(&offer["counterparty"], "name", "");
    let cost = price(offer, "price", false);
    let lapses = offer["lapses_ic"].as_i64().zip(now_ic);
    let left = lapses.map(|(lapses, now)| lapses.saturating_sub(now).max(0) / DAY);
    let stands = format!("It stands for {} more.", ic_time(left, "day"));
    if offer["role"] == "seller" {
        let cuts = format!(
            "The venue takes {} and the levy is {}, so you get {}.",
            price(offer, "venue_cut", false),
            price(offer, "levy", false),
            price(offer, "seller_net", false)
        );
        let withdraw = BayAct {
            names: format!("Withdraw your offer of {what} to {other}"),
            command: format!("+core/offer {id}=withdraw"),
            gate: Gate::of(offer, "can_withdraw"),
        };
        let text = format!("You offer {what} to {other} for {cost}. {cuts} {stands}");
        return act_line(text, withdraw);
    }
    // It names the terms that are shown here, so an offer with others is never paid for.
    let command = offer["accept_command"].as_str();
    let gate = command.map_or(&Value::Null, |_| offer);
    let gate = priced(Gate::of(gate, "can_accept"), &cost);
    let does = format!("Buy {what} from {other}");
    let accept = BayAct {
        names: deed(&does, &format!(" for {cost}"), &gate),
        command: command.unwrap_or_default().to_owned(),
        gate,
    };
    let text = format!("{other} offers you {what} for {cost}. {stands}");
    act_line(text, accept)
}

// ---- The register --------------------------------------------------------------------------------

const REGISTER: &str = "Class III end user";

/// Where the player stands with the Registry's Class III end users.
fn register_desk(row: &Value) -> Group {
    let account = format!("account #{}", said(row, "entitlement_account_id", UNKNOWN));
    let line = match row["status"].as_str() {
        Some("registered") => line(format!(
            "You are registered as a Class III end user, {account}."
        )),
        Some("suspended") => line(format!(
            "The Registry has suspended your registration as a Class III end user, {account}."
        )),
        Some("unlisted") => {
            let fee = price(row, "fee", false);
            let gate = priced(Gate::of(row, "can_apply"), &fee);
            let does = "Register as a Class III end user";
            let apply = BayAct {
                names: deed(does, &format!(" for {fee}, once"), &gate),
                command: "+enduser/apply go".to_owned(),
                gate,
            };
            let text = format!(
                "You are not registered as a Class III end user, so no shop makes you a Class III core. It costs {fee}, once."
            );
            act_line(text, apply)
        }
        _ => {
            let status = said(row, "status", UNKNOWN);
            line(format!("Your standing with the Registry is {status}."))
        }
    };
    (REGISTER.to_owned(), vec![line])
}

#[cfg(test)]
mod tests;
