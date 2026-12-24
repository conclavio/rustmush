//! The order in which packs load. The build script of the game reads this file too, so it uses nothing but
//! the standard library.

/// `waiting` as it is written, but with each item behind those that it `requires`: a new pack joins the
/// end of its list, and an older one, or one of an earlier list, may require it. Items that wait for each
/// other stay as they are written, and the loader refuses them by name.
pub fn in_load_order<T>(mut waiting: Vec<T>, requires: impl Fn(&T, &T) -> bool) -> Vec<T> {
    let mut ordered = Vec::with_capacity(waiting.len());
    while !waiting.is_empty() {
        let next = waiting
            .iter()
            .position(|item| !waiting.iter().any(|other| requires(item, other)))
            .unwrap_or(0);
        ordered.push(waiting.remove(next));
    }
    ordered
}
