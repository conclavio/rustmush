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
        // R1-09-04: the ground of an arena is no station, though it is in the same folder.
        (
            "atlas/t.valley.json",
            pack("t.valley", 1, ""),
            Recorded::Unlisted,
        ),
        // A new pack may have the name that the studio gives to an old version.
        (
            "quests/y_v1.json",
            pack("t.y", 1, ""),
            Recorded::Listed("quests"),
        ),
        (
            "units/x-v1.json",
            pack("t.x_v1", 1, ""),
            Recorded::Listed("fielded"),
        ),
        ("minds/x.manifest.json", "{}".to_owned(), Recorded::NoPack),
    ] {
        assert_eq!(shipped.record(path, &text), Ok(recorded), "{path}");
        assert_eq!(
            shipped.pins.contains_key(path),
            recorded != Recorded::NoPack
        );
    }
    assert_eq!(
        shipped.lists["fielded"],
        ["units/x.json", "units/x-v1.json"]
    );
    let text = shipped.to_text().expect("text");
    assert_eq!(Shipped::parse(&text), Ok(shipped));
    assert!(
        text.contains("\n    \"units/x.json\": {\"version\":1,"),
        "{text}"
    );
}

#[test]
fn an_old_version_is_kept_beside_the_pack_without_a_pin() {
    let mut shipped = Shipped::parse(r#"{ "lists": {}, "pins": {} }"#).expect("empty");
    let old = pack("t.p", 3, "old");
    shipped
        .record("passengers/x.json", &old)
        .expect("a new pack");
    // The copy may come before the pack moves, or after it.
    assert_eq!(
        shipped.record("passengers/x_v3.json", &old),
        Ok(Recorded::Kept)
    );
    shipped
        .record("passengers/x.json", &pack("t.p", 4, "new"))
        .expect("moves");
    assert_eq!(
        shipped.record("passengers/x_v3.json", &old),
        Ok(Recorded::Kept)
    );
    assert_eq!(shipped.pins.len(), 1);
    // The same name over a text that never shipped is a new pack.
    assert_eq!(
        shipped.record("passengers/x_v3.json", &pack("t.p_v3", 3, "")),
        Ok(Recorded::Listed("quests"))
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
