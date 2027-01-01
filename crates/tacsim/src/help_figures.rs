//! **The figures the help pages quote, held to the constants that decide them** (doc 53 unit
//! CL.5, Q-53-3: the help owns rules text, and a number in it is pinned by a test or the page
//! names the verb that prints the live value).
//!
//! One table: each row is a help page and a phrase of it **built from the constants**, so a
//! constant that moves makes a phrase the page does not carry. The phrase is looked for with the
//! page's line breaks and table padding read as single spaces. Constants that belong to another
//! crate are pinned by that crate's own `help_figures` test.

#![cfg(test)]

use serde_json::Value;

use crate::arena::core::{ClassTable, CoreClass, CoreProfile};
use crate::config::{FieldConfig, MindsConfig};

/// A help page's text by name.
macro_rules! pages {
    ($($name:literal),+ $(,)?) => {
        [$(($name, include_str!(concat!("../../../docs/help/", $name, ".md")))),+]
    };
}

/// A content file's one definition.
macro_rules! content {
    ($path:literal) => {
        definition(include_str!(concat!("../content/", $path)))
    };
}

/// `text` with every run of white space as one space.
fn flat(text: &str) -> String {
    text.split_whitespace().collect::<Vec<_>>().join(" ")
}

/// The `def` of a pack's one entry.
fn definition(text: &str) -> Value {
    let pack: Value = serde_json::from_str(text).expect("the content file is JSON");
    pack.get("entries")
        .and_then(Value::as_object)
        .and_then(|entries| entries.values().next())
        .and_then(|entry| entry.get("def"))
        .cloned()
        .expect("the pack has one definition")
}

/// The whole number at `path` in `value`.
fn number(value: &Value, path: &str) -> u64 {
    value.pointer(path).and_then(Value::as_u64).expect(path)
}

/// A small number as the pages write it.
fn word(n: impl TryInto<usize>) -> &'static str {
    const WORDS: [&str; 21] = [
        "none",
        "one",
        "two",
        "three",
        "four",
        "five",
        "six",
        "seven",
        "eight",
        "nine",
        "ten",
        "eleven",
        "twelve",
        "thirteen",
        "fourteen",
        "fifteen",
        "sixteen",
        "seventeen",
        "eighteen",
        "nineteen",
        "twenty",
    ];
    n.try_into()
        .ok()
        .and_then(|n| WORDS.get(n))
        .copied()
        .unwrap_or("a number past twenty")
}

/// `n` with a comma between the thousands.
fn commas(n: impl TryInto<u64>) -> String {
    let n = n.try_into().unwrap_or(u64::MAX);
    if n >= 1_000 {
        format!("{},{:03}", n / 1_000, n % 1_000)
    } else {
        n.to_string()
    }
}

/// Whole IC days in `seconds`.
fn days(seconds: i64) -> i64 {
    assert_eq!(
        seconds % 86_400,
        0,
        "{seconds} s is no whole number of days"
    );
    seconds / 86_400
}

/// One class's row of the table in `help mindcraft-reference`.
fn class_row(name: &str, row: CoreProfile) -> String {
    let period = match row.think_ms {
        1_000 => "1".to_owned(),
        ms => format!("{}", ms as f64 / 1_000.0),
    };
    format!(
        "| {name} | {period} s | {} | {} | {} | {} | {} | {} | {} |",
        commas(row.ops),
        row.rows,
        row.odds_rows,
        row.memory_keys,
        row.line_to,
        row.slots,
        row.profiles,
    )
}

/// Assert that every phrase stands on its page.
fn hold(rows: Vec<(&'static str, String)>) {
    let pages = pages![
        "bay",
        "clocks",
        "cockpit",
        "coop",
        "detachments",
        "exchange",
        "faction",
        "field",
        "getting-started",
        "hardware",
        "house-minds",
        "law",
        "mind-licenses",
        "mindcraft-reference",
        "minds",
        "mining",
        "npc",
        "ooc",
        "ports",
        "quests",
        "ships",
        "simulator",
        "space",
        "trade",
        "travel",
    ];
    let mut wrong = Vec::new();
    for (page, phrase) in rows {
        let text = pages
            .iter()
            .find(|(name, _)| *name == page)
            .map(|(_, text)| flat(text))
            .unwrap_or_default();
        if !text.contains(&flat(&phrase)) {
            wrong.push(format!("help {page} does not say: {phrase}"));
        }
    }
    assert!(
        wrong.is_empty(),
        "a constant and the help disagree; correct the page:\n{}",
        wrong.join("\n")
    );
}

/// The simulator, minds and hardware pages.
#[test]
fn the_help_quotes_the_arena_as_it_is() {
    use crate::arena::damage::{BEAM_ARMOR_PERMILLE, PREDICTION_SLACK_CELLS};
    use crate::arena::mind::{MIND_INTENTS_MAX, MIND_STRIKES_TO_DROP, STOCK_MEMORY_LIMITS};
    use crate::arena::resolution::COMPONENT_EFFECTS;
    use crate::definitions::unit::COMPONENT_HITS;
    use crate::launch::content::{GRACE_SECONDS, HOUSE_OWNER_TERM_SECONDS, TERM_SECONDS};
    use crate::match_::ship_sim;
    use crate::minds::{card, fees, kernels, workshop::author_rules};

    let sight = content!("sensors/visual_mk1.json");
    let pod = content!("sensors/ecm_mk1.json");
    let rack = content!("weapons/missile_lr.json");
    let budget = number(&sight, "/max_attenuation");
    let table = ClassTable::STOCK;
    let slots = |class| word(table.row(class).slots);
    let odd = |permille: u16| word(1_000 / permille);
    let bay = |unit: &str| {
        let spec = ship_sim::ShipSimSpec::for_unit(unit);
        (word(spec.max_pods), word(spec.max_ai_per_side))
    };
    assert_eq!(
        COMPONENT_EFFECTS.sensor.damaged_range_permille, 500,
        "half as far"
    );
    assert_eq!(
        COMPONENT_EFFECTS.power.damaged_heat_permille, 500,
        "half the heat"
    );
    assert_eq!(COMPONENT_EFFECTS.core.jammed_classes_lost, 1);
    assert_eq!(COMPONENT_EFFECTS.core.damaged_classes_lost, 1);
    assert_eq!(1_000 / BEAM_ARMOR_PERMILLE, 5, "a fifth on armor");
    assert_eq!(
        number(&sight, "/share_range_cells"),
        number(&content!("sensors/thermal_mk1.json"), "/share_range_cells")
    );
    assert_eq!(bay("dray"), bay("dray_p"));
    for naval in ["halcyon", "raider_heavy"] {
        assert_eq!(bay("corvette"), bay(naval));
    }
    // The author's rule terms, at their bounds and one past each.
    for (term, stands) in [
        ("hit within 300s", true),
        ("hit within 301s", false),
        ("hostiles >= 24", true),
        ("hostiles >= 25", false),
    ] {
        let rule = author_rules::parse(&format!("FIRE cannon WHEN {term}"), 100);
        assert_eq!(rule.is_ok(), stands, "{term}");
    }
    hold(vec![
        (
            "cockpit",
            format!(
                "receiver degraded: {} of {budget} through cover, {}% reach",
                budget - number(&pod, "/jamming/attenuation_cost"),
                number(&pod, "/jamming/signature_permille") / 10
            ),
        ),
        (
            "cockpit",
            format!(
                "between teammates up to {} m apart",
                number(&sight, "/share_range_cells") * 10
            ),
        ),
        (
            "cockpit",
            format!("moved more than a cell ({} m)", PREDICTION_SLACK_CELLS * 10),
        ),
        (
            "cockpit",
            format!(
                "The 105 mm cannon {}, a missile {}, the 30 mm autocannon {} ({} rounds a pull), \
                 the coaxial machine gun {} ({} a pull) and the laser {}, of which",
                number(&content!("ammunition/he_105.json"), "/damage"),
                number(&content!("ammunition/missile_round.json"), "/damage"),
                number(&content!("ammunition/ap_30.json"), "/damage"),
                word(number(
                    &content!("weapons/autocannon_30.json"),
                    "/burst_rounds"
                )),
                number(&content!("ammunition/ball_762.json"), "/damage"),
                word(number(&content!("weapons/mg_coax.json"), "/burst_rounds")),
                number(&content!("ammunition/laser_charge.json"), "/damage"),
            ),
        ),
        (
            "cockpit",
            format!(
                "one time in {} it jams a part there, and one time in {} it damages one",
                odd(COMPONENT_HITS.jam_permille),
                odd(COMPONENT_HITS.damage_permille)
            ),
        ),
        (
            "cockpit",
            format!(
                "{} with no core, {} at Class I, {} at Class II and {} at Class III",
                slots(CoreClass::Zero),
                slots(CoreClass::I),
                slots(CoreClass::II),
                slots(CoreClass::III)
            ),
        ),
        (
            "simulator",
            format!(
                "badly inside {} m and is accurate past it, out to {} km",
                number(&rack, "/bands/0/max_range_cm") / 100,
                number(&rack, "/bands/1/max_range_cm") / 100_000
            ),
        ),
        (
            "simulator",
            format!(
                "one line at {} points",
                word(crate::match_::tutorial::HINT_LINES.len())
            ),
        ),
        (
            "simulator",
            format!(
                "A Dray or a Dray-P has {} pods and up to {} machines a side; a naval hull has \
                 {} pods and up to {} a side",
                bay("dray").0,
                bay("dray").1,
                bay("corvette").0,
                bay("corvette").1
            ),
        ),
        (
            "simulator",
            format!("(the last {} runs)", word(ship_sim::MAX_SHIP_HISTORY)),
        ),
        (
            "simulator",
            format!("the top {} in each drill", ship_sim::MAX_ENTRIES_PER_DRILL),
        ),
        (
            "simulator",
            format!("shoots at gunnery {}", ship_sim::DEFAULT_GUNNERY),
        ),
        ("simulator", {
            let ids: Vec<&str> = ship_sim::TOURNAMENT_DRILLS.iter().map(|d| d.id).collect();
            let (last, rest) = ids.split_last().expect("there are drills");
            format!("{} or {last}", rest.join(", "))
        }),
        (
            "minds",
            format!(
                "They think at Class {} as shipped",
                MindsConfig::default().fill_class.as_str()
            ),
        ),
        (
            "mindcraft-reference",
            class_row("No core (the ROM)", table.row(CoreClass::Zero)),
        ),
        (
            "mindcraft-reference",
            class_row("Class I", table.row(CoreClass::I)),
        ),
        (
            "mindcraft-reference",
            class_row("Class II", table.row(CoreClass::II)),
        ),
        (
            "mindcraft-reference",
            class_row("Class III", table.row(CoreClass::III)),
        ),
        (
            "mindcraft-reference",
            format!(
                "Every think pays {} before its first line. Plain fields and station calls cost \
                 nothing extra, and most reads cost {} to {}. The dear calls are `best_hostile` \
                 ({}, and {} for each contact), `line_to` ({}) and the route finders, such as \
                 `stand_off_cell` and `patrol_step` ({} each). `terrain_at` costs {} and may be \
                 called {} times in a think",
                fees::FEE_THINK,
                fees::FEE_READ,
                fees::FEE_SPOT,
                fees::FEE_HOSTILE_BASE,
                fees::FEE_HOSTILE_ROW,
                fees::FEE_LINE_TO,
                fees::FEE_NAV,
                fees::FEE_TERRAIN,
                kernels::TERRAIN_CALLS_MAX
            ),
        ),
        (
            "mindcraft-reference",
            format!("A think may make {MIND_INTENTS_MAX} of these calls"),
        ),
        (
            "mindcraft-reference",
            format!("{MIND_STRIKES_TO_DROP} faults in a row drop the hull"),
        ),
        (
            "mindcraft-reference",
            format!("all {} of Standard's fields", card::CARD_FIELDS.len()),
        ),
        (
            "mindcraft-reference",
            format!(
                "A key is 1 to {} plain characters. A value is a whole number, true or false, a \
                 word of at most {} characters, or a list of at most {} whole numbers",
                STOCK_MEMORY_LIMITS.key_chars,
                STOCK_MEMORY_LIMITS.string_bytes,
                STOCK_MEMORY_LIMITS.array_len
            ),
        ),
        ("mindcraft-reference", "seconds; 300 at most".to_owned()),
        ("mindcraft-reference", "hostiles; 24 at most".to_owned()),
        (
            "mind-licenses",
            format!(
                "runs {} days with {} of Grace, and so does a paid House license",
                days(TERM_SECONDS),
                days(GRACE_SECONDS)
            ),
        ),
        (
            "house-minds",
            format!(
                "runs {} game days, then {} days of Grace",
                days(HOUSE_OWNER_TERM_SECONDS),
                days(GRACE_SECONDS)
            ),
        ),
        (
            "house-minds",
            format!("House license runs {} game days", days(TERM_SECONDS)),
        ),
        (
            "hardware",
            format!(
                "by its object number, for {} IC days",
                days(crate::hardware::sale::resale::OFFER_IC_SECONDS)
            ),
        ),
        (
            "law",
            format!(
                "up to {} cr",
                commas(MindsConfig::default().fine_cap_minor / 100)
            ),
        ),
        (
            "law",
            format!(
                "from mind licenses for {} IC days",
                MindsConfig::default().revocation_ic_days
            ),
        ),
    ]);
}

/// The ports, trade, law and space pages.
#[test]
fn the_help_quotes_the_corridor_as_it_is() {
    use crate::port::bay_work::{CARRIER_TIME_FACTOR, scrap};
    use crate::port::{law_report, record, seized};
    use crate::space::{commands, docking, picket, tick};
    use crate::surface::{retrieval, security};

    let lane: Value = serde_json::from_str(include_str!("../content/lane/ceres_phobos.json"))
        .expect("the lane is JSON");
    let quests: Value =
        serde_json::from_str(include_str!("../content/quests/guided_onboarding.json"))
            .expect("the quests are JSON");
    let entries = |pack: &Value| {
        pack.get("entries")
            .and_then(Value::as_object)
            .cloned()
            .expect("the pack has entries")
    };
    let terms = |region: &str, polity: &str| {
        lane.pointer("/entries/regions/def/rows")
            .and_then(Value::as_array)
            .and_then(|rows| {
                rows.iter()
                    .find(|row| row.get("id").and_then(Value::as_str) == Some(region))
            })
            .and_then(|row| row.pointer(&format!("/terms/{polity}")))
            .cloned()
            .expect("the region has the polity's terms")
    };
    let kirkwood = terms("kirkwood_approach", "republic");
    let isidis = terms("isidis", "republic");
    let restricted: Vec<Value> = terms("ceres", "freeport")
        .get("restricted")
        .and_then(Value::as_array)
        .cloned()
        .expect("Ceres restricts goods");
    assert_eq!(restricted.len(), 1, "help law names one restricted good");
    assert_eq!(
        restricted
            .first()
            .and_then(|row| row.get("good"))
            .and_then(Value::as_str),
        Some("strategic_ore")
    );
    let sites = entries(&lane)
        .values()
        .filter(|entry| entry.pointer("/def/site").is_some())
        .count();
    let ports = word(crate::ic_return::PORTS.len());
    let reference = |good: &str| {
        let minor = number(
            &lane,
            &format!("/entries/ceres_port/def/programme/reference_minor/{good}"),
        );
        format!("{}.{:02}cr", minor / 100, minor % 100)
    };
    let fine = format!(
        "fine is {} cr a tonne, at least {} cr",
        picket::CUSTOMS_FINE_MAJOR_PER_TONNE,
        commas(picket::CUSTOMS_FINE_MIN_MAJOR)
    );
    let grace = retrieval::DEBT_GRACE_IC_DAYS;
    let window = retrieval::RETRIEVAL_WINDOW_IC_DAYS;
    assert_eq!(law_report::REPORT_WINDOW_IC_S, 86_400, "one IC day");
    assert_eq!(scrap::CEILING_DIVISOR, 5, "at most a fifth");
    assert_eq!(crate::services::haul::HAUL_BOND_PERMILLE, 250, "a quarter");
    assert_eq!(docking::DOCK_GATE_MAX_ANG_RATE_MDEG_S, 500, "half a degree");
    assert_eq!(commands::MAX_TOW_DRY_MASS_RATIO, 2, "twice");
    hold(vec![
        ("ports", format!("The corridor has {ports} ports")),
        ("ooc", format!("the {ports} ports and the way in")),
        (
            "getting-started",
            format!("\"help ports\" the {ports} ports"),
        ),
        ("npc", format!("At the {ports} ports")),
        ("law", format!("the {fine}")),
        ("space", format!("The {fine}")),
        (
            "law",
            format!(
                "paid {}% of it, and a buyer",
                security::REPORT_REWARD_PERMILLE / 10
            ),
        ),
        ("law", format!("a debt with {grace} IC days of grace")),
        (
            "law",
            format!("cannot cover is a debt with {grace} IC days of grace. Past that it counts"),
        ),
        (
            "law",
            format!(
                "{} points for a private sale that is reported, {} for a hold fine you do not \
                 pay on the spot, and {} for running the picket",
                -record::SALE_STANDING,
                -record::UNPAID_AUDIT_STANDING,
                -record::RUN_STANDING
            ),
        ),
        (
            "law",
            format!("At {} or lower", record::RESTRICTED_AT_OR_BELOW),
        ),
        (
            "law",
            format!(
                "{}% of the cargo's catalog value, at least {} cr",
                number(&kirkwood, "/transit_duty_permille") / 10,
                number(&kirkwood, "/transit_floor_major")
            ),
        ),
        (
            "law",
            format!(
                "pays {}% of the goods' catalog value",
                number(&isidis, "/import_duty_permille") / 10
            ),
        ),
        (
            "law",
            format!(
                "at {}% of their catalog price",
                seized::SEIZED_PRICE_PERMILLE / 10
            ),
        ),
        (
            "space",
            format!(
                "under {} m/s against the corvette",
                picket::HEAVE_TO_REL_VEL_MMPS / 1_000
            ),
        ),
        (
            "space",
            format!(
                "more than {} km from the corvette",
                picket::PICKET_RUN_BOUNDARY_M / 1_000
            ),
        ),
        (
            "space",
            format!("costs you {} points of standing", -record::RUN_STANDING),
        ),
        (
            "space",
            format!(
                "({} permille), and for an outer body, or from a berth, at {} permille",
                crate::port::passage::MIN_THROTTLE_PERMILLE,
                crate::port::passage::MIN_EXPEDITION_THROTTLE_PERMILLE
            ),
        ),
        (
            "space",
            format!(
                "no more than {} m/s of relative speed",
                docking::MAX_DOCKING_INIT_REL_SPEED_MMPS / 1_000
            ),
        ),
        (
            "space",
            format!(
                "no more than {} mm from the collar; no more than {} mm off its line each way, \
                 sliding at no more than {} mm/s; nose within {} degrees and roll within {}, \
                 turning at no more than half a degree a second; and closing at {} to {} mm/s",
                docking::DOCK_GATE_RANGE_Z_MM,
                crate::space::DOCK_GATE_LATERAL_MM,
                docking::DOCK_GATE_MAX_LAT_VEL_MMPS,
                crate::space::DOCK_GATE_ATTITUDE_MDEG / 1_000,
                crate::space::DOCK_GATE_ROLL_MDEG / 1_000,
                crate::space::DOCK_GATE_CLOSURE_MIN_MMPS,
                crate::space::DOCK_GATE_CLOSURE_MAX_MMPS
            ),
        ),
        (
            "space",
            format!(
                "loses {} points, and 1 more for each full {} mm/s above {}. You have {} real \
                 seconds",
                docking::COLLAR_SCRAPE_FRONT_ARMOR_DAMAGE,
                docking::COLLAR_SCRAPE_MMPS_PER_POINT,
                crate::space::DOCK_GATE_CLOSURE_MAX_MMPS,
                docking::DOCKING_SESSION_TIMEOUT_WALL_S
            ),
        ),
        (
            "faction",
            format!(
                "more than {} km from every foe for {} real seconds",
                tick::BREAK_OFF_M / 1_000,
                tick::BREAK_OFF_WALL_S
            ),
        ),
        (
            "clocks",
            format!(
                "bear on Isidis, {} segments each. **The Concession Review** moves once every {} \
                 IC days",
                crate::concession::CONCESSION_SEGMENTS,
                days(crate::concession::IC_MONTH_S)
            ),
        ),
        (
            "trade",
            format!(
                "once an IC week, by at most {}%",
                crate::port::price::STEP_PERMILLE / 10
            ),
        ),
        (
            "trade",
            format!(
                "fixed: {} and {} a tonne",
                reference("metal_ore"),
                reference("ice_ore")
            ),
        ),
        (
            "coop",
            format!(
                "metal ore ({}) and ice ore ({})",
                reference("metal_ore"),
                reference("ice_ore")
            ),
        ),
        (
            "exchange",
            format!(
                "runs {} Drays",
                word(
                    lane.pointer("/entries/ceres_port/def/hauler/hulls")
                        .and_then(Value::as_array)
                        .map_or(0, Vec::len)
                )
            ),
        ),
        (
            "exchange",
            format!(
                "at least {} cr, and a haul asks for a quarter",
                retrieval::MIN_RETRIEVAL_BOND_MINOR / 100
            ),
        ),
        (
            "exchange",
            format!(
                "within {window} IC days, or whoever took it does not deliver in {window} more"
            ),
        ),
        (
            "quests",
            format!(
                "Its {} quests come one after another",
                entries(&quests)
                    .iter()
                    .filter(|(id, entry)| {
                        id.starts_with("quest.guide_")
                            && entry.pointer("/def/allow_restart") == Some(&Value::Bool(true))
                    })
                    .count()
            ),
        ),
        ("bay", format!("takes {CARRIER_TIME_FACTOR} times as long")),
        (
            "bay",
            format!(
                "{}% of its reference price if sound and {}% if damaged or jammed",
                scrap::USED_INTACT_PERMILLE / 10,
                scrap::USED_WORN_PERMILLE / 10
            ),
        ),
        (
            "travel",
            format!(
                "{} of the lane's destinations are mining sites",
                capital(word(sites))
            ),
        ),
        (
            "travel",
            format!("{} are a short hop from Ceres", capital(word(sites - 1))),
        ),
        (
            "ships",
            format!("open ground: {} a short hop", word(sites - 1)),
        ),
    ]);
}

/// `text` with its first letter a capital.
fn capital(text: &str) -> String {
    let mut letters = text.chars();
    letters.next().map_or_else(String::new, |first| {
        first.to_uppercase().chain(letters).collect()
    })
}

/// The field, mining and detachment pages.
#[test]
fn the_help_quotes_the_ground_as_it_is() {
    use crate::config::CLAIM_WINDOW_IC_DAYS;
    use crate::detachment::crew::wages;
    use crate::port::{house_sweep, tv};
    use crate::surface::address::Scheme;
    use crate::surface::geology::{MAX_FAMILIES_PER_POCKET, Word};
    use crate::surface::{claim, opening, presence, retrieval, salvage, security};

    let field = FieldConfig::default();
    let raiders: Vec<_> = crate::field::raiders::raiders()
        .expect("the raiders read")
        .into_iter()
        .filter_map(|def| def.director)
        .collect();
    let raid = raiders.first().copied().expect("a raider has a schedule");
    for other in &raiders {
        assert_eq!(*other, raid, "help field gives both sites one schedule");
    }
    let battery: Value = serde_json::from_str(include_str!("../content/tools/battery_mk1.json"))
        .expect("it is JSON");
    let commons: Value = serde_json::from_str(include_str!("../content/lane/ceres_phobos.json"))
        .expect("the lane is JSON");
    let worked = number(
        &commons,
        "/entries/commons_port/def/site/blocks/A/worked_permille",
    );
    assert_eq!(worked, 400, "two fifths of the ore");
    assert_eq!(field.raid_lost_permille, 500, "half its hulls");
    let wide = Scheme::WIDEST;
    let holds = |word: Word| word.tonnes_range();
    let left = tv::WRITE_OFF_LEFT_IC_DAYS;
    assert_eq!(tv::WEAR_FREE_DIVISOR, 10, "help field: a tenth of the hull");
    let reroll = opening::DEFAULT_ORE_REROLL_IC_DAYS;
    // A kilometer over regolith is 100 cells of 10 m.
    let regolith_km = crate::surface::drive::cu_of_cost(
        100 * 150,
        &crate::surface::drive::DriveRates {
            cu_per_nominal_cell: u32::try_from(number(
                &battery,
                "/role/battery/drive_cu_per_nominal_cell",
            ))
            .expect("a small rate"),
            max_speed_cms: 1,
        },
    )
    .expect("the charge fits");
    hold(vec![
        (
            "field",
            format!("puts one hull down every {} s", field.launch_cycle_s),
        ),
        (
            "field",
            format!(
                "Close is within {} m, near is out to {} m, far out to {} km",
                presence::SIGHT_CELLS * 10,
                presence::NEAR_CELLS * 10,
                presence::FAR_CELLS / 100
            ),
        ),
        (
            "field",
            format!(
                "remains within {} m of the rig go onto your map",
                salvage::SALVAGE_SCAN_CELLS * 10
            ),
        ),
        (
            "field",
            format!("its window runs out: {CLAIM_WINDOW_IC_DAYS} IC days"),
        ),
        (
            "field",
            format!(
                "an unlawful pickup {} cr, scrapping {} cr, a recovery {} cr",
                security::FINE_PICKUP_MAJOR,
                commas(security::FINE_SCRAP_MAJOR),
                commas(security::FINE_RECOVERY_MAJOR)
            ),
        ),
        (
            "field",
            format!(
                "Once its {} IC days of grace are over",
                retrieval::DEBT_GRACE_IC_DAYS
            ),
        ),
        (
            "field",
            format!("a wreck has lain {} IC days", house_sweep::SWEEP_IC_DAYS),
        ),
        (
            "field",
            format!("Silence for {} IC days is consent", claim::CONSENT_IC_DAYS),
        ),
        (
            "field",
            format!("raiders work {} sites", word(raiders.len())),
        ),
        (
            "field",
            format!(
                "{} or more units are out on the ground and the rigs there carry {} t of ore",
                raid.presence_flights,
                raid.ore_kg / 1_000
            ),
        ),
        (
            "field",
            format!("Up to {} armed hulls come down", raid.threat),
        ),
        (
            "field",
            format!(
                "half its hulls, after {} minutes in the field, or when no armed enemy has been \
                 in its reach for {} minutes",
                field.raid_field_s / 60,
                field.idle_demote_s / 60
            ),
        ),
        (
            "field",
            format!("at least {} IC hours after", raid.cooldown_ic_s / 3_600),
        ),
        (
            "field",
            format!(
                "nobody loads within {} IC days",
                days(i64::from(field.yield_hold_s))
            ),
        ),
        ("field", format!("lain out for {left} IC days")),
        ("ships", format!("a casualty or a wreck for {left} IC days")),
        ("mining", format!("after {left} IC days left out")),
        (
            "mining",
            format!(
                "A full battery is {} cu. The bay puts back {} cu an IC hour, and a kilometer \
                 over regolith takes {} cu",
                commas(number(&battery, "/role/battery/capacity_cu")),
                commas(number(
                    &battery,
                    "/role/battery/bay_recharge_cu_per_ic_hour"
                )),
                commas(regolith_km)
            ),
        ),
        (
            "mining",
            format!(
                "A lean pocket holds {} to {} t, a fair one {} to {} t and a rich one {} to {} t. \
                 No pocket holds more than {MAX_FAMILIES_PER_POCKET} kinds",
                holds(Word::Lean).0,
                holds(Word::Lean).1,
                holds(Word::Fair).0,
                holds(Word::Fair).1,
                holds(Word::Rich).0,
                holds(Word::Rich).1
            ),
        ),
        (
            "mining",
            format!(
                "each holds {} fields and {} pockets",
                word(wide.block_fields() * wide.block_fields()),
                commas(wide.pockets_in_block())
            ),
        ),
        (
            "mining",
            format!(
                "at 80 m a cell ({} m at Urvara Reach)",
                usize::from(wide.side()) * 10 / crate::port::site_map::SITE_VIEW_CELLS
            ),
        ),
        ("mining", format!("that ore returns {reroll} IC days later")),
        (
            "detachments",
            format!(
                "{} cr an IC day for a rating (a unit operator) and {} cr for an officer",
                wages::RATING_CR_PER_DAY,
                wages::OFFICER_CR_PER_DAY
            ),
        ),
    ]);
}

/// The odds of the lode test, which `help mining` prints, are those of its table.
#[test]
fn the_trial_at_ahuna_tells_its_own_odds() {
    let table: Value =
        serde_json::from_str(crate::surface::lode::LODE_JSON).expect("the table is JSON");
    let at = |path: &str| number(&table, path);
    let in_100 = |path: &str| at(path) / 10;
    // How good a first core is behind a faint or a strong echo, in 100 pockets.
    let first = |echo: &str| {
        let ground = ["plain", "mixed", "veined", "lode"];
        [0, 1, 2, 3].map(|grade| {
            let sum: u64 = ground
                .iter()
                .map(|kind| {
                    at(&format!("/quality_pm/{echo}/{kind}"))
                        * at(&format!("/grade_pm/{kind}/{grade}"))
                })
                .sum();
            (sum + 5_000) / 10_000
        })
    };
    let [dull, fair, good, rich] = first("faint");
    assert!(rich <= 1);
    let faint = format!("| Faint | {dull} | {fair} | {good} | 1 or less |");
    let [dull, fair, good, rich] = first("strong");
    let strong = format!("| Strong | {dull} | {fair} | {good} | {rich} |");
    let rows = [
        format!("(1 pocket in {} is heavy)", 1_000 / at("/echo/heavy_pm")),
        format!(
            "Shallow is a pocket of 3 to {} t, deep is {} t and more",
            at("/echo/shallow_max_t"),
            at("/echo/deep_min_t")
        ),
        format!(
            "An odd echo, 1 pocket in {}, matches nothing: {} in 100 are a find, {} are the best \
             ground there is from that depth down, and {} are only a slab",
            1_000 / at("/echo/odd_pm"),
            in_100("/odd/find_pm"),
            in_100("/odd/nest_pm"),
            in_100("/odd/slab_pm")
        ),
        format!(
            "one core of {} or {} t there, in {} IC s on any ground, and always needs {} t of room",
            at("/core/tonnes/0"),
            at("/core/tonnes/1"),
            at("/core/secs"),
            at("/core/room_t")
        ),
        faint,
        strong,
        format!(
            "From 2 t down the ground of a core is a grade better {}, and from 5 t down in {} of 100.",
            match in_100("/one_grade_better_pm/from_2t") {
                100 => "every time".to_owned(),
                n => format!("in {n} of 100"),
            },
            in_100("/one_grade_better_pm/from_5t")
        ),
        format!(
            "Rich ground has that prize in {} of 100 cores when it is metallic, {} heavy, {} briny and \
             {} dark",
            in_100("/best_case_pm/metallic"),
            in_100("/best_case_pm/heavy"),
            in_100("/best_case_pm/briny"),
            in_100("/best_case_pm/dark")
        ),
        format!(
            "richer, the same or leaner, in {} of 100 cores",
            in_100("/sign/tell_pm")
        ),
        format!(
            "from {} t it crushes {} cores in 100, from {} t {} and from {} t {}.",
            at("/heat/1/from_t"),
            in_100("/heat/1/crush_pm"),
            at("/heat/2/from_t"),
            in_100("/heat/2/crush_pm"),
            at("/heat/3/from_t"),
            in_100("/heat/3/crush_pm")
        ),
        format!(
            "The rig waits {} IC days for your answer. A scan or a sounding there does not answer \
             the question, and the rig still waits",
            days(crate::surface::plan::CORE_WAIT_IC_SECS)
        ),
    ];
    hold(rows.into_iter().map(|row| ("mining", row)).collect());
}
