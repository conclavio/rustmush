//! **The rigs, the billets and the license in `port.operations`, held to their commands** (doc 53 unit
//! CL.26): the rows of the gate table (`support/operations_gates.rs`) through a rig's life at Ceres and
//! on a site, and whom a change is told to. The stories of `claims.rs` ask the same table of claims.
//!
//! **Seeds**: the lessee of one lease, edited between two boots, because no command puts a rig of
//! one person's into the ship of another; and one seat on a ship.

use std::collections::BTreeMap;

use mush_core::{GOD, ObjId};
use serde_json::{Value, json};
use tacsim::surface::RigRecord;
use tacsim::surface::excursion::{ActKind, ClaimCursor, Queued, QueuedLaunch};

use crate::driving_rig::{
    Rig, act_go, at_counter, cid, finish, land_composed, launched, lease_one, map_frame, on_pad_as,
    pilot, prospector, put_record, reboot_editing, run, station_room, stocked, store, teleport,
    to_cell,
};
use crate::operations_gates::{Seen, hints, offered, offers, pull, refusal};

#[path = "../support/port_sample.rs"]
pub(crate) mod port_sample;

/// The first row of the list at `path`.
fn first<'a>(frame: &'a Value, path: &str) -> &'a Value {
    let row = frame.pointer(&format!("{path}/0"));
    row.unwrap_or_else(|| panic!("nothing at {path}: {frame}"))
}

/// Land the loans that Occator's lender was asked for.
fn land_loans(rig: &mut Rig) {
    let mut queued = Vec::new();
    while let Some(submit) = rig.tw.engine_mut().take_authoritative_submit() {
        if submit.action.key().id.as_str() == "unitgrant_issue" {
            queued.push(*submit);
        }
    }
    assert!(!queued.is_empty(), "the loans are submitted");
    for submit in queued {
        land_composed(rig, &submit).expect("the loans land");
    }
}

/// **Every gate of a rig, a billet and the license is the answer of its command** (doc 53c §3): the act
/// it says no to is refused in the same words, and the one it offers is taken. And what a lease and
/// a return cost is what the commands say.
#[test]
#[allow(clippy::too_many_lines)]
fn port_feed_gates_match_the_commands() {
    let mut rig = stocked();
    let mut seen = Seen::default();

    // ---- (1) Somebody with neither a ship nor money ----
    let walker = pilot(&mut rig, "Walker", 7);
    let frame = seen.agree(&mut rig.tw, walker);
    let license = &frame["license"];
    assert_eq!(license["status"], "unlicensed");
    assert_eq!(license["can_buy"], false, "{license}");
    let told = run(&mut rig.tw, walker, "+license");
    let term = license["term_ic_days"].as_i64().expect("a term");
    for text in [
        license["fee_text"].as_str().expect("a fee").to_owned(),
        format!("for {term} IC days"),
    ] {
        assert!(told.contains(&text), "{text}: {told}");
    }
    // Without a bay the feed says what `+tv` says.
    assert_eq!(frame["rigs"]["bay"], Value::Null);
    let said = refusal(&mut rig.tw, walker, "+tv");
    assert_eq!(frame["rigs"]["bay_blocked_text"], json!(said));
    assert_eq!(frame["stations"]["total"], 0);

    // ---- (2) A captain with an empty bay, away from the counter and at it ----
    let (captain, row) = prospector(&mut rig, "Captain", 301, "Quiet Finch");
    let ship = ObjId(row.hull);
    let frame = seen.agree(&mut rig.tw, captain);
    assert_eq!(first(&frame, "/rigs/lease_offers")["can_lease"], false);
    at_counter(&mut rig, captain);
    let frame = seen.agree(&mut rig.tw, captain);
    let bay = &frame["rigs"]["bay"];
    assert_eq!(bay["hull_id"], ship.to_string());
    let slots = bay["slots"].as_array().expect("the slots");
    assert!(slots.len() > 1, "{bay}");
    for (n, slot) in slots.iter().enumerate() {
        assert_eq!(slot["slot"], n + 1);
        assert_eq!(slot["holder"], "empty", "{slot}");
        assert!(slot["mark"].is_null() && slot["tv_id"].is_null());
    }
    let offer = first(&frame, "/rigs/lease_offers").clone();
    assert_eq!(offer["design"], Value::Null);
    assert_eq!(offer["can_lease"], true, "{offer}");
    let preview = run(&mut rig.tw, captain, "+tv/lease");
    for key in ["fee_text", "deposit_text", "mark"] {
        let word = offer[key].as_str().expect("a word");
        assert!(preview.contains(word), "{word}: {preview}");
    }
    let armed = &frame["rigs"]["lease_offers"][1];
    assert_eq!(armed["design"], "escort", "{armed}");
    assert_ne!(armed["fee_minor"], offer["fee_minor"]);

    // ---- (3) The rig in the bay, with the loans signed ----
    lease_one(&mut rig, captain);
    let frame = seen.agree(&mut rig.tw, captain);
    let rented = first(&frame, "/rigs/rows");
    assert_eq!(rented["mark"], offer["mark"]);
    assert_eq!(rented["is_reached_by_tv"], true);
    assert_eq!(rented["where"]["kind"], "bay", "{rented}");
    assert_eq!(rented["where"]["site"], Value::Null);
    assert_eq!(rented["charge_pct"], 100);
    assert_eq!(rented["hopper_kg"], 0);
    assert!(rented["hopper_capacity_kg"].as_u64() > Some(0), "{rented}");
    assert_eq!(rented["queued_unload"], false);
    assert_eq!(rented["posture"], "return");
    assert_eq!(rented["lease_ended"], false);
    assert_eq!(rented["terms_due"], 0);
    assert_eq!(first(&frame, "/rigs/bay/slots")["holder"], "own");
    assert_eq!(first(&frame, "/rigs/bay/slots")["tv_id"], rented["tv_id"]);
    assert_eq!(rented["loans"], json!([]));
    assert_eq!(rented["can_sign_loans"], true, "{rented}");
    let sign = offered(&mut rig.tw, captain, "sign_loans");
    let said = run(&mut rig.tw, captain, &sign);
    assert!(
        said.contains("recording the four operational loans"),
        "{said}"
    );
    land_loans(&mut rig);
    let frame = seen.agree(&mut rig.tw, captain);
    let rented = first(&frame, "/rigs/rows");
    let loans = rented["loans"].as_array().expect("the loans");
    assert_eq!(loans.len(), 4, "{rented}");
    assert!(loans.iter().all(|loan| loan["is_allowed"] == true));
    assert_eq!(rented["can_sign_loans"], Value::Null, "they are on record");
    // What comes back is what the preview says.
    let terms = &rented["return_terms"];
    assert_eq!(terms["restoration_minor"], 0, "{terms}");
    assert_eq!(terms["deposit_released_minor"], rented["deposit_minor"]);
    let preview = run(&mut rig.tw, captain, "+tv/1 lease return");
    let deposit = terms["deposit_released_text"].as_str().expect("money");
    assert!(preview.contains(deposit), "{deposit}: {preview}");
    let quiet = run(&mut rig.tw, captain, "+tv/quiet on");
    assert!(!quiet.is_empty());
    let sample = pull(&mut rig.tw, captain, json!({}));
    assert_eq!(sample["rigs"]["quiet_soundings"], true);

    // ---- (4) In the cab ----
    let bay_room = ObjId(row.rooms[&cid("bay")]);
    teleport(&mut rig.tw, captain, bay_room);
    let frame = seen.agree(&mut rig.tw, captain);
    let cab = &first(&frame, "/rigs/rows")["cab"];
    assert_eq!(cab["is_inside"], false);
    assert_eq!(cab["can_board"], true, "{cab}");
    let station = cab["station"].as_str().expect("a console").to_owned();
    let board = offered(&mut rig.tw, captain, "board");
    let said = run(&mut rig.tw, captain, &board);
    assert!(said.contains("You are at rig 1's"), "{said}");
    let frame = seen.agree(&mut rig.tw, captain);
    let rented = first(&frame, "/rigs/rows");
    assert_eq!(rented["cab"]["is_inside"], true);
    assert_eq!(rented["can_return"], false, "{rented}");
    assert_eq!(rented["return_terms"], Value::Null);
    let seat = first(&frame, "/stations/rows");
    assert_eq!(seat["unit_id"], rented["tv_id"]);
    assert_eq!(seat["station"], station);
    assert_eq!(seat["is_focused"], false);
    assert!(seat["role"].is_string() && seat["directs_id"].is_null());
    assert_eq!(seat["can_handoff"], false, "{seat}");
    let focus = offered(&mut rig.tw, captain, "focus");
    let said = run(&mut rig.tw, captain, &focus);
    assert!(said.contains("You take foreground control"), "{said}");
    let frame = seen.agree(&mut rig.tw, captain);
    let seat = first(&frame, "/stations/rows");
    assert_eq!(seat["is_focused"], true);
    let _ = offered(&mut rig.tw, captain, "release");
    let hand_off = offered(&mut rig.tw, captain, "handoff");
    assert_eq!(refusal(&mut rig.tw, captain, &hand_off), None);
    // The clients' sample of a rented rig with everything there is to it.
    let sample = json!({
        "rigs": pull(&mut rig.tw, captain, json!({}))["rigs"],
        "stations": frame["stations"],
    });
    assert!(!offers(&sample).is_empty());
    let _ = rig.tw.engine_mut().take_authoritative_submit();
    let leave = offered(&mut rig.tw, captain, "leave");
    let said = run(&mut rig.tw, captain, &leave);
    assert!(said.contains("You step into the vehicle bay"), "{said}");
    let frame = seen.agree(&mut rig.tw, captain);
    assert_eq!(frame["stations"]["total"], 0);

    // ---- (5) Back across the counter ----
    let _ = run(&mut rig.tw, captain, "+tv/bay out");
    for step in ["passage", "airlock", "+ship/leave"] {
        let _ = run(&mut rig.tw, captain, step);
    }
    at_counter(&mut rig, captain);
    let hand_back = offered(&mut rig.tw, captain, "return");
    let said = run(&mut rig.tw, captain, &hand_back);
    assert!(said.contains("You hand "), "{said}");
    let args = json!({ "include_returned_leases": true });
    let frame = pull(&mut rig.tw, captain, args);
    let over = first(&frame, "/rigs/rows");
    assert_eq!(over["lease_ended"], true);
    // The rig is Occator's again, and nothing of it is the captain's to read.
    for gone in [
        "where",
        "charge_pct",
        "hopper_kg",
        "posture",
        "cab",
        "loans",
        "can_return",
        "is_reached_by_tv",
    ] {
        assert_eq!((gone, &over[gone]), (gone, &Value::Null));
    }

    // ---- (6) Out on a site ----
    let (digger, digger_row, tvs) = on_pad_as(&mut rig, "Digger", 302, "Salt Moth", 1);
    let tv = tvs[0];
    let frame = seen.agree(&mut rig.tw, digger);
    let from = first(&frame, "/claims/stakes");
    assert_eq!(from["slot"], 1);
    assert_eq!(from["can_stake"], false, "{from}");
    assert_eq!(from["block"], Value::Null, "she is in the bay");
    launched(&mut rig, digger, tv);
    let frame = seen.agree(&mut rig.tw, digger);
    let place = first(&frame, "/rigs/rows")["where"].clone();
    assert_eq!(place["kind"], "ground", "{place}");
    assert_eq!(place["ramp_m"], 0);
    assert_eq!(place["site"], "ahuna_port");
    to_cell(&mut rig, tv, (150, 200));
    let frame = seen.agree(&mut rig.tw, digger);
    let place = &first(&frame, "/rigs/rows")["where"];
    let told = run(&mut rig.tw, digger, "+tv");
    let text = place["text"].as_str().expect("words");
    assert!(told.contains(text), "{text}: {told}");
    assert!(place["ramp_m"].as_u64() > Some(100), "{place}");
    let charge = first(&frame, "/rigs/rows")["charge_pct"].clone();
    assert!(told.contains(&format!("charge {charge} %")), "{told}");
    let from = first(&frame, "/claims/stakes");
    assert_eq!(from["block"], "C", "{from}");
    assert_eq!(from["can_stake"], false, "no reading of the block: {from}");
    let _ = act_go(&mut rig, digger, "+tv/1/scan go");
    let _ = finish(&mut rig, tv, digger);
    let frame = seen.agree(&mut rig.tw, digger);
    assert_eq!(
        first(&frame, "/claims/stakes")["can_stake"],
        true,
        "{frame}"
    );

    // ---- (7) A seat that has no console ----
    crate::support::with_ctx(&mut rig.tw, |ctx| {
        let (hull, station) = (ObjId(digger_row.hull), mush_sim::StationId::new("mate"));
        let station = station.expect("a station id");
        let channels = [mush_core::ChannelId::new("comms").expect("a channel id")].into();
        mush_sim::declare_station(ctx, hull, &station, "mate", &channels, None, 1)
            .expect("the station");
        mush_sim::commands::assign_station(ctx, hull, &station, digger).expect("the seat");
    });
    let frame = seen.agree(&mut rig.tw, digger);
    let seat = first(&frame, "/stations/rows");
    let answers = [
        &seat["can_focus"],
        &seat["can_handoff"],
        &seat["can_release"],
    ];
    assert_eq!(answers, [&json!(false); 3], "{seat}");

    // Every act was seen both ways, but for the three that `claims.rs` shows, and those of a salvage claim
    // and of a field: `salvage_close.rs`, `field_fr1.rs` and `field_fr2.rs` in `domain_field` show them.
    for act in crate::operations_gates::acts() {
        if ["renew", "release", "contest", "file", "mark", "void"].contains(&act) {
            continue;
        }
        for taken in [false, true] {
            assert!(
                seen.0.contains(&(act, taken)),
                "{act} {taken}: {:?}",
                seen.0
            );
        }
    }
    assert!(seen.0.contains(&("release", true)));
    port_sample::hold_sample("port_operations_cab.json", &sample, &CAB_SHOWS).expect("the sample");
}

/// What `port_operations_cab.json` is there to show.
const CAB_SHOWS: [&str; 6] = [
    "/rigs/rows/0/loans",
    "/rigs/rows/0/cab/station",
    "/rigs/rows/0/return_blocked_text",
    "/rigs/bay/slots",
    "/rigs/lease_offers",
    "/stations/rows",
];

/// The gates in the clients' samples are all in the table (doc 53c §3).
#[test]
fn every_gate_of_a_sample_is_in_the_table() {
    let samples =
        std::path::Path::new(env!("CARGO_MANIFEST_DIR")).join("../../web/src/lib/fixtures/port");
    for name in [
        "port_operations.json",
        "port_operations_field.json",
        "port_operations_cab.json",
        "port_operations_salvage.json",
        "port_operations_used_hulls.json",
    ] {
        let text = std::fs::read_to_string(samples.join(name)).expect("the sample");
        let sample: Value = serde_json::from_str(&text).expect("json");
        assert!(!offers(&sample).is_empty(), "{name}");
    }
}

/// **A change of a license or a rig is told to whom it belongs, and to nobody else** (doc 53c §4), not
/// even to staff. A refusal is told to nobody.
#[test]
fn a_license_and_a_rig_are_told_to_their_own() {
    let mut rig = stocked();
    let stranger = pilot(&mut rig, "Stranger", 9);
    let (captain, _) = prospector(&mut rig, "Captain", 301, "Quiet Finch");
    at_counter(&mut rig, captain);
    // Everybody who is on gets a first frame.
    let greeted = hints(&mut rig.tw);
    assert!(greeted.contains_key(&stranger) && greeted.contains_key(&GOD) == rig_has_god(&rig));
    assert_eq!(greeted[&captain].get("license"), Some(&1), "{greeted:?}");
    assert_eq!(greeted[&stranger].get("license"), None);
    assert_eq!(hints(&mut rig.tw), BTreeMap::new());

    assert!(refusal(&mut rig.tw, stranger, "+tv/lease go").is_some());
    assert!(refusal(&mut rig.tw, stranger, "+license/buy go").is_some());
    assert_eq!(hints(&mut rig.tw), BTreeMap::new());

    let _ = run(&mut rig.tw, captain, "+tv/lease");
    assert_eq!(
        hints(&mut rig.tw),
        BTreeMap::new(),
        "a preview writes nothing"
    );
    lease_one(&mut rig, captain);
    let told = hints(&mut rig.tw);
    assert_eq!(told.keys().copied().collect::<Vec<_>>(), [captain]);
    let signed = told[&captain]["rigs"];
    assert!(signed > 0, "{told:?}");
    assert!(
        told[&captain]["claims"] > 0,
        "a rig to stake from: {told:?}"
    );

    // A rig that works tells its lessee, wherever the other players are.
    let (digger, _, tvs) = on_pad_as(&mut rig, "Digger", 302, "Salt Moth", 1);
    let _ = hints(&mut rig.tw);
    launched(&mut rig, digger, tvs[0]);
    let mut told = hints(&mut rig.tw);
    assert!(told.contains_key(&digger), "{told:?}");
    for (who, numbers) in &told {
        let before = u64::from(*who == captain) * signed;
        if *who != digger {
            assert_eq!(numbers.get("rigs").copied().unwrap_or(0), before, "{who}");
        }
    }

    // What a scan reads decides whether the digger may stake the block, so their claims are told too.
    to_cell(&mut rig, tvs[0], (150, 200));
    let can_stake = |rig: &mut Rig| {
        let frame = pull(&mut rig.tw, digger, json!({}));
        first(&frame, "/claims/stakes")["can_stake"].clone()
    };
    let _ = act_go(&mut rig, digger, "+tv/1/scan go");
    told.extend(hints(&mut rig.tw));
    let before = told[&digger].get("claims").copied();
    assert_eq!(can_stake(&mut rig), false);
    let _ = finish(&mut rig, tvs[0], digger);
    let told = hints(&mut rig.tw);
    assert_eq!(told.keys().copied().collect::<Vec<_>>(), [digger]);
    assert!(told[&digger].get("claims").copied() > before, "{told:?}");
    assert_eq!(can_stake(&mut rig), true);

    // A posture is told to the lessee too, whoever set it: here the host's own pass, as it does for
    // the order of a leader.
    let set = |rig: &mut Rig, posture| {
        crate::support::with_ctx(&mut rig.tw, |ctx| {
            tacsim::posture::record::set(ctx, tvs[0], posture).expect("the posture")
        })
    };
    let before = told[&digger]["rigs"];
    assert!(set(&mut rig, tacsim::posture::Posture::Guard));
    let told = hints(&mut rig.tw);
    assert_eq!(told.keys().copied().collect::<Vec<_>>(), [digger]);
    assert_eq!(told[&digger]["rigs"], before + 1);
    let frame = pull(&mut rig.tw, digger, json!({}));
    assert_eq!(first(&frame, "/rigs/rows")["posture"], "guard");
    assert!(!set(&mut rig, tacsim::posture::Posture::Guard));
    assert_eq!(hints(&mut rig.tw), BTreeMap::new());
}

/// Ahuna's record with field 1 open on it, or with none, and a hull in `holder`'s custody.
fn field_there(rig: &Rig, open: bool, holder: ObjId) -> tacsim::surface::site_record::SiteRecord {
    use tacsim::surface::salvage::{ClaimSeam, SalvageCustody};
    use tacsim::surface::site_record::{PromotedBy, Promotion, SiteRecord};
    let now = rig.tw.world().world_ic_now().at;
    let mut record = SiteRecord::new(cid("ahuna_port"));
    record.ordinal = 1;
    record.promoted = open.then(|| Promotion {
        ordinal: 1,
        at_ic: now,
        by: PromotedBy::Fire {
            pilot: holder,
            shooter: holder,
            target: holder,
        },
        settled: Vec::new(),
        exits: Vec::new(),
    });
    record.custody.push(SalvageCustody {
        hull: holder,
        holder,
        carrier: holder,
        recovered_by: holder,
        recovered_ic: 1,
        left_ic: None,
        claim: ClaimSeam::Owed,
        operation: None,
        pin: None,
        file: None,
        told: Vec::new(),
        evidence: Vec::new(),
        at_risk: Vec::new(),
    });
    record
}

/// Write Ahuna's record, and announce it as the live server does.
fn write_site(rig: &mut Rig, record: tacsim::surface::site_record::SiteRecord) {
    let handles = rig.tw.world().module_state::<tacsim::port::PortHandles>();
    let sites = handles.expect("the port's handles").families.sites.clone();
    let key = tacsim::surface::site_record::SiteKey(record.site.clone());
    let txn = rig.tw.engine_mut().action_transaction(&sites);
    let mut txn = txn.expect("a write");
    if txn.get(&sites, &key).expect("it reads").is_some() {
        txn.replace(&sites, &key, record).expect("the record");
    } else {
        txn.insert(&sites, &key, record).expect("the record");
    }
    let (_, install) = txn.prepare().expect("prepares").into_parts();
    let _ = rig.tw.install_prepared_action_announcing(install);
}

/// **An open field is told to those with a ship or a rig at the site** (Q-53-32), when it opens and when it
/// settles, also when the server went down in between. Whoever else asks reads it all the same.
#[test]
fn an_open_field_is_told_to_those_with_a_ship_or_a_rig_there() {
    let mut rig = stocked();
    let (away, _) = prospector(&mut rig, "Away", 301, "Quiet Finch");
    let stranger = pilot(&mut rig, "Stranger", 9);
    let (parked, _, _) = on_pad_as(&mut rig, "Parked", 303, "Grey Tern", 0);
    let (digger, _, tvs) = on_pad_as(&mut rig, "Digger", 302, "Salt Moth", 1);
    launched(&mut rig, digger, tvs[0]);
    let site = field_there(&rig, false, digger);
    write_site(&mut rig, site);
    let _ = hints(&mut rig.tw);
    for (open, count) in [(true, 1), (false, 2)] {
        let site = field_there(&rig, open, digger);
        write_site(&mut rig, site);
        let told = hints(&mut rig.tw);
        let who: Vec<ObjId> = told.keys().copied().collect();
        assert_eq!(who, [parked, digger], "{told:?}");
        assert!(told.values().all(|numbers| numbers["open_fields"] == count));
        for who in [away, stranger, parked, digger] {
            let feed = tacsim::port_operations_feed::PORT_OPERATIONS_FEED;
            let args = json!({ "sections": ["open_fields"] });
            let frame = crate::support::pull_feed(&mut rig.tw, who, feed, args);
            assert_eq!(frame["open_fields"]["total"], usize::from(open), "{frame}");
        }
        // The Registry's books wait for the field, and the feed says so of a claim as the command does.
        let frame = Seen::default().agree(&mut rig.tw, digger);
        let held = first(&frame, "/salvage/custody/rows");
        let said = held["file_blocked_text"].as_str().expect("a reason");
        assert_eq!(said.contains("while a field is open"), open, "{said}");
    }

    let record = field_there(&rig, true, digger);
    let handles = rig.tw.world().module_state::<tacsim::port::PortHandles>();
    let sites = handles.expect("the port's handles").families.sites.clone();
    let key = tacsim::surface::site_record::SiteKey(record.site.clone());
    crate::driving_rig::reseed_typed(&mut rig, &sites, &key, record);
    let mut rig = crate::driving_rig::reboot(rig, &[away, stranger, parked, digger]);
    let before = hints(&mut rig.tw);
    let site = field_there(&rig, false, digger);
    write_site(&mut rig, site);
    let told = hints(&mut rig.tw);
    let who: Vec<ObjId> = told.keys().copied().collect();
    assert_eq!(who, [parked, digger], "{told:?}");
    // The custody is as it was, so nobody hears of it.
    let salvage =
        |numbers: &BTreeMap<ObjId, BTreeMap<String, u64>>| numbers[&digger].get("salvage").copied();
    assert_eq!(salvage(&told), salvage(&before));
}

/// **A launch that waits for its mind's claim is in the rig's queue, and empties no hopper.** The feed,
/// `+tv` and the map say that the rig unloads next only when it does.
#[test]
fn a_launch_that_waits_is_no_unload() {
    let mut rig = stocked();
    let (digger, row, tvs) = on_pad_as(&mut rig, "Digger", 302, "Salt Moth", 1);
    let (now, tv) = (rig.tw.world().world_ic_now().at, tvs[0]);
    let queue = |kind: ActKind, launch: Option<QueuedLaunch>| {
        let mut record = RigRecord::fresh_unread(tv);
        record.ordinal = 1;
        record.claim = launch.as_ref().map(|launch| {
            Box::new(ClaimCursor::Opening {
                operator: digger,
                licence: 7,
                org: None,
                launch_ic: launch.launch_ic,
                tries: 0,
            })
        });
        record.queued = Some(Queued {
            kind,
            operator: digger,
            hull: ObjId(row.hull),
            slot: 1,
            site: cid("ahuna_port"),
            after: 1,
            at_ic: now,
            excursion: None,
            launch: launch.map(Box::new),
        });
        assert_eq!(record.check(), Ok(()));
        record
    };
    let launch = QueuedLaunch {
        launch_ic: now,
        mind: "filed:7".into(),
        org: None,
        licence_state: tacsim::minds::licence_state::SealLicenceState::Active,
    };
    let line = tacsim::port::tv::QUEUED_LINE.trim();
    for (record, unloads) in [
        (queue(ActKind::Unload, None), true),
        (queue(ActKind::Launch, Some(launch)), false),
    ] {
        put_record(&mut rig, record);
        let frame = pull(&mut rig.tw, digger, json!({}));
        assert_eq!(first(&frame, "/rigs/rows")["queued_unload"], unloads);
        assert_eq!(run(&mut rig.tw, digger, "+tv").contains(line), unloads);
        let map = map_frame(&mut rig, digger, json!({ "view": "drive", "rig": 1 }));
        let queued = &map["site"]["rigs"][0]["queued"];
        assert_eq!(*queued, json!(unloads.then_some(line)));
    }
}

/// Whether staff are on in this world.
fn rig_has_god(rig: &Rig) -> bool {
    rig.tw.world().connected().any(|who| who == GOD)
}

/// **Another's rig in the reader's bay has its slot and its mark, and no more.** Its lessee has the row,
/// and is told that `+tv/<slot>` does not reach it from where they are.
#[test]
fn a_strangers_rig_in_the_bay_is_a_slot_and_no_row() {
    let mut rig = stocked();
    let (captain, row) = prospector(&mut rig, "Captain", 301, "Quiet Finch");
    let (mate, _) = prospector(&mut rig, "Mate", 303, "Grey Tern");
    lease_one(&mut rig, captain);
    let lease = store(&rig.tw).tv_leases_of(captain).next().expect("hers");
    let (key, mark) = (
        format!("tacsim:tvlease:{}", lease.lease),
        lease.mark.clone(),
    );
    let mut rig = reboot_editing(rig, &key, &[captain, mate], |doc| {
        doc["pilot"] = json!(mate);
    });
    let hers = pull(&mut rig.tw, captain, json!({}));
    assert_eq!(hers["rigs"]["total"], 0, "{hers}");
    let slot = first(&hers, "/rigs/bay/slots");
    assert_eq!(slot["holder"], "other");
    assert_eq!(slot["mark"], json!(mark));
    assert_eq!(slot["tv_id"], Value::Null);

    // The mate commands a ship of their own, so the numbers after `+tv/` are that ship's slots.
    let theirs = pull(&mut rig.tw, mate, json!({}));
    let lent = first(&theirs, "/rigs/rows");
    assert_eq!(lent["hull_id"], ObjId(row.hull).to_string());
    assert_eq!(lent["is_reached_by_tv"], false, "{lent}");
    let slots = theirs["rigs"]["bay"]["slots"].as_array().expect("a bay");
    assert!(
        slots.iter().all(|slot| slot["holder"] == "empty"),
        "{theirs}"
    );
    let mut seen = Seen::default();
    let desk = station_room(&rig.tw, "ceres_port", "room.c05_registry");
    teleport(&mut rig.tw, mate, desk);
    let _ = seen.agree(&mut rig.tw, mate);

    // With a rig in slot 1 of their own ship too, the number means the one that was leased first when
    // a rig is handed back. The other's row says so, and offers no return of the wrong rig.
    lease_one(&mut rig, mate);
    let both = seen.agree(&mut rig.tw, mate);
    let rows = both["rigs"]["rows"].as_array().expect("the rigs");
    let of = |ship: &str| {
        let row = rows.iter().find(|row| row["hull_name"] == ship);
        row.unwrap_or_else(|| panic!("no rig in the {ship}: {both}"))
    };
    let (lent, own) = (of("Quiet Finch"), of("Grey Tern"));
    assert_eq!([&lent["slot"], &own["slot"]], [&json!(1), &json!(1)]);
    assert_eq!(lent["can_return"], true, "{lent}");
    assert_eq!(own["can_return"], false, "{own}");
    let another = format!("+tv/1 names {mark} in the Quiet Finch's bay.");
    assert_eq!(own["return_blocked_text"], json!(another));
    assert_eq!(
        [&lent["is_reached_by_tv"], &own["is_reached_by_tv"]],
        [false, true]
    );
}

/// **B-547**: a lease past its term says how many terms are due and what they cost, and one that staff
/// have ended says so, with no days left and nothing owed, though its own record still runs.
#[test]
fn a_lease_says_when_it_is_over_and_what_is_owed() {
    let mut rig = stocked();
    let (captain, _) = prospector(&mut rig, "Captain", 301, "Quiet Finch");
    lease_one(&mut rig, captain);
    let row = |rig: &mut Rig| {
        let frame = pull(&mut rig.tw, captain, json!({}));
        first(&frame, "/rigs/rows").clone()
    };
    let days = |rig: &mut Rig, days: i64| {
        let later = rig.tw.world().now().saturating_add(days * 86_400);
        rig.tw.set_now(later);
    };
    assert!(row(&mut rig)["remaining_term_ic_secs"].as_i64() > Some(0));
    // One term is 168 IC days, and a second has begun to run since.
    days(&mut rig, 340);
    let late = row(&mut rig);
    assert_eq!(late["past_term"], true, "{late}");
    assert_eq!(late["lease_ended"], false);
    assert_eq!(late["terms_due"], 2);
    let fee = late["fee_minor"].as_i64().expect("a fee");
    assert_eq!(late["owed_minor"], fee * 2);
    let owed = late["owed_text"].as_str().expect("money");
    let told = run(&mut rig.tw, captain, "+tv");
    assert!(
        told.contains(&format!("past its term: {owed} is owed")),
        "{told}"
    );

    let lease = &late["lease_id"];
    let _ = run(&mut rig.tw, GOD, &format!("@contract/cancel #{lease}"));
    let told = run(&mut rig.tw, captain, "+tv");
    assert!(told.contains("its lease from Occator has ended"), "{told}");
    let over = row(&mut rig);
    assert_eq!(over["status"], "active", "the record still says so: {over}");
    assert_eq!(over["lease_ended"], true, "{over}");
    for nothing in ["terms_due", "owed_minor", "remaining_term_ic_secs"] {
        assert_eq!((nothing, &over[nothing]), (nothing, &json!(0)));
    }
    assert_eq!(over["past_term"], false);
}
