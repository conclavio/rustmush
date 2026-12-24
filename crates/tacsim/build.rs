//! Doc 53 unit CS.9 (Q-53-25): the lists of shipped packs are data. `content/shipped.json` names each
//! pack that the game loads, and this writes the lists into `$OUT_DIR/shipped.rs` with
//! the text of each file. So a new pack ships with one row of data and no change to the code.

use std::collections::BTreeMap;
use std::fmt::Write as _;
use std::path::{Path, PathBuf};

use serde_json::Value;

/// The constant that each list becomes, and whether its rows are named by pack id or by file.
const LISTS: [(&str, &str, bool); 7] = [
    ("stock", "SOURCES", false),
    ("fielded", "FIELDED_SOURCES", false),
    ("stations", "STATION_SOURCES", true),
    ("casts", "CAST_SOURCES", true),
    ("sites", "SITE_SOURCES", true),
    ("wide_sites", "WIDE_SITE_SOURCES", true),
    ("quests", "QUEST_SOURCES", true),
];

/// The packs whose version the code compares with that of a running world.
const VERSIONS: [(&str, &str); 3] = [
    ("hardware/governed_hardware.json", "HARDWARE_VERSION"),
    ("lane/ceres_phobos.json", "LANE_VERSION"),
    ("industry/recipes-v2.json", "INDUSTRY_RECIPES_VERSION"),
];

fn json(path: &Path) -> Value {
    let text = std::fs::read_to_string(path)
        .unwrap_or_else(|err| panic!("{} cannot be read: {err}", path.display()));
    serde_json::from_str(&text)
        .unwrap_or_else(|err| panic!("{} is not JSON: {err}", path.display()))
}

/// One file of a list, with the id of its pack and the ids that it requires.
struct Listed {
    file: String,
    id: String,
    requires: Vec<String>,
}

fn listed(content: &Path, file: &Value) -> Listed {
    let file = file.as_str().expect("a path").to_owned();
    let doc = json(&content.join(&file));
    let id = |value: &Value| value["id"].as_str().expect("a pack id").to_owned();
    let requires = doc["manifest"]["requires"].as_array().expect("requires");
    Listed {
        id: id(&doc["manifest"]),
        requires: requires.iter().map(id).collect(),
        file,
    }
}

/// The list as it is written, but with each pack behind the packs of the list that it requires: a new
/// pack joins the end, and an older one may require it.
fn in_load_order(mut waiting: Vec<Listed>) -> Vec<Listed> {
    let mut ordered = Vec::with_capacity(waiting.len());
    while !waiting.is_empty() {
        let next = waiting
            .iter()
            .position(|pack| {
                !waiting
                    .iter()
                    .any(|other| other.id != pack.id && pack.requires.contains(&other.id))
            })
            .expect("content/shipped.json lists packs that require each other");
        ordered.push(waiting.remove(next));
    }
    ordered
}

fn main() {
    let manifest = PathBuf::from(std::env::var("CARGO_MANIFEST_DIR").expect("cargo sets it"));
    let content = manifest.join("content");
    println!("cargo:rerun-if-changed=content");
    let shipped = json(&content.join("shipped.json"));
    let mut out = String::new();
    let lists = shipped["lists"].as_object().expect("the lists");
    for name in lists.keys() {
        assert!(
            LISTS.iter().any(|(known, _, _)| known == name),
            "content/shipped.json has a list `{name}` that nothing loads"
        );
    }
    let mut all = Vec::new();
    for (list, name, by_id) in LISTS {
        let files = lists[list].as_array().expect("a list of files");
        let packs = in_load_order(files.iter().map(|file| listed(&content, file)).collect());
        let _ = writeln!(
            out,
            "/// The list `{list}` of `content/shipped.json`, in load order.\npub const {name}: [(&str, &str); {}] = [",
            packs.len()
        );
        for pack in packs {
            let path = content.join(&pack.file);
            all.push((pack.id.clone(), path.clone()));
            let row = if by_id {
                pack.id
            } else {
                format!("tacsim/content/{}", pack.file)
            };
            let _ = writeln!(
                out,
                "    ({row:?}, include_str!({:?})),",
                path.display().to_string()
            );
        }
        let _ = writeln!(out, "];");
    }
    let _ = writeln!(
        out,
        "/// Each listed pack by its id.\npub const LISTED_PACKS: [(&str, &str); {}] = [",
        all.len()
    );
    for (id, path) in all {
        let _ = writeln!(
            out,
            "    ({id:?}, include_str!({:?})),",
            path.display().to_string()
        );
    }
    let _ = writeln!(out, "];");
    // An old version that is kept beside the new one has the same id.
    let mut files: BTreeMap<String, (u64, &String)> = BTreeMap::new();
    for (file, pin) in shipped["pins"].as_object().expect("the pins") {
        if pin["domain"].is_string() {
            continue;
        }
        let id = json(&content.join(file))["manifest"]["id"]
            .as_str()
            .expect("a pack id")
            .to_owned();
        let version = pin["version"].as_u64().expect("a version");
        if files.get(&id).is_none_or(|(newest, _)| version > *newest) {
            files.insert(id, (version, file));
        }
    }
    let _ = writeln!(
        out,
        "/// The file of each pinned pack, by its id.\npub const PACK_FILES: [(&str, &str); {}] = [",
        files.len()
    );
    for (id, (_, file)) in files {
        let _ = writeln!(out, "    ({id:?}, {file:?}),");
    }
    let _ = writeln!(out, "];");
    for (file, name) in VERSIONS {
        let version = shipped["pins"][file]["version"].as_u64().expect("a pin");
        let _ = writeln!(
            out,
            "/// The version that `content/{file}` ships at.\npub const {name}: u32 = {version};"
        );
    }
    let dest = PathBuf::from(std::env::var("OUT_DIR").expect("cargo sets it")).join("shipped.rs");
    std::fs::write(dest, out).expect("OUT_DIR is writable");
}
