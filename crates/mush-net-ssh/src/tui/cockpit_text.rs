//! **The text cockpit** (2026-10-22, the owner: "the player is going to need
//! to be able to read and send chat messages while navigating … the bottom
//! third could all be actual terminal text"): the screen the pixel view
//! draws around its picture.
//!
//! - Row 1: the view's status line.
//! - The top two-thirds of the rest ([`super::pixel::picture_area`]): the
//!   picture, the flight HUD alone over it (heading tape, reticle, speed
//!   bar). The text frame clears those cells and never writes into them.
//! - The text panel: the **armour doll** in Unicode blocks coloured by what
//!   is left of each part, the **weapons** (ready or cycling, rounds, the
//!   hit chance) under the **heat** bar, the **contacts** with an arrow for
//!   where each one lies from the camera, and a column of the arena's
//!   **notices** over the **comms** (the scrollback: says, poses,
//!   channels), so chat is read while flying.
//! - The chat line: Enter opens it and it owns the keys (typing never
//!   steers) until Enter sends the line and goes back to flying, or Esc goes
//!   back keeping the draft.
//! - The key legend.
//!
//! Everything here is a pure function of the cockpit frame and what the
//! app hands it; the app (`TuiApp::draw_pixel`) wires in the scrollback,
//! the notices ring and the line.

use ratatui::Frame;
use ratatui::layout::{Constraint, Layout, Position, Rect};
use ratatui::style::{Color, Modifier, Style};
use ratatui::text::{Line, Span};
use ratatui::widgets::{Block, Borders, Paragraph, Wrap};
use serde_json::Value;

use mush_pixel::look;

use super::fit::{cut, cut_line};
use super::pixel::picture_area;
use super::render::{
    NOT_IN_A_COCKPIT, PaneRows, readiness_word, rule_summary_lines, score_words, section_words,
};

/// The armour column's width: the doll and a section a row.
const ARMOUR_W: u16 = 26;
/// A mount's row whole, with its odds.
const MOUNT_ROW_W: u16 = 33;
/// A contact's row to its bearing.
const CONTACT_ROW_W: u16 = 27;
/// The arena notices shown over the comms, at most.
const NOTICE_ROWS: u16 = 3;
/// What the chat line starts with.
pub const CHAT_PROMPT: &str = "\u{203a} ";
/// The chat line's key legend.
pub const CHAT_LEGEND: &str = "Enter: send and fly   Esc: back to flying (keeps the draft)   \u{2191}/\u{2193}: history   ^]: detach";

/// The screen's rows while the view is open.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Areas {
    /// The status line.
    pub status: Rect,
    /// The picture's rows (the picture is centred across them).
    pub picture: Rect,
    /// The text panel.
    pub panel: Rect,
    /// The chat line.
    pub input: Rect,
    /// The key legend.
    pub legend: Rect,
}

/// Where everything goes in `area`, the whole terminal: the picture's rows
/// are [`picture_area`]'s, so the text never touches the picture.
#[must_use]
pub fn areas(area: Rect) -> Areas {
    let (_, _, _, picture_rows) = picture_area(area.width, area.height);
    let [status, picture, panel, input, legend] = Layout::vertical([
        Constraint::Length(1),
        Constraint::Length(picture_rows),
        Constraint::Min(0),
        Constraint::Length(1),
        Constraint::Length(1),
    ])
    .areas(area);
    Areas {
        status,
        picture,
        panel,
        input,
        legend,
    }
}

/// What the panel draws from.
pub struct Panel<'a> {
    /// The held `arena.cockpit` frame.
    pub cockpit: Option<&'a Value>,
    /// The camera's heading, millidegrees (the contacts' arrows).
    pub camera_mdeg: i64,
    /// Milliseconds elapsed since the held `arena.cockpit` frame arrived
    /// (for smooth sub-pulse weapon cooldown countdowns).
    pub elapsed_ms: i64,
    /// Whether the terminal shows UTF-8.
    pub utf8: bool,
}

/// Draw the text panel into `area`: armour, weapons and heat, contacts, and
/// the notices over the comms. `notices(w, h)` is the arena's notices ring
/// that fits `w` by `h`; `comms(area)` is told where the scrollback goes.
pub fn draw_panel(
    frame: &mut Frame<'_>,
    area: Rect,
    panel: &Panel<'_>,
    notices: &dyn Fn(u16, u16) -> PaneRows,
    comms: &dyn Fn(Rect),
) {
    if area.height < 2 {
        return;
    }
    let seated = panel
        .cockpit
        .filter(|c| c.get("seated").and_then(Value::as_bool) != Some(false));
    // Waves X–LR: render a 1-row tactical banner at the top of the panel when
    // wrecked, critical alerts, locked dossier, EW/ECM, or `ship_sim` drill telemetry exist.
    let area = if area.height >= 5
        && let Some(c) = seated
        && let Some(strip) = ground_tactical_strip(c)
    {
        let [top_strip, rest] =
            Layout::vertical([Constraint::Length(1), Constraint::Min(0)]).areas(area);
        frame.render_widget(Paragraph::new(strip), top_strip);
        rest
    } else {
        area
    };
    let detachment = seated
        .and_then(|c| c.get("detachment"))
        .and_then(super::detachment::decode);
    let (armour, weapons, contacts, talk) = if let Some(detachment) = &detachment {
        let [armour, weapons, contacts, roster, talk] = Layout::horizontal([
            Constraint::Length(ARMOUR_W),
            Constraint::Fill(3),
            Constraint::Fill(3),
            Constraint::Fill(4),
            Constraint::Fill(4),
        ])
        .spacing(1)
        .areas(area);
        // Keep the recipient's current order above the roster at short terminal
        // heights. The text cockpit has the complete, wrapped command strings.
        let mut lines = vec![Line::from("p: roster + commands")];
        lines.extend(detachment.order_lines().into_iter().map(Line::from));
        lines.extend(
            detachment
                .lines()
                .into_iter()
                .take(detachment.slots.len() + 1)
                .map(Line::from),
        );
        column(frame, roster, "DETACHMENT", lines, false);
        (armour, weapons, contacts, talk)
    } else {
        let rest = area.width.saturating_sub(ARMOUR_W + 3);
        let column = |widest: u16| Constraint::Length((rest * 3 / 10).max(widest));
        let [armour, weapons, contacts, talk] = Layout::horizontal([
            Constraint::Length(ARMOUR_W),
            column(MOUNT_ROW_W),
            column(CONTACT_ROW_W),
            Constraint::Min(0),
        ])
        .spacing(1)
        .areas(area);
        (armour, weapons, contacts, talk)
    };
    let (armour_lines, weapon_lines, contact_lines, title) = match seated {
        Some(c) => (
            armour_rows(c, panel.utf8, usize::from(armour.height.saturating_sub(1))),
            if panel.elapsed_ms == 0 {
                weapon_rows(c, panel.utf8)
            } else {
                weapon_rows_with_elapsed(c, panel.utf8, panel.elapsed_ms)
            },
            contact_rows(c, panel.camera_mdeg, panel.utf8),
            format!(
                "CONTACTS ({})",
                c.get("contacts")
                    .and_then(Value::as_array)
                    .map_or(0, Vec::len)
            ),
        ),
        None => (
            vec![dim(NOT_IN_A_COCKPIT)],
            Vec::new(),
            Vec::new(),
            "CONTACTS".to_string(),
        ),
    };
    let armour_title = seated
        .and_then(|c| c.get("callsign").and_then(Value::as_str))
        .map_or_else(
            || "ARMOR".to_string(),
            |cs| {
                let power = seated
                    .and_then(|c| c.get("power").and_then(Value::as_str))
                    .unwrap_or("?");
                let hull_tag = seated
                    .and_then(super::ground_tactics::compute_own_hull_integrity_pct)
                    .map(|p| format!(" {p}%"))
                    .unwrap_or_default();
                format!("ARMOR {cs} {power}{hull_tag}")
            },
        );
    let weapons_title = seated
        .and_then(super::ground_tactics::evaluate_thermal_telemetry)
        .filter(|t| t.ready_volley_heat > 0)
        .map_or_else(
            || "WEAPONS / HEAT".to_string(),
            |t| {
                if t.volley_would_overheat {
                    format!("WEAPONS / HEAT (+{} HOT!)", t.ready_volley_heat)
                } else {
                    format!(
                        "WEAPONS / HEAT (+{} -> {}%)",
                        t.ready_volley_heat, t.volley_projected_pct
                    )
                }
            },
        );
    column(frame, armour, &armour_title, armour_lines, false);
    column(frame, weapons, &weapons_title, weapon_lines, false);
    column(frame, contacts, &title, contact_lines, false);

    // The notices over the comms.
    let inner_h = talk.height.saturating_sub(1);
    let notice_h = if inner_h >= 9 { NOTICE_ROWS } else { 1 }.min(inner_h / 2);
    let [notice_area, comms_area] =
        Layout::vertical([Constraint::Length(notice_h + 1), Constraint::Min(0)]).areas(talk);
    let notice_lines: Vec<Line<'static>> = notices(notice_area.width, notice_h)
        .rows
        .into_iter()
        .map(|r| r.line)
        .collect();
    column(frame, notice_area, "NOTICES", notice_lines, true);
    let block = header("COMMS");
    let inner = block.inner(comms_area);
    frame.render_widget(block, comms_area);
    comms(inner);
}

/// **The chart's text panel** (doc 21 cut G.5b): under the orbital view,
/// the chart's own passages-and-window rows (`table(w, h)`, the chart
/// screen's right pane) beside the comms (`comms(area)`, the scrollback).
pub fn draw_chart_panel(
    frame: &mut Frame<'_>,
    area: Rect,
    table: &dyn Fn(u16, u16) -> PaneRows,
    comms: &dyn Fn(Rect),
) {
    if area.height < 2 {
        return;
    }
    let [left, right] = Layout::horizontal([Constraint::Fill(3), Constraint::Fill(2)])
        .spacing(1)
        .areas(area);
    let rows: Vec<Line<'static>> = table(left.width, left.height.saturating_sub(1))
        .rows
        .into_iter()
        .map(|r| r.line)
        .collect();
    column(frame, left, "PASSAGES", rows, false);
    let block = header("COMMS");
    let inner = block.inner(right);
    frame.render_widget(block, right);
    comms(inner);
}

/// What the space panel's mounts column says when the feed has no fire rows: outside a
/// space bubble, or before the first frame.
pub const NO_SPACE_FIRE: &str = "No mounts to show: you are not aboard a ship in a space bubble.";

/// **The space panel's fire rows** (doc 49 unit CC.9): [`mush_pixel::space_cockpit::fire_rows`]
/// of the `space.cockpit` feed's `fire` object, the words `+tac/status` prints, coloured by
/// what each says at a glance. No row carries odds: space has no chance roll.
#[must_use]
pub fn space_fire_lines(space: Option<&Value>) -> Vec<Line<'static>> {
    use mush_pixel::space_cockpit::{FireTone, fire_rows};
    let Some(fire) = space
        .and_then(|feed| feed.get("fire"))
        .filter(|fire| fire.is_object())
    else {
        return vec![dim(NO_SPACE_FIRE)];
    };
    fire_rows(fire)
        .into_iter()
        .map(|row| {
            let style = match row.tone {
                FireTone::Head => Style::default().fg(Color::DarkGray),
                FireTone::Ready => Style::default().fg(Color::Green),
                FireTone::Cycling => Style::default(),
                FireTone::Held => Style::default().fg(Color::Yellow),
                FireTone::Lock => Style::default().add_modifier(Modifier::BOLD),
            };
            Line::from(Span::styled(row.text, style))
        })
        .collect()
}

/// **The space cockpit's text panel** (doc 49 unit CC.9): under the canopy or the holotank,
/// the fire rows ([`space_fire_lines`] of the `space.cockpit` feed, `space`) beside the comms
/// (`comms(area)`, the scrollback). A mount row is at most 67 columns at its widest fill,
/// so at the 120-column floor it never wraps; the lock row wraps inside its column.
#[allow(dead_code)]
pub fn draw_space_panel(
    frame: &mut Frame<'_>,
    area: Rect,
    space: Option<&Value>,
    comms: &dyn Fn(Rect),
) {
    draw_space_panel_full(
        frame,
        area,
        super::pixel::PictureKind::SpaceCockpit,
        space,
        0,
        None,
        None,
        None,
        None,
        comms,
    );
}

/// Waves Z–LR full context-aware Space Bridge / Holotank / 6-DOF Docking bottom panel:
/// - Top 1-row tactical alert / torpedo threat / docking gate / mining collar strip
/// - The bridge in a row of its own: the player's station, the tow, and what the ship is doing
/// - What keeps the ship beside a disabled one, while something does, `space_age_s` after the frame
/// - Left column: Mounts & Vitals (or 6-DOF Docking 5-Gate + Angular Rate + Coaching telemetry)
/// - Middle column: Orbital Contacts (range, closing speed, altitude delta, burn G, tags) + Engagement Log
/// - Right column: Comms (the scrollback)
#[allow(clippy::too_many_arguments)]
pub fn draw_space_panel_full(
    frame: &mut Frame<'_>,
    area: Rect,
    kind: super::pixel::PictureKind,
    space: Option<&Value>,
    space_age_s: u64,
    holotank: Option<&Value>,
    docking_session: Option<&mush_pixel::docking::DockingClientSession>,
    docking_feed: Option<&Value>,
    space_log: Option<&super::space_tactics::SpaceEngagementLog>,
    comms: &dyn Fn(Rect),
) {
    use super::space_tactics as st;

    if area.height < 2 {
        return;
    }
    let snap = space.map(st::SpaceFireSnapshot::decode).unwrap_or_default();
    let docking_active = docking_session.is_some()
        || kind == super::pixel::PictureKind::Docking
            && docking_feed
                .and_then(|d| d.get("session_id").and_then(Value::as_str))
                .is_some_and(|s| !s.is_empty());
    let contacts = st::extract_orbital_contacts(space, holotank);
    let torp = st::summarize_torpedo_threat(&snap, space, holotank, docking_active);
    let alerts = st::evaluate_space_alerts(&snap);

    // Top 1-row Space Tactical Strip when height permits.
    let area = if area.height >= 5 && (space.is_some() || docking_session.is_some()) {
        let [top_strip, rest] =
            Layout::vertical([Constraint::Length(1), Constraint::Min(0)]).areas(area);
        let mut spans: Vec<Span<'static>> = Vec::new();
        if let Some(alert) = alerts.first() {
            let (fg, bg) = match alert.severity {
                st::SpaceAlertSeverity::Danger => (Color::Black, Color::Red),
                st::SpaceAlertSeverity::Warn => (Color::Black, Color::Yellow),
            };
            spans.push(Span::styled(
                format!(" {} {} ", alert.label, alert.detail),
                Style::default().fg(fg).bg(bg).add_modifier(Modifier::BOLD),
            ));
            spans.push(Span::raw("  "));
        }
        if torp.inbound_count > 0 {
            let tti = torp
                .min_inbound_tti_s
                .map(|t| format!(" T-{t:.0}s"))
                .unwrap_or_default();
            let pdc = torp
                .pdc_warning
                .map(|w| format!(" {w}"))
                .unwrap_or_default();
            spans.push(Span::styled(
                format!(" TORP IN: {}{tti}{pdc} ", torp.inbound_count),
                Style::default()
                    .fg(Color::Black)
                    .bg(Color::LightRed)
                    .add_modifier(Modifier::BOLD),
            ));
            spans.push(Span::raw("  "));
        }
        if let Some(hull) = snap.hull_pct {
            let col = if hull <= 0 {
                Color::DarkGray
            } else if hull < 30 {
                Color::Red
            } else if hull < 70 {
                Color::Yellow
            } else {
                Color::Green
            };
            spans.push(Span::styled(
                format!("Hull:{hull}% "),
                Style::default().fg(col).add_modifier(Modifier::BOLD),
            ));
        }
        if let Some(hp) = snap.heat_pct() {
            let col = if hp >= 85 {
                Color::Red
            } else if hp >= 60 {
                Color::Yellow
            } else {
                Color::Cyan
            };
            spans.push(Span::styled(
                format!("Heat:{hp}% "),
                Style::default().fg(col),
            ));
        }
        if let Some(damage) = snap.damage_text() {
            spans.push(Span::styled(
                format!("Damage: {damage}  "),
                Style::default().fg(Color::LightRed),
            ));
        }
        if let Some(dv) = snap.delta_v_mps {
            let col = if dv <= 0.0 {
                Color::Red
            } else if dv < 100.0 {
                Color::Yellow
            } else {
                Color::Green
            };
            spans.push(Span::styled(
                format!("dV:{dv:.0}m/s "),
                Style::default().fg(col),
            ));
        }
        if snap.thrust_permille > 0 {
            spans.push(Span::styled(
                format!("Thr:{}% ", snap.thrust_permille / 10),
                Style::default().fg(Color::LightYellow),
            ));
        }
        if let Some(pdc) = snap.pdc_mode {
            spans.push(Span::styled(
                format!("PDC:{} ", pdc.label()),
                Style::default().fg(if pdc == st::SpacePdcMode::Auto {
                    Color::Green
                } else {
                    Color::Yellow
                }),
            ));
        }
        spans.push(Span::styled(
            format!("EMCON:{}", snap.emcon),
            Style::default().fg(Color::Gray),
        ));
        if let Some(bloom) = snap.mining.as_ref().and_then(|m| m.bloom_permille)
            && bloom > 0
        {
            spans.push(Span::styled(
                format!("  |  Mining bloom:{}%", (bloom + 5) / 10),
                Style::default().fg(Color::Yellow),
            ));
        }
        if let Some(m) = &snap.mining
            && let Some(rock) = m.matched_rock.as_deref().or(m.approaching_rock.as_deref())
        {
            spans.push(Span::styled(
                format!("  |  Mining:{rock} Drones:{}", m.active_drones),
                Style::default().fg(Color::LightCyan),
            ));
        }
        frame.render_widget(Paragraph::new(Line::from(spans)), top_strip);
        rest
    } else {
        area
    };
    // In a fight the strip fills all of the 120 columns, and no other place shows the bridge.
    let area = if let Some(bridge) = snap.bridge.text().filter(|_| area.height >= 4) {
        let [row, rest] = Layout::vertical([Constraint::Length(1), Constraint::Min(0)]).areas(area);
        let gray = Style::default().fg(Color::Gray);
        frame.render_widget(Paragraph::new(Span::styled(bridge, gray)), row);
        rest
    } else {
        area
    };

    let wait = space.and_then(|space| {
        let words = st::voyage_wait_words(space, space_age_s)?;
        let open = super::space_orders::order_refusal(Some(space), "+helm/resume").is_none();
        Some(
            words
                + if open {
                    " +helm/resume goes on now."
                } else {
                    ""
                },
        )
    });
    let area = if let Some(wait) = wait.filter(|_| area.height >= 4) {
        let [row, rest] = Layout::vertical([Constraint::Length(1), Constraint::Min(0)]).areas(area);
        let bold = Style::default().add_modifier(Modifier::BOLD);
        frame.render_widget(Paragraph::new(Span::styled(wait, bold)), row);
        rest
    } else {
        area
    };

    let has_contacts_or_log = !contacts.is_empty()
        || space_log.is_some_and(|l| !l.entries().is_empty())
        || kind == super::pixel::PictureKind::Docking;

    if kind == super::pixel::PictureKind::Docking {
        let [left, right] = Layout::horizontal([Constraint::Fill(3), Constraint::Fill(2)])
            .spacing(1)
            .areas(area);
        let mut dock_lines: Vec<Line<'static>> = Vec::new();
        if let Some(s) = docking_session {
            let tel = st::evaluate_docking_telemetry(
                &s.pose,
                [s.pitch_rate_mdeg_s, s.yaw_rate_mdeg_s, s.roll_rate_mdeg_s],
                s.frames_stepped(),
                mush_pixel::docking::MAX_DOCKING_CLIENT_TAPE_FRAMES,
            );
            let gate = |ok: bool, name: &str| {
                Span::styled(
                    format!(" [{name}] "),
                    Style::default()
                        .fg(if ok { Color::Black } else { Color::Yellow })
                        .bg(if ok { Color::Green } else { Color::DarkGray })
                        .add_modifier(Modifier::BOLD),
                )
            };
            dock_lines.push(Line::from(vec![
                Span::raw(format!("Gates {}/5: ", tel.gates_green)),
                gate(tel.lat_ok, "LAT"),
                Span::raw(" "),
                gate(tel.att_ok, "ATT"),
                Span::raw(" "),
                gate(tel.roll_ok, "ROLL"),
                Span::raw(" "),
                gate(tel.clos_ok, "CLOS"),
                Span::raw(" "),
                gate(tel.rng_ok, "RNG"),
            ]));
            dock_lines.push(Line::from(format!(
                "Offset: dx {:+}mm dy {:+}mm dz {}mm  |  Vel: vx {:+} vy {:+} vz {:+} mm/s",
                s.pose.dx_mm,
                s.pose.dy_mm,
                s.pose.dz_mm,
                s.pose.vx_mmps,
                s.pose.vy_mmps,
                s.pose.vz_mmps
            )));
            dock_lines.push(Line::from(format!(
                "Att: P {:+.1}° Y {:+.1}° R {:+.1}°  |  Rates: {:+.2}/{:+.2}/{:+.2} °/s  Damp:{}",
                s.pose.pitch_mdeg as f64 / 1000.0,
                s.pose.yaw_mdeg as f64 / 1000.0,
                s.pose.roll_mdeg as f64 / 1000.0,
                s.pitch_rate_mdeg_s as f64 / 1000.0,
                s.yaw_rate_mdeg_s as f64 / 1000.0,
                s.roll_rate_mdeg_s as f64 / 1000.0,
                if s.dampeners_on { "Coupled" } else { "Free" }
            )));
            let eta = tel
                .touchdown_eta_s
                .map(|e| format!("Contact ETA {e:.1}s  |  "))
                .unwrap_or_default();
            dock_lines.push(Line::from(Span::styled(
                format!(
                    "{eta}Tape {:.0}s left  |  Coach: {}",
                    tel.remaining_sec, tel.coach_hint
                ),
                Style::default()
                    .fg(if tel.collar_scrape_danger || tel.overspeed {
                        Color::LightRed
                    } else if tel.capture_ready {
                        Color::Green
                    } else {
                        Color::Yellow
                    })
                    .add_modifier(Modifier::BOLD),
            )));
            let [tp, ty, tr] = s.target_tumble_mdeg_s;
            if tp != 0 || ty != 0 || tr != 0 {
                dock_lines.push(Line::from(Span::styled(
                    format!(
                        "Target Tumble: P {:+.2} Y {:+.2} R {:+.2} °/s",
                        tp as f64 / 1000.0,
                        ty as f64 / 1000.0,
                        tr as f64 / 1000.0
                    ),
                    Style::default().fg(Color::LightMagenta),
                )));
            }
        } else {
            dock_lines.push(dim(
                "No active 6-DOF docking session. Use +helm/dock <port|target> to align.",
            ));
        }
        column(frame, left, "6-DOF DOCKING TELEMETRY", dock_lines, true);
        let block = header("COMMS");
        let inner = block.inner(right);
        frame.render_widget(block, right);
        comms(inner);
        return;
    }

    if has_contacts_or_log && area.width >= 100 {
        // Where there is room, a mount has one row.
        let mounts = if area.width >= 144 {
            Constraint::Length(67)
        } else {
            Constraint::Fill(3)
        };
        let [left, mid, right] =
            Layout::horizontal([mounts, Constraint::Fill(3), Constraint::Fill(2)])
                .spacing(1)
                .areas(area);
        column(frame, left, "MOUNTS", space_fire_lines(space), true);
        let mut mid_lines: Vec<Line<'static>> = Vec::new();
        // B-145: torpedoes are summarized in the dedicated torpedo threat strip and should
        // not crowd the Orbital Contacts table.
        let listed: Vec<_> = contacts.iter().filter(|c| !c.is_torpedo()).collect();
        for c in listed.iter().take(6) {
            let col = if c.is_derelict() {
                Color::Green
            } else if c.is_rock() {
                Color::Yellow
            } else if c.is_friendly() {
                Color::LightBlue
            } else if c.is_hostile() {
                Color::Red
            } else {
                Color::White
            };
            let tag = if c.locked {
                " [LOCK]".to_string()
            } else {
                c.non_threat_word()
                    .map_or_else(String::new, |word| format!(" [{word}]"))
            };
            let burn = if c.burn_g >= 0.05 {
                format!(" {:.1}G", c.burn_g)
            } else {
                String::new()
            };
            let dz = if c.dz_km.abs() >= 1.0 {
                if c.dz_km > 0.0 {
                    format!(" ↑{:.0}k", c.dz_km)
                } else {
                    format!(" ↓{:.0}k", -c.dz_km)
                }
            } else {
                String::new()
            };
            mid_lines.push(Line::from(Span::styled(
                format!(
                    "{:<12} {:>6.1}km {:>+5.0}m/s{burn}{dz}{tag}",
                    cut(&c.label, 12),
                    c.range_km,
                    c.closing_mps,
                ),
                Style::default().fg(col).add_modifier(if c.locked {
                    Modifier::BOLD
                } else {
                    Modifier::empty()
                }),
            )));
        }
        if let Some(log) = space_log
            && !log.entries().is_empty()
        {
            mid_lines.push(dim("--- Engagement Log (L: copy) ---"));
            for ev in log.entries().iter().rev().take(3) {
                let col = match ev.category {
                    st::SpaceEventCategory::Weapon => Color::Yellow,
                    st::SpaceEventCategory::Pdc => Color::Cyan,
                    st::SpaceEventCategory::Alert => Color::LightRed,
                };
                mid_lines.push(Line::from(Span::styled(
                    ev.text.clone(),
                    Style::default().fg(col),
                )));
            }
        }
        if mid_lines.is_empty() {
            mid_lines.push(dim("(no orbital contacts)"));
        }
        column(
            frame,
            mid,
            &format!("Orbital Contacts ({})", listed.len()),
            mid_lines,
            true,
        );
        let block = header("COMMS");
        let inner = block.inner(right);
        frame.render_widget(block, right);
        comms(inner);
    } else {
        let [left, right] = Layout::horizontal([Constraint::Fill(3), Constraint::Fill(2)])
            .spacing(1)
            .areas(area);
        column(frame, left, "MOUNTS", space_fire_lines(space), true);
        let block = header("COMMS");
        let inner = block.inner(right);
        frame.render_widget(block, right);
        comms(inner);
    }
}

/// One titled pane of [`draw_replay_panel`]: its title and its rows at a
/// width and height.
pub type TitledPane<'a> = (&'a str, &'a dyn Fn(u16, u16) -> PaneRows);

/// **The replay's panel** (doc 21 cut G.8): under the replay picture, the
/// replay's own panes as screen 0 draws them at the keyframe the picture
/// stands at or after — the match's sentences, the shots, the wrecks — and
/// the comms.
pub fn draw_replay_panel(
    frame: &mut Frame<'_>,
    area: Rect,
    panes: &[TitledPane<'_>],
    comms: &dyn Fn(Rect),
) {
    if area.height < 2 {
        return;
    }
    let [left, right] = Layout::horizontal([Constraint::Fill(8), Constraint::Fill(3)])
        .spacing(1)
        .areas(area);
    let cols = Layout::horizontal(panes.iter().map(|_| Constraint::Fill(1)))
        .spacing(1)
        .split(left);
    for ((title, rows), col) in panes.iter().zip(cols.iter()) {
        let lines: Vec<Line<'static>> = rows(col.width, col.height.saturating_sub(1))
            .rows
            .into_iter()
            .map(|r| r.line)
            .collect();
        column(frame, *col, title, lines, true);
    }
    let block = header("COMMS");
    let inner = block.inner(right);
    frame.render_widget(block, right);
    comms(inner);
}

/// Compact 1-row Waves X–LR tactical strip above the ground pixel panel columns:
/// Wreck Debrief CTA, prioritized Critical Alerts, Locked Target Dossier, EW/ECM/Armor Quads,
/// Force Balance, and Onboard `ship_sim` drill/PAR/transit telemetry.
#[must_use]
pub fn ground_tactical_strip(cockpit: &Value) -> Option<Line<'static>> {
    use super::ground_tactics as gt;

    if gt::is_ground_wrecked(cockpit) {
        return Some(Line::from(vec![
            Span::styled(
                " Hull Wrecked · Optics Offline ",
                Style::default()
                    .fg(Color::Black)
                    .bg(Color::Red)
                    .add_modifier(Modifier::BOLD),
            ),
            Span::styled(
                "  [W] Copy Debrief   [p] Text Cockpit   [Ctrl+K] Exit Pod",
                Style::default().fg(Color::Yellow),
            ),
        ]));
    }

    let mut spans: Vec<Span<'static>> = Vec::new();
    let alerts = gt::evaluate_ground_alerts(cockpit);
    if let Some(top) = alerts.first() {
        let (fg, bg) = match top.severity {
            gt::AlertSeverity::Critical => (Color::Black, Color::Red),
            gt::AlertSeverity::Warn => (Color::Black, Color::Yellow),
            gt::AlertSeverity::Info => (Color::Black, Color::Cyan),
        };
        let mut msg = format!(" {} ", top.label);
        if let Some(act) = &top.action_label {
            msg.push_str(&format!("({act}) "));
        }
        spans.push(Span::styled(
            msg,
            Style::default().fg(fg).bg(bg).add_modifier(Modifier::BOLD),
        ));
    }

    if let Some(dos) = gt::evaluate_locked_dossier(cockpit) {
        if !spans.is_empty() {
            spans.push(Span::raw("  "));
        }
        let mut d = format!(
            "Lock {} {} {:.0}m {} {}",
            dos.designator, dos.class_name, dos.range_m, dos.clock, dos.arc
        );
        if !dos.aspect.is_empty() {
            d.push_str(&format!(" [{}]", dos.aspect));
        }
        if let Some(hit) = dos.hit_percent {
            d.push_str(&format!(" {hit}%"));
        }
        if dos.kill_shot {
            d.push_str(" Kill Shot");
        } else if dos.stale_plot {
            d.push_str(&format!(" Stale {:.0}s", dos.age_s));
        }
        let col = if dos.kill_shot {
            Color::LightRed
        } else if dos.reads_dead {
            Color::DarkGray
        } else {
            Color::Yellow
        };
        spans.push(Span::styled(
            d,
            Style::default().fg(col).add_modifier(Modifier::BOLD),
        ));
    }

    if let Some(quads) = gt::evaluate_armor_quads(cockpit) {
        if !spans.is_empty() {
            spans.push(Span::raw("  |  "));
        }
        spans.push(Span::styled(
            format!(
                "Armor F:{}% L:{}% R:{}% A:{}%",
                quads.front, quads.left, quads.right, quads.rear
            ),
            Style::default().fg(Color::Cyan),
        ));
    }

    if let Some(reach) = cockpit
        .pointer("/receiver/reach_percent")
        .and_then(Value::as_i64)
        && reach < 100
    {
        spans.push(Span::styled(
            format!("  EW:{reach}%"),
            Style::default().fg(if reach < 85 {
                Color::Yellow
            } else {
                Color::Gray
            }),
        ));
    }

    if let Some(posture) = cockpit.get("posture").and_then(Value::as_str) {
        spans.push(Span::styled(
            format!("  Posture:{posture}"),
            Style::default().fg(Color::Gray),
        ));
    }

    let (foes, allies, wrecks) = gt::summarize_force_balance(cockpit);
    if foes > 0 || allies > 0 || wrecks > 0 {
        spans.push(Span::styled(
            format!("  Foes:{foes} Allies:{allies} Wrecks:{wrecks}"),
            Style::default().fg(Color::Gray),
        ));
    }

    if let Some(sim) = gt::format_ship_sim_banner(cockpit) {
        if !spans.is_empty() {
            spans.push(Span::raw("  |  "));
        }
        spans.push(Span::styled(sim, Style::default().fg(Color::LightCyan)));
    }

    if spans.is_empty() {
        None
    } else {
        Some(Line::from(spans))
    }
}

/// The chat line in `area`: while chatting, the prompt, the line and the
/// cursor (`cursor` characters in); flying, how to open it and any draft
/// Esc kept.
pub fn draw_input(
    frame: &mut Frame<'_>,
    area: Rect,
    chatting: bool,
    text: &str,
    cursor: usize,
    draft: Option<&str>,
) {
    if area.height == 0 || area.width == 0 {
        return;
    }
    if chatting {
        let line = Line::from(vec![
            Span::styled(CHAT_PROMPT, Style::default().add_modifier(Modifier::BOLD)),
            Span::raw(text.to_string()),
        ]);
        frame.render_widget(Paragraph::new(line), area);
        let used =
            (CHAT_PROMPT.chars().count() + cursor).min(usize::from(area.width.saturating_sub(1)));
        frame.set_cursor_position(Position {
            x: area.x + u16::try_from(used).unwrap_or(0),
            y: area.y,
        });
    } else {
        let words = match draft {
            Some(d) => format!("Enter: chat (draft: {d})"),
            None => "Enter: chat".to_string(),
        };
        frame.render_widget(Paragraph::new(dim(&words)), area);
    }
}

/// A column: a top rule carrying its title, the lines under it, wrapped or
/// cut at the width.
fn column(frame: &mut Frame<'_>, area: Rect, title: &str, lines: Vec<Line<'static>>, wrap: bool) {
    let block = header(title);
    let inner = block.inner(area);
    frame.render_widget(block, area);
    let para = if wrap {
        Paragraph::new(lines).wrap(Wrap { trim: false })
    } else {
        let width = usize::from(inner.width);
        let cut = lines.into_iter().map(|line| cut_line(line, width));
        Paragraph::new(cut.collect::<Vec<_>>())
    };
    frame.render_widget(para, inner);
}

fn header(title: &str) -> Block<'static> {
    Block::default()
        .borders(Borders::TOP)
        .border_style(Style::default().add_modifier(Modifier::DIM))
        .title(Span::styled(
            format!(" {title} "),
            Style::default().add_modifier(Modifier::BOLD),
        ))
}

fn dim(text: &str) -> Line<'static> {
    Line::from(Span::styled(
        text.to_string(),
        Style::default().add_modifier(Modifier::DIM),
    ))
}

/// The UTF-8 text, or its ASCII stand-in on a terminal without UTF-8.
fn glyphs(s: &str, utf8: bool) -> String {
    if utf8 {
        return s.to_string();
    }
    s.chars()
        .map(|c| match c {
            '\u{2591}' => '.',
            '\u{2191}' => '^',
            '\u{2193}' => 'v',
            '\u{2190}' => '<',
            '\u{2192}' => '>',
            '\u{2197}' | '\u{2199}' => '/',
            '\u{2196}' | '\u{2198}' => '\\',
            c if c.is_ascii() => c,
            _ => '#',
        })
        .collect()
}

fn num(v: Option<&Value>) -> i64 {
    v.and_then(Value::as_i64).unwrap_or(0)
}

/// Green, yellow, red or grey by what is left of a thing, as the picture's
/// instruments ramp it.
fn ramp(left: i64, max: i64) -> Color {
    if max <= 0 || left <= 0 {
        Color::DarkGray
    } else if left * 3 >= max * 2 {
        Color::Green
    } else if left * 3 >= max {
        Color::Yellow
    } else {
        Color::Red
    }
}

/// A bar `cells` wide, filled by `left` of `max` (a sliver shows while any
/// is left).
fn bar(left: i64, max: i64, cells: usize) -> String {
    let filled = if max <= 0 || left <= 0 {
        0
    } else {
        usize::try_from((left.min(max) * cells as i64 + max - 1) / max).unwrap_or(cells)
    };
    format!(
        "{}{}",
        "\u{2588}".repeat(filled),
        "\u{2591}".repeat(cells - filled.min(cells))
    )
}

// ---- the armour doll -------------------------------------------------------

/// A section's internals left and their most; a destroyed section has none.
fn internals(sec: &Value) -> (i64, i64) {
    let max = num(sec.get("internals_max"));
    if sec.get("condition").and_then(Value::as_str) == Some("destroyed") {
        (0, max)
    } else {
        (num(sec.get("internals")), max)
    }
}

/// **The doll** (doc 22 D-22-2): the grid of the pilot's own unit's look,
/// found by the frame's `unit_type`, drawn in half-blocks — two grid rows to
/// a text row, the upper cell the glyph's colour and the lower its
/// background — each cell coloured by what is left of its part (a facet's
/// armour, or its section's internals) — touching parts in the same state
/// told apart by a lighter tone ([`look::Doll::tones`]) — centred in
/// `width`. Nothing for a
/// unit type with no look, or a look with no doll.
fn doll_rows(cockpit: &Value, width: usize, utf8: bool) -> Vec<Line<'static>> {
    let Some(doll) = cockpit
        .get("unit_type")
        .and_then(Value::as_str)
        .and_then(look::for_unit)
        .and_then(|l| l.doll.as_ref())
    else {
        return Vec::new();
    };
    let condition = doll.condition(cockpit.get("sections").unwrap_or(&Value::Null));
    let tones = doll.tones();
    let colour = |x: usize, y: usize| -> Option<Color> {
        if y >= doll.height {
            return None;
        }
        let part = (*doll.cells.get(y * doll.width + x)?)?;
        let base = match condition.get(part).copied().flatten() {
            Some((left, max)) => ramp(left, max),
            None => Color::DarkGray,
        };
        // Touching parts in the same state are told apart by tone.
        Some(match (tones.get(part), base) {
            (Some(1), Color::Green) => Color::LightGreen,
            (Some(1), Color::Yellow) => Color::LightYellow,
            (Some(1), Color::Red) => Color::LightRed,
            (Some(1), Color::DarkGray) => Color::Gray,
            (_, c) => c,
        })
    };
    let pad = " ".repeat(width.saturating_sub(doll.width) / 2);
    (0..doll.height)
        .step_by(2)
        .map(|y| {
            let mut spans = vec![Span::raw(pad.clone())];
            spans.extend((0..doll.width).map(|x| {
                let (glyph, style) = match (colour(x, y), colour(x, y + 1)) {
                    (None, None) => (" ", Style::default()),
                    (Some(top), None) => ("\u{2580}", Style::default().fg(top)),
                    (None, Some(low)) => ("\u{2584}", Style::default().fg(low)),
                    (Some(top), Some(low)) => ("\u{2580}", Style::default().fg(top).bg(low)),
                };
                Span::styled(glyphs(glyph, utf8), style)
            }));
            Line::from(spans)
        })
        .collect()
}

/// Fields laid into rows at most `width` characters wide, `gap` between two
/// fields (the damage pane's two spaces, or one where sections pack several to
/// a row); every row after the first starts with `indent`. A field is never
/// cut: one that would carry a row past `width` starts the next row, and one
/// wider than any row is a row of its own (the column clips it, as it clips
/// any line).
fn pack_fields(
    fields: Vec<Vec<Span<'static>>>,
    width: usize,
    gap: &str,
    indent: &str,
) -> Vec<Line<'static>> {
    let gap_w = gap.chars().count();
    let mut lines = Vec::new();
    let mut row: Vec<Span<'static>> = Vec::new();
    let mut used = 0usize;
    for field in fields {
        let len: usize = field.iter().map(|s| s.content.chars().count()).sum();
        if !row.is_empty() && used + gap_w + len > width {
            lines.push(Line::from(std::mem::take(&mut row)));
        }
        if row.is_empty() {
            used = 0;
            if !lines.is_empty() && !indent.is_empty() {
                row.push(Span::raw(indent.to_string()));
                used = indent.chars().count();
            }
        } else {
            row.push(Span::raw(gap.to_string()));
            used += gap_w;
        }
        row.extend(field);
        used += len;
    }
    if !row.is_empty() {
        lines.push(Line::from(row));
    }
    lines
}

/// The armour column: the doll from the unit's look ([`doll_rows`]), then each
/// section in screen 0's damage-pane words ([`section_words`]:
/// `right_track  destroyed  0/24  right 0/24`), laid into the column's width
/// at the fields so no word is cut, the condition coloured by what is left of
/// the internals and each facet by its armour. Where those would not fit in
/// `rows`, each section shrinks to its name and internals (`right_track
/// 0/24`), packed several to a row (the dev2 smoke: a biped's eight doll rows
/// and six sections left its torso off the bottom).
#[must_use]
pub fn armour_rows(cockpit: &Value, utf8: bool, rows: usize) -> Vec<Line<'static>> {
    let width = usize::from(ARMOUR_W);
    let mut lines = doll_rows(cockpit, width, utf8);
    let sections: Vec<&Value> = cockpit
        .get("sections")
        .and_then(Value::as_array)
        .into_iter()
        .flatten()
        .collect();
    let mut full = Vec::new();
    for sec in &sections {
        let (left, max) = internals(sec);
        let ([id, condition, inside], cells) = section_words(sec);
        let facets = sec
            .get("facets")
            .and_then(Value::as_array)
            .map_or(&[][..], Vec::as_slice);
        let mut fields = vec![
            vec![Span::raw(id)],
            vec![Span::styled(
                condition,
                Style::default().fg(ramp(left, max)),
            )],
            vec![Span::raw(inside)],
        ];
        for (cell, facet) in cells.into_iter().zip(facets) {
            let armour = (num(facet.get("armor")), num(facet.get("armor_max")));
            fields.push(vec![Span::styled(
                cell,
                Style::default().fg(ramp(armour.0, armour.1)),
            )]);
        }
        full.extend(pack_fields(fields, width, "  ", "  "));
    }
    if lines.len() + full.len() <= rows {
        lines.extend(full);
        return lines;
    }
    let cells = sections
        .iter()
        .map(|sec| {
            let (left, max) = internals(sec);
            let ([id, _, inside], _) = section_words(sec);
            vec![
                Span::raw(format!("{id} ")),
                Span::styled(inside, Style::default().fg(ramp(left, max))),
            ]
        })
        .collect();
    lines.extend(pack_fields(cells, width, " ", ""));
    lines
}

// ---- weapons and heat ------------------------------------------------------

/// The weapons column: the heat in screen 0's words (`heat 40/100
/// OVERHEATED`, a bar beside them; no row for a platform without heat), then
/// a row a weapon — its name, screen 0's readiness word (`ready`, or `1 s` to
/// its next shot), its rounds and the hit chance on the lock — then the mind's
/// active profile and screen 0's rule summary (`rules: S1 fire; MIND RULES`)
/// when present. The frame carries no cycle length, so there is no reload bar.
#[must_use]
pub fn weapon_rows(cockpit: &Value, utf8: bool) -> Vec<Line<'static>> {
    weapon_rows_with_elapsed(cockpit, utf8, 0)
}

/// Like [`weapon_rows`], subtracting `elapsed_ms` (quantized to 100 ms steps
/// within the 1 s pulse window) from cycling weapons' `ready_in_ms` so the
/// countdown advances between server pulses.
#[must_use]
pub fn weapon_rows_with_elapsed(
    cockpit: &Value,
    utf8: bool,
    elapsed_ms: i64,
) -> Vec<Line<'static>> {
    let step_ms = (elapsed_ms.clamp(0, 900) / 100) * 100;
    let mut lines = Vec::new();
    // 16b cut X.1's rule, as screen 0 keeps it: heat is a row only for a
    // platform that carries it.
    if let Some(h) = cockpit.get("heat").filter(|h| !h.is_null()) {
        let (heat, max) = (num(h.get("heat")), num(h.get("max")));
        let over = h.get("overheated").and_then(Value::as_bool) == Some(true);
        let colour = if over {
            Color::Red
        } else {
            ramp(max - heat, max)
        };
        let mut spans = vec![Span::raw(format!("heat {heat}/{max}"))];
        if over {
            spans.push(Span::styled(
                "  OVERHEATED",
                Style::default().fg(Color::Red).add_modifier(Modifier::BOLD),
            ));
        }
        spans.push(Span::styled(
            format!("  {}", glyphs(&bar(heat, max, 10), utf8)),
            Style::default().fg(colour),
        ));
        lines.push(Line::from(spans));
    }
    let weapons: Vec<&Value> = cockpit
        .get("weapons")
        .and_then(Value::as_array)
        .into_iter()
        .flatten()
        .collect();
    let name_w = weapons
        .iter()
        .filter_map(|w| w.get("id").and_then(Value::as_str))
        .map(|n| n.chars().count())
        .max()
        .unwrap_or(0)
        .min(12);
    for w in weapons {
        let name: String = w
            .get("id")
            .and_then(Value::as_str)
            .unwrap_or("?")
            .chars()
            .take(12)
            .collect();
        let (rounds, rounds_max) = (num(w.get("rounds")), num(w.get("rounds_max")));
        let ready = w.get("ready").and_then(Value::as_bool) == Some(true);
        let raw_ms = num(w.get("ready_in_ms"));
        let ms = if raw_ms > 0 {
            (raw_ms - step_ms).max(100)
        } else {
            raw_ms
        };
        let colour = if ready { Color::Green } else { Color::Yellow };
        let state = readiness_word(ready, ms);
        let mut spans = vec![
            Span::raw(format!("{name:<name_w$} ")),
            Span::styled(format!("{state:<6}"), Style::default().fg(colour)),
            Span::styled(
                format!("{rounds:>4}/{rounds_max:<4}"),
                Style::default().fg(ramp(rounds, rounds_max)),
            ),
        ];
        if let Some(p) = w.get("percent").and_then(Value::as_i64) {
            spans.push(Span::raw(format!(" {p:>3}%")));
        }
        lines.push(Line::from(spans));
    }

    // The server's count of the pilot's fire, as screen 0's status pane prints it.
    lines.extend(score_words(cockpit).map(Line::from));

    // The active mind profile (`> Line`), then screen 0's rule summary.
    let active_profile = cockpit.get("mind").and_then(|m| {
        let active = usize::try_from(m.get("active")?.as_i64()?).ok()?;
        m.get("profiles")?.as_array()?.get(active)?.as_str()
    });
    if let Some(prof) = active_profile {
        lines.push(Line::from(Span::styled(
            format!("> {}", super::render::clean(prof)),
            Style::default().fg(Color::Cyan),
        )));
    }
    lines.extend(rule_summary_lines(cockpit).into_iter().map(|row| {
        Line::from(Span::styled(
            row,
            Style::default().add_modifier(Modifier::DIM),
        ))
    }));
    lines
}

// ---- contacts --------------------------------------------------------------

/// Where a bearing lies from the camera, as an arrow (up is ahead).
fn arrow(bearing_deg: f64, camera_mdeg: i64) -> &'static str {
    let rel = (bearing_deg * 1_000.0).round() as i64 - camera_mdeg;
    let octant = (rel + 22_500).rem_euclid(360_000) / 45_000;
    [
        "\u{2191}", "\u{2197}", "\u{2192}", "\u{2198}", "\u{2193}", "\u{2199}", "\u{2190}",
        "\u{2196}",
    ]
    .get(usize::try_from(octant).unwrap_or(0))
    .copied()
    .unwrap_or("\u{2191}")
}

/// The contacts column, nearest first: an arrow for where each lies from
/// the camera, its designator and class, range and bearing, the best hit
/// chance on it, `LOCK` on the lock and `friend` on one of the pilot's own
/// side; coloured by **team** (doc 22 D-22-3: red, blue, unknown grey, a wreck
/// dark), so the colour never says friend or foe — the word does.
#[must_use]
pub fn contact_rows(cockpit: &Value, camera_mdeg: i64, utf8: bool) -> Vec<Line<'static>> {
    // The observer rule (doc 16 §1): the lock is matched by its designator,
    // as screen 0 and the web match it, never by a raw contact id.
    let lock_des = cockpit.get("lock_designator").and_then(Value::as_str);
    let mut contacts: Vec<&Value> = cockpit
        .get("contacts")
        .and_then(Value::as_array)
        .into_iter()
        .flatten()
        .collect();
    let range = |c: &Value| c.get("range_m").and_then(Value::as_f64).unwrap_or(0.0);
    contacts.sort_by(|a, b| range(a).total_cmp(&range(b)));
    if contacts.is_empty() {
        return vec![dim("(no contacts)")];
    }
    contacts
        .into_iter()
        .map(|c| {
            let bearing = c.get("bearing_deg").and_then(Value::as_f64).unwrap_or(0.0);
            let designator = c.get("designator").and_then(Value::as_str).unwrap_or("?");
            let class: String = c
                .get("class")
                .and_then(Value::as_str)
                .unwrap_or("?")
                .chars()
                .take(8)
                .collect();
            let colour = match mush_pixel::cockpit::contact_kind(c) {
                mush_pixel::raycast::SpriteKind::Wreck => Color::DarkGray,
                // Doc 32 cut CF.0, Q-CF-12: by the viewer's relation.
                mush_pixel::raycast::SpriteKind::Friend => Color::LightBlue,
                mush_pixel::raycast::SpriteKind::Hostile => Color::LightRed,
                mush_pixel::raycast::SpriteKind::Unknown => Color::Gray,
            };
            let best = c
                .get("odds")
                .and_then(Value::as_array)
                .into_iter()
                .flatten()
                .filter_map(|o| o.get("percent").and_then(Value::as_i64))
                .max();
            let mut text = format!(
                "{} {designator:<3} {class:<8} {:>5.0}m {:03.0}\u{b0}",
                arrow(bearing, camera_mdeg),
                range(c),
                bearing.rem_euclid(360.0),
            );
            if let Some(p) = best {
                text.push_str(&format!(" {p:>2}%"));
            }
            let is_locked = lock_des.is_some() && Some(designator) == lock_des;
            let row_style = if is_locked {
                Style::default().fg(colour).add_modifier(Modifier::BOLD)
            } else {
                Style::default().fg(colour)
            };
            let mut spans = vec![Span::styled(glyphs(&text, utf8), row_style)];
            if c.get("friendly").and_then(Value::as_bool) == Some(true) {
                spans.push(Span::styled(
                    " friend",
                    Style::default().add_modifier(Modifier::DIM),
                ));
            }
            if is_locked {
                spans.push(Span::styled(
                    " LOCK",
                    Style::default()
                        .fg(Color::Yellow)
                        .add_modifier(Modifier::BOLD),
                ));
            }
            Line::from(spans)
        })
        .collect()
}

#[cfg(test)]
mod tests {
    use super::*;

    fn fixture() -> Value {
        serde_json::from_str(include_str!(
            "../../../../web/src/lib/fixtures/cockpit/cockpit_frame.json"
        ))
        .expect("cockpit fixture")
    }

    fn texts(lines: &[Line<'_>]) -> Vec<String> {
        lines
            .iter()
            .map(|l| l.spans.iter().map(|s| s.content.as_ref()).collect())
            .collect()
    }

    /// The picture takes the top two-thirds under the status line; the
    /// panel, the chat line and the legend share the rest, and nothing
    /// overlaps.
    #[test]
    fn the_picture_takes_the_top_two_thirds() {
        let a = areas(Rect::new(0, 0, 160, 50));
        assert_eq!(a.status, Rect::new(0, 0, 160, 1));
        assert_eq!(a.picture, Rect::new(0, 1, 160, 32));
        assert_eq!(a.panel, Rect::new(0, 33, 160, 15));
        assert_eq!(a.input, Rect::new(0, 48, 160, 1));
        assert_eq!(a.legend, Rect::new(0, 49, 160, 1));
        let (col, row, cols, rows) = picture_area(160, 50);
        assert_eq!(
            (col - 1, row - 1, cols, rows),
            (a.picture.x, a.picture.y, a.picture.width, a.picture.height),
            "the picture's cells are the text frame's picture rows"
        );
    }

    /// The colour each doll cell of `row` (a text row) is drawn in: the
    /// glyph's and its background, for the cell `x` cells into the doll.
    fn cell_colours(line: &Line<'_>, x: usize) -> (Option<Color>, Option<Color>) {
        // The first span is the centring pad.
        let span = &line.spans[1 + x];
        (span.style.fg, span.style.bg)
    }

    /// Doc 22 D-22-2: the tank's doll is its look's 24x16 grid in eight
    /// half-block rows, centred, each cell coloured by what is left of its
    /// part — the fixture's worn left track (6 of 24) red, its destroyed
    /// right track grey, its front facet (55 of 80) green until worn past a
    /// third — then each section in screen 0's words, laid out at the fields.
    #[test]
    fn the_doll_is_the_looks_grid_coloured_by_what_is_left() {
        let mut c = fixture();
        c["unit_type"] = "tacsim.unit.line_tank".into();
        let lines = armour_rows(&c, true, 99);
        let rows = texts(&lines);
        assert_eq!(rows.len(), 8 + 9, "the doll and the five sections' rows");
        let top = "\u{2580}";
        assert_eq!(
            rows[0],
            format!(" {t}{t}{t} {f} {t}{t}{t}", t = top, f = top.repeat(16))
        );
        assert_eq!(
            cell_colours(&lines[0], 0),
            (Some(Color::Red), Some(Color::Red))
        );
        assert_eq!(
            cell_colours(&lines[0], 22),
            (Some(Color::DarkGray), Some(Color::DarkGray))
        );
        assert_eq!(
            cell_colours(&lines[0], 5),
            (Some(Color::Green), Some(Color::Green))
        );
        let mut worn = c.clone();
        worn["sections"][1]["facets"][0]["armor"] = 40.into();
        let worn = armour_rows(&worn, true, 99);
        assert_eq!(cell_colours(&worn[0], 5).0, Some(Color::Yellow), "40 of 80");
        // Screen 0's damage-pane words (`render_cockpit_damage_rows`), facets
        // included, laid into the 26 columns at the fields: no word is cut
        // (`destroyed` once printed as `destroy`).
        assert_eq!(
            rows[8..],
            [
                "engine  intact  40/40",
                "hull  intact  60/60",
                "  front 55/80  rear 30/30",
                "left_track  intact  6/24",
                "  left 4/24",
                "right_track  destroyed",
                "  0/24  right 0/24",
                "turret  intact  30/30",
                "  top 18/20",
            ]
        );
        assert!(rows.iter().all(|r| r.chars().count() <= 26), "{rows:?}");
        // Where a section's row fits the column, it is screen 0's row whole.
        let short = serde_json::json!({ "sections": [{ "id": "hull", "condition": "intact",
            "internals": 6, "internals_max": 9, "facets": [{ "id": "top", "armor": 1, "armor_max": 2 }] }] });
        assert_eq!(
            texts(&armour_rows(&short, true, 99)),
            ["hull  intact  6/9  top 1/2"]
        );
        // Too many rows for the column: a section is its name and internals,
        // several to a row, still uncut.
        let packed = texts(&armour_rows(&c, true, 12));
        assert_eq!(
            packed[8..],
            [
                "engine 40/40 hull 60/60",
                "left_track 6/24",
                "right_track 0/24",
                "turret 30/30",
            ]
        );
        let ascii = texts(&armour_rows(&c, false, 99));
        assert!(ascii.iter().all(|r| r.is_ascii()), "{ascii:?}");
    }

    /// The biped gets its own, upright doll (the hard-coded tank doll gave it
    /// none); a unit type with no look gets the section rows alone.
    #[test]
    fn a_biped_gets_its_own_doll_and_a_lookless_unit_none() {
        let section = |id: &str, left: i64| serde_json::json!({ "id": id, "condition": "intact", "internals": left, "internals_max": 100, "facets": [] });
        let biped = serde_json::json!({
            "unit_type": "tacsim.unit.biped_mk1",
            "sections": [
                section("torso", 100), section("head", 100), section("left_arm", 20),
                section("right_arm", 100), section("left_leg", 100), section("right_leg", 100)
            ]
        });
        let lines = armour_rows(&biped, true, 99);
        assert_eq!(lines.len(), 8 + 6);
        // Row 1 holds grid rows 2 and 3: the left arm at cells 3..7, red.
        // The arm is red at either tone; the whole torso beside it is green,
        // in the tone that tells it from the arms and the head.
        assert!(matches!(
            cell_colours(&lines[1], 3).0,
            Some(Color::Red | Color::LightRed)
        ));
        let torso = cell_colours(&lines[1], 10);
        assert!(
            matches!(torso.0, Some(Color::Green | Color::LightGreen)) && torso.0 == torso.1,
            "{torso:?}"
        );
        assert_ne!(
            cell_colours(&lines[1], 10).0,
            cell_colours(&lines[0], 10).0,
            "the head and the torso touch, so their tones differ"
        );
        // In the smoke's 13 rows the six sections pack to five rows, whole
        // names, so the torso and every other section show.
        let fitted = texts(&armour_rows(&biped, true, 13));
        assert_eq!(fitted.len(), 8 + 5);
        assert_eq!(fitted[8], "torso 100/100 head 100/100");
        assert_eq!(fitted[12], "right_leg 100/100");
        let mut hauler = biped.clone();
        hauler["unit_type"] = "tacsim.unit.dray".into();
        assert_eq!(
            armour_rows(&hauler, true, 99).len(),
            6,
            "no look: sections only"
        );
    }

    /// Doc 47 unit CO.10b: the wrecker's driver gets the wrecker's own doll
    /// (it had none: the tender's chassis shipped lookless), its 16x12 grid
    /// in six half-block rows over the chassis, the stores and the boom, each
    /// coloured by what is left of it: the boom worn to a fifth reads red.
    #[test]
    fn co10b_the_wrecker_gets_its_own_doll() {
        let section = |id: &str, left: i64| serde_json::json!({ "id": id, "condition": "intact", "internals": left, "internals_max": 100, "facets": [] });
        let wrecker = serde_json::json!({
            "unit_type": "tacsim.unit.tv_wrecker",
            "sections": [section("chassis", 100), section("stores", 100), section("boom", 20)]
        });
        let lines = armour_rows(&wrecker, true, 99);
        assert_eq!(lines.len(), 6 + 3, "six doll rows, then the three sections");
        // Text row 4 holds grid rows 8 and 9: the boom at cells 4..12, red;
        // the chassis beside it at cell 1, green.
        assert!(
            matches!(
                cell_colours(&lines[4], 6),
                (
                    Some(Color::Red | Color::LightRed),
                    Some(Color::Red | Color::LightRed)
                )
            ),
            "{:?}",
            cell_colours(&lines[4], 6)
        );
        assert!(matches!(
            cell_colours(&lines[4], 1).0,
            Some(Color::Green | Color::LightGreen)
        ));
    }

    /// Screen 0's words (`render_cockpit_status_rows`' heat row,
    /// `render_cockpit_weapons_rows`' readiness, `rule_summary_lines`): `heat
    /// 40/100` with the bar beside it, `ready` / `1 s`, `rules: S1 fire; MIND
    /// RULES`. No reload bar: the frame carries no cycle length to scale one.
    #[test]
    fn the_weapons_show_heat_readiness_rounds_and_odds() {
        let c = fixture();
        assert_eq!(
            texts(&weapon_rows(&c, true)),
            [
                "heat 40/100  \u{2588}\u{2588}\u{2588}\u{2588}\u{2591}\u{2591}\u{2591}\u{2591}\u{2591}\u{2591}",
                "cannon      ready   14/20    62%",
                "machine_gun 1 s    380/500   21%",
                "2/3 shots hit (66%), 0 kills",
                "> Sniper",
                "rules: S1 fire; MIND RULES",
            ]
        );
        let mut hot = c.clone();
        hot["heat"]["heat"] = 90.into();
        hot["heat"]["overheated"] = true.into();
        assert_eq!(
            texts(&weapon_rows(&hot, true))[0],
            "heat 90/100  OVERHEATED  \u{2588}\u{2588}\u{2588}\u{2588}\u{2588}\u{2588}\u{2588}\u{2588}\u{2588}\u{2591}"
        );
        // No heat model, no heat row (screen 0 prints none); an empty gun
        // reads its rounds, not a word of its own.
        let mut cold = c.clone();
        cold["heat"] = Value::Null;
        cold["weapons"][0]["rounds"] = 0.into();
        let rows = texts(&weapon_rows(&cold, true));
        assert_eq!(rows[0], "cannon      ready    0/20    62%");
        assert_eq!(rows[4], "rules: S1 fire; MIND RULES");
        // Nothing has come down yet: no score row.
        cold["score"] = Value::Null;
        assert_eq!(texts(&weapon_rows(&cold, true))[2], "> Sniper");
        // The rule summary is screen 0's: one per slot, sorted, bounded.
        let mut ruled = c.clone();
        ruled["rules"] = serde_json::json!([
            { "slot": 3, "rule": { "action": "lock" } },
            { "slot": 1, "rule": { "action": "hold_fire" } },
            { "slot": 1, "rule": { "action": "fire" } },
            { "slot": 9, "rule": { "action": "fire" } },
        ]);
        assert_eq!(
            texts(&weapon_rows(&ruled, true)).last().unwrap(),
            "rules: S1 hold S3 lock; MIND RULES"
        );

        // Sub-pulse elapsed_ms counts down cycling weapons in 100ms steps.
        let mut slow = c.clone();
        slow["weapons"][1]["ready_in_ms"] = 2_300.into();
        assert_eq!(
            texts(&weapon_rows(&slow, true))[2],
            "machine_gun 3 s    380/500   21%"
        );
        assert_eq!(
            texts(&weapon_rows_with_elapsed(&slow, true, 450))[2],
            "machine_gun 2 s    380/500   21%"
        );
    }

    /// Nearest first, an arrow for where each lies from the camera (the
    /// fixture faces 045: BA dead ahead, RB at 270 behind-left), the lock
    /// marked, a teammate marked `friend` (doc 22: its colour is its team's,
    /// red, as the pilot's own is).
    #[test]
    fn the_contacts_point_from_the_camera_nearest_first() {
        let c = fixture();
        assert_eq!(
            texts(&contact_rows(&c, 45_000, true)),
            [
                "\u{2199} RB  red        100m 270\u{b0} friend",
                "\u{2190} X3  unknown    200m 315\u{b0}",
                "\u{2191} BA  blue       450m 045\u{b0} 62% LOCK",
                "\u{2191} X4  unknown    600m 030\u{b0}",
            ]
        );
        // Live v9 frames carry `lock_designator` without `lock`: BA still gets LOCK and bold.
        let mut v9 = c.clone();
        if let Some(obj) = v9.as_object_mut() {
            obj.remove("lock");
        }
        let v9_lines = contact_rows(&v9, 45_000, true);
        assert_eq!(
            texts(&v9_lines)[2],
            "\u{2191} BA  blue       450m 045\u{b0} 62% LOCK"
        );
        assert!(
            v9_lines[2].spans[0]
                .style
                .add_modifier
                .contains(Modifier::BOLD)
        );
        // A look of 90 to the right: BA now lies to the left.
        let swung = texts(&contact_rows(&c, 135_000, true));
        assert!(swung[2].starts_with('\u{2190}'), "{swung:?}");
        // The observer rule: the lock is its designator, never a raw id. A
        // `lock` naming RB's id marks nothing; without `lock_designator`
        // nothing is marked at all.
        let mut by_id = c.clone();
        by_id["lock"] = "2222222222222222".into();
        let rows = texts(&contact_rows(&by_id, 45_000, true));
        assert!(
            !rows[0].contains("LOCK") && rows[2].ends_with("LOCK"),
            "{rows:?}"
        );
        if let Some(obj) = by_id.as_object_mut() {
            obj.remove("lock_designator");
        }
        let rows = texts(&contact_rows(&by_id, 45_000, true));
        assert!(rows.iter().all(|r| !r.contains("LOCK")), "{rows:?}");
        let mut none = c.clone();
        none["contacts"] = serde_json::json!([]);
        assert_eq!(texts(&contact_rows(&none, 0, true)), ["(no contacts)"]);
    }

    /// The panel's empty state and its detachment order are screen 0's lines.
    #[test]
    fn the_panel_says_what_screen_0_says() {
        let detachment = serde_json::json!({
            "id": "7", "revision": "8", "term": "9", "leader_slot": 1,
            "slots": [{ "slot": 1, "callsign": "RA", "pilot": "Aster", "controller": "player",
                "order_prefill": "ORDER DT:7:8:9 1 " }],
            "all_order_prefill": "ORDER DT:7:8:9 ALL ",
            "my_order": { "sequence": "3", "from": "Aster", "objective": "hold", "response": null },
            "wilco_command": "WILCO DT:7:8 3",
            "negative_command": "NEGATIVE DT:7:8 3"
        });
        let mut c = fixture();
        c["detachment"] = detachment;
        let draw = |cockpit: Option<&Value>| {
            let backend = ratatui::backend::TestBackend::new(160, 14);
            let mut term = ratatui::Terminal::new(backend).expect("terminal");
            let panel = Panel {
                cockpit,
                camera_mdeg: 0,
                elapsed_ms: 0,
                utf8: true,
            };
            term.draw(|f| {
                draw_panel(f, f.area(), &panel, &|_, _| PaneRows::default(), &|_| {});
            })
            .expect("draw");
            let buf = term.backend().buffer().clone();
            (0..buf.area.height)
                .map(|y| {
                    (0..buf.area.width)
                        .map(|x| buf[(x, y)].symbol().to_string())
                        .collect::<String>()
                })
                .collect::<Vec<_>>()
                .join("\n")
        };
        let text = draw(Some(&c));
        assert!(text.contains("Order from Aster: hold"), "{text}");
        assert!(text.contains("Response: not acknowledged"), "{text}");
        assert!(
            !text.contains("Reply:") && !text.contains("From:"),
            "{text}"
        );
        let text = draw(None);
        assert!(text.contains(NOT_IN_A_COCKPIT), "{text}");
    }

    /// The strip above the space panel and the row of the bridge under it, at the narrowest width.
    fn strip_and_bridge(feed: &Value) -> [String; 2] {
        let backend = ratatui::backend::TestBackend::new(120, 14);
        let mut term = ratatui::Terminal::new(backend).expect("terminal");
        term.draw(|f| draw_space_panel(f, f.area(), Some(feed), &|_| {}))
            .expect("draw");
        let buf = term.backend().buffer().clone();
        [0, 1].map(|y| {
            (0..120)
                .map(|x| buf[(x, y)].symbol().to_string())
                .collect::<String>()
        })
    }

    fn strip(feed: Value) -> String {
        let [strip, _] = strip_and_bridge(&feed);
        strip
    }

    /// Doc 53 unit CL.8: the panel says what the ship is doing and which station is the player's,
    /// in a fight too, where the strip above has no room left.
    #[test]
    fn cl8_the_space_panel_shows_the_bridge() {
        let flight = |mode: &str, bridge: Value, tow: Value, clamp: Value| {
            let [_, row] = strip_and_bridge(&serde_json::json!({
                "hull_pct": 100, "heat_permille": 0, "delta_v_mps": 500.0, "thrust_permille": 0,
                "pdc_mode": "AUTO", "emcon": "STD",
                "mode": mode, "bridge": bridge, "tow": tow, "clamp": clamp
            }));
            row
        };
        // The server's own sample of a fight, with a derelict on the line.
        let mut fight: Value = serde_json::from_str(include_str!(
            "../../../../web/src/lib/fixtures/space/space_cockpit.json"
        ))
        .expect("the sample");
        fight["tow"] = serde_json::json!({ "hull_id": "#42", "name": "Drifter" });
        let [strip, row] = strip_and_bridge(&fight);
        assert!(
            strip.contains("TORP IN: 2") && strip.contains("EMCON:COMBAT"),
            "{strip}"
        );
        assert!(row.contains("Seat:tactical  Tow:#42  In a bubble"), "{row}");
        let hulk = serde_json::json!({ "hull_id": "#42", "name": "Drifter" });
        let helm = |guidance: Value, autopilot: Value| {
            serde_json::json!({
                "seat": "helm", "assigned": true, "guidance": guidance, "autopilot": autopilot
            })
        };
        let row = flight(
            "free_flight",
            helm("intercept".into(), "Ceres Halo (ceres_halo)".into()),
            Value::Null,
            hulk.clone(),
        );
        assert!(
            row.contains(
                "Seat:helm  Clamp:#42  Free flight (intercept) to Ceres Halo (ceres_halo)"
            ),
            "{row}"
        );
        let row = flight(
            "passage",
            helm(Value::Null, "Ceres Freeport".into()),
            hulk.clone(),
            hulk,
        );
        assert!(
            row.contains("Seat:helm  Tow:#42  Passage to Ceres Freeport"),
            "{row}"
        );
        // A passenger holds no station and is told of neither guidance nor autopilot.
        let row = flight("bubble", Value::Null, Value::Null, Value::Null);
        assert!(row.contains("Seat:none  In a bubble"), "{row}");
    }

    /// The wait beside a disabled ship, at the narrowest width, on the server's own frames.
    #[test]
    fn the_space_panel_says_what_keeps_the_ship() {
        use crate::tui::space_orders::testing::{space_sample, with_orders, without_orders};
        let rows = |space: &Value, age_s: u64| {
            let backend = ratatui::backend::TestBackend::new(120, 14);
            let mut term = ratatui::Terminal::new(backend).expect("terminal");
            let kind = crate::tui::pixel::PictureKind::SpaceCockpit;
            term.draw(|f| {
                let area = f.area();
                draw_space_panel_full(
                    f,
                    area,
                    kind,
                    Some(space),
                    age_s,
                    None,
                    None,
                    None,
                    None,
                    &|_| {},
                );
            })
            .expect("draw");
            let buf = term.backend().buffer().clone();
            let row = |y| (0..120).map(|x| buf[(x, y)].symbol()).collect::<String>();
            (0..14)
                .map(|y| row(y).trim_end().to_owned())
                .collect::<Vec<_>>()
        };
        let waiting = space_sample("space_cockpit_waiting.json");
        let line = "The voyage goes on in 24 s. +helm/resume goes on now.";
        assert_eq!(rows(&waiting, 0)[2], line);
        let line = "The voyage goes on in 12 s. +helm/resume goes on now.";
        assert_eq!(rows(&waiting, 12)[2], line);
        let approach = space_sample("space_cockpit_approach.json");
        let row = &rows(&approach, 0)[2];
        assert!(
            row.starts_with("The ship approaches. Approach holds the ship here for ")
                && row.ends_with(" s more. +helm/resume goes on now."),
            "{row}"
        );
        // The order is off for a gunner, and an older server has neither the keys nor the row.
        let gunner = with_orders(waiting.clone(), &[("+helm/resume", "Not your station.")]);
        assert_eq!(rows(&gunner, 0)[2], "The voyage goes on in 24 s.");
        let mut older = without_orders(waiting, &["+helm/resume"]);
        for key in ["goes_on_in_s", "hold", "interdictor"] {
            older.as_object_mut().expect("a frame").remove(key);
        }
        let text = rows(&older, 0).join("\n");
        assert!(
            !text.contains("voyage") && !text.contains("resume"),
            "{text}"
        );
    }

    /// B-215 and B-220: the strip shows every fault the ship carries, with a patch's time, and
    /// shows mining bloom apart from her heat.
    #[test]
    fn b220_the_space_strip_shows_the_damage_and_the_mining_bloom() {
        let row = strip(serde_json::json!({
            "hull_pct": 80, "heat_permille": 0, "emcon": "STD", "bubble_active": true,
            "crits": ["radiator", "pdc"],
            "damaged_subsystems": ["radiator", "drive", "pdc"],
            "patches": [{ "subsystem": "drive", "remaining_ms": 0 },
                        { "subsystem": "pdc", "remaining_ms": 12_300 }],
            "mining": { "matched_rock": "A", "active_drones": 0, "bloom_permille": 900 }
        }));
        assert!(
            row.contains("Damage: radiator, drive (patched), pdc (13s)"),
            "{row}"
        );
        assert!(
            row.contains("Heat:0%") && row.contains("Mining bloom:90%"),
            "{row}"
        );
        let row = strip(serde_json::json!({
            "hull_pct": 80, "emcon": "STD", "bubble_active": false,
            "crits": [], "damaged_subsystems": [], "patches": []
        }));
        assert!(!row.contains("Damage") && !row.contains("bloom"), "{row}");
    }

    /// **Doc 49 unit CC.9: the space panel at the 120-column floor.** Under the canopy, the
    /// mounts column prints the fire rows `+tac/status` prints, each mount row whole (no row
    /// is cut or wrapped at 120 columns), beside the comms; with no fire rows it says so. No
    /// row carries odds.
    #[test]
    fn cc9_the_space_panel_prints_every_mount_row_whole_at_120_columns() {
        let space = serde_json::json!({
            "callsign": "Halcyon",
            "fire": {
                "mounts": [
                    {"id": "laser_dorsal", "family": "laser", "mode": "offence",
                     "ready_in_ms": 0, "state": "ready", "damage": 98},
                    {"id": "laser_ventral", "family": "laser", "mode": "defence",
                     "ready_in_ms": 3_600_000, "state": "cycling", "damage": 100_000},
                    {"id": "torp_bow", "family": "tubes", "rounds": 65_535,
                     "rounds_max": 65_535, "ready_in_ms": 0, "state": "ready"},
                    {"id": "rail_spinal", "family": "spinal", "rounds": 31,
                     "rounds_max": 32, "ready_in_ms": 2_350, "state": "cycling",
                     "flight_ms": 60_000},
                    {"id": "pdc_port", "family": "point_defence", "rounds": 1_000_000,
                     "ready_in_ms": 0, "state": "ready"},
                    {"id": "pdc_stbd", "family": "point_defence", "rounds": 4_000,
                     "ready_in_ms": 0, "state": "down"},
                    {"id": "pdc_dorsal", "family": "point_defence", "rounds": 4_000,
                     "ready_in_ms": 0, "state": "ready"},
                    {"id": "pdc_ventral", "family": "point_defence", "rounds": 4_000,
                     "ready_in_ms": 0, "state": "ready"}
                ],
                "lock_id": "raider.7.1",
                "lock": {"id": "raider.7.1", "label": "Belt Raider", "range_m": 42_050,
                         "facet": "top"}
            }
        });
        let rows: Vec<String> = texts(&space_fire_lines(Some(&space)));
        assert_eq!(rows.len(), 10, "the head, eight mounts, the lock");
        let draw = |feed: Option<&Value>| {
            let backend = ratatui::backend::TestBackend::new(120, 14);
            let mut term = ratatui::Terminal::new(backend).expect("terminal");
            term.draw(|f| {
                draw_space_panel(f, f.area(), feed, &|_| {});
            })
            .expect("draw");
            let buf = term.backend().buffer().clone();
            (0..buf.area.height)
                .map(|y| {
                    (0..buf.area.width)
                        .map(|x| buf[(x, y)].symbol().to_string())
                        .collect::<String>()
                })
                .collect::<Vec<_>>()
        };
        let screen = draw(Some(&space));
        for row in &rows[..9] {
            assert!(
                screen.iter().any(|line| line.contains(row.as_str())),
                "{row:?} whole on {screen:#?}"
            );
        }
        let text = screen.join("\n");
        assert!(text.contains("MOUNTS") && text.contains("COMMS"), "{text}");
        assert!(
            text.contains("her top band"),
            "the lock row, wrapped: {text}"
        );
        assert!(!text.contains('%'), "no odds: {text}");
        let text = draw(None).join("\n");
        assert!(text.contains(NO_SPACE_FIRE), "{text}");
    }

    /// B-374: a neutral ship is not painted as a hostile, its row and the lock line say what it
    /// is, and the title counts the rows and no torpedo.
    #[test]
    fn a_neutral_ship_reads_neutral_in_the_space_panel() {
        use crate::tui::space_tactics as st;
        let mut space = serde_json::json!({ "callsign": "Lark" });
        let holo = serde_json::json!({ "contacts": [
            { "id": "you", "you": true },
            { "id": "m1", "label": "Tally Ho", "kind": "ship", "relation": "neutral", "x_km": 4.0 },
            { "id": "t1", "label": "Torp", "kind": "torpedo", "relation": "neutral", "x_km": 9.0 }
        ] });
        let backend = ratatui::backend::TestBackend::new(120, 14);
        let mut term = ratatui::Terminal::new(backend).expect("terminal");
        term.draw(|f| {
            draw_space_panel_full(
                f,
                f.area(),
                crate::tui::pixel::PictureKind::SpaceCockpit,
                Some(&space),
                0,
                Some(&holo),
                None,
                None,
                None,
                &|_| {},
            );
        })
        .expect("draw");
        let buffer = term.backend().buffer();
        let rows: Vec<String> = (0..14)
            .map(|y| (0..120).map(|x| buffer[(x, y)].symbol()).collect())
            .collect();
        assert!(
            rows.iter().any(|r| r.contains("Orbital Contacts (1)")),
            "{rows:?}"
        );
        let y = rows
            .iter()
            .position(|r| r.contains("Tally Ho"))
            .expect("the ship's row");
        assert!(rows[y].contains("[Neutral]"), "{}", rows[y]);
        let x = rows[y][..rows[y].find("Tally Ho").expect("the name")]
            .chars()
            .count();
        let at = |n: usize| u16::try_from(n).expect("a cell");
        assert_eq!(buffer[(at(x), at(y))].fg, Color::White);

        space["fire"] = serde_json::json!({ "lock_id": "m1",
            "lock": { "id": "m1", "label": "Tally Ho", "range_m": 4_000.0 } });
        let line = st::evaluate_space_reticle_line(
            &st::SpaceFireSnapshot::decode(&space),
            &st::extract_orbital_contacts(Some(&space), Some(&holo)),
            &st::TorpedoThreatSummary::default(),
            false,
        );
        assert!(line.starts_with("Lock Tally Ho [Neutral]"), "{line}");
    }
}
