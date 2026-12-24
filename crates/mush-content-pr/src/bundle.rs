//! The set that a studio client gives out, and its application to the files of a checkout.
//!
//! [`apply_content_bundle`] is for the scripts that split a large set over several branches. The rules
//! are those of a pull request: the same paths, the same comparison with the text that the author
//! started from, the same edit of the text that is there, and the same pins.
//!
//! Nothing here runs git, so what a pull request reads from the history or from the whole tree is not
//! known: whether a missing file was deleted, and whether the set fits the packs that are in no file of it.

use std::path::{Path, PathBuf};

use mush_content::shipped::Shipped;
use serde::Deserialize;

use crate::pull_request::{
    ALLOWED_PREFIXES, BaseText, BaselinedPrFile, SHIPPED_PATH, compare_file_with_text,
    destination_under, first_pack_refusal, other_case, pin_files, stale_message, texts_to_write,
    validated_paths,
};

/// The `schema` that both clients write into a bundle.
const BUNDLE_SCHEMA: u64 = 1;

/// A studio's set. All but the files is for the pull request.
#[derive(Deserialize)]
pub(crate) struct ContentBundle {
    #[serde(default)]
    schema: u64,
    /// Who wrote it, as the studio knows them.
    #[serde(default)]
    pub(crate) author: String,
    #[serde(default)]
    pub(crate) branch: String,
    #[serde(default)]
    pub(crate) base_branch: String,
    #[serde(default)]
    pub(crate) title: String,
    #[serde(default)]
    pub(crate) body: String,
    pub(crate) files: Vec<BaselinedPrFile>,
}

impl ContentBundle {
    pub(crate) fn parse(text: &str) -> Result<Self, String> {
        let bundle: Self = serde_json::from_str(text)
            .map_err(|err| format!("The bundle cannot be read: {err}."))?;
        if bundle.schema == BUNDLE_SCHEMA {
            return Ok(bundle);
        }
        Err(format!(
            "The bundle has schema {}, and this program reads schema {BUNDLE_SCHEMA}.",
            bundle.schema
        ))
    }
}

/// What [`apply_content_bundle`] did, by repository path.
#[derive(Debug, PartialEq, Eq)]
pub struct AppliedBundle {
    pub written: Vec<String>,
    /// The files that had the text already.
    pub unchanged: Vec<String>,
    /// What the author should know: a new digest, a file that is written whole, or one that may be brought
    /// back.
    pub notes: Vec<String>,
}

/// One file of a bundle: its repository path, its place on disk, the text there and the text to come.
struct PlannedFile {
    path: String,
    dest: PathBuf,
    base: Option<String>,
    text: String,
}

/// Apply the text of a `content-studio-pr-bundle.json` to the checkout at `checkout`.
///
/// Only the lines that hold an edited value change, and the digest of a pack is signed again. The error
/// names each file that is not the one its author started from. It comes before anything is written, but
/// for the one that says that a write failed.
pub fn apply_content_bundle(bundle: &str, checkout: &Path) -> Result<AppliedBundle, String> {
    let (planned, notes) =
        plan(bundle, checkout).map_err(|reason| format!("{reason} Nothing was written."))?;
    let mut applied = AppliedBundle {
        written: Vec::new(),
        unchanged: Vec::new(),
        notes,
    };
    for file in planned {
        if file.base.as_ref() == Some(&file.text) {
            applied.unchanged.push(file.path);
            continue;
        }
        file.dest
            .parent()
            .map_or(Ok(()), std::fs::create_dir_all)
            .and_then(|()| std::fs::write(&file.dest, &file.text))
            .map_err(|err| {
                format!(
                    "`{}` could not be written: {err}. Written before it: {}.",
                    file.path,
                    applied.written.len()
                )
            })?;
        applied.written.push(file.path);
    }
    Ok(applied)
}

/// The repository path of each file in `checkout` that a set may change.
fn content_paths_in(checkout: &Path) -> Result<Vec<String>, String> {
    let mut found = Vec::new();
    let mut waiting = ALLOWED_PREFIXES.map(str::to_owned).to_vec();
    while let Some(folder) = waiting.pop() {
        let cannot = |err: std::io::Error| format!("`{folder}` cannot be read: {err}.");
        for entry in std::fs::read_dir(checkout.join(&folder)).map_err(cannot)? {
            let entry = entry.map_err(cannot)?;
            let path = format!("{folder}{}", entry.file_name().to_string_lossy());
            if entry.file_type().map_err(cannot)?.is_dir() {
                waiting.push(format!("{path}/"));
            } else {
                found.push(path);
            }
        }
    }
    Ok(found)
}

fn plan(bundle: &str, checkout: &Path) -> Result<(Vec<PlannedFile>, Vec<String>), String> {
    let files = ContentBundle::parse(bundle)?.files;
    for folder in ALLOWED_PREFIXES {
        if !checkout.join(folder).is_dir() {
            return Err(format!(
                "`{}` is not the root of a checkout: it has no `{folder}`.",
                checkout.display()
            ));
        }
    }

    let paths = validated_paths(&files)?;
    let there = content_paths_in(checkout)?;
    for path in &paths {
        if let Some(fault) = other_case(path, &there) {
            return Err(format!("`{path}`: {fault}"));
        }
    }
    let mut dests = Vec::with_capacity(paths.len());
    let mut base_texts: Vec<BaseText> = Vec::with_capacity(paths.len());
    for path in &paths {
        let dest = destination_under(checkout, path)?;
        base_texts.push(match std::fs::read_to_string(&dest) {
            Ok(text) => Ok(Some(text)),
            Err(err) if err.kind() == std::io::ErrorKind::NotFound => Ok(None),
            Err(err) => return Err(format!("`{path}` cannot be read: {err}.")),
        });
        dests.push(dest);
    }

    let mut stale = Vec::new();
    let mut gone = Vec::new();
    for ((file, path), base) in files.iter().zip(&paths).zip(&base_texts) {
        let Ok(Some(text)) = base else {
            if file.has_baseline() {
                gone.push(path.as_str());
            }
            continue;
        };
        let (report, conflict, invalid) = compare_file_with_text(path.clone(), file, text);
        if invalid {
            return Err(format!("File `{path}`: {}", report.detail));
        }
        if conflict {
            stale.push(report);
        }
    }
    let mut refusals = Vec::new();
    if !stale.is_empty() {
        refusals.push(format!(
            "{} To keep both, apply the bundle to the commit that the author's server was built from, and merge.",
            stale_message(&stale, "in this checkout")
        ));
    }
    if !gone.is_empty() {
        refusals.push(format!(
            "Refused: the edit of `{}` started from a text, and this checkout has no such file. If it was deleted or renamed, move the edit to its new place. If it was never merged, take its baseline out of the bundle.",
            gone.join("`, `")
        ));
    }
    if !refusals.is_empty() {
        return Err(refusals.join(" "));
    }
    if let Some(reason) = first_pack_refusal(&files, &paths, &base_texts) {
        return Err(reason);
    }

    let (texts, mut notes) = texts_to_write(&files, &paths, &base_texts);
    let written: Vec<(String, String)> = paths.into_iter().zip(texts).collect();
    let pins = checkout.join(SHIPPED_PATH);
    let held = std::fs::read_to_string(&pins)
        .map_err(|err| format!("`{SHIPPED_PATH}` cannot be read: {err}."))?;
    let pinned = pin_files(Shipped::parse(&held)?, &written, &base_texts)?;
    if let Some((path, reason)) = pinned.refused.first() {
        return Err(format!("`{path}`: {reason}"));
    }
    notes.extend(pinned.notes);
    let mut planned: Vec<PlannedFile> = written
        .into_iter()
        .zip(dests)
        .zip(base_texts)
        .map(|(((path, text), dest), base)| PlannedFile {
            path,
            dest,
            base: base.ok().flatten(),
            text,
        })
        .collect();
    planned.extend(pinned.text.map(|text| PlannedFile {
        path: SHIPPED_PATH.to_owned(),
        dest: pins,
        base: Some(held),
        text,
    }));
    Ok((planned, notes))
}
