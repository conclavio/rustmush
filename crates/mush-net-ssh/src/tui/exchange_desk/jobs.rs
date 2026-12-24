//! **The Jobs desk** (doc 53 unit CL.37), which the port drawer's Jobs tab opens: what `port.jobs`,
//! `passengers` of `port.fleet`, and `salvage` and `used_hulls` of `port.operations` say, and what the
//! player may do there, as `docs/interface/08-panel-feeds.md` describes it. The twins are `jobsDesk.ts` on
//! the web and Unity's `TacSimJobsDesk`. All three make the same rows with the same words, and
//! `web/src/lib/fixtures/jobs_desk_words.json` holds them to that. The rules are those of [`super::bay`].
//!
//! The board of another port, a contest on a ground of the player's choice, a retrieval and the authority to
//! recover a hull are typed.

use super::bay::{
    BayAct, BayLine, act_line, deed, draw, ic_time, is_null, line, list_of, price, priced, said,
};
use super::works::Group;
use super::*;

/// The Jobs desk.
pub type JobsDeskState = DeskState<JobsTab>;

const JOBS_FEED: &str = "port.jobs";
const FLEET_FEED: &str = "port.fleet";
const OPERATIONS_FEED: &str = "port.operations";
const DAY: i64 = 86_400;
/// The kinds of job, with the row that shows them alone. The first shows every kind.
const KINDS: [(&str, &str); 7] = [
    ("", "Every kind of job"),
    ("haul", "Only haulage"),
    ("escort", "Only escorts"),
    ("survey", "Only surveys"),
    ("retrieval", "Only retrievals"),
    ("passage", "Only passengers"),
    ("crew", "Only players who offer to work"),
];

/// A tab of the Jobs desk.
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub enum JobsTab {
    #[default]
    Board,
    Work,
    Crew,
    Passengers,
    Salvage,
}

impl DeskTab for JobsTab {
    const ALL: &'static [Self] = &[
        Self::Board,
        Self::Work,
        Self::Crew,
        Self::Passengers,
        Self::Salvage,
    ];
    const DESK: &'static str = "Jobs";
    const COLOR: Color = Color::Yellow;
    const ANSWERS: &'static str = "Answers";

    fn label(self) -> &'static str {
        match self {
            Self::Board => "Job Board",
            Self::Work => "Your Work",
            Self::Crew => "Crew",
            Self::Passengers => "Passengers",
            Self::Salvage => "Salvage",
        }
    }

    fn refresh_queries(self) -> &'static [&'static str] {
        &[]
    }

    fn actions(self) -> &'static [DeskAction] {
        &[]
    }

    /// On the board `opened` is the kind of job that is shown alone.
    fn shows(self, opened: Option<&str>) -> Vec<PortSections> {
        let one = |feed, sections| vec![PortSections::new(feed, sections)];
        match self {
            Self::Board => vec![PortSections {
                params: of_kind(opened),
                ..PortSections::new(JOBS_FEED, &["board"])
            }],
            Self::Work => one(JOBS_FEED, &["work"]),
            Self::Crew => one(JOBS_FEED, &["crew_for_hire", "crew"]),
            Self::Passengers => one(FLEET_FEED, &["passengers"]),
            Self::Salvage => one(OPERATIONS_FEED, &["salvage", "used_hulls"]),
        }
    }

    fn lines<'a>(self, feeds: DeskFeeds<'a>, opened: Option<&str>) -> Vec<DeskLine<'a>> {
        let of = |feed, section| feeds.port.view(feed, section, &Params::new());
        match self {
            Self::Board => {
                let view = feeds.port.view(JOBS_FEED, "board", &of_kind(opened));
                let mut lines = groups("Jobs", view, |board, frame| {
                    board_desk(board, frame["now_ic"].as_i64(), "")
                });
                lines.push(DeskLine::Heading("Show".into()));
                let shown = opened.unwrap_or_default();
                let others = KINDS.iter().filter(|(kind, _)| *kind != shown);
                lines.extend(others.map(|(kind, label)| kind_row(kind, label)));
                lines
            }
            Self::Work => groups("Your work", of(JOBS_FEED, "work"), |work, frame| {
                work_desk(work, frame["now_ic"].as_i64())
            }),
            Self::Crew => {
                let hands = of(JOBS_FEED, "crew_for_hire");
                let mut lines = groups(FOR_HIRE, hands, |people, _| vec![for_hire_desk(people)]);
                let crew = of(JOBS_FEED, "crew");
                lines.extend(groups("Your crew", crew, |crew, _| crew_desk(crew)));
                lines
            }
            Self::Passengers => {
                let view = of(FLEET_FEED, "passengers");
                groups("Your passengers", view, |people, _| passengers_desk(people))
            }
            Self::Salvage => {
                let view = of(OPERATIONS_FEED, "salvage");
                let mut lines = groups("Salvage claims", view, |salvage, frame| {
                    salvage_desk(salvage, frame["now_utc"].as_i64())
                });
                let hulls = of(OPERATIONS_FEED, "used_hulls");
                lines.extend(groups(USED_HULLS, hulls, |hulls, _| {
                    vec![used_hulls_desk(hulls)]
                }));
                lines
            }
        }
    }
}

fn of_kind(kind: Option<&str>) -> Params {
    let kind = kind.filter(|kind| !kind.is_empty());
    Params::from_iter(kind.map(|kind| ("kind".to_owned(), Value::from(kind))))
}

fn kind_row<'a>(kind: &str, label: &str) -> DeskLine<'a> {
    DeskLine::Row(FeedRow {
        key: label.to_owned(),
        label: label.to_owned(),
        title: "The job board".to_owned(),
        act: RowAct::Open {
            id: kind.to_owned(),
            what: "Show these jobs",
        },
        detail: Box::new(|| {
            vec![Line::raw(
                "The board of another port is typed: +market/jobs market=<port>.",
            )]
        }),
    })
}

/// The groups that `desk` makes of a section and of the whole answer, or why there is none under `title`.
fn groups<'a>(
    title: &'static str,
    view: &'a SectionView,
    desk: impl FnOnce(&Value, &Value) -> Vec<Group>,
) -> Vec<DeskLine<'a>> {
    let SectionView::Data(section) = view else {
        return section_rows(title, view, |_| Vec::new());
    };
    let old = section_lines(view, "r", |_| Vec::new()).into_iter();
    let groups = desk(section.data(), section.frame()).into_iter();
    old.map(DeskLine::Note)
        .chain(groups.flat_map(|(title, lines)| draw(title, lines)))
        .collect()
}

// ---- Words ---------------------------------------------------------------------------------------

fn port_of(row: &Value) -> String {
    said(row, "port_name", UNKNOWN)
}

fn name_of(row: &Value) -> String {
    said(row, "name", UNKNOWN)
}

fn capital(words: &str) -> String {
    let mut rest = words.chars();
    let first = rest.next().into_iter().flat_map(char::to_uppercase);
    first.chain(rest).collect()
}

/// The words in a plain array, none when it is not there.
fn words_in(list: &Value) -> Option<Vec<String>> {
    let words = list.as_array()?.iter();
    Some(
        words
            .map(|w| clean(w.as_str().unwrap_or(UNKNOWN)))
            .collect(),
    )
}

/// A time of the IC clock in whole days, or in hours when it is less than one.
fn ic_span(secs: Option<i64>) -> String {
    match secs {
        Some(secs) if secs < DAY => ic_time(Some((secs / 3_600).max(0)), "hour"),
        secs => ic_time(secs.map(|secs| secs / DAY), "day"),
    }
}

/// How long it is from `now` to a moment of the row, both on one clock.
fn until(row: &Value, key: &str, now: Option<i64>) -> Option<i64> {
    Some(row[key].as_i64()?.saturating_sub(now?))
}

/// A line without an act that can have one.
fn maybe(text: String, act: Option<BayAct>) -> BayLine {
    match act {
        Some(act) => act_line(text, act),
        None => line(text),
    }
}

/// What a list says beside its rows: that it is empty, or was not read whole.
fn state_of(list: &Value, empty: &str) -> Vec<BayLine> {
    match list_of(list) {
        None => vec![line("What is in this list is unknown.")],
        Some(_) if list["record_unreadable"] == true => {
            vec![line("A record cannot be read, so there can be more.")]
        }
        Some(rows) if rows.is_empty() => vec![line(empty)],
        Some(_) => Vec::new(),
    }
}

/// The same, and that it was cut.
fn notes_of(list: &Value, empty: &str) -> Vec<BayLine> {
    let mut notes = state_of(list, empty);
    notes.extend(cut_note(list).map(|cut| line(cut.to_string())));
    notes
}

/// A group for each row of a list, and one for its notes.
fn groups_of(
    title: &str,
    list: &Value,
    empty: &str,
    group: impl Fn(&Value) -> Group,
) -> Vec<Group> {
    let notes = notes_of(list, empty);
    let head = (!notes.is_empty()).then(|| (title.to_owned(), notes));
    let rows = list_of(list).into_iter().flatten().map(group);
    head.into_iter().chain(rows).collect()
}

// ---- A job ---------------------------------------------------------------------------------------

fn about_of(row: &Value) -> &Value {
    &row[row["kind"].as_str().unwrap_or_default()]
}

/// `a rating for mining, technician`
fn skills(row: &Value) -> String {
    let rank = match row["rank"].as_str() {
        Some("rating") => "a rating".to_owned(),
        Some("officer") => "an officer".to_owned(),
        _ => format!("of rank {}", said(row, "rank", UNKNOWN)),
    };
    let duties = match words_in(&row["duties"]) {
        None => "unknown duties".to_owned(),
        Some(duties) if duties.is_empty() => "no duty".to_owned(),
        Some(duties) => duties.join(", "),
    };
    format!("{rank} for {duties}")
}

/// What a job is about, in a few words.
fn matter(row: &Value) -> String {
    let about = about_of(row);
    let field = |key: &str| said(about, key, "");
    match row["kind"].as_str() {
        Some("haul") => format!(
            "{} of {} to {}",
            field("qty"),
            field("good_label"),
            port_of(&about["to"])
        ),
        Some("escort") => {
            let whom = said(about, "hull_name", "whoever takes the haul");
            let way = &about["journey"];
            match way["kind"].as_str() {
                Some("passage") => {
                    let (from, to) = (port_of(&way["from"]), port_of(&way["to"]));
                    format!("{whom} from {from} to {to}")
                }
                Some("field") => format!("{whom} in the field at {}", port_of(way)),
                _ => format!("{whom} on an unknown journey"),
            }
        }
        Some("survey") => format!("block {} of {}", field("block"), port_of(about)),
        Some("retrieval") => format!("{} to {}", field("hull_name"), port_of(&about["to"])),
        Some("passage") => {
            format!(
                "{} to {}",
                name_of(&about["traveler"]),
                port_of(&about["to"])
            )
        }
        Some("crew") => format!("{}, {}", name_of(&about["person"]), skills(about)),
        _ => said(row, "subject", UNKNOWN),
    }
}

/// `Haul 19: 3 of metal concentrate to Stickney Yards`
fn job_title(row: &Value) -> String {
    let kind = match row["kind"].as_str() {
        Some(kind) if KINDS.iter().any(|(known, _)| *known == kind) => capital(kind),
        _ => "Job".to_owned(),
    };
    format!("{kind} {}: {}", said(row, "job", ""), matter(row))
}

/// The goods, the pockets, or where the hull lies.
fn details(row: &Value) -> Option<BayLine> {
    let about = about_of(row);
    let text = match row["kind"].as_str()? {
        "haul" => format!(
            "They load at {}: {} kg and {} L.",
            port_of(&about["from"]),
            said(about, "mass_kg", UNKNOWN),
            said(about, "volume_l", UNKNOWN)
        ),
        "survey" => {
            let all = said(about, "pocket_count", "");
            if about.get("pockets_done").is_some() {
                let done = said(about, "pockets_done", "");
                format!("{done} of {all} pockets to sound are done.")
            } else {
                format!("{all} pockets to sound.")
            }
        }
        "retrieval" if is_null(about, "lies") => "Where she lies is not told any more.".to_owned(),
        "retrieval" => {
            let lies = &about["lies"];
            match lies["kind"].as_str() {
                Some("site") => format!("She lies at {}.", port_of(lies)),
                Some("aboard") => {
                    format!("She lies aboard {}.", said(lies, "carrier_name", ""))
                }
                Some("elsewhere") => "She lies elsewhere.".to_owned(),
                _ => "Where she lies is unknown.".to_owned(),
            }
        }
        _ => return None,
    };
    Some(line(text))
}

fn pays(row: &Value) -> String {
    let verb = if row["side"] == "offered" {
        "Asks"
    } else {
        "Pays"
    };
    let daily = if row["term"]["kind"] == "daily" {
        " an IC day"
    } else {
        ""
    };
    let rate = about_of(row)["pay_per_tonne_minor"].as_u64();
    let rate = rate.map_or_else(String::new, |minor| {
        format!(", {}.{:02}cr a tonne", minor / 100, minor % 100)
    });
    let talk = if row["is_negotiable"] == true {
        ", to be agreed"
    } else {
        ""
    };
    let bond = if is_null(row, "bond_minor") {
        String::new()
    } else {
        format!(" The bond is {}.", price(row, "bond", false))
    };
    let pay = price(row, "pay", false);
    format!("{verb} {pay}{daily}{rate}{talk}.{bond}")
}

// ---- The board -----------------------------------------------------------------------------------

/// Where a job ends, by the word of its port, or "" for one without an end.
fn end_of(row: &Value) -> &str {
    let about = about_of(row);
    let ends = [&about["journey"]["to"], &about["to"]];
    let mut ends = ends.into_iter().filter_map(|to| to["venue"].as_str());
    ends.next().unwrap_or_default()
}

/// **The board of a port.** The server ranks it for the player. `route` is the port that they plan for,
/// which the server does not know: its jobs come first. `now_ic` is that of the answer. The terminal has no
/// planner, so its own `route` is empty.
fn board_desk(board: &Value, now_ic: Option<i64>, route: &str) -> Vec<Group> {
    if is_null(board, "venue") {
        let title = if is_null(board, "port_name") {
            "Jobs".to_owned()
        } else {
            format!("Jobs at {}", port_of(board))
        };
        let lines = vec![line("You are not at a market. Choose whose board to read.")];
        return vec![(title, lines)];
    }
    let title = said(board, "port_name", &said(board, "venue", ""));
    let rows: Vec<&Value> = list_of(board).into_iter().flatten().collect();
    let mut notes = state_of(board, "No job is posted here.");
    if board["more_posted"] == true {
        notes.push(line(format!(
            "These are the best {}, and more are posted.",
            rows.len()
        )));
    }
    let on_route = |row: &&Value| !route.is_empty() && end_of(row) == route;
    let (first, rest): (Vec<_>, Vec<_>) = rows.into_iter().partition(on_route);
    let jobs = first.into_iter().chain(rest);
    let jobs = jobs.map(|row| (job_title(row), posted_lines(row, now_ic, on_route(&row))));
    let head = (!notes.is_empty()).then(|| (format!("Jobs at {title}"), notes));
    head.into_iter().chain(jobs).collect()
}

fn posted_lines(row: &Value, now_ic: Option<i64>, on_route: bool) -> Vec<BayLine> {
    let escort = row["kind"] == "escort";
    let poster = name_of(&row["poster"]);
    let text = format!("{}{} Posted by {poster}.", pays(row), term_of(row, now_ic));
    let mut lines = vec![maybe(text, if escort { None } else { takes(row) })];
    lines.extend(details(row));
    if on_route {
        let ends = "It ends at the port that is set on the Sailing tab.";
        lines.push(line(ends));
    }
    if row["for_operation"].is_number() {
        lines.push(line("It is work for the Isidis operation."));
    }
    if escort {
        lines.extend(guards(row));
    }
    lines
}

fn term_of(row: &Value, now_ic: Option<i64>) -> String {
    let term = &row["term"];
    match term["kind"].as_str() {
        Some("from_acceptance") => {
            let span = ic_span(term["term_ic_secs"].as_i64());
            format!(" It must be done within {span} of taking it.")
        }
        Some("by") => {
            let span = ic_span(until(term, "deadline_ic", now_ic));
            format!(" It must be done within {span}.")
        }
        Some("on_performance") => " It is paid when it is done.".to_owned(),
        Some("daily") => String::new(),
        _ => " When it must be done is unknown.".to_owned(),
    }
}

/// The act that takes a job, begins the talk about a fare, or writes to somebody who offers to work.
fn takes(row: &Value) -> Option<BayAct> {
    let job = said(row, "job", "");
    let gate = Gate::of(row, "can_take");
    let verb = match row["kind"].as_str()? {
        "crew" => {
            let who = name_of(&row["poster"]);
            return (who != UNKNOWN).then(|| BayAct {
                names: format!("Write a page to {who}"),
                command: format!("page {who}="),
                gate: Gate::Open,
            });
        }
        "passage" => {
            let who = name_of(&about_of(row)["traveler"]);
            return Some(BayAct {
                names: format!("Ask {who} what they pay"),
                command: format!("+passage/offer {job}"),
                gate,
            });
        }
        "haul" => "+haul/accept",
        "survey" => "+survey/accept",
        "retrieval" => "+salvage/accept",
        _ => return None,
    };
    Some(taking(row, gate, "", format!("{verb} {job} go")))
}

/// Taking a job, with what it pays and what the player leaves for it.
fn taking(row: &Value, open: Gate, how: &str, command: String) -> BayAct {
    let pay = price(row, "pay", false);
    let bond = (!is_null(row, "bond_minor")).then(|| price(row, "bond", false));
    let gate = priced(priced(open, &pay), bond.as_deref().unwrap_or(&pay));
    let costs = bond.map_or_else(String::new, |bond| format!(", and leave a bond of {bond}"));
    let does = format!(
        "Take {} {}{how}",
        said(row, "kind", ""),
        said(row, "job", "")
    );
    BayAct {
        names: deed(&does, &format!(" for {pay}{costs}"), &gate),
        command,
        gate,
    }
}

/// The ships and rigs that the player could guard her with.
fn guards(row: &Value) -> Vec<BayLine> {
    let Some(rows) = list_of(&about_of(row)["with"]) else {
        let unknown = "Which of your ships and rigs can guard her is unknown.";
        return vec![line(unknown)];
    };
    if rows.is_empty() {
        return vec![line(match Gate::of(row, "can_take") {
            Gate::Shut(why) => why,
            _ => "You have nothing that can guard her.".to_owned(),
        })];
    }
    let rows = rows.iter().map(|guard| {
        let id = said(guard, "hull_id", "");
        let name = format!("{} ({id})", said(guard, "hull_name", ""));
        let command = format!("+escort/accept {} with={id} go", said(row, "job", ""));
        let gate = Gate::of(guard, "can_take");
        let act = taking(row, gate, &format!(" with {name}"), command);
        act_line(format!("Guard with {name}"), act)
    });
    rows.collect()
}

// ---- The player's own jobs -----------------------------------------------------------------------

/// The jobs that the player posted or took. `now_ic` is that of the answer.
fn work_desk(work: &Value, now_ic: Option<i64>) -> Vec<Group> {
    groups_of("Your work", work, "You have no job under way.", |row| {
        (job_title(row), work_lines(row, now_ic))
    })
}

/// Whether the player has this part in a job. While their parts are unknown, the gate alone decides.
fn plays(row: &Value, role: &str) -> bool {
    row["roles"]
        .as_array()
        .is_none_or(|roles| roles.iter().any(|r| r == role))
}

fn work_lines(row: &Value, now_ic: Option<i64>) -> Vec<BayLine> {
    let left = until(row, "deadline_ic", now_ic);
    let left = if is_null(row, "deadline_ic") {
        String::new()
    } else if left.is_some_and(|left| left <= 0) {
        " Its time is over.".to_owned()
    } else if is_null(row, "taker") {
        format!(" It waits {} more for a taker.", ic_span(left))
    } else {
        format!(" {} left.", ic_span(left))
    };
    let stage = said(row, "stage_text", UNKNOWN);
    let stands = format!("{} Stage: {stage}.{left}", parties(row));
    let mut lines = vec![
        maybe(stands, delivery(row)),
        maybe(pays(row), withdrawal(row)),
    ];
    lines.extend(details(row));
    lines
}

/// `Shipper posted it, and you took it.` An organization's part is told by its name.
fn parties(row: &Value) -> String {
    let who = |role: &str| {
        let party = &row[role];
        let is_theirs = row["roles"].is_array() && plays(row, role);
        if is_theirs && party["kind"] != "organization" {
            "you".to_owned()
        } else {
            name_of(party)
        }
    };
    let took = if is_null(row, "taker") {
        "nobody has taken it yet".to_owned()
    } else {
        format!("{} took it", who("taker"))
    };
    format!("{} posted it, and {took}.", capital(&who("poster")))
}

/// Handing the goods over is the taker's alone. Whoever posted the haul has no such act (B-251).
fn delivery(row: &Value) -> Option<BayAct> {
    let job = said(row, "job", "");
    let is_theirs = row["kind"] == "haul" && plays(row, "taker");
    is_theirs.then(|| BayAct {
        names: format!("Deliver haul {job} at {}", port_of(&about_of(row)["to"])),
        command: format!("+haul/deliver {job} go"),
        gate: Gate::of(row, "can_deliver"),
    })
}

fn withdrawal(row: &Value) -> Option<BayAct> {
    let job = said(row, "job", "");
    let gate = Gate::of(row, "can_withdraw");
    let (names, command) = match row["kind"].as_str()? {
        "survey" => {
            let poster = name_of(&row["poster"]);
            let names = format!("Give up survey {job}, and its pay goes back to {poster}");
            (names, format!("+survey/cancel {job} go"))
        }
        kind @ ("haul" | "escort") if plays(row, "poster") => {
            let names = format!("Withdraw {kind} {job}, and its pay comes back");
            (names, format!("+{kind}/withdraw {job} go"))
        }
        _ => return None,
    };
    Some(BayAct {
        names,
        command,
        gate,
    })
}

// ---- Crew ----------------------------------------------------------------------------------------

const FOR_HIRE: &str = "For hire in this room";

/// What somebody earns, or none when the port has nobody to pay it to.
fn wage_of(row: &Value) -> Option<String> {
    let none = is_null(row, "payee") || is_null(row, "daily_wage_minor");
    (!none).then(|| format!("{} an IC day", price(row, "daily_wage", false)))
}

/// The people for hire in the room where the player stands.
fn for_hire_desk(people: &Value) -> Group {
    let mut lines = notes_of(people, "Nobody here is for hire.");
    let rows = list_of(people).into_iter().flatten().map(|row| {
        let person = &row["person"];
        let name = name_of(person);
        let terms = said(row, "terms_hash", UNKNOWN);
        let gate = Gate::of(row, "can_hire");
        let (gate, pay, figures) = match wage_of(row) {
            None => (gate, "no wage".to_owned(), " for no wage".to_owned()),
            Some(wage) => (
                priced(gate, &price(row, "daily_wage", false)),
                format!("{wage}, paid to {}", name_of(&row["payee"])),
                format!(" for {wage}"),
            ),
        };
        let gate = if gate == Gate::Open && terms == UNKNOWN {
            Gate::Shut("The server did not send the terms.".to_owned())
        } else {
            gate
        };
        let hire = BayAct {
            names: deed(&format!("Hire {name}"), &figures, &gate),
            command: format!("+sortie/hire {}={terms}", said(person, "id", "")),
            gate,
        };
        act_line(format!("{name}, {}: {pay}", skills(row)), hire)
    });
    lines.extend(rows);
    (FOR_HIRE.to_owned(), lines)
}

/// The people whom the player has hired.
fn crew_desk(crew: &Value) -> Vec<Group> {
    groups_of("Your crew", crew, "You have hired nobody.", |row| {
        let (name, id) = (name_of(&row["person"]), said(&row["person"], "id", ""));
        let lines = hire_lines(row, &name, &id);
        (format!("{name} ({id})"), lines)
    })
}

fn hire_lines(row: &Value, name: &str, id: &str) -> Vec<BayLine> {
    let arrears = price(row, "arrears", false);
    let owed = if row["arrears_minor"] == 0 {
        String::new()
    } else if arrears == UNKNOWN {
        " Whether you owe any is unknown.".to_owned()
    } else {
        format!(" You owe {arrears} of wages.")
    };
    let pay = wage_of(row).map_or_else(
        || "No wage is charged.".to_owned(),
        |wage| format!("The wage is {wage}, paid to {}.", name_of(&row["payee"])),
    );
    let act = |names: String, verb: &str| BayAct {
        names,
        command: format!("+sortie/{verb} {id}"),
        gate: Gate::of(row, &format!("can_{verb}")),
    };
    let hired = port_of(&row["hired_in"]);
    vec![
        line(format!("{}, hired at {hired}.", capital(&skills(row)))),
        act_line(
            format!("{pay}{owed}"),
            act(
                format!("End the hire of {name} and settle the last wage"),
                "discharge",
            ),
        ),
        line(format!("Now {}.", place_of(&row["location"]))),
        act_line(
            "A place aboard your ship".to_owned(),
            act(format!("Call {name} aboard your ship"), "board"),
        ),
        act_line(
            "The way out of a unit".to_owned(),
            act(format!("Ask {name} to leave the unit"), "unseat"),
        ),
    ]
}

fn place_of(at: &Value) -> String {
    let named = |name: &str, id: &str| format!("{} ({})", said(at, name, ""), said(at, id, ""));
    match at["kind"].as_str() {
        Some("port") => format!("in port at {}", port_of(at)),
        Some("ship") => format!("aboard {}", named("hull_name", "hull_id")),
        Some("unit") => format!("in {}", named("unit_name", "unit_id")),
        Some("captured") => "captured".to_owned(),
        Some("elsewhere") => "elsewhere".to_owned(),
        _ => "in a place that is unknown".to_owned(),
    }
}

// ---- Passengers ----------------------------------------------------------------------------------

/// The passages that the player agreed on as a captain.
fn passengers_desk(passengers: &Value) -> Vec<Group> {
    let empty = "You have agreed on no passage.";
    groups_of("Your passengers", passengers, empty, |row| {
        let (name, npc) = (said(row, "npc_name", ""), said(row, "npc_id", ""));
        let phase = row["phase"].as_str();
        let live = matches!(phase, Some("booked" | "aboard"));
        let left = if live {
            let left = row["remaining_deadline_ic_secs"].as_i64();
            format!(" {} left.", ic_span(left))
        } else {
            String::new()
        };
        let stands = match phase {
            Some("booked") => "Booked on".to_owned(),
            Some("aboard") => "Aboard".to_owned(),
            Some("delivered") => "Arrived on".to_owned(),
            Some("canceled") => "Canceled on".to_owned(),
            _ => format!("{}:", capital(&said(row, "phase", UNKNOWN))),
        };
        let hull = format!(
            "{} ({})",
            said(row, "hull_name", ""),
            said(row, "hull_id", "")
        );
        let ship = format!("{stands} {hull}, from {}.{left}", port_of(&row["from"]));
        let invite = BayAct {
            names: format!("Invite {name} aboard"),
            command: format!("+passage/board {npc}"),
            gate: Gate::of(row, "can_board"),
        };
        let cancel = BayAct {
            names: format!("Cancel the passage of {name}, and the fare goes back to them"),
            command: format!("+passage/cancel {npc}"),
            gate: Gate::of(row, "can_cancel"),
        };
        let fare = price(row, "fare", false);
        let fare = format!("The fare is {fare}, {}.", fare_state(row));
        let lines = vec![
            maybe(ship, (phase == Some("booked")).then_some(invite)),
            maybe(fare, live.then_some(cancel)),
        ];
        (format!("{name} to {}", port_of(&row["to"])), lines)
    })
}

fn fare_state(row: &Value) -> &'static str {
    if row["phase"] == "canceled" {
        "and it goes back"
    } else if row["paid"] == true {
        "and it is paid"
    } else {
        match row["fare_reserved"].as_bool() {
            Some(true) => "held until they arrive",
            Some(false) => "and it is not held yet",
            None => "and whether it is held is unknown",
        }
    }
}

// ---- Salvage -------------------------------------------------------------------------------------

/// The salvaged hulls that the player has a part in. `now_utc` is that of the answer.
fn salvage_desk(salvage: &Value, now_utc: Option<i64>) -> Vec<Group> {
    let custody = &salvage["custody"];
    let empty = "You have a part in no salvage claim.";
    groups_of("Salvage claims", custody, empty, |row| {
        let (name, id) = (said(row, "hull_name", ""), said(row, "hull_id", ""));
        let lines = custody_lines(row, &name, &id, now_utc);
        (format!("{name} ({id})"), lines)
    })
}

fn custody_lines(row: &Value, name: &str, id: &str, now_utc: Option<i64>) -> Vec<BayLine> {
    let part = match words_in(&row["roles"]) {
        None => UNKNOWN.to_owned(),
        Some(roles) if roles.is_empty() => "you were told of the claim".to_owned(),
        Some(roles) => {
            let parts = roles.into_iter().map(|role| match role.as_str() {
                "custodian" => "you hold her".to_owned(),
                "title" => "you answer for the title that she had".to_owned(),
                "landholder" => "she lay on your block".to_owned(),
                "evidence" => "you hold evidence of the recovery".to_owned(),
                _ => role,
            });
            parts.collect::<Vec<_>>().join(", ")
        }
    };
    let carrier = said(row, "carrier_name", "");
    let place = if row["in_space"] == true {
        format!("She is in space with {carrier}.")
    } else {
        format!("{carrier} brought her to {}.", port_of(row))
    };
    let file = Gate::of(row, "can_file");
    // One of the two gates is null for everybody.
    let claim = if file == Gate::NotOffered {
        BayAct {
            names: format!("Contest the claim on {name}"),
            command: format!("+salvage/contest {id} go"),
            gate: Gate::of(row, "can_contest"),
        }
    } else {
        BayAct {
            names: format!("File your claim on {name}"),
            command: format!("+salvage/claim {id} go"),
            gate: file,
        }
    };
    vec![
        line(format!("Your part: {part}.")),
        line(place),
        act_line(claim_of(row, now_utc), claim),
    ]
}

fn claim_of(row: &Value, now_utc: Option<i64>) -> String {
    match row["claim_status"].as_str() {
        Some("owed") => return "No claim on her is filed yet.".to_owned(),
        Some("filed") => {}
        _ => return "Whether a claim on her is filed is unknown.".to_owned(),
    }
    let ends = until(row, "claim_window_ends_utc", now_utc);
    let window = if row["claim_window_paused"] == true {
        "The time to contest it is paused".to_owned()
    } else if is_null(row, "claim_window_ends_utc") || ends.is_some_and(|ends| ends <= 0) {
        "The time to contest it is over".to_owned()
    } else {
        format!("It can be contested for {} more", real_span(ends))
    };
    format!(
        "The claim is filed, contract #{}. {window}. Contests: {}.",
        said(row, "claim_contract_id", ""),
        said(row, "claim_contest_count", UNKNOWN)
    )
}

/// A time of the real clock.
fn real_span(secs: Option<i64>) -> String {
    let (count, unit) = match secs {
        None => return "an unknown time".to_owned(),
        Some(secs) if secs >= DAY => (secs / DAY, "day"),
        Some(secs) if secs >= 3_600 => (secs / 3_600, "hour"),
        Some(secs) => (secs.saturating_add(59) / 60, "minute"),
    };
    let plural = if count == 1 { "" } else { "s" };
    format!("{count} {unit}{plural}")
}

const USED_HULLS: &str = "Restored hulls for sale";

/// What the recovery houses have restored and sell.
fn used_hulls_desk(hulls: &Value) -> Group {
    let mut lines = notes_of(hulls, "No recovery house has a hull for sale.");
    let rows = list_of(hulls).into_iter().flatten().map(|row| {
        let id = said(row, "hull_id", "");
        let name = format!("{} ({id})", said(row, "hull_name", ""));
        let (house, cost) = (said(row, "house_name", ""), price(row, "price", false));
        let gate = priced(Gate::of(row, "can_buy"), &cost);
        let figures = format!(" from {house} for {cost}");
        let buy = BayAct {
            names: deed(&format!("Buy {name}"), &figures, &gate),
            command: format!("+salvage/buy {id} go"),
            gate,
        };
        let (class, port) = (said(row, "class", ""), port_of(row));
        act_line(
            format!("{name}, {class}, at {port}: {cost} from {house}"),
            buy,
        )
    });
    lines.extend(rows);
    (USED_HULLS.to_owned(), lines)
}

#[cfg(test)]
mod tests;
