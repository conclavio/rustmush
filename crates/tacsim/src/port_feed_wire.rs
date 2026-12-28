//! **The wire rules the port feeds share** (doc 53a, batch F3): `port.industry`,
//! `port.finance`, `port.fleet`, `port.operations`, `port.network` and `port.jobs`.
//!
//! `docs/interface/08-panel-feeds.md` states the rules for a client author. The request, the header, a
//! list and the size of a frame are `mush_core::panel_wire`'s, as for every panel feed (doc 53, unit
//! CL.42). A shape that names a port, a site, a person or an organization, and that more than one feed
//! sends, is made here, so that the page stays true of them all.

pub(crate) use mush_core::panel_wire::{
    FeedFrame, NO_CAP, Sections, capped, decode_closed_params, disabled_frame, gate_json, marked,
    merged, panel_reply, preview,
};
use mush_core::{CanonicalId, ObjId, World};
use mush_economy::{EconomicClock, EconomicDeadline};
use mush_market::MarketId;
use mush_org::{MembershipStatus, OrgId, OrgStore, PrincipalId};
use mush_proto::RichText;
use serde::{Deserialize, Deserializer};
use serde_json::{Value, json};

use crate::port::coop::port_name;
use crate::port::def::PortDef;
use crate::port::market::ports;
use crate::port_trade_feed::resolve_actor_venue;
use crate::store::TacsimStore;
use crate::surface::retrieval::principal_name;

/// Read an object id in either form: `"#901"`, as every frame writes it, or the bare number.
pub(crate) fn object_id<'de, D: Deserializer<'de>>(
    deserializer: D,
) -> Result<Option<ObjId>, D::Error> {
    #[derive(Deserialize)]
    #[serde(untagged)]
    enum Form {
        Number(u32),
        Text(String),
    }
    match Option::<Form>::deserialize(deserializer)? {
        None => Ok(None),
        Some(Form::Number(id)) => Ok(Some(ObjId(id))),
        Some(Form::Text(text)) => text.parse().map(Some).map_err(serde::de::Error::custom),
    }
}

/// **Whose business a row is**, the reader's own first: a list is ordered by it and cut from its end.
#[derive(Clone, Copy, Debug, PartialEq, Eq, PartialOrd, Ord)]
pub(crate) enum Share {
    /// The reader's own.
    Own,
    /// An organization's, for a reader who holds the power over it.
    Organization,
    /// Any other organization's, for staff who asked.
    Staff,
}

/// **The reader of a list of business** (B-501). Staff may act for every organization, so a feed
/// that asked only what they may do would bury their own business under everybody's: theirs is what
/// anybody's is, unless they ask for every organization's.
#[derive(Clone, Copy, Debug)]
pub(crate) struct Reader {
    pub(crate) actor: ObjId,
    every_organization: bool,
}

impl Reader {
    /// `asked` is the parameter `include_every_organization`, which only staff may send.
    pub(crate) fn of(
        w: &World,
        actor: ObjId,
        asked: Option<bool>,
        err_msg: &str,
    ) -> Result<Self, RichText> {
        let every_organization = asked.unwrap_or(false);
        if every_organization && !crate::commands::is_staff(w, actor) {
            return Err(RichText::plain(err_msg));
        }
        Ok(Self {
            actor,
            every_organization,
        })
    }

    /// `actor` as anybody reads: what is theirs, and what they hold a power over by right.
    pub(crate) const fn own(actor: ObjId) -> Self {
        Self {
            actor,
            every_organization: false,
        }
    }

    /// Whose business `who`'s is to the reader, `None` when it is not shown to them.
    pub(crate) fn share(&self, w: &World, who: &PrincipalId) -> Option<Share> {
        match who {
            PrincipalId::Object(id) => (*id == self.actor).then_some(Share::Own),
            PrincipalId::Organization(_) => {
                self.of_organization(|| mush_economy::acts_for_by_right(w, self.actor, who))
            }
            PrincipalId::System(_) => None,
        }
    }

    /// **Everybody whose business may be the reader's**: themselves, and each organization that
    /// could let them act for it. A list looks up what each of these has, and [`Self::share`] then
    /// says of every row whether it is the reader's. `None` when they asked for every
    /// organization's, which only a walk of all there is can give.
    pub(crate) fn parties(&self, w: &World) -> Option<Vec<PrincipalId>> {
        if self.every_organization {
            return None;
        }
        Some(crate::port::owned::parties_in_reach(w, self.actor))
    }

    /// The share in a thing of an organization's, where `holds` is whether the reader has the power
    /// over that very thing.
    pub(crate) fn of_organization(&self, holds: impl FnOnce() -> bool) -> Option<Share> {
        if holds() {
            return Some(Share::Organization);
        }
        self.every_organization.then_some(Share::Staff)
    }
}

/// The store of a world that runs the game, else none.
pub(crate) fn enabled_store(w: &World) -> Option<&TacsimStore> {
    w.module_state::<TacsimStore>()
        .filter(|store| store.enabled())
}

/// **The header of a port feed**: that of every feed, and the port the reader stands in. The market
/// they stand in comes back beside it.
pub(crate) fn open_port_frame<'a>(
    w: &World,
    actor: ObjId,
    feed: &str,
    version: u32,
    sections: &'a Sections,
) -> (FeedFrame<'a>, Option<MarketId>) {
    let (venue, aboard_docked_port) = resolve_actor_venue(w, actor);
    let mut frame = FeedFrame::open(w, actor, feed, version, sections);
    let here = port_of_venue_word(w, venue.as_ref().map(MarketId::as_str));
    stand_at(&mut frame, here);
    frame.put("aboard_docked_port_name", json!(aboard_docked_port));
    (frame, venue)
}

/// Name the port the reader stands in, by [`port_fields`].
pub(crate) fn stand_at(frame: &mut FeedFrame<'_>, port: Value) {
    if let Value::Object(fields) = port {
        for (name, value) in fields {
            frame.put(&name, value);
        }
    }
}

/// **The three keys that name a port**: `port`, its entry in the lane pack, as `port.trade` sends
/// it; `venue`, its market's word, which the commands take; and `port_name`, for people.
fn port_fields(port: Option<(&CanonicalId, &PortDef)>, venue: Option<&str>) -> Value {
    let venue = port.map_or(venue, |(_, def)| Some(def.venue.as_str()));
    json!({
        "port": port.map(|(entry, _)| entry.as_str()),
        "venue": venue.filter(|word| !word.is_empty()),
        "port_name": port.map(|(_, def)| port_name(def)),
    })
}

/// The port whose market's word is `venue`: all null for none. A destination in open space has a
/// word and a name and no port.
pub(crate) fn port_of_venue_word(w: &World, venue: Option<&str>) -> Value {
    let ports = ports(w);
    let known = ports.iter().find(|(_, def, _)| {
        venue.is_some_and(|word| !word.is_empty() && def.venue.as_str() == word)
    });
    let fields = port_fields(known.map(|(entry, def, _)| (entry, *def)), venue);
    match venue.and_then(|word| CanonicalId::new(word).ok()) {
        Some(word) if known.is_none() => {
            let name = crate::port::voyage::venue_name(w, &word);
            merged(fields, json!({ "port_name": name }))
        }
        _ => fields,
    }
}

/// The port whose lane entry is `entry`: all null for none.
pub(crate) fn port_of_entry(w: &World, entry: Option<&CanonicalId>) -> Value {
    let ports = ports(w);
    let known = ports.iter().find(|(id, _, _)| Some(id) == entry);
    let fields = port_fields(known.map(|(id, def, _)| (id, *def)), None);
    merged(fields, json!({ "port": entry.map(CanonicalId::as_str) }))
}

/// **The two keys that name a place that can be mined**: `site`, its entry in the lane pack, which
/// the `site` parameter takes, and `port_name`, for people.
pub(crate) fn site_fields(w: &World, entry: Option<&CanonicalId>) -> Value {
    json!({
        "site": entry.map(CanonicalId::as_str),
        "port_name": port_of_entry(w, entry)["port_name"],
    })
}

/// **A deadline that can be on any clock**, with the clock it is on.
pub(crate) fn deadline_json(deadline: EconomicDeadline) -> Value {
    let clock = match deadline.clock {
        EconomicClock::RealUtc => "utc",
        EconomicClock::WorldIc => "ic",
        EconomicClock::Manual => "manual",
        EconomicClock::Cadence(_) => "cadence",
    };
    json!({ "clock": clock, "at": deadline.at })
}

/// The organization's own name, which `@contract/show` gives to a party of its contract.
pub(crate) fn organization_name(w: &World, id: OrgId) -> String {
    w.module_state::<OrgStore>()
        .and_then(|orgs| orgs.state().org(id))
        .map_or_else(
            || principal_name(w, &PrincipalId::Organization(id)),
            |org| org.name.to_string(),
        )
}

/// [`principal_json`] with an organization's own name, as the economy's commands give it. Of one that is
/// hidden from `reader` it has neither the name nor the number.
pub(crate) fn known_principal_json(w: &World, reader: ObjId, who: &PrincipalId) -> Value {
    if hides_org(w, reader, who) {
        return json!({ "kind": "organization", "id": Value::Null, "name": Value::Null });
    }
    let known = principal_json(w, who);
    match who {
        PrincipalId::Organization(id) => {
            merged(known, json!({ "name": organization_name(w, *id) }))
        }
        PrincipalId::Object(_) | PrincipalId::System(_) => known,
    }
}

/// Whether `who` is an organization that must not be named to `reader`.
pub(crate) fn hides_org(w: &World, reader: ObjId, who: &PrincipalId) -> bool {
    matches!(who, PrincipalId::Organization(id) if mush_market::is_hidden_org(w, *id)
        && !mush_economy::may_know_org(w, reader, *id))
}

/// **A person, an organization or the game itself**, where a field can hold any of them. An
/// organization the lane does not have goes by its number: `+registry` does not name one either, and
/// it may be hidden.
pub(crate) fn principal_json(w: &World, principal: &PrincipalId) -> Value {
    match principal {
        PrincipalId::Object(id) => {
            json!({ "kind": "object", "id": id.to_string(), "name": principal_name(w, principal) })
        }
        PrincipalId::Organization(id) => {
            json!({ "kind": "organization", "id": id.0, "name": principal_name(w, principal) })
        }
        PrincipalId::System(word) => {
            json!({ "kind": "system", "id": Value::Null, "name": word.to_string() })
        }
    }
}

/// Whether `actor` is an active member of `org`.
pub(crate) fn is_active_member(w: &World, actor: ObjId, org: OrgId) -> bool {
    w.module_state::<OrgStore>()
        .and_then(|store| store.state().membership(org, actor))
        .is_some_and(|m| m.status == MembershipStatus::Active)
}

#[cfg(test)]
#[path = "../tests/support/port_sample.rs"]
pub(crate) mod port_sample;

/// What the feeds' own tests share.
#[cfg(test)]
pub(crate) mod test_rig {
    use super::*;
    use crate::port::families::PortHandles;
    use mush_proto::OutputEvent;
    use mush_testkit::TestWorld;

    /// The composed game, so the typed families a pulled feed reads are registered.
    pub(crate) fn wired_world() -> TestWorld {
        let (mut modules, inventory) = crate::composition::domain_modules_with_tacsim();
        modules.push(crate::composition::tacsim_module_wired(
            crate::config::TacsimConfig {
                enabled: true,
                ..Default::default()
            },
            false,
            inventory,
        ));
        TestWorld::with_modules(modules)
    }

    /// Put the shipped lane in force, so that its ports have their names.
    pub(crate) fn stage_lane(w: &mut World) -> Result<(), Box<dyn std::error::Error>> {
        use crate::definitions::content::{LANE_JSON, LANE_PACK};
        let pack = crate::pack::load_pack(LANE_JSON)?;
        let (lane, version) = (CanonicalId::new(LANE_PACK)?, pack.manifest().version());
        let store = w
            .module_state_mut::<TacsimStore>()
            .ok_or("tacsim is composed")?;
        store.stage_pack(crate::LoadedPack {
            source: "<test lane>".to_owned(),
            pack,
        })?;
        store.seeded_keys.insert((lane.clone(), version));
        store.applied.insert(lane, version);
        Ok(())
    }

    /// Register the credit, so that an amount has its currency.
    pub(crate) fn mint_credit(tw: &mut TestWorld) {
        with_ctx(tw, |ctx| {
            crate::economy::ensure_instrument(ctx, &crate::economy::GameEconomyConfig::default());
        });
    }

    /// Lay the shipped lane's Ceres up with nothing in it: a ship is seen through the port with the
    /// First Captain programme.
    pub(crate) fn port_map_at_ceres(tw: &mut TestWorld) -> Result<(), Box<dyn std::error::Error>> {
        stage_lane(tw.world_mut())?;
        let (lane, ceres) = (
            CanonicalId::new(crate::definitions::content::LANE_PACK)?,
            CanonicalId::new("ceres_port")?,
        );
        let map = crate::port::map::PortMap::new(lane.clone(), ceres.clone());
        tw.world_mut()
            .module_state_mut::<TacsimStore>()
            .ok_or("the store")?
            .port_maps
            .insert((lane, ceres), map);
        Ok(())
    }

    /// The `n`th ship a yard built, titled to `owner`.
    pub(crate) fn yard_ship(
        tw: &mut TestWorld,
        n: u32,
        name: &str,
        owner: PrincipalId,
    ) -> Result<ObjId, Box<dyn std::error::Error>> {
        yard_built(tw, n, name, owner, "tacsim.unit.dray", |hull, mark| {
            crate::port::owned::OwnedBody::Ship(crate::port::map::HullRow {
                n: 1,
                mark,
                hull: hull.0,
                rooms: std::collections::BTreeMap::new(),
                exits: Vec::new(),
            })
        })
    }

    /// The `n`th craft a yard built, a rig titled to `owner`.
    pub(crate) fn yard_rig(
        tw: &mut TestWorld,
        n: u32,
        name: &str,
        owner: PrincipalId,
    ) -> Result<ObjId, Box<dyn std::error::Error>> {
        yard_built(tw, n, name, owner, "tacsim.unit.tv_escort", |tv, mark| {
            crate::port::owned::OwnedBody::Rig(crate::port::map::RigRow {
                n: 1,
                mark,
                tv: tv.0,
                rooms: std::collections::BTreeMap::new(),
                vault: None,
            })
        })
    }

    fn yard_built(
        tw: &mut TestWorld,
        n: u32,
        name: &str,
        owner: PrincipalId,
        design: &str,
        body: impl FnOnce(ObjId, String) -> crate::port::owned::OwnedBody,
    ) -> Result<ObjId, Box<dyn std::error::Error>> {
        use crate::port::owned::{Held, OwnedHull};
        let staff = ObjId(1);
        let hull = tw
            .world_mut()
            .create(mush_core::ObjKind::Thing, name, staff, None)?;
        let mut out = mush_core::Outbox::new();
        let engine = tw.engine_mut();
        let mut ctx = mush_core::Ctx {
            w: &mut engine.world,
            actor: staff,
            switches: Default::default(),
            args: Default::default(),
            out: &mut out,
            reg: &engine.registry,
            module: Some(crate::NS.into()),
            typed_state: mush_core::ModuleActionState::unavailable(),
        };
        let issuer = mush_org::SystemPrincipalId::new("tacsim.registry").ok_or("an issuer")?;
        // An organization's hull stands in its root scope, as the yard titles one.
        let scope = match &owner {
            PrincipalId::Organization(id) => ctx
                .w
                .module_state::<OrgStore>()
                .and_then(|store| store.state().org(*id))
                .map(|org| org.root_scope),
            _ => None,
        };
        mush_economy::issue_title(&mut ctx, hull, owner, scope, issuer, None)
            .map_err(|e| format!("the title: {e}"))?;
        let mark = format!("SYN-{n:02}");
        let owned = OwnedHull {
            hull,
            design: CanonicalId::new(design)?,
            mark: mark.clone(),
            home: CanonicalId::new("ceres_port")?,
            provenance: 1,
            body: body(hull, mark),
        };
        tw.world_mut()
            .module_state_mut::<TacsimStore>()
            .ok_or("the store")?
            .yard
            .owned
            .insert(hull, Held::Present(Box::new(owned)));
        Ok(hull)
    }

    /// Give the yard-built `ship` a room.
    pub(crate) fn lay_room(
        w: &mut World,
        ship: ObjId,
        name: &str,
        room: ObjId,
    ) -> Result<(), Box<dyn std::error::Error>> {
        let store = w.module_state_mut::<TacsimStore>().ok_or("the store")?;
        let mut held = store.yard.owned.get(ship).ok_or("her row")?.clone();
        let crate::port::owned::Held::Present(owned) = &mut held else {
            return Err("her row does not read".into());
        };
        let crate::port::owned::OwnedBody::Ship(row) = &mut owned.body else {
            return Err("a ship".into());
        };
        row.rooms.insert(CanonicalId::new(name)?, room.0);
        store.yard.owned.insert(ship, held);
        Ok(())
    }

    /// `act`, run in a staff context.
    pub(crate) fn with_ctx<T>(
        tw: &mut TestWorld,
        act: impl FnOnce(&mut mush_core::Ctx<'_>) -> T,
    ) -> T {
        let mut out = mush_core::Outbox::new();
        let engine = tw.engine_mut();
        act(&mut mush_core::Ctx {
            w: &mut engine.world,
            actor: mush_core::GOD,
            switches: Default::default(),
            args: Default::default(),
            out: &mut out,
            reg: &engine.registry,
            module: Some(crate::NS.into()),
            typed_state: mush_core::ModuleActionState::unavailable(),
        })
    }

    /// `feed` as a client pulls it that wants all of it: every section, unless `args` names some.
    pub(crate) fn pull(
        tw: &mut TestWorld,
        actor: ObjId,
        feed: &'static str,
        mut args: Value,
    ) -> Option<Value> {
        let every: &[&str] = match feed {
            "port.industry" => &crate::port_industry_feed::SECTIONS,
            "port.finance" => &crate::port_finance_feed::SECTIONS,
            "port.fleet" => &crate::port_fleet_feed::SECTIONS,
            "port.operations" => &crate::port_operations_feed::SECTIONS,
            "port.network" => &crate::port_network_feed::SECTIONS,
            "port.jobs" => &crate::port_jobs_feed::SECTIONS,
            _ => return ask(tw, actor, feed, args),
        };
        if let Some(asked) = args.as_object_mut() {
            asked.entry("sections").or_insert_with(|| json!(every));
        }
        ask(tw, actor, feed, args)
    }

    /// `feed` as `actor`'s client asks for it with `args`, or nothing when the query is refused.
    pub(crate) fn ask(
        tw: &mut TestWorld,
        actor: ObjId,
        feed: &'static str,
        args: Value,
    ) -> Option<Value> {
        let (mut out, mut fx) = (mush_core::Outbox::new(), mush_core::Effects::new());
        tw.engine_mut().step(
            mush_core::Inbound::Query {
                conn: 1,
                actor,
                id: 1,
                name: feed.into(),
                args,
            },
            &mut out,
            &mut fx,
        );
        out.events().iter().find_map(|(_, event)| match event {
            OutputEvent::Reply { event, .. } => match event.as_ref() {
                OutputEvent::Panel { data, .. } => Some(data.clone()),
                _ => None,
            },
            _ => None,
        })
    }

    /// The port families of another composed game. The engine refuses a read through one of them as
    /// it refuses a read of a damaged record, so a test puts one in place of its own world's.
    pub(crate) fn foreign_handles() -> Result<PortHandles, &'static str> {
        wired_world()
            .world()
            .module_state::<PortHandles>()
            .cloned()
            .ok_or("port handles")
    }

    /// This world's own port families, to put a foreign one in.
    pub(crate) fn handles_mut(tw: &mut TestWorld) -> Result<&mut PortHandles, &'static str> {
        tw.world_mut()
            .module_state_mut::<PortHandles>()
            .ok_or("port handles")
    }

    /// Commit one typed record, as an authoritative action would.
    pub(crate) fn commit<K, V>(
        tw: &mut TestWorld,
        family: &mush_core::StateFamilyHandle<K, V>,
        key: &K,
        value: V,
    ) -> Result<(), Box<dyn std::error::Error>>
    where
        K: Send + Sync + 'static,
        V: Clone + Send + Sync + 'static,
    {
        let engine = tw.engine_mut();
        let prepared = {
            let mut txn = engine.action_transaction(family)?;
            if txn.get(family, key)?.is_some() {
                txn.replace(family, key, value)?;
            } else {
                txn.insert(family, key, value)?;
            }
            txn.prepare()?
        };
        let (_, install) = prepared.into_parts();
        engine.install_prepared_action(install)?;
        Ok(())
    }

    /// The rows of a capped list. Anything else, a bare array included, reads as no list, and so
    /// does one with no total that does not say its record is unreadable.
    pub(crate) fn rows(list: &Value) -> Result<&Vec<Value>, String> {
        match (&list["rows"], &list["total"], &list["truncated"]) {
            (Value::Array(rows), Value::Number(_), Value::Bool(_)) => Ok(rows),
            (Value::Array(rows), Value::Null, Value::Bool(_))
                if list["record_unreadable"] == json!(true) =>
            {
                Ok(rows)
            }
            _ => Err(format!("not a capped list: {list}")),
        }
    }

    /// Where `frame` breaks the naming rules of `docs/interface/08-panel-feeds.md`.
    pub(crate) fn name_faults(frame: &Value) -> Vec<String> {
        let mut faults = Vec::new();
        find_faults(frame, "", &mut faults);
        faults
    }

    fn is_object_id(v: &Value) -> bool {
        v.as_str().is_some_and(|text| text.parse::<ObjId>().is_ok())
    }

    fn find_faults(v: &Value, at: &str, faults: &mut Vec<String>) {
        match v {
            Value::Array(items) => {
                for item in items {
                    find_faults(item, at, faults);
                }
            }
            Value::Object(fields) => {
                for (key, value) in fields {
                    let at = format!("{at}.{key}");
                    let whole = value.is_null() || value.is_i64() || value.is_u64();
                    let ends = |tails: &[&str]| tails.iter().any(|tail| key.ends_with(tail));
                    let good = if key == "at" {
                        fields.contains_key("clock")
                    } else if at == ".schema.id" || value.is_boolean() {
                        true
                    } else if key == "id" || ends(&["_id"]) {
                        whole || is_object_id(value)
                    } else if ends(&["_secs"]) {
                        whole && ends(&["_ic_secs", "_utc_secs"])
                    } else if ends(&["_ic", "_utc", "_minor"]) {
                        whole
                    } else if ends(&["_days"]) {
                        // Crew-days are provisions, not a time.
                        whole && ends(&["ic_days", "crew_days"])
                    } else if matches!(key.as_str(), "port" | "site") {
                        fields.contains_key("port_name")
                    } else if key == "port_name" {
                        fields.contains_key("port") || fields.contains_key("site")
                    } else if key == "venue" {
                        // A price series names only its market.
                        let place = fields.contains_key("port") || fields.contains_key("site");
                        place == fields.contains_key("port_name")
                    } else {
                        !ends(&["_at", "_s", "_major", "_port", "_entry", "_venue"])
                            && !matches!(key.as_str(), "since" | "ts" | "utc" | "ic" | "secs")
                    };
                    if !good {
                        faults.push(format!("{at} = {value}"));
                    }
                    find_faults(value, &at, faults);
                }
            }
            _ => {}
        }
    }
}

#[cfg(test)]
mod tests {
    use super::test_rig::{ask, name_faults, wired_world};
    use super::*;
    use std::collections::BTreeSet;

    type TestResult = Result<(), Box<dyn std::error::Error>>;

    /// **B-498**: the clock goes with the number, whichever clock it is.
    #[test]
    fn a_deadline_says_its_clock() -> TestResult {
        for (clock, word) in [
            (EconomicClock::RealUtc, "utc"),
            (EconomicClock::WorldIc, "ic"),
            (EconomicClock::Manual, "manual"),
            (
                EconomicClock::Cadence(mush_economy::CadenceId(3)),
                "cadence",
            ),
        ] {
            check_eq!(
                deadline_json(EconomicDeadline { clock, at: 7 }),
                json!({ "clock": word, "at": 7 })
            );
        }
        Ok(())
    }

    /// The feeds by the live path. Each sends its header alone until sections are named, then
    /// those and no other, and refuses a name it does not have. The answer repeats the request.
    #[test]
    fn a_client_can_ask_for_named_sections_only() -> TestResult {
        let mut tw = wired_world();
        let alice = tw.spawn_player("Alice");
        for (feed, sections) in [
            ("port.industry", "facilities recipes orders bay core_shop"),
            (
                "port.finance",
                "credit accounts approvals holds lots coop coop_offer obligations contracts my_listings my_orders my_sales market_history order_depth",
            ),
            (
                "port.fleet",
                "hulls passengers captives crew_status unit_grants",
            ),
            (
                "port.operations",
                "license end_user rigs stations claims salvage used_hulls open_fields active_fields tickets notes",
            ),
            (
                "port.network",
                "relays envelopes factions my_memberships regions stances law_receipts relay_foundry \
                 relay_fleet isidis_operation",
            ),
            ("port.jobs", "board work crew_for_hire crew"),
        ] {
            let mut keys = |args: Value| -> Result<BTreeSet<String>, String> {
                let frame =
                    ask(&mut tw, alice, feed, args.clone()).ok_or(format!("{feed} answers"))?;
                let asked = if args.is_null() { json!({}) } else { args };
                if frame["params"] != asked {
                    return Err(format!("{feed}: {} for {asked}", frame["params"]));
                }
                let faults = name_faults(&frame);
                if !faults.is_empty() {
                    return Err(format!("{feed}: {faults:?}"));
                }
                let fields = frame.as_object().ok_or("an object")?;
                Ok(fields.keys().cloned().collect())
            };
            let named: BTreeSet<String> = sections.split_whitespace().map(str::to_owned).collect();
            let header = keys(json!({ "sections": [] }))?;
            for always in [
                "schema", "enabled", "params", "now_ic", "now_utc", "ic_rate", "port", "venue",
            ] {
                check!(header.contains(always), "{feed} sends {always}");
            }
            check!(header.is_disjoint(&named), "{feed}: {header:?}");
            for none in [json!({}), json!({ "sections": null }), Value::Null] {
                check_eq!((feed, keys(none)?), (feed, header.clone()));
            }
            let all: BTreeSet<String> = header.union(&named).cloned().collect();
            check_eq!((feed, keys(json!({ "sections": named }))?), (feed, all));
            for name in &named {
                let mut one = header.clone();
                one.insert(name.clone());
                check_eq!((feed, keys(json!({ "sections": [name] }))?), (feed, one));
            }
            check!(keys(json!({ "sections": ["no_such_section"] })).is_err());
        }
        Ok(())
    }
}
