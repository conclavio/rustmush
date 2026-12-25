//! The goods that the drawer knows before the feed has named them.
#![cfg(test)]

use serde_json::Value;

/// Every good that loads a magazine is in the list, as the server's reference data has it: the
/// decoy canister too (doc 53 units CL.13b and CL.35b).
#[test]
fn the_munitions_are_those_of_the_server() {
    let reference: Value = serde_json::from_str(include_str!(
        "../../../../../web/src/lib/tacsim/reference.json"
    ))
    .expect("the reference data");
    let known = super::default_goods_meta();
    let goods = reference["goods"].as_object().expect("the goods");
    let rounds = goods
        .iter()
        .filter(|(_, good)| good["rounds_per_unit"].is_u64());
    let mut count = 0;
    for (id, good) in rounds {
        let (label, kg, liters) = known
            .get(id)
            .unwrap_or_else(|| panic!("{id} is not in the list"));
        assert_eq!(good["label"], *label, "{id}");
        assert_eq!(
            (&good["mass_kg"], &good["volume_l"]),
            (&(*kg).into(), &(*liters).into()),
            "{id}"
        );
        count += 1;
    }
    assert!(count > 0, "the reference data has no rounds");
}
