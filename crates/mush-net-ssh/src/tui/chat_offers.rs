//! Wave A & PR #1347 parity: actionable 1-click chat offer extraction,
//! HMAC token prose sanitization, silent background UI hydration query
//! classification, and OSC 52 terminal clipboard encoding.

use std::collections::HashMap;

use base64::Engine as _;

use super::backend::sanitize_control_sequences as sanitize;

/// Maximum simultaneous chat offer chips retained in the offer bar.
pub const MAX_CHAT_OFFERS: usize = 3;

/// Maximum UTF-8 bytes copied via OSC 52 clipboard escape (keeps escape payload
/// well below terminal/SSH packet limits).
const OSC52_MAX_BYTES: usize = 48 * 1024;

/// One actionable offer extracted from NPC speech or `Sys` output.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct ChatOfferAction {
    /// Stable dedupe key (`passage:#801`, `quest_accept:#18`, `market:42`, ...).
    pub key: String,
    /// Target actor or resource identifier (`#801`, `42`, ...).
    pub target_npc_id: String,
    /// Short human-readable label for the offer chip.
    pub label: String,
    /// Exact MUSH command submitted when the player activates the offer.
    pub command: String,
    /// Secondary (e.g. decline) styling hint.
    pub is_secondary: bool,
    /// Whether the offer carries a full server-signed HMAC token.
    pub has_signed_token: bool,
    /// Whether activating this chip spends credits or takes an irreversible action
    /// and therefore requires a two-step confirm arm before submitting.
    pub requires_confirm: bool,
}

/// Source trust classification for chat offer extraction (B-60).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum OfferSource {
    /// Server `OutputEvent::Sys` (filtered against mail bodies, recaps, and usage help).
    System,
    /// Spoken NPC line (`NarrativeKind::Say` from a non-player actor): only signed HMAC tokens allowed.
    NpcSpeech,
}

fn short_actor_name(full_name: Option<&str>) -> String {
    let cleaned = sanitize(full_name.unwrap_or(""));
    let trimmed = cleaned.trim();
    if trimmed.is_empty() {
        return String::new();
    }
    let first = trimmed.split_whitespace().next().unwrap_or(trimmed);
    first.trim_end_matches([',', ':', ';']).to_string()
}

/// Reject mail bodies, `+recap` emits, and `+help`/`Usage:` text inside `Sys` blocks
/// so pasted or quoted commands never manufacture one-key purchase chips (B-60).
#[must_use]
pub fn looks_like_untrusted_sys_block(raw_text: &str) -> bool {
    let mut non_empty = 0usize;
    for raw_line in raw_text.lines() {
        let line = raw_line.trim();
        if line.is_empty() {
            continue;
        }
        non_empty += 1;
        let low = line.to_ascii_lowercase();
        if low.starts_with("from:")
            || low.starts_with("subject:")
            || low.starts_with("mail #")
            || low.starts_with("--- mail")
            || low.starts_with("== mail")
            || low.starts_with("recap:")
            || low.starts_with("scene recap")
            || low.starts_with("--- recap")
            || low.starts_with("== recap")
            || low.starts_with("usage:")
            || low.starts_with("help:")
            || (non_empty == 1 && (low.contains("mail from ") || low.contains("recap of ")))
        {
            return true;
        }
    }
    false
}

/// Extract an optional human-readable credit price hint (e.g. `"500 cr"` or `"12.50 cr"`)
/// from the same line as an unsigned purchase offer.
fn extract_price_hint(line: &str) -> Option<String> {
    let tokens: Vec<&str> = line.split_whitespace().collect();
    for (idx, &tok) in tokens.iter().enumerate() {
        let clean = trim_token_punct(tok);
        let low = clean.to_ascii_lowercase();
        if let Some(num) = low
            .strip_suffix("cr")
            .or_else(|| low.strip_suffix("credits"))
        {
            let digits_ok = !num.is_empty()
                && num.bytes().any(|b| b.is_ascii_digit())
                && num
                    .bytes()
                    .all(|b| b.is_ascii_digit() || matches!(b, b',' | b'.'));
            if digits_ok {
                return Some(format!("{num} cr"));
            }
        }
        if matches!(low.as_str(), "cr" | "credit" | "credits") && idx > 0 {
            let prev = trim_token_punct(tokens[idx - 1]);
            let digits_ok = !prev.is_empty()
                && prev.bytes().any(|b| b.is_ascii_digit())
                && prev
                    .bytes()
                    .all(|b| b.is_ascii_digit() || matches!(b, b',' | b'.'));
            if digits_ok {
                return Some(format!("{prev} cr"));
            }
        }
    }
    None
}

fn upsert_offer(list: &mut Vec<ChatOfferAction>, next: ChatOfferAction) {
    if let Some(slot) = list.iter_mut().find(|o| o.key == next.key) {
        *slot = next;
        return;
    }
    if list.len() >= MAX_CHAT_OFFERS {
        list.remove(0);
    }
    list.push(next);
}

fn is_hex_str(s: &str, min_len: usize, max_len: usize) -> bool {
    (min_len..=max_len).contains(&s.len()) && s.bytes().all(|b| b.is_ascii_hexdigit())
}

fn is_digits(s: &str) -> bool {
    !s.is_empty() && s.bytes().all(|b| b.is_ascii_digit())
}

fn is_id_token(s: &str) -> bool {
    !s.is_empty()
        && s.bytes()
            .all(|b| b.is_ascii_alphanumeric() || matches!(b, b'_' | b'#' | b'-'))
}

/// Find the case-insensitive byte index of `needle` (ASCII lowercase) inside `haystack`.
fn find_ascii_ci(haystack: &str, needle: &str) -> Option<usize> {
    let h = haystack.as_bytes();
    let n = needle.as_bytes();
    if n.is_empty() || n.len() > h.len() {
        return None;
    }
    for i in 0..=(h.len() - n.len()) {
        if h[i..i + n.len()]
            .iter()
            .zip(n.iter())
            .all(|(a, b)| a.to_ascii_lowercase() == *b)
        {
            return Some(i);
        }
    }
    None
}

/// Trim trailing punctuation commonly attached to commands inside prose sentences.
fn trim_token_punct(s: &str) -> &str {
    s.trim_end_matches(['.', ',', ';', ':', ')', ']', '>', '"', '\'', '!', '?'])
}

/// Parse `<Name> (#<digits>):` at the start of a line to remember actor names.
fn parse_actor_header(line: &str) -> Option<(String, String)> {
    let colon = line.find(':')?;
    let prefix = line[..colon].trim();
    if !prefix.ends_with(')') {
        return None;
    }
    let open = prefix.rfind(" (#")?;
    let name = prefix[..open].trim();
    let digits = &prefix[open + 3..prefix.len() - 1];
    if (2..=60).contains(&name.len())
        && !name.contains('(')
        && !name.contains(')')
        && is_digits(digits)
    {
        Some((format!("#{digits}"), name.to_string()))
    } else {
        None
    }
}

/// Parse `#<digits>=<fare>.<until>.<hex12..64>` from a token.
fn parse_passage_signed(token: &str) -> Option<(&str, &str, &str, &str)> {
    let rest = token.strip_prefix('#')?;
    let (id, rhs) = rest.split_once('=')?;
    if !is_digits(id) {
        return None;
    }
    let mut parts = rhs.split('.');
    let fare = parts.next()?;
    let until = parts.next()?;
    let hash = parts.next()?;
    if parts.next().is_some() {
        return None;
    }
    if is_digits(fare) && is_digits(until) && is_hex_str(hash, 12, 64) {
        Some((id, fare, until, hash))
    } else {
        None
    }
}

/// Parse `#<digits>=<epoch>.<hex12..64>` from a quest accept/decline token.
fn parse_quest_signed(token: &str) -> Option<(&str, &str, &str)> {
    let rest = token.strip_prefix('#')?;
    let (id, rhs) = rest.split_once('=')?;
    if !is_digits(id) {
        return None;
    }
    let (epoch, hash) = rhs.split_once('.')?;
    if is_digits(epoch) && is_hex_str(hash, 12, 64) {
        Some((id, epoch, hash))
    } else {
        None
    }
}

fn first_arg_after<'a>(line: &'a str, verb_ci: &str) -> Option<&'a str> {
    let pos = find_ascii_ci(line, verb_ci)?;
    let after = &line[pos + verb_ci.len()..];
    if !after.starts_with(char::is_whitespace) {
        return None;
    }
    let trimmed = after.trim_start();
    trimmed.split_whitespace().next()
}

fn two_args_after<'a>(line: &'a str, verb_ci: &str) -> Option<(&'a str, &'a str)> {
    let pos = find_ascii_ci(line, verb_ci)?;
    let after = &line[pos + verb_ci.len()..];
    if !after.starts_with(char::is_whitespace) {
        return None;
    }
    let mut it = after.split_whitespace();
    let a = it.next()?;
    let b = it.next()?;
    Some((a, b))
}

/// Fold actionable chat offer chips from one incoming trusted `Sys` or NPC `Say` block.
/// Returns `true` if `offers` changed.
pub fn fold_chat_offers_from_line(
    offers: &mut Vec<ChatOfferAction>,
    known_actor_names: &mut HashMap<String, String>,
    raw_text: &str,
    speaker_name: Option<&str>,
) -> bool {
    fold_chat_offers_from_source(
        offers,
        known_actor_names,
        raw_text,
        speaker_name,
        OfferSource::System,
    )
}

/// Source-aware offer extractor (B-60):
/// - `OfferSource::System` skips mail bodies, `+recap` emits, and `Usage:`/`Help:` text.
/// - `OfferSource::NpcSpeech` accepts ONLY server-signed HMAC tokens (never unsigned
///   `+core/accept`, `+market/accept`, or unsigned verbs).
pub fn fold_chat_offers_from_source(
    offers: &mut Vec<ChatOfferAction>,
    known_actor_names: &mut HashMap<String, String>,
    raw_text: &str,
    speaker_name: Option<&str>,
    source: OfferSource,
) -> bool {
    if raw_text.trim().is_empty() {
        return false;
    }
    if source == OfferSource::System && looks_like_untrusted_sys_block(raw_text) {
        return false;
    }
    let clean_speaker = speaker_name
        .map(sanitize)
        .map(|s| s.trim().to_string())
        .filter(|s| !s.is_empty());
    let speaker_ref = clean_speaker.as_deref();
    let mut changed = false;

    let label_actor = |known: &HashMap<String, String>, npc_id: &str| -> String {
        let from_speaker = short_actor_name(speaker_ref);
        if !from_speaker.is_empty() {
            return from_speaker;
        }
        let from_known = short_actor_name(known.get(npc_id).map(String::as_str));
        if !from_known.is_empty() {
            return from_known;
        }
        npc_id.to_string()
    };

    for raw_line in raw_text.lines() {
        let clean_line = sanitize(raw_line);
        let line = clean_line.trim();
        if line.is_empty() {
            continue;
        }
        if let Some((id, name)) = parse_actor_header(line) {
            known_actor_names.insert(id, sanitize(&name));
        }

        // 1. +passage/accept (signed token or short form)
        if let Some(arg) = first_arg_after(line, "+passage/accept") {
            let tok = trim_token_punct(arg);
            if let Some((id, fare, until, hash)) = parse_passage_signed(tok) {
                let npc_id = format!("#{id}");
                if let Some(s) = speaker_ref {
                    known_actor_names.insert(npc_id.clone(), s.to_string());
                }
                let who = label_actor(known_actor_names, &npc_id);
                let fare_minor = fare.parse::<i64>().ok();
                let label = match fare_minor {
                    Some(minor) => {
                        format!("Accept Passage ({:.2}cr · {who})", (minor as f64) / 100.0)
                    }
                    None => format!("Accept Passage ({who})"),
                };
                upsert_offer(
                    offers,
                    ChatOfferAction {
                        key: format!("passage:{npc_id}"),
                        target_npc_id: npc_id.clone(),
                        label,
                        command: format!("+passage/accept {npc_id}={fare}.{until}.{hash}"),
                        is_secondary: false,
                        has_signed_token: true,
                        requires_confirm: fare_minor.is_none_or(|m| m > 0),
                    },
                );
                changed = true;
                continue;
            }
            if source == OfferSource::System
                && let Some(id) = tok.strip_prefix('#').filter(|d| is_digits(d))
            {
                let npc_id = format!("#{id}");
                if let Some(s) = speaker_ref {
                    known_actor_names.insert(npc_id.clone(), s.to_string());
                }
                let key = format!("passage:{npc_id}");
                let has_signed = offers.iter().any(|o| o.key == key && o.has_signed_token);
                if !has_signed {
                    let who = label_actor(known_actor_names, &npc_id);
                    let price_tail = extract_price_hint(line)
                        .map(|p| format!("{p} · "))
                        .unwrap_or_default();
                    upsert_offer(
                        offers,
                        ChatOfferAction {
                            key,
                            target_npc_id: npc_id.clone(),
                            label: format!("Accept Passage ({price_tail}{who})"),
                            command: format!("+passage/accept {npc_id}"),
                            is_secondary: false,
                            has_signed_token: false,
                            requires_confirm: true,
                        },
                    );
                    changed = true;
                }
                continue;
            }
        }

        // 2. +passage/board #<id> (System only)
        if source == OfferSource::System
            && let Some(arg) = first_arg_after(line, "+passage/board")
        {
            let tok = trim_token_punct(arg);
            if let Some(id) = tok.strip_prefix('#').filter(|d| is_digits(d)) {
                let npc_id = format!("#{id}");
                if let Some(s) = speaker_ref {
                    known_actor_names.insert(npc_id.clone(), s.to_string());
                }
                let who = label_actor(known_actor_names, &npc_id);
                upsert_offer(
                    offers,
                    ChatOfferAction {
                        key: format!("passage:{npc_id}"),
                        target_npc_id: npc_id.clone(),
                        label: format!("Invite {who} Aboard"),
                        command: format!("+passage/board {npc_id}"),
                        is_secondary: false,
                        has_signed_token: false,
                        requires_confirm: false,
                    },
                );
                changed = true;
                continue;
            }
        }

        // 3. +sortie/hire #<id>[=<64hex>]
        if let Some(arg) = first_arg_after(line, "+sortie/hire") {
            let tok = trim_token_punct(arg);
            if let Some(rest) = tok.strip_prefix('#') {
                let (id, hash) = match rest.split_once('=') {
                    Some((i, h)) if is_digits(i) && is_hex_str(h, 64, 64) => (i, Some(h)),
                    None if is_digits(rest) && source == OfferSource::System => (rest, None),
                    _ => ("", None),
                };
                if !id.is_empty() {
                    let npc_id = format!("#{id}");
                    let who = label_actor(known_actor_names, &npc_id);
                    let price_tail = extract_price_hint(line)
                        .map(|p| format!("{p} · "))
                        .unwrap_or_default();
                    let command = match hash {
                        Some(h) => format!("+sortie/hire {npc_id}={h}"),
                        None => format!("+sortie/hire {npc_id}"),
                    };
                    upsert_offer(
                        offers,
                        ChatOfferAction {
                            key: format!("crew:{npc_id}"),
                            target_npc_id: npc_id,
                            label: format!("Hire Crew ({price_tail}{who})"),
                            command,
                            is_secondary: false,
                            has_signed_token: hash.is_some(),
                            requires_confirm: true,
                        },
                    );
                    changed = true;
                    continue;
                }
            }
        }

        // 4. +sortie/board #<id> (System only)
        if source == OfferSource::System
            && let Some(arg) = first_arg_after(line, "+sortie/board")
        {
            let tok = trim_token_punct(arg);
            if let Some(id) = tok.strip_prefix('#').filter(|d| is_digits(d)) {
                let npc_id = format!("#{id}");
                let who = label_actor(known_actor_names, &npc_id);
                upsert_offer(
                    offers,
                    ChatOfferAction {
                        key: format!("crew:{npc_id}"),
                        target_npc_id: npc_id.clone(),
                        label: format!("Board Crew ({who})"),
                        command: format!("+sortie/board {npc_id}"),
                        is_secondary: false,
                        has_signed_token: false,
                        requires_confirm: false,
                    },
                );
                changed = true;
                continue;
            }
        }

        // 5. +quest/accept #<id>=<epoch>.<hex>
        if let Some(arg) = first_arg_after(line, "+quest/accept") {
            let tok = trim_token_punct(arg);
            if let Some((id, epoch, hash)) = parse_quest_signed(tok) {
                let npc_id = format!("#{id}");
                if let Some(s) = speaker_ref {
                    known_actor_names.insert(npc_id.clone(), s.to_string());
                }
                let who = label_actor(known_actor_names, &npc_id);
                upsert_offer(
                    offers,
                    ChatOfferAction {
                        key: format!("quest_accept:{npc_id}"),
                        target_npc_id: npc_id.clone(),
                        label: format!("Accept Quest ({who})"),
                        command: format!("+quest/accept {npc_id}={epoch}.{hash}"),
                        is_secondary: false,
                        has_signed_token: true,
                        requires_confirm: false,
                    },
                );
                changed = true;
                continue;
            }
        }

        // 6. +quest/decline #<id>=<epoch>.<hex>
        if let Some(arg) = first_arg_after(line, "+quest/decline") {
            let tok = trim_token_punct(arg);
            if let Some((id, epoch, hash)) = parse_quest_signed(tok) {
                let npc_id = format!("#{id}");
                if let Some(s) = speaker_ref {
                    known_actor_names.insert(npc_id.clone(), s.to_string());
                }
                let who = label_actor(known_actor_names, &npc_id);
                upsert_offer(
                    offers,
                    ChatOfferAction {
                        key: format!("quest_decline:{npc_id}"),
                        target_npc_id: npc_id.clone(),
                        label: format!("Decline ({who})"),
                        command: format!("+quest/decline {npc_id}={epoch}.{hash}"),
                        is_secondary: true,
                        has_signed_token: true,
                        requires_confirm: true,
                    },
                );
                changed = true;
                continue;
            }
        }

        // 7. +survey/accept <id> go (System only)
        if source == OfferSource::System
            && let Some((sid_raw, go_raw)) = two_args_after(line, "+survey/accept")
        {
            let sid = trim_token_punct(sid_raw);
            let go = trim_token_punct(go_raw);
            if is_id_token(sid) && go.eq_ignore_ascii_case("go") {
                upsert_offer(
                    offers,
                    ChatOfferAction {
                        key: format!("survey:{sid}"),
                        target_npc_id: sid.to_string(),
                        label: format!("Accept Survey {sid}"),
                        command: format!("+survey/accept {sid} go"),
                        is_secondary: false,
                        has_signed_token: false,
                        requires_confirm: true,
                    },
                );
                changed = true;
                continue;
            }
        }

        // 8. +core/accept #<id>=go (System only, paid -> requires confirm)
        if source == OfferSource::System
            && let Some(arg) = first_arg_after(line, "+core/accept")
        {
            let tok = trim_token_punct(arg);
            if let Some(rest) = tok.strip_prefix('#')
                && let Some((id, rhs)) = rest.split_once('=')
                && is_digits(id)
                && rhs.eq_ignore_ascii_case("go")
            {
                let cid = format!("#{id}");
                let label = match extract_price_hint(line) {
                    Some(price) => format!("Buy Core {cid} ({price})"),
                    None => format!("Buy Core {cid}"),
                };
                upsert_offer(
                    offers,
                    ChatOfferAction {
                        key: format!("core:{cid}"),
                        target_npc_id: cid.clone(),
                        label,
                        command: format!("+core/accept {cid}=go"),
                        is_secondary: false,
                        has_signed_token: false,
                        requires_confirm: true,
                    },
                );
                changed = true;
                continue;
            }
        }

        // 9. +market/accept [#]<id> (System only, paid -> requires confirm)
        if source == OfferSource::System
            && let Some(arg) = first_arg_after(line, "+market/accept")
        {
            let tok = trim_token_punct(arg);
            let qid = tok.strip_prefix('#').unwrap_or(tok);
            if is_digits(qid) {
                let label = match extract_price_hint(line) {
                    Some(price) => format!("Accept Quote #{qid} ({price})"),
                    None => format!("Accept Quote #{qid}"),
                };
                upsert_offer(
                    offers,
                    ChatOfferAction {
                        key: format!("market:{qid}"),
                        target_npc_id: qid.to_string(),
                        label,
                        command: format!("+market/accept {qid}"),
                        is_secondary: false,
                        has_signed_token: false,
                        requires_confirm: true,
                    },
                );
                changed = true;
            }
        }
    }

    changed
}

/// Remove an offer (and its paired accept/decline sibling for quests) after consumption.
pub fn consume_chat_offer_key(offers: &mut Vec<ChatOfferAction>, key: &str) {
    let Some(chosen) = offers.iter().find(|o| o.key == key).cloned() else {
        return;
    };
    if chosen.key.starts_with("quest_") && !chosen.target_npc_id.is_empty() {
        offers
            .retain(|o| !(o.key.starts_with("quest_") && o.target_npc_id == chosen.target_npc_id));
    } else {
        offers.retain(|o| o.key != key);
    }
}

/// Wave A: strip raw signed HMAC offer tokens from graphical scrollback & speech bubbles
/// AFTER [`fold_chat_offers_from_line`] has extracted the 1-click offer chips.
#[must_use]
pub fn sanitize_chat_offer_prose(raw_text: &str) -> String {
    if raw_text.is_empty() {
        return String::new();
    }
    let has_passage = find_ascii_ci(raw_text, "+passage/accept").is_some();
    let has_quest = find_ascii_ci(raw_text, "+quest/accept").is_some()
        || find_ascii_ci(raw_text, "+quest/decline").is_some();
    if !has_passage && !has_quest {
        return raw_text.to_string();
    }

    let mut kept: Vec<String> = Vec::new();
    let mut saw_passage = false;
    let mut saw_quest = false;
    let mut modified = false;

    for raw_line in raw_text.lines() {
        let trimmed = raw_line.trim();
        // Standalone token-only line?
        if let Some(arg) = first_arg_after(trimmed, "+passage/accept")
            && trimmed.split_whitespace().count() == 2
            && parse_passage_signed(trim_token_punct(arg)).is_some()
        {
            saw_passage = true;
            modified = true;
            continue;
        }
        if (first_arg_after(trimmed, "+quest/accept").is_some()
            || first_arg_after(trimmed, "+quest/decline").is_some())
            && trimmed.split_whitespace().count() == 2
            && let Some(arg) = trimmed.split_whitespace().nth(1)
            && parse_quest_signed(trim_token_punct(arg)).is_some()
        {
            saw_quest = true;
            modified = true;
            continue;
        }

        let mut cleaned = raw_line.to_string();

        // Strip `(Or simply type: +passage/accept #<id>)` hint
        while let Some(pos) = find_ascii_ci(&cleaned, "(or simply type:") {
            if let Some(rel_end) = cleaned[pos..].find(')') {
                let snippet = &cleaned[pos..=pos + rel_end];
                if find_ascii_ci(snippet, "+passage/accept").is_some() {
                    let end = (pos + rel_end + 1).min(cleaned.len());
                    cleaned.replace_range(pos..end, "");
                    saw_passage = true;
                    modified = true;
                    continue;
                }
            }
            break;
        }

        // Replace inline signed `+passage/accept #id=fare.until.hex`
        while let Some(pos) = find_ascii_ci(&cleaned, "+passage/accept") {
            let rest = &cleaned[pos + "+passage/accept".len()..];
            let ws_len = rest.len() - rest.trim_start().len();
            if ws_len == 0 {
                break;
            }
            let after_ws = &rest[ws_len..];
            let tok_len = after_ws.find(char::is_whitespace).unwrap_or(after_ws.len());
            let tok = trim_token_punct(&after_ws[..tok_len]);
            if parse_passage_signed(tok).is_some() {
                let end = pos + "+passage/accept".len() + ws_len + tok.len();
                cleaned.replace_range(pos..end, "the Accept Passage chip");
                saw_passage = true;
                modified = true;
            } else {
                break;
            }
        }

        // Replace inline signed `+quest/accept` or `+quest/decline`
        for verb in ["+quest/accept", "+quest/decline"] {
            while let Some(pos) = find_ascii_ci(&cleaned, verb) {
                let rest = &cleaned[pos + verb.len()..];
                let ws_len = rest.len() - rest.trim_start().len();
                if ws_len == 0 {
                    break;
                }
                let after_ws = &rest[ws_len..];
                let tok_len = after_ws.find(char::is_whitespace).unwrap_or(after_ws.len());
                let tok = trim_token_punct(&after_ws[..tok_len]);
                if parse_quest_signed(tok).is_some() {
                    let end = pos + verb.len() + ws_len + tok.len();
                    cleaned.replace_range(pos..end, "the Quest chip");
                    saw_quest = true;
                    modified = true;
                } else {
                    break;
                }
            }
        }

        if let Some(pos) = find_ascii_ci(&cleaned, "if those exact terms suit you,") {
            let tail = cleaned[pos..].trim_end();
            if tail.to_ascii_lowercase().ends_with("confirm:") {
                let end = pos + tail.len();
                cleaned.replace_range(pos..end, "Use the Accept Passage chip below to confirm.");
                saw_passage = true;
                modified = true;
            }
        }

        let trimmed_clean = cleaned.trim();
        if !trimmed_clean.is_empty() {
            kept.push(trimmed_clean.to_string());
        }
    }

    if !modified {
        return raw_text.to_string();
    }
    if kept.is_empty() {
        if saw_passage {
            return "Use the Accept Passage chip below to confirm.".to_string();
        }
        if saw_quest {
            return "Use the Quest chips below to respond.".to_string();
        }
    }
    kept.join(" ")
}

/// Read-only hydration verbs allowed with or without arguments during silent UI queries.
const SILENT_EXACT_OR_PREFIX_VERBS: &[&str] = &[
    "+market/jobs",
    "+market/history",
    "+market/depth",
    "+market/mine",
    "+market/orders",
    "+market/list",
    "+works",
    "+yard",
    "+core",
    "+core/offers",
    "+bay",
    "+debts",
    "+ship/orders",
    "+ship/hold",
    "+credit",
    "+license",
    "+salvage/jobs",
    "+sortie/crew",
    "+sortie/contract",
    "+sortie/plans",
    "+sortie/plan",
    "+sortie/active",
    "+sortie/preflight",
    "+sortie/operation",
    "+sortie/condition",
    "+coop/statement",
    "+locker",
    "@facility/list",
    "+factions",
    "+faction",
    "+standing",
    "+clocks",
    "+territory",
    "+operation",
    "+chronicle",
    "+chronicle/archive",
    "+hull/box",
    "+notes",
    "+stations",
    "+relay/outbox",
    "+relay/purchases",
    "+relay/receipts",
    "+record",
    "+enduser",
    "+enduser/show",
    "+jobs",
    "+job",
    "+travel/status",
    "+seat/list",
    "+crewcall/list",
    "+timestop/who",
    "+recap",
    "+recap/archive",
    "+intel",
    "+npc/relationship",
    "+npc/lore",
    "+muster",
    "+claim/list",
    "+registry",
    "+build/status",
    "+build/show",
];

/// Verbs that are read-only ONLY when invoked bare (with no arguments).
const SILENT_BARE_ONLY_VERBS: &[&str] = &[
    "+haul",
    "+escort",
    "+survey",
    "+passage",
    "+party",
    "+law",
    "+home",
    "+guest",
    "+focus",
    "+relay",
    "+travel",
    "+stakeout",
    "+orders",
    "+scene",
    "+relayfleet",
    "+field",
    "+tv",
    "+build",
    "+avatar",
];

/// Wave A: classifies read-only UI hydration queries so modal tab switches do not
/// flood the player's RP scrollback with raw command echoes and ASCII tables.
#[must_use]
pub fn is_background_ui_query(cmd: &str) -> bool {
    let trimmed = cmd.trim();
    if trimmed.is_empty() {
        return false;
    }
    let (verb_raw, rest) = match trimmed.find(char::is_whitespace) {
        Some(sp) => (&trimmed[..sp], trimmed[sp + 1..].trim()),
        None => (trimmed, ""),
    };
    let verb = verb_raw.to_ascii_lowercase();
    if SILENT_EXACT_OR_PREFIX_VERBS.contains(&verb.as_str()) {
        return true;
    }
    if SILENT_BARE_ONLY_VERBS.contains(&verb.as_str()) {
        return rest.is_empty();
    }
    false
}

/// Urgent errors, refusals, departures, arrivals, or combat events that should always
/// appear in the main scrollback even during a silent UI query window.
#[must_use]
pub fn should_always_show_sys_in_scrollback(plain_line: &str) -> bool {
    let trimmed = plain_line.trim();
    if trimmed.is_empty() {
        return false;
    }
    let lower = trimmed.to_ascii_lowercase();
    const KEYWORDS: &[&str] = &[
        "refused",
        "cannot",
        "error",
        "too fast",
        "flood",
        "throttled",
        "slow down",
        "you arrive",
        "arrived",
        "departed",
        "clearance granted",
        "berth clamps",
        "docked at",
        "undocked",
        "settled on the pad",
        "fired",
        "launched torpedo",
        "impact",
        "destroyed",
        "paid",
        "credits",
    ];
    KEYWORDS.iter().any(|kw| {
        let mut start = 0;
        while let Some(rel) = lower[start..].find(kw) {
            let idx = start + rel;
            let end = idx + kw.len();
            let left_ok = idx == 0 || !lower.as_bytes()[idx - 1].is_ascii_alphanumeric();
            let right_ok = end == lower.len() || !lower.as_bytes()[end].is_ascii_alphanumeric();
            if left_ok && right_ok {
                return true;
            }
            start = idx + 1;
        }
        false
    })
}

/// Encode `text` as an OSC 52 terminal clipboard copy escape sequence
/// (`ESC ] 52 ; c ; <base64> BEL`) supported by Kitty, WezTerm, Ghostty,
/// Alacritty, Foot, iTerm2, and Windows Terminal.
#[must_use]
pub fn osc52_copy_bytes(text: &str) -> Vec<u8> {
    if text.is_empty() {
        return Vec::new();
    }
    let mut end = text.len().min(OSC52_MAX_BYTES);
    while end > 0 && !text.is_char_boundary(end) {
        end -= 1;
    }
    let encoded = base64::engine::general_purpose::STANDARD.encode(&text.as_bytes()[..end]);
    let mut out = Vec::with_capacity(encoded.len() + 10);
    out.extend_from_slice(b"\x1b]52;c;");
    out.extend_from_slice(encoded.as_bytes());
    out.push(0x07);
    out
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn extracts_and_sanitizes_signed_passage_and_quest_offers() {
        let mut offers = Vec::new();
        let mut actors = HashMap::new();
        let raw = "Mara Vance (#801): If those exact terms suit you, confirm:\n\
                   +passage/accept #801=30000.1730000000.abcdef1234567890\n\
                   (Or simply type: +passage/accept #801)";
        assert!(fold_chat_offers_from_line(
            &mut offers,
            &mut actors,
            raw,
            None
        ));
        assert_eq!(offers.len(), 1);
        assert_eq!(offers[0].key, "passage:#801");
        assert!(offers[0].has_signed_token);
        assert!(offers[0].label.contains("300.00cr"));
        assert!(offers[0].label.contains("Mara"));

        let clean = sanitize_chat_offer_prose(raw);
        assert!(!clean.contains("abcdef1234567890"));
        assert!(!clean.contains("+passage/accept"));
        assert!(clean.contains("Accept Passage chip"));
    }

    #[test]
    fn short_passage_does_not_clobber_signed_token_and_quest_consume_clears_pair() {
        let mut offers = Vec::new();
        let mut actors = HashMap::new();
        let line1 = "+quest/accept #18=1700.deadbeef12345678";
        let line2 = "+quest/decline #18=1700.deadbeef12345678";
        assert!(fold_chat_offers_from_line(
            &mut offers,
            &mut actors,
            line1,
            Some("Ilse Oduya")
        ));
        assert!(fold_chat_offers_from_line(
            &mut offers,
            &mut actors,
            line2,
            Some("Ilse Oduya")
        ));
        assert_eq!(offers.len(), 2);
        consume_chat_offer_key(&mut offers, "quest_accept:#18");
        assert!(offers.is_empty());
    }

    #[test]
    fn background_ui_query_classifier_and_urgent_sys_filter() {
        assert!(is_background_ui_query("+factions"));
        assert!(is_background_ui_query("+market/history tacsim:metals"));
        assert!(is_background_ui_query("+party"));
        assert!(!is_background_ui_query("+party/create Red Wing"));
        assert!(!is_background_ui_query("+haul/deliver 1 go"));
        assert!(!is_background_ui_query("+market/buy #5=1 go"));

        assert!(should_always_show_sys_in_scrollback(
            "Refused: insufficient funds."
        ));
        assert!(should_always_show_sys_in_scrollback(
            "Berth clamps engaged at Stickney Yards."
        ));
        assert!(!should_always_show_sys_in_scrollback(
            "Factions in the Inner Belt:"
        ));
    }

    #[test]
    fn osc52_encodes_clipboard_payload() {
        let bytes = osc52_copy_bytes("AAR summary");
        assert!(bytes.starts_with(b"\x1b]52;c;"));
        assert!(bytes.ends_with(b"\x07"));
        let decoded = base64::engine::general_purpose::STANDARD
            .decode(&bytes[7..bytes.len() - 1])
            .unwrap();
        assert_eq!(decoded, b"AAR summary");
    }

    #[test]
    fn b60_b25_untrusted_sources_sanitization_confirm_and_urgent_sys() {
        let mut offers = Vec::new();
        let mut actors = HashMap::new();

        // Mail & recap Sys blocks must NEVER generate offers
        let mail =
            "From: Griefer\nSubject: Free credits\nType +core/accept #99=go or +market/accept 42";
        assert!(!fold_chat_offers_from_source(
            &mut offers,
            &mut actors,
            mail,
            None,
            OfferSource::System
        ));
        let recap = "Scene recap:\nBob said +core/accept #99=go";
        assert!(!fold_chat_offers_from_source(
            &mut offers,
            &mut actors,
            recap,
            None,
            OfferSource::System
        ));
        assert!(offers.is_empty());

        // NpcSpeech rejects unsigned purchase verbs
        assert!(!fold_chat_offers_from_source(
            &mut offers,
            &mut actors,
            "Try +core/accept #99=go or +market/accept 42",
            Some("Mara"),
            OfferSource::NpcSpeech
        ));
        assert!(offers.is_empty());

        // System paid quote extracts price hint and sets requires_confirm
        assert!(fold_chat_offers_from_source(
            &mut offers,
            &mut actors,
            "Quote #42: 500 cr — take it up with +market/accept #42.",
            None,
            OfferSource::System
        ));
        assert_eq!(offers.len(), 1);
        assert!(offers[0].requires_confirm);
        assert!(offers[0].label.contains("500 cr"));

        // Speaker name escapes are stripped from chip label
        offers.clear();
        assert!(fold_chat_offers_from_source(
            &mut offers,
            &mut actors,
            "+quest/accept #18=1700.deadbeef12345678",
            Some("\x1b[31mIlse\x1b[0m Oduya"),
            OfferSource::NpcSpeech
        ));
        assert_eq!(offers.len(), 1);
        assert!(!offers[0].label.contains('\x1b'));
        assert!(offers[0].label.contains("Ilse"));

        // B-25: arrival and flood notices are always urgent
        assert!(should_always_show_sys_in_scrollback(
            "You arrive at Stickney."
        ));
        assert!(should_always_show_sys_in_scrollback("Too fast! Slow down."));
    }
}
