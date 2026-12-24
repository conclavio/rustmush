//! The data file of a content folder (doc 53, Q-53-25): what each kind of file does to it.

use mush_content::shipped::{Recorded, Shipped};
use serde_json::json;

fn pack(id: &str, version: u32, note: &str) -> String {
    let mut doc = json!({
        "manifest": {
            "id": id, "version": version, "kind": "rules_definition",
            "digest": "0".repeat(64), "requires": []
        },
        "entries": { "a.note": { "kind": "note", "def": { "text": note } } }
    });
    let digest = mush_content::parse_pack(&doc.to_string())
        .and_then(|pack| pack.computed_digest())
        .expect("a pack");
    doc["manifest"]["digest"] = json!(digest.to_hex());
    doc.to_string()
}

#[test]
fn a_new_file_is_pinned_and_listed_by_its_folder() {
    let mut shipped = Shipped::parse(r#"{ "lists": {}, "pins": {} }"#).expect("empty");
    for (path, text, recorded) in [
        (
            "units/x.json",
            pack("t.x", 1, ""),
            Recorded::Listed("fielded"),
        ),
        (
            "atlas/region.x.json",
            pack("region.x", 1, ""),
            Recorded::Listed("stations"),
        ),
        (
            "quests/x.json",
            pack("t.q", 1, ""),
            Recorded::Listed("quests"),
        ),
        ("relays/x.json", pack("t.r", 1, ""), Recorded::Unlisted),
        // What the studio calls an old version that it keeps.
        ("units/x-v3.json", pack("t.x", 3, ""), Recorded::NotPinned),
        (
            "passengers/x_v3.json",
            pack("t.p", 3, ""),
            Recorded::NotPinned,
        ),
        (
            "minds/x.manifest.json",
            "{}".to_owned(),
            Recorded::NotPinned,
        ),
    ] {
        assert_eq!(shipped.record(path, &text), Ok(recorded), "{path}");
        assert_eq!(
            shipped.pins.contains_key(path),
            recorded != Recorded::NotPinned
        );
    }
    assert_eq!(shipped.lists["fielded"], ["units/x.json"]);
    let text = shipped.to_text().expect("text");
    assert_eq!(Shipped::parse(&text), Ok(shipped));
    assert!(
        text.contains("\n    \"units/x.json\": {\"version\":1,"),
        "{text}"
    );
}

#[test]
fn content_that_moves_takes_its_version_along() {
    let mut shipped = Shipped::parse(
        r#"{ "lists": {}, "pins": {
            "goods.json": { "version": 1, "digest": "a", "domain": "t.goods.v1" }
        } }"#,
    )
    .expect("parses");
    shipped
        .record("units/x.json", &pack("t.x", 2, "old"))
        .expect("new");
    for (version, note) in [(2, "new"), (1, "new"), (1, "old")] {
        let reason = shipped
            .record("units/x.json", &pack("t.x", version, note))
            .expect_err("refused");
        assert!(reason.contains("its version did not"), "{reason}");
    }
    assert_eq!(
        shipped.record("units/x.json", &pack("t.x", 2, "old")),
        Ok(Recorded::Unchanged)
    );
    assert_eq!(
        shipped.record("units/x.json", &pack("t.x", 3, "new")),
        Ok(Recorded::Moved)
    );
    assert_eq!(shipped.pins["units/x.json"].retired[0].version, 2);

    // A document that is no pack is held to the same rule, by the digest of its values.
    let goods = |version: u32| json!({ "version": version, "goods": [] }).to_string();
    assert!(shipped.record("goods.json", &goods(1)).is_err());
    assert_eq!(shipped.record("goods.json", &goods(2)), Ok(Recorded::Moved));
}
