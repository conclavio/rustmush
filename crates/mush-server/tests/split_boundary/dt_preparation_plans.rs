//! Private plans use the actual production roster and acknowledged coordinator.
use std::sync::Arc;

use mush_core::{
    AccountId, AccountIdentity, BehaviorBinding, BehaviorId, Engine, GOD, ObjId, ObjKind,
    OfferKeyRing, OfferSecret, ScheduleDriveCause,
};
use mush_server::action_coordinator::{ActionCoordinator, ActionPreflight};
use mush_store::{AuthoritativeStore, InMemoryStore};
use mush_tactics::detachment::planning::{ConsentState, Draft, PlanId, PlanningBook};
use mush_testkit::{TestWorld, text_of};
use serde_json::{Value, json};
use tacsim::detachment::planning::PlanningHandles;

use super::dt_unit_authority::{persist_legacy, stage, submit};

type TestResult<T = ()> = Result<T, Box<dyn std::error::Error>>;

struct Rig {
    world: TestWorld,
    organizer: ObjId,
    invitee: ObjId,
    stranger: ObjId,
    carrier: ObjId,
    unit: ObjId,
}

async fn fixture(store: &InMemoryStore) -> TestResult<Rig> {
    fixture_keyed(store, false).await
}
async fn fixture_keyed(store: &InMemoryStore, geology: bool) -> TestResult<Rig> {
    fixture_capped(store, geology, None).await
}
/// [`fixture_keyed`] with `[tacsim.field].max_units` at `field_cap` (doc 36a §11 row 5).
/// **The ground and the knobs one story runs under** (doc 40 cut FR.3; Q-38-29's both sizes):
/// the site every shared helper reads (`pulse`'s clerk, `staff_place_on_ahuna`, `promoted_by`,
/// `until_hosted`, `two_pilot_fixture`), and the field's cap and launch cycle. A story outside a
/// [`STORY`] scope stands on Ahuna Flank with the shipped knobs, as every story before the cut.
#[derive(Clone, Copy)]
struct Story {
    /// The site's port entry.
    site: &'static str,
    /// `[tacsim.field].max_units`, when not the shipped cap.
    cap: Option<u32>,
    /// `[tacsim.field].launch_cycle_s`, when not the shipped cycle.
    cycle_s: Option<u32>,
}

tokio::task_local! {
    static STORY: Story;
}

/// The story's scope, else Ahuna Flank with the shipped knobs.
fn story() -> Story {
    STORY.try_with(|story| *story).unwrap_or(Story {
        site: "ahuna_port",
        cap: None,
        cycle_s: None,
    })
}

async fn fixture_capped(
    store: &InMemoryStore,
    geology: bool,
    field_cap: Option<u32>,
) -> TestResult<Rig> {
    let mut config = mush_config::config::Config::default();
    config.tacsim.enabled = true;
    if let Some(cap) = field_cap.or(story().cap) {
        config.tacsim.field.max_units = cap;
    }
    if let Some(cycle) = story().cycle_s {
        config.tacsim.field.launch_cycle_s = cycle;
    }
    let llm = Arc::new(mush_llm::LlmService::from_config(
        &mush_llm::LlmConfig::default(),
    )?);
    let modules = mush_server::boot::game_modules(&config, &llm)?;
    let mut world = mush_server::persist::load_or_seed_world(store).await?;
    let mut ensure = |name: &str, kind| -> TestResult<ObjId> {
        let existing = world.iter().find(|row| row.name == name).map(|row| row.id);
        Ok(match existing {
            Some(id) => id,
            None => world.create(kind, name, GOD, Some(mush_core::LIMBO))?,
        })
    };
    let organizer = ensure("Planning organizer", ObjKind::Player)?;
    let invitee = ensure("Planning invitee", ObjKind::Player)?;
    let stranger = ensure("Planning outsider", ObjKind::Player)?;
    let carrier = ensure("Planning carrier", ObjKind::Thing)?;
    let unit = ensure("Hidden preferred unit name", ObjKind::Thing)?;
    // Production boot hydrates/seeds the immutable timeline before modules.
    // A rate-change action alone writes generation two, not its genesis.
    let configured = world.game_clock();
    mush_server::timeline::hydrate_world_timeline(&mut world, store, configured).await?;
    // Arm real periodic ticks on the same deterministic wall clock used below.
    world.set_now(100);
    let mut engine =
        Engine::with_modules(world, mush_server::world_task::base_registry(), modules)?;
    if geology {
        tacsim::surface::install_geology(
            &mut engine.world,
            mush_core::GeologyBoot::Key(mush_core::GeologySecret::new(1, [0x31; 32])?),
        );
    }
    mush_server::modules::boot_modules(&mut engine, store).await?;
    engine.world.set_now(100);
    engine.set_offer_keys(OfferKeyRing::new(OfferSecret::new(1, [0x42; 32])?, [])?);
    let mut world = TestWorld::from_engine(engine);
    persist_legacy(&mut world, store).await?;
    Ok(Rig {
        world,
        organizer,
        invitee,
        stranger,
        carrier,
        unit,
    })
}

fn text(world: &mut TestWorld, actor: ObjId, command: &str) -> String {
    world
        .run(actor, command)
        .iter()
        .map(|(_, event)| text_of(event))
        .collect::<Vec<_>>()
        .join("\n")
}

fn plan(rig: &Rig) -> Value {
    json!({"carrier":rig.carrier.0,"slots":[{"slot":1,"unit":rig.unit.0,
        "controller":{"kind":"player","character":rig.invitee.0},"role":"scout","mind":null}],
        "npc_commander":null,"financial_terms":null})
}

#[tokio::test]
async fn stock_surface_rigs_have_real_unoccupied_helm_consoles_across_restart() -> TestResult {
    let store = InMemoryStore::new();
    let rig = fixture(&store).await?;
    let port = tacsim::port::coop::programme_port(rig.world.world()).ok_or("program port")?;
    let rigs = port
        .map
        .vehicles
        .as_ref()
        .ok_or("actual stock rigs")?
        .rigs
        .clone();
    assert!(!rigs.is_empty());
    let pilot = mush_sim::StationId::new("pilot").ok_or("station")?;
    let helm = mush_core::ChannelId::new("helm").ok_or("channel")?;
    let spatial = rig
        .world
        .world()
        .module_state::<mush_sim::SpatialState>()
        .ok_or("spatial")?;
    let mut generations = Vec::new();
    for row in &rigs {
        let unit = ObjId(row.tv);
        let cab = ObjId(
            *row.rooms
                .get(&mush_core::CanonicalId::new("cab")?)
                .ok_or("authored cab")?,
        );
        let station = spatial
            .stations
            .get(&unit)
            .and_then(|s| s.stations.get(&pilot))
            .ok_or("authored physical station")?;
        assert_eq!(station.space, Some(cab));
        assert!(station.channels.contains(&helm));
        assert!(
            matches!(spatial.spaces.get(&cab).map(|s|&s.anchor),Some(mush_sim::SpaceAnchor::MovingObject{host}) if *host==unit)
        );
        assert!(
            spatial
                .assignments
                .get(&unit)
                .is_none_or(|a| a.seats.is_empty()),
            "authoring the station never assigns an operator"
        );
        generations.push((unit, spatial.control_generation(unit)));
    }
    drop(rig);
    let restarted = fixture(&store).await?;
    let spatial = restarted
        .world
        .world()
        .module_state::<mush_sim::SpatialState>()
        .ok_or("restored spatial")?;
    for (unit, generation) in generations {
        assert_eq!(
            spatial.control_generation(unit),
            generation,
            "reloading authored consoles must not churn control generations"
        );
        assert!(
            spatial
                .stations
                .get(&unit)
                .and_then(|s| s.stations.get(&pilot))
                .is_some()
        );
    }
    Ok(())
}

fn book(world: &TestWorld, owner: ObjId) -> TestResult<PlanningBook> {
    let handles = world
        .world()
        .module_state::<PlanningHandles>()
        .ok_or("planning handles")?;
    world
        .engine()
        .action_state()
        .get(&handles.families.books, &owner)?
        .cloned()
        .ok_or_else(|| "planning book missing".into())
}

fn draft(world: &TestWorld, owner: ObjId, id: u64) -> TestResult<Draft> {
    book(world, owner)?
        .drafts
        .get(&PlanId(id))
        .cloned()
        .ok_or_else(|| "draft missing".into())
}

fn declaration(verb: &str, draft: &Draft) -> String {
    format!(
        "+sortie/{verb} {}:{}:{}:{}",
        draft.organizer.0,
        draft.id.0,
        draft.revision,
        draft.plan_hash.as_str()
    )
}

async fn commit(
    world: &mut TestWorld,
    store: &InMemoryStore,
    actor: ObjId,
    line: &str,
) -> TestResult {
    let submission = submit(world, actor, line).map_err(|error| format!("{line}: {error}"))?;
    stage(world, store, &submission)
        .await
        .map_err(|error| format!("{line}: {error}"))?;
    let (bundle, installation) = world
        .engine_mut()
        .take_staged_action()?
        .ok_or("staged plan")?
        .into_parts();
    store
        .reserve_authoritative_intent((*bundle).clone())
        .await?;
    store
        .reconcile_authoritative(bundle.token(), bundle.bundle_hash())
        .await?;
    world.engine_mut().install_composed_action(installation)?;
    Ok(())
}

#[tokio::test]
async fn presets_drafts_and_actor_consent_survive_lost_ack_without_becoming_authority() -> TestResult
{
    let store = InMemoryStore::new();
    let mut rig = fixture(&store).await?;
    let payload = plan(&rig);
    let organizer = rig.organizer;
    let invitee = rig.invitee;
    let stranger = rig.stranger;
    commit(
        &mut rig.world,
        &store,
        organizer,
        &format!("+sortie/preset Private patrol={payload}"),
    )
    .await?;
    commit(&mut rig.world, &store, organizer, "+sortie/load 1:1").await?;
    commit(&mut rig.world, &store, organizer, "+sortie/load 1:1").await?;
    let original = book(&rig.world, organizer)?;
    assert_eq!(original.presets.len(), 1);
    assert_eq!(
        original.drafts.len(),
        2,
        "independent plans may prefer the same unit"
    );
    let accepted = draft(&rig.world, organizer, 2)?;
    assert!(
        text(
            &mut rig.world,
            stranger,
            &format!("+sortie/plan {}:2", organizer.0)
        )
        .contains("unavailable")
    );
    assert!(text(&mut rig.world, stranger, "+sortie/plans").contains("No saved plans"));
    let invited = text(&mut rig.world, invitee, "+sortie/invitations");
    assert!(invited.contains(&format!("+sortie/plan {}:2", organizer.0)));
    assert!(
        !invited.contains("Private patrol"),
        "invitation does not reveal private preset names"
    );
    let view = text(
        &mut rig.world,
        invitee,
        &format!("+sortie/plan {}:2", organizer.0),
    );
    assert!(view.contains(&declaration("accept", &accepted)));
    assert!(
        !view.contains("Hidden preferred unit name"),
        "unresolved references disclose no object name"
    );
    assert!(
        submit(&mut rig.world, organizer, &declaration("accept", &accepted)).is_err(),
        "organizer cannot consent for another actor"
    );
    let request = submit(&mut rig.world, invitee, &declaration("accept", &accepted))?;
    let ingress = stage(&mut rig.world, &store, &request).await?;
    let (bundle, installation) = rig
        .world
        .engine_mut()
        .take_staged_action()?
        .ok_or("staged acceptance")?
        .into_parts();
    store
        .reserve_authoritative_intent((*bundle).clone())
        .await?;
    let receipt = store
        .reconcile_authoritative(bundle.token(), bundle.bundle_hash())
        .await?;
    assert!(
        draft(&rig.world, organizer, 2)?.consents.is_empty(),
        "missing acknowledgement publishes nothing"
    );
    drop(installation);
    drop(rig);
    let mut rig = fixture(&store).await?;
    let accepted = draft(&rig.world, organizer, 2)?;
    assert_eq!(
        accepted
            .consents
            .get(&invitee)
            .ok_or("restarted consent")?
            .state,
        ConsentState::Accepted
    );
    assert!(draft(&rig.world, organizer, 3)?.consents.is_empty());
    let ActionPreflight::Finalized(retry) = ActionCoordinator::preflight(&store, ingress).await?
    else {
        return Err("acceptance retry lost its durable receipt".into());
    };
    assert_eq!(retry.token(), bundle.token());
    assert_eq!(retry.outcome(), receipt.outcome());
    assert!(
        submit(&mut rig.world, invitee, &declaration("ready", &accepted)).is_err(),
        "acceptance is not physical seating"
    );
    commit(
        &mut rig.world,
        &store,
        invitee,
        &declaration("decline", &accepted),
    )
    .await?;
    assert!(
        !text(&mut rig.world, invitee, "+sortie/invitations")
            .contains(&format!("+sortie/plan {}:2", organizer.0)),
        "declining frees invitation capacity"
    );
    commit(
        &mut rig.world,
        &store,
        invitee,
        &declaration("accept", &accepted),
    )
    .await?;
    assert!(
        text(&mut rig.world, invitee, "+sortie/invitations")
            .contains(&format!("+sortie/plan {}:2", organizer.0)),
        "explicit acceptance restores the invitation"
    );
    let mut changed = payload;
    changed["slots"][0]["role"] = json!("support");
    commit(
        &mut rig.world,
        &store,
        organizer,
        &format!("+sortie/edit 2:1={changed}"),
    )
    .await?;
    let edited = draft(&rig.world, organizer, 2)?;
    assert_eq!(edited.revision, 2);
    assert!(edited.consents.is_empty());
    assert_ne!(edited.plan_hash, accepted.plan_hash);
    assert!(submit(&mut rig.world, invitee, &declaration("accept", &accepted)).is_err());
    assert_eq!(
        book(&rig.world, organizer)?.presets,
        original.presets,
        "draft edits cannot rewrite the preset"
    );
    assert_eq!(
        draft(&rig.world, organizer, 3)?.plan,
        original.drafts.get(&PlanId(3)).ok_or("second draft")?.plan
    );
    commit(&mut rig.world, &store, organizer, "+sortie/discard 2:2").await?;
    assert!(
        !text(&mut rig.world, invitee, "+sortie/invitations")
            .contains(&format!("+sortie/plan {}:2", organizer.0))
    );
    Ok(())
}

#[tokio::test]
async fn replacement_input_cannot_reinterpret_an_earlier_queued_plan_selector() -> TestResult {
    let store = InMemoryStore::new();
    let mut rig = fixture(&store).await?;
    let payload = plan(&rig);
    let old = submit(
        &mut rig.world,
        rig.organizer,
        &format!("+sortie/preset Old={payload}"),
    )?;
    let newer = submit(
        &mut rig.world,
        rig.organizer,
        &format!("+sortie/preset New={payload}"),
    )?;
    assert!(stage(&mut rig.world, &store, &old).await.is_err());
    stage(&mut rig.world, &store, &newer).await?;
    let (bundle, installation) = rig
        .world
        .engine_mut()
        .take_staged_action()?
        .ok_or("new selector")?
        .into_parts();
    store
        .reserve_authoritative_intent((*bundle).clone())
        .await?;
    store
        .reconcile_authoritative(bundle.token(), bundle.bundle_hash())
        .await?;
    rig.world
        .engine_mut()
        .install_composed_action(installation)?;
    let book = book(&rig.world, rig.organizer)?;
    assert_eq!(book.presets.len(), 1);
    assert_eq!(book.presets.get(&PlanId(1)).ok_or("preset")?.name, "New");
    Ok(())
}

struct PilotAccount {
    actor: ObjId,
    account: AccountId,
}
impl AccountIdentity for PilotAccount {
    fn account_of(&self, actor: ObjId) -> Option<AccountId> {
        (actor == self.actor).then_some(self.account)
    }
}

/// **The `parent_id` with which `actor` can lend `capability` of `unit`**, as their client reads it in
/// `unit_grants` of `port.fleet` (doc 53 unit CL.48c).
fn parent_to_lend(
    world: &mut TestWorld,
    actor: ObjId,
    unit: ObjId,
    capability: &str,
) -> TestResult<u64> {
    let (mut out, mut fx) = (mush_core::Outbox::new(), mush_core::Effects::new());
    let query = mush_core::Inbound::Query {
        conn: 1,
        actor,
        id: 1,
        name: "port.fleet".into(),
        args: json!({ "sections": ["unit_grants"] }),
    };
    world.engine_mut().step(query, &mut out, &mut fx);
    let frame = out.events().iter().find_map(|(_, event)| match event {
        mush_proto::OutputEvent::Reply { event, .. } => match event.as_ref() {
            mush_proto::OutputEvent::Panel { data, .. } => Some(data.clone()),
            _ => None,
        },
        _ => None,
    });
    let frame = frame.ok_or("the fleet feed answers")?;
    let rows = frame["unit_grants"]["can_lend"]["rows"].as_array();
    let row = rows.into_iter().flatten().find(|row| {
        let words = row["capabilities"].as_array();
        row["unit_id"] == unit.to_string()
            && words.is_some_and(|words| words.contains(&json!(capability)))
    });
    let parent = row.and_then(|row| row["parent_id"].as_u64());
    Ok(parent.ok_or_else(|| format!("nothing to lend of {unit}: {frame}"))?)
}

fn ordinary(world: &mut TestWorld, actor: ObjId, command: &str) -> TestResult {
    let events = world.run(actor, command);
    if events.iter().any(|(_, event)| {
        matches!(event, mush_proto::OutputEvent::Sys(text)
        if text.spans().iter().any(|span| span.tag.as_deref() == Some("error")))
    }) {
        return Err(format!(
            "{command}: {:?}",
            events
                .iter()
                .map(|(_, event)| text_of(event))
                .collect::<Vec<_>>()
        )
        .into());
    }
    Ok(())
}

async fn install_due_handoff(world: &mut TestWorld, store: &InMemoryStore) -> TestResult {
    let page = world
        .engine()
        .discover_scheduled_actions(ScheduleDriveCause::Live, None, 64)?;
    let candidate = page
        .candidates()
        .iter()
        .find(|candidate| candidate.action().key().id.as_str() == "control_handoff_apply")
        .ok_or("due real handoff")?
        .clone();
    let ingress = ActionCoordinator::scheduled_ingress(candidate.action(), candidate.advance(), 1)?;
    let ActionPreflight::Vacant(permit) = ActionCoordinator::preflight(store, ingress).await?
    else {
        return Err("handoff schedule was not vacant".into());
    };
    ActionCoordinator::prepare_and_stage_scheduled(permit, world.engine_mut(), &candidate)?;
    let (bundle, installation) = world
        .engine_mut()
        .take_staged_action()?
        .ok_or("staged handoff")?
        .into_parts();
    store
        .reserve_authoritative_intent((*bundle).clone())
        .await?;
    store
        .reconcile_authoritative(bundle.token(), bundle.bundle_hash())
        .await?;
    world.engine_mut().install_composed_action(installation)?;
    Ok(())
}

async fn seated_fixture(rig: &mut Rig, store: &InMemoryStore) -> TestResult<ObjId> {
    let field = rig
        .world
        .world_mut()
        .create(ObjKind::Room, "Preparation field", GOD, None)?;
    let bay = rig
        .world
        .world_mut()
        .create(ObjKind::Room, "Preparation bay", GOD, None)?;
    for (object, behavior) in [
        (field, "sim.domain"),
        (bay, "sim.interior"),
        (rig.carrier, "sim.participant"),
        (rig.unit, "sim.participant"),
    ] {
        rig.world.world_mut().attach_behavior(
            object,
            BehaviorId::new(behavior)?,
            BehaviorBinding {
                schema_version: 1,
                attached_by: GOD,
                attached_at: 0,
            },
        )?;
    }
    ordinary(
        &mut rig.world,
        GOD,
        &format!("@unit/create #{}=tacsim.unit.line_tank", rig.unit.0),
    )?;
    ordinary(
        &mut rig.world,
        GOD,
        &format!("@domain/create #{}=sim.passive", field.0),
    )?;
    let domain = rig
        .world
        .world()
        .module_state::<mush_sim::data::SpatialState>()
        .ok_or("spatial state")?
        .domains
        .values()
        .find(|domain| domain.presentation_location == field)
        .ok_or("created domain")?
        .id;
    ordinary(
        &mut rig.world,
        GOD,
        &format!("@spatial/place/domain #{}={}", rig.carrier.0, domain.0),
    )?;
    persist_legacy(&mut rig.world, store).await?;
    commit(
        &mut rig.world,
        store,
        GOD,
        &format!("@spatial/space #{}=moving:#{}", bay.0, rig.carrier.0),
    )
    .await?;
    for command in [
        format!("@spatial/place/interior #{}=#{}", rig.unit.0, bay.0),
        format!(
            "@spatial/station #{}=pilot,pilot,channels:helm,space:#{}",
            rig.unit.0, bay.0
        ),
        format!("@spatial/assign #{}=pilot,#{}", rig.unit.0, rig.invitee.0),
    ] {
        ordinary(&mut rig.world, GOD, &command)?;
    }
    rig.world.world_mut().move_to(rig.invitee, bay)?;
    *rig.world
        .world_mut()
        .module_state_mut::<mush_sim::AccountOracle>()
        .ok_or("account oracle")? = mush_sim::AccountOracle::new(Arc::new(PilotAccount {
        actor: rig.invitee,
        account: AccountId::mint("PlanningPilot", 1)?,
    }));
    ordinary(
        &mut rig.world,
        rig.invitee,
        &format!("+focus #{}/pilot", rig.unit.0),
    )?;
    Ok(bay)
}

#[tokio::test]
async fn ready_requires_real_helm_lease_and_final_physical_revalidation() -> TestResult {
    let store = InMemoryStore::new();
    let mut rig = fixture(&store).await?;
    let bay = seated_fixture(&mut rig, &store).await?;
    persist_legacy(&mut rig.world, &store).await?;
    let payload = plan(&rig);
    commit(
        &mut rig.world,
        &store,
        rig.organizer,
        &format!("+sortie/draft {payload}"),
    )
    .await?;
    let selected = draft(&rig.world, rig.organizer, 1)?;
    commit(
        &mut rig.world,
        &store,
        rig.invitee,
        &declaration("accept", &selected),
    )
    .await?;
    ordinary(
        &mut rig.world,
        GOD,
        &format!("@asset/title #{}=#{}", rig.unit.0, GOD.0),
    )?;
    persist_legacy(&mut rig.world, &store).await?;
    commit(
        &mut rig.world,
        &store,
        GOD,
        &format!(
            "@unitgrant/issue #{}=#{} operate_crew",
            rig.unit.0, rig.invitee.0
        ),
    )
    .await?;
    let report = text(
        &mut rig.world,
        rig.invitee,
        &format!("+sortie/plan {}:1", rig.organizer.0),
    );
    assert!(
        report.contains("allowed now"),
        "Tacsim uses its own registered Org reader: {report}"
    );
    commit(&mut rig.world, &store, GOD, "@unitgrant/revoke 1").await?;
    let report = text(
        &mut rig.world,
        rig.invitee,
        &format!("+sortie/plan {}:1", rig.organizer.0),
    );
    assert!(
        report.contains("denied now"),
        "reports read current grant revocation: {report}"
    );
    let request = submit(
        &mut rig.world,
        rig.invitee,
        &declaration("ready", &selected),
    )?;
    assert!(
        stage(&mut rig.world, &store, &request).await.is_err(),
        "billet and focus alone are not the real typed helm lease"
    );
    commit(
        &mut rig.world,
        &store,
        rig.invitee,
        &format!("@station/handoff #{}/pilot", rig.unit.0),
    )
    .await?;
    install_due_handoff(&mut rig.world, &store).await?;
    let request = submit(
        &mut rig.world,
        rig.invitee,
        &declaration("ready", &selected),
    )?;
    stage(&mut rig.world, &store, &request).await?;
    rig.world
        .world_mut()
        .move_to(rig.invitee, mush_core::LIMBO)?;
    assert!(
        rig.world.engine_mut().take_staged_action().is_err(),
        "leaving the physical station invalidates final take"
    );
    assert_eq!(
        draft(&rig.world, rig.organizer, 1)?
            .consents
            .get(&rig.invitee)
            .ok_or("accepted")?
            .state,
        ConsentState::Accepted
    );
    rig.world.world_mut().move_to(rig.invitee, bay)?;
    persist_legacy(&mut rig.world, &store).await?;
    commit(
        &mut rig.world,
        &store,
        rig.invitee,
        &declaration("ready", &selected),
    )
    .await?;
    assert_eq!(
        draft(&rig.world, rig.organizer, 1)?
            .consents
            .get(&rig.invitee)
            .ok_or("ready")?
            .state,
        ConsentState::Ready
    );
    persist_legacy(&mut rig.world, &store).await?;
    drop(rig);
    let mut rig = fixture(&store).await?;
    let restored = draft(&rig.world, rig.organizer, 1)?;
    assert_eq!(
        restored
            .consents
            .get(&rig.invitee)
            .ok_or("restarted declaration")?
            .state,
        ConsentState::Ready
    );
    assert!(
        rig.world
            .world()
            .module_state::<mush_sim::FocusState>()
            .ok_or("focus")?
            .focus_of_actor(rig.invitee)
            .is_none(),
        "restarted readiness does not restore physical control"
    );
    let report = text(
        &mut rig.world,
        rig.invitee,
        &format!("+sortie/plan {}:1", rig.organizer.0),
    );
    assert!(report.contains("ready declared for this exact revision"));
    assert!(report.contains("not established"));
    Ok(())
}

#[tokio::test]
async fn activation_requires_current_player_readiness_station_and_helm_lease() -> TestResult {
    let store = InMemoryStore::new();
    let mut rig = fixture(&store).await?;
    let bay = seated_fixture(&mut rig, &store).await?;
    rig.world.world_mut().move_to(rig.organizer, bay)?;
    ordinary(
        &mut rig.world,
        GOD,
        &format!("@asset/title #{}=#{}", rig.unit.0, rig.organizer.0),
    )?;
    persist_legacy(&mut rig.world, &store).await?;
    commit(
        &mut rig.world,
        &store,
        rig.organizer,
        &format!(
            "@unitgrant/issue #{}=#{} operate_crew",
            rig.unit.0, rig.invitee.0
        ),
    )
    .await?;
    let payload = plan(&rig);
    commit(
        &mut rig.world,
        &store,
        rig.organizer,
        &format!("+sortie/draft {payload}"),
    )
    .await?;
    let selected = draft(&rig.world, rig.organizer, 1)?;
    commit(
        &mut rig.world,
        &store,
        rig.invitee,
        &declaration("accept", &selected),
    )
    .await?;
    let request = submit(&mut rig.world, rig.organizer, "+sortie/activate 1:1=combat")?;
    assert!(
        stage(&mut rig.world, &store, &request).await.is_err(),
        "Accepted is not Ready"
    );
    commit(
        &mut rig.world,
        &store,
        rig.invitee,
        &format!("@station/handoff #{}/pilot", rig.unit.0),
    )
    .await?;
    install_due_handoff(&mut rig.world, &store).await?;
    commit(
        &mut rig.world,
        &store,
        rig.invitee,
        &declaration("ready", &selected),
    )
    .await?;
    assert!(
        rig.world
            .engine()
            .authority_witness(&mush_core::AuthorityWitnessRequest::ControlLease {
                provider: mush_core::OwnerId::new("sim")?,
                subject: rig.unit,
                channel: mush_core::ChannelId::new("helm").ok_or("helm channel")?,
                holder: mush_core::PrincipalId::Object { id: rig.invitee },
            })?
            .is_some(),
        "the assigned player's real helm lease must exist"
    );
    let request = submit(&mut rig.world, rig.organizer, "+sortie/activate 1:1=combat")?;
    stage(&mut rig.world, &store, &request).await?;
    rig.world
        .world_mut()
        .move_to(rig.invitee, mush_core::LIMBO)?;
    assert!(rig.world.engine_mut().take_staged_action().is_err());
    rig.world.world_mut().move_to(rig.invitee, bay)?;
    persist_legacy(&mut rig.world, &store).await?;
    commit(
        &mut rig.world,
        &store,
        rig.organizer,
        "+sortie/activate 1:1=combat",
    )
    .await?;
    let accepted = text(
        &mut rig.world,
        rig.invitee,
        &format!("+sortie/active {}:1", rig.organizer.0),
    );
    assert!(accepted.contains("Prepared detachment"), "{accepted}");
    assert!(accepted.contains(&format!("player #{}", rig.invitee.0)));
    Ok(())
}

async fn field_fixture(store: &InMemoryStore) -> TestResult<(Rig, ObjId)> {
    field_operator_fixture(store, false).await
}

async fn field_operator_fixture(store: &InMemoryStore, npc: bool) -> TestResult<(Rig, ObjId)> {
    field_commander_fixture(store, npc, false).await
}
async fn field_commander_fixture(
    store: &InMemoryStore,
    npc: bool,
    commander: bool,
) -> TestResult<(Rig, ObjId)> {
    field_commander_fixture_capped(store, npc, commander, None).await
}
/// [`field_commander_fixture`] under a field cap (doc 36a §11 row 5).
async fn field_commander_fixture_capped(
    store: &InMemoryStore,
    npc: bool,
    commander: bool,
    field_cap: Option<u32>,
) -> TestResult<(Rig, ObjId)> {
    let mut rig = fixture_capped(store, false, field_cap).await?;
    let cab = rig
        .world
        .world_mut()
        .create(ObjKind::Room, "Field unit cockpit", GOD, None)?;
    rig.world.world_mut().attach_behavior(
        cab,
        BehaviorId::new("sim.interior")?,
        BehaviorBinding {
            schema_version: 1,
            attached_by: GOD,
            attached_at: 0,
        },
    )?;
    rig.world.world_mut().attach_behavior(
        rig.unit,
        BehaviorId::new("sim.participant")?,
        BehaviorBinding {
            schema_version: 1,
            attached_by: GOD,
            attached_at: 0,
        },
    )?;
    persist_legacy(&mut rig.world, store).await?;
    commit(
        &mut rig.world,
        store,
        GOD,
        &format!("@spatial/space #{}=moving:#{}", cab.0, rig.unit.0),
    )
    .await?;
    seated_fixture(&mut rig, store).await?;
    ordinary(&mut rig.world, rig.invitee, "+focus/release")?;
    ordinary(
        &mut rig.world,
        GOD,
        &format!("@spatial/unassign #{}=pilot", rig.unit.0),
    )?;
    if npc {
        hire_field_operator(&mut rig, store, commander).await?;
    }
    let (hull, ceres, crew, site) = {
        let port = tacsim::port::coop::programme_port(rig.world.world()).ok_or("program port")?;
        let row = port.map.hulls.first().ok_or("program hull")?;
        let site = rig
            .world
            .world()
            .module_state::<tacsim::TacsimStore>()
            .ok_or("tacsim")?
            .port_maps()
            .find(|m| m.entry.as_str() == story().site)
            .and_then(|m| m.domain)
            .ok_or("field site domain")?;
        (
            ObjId(row.hull),
            port.map.domain.ok_or("Ceres domain")?,
            ObjId(
                *row.rooms
                    .get(&mush_core::CanonicalId::new("crew")?)
                    .ok_or("crew room")?,
            ),
            site,
        )
    };
    for command in [
        format!("@asset/transfer #{}=#{}", hull.0, rig.organizer.0),
        format!("@spatial/place/domain #{}={ceres}", hull.0),
        // Staff constructs the real bay-equipped variant; no fake HullView or
        // placement/lease mirror substitutes for its authored port interior.
        format!("@unit/remove #{}", hull.0),
        format!("@unit/create #{}=tacsim.unit.dray_p", hull.0),
    ] {
        ordinary(&mut rig.world, GOD, &command)?;
    }
    rig.carrier = hull;
    let (bay, slot) = {
        let view =
            tacsim::port::ship::hull_view(rig.world.world(), hull).ok_or("real hull view")?;
        let (bay, room) = view.bay().ok_or("authored physical bay")?;
        (room, bay.slot.id.to_string())
    };
    for command in [
        format!("@spatial/slot #{}=berths,1", cab.0),
        format!(
            "@spatial/place/interior #{}=#{},{}",
            rig.unit.0, bay.0, slot
        ),
        format!(
            "@spatial/station #{}=pilot,pilot,channels:helm,space:#{}",
            rig.unit.0, cab.0
        ),
        format!("@asset/title #{}=#{}", rig.unit.0, rig.organizer.0),
    ] {
        ordinary(&mut rig.world, GOD, &command)?;
    }
    if npc {
        ordinary(
            &mut rig.world,
            rig.organizer,
            &format!("+sortie/board #{}", rig.invitee.0),
        )?;
    } else {
        ordinary(
            &mut rig.world,
            GOD,
            &format!("@spatial/assign #{}=pilot,#{}", rig.unit.0, rig.invitee.0),
        )?;
    }
    ordinary(
        &mut rig.world,
        GOD,
        &format!("@spatial/place/domain #{}={site}", hull.0),
    )?;
    rig.world.world_mut().move_to(rig.organizer, crew)?;
    if !npc {
        rig.world.world_mut().move_to(rig.invitee, cab)?;
        ordinary(
            &mut rig.world,
            rig.invitee,
            &format!("+focus #{}/pilot", rig.unit.0),
        )?;
    }
    persist_legacy(&mut rig.world, store).await?;
    commit(
        &mut rig.world,
        store,
        rig.organizer,
        &format!(
            "@unitgrant/issue #{}=#{} operate_crew",
            rig.unit.0, rig.invitee.0
        ),
    )
    .await?;
    let mut payload = plan(&rig);
    if npc {
        payload["slots"][0]["controller"]["kind"] = json!("npc");
        if commander {
            payload["npc_commander"] = json!(rig.invitee.0);
        }
    }
    commit(
        &mut rig.world,
        store,
        rig.organizer,
        &format!("+sortie/draft {payload}"),
    )
    .await?;
    if !npc {
        let selected = draft(&rig.world, rig.organizer, 1)?;
        commit(
            &mut rig.world,
            store,
            rig.invitee,
            &declaration("accept", &selected),
        )
        .await?;
        commit(
            &mut rig.world,
            store,
            rig.invitee,
            &format!("@station/handoff #{}/pilot", rig.unit.0),
        )
        .await?;
        install_due_handoff(&mut rig.world, store).await?;
        commit(
            &mut rig.world,
            store,
            rig.invitee,
            &declaration("ready", &selected),
        )
        .await?;
    }
    commit(
        &mut rig.world,
        store,
        rig.organizer,
        "+sortie/activate 1:1=combat",
    )
    .await?;
    Ok((rig, cab))
}

async fn hire_field_operator(rig: &mut Rig, store: &InMemoryStore, commander: bool) -> TestResult {
    use tacsim::detachment::crew::{CrewDuty, HireTerms, NpcMissionScope, OFFER_ATTR};
    let key = mush_atlas::RecordKey::new(
        mush_core::CanonicalId::new("neighborhood.ceres_freeport")?,
        mush_core::CanonicalId::new("room.c10_slack_line")?,
    );
    let room =
        tacsim::port::apply::room_by_key(rig.world.world(), &key).ok_or("actual crew bar")?;
    rig.world.world_mut().move_to(rig.organizer, room)?;
    ensure_credit_account(&mut rig.world, rig.organizer)?;
    let npc =
        rig.world
            .world_mut()
            .create(ObjKind::Npc, "Contracted field pilot", GOD, Some(room))?;
    let terms = HireTerms {
        schema: 1,
        port: mush_core::CanonicalId::new("ceres")?,
        mission_scope: if commander {
            NpcMissionScope::DetachmentCommander
        } else {
            NpcMissionScope::SubordinateOperator
        },
        duties: std::collections::BTreeSet::from([CrewDuty::Combat, CrewDuty::Mining]),
    };
    rig.world.world_mut().set_attr(
        npc,
        OFFER_ATTR,
        mush_core::Attr::json(serde_json::to_value(&terms)?, GOD),
    )?;
    persist_legacy(&mut rig.world, store).await?;
    commit(
        &mut rig.world,
        store,
        rig.organizer,
        &format!("+sortie/hire #{}={}", npc.0, terms.digest()?.to_hex()),
    )
    .await?;
    rig.invitee = npc;
    Ok(())
}

fn has_active_credit_account(world: &TestWorld, who: ObjId) -> bool {
    world
        .world()
        .module_state::<mush_economy::EconomyStore>()
        .is_some_and(|econ| {
            econ.snapshot()
                .accounts_of(&mush_org::PrincipalId::Object(who))
                .any(|a| {
                    a.instrument.as_str() == "tacsim.credit"
                        && a.status == mush_economy::AccountStatus::Active
                })
        })
}

fn ensure_credit_account(world: &mut TestWorld, who: ObjId) -> TestResult {
    if !has_active_credit_account(world, who) {
        let reply = text(
            world,
            GOD,
            &format!("@account/open #{}=tacsim.credit", who.0),
        );
        if !has_active_credit_account(world, who) {
            return Err(format!("failed to open credit account for #{}: {reply}", who.0).into());
        }
    }
    Ok(())
}

async fn mining_crew_fixture(store: &InMemoryStore) -> TestResult<(Rig, ObjId)> {
    mining_field_fixture(store, false).await
}
/// Pulses a fixture waits for every port to read ready (doc 48 unit PL.5: lane v39's two
/// Stickney stock rows and asks put the yard past forty).
const STOCK_PULSES: usize = 60;

async fn rented_mining_fixture(store: &InMemoryStore) -> TestResult<(Rig, ObjId)> {
    let mut rig = fixture_keyed(store, true).await?;
    ordinary(&mut rig.world, GOD, "@tacsim/time rate=24")?;
    for _ in 0..STOCK_PULSES {
        let status = text(&mut rig.world, GOD, "@tacsim/port status");
        let gated: Vec<_> = status
            .lines()
            .filter(|l| {
                l.ends_with(']')
                    && !l.starts_with("sky: ")
                    && !l.starts_with("geology: ")
                    && !(l.contains(" site: ")
                        && (l.contains("; opening, ")
                            || l.contains("; opening: its ground is still being mapped")))
            })
            .collect();
        if gated.len() > 1 && gated.iter().all(|l| l.ends_with("[ready]")) {
            break;
        }
        pulse(&mut rig.world, store, 6).await?;
    }
    *rig.world
        .world_mut()
        .module_state_mut::<mush_sim::AccountOracle>()
        .ok_or("account oracle")? = mush_sim::AccountOracle::new(Arc::new(PilotAccount {
        actor: rig.organizer,
        account: AccountId::mint("MiningCaptain", 1)?,
    }));
    let room = |world: &TestWorld, name: &str| -> TestResult<ObjId> {
        let key = mush_atlas::RecordKey::new(
            mush_core::CanonicalId::new("neighborhood.ceres_freeport")?,
            mush_core::CanonicalId::new(name)?,
        );
        tacsim::port::apply::room_by_key(world.world(), &key)
            .ok_or_else(|| format!("missing {name}").into())
    };
    let desk = room(&rig.world, "room.c05_registry")?;
    rig.world.world_mut().move_to(rig.organizer, desk)?;
    ordinary(&mut rig.world, rig.organizer, "+coop/enroll Field Moth")?;
    ordinary(&mut rig.world, rig.organizer, "+coop/refit prospector")?;
    ordinary(&mut rig.world, rig.organizer, "+license/buy go")?;
    let counter = room(&rig.world, "room.c07_exchange")?;
    rig.world.world_mut().move_to(rig.organizer, counter)?;
    ordinary(&mut rig.world, rig.organizer, "+tv/lease go")?;
    let lease = rig
        .world
        .world()
        .module_state::<tacsim::TacsimStore>()
        .ok_or("tacsim")?
        .tv_leases_of(rig.organizer)
        .find(|l| l.live())
        .cloned()
        .ok_or("actual leased stock rig")?;
    rig.unit = lease.tv;
    rig.carrier = lease.hull;
    let cab = {
        let (_, row) =
            tacsim::port::vehicle::rig_row(rig.world.world(), rig.unit).ok_or("stock rig")?;
        ObjId(
            *row.rooms
                .get(&mush_core::CanonicalId::new("cab")?)
                .ok_or("cab")?,
        )
    };
    persist_legacy(&mut rig.world, store).await?;
    Ok((rig, cab))
}
async fn mining_field_fixture(store: &InMemoryStore, pair: bool) -> TestResult<(Rig, ObjId)> {
    pair_field_fixture(store, pair, "crew.ilya_mendes", "mining").await
}
/// The shipped crew member `crew` hired for `duty`, flying rig 1 onto Ahuna Flank; with `pair`,
/// the organizer leads from rig 2 beside them.
async fn pair_field_fixture(
    store: &InMemoryStore,
    pair: bool,
    crew: &str,
    duty: &str,
) -> TestResult<(Rig, ObjId)> {
    let (mut rig, cab) = rented_mining_fixture(store).await?;
    commit(&mut rig.world, store, rig.organizer, "+tv/1/permissions go").await?;
    let rented_leader = if pair {
        ordinary(&mut rig.world, rig.organizer, "+tv/lease go")?;
        persist_legacy(&mut rig.world, store).await?;
        commit(&mut rig.world, store, rig.organizer, "+tv/2/permissions go").await?;
        Some(
            rig.world
                .world()
                .module_state::<tacsim::TacsimStore>()
                .ok_or("rentals")?
                .tv_leases_of(rig.organizer)
                .find(|r| r.live() && r.slot == 2)
                .ok_or("second rig")?
                .tv,
        )
    } else {
        None
    };
    // Hire the actual shipped person, then lend through the owner's real loan.
    rig.invitee = rig
        .world
        .world()
        .module_state::<mush_content::ContentState>()
        .and_then(|s| {
            s.latches.applied(
                &mush_core::CanonicalId::new(tacsim::detachment::crew::content::PACK).ok()?,
            )
        })
        .and_then(|l| l.entries().get(&mush_core::CanonicalId::new(crew).ok()?))
        .and_then(mush_content::AppliedEntry::object)
        .ok_or("shipped crew")?;
    let terms: tacsim::detachment::crew::HireTerms = serde_json::from_value(
        rig.world
            .world()
            .attr(rig.invitee, tacsim::detachment::crew::OFFER_ATTR)
            .and_then(|a| a.as_json())
            .ok_or("authored crew terms")?
            .clone(),
    )?;
    let room = rig
        .world
        .world()
        .get(rig.invitee)
        .and_then(|o| o.location)
        .ok_or("crew bar")?;
    rig.world.world_mut().move_to(rig.organizer, room)?;
    persist_legacy(&mut rig.world, store).await?;
    commit(
        &mut rig.world,
        store,
        rig.organizer,
        &format!(
            "+sortie/hire #{}={}",
            rig.invitee.0,
            terms.digest()?.to_hex()
        ),
    )
    .await?;
    ordinary(
        &mut rig.world,
        rig.organizer,
        &format!("+sortie/board #{}", rig.invitee.0),
    )?;
    persist_legacy(&mut rig.world, store).await?;
    let loan = parent_to_lend(&mut rig.world, rig.organizer, rig.unit, "unit.operate_crew")?;
    commit(
        &mut rig.world,
        store,
        rig.organizer,
        &format!(
            "@unitgrant/issue #{}=#{} operate_crew parent={loan}",
            rig.unit.0, rig.invitee.0
        ),
    )
    .await?;
    let site = rig
        .world
        .world()
        .module_state::<tacsim::TacsimStore>()
        .ok_or("tacsim")?
        .port_maps()
        .find(|m| m.entry.as_str() == story().site)
        .and_then(|m| m.domain)
        .ok_or("Ahuna domain")?;
    let mut opened = false;
    for _ in 0..80 {
        let status = text(&mut rig.world, GOD, "@tacsim/port status");
        if status
            .lines()
            .any(|l| l.contains(&format!("{} site:", story().site)) && l.ends_with("[ready]"))
        {
            opened = true;
            break;
        }
        pulse(&mut rig.world, store, 6).await?;
    }
    assert!(
        opened,
        "the real site opener must finish before the carrier arrives"
    );
    ordinary(
        &mut rig.world,
        GOD,
        &format!("@spatial/place/domain #{}={site}", rig.carrier.0),
    )?;
    let crew_room = {
        let port = tacsim::port::coop::programme_port(rig.world.world()).ok_or("programme")?;
        let row = port
            .map
            .hulls
            .iter()
            .find(|r| r.hull == rig.carrier.0)
            .ok_or("charter hull")?;
        ObjId(
            *row.rooms
                .get(&mush_core::CanonicalId::new("crew")?)
                .ok_or("crew")?,
        )
    };
    rig.world.world_mut().move_to(rig.organizer, crew_room)?;
    let leader = if let Some(unit) = rented_leader {
        let view =
            tacsim::port::ship::hull_view(rig.world.world(), rig.carrier).ok_or("carrier")?;
        let (_, bay) = view.bay().ok_or("bay")?;
        rig.world.world_mut().move_to(rig.organizer, bay)?;
        ordinary(&mut rig.world, rig.organizer, "+tv/2 board")?;
        rig.world.connect(rig.organizer);
        ordinary(
            &mut rig.world,
            rig.organizer,
            &format!("+focus #{}/pilot", unit.0),
        )?;
        Some(unit)
    } else {
        None
    };
    persist_legacy(&mut rig.world, store).await?;
    let mut payload = plan(&rig);
    payload["slots"][0]["controller"]["kind"] = json!("npc");
    if let Some(unit) = leader {
        payload["slots"].as_array_mut().ok_or("slots")?.push(json!({"slot":2,"unit":unit.0,"controller":{"kind":"player","character":rig.organizer.0},"role":"scout","mind":null}));
    }

    commit(
        &mut rig.world,
        store,
        rig.organizer,
        &format!("+sortie/draft {payload}"),
    )
    .await?;
    if let Some(unit) = leader {
        let selected = draft(&rig.world, rig.organizer, 1)?;
        commit(
            &mut rig.world,
            store,
            rig.organizer,
            &declaration("accept", &selected),
        )
        .await?;
        commit(
            &mut rig.world,
            store,
            rig.organizer,
            &format!("@station/handoff #{}/pilot", unit.0),
        )
        .await?;
        install_due_handoff(&mut rig.world, store).await?;
        commit(
            &mut rig.world,
            store,
            rig.organizer,
            &declaration("ready", &selected),
        )
        .await?;
    }
    commit(
        &mut rig.world,
        store,
        rig.organizer,
        &format!("+sortie/activate 1:1={duty}"),
    )
    .await?;
    let seating = submit(&mut rig.world, rig.organizer, "+sortie/seat 1:1=1")?;
    persist_legacy(&mut rig.world, store).await?;
    land_request(&mut rig.world, store, &seating).await?;
    install_due_handoff(&mut rig.world, store).await?;
    commit(&mut rig.world, store, rig.organizer, "+sortie/launch 1:1=1").await?;
    let departure = flight(&rig.world, rig.unit, 1)?;
    let finish = fire_flight(&mut rig.world, store, departure.due.at).await?;
    land_request(&mut rig.world, store, &finish).await?;
    if let Some(unit) = leader {
        commit(&mut rig.world, store, rig.organizer, "+sortie/launch 1:1=2").await?;
        let due = flight(&rig.world, unit, 1)?.due.at;
        for _ in 0..5 {
            if flight(&rig.world, unit, 1)?.phase == tacsim::detachment::sortie::Phase::Field {
                break;
            }
            let finish = fire_flight(&mut rig.world, store, due).await?;
            land_request(&mut rig.world, store, &finish).await?;
        }
        commit(&mut rig.world, store, rig.organizer, "+sortie/refresh 1:1").await?;
        // A newly field-eligible player settles under the existing succession
        // policy before taking priority. At this fixture's 24x IC rate, one
        // real second is longer than that three-IC-second interval.
        pulse(&mut rig.world, store, 1).await?;
        commit(&mut rig.world, store, rig.organizer, "+sortie/refresh 1:1").await?;
        assert_eq!(
            field_roster(&rig.world, rig.organizer)?
                .leader()
                .map(|l| l.character),
            Some(rig.organizer)
        );
    }
    Ok((rig, cab))
}

#[tokio::test]
async fn hired_mining_operator_uses_real_stock_rig_and_existing_surface_host() -> TestResult {
    let store = InMemoryStore::new();
    let (mut rig, cab) = mining_crew_fixture(&store).await?;
    assert_eq!(
        rig.world.world().get(rig.invitee).and_then(|o| o.location),
        Some(cab)
    );
    assert!(actual_helm(&rig.world, rig.unit, rig.invitee)?);
    let before = flight(&rig.world, rig.unit, 1)?;
    let line = text(&mut rig.world, rig.invitee, "+tv/1 scan");
    assert!(!line.contains("no charter"), "{line}");
    commit(&mut rig.world, &store, rig.invitee, "+tv/1 scan go").await?;
    let h = rig
        .world
        .world()
        .module_state::<tacsim::port::PortHandles>()
        .ok_or("ports")?;
    let record = rig
        .world
        .engine()
        .action_state()
        .get(
            &h.families.excursions,
            &tacsim::surface::excursion::RigKey(rig.unit),
        )?
        .ok_or("real surface work")?;
    assert_eq!(
        record
            .field_crew
            .as_ref()
            .ok_or("physical crew link")?
            .operator,
        rig.invitee
    );
    assert_eq!(
        record.excursion.as_ref().ok_or("excursion")?.operator,
        rig.invitee
    );
    assert!(record.sortie.is_none(), "DT retains the only epoch");
    assert_eq!(flight(&rig.world, rig.unit, 1)?, before);
    settle_surface(&mut rig, &store).await?;
    let record = surface_record(&rig.world, rig.unit)?.ok_or("surface record")?;
    assert_eq!(
        record.last.as_ref().ok_or("actual scan outcome")?.result,
        tacsim::surface::excursion::ActResult::Done
    );
    let drive = adjacent_drive(&mut rig, &store).await?;
    persist_legacy(&mut rig.world, &store).await?;
    land_request(&mut rig.world, &store, &drive).await?;
    settle_surface(&mut rig, &store).await?;
    assert_eq!(
        surface_record(&rig.world, rig.unit)?
            .ok_or("surface record")?
            .last
            .ok_or("drive outcome")?
            .result,
        tacsim::surface::excursion::ActResult::Done
    );
    commit(&mut rig.world, &store, rig.invitee, "+tv/1 sound go").await?;
    settle_surface(&mut rig, &store).await?;
    // Choose only from this NPC's own completed sounding, never a staff geology peek.
    let site = mush_core::CanonicalId::new("ahuna_port")?;
    let chart = {
        let h = rig
            .world
            .world()
            .module_state::<tacsim::port::PortHandles>()
            .ok_or("ports")?;
        rig.world
            .engine()
            .action_state()
            .get(
                &h.families.charts,
                &tacsim::surface::chart::ChartKey {
                    principal: rig.invitee,
                    site: site.clone(),
                },
            )?
            .cloned()
            .ok_or("NPC's own chart")?
    };
    let mut pockets = Vec::new();
    let stand = chart.sound_stand.ok_or("sounding stand")?;
    for y in 0..64 {
        for x in 0..64 {
            if !chart.pocket_sounded((x, y)) {
                continue;
            }
            let reading = tacsim::surface::chart::pocket_reading(
                rig.world.world(),
                &site,
                Some(&chart),
                (x, y),
            );
            if ["lean", "fair", "rich"]
                .iter()
                .any(|word| reading.contains(word))
            {
                pockets.push((
                    (x * 4 + 2 - stand[0]).abs() + (y * 4 + 2 - stand[1]).abs(),
                    x,
                    y,
                ));
            }
        }
    }
    pockets.sort();
    let mut moved = false;
    for (_, x, y) in pockets {
        let address = tacsim::surface::address::pocket_address(x, y).ok_or("pocket")?;
        text(
            &mut rig.world,
            rig.invitee,
            &format!("+tv/1 drive {address} go"),
        );
        if let Some(request) = rig.world.engine_mut().take_authoritative_submit() {
            persist_legacy(&mut rig.world, &store).await?;
            land_request(&mut rig.world, &store, &request).await?;
            settle_surface(&mut rig, &store).await?;
            moved = true;
            break;
        }
    }
    assert!(moved, "the own sounding must offer reachable ore");
    commit(&mut rig.world, &store, rig.invitee, "+tv/1 mine 1 go").await?;
    let run = surface_record(&rig.world, rig.unit)?
        .ok_or("surface")?
        .run
        .ok_or("run")?;
    let inventory = rig
        .world
        .world()
        .module_state::<mush_inventory::InventoryHandles>()
        .ok_or("inventory")?;
    let key = mush_inventory::pool_key(
        mush_inventory::EndpointRef(mush_economy::VaultId(run.source.ok_or("source")?)),
        &run.good,
    )?;
    let source_before = pool_amount(
        &rig.world,
        mush_economy::VaultId(run.source.ok_or("source")?),
        &run.good,
    )?;
    assert!(
        rig.world
            .engine()
            .action_state()
            .get(&inventory.0.pools, &key)?
            .is_some(),
        "the site opener must supply the real deposit inventory"
    );
    settle_surface(&mut rig, &store).await?;
    let mining_outcome = surface_record(&rig.world, rig.unit)?
        .ok_or("surface record")?
        .last
        .ok_or("mining outcome")?;
    assert_eq!(
        mining_outcome.result,
        tacsim::surface::excursion::ActResult::Done,
        "{mining_outcome:?}"
    );
    let mined = surface_record(&rig.world, rig.unit)?
        .ok_or("surface record")?
        .last
        .ok_or("actual cycle")?
        .mined
        .ok_or("mining receipt")?;
    assert!(
        mined.tonnes > 0,
        "real ore must move from the site into this rig's hopper: {mined:?}"
    );
    assert_eq!(
        pool_amount(
            &rig.world,
            mush_economy::VaultId(run.source.ok_or("source")?),
            &run.good
        )?,
        source_before - i64::from(mined.tonnes)
    );
    assert_eq!(
        pool_amount(&rig.world, mush_economy::VaultId(run.hopper), &run.good)?,
        i64::from(mined.tonnes)
    );
    commit(&mut rig.world, &store, rig.invitee, "+tv/1 recover go").await?;
    settle_surface(&mut rig, &store).await?;
    assert_eq!(
        surface_record(&rig.world, rig.unit)?
            .ok_or("surface record")?
            .last
            .ok_or("recover outcome")?
            .result,
        tacsim::surface::excursion::ActResult::Done
    );
    for _ in 0..4 {
        if flight(&rig.world, rig.unit, 1)?.phase == tacsim::detachment::sortie::Phase::Returned {
            break;
        }
        pulse(&mut rig.world, &store, 6).await?;
    }
    assert_eq!(
        flight(&rig.world, rig.unit, 1)?.phase,
        tacsim::detachment::sortie::Phase::Returned
    );
    let record = surface_record(&rig.world, rig.unit)?.ok_or("surface record")?;
    assert_eq!(
        record.last.as_ref().ok_or("unload receipt")?.kind,
        tacsim::surface::excursion::ActKind::Unload,
        "a loaded recovery must finish the real unload"
    );
    assert!(record.excursion.is_none() && record.sortie.is_none() && record.charge.in_bay);
    let hold = {
        let view =
            tacsim::port::ship::hull_view(rig.world.world(), rig.carrier).ok_or("carrier")?;
        tacsim::port::ship::hold_vault(rig.world.world(), &view).ok_or("hold")?
    };
    assert_eq!(
        pool_amount(&rig.world, hold, &run.good)?,
        i64::from(mined.tonnes)
    );
    assert_eq!(
        pool_amount(&rig.world, mush_economy::VaultId(run.hopper), &run.good)?,
        0
    );
    commit(
        &mut rig.world,
        &store,
        rig.organizer,
        "+sortie/launch 1:1=1",
    )
    .await?;
    assert_eq!(
        flight(&rig.world, rig.unit, 2)?.phase,
        tacsim::detachment::sortie::Phase::Departing
    );
    Ok(())
}

fn surface_record(
    world: &TestWorld,
    unit: ObjId,
) -> TestResult<Option<tacsim::surface::excursion::RigRecord>> {
    let h = world
        .world()
        .module_state::<tacsim::port::PortHandles>()
        .ok_or("ports")?;
    Ok(world
        .engine()
        .action_state()
        .get(
            &h.families.excursions,
            &tacsim::surface::excursion::RigKey(unit),
        )?
        .cloned())
}

fn pool_amount(
    world: &TestWorld,
    vault: mush_economy::VaultId,
    good: &mush_core::CanonicalId,
) -> TestResult<i64> {
    let inventory = world
        .world()
        .module_state::<mush_inventory::InventoryHandles>()
        .ok_or("inventory")?;
    let key = mush_inventory::pool_key(mush_inventory::EndpointRef(vault), good)?;
    Ok(world
        .engine()
        .action_state()
        .get(&inventory.0.pools, &key)?
        .map_or(0, |s| s.current()))
}

async fn adjacent_drive(
    rig: &mut Rig,
    store: &InMemoryStore,
) -> TestResult<Box<mush_core::AuthoritativeSubmit>> {
    let mut diagnostics = Vec::new();
    for bearing in ["n", "ne", "e", "se", "s", "sw", "w", "nw"]
        .into_iter()
        .cycle()
        .take(16)
    {
        diagnostics.push(text(
            &mut rig.world,
            rig.invitee,
            &format!("+tv/1 drive {bearing} 20 go"),
        ));
        if let Some(request) = rig.world.engine_mut().take_authoritative_submit() {
            return Ok(request);
        }
        pulse(&mut rig.world, store, 6).await?;
    }
    Err(format!("no drivable adjacent ground: {diagnostics:?}").into())
}

#[tokio::test]
async fn physical_surface_completed_movement_still_spends_charge_after_station_loss() -> TestResult
{
    let store = InMemoryStore::new();
    let (mut rig, _) = mining_crew_fixture(&store).await?;
    let start = adjacent_drive(&mut rig, &store).await?;
    persist_legacy(&mut rig.world, &store).await?;
    land_request(&mut rig.world, &store, &start).await?;
    let before = surface_record(&rig.world, rig.unit)?.ok_or("surface record")?;
    let act = before.act.as_ref().ok_or("drive")?;
    assert!(act.reserved_cu > 0);
    let rate = i64::from(rig.world.world().world_timeline().current().rate.max(1));
    let ahead = (act.due_ic - rig.world.world().world_ic_now().at).max(0);
    let now = rig.world.world().now() + ((ahead + rate - 1) / rate).max(6);
    rig.world.set_now(now);
    rig.world.fire_due(now * 1000);
    let mut finish = None;
    while let Some(request) = rig.world.engine_mut().take_authoritative_submit() {
        if request.action.key().id.as_str() == tacsim::surface::act::SURFACE_DONE_ACTION
            && request.actor == rig.invitee
        {
            finish = Some(request);
        }
    }
    ordinary(
        &mut rig.world,
        GOD,
        &format!("@spatial/unassign #{}=pilot", rig.unit.0),
    )?;
    persist_legacy(&mut rig.world, &store).await?;
    let finish = finish.ok_or("actual drive finish")?;
    land_request(&mut rig.world, &store, &finish).await?;
    let after = surface_record(&rig.world, rig.unit)?.ok_or("surface record")?;
    assert_eq!(
        after.last.ok_or("actual outcome")?.result,
        tacsim::surface::excursion::ActResult::Done
    );
    assert_eq!(
        after.charge.value_cu,
        before.charge.value_cu - act.reserved_cu,
        "a later control change cannot refund an actual drive"
    );
    Ok(())
}

#[tokio::test]
async fn physical_surface_final_take_rechecks_current_asset_permission() -> TestResult {
    let store = InMemoryStore::new();
    let (mut rig, _) = mining_crew_fixture(&store).await?;
    let request = submit(&mut rig.world, rig.invitee, "+tv/1 scan go")?;
    stage(&mut rig.world, &store, &request).await?;
    let org = {
        let economy = rig
            .world
            .world()
            .module_state::<mush_economy::EconomyStore>()
            .ok_or("economy")?;
        let mush_org::PrincipalId::Organization(org) = economy
            .snapshot()
            .asset(rig.unit)
            .ok_or("title")?
            .title_owner
        else {
            return Err("lessor".into());
        };
        org
    };
    ordinary(&mut rig.world, GOD, &format!("@org/status {org}=suspended"))?;
    assert!(rig.world.engine_mut().take_staged_action().is_err());
    assert!(surface_record(&rig.world, rig.unit)?.is_none());
    assert_eq!(
        flight(&rig.world, rig.unit, 1)?.phase,
        tacsim::detachment::sortie::Phase::Field
    );
    Ok(())
}

#[tokio::test]
async fn physical_field_idle_wait_does_not_recall_the_crew() -> TestResult {
    let store = InMemoryStore::new();
    let (mut rig, _) = mining_crew_fixture(&store).await?;
    commit(&mut rig.world, &store, rig.invitee, "+tv/1 scan go").await?;
    settle_surface(&mut rig, &store).await?;
    let before = surface_record(&rig.world, rig.unit)?.ok_or("surface record")?;
    let rate = i64::from(rig.world.world().world_timeline().current().rate.max(1));
    pulse(&mut rig.world, &store, 2 * 86_400 / rate + 1).await?;
    let after = surface_record(&rig.world, rig.unit)?.ok_or("surface record")?;
    assert_eq!(
        after.ordinal, before.ordinal,
        "idle recall cannot issue a new physical control action"
    );
    assert!(after.act.is_none() && after.run.is_none() && after.excursion.is_some());
    assert_eq!(
        flight(&rig.world, rig.unit, 1)?.phase,
        tacsim::detachment::sortie::Phase::Field
    );
    Ok(())
}

#[tokio::test]
async fn physical_surface_station_loss_finishes_without_a_reading_or_charge_spend() -> TestResult {
    let store = InMemoryStore::new();
    let (mut rig, _) = mining_crew_fixture(&store).await?;
    commit(&mut rig.world, &store, rig.invitee, "+tv/1 scan go").await?;
    let before = surface_record(&rig.world, rig.unit)?.ok_or("surface record")?;
    ordinary(
        &mut rig.world,
        GOD,
        &format!("@spatial/unassign #{}=pilot", rig.unit.0),
    )?;
    persist_legacy(&mut rig.world, &store).await?;
    settle_surface(&mut rig, &store).await?;
    let after = surface_record(&rig.world, rig.unit)?.ok_or("surface record")?;
    assert_eq!(after.charge, before.charge);
    assert_eq!(
        after.last.ok_or("actual refusal")?.result,
        tacsim::surface::excursion::ActResult::Refused {
            code: tacsim::surface::excursion::RefusedCode::Unworked
        }
    );
    let h = rig
        .world
        .world()
        .module_state::<tacsim::port::PortHandles>()
        .ok_or("ports")?;
    assert!(
        rig.world
            .engine()
            .action_state()
            .get(
                &h.families.charts,
                &tacsim::surface::chart::ChartKey {
                    principal: rig.invitee,
                    site: before.excursion.ok_or("excursion")?.site
                }
            )?
            .is_none()
    );
    assert_eq!(
        flight(&rig.world, rig.unit, 1)?.phase,
        tacsim::detachment::sortie::Phase::Field
    );
    Ok(())
}
async fn settle_surface(rig: &mut Rig, store: &InMemoryStore) -> TestResult {
    for _ in 0..16 {
        let record = surface_record(&rig.world, rig.unit)?.ok_or("surface work")?;
        let due = record
            .act
            .as_ref()
            .map(|a| a.due_ic)
            .into_iter()
            .chain(record.run.as_ref().map(|r| r.due_ic))
            .min();
        let Some(due) = due else {
            if record.queued.is_some() {
                pulse(&mut rig.world, store, 6).await?;
                continue;
            }
            return Ok(());
        };
        let rate = i64::from(rig.world.world().world_timeline().current().rate.max(1));
        let ahead = (due - rig.world.world().world_ic_now().at).max(0);
        let now = rig.world.world().now() + ((ahead + rate - 1) / rate).max(6);
        rig.world.set_now(now);
        rig.world.fire_due(now * 1000);
        persist_legacy(&mut rig.world, store).await?;
        while let Some(request) = rig.world.engine_mut().take_authoritative_submit() {
            land_request(&mut rig.world, store, &request).await?;
        }
    }
    Err("surface work did not settle".into())
}

async fn drain_submits(world: &mut TestWorld, store: &InMemoryStore) -> TestResult {
    // Keep background site opening bounded to this story's Ahuna site. Other
    // clerks verify by pull and retry later; every landed act uses the coordinator.
    let other_sites: std::collections::BTreeSet<_> = world
        .world()
        .module_state::<tacsim::TacsimStore>()
        .ok_or("tacsim")?
        .port_maps()
        .filter(|m| m.entry.as_str() != story().site)
        .filter_map(|m| m.site.as_ref().and_then(|s| s.clerk).map(ObjId))
        .collect();
    while let Some(request) = world.engine_mut().take_authoritative_submit() {
        if other_sites.contains(&request.actor) {
            continue;
        }
        land_request(world, store, &request).await?;
    }
    Ok(())
}

async fn pulse(world: &mut TestWorld, store: &InMemoryStore, seconds: i64) -> TestResult {
    let now = world.world().now() + seconds;
    world.set_now(now);
    world.fire_due(now * 1000);
    persist_legacy(world, store).await?;
    drain_submits(world, store).await?;
    Ok(())
}

#[tokio::test]
async fn stock_cab_console_is_added_to_an_existing_rig_on_restart() -> TestResult {
    let store = InMemoryStore::new();
    let mut rig = fixture(&store).await?;
    let unit = ObjId(
        tacsim::port::coop::programme_port(rig.world.world())
            .ok_or("programme")?
            .map
            .vehicles
            .as_ref()
            .ok_or("vehicles")?
            .rigs
            .first()
            .ok_or("rig")?
            .tv,
    );
    let parent = rig
        .world
        .world()
        .module_state::<mush_sim::SpatialState>()
        .ok_or("spatial")?
        .parent_of(unit);
    ordinary(
        &mut rig.world,
        GOD,
        &format!("@spatial/unstation #{}=pilot", unit.0),
    )?;
    persist_legacy(&mut rig.world, &store).await?;
    drop(rig);
    let rig = fixture(&store).await?;
    let spatial = rig
        .world
        .world()
        .module_state::<mush_sim::SpatialState>()
        .ok_or("spatial")?;
    let pilot = mush_sim::StationId::new("pilot").ok_or("pilot")?;
    assert!(
        spatial
            .stations
            .get(&unit)
            .is_some_and(|s| s.stations.contains_key(&pilot))
    );
    assert_eq!(
        spatial.parent_of(unit),
        parent,
        "authoring a missing console does not move the rig"
    );
    Ok(())
}
fn flight(
    world: &TestWorld,
    unit: ObjId,
    ordinal: u64,
) -> TestResult<tacsim::detachment::sortie::Flight> {
    let h = world
        .world()
        .module_state::<tacsim::detachment::sortie::SortieHandles>()
        .ok_or("flight handles")?;
    world
        .engine()
        .action_state()
        .get(
            &h.flights,
            &tacsim::detachment::sortie::FlightKey { unit, ordinal },
        )?
        .cloned()
        .ok_or_else(|| "flight missing".into())
}
async fn fire_flight(
    world: &mut TestWorld,
    store: &InMemoryStore,
    due: i64,
) -> TestResult<Box<mush_core::AuthoritativeSubmit>> {
    let rate = i64::from(world.world().world_timeline().current().rate.max(1));
    let ahead = due.saturating_sub(world.world().world_ic_now().at).max(0);
    let real = ((ahead + rate - 1) / rate).max(5);
    let now = world.world().now().saturating_add(real);
    world.set_now(now);
    world.fire_due(now.saturating_mul(1000));
    persist_legacy(world, store).await?;
    let mut wanted = None;
    while let Some(request) = world.engine_mut().take_authoritative_submit() {
        if request.action.key().id.as_str() == "tacsim_detachment_flight" {
            wanted = Some(request);
        }
    }
    wanted.ok_or_else(|| "no flight completion queued".into())
}
async fn land_request(
    world: &mut TestWorld,
    store: &InMemoryStore,
    request: &mush_core::AuthoritativeSubmit,
) -> TestResult {
    stage(world, store, request).await?;
    let (bundle, installation) = world
        .engine_mut()
        .take_staged_action()?
        .ok_or("flight bundle")?
        .into_parts();
    store
        .reserve_authoritative_intent((*bundle).clone())
        .await?;
    store
        .reconcile_authoritative(bundle.token(), bundle.bundle_hash())
        .await?;
    world.engine_mut().install_composed_action(installation)?;
    Ok(())
}

#[tokio::test]
async fn physical_detachment_launch_return_relaunch_and_end_preserve_real_unit_and_epochs()
-> TestResult {
    use tacsim::detachment::sortie::Phase;
    let store = InMemoryStore::new();
    let (mut rig, cab) = field_fixture(&store).await?;
    let organizer = rig.organizer;
    let before = rig
        .world
        .world()
        .module_state::<mush_sim::SpatialState>()
        .ok_or("spatial")?
        .parent_of(rig.unit);
    let request = submit(&mut rig.world, organizer, "+sortie/launch 1:1=all")?;
    stage(&mut rig.world, &store, &request).await?;
    assert_eq!(
        rig.world
            .world()
            .module_state::<mush_sim::SpatialState>()
            .ok_or("spatial")?
            .parent_of(rig.unit),
        before,
        "prepare cannot move a unit"
    );
    let (bundle, installation) = rig
        .world
        .engine_mut()
        .take_staged_action()?
        .ok_or("launch bundle")?
        .into_parts();
    assert!(flight(&rig.world, rig.unit, 1).is_err());
    store
        .reserve_authoritative_intent((*bundle).clone())
        .await?;
    store
        .reconcile_authoritative(bundle.token(), bundle.bundle_hash())
        .await?;
    rig.world
        .engine_mut()
        .install_composed_action(installation)?;
    let departure = flight(&rig.world, rig.unit, 1)?;
    assert_eq!(departure.phase, Phase::Departing);
    assert!(departure.epoch.is_none());
    let finish = fire_flight(&mut rig.world, &store, departure.due.at).await?;
    assert!(
        matches!(rig.world.world().module_state::<mush_sim::SpatialState>().ok_or("spatial")?.parent_of(rig.unit),mush_sim::SpatialParent::Direct{domain,..} if domain==departure.domain)
    );
    assert_eq!(
        rig.world.world().get(rig.invitee).and_then(|o| o.location),
        Some(cab),
        "operator travels inside the real unit"
    );
    assert_eq!(
        flight(&rig.world, rig.unit, 1)?.phase,
        Phase::Departing,
        "placement alone is not a confirmed history row"
    );
    land_request(&mut rig.world, &store, &finish).await?;
    let field = flight(&rig.world, rig.unit, 1)?;
    let epoch = field.epoch.as_ref().ok_or("actual hull epoch")?.id;
    assert_eq!(field.phase, Phase::Field);
    assert!(
        !field.epoch.as_ref().ok_or("epoch")?.unrecorded,
        "actual black box participant must append the opening"
    );
    let duplicate = text(&mut rig.world, organizer, "+sortie/launch 1:1=all");
    assert!(duplicate.contains("already departed"), "{duplicate}");
    assert!(rig.world.engine_mut().take_authoritative_submit().is_none());
    commit(&mut rig.world, &store, organizer, "+sortie/recover 1:1=1").await?;
    let recovering = flight(&rig.world, rig.unit, 1)?;
    let done = fire_flight(&mut rig.world, &store, recovering.due.at).await?;
    land_request(&mut rig.world, &store, &done).await?;
    let returned = flight(&rig.world, rig.unit, 1)?;
    assert_eq!(returned.phase, Phase::Returned);
    assert_eq!(returned.epoch.as_ref().ok_or("retained epoch")?.id, epoch);
    assert!(returned.closed.as_ref().ok_or("return")?.operator_aboard);
    commit(&mut rig.world, &store, organizer, "+sortie/launch 1:1=1").await?;
    let again = flight(&rig.world, rig.unit, 2)?;
    let done = fire_flight(&mut rig.world, &store, again.due.at).await?;
    land_request(&mut rig.world, &store, &done).await?;
    let again = flight(&rig.world, rig.unit, 2)?;
    assert_ne!(again.epoch.as_ref().ok_or("next epoch")?.id, epoch);
    commit(&mut rig.world, &store, organizer, "+sortie/end 1:1").await?;
    assert_eq!(flight(&rig.world, rig.unit, 2)?.phase, Phase::Field);
    let report = text(&mut rig.world, organizer, "+sortie/operation 1:1");
    assert!(
        report.contains("unresolved, physical epoch remains open"),
        "{report}"
    );
    let hidden = text(
        &mut rig.world,
        rig.stranger,
        &format!("+sortie/history #{}:2", rig.unit.0),
    );
    assert!(!hidden.contains("Hull epoch"), "{hidden}");
    Ok(())
}

#[tokio::test]
async fn physical_departure_confirmation_survives_lost_ack_and_restart() -> TestResult {
    use tacsim::detachment::sortie::Phase;
    let store = InMemoryStore::new();
    let (mut rig, cab) = field_fixture(&store).await?;
    let organizer = rig.organizer;
    commit(&mut rig.world, &store, organizer, "+sortie/launch 1:1=1").await?;
    let departure = flight(&rig.world, rig.unit, 1)?;
    let request = fire_flight(&mut rig.world, &store, departure.due.at).await?;
    let ingress = stage(&mut rig.world, &store, &request).await?;
    let (bundle, installation) = rig
        .world
        .engine_mut()
        .take_staged_action()?
        .ok_or("confirmation bundle")?
        .into_parts();
    store
        .reserve_authoritative_intent((*bundle).clone())
        .await?;
    let receipt = store
        .reconcile_authoritative(bundle.token(), bundle.bundle_hash())
        .await?;
    assert_eq!(flight(&rig.world, rig.unit, 1)?.phase, Phase::Departing);
    drop(installation);
    drop(rig);
    let rig = fixture(&store).await?;
    let restored = flight(&rig.world, rig.unit, 1)?;
    assert_eq!(restored.phase, Phase::Field);
    assert!(!restored.epoch.as_ref().ok_or("restored epoch")?.unrecorded);
    assert_eq!(
        rig.world.world().get(rig.invitee).and_then(|o| o.location),
        Some(cab)
    );
    assert!(
        matches!(rig.world.world().module_state::<mush_sim::SpatialState>()
        .ok_or("spatial")?.parent_of(rig.unit), mush_sim::SpatialParent::Direct{domain,..}
        if domain == restored.domain)
    );
    let ActionPreflight::Finalized(retry) = ActionCoordinator::preflight(&store, ingress).await?
    else {
        return Err("confirmation retry lost its durable receipt".into());
    };
    assert_eq!(retry.token(), bundle.token());
    assert_eq!(retry.outcome(), receipt.outcome());
    Ok(())
}

#[tokio::test]
async fn physical_launch_rechecks_presence_and_cancel_retains_history_without_an_epoch()
-> TestResult {
    use tacsim::detachment::sortie::Phase;
    let store = InMemoryStore::new();
    let (mut rig, cab) = field_fixture(&store).await?;
    let organizer = rig.organizer;
    let request = submit(&mut rig.world, organizer, "+sortie/launch 1:1=1")?;
    stage(&mut rig.world, &store, &request).await?;
    rig.world
        .world_mut()
        .move_to(rig.invitee, mush_core::LIMBO)?;
    assert!(rig.world.engine_mut().take_staged_action().is_err());
    assert!(flight(&rig.world, rig.unit, 1).is_err());
    rig.world.world_mut().move_to(rig.invitee, cab)?;
    rig.world.set_now(rig.world.world().now() + 1);
    persist_legacy(&mut rig.world, &store).await?;
    commit(&mut rig.world, &store, organizer, "+sortie/launch 1:1=1").await?;
    commit(
        &mut rig.world,
        &store,
        organizer,
        "+sortie/cancel-launch 1:1=1",
    )
    .await?;
    let cancelled = flight(&rig.world, rig.unit, 1)?;
    assert_eq!(cancelled.phase, Phase::Cancelled);
    assert!(cancelled.epoch.is_none());
    commit(&mut rig.world, &store, organizer, "+sortie/launch 1:1=1").await?;
    assert_eq!(flight(&rig.world, rig.unit, 2)?.phase, Phase::Departing);
    assert_eq!(flight(&rig.world, rig.unit, 1)?, cancelled);
    Ok(())
}

#[tokio::test]
async fn admitted_physical_launch_survives_rate_change_and_waits_during_freeze() -> TestResult {
    use tacsim::detachment::sortie::Phase;
    let store = InMemoryStore::new();
    let (mut rig, _) = field_fixture(&store).await?;
    let organizer = rig.organizer;
    commit(&mut rig.world, &store, organizer, "+sortie/launch 1:1=1").await?;
    let departure = flight(&rig.world, rig.unit, 1)?;
    ordinary(&mut rig.world, GOD, "@tacsim/time rate=24")?;
    ordinary(&mut rig.world, GOD, "@tacsim/time freeze")?;
    let before = rig
        .world
        .world()
        .module_state::<mush_sim::SpatialState>()
        .ok_or("spatial")?
        .parent_of(rig.unit);
    let now = rig.world.world().now() + 600;
    rig.world.set_now(now);
    rig.world.fire_due(now * 1000);
    while let Some(request) = rig.world.engine_mut().take_authoritative_submit() {
        assert_ne!(request.action.key().id.as_str(), "tacsim_detachment_flight");
    }
    assert_eq!(
        rig.world
            .world()
            .module_state::<mush_sim::SpatialState>()
            .ok_or("spatial")?
            .parent_of(rig.unit),
        before
    );
    ordinary(&mut rig.world, GOD, "@tacsim/time resume")?;
    let request = fire_flight(&mut rig.world, &store, departure.due.at).await?;
    land_request(&mut rig.world, &store, &request).await?;
    assert_eq!(flight(&rig.world, rig.unit, 1)?.phase, Phase::Field);
    Ok(())
}

#[tokio::test]
async fn physical_launch_final_take_refuses_a_revoked_deploy_right() -> TestResult {
    let store = InMemoryStore::new();
    let (mut rig, _) = field_fixture(&store).await?;
    let organizer = rig.organizer;
    let request = submit(&mut rig.world, organizer, "+sortie/launch 1:1=1")?;
    stage(&mut rig.world, &store, &request).await?;
    ordinary(
        &mut rig.world,
        GOD,
        &format!("@asset/transfer #{}=#{}", rig.unit.0, rig.stranger.0),
    )?;
    assert!(rig.world.engine_mut().take_staged_action().is_err());
    assert!(flight(&rig.world, rig.unit, 1).is_err());
    let handles = rig
        .world
        .world()
        .module_state::<tacsim::detachment::sortie::SortieHandles>()
        .ok_or("flight handles")?;
    assert!(
        rig.world
            .engine()
            .action_state()
            .get(&handles.index, &())?
            .is_none()
    );
    Ok(())
}

#[tokio::test]
async fn physical_departure_before_confirmation_reconciles_after_restart() -> TestResult {
    use tacsim::detachment::sortie::Phase;
    let store = InMemoryStore::new();
    let (mut rig, _) = field_fixture(&store).await?;
    let organizer = rig.organizer;
    commit(&mut rig.world, &store, organizer, "+sortie/launch 1:1=1").await?;
    let departure = flight(&rig.world, rig.unit, 1)?;
    let _lost_request = fire_flight(&mut rig.world, &store, departure.due.at).await?;
    let now = rig.world.world().now();
    assert_eq!(flight(&rig.world, rig.unit, 1)?.phase, Phase::Departing);
    drop(rig);
    let mut rig = fixture(&store).await?;
    rig.world.set_now(now);
    assert_eq!(flight(&rig.world, rig.unit, 1)?.phase, Phase::Departing);
    let before = rig
        .world
        .world()
        .module_state::<mush_sim::SpatialState>()
        .ok_or("spatial")?
        .parent_of(rig.unit);
    let request = fire_flight(&mut rig.world, &store, departure.due.at).await?;
    land_request(&mut rig.world, &store, &request).await?;
    assert_eq!(flight(&rig.world, rig.unit, 1)?.phase, Phase::Field);
    assert_eq!(
        rig.world
            .world()
            .module_state::<mush_sim::SpatialState>()
            .ok_or("spatial")?
            .parent_of(rig.unit),
        before
    );
    Ok(())
}

fn actual_helm(world: &TestWorld, unit: ObjId, actor: ObjId) -> TestResult<bool> {
    Ok(world
        .engine()
        .authority_witness(&mush_core::AuthorityWitnessRequest::ControlLease {
            provider: mush_core::OwnerId::new("sim")?,
            subject: unit,
            channel: mush_core::ChannelId::new("helm").ok_or("helm")?,
            holder: mush_core::PrincipalId::Object { id: actor },
        })?
        .is_some())
}

#[tokio::test]
async fn hired_npc_boards_takes_actual_unit_control_and_departs_without_proxy_focus() -> TestResult
{
    use tacsim::detachment::sortie::Phase;
    let store = InMemoryStore::new();
    let (mut rig, cab) = field_operator_fixture(&store, true).await?;
    let organizer = rig.organizer;
    assert!(!actual_helm(&rig.world, rig.unit, rig.invitee)?);
    assert!(
        rig.world
            .world()
            .module_state::<mush_sim::FocusState>()
            .ok_or("focus")?
            .focus_of_actor(rig.invitee)
            .is_none()
    );
    let request = submit(&mut rig.world, organizer, "+sortie/seat 1:1=1")?;
    assert_eq!(
        request.actor, rig.invitee,
        "the existing handoff belongs to the NPC"
    );
    assert_eq!(
        rig.world.world().get(rig.invitee).and_then(|o| o.location),
        Some(cab)
    );
    assert!(
        !actual_helm(&rig.world, rig.unit, rig.invitee)?,
        "physical seating is not a lease"
    );
    persist_legacy(&mut rig.world, &store).await?;
    land_request(&mut rig.world, &store, &request).await?;
    assert!(
        !actual_helm(&rig.world, rig.unit, rig.invitee)?,
        "a pending request is not a lease"
    );
    let (npc, carrier, now) = (rig.invitee, rig.carrier, rig.world.world().now());
    drop(rig);
    let mut rig = fixture(&store).await?;
    rig.invitee = npc;
    rig.carrier = carrier;
    rig.world.set_now(now);
    assert_eq!(
        rig.world.world().get(npc).and_then(|o| o.location),
        Some(cab)
    );
    assert!(
        rig.world
            .world()
            .module_state::<mush_sim::FocusState>()
            .ok_or("focus")?
            .focus_of_actor(npc)
            .is_none()
    );
    install_due_handoff(&mut rig.world, &store).await?;
    assert!(actual_helm(&rig.world, rig.unit, rig.invitee)?);
    commit(&mut rig.world, &store, organizer, "+sortie/launch 1:1=1").await?;
    let departure = flight(&rig.world, rig.unit, 1)?;
    let request = fire_flight(&mut rig.world, &store, departure.due.at).await?;
    land_request(&mut rig.world, &store, &request).await?;
    let field = flight(&rig.world, rig.unit, 1)?;
    assert_eq!(field.phase, Phase::Field);
    assert_eq!(
        field.epoch.as_ref().ok_or("NPC epoch")?.operator,
        rig.invitee
    );
    assert_eq!(
        rig.world.world().get(rig.invitee).and_then(|o| o.location),
        Some(cab)
    );
    commit(&mut rig.world, &store, organizer, "+sortie/recover 1:1=1").await?;
    let returning = flight(&rig.world, rig.unit, 1)?;
    let request = fire_flight(&mut rig.world, &store, returning.due.at).await?;
    land_request(&mut rig.world, &store, &request).await?;
    assert_eq!(flight(&rig.world, rig.unit, 1)?.phase, Phase::Returned);
    Ok(())
}

#[tokio::test]
async fn hired_npc_station_request_and_apply_recheck_current_physical_console() -> TestResult {
    let store = InMemoryStore::new();
    let (mut rig, cab) = field_operator_fixture(&store, true).await?;
    let organizer = rig.organizer;
    let crew = rig
        .world
        .world()
        .get(rig.invitee)
        .and_then(|o| o.location)
        .ok_or("crew compartment")?;
    let crew = mush_sim::anchored_space_of(rig.world.world(), crew).ok_or("carrier interior")?;
    let request = submit(&mut rig.world, organizer, "+sortie/seat 1:1=1")?;
    persist_legacy(&mut rig.world, &store).await?;
    stage(&mut rig.world, &store, &request).await?;
    ordinary(
        &mut rig.world,
        GOD,
        &format!("@spatial/place/interior #{}=#{}", rig.invitee.0, crew.0),
    )?;
    assert!(rig.world.engine_mut().take_staged_action().is_err());
    assert!(!actual_helm(&rig.world, rig.unit, rig.invitee)?);
    rig.world.set_now(rig.world.world().now() + 1);
    let request = submit(&mut rig.world, organizer, "+sortie/seat 1:1=1")?;
    persist_legacy(&mut rig.world, &store).await?;
    land_request(&mut rig.world, &store, &request).await?;
    ordinary(
        &mut rig.world,
        GOD,
        &format!("@spatial/place/interior #{}=#{}", rig.invitee.0, crew.0),
    )?;
    persist_legacy(&mut rig.world, &store).await?;
    // P2-MOD-25: once the NPC leaves the physical console, the due handoff
    // installs a scheduler-owned stale-cancel action (`Ok(())`) instead of
    // returning `Err(Stale)` and spinning forever, leaving helm ungranted.
    install_due_handoff(&mut rig.world, &store).await?;
    assert!(!actual_helm(&rig.world, rig.unit, rig.invitee)?);
    assert!(
        install_due_handoff(&mut rig.world, &store).await.is_err(),
        "stale pending handoff must be cleared rather than staying due"
    );
    ordinary(
        &mut rig.world,
        GOD,
        &format!("@spatial/place/interior #{}=#{}", rig.invitee.0, cab.0),
    )?;
    persist_legacy(&mut rig.world, &store).await?;
    // Returning to the console must not revive the cancelled handoff; a fresh
    // seat request is required and succeeds cleanly.
    assert!(!actual_helm(&rig.world, rig.unit, rig.invitee)?);
    rig.world.set_now(rig.world.world().now() + 1);
    let request = submit(&mut rig.world, organizer, "+sortie/seat 1:1=1")?;
    persist_legacy(&mut rig.world, &store).await?;
    land_request(&mut rig.world, &store, &request).await?;
    install_due_handoff(&mut rig.world, &store).await?;
    assert!(actual_helm(&rig.world, rig.unit, rig.invitee)?);
    Ok(())
}

#[tokio::test]
async fn hired_npc_seating_requires_current_real_unit_use_permission() -> TestResult {
    let store = InMemoryStore::new();
    let (mut rig, _) = field_operator_fixture(&store, true).await?;
    let organizer = rig.organizer;
    let before = rig.world.world().get(rig.invitee).and_then(|o| o.location);
    commit(&mut rig.world, &store, organizer, "@unitgrant/revoke 1").await?;
    let refused = text(&mut rig.world, organizer, "+sortie/seat 1:1=1");
    assert!(
        refused.contains("OperateCrew permissions are required"),
        "{refused}"
    );
    assert_eq!(
        rig.world.world().get(rig.invitee).and_then(|o| o.location),
        before
    );
    assert!(!actual_helm(&rig.world, rig.unit, rig.invitee)?);
    assert!(rig.world.engine_mut().take_authoritative_submit().is_none());
    Ok(())
}

fn field_roster(
    world: &TestWorld,
    organizer: ObjId,
) -> TestResult<mush_tactics::detachment::roster::DetachmentRoster> {
    let h = world
        .world()
        .module_state::<tacsim::detachment::sortie::SortieHandles>()
        .ok_or("flight handles")?;
    let op = world
        .engine()
        .action_state()
        .get(
            &h.operations,
            &tacsim::detachment::sortie::OperationId {
                organizer,
                draft: PlanId(1),
                activation: 1,
            },
        )?
        .ok_or("operation")?;
    Ok(mush_tactics::detachment::roster::DetachmentRoster::restore(
        op.command.as_deref().ok_or("field command")?,
    )?)
}

fn field_orders(
    world: &TestWorld,
    organizer: ObjId,
) -> TestResult<tacsim::detachment::sortie::FieldOrders> {
    let h = world
        .world()
        .module_state::<tacsim::detachment::sortie::SortieHandles>()
        .ok_or("flight handles")?;
    Ok(world
        .engine()
        .action_state()
        .get(
            &h.operations,
            &tacsim::detachment::sortie::OperationId {
                organizer,
                draft: PlanId(1),
                activation: 1,
            },
        )?
        .and_then(|o| o.orders.as_deref())
        .cloned()
        .ok_or("field orders")?)
}

fn command_grant(world: &mut TestWorld, organizer: ObjId) -> TestResult<String> {
    let report = text(world, organizer, "+sortie/command-grants 1:1");
    report
        .lines()
        .find_map(|l| {
            l.find("@unitgrant/json ")
                .map(|start| l[start..].to_owned())
        })
        .ok_or_else(|| format!("no role prefill: {report}").into())
}

#[tokio::test]
async fn ic_mission_role_grants_bind_the_accepted_roster_without_personal_command_rights()
-> TestResult {
    use mush_tactics::detachment::{OrderBook, Slot};
    let store = InMemoryStore::new();
    let (mut rig, _) = field_fixture(&store).await?;
    let (organizer, player, unit) = (rig.organizer, rig.invitee, rig.unit);
    rig.world.connect(player);
    let grant = command_grant(&mut rig.world, organizer)?;
    let raw = grant.strip_prefix("@unitgrant/json ").ok_or("draft")?;
    let mut wrong: Value = serde_json::from_str(raw)?;
    wrong["grantee"]["CurrentLeader"]["accepted_roster_hash"][0] = json!(255);
    if wrong == serde_json::from_str::<Value>(raw)? {
        wrong["grantee"]["CurrentLeader"]["accepted_roster_hash"][0] = json!(254);
    }
    commit(
        &mut rig.world,
        &store,
        organizer,
        &format!("@unitgrant/json {wrong}"),
    )
    .await?;
    commit(&mut rig.world, &store, organizer, "+sortie/launch 1:1=1").await?;
    let due = flight(&rig.world, unit, 1)?.due.at;
    let finish = fire_flight(&mut rig.world, &store, due).await?;
    land_request(&mut rig.world, &store, &finish).await?;
    commit(&mut rig.world, &store, organizer, "+sortie/refresh 1:1").await?;
    let roster = field_roster(&rig.world, organizer)?;
    let command = format!(
        "ORDER DT:{}:{}:{} 1 HOLD",
        roster.id().0,
        roster.revision(),
        roster.term()
    );
    assert!(
        submit(&mut rig.world, player, &command).is_err(),
        "a different accepted digest cannot authorize this roster"
    );
    assert!(field_orders(&rig.world, organizer).is_err());
    commit(&mut rig.world, &store, organizer, &grant).await?;
    let check = text(
        &mut rig.world,
        player,
        &format!("@unitgrant/check #{}=command_assigned_ai", unit.0),
    );
    assert!(
        check.contains("unavailable"),
        "mission roles are not personal grants: {check}"
    );
    commit(&mut rig.world, &store, player, &command).await?;
    let now = rig.world.world().world_ic_now().at;
    let poll = fire_flight(&mut rig.world, &store, now).await?;
    land_request(&mut rig.world, &store, &poll).await?;
    let slot = Slot::new(1)?;
    let saved = field_orders(&rig.world, organizer)?;
    let roster = field_roster(&rig.world, organizer)?;
    let book = OrderBook::restore(&saved.book, &roster)?;
    let original = book
        .delivered(slot)
        .ok_or("role-authorized arrival")?
        .order
        .sequence;
    // The declaration and its exact binding survive restart, with no leader or
    // current permission cached in a World mirror.
    persist_legacy(&mut rig.world, &store).await?;
    let now = rig.world.world().now();
    drop(rig);
    let (mut restarted, cab) = {
        let rig = fixture(&store).await?;
        let cab = rig
            .world
            .world()
            .get(player)
            .and_then(|p| p.location)
            .ok_or("cab")?;
        (rig, cab)
    };
    restarted.world.set_now(now);
    restarted.world.connect(player);
    *restarted
        .world
        .world_mut()
        .module_state_mut::<mush_sim::AccountOracle>()
        .ok_or("account oracle")? = mush_sim::AccountOracle::new(Arc::new(PilotAccount {
        actor: player,
        account: AccountId::mint("PlanningPilot", 1)?,
    }));
    ordinary(
        &mut restarted.world,
        player,
        &format!("+focus #{}/pilot", unit.0),
    )?;
    assert_eq!(
        restarted.world.world().get(player).and_then(|p| p.location),
        Some(cab)
    );
    persist_legacy(&mut restarted.world, &store).await?;
    commit(
        &mut restarted.world,
        &store,
        organizer,
        "+sortie/refresh 1:1",
    )
    .await?;
    let roster = field_roster(&restarted.world, organizer)?;
    let command = format!(
        "ORDER DT:{}:{}:{} 1 ADVANCE 4,5",
        roster.id().0,
        roster.revision(),
        roster.term()
    );
    commit(&mut restarted.world, &store, player, &command).await?;
    commit(
        &mut restarted.world,
        &store,
        organizer,
        "@unitgrant/revoke 3",
    )
    .await?;
    let now = restarted.world.world().world_ic_now().at;
    let poll = fire_flight(&mut restarted.world, &store, now).await?;
    land_request(&mut restarted.world, &store, &poll).await?;
    let saved = field_orders(&restarted.world, organizer)?;
    let book = OrderBook::restore(&saved.book, &field_roster(&restarted.world, organizer)?)?;
    assert!(book.pending(slot).is_none());
    assert_eq!(
        book.delivered(slot).ok_or("standing")?.order.sequence,
        original
    );
    Ok(())
}

#[tokio::test]
async fn ic_mission_role_can_authorize_the_actual_nominated_npc_without_electing_an_absent_one()
-> TestResult {
    let store = InMemoryStore::new();
    let (mut rig, _) = field_commander_fixture(&store, true, true).await?;
    let (organizer, npc, unit) = (rig.organizer, rig.invitee, rig.unit);
    let grant = command_grant(&mut rig.world, organizer)?;
    commit(&mut rig.world, &store, organizer, &grant).await?;
    let seating = submit(&mut rig.world, organizer, "+sortie/seat 1:1=1")?;
    persist_legacy(&mut rig.world, &store).await?;
    land_request(&mut rig.world, &store, &seating).await?;
    install_due_handoff(&mut rig.world, &store).await?;
    commit(&mut rig.world, &store, organizer, "+sortie/launch 1:1=1").await?;
    commit(&mut rig.world, &store, organizer, "+sortie/refresh 1:1").await?;
    assert!(
        field_roster(&rig.world, organizer)?.leader().is_none(),
        "the granted NPC is still aboard during ramp transit"
    );
    let due = flight(&rig.world, unit, 1)?.due.at;
    let finish = fire_flight(&mut rig.world, &store, due).await?;
    land_request(&mut rig.world, &store, &finish).await?;
    commit(&mut rig.world, &store, organizer, "+sortie/refresh 1:1").await?;
    assert_eq!(
        field_roster(&rig.world, organizer)?
            .leader()
            .map(|l| l.character),
        Some(npc)
    );
    commit(&mut rig.world, &store, organizer, "@unitgrant/revoke 2").await?;
    commit(&mut rig.world, &store, organizer, "+sortie/refresh 1:1").await?;
    assert!(field_roster(&rig.world, organizer)?.leader().is_none());
    assert_eq!(
        flight(&rig.world, unit, 1)?.phase,
        tacsim::detachment::sortie::Phase::Field
    );
    Ok(())
}

#[tokio::test]
async fn ic_field_orders_use_real_transport_and_advisory_responses() -> TestResult {
    use mush_propagation::{EnvelopeState, PropagationStore};
    use mush_tactics::detachment::{OrderBook, Slot};
    let store = InMemoryStore::new();
    let (mut rig, _) = field_fixture(&store).await?;
    let (organizer, player, unit) = (rig.organizer, rig.invitee, rig.unit);
    rig.world.connect(player);
    commit(
        &mut rig.world,
        &store,
        organizer,
        &format!(
            "@unitgrant/issue #{}=#{} command_assigned_ai",
            unit.0, player.0
        ),
    )
    .await?;
    commit(&mut rig.world, &store, organizer, "+sortie/launch 1:1=1").await?;
    let due = flight(&rig.world, unit, 1)?.due.at;
    let finish = fire_flight(&mut rig.world, &store, due).await?;
    land_request(&mut rig.world, &store, &finish).await?;
    commit(&mut rig.world, &store, organizer, "+sortie/refresh 1:1").await?;
    let roster = field_roster(&rig.world, organizer)?;
    let fence = format!(
        "DT:{}:{}:{}",
        roster.id().0,
        roster.revision(),
        roster.term()
    );
    let before = mush_sim::pose_of(rig.world.world(), unit).ok_or("field pose")?;
    commit(
        &mut rig.world,
        &store,
        player,
        &format!("ORDER {fence} 1 HOLD"),
    )
    .await?;
    let orders = field_orders(&rig.world, organizer)?;
    let slot = Slot::new(1)?;
    let outgoing = *orders
        .outbound
        .get(&slot)
        .ok_or("actual outbound reference")?;
    assert_eq!(
        rig.world
            .world()
            .module_state::<PropagationStore>()
            .and_then(|s| s.envelope(outgoing))
            .ok_or("actual envelope")?
            .state(),
        EnvelopeState::Queued
    );
    assert!(
        OrderBook::restore(&orders.book, &field_roster(&rig.world, organizer)?)?
            .delivered(slot)
            .is_none(),
        "queued is not delivered"
    );
    let now = rig.world.world().world_ic_now().at;
    let poll = fire_flight(&mut rig.world, &store, now).await?;
    land_request(&mut rig.world, &store, &poll).await?;
    let orders = field_orders(&rig.world, organizer)?;
    let book = OrderBook::restore(&orders.book, &field_roster(&rig.world, organizer)?)?;
    let delivered = book.delivered(slot).ok_or("actual delivery")?;
    assert!(delivered.acknowledgement.is_none());
    assert!(delivered.attempted_at_ms.is_none() && delivered.completed_at_ms.is_none());
    let sequence = delivered.order.sequence;
    commit(
        &mut rig.world,
        &store,
        player,
        &format!(
            "WILCO DT:{}:{} {}",
            roster.id().0,
            roster.revision(),
            sequence
        ),
    )
    .await?;
    let report = text(
        &mut rig.world,
        player,
        &format!("+sortie/orders {}:1:1", organizer.0),
    );
    assert!(report.contains("no reply confirmed"), "{report}");
    assert!(
        !report.contains("WILCO received"),
        "a pending return packet must reveal no acknowledgement"
    );
    let now = rig.world.world().world_ic_now().at;
    let _ = fire_flight(&mut rig.world, &store, now).await;
    let report = text(
        &mut rig.world,
        player,
        &format!("+sortie/orders {}:1:1", organizer.0),
    );
    assert!(report.contains("WILCO received"), "{report}");
    assert_eq!(
        mush_sim::pose_of(rig.world.world(), unit),
        Some(before),
        "orders and WILCO never drive a player's unit"
    );
    let orders = field_orders(&rig.world, organizer)?;
    let book = OrderBook::restore(&orders.book, &field_roster(&rig.world, organizer)?)?;
    assert!(
        book.delivered(slot)
            .ok_or("delivered")?
            .attempted_at_ms
            .is_none()
    );
    assert!(
        book.delivered(slot)
            .ok_or("delivered")?
            .completed_at_ms
            .is_none()
    );
    // HIGH-67: duplicate replies on the same (slot, sequence) are rejected, while a
    // distinct `WILCO -> NEGATIVE` transition sends a distinct actual packet that
    // neither boot nor the generic mail/channel reconciler may discard.
    let wilco = format!(
        "WILCO DT:{}:{} {}",
        roster.id().0,
        roster.revision(),
        sequence
    );
    assert!(
        commit(&mut rig.world, &store, player, &wilco)
            .await
            .is_err(),
        "duplicate WILCO on the same (slot, sequence) must be rejected"
    );
    let negative = format!(
        "NEGATIVE DT:{}:{} {}",
        roster.id().0,
        roster.revision(),
        sequence
    );
    commit(&mut rig.world, &store, player, &negative).await?;
    assert!(
        commit(&mut rig.world, &store, player, &negative)
            .await
            .is_err(),
        "duplicate NEGATIVE on the same (slot, sequence) must be rejected"
    );
    assert!(
        commit(&mut rig.world, &store, player, &wilco)
            .await
            .is_err(),
        "WILCO after terminal NEGATIVE must be rejected"
    );
    let repeated = field_orders(&rig.world, organizer)?
        .replies
        .get(&slot)
        .ok_or("reply")?
        .envelope;
    commit(
        &mut rig.world,
        &store,
        player,
        &format!("ORDER {fence} 1 ADVANCE 4,5"),
    )
    .await?;
    let pending = *field_orders(&rig.world, organizer)?
        .outbound
        .get(&slot)
        .ok_or("pending")?;
    persist_legacy(&mut rig.world, &store).await?;
    let now = rig.world.world().now();
    drop(rig);
    let mut restarted = fixture(&store).await?;
    restarted.world.set_now(now);
    let orders = field_orders(&restarted.world, organizer)?;
    let roster = field_roster(&restarted.world, organizer)?;
    let book = OrderBook::restore(&orders.book, &roster)?;
    assert!(book.pending(slot).is_some());
    assert_eq!(
        book.delivered(slot).ok_or("standing")?.order.sequence,
        sequence
    );
    for id in [outgoing, repeated, pending] {
        assert!(
            restarted
                .world
                .world()
                .module_state::<PropagationStore>()
                .and_then(|s| s.envelope(id))
                .is_some(),
            "actual packet {id} survives boot"
        );
    }
    // Restarted session/control facts are unavailable. A saved term cannot
    // activate the pending replacement; its older delivered history survives.
    let now = restarted.world.world().world_ic_now().at;
    let poll = fire_flight(&mut restarted.world, &store, now).await?;
    land_request(&mut restarted.world, &store, &poll).await?;
    let orders = field_orders(&restarted.world, organizer)?;
    let book = OrderBook::restore(&orders.book, &field_roster(&restarted.world, organizer)?)?;
    assert!(book.pending(slot).is_none());
    assert_eq!(
        book.delivered(slot).ok_or("standing")?.order.sequence,
        sequence
    );
    Ok(())
}

#[tokio::test]
async fn ic_field_order_refusal_at_final_take_publishes_neither_source_nor_packet() -> TestResult {
    use mush_propagation::PropagationStore;
    let store = InMemoryStore::new();
    let (mut rig, _) = field_fixture(&store).await?;
    let (organizer, player, unit) = (rig.organizer, rig.invitee, rig.unit);
    rig.world.connect(player);
    commit(
        &mut rig.world,
        &store,
        organizer,
        &format!(
            "@unitgrant/issue #{}=#{} command_assigned_ai",
            unit.0, player.0
        ),
    )
    .await?;
    commit(&mut rig.world, &store, organizer, "+sortie/launch 1:1=1").await?;
    let due = flight(&rig.world, unit, 1)?.due.at;
    let finish = fire_flight(&mut rig.world, &store, due).await?;
    land_request(&mut rig.world, &store, &finish).await?;
    commit(&mut rig.world, &store, organizer, "+sortie/refresh 1:1").await?;
    let roster = field_roster(&rig.world, organizer)?;
    let count = rig
        .world
        .world()
        .module_state::<PropagationStore>()
        .ok_or("transport")?
        .envelopes()
        .count();
    let request = submit(
        &mut rig.world,
        player,
        &format!(
            "ORDER DT:{}:{}:{} 1 HOLD",
            roster.id().0,
            roster.revision(),
            roster.term()
        ),
    )?;
    stage(&mut rig.world, &store, &request).await?;
    // Invalidate an actual physical console fact after owner preparation.
    rig.world.world_mut().move_to(player, mush_core::LIMBO)?;
    assert!(rig.world.engine_mut().take_staged_action().is_err());
    assert!(field_orders(&rig.world, organizer).is_err());
    assert_eq!(
        rig.world
            .world()
            .module_state::<PropagationStore>()
            .ok_or("transport")?
            .envelopes()
            .count(),
        count
    );
    Ok(())
}

#[tokio::test]
async fn ic_field_revocation_and_expiry_leave_the_confirmed_standing_order_intact() -> TestResult {
    use mush_tactics::detachment::{OrderBook, Slot};
    use tacsim::detachment::sortie::FieldObjective;
    let store = InMemoryStore::new();
    let (mut rig, _) = field_fixture(&store).await?;
    let (organizer, player, unit) = (rig.organizer, rig.invitee, rig.unit);
    rig.world.connect(player);
    commit(
        &mut rig.world,
        &store,
        organizer,
        &format!(
            "@unitgrant/issue #{}=#{} command_assigned_ai",
            unit.0, player.0
        ),
    )
    .await?;
    commit(&mut rig.world, &store, organizer, "+sortie/launch 1:1=1").await?;
    let due = flight(&rig.world, unit, 1)?.due.at;
    let finish = fire_flight(&mut rig.world, &store, due).await?;
    land_request(&mut rig.world, &store, &finish).await?;
    commit(&mut rig.world, &store, organizer, "+sortie/refresh 1:1").await?;
    let roster = field_roster(&rig.world, organizer)?;
    let fence = format!(
        "DT:{}:{}:{}",
        roster.id().0,
        roster.revision(),
        roster.term()
    );
    commit(
        &mut rig.world,
        &store,
        player,
        &format!("ORDER {fence} 1 HOLD"),
    )
    .await?;
    let now = rig.world.world().world_ic_now().at;
    let poll = fire_flight(&mut rig.world, &store, now).await?;
    land_request(&mut rig.world, &store, &poll).await?;
    let slot = Slot::new(1)?;
    let saved = field_orders(&rig.world, organizer)?;
    let original = OrderBook::restore(&saved.book, &field_roster(&rig.world, organizer)?)?
        .delivered(slot)
        .ok_or("standing")?
        .order
        .sequence;
    commit(
        &mut rig.world,
        &store,
        player,
        &format!("ORDER {fence} 1 ADVANCE 4,5"),
    )
    .await?;
    commit(&mut rig.world, &store, organizer, "@unitgrant/revoke 2").await?;
    let now = rig.world.world().world_ic_now().at;
    let poll = fire_flight(&mut rig.world, &store, now).await?;
    land_request(&mut rig.world, &store, &poll).await?;
    let saved = field_orders(&rig.world, organizer)?;
    let roster = field_roster(&rig.world, organizer)?;
    let book = OrderBook::restore(&saved.book, &roster)?;
    assert!(
        book.pending(slot).is_none(),
        "transport arrival cannot restore revoked command rights"
    );
    assert_eq!(
        book.delivered(slot).ok_or("standing")?.order.sequence,
        original
    );
    commit(
        &mut rig.world,
        &store,
        organizer,
        &format!(
            "@unitgrant/issue #{}=#{} command_assigned_ai",
            unit.0, player.0
        ),
    )
    .await?;
    commit(
        &mut rig.world,
        &store,
        player,
        &format!("ORDER {fence} 1 ADVANCE 4,5 EXPIRES 1"),
    )
    .await?;
    let now = rig.world.world().world_ic_now().at;
    let poll = fire_flight(&mut rig.world, &store, now).await?;
    land_request(&mut rig.world, &store, &poll).await?;
    let saved = field_orders(&rig.world, organizer)?;
    let roster = field_roster(&rig.world, organizer)?;
    let book = OrderBook::restore(&saved.book, &roster)?;
    assert!(book.pending(slot).is_none());
    assert_eq!(
        book.standing(
            &roster,
            slot,
            u64::try_from(rig.world.world().world_ic_now().at)? * 1000
        )
        .map(|p| &p.objective),
        Some(&FieldObjective::Hold)
    );
    Ok(())
}

#[tokio::test]
async fn ic_field_leadership_uses_real_player_control_sessions_and_restart() -> TestResult {
    let store = InMemoryStore::new();
    let (mut rig, cab) = field_fixture(&store).await?;
    let (organizer, player, carrier, unit) = (rig.organizer, rig.invitee, rig.carrier, rig.unit);
    rig.world.connect(player);
    commit(&mut rig.world, &store, organizer, "+sortie/launch 1:1=all").await?;
    let due = flight(&rig.world, unit, 1)?.due.at;
    let finish = fire_flight(&mut rig.world, &store, due).await?;
    land_request(&mut rig.world, &store, &finish).await?;
    let now_ic = rig.world.world().world_ic_now().at;
    let refresh = fire_flight(&mut rig.world, &store, now_ic).await?;
    land_request(&mut rig.world, &store, &refresh).await?;
    let selected = field_roster(&rig.world, organizer)?;
    assert_eq!(selected.leader().map(|l| l.character), Some(player));
    assert_ne!(
        selected.leader().map(|l| l.character),
        Some(organizer),
        "launching does not confer field command"
    );
    let now_ic = rig.world.world().world_ic_now().at;
    let unchanged = fire_flight(&mut rig.world, &store, now_ic).await;
    assert!(
        matches!(unchanged,Err(ref e) if e.to_string().contains("no flight completion queued")),
        "clock advance alone does not write another leadership record"
    );
    let now = rig.world.world().now();
    // Consume the session owner's disconnected/live-connection facts, without
    // inventing a separate DT grace timer.
    rig.world.world_mut().set_connected(player, false);
    rig.world.world_mut().set_live_conns(player, 0);
    commit(&mut rig.world, &store, organizer, "+sortie/refresh 1:1").await?;
    assert!(field_roster(&rig.world, organizer)?.leader().is_none());
    rig.world.world_mut().set_connected(player, true);
    rig.world.world_mut().set_live_conns(player, 1);
    commit(&mut rig.world, &store, organizer, "+sortie/refresh 1:1").await?;
    assert!(
        field_roster(&rig.world, organizer)?.leader().is_none(),
        "return hysteresis survives owner commits"
    );
    rig.world.set_now(now + 4);
    commit(&mut rig.world, &store, organizer, "+sortie/refresh 1:1").await?;
    assert_eq!(
        field_roster(&rig.world, organizer)?
            .leader()
            .map(|l| l.character),
        Some(player)
    );
    let request = submit(&mut rig.world, organizer, "+sortie/refresh 1:1")?;
    stage(&mut rig.world, &store, &request).await?;
    let crew = tacsim::port::ship::hull_view(rig.world.world(), carrier)
        .ok_or("hull")?
        .room(&mush_core::CanonicalId::new("crew")?)
        .ok_or("crew")?;
    let crew = mush_sim::anchored_space_of(rig.world.world(), crew).ok_or("space")?;
    // This player has ordinary room placement, not a Sim participant record.
    rig.world.world_mut().move_to(player, crew)?;
    assert!(
        rig.world.engine_mut().take_staged_action().is_err(),
        "leaving the actual console invalidates prepared leadership"
    );
    rig.world.world_mut().move_to(player, cab)?;
    persist_legacy(&mut rig.world, &store).await?;
    let term = field_roster(&rig.world, organizer)?.term();
    let now = rig.world.world().now();
    drop(rig);
    let mut rig = fixture(&store).await?;
    rig.world.set_now(now);
    assert_eq!(
        field_roster(&rig.world, organizer)?.term(),
        term,
        "restart preserves succession identity"
    );
    // A restarted player has neither a session nor a restored focus. Saved
    // leadership is history, never a replacement for either current fact.
    commit(&mut rig.world, &store, organizer, "+sortie/refresh 1:1").await?;
    assert!(field_roster(&rig.world, organizer)?.leader().is_none());
    Ok(())
}

#[tokio::test]
async fn ic_field_npc_commander_needs_current_contract_nomination_and_org_authority() -> TestResult
{
    let store = InMemoryStore::new();
    let (mut rig, _) = field_commander_fixture(&store, true, true).await?;
    let (organizer, npc, unit) = (rig.organizer, rig.invitee, rig.unit);
    let seating = submit(&mut rig.world, organizer, "+sortie/seat 1:1=1")?;
    persist_legacy(&mut rig.world, &store).await?;
    land_request(&mut rig.world, &store, &seating).await?;
    install_due_handoff(&mut rig.world, &store).await?;
    commit(&mut rig.world, &store, organizer, "+sortie/launch 1:1=1").await?;
    let due = flight(&rig.world, unit, 1)?.due.at;
    let finish = fire_flight(&mut rig.world, &store, due).await?;
    land_request(&mut rig.world, &store, &finish).await?;
    commit(&mut rig.world, &store, organizer, "+sortie/refresh 1:1").await?;
    assert!(
        field_roster(&rig.world, organizer)?.leader().is_none(),
        "employment and nomination alone do not grant unit command"
    );
    commit(
        &mut rig.world,
        &store,
        organizer,
        &format!(
            "@unitgrant/issue #{}=#{} command_assigned_ai",
            unit.0, npc.0
        ),
    )
    .await?;
    commit(&mut rig.world, &store, organizer, "+sortie/refresh 1:1").await?;
    let commanded = field_roster(&rig.world, organizer)?;
    assert_eq!(commanded.leader().map(|l| l.character), Some(npc));
    commit(&mut rig.world, &store, organizer, "@unitgrant/revoke 2").await?;
    commit(&mut rig.world, &store, organizer, "+sortie/refresh 1:1").await?;
    let revoked = field_roster(&rig.world, organizer)?;
    assert!(revoked.leader().is_none());
    assert_eq!(revoked.term(), commanded.term() + 1);
    commit(
        &mut rig.world,
        &store,
        organizer,
        &format!(
            "@unitgrant/issue #{}=#{} command_assigned_ai",
            unit.0, npc.0
        ),
    )
    .await?;
    commit(&mut rig.world, &store, organizer, "+sortie/refresh 1:1").await?;
    assert_eq!(
        field_roster(&rig.world, organizer)?
            .leader()
            .map(|l| l.character),
        Some(npc)
    );
    commit(&mut rig.world, &store, organizer, "+sortie/deactivate 1:1").await?;
    commit(&mut rig.world, &store, organizer, "+sortie/refresh 1:1").await?;
    assert!(field_roster(&rig.world, organizer)?.leader().is_none());
    let unresolved = flight(&rig.world, unit, 1)?;
    assert_eq!(unresolved.phase, tacsim::detachment::sortie::Phase::Field);
    assert!(
        unresolved.closed.is_none(),
        "disbanding does not recover the actual unit"
    );
    Ok(())
}

#[tokio::test]
async fn ic_field_npc_mines_and_returns_from_a_real_player_leaders_packet() -> TestResult {
    use mush_tactics::detachment::{OrderBook, Slot};
    let store = InMemoryStore::new();
    let (mut rig, _) = mining_field_fixture(&store, true).await?;
    let position = rig.world.world().get(rig.invitee).and_then(|o| o.location);
    let denied = text(
        &mut rig.world,
        rig.organizer,
        &format!("+sortie/unseat #{}", rig.invitee.0),
    );
    assert!(denied.contains("return to the carrier's bay"), "{denied}");
    let denied = text(&mut rig.world, rig.organizer, "+tv/2 leave");
    assert!(denied.contains("actual vehicle bay"), "{denied}");
    assert_eq!(
        rig.world.world().get(rig.invitee).and_then(|o| o.location),
        position,
        "field unseating cannot teleport a person home"
    );
    let roster = field_roster(&rig.world, rig.organizer)?;
    let command = format!(
        "ORDER DT:{}:{}:{} 1 MINE",
        roster.id().0,
        roster.revision(),
        roster.term()
    );
    commit(&mut rig.world, &store, rig.organizer, &command).await?;
    let slot = Slot::new(1)?;
    let orders = field_orders(&rig.world, rig.organizer)?;
    assert!(
        OrderBook::restore(&orders.book, &roster)?
            .delivered(slot)
            .is_none()
    );
    let mut premature = submit(&mut rig.world, rig.invitee, "+tv/1 scan go")?;
    premature.parameters["field_order"] = json!("1");
    assert!(
        stage(&mut rig.world, &store, &premature).await.is_err(),
        "a queued message cannot authorize an attempt"
    );
    assert!(surface_record(&rig.world, rig.unit)?.is_none());
    let mut restarted = false;
    for _ in 0..300 {
        pulse(&mut rig.world, &store, 1).await?;
        if !restarted && surface_record(&rig.world, rig.unit)?.is_some_and(|r| r.run.is_some()) {
            persist_legacy(&mut rig.world, &store).await?;
            let now = rig.world.world().now();
            let loaded = fixture_keyed(&store, true).await?;
            rig.world = loaded.world;
            rig.world.set_now(now);
            assert_eq!(rig.world.world().world_timeline().current().rate, 24);
            *rig.world
                .world_mut()
                .module_state_mut::<mush_sim::AccountOracle>()
                .ok_or("oracle")? = mush_sim::AccountOracle::new(Arc::new(PilotAccount {
                actor: rig.organizer,
                account: AccountId::mint("MiningCaptain", 1)?,
            }));
            restarted = true;
        }
        let orders = field_orders(&rig.world, rig.organizer)?;
        let roster = field_roster(&rig.world, rig.organizer)?;
        let book = OrderBook::restore(&orders.book, &roster)?;
        if let Some(d) = book.delivered(slot) {
            assert!(
                !d.acknowledgement
                    .is_some_and(|a| a.response == mush_tactics::detachment::Response::Negative),
                "task refused: {:?}; record {:?}",
                d,
                surface_record(&rig.world, rig.unit)?
            );
            if d.completed_at_ms.is_some() {
                let record = surface_record(&rig.world, rig.unit)?.ok_or("actual surface work")?;
                let last = record.last.ok_or("actual unload")?;
                assert_eq!(last.kind, tacsim::surface::excursion::ActKind::Unload);
                assert!(last.moved.values().any(|n| *n > 0));
                assert!(d.attempted_at_ms.is_some());
                assert_eq!(
                    flight(&rig.world, rig.unit, 1)?.phase,
                    tacsim::detachment::sortie::Phase::Returned
                );
                assert!(restarted, "the actual mining cycle must cross a boot");
                let report = text(&mut rig.world, rig.organizer, "+sortie/orders 1:1");
                assert!(report.contains("Execution unconfirmed."), "{report}");
                assert!(
                    !report.contains("completed at"),
                    "private work must not become instantaneous issuer telemetry"
                );
                let leader = rig
                    .world
                    .world()
                    .module_state::<tacsim::TacsimStore>()
                    .ok_or("rentals")?
                    .tv_leases_of(rig.organizer)
                    .find(|r| r.live() && r.slot == 2)
                    .ok_or("leader rig")?
                    .tv;
                // Reconnect and personally choose the retained real console
                // again after the earlier restart; no proxy focus is restored.
                rig.world.connect(rig.organizer);
                ordinary(
                    &mut rig.world,
                    rig.organizer,
                    &format!("+focus #{}/pilot", leader.0),
                )?;
                persist_legacy(&mut rig.world, &store).await?;
                commit(
                    &mut rig.world,
                    &store,
                    rig.organizer,
                    "+sortie/recover 1:1=2",
                )
                .await?;
                let due = flight(&rig.world, leader, 1)?.due.at;
                let finish = fire_flight(&mut rig.world, &store, due).await?;
                land_request(&mut rig.world, &store, &finish).await?;
                assert_eq!(
                    flight(&rig.world, leader, 1)?.phase,
                    tacsim::detachment::sortie::Phase::Returned
                );
                exit_after_release(&mut rig.world, &store, rig.organizer, "+tv/2 leave").await?;
                let refused = text(
                    &mut rig.world,
                    rig.stranger,
                    &format!("+sortie/unseat #{}", rig.invitee.0),
                );
                assert!(refused.contains("contract unavailable"), "{refused}");
                exit_after_release(
                    &mut rig.world,
                    &store,
                    rig.organizer,
                    &format!("+sortie/unseat #{}", rig.invitee.0),
                )
                .await?;
                let view = tacsim::port::ship::hull_view(rig.world.world(), rig.carrier)
                    .ok_or("carrier")?;
                let (_, bay) = view.bay().ok_or("bay")?;
                assert_eq!(
                    rig.world.world().get(rig.invitee).and_then(|o| o.location),
                    Some(bay)
                );
                assert_eq!(
                    rig.world
                        .world()
                        .get(rig.organizer)
                        .and_then(|o| o.location),
                    Some(bay)
                );
                assert!(!actual_helm(&rig.world, rig.unit, rig.invitee)?);
                assert!(!actual_helm(&rig.world, leader, rig.organizer)?);
                persist_legacy(&mut rig.world, &store).await?;
                commit(&mut rig.world, &store, rig.organizer, "+sortie/end 1:1").await?;
                commit(
                    &mut rig.world,
                    &store,
                    rig.organizer,
                    "+sortie/deactivate 1:1",
                )
                .await?;
                return Ok(());
            }
        }
    }
    Err(format!(
        "NPC did not finish: {:?}; record {:?}",
        field_orders(&rig.world, rig.organizer)?,
        surface_record(&rig.world, rig.unit)?
    )
    .into())
}

async fn issue_npc_task(rig: &mut Rig, store: &InMemoryStore, words: &str) -> TestResult {
    let roster = field_roster(&rig.world, rig.organizer)?;
    commit(
        &mut rig.world,
        store,
        rig.organizer,
        &format!(
            "ORDER DT:{}:{}:{} 1 {words}",
            roster.id().0,
            roster.revision(),
            roster.term()
        ),
    )
    .await
}
#[tokio::test]
async fn ic_field_npc_hold_replacement_stops_old_mining_without_completing_hold() -> TestResult {
    use mush_tactics::detachment::{OrderBook, Slot};
    let store = InMemoryStore::new();
    let (mut rig, _) = mining_field_fixture(&store, true).await?;
    issue_npc_task(&mut rig, &store, "MINE").await?;
    let mut running = false;
    for _ in 0..200 {
        pulse(&mut rig.world, &store, 1).await?;
        if surface_record(&rig.world, rig.unit)?.is_some_and(|r| r.run.is_some()) {
            running = true;
            break;
        }
    }
    assert!(running, "actual source run must start");
    let old = surface_record(&rig.world, rig.unit)?
        .ok_or("record")?
        .field_work
        .ok_or("work")?
        .sequence;
    issue_npc_task(&mut rig, &store, "HOLD").await?;
    let mut holding = false;
    for _ in 0..100 {
        pulse(&mut rig.world, &store, 1).await?;
        let orders = field_orders(&rig.world, rig.organizer)?;
        let roster = field_roster(&rig.world, rig.organizer)?;
        let book = OrderBook::restore(&orders.book, &roster)?;
        let d = book.delivered(Slot::new(1)?).ok_or("delivered")?;
        if d.order.sequence > old
            && surface_record(&rig.world, rig.unit)?
                .is_some_and(|r| r.run.is_none() && r.act.is_none())
        {
            assert!(
                matches!(&d.order.directive,mush_tactics::detachment::Directive::Objective(p) if p.objective==tacsim::detachment::sortie::FieldObjective::Hold)
            );
            assert!(
                d.completed_at_ms.is_none(),
                "old extraction never completes HOLD"
            );
            holding = true;
            break;
        }
    }
    assert!(holding, "replacement must stop the old run");
    let before = surface_record(&rig.world, rig.unit)?.ok_or("record")?;
    pulse(&mut rig.world, &store, 12).await?;
    assert_eq!(
        surface_record(&rig.world, rig.unit)?
            .ok_or("record")?
            .ordinal,
        before.ordinal,
        "HOLD cannot restart mining or recall the rig"
    );
    Ok(())
}
/// DT-2/DT-3: `+sortie/{verb}` with an NPC mining and the player operator on the surface. Both
/// keep their way home: the NPC's safety stop and own recover, the player's recover, and the
/// loaded hopper's queued unload; no new field work starts.
async fn field_crews_come_home_after(verb: &str) -> TestResult<(Rig, InMemoryStore, ObjId)> {
    use tacsim::detachment::sortie::Phase;
    let store = InMemoryStore::new();
    let (mut rig, _) = mining_field_fixture(&store, true).await?;
    let (organizer, unit) = (rig.organizer, rig.unit);
    let leader = rig
        .world
        .world()
        .module_state::<tacsim::TacsimStore>()
        .ok_or("rentals")?
        .tv_leases_of(organizer)
        .find(|r| r.live() && r.slot == 2)
        .ok_or("leader rig")?
        .tv;
    issue_npc_task(&mut rig, &store, "MINE").await?;
    let mut run = None;
    for _ in 0..200 {
        pulse(&mut rig.world, &store, 1).await?;
        run = surface_record(&rig.world, unit)?.and_then(|r| r.run);
        if run.is_some() {
            break;
        }
    }
    let run = run.ok_or("actual source run must start")?;
    commit(
        &mut rig.world,
        &store,
        organizer,
        &format!("+sortie/{verb} 1:1"),
    )
    .await?;
    assert_eq!(flight(&rig.world, unit, 1)?.phase, Phase::Field);
    assert_eq!(flight(&rig.world, leader, 1)?.phase, Phase::Field);
    // Only the recovery acts remain: a scan is refused at preparation.
    let scan = match submit(&mut rig.world, organizer, "+tv/2 scan go") {
        Err(_) => true,
        Ok(request) => {
            persist_legacy(&mut rig.world, &store).await?;
            stage(&mut rig.world, &store, &request).await.is_err()
        }
    };
    assert!(
        scan,
        "a field operation that no longer stands admits no new work"
    );
    commit(&mut rig.world, &store, organizer, "+tv/2 recover go").await?;
    for _ in 0..400 {
        let home = flight(&rig.world, unit, 1)?.phase == Phase::Returned
            && flight(&rig.world, leader, 1)?.phase == Phase::Returned
            && surface_record(&rig.world, unit)?
                .is_some_and(|r| r.run.is_none() && r.act.is_none() && r.queued.is_none());
        if home {
            break;
        }
        pulse(&mut rig.world, &store, 1).await?;
    }
    let record = surface_record(&rig.world, unit)?.ok_or("surface record")?;
    assert_eq!(
        flight(&rig.world, unit, 1)?.phase,
        Phase::Returned,
        "the NPC must stop and bring its unit home: {record:?}"
    );
    assert_eq!(flight(&rig.world, leader, 1)?.phase, Phase::Returned);
    assert!(
        record.run.is_none()
            && record.act.is_none()
            && record.queued.is_none()
            && record.excursion.is_none()
            && record.charge.in_bay,
        "{record:?}"
    );
    assert_eq!(
        pool_amount(&rig.world, mush_economy::VaultId(run.hopper), &run.good)?,
        0,
        "a loaded hopper must finish its unload"
    );
    Ok((rig, store, leader))
}
#[tokio::test]
async fn dt3_end_leaves_field_crews_their_way_home_and_holds_the_rigs_lease() -> TestResult {
    let (mut rig, store, _) = field_crews_come_home_after("end").await?;
    let organizer = rig.organizer;
    exit_after_release(&mut rig.world, &store, organizer, "+tv/2 leave").await?;
    exit_after_release(
        &mut rig.world,
        &store,
        organizer,
        &format!("+sortie/unseat #{}", rig.invitee.0),
    )
    .await?;
    // DT-4: an ended operation keeps its reservations, and they hold the rigs.
    let denied = text(&mut rig.world, organizer, "+tv/2 lease return go");
    assert!(denied.contains("reserved for a detachment"), "{denied}");
    let denied = text(
        &mut rig.world,
        GOD,
        &format!("@coop/revoke #{}=detached rigs", organizer.0),
    );
    assert!(
        denied.contains(tacsim::port::recall::NOT_REVOKED),
        "{denied}"
    );
    assert_eq!(
        rig.world
            .world()
            .module_state::<tacsim::TacsimStore>()
            .ok_or("rentals")?
            .tv_leases_of(organizer)
            .filter(|r| r.live())
            .count(),
        2
    );
    commit(&mut rig.world, &store, organizer, "+sortie/deactivate 1:1").await?;
    let after = text(&mut rig.world, organizer, "+tv/2 lease return go");
    assert!(!after.contains("reserved for a detachment"), "{after}");
    Ok(())
}
#[tokio::test]
async fn dt2_deactivate_leaves_field_crews_their_way_home() -> TestResult {
    let (mut rig, store, _) = field_crews_come_home_after("deactivate").await?;
    // DT-4: the closed flights and released reservations no longer hold the rig. The
    // organizer steps out (a plain leave when no helm release is pending).
    if exit_after_release(&mut rig.world, &store, rig.organizer, "+tv/2 leave")
        .await
        .is_err()
    {
        ordinary(&mut rig.world, rig.organizer, "+tv/2 leave")?;
    }
    let after = text(&mut rig.world, rig.organizer, "+tv/2 lease return go");
    assert!(!after.contains("reserved for a detachment"), "{after}");
    Ok(())
}
#[tokio::test]
async fn ic_field_npc_unsupported_and_expired_orders_cannot_start_work() -> TestResult {
    use mush_tactics::detachment::{OrderBook, Response, Slot};
    let store = InMemoryStore::new();
    let (mut rig, _) = mining_field_fixture(&store, true).await?;
    issue_npc_task(&mut rig, &store, "SCREEN 90").await?;
    let slot = Slot::new(1)?;
    let mut refused = false;
    for _ in 0..15 {
        pulse(&mut rig.world, &store, 1).await?;
        let orders = field_orders(&rig.world, rig.organizer)?;
        let roster = field_roster(&rig.world, rig.organizer)?;
        let book = OrderBook::restore(&orders.book, &roster)?;
        if let Some(d) = book.delivered(slot) {
            assert!(d.attempted_at_ms.is_none() && d.completed_at_ms.is_none());
            if d.acknowledgement
                .is_some_and(|a| a.response == Response::Negative)
            {
                refused = true;
                break;
            }
        }
    }
    assert!(refused, "unsupported work must send a real NEGATIVE");
    issue_npc_task(&mut rig, &store, "MINE EXPIRES 1").await?;
    pulse(&mut rig.world, &store, 12).await?;
    assert!(surface_record(&rig.world, rig.unit)?.is_none());
    let orders = field_orders(&rig.world, rig.organizer)?;
    let roster = field_roster(&rig.world, rig.organizer)?;
    let book = OrderBook::restore(&orders.book, &roster)?;
    assert!(book.pending(slot).is_none());
    Ok(())
}

#[tokio::test]
async fn ic_field_npc_advance_and_withdraw_complete_only_from_actual_movement() -> TestResult {
    use mush_tactics::detachment::{OrderBook, Slot};
    let store = InMemoryStore::new();
    let (mut rig, _) = mining_field_fixture(&store, true).await?;
    // Ask the existing route planner for a legal adjacent cell; discard the
    // unadmitted hand command. Only the subsequently delivered task may move it.
    let planned = adjacent_drive(&mut rig, &store).await?;
    let number = planned.parameters["to"].as_u64().ok_or("actual target")?;
    let target = [i64::try_from(number % 256)?, i64::try_from(number / 256)?];
    issue_npc_task(
        &mut rig,
        &store,
        &format!("ADVANCE {},{}", target[0], target[1]),
    )
    .await?;
    let slot = Slot::new(1)?;
    let mut arrived = false;
    for _ in 0..70 {
        pulse(&mut rig.world, &store, 1).await?;
        let orders = field_orders(&rig.world, rig.organizer)?;
        let roster = field_roster(&rig.world, rig.organizer)?;
        let book = OrderBook::restore(&orders.book, &roster)?;
        if let Some(d) = book.delivered(slot)
            && d.completed_at_ms.is_some()
        {
            assert!(d.attempted_at_ms.is_some());
            assert_eq!(
                surface_record(&rig.world, rig.unit)?
                    .ok_or("record")?
                    .last
                    .ok_or("actual arrival")?
                    .arrived,
                Some(target)
            );
            arrived = true;
            break;
        }
    }
    assert!(arrived, "ADVANCE must finish the real drive");
    issue_npc_task(&mut rig, &store, "WITHDRAW").await?;
    for _ in 0..70 {
        pulse(&mut rig.world, &store, 1).await?;
        let orders = field_orders(&rig.world, rig.organizer)?;
        let roster = field_roster(&rig.world, rig.organizer)?;
        let book = OrderBook::restore(&orders.book, &roster)?;
        if book
            .delivered(slot)
            .is_some_and(|d| d.order.sequence == 2 && d.completed_at_ms.is_some())
            && flight(&rig.world, rig.unit, 1)?.phase == tacsim::detachment::sortie::Phase::Returned
        {
            assert_eq!(
                surface_record(&rig.world, rig.unit)?
                    .ok_or("record")?
                    .last
                    .ok_or("actual recover")?
                    .kind,
                tacsim::surface::excursion::ActKind::Recover
            );
            return Ok(());
        }
    }
    Err("WITHDRAW must physically return before completion".into())
}

#[tokio::test]
async fn rental_operational_rights_are_four_real_owner_loans_in_one_coordinator_commit()
-> TestResult {
    use mush_org::unit_authority::runtime::UnitAuthorityHandles;
    use mush_org::unit_authority::{UnitCapability, UnitGrantParent, UnitGrantee};
    let store = InMemoryStore::new();
    let (mut rig, _) = rented_mining_fixture(&store).await?;
    let h = rig
        .world
        .world()
        .module_state::<UnitAuthorityHandles>()
        .ok_or("unit grants")?
        .clone();
    assert!(
        rig.world
            .engine()
            .action_state()
            .get(&h.registry, &())?
            .is_none()
    );
    let preview = text(&mut rig.world, rig.organizer, "+tv/1/permissions");
    assert!(preview.contains("operate/crew and command"), "{preview}");
    assert!(rig.world.engine_mut().take_authoritative_submit().is_none());
    let agent = tacsim::port::coop::programme_port(rig.world.world())
        .and_then(|p| p.map.vehicles.as_ref())
        .and_then(|v| v.loan_roots.as_ref())
        .ok_or("lender roots")?
        .agent;
    for cap in [
        "operate_crew",
        "deploy",
        "command_assigned_ai",
        "recover_load",
    ] {
        let line = text(
            &mut rig.world,
            agent,
            &format!("@unitgrant/check #{}={cap} delegate", rig.unit.0),
        );
        assert!(line.contains("allowed"), "lessor authority: {line}");
    }
    let request = submit(&mut rig.world, rig.organizer, "+tv/1/permissions go")?;
    assert_ne!(
        request.actor, rig.organizer,
        "the real lessor NPC issues the loans"
    );
    assert_eq!(
        rig.world.world().get(request.actor).map(|o| o.kind),
        Some(ObjKind::Npc)
    );
    stage(&mut rig.world, &store, &request).await?;
    assert!(
        rig.world
            .engine()
            .action_state()
            .get(&h.registry, &())?
            .is_none()
    );
    let (bundle, installation) = rig
        .world
        .engine_mut()
        .take_staged_action()?
        .ok_or("agreement")?
        .into_parts();
    assert_eq!(
        bundle.writes().len(),
        1,
        "one authoritative Org registry write, with no personnel ledger"
    );
    store
        .reserve_authoritative_intent((*bundle).clone())
        .await?;
    store
        .reconcile_authoritative(bundle.token(), bundle.bundle_hash())
        .await?;
    rig.world
        .engine_mut()
        .install_composed_action(installation)?;
    let registry = rig
        .world
        .engine()
        .action_state()
        .get(&h.registry, &())?
        .ok_or("committed loans")?;
    assert_eq!(registry.grants.len(), 4);
    for grant in registry.grants.values() {
        assert_eq!(grant.grantor, request.actor);
        assert_eq!(grant.grantee, UnitGrantee::Character(rig.organizer));
        assert_eq!(
            grant.delegable,
            matches!(
                grant.capability,
                UnitCapability::OperateCrew | UnitCapability::CommandAssignedAi
            )
        );
        assert!(
            matches!(&grant.parent,UnitGrantParent::LeasedOrganizationGrant{lease,..} if lease.unit==rig.unit && lease.tenant==rig.organizer)
        );
    }
    let report = text(&mut rig.world, rig.organizer, "+tv/1/permissions");
    assert_eq!(report.matches("allowed now").count(), 4, "{report}");
    ordinary(&mut rig.world, rig.organizer, "+tv/1/permissions go")?;
    assert!(
        rig.world.engine_mut().take_authoritative_submit().is_none(),
        "retries never duplicate the agreement"
    );
    persist_legacy(&mut rig.world, &store).await?;
    let captain = rig.organizer;
    let now = rig.world.world().now();
    drop(rig);
    let mut loaded = fixture_keyed(&store, true).await?;
    loaded.world.set_now(now);
    let report = text(&mut loaded.world, captain, "+tv/1/permissions");
    assert_eq!(report.matches("allowed now").count(), 4, "{report}");
    commit(&mut loaded.world, &store, agent, "@unitgrant/revoke 4").await?;
    let report = text(&mut loaded.world, captain, "+tv/1/permissions go");
    assert_eq!(report.matches("allowed now").count(), 3, "{report}");
    assert!(
        loaded
            .world
            .engine_mut()
            .take_authoritative_submit()
            .is_none(),
        "retry must not revive a revoked loan"
    );
    assert_eq!(
        loaded
            .world
            .engine()
            .action_state()
            .get(
                &loaded
                    .world
                    .world()
                    .module_state::<UnitAuthorityHandles>()
                    .ok_or("reloaded grants")?
                    .registry,
                &()
            )?
            .ok_or("loans")?
            .grants
            .len(),
        4
    );
    Ok(())
}

/// **P2-TSW-29**: revoking all four operational loans on an active rig lease and then triggering
/// global `UnitGrantRegistry` pruning via an unrelated `IssueMany` retains the revoked lease
/// tombstones and still blocks `+tv/1/permissions go` from self-reissuing, while returning the
/// lease allows subsequent pruning to reclaim the dead-lease tombstones.
#[tokio::test]
async fn p2_tsw_29_revoked_rental_loans_stay_blocked_after_unrelated_global_issue_prune()
-> TestResult {
    use mush_org::unit_authority::UnitGrantStatus;
    use mush_org::unit_authority::runtime::UnitAuthorityHandles;

    let store = InMemoryStore::new();
    let (mut rig, _) = rented_mining_fixture(&store).await?;
    let agent = tacsim::port::coop::programme_port(rig.world.world())
        .and_then(|p| p.map.vehicles.as_ref())
        .and_then(|v| v.loan_roots.as_ref())
        .ok_or("lender roots")?
        .agent;

    commit(
        &mut rig.world,
        &store,
        rig.organizer,
        "+tv/1/permissions go",
    )
    .await?;
    ordinary(&mut rig.world, rig.organizer, "+tv/lease go")?;
    persist_legacy(&mut rig.world, &store).await?;

    for id in 1..=4 {
        commit(
            &mut rig.world,
            &store,
            agent,
            &format!("@unitgrant/revoke {id}"),
        )
        .await?;
    }

    // Unrelated global issuance triggers `pruned_for_facts`; active-lease revoked rows must stay.
    commit(
        &mut rig.world,
        &store,
        rig.organizer,
        "+tv/2/permissions go",
    )
    .await?;

    let h = rig
        .world
        .world()
        .module_state::<UnitAuthorityHandles>()
        .ok_or("unit grants")?
        .clone();
    let reg = rig
        .world
        .engine()
        .action_state()
        .get(&h.registry, &())?
        .ok_or("registry")?;
    assert_eq!(
        reg.grants.len(),
        8,
        "4 active-lease revoked tombstones + 4 active slot-2 grants"
    );
    assert_eq!(
        reg.grants
            .values()
            .filter(|g| g.status == UnitGrantStatus::Revoked)
            .count(),
        4
    );

    // Lessee cannot self-restore the revoked loans on slot 1.
    let report = text(&mut rig.world, rig.organizer, "+tv/1/permissions go");
    assert_eq!(report.matches("allowed now").count(), 0, "{report}");
    assert!(
        report.contains("revoked loans are not renewed here"),
        "{report}"
    );
    assert!(
        rig.world.engine_mut().take_authoritative_submit().is_none(),
        "revoked rental loans must never self-reissue after global pruning"
    );

    // Once the old lease is returned, subsequent global issuance prunes its dead tombstones.
    ordinary(&mut rig.world, rig.organizer, "+tv/1 lease return go")?;
    ordinary(&mut rig.world, rig.organizer, "+tv/lease go")?;
    persist_legacy(&mut rig.world, &store).await?;
    commit(
        &mut rig.world,
        &store,
        rig.organizer,
        "+tv/1/permissions go",
    )
    .await?;
    let reg_after = rig
        .world
        .engine()
        .action_state()
        .get(&h.registry, &())?
        .ok_or("registry after return")?;
    assert_eq!(
        reg_after.grants.len(),
        8,
        "dead-lease revoked tombstones must be reclaimed on subsequent issue"
    );
    assert_eq!(
        reg_after
            .grants
            .values()
            .filter(|g| g.status == UnitGrantStatus::Active)
            .count(),
        8
    );
    Ok(())
}
#[tokio::test]
async fn returning_the_actual_rental_before_final_take_refuses_the_entire_permission_agreement()
-> TestResult {
    use mush_org::unit_authority::runtime::UnitAuthorityHandles;
    let store = InMemoryStore::new();
    let (mut rig, _) = rented_mining_fixture(&store).await?;
    let request = submit(&mut rig.world, rig.organizer, "+tv/1/permissions go")?;
    stage(&mut rig.world, &store, &request).await?;
    ordinary(&mut rig.world, rig.organizer, "+tv/1 lease return go")?;
    assert!(
        rig.world.engine_mut().take_staged_action().is_err(),
        "the ended real lease invalidates the final owner check"
    );
    let h = rig
        .world
        .world()
        .module_state::<UnitAuthorityHandles>()
        .ok_or("unit grants")?;
    assert!(
        rig.world
            .engine()
            .action_state()
            .get(&h.registry, &())?
            .is_none()
    );
    Ok(())
}

#[tokio::test]
async fn changing_the_last_lending_root_refuses_the_whole_rental_permission_agreement() -> TestResult
{
    use mush_org::unit_authority::{UnitCapability, runtime::UnitAuthorityHandles};
    let store = InMemoryStore::new();
    let (mut rig, _) = rented_mining_fixture(&store).await?;
    let root = *tacsim::port::coop::programme_port(rig.world.world())
        .and_then(|p| p.map.vehicles.as_ref())
        .and_then(|v| v.loan_roots.as_ref())
        .and_then(|r| r.grants.get(&UnitCapability::RecoverLoad))
        .ok_or("last lender root")?;
    let request = submit(&mut rig.world, rig.organizer, "+tv/1/permissions go")?;
    stage(&mut rig.world, &store, &request).await?;
    // Existing Org owner mutation, between preparation and final take. The
    // first proposed loan still has its root; the fourth one no longer does.
    let mut out = mush_core::Outbox::new();
    {
        let e = rig.world.engine_mut();
        let mut ctx = mush_core::Ctx {
            w: &mut e.world,
            actor: GOD,
            switches: Default::default(),
            args: Default::default(),
            out: &mut out,
            reg: &e.registry,
            module: Some("org".into()),
            typed_state: mush_core::ModuleActionState::unavailable(),
        };
        mush_org::submit(
            &mut ctx,
            &mush_org::OrgMutationPlan::of(vec![mush_org::OrgMutationOp::RevokeGrant {
                grant: root,
            }]),
            mush_org::OrgAction {
                action: "test.lender_revoke".into(),
                org: None,
                detail: json!({"grant":root}),
            },
        )?;
    }
    assert!(rig.world.engine_mut().take_staged_action().is_err());
    let h = rig
        .world
        .world()
        .module_state::<UnitAuthorityHandles>()
        .ok_or("grants")?;
    assert!(
        rig.world
            .engine()
            .action_state()
            .get(&h.registry, &())?
            .is_none()
    );
    Ok(())
}

#[tokio::test]
async fn a_rental_permission_proposal_cannot_be_committed_as_the_lessee() -> TestResult {
    let store = InMemoryStore::new();
    let (mut rig, _) = rented_mining_fixture(&store).await?;
    let mut request = submit(&mut rig.world, rig.organizer, "+tv/1/permissions go")?;
    request.actor = rig.organizer;
    assert!(
        stage(&mut rig.world, &store, &request).await.is_err(),
        "the advisory named lender never replaces the actual source actor"
    );
    Ok(())
}

#[tokio::test]
async fn a_player_can_board_their_real_rental_choose_focus_and_leave_without_staff_billets()
-> TestResult {
    let store = InMemoryStore::new();
    let (mut rig, cab) = rented_mining_fixture(&store).await?;
    let counter = rig
        .world
        .world()
        .get(rig.organizer)
        .and_then(|o| o.location)
        .ok_or("counter")?;
    let view = tacsim::port::ship::hull_view(rig.world.world(), rig.carrier).ok_or("hull")?;
    let (_, bay) = view.bay().ok_or("bay")?;
    rig.world.world_mut().move_to(rig.organizer, bay)?;
    let denied = text(&mut rig.world, rig.organizer, "+tv/1 board");
    assert!(denied.contains("OperateCrew permission"), "{denied}");
    assert_eq!(
        rig.world
            .world()
            .get(rig.organizer)
            .and_then(|o| o.location),
        Some(bay)
    );
    rig.world.world_mut().move_to(rig.organizer, counter)?;
    persist_legacy(&mut rig.world, &store).await?;
    commit(
        &mut rig.world,
        &store,
        rig.organizer,
        "+tv/1/permissions go",
    )
    .await?;
    rig.world.world_mut().move_to(rig.organizer, bay)?;
    ordinary(&mut rig.world, rig.organizer, "+tv/1 board")?;
    assert_eq!(
        rig.world
            .world()
            .get(rig.organizer)
            .and_then(|o| o.location),
        Some(cab)
    );
    assert!(
        !actual_helm(&rig.world, rig.unit, rig.organizer)?,
        "boarding is not a K6 lease"
    );
    let generation = rig
        .world
        .world()
        .module_state::<mush_sim::SpatialState>()
        .ok_or("sim")?
        .control_generation(rig.unit);
    ordinary(&mut rig.world, rig.organizer, "+tv/1/board")?;
    assert_eq!(
        rig.world
            .world()
            .module_state::<mush_sim::SpatialState>()
            .ok_or("sim")?
            .control_generation(rig.unit),
        generation,
        "repeated boarding cannot invalidate an in-flight handoff"
    );
    rig.world.connect(rig.organizer);
    ordinary(
        &mut rig.world,
        rig.organizer,
        &format!("+focus #{}/pilot", rig.unit.0),
    )?;
    persist_legacy(&mut rig.world, &store).await?;
    commit(
        &mut rig.world,
        &store,
        rig.organizer,
        &format!("@station/handoff #{}/pilot", rig.unit.0),
    )
    .await?;
    install_due_handoff(&mut rig.world, &store).await?;
    assert!(actual_helm(&rig.world, rig.unit, rig.organizer)?);
    let release = submit(&mut rig.world, rig.organizer, "+tv/1 leave")?;
    assert_eq!(
        rig.world
            .world()
            .get(rig.organizer)
            .and_then(|o| o.location),
        Some(cab),
        "the person stays at the controls before release ACK"
    );
    assert!(actual_helm(&rig.world, rig.unit, rig.organizer)?);
    let mut forged = release.clone();
    forged.actor = rig.stranger;
    assert!(
        stage(&mut rig.world, &store, &forged).await.is_err(),
        "another actor cannot release this station"
    );
    land_request(&mut rig.world, &store, &release).await?;
    install_due_handoff(&mut rig.world, &store).await?;
    assert!(!actual_helm(&rig.world, rig.unit, rig.organizer)?);
    ordinary(&mut rig.world, rig.organizer, "+tv/1 leave")?;
    assert_eq!(
        rig.world
            .world()
            .get(rig.organizer)
            .and_then(|o| o.location),
        Some(bay)
    );
    assert!(!actual_helm(&rig.world, rig.unit, rig.organizer)?);
    assert!(
        rig.world
            .world()
            .module_state::<mush_sim::SpatialState>()
            .ok_or("sim")?
            .assignments
            .get(&rig.unit)
            .is_none_or(|a| a.seats.values().all(|s| s.actor != rig.organizer))
    );
    // The lease is actually vacant, so the ordinary acquisition works again.
    ordinary(&mut rig.world, rig.organizer, "+tv/1 board")?;
    ordinary(
        &mut rig.world,
        rig.organizer,
        &format!("+focus #{}/pilot", rig.unit.0),
    )?;
    persist_legacy(&mut rig.world, &store).await?;
    commit(
        &mut rig.world,
        &store,
        rig.organizer,
        &format!("@station/handoff #{}/pilot", rig.unit.0),
    )
    .await?;
    install_due_handoff(&mut rig.world, &store).await?;
    assert!(actual_helm(&rig.world, rig.unit, rig.organizer)?);
    Ok(())
}

#[tokio::test]
async fn returning_a_rental_checks_current_room_contents_including_carried_people() -> TestResult {
    let store = InMemoryStore::new();
    let (mut rig, cab) = rented_mining_fixture(&store).await?;
    let bag = rig
        .world
        .world_mut()
        .create(ObjKind::Thing, "Crew carrier", GOD, Some(cab))?;
    let npc = rig
        .world
        .world_mut()
        .create(ObjKind::Npc, "Carried visitor", GOD, Some(bag))?;
    let denied = text(&mut rig.world, rig.organizer, "+tv/1 lease return go");
    assert!(denied.contains("Crew are still inside"), "{denied}");
    assert_eq!(
        rig.world.world().get(npc).and_then(|o| o.location),
        Some(bag)
    );
    let denied = text(
        &mut rig.world,
        GOD,
        &format!("@coop/revoke #{}=occupied rig", rig.organizer.0),
    );
    assert!(
        denied.contains(tacsim::port::recall::NOT_REVOKED),
        "{denied}"
    );
    let rental = rig
        .world
        .world()
        .module_state::<tacsim::TacsimStore>()
        .ok_or("rentals")?
        .tv_leases_of(rig.organizer)
        .find(|r| r.live())
        .cloned()
        .ok_or("lease must remain live")?;
    let contract = rig
        .world
        .world()
        .module_state::<mush_economy::EconomyStore>()
        .ok_or("economy")?
        .snapshot()
        .contract(mush_economy::ContractId(rental.lease))
        .ok_or("actual contract")?;
    assert_eq!(contract.state, mush_economy::ContractState::Active);
    let view = tacsim::port::ship::hull_view(rig.world.world(), rig.carrier).ok_or("hull")?;
    let (_, bay) = view.bay().ok_or("bay")?;
    rig.world.world_mut().move_to(npc, bay)?;
    ordinary(&mut rig.world, rig.organizer, "+tv/1 lease return go")?;
    assert_eq!(
        rig.world.world().get(npc).and_then(|o| o.location),
        Some(bay),
        "the actual room contents determine safety, without movement history"
    );
    assert!(
        rig.world
            .world()
            .module_state::<tacsim::TacsimStore>()
            .ok_or("rentals")?
            .tv_leases_of(rig.organizer)
            .all(|r| !r.live())
    );
    Ok(())
}

async fn exit_after_release(
    world: &mut TestWorld,
    store: &InMemoryStore,
    actor: ObjId,
    command: &str,
) -> TestResult {
    let release = submit(world, actor, command)?;
    persist_legacy(world, store).await?;
    land_request(world, store, &release).await?;
    install_due_handoff(world, store).await?;
    ordinary(world, actor, command)?;
    persist_legacy(world, store).await?;
    Ok(())
}

#[tokio::test]
async fn crew_exit_waits_for_admitted_ramp_work_and_works_after_explicit_cancellation() -> TestResult
{
    let store = InMemoryStore::new();
    let (mut rig, cab) = field_operator_fixture(&store, true).await?;
    let seating = submit(&mut rig.world, rig.organizer, "+sortie/seat 1:1=1")?;
    persist_legacy(&mut rig.world, &store).await?;
    land_request(&mut rig.world, &store, &seating).await?;
    install_due_handoff(&mut rig.world, &store).await?;
    commit(
        &mut rig.world,
        &store,
        rig.organizer,
        "+sortie/launch 1:1=1",
    )
    .await?;
    assert_eq!(
        flight(&rig.world, rig.unit, 1)?.phase,
        tacsim::detachment::sortie::Phase::Departing
    );
    let denied = text(
        &mut rig.world,
        rig.organizer,
        &format!("+sortie/unseat #{}", rig.invitee.0),
    );
    assert!(denied.contains("open flight"), "{denied}");
    assert_eq!(
        rig.world.world().get(rig.invitee).and_then(|o| o.location),
        Some(cab)
    );
    assert!(actual_helm(&rig.world, rig.unit, rig.invitee)?);
    assert!(
        rig.world.engine_mut().take_authoritative_submit().is_none(),
        "no control release races the admitted departure"
    );
    commit(
        &mut rig.world,
        &store,
        rig.organizer,
        "+sortie/cancel-launch 1:1=1",
    )
    .await?;
    exit_after_release(
        &mut rig.world,
        &store,
        rig.organizer,
        &format!("+sortie/unseat #{}", rig.invitee.0),
    )
    .await?;
    assert!(!actual_helm(&rig.world, rig.unit, rig.invitee)?);
    assert_ne!(
        rig.world.world().get(rig.invitee).and_then(|o| o.location),
        Some(cab)
    );
    Ok(())
}

#[path = "dt_chat.rs"]
mod chat;

#[tokio::test]
async fn carrier_bay_access_stays_between_its_actual_hold_and_bay() -> TestResult {
    let store = InMemoryStore::new();
    let (mut rig, _) = rented_mining_fixture(&store).await?;
    let actor = rig.organizer;
    let before = rig.world.world().get(actor).and_then(|o| o.location);
    let refused = text(&mut rig.world, actor, "+tv/bay in");
    assert!(refused.contains("Board your carrier first"), "{refused}");
    assert_eq!(
        rig.world.world().get(actor).and_then(|o| o.location),
        before
    );
    let view = tacsim::port::ship::hull_view(rig.world.world(), rig.carrier).ok_or("carrier")?;
    let (_, bay) = view.bay().ok_or("bay")?;
    let hold = view
        .room(&mush_core::CanonicalId::new("hold")?)
        .ok_or("hold")?;
    rig.world.world_mut().move_to(actor, hold)?;
    let entered = text(&mut rig.world, actor, "+tv/bay in");
    assert!(entered.contains("entered vehicle bay"), "{entered}");
    assert_eq!(
        rig.world.world().get(actor).and_then(|o| o.location),
        Some(bay)
    );
    assert!(
        !actual_helm(&rig.world, rig.unit, actor)?,
        "entering a bay grants no unit control"
    );
    let view = tacsim::port::ship::hull_view(rig.world.world(), rig.carrier).ok_or("carrier")?;
    assert_eq!(
        tacsim::port::vehicle::rigs_in_bay(rig.world.world(), &view)
            .iter()
            .map(|r| r.tv)
            .collect::<Vec<_>>(),
        vec![rig.unit],
        "crew standing in the bay are not unlisted vehicles"
    );
    let refused = text(&mut rig.world, actor, "+tv/bay in");
    assert!(refused.contains("from the cargo hold"), "{refused}");
    assert_eq!(
        rig.world.world().get(actor).and_then(|o| o.location),
        Some(bay)
    );
    let exited = text(&mut rig.world, actor, "+tv/bay out");
    assert!(exited.contains("returned to cargo hold"), "{exited}");
    assert_eq!(
        rig.world.world().get(actor).and_then(|o| o.location),
        Some(hold)
    );
    Ok(())
}

/// **The world loop's `Wake::ArenaEgress` arm, by hand** (doc 32 cut CF.6's story): every
/// message the field's task sent, staged and taken, its ledger acknowledged.
fn pump_arena(
    world: &mut TestWorld,
    rx: &mut tokio::sync::mpsc::Receiver<tacsim::arena_task::ArenaOut>,
) {
    let Some(tasks) = world
        .world()
        .module_state::<tacsim::arena_bridge::ArenaRegistry>()
        .map(|registry| registry.tasks().clone())
    else {
        return;
    };
    let mut staged = 0;
    while let Ok(message) = rx.try_recv() {
        if !tasks.stage(message) {
            break;
        }
        staged += 1;
    }
    if staged > 0 {
        world.apply(mush_core::WorldCommand::ModuleAsyncDone {
            module: smol_str::SmolStr::new_static(tacsim::arena_bridge::MODULE),
            actor: GOD,
            correlation: 0,
            payload: tacsim::arena_bridge::EGRESS_PAYLOAD.to_owned(),
        });
        tasks.stamp_ledger_writes(1);
        tasks.ack_ledger_upto(1);
    }
}

/// **Staff place `unit` at the centre of Ahuna Flank's cell `cell`** (the placement seam).
fn staff_place_on_ahuna(world: &mut TestWorld, unit: ObjId, cell: (i64, i64)) -> TestResult {
    let domain = world
        .world()
        .module_state::<tacsim::TacsimStore>()
        .ok_or("tacsim")?
        .port_maps()
        .find(|m| m.entry.as_str() == story().site)
        .and_then(|m| m.domain)
        .ok_or("Ahuna domain")?;
    let pose = tacsim::surface::excursion::cell_pose([cell.0, cell.1], 90_000)?;
    let mut out = mush_core::Outbox::new();
    let engine = world.engine_mut();
    let mut ctx = mush_core::Ctx {
        w: &mut engine.world,
        actor: GOD,
        switches: mush_core::SwitchSet::default(),
        args: mush_core::ParsedArgs::default(),
        out: &mut out,
        reg: &engine.registry,
        module: Some(smol_str::SmolStr::new(tacsim::NS)),
        typed_state: mush_core::ModuleActionState::unavailable(),
    };
    mush_sim::place(&mut ctx, unit, mush_sim::DomainId(domain), pose)?;
    Ok(())
}

/// The last cockpit frame the arena sent `pilot`.
fn arena_frame(world: &TestWorld, pilot: ObjId) -> Option<tacsim::arena::step::Frame> {
    world
        .world()
        .module_state::<tacsim::arena_bridge::ArenaRegistry>()
        .and_then(|registry| registry.last_frame(pilot))
        .map(|cockpit| cockpit.frame.clone())
}

/// The slot's delivered order: its sequence and its acknowledgement.
fn delivered_of(
    world: &TestWorld,
    organizer: ObjId,
    slot: mush_tactics::detachment::Slot,
) -> TestResult<Option<(u64, Option<mush_tactics::detachment::Response>)>> {
    let orders = field_orders(world, organizer)?;
    let roster = field_roster(world, organizer)?;
    let book = mush_tactics::detachment::OrderBook::restore(&orders.book, &roster)?;
    Ok(book.delivered(slot).map(|d| {
        (
            d.order.sequence,
            d.acknowledgement.as_ref().map(|a| a.response),
        )
    }))
}

/// One world second and the field's egress: ticks, landed submissions, pumped frames.
///
/// It ends flushed, as a turn of the world loop does: the loop persists the step's legacy work
/// at its foot after the egress arm as after any other, and holds a queued command back while
/// any is pending (`CommandSubmitDrive::DeferredByLegacyPredecessor`). The field's snapshot
/// rides the arena's own clock, so without the flush the last pump could leave its two
/// documents queued beside the next order, which the engine refuses to stage
/// (`StagePreparedActionError::LegacyModuleOps`): seen once in a loaded sweep of main.
async fn field_second(
    world: &mut TestWorld,
    store: &InMemoryStore,
    rx: &mut tokio::sync::mpsc::Receiver<tacsim::arena_task::ArenaOut>,
) -> TestResult {
    for _ in 0..4 {
        tokio::time::sleep(std::time::Duration::from_millis(30)).await;
        pump_arena(world, rx);
    }
    pulse(world, store, 1).await?;
    pump_arena(world, rx);
    persist_legacy(world, store).await?;
    // Land any authoritative submission queued by the trailing arena egress
    // (such as `on_withdrawn -> submit_owed` for `tacsim_field op=exit`)
    // before returning, matching the server world loop so it cannot dangle
    // past a subsequent `exit::forget`.
    drain_submits(world, store).await?;
    Ok(())
}

/// **CF.6's transport gate** (doc 32 §6; Q-CF-7, Q-CF-9, Q-CF-41, Q-CF-42, §4a): a hired escort
/// under a combat contract on Ahuna Flank, its player leader beside it, a bystander's armed hull
/// on the ground. A delivered ENGAGE naming a presence row on open ground is the leader's Hostile
/// mark and opens the field. Inside it the escort's hull is the doctrine's: an ENGAGE naming a
/// contact the escort does not hold is answered NEGATIVE; an ENGAGE through jamming arrives
/// late and its WILCO later still; a HOLD FIRE stands on the escort's own order row the pulse
/// it lands.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
#[allow(clippy::too_many_lines)]
async fn cf6_escort_orders_in_a_field_cross_jamming_hold_fire_and_lost_contact() -> TestResult {
    use mush_tactics::detachment::{Response, Slot};
    use tacsim::surface::site_record::{PromotedBy, SiteKey};
    let store = InMemoryStore::new();
    let (mut rig, _) = pair_field_fixture(&store, true, "crew.rook_adeyemi", "combat").await?;
    let (organizer, npc, escort) = (rig.organizer, rig.invitee, rig.unit);
    let leader_unit = rig
        .world
        .world()
        .module_state::<tacsim::TacsimStore>()
        .ok_or("rentals")?
        .tv_leases_of(organizer)
        .find(|r| r.live() && r.slot == 2)
        .ok_or("leader rig")?
        .tv;
    // A bystander's armed hull stands within the leader's sight; the escort stands far west,
    // past its sensors' reach of both and of its leader's shared picture.
    let bystander = rig
        .world
        .world_mut()
        .create(ObjKind::Thing, "Bystander tank", GOD, None)?;
    rig.world.world_mut().attach_behavior(
        bystander,
        BehaviorId::new("sim.participant")?,
        BehaviorBinding {
            schema_version: 1,
            attached_by: GOD,
            attached_at: 0,
        },
    )?;
    ordinary(
        &mut rig.world,
        GOD,
        &format!("@unit/create #{}=tacsim.unit.line_tank", bystander.0),
    )?;
    staff_place_on_ahuna(&mut rig.world, escort, (40, 126))?;
    staff_place_on_ahuna(&mut rig.world, leader_unit, (110, 126))?;
    staff_place_on_ahuna(&mut rig.world, bystander, (118, 126))?;
    persist_legacy(&mut rig.world, &store).await?;
    let mut rx = rig
        .world
        .world()
        .module_state::<tacsim::arena_bridge::ArenaRegistry>()
        .map(|registry| registry.tasks().clone())
        .and_then(|tasks| tasks.take_egress())
        .ok_or("the registry's egress")?;
    let roster = field_roster(&rig.world, organizer)?;
    let fence = format!(
        "DT:{}:{}:{}",
        roster.id().0,
        roster.revision(),
        roster.term()
    );
    let slot = Slot::new(1)?;
    let site = mush_core::CanonicalId::new("ahuna_port")?;
    let promoted = |world: &TestWorld| -> TestResult<Option<PromotedBy>> {
        let h = world
            .world()
            .module_state::<tacsim::port::families::PortHandles>()
            .ok_or("port handles")?;
        Ok(world
            .engine()
            .action_state()
            .get(&h.families.sites, &SiteKey(site.clone()))?
            .and_then(|record| record.promoted.clone())
            .map(|open| open.by))
    };

    // (1) Open ground (§4a): ENGAGE at the flight seen to the east, from the escort.
    commit(
        &mut rig.world,
        &store,
        organizer,
        &format!("ORDER {fence} 1 ENGAGE E"),
    )
    .await?;
    let mut answered = None;
    for _ in 0..120 {
        field_second(&mut rig.world, &store, &mut rx).await?;
        if let Some((_, Some(response))) = delivered_of(&rig.world, organizer, slot)? {
            answered = Some(response);
            break;
        }
    }
    assert_eq!(
        answered,
        Some(Response::Wilco),
        "the escort answers its ENGAGE once the mark is made"
    );
    assert!(
        matches!(promoted(&rig.world)?, Some(PromotedBy::Mark { leader, .. }) if leader == organizer),
        "the delivered ENGAGE is the leader's Hostile mark: {:?}",
        promoted(&rig.world)?
    );
    // The field opens with everyone on the ground; the escort's own frame reaches the host.
    let mut opened = false;
    for _ in 0..60 {
        field_second(&mut rig.world, &store, &mut rx).await?;
        if tacsim::field::field_of_unit(rig.world.world(), escort).is_some()
            && arena_frame(&rig.world, npc).is_some()
            && arena_frame(&rig.world, organizer).is_some_and(|f| !f.contacts.is_empty())
        {
            opened = true;
            break;
        }
    }
    assert!(
        opened,
        "the field opens with the escort's and the leader's frames"
    );
    assert!(
        arena_frame(&rig.world, organizer).is_some_and(|f| !f.weapons_free),
        "an IC field opens every seat at HOLD (Q-CF-41)"
    );

    // (2) A lost contact: the leader names a contact its own cockpit holds and the escort's
    // does not; the escort answers NEGATIVE.
    let leader_frame = arena_frame(&rig.world, organizer).ok_or("leader frame")?;
    let escort_frame = arena_frame(&rig.world, npc).ok_or("escort frame")?;
    let unseen = leader_frame
        .contacts
        .iter()
        .map(|contact| contact.designator.to_string())
        .find(|name| {
            !escort_frame
                .contacts
                .iter()
                .any(|contact| contact.designator.to_string() == *name)
        })
        .ok_or("a contact the leader holds and the escort does not")?;
    let before = delivered_of(&rig.world, organizer, slot)?.map(|(seq, _)| seq);
    commit(
        &mut rig.world,
        &store,
        organizer,
        &format!("ORDER {fence} 1 ENGAGE {unseen}"),
    )
    .await?;
    let mut lost = None;
    for _ in 0..60 {
        field_second(&mut rig.world, &store, &mut rx).await?;
        if let Some((seq, Some(response))) = delivered_of(&rig.world, organizer, slot)?
            && Some(seq) != before
        {
            lost = Some(response);
            break;
        }
    }
    assert_eq!(
        lost,
        Some(Response::Negative),
        "an ENGAGE on a contact the escort does not hold is NEGATIVE"
    );

    // (3) Jamming at the escort's place: the ENGAGE waits, arrives once it clears, and the
    // WILCO, held by jamming in turn, arrives later still.
    // Both ends' places: the order is held where it is going, the reply where it returns.
    let places: Vec<ObjId> = {
        let state = rig
            .world
            .world()
            .module_state::<mush_sim::data::SpatialState>()
            .ok_or("spatial")?;
        let mut places = Vec::new();
        for who in [npc, organizer] {
            let place = mush_propagation::context::place_of(state, rig.world.world(), who)
                .ok_or("place")?;
            if !places.contains(&place) {
                places.push(place);
            }
        }
        places
    };
    let jam = |world: &mut TestWorld, level: u32| -> TestResult {
        for place in &places {
            ordinary(world, GOD, &format!("@prop/jam #{}={level}", place.0))?;
        }
        Ok(())
    };
    jam(&mut rig.world, 9)?;
    persist_legacy(&mut rig.world, &store).await?;
    let before = delivered_of(&rig.world, organizer, slot)?.map(|(seq, _)| seq);
    commit(
        &mut rig.world,
        &store,
        organizer,
        &format!("ORDER {fence} 1 ENGAGE"),
    )
    .await?;
    for _ in 0..10 {
        field_second(&mut rig.world, &store, &mut rx).await?;
    }
    assert_eq!(
        delivered_of(&rig.world, organizer, slot)?.map(|(seq, _)| seq),
        before,
        "a jammed ENGAGE is not delivered"
    );
    jam(&mut rig.world, 0)?;
    persist_legacy(&mut rig.world, &store).await?;
    let mut arrived = None;
    for _ in 0..60 {
        field_second(&mut rig.world, &store, &mut rx).await?;
        if let Some((seq, ack)) = delivered_of(&rig.world, organizer, slot)?
            && Some(seq) != before
        {
            arrived = Some((seq, ack));
            break;
        }
    }
    let (sequence, ack) = arrived.ok_or("the ENGAGE arrives once the jamming clears")?;
    assert_eq!(ack, None, "delivery is not an answer");
    // The reply travels into fresh jamming.
    jam(&mut rig.world, 9)?;
    persist_legacy(&mut rig.world, &store).await?;
    let mut wilco = false;
    for _ in 0..60 {
        field_second(&mut rig.world, &store, &mut rx).await?;
        if delivered_of(&rig.world, organizer, slot)? == Some((sequence, Some(Response::Wilco))) {
            wilco = true;
            break;
        }
    }
    assert!(
        wilco,
        "the escort answers WILCO once its order stands: {:?}; leader wreck {:?}; escort order {:?}",
        delivered_of(&rig.world, organizer, slot)?,
        arena_frame(&rig.world, organizer).map(|f| f.wreck),
        arena_frame(&rig.world, npc).and_then(|f| f.order)
    );
    for _ in 0..5 {
        field_second(&mut rig.world, &store, &mut rx).await?;
    }
    let received = format!("order {sequence}: WILCO received");
    let held = text(&mut rig.world, organizer, "+sortie/orders 1:1");
    assert!(
        !held.contains(&received),
        "a jammed reply has not reached the leader: {held}"
    );
    jam(&mut rig.world, 0)?;
    persist_legacy(&mut rig.world, &store).await?;
    let mut heard = false;
    for _ in 0..60 {
        field_second(&mut rig.world, &store, &mut rx).await?;
        if text(&mut rig.world, organizer, "+sortie/orders 1:1").contains(&received) {
            heard = true;
            break;
        }
    }
    assert!(heard, "the WILCO arrives after the jamming clears");

    // (4) HOLD FIRE: the escort's own order row holds fire as soon as the command lands.
    commit(
        &mut rig.world,
        &store,
        organizer,
        &format!("ORDER {fence} 1 ENGAGE HOLD FIRE"),
    )
    .await?;
    let mut holding = false;
    for _ in 0..60 {
        field_second(&mut rig.world, &store, &mut rx).await?;
        let delivered = delivered_of(&rig.world, organizer, slot)?;
        if delivered.is_some_and(|(seq, _)| seq != sequence)
            && arena_frame(&rig.world, npc)
                .and_then(|frame| frame.order)
                .is_some_and(|order| order.hold_fire)
        {
            holding = true;
            break;
        }
    }
    assert!(holding, "HOLD FIRE stands on the escort's own order row");
    Ok(())
}

/// The rounds left across every weapon a frame shows.
fn rounds_left(frame: &tacsim::arena::step::Frame) -> u64 {
    frame
        .weapons
        .iter()
        .map(|weapon| u64::from(weapon.rounds))
        .sum()
}

/// **An open-ground ENGAGE ends in the hired escort's own fire** (doc 32 §15, the 2026-10-31
/// review's CF-5b; Q-CF-42, §4a, §11). CF.6's gate above proves the delivered ENGAGE is the
/// leader's Hostile mark; this one follows it into the field. The escort's rig is rebuilt as an
/// armed design (a staff hand: the armed rig lease's loan does not land here), stands beside its
/// leader with a bystander's hull to the east, and is ordered `ENGAGE E`: the field opens on the
/// mark, the escort's hull is the doctrine's, and the doctrine fights the Hostile row — the
/// escort's own rounds leave the gun with no order inside the field.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn cf_review_an_open_ground_engage_ends_in_the_hired_escorts_fire() -> TestResult {
    use mush_tactics::detachment::{Response, Slot};
    use tacsim::surface::site_record::{PromotedBy, SiteKey};
    let store = InMemoryStore::new();
    let (mut rig, _) = pair_field_fixture(&store, true, "crew.rook_adeyemi", "combat").await?;
    let (organizer, npc, escort) = (rig.organizer, rig.invitee, rig.unit);
    let leader_unit = rig
        .world
        .world()
        .module_state::<tacsim::TacsimStore>()
        .ok_or("rentals")?
        .tv_leases_of(organizer)
        .find(|r| r.live() && r.slot == 2)
        .ok_or("leader rig")?
        .tv;
    ordinary(&mut rig.world, GOD, &format!("@unit/remove #{}", escort.0))?;
    ordinary(
        &mut rig.world,
        GOD,
        &format!("@unit/create #{}=tacsim.unit.line_tank", escort.0),
    )?;
    let bystander = rig
        .world
        .world_mut()
        .create(ObjKind::Thing, "Bystander tank", GOD, None)?;
    rig.world.world_mut().attach_behavior(
        bystander,
        BehaviorId::new("sim.participant")?,
        BehaviorBinding {
            schema_version: 1,
            attached_by: GOD,
            attached_at: 0,
        },
    )?;
    ordinary(
        &mut rig.world,
        GOD,
        &format!("@unit/create #{}=tacsim.unit.line_tank", bystander.0),
    )?;
    // The escort between its leader and the bystander, all on one row: the bystander due east
    // of the escort and in its sight.
    staff_place_on_ahuna(&mut rig.world, leader_unit, (106, 126))?;
    staff_place_on_ahuna(&mut rig.world, escort, (110, 126))?;
    staff_place_on_ahuna(&mut rig.world, bystander, (118, 126))?;
    persist_legacy(&mut rig.world, &store).await?;
    let mut rx = rig
        .world
        .world()
        .module_state::<tacsim::arena_bridge::ArenaRegistry>()
        .map(|registry| registry.tasks().clone())
        .and_then(|tasks| tasks.take_egress())
        .ok_or("the registry's egress")?;
    let roster = field_roster(&rig.world, organizer)?;
    let fence = format!(
        "DT:{}:{}:{}",
        roster.id().0,
        roster.revision(),
        roster.term()
    );
    let slot = Slot::new(1)?;
    let site = mush_core::CanonicalId::new("ahuna_port")?;

    // The open-ground ENGAGE: the leader's Hostile mark and a WILCO.
    commit(
        &mut rig.world,
        &store,
        organizer,
        &format!("ORDER {fence} 1 ENGAGE E"),
    )
    .await?;
    let mut answered = None;
    for _ in 0..120 {
        field_second(&mut rig.world, &store, &mut rx).await?;
        if let Some((_, Some(response))) = delivered_of(&rig.world, organizer, slot)? {
            answered = Some(response);
            break;
        }
    }
    assert_eq!(answered, Some(Response::Wilco), "the escort answers WILCO");
    let promoted = {
        let h = rig
            .world
            .world()
            .module_state::<tacsim::port::families::PortHandles>()
            .ok_or("port handles")?;
        rig.world
            .engine()
            .action_state()
            .get(&h.families.sites, &SiteKey(site.clone()))?
            .and_then(|record| record.promoted.clone())
            .map(|open| open.by)
    };
    assert!(
        matches!(promoted, Some(PromotedBy::Mark { leader, .. }) if leader == organizer),
        "the delivered ENGAGE is the leader's Hostile mark: {promoted:?}"
    );

    // Inside the field the escort's hull is the doctrine's, and the doctrine fires on the row.
    let mut full = None;
    let mut fired = false;
    for _ in 0..120 {
        field_second(&mut rig.world, &store, &mut rx).await?;
        let Some(frame) = arena_frame(&rig.world, npc) else {
            continue;
        };
        let left = rounds_left(&frame);
        match full {
            None if left > 0 => full = Some(left),
            Some(full) if left < full => {
                fired = true;
                break;
            }
            _ => {}
        }
    }
    assert!(
        tacsim::field::field_of_unit(rig.world.world(), escort).is_some(),
        "the field opened with the escort in it"
    );
    assert!(full.is_some(), "the escort's armed frame reaches the host");
    assert!(
        fired,
        "the hired escort fires on the Hostile row with no order inside the field"
    );
    Ok(())
}

/// Every actor the two-pilot fixture plays, each with an account of their own (a handoff and a
/// `+focus` ask for one).
struct PilotAccounts(Vec<(ObjId, AccountId)>);
impl AccountIdentity for PilotAccounts {
    fn account_of(&self, actor: ObjId) -> Option<AccountId> {
        self.0
            .iter()
            .find(|(who, _)| *who == actor)
            .map(|(_, account)| *account)
    }
}

/// **Two players fly one operation on Ahuna Flank** (doc 36a §11 rows 6 and 7): the organizer
/// leases two stock rigs, lends one to each pilot through the owner's own loans, and the two
/// accept, take their helms and ready; the activation launches both into the field phase on the
/// site. Answers the rig, the two rigs (slots 1 and 2), their pilots, and the roster's leader.
async fn two_pilot_fixture(
    store: &InMemoryStore,
) -> TestResult<(Rig, [ObjId; 2], [ObjId; 2], ObjId)> {
    two_pilot_fixture_launching(store, 2).await
}

/// [`two_pilot_fixture`] on the story's ground ([`story`]), the activation launching the first
/// `launched` slots (one or both); slot 2 left aboard is the reinforcement doc 40 cut FR.3's
/// story launches into the running field.
async fn two_pilot_fixture_launching(
    store: &InMemoryStore,
    launched: usize,
) -> TestResult<(Rig, [ObjId; 2], [ObjId; 2], ObjId)> {
    use mush_org::unit_authority::{UnitCapability, UnitScope};
    use tacsim::detachment::sortie::Phase;
    let (mut rig, _) = rented_mining_fixture(store).await?;
    let pilots = [rig.invitee, rig.stranger];
    *rig.world
        .world_mut()
        .module_state_mut::<mush_sim::AccountOracle>()
        .ok_or("account oracle")? = mush_sim::AccountOracle::new(Arc::new(PilotAccounts(vec![
        (rig.organizer, AccountId::mint("MiningCaptain", 1)?),
        (pilots[0], AccountId::mint("SlotOnePilot", 1)?),
        (pilots[1], AccountId::mint("SlotTwoPilot", 1)?),
    ])));
    commit(&mut rig.world, store, rig.organizer, "+tv/1/permissions go").await?;
    ordinary(&mut rig.world, rig.organizer, "+tv/lease go")?;
    persist_legacy(&mut rig.world, store).await?;
    commit(&mut rig.world, store, rig.organizer, "+tv/2/permissions go").await?;
    let second = rig
        .world
        .world()
        .module_state::<tacsim::TacsimStore>()
        .ok_or("rentals")?
        .tv_leases_of(rig.organizer)
        .find(|r| r.live() && r.slot == 2)
        .ok_or("second rig")?
        .tv;
    let units = [rig.unit, second];
    // The owner's operate loan on each rig, the parent of that rig's grant to its pilot.
    for (unit, pilot) in units.into_iter().zip(pilots) {
        let loan = {
            let h = rig
                .world
                .world()
                .module_state::<mush_org::unit_authority::runtime::UnitAuthorityHandles>()
                .ok_or("grants")?;
            rig.world
                .engine()
                .action_state()
                .get(&h.registry, &())?
                .ok_or("owner loans")?
                .grants
                .values()
                .find(|g| {
                    g.capability == UnitCapability::OperateCrew
                        && matches!(&g.scope, UnitScope::Units { units } if units.contains(&unit))
                })
                .ok_or("operate loan")?
                .id
                .0
        };
        commit(
            &mut rig.world,
            store,
            rig.organizer,
            &format!(
                "@unitgrant/issue #{}=#{} operate_crew parent={loan}",
                unit.0, pilot.0
            ),
        )
        .await?;
    }
    let site = rig
        .world
        .world()
        .module_state::<tacsim::TacsimStore>()
        .ok_or("tacsim")?
        .port_maps()
        .find(|m| m.entry.as_str() == story().site)
        .and_then(|m| m.domain)
        .ok_or("Ahuna domain")?;
    let mut opened = false;
    for _ in 0..80 {
        let status = text(&mut rig.world, GOD, "@tacsim/port status");
        if status
            .lines()
            .any(|l| l.contains(&format!("{} site:", story().site)) && l.ends_with("[ready]"))
        {
            opened = true;
            break;
        }
        pulse(&mut rig.world, store, 6).await?;
    }
    assert!(
        opened,
        "the site opener finishes before the carrier arrives"
    );
    ordinary(
        &mut rig.world,
        GOD,
        &format!("@spatial/place/domain #{}={site}", rig.carrier.0),
    )?;
    let crew_room = {
        let port = tacsim::port::coop::programme_port(rig.world.world()).ok_or("programme")?;
        let row = port
            .map
            .hulls
            .iter()
            .find(|r| r.hull == rig.carrier.0)
            .ok_or("charter hull")?;
        ObjId(
            *row.rooms
                .get(&mush_core::CanonicalId::new("crew")?)
                .ok_or("crew")?,
        )
    };
    rig.world.world_mut().move_to(rig.organizer, crew_room)?;
    // Each pilot at their rig's helm in its cab.
    for (unit, pilot) in units.into_iter().zip(pilots) {
        let cab = {
            let (_, row) =
                tacsim::port::vehicle::rig_row(rig.world.world(), unit).ok_or("stock rig")?;
            ObjId(
                *row.rooms
                    .get(&mush_core::CanonicalId::new("cab")?)
                    .ok_or("cab")?,
            )
        };
        ordinary(
            &mut rig.world,
            GOD,
            &format!("@spatial/assign #{}=pilot,#{}", unit.0, pilot.0),
        )?;
        rig.world.world_mut().move_to(pilot, cab)?;
        rig.world.connect(pilot);
        ordinary(&mut rig.world, pilot, &format!("+focus #{}/pilot", unit.0))?;
    }
    persist_legacy(&mut rig.world, store).await?;
    let payload = json!({"carrier":rig.carrier.0,"slots":[
        {"slot":1,"unit":units[0].0,"controller":{"kind":"player","character":pilots[0].0},"role":"scout","mind":null},
        {"slot":2,"unit":units[1].0,"controller":{"kind":"player","character":pilots[1].0},"role":"scout","mind":null}],
        "npc_commander":null,"financial_terms":null});
    commit(
        &mut rig.world,
        store,
        rig.organizer,
        &format!("+sortie/draft {payload}"),
    )
    .await?;
    for (unit, pilot) in units.into_iter().zip(pilots) {
        let selected = draft(&rig.world, rig.organizer, 1)?;
        commit(
            &mut rig.world,
            store,
            pilot,
            &declaration("accept", &selected),
        )
        .await?;
        commit(
            &mut rig.world,
            store,
            pilot,
            &format!("@station/handoff #{}/pilot", unit.0),
        )
        .await?;
        install_due_handoff(&mut rig.world, store).await?;
    }
    for pilot in pilots {
        let selected = draft(&rig.world, rig.organizer, 1)?;
        commit(
            &mut rig.world,
            store,
            pilot,
            &declaration("ready", &selected),
        )
        .await?;
    }
    commit(
        &mut rig.world,
        store,
        rig.organizer,
        "+sortie/activate 1:1=combat",
    )
    .await?;
    let out: Vec<ObjId> = units.iter().copied().take(launched).collect();
    if launched > 0 {
        commit(
            &mut rig.world,
            store,
            rig.organizer,
            if launched == 1 {
                "+sortie/launch 1:1=1"
            } else {
                "+sortie/launch 1:1=all"
            },
        )
        .await?;
    }
    for _ in 0..60 {
        let mut down = true;
        for unit in &out {
            down &= flight(&rig.world, *unit, 1)?.phase == Phase::Field;
        }
        if down {
            break;
        }
        pulse(&mut rig.world, store, 6).await?;
    }
    for unit in out {
        assert_eq!(
            flight(&rig.world, unit, 1)?.phase,
            Phase::Field,
            "#{} is out on the site",
            unit.0
        );
    }
    // Nothing out, nothing to refresh: the first pilot is answered as the leader.
    if launched == 0 {
        return Ok((rig, units, pilots, pilots[0]));
    }
    // The roster settles its leader under the succession policy's own interval.
    commit(&mut rig.world, store, rig.organizer, "+sortie/refresh 1:1").await?;
    pulse(&mut rig.world, store, 1).await?;
    commit(&mut rig.world, store, rig.organizer, "+sortie/refresh 1:1").await?;
    let leader = field_roster(&rig.world, rig.organizer)?
        .leader()
        .map(|l| l.character)
        .ok_or("the roster has a leader")?;
    assert!(pilots.contains(&leader), "a pilot leads");
    Ok((rig, units, pilots, leader))
}

/// A bystander's hull of `design` on Ahuna Flank at `cell`: nobody's party.
fn bystander_at(world: &mut TestWorld, design: &str, cell: (i64, i64)) -> TestResult<ObjId> {
    let bystander = world
        .world_mut()
        .create(ObjKind::Thing, "Bystander hull", GOD, None)?;
    world.world_mut().attach_behavior(
        bystander,
        BehaviorId::new("sim.participant")?,
        BehaviorBinding {
            schema_version: 1,
            attached_by: GOD,
            attached_at: 0,
        },
    )?;
    ordinary(
        world,
        GOD,
        &format!("@unit/create #{}={design}", bystander.0),
    )?;
    staff_place_on_ahuna(world, bystander, cell)?;
    Ok(bystander)
}

/// Ahuna Flank's site record's promotion, when it is open.
fn promoted_by(world: &TestWorld) -> TestResult<Option<tacsim::surface::site_record::PromotedBy>> {
    let h = world
        .world()
        .module_state::<tacsim::port::families::PortHandles>()
        .ok_or("port handles")?;
    Ok(world
        .engine()
        .action_state()
        .get(
            &h.families.sites,
            &tacsim::surface::site_record::SiteKey(mush_core::CanonicalId::new(story().site)?),
        )?
        .and_then(|record| record.promoted.clone())
        .map(|open| open.by))
}

/// Field seconds until Ahuna Flank's field host holds a live record.
async fn until_hosted(
    world: &mut TestWorld,
    store: &InMemoryStore,
    rx: &mut tokio::sync::mpsc::Receiver<tacsim::arena_task::ArenaOut>,
) -> TestResult<tacsim::field::FieldLive> {
    let site = mush_core::CanonicalId::new(story().site)?;
    for _ in 0..60 {
        if let Some(live) = tacsim::field::live_on(world.world(), &site) {
            return Ok(live);
        }
        field_second(world, store, rx).await?;
    }
    Err("the field never opened".into())
}

/// **Doc 36a §11 row 7: a subordinate's fire door** (Q-CF-14; help/field.md: "The pilot of a
/// unit on the ground orders a shot"). Two players fly one operation on Ahuna Flank; the one who
/// does not lead sits in an armed rig with a bystander's hull to the east. Their `+field/fire E`
/// once met `led()` before any seat was read, and was refused as "You lead no party". It opens
/// the field now, the promotion naming them and their own unit; and inside the field the same
/// order tells them to fire from the cockpit (where `FIRE FREE` lifts the field's opening hold).
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn ic_field_a_subordinate_pilot_opens_a_field_by_fire() -> TestResult {
    use tacsim::surface::site_record::PromotedBy;
    let store = InMemoryStore::new();
    let (mut rig, units, pilots, leader) = two_pilot_fixture(&store).await?;
    let at = |who: ObjId| pilots.iter().position(|p| *p == who).ok_or("a pilot");
    let (led_unit, sub) = (units[at(leader)?], pilots[1 - at(leader)?]);
    let sub_unit = units[at(sub)?];
    // The subordinate's rig rebuilt as an armed design (a staff hand, as the open-ground ENGAGE
    // gate does: no armed rig is leased).
    ordinary(
        &mut rig.world,
        GOD,
        &format!("@unit/remove #{}", sub_unit.0),
    )?;
    ordinary(
        &mut rig.world,
        GOD,
        &format!("@unit/create #{}=tacsim.unit.line_tank", sub_unit.0),
    )?;
    staff_place_on_ahuna(&mut rig.world, led_unit, (100, 126))?;
    staff_place_on_ahuna(&mut rig.world, sub_unit, (110, 126))?;
    let bystander = bystander_at(&mut rig.world, "tacsim.unit.line_tank", (118, 126))?;
    persist_legacy(&mut rig.world, &store).await?;
    let mut rx = rig
        .world
        .world()
        .module_state::<tacsim::arena_bridge::ArenaRegistry>()
        .map(|registry| registry.tasks().clone())
        .and_then(|tasks| tasks.take_egress())
        .ok_or("the registry's egress")?;

    // The subordinate's fire order opens the field.
    commit(&mut rig.world, &store, sub, "+field/fire E").await?;
    assert_eq!(
        promoted_by(&rig.world)?,
        Some(PromotedBy::Fire {
            pilot: sub,
            shooter: sub_unit,
            target: bystander,
        }),
        "the promotion names the subordinate and their own unit"
    );
    let live = until_hosted(&mut rig.world, &store, &mut rx).await?;
    assert!(live.party_of(sub_unit).is_some() && live.party_of(bystander).is_some());

    // Inside the field the fire door is the cockpit's, for a subordinate as for a leader.
    let again = text(&mut rig.world, sub, "+field/fire E");
    assert!(again.contains("fire from your cockpit"), "{again}");
    Ok(())
}

/// **Doc 36a §11 row 6: the mark follows the succession** (doc 32 §4a, doc 26). Two players fly
/// one operation; its leader's Hostile mark at a bystander opens a field on Ahuna Flank. The
/// leader then drops (their session gone; a hull disabled inside a field cannot stand in, since
/// the field holds its unit record until it settles), and the roster's refresh hands the lead to
/// the other pilot, who keeps it when the deposed leader comes back. The party's leader on the field's
/// live record was written once at admission and never moved, so the successor's
/// `+field/mark <letter>=hostile` was refused and the deposed leader's taken. The field now reads
/// the roster at command time: the successor's mark is taken and the deposed leader's refused.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
#[allow(clippy::too_many_lines)]
async fn ic_field_marks_follow_the_roster_succession() -> TestResult {
    use tacsim::surface::site_record::PromotedBy;
    let store = InMemoryStore::new();
    let (mut rig, units, pilots, leader) = two_pilot_fixture(&store).await?;
    let at = |who: ObjId| pilots.iter().position(|p| *p == who).ok_or("a pilot");
    let (led_unit, successor) = (units[at(leader)?], pilots[1 - at(leader)?]);
    let successor_unit = units[at(successor)?];
    staff_place_on_ahuna(&mut rig.world, led_unit, (100, 126))?;
    staff_place_on_ahuna(&mut rig.world, successor_unit, (110, 126))?;
    let bystander = bystander_at(&mut rig.world, "tacsim.unit.tv_prospector", (118, 126))?;
    persist_legacy(&mut rig.world, &store).await?;
    let mut rx = rig
        .world
        .world()
        .module_state::<tacsim::arena_bridge::ArenaRegistry>()
        .map(|registry| registry.tasks().clone())
        .and_then(|tasks| tasks.take_egress())
        .ok_or("the registry's egress")?;

    // (1) The leader's mark opens the field.
    commit(&mut rig.world, &store, leader, "+field/mark E=hostile").await?;
    assert!(
        matches!(promoted_by(&rig.world)?, Some(PromotedBy::Mark { leader: by, .. }) if by == leader),
        "the leader's mark promotes"
    );
    let live = until_hosted(&mut rig.world, &store, &mut rx).await?;
    let letter = live
        .party_of(bystander)
        .ok_or("the bystander's party")?
        .letter();
    assert_ne!(live.party_of(bystander), live.party_of(led_unit));

    // (2) The leader drops (their session gone, as the leadership gate reads it); the roster's
    // refresh hands the lead to the other pilot.
    rig.world.world_mut().set_connected(leader, false);
    rig.world.world_mut().set_live_conns(leader, 0);
    let mut succeeded = false;
    for _ in 0..6 {
        commit(&mut rig.world, &store, rig.organizer, "+sortie/refresh 1:1").await?;
        if field_roster(&rig.world, rig.organizer)?
            .leader()
            .map(|l| l.character)
            == Some(successor)
        {
            succeeded = true;
            break;
        }
        field_second(&mut rig.world, &store, &mut rx).await?;
    }
    assert!(succeeded, "the other pilot succeeds to the lead");
    // The deposed leader comes back; the lead stays with the successor.
    rig.world.world_mut().set_connected(leader, true);
    rig.world.world_mut().set_live_conns(leader, 1);
    commit(&mut rig.world, &store, rig.organizer, "+sortie/refresh 1:1").await?;
    assert_eq!(
        field_roster(&rig.world, rig.organizer)?
            .leader()
            .map(|l| l.character),
        Some(successor),
        "the succession stands"
    );

    // (3) The successor marks the bystander's party; the deposed leader no longer can.
    let marked = text(
        &mut rig.world,
        successor,
        &format!("+field/mark {letter}=hostile"),
    );
    assert!(
        marked.contains(&format!("Your party now marks party {letter} Hostile.")),
        "{marked}"
    );
    let deposed = text(
        &mut rig.world,
        leader,
        &format!("+field/mark {letter}=hostile"),
    );
    assert!(!deposed.contains("Your party now marks party"), "{deposed}");
    Ok(())
}

/// **Doc 36a §11 row 5: a DT launch respects the field cap** (Q-CF-21; the reviewer's probe,
/// adapted). With `[tacsim.field].max_units` at two, the operation's carrier and a bystander's
/// hull stand on Ahuna Flank: the next field's full complement. The prepare once checked only
/// the site's `FIELD_LAUNCH` gate and put a third unit down; it refuses the launch now with
/// CF.2's line, and nothing goes down.
#[tokio::test]
async fn dt_launch_refuses_what_the_field_cap_could_not_hold() -> TestResult {
    let store = InMemoryStore::new();
    let (mut rig, _) = field_commander_fixture_capped(&store, false, false, Some(2)).await?;
    let (domain, _) =
        mush_sim::pose_of(rig.world.world(), rig.carrier).ok_or("carrier's surface domain")?;
    let bystander =
        rig.world
            .world_mut()
            .create(ObjKind::Thing, "Capacity review bystander", GOD, None)?;
    rig.world.world_mut().attach_behavior(
        bystander,
        BehaviorId::new("sim.participant")?,
        BehaviorBinding {
            schema_version: 1,
            attached_by: GOD,
            attached_at: 0,
        },
    )?;
    for command in [
        format!("@unit/create #{}=tacsim.unit.biped_mk1", bystander.0),
        format!("@spatial/place/domain #{}={}", bystander.0, domain.0),
    ] {
        ordinary(&mut rig.world, GOD, &command)?;
    }
    persist_legacy(&mut rig.world, &store).await?;
    let count_ground = |world: &TestWorld| -> TestResult<usize> {
        let units = world
            .world()
            .module_state::<mush_tactics::module::UnitStore>()
            .ok_or("units")?;
        let spatial = world
            .world()
            .module_state::<mush_sim::SpatialState>()
            .ok_or("spatial")?;
        Ok(units
            .units
            .keys()
            .filter(|unit| {
                matches!(spatial.parent_of(**unit), mush_sim::SpatialParent::Direct { domain: on, .. } if on == domain)
            })
            .count())
    };
    assert_eq!(
        count_ground(&rig.world)?,
        2,
        "the field's complement stands"
    );
    let refused = commit(
        &mut rig.world,
        &store,
        rig.organizer,
        "+sortie/launch 1:1=all",
    )
    .await;
    assert!(
        refused
            .as_ref()
            .is_err_and(|error| error.to_string().contains("rigs out already")),
        "the launch is refused at the ramp: {:?}",
        refused.map_err(|error| error.to_string())
    );
    assert!(flight(&rig.world, rig.unit, 1).is_err(), "no flight");
    assert_eq!(count_ground(&rig.world)?, 2, "nothing went down");
    Ok(())
}

/// Where doc 40 cut FR.3's story stands its first escort and the bystander it fires on, by
/// ground: Ahuna Flank's cells (CF.6's), and Urvara Reach's matching east firing line west of
/// the pad (`(228, 254)` sits in a `-117 cm` pit behind the `+120 cm` ridge at `(232, 254)`,
/// which P2-TSC-11's surface terrain LOS check blocks, so the shooter stands on `(232, 254)`).
fn fr3_cells(site: &str) -> ((i64, i64), (i64, i64)) {
    if site == "urvara_port" {
        ((232, 254), (246, 254))
    } else {
        ((100, 126), (118, 126))
    }
}

/// The story's site record's pending launches (doc 40 cut FR.3; Q-40-24).
fn pending_launches(
    world: &TestWorld,
) -> TestResult<Vec<tacsim::surface::site_record::PendingLaunch>> {
    let h = world
        .world()
        .module_state::<tacsim::port::families::PortHandles>()
        .ok_or("port handles")?;
    Ok(world
        .engine()
        .action_state()
        .get(
            &h.families.sites,
            &tacsim::surface::site_record::SiteKey(mush_core::CanonicalId::new(story().site)?),
        )?
        .map(|record| record.pending.clone())
        .unwrap_or_default())
}

/// **Doc 40 cut FR.3 — reinforcement** (Q-38-25, Q-40-19, Q-40-20, Q-40-24; §4.4 steps 2 to 5,
/// the unlicensed half): two players fly one operation; the activation puts the first escort
/// down, and the second stays aboard the carrier on the pad. The first escort's fire order on a
/// bystander's hull opens the field. Then, through the production command paths:
/// - the organizer's `+sortie/launch` of the second escort goes down into the running field,
///   its pending row on the site record naming the hull and the carrier;
/// - a second launch inside the carrier's cycle is refused with the seconds left;
/// - `+sortie/cancel-launch` is the abort: the row goes and the cycle frees, so the launch
///   again is taken at once;
/// - the hull lands at the ramp on the IC clock, and the next field tick checks it out and
///   offers its join: it stands within the director's spread of the ramp at the next pulse, in
///   its operation's party, flying (its pilot's cockpit frame), on the live record.
async fn fr3_reinforcement() -> TestResult {
    use tacsim::detachment::sortie::Phase;
    let store = InMemoryStore::new();
    let (mut rig, units, pilots, _) = two_pilot_fixture_launching(&store, 1).await?;
    let (first, second) = (units[0], units[1]);
    let (at, aimed) = fr3_cells(story().site);
    // The first escort rebuilt as an armed design (a staff hand, as the open-ground ENGAGE gate
    // does: no armed rig is leased).
    ordinary(&mut rig.world, GOD, &format!("@unit/remove #{}", first.0))?;
    ordinary(
        &mut rig.world,
        GOD,
        &format!("@unit/create #{}=tacsim.unit.line_tank", first.0),
    )?;
    staff_place_on_ahuna(&mut rig.world, first, at)?;
    let bystander = bystander_at(&mut rig.world, "tacsim.unit.line_tank", aimed)?;
    persist_legacy(&mut rig.world, &store).await?;
    let mut rx = rig
        .world
        .world()
        .module_state::<tacsim::arena_bridge::ArenaRegistry>()
        .map(|registry| registry.tasks().clone())
        .and_then(|tasks| tasks.take_egress())
        .ok_or("the registry's egress")?;

    // The first shot opens the field; the second escort is still aboard, with no flight.
    commit(&mut rig.world, &store, pilots[0], "+field/fire E").await?;
    let live = until_hosted(&mut rig.world, &store, &mut rx).await?;
    assert!(live.party_of(first).is_some() && live.party_of(bystander).is_some());
    assert!(
        live.party_of(second).is_none(),
        "the second escort is aboard"
    );
    assert!(flight(&rig.world, second, 1).is_err(), "and has no flight");

    // (1) The launch into the running field is accepted, its pending row on the record.
    commit(
        &mut rig.world,
        &store,
        rig.organizer,
        "+sortie/launch 1:1=2",
    )
    .await?;
    let pending = pending_launches(&rig.world)?;
    assert!(
        pending
            .iter()
            .any(|row| row.hull == second && row.carrier == rig.carrier),
        "the launch's pending row: {pending:?}"
    );
    assert_eq!(flight(&rig.world, second, 1)?.phase, Phase::Departing);

    // (2) A second launch inside the cycle is refused with the seconds left.
    let again = commit(
        &mut rig.world,
        &store,
        rig.organizer,
        "+sortie/launch 1:1=2",
    )
    .await;
    assert!(
        again.as_ref().is_err_and(|error| {
            let error = error.to_string();
            error.contains("puts one hull down into it a cycle") && error.contains(" s.")
        }),
        "a launch inside the cycle is refused: {:?}",
        again.map_err(|error| error.to_string())
    );

    // (3) The abort: the row goes, the cycle frees, the launch again is taken.
    commit(
        &mut rig.world,
        &store,
        rig.organizer,
        "+sortie/cancel-launch 1:1=2",
    )
    .await?;
    assert_eq!(flight(&rig.world, second, 1)?.phase, Phase::Cancelled);
    assert!(
        !pending_launches(&rig.world)?
            .iter()
            .any(|row| row.hull == second),
        "the abort drops the row"
    );
    commit(
        &mut rig.world,
        &store,
        rig.organizer,
        "+sortie/launch 1:1=2",
    )
    .await?;
    assert!(
        pending_launches(&rig.world)?
            .iter()
            .any(|row| row.hull == second)
    );

    // (4) The landing at the ramp, then the field tick's join within the director's spread.
    let site = mush_core::CanonicalId::new(story().site)?;
    let mut joined = None;
    for _ in 0..120 {
        field_second(&mut rig.world, &store, &mut rx).await?;
        if let Some(frame) = arena_frame(&rig.world, pilots[1])
            && frame.unit == second
        {
            joined = Some(frame);
            break;
        }
    }
    let frame = joined.ok_or_else(|| {
        format!(
            "the second escort never flew in the field: flight {:?}, live party {:?}, deployed {}, at {:?}",
            flight(&rig.world, second, 2).map(|f| f.phase),
            tacsim::field::live_on(rig.world.world(), &site).map(|live| live.party_of(second)),
            mush_sim::deployed::is_deployed(rig.world.world(), second),
            mush_sim::pose_of(rig.world.world(), second),
        )
    })?;
    assert_eq!(flight(&rig.world, second, 2)?.phase, Phase::Field);
    let live = tacsim::field::live_on(rig.world.world(), &site).ok_or("the field runs")?;
    assert_eq!(
        live.party_of(second),
        live.party_of(first),
        "the reinforcement fights in its operation's party"
    );
    assert_eq!(Some(frame.party), live.party_of(second));
    assert!(mush_sim::deployed::is_deployed(rig.world.world(), second));
    let landed = flight(&rig.world, second, 2)?.ramp;
    let ramp = tacsim::surface::excursion::site_cell(landed.x_cm, landed.y_cm);
    let ramp = [ramp.0, ramp.1];
    let (x, y) = frame.cell.ok_or("the reinforcement's cell")?;
    let spread = i64::from(tacsim::field::raiders::LAUNCH_SPREAD_CELLS);
    assert!(
        (i64::from(x) - ramp[0]).abs() <= spread && (i64::from(y) - ramp[1]).abs() <= spread,
        "it stands within the spread of the ramp {ramp:?}: ({x}, {y})"
    );
    Ok(())
}

/// [`fr3_reinforcement`] on Ahuna Flank, 256 a side.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn fr3_a_second_escort_launches_into_the_running_field_on_ahuna() -> TestResult {
    STORY
        .scope(
            Story {
                site: "ahuna_port",
                cap: None,
                cycle_s: None,
            },
            fr3_reinforcement(),
        )
        .await
}

/// [`fr3_reinforcement`] on Urvara Reach, 512 a side.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn fr3_a_second_escort_launches_into_the_running_field_on_urvara() -> TestResult {
    STORY
        .scope(
            Story {
                site: "urvara_port",
                cap: None,
                cycle_s: None,
            },
            fr3_reinforcement(),
        )
        .await
}

/// **Doc 40 cut FR.3 — the one count** (Q-40-24): with `[tacsim.field].max_units` at two and
/// only the carrier on the ground, slot 1's launch is accepted and its pending row holds the
/// second place while it is still aboard; slot 2's launch a moment later is refused at its
/// prepare with CF.2's cap line, though the ground holds one. Before the row, both went down.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn fr3_the_pending_row_counts_a_launch_still_aboard() -> TestResult {
    STORY
        .scope(
            Story {
                site: "ahuna_port",
                cap: Some(2),
                cycle_s: None,
            },
            async {
                use tacsim::detachment::sortie::Phase;
                let store = InMemoryStore::new();
                let (mut rig, units, _, _) = two_pilot_fixture_launching(&store, 0).await?;
                commit(
                    &mut rig.world,
                    &store,
                    rig.organizer,
                    "+sortie/launch 1:1=1",
                )
                .await?;
                assert_eq!(flight(&rig.world, units[0], 1)?.phase, Phase::Departing);
                let refused = commit(
                    &mut rig.world,
                    &store,
                    rig.organizer,
                    "+sortie/launch 1:1=2",
                )
                .await;
                assert!(
                    refused
                        .as_ref()
                        .is_err_and(|error| error.to_string().contains("rigs out already")),
                    "the second launch is refused by the pending row: {:?}",
                    refused.map_err(|error| error.to_string())
                );
                assert!(flight(&rig.world, units[1], 1).is_err(), "no second flight");
                Ok(())
            },
        )
        .await
}

/// **Doc 40, the ramp exit's boarding window, the DT path** (the owner's ruling, 2026-11-04,
/// "back in the field": a recovery counts only once the hull is aboard). Two players fly one
/// operation on Ahuna Flank; the leader's mark at a bystander opens a field, and the organizer's
/// `+sortie/recover` takes the leader's unit out at the carrier's ramp. Before it is aboard, its
/// carrier is gone from the site (a staff hand takes it off the ground, standing in for a carrier
/// lost; this rig has no hostile that could wreck it). The unit goes back into the field where it
/// stands, its pilot still flying it, its flight back on the site and nothing in the bay.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
#[allow(clippy::too_many_lines)]
async fn ic_field_a_dt_recover_whose_carrier_is_lost_keeps_the_unit_in_the_field() -> TestResult {
    use tacsim::detachment::sortie::Phase;
    let store = InMemoryStore::new();
    let (mut rig, units, pilots, leader) = two_pilot_fixture(&store).await?;
    let at = |who: ObjId| pilots.iter().position(|p| *p == who).ok_or("a pilot");
    let (led_unit, other) = (units[at(leader)?], units[1 - at(leader)?]);
    let slot = at(leader)? + 1;
    // The leader's unit stays at the ramp it launched to; the other stands clear, and the
    // bystander east of the ramp.
    let ramp = flight(&rig.world, led_unit, 1)?.ramp;
    let ramp = (ramp.x_cm.div_euclid(1_000), ramp.y_cm.div_euclid(1_000));
    staff_place_on_ahuna(&mut rig.world, other, (100, 126))?;
    let bystander = bystander_at(
        &mut rig.world,
        "tacsim.unit.tv_prospector",
        (ramp.0 + 6, ramp.1),
    )?;
    persist_legacy(&mut rig.world, &store).await?;
    let mut rx = rig
        .world
        .world()
        .module_state::<tacsim::arena_bridge::ArenaRegistry>()
        .map(|registry| registry.tasks().clone())
        .and_then(|tasks| tasks.take_egress())
        .ok_or("the registry's egress")?;
    commit(&mut rig.world, &store, leader, "+field/mark E=hostile").await?;
    let live = until_hosted(&mut rig.world, &store, &mut rx).await?;
    assert!(live.party_of(led_unit).is_some() && live.party_of(bystander).is_some());

    // The recover at the ramp: the kernel lets the unit go.
    let asked = text(
        &mut rig.world,
        rig.organizer,
        &format!("+sortie/recover 1:1={slot}"),
    );
    assert!(asked.contains("makes for the ramp"), "{asked}");
    let mut out = false;
    for _ in 0..60 {
        if tacsim::field::field_of_unit(rig.world.world(), led_unit).is_none() {
            out = true;
            break;
        }
        field_second(&mut rig.world, &store, &mut rx).await?;
    }
    assert!(out, "the unit is let go at the ramp");

    // Before it is aboard, its carrier is gone from the site.
    {
        let mut sink = mush_core::Outbox::new();
        let engine = rig.world.engine_mut();
        let mut ctx = mush_core::Ctx {
            w: &mut engine.world,
            actor: GOD,
            switches: mush_core::SwitchSet::default(),
            args: mush_core::ParsedArgs::default(),
            out: &mut sink,
            reg: &engine.registry,
            module: Some(smol_str::SmolStr::new(tacsim::NS)),
            typed_state: mush_core::ModuleActionState::unavailable(),
        };
        // P2-MOD-5: Transition::Unplace refuses units still marked deployed in
        // a live field; clear the carrier's deployment mark first to simulate
        // it leaving custody before unplacing it from the site.
        mush_sim::deployed::clear(ctx.w, rig.carrier);
        mush_sim::unplace(&mut ctx, rig.carrier, "test: the carrier is gone")?;
    }
    let flies = |world: &TestWorld| {
        world
            .world()
            .module_state::<tacsim::arena_bridge::ArenaRegistry>()
            .is_some_and(|registry| {
                registry
                    .tasks()
                    .live_ids()
                    .into_iter()
                    .any(|task| registry.pilots_of(task).contains(&leader))
            })
    };
    let mut back = false;
    for _ in 0..60 {
        field_second(&mut rig.world, &store, &mut rx).await?;
        if tacsim::field::field_of_unit(rig.world.world(), led_unit).is_some() && flies(&rig.world)
        {
            back = true;
            break;
        }
    }
    assert!(
        back,
        "the unit is back in the field, its pilot's: held {}, flies {}, phase {:?}",
        tacsim::field::field_of_unit(rig.world.world(), led_unit).is_some(),
        flies(&rig.world),
        flight(&rig.world, led_unit, 1)?.phase
    );
    // Past the recover's due instant, the flight is on the site and nothing boarded.
    for _ in 0..8 {
        pulse(&mut rig.world, &store, 60).await?;
        field_second(&mut rig.world, &store, &mut rx).await?;
    }
    assert_eq!(
        flight(&rig.world, led_unit, 1)?.phase,
        Phase::Field,
        "the flight is back on the site"
    );
    assert!(
        !tacsim::surface::tow::in_bay_of(rig.world.world(), led_unit, rig.carrier),
        "nothing boarded"
    );
    Ok(())
}

/// **The 38b review's F-08: a carrier's first launch into a running field** (doc 40 cut FR.3 ×
/// FR.1). Two players fly one operation; neither flight is down when the field opens (the first
/// pilot's rig stands on the ground by staff hand, an armed design, and its fire on a bystander
/// opens the field), so the carrier on the pad is admitted as its commander's party of one. The
/// organizer's `+sortie/launch` of slot 2 then joins the running field. The launch is its own
/// carrier's Friend: its pilot's cockpit reads the carrier so. Before the fix the join re-keyed
/// the carrier as the launch's operation, so the friendship never reached the kernel.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
#[allow(clippy::too_many_lines)]
async fn ic_field_a_carriers_first_launch_into_a_running_field_is_its_friend() -> TestResult {
    use tacsim::arena::party::Relation;
    use tacsim::field::PartyKey;
    let store = InMemoryStore::new();
    let (mut rig, units, pilots, _) = two_pilot_fixture_launching(&store, 0).await?;
    let (first, second) = (units[0], units[1]);
    let (at, aimed) = fr3_cells(story().site);
    ordinary(&mut rig.world, GOD, &format!("@unit/remove #{}", first.0))?;
    ordinary(
        &mut rig.world,
        GOD,
        &format!("@unit/create #{}=tacsim.unit.line_tank", first.0),
    )?;
    staff_place_on_ahuna(&mut rig.world, first, at)?;
    let bystander = bystander_at(&mut rig.world, "tacsim.unit.line_tank", aimed)?;
    persist_legacy(&mut rig.world, &store).await?;
    let mut rx = rig
        .world
        .world()
        .module_state::<tacsim::arena_bridge::ArenaRegistry>()
        .map(|registry| registry.tasks().clone())
        .and_then(|tasks| tasks.take_egress())
        .ok_or("the registry's egress")?;
    commit(&mut rig.world, &store, pilots[0], "+field/fire E").await?;
    let live = until_hosted(&mut rig.world, &store, &mut rx).await?;
    assert!(live.party_of(bystander).is_some());
    let carrier_party = live
        .party_of(rig.carrier)
        .ok_or("the carrier is in the field")?;
    assert!(
        live.parties.iter().any(|party| party.party == carrier_party
            && party.key == PartyKey::Unit { unit: rig.carrier }),
        "the carrier is admitted as its commander's party of one: {:?}",
        live.parties
    );

    // The first launch of the carrier's own operation into the running field.
    commit(
        &mut rig.world,
        &store,
        rig.organizer,
        "+sortie/launch 1:1=2",
    )
    .await?;
    let site = mush_core::CanonicalId::new(story().site)?;
    let mut read = None;
    let mut carrier_cell = None;
    for _ in 0..160 {
        field_second(&mut rig.world, &store, &mut rx).await?;
        // Where the field stands the carrier (its pad pose on the field's ground).
        carrier_cell = tacsim::surface::tow::field_stand(rig.world.world(), &site, rig.carrier)
            .map(|(cell, _)| cell);
        if let Some(carrier_cell) = carrier_cell
            && let Some(frame) = arena_frame(&rig.world, pilots[1])
            && frame.unit == second
            && let Some(contact) = frame.contacts.iter().find(|contact| {
                contact.cell.is_some_and(|(x, y)| {
                    (i64::from(x) - carrier_cell.0).abs() <= 2
                        && (i64::from(y) - carrier_cell.1).abs() <= 2
                }) && contact.relation != Relation::Unknown
            })
        {
            read = Some(contact.relation);
            if contact.relation == Relation::Friend {
                break;
            }
        }
    }
    let live = tacsim::field::live_on(rig.world.world(), &site).ok_or("the field runs")?;
    assert_eq!(
        live.party_of(rig.carrier),
        Some(carrier_party),
        "the carrier keeps its party"
    );
    assert_ne!(live.party_of(second), Some(carrier_party));
    assert_eq!(
        read,
        Some(Relation::Friend),
        "the launch reads its own carrier as a Friend; parties {:?}; carrier at {carrier_cell:?}; frame {:?}",
        live.parties,
        arena_frame(&rig.world, pilots[1]).map(|frame| (
            frame.unit,
            frame
                .contacts
                .iter()
                .map(|c| (c.cell, c.relation))
                .collect::<Vec<_>>()
        ))
    );
    Ok(())
}
