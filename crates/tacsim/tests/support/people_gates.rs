//! **The gates of a passenger, a captive and the reader's own condition in `port.fleet`** (doc 53 unit
//! CL.25). `domain_world/port_feed_gates_people.rs` holds them to their commands.

/// Every gate: its section, its act, the command behind it, and the key whose value goes after that.
pub(crate) const GATES: [(&str, &str, &str, &str); 4] = [
    ("passengers", "board", "+passage/board", "npc_id"),
    ("passengers", "cancel", "+passage/cancel", "npc_id"),
    ("captives", "release", "+ship/release", "person_id"),
    ("crew_status", "extract", "+sortie/extract", ""),
];
