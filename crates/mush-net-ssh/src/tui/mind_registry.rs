//! **What an author asks of the Registry** from the mind workshop (doc 53 unit CL.36): to rate a saved
//! revision, to file it, to file a newer one on the line of a filed mind, and to look at hulls that may run
//! the author's mind. Each is one typed request (doc 53 unit CL.23). The twins are `mind-registry.ts` on the
//! web and Unity's `TacSimMindRegistry`, and `web/src/lib/fixtures/mind_registry_words.json` holds the three
//! to the same requests and the same words.

use mush_proto::{MAX_MIND_CLAIM_HULLS, MindRequest};

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub(super) enum RegistryKind {
    Rate,
    File,
    Update,
    Claim,
}

/// What the player typed.
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub(super) struct RegistryForm<'a> {
    /// The mind that is open, by its name in the library.
    pub(super) name: &'a str,
    /// A saved revision: its number, its version label or its digest.
    pub(super) revision: &'a str,
    /// The charter's name, empty for the mind's own.
    pub(super) charter: &'a str,
    /// The number of a filed mind.
    pub(super) filed: &'a str,
    /// The hulls of a claim, as `#77 #91`.
    pub(super) hulls: &'a str,
    pub(super) text: &'a str,
}

const FEE: &str = "The Registry takes its filing fee, and the server does not say how much that is";
const NO_REVISION: &str = "Open a mind of yours and name one of its saved revisions.";
const NO_FILED: &str = "Enter the number of the filed mind.";
const NO_HULLS: &str = "Name one to eight hulls by number, as #77 #91.";
const NO_CLAIM: &str = "Write what you claim.";

impl<'a> RegistryForm<'a> {
    /// The one line of the workshop's form: `4` to rate, `4=Belt Scout` to file, `12 5` to update, and
    /// `#77 #91: the words` to claim.
    pub(super) fn of_line(kind: RegistryKind, name: &'a str, line: &'a str) -> RegistryForm<'a> {
        let named = RegistryForm {
            name,
            ..RegistryForm::default()
        };
        let line = line.trim();
        match kind {
            RegistryKind::Rate => RegistryForm {
                revision: line,
                ..named
            },
            RegistryKind::File => {
                let (revision, charter) = line.split_once('=').unwrap_or((line, ""));
                RegistryForm {
                    revision,
                    charter,
                    ..named
                }
            }
            RegistryKind::Update => {
                let (filed, revision) = line.split_once(' ').unwrap_or((line, ""));
                RegistryForm {
                    filed,
                    revision,
                    ..named
                }
            }
            RegistryKind::Claim => {
                let (hulls, text) = line.split_once(':').unwrap_or((line, ""));
                RegistryForm {
                    hulls,
                    text,
                    ..named
                }
            }
        }
    }
}

fn number_of(word: &str) -> Option<u64> {
    let digits = word.strip_prefix('#').unwrap_or(word);
    let number = digits.bytes().all(|b| b.is_ascii_digit());
    let number = number.then(|| digits.parse::<u64>().ok()).flatten()?;
    (digits.len() <= 15 && number > 0).then_some(number)
}

/// The request of this act, with what the second press does, which is empty for an act that costs nothing
/// and ends nothing: that one goes out at once. Or what the player has yet to enter.
pub(super) fn registry_act(
    kind: RegistryKind,
    form: &RegistryForm<'_>,
) -> Result<(MindRequest, String), &'static str> {
    let (name, revision) = (form.name.trim(), form.revision.trim());
    let (charter, text) = (form.charter.trim(), form.text.trim());
    if kind == RegistryKind::Claim {
        let words = form.hulls.split(|c: char| c.is_whitespace() || c == ',');
        let hulls: Option<Vec<u64>> = words.filter(|w| !w.is_empty()).map(number_of).collect();
        let hulls = hulls.filter(|hulls| (1..=MAX_MIND_CLAIM_HULLS).contains(&hulls.len()));
        let hulls = hulls.ok_or(NO_HULLS)?;
        if text.is_empty() {
            return Err(NO_CLAIM);
        }
        let named: Vec<String> = hulls.iter().map(|hull| format!("#{hull}")).collect();
        let names = format!(
            "Claim that {} may run your mind. The Registry may inspect them, and the claim confirms nothing",
            named.join(", ")
        );
        let text = text.to_owned();
        return Ok((MindRequest::Claim { hulls, text }, names));
    }
    let bad = |word: &str| word.is_empty() || word.contains(['@', '=']);
    if bad(name) || bad(revision) {
        return Err(NO_REVISION);
    }
    let reference = format!("{name}@{revision}");
    let (name, revision) = (name.to_owned(), revision.to_owned());
    match kind {
        RegistryKind::Update => {
            let filed = number_of(form.filed.trim()).ok_or(NO_FILED)?;
            let names = format!("File {reference} on the line of filed mind {filed}. {FEE}");
            let request = MindRequest::Update {
                filed,
                name,
                revision,
            };
            Ok((request, names))
        }
        RegistryKind::File => {
            let under = if charter.is_empty() { &name } else { charter };
            let names = format!("File {reference} under the charter {under}. {FEE}");
            let request = MindRequest::File {
                charter_name: Some(charter.to_owned()).filter(|c| !c.is_empty()),
                name,
                revision,
            };
            Ok((request, names))
        }
        RegistryKind::Rate | RegistryKind::Claim => {
            Ok((MindRequest::Rate { name, revision }, String::new()))
        }
    }
}

#[cfg(test)]
mod tests {
    use serde_json::{Value, json};

    use super::super::recorded_server::sample;
    use super::*;

    #[test]
    fn the_requests_and_the_words_are_those_of_the_other_clients() {
        let file = sample("../mind_registry_words.json");
        let cases = file["cases"].as_array().unwrap();
        assert!(cases.len() > 8);
        for case in cases {
            let kind = match case["kind"].as_str().unwrap() {
                "rate" => RegistryKind::Rate,
                "file" => RegistryKind::File,
                "update" => RegistryKind::Update,
                _ => RegistryKind::Claim,
            };
            let typed = |key: &str| case["form"][key].as_str().unwrap_or("");
            let form = RegistryForm {
                name: typed("name"),
                revision: typed("revision"),
                charter: typed("charter"),
                filed: typed("filed"),
                hulls: typed("hulls"),
                text: typed("text"),
            };
            let said = match registry_act(kind, &form) {
                Ok((request, names)) => json!([request, names, Value::Null]),
                Err(missing) => json!([Value::Null, Value::Null, missing]),
            };
            assert_eq!(
                said,
                json!([case["request"], case["names"], case["missing"]]),
                "{case}"
            );
        }
    }

    #[test]
    fn one_line_holds_each_form() {
        use RegistryKind::{Claim, File, Update};
        let read = |kind, line| registry_act(kind, &RegistryForm::of_line(kind, "scout", line));
        let (request, _) = read(File, "4 = Belt Scout").unwrap();
        assert_eq!(
            json!(request),
            json!({ "op": "file", "name": "scout", "revision": "4", "charter_name": "Belt Scout" })
        );
        let (request, _) = read(Update, "#12 5").unwrap();
        assert_eq!(
            json!(request),
            json!({ "op": "update", "filed": 12, "name": "scout", "revision": "5" })
        );
        let (request, _) = read(Claim, "#77 #91: it turns as mine does: always").unwrap();
        assert_eq!(
            json!(request),
            json!({ "op": "claim", "hulls": [77, 91], "text": "it turns as mine does: always" })
        );
        assert_eq!(read(Update, "12").unwrap_err(), NO_REVISION);
    }
}
