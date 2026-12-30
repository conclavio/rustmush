//! Read-only state snapshot exporter for TacSim Shot Studio and `w11term` side-channel
//! inspection (`exec "tui snapshot"`). Emits the same `tacsim.hud` / `tacsim.panels` schema
//! used by Unity (`ScreenStateExporter.cs`) and Web (`studioSnapshot.ts`), never exporting
//! credentials, tokens, or secrets.

use mush_proto::ClientCaps;
use serde_json::{Map, Value, json};

use super::super::desk::DeskTab;
use super::{TuiApp, TuiManifest};

const MAX_DEPTH: usize = 6;
const MAX_COLLECTION: usize = 128;
const MAX_STRING_BYTES: usize = 8 * 1024;
const DEFAULT_SANITIZE_BUDGET: usize = 480 * 1024;

pub(crate) fn is_sensitive_key(key: &str) -> bool {
    let lower = key.to_ascii_lowercase();
    lower.contains("token") || lower.contains("password") || lower.contains("secret")
}

/// Recursively clones JSON while dropping sensitive keys and bounding depth,
/// collection fan-out, string length, and cumulative serialized budget.
pub(crate) fn sanitize_json_budgeted(value: &Value, depth: usize, budget: &mut usize) -> Value {
    if depth == 0 {
        return Value::String("<depth>".to_owned());
    }
    if *budget == 0 {
        return Value::String("<truncated>".to_owned());
    }
    match value {
        Value::Null => {
            *budget = budget.saturating_sub(4);
            Value::Null
        }
        Value::Bool(b) => {
            *budget = budget.saturating_sub(if *b { 4 } else { 5 });
            Value::Bool(*b)
        }
        Value::Number(n) => {
            *budget = budget.saturating_sub(12);
            Value::Number(n.clone())
        }
        Value::String(s) => {
            let max_len = MAX_STRING_BYTES.min((*budget).max(16));
            if s.len() <= max_len {
                *budget = budget.saturating_sub(s.len().saturating_add(2));
                Value::String(s.clone())
            } else {
                let mut end = max_len;
                while end > 0 && !s.is_char_boundary(end) {
                    end -= 1;
                }
                let mut clipped = s[..end].to_owned();
                clipped.push('…');
                *budget = budget.saturating_sub(clipped.len().saturating_add(2));
                Value::String(clipped)
            }
        }
        Value::Array(items) => {
            *budget = budget.saturating_sub(2);
            let mut out: Vec<Value> = Vec::with_capacity(items.len().min(MAX_COLLECTION));
            for (idx, item) in items.iter().enumerate() {
                if idx >= MAX_COLLECTION || *budget == 0 {
                    out.push(Value::String(format!("<+{} more>", items.len() - idx)));
                    break;
                }
                *budget = budget.saturating_sub(1);
                out.push(sanitize_json_budgeted(item, depth - 1, budget));
            }
            Value::Array(out)
        }
        Value::Object(map) => {
            *budget = budget.saturating_sub(2);
            let mut out = Map::new();
            let mut written = 0usize;
            let total = map.len();
            for (k, v) in map {
                if is_sensitive_key(k) {
                    continue;
                }
                if written >= MAX_COLLECTION || *budget == 0 {
                    out.insert("<more>".to_owned(), json!(total.saturating_sub(written)));
                    break;
                }
                *budget = budget.saturating_sub(k.len().saturating_add(4));
                out.insert(k.clone(), sanitize_json_budgeted(v, depth - 1, budget));
                written += 1;
            }
            Value::Object(out)
        }
    }
}

/// Recursively clones JSON while dropping sensitive keys and bounding depth & fan-out.
pub(crate) fn sanitize_json(value: &Value, depth: usize) -> Value {
    let mut budget = DEFAULT_SANITIZE_BUDGET;
    sanitize_json_budgeted(value, depth, &mut budget)
}

impl TuiApp {
    /// Captures the live TUI's HUD, active screen/modals, scrollback, panel feeds, port-feed
    /// sections, room view, quests, offers, and social state in TacSim Shot Studio's schema.
    #[must_use]
    pub fn export_studio_snapshot(&self) -> Value {
        let active_screen = self.screen();
        let mut modals: Vec<Value> = Vec::new();
        let push_modal = |list: &mut Vec<Value>, id: &str, name: &str, tab: Option<&str>| {
            let mut m = Map::new();
            m.insert("id".to_owned(), json!(id));
            m.insert("displayName".to_owned(), json!(name));
            m.insert("isOpen".to_owned(), json!(true));
            if let Some(t) = tab {
                m.insert("activeTab".to_owned(), json!(t));
            }
            list.push(Value::Object(m));
        };

        if self.quests_overlay.open {
            let tab = format!("{:?}", self.quests_overlay.tab);
            push_modal(&mut modals, "quests", "Quests", Some(&tab));
        }
        if self.world_desk.open {
            push_modal(
                &mut modals,
                "world_desk",
                "World Affairs Desk",
                Some(self.world_desk.tab.label()),
            );
        }
        if self.squad_desk.open {
            push_modal(
                &mut modals,
                "squad_desk",
                "Squad & Operations Desk",
                Some(self.squad_desk.tab.label()),
            );
        }
        if self.exchange_desk.open {
            push_modal(
                &mut modals,
                "exchange_desk",
                "Exchange Desk",
                Some(self.exchange_desk.tab.label()),
            );
        }
        if self.treasury_desk.open {
            push_modal(
                &mut modals,
                "treasury_desk",
                "Treasury Desk",
                Some(self.treasury_desk.tab.label()),
            );
        }
        if self.jobs_desk.open {
            push_modal(
                &mut modals,
                "jobs_desk",
                "Jobs Desk",
                Some(self.jobs_desk.tab.label()),
            );
        }
        if self.avatar_modal.open {
            push_modal(&mut modals, "avatar", "Avatar Customizer", None);
        }
        if self.workshop.open {
            push_modal(&mut modals, "mind_workshop", "Mind Workshop", None);
        }
        if self.palette.is_some() {
            push_modal(&mut modals, "palette", "Command Palette", None);
        }
        if self.help {
            push_modal(&mut modals, "help", "Key Help", None);
        }
        if self.market.form_open() {
            push_modal(&mut modals, "market_form", "Market Order Form", None);
        }
        if !self.requests.is_empty() {
            push_modal(&mut modals, "server_request", "Server Prompt", None);
        }
        if self.port_walk.drawer_open() {
            push_modal(&mut modals, "port_drawer", "Port Services Drawer", None);
        }

        // Last 25 scrollback lines rendered as plain text
        let recent_chat: Vec<Value> = self
            .scrollback
            .iter()
            .rev()
            .take(25)
            .collect::<Vec<_>>()
            .into_iter()
            .rev()
            .filter_map(|entry| {
                let mut text = String::new();
                for span in &entry.body {
                    text.push_str(span.content.as_ref());
                }
                let trimmed = text.trim();
                (!trimmed.is_empty()).then(|| json!({ "tab": "TUI", "line": trimmed }))
            })
            .collect();

        // Shared byte budget across all variable-size panel & port feeds so
        // export stops early instead of multi-megabyte cloning under Mutex<Shared>.
        let mut budget = DEFAULT_SANITIZE_BUDGET;

        // All PanelStore feeds (sanitized & sorted by key)
        let mut feed_pairs: Vec<(&str, &Value)> = self.panels.iter_feeds().collect();
        feed_pairs.sort_by_key(|(k, _)| *k);
        let mut panel_feeds = Map::new();
        for (k, v) in feed_pairs {
            panel_feeds.insert(
                k.to_owned(),
                sanitize_json_budgeted(v, MAX_DEPTH, &mut budget),
            );
        }

        // All PortFeedStore sections + deduplicated headers sanitized in one pass
        let (port_feeds, port_feed_answers) =
            self.port_feeds.snapshot_sanitized(MAX_DEPTH, &mut budget);

        let mut advertised = self.manifest.panels.clone();
        advertised.sort();

        let room_view = self
            .room
            .as_ref()
            .and_then(|r| serde_json::to_value(r).ok())
            .map(|v| sanitize_json_budgeted(&v, MAX_DEPTH, &mut budget))
            .unwrap_or(Value::Null);

        let location_text = self
            .room
            .as_ref()
            .map(|r| r.name.clone())
            .filter(|n| !n.trim().is_empty())
            .unwrap_or_else(|| active_screen.name.to_owned());
        let room_id = self.room.as_ref().map(|r| r.id.clone());

        let quests_panel = json!({
            "roomName": self.quests_snap.room_name,
            "roomMarkers": self.quests_snap.room_markers.iter().map(|m| json!({
                "npcId": m.npc_id,
                "npcName": m.npc_name,
                "marker": m.marker,
                "symbol": m.symbol,
                "questKey": m.quest_key,
                "questTitle": m.quest_title,
                "category": m.category,
                "command": m.command,
            })).collect::<Vec<_>>(),
            "active": self.quests_snap.active.iter().map(|q| json!({
                "key": q.key,
                "title": q.title,
                "category": q.category,
                "nextStep": q.next_step,
                "nextRoomEntry": q.next_room_entry,
                "nextRoomName": q.next_room_name,
                "readyToFinish": q.ready_to_finish,
                "canCheckNow": q.can_check_now,
                "canFinishNow": q.can_finish_now,
                "checkpoints": q.checkpoints.iter().map(|cp| json!({
                    "id": cp.id,
                    "title": cp.title,
                    "checked": cp.checked,
                    "liveReady": cp.live_ready,
                    "roomName": cp.room_name,
                })).collect::<Vec<_>>(),
            })).collect::<Vec<_>>(),
            "availableCount": self.quests_snap.available.len(),
            "completedCount": self.quests_snap.completed.len(),
        });

        let offers: Vec<Value> = self
            .offer_buttons()
            .into_iter()
            .map(|o| {
                json!({
                    "id": o.id,
                    "label": o.label,
                    "names": o.names,
                    "command": o.command,
                    "twice": o.twice,
                })
            })
            .collect();

        let who = serde_json::to_value(&self.who)
            .map(|v| sanitize_json(&v, 4))
            .unwrap_or_else(|_| Value::Array(Vec::new()));

        let feed_count = panel_feeds.len();
        json!({
            "schemaVersion": 1,
            "client": "terminal",
            "mode": "tui",
            "activeScreen": active_screen.name,
            "hud": {
                "locationText": location_text,
                "stageLabel": format!("Terminal TUI — {} ({}×{})", active_screen.name, self.caps.width, self.caps.height),
                "roomId": room_id,
                "netBadgeText": format!("{}×{}", self.caps.width, self.caps.height),
                "modals": modals,
                "recentChatLog": recent_chat,
            },
            "panels": {
                "connection": {
                    "connectedServer": "mush-net-ssh",
                    "state": "Online",
                    "activeCharacterName": self.manifest.character,
                    "panelFeedCount": feed_count,
                },
                "advertisedPanels": advertised,
                "panelFeeds": panel_feeds,
                "portFeeds": port_feeds,
                "portFeedAnswers": port_feed_answers,
                "roomView": room_view,
                "questsPanel": quests_panel,
                "offers": offers,
                "social": {
                    "who": who,
                    "mailUnread": self.mail_unread,
                    "channels": self.channel_aliases,
                }
            }
        })
    }
}

/// Snapshot for an authenticated SSH connection that is in line mode (not currently in `@tui`).
#[must_use]
pub(crate) fn export_line_snapshot(
    manifest: &TuiManifest,
    panel_offers: Option<&Value>,
    rig_statuses: &[Value],
    caps: ClientCaps,
) -> Value {
    let mut advertised = manifest.panels.clone();
    advertised.sort();

    let room_view = manifest
        .room
        .as_ref()
        .and_then(|r| serde_json::to_value(r).ok())
        .map(|v| sanitize_json(&v, MAX_DEPTH))
        .unwrap_or(Value::Null);

    let location_text = manifest
        .room
        .as_ref()
        .map(|r| r.name.clone())
        .filter(|n| !n.trim().is_empty())
        .unwrap_or_else(|| "Terminal Line Mode".to_owned());
    let room_id = manifest.room.as_ref().map(|r| r.id.clone());

    let mut panel_feeds = Map::new();
    if !rig_statuses.is_empty() {
        panel_feeds.insert(
            "tv.status".to_owned(),
            sanitize_json(&Value::Array(rig_statuses.to_vec()), MAX_DEPTH),
        );
    }

    json!({
        "schemaVersion": 1,
        "client": "terminal",
        "mode": "line",
        "activeScreen": "line",
        "hud": {
            "locationText": location_text,
            "stageLabel": format!("Terminal Line Mode ({}×{})", caps.width, caps.height),
            "roomId": room_id,
            "netBadgeText": format!("{}×{}", caps.width, caps.height),
            "modals": [],
            "recentChatLog": [],
        },
        "panels": {
            "connection": {
                "connectedServer": "mush-net-ssh",
                "state": "Online",
                "activeCharacterName": manifest.character,
                "panelFeedCount": panel_feeds.len(),
            },
            "advertisedPanels": advertised,
            "panelFeeds": panel_feeds,
            "portFeeds": [],
            "portFeedAnswers": {},
            "roomView": room_view,
            "offers": panel_offers.map(|v| sanitize_json(v, MAX_DEPTH)).unwrap_or(Value::Null),
        }
    })
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn sanitize_json_strips_sensitive_keys_recursively() {
        let raw = json!({
            "room": "Port Watch",
            "sessionToken": "secret-123",
            "nested": {
                "password_hash": "nope",
                "clientSecret": "hidden",
                "safe": 42
            }
        });
        let cleaned = sanitize_json(&raw, MAX_DEPTH);
        assert_eq!(cleaned["room"], "Port Watch");
        assert!(cleaned.get("sessionToken").is_none());
        assert_eq!(cleaned["nested"]["safe"], 42);
        assert!(cleaned["nested"].get("password_hash").is_none());
        assert!(cleaned["nested"].get("clientSecret").is_none());
    }

    #[test]
    fn sanitize_json_respects_byte_budget_and_string_cap() {
        let huge = "x".repeat(MAX_STRING_BYTES * 3);
        let raw = json!({ "a": huge, "b": "keep" });
        let mut budget = 1024usize;
        let cleaned = sanitize_json_budgeted(&raw, MAX_DEPTH, &mut budget);
        let a_str = cleaned["a"].as_str().unwrap();
        assert!(a_str.len() <= 1050);
        assert!(a_str.ends_with('…'));
        assert_eq!(budget, 0);
    }

    #[test]
    fn export_studio_snapshot_emits_hud_and_panels_schema() {
        let mut app = TuiApp::new(crate::caps::detect_caps(None, None, None, None, 160, 50));
        app.set_manifest(TuiManifest {
            panels: vec!["tacsim.quests".into(), "port.trade".into()],
            character: Some("Kestrel".into()),
            room: None,
        });
        let snap = app.export_studio_snapshot();
        assert_eq!(snap["schemaVersion"], 1);
        assert_eq!(snap["client"], "terminal");
        assert_eq!(snap["mode"], "tui");
        assert_eq!(snap["hud"]["netBadgeText"], "160×50");
        assert_eq!(
            snap["panels"]["connection"]["activeCharacterName"],
            "Kestrel"
        );
        assert_eq!(
            snap["panels"]["advertisedPanels"],
            json!(["port.trade", "tacsim.quests"])
        );
    }
}
