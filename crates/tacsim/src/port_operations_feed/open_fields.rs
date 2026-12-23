//! The `open_fields` section of `port.operations`.

use mush_core::{CanonicalId, World};
use serde_json::{Value, json};

use super::SiteRecords;
use crate::port_feed_wire::{merged, site_fields};
use crate::surface::site_record::SiteRecord;

/// The sites where a field is open.
pub(super) fn build_open_fields_json(w: &World, records: &SiteRecords<'_>) -> Value {
    records.list(|site, rec| build_open_field_json(w, site, rec))
}

/// Physical promotion state ONLY (never disclose `promoted.by`, which is private).
pub(super) fn build_open_field_json(
    w: &World,
    site: &CanonicalId,
    rec: &SiteRecord,
) -> Option<Value> {
    let promo = rec.promoted.as_ref()?;
    let row = json!({ "ordinal": promo.ordinal, "opened_ic": promo.at_ic });
    Some(merged(row, site_fields(w, Some(site))))
}
