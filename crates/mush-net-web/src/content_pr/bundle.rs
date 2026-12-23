//! The bundle that a studio client gives out while the service is off, applied to a checkout.
//!
//! The rules are those of `/pr`: the same paths, the same comparison with the text that the author
//! started from, and the same edit of the text that is there. The limits on the number of files and on
//! the size of them all protect a server, so they do not apply here.
//!
//! Nothing here runs git, so what `/pr` reads from the history or from the whole tree is not known:
//! whether a missing file was deleted, and whether a pinned version is in some other file.

use std::path::{Path, PathBuf};

use serde::Deserialize;

use super::{
    ALLOWED_PREFIXES, BaseText, BaselinedPrFile, compare_file_with_text, destination_under,
    first_pack_refusal, stale_message, texts_to_write, validated_paths,
};

/// The `schema` that both clients write into a bundle.
const BUNDLE_SCHEMA: u64 = 1;

#[derive(Deserialize)]
struct ContentBundle {
    #[serde(default)]
    schema: u64,
    files: Vec<BaselinedPrFile>,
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

fn plan(bundle: &str, checkout: &Path) -> Result<(Vec<PlannedFile>, Vec<String>), String> {
    let ContentBundle { schema, files } =
        serde_json::from_str(bundle).map_err(|err| format!("The bundle cannot be read: {err}."))?;
    if schema != BUNDLE_SCHEMA {
        return Err(format!(
            "The bundle has schema {schema}, and this program reads schema {BUNDLE_SCHEMA}."
        ));
    }
    for folder in ALLOWED_PREFIXES {
        if !checkout.join(folder).is_dir() {
            return Err(format!(
                "`{}` is not the root of a checkout: it has no `{folder}`.",
                checkout.display()
            ));
        }
    }

    let paths = validated_paths(&files)?;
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
    let mut notes = Vec::new();
    for ((file, path), base) in files.iter().zip(&paths).zip(&base_texts) {
        let Ok(Some(text)) = base else {
            if file.baseline_hash().is_some() || file.baseline_text().is_some() {
                gone.push(path.as_str());
            } else if file.has_baseline() {
                // Texts that were only sent before may never have been merged.
                notes.push(format!(
                    "`{path}` is written as a new file, but its author has sent it before. If it was deleted or renamed, this brings it back."
                ));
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

    let (texts, text_notes) = texts_to_write(&files, &paths, &base_texts);
    notes.extend(text_notes);
    let planned = paths
        .into_iter()
        .zip(dests)
        .zip(base_texts.into_iter().zip(texts))
        .map(|((path, dest), (base, text))| PlannedFile {
            path,
            dest,
            base: base.ok().flatten(),
            text,
        })
        .collect();
    Ok((planned, notes))
}
