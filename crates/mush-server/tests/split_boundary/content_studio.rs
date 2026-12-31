//! End-to-end split-boundary and persistence tests for the Staff Content Studio
//! (`InvokeRequest::ContentStudio`: `Catalog` → `Read` → `Assist` → `Check` → `Publish`
//! with `relocate_npcs`, doc 34 cut CS.5c).

use std::path::{Path, PathBuf};
use std::sync::Arc;
use std::time::Duration;

use mush_config::config::Config;
use mush_core::{Audience, CanonicalId, Effects, GOD, Inbound, Outbox};
use mush_ipc::{
    FrameReader, GatewayInput, GatewayRequest, GatewayRequestDisposition, IPC_MIN_PROTO,
    IPC_VERSION, SendTarget, ToGateway, ToServer, WireInbound, write_frame,
};
use mush_proto::{
    ContentStudioRequest, ContentStudioResponse, InvokeRequest, InvokeResult, MindResponse,
    OutputEvent,
};
use mush_server::{boot, persist, quarantine::QuarantineSpool};
use mush_store::{InMemoryStore, ObjectStore};
use mush_testkit::TestWorld;
use serde_json::{Value, json};

fn scratch_dir(tag: &str) -> PathBuf {
    static NEXT_DIR: std::sync::atomic::AtomicU64 = std::sync::atomic::AtomicU64::new(0);
    let dir = std::env::temp_dir().join(format!(
        "rustmush-content-studio-{tag}-{}-{}-{}",
        std::process::id(),
        NEXT_DIR.fetch_add(1, std::sync::atomic::Ordering::Relaxed),
        std::time::SystemTime::now()
            .duration_since(std::time::UNIX_EPOCH)
            .map_or(0, |d| d.as_nanos())
    ));
    let _ = std::fs::remove_dir_all(&dir);
    std::fs::create_dir_all(&dir).expect("scratch dir");
    dir
}

fn test_config(tag: &str) -> Config {
    let mut cfg = Config::default();
    cfg.store.store = "memory".to_owned();
    cfg.server.data_dir = scratch_dir(tag);
    cfg.server.help_dir = Path::new(env!("CARGO_MANIFEST_DIR")).join("../../docs/help");
    cfg.ssh.listen = "127.0.0.1:0".to_owned();
    cfg.ipc.listen = "127.0.0.1:0".to_owned();
    cfg.tacsim.enabled = true;
    cfg.tacsim.geology.key_dir = Some(cfg.server.data_dir.join("geology-keys"));
    cfg
}

async fn boot_ipc_server(tag: &'static str) -> (mush_ipc::IpcEndpoint, PathBuf) {
    let (bound, bound_rx) = tokio::sync::oneshot::channel();
    let store: Arc<dyn ObjectStore> = Arc::new(InMemoryStore::new());
    let config = test_config(tag);
    let data_dir = config.server.data_dir.clone();
    std::thread::spawn(move || {
        let runtime = tokio::runtime::Builder::new_multi_thread()
            .enable_all()
            .build()
            .expect("server runtime");
        runtime
            .block_on(mush_server::serve_with_store(
                config,
                Some(bound),
                Some(store),
            ))
            .expect("server exits cleanly");
    });
    let endpoint = tokio::time::timeout(Duration::from_secs(60), bound_rx)
        .await
        .expect("server bind timed out")
        .expect("server returned bound endpoint");
    (endpoint, data_dir)
}

/// Ask the content studio over the split boundary, and ask again while the
/// server answers that the world is busy.
///
/// The server refuses a request that has waited 250 ms behind a commit
/// (`COMMAND_DEFER_MS`), with the code `unavailable` and one of the busy
/// sentences, and never runs it. The first request of a story arrives while
/// the boot's own commit is still being written, so on a loaded box that is
/// its answer (`docs/flaky-tests.md` row 34). Any other answer that is not the
/// content studio's fails here with its words.
async fn invoke_over_ipc(
    frames: &mut FrameReader<mush_ipc::BoxRead>,
    writer: &mut mush_ipc::BoxWrite,
    conn: u64,
    id: u64,
    req: ContentStudioRequest,
) -> ContentStudioResponse {
    let mut tries = 0;
    mush_storykit::wait_for(
        mush_storykit::STEP_UNLOADED,
        "the content studio's answer",
        async || {
            // Each try is a request of its own, so it needs an id of its own.
            let id = id * 1_000 + tries;
            tries += 1;
            match invoke_once(frames, writer, conn, id, req.clone()).await {
                InvokeResult::ContentStudio(resp) => Ok(resp),
                InvokeResult::Mind(MindResponse::Error { code, message })
                    if code == "unavailable" && mush_storykit::is_busy(&message) =>
                {
                    Err(message.to_string())
                }
                other => panic!("the content studio was not answered: {other:?}"),
            }
        },
    )
    .await
}

/// Send one invoke and read its result, claiming the request's release on the
/// way as a gateway does.
async fn invoke_once(
    frames: &mut FrameReader<mush_ipc::BoxRead>,
    writer: &mut mush_ipc::BoxWrite,
    conn: u64,
    id: u64,
    req: ContentStudioRequest,
) -> InvokeResult {
    let gw_req = GatewayRequest::new(
        77,
        id,
        GatewayInput::Invoke {
            conn,
            actor: GOD,
            id,
            request: InvokeRequest::ContentStudio(req),
        },
    );
    let uid = gw_req.uid;
    write_frame(writer, &ToServer::Input(gw_req))
        .await
        .expect("write Input(GatewayRequest::Invoke) frame");

    loop {
        let frame = frames
            .read::<ToGateway>()
            .await
            .expect("ipc frame")
            .expect("ipc link open");
        match frame {
            ToGateway::RequestDisposition {
                request,
                disposition: GatewayRequestDisposition::LegacyClaimed,
            } if request == uid => {
                write_frame(writer, &ToServer::GatewayReleased { request: uid })
                    .await
                    .expect("write GatewayReleased frame");
            }
            ToGateway::Deliver { target, event } if target == SendTarget::Conn(conn) => {
                if let OutputEvent::InvokeResult {
                    id: reply_id,
                    result,
                } = event
                    && reply_id == id
                {
                    return result;
                }
            }
            _ => {}
        }
    }
}

fn step_inbound(tw: &mut TestWorld, inbound: Inbound) -> Vec<(Audience, OutputEvent)> {
    let mut out = Outbox::new();
    let mut fx = Effects::new();
    tw.engine_mut().step(inbound, &mut out, &mut fx);
    out.take()
}

#[tokio::test]
async fn content_studio_ipc_roundtrip_over_split_gateway_link() {
    let (endpoint, data_dir) = boot_ipc_server("ipc-roundtrip").await;
    let (reader, mut writer) = mush_ipc::connect(&endpoint).await.expect("connect");
    let mut frames = FrameReader::new(reader);

    assert!(matches!(
        frames.read::<ToGateway>().await.unwrap().unwrap(),
        ToGateway::Hello { .. }
    ));
    write_frame(
        &mut writer,
        &ToServer::Hello {
            proto: IPC_VERSION,
            min_proto: IPC_MIN_PROTO,
        },
    )
    .await
    .unwrap();

    let conn = 77_u64;
    write_frame(
        &mut writer,
        &ToServer::Inbound(WireInbound::ConnUp {
            conn,
            actor: GOD,
            caps_structured: true,
            from_linkdead: false,
        }),
    )
    .await
    .unwrap();

    // 1. Catalog over the split IPC boundary
    let catalog_resp = invoke_over_ipc(
        &mut frames,
        &mut writer,
        conn,
        1,
        ContentStudioRequest::Catalog {},
    )
    .await;
    let ContentStudioResponse::Catalog { catalog } = catalog_resp else {
        panic!("expected Catalog response, got {catalog_resp:?}");
    };
    let ports = catalog["ports"].as_array().expect("ports array");
    let npcs = catalog["npcs"].as_array().expect("npcs array");
    let goods = catalog["goods"].as_array().expect("goods array");
    // Doc 32 cut S.1: twelve with Urvara Reach.
    // At least as many of each as when this was written: a set of the studio may add to them (Q-53-25).
    assert!(
        ports.len() >= 13,
        "expected 13 real corridor ports (doc 50 cut OP.1: Isidis)"
    );
    assert!(
        npcs.len() >= 60,
        "expected 60 total seeded NPCs (doc 50 cut OP.1: Isidis's two; guided onboarding: Maren Halvorsen)"
    );
    // Doc 36 cut GC.7: sixteen with the four munitions goods; doc 39 cut IN.1: twenty-nine
    // with the thirteen parts; doc 39 cut IN.9: thirty-four with the five hull kits; doc 41 cut
    // RS.6a: thirty-six with Tycho's two.
    // Doc 39 cut IN.9b: forty-five with the nine templated designs' kits; doc 47 unit CO.10b:
    // forty-six with the wrecker's; doc 48 unit PL.7: forty-nine with the three core modules.
    // Doc 48 unit PL.3: the three space munitions rows. Doc 48 unit PL.2b: the relay blank.
    assert!(goods.len() >= 53, "expected 53 goods from goods.json");

    // 2. Read tacsim.crew.ceres over the split IPC boundary
    let read_resp = invoke_over_ipc(
        &mut frames,
        &mut writer,
        conn,
        2,
        ContentStudioRequest::Read {
            id: "tacsim.crew.ceres".to_string(),
        },
    )
    .await;
    let ContentStudioResponse::Document {
        id,
        latched_version,
        mut content,
        ..
    } = read_resp
    else {
        panic!("expected Document response, got {read_resp:?}");
    };
    assert_eq!(id, "tacsim.crew.ceres");
    let shipped = content["manifest"]["version"].as_u64().expect("a version");
    assert_eq!(latched_version.map(u64::from), Some(shipped));

    // 3. Assist over the split IPC boundary
    let assist_resp = invoke_over_ipc(
        &mut frames,
        &mut writer,
        conn,
        3,
        ContentStudioRequest::Assist {
            family: "npc".to_string(),
            scope: "speech_style".to_string(),
            brief: "Ceres dockside maintenance specialist".to_string(),
            context: json!({
                "port": "ceres_port"
            }),
        },
    )
    .await;
    let ContentStudioResponse::Assisted { patch, .. } = assist_resp else {
        panic!("expected Assisted response, got {assist_resp:?}");
    };
    let assisted_speech = patch["speech_style"]
        .as_str()
        .expect("assisted speech_style")
        .to_string();
    assert!(!assisted_speech.is_empty());

    // 4. Raise the version, relocate npc.ilya_mendes to room.c15_maintenance, and Check
    content["manifest"]["version"] = json!(shipped + 1);
    content["entries"]["npc.ilya_mendes"]["def"]["room"] = json!("room.c15_maintenance");
    content["entries"]["npc.ilya_mendes"]["def"]["profile"]["speech_style"] =
        Value::String(assisted_speech.clone());

    let check_resp = invoke_over_ipc(
        &mut frames,
        &mut writer,
        conn,
        4,
        ContentStudioRequest::Check {
            id: "tacsim.crew.ceres".to_string(),
            content,
            live_check: true,
        },
    )
    .await;
    let ContentStudioResponse::Checked {
        refusals,
        pack: Some(signed_doc),
        digest: Some(digest_hex),
        ..
    } = check_resp
    else {
        panic!("expected clean Checked response, got {check_resp:?}");
    };
    assert!(refusals.is_empty(), "unexpected refusals: {refusals:?}");
    assert_eq!(digest_hex.len(), 64);

    // 5. Publish with relocate_npcs over the split IPC boundary
    let pub_resp = invoke_over_ipc(
        &mut frames,
        &mut writer,
        conn,
        5,
        ContentStudioRequest::Publish {
            id: "tacsim.crew.ceres".to_string(),
            content: signed_doc,
            relocate_npcs: vec!["npc.ilya_mendes".to_string()],
        },
    )
    .await;
    let ContentStudioResponse::Published {
        version,
        refusals: pub_refusals,
        summary,
        ..
    } = pub_resp
    else {
        panic!("expected Published response, got {pub_resp:?}");
    };
    assert!(
        pub_refusals.is_empty(),
        "publish refusals: {pub_refusals:?}"
    );
    assert_eq!(u64::from(version), shipped + 1);
    assert!(
        summary.contains("1 relocated"),
        "expected summary to report NPC relocation, got: {summary}"
    );

    let _ = std::fs::remove_dir_all(&data_dir);
}

#[tokio::test]
async fn content_studio_publish_and_npc_relocation_survive_restart() {
    let cfg = test_config("restart-persistence");
    let data_dir = cfg.server.data_dir.clone();
    let store: Arc<dyn ObjectStore> = Arc::new(InMemoryStore::new());
    let spool = QuarantineSpool::open(cfg.server.data_dir.join("quarantine")).unwrap();

    let engine = boot::build_engine(&cfg, &store, &spool)
        .await
        .unwrap()
        .engine;
    let mut tw = TestWorld::from_engine(engine);
    let mut serial = 1_u64;

    // Flush initial boot state
    {
        let dirty = tw.world_mut().take_dirty();
        let mut batch = persist::batch_from_dirty(tw.world(), dirty, serial, true);
        batch.module_ops = tw.take_module_ops();
        store.write(batch).await.unwrap();
        serial += 1;
    }

    let conn = 99_u64;
    let _ = step_inbound(
        &mut tw,
        Inbound::ConnUp {
            conn,
            actor: GOD,
            caps_structured: true,
            from_linkdead: false,
        },
    );

    // Read tacsim.crew.ceres
    let events = step_inbound(
        &mut tw,
        Inbound::Invoke {
            conn,
            actor: GOD,
            id: 10,
            request: InvokeRequest::ContentStudio(ContentStudioRequest::Read {
                id: "tacsim.crew.ceres".to_string(),
            }),
        },
    );
    let mut doc = events
        .into_iter()
        .find_map(|(_, ev)| match ev {
            OutputEvent::InvokeResult {
                id: 10,
                result:
                    InvokeResult::ContentStudio(ContentStudioResponse::Document { content, .. }),
            } => Some(content),
            _ => None,
        })
        .expect("Read tacsim.crew.ceres");

    // The next version, with npc.ilya_mendes moved from room.c10_slack_line to room.c15_maintenance
    let next = doc["manifest"]["version"].as_u64().expect("a version") + 1;
    doc["manifest"]["version"] = json!(next);
    doc["entries"]["npc.ilya_mendes"]["def"]["room"] = json!("room.c15_maintenance");
    doc["entries"]["npc.ilya_mendes"]["def"]["profile"]["speech_style"] =
        json!("Short, clipped maintenance shorthand.");

    let pub_events = step_inbound(
        &mut tw,
        Inbound::Invoke {
            conn,
            actor: GOD,
            id: 11,
            request: InvokeRequest::ContentStudio(ContentStudioRequest::Publish {
                id: "tacsim.crew.ceres".to_string(),
                content: doc,
                relocate_npcs: vec!["npc.ilya_mendes".to_string()],
            }),
        },
    );
    let pub_summary = pub_events
        .into_iter()
        .find_map(|(_, ev)| match ev {
            OutputEvent::InvokeResult {
                id: 11,
                result:
                    InvokeResult::ContentStudio(ContentStudioResponse::Published {
                        version,
                        refusals,
                        summary,
                        ..
                    }),
            } => {
                assert!(refusals.is_empty(), "publish refusals: {refusals:?}");
                assert_eq!(u64::from(version), next);
                Some(summary)
            }
            _ => None,
        })
        .expect("Publish tacsim.crew.ceres");
    assert!(pub_summary.contains("1 relocated"), "{pub_summary}");

    // Flush to persistent store
    {
        let dirty = tw.world_mut().take_dirty();
        let mut batch = persist::batch_from_dirty(tw.world(), dirty, serial, true);
        batch.module_ops = tw.take_module_ops();
        store.write(batch).await.unwrap();
    }

    // Restart from store
    let restarted = boot::build_engine(&cfg, &store, &spool)
        .await
        .expect("restart build_engine")
        .engine;
    assert!(
        restarted.world.refused_namespace_writes().is_empty(),
        "{:?}",
        restarted.world.refused_namespace_writes()
    );

    let cs = restarted
        .world
        .module_state::<mush_content::ContentState>()
        .expect("ContentState");
    let crew_cid = CanonicalId::new("tacsim.crew.ceres").unwrap();
    let applied = cs.latches.applied(&crew_cid).expect("crew latch");
    assert_eq!(
        u64::from(applied.version()),
        next,
        "the latched version must survive restart without downgrade"
    );

    let ilya_cid = CanonicalId::new("npc.ilya_mendes").unwrap();
    let ilya_obj = applied
        .entries()
        .get(&ilya_cid)
        .and_then(mush_content::AppliedEntry::object)
        .expect("npc.ilya_mendes object");
    let ceres_cid = CanonicalId::new("neighborhood.ceres_freeport").unwrap();
    let maint_cid = CanonicalId::new("room.c15_maintenance").unwrap();
    let maint_room = cs
        .latches
        .applied(&ceres_cid)
        .and_then(|l| l.entries().get(&maint_cid))
        .and_then(mush_content::AppliedEntry::object)
        .expect("room.c15_maintenance object");

    assert_eq!(
        restarted.world.get(ilya_obj).unwrap().location,
        Some(maint_room),
        "relocated NPC room must survive restart"
    );

    let _ = std::fs::remove_dir_all(&data_dir);
}

/// A booted world with the whole corridor in it, and one staff connection to its studio.
struct Studio {
    tw: TestWorld,
    asked: u64,
    cfg: Config,
    store: Arc<dyn ObjectStore>,
    saves: u64,
}

impl Studio {
    const CONN: u64 = 98;

    async fn boot(tag: &str) -> Studio {
        let cfg = test_config(tag);
        let store: Arc<dyn ObjectStore> = Arc::new(InMemoryStore::new());
        let tw = Studio::load(&cfg, &store).await;
        Studio {
            tw,
            asked: 0,
            cfg,
            store,
            saves: 0,
        }
    }

    /// Save the world, and start the same build on what was saved.
    async fn restart(&mut self) {
        self.saves += 1;
        let dirty = self.tw.world_mut().take_dirty();
        let mut batch = persist::batch_from_dirty(self.tw.world(), dirty, self.saves, true);
        batch.module_ops = self.tw.take_module_ops();
        self.store.write(batch).await.unwrap();
        self.tw = Studio::load(&self.cfg, &self.store).await;
    }

    async fn load(cfg: &Config, store: &Arc<dyn ObjectStore>) -> TestWorld {
        let spool = QuarantineSpool::open(cfg.server.data_dir.join("quarantine")).unwrap();
        let booted = boot::build_engine(cfg, store, &spool).await.unwrap();
        let mut tw = TestWorld::from_engine(booted.engine);
        let _ = step_inbound(
            &mut tw,
            Inbound::ConnUp {
                conn: Self::CONN,
                actor: GOD,
                caps_structured: true,
                from_linkdead: false,
            },
        );
        tw
    }

    fn ask(&mut self, request: ContentStudioRequest) -> ContentStudioResponse {
        self.asked += 1;
        let asked = self.asked;
        step_inbound(
            &mut self.tw,
            Inbound::Invoke {
                conn: Self::CONN,
                actor: GOD,
                id: asked,
                request: InvokeRequest::ContentStudio(request),
            },
        )
        .into_iter()
        .find_map(|(_, event)| match event {
            OutputEvent::InvokeResult {
                id,
                result: InvokeResult::ContentStudio(answer),
            } if id == asked => Some(answer),
            _ => None,
        })
        .expect("the studio answers")
    }

    fn catalog(&mut self) -> Value {
        match self.ask(ContentStudioRequest::Catalog {}) {
            ContentStudioResponse::Catalog { catalog } => catalog,
            other => panic!("no catalog: {other:?}"),
        }
    }

    fn read(&mut self, id: &str) -> Value {
        match self.ask(ContentStudioRequest::Read { id: id.to_owned() }) {
            ContentStudioResponse::Document { content, .. } => content,
            other => panic!("{id} does not open: {other:?}"),
        }
    }

    /// The refusals, and the signed document.
    fn check(&mut self, id: &str, content: Value) -> (Vec<String>, Option<Value>) {
        match self.ask(ContentStudioRequest::Check {
            id: id.to_owned(),
            content,
            live_check: true,
        }) {
            ContentStudioResponse::Checked { refusals, pack, .. } => (refusals, pack),
            other => panic!("{id} was not checked: {other:?}"),
        }
    }

    /// The version, the refusals and the summary.
    fn publish(&mut self, id: &str, content: Value) -> (u32, Vec<String>, String) {
        match self.ask(ContentStudioRequest::Publish {
            id: id.to_owned(),
            content,
            relocate_npcs: Vec::new(),
        }) {
            ContentStudioResponse::Published {
                version,
                refusals,
                summary,
                ..
            } => (version, refusals, summary),
            other => panic!("{id} was not published: {other:?}"),
        }
    }

    fn content(&self) -> &mush_content::ContentState {
        self.tw
            .world()
            .module_state()
            .expect("the world content state")
    }

    fn tacsim(&self) -> &tacsim::TacsimStore {
        self.tw.world().module_state().expect("the tacsim store")
    }

    /// Check every document as it reads, and name each one that is refused or rewritten.
    fn check_every_document(&mut self) {
        // Two arenas ship with ground that this world has not applied, and say so until it has.
        for (arena, ground) in [
            ("tacsim.pack.mars_canyon", "tacsim.mars_canyon"),
            ("tacsim.pack.winter_valley", "tacsim.winter_valley"),
        ] {
            let shipped = self.read(arena);
            let (refusals, _) = self.check(arena, shipped);
            assert!(
                refusals
                    .iter()
                    .any(|line| line.contains(&format!("publish `{ground}` first"))),
                "{refusals:?}"
            );
            let shipped = self.read(ground);
            let (_, refusals, summary) = self.publish(ground, shipped);
            assert!(refusals.is_empty(), "{refusals:?}");
            assert!(summary.starts_with("Applied to the world: "), "{summary}");
        }
        let catalog = self.catalog();
        let ids: Vec<String> = catalog["packs"]
            .as_array()
            .expect("the packs")
            .iter()
            .map(|pack| pack["id"].as_str().expect("a pack id").to_owned())
            .collect();
        assert!(ids.len() > 140, "only {} documents", ids.len());
        let mut wrong = Vec::new();
        for id in &ids {
            let held = self.read(id);
            let (refusals, signed) = self.check(id, held.clone());
            if !refusals.is_empty() {
                wrong.push(format!("{id}: {refusals:?}"));
            } else if signed.map(unsigned) != Some(unsigned(held)) {
                wrong.push(format!("{id}: Check rewrote it"));
            }
        }
        assert!(wrong.is_empty(), "{}", wrong.join("\n"));
    }

    fn latched(&self, id: &str) -> Option<u32> {
        self.content()
            .latches
            .applied(&CanonicalId::new(id).unwrap())
            .map(mush_content::Applied::version)
    }

    /// Whether the running game carries `text`: in the name or on the attributes of a live object,
    /// or in the atlas's record of a place.
    fn the_game_says(&self, text: &str) -> bool {
        let atlas: &mush_atlas::AtlasState = self.tw.world().module_state().expect("the atlas");
        self.tw
            .world()
            .iter()
            .any(|object| serde_json::to_string(object).is_ok_and(|stored| stored.contains(text)))
            || format!("{:?}", atlas.records).contains(text)
    }
}

impl Drop for Studio {
    fn drop(&mut self) {
        let _ = std::fs::remove_dir_all(&self.cfg.server.data_dir);
    }
}

/// What a document says, without the digest that Check signs it with.
fn unsigned(mut doc: Value) -> Value {
    if let Some(manifest) = doc.get_mut("manifest").and_then(Value::as_object_mut) {
        manifest.remove("digest");
    }
    doc
}

/// Q-53-20: the server alone says that content is ready, so it must say so of everything it ships.
#[tokio::test]
async fn every_document_of_a_live_world_passes_check_unchanged() {
    let mut studio = Studio::boot("check-everything").await;
    studio.check_every_document();
}

/// The same for every person and quest that the clients' editors write back. Both clients are held to
/// `studio_presets/people.json`: the web test `studio-preset-goldens.test.ts` writes it, and Unity's
/// `TacSimStudioPresetGoldenTests` reads it. Each line of it replaces a value of the shipped pack.
/// What an editor writes for an unedited pack is the shipped text, which the test above checks.
#[tokio::test]
async fn an_edited_or_moved_person_or_quest_passes_check_unchanged() {
    let path = Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("../tacsim/tests/support/studio_presets/people.json");
    let golden: Value = serde_json::from_str(&std::fs::read_to_string(path).unwrap()).unwrap();
    let mut studio = Studio::boot("check-people").await;
    let mut wrong = Vec::new();
    let mut packs = 0;
    for case in golden["cases"].as_array().expect("the cases") {
        for file in case["files"].as_array().expect("the files") {
            packs += 1;
            let id = file["id"].as_str().expect("a pack id");
            let mut doc = studio.read(id);
            for add in file["adds"].as_array().expect("the edits") {
                let at = add["at"].as_str().expect("a pointer");
                *doc.pointer_mut(at).expect("the edited field") = add["value"].clone();
            }
            let (refusals, signed) = studio.check(id, doc.clone());
            if !refusals.is_empty() {
                wrong.push(format!("{} {id}: {refusals:?}", case["name"]));
            } else if signed.map(unsigned) != Some(unsigned(doc)) {
                wrong.push(format!("{} {id}: Check rewrote it", case["name"]));
            }
        }
    }
    assert!(packs > 15, "only {packs} packs");
    assert!(wrong.is_empty(), "{}", wrong.join("\n"));
}

/// The web opens an arena's file on the ground that the server sends, and exports the ground's draft with
/// that arena on it. A boot applies the ground of the Proving Ground only, so the shipped drafts answer for
/// the other two. The draft must name the version of the ground's pack, also when the arena on it was
/// edited in this world.
#[tokio::test]
async fn an_arenas_file_gets_its_ground_at_the_version_of_its_pack() {
    let mut studio = Studio::boot("arena-ground").await;
    let ground = |studio: &Studio, id: &str| {
        let draft = tacsim::ground::draft_from_world(studio.tw.world(), id);
        draft.unwrap_or_else(|why| panic!("{id}: {why}"))
    };
    for id in ["proving_ground", "winter_valley", "mars_canyon"] {
        assert_eq!(ground(&studio, id).id, id);
    }

    let arena = "tacsim.pack.proving_ground";
    let mut file = studio.read(arena);
    let spot = file
        .pointer_mut("/entries/tacsim.arena.proving_ground/def/key_spots/0/x")
        .expect("a key spot");
    let moved = spot.as_u64().unwrap() + 1;
    *spot = moved.into();
    let (_, refusals, _) = studio.publish(arena, file);
    assert!(refusals.is_empty(), "{refusals:?}");
    let draft = ground(&studio, "proving_ground");
    assert_eq!(u64::from(draft.key_spots[0].x), moved);
    assert_eq!(
        Some(draft.atlas_version),
        studio.latched("tacsim.proving_ground")
    );
    assert_eq!(draft.atlas_version, 3);
}

/// Q-53-22: a publish is a trial. After a restart only the build's text is loaded, and the world is
/// still at the raised version. The game reads the build's text, and the studio works on.
#[tokio::test]
async fn a_restart_after_a_trial_leaves_a_game_and_a_studio_that_work() {
    let mut studio = Studio::boot("trial-restart").await;
    let lane = "tacsim.lane.ceres_phobos";
    let station = "neighborhood.ceres_freeport";
    let shipped = studio.read(lane);
    let mut doc = shipped.clone();
    doc["entries"]["ceres_stickney"]["def"]["legs"][0]["hazard"] = json!(5);
    let (raised, refusals, _) = studio.publish(lane, doc);
    assert!(refusals.is_empty(), "{refusals:?}");
    let mut doc = studio.read(station);
    doc["entries"]["neighborhood"]["def"]["name"] = json!("A trial name");
    let (_, refusals, _) = studio.publish(station, doc);
    assert!(refusals.is_empty(), "{refusals:?}");

    studio.restart().await;
    assert_eq!(studio.latched(lane), Some(raised));
    assert_eq!(studio.read(lane), shipped);
    let pack = CanonicalId::new(lane).unwrap();
    let route = CanonicalId::new("ceres_stickney").unwrap();
    let read = studio.tacsim().applied_in(studio.tw.world(), &pack);
    assert_eq!(read, Some(raised - 1));
    assert!(
        studio
            .tacsim()
            .route_in_world(studio.tw.world(), &route)
            .is_some(),
        "no route is left"
    );
    studio.check_every_document();
    // The shipped text goes back into the world at a version of its own.
    let (version, refusals, summary) = studio.publish(lane, shipped);
    assert!(refusals.is_empty(), "{refusals:?}");
    assert!(summary.starts_with("Applied to the world: "), "{summary}");
    assert_eq!(version, raised + 1);
}

/// A trial that one person publishes stays out of the files of another: a pin names what the
/// repository holds, and only the live world reads it as the trial's version.
#[tokio::test]
async fn a_trial_does_not_move_a_pin_in_another_file() {
    let mut studio = Studio::boot("trial-pin").await;
    let station = "neighborhood.ceres_freeport";
    let shipped = studio.latched(station).unwrap();
    let mut doc = studio.read(station);
    doc["entries"]["neighborhood"]["def"]["name"] = json!("A trial name");
    let (version, refusals, _) = studio.publish(station, doc);
    assert!(refusals.is_empty(), "{refusals:?}");
    assert_eq!(version, shipped + 1);
    let catalog = studio.catalog();
    let listed = catalog["packs"]
        .as_array()
        .unwrap()
        .iter()
        .find(|pack| pack["id"] == station)
        .unwrap();
    assert_eq!(
        (&listed["version"], &listed["latched_version"]),
        (&json!(shipped), &json!(version))
    );

    let id = "tacsim.quests.survey_work";
    let mut doc = studio.read(id);
    let pins = doc["manifest"]["requires"].clone();
    assert!(
        pins.as_array()
            .unwrap()
            .contains(&json!({"id": station, "version": shipped})),
        "{pins}"
    );
    let quest = doc["entries"]
        .as_object_mut()
        .unwrap()
        .values_mut()
        .find(|entry| entry["kind"] == "quest")
        .unwrap();
    quest["def"]["title"] = json!("Another person's quest");
    let (refusals, signed) = studio.check(id, doc.clone());
    assert!(refusals.is_empty(), "{refusals:?}");
    assert_eq!(signed.expect("signed")["manifest"]["requires"], pins);
    let (_, refusals, summary) = studio.publish(id, doc);
    assert!(refusals.is_empty(), "{refusals:?}");
    assert!(summary.starts_with("Applied to the world: "), "{summary}");
    assert!(studio.the_game_says("Another person's quest"));
    assert_eq!(studio.read(id)["manifest"]["requires"], pins);
}

/// An author who typed on while a publish was under way still has the older version in the text.
#[tokio::test]
async fn text_at_an_older_version_is_published_above_the_live_one() {
    let mut studio = Studio::boot("older-text").await;
    let id = "tacsim.crew.ceres";
    let shipped = studio.latched(id).unwrap();
    let mut doc = studio.read(id);
    for (n, text) in ["The first text.", "The later text."]
        .into_iter()
        .enumerate()
    {
        doc["entries"]["npc.ilya_mendes"]["def"]["profile"]["persona"] = json!(text);
        let (version, refusals, summary) = studio.publish(id, doc.clone());
        assert!(refusals.is_empty(), "{refusals:?}");
        assert_eq!(version, shipped + 1 + u32::try_from(n).unwrap());
        assert!(summary.contains("check the document again"), "{summary}");
        assert!(studio.the_game_says(text));
    }
}

/// Text that changes after its trial is a second text, so Check gives it a version of its own. A world
/// that holds the trial would otherwise take the merged file for the text that it has.
#[tokio::test]
async fn check_raises_text_that_changed_after_its_trial() {
    let mut studio = Studio::boot("check-above-trial").await;
    let id = "tacsim.crew.ceres";
    let persona = "/entries/npc.ilya_mendes/def/profile/persona";
    let mut doc = studio.read(id);
    let shipped = doc["manifest"]["version"].as_u64().unwrap();
    let checked = |studio: &mut Studio, doc: &Value| {
        let (refusals, signed) = studio.check(id, doc.clone());
        assert!(refusals.is_empty(), "{refusals:?}");
        signed.expect("signed")
    };
    *doc.pointer_mut(persona).unwrap() = json!("The first text.");
    let signed = checked(&mut studio, &doc);
    assert_eq!(signed["manifest"]["version"], json!(shipped));
    let (_, refusals, _) = studio.publish(id, signed);
    assert!(refusals.is_empty(), "{refusals:?}");

    // The text of the trial itself keeps the trial's version.
    let mut doc = studio.read(id);
    let signed = checked(&mut studio, &doc);
    assert_eq!(signed["manifest"]["version"], json!(shipped + 1));
    *doc.pointer_mut(persona).unwrap() = json!("The second text.");
    let signed = checked(&mut studio, &doc);
    assert_eq!(signed["manifest"]["version"], json!(shipped + 2));
    // It now has a version of its own, so a second check and a publish leave it alone.
    assert_eq!(checked(&mut studio, &signed), signed);
    let (version, refusals, summary) = studio.publish(id, signed);
    assert!(refusals.is_empty(), "{refusals:?}");
    assert_eq!(u64::from(version), shipped + 2);
    assert!(!summary.contains("raised"), "{summary}");

    // A restart loads the build's text again, below the trial that the world still holds.
    studio.restart().await;
    let mut doc = studio.read(id);
    assert_eq!(doc["manifest"]["version"], json!(shipped));
    assert_eq!(checked(&mut studio, &doc), doc);
    *doc.pointer_mut(persona).unwrap() = json!("The text after the restart.");
    let signed = checked(&mut studio, &doc);
    assert_eq!(signed["manifest"]["version"], json!(shipped + 3));
}

/// A quest pack gives the quest service to the people that it names, and their own packs do not
/// author it. A new text of such a person leaves it with them.
#[tokio::test]
async fn a_published_person_keeps_the_quest_service() {
    let mut studio = Studio::boot("publish-giver").await;
    let services = |studio: &Studio| -> std::collections::BTreeMap<String, Vec<String>> {
        studio
            .tw
            .world()
            .iter()
            .filter_map(|person| {
                let profile = person.attrs.get(mush_npc::PROFILE_ATTR)?.as_json()?.clone();
                let profile: mush_npc::AgentProfile = serde_json::from_value(profile).ok()?;
                let mut all: Vec<String> = profile
                    .interfaces
                    .iter()
                    .chain(&profile.command_refs)
                    .map(ToString::to_string)
                    .collect();
                all.sort();
                Some((person.name.to_string(), all))
            })
            .collect()
    };
    let before = services(&studio);
    for id in ["tacsim.cast.ceres_freeport", "tacsim.cast.stickney_yards"] {
        let mut doc = studio.read(id);
        let mut gives = 0;
        for entry in doc["entries"].as_object_mut().unwrap().values_mut() {
            if entry["kind"] != "npc" {
                continue;
            }
            let authored = entry["def"]["profile"].to_string().contains("\"quest\"");
            let name = entry["def"]["name"].as_str().unwrap();
            if !authored && before[name].iter().any(|service| service == "quest") {
                gives += 1;
            }
            entry["def"]["profile"]["persona"] = json!("The studio changed this person.");
        }
        assert!(gives > 0, "{id} has nobody whom a quest pack names");
        let (_, refusals, summary) = studio.publish(id, doc);
        assert!(refusals.is_empty(), "{refusals:?}");
        assert!(summary.starts_with("Applied to the world: "), "{summary}");
    }
    assert_eq!(services(&studio), before);
}

/// Q-53-22: a world pack is applied to the world, and the running game then has it. The author left
/// each version alone, so each one is raised.
#[tokio::test]
async fn a_published_world_pack_is_in_the_running_game() {
    let mut studio = Studio::boot("publish-world").await;
    // One pack for each kind of world content, and the text of it that the game must then carry.
    let texts: [(&str, &[&str]); 7] = [
        (
            "neighborhood.isidis_concession",
            &["*neighborhood", "def", "name"],
        ),
        ("region.isidis_concession", &["*region", "def", "name"]),
        (
            "tacsim.cast.isidis_concession",
            &["*npc", "def", "profile", "persona"],
        ),
        ("tacsim.crew.ceres", &["*npc", "def", "profile", "persona"]),
        (
            "tacsim.passengers.ceres",
            &["*npc", "def", "profile", "persona"],
        ),
        (
            "tacsim.quests.port_connections",
            &["*quest", "def", "title"],
        ),
        ("neighborhood.ceres_freeport", &["*room", "def", "name"]),
    ];
    for (n, (id, path)) in texts.into_iter().enumerate() {
        let marker = format!("Studio marker {n}");
        assert!(!studio.the_game_says(&marker));
        let before = studio.latched(id).expect(id);
        let mut doc = studio.read(id);
        let entries = doc["entries"].as_object_mut().expect("entries");
        let entry = match path[0].strip_prefix('*') {
            Some(kind) => entries
                .iter()
                .find(|(_, entry)| entry["kind"] == kind)
                .map(|(key, _)| key.clone())
                .expect(kind),
            None => path[0].to_owned(),
        };
        let mut place = entries.get_mut(&entry).expect(id);
        for step in &path[1..] {
            place = place.get_mut(*step).expect(id);
        }
        *place = json!(marker);
        let (version, refusals, summary) = studio.publish(id, doc);
        assert!(refusals.is_empty(), "{id}: {refusals:?}");
        assert!(summary.starts_with("Applied to the world: "), "{summary}");
        assert_eq!(
            (version, studio.latched(id)),
            (before + 1, Some(before + 1))
        );
        assert!(studio.the_game_says(&marker), "{id} is not in the game");
    }

    // The relay star is standing machinery, so Check refuses a change to it, and only its prose moves.
    let id = "tacsim.relay.luna_ceres";
    let mut doc = studio.read(id);
    doc["brief"]["prose"] = json!("The studio changed this brief.");
    let before = studio.latched(id).expect(id);
    let (_, refusals, summary) = studio.publish(id, doc);
    assert!(refusals.is_empty(), "{refusals:?}");
    assert!(summary.starts_with("Applied to the world: "), "{summary}");
    assert_eq!(studio.latched(id), Some(before + 1));
    let mut doc = studio.read(id);
    doc["entries"]["network"]["def"]["nodes"]["ceres"]["label"] = json!("Another label");
    let (refusals, _) = studio.check(id, doc);
    assert!(
        refusals.iter().any(|line| line.contains("drift")),
        "{refusals:?}"
    );

    // A lore pool is read from the people's own store.
    let id = "tacsim.cast.stickney_yards";
    let mut doc = studio.read(id);
    let (tag, fact) = {
        let pool = doc["entries"]
            .as_object_mut()
            .and_then(|entries| entries.values_mut().find(|entry| entry["kind"] == "lore"))
            .expect("a lore pool");
        pool["def"]["entries"][0]["fact"] = json!("The studio changed this fact.");
        (
            pool["def"]["tag"].as_str().unwrap().to_owned(),
            "The studio changed this fact.",
        )
    };
    let (_, refusals, summary) = studio.publish(id, doc);
    assert!(refusals.is_empty(), "{refusals:?}");
    assert!(summary.starts_with("Applied to the world: "), "{summary}");
    let people: &mush_npc::NpcHostState = studio.tw.world().module_state().expect("the people");
    let pool = people.lore_pools.get(&tag).expect("the pool");
    assert_eq!(pool.entries[0].fact, fact);

    // B-226: an arena and the lane are read from the pack that the ruleset holds.
    let id = "tacsim.pack.proving_ground";
    let arena = CanonicalId::new("tacsim.arena.proving_ground").unwrap();
    let mut doc = studio.read(id);
    doc["entries"][arena.as_str()]["def"]["label"] = json!("The Studio Ground");
    let (_, refusals, summary) = studio.publish(id, doc);
    assert!(refusals.is_empty(), "{refusals:?}");
    assert!(summary.starts_with("Applied to the world: "), "{summary}");
    assert_eq!(
        studio.tacsim().definitions().arenas[&arena].label,
        "The Studio Ground"
    );

    let id = "tacsim.lane.ceres_phobos";
    let route = CanonicalId::new("ceres_stickney").unwrap();
    let mut doc = studio.read(id);
    doc["entries"][route.as_str()]["def"]["legs"][0]["hazard"] = json!(5);
    let (_, refusals, summary) = studio.publish(id, doc);
    assert!(refusals.is_empty(), "{refusals:?}");
    assert!(summary.starts_with("Applied to the world: "), "{summary}");
    let world = studio.tw.world();
    let live = studio
        .tacsim()
        .route_in_world(world, &route)
        .expect("the route");
    assert!(format!("{live:?}").contains("hazard: 5"), "{live:?}");
}

/// Q-53-22, B-226, B-447: the registry of definitions is frozen at boot, so a rules pack waits for
/// the next build and the running game keeps what it has.
#[tokio::test]
async fn a_published_rules_pack_or_table_waits_for_the_next_build() {
    let mut studio = Studio::boot("publish-rules").await;
    let definitions = |studio: &Studio| format!("{:?}", studio.tacsim().definitions());
    let running = definitions(&studio);
    // One pack for each kind of definition.
    for (id, entry) in [
        ("tacsim.pack.ap_30", "tacsim.ammunition.ap_30"),
        ("tacsim.pack.cores", "tacsim.core.doctrine"),
        ("tacsim.pack.governed_hardware", "core_integrate"),
        ("tacsim.industry.hulls", "biped_mk1"),
        ("tacsim.pack.plants", "tacsim.plant.light_mk1"),
        ("tacsim.pack.eccm_mk1", "tacsim.sensor.eccm_mk1"),
        ("tacsim.pack.space_fits", "tacsim.space_fit.dray"),
        ("tacsim.pack.space_mounts", "tacsim.space_mount.twin_tubes"),
        ("tacsim.pack.biped_mk1", "tacsim.unit.biped_mk1"),
        ("tacsim.pack.autocannon_30", "tacsim.weapon.autocannon_30"),
    ] {
        let pack = CanonicalId::new(id).unwrap();
        let mut doc = studio.read(id);
        let version = u32::try_from(doc["manifest"]["version"].as_u64().unwrap()).unwrap();
        let loaded = |studio: &Studio| {
            studio
                .tacsim()
                .pack(&pack, version)
                .map(|loaded| format!("{loaded:?}"))
        };
        let before = loaded(&studio);
        doc["entries"][entry]["def"]["label"] = json!("Studio marker");
        let (_, refusals, summary) = studio.publish(id, doc);
        assert!(refusals.is_empty(), "{id}: {refusals:?}");
        assert!(
            summary.starts_with("Stored for the next build: "),
            "{summary}"
        );
        assert!(
            loaded(&studio) == before,
            "{id} changed in the running game"
        );
        assert_eq!(
            studio.read(id)["entries"][entry]["def"]["label"],
            json!("Studio marker"),
            "{id} was not stored"
        );
    }
    assert!(definitions(&studio) == running, "a definition changed");

    // B-218: a table that the running game never reads again says so.
    let table = "field/raiders.json";
    let doc = studio.read(table);
    let (_, refusals, summary) = studio.publish(table, doc);
    assert!(refusals.is_empty(), "{refusals:?}");
    assert!(
        summary.starts_with("Stored for the next build: "),
        "{summary}"
    );
}

/// Q-53-20: what Publish cannot apply, Check refuses, and Publish then writes nothing.
#[tokio::test]
async fn check_refuses_what_publish_cannot_apply() {
    let mut studio = Studio::boot("check-refuses").await;
    let edits: [(&str, &str, Value, &str); 6] = [
        // B-015: a port is named by its venue, and `ceres_port` is an entry id.
        (
            "tacsim.crew.ceres",
            "/entries/crew.ilya_mendes/def/terms/port",
            json!("ceres_port"),
            "ceres_port",
        ),
        (
            "tacsim.passengers.ceres",
            "/entries/passenger.nadia/def/destination",
            json!("stickney_port"),
            "stickney_port",
        ),
        // B-017 and B-057: an arena that asks for a unit nobody ships.
        (
            "tacsim.pack.proving_ground",
            "/entries/tacsim.arena.proving_ground/def/tanks/0/unit",
            json!("tacsim.unit.walker_med"),
            "tacsim.unit.walker_med",
        ),
        (
            "tacsim.pack.proving_ground",
            "/entries/tacsim.arena.proving_ground/def/modes/0/mode",
            json!("hold_north"),
            "hold_north",
        ),
        // B-444: an exit to a room that is not there.
        (
            "neighborhood.isidis_concession",
            "*exit/def/to",
            json!("room.nowhere"),
            "room.nowhere",
        ),
        // B-057: a rules pack is judged together with every other one.
        (
            "tacsim.pack.autocannon_30",
            "/entries/tacsim.weapon.autocannon_30/def/ammunition",
            json!("tacsim.ammunition.nothing"),
            "tacsim.ammunition.nothing",
        ),
    ];
    let mut wrong = Vec::new();
    for (id, path, value, said) in edits {
        let mut doc = studio.read(id);
        let place = match path.strip_prefix("*exit") {
            Some(rest) => doc["entries"]
                .as_object_mut()
                .and_then(|entries| entries.values_mut().find(|entry| entry["kind"] == "exit"))
                .and_then(|exit| exit.pointer_mut(rest)),
            None => doc.pointer_mut(path),
        };
        *place.unwrap_or_else(|| panic!("{id} has no {path}")) = value;
        let latched = studio.latched(id);
        let shipped = studio.read(id);
        let (refusals, signed) = studio.check(id, doc.clone());
        if signed.is_some() || !refusals.iter().any(|line| line.contains(said)) {
            wrong.push(format!("{id} {path}: {refusals:?}"));
            continue;
        }
        let (_, refusals, summary) = studio.publish(id, doc);
        assert!(!refusals.is_empty(), "{id}");
        assert!(summary.starts_with("Refused: "), "{summary}");
        assert_eq!(studio.latched(id), latched);
        assert_eq!(studio.read(id), shipped, "{id} was written");
    }
    assert!(wrong.is_empty(), "{}", wrong.join("\n"));
}

/// B-443: a pin that is too old is raised to the version that the world holds.
#[tokio::test]
async fn check_raises_a_stale_pin() {
    let mut studio = Studio::boot("stale-pin").await;
    let id = "tacsim.quests.survey_work";
    let shipped = studio.read(id);
    let mut stale = shipped.clone();
    let pins = stale["manifest"]["requires"].as_array_mut().expect("pins");
    let old = pins
        .iter_mut()
        .find(|pin| pin["id"] == "tacsim.quests.first_steps")
        .expect("the pin on first_steps");
    assert_ne!(old["version"], json!(1));
    old["version"] = json!(1);
    let (refusals, signed) = studio.check(id, stale);
    assert!(refusals.is_empty(), "{refusals:?}");
    assert_eq!(
        signed.expect("signed")["manifest"]["requires"],
        shipped["manifest"]["requires"]
    );
}

/// B-227: a pack that only the studio holds is listed, under the folder that it belongs in.
#[tokio::test]
async fn a_new_pack_is_in_the_catalog_with_its_folder() {
    let mut studio = Studio::boot("new-pack").await;
    let mut doc = studio.read("tacsim.cast.isidis_concession");
    let id = "tacsim.cast.studio_newcomers";
    doc["manifest"]["id"] = json!(id);
    doc["manifest"]["version"] = json!(1);
    let entries = doc["entries"].as_object_mut().unwrap();
    entries.retain(|_, entry| entry["kind"] == "npc");
    // The world keeps people's names unique, so a name that is taken is refused before anything is
    // written.
    let (refusals, _) = studio.check(id, doc.clone());
    assert!(
        refusals.iter().any(|line| line.contains("already in use")),
        "{refusals:?}"
    );
    for (n, entry) in doc["entries"]
        .as_object_mut()
        .unwrap()
        .values_mut()
        .enumerate()
    {
        entry["def"]["name"] = json!(format!("Newcomer {n}"));
    }
    let (_, refusals, summary) = studio.publish(id, doc);
    assert!(refusals.is_empty(), "{refusals:?}");
    assert!(summary.starts_with("Applied to the world: "), "{summary}");
    let catalog = studio.catalog();
    let listed = catalog["packs"]
        .as_array()
        .unwrap()
        .iter()
        .find(|pack| pack["id"] == id)
        .expect("the new pack is listed");
    assert_eq!(listed["repo_path"], json!("cast/studio_newcomers.json"));
    // A pin on it must not pass for a pin on the repository's text.
    let live_only: Vec<&Value> = catalog["packs"]
        .as_array()
        .unwrap()
        .iter()
        .filter(|pack| pack["live_only"] == true)
        .map(|pack| &pack["id"])
        .collect();
    assert_eq!(live_only, [id]);
    let size = serde_json::to_string(&catalog).unwrap().len();
    assert!(size < 260_000, "the catalog is {size} bytes, near its cap");
}
