//! The data file of a content folder: what the game ships, and under which digest
//! (doc 53, Q-53-25).
//!
//! `shipped.json` lists the packs that the game loads, and pins each pack file of its
//! folder to a version and a digest. A saved unit names the exact digests of its definitions, so
//! content that is signed again under its old version freezes every unit that uses it. The pins hold
//! that rule: [`Shipped::record`] refuses a digest that moves without its version, and
//! [`check_folder`] finds a file that its pin does not name.
//!
//! Three parts share this module: the program that turns a studio's set into a pull request writes
//! the pins, the tests check them, and the build of the game reads the lists.

use std::collections::BTreeMap;
use std::path::Path;

use mush_core::mechanics::DefinitionDigest;
use serde::{Deserialize, Serialize};
use serde_json::Value;

/// The name of the file, in the folder that it is about.
pub const SHIPPED_FILE: &str = "shipped.json";

/// The lists that a new pack can join without a change to the code, by the folder it is in.
const LIST_OF_FOLDER: [(&str, &str); 11] = [
    ("ammunition", "fielded"),
    ("cores", "fielded"),
    ("plants", "fielded"),
    ("sensors", "fielded"),
    ("space", "fielded"),
    ("units", "fielded"),
    ("weapons", "fielded"),
    ("atlas", "stations"),
    ("cast", "casts"),
    ("passengers", "quests"),
    ("quests", "quests"),
];

/// What the id of a pack of `atlas/` starts with when the list of the stations may hold it. The folder has the
/// grounds of the arenas too, and an arena names its ground in the code.
const STATION_IDS: [&str; 2] = ["neighborhood.", "region."];

/// The lists and the pins of one content folder. Paths are relative to it.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Shipped {
    /// The files that the game loads, by the name of the list. The build puts a pack behind those that it
    /// requires, and keeps this order otherwise.
    pub lists: BTreeMap<String, Vec<String>>,
    pub pins: BTreeMap<String, Pin>,
}

/// The version and the digest that one file ships under.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Pin {
    pub version: u64,
    pub digest: String,
    /// The digest domain of a document that is no pack, and so holds no digest of its own.
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub domain: Option<String>,
    /// The digests that the file shipped under before, the oldest first.
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub retired: Vec<RetiredPin>,
}

/// A digest that a file shipped under before. An old row may hold only the start of it.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct RetiredPin {
    pub version: u64,
    pub digest: String,
}

/// What [`Shipped::record`] did with a file.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Recorded {
    /// The pin names the file already.
    Unchanged,
    /// The pin moved to the new version.
    Moved,
    /// A new pack, which the game loads from the named list.
    Listed(&'static str),
    /// A new pack in a folder that no list covers: the game loads it only once the code names it.
    Unlisted,
    /// An old version that is kept beside the new one. It takes no pin.
    Kept,
    /// A document that is no pack and that no pin names. The game loads it only when the code names it.
    NoPack,
}

impl Shipped {
    /// # Errors
    ///
    /// Why the text is no such file.
    pub fn parse(text: &str) -> Result<Self, String> {
        serde_json::from_str(text).map_err(|err| format!("`{SHIPPED_FILE}` cannot be read: {err}"))
    }

    /// The text of the file: one line for each listed file and for each pin, so that one new version
    /// changes one line.
    ///
    /// # Errors
    ///
    /// Only when JSON cannot hold a value, which no parsed file has.
    pub fn to_text(&self) -> Result<String, serde_json::Error> {
        fn block(out: &mut String, indent: &str, rows: &[String]) {
            out.push_str(&rows.join(&format!(",\n{indent}  ")));
            out.push_str(&format!("\n{indent}"));
        }
        let mut lists = Vec::with_capacity(self.lists.len());
        for (name, paths) in &self.lists {
            let paths = paths
                .iter()
                .map(serde_json::to_string)
                .collect::<Result<Vec<_>, _>>()?;
            let mut row = format!("{}: [\n      ", serde_json::to_string(name)?);
            block(&mut row, "    ", &paths);
            row.push(']');
            lists.push(row);
        }
        let mut pins = Vec::with_capacity(self.pins.len());
        for (path, pin) in &self.pins {
            pins.push(format!(
                "{}: {}",
                serde_json::to_string(path)?,
                serde_json::to_string(pin)?
            ));
        }
        let mut out = "{\n  \"lists\": {\n    ".to_owned();
        block(&mut out, "  ", &lists);
        out.push_str("},\n  \"pins\": {\n    ");
        block(&mut out, "  ", &pins);
        out.push_str("}\n}\n");
        Ok(out)
    }

    /// Pin `path` to the version and the digest of `text`. A new pack also joins the list of its
    /// folder.
    ///
    /// # Errors
    ///
    /// When the content moved and its version did not go up, or when the text has no version.
    pub fn record(&mut self, path: &str, text: &str) -> Result<Recorded, String> {
        let Some(pin) = self.pins.get_mut(path) else {
            return self.record_new(path, text);
        };
        let (version, digest) = identity(text, pin.domain.as_deref())?;
        if digest == pin.digest && version == pin.version {
            return Ok(Recorded::Unchanged);
        }
        if version <= pin.version {
            return Err(format!(
                "its content moved and its version did not: it ships at version {}, and this text has version {version}. Raise the version above {} and sign with Check.",
                pin.version, pin.version
            ));
        }
        pin.retired.push(RetiredPin {
            version: std::mem::replace(&mut pin.version, version),
            digest: std::mem::replace(&mut pin.digest, digest),
        });
        Ok(Recorded::Moved)
    }

    fn record_new(&mut self, path: &str, text: &str) -> Result<Recorded, String> {
        if !is_pack(text) {
            return Ok(Recorded::NoPack);
        }
        let (version, digest) = identity(text, None)?;
        if self.shipped_before(path, version, &digest) {
            return Ok(Recorded::Kept);
        }
        self.pins.insert(
            path.to_owned(),
            Pin {
                version,
                digest,
                domain: None,
                retired: Vec::new(),
            },
        );
        let folder = path.split('/').next().unwrap_or_default();
        let ground = folder == "atlas"
            && !pack_id(text)
                .is_some_and(|id| STATION_IDS.iter().any(|start| id.starts_with(start)));
        let Some((_, list)) = LIST_OF_FOLDER
            .iter()
            .find(|(name, _)| *name == folder && !ground)
        else {
            return Ok(Recorded::Unlisted);
        };
        self.lists
            .entry((*list).to_owned())
            .or_default()
            .push(path.to_owned());
        Ok(Recorded::Listed(list))
    }

    /// Whether `path` is an old version that is kept beside the pack: it has the name that the studio gives
    /// to one, such as `units/x-v3.json`, and the pinned file `units/x.json` ships or shipped with this
    /// version and digest. The name alone does not say it, since an author may call a new pack `x_v1`.
    fn shipped_before(&self, path: &str, version: u64, digest: &str) -> bool {
        [format!("-v{version}.json"), format!("_v{version}.json")]
            .iter()
            .filter_map(|end| path.strip_suffix(end.as_str()))
            .filter_map(|stem| self.pins.get(&format!("{stem}.json")))
            .any(|pin| {
                (pin.version == version && pin.digest == digest)
                    || pin
                        .retired
                        .iter()
                        .any(|was| was.version == version && digest.starts_with(&was.digest))
            })
    }

    /// Whether `text` at `path` is an old version that is kept beside the pack, as [`Recorded::Kept`] says.
    pub fn is_kept(&self, path: &str, text: &str) -> bool {
        !self.pins.contains_key(path)
            && identity(text, None)
                .is_ok_and(|(version, digest)| self.shipped_before(path, version, &digest))
    }

    /// What is wrong with the file at `path`, whose text is `text`.
    fn fault(&self, path: &str, text: &str) -> Option<String> {
        let Some(pin) = self.pins.get(path) else {
            return (is_pack(text) && !self.is_kept(path, text))
                .then(|| "it is a pack without a pin".to_owned());
        };
        if pin.domain.is_none()
            && let Err(err) = crate::load_pack(text)
        {
            return Some(format!("it does not verify: {err}"));
        }
        let (version, digest) = match identity(text, pin.domain.as_deref()) {
            Ok(found) => found,
            Err(reason) => return Some(reason),
        };
        if (version, digest.as_str()) != (pin.version, pin.digest.as_str()) {
            return Some(format!(
                "it is version {version} with the digest {digest}, and its pin names version {} with the digest {}",
                pin.version, pin.digest
            ));
        }
        pin.retired
            .iter()
            .find(|was| was.version >= version)
            .map(|was| {
                format!(
                    "its content moved and its version did not: it shipped at version {} with the digest {} before",
                    was.version, was.digest
                )
            })
    }
}

/// Every fault of the content folder at `folder`: a file that its pin does not name, a digest that
/// moved without its version, a pack without a pin, and a pin or a listed file that is not there.
///
/// # Errors
///
/// When the folder cannot be read.
pub fn check_folder(folder: &Path) -> Result<Vec<String>, String> {
    let read = |path: &Path| {
        std::fs::read_to_string(path)
            .map_err(|err| format!("`{}` cannot be read: {err}", path.display()))
    };
    let shipped = Shipped::parse(&read(&folder.join(SHIPPED_FILE))?)?;
    let mut faults = Vec::new();
    let mut seen = std::collections::BTreeSet::new();
    let mut waiting = vec![folder.to_path_buf()];
    while let Some(at) = waiting.pop() {
        let entries = std::fs::read_dir(&at)
            .map_err(|err| format!("`{}` cannot be read: {err}", at.display()))?;
        for entry in entries {
            let path = entry.map_err(|err| err.to_string())?.path();
            if path.is_dir() {
                waiting.push(path);
                continue;
            }
            let name = path
                .strip_prefix(folder)
                .map(|rel| rel.to_string_lossy().replace('\\', "/"))
                .unwrap_or_default();
            if !name.ends_with(".json") || name == SHIPPED_FILE {
                continue;
            }
            if let Some(fault) = shipped.fault(&name, &read(&path)?) {
                faults.push(format!("`{name}`: {fault}."));
            }
            seen.insert(name);
        }
    }
    for path in shipped.pins.keys().chain(shipped.lists.values().flatten()) {
        if !seen.contains(path) {
            faults.push(format!("`{path}`: there is no such file."));
        }
    }
    faults.sort();
    Ok(faults)
}

fn is_pack(text: &str) -> bool {
    serde_json::from_str::<Value>(text).is_ok_and(|doc| {
        doc.pointer("/manifest/digest")
            .is_some_and(Value::is_string)
    })
}

fn pack_id(text: &str) -> Option<String> {
    let doc: Value = serde_json::from_str(text).ok()?;
    Some(doc.pointer("/manifest/id")?.as_str()?.to_owned())
}

/// The version and the digest of a text. With a `domain` it is a document that is no pack.
fn identity(text: &str, domain: Option<&str>) -> Result<(u64, String), String> {
    let doc: Value = serde_json::from_str(text).map_err(|err| format!("it is not JSON: {err}"))?;
    let part = |name: &str| {
        let place = if domain.is_some() { "" } else { "/manifest" };
        doc.pointer(&format!("{place}/{name}"))
    };
    let version = part("version")
        .and_then(Value::as_u64)
        .ok_or("it has no version")?;
    let digest = match domain {
        Some(domain) => DefinitionDigest::for_canonical_value(domain, &doc)
            .map_err(|err| format!("it has no digest: {err}"))?
            .to_hex(),
        None => part("digest")
            .and_then(Value::as_str)
            .ok_or("it has no digest")?
            .to_owned(),
    };
    Ok((version, digest))
}
