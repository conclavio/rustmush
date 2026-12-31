//! Server-side conversions from the raw `mush-config` sections into the typed
//! module configs. These live here (not in `mush-config`) so `mush-config` need
//! not depend on `mush-llm` / `mush-weather` / `mush-worldgen` / `ruleset-wod`.

use mush_config::config::{
    AtlasCfg, EconomyCfg, OnboardingCfg, TacsimCfg, WeatherCfg, WorldgenCfg,
};
use serde::Deserialize;

/// Re-exported so a host that contributes a declared cadence needs no direct
/// `mush-economy` dependency (the E6a addendum's `sr.month` contribution).
pub use mush_economy::DeclaredCadence;

/// Deserialize the raw `[llm]` section into a [`mush_llm::LlmConfig`].
///
/// # Errors
///
/// A malformed `[llm]` section.
pub fn llm_config(raw: &toml::Value) -> Result<mush_llm::LlmConfig, String> {
    mush_llm::LlmConfig::deserialize(raw.clone()).map_err(|e| format!("[llm] config: {e}"))
}

/// The module-facing [`mush_weather::WeatherConfig`], overriding only the
/// config-surfaced knobs and keeping the crate defaults for the rest.
#[must_use]
pub fn weather_config(cfg: &WeatherCfg) -> mush_weather::WeatherConfig {
    mush_weather::WeatherConfig {
        flavor_variants: cfg.flavor_variants,
        ..mush_weather::WeatherConfig::default()
    }
}

/// The module-facing [`mush_worldgen::WorldgenConfig`].
#[must_use]
pub fn worldgen_config(cfg: &WorldgenCfg) -> mush_worldgen::WorldgenConfig {
    mush_worldgen::WorldgenConfig {
        batch_max_rooms: cfg.batch_max_rooms,
        plan_cost_cap_usd: cfg.plan_cost_cap_usd,
        plan_cost_target_usd: cfg.plan_cost_target_usd,
        plan_max_rounds: cfg.plan_max_rounds,
    }
}

/// The module-facing [`mush_economy::EconomyConfig`] (E4b1 verify fold, M1; SP1's
/// declared cadences, D-LBK-7).
///
/// An absent `[economy]` section deserializes to `EconomyCfg::default()`, whose
/// values mirror the crate's, so a server with no economy configuration gets exactly
/// the crate defaults.
///
/// `[economy.cadences]` is validated here because a
/// silently-ignored typo is worse than not starting: every `clock` word must be one
/// the economy can declare, every `catch_up` must be in the economy's band, and the
/// whole list must pass [`mush_economy::EconomyConfig::check_declared_cadences`]
/// (the count, the names, the periods).
///
/// # Errors
///
/// An unknown `clock` word, a `catch_up` outside `1..=8`, or a list the economy
/// refuses (a 33rd clock, a name that is not a canonical clock id, a non-positive
/// period).
pub fn economy_config(cfg: &EconomyCfg) -> Result<mush_economy::EconomyConfig, String> {
    economy_config_with(cfg, &[])
}

/// [`economy_config`] with host-contributed declared cadences.
///
/// A campaign clock required by game policy is not the operator's to remember.
/// The host contributes the stanza unless the operator declared that name, in
/// which case theirs stands untouched, exactly as `declared::adopt` leaves a live
/// clock alone. Nothing here rewrites a running clock; it only ensures the
/// declaration exists so the economy registers a provider for it at composition and
/// creates or adopts it at boot.
///
/// # Errors
///
/// Everything [`economy_config`] refuses.
pub fn economy_config_with(
    cfg: &EconomyCfg,
    contributed: &[(&str, mush_economy::DeclaredCadence)],
) -> Result<mush_economy::EconomyConfig, String> {
    let mut cadences = std::collections::BTreeMap::new();
    for (name, c) in &cfg.cadences {
        let clock = mush_economy::DeclaredCadenceClock::parse(&c.clock).ok_or_else(|| {
            format!(
                "[economy.cadences.{name:?}].clock: unknown clock {:?} (expected \"world_ic\" or \
                 \"real_utc\"; a manual clock is stepped by hand and cannot be declared)",
                c.clock
            )
        })?;
        let catch_up = u8::try_from(c.catch_up)
            .ok()
            .filter(|n| (1..=mush_economy::MAX_CATCH_UP_CAP).contains(n))
            .ok_or_else(|| {
                format!(
                    "[economy.cadences.{name:?}].catch_up: {} is outside 1..={}",
                    c.catch_up,
                    mush_economy::MAX_CATCH_UP_CAP
                )
            })?;
        cadences.insert(
            smol_str::SmolStr::new(name),
            mush_economy::DeclaredCadence {
                clock,
                period_secs: c.period_secs,
                catch_up,
            },
        );
    }
    for (name, decl) in contributed {
        // The operator's own declaration always wins — matched the way the cadence
        // table matches names (case-insensitively), so `SR.Month` is not a second clock.
        if cadences
            .keys()
            .any(|k: &smol_str::SmolStr| k.eq_ignore_ascii_case(name))
        {
            continue;
        }
        cadences.insert(smol_str::SmolStr::new(name), decl.clone());
    }
    let config = mush_economy::EconomyConfig {
        mint_obligation_cap_major: cfg.mint_obligation_cap_major,
        instruments: cfg
            .instruments
            .iter()
            .map(|(code, caps)| {
                (
                    code.clone(),
                    mush_economy::InstrumentCaps {
                        mint_obligation_cap_major: caps.mint_obligation_cap_major,
                    },
                )
            })
            .collect(),
        cadences,
        stale_contract_age_secs: cfg.stale_contract_age_secs,
        tx_tail_max: if cfg.tx_tail_max == 0 {
            mush_economy::DEFAULT_TX_TAIL_MAX
        } else {
            cfg.tx_tail_max
        },
        checkpoint_every_entries: cfg.checkpoint_every_entries,
        idempotency_window_secs: cfg.idempotency_window_secs,
        idempotency_window_max: if cfg.idempotency_window_max == 0 {
            mush_economy::DEFAULT_IDEMPOTENCY_WINDOW_MAX
        } else {
            cfg.idempotency_window_max
        },
    };
    config
        .check_declared_cadences()
        .map_err(|e| e.to_string())?;
    Ok(config)
}

/// The ruleset-facing onboarding config: resolve the room ids and fold the
/// `start_room_unapproved` sentinel back to `start_room`.
#[must_use]
pub fn onboarding_config(cfg: &OnboardingCfg) -> mush_core::OnboardingConfig {
    mush_core::OnboardingConfig {
        chargen_required: cfg.chargen_required,
        start_room: cfg.start_room_id(),
        start_room_unapproved: cfg.start_room_unapproved_id(),
    }
}

/// `[tacsim.economy]` → the one game's economy wiring (16b cut R-b). The instrument
/// id is validated here: a silently-ignored typo
/// is worse than not starting.
///
/// # Errors
///
/// An instrument id that is not a canonical id.
pub fn tacsim_economy_config(cfg: &TacsimCfg) -> Result<tacsim::GameEconomyConfig, String> {
    let e = &cfg.economy;
    let instrument = e.instrument.trim();
    if instrument.is_empty() || mush_economy::InstrumentId::new(instrument).is_none() {
        return Err(format!(
            "[tacsim.economy].instrument: {:?} is not a usable instrument id",
            e.instrument
        ));
    }
    Ok(tacsim::GameEconomyConfig {
        housing: e.housing,
        market: e.market,
        instrument: smol_str::SmolStr::new(instrument),
        reserved_rooms: e
            .reserved_rooms
            .iter()
            .copied()
            .map(mush_core::ObjId)
            .collect(),
    })
}

/// The most bytes one TacSim pack file this host will read.
///
/// Mirrors `tacsim::MAX_PACK_BYTES`, checked **before** the file is read so an
/// enormous file is refused by name rather than pulled into memory and then rejected.
pub const MAX_TACSIM_PACK_BYTES: u64 = 512 * 1_024;

/// **The boot refusal of `[tacsim.surface].registry_interlock = false`** (doc 20 cut SM.10;
/// §9.4, lead ruling 9, D16): the interlock is phase 1's only claim enforcement until the fight
/// exists.
pub const TACSIM_INTERLOCK_REFUSED: &str = "[tacsim.surface].registry_interlock = false is not supported: the Registry interlock is phase 1's only claim enforcement until the fight exists (doc 20 §9.4).";

/// **`[tacsim.surface].trial_site` and `trial_table`**, the table's bytes read here. A table that
/// cannot be read is one error in the log and no trial: it never stops a boot.
fn lode_trial(
    cfg: &mush_config::config::TacsimSurfaceCfg,
) -> Option<tacsim::surface::lode::LodeTrial> {
    let site = cfg.trial_site.as_deref().map(str::trim)?;
    if site.is_empty() {
        return None;
    }
    let table = match cfg.trial_table.as_deref() {
        None => None,
        Some(path) => match read_pack_file(path, "[tacsim.surface].trial_table") {
            Ok((_, text)) => Some(text),
            Err(error) => {
                tracing::error!(%error, "the lode table cannot be read; the trial is off");
                return None;
            }
        },
    };
    Some(tacsim::surface::lode::LodeTrial {
        site: site.to_owned(),
        table,
    })
}

/// The layer-facing `[tacsim]` config (E7 cut 1, 10b §7 and §3.1's OPEN 1).
///
/// **The host reads the bytes; the ruleset owns parse, digest and validation.** This
/// function walks `pack_paths` and `seed_paths`, reads each entry — a file, or every
/// `*.json` in a directory, in sorted order so a boot is deterministic — and hands
/// `tacsim::verify_sources` `(name, text)` pairs. An unreadable, oversized,
/// unparseable or digest-mismatched pack is a **hard boot error naming the file**,
/// which is 10b §3.1 invariant (iv) and the only place it can be enforced: only the
/// host can fail a boot.
///
/// This is deliberately the opposite arrangement to E6c's catalogues, where
/// `ruleset-shadowrun`'s own `SrCatalogSource::pack` reads a file at
/// `@market/catalog load` time. A catalogue is an optional staff-triggered load whose
/// failure must fail the *pack* and never the server; a TacSim pack is a boot
/// precondition. The two answers differ on purpose.
///
/// With `enabled = false` nothing is read at all: an unconfigured server does not
/// touch the filesystem for a layer it is not running.
///
/// # Errors
///
/// A message naming the file, for an I/O failure, a file past
/// [`MAX_TACSIM_PACK_BYTES`], a directory that cannot be listed, or anything
/// `tacsim::verify_sources` refuses; (doc 20 cut SM.10) [`TACSIM_INTERLOCK_REFUSED`] for
/// `[tacsim.surface].registry_interlock = false`.
pub fn tacsim_config(cfg: &TacsimCfg) -> Result<tacsim::TacsimConfig, String> {
    let mut packs = Vec::new();
    let mut seeds = Vec::new();
    if cfg.enabled {
        packs = read_pack_sources(&cfg.pack_paths, "[tacsim].pack_paths")?;
        seeds = read_pack_sources(&cfg.seed_paths, "[tacsim].seed_paths")?;
    }
    // S7 (doc 14 §5.4): the ground driver's cell size is LIVE — the tactics
    // module opens every ground engagement's window at it — so it is validated
    // here, at the host, against the atlas's default cell sizes.
    if !mush_atlas::DEFAULT_CELL_SIZES.contains(&cfg.ground_cell_cm) {
        return Err(format!(
            "[tacsim].ground_cell_cm is one of {:?} centimeters, not {}",
            mush_atlas::DEFAULT_CELL_SIZES,
            cfg.ground_cell_cm
        ));
    }
    // Doc 20 cut SM.10 (§9.4; lead ruling 9, D16): the Registry interlock is phase 1's only
    // claim enforcement, so its `false` is refused here rather than parsed into a server whose
    // claims bar nobody. The lever is reserved for the fight (§17).
    if !cfg.surface.registry_interlock {
        return Err(TACSIM_INTERLOCK_REFUSED.to_owned());
    }
    let typed = tacsim::TacsimConfig {
        enabled: cfg.enabled,
        packs,
        seeds,
        corridor: cfg.corridor.trim().to_string(),
        active_domain_limit: cfg.active_domain_limit,
        ground_pulse_ms: cfg.ground_pulse_ms,
        space_pulse_ms: cfg.space_pulse_ms,
        // Parsed and inert (10b §7, OPEN 4). Deliberately **not** validated: a knob
        // that configures nothing must not be able to refuse a boot, and E6a set the
        // same precedent with `catalog_paths`/`quote_ttl_*`. The cut that reads a
        // field is the cut that validates it.
        time: tacsim::TacsimTimeConfig {
            rate: cfg.time.rate,
            catch_up_journeys: cfg.time.catch_up_journeys.clone(),
            catch_up_production: cfg.time.catch_up_production.clone(),
            catch_up_fronts: cfg.time.catch_up_fronts.clone(),
            catch_up_domains: cfg.time.catch_up_domains.clone(),
            // S7 (T17): live — the store pins every corridor's distance from it.
            ephemeris: tacsim::EphemerisConfig {
                epoch: cfg.time.ephemeris.epoch,
                rate: cfg.time.ephemeris.rate,
            },
        },
        // ---- E7r1: R4 — `[tacsim.recovery]`, LIVE and therefore VALIDATED ----
        //
        // Unlike `[tacsim.time]`, this block has a reader in the same pass that adds
        // it, so *the cut that reads a field is the cut that validates it* applies:
        // a nonsense policy refuses the boot here, at the host, rather than being
        // discovered at a player's first application.
        recovery: recovery_config(&cfg.recovery)?,
        // ---- 16b cut G — the combat arena's five blocks ----
        //
        // Carried here, and **validated below** since 16b cut Q.7. Cut G left them
        // unchecked on the `[tacsim.time]` rule two comments up — *the cut that
        // reads a field is the cut that validates it* — and every block has a
        // reader now (A the arena's, T the match's, S and Q.1/Q.2 the sensors',
        // H the harness's), so the debt fell due for all of them at once. Until
        // it was paid a `[tacsim.arena.tempo].engaged_ms = 0` booted clean and
        // froze arena time. `[tacsim.resolution]` is still only `paths`, which is
        // a list of files the loader does not read yet, so it has nothing to
        // check. The sensors' float is checked where it is converted, below,
        // because that is where the operator's own number is still in hand.
        arena: tacsim::config::ArenaConfig {
            tempo: tacsim::config::TempoConfig {
                quiet_ms: cfg.arena.tempo.quiet_ms,
                alert_ms: cfg.arena.tempo.alert_ms,
                engaged_ms: cfg.arena.tempo.engaged_ms,
                alert_hold_ms: cfg.arena.tempo.alert_hold_ms,
                engaged_hold_ms: cfg.arena.tempo.engaged_hold_ms,
                alert_range_cm: cfg.arena.tempo.alert_range_cm,
                substep_max_ms: cfg.arena.tempo.substep_max_ms,
                stall_ms: cfg.arena.tempo.stall_ms,
            },
            max_catch_up_steps: cfg.arena.max_catch_up_steps,
            // 16b cut E.3: how long a unit holds against another unit in its way
            // before the hold becomes doc 16 §3.4 step 4's stop.
            occupied_stop_ms: cfg.arena.occupied_stop_ms,
            intents: tacsim::config::IntentsConfig {
                max_pending_per_unit: cfg.arena.intents.max_pending_per_unit,
            },
            // 16b cut N.2: the floor under one squad's deliberation requests, in
            // arena milliseconds.
            deliberate_min_ms: cfg.arena.deliberate_min_ms,
            // 16b cut Z.1 (16c N6): the most machines one squad holds, read by
            // both `squads_of` callers.
            squad_size: cfg.arena.squad_size,
            // 16b cut AE.3 (doc 16 §2 W2): the class words mapped and the
            // operator's entries laid over the compiled default — refused here,
            // before `validate` bounds the values, for a word that names no class.
            max_units_by_class: class_caps(&cfg.arena.max_units_by_class)?,
            // 16b cut AF.1 (16c N16): the snapshot cadence, mapped straight
            // across and banded by `validate` below. Nothing reads it until 16b
            // cut AF.2; it is here because the snapshot carries this whole block.
            snapshot_ms: cfg.arena.snapshot_ms,
            snapshot_max_bytes: cfg.arena.snapshot_max_bytes,
            tape_max_bytes: cfg.arena.tape_max_bytes,
            tape_retained_max_bytes: cfg.arena.tape_retained_max_bytes,
            ledger: tacsim::config::LedgerConfig {
                summary_ms: cfg.arena.ledger.summary_ms,
                max_bytes: cfg.arena.ledger.max_bytes,
                max_unflushed_chunks: cfg.arena.ledger.max_unflushed_chunks,
            },
            // 16b cut N.1: the reflex controller's block (deleted in 17b cut M4.6;
            // the block keeps its name: the motor's cadence and path budgets and
            // the stock card's doctrine figures), including the arena's own
            // raised copy of `[atlas].path_max_cells` (16b §9).
            reflex: tacsim::config::ReflexConfig {
                decide_ms: cfg.arena.reflex.decide_ms,
                path_max_cells: cfg.arena.reflex.path_max_cells,
                max_path_queries: cfg.arena.reflex.max_path_queries,
                repath_ms: cfg.arena.reflex.repath_ms,
                withdraw_permille: cfg.arena.reflex.withdraw_permille,
                weight_range: cfg.arena.reflex.weight_range,
                weight_facet: cfg.arena.reflex.weight_facet,
                weight_health: cfg.arena.reflex.weight_health,
                engage_band_permille: cfg.arena.reflex.engage_band_permille,
                // 16b cut Q.7: the lull before a withdrawn unit rallies.
                rally_ms: cfg.arena.reflex.rally_ms,
                // 16b cut E.1: the floor under an en-route stand.
                stand_min_permille: cfg.arena.reflex.stand_min_permille,
                // 16b cut E.4: how long a lost contact is worth driving to, and
                // how long a machine that has seen nobody waits before it goes
                // and looks.
                search_ms: cfg.arena.reflex.search_ms,
                hunt_after_ms: cfg.arena.reflex.hunt_after_ms,
            },
            // Doc 51 unit FL.3 (Q-51-2): no key of `[tacsim.arena]` pins a
            // match's dice seed. A deploy's matches draw theirs from the OS
            // (EXT-P2-11); only a test rig that builds the typed block by hand
            // sets one.
            seed: None,
        },
        match_: tacsim::config::MatchConfig {
            startup_ms: cfg.match_.startup_ms,
            board_timeout_ms: cfg.match_.board_timeout_ms,
            max_duration_ms: cfg.match_.max_duration_ms,
            max_slots_per_side: cfg.match_.max_slots_per_side,
            // 16b cut N.1: the lobby's AI fill.
            ai_fill: cfg.match_.ai_fill,
            // 16b cut D.3 (`B-33`): how long a match every pilot has left runs on.
            unattended_ms: cfg.match_.unattended_ms,
            // 16b cut Y.3 (16c `N4`): how long after a drop `BOARD` takes the
            // tank back.
            reclaim_min_ms: cfg.match_.reclaim_min_ms,
        },
        // 16b cut Y.2 (doc 16 W8): the span of control and the order rate,
        // mapped straight across and checked below with the rest.
        command: tacsim::config::CommandConfig {
            max_span: cfg.command.max_span,
            orders_per_minute: cfg.command.orders_per_minute,
        },
        // 17b cut M1b.1 (doc 17 §5, D-UM-17 as amended): the Compact floor,
        // mapped straight across (default when the table is absent) and banded
        // by `validate` below. The arena captures it at check-out.
        minds: tacsim::config::MindsConfig {
            bulk_maintenance_ms: cfg.minds.bulk_maintenance_ms,
            proving_workers: cfg.minds.proving_workers,
            proving_queued: cfg.minds.proving_queued,
            proving_daily_unit_minutes: cfg.minds.proving_daily_unit_minutes,
            proving_completed_per_character: cfg.minds.proving_completed_per_character,
            proving_bytes_per_character: cfg.minds.proving_bytes_per_character,
            bench_idle_ms: cfg.minds.bench_idle_ms,
            bench_sessions: cfg.minds.bench_sessions,
            bench_state_bytes: cfg.minds.bench_state_bytes,
            bench_eval_ops: cfg.minds.bench_eval_ops,
            bench_eval_result_bytes: cfg.minds.bench_eval_result_bytes,
            odds_floor_permille: cfg.minds.odds_floor_permille,
            // 17b cut M4.3 (doc 17 §9, D-UM-37): the fill's class, by its
            // word, refused by name.
            fill_class: tacsim::arena::core::CoreClass::parse(&cfg.minds.fill_class).ok_or_else(
                || {
                    format!(
                        "[tacsim.minds].fill_class must be 0, I, II or III (it is \"{}\")",
                        cfg.minds.fill_class
                    )
                },
            )?,
            // 17b cut M3.1 (doc 17 §9, D-UM-35): the class table, decoded by
            // its own wire — an absent class or figure is the stock row's —
            // and held by name by `validate` below.
            max_class: tacsim::arena::core::CoreClass::parse(&cfg.minds.max_class).ok_or_else(
                || {
                    format!(
                        "[tacsim.minds].max_class must be 0, I, II or III (it is \"{}\")",
                        cfg.minds.max_class
                    )
                },
            )?,
            // 17b cut M3.1 (doc 17 §9, D-UM-35): the class table, decoded by
            // its own wire — an absent class or figure is the stock row's —
            // and held by name by `validate` below.
            classes: serde_json::from_value(cfg.minds.classes.clone())
                .map_err(|error| format!("[tacsim.minds].classes: {error}"))?,
            // 17b cut M3.5 (doc 17 §9, D-UM-36): the compute pool, mapped
            // straight across and held by name by `validate` below.
            pool_base_ops_s: cfg.minds.pool_base_ops_s,
            pool_per_unit_ops_s: cfg.minds.pool_per_unit_ops_s,
            pool_floor_ops_s: cfg.minds.pool_floor_ops_s,
            // 17b cut M4.1 (doc 17 §6, D-UM-22): the think pool's workers,
            // mapped straight across and held 1 to 32 by `validate` below.
            workers: cfg.minds.workers,
            // 17b cut M4.2 (doc 17 §18): the mind CPU lens's reference
            // figure, mapped straight across and held at least 1 by
            // `validate` below; printed by the minds lane, read by no match.
            cpu_lens_ms: cfg.minds.cpu_lens_ms,
            // Doc 17h cut M8d D3/D4 (Q-M8-6): the fine cap and the revocation term,
            // mapped straight across and held by `validate` below.
            fine_cap_minor: cfg.minds.fine_cap_minor,
            revocation_ic_days: cfg.minds.revocation_ic_days,
            // Doc 17h cut M8d2 (Q-M8-6): the seizure's inspection age and hold.
            seizure_inspection_max_age_ic_days: cfg.minds.seizure_inspection_max_age_ic_days,
            seizure_hold_ic_days: cfg.minds.seizure_hold_ic_days,
        },
        sensors: tacsim::config::SensorsConfig {
            pass_ms: cfg.sensors.pass_ms,
            max_signature_factor_permille: signature_factor_permille(
                cfg.sensors.max_signature_factor,
            )?,
            lost_after_passes: cfg.sensors.lost_after_passes,
            // 16b cut Q.1: the provisional-designator switch.
            designate_on_detection: cfg.sensors.designate_on_detection,
            // 16b cut Q.2: the three numbers behind `SCAN`'s bands and the close
            // look that earns one, mapped straight across.
            condition_green_permille: cfg.sensors.condition_green_permille,
            condition_yellow_permille: cfg.sensors.condition_yellow_permille,
            condition_reach_permille: cfg.sensors.condition_reach_permille,
        },
        resolution: tacsim::config::ResolutionConfig {
            paths: cfg
                .resolution
                .paths
                .iter()
                .map(|path| path.trim().to_string())
                .collect(),
        },
        harness: tacsim::config::HarnessConfig {
            units: cfg.harness.units,
            fighting: cfg.harness.fighting,
            engaged_p99_ms: cfg.harness.engaged_p99_ms,
            max_traces_per_pulse: cfg.harness.max_traces_per_pulse,
            max_path_queries_per_pulse: cfg.harness.max_path_queries_per_pulse,
            max_share_ops_per_pulse: cfg.harness.max_share_ops_per_pulse,
            max_ledger_bytes: cfg.harness.max_ledger_bytes,
            // 16b cut U.2: the five bounds, mapped straight across.
            max_cell_probes_per_pulse: cfg.harness.max_cell_probes_per_pulse,
            max_jam_checks_per_pulse: cfg.harness.max_jam_checks_per_pulse,
            max_rss_growth_kib: cfg.harness.max_rss_growth_kib,
            max_frame_bytes: cfg.harness.max_frame_bytes,
            // Default 512, sized against the fan-out lane's measured acquisition
            // burst (24 panels + 11 contact-notice lines per pilot = 288) so a
            // 24-pilot burst has headroom; whoever moves it next must say why.
            // The burst is the opening's, teammates only: an engaged pulse is
            // unmeasured.
            max_output_events_per_pulse: cfg.harness.max_output_events_per_pulse,
            // 16b cut AF.2 (16c N16): the 30-second lane's snapshot bound,
            // measured before it was set; mapped straight across.
            max_snapshot_bytes: cfg.harness.max_snapshot_bytes,
            // 16b cut AI.1 (16c `B-84`): the per-wake A* cell bound, found or
            // failed, sized on the four-seed measurement; mapped straight across.
            max_path_cells_per_pulse: cfg.harness.max_path_cells_per_pulse,
        },
        // Doc 23 cut S.1 (§7, the lead's L2): the black box's line cap, mapped straight across
        // and banded by `validate` below. `registry_interlock` stays the host's, refused above.
        surface: tacsim::config::SurfaceConfig {
            black_box_max_lines: cfg.surface.black_box_max_lines,
            // Doc 48 unit PL.10: the re-roll delay, banded by `validate` below.
            ore_reroll_ic_days: cfg.surface.ore_reroll_ic_days,
        },
        lode: lode_trial(&cfg.surface),
        // Doc 17h cut M8f: the procurement policy's defaults, mapped straight across and banded
        // by `validate` below.
        procurement: tacsim::config::ProcurementConfig {
            budget_minor_per_ic_month: cfg.procurement.budget_minor_per_ic_month,
            cap_permille: cfg.procurement.cap_permille,
        },
        // Doc 32 cut CF.2: the field host's interval and cap, mapped straight across and banded
        // by `validate` below.
        field: tacsim::config::FieldConfig {
            disengage_s: cfg.field.disengage_s,
            idle_demote_s: cfg.field.idle_demote_s,
            max_units: cfg.field.max_units,
            extract_s: cfg.field.extract_s,
            rescue_bound_s: cfg.field.rescue_bound_s,
            treat_injured_s: cfg.field.treat_injured_s,
            treat_incapacitated_s: cfg.field.treat_incapacitated_s,
            treat_medical_permille: cfg.field.treat_medical_permille,
            raid_director: cfg.field.raid_director,
            raid_lost_permille: cfg.field.raid_lost_permille,
            raid_field_s: cfg.field.raid_field_s,
            launch_cycle_s: cfg.field.launch_cycle_s,
            release_s: cfg.field.release_s,
            captive_bound_s: cfg.field.captive_bound_s,
            eject_capture_permille: cfg.field.eject_capture_permille,
            yield_hold_s: cfg.field.yield_hold_s,
            seed: None,
        },
    };
    // **16b cut Q.7**: the arena's own values, checked here and nowhere else.
    // Each answers one sentence naming the TOML key and the value it was given,
    // and the boot stops on the first. They are pure functions on the typed
    // blocks, so a test rig that builds a `TacsimConfig` by hand — which is how
    // half the arena's fixtures make an edge visible in two pulses — bypasses
    // them, exactly as it bypasses this whole function.
    typed.arena.validate()?;
    typed.match_.validate()?;
    // 16b cut Y.2: `[tacsim.command]` in the same pattern. Like every block
    // here it is validated whether or not the layer is on (16c section 6's Q35
    // ruling): a nonsense value in a file that turns the layer on later must not
    // have booted clean the day before.
    typed.command.validate()?;
    // 17b cut M1b.1: `[tacsim.minds]`, in the same pattern.
    typed.minds.validate()?;
    typed.sensors.validate()?;
    typed.harness.validate()?;
    // Doc 23 cut S.1: `[tacsim.surface].black_box_max_lines`, in the same pattern.
    typed.surface.validate()?;
    typed.procurement.validate()?;
    typed.field.validate()?;
    // Verify here, at the host, so the boot fails with the file's name in the message.
    // The check is pure and the module repeats it at wiring over the same operator
    // sources and the same game seed sources (the lane, when the layer is on — the
    // switch boot.rs passes to `tacsim_module_wired`), so the two cannot disagree.
    let game = if typed.enabled {
        tacsim::definitions::content::game_seed_sources()
    } else {
        Vec::new()
    };
    tacsim::verify_sources_with(&typed, &game)?;
    Ok(typed)
}

/// **[`tacsim_config`] with the published unit designs** (doc 31 cut UD.3,
/// D-31-9): each design's pack, read from the store by the host before the
/// module registers, joins `[tacsim].pack_paths`' packs — but only when the
/// whole set still verifies with it and the fielded catalog still builds. A
/// design that no longer loads (a pack it requires moved, or the server now
/// ships the unit at a higher version) is skipped with a warning naming it: a
/// registry row never fails a boot. With the layer off, no design is added.
///
/// # Errors
///
/// As [`tacsim_config`]; a design never adds an error.
pub fn tacsim_config_with_designs(
    cfg: &TacsimCfg,
    designs: Vec<tacsim::PackSource>,
) -> Result<tacsim::TacsimConfig, String> {
    let mut typed = tacsim_config(cfg)?;
    if !typed.enabled || designs.is_empty() {
        return Ok(typed);
    }
    let game = tacsim::definitions::content::game_seed_sources();
    for design in designs {
        let name = design.name.clone();
        typed.packs.push(design);
        let builds = tacsim::verify_sources_with(&typed, &game).and_then(|packs| {
            tacsim::definitions::Catalog::build_fielded(&packs, tacsim::NS)
                .map_err(|error| error.to_string())
        });
        if let Err(error) = builds {
            typed.packs.pop();
            tracing::warn!(design = %name, %error, "tacsim: a published unit design is not loaded");
        }
    }
    Ok(typed)
}

/// The module-facing [`mush_atlas::AtlasConfig`] (S1, 14-spatial-implementation-plan
/// §3.1): `[atlas]`'s limits, and its `pack_paths` read **host-side** exactly as
/// `[tacsim].pack_paths` are, so an unreadable, oversized or mis-digested pack is a
/// hard boot error naming the file before any module runs.
///
/// # Errors
///
/// A pack file that cannot be read or does not verify, a directory that cannot be
/// listed, more than [`mush_atlas::MAX_CONFIGURED_PACKS`] packs, or a
/// `tile_max_cells` outside `1..=65536`.
pub fn atlas_config(
    cfg: &AtlasCfg,
    worldgen: &WorldgenCfg,
) -> Result<mush_atlas::AtlasConfig, String> {
    let sources = read_pack_sources(&cfg.pack_paths, "[atlas].pack_paths")?;
    if worldgen.hydration_strikes_to_zero == 0 {
        return Err("[worldgen].hydration_strikes_to_zero must be at least 1".to_string());
    }
    let typed = mush_atlas::AtlasConfig {
        tile_max_cells: cfg.tile_max_cells,
        nearest_room_cells: cfg.nearest_room_cells,
        dwell_floor_s: cfg.dwell_floor_s,
        real_cap_s: cfg.real_cap_s.clone(),
        // S3: the hydration knobs live under `[worldgen]` (plan §3.4) and reach the
        // atlas, which owns the standing.
        hydration_cap: worldgen.hydration_cap,
        hydration_strikes_to_zero: worldgen.hydration_strikes_to_zero,
        // S4: the window's margin and cell cap.
        window_margin_m: cfg.window_margin_m,
        window_max_cells: cfg.window_max_cells,
        // S5: the path search's visit budget.
        path_max_cells: cfg.path_max_cells,
        packs: sources
            .into_iter()
            .map(|s| mush_atlas::PackSource {
                name: s.name,
                bytes: s.bytes,
            })
            .collect(),
    };
    // Verified here, at the host, so the boot fails with the file's name in the
    // message; the module repeats the parse at wiring, and two evaluations of a pure
    // function over the same bytes cannot disagree.
    mush_atlas::verify_sources(&typed)?;
    Ok(typed)
}

/// **`[tacsim.arena].max_units_by_class`, typed** (16b cut AE.3; doc 16 §2 W2).
///
/// Two things happen here and nowhere else, because this is the one layer that
/// sees both the operator's words and tacsim's closed [`tacsim::definitions::UnitClass`]:
///
/// 1. A word that names no class refuses the boot, naming it — `mush-config`
///    cannot, since it depends on no tacsim crate, and a cap on a class nobody
///    counts is a cap the operator believes is in force and is not.
/// 2. **The operator's entries are laid over
///    [`tacsim::config::ArenaConfig::default`]'s map** rather than replacing it.
///    `TacsimArenaCfg` is `#[serde(default)]`, so a written table *replaces* the
///    whole map at parse; without this a file that says only `walker = 2` would
///    silently uncap drones. With it the drone's `1` stands unless the operator
///    names the drone: `drone = 24` uncaps it and `drone = 0` forbids it.
///
/// The values are bounded afterwards by [`tacsim::config::ArenaConfig::validate`]
/// (`0` to `24`), which names the key and the value like every other refusal.
fn class_caps(
    written: &std::collections::BTreeMap<String, u32>,
) -> Result<std::collections::BTreeMap<tacsim::definitions::UnitClass, u32>, String> {
    let mut caps = tacsim::config::ArenaConfig::default().max_units_by_class;
    for (word, cap) in written {
        // Doc 18 cut IC2: `hauler` is a class word `UnitClass::parse` knows and no
        // arena fields, so it names no cap either (doc 18 §4.2, D-18-29); doc 20
        // cut SM.3a's `vehicle` is the second such word (D-20-6).
        let class = tacsim::definitions::UnitClass::parse(word)
            .filter(|class| class.fieldable())
            .ok_or_else(|| {
                format!(
                    "[tacsim.arena.max_units_by_class] names a class that is not `armour`, `walker` or \
                 `drone`: {word}"
                )
            })?;
        caps.insert(class, *cap);
    }
    Ok(caps)
}

/// **16b cut G — the one float in `[tacsim]`, converted where converting it is a
/// read.**
///
/// Doc 16 §3.1's determinism ruling (D-16-4) is that authoritative arena state is
/// integer, so `[tacsim.sensors].max_signature_factor` is a TOML float exactly
/// once — here — and the engine is handed
/// [`tacsim::config::SensorsConfig::max_signature_factor_permille`]. The shipped
/// `1.0` arrives as `1000` (it was `1.5` until 16b cut M.4).
///
/// **This is the one value cut G refuses a boot over, and it is not an exception
/// to "the cut that reads a field validates it" — it is that rule.** Converting
/// the number is reading it. A negative factor, a `NaN`, an infinity, or one so
/// large its per-mille has no `u32` cannot be carried, and the only alternative
/// to refusing is inventing a number the operator never wrote.
///
/// The upper bound is the conversion's own, deliberately: a *policy* ceiling on
/// how far a signature may stretch a sensor's range is a sensor fact, and cut S is
/// the cut that reads sensor facts.
///
/// **The floor is 1.0** (16b cut M.4; 16c `B-55`, `T-26`). The factor is not only
/// a ceiling on a signature: the perception pass also scales its **candidate
/// cull** by it (`max_range_cells × cell_cm × factor`), and the range test inside
/// that circle is `max_range × signature / 1000` with every signature row at most
/// 1.0. Below 1.0 the cull is shorter than the range test, and contacts the
/// sensor can see silently vanish — so it is refused by name, on the input,
/// before the round (`0.9995` is refused though it rounds to `1000`).
///
/// # Errors
///
/// A message naming `[tacsim.sensors].max_signature_factor` and the value.
fn signature_factor_permille(factor: f64) -> Result<u32, String> {
    let refuse = |why: &str| {
        Err(format!(
            "[tacsim.sensors].max_signature_factor {factor} {why}: it is read as \
             per mille (1.0 is 1000), so it must be a finite factor from 1.0 to \
             {} inclusive",
            f64::from(u32::MAX) / 1_000.0
        ))
    };
    if !factor.is_finite() {
        return refuse("is not a factor");
    }
    // Checked on the INPUT, before the round: `-0.0001` rounds to `-0.0` and
    // `0.9995` to `1000`, and neither may pass.
    if factor < 1.0 {
        return Err(format!(
            "[tacsim.sensors].max_signature_factor {factor} is too small: it must be \
             at least 1.0: the ceiling scales the candidate cull, and a cull shorter \
             than the range test would drop contacts the sensor can see"
        ));
    }
    let permille = (factor * 1_000.0).round();
    if !permille.is_finite() || permille > f64::from(u32::MAX) {
        return refuse("is too large to carry");
    }
    // Exact: the two guards above leave `permille` a whole, non-negative,
    // finite value inside `u32`'s range, and a float-to-integer cast in Rust is
    // saturating rather than panicking or undefined even when they do not.
    Ok(permille as u32)
}

/// **E7r1 R4 — `[tacsim.recovery]`, validated at the host.**
///
/// A disabled provider validates nothing but its own disabled-ness: the block may
/// then be as empty as it likes, which is what keeps a server that has never heard of
/// recovery bit-identical to one built before the residue pass. An **enabled** one
/// must name a pool account, at least one tier, a positive application cap, a
/// positive cooldown and a known insurance word — because each of those is read at a
/// grant, and a grant is not the place to discover the policy is nonsense.
///
/// # Errors
///
/// A message naming `[tacsim.recovery]` and the exact key, so the boot failure is
/// actionable without reading this function.
fn recovery_config(
    cfg: &mush_config::config::TacsimRecoveryCfg,
) -> Result<tacsim::TacsimRecoveryConfig, String> {
    let insurance = cfg.insurance.trim().to_string();
    let tiers: Vec<String> = cfg
        .tiers
        .iter()
        .map(|tier| tier.trim().to_string())
        .filter(|tier| !tier.is_empty())
        .collect();
    if cfg.enabled {
        if cfg.pool_account == 0 {
            return Err(
                "[tacsim.recovery]: an enabled provider needs `pool_account` — a pool that \
                 names no account can never be exhausted OR funded, and 'funded, never \
                 infinite' is the whole rule"
                    .to_owned(),
            );
        }
        if tiers.is_empty() {
            return Err(
                "[tacsim.recovery]: an enabled provider needs at least one entry in `tiers`; \
                 a grant names one"
                    .to_owned(),
            );
        }
        if cfg.applications_per_principal == 0 {
            return Err(
                "[tacsim.recovery]: `applications_per_principal` is at least 1; zero would \
                 refuse every applicant silently"
                    .to_owned(),
            );
        }
        if cfg.cooldown_days == 0 {
            return Err(
                "[tacsim.recovery]: `cooldown_days` is at least 1 (10b §7's RECOVERY_COOLDOWN \
                 is 14)"
                    .to_owned(),
            );
        }
        if cfg.upkeep_per_period < 0 {
            return Err("[tacsim.recovery]: `upkeep_per_period` is not negative".to_owned());
        }
        if cfg.pool_floor < 0 {
            return Err("[tacsim.recovery]: `pool_floor` is not negative".to_owned());
        }
    }
    if tiers.len() > tacsim::MAX_RECOVERY_TIERS {
        return Err(format!(
            "[tacsim.recovery]: `tiers` declares {} entries; this server takes at most {}",
            tiers.len(),
            tacsim::MAX_RECOVERY_TIERS
        ));
    }
    if !tacsim::RECOVERY_INSURANCE_WORDS.contains(&insurance.as_str()) {
        return Err(format!(
            "[tacsim.recovery]: `insurance` is one of {}; `{insurance}` is a policy nothing \
             applies",
            tacsim::RECOVERY_INSURANCE_WORDS.join(" | ")
        ));
    }
    // Doc 41 cut RS.3: the window is read whatever `enabled` says (it times every salvage
    // claim, not the loaner provider), so it is checked whatever `enabled` says.
    // Doc 41 cut RS.10: at least the owner's 28-IC-day floor on a wait for a player's answer.
    if !(tacsim::config::MIN_CLAIM_WINDOW_IC_DAYS..=365).contains(&cfg.claim_window_ic_days) {
        return Err(format!(
            "[tacsim.recovery]: `claim_window_ic_days` is between {} and 365 IC days; `{}` is a \
             window no claim may run",
            tacsim::config::MIN_CLAIM_WINDOW_IC_DAYS,
            cfg.claim_window_ic_days
        ));
    }
    if !(1..=tacsim::surface::retrieval::MAX_RETRIEVAL_WINDOW_IC_DAYS)
        .contains(&cfg.retrieval_window_ic_days)
    {
        return Err(format!(
            "[tacsim.recovery]: `retrieval_window_ic_days` is between 1 and {} IC days; `{}` is \
             a window no retrieval can run",
            tacsim::surface::retrieval::MAX_RETRIEVAL_WINDOW_IC_DAYS,
            cfg.retrieval_window_ic_days
        ));
    }
    Ok(tacsim::TacsimRecoveryConfig {
        enabled: cfg.enabled,
        pool_account: cfg.pool_account,
        pool_floor: cfg.pool_floor,
        tiers,
        applications_per_principal: cfg.applications_per_principal,
        cooldown_secs: i64::from(cfg.cooldown_days).saturating_mul(24 * 60 * 60),
        max_operational_assets: cfg.max_operational_assets,
        insurance,
        upkeep_per_period: cfg.upkeep_per_period,
        inspect_s: cfg.inspect_s,
        attach_s: cfg.attach_s,
        load_s: cfg.load_s,
        // Doc 41 cut RS.3: the contest window from the config file (48 real hours by default).
        claim_window_ic_s: cfg.claim_window_ic_days.saturating_mul(86_400),
        // Doc 41 cut RS.5 (Q-41-11): both retrieval windows, IC days (28 by default).
        retrieval_window_ic_days: cfg.retrieval_window_ic_days,
    })
}

/// The most pack files this host will read for one `[tacsim]` path list.
///
/// A host mirror of `tacsim::MAX_CONFIGURED_PACKS`, so the **listing** pass can
/// consult it (independent verify B5). `verify_sources` keeps its own check of the
/// combined `packs + seeds` count as the defence-in-depth repeat.
pub const MAX_TACSIM_CONFIGURED_PACKS: usize = tacsim::MAX_CONFIGURED_PACKS;

/// Read every configured pack path into `(name, bytes)` pairs, deterministically.
///
/// **Two passes, and the order is the point** (independent verify B5). The cap whose
/// doc-comment says *"Boot reads every one of them, so the list is bounded"* used to be
/// applied by `verify_sources` **after** every configured file had already been read
/// into memory: 200 pack files cost 200 × up-to-512 KiB of resident bytes before the
/// boot refused, and the refusal printed the count that got materialized — inverting
/// this tree's own "bounded on records visited, not matched" discipline at the one
/// place it is a boot precondition. So the candidate list is accumulated first and the
/// cap is applied to it, and only then is anything read. Sorted-directory order
/// (OPEN 1) is unchanged: the listing pass is where the sort happens.
fn read_pack_sources(paths: &[String], label: &str) -> Result<Vec<tacsim::PackSource>, String> {
    let mut candidates: Vec<std::path::PathBuf> = Vec::new();
    for entry in paths {
        let path = std::path::Path::new(entry.trim());
        if path.is_dir() {
            let listing = std::fs::read_dir(path)
                .map_err(|error| format!("{label}: {} could not be listed: {error}", entry))?;
            // Sorted, so which pack "wins" a duplicate `(id, version)` never depends
            // on the order the filesystem happened to hand them back.
            let mut files: Vec<std::path::PathBuf> = Vec::new();
            for item in listing {
                let item = item
                    .map_err(|error| format!("{label}: {} could not be listed: {error}", entry))?;
                let candidate = item.path();
                if candidate.extension().is_some_and(|e| e == "json") {
                    files.push(candidate);
                } else if candidate.is_dir() {
                    let sub_listing = std::fs::read_dir(&candidate).map_err(|error| {
                        format!(
                            "{label}: {} could not be listed: {error}",
                            candidate.display()
                        )
                    })?;
                    for sub_item in sub_listing {
                        let sub_item = sub_item.map_err(|error| {
                            format!(
                                "{label}: {} could not be listed: {error}",
                                candidate.display()
                            )
                        })?;
                        let sub_path = sub_item.path();
                        if sub_path.extension().is_some_and(|e| e == "json") {
                            files.push(sub_path);
                        }
                    }
                }
            }
            files.sort();
            if files.len() > MAX_TACSIM_CONFIGURED_PACKS {
                return Err(format!(
                    "{label}: {} holds {} pack files; this server loads at most \
                     {MAX_TACSIM_CONFIGURED_PACKS}",
                    entry,
                    files.len()
                ));
            }
            candidates.extend(files);
        } else {
            candidates.push(path.to_path_buf());
        }
        if candidates.len() > MAX_TACSIM_CONFIGURED_PACKS {
            return Err(format!(
                "{label}: {} pack files are configured; this server loads at most \
                 {MAX_TACSIM_CONFIGURED_PACKS}",
                candidates.len()
            ));
        }
    }
    let section = label.split('.').next().unwrap_or(label);
    let mut out: Vec<tacsim::PackSource> = Vec::with_capacity(candidates.len());
    for file in candidates {
        let (name, bytes) = read_pack_file(&file, section)?;
        out.push(tacsim::PackSource { name, bytes });
    }
    sort_pack_sources_by_requires(&mut out);
    Ok(out)
}

/// Topologically order `sources` by `manifest.requires` while preserving their
/// original (sorted/configured) index as the tie-breaker when no dependency
/// connects two files (doc 34 cut CS.5e). Unparseable files or cycles remain in
/// their original relative positions so `verify_sources` reports the exact file.
fn sort_pack_sources_by_requires(sources: &mut Vec<tacsim::PackSource>) {
    if sources.len() <= 1 {
        return;
    }
    let n = sources.len();
    let mut id_to_idx: std::collections::BTreeMap<String, usize> =
        std::collections::BTreeMap::new();
    let mut reqs_by_idx: Vec<Vec<String>> = Vec::with_capacity(n);

    for (idx, src) in sources.iter().enumerate() {
        let mut req_ids = Vec::new();
        if let Ok(val) = serde_json::from_str::<serde_json::Value>(&src.bytes)
            && let Some(manifest) = val.get("manifest").and_then(serde_json::Value::as_object)
        {
            if let Some(id) = manifest.get("id").and_then(serde_json::Value::as_str) {
                id_to_idx.entry(id.to_string()).or_insert(idx);
            }
            if let Some(reqs) = manifest
                .get("requires")
                .and_then(serde_json::Value::as_array)
            {
                for r in reqs {
                    if let Some(dep_id) = r.get("id").and_then(serde_json::Value::as_str) {
                        req_ids.push(dep_id.to_string());
                    }
                }
            }
        }
        reqs_by_idx.push(req_ids);
    }

    let mut in_degree = vec![0_usize; n];
    let mut dependents: Vec<Vec<usize>> = vec![Vec::new(); n];
    for (idx, reqs) in reqs_by_idx.iter().enumerate() {
        for dep_id in reqs {
            if let Some(&dep_idx) = id_to_idx.get(dep_id)
                && dep_idx != idx
                && let Some(deps) = dependents.get_mut(dep_idx)
                && !deps.contains(&idx)
            {
                deps.push(idx);
                if let Some(deg) = in_degree.get_mut(idx) {
                    *deg += 1;
                }
            }
        }
    }

    let mut ready: std::collections::BTreeSet<usize> = in_degree
        .iter()
        .enumerate()
        .filter_map(|(idx, &deg)| (deg == 0).then_some(idx))
        .collect();
    let mut order: Vec<usize> = Vec::with_capacity(n);
    while let Some(idx) = ready.pop_first() {
        order.push(idx);
        if let Some(deps) = dependents.get(idx) {
            for &next in deps {
                if let Some(deg) = in_degree.get_mut(next) {
                    *deg = deg.saturating_sub(1);
                    if *deg == 0 {
                        ready.insert(next);
                    }
                }
            }
        }
    }

    if order.len() < n {
        for idx in 0..n {
            if !order.contains(&idx) {
                order.push(idx);
            }
        }
    }

    let mut old: Vec<Option<tacsim::PackSource>> =
        std::mem::take(sources).into_iter().map(Some).collect();
    for idx in order {
        if let Some(slot) = old.get_mut(idx)
            && let Some(src) = slot.take()
        {
            sources.push(src);
        }
    }
}

/// Read one pack file for `section`, refusing anything over
/// [`MAX_TACSIM_PACK_BYTES`] — the one size a pack file may be, whichever section
/// names it.
fn read_pack_file(path: &std::path::Path, section: &str) -> Result<(String, String), String> {
    let name = path.display().to_string();
    let meta = std::fs::metadata(path)
        .map_err(|error| format!("{section} {name} could not be read: {error}"))?;
    if meta.len() > MAX_TACSIM_PACK_BYTES {
        return Err(format!(
            "{section} {name} is larger than this server will read ({MAX_TACSIM_PACK_BYTES} bytes)"
        ));
    }
    let bytes = std::fs::read_to_string(path)
        .map_err(|error| format!("{section} {name} could not be read: {error}"))?;
    Ok((name, bytes))
}

#[cfg(test)]
mod tests {
    use super::*;

    fn economy_cfg(toml_text: &str) -> EconomyCfg {
        toml::from_str::<mush_config::config::Config>(toml_text)
            .expect("the config parses")
            .economy
    }

    /// SP1 (D-LBK-7): `[economy.cadences]` converts into the economy's typed
    /// declarations with `create_cadence`'s defaults, and an absent table declares
    /// nothing.
    #[test]
    fn sp1_economy_cadences_convert_with_defaults() {
        assert!(
            economy_config(&EconomyCfg::default())
                .expect("defaults convert")
                .cadences
                .is_empty()
        );
        let cfg = economy_cfg(
            "[economy.cadences.\"chronicle.period\"]\nperiod_secs = 2592000\n\n\
             [economy.cadences.\"sr.month\"]\nclock = \"real_utc\"\nperiod_secs = 604800\n\
             catch_up = 5\n",
        );
        let typed = economy_config(&cfg).expect("a well-formed list converts");
        assert_eq!(typed.cadences.len(), 2);
        let chronicle = &typed.cadences["chronicle.period"];
        assert_eq!(chronicle.clock, mush_economy::DeclaredCadenceClock::WorldIc);
        assert_eq!(chronicle.period_secs, 2_592_000);
        assert_eq!(chronicle.catch_up, mush_economy::DEFAULT_CATCH_UP);
        let month = &typed.cadences["sr.month"];
        assert_eq!(month.clock, mush_economy::DeclaredCadenceClock::RealUtc);
        assert_eq!((month.period_secs, month.catch_up), (604_800, 5));
    }

    /// **E7 cut 1, the B lens: a malformed pack FILE refuses the boot and names it.**
    ///
    /// This is the opposite answer to a corrupt stored `tacsim:*` document, which is
    /// skipped loudly while the world boots (`tacsim::store`'s table). Both are
    /// asserted, in different crates, on purpose: a file is the operator's declared
    /// intent and refusing to start over a typo they can fix is right; a stored document
    /// is this world's accumulated history and refusing to start over one row of it is
    /// not (10b §4 rule 2, §3.1 invariant (iv)).
    #[test]
    fn e7c1_boot_a_malformed_pack_file_refuses_the_boot_and_names_it() {
        let dir = std::env::temp_dir().join(format!(
            "e7c1-packs-{}-{}",
            std::process::id(),
            std::time::SystemTime::now()
                .duration_since(std::time::UNIX_EPOCH)
                .map(|d| d.as_nanos())
                .unwrap_or_default()
        ));
        std::fs::create_dir_all(&dir).expect("a scratch directory");
        let write = |name: &str, body: &str| {
            let path = dir.join(name);
            std::fs::write(&path, body).expect("writes");
            path.display().to_string()
        };

        // The good case first: the built-in fixture, written out and read back, boots.
        let core = write("tacsim_core.json", tacsim::fixture::CORE_JSON);
        let corridor = write("tacsim_corridor.json", tacsim::fixture::CORRIDOR_JSON);
        let good = TacsimCfg {
            enabled: true,
            pack_paths: vec![core.clone()],
            seed_paths: vec![corridor.clone()],
            corridor: tacsim::fixture::CORRIDOR_PACK.to_string(),
            ..TacsimCfg::default()
        };
        let typed = tacsim_config(&good).expect("the fixture packs load");
        assert_eq!(typed.packs.len(), 1);
        assert_eq!(typed.seeds.len(), 1);

        // A file that does not exist, one that is not a pack, one with an unknown key,
        // and one whose declared digest was computed over other bytes: every message
        // names **the file**.
        let missing = dir.join("nope.json").display().to_string();
        let garbage = write("garbage.json", "{ this is not json");
        let unknown_key = write(
            "unknown.json",
            &tacsim::fixture::CORE_JSON.replacen("\"entries\"", "\"surprise\": 1, \"entries\"", 1),
        );
        let bad_digest = write(
            "bad_digest.json",
            &tacsim::fixture::CORE_JSON.replacen(
                "db2702631983de33bf61e3018b7cede2add8c5aa127ae49ca26e0256bd1a6049",
                "0000000000000000000000000000000000000000000000000000000000000000",
                1,
            ),
        );
        for (path, needle) in [
            (&missing, "could not be read"),
            (&garbage, "not a pack"),
            (&unknown_key, "unknown field"),
            (&bad_digest, "not this pack's digest"),
        ] {
            let cfg = TacsimCfg {
                enabled: true,
                pack_paths: vec![path.clone()],
                ..TacsimCfg::default()
            };
            let refused = tacsim_config(&cfg).expect_err(path);
            assert!(refused.contains(path), "the file must be named: {refused}");
            assert!(refused.contains(needle), "{path}: {refused}");
        }

        // A missing `requires`, and a `requires` version mismatch: both fail closed,
        // both name the file that declared the dependency.
        let seed_only = TacsimCfg {
            enabled: true,
            seed_paths: vec![corridor.clone()],
            ..TacsimCfg::default()
        };
        let refused = tacsim_config(&seed_only).expect_err("a missing dependency");
        assert!(refused.contains(&corridor), "{refused}");
        assert!(refused.contains("does not load"), "{refused}");
        let core_v2 = write(
            "core_v2.json",
            &tacsim::fixture::CORE_JSON.replacen("\"version\": 1", "\"version\": 2", 1),
        );
        let mismatch = TacsimCfg {
            enabled: true,
            pack_paths: vec![core_v2.clone()],
            seed_paths: vec![corridor.clone()],
            ..TacsimCfg::default()
        };
        let refused = tacsim_config(&mismatch).expect_err("a version mismatch");
        // The v2 file's own digest no longer matches, which is itself the right
        // refusal — a version bump is new content and needs a new digest.
        assert!(refused.contains(&core_v2), "{refused}");

        // `enabled = false` reads nothing at all: even a path that does not exist is
        // untouched, because an unconfigured server does not go to the filesystem for a
        // layer it is not running.
        let off = TacsimCfg {
            pack_paths: vec![missing.clone()],
            ..TacsimCfg::default()
        };
        let typed = tacsim_config(&off).expect("an off layer reads nothing");
        assert!(typed.packs.is_empty() && !typed.enabled);

        let _ = std::fs::remove_dir_all(&dir);
    }

    /// **Doc 31 cut UD.3** (D-31-9): a published design joins the packs when the
    /// set verifies with it; one that does not — here, bytes that are no pack —
    /// is skipped and the boot goes on; with the layer off, none is added.
    #[test]
    fn ud3_a_design_that_no_longer_verifies_never_fails_the_boot() {
        let laser: serde_json::Value = serde_json::from_str(include_str!(
            "../../tacsim/content/units/line_tank_laser.json"
        ))
        .expect("JSON");
        let rules = &laser["entries"]["tacsim.unit.line_tank_laser"]["def"];
        let checked = tacsim::design::check("tacsim.unit.design_srv", 1, rules);
        let pack = checked.pack.expect("the design holds");
        let good = tacsim::PackSource {
            name: "<design tacsim.unit.design_srv@1>".into(),
            bytes: serde_json::to_string_pretty(&pack).expect("text"),
        };
        let bad = tacsim::PackSource {
            name: "<design tacsim.unit.design_bad@1>".into(),
            bytes: "{\"manifest\": {}}".into(),
        };
        let on = TacsimCfg {
            enabled: true,
            ..TacsimCfg::default()
        };
        let typed = tacsim_config_with_designs(&on, vec![bad.clone(), good.clone()])
            .expect("a bad design never fails the boot");
        let names: Vec<&str> = typed.packs.iter().map(|p| p.name.as_str()).collect();
        assert_eq!(names, vec![good.name.as_str()]);
        let off = tacsim_config_with_designs(&TacsimCfg::default(), vec![good])
            .expect("an off layer reads nothing");
        assert!(off.packs.is_empty());
    }

    /// **Doc 53 unit CS.10a**: a registry keeps the older versions of a design whose file has
    /// shipped at a higher one, and the boot goes on without them. A shipped tank stands in for that
    /// file, because the shipped content is compiled in.
    #[test]
    fn cs10a_the_registry_versions_below_the_shipped_one_do_not_stop_the_boot() {
        use tacsim::definitions::{Catalog, content};

        let id = "tacsim.pack.line_tank_laser";
        let shipped = content::fielded_sources()
            .into_iter()
            .find_map(|source| {
                let pack: serde_json::Value = serde_json::from_str(&source.bytes).ok()?;
                (pack["manifest"]["id"] == id).then_some(pack)
            })
            .expect("the shipped tank");
        let newest = shipped["manifest"]["version"].as_u64().expect("a version");
        assert!(newest > 1, "the test needs an older version");
        // The row of one version, with the text of the shipped file or with an edit.
        let row = |version: u64, edited: bool| {
            let mut pack = shipped.clone();
            pack["manifest"]["version"] = version.into();
            if edited {
                pack["manifest"]["requires"]
                    .as_array_mut()
                    .expect("requires")
                    .reverse();
            }
            let content = mush_content::parse_pack(&pack.to_string()).expect("a pack");
            let digest = tacsim::pack::rules_pack_of(content)
                .and_then(|rules| rules.computed_digest())
                .expect("a digest");
            pack["manifest"]["digest"] = digest.to_hex().into();
            tacsim::PackSource {
                name: format!("<design {id}@{version}>"),
                bytes: pack.to_string(),
            }
        };
        let on = TacsimCfg {
            enabled: true,
            ..TacsimCfg::default()
        };
        // The unit's version in the catalog that a boot builds with these rows.
        let boot = |rows: Vec<tacsim::PackSource>| {
            let typed = tacsim_config_with_designs(&on, rows).expect("a configuration");
            let packs =
                tacsim::verify_sources_with(&typed, &content::game_seed_sources()).expect("packs");
            let catalog = Catalog::build_fielded(&packs, tacsim::NS).expect("the boot's catalog");
            catalog
                .references
                .iter()
                .find(|(unit, _)| unit.as_str() == "tacsim.unit.line_tank_laser")
                .expect("the unit")
                .1
                .version()
        };
        let newest_u32 = u32::try_from(newest).expect("a version");
        assert_eq!(boot(vec![row(1, false)]), newest_u32);
        assert_eq!(boot(vec![row(1, false), row(newest, false)]), newest_u32);
        assert_eq!(boot(vec![row(newest, true)]), newest_u32, "another text");
        // A version above the shipped one still takes its place.
        let raised = vec![
            row(1, false),
            row(newest + 1, false),
            row(newest + 2, false),
        ];
        assert_eq!(boot(raised), newest_u32 + 2);
    }

    /// **Doc 20 cut SM.10 (§9.4; lead ruling 9, D16)**: `[tacsim.surface].registry_interlock =
    /// false` refuses the boot with the exact line, on or off; `true` (the default) boots.
    #[test]
    fn sm10_an_interlock_set_false_refuses_the_boot() {
        let off = TacsimCfg {
            surface: mush_config::config::TacsimSurfaceCfg {
                registry_interlock: false,
                ..mush_config::config::TacsimSurfaceCfg::default()
            },
            ..TacsimCfg::default()
        };
        assert_eq!(
            tacsim_config(&off).expect_err("the interlock off refuses"),
            "[tacsim.surface].registry_interlock = false is not supported: the Registry \
             interlock is phase 1's only claim enforcement until the fight exists (doc 20 §9.4)."
        );
        assert!(tacsim_config(&TacsimCfg::default()).is_ok());
        // Doc 17h cut M8f: `[tacsim.procurement]` maps straight across, both band ends boot.
        for (body, budget, cap) in [
            ("budget_minor_per_ic_month = 1\ncap_permille = 1\n", 1, 1),
            (
                "budget_minor_per_ic_month = 100000000\ncap_permille = 1000\n",
                100_000_000,
                1000,
            ),
        ] {
            let cfg = tacsim_cfg(&format!("[tacsim.procurement]\n{body}"));
            let typed = tacsim_config(&cfg).expect("a banded procurement block boots");
            assert_eq!(
                typed.procurement,
                tacsim::config::ProcurementConfig {
                    budget_minor_per_ic_month: budget,
                    cap_permille: cap,
                }
            );
        }
    }

    /// **Doc 48 unit PL.10 (Q-48-61)**: `[tacsim.surface].ore_reroll_ic_days` maps straight
    /// across, defaults to 28, boots at both band ends (0, finite ore; 365) and refuses 366 with
    /// the line naming the key.
    #[test]
    fn pl10_the_ore_reroll_delay_maps_across_and_is_banded() {
        let typed = tacsim_config(&TacsimCfg::default()).expect("the default boots");
        assert_eq!(typed.surface.ore_reroll_ic_days, 28);
        for days in [0_u16, 365] {
            let cfg = tacsim_cfg(&format!("[tacsim.surface]\nore_reroll_ic_days = {days}\n"));
            let typed = tacsim_config(&cfg).expect("a banded delay boots");
            assert_eq!(typed.surface.ore_reroll_ic_days, days);
        }
        // The lode test: off by default; a table that is not there leaves it off and boots.
        let trial = |text: &str| tacsim_config(&tacsim_cfg(text)).expect("boots").lode;
        assert_eq!(trial(""), None);
        assert_eq!(
            trial("[tacsim.surface]\ntrial_site = \"ahuna_port\"\n"),
            Some(tacsim::surface::lode::LodeTrial {
                site: "ahuna_port".to_owned(),
                table: None,
            })
        );
        assert_eq!(
            trial(
                "[tacsim.surface]\ntrial_site = \"ahuna_port\"\ntrial_table = \"no/such.json\"\n"
            ),
            None
        );
        let cfg = tacsim_cfg("[tacsim.surface]\nore_reroll_ic_days = 366\n");
        assert_eq!(
            tacsim_config(&cfg).expect_err("past the band"),
            "[tacsim.surface].ore_reroll_ic_days must be 0 to 365 IC days (it is 366)"
        );
    }

    /// A directory in `pack_paths` is searched, in **sorted** order, so which pack wins
    /// a duplicate `(id, version)` never depends on what the filesystem happened to
    /// hand back — and a genuine duplicate is refused naming both files.
    #[test]
    fn e7c1_boot_a_pack_directory_is_read_in_sorted_order_and_a_duplicate_refuses() {
        let dir = std::env::temp_dir().join(format!("e7c1-dir-{}", std::process::id()));
        let _ = std::fs::remove_dir_all(&dir);
        std::fs::create_dir_all(&dir).expect("a scratch directory");
        std::fs::write(dir.join("a.json"), tacsim::fixture::CORE_JSON).expect("writes");
        std::fs::write(dir.join("b.json"), tacsim::fixture::CORE_JSON).expect("writes");
        let cfg = TacsimCfg {
            enabled: true,
            pack_paths: vec![dir.display().to_string()],
            ..TacsimCfg::default()
        };
        let refused = tacsim_config(&cfg).expect_err("two files declaring one version");
        assert!(
            refused.contains("a.json") && refused.contains("b.json"),
            "{refused}"
        );
        assert!(refused.contains("already declares"), "{refused}");
        let _ = std::fs::remove_dir_all(&dir);
    }

    // ---- E7 cut 1 independent verify fold ----

    /// **B5 (covers S6) — the configured-pack cap is applied BEFORE any file is read.**
    ///
    /// `read_pack_sources` walked each configured directory with no bound on the file
    /// count and called `read_one_pack` for every `*.json` it found, each producing a
    /// `PackSource` holding the whole file, up to `MAX_TACSIM_PACK_BYTES`. Only
    /// afterwards did `verify_sources` count them and refuse past
    /// `MAX_CONFIGURED_PACKS` — so the cap whose doc-comment says *"Boot reads every one
    /// of them, so the list is bounded"* was applied after the reading it exists to
    /// bound, and the refusal printed the count that had already been materialized.
    ///
    /// The second half is what proves the ordering rather than merely the message: the
    /// same directory, filled with entries that **cannot be read at all**, still refuses
    /// with the cap. If anything were read first, the refusal would name the read
    /// failure instead.
    #[test]
    fn vf_b5_the_configured_pack_cap_is_applied_before_any_file_is_read() {
        let dir = std::env::temp_dir().join(format!(
            "e7c1-cap-{}-{}",
            std::process::id(),
            std::time::SystemTime::now()
                .duration_since(std::time::UNIX_EPOCH)
                .map(|d| d.as_nanos())
                .unwrap_or_default()
        ));
        let readable = dir.join("readable");
        let unreadable = dir.join("unreadable");
        std::fs::create_dir_all(&readable).expect("a scratch directory");
        std::fs::create_dir_all(&unreadable).expect("a scratch directory");
        for i in 0..=MAX_TACSIM_CONFIGURED_PACKS {
            std::fs::write(
                readable.join(format!("p{i:03}.json")),
                tacsim::fixture::CORE_JSON,
            )
            .expect("writes");
            // A *directory* named `*.json`: it is listed as a candidate and cannot be
            // read, so reading it would produce "could not be read" rather than the cap.
            std::fs::create_dir_all(unreadable.join(format!("p{i:03}.json")))
                .expect("a scratch entry");
        }
        for (path, label) in [(&readable, "readable"), (&unreadable, "unreadable")] {
            let cfg = TacsimCfg {
                enabled: true,
                pack_paths: vec![path.display().to_string()],
                ..TacsimCfg::default()
            };
            let refused = tacsim_config(&cfg).expect_err(label);
            assert!(
                refused.contains(&path.display().to_string()),
                "{label}: the directory must be named: {refused}"
            );
            assert!(
                refused.contains(&(MAX_TACSIM_CONFIGURED_PACKS + 1).to_string())
                    && refused.contains(&MAX_TACSIM_CONFIGURED_PACKS.to_string()),
                "{label}: the count and the cap must both be named: {refused}"
            );
            assert!(
                !refused.contains("could not be read"),
                "{label}: nothing may have been read yet: {refused}"
            );
        }
        // And a directory inside the cap is still read, in sorted order, as before.
        let small = dir.join("small");
        std::fs::create_dir_all(&small).expect("a scratch directory");
        std::fs::write(small.join("core.json"), tacsim::fixture::CORE_JSON).expect("writes");
        let cfg = TacsimCfg {
            enabled: true,
            pack_paths: vec![small.display().to_string()],
            ..TacsimCfg::default()
        };
        assert_eq!(tacsim_config(&cfg).expect("one pack loads").packs.len(), 1);
        let _ = std::fs::remove_dir_all(&dir);
    }

    /// **Doc 34 cut CS.5e**: a configured pack/seed directory discovers `.json`
    /// files in nested subdirectories (`a_corridor/` vs `z_core/`) and
    /// topologically orders them by `manifest.requires` so dependencies precede
    /// dependents regardless of filename sort order.
    #[test]
    fn cs5e_pack_directory_discovers_subdirectories_and_sorts_by_requires() {
        let dir = std::env::temp_dir().join(format!(
            "cs5e-dir-{}-{}",
            std::process::id(),
            std::time::SystemTime::now()
                .duration_since(std::time::UNIX_EPOCH)
                .map(|d| d.as_nanos())
                .unwrap_or_default()
        ));
        let sub_a = dir.join("a_corridor");
        let sub_z = dir.join("z_core");
        std::fs::create_dir_all(&sub_a).expect("a_corridor subdir");
        std::fs::create_dir_all(&sub_z).expect("z_core subdir");
        // Write the dependent pack (`tacsim.corridor.ceres_phobos`, which requires `tacsim.core@1`)
        // under `a_corridor/00_corridor.json` so it sorts FIRST alphabetically.
        std::fs::write(
            sub_a.join("00_corridor.json"),
            tacsim::fixture::CORRIDOR_JSON,
        )
        .expect("writes corridor");
        // Write the required base pack (`tacsim.core@1`) under `z_core/99_core.json` so it sorts LAST alphabetically.
        std::fs::write(sub_z.join("99_core.json"), tacsim::fixture::CORE_JSON)
            .expect("writes core");

        let sources =
            read_pack_sources(&[dir.display().to_string()], "[tacsim].seed_paths").expect("reads");
        assert_eq!(sources.len(), 2);
        assert!(
            sources[0].name.ends_with("99_core.json"),
            "expected required base pack first, got {}",
            sources[0].name
        );
        assert!(
            sources[1].name.ends_with("00_corridor.json"),
            "expected dependent pack second, got {}",
            sources[1].name
        );

        let _ = std::fs::remove_dir_all(&dir);
    }

    // ---- 16b cut G — the combat arena's five blocks ----

    fn tacsim_cfg(toml_text: &str) -> TacsimCfg {
        toml::from_str::<mush_config::config::Config>(toml_text)
            .expect("the config parses")
            .tacsim
    }

    /// Doc 51 unit FL.3 (Q-51-2): **no config file pins a match's dice seed.**
    ///
    /// `ArenaConfig::seed` is a test rig's knob. A deploy's matches draw their
    /// seed from the OS (EXT-P2-11), so the key must not exist for an operator
    /// to write: `[tacsim.arena]` refuses it as it refuses any unknown key, and
    /// what the mapper hands the game pins nothing.
    #[test]
    fn fl3_no_config_key_pins_a_match_seed() {
        let named = toml::from_str::<mush_config::config::Config>("[tacsim.arena]\nseed = 7\n");
        assert!(
            named.is_err(),
            "`[tacsim.arena].seed` parsed; a config file must not be able to pin a match's seed"
        );
        let typed = tacsim_config(&tacsim_cfg("")).expect("the defaults map");
        assert_eq!(typed.arena.seed, None, "a deploy pins no seed");
        let typed = tacsim_config(&tacsim_cfg("[tacsim.arena]\nsquad_size = 3\n"))
            .expect("a written block maps");
        assert_eq!(typed.arena.seed, None, "a written arena block pins none");
    }

    /// Cut G: **every** value of the five blocks crosses the mapper unchanged.
    ///
    /// Written with values that are all different from the defaults, so a field
    /// the mapper forgot shows up as the default rather than as the number the
    /// operator wrote — the failure this test exists to catch, and the one a
    /// defaults-only assertion could not see.
    #[test]
    fn cut_g_the_arena_blocks_round_trip_through_the_mapper() {
        let cfg = tacsim_cfg(
            "[tacsim.arena]\n\
             max_catch_up_steps = 2\n\
             occupied_stop_ms = 1500\n\
             deliberate_min_ms = 12000\n\
             squad_size = 3\n\
             max_units_by_class = { drone = 2, walker = 3 }\n\
             snapshot_ms = 2500\n\
             [tacsim.arena.tempo]\n\
             quiet_ms = 4000\n\
             alert_ms = 900\n\
             engaged_ms = 400\n\
             alert_hold_ms = 20000\n\
             engaged_hold_ms = 9000\n\
             alert_range_cm = 120000\n\
             substep_max_ms = 200\n\
             stall_ms = 1500\n\
             [tacsim.arena.intents]\n\
             max_pending_per_unit = 3\n\
             [tacsim.arena.ledger]\n\
             summary_ms = 2500\n\
             max_bytes = 1048576\n\
             max_unflushed_chunks = 64\n\
             [tacsim.arena.reflex]\n\
             decide_ms = 750\n\
             path_max_cells = 4096\n\
             max_path_queries = 12\n\
             repath_ms = 2500\n\
             withdraw_permille = 400\n\
             weight_range = 90\n\
             weight_facet = 35\n\
             weight_health = 25\n\
             engage_band_permille = 600\n\
             rally_ms = 9000\n\
             stand_min_permille = 120\n\
             search_ms = 30000\n\
             hunt_after_ms = 45000\n\
             [tacsim.match]\n\
             startup_ms = 5000\n\
             board_timeout_ms = 60000\n\
             max_duration_ms = 600000\n\
             max_slots_per_side = 4\n\
             ai_fill = true\n\
             unattended_ms = 45000\n\
             reclaim_min_ms = 2500\n\
             [tacsim.command]\n\
             max_span = 2\n\
             orders_per_minute = 30\n\
             [tacsim.sensors]\n\
             pass_ms = 750\n\
             max_signature_factor = 2.25\n\
             lost_after_passes = 5\n\
             designate_on_detection = true\n\
             condition_green_permille = 700\n\
             condition_yellow_permille = 300\n\
             condition_reach_permille = 400\n\
             [tacsim.resolution]\n\
             paths = [\"  content/resolution.json  \"]\n\
             [tacsim.harness]\n\
             units = 10\n\
             fighting = 4\n\
             engaged_p99_ms = 50\n\
             max_traces_per_pulse = 100\n\
             max_path_queries_per_pulse = 8\n\
             max_share_ops_per_pulse = 12\n\
             max_ledger_bytes = 2048\n\
             max_cell_probes_per_pulse = 900\n\
             max_jam_checks_per_pulse = 70\n\
             max_rss_growth_kib = 4096\n\
             max_frame_bytes = 2000\n\
             max_output_events_per_pulse = 30\n\
             max_snapshot_bytes = 4096\n\
             max_path_cells_per_pulse = 5000\n",
        );
        let typed = tacsim_config(&cfg).expect("the blocks map");

        assert_eq!(
            typed.arena,
            tacsim::config::ArenaConfig {
                tempo: tacsim::config::TempoConfig {
                    quiet_ms: 4_000,
                    alert_ms: 900,
                    engaged_ms: 400,
                    alert_hold_ms: 20_000,
                    engaged_hold_ms: 9_000,
                    alert_range_cm: 120_000,
                    substep_max_ms: 200,
                    stall_ms: 1_500,
                },
                max_catch_up_steps: 2,
                // 16b cut E.3: the traffic hold's horizon.
                occupied_stop_ms: 1_500,
                deliberate_min_ms: 12_000,
                // 16b cut Z.1: the squad size, off its default of four.
                squad_size: 3,
                // 16b cut AE.3: the class caps, words mapped to the closed class.
                max_units_by_class: std::collections::BTreeMap::from([
                    (tacsim::definitions::UnitClass::Walker, 3),
                    (tacsim::definitions::UnitClass::Drone, 2),
                ]),
                // 16b cut AF.1: the snapshot cadence, off its default of 5,000.
                snapshot_ms: 2_500,
                snapshot_max_bytes: 480 * 1024 * 1024,
                tape_max_bytes: 64 * 1024 * 1024,
                tape_retained_max_bytes: 128 * 1024 * 1024,
                intents: tacsim::config::IntentsConfig {
                    max_pending_per_unit: 3
                },
                ledger: tacsim::config::LedgerConfig {
                    summary_ms: 2_500,
                    max_bytes: 1_048_576,
                    max_unflushed_chunks: 64,
                },
                // 16b cut N.1: the reflex controller's block (its name kept since
                // 17b cut M4.6 deleted it), mapped the same way.
                reflex: tacsim::config::ReflexConfig {
                    decide_ms: 750,
                    path_max_cells: 4_096,
                    max_path_queries: 12,
                    repath_ms: 2_500,
                    withdraw_permille: 400,
                    weight_range: 90,
                    weight_facet: 35,
                    weight_health: 25,
                    engage_band_permille: 600,
                    // 16b cut Q.7: the rally lull, mapped like the rest.
                    rally_ms: 9_000,
                    // 16b cut E.1: the en-route stand's health floor.
                    stand_min_permille: 120,
                    // 16b cut E.4: the search and the hunt, mapped like the rest.
                    search_ms: 30_000,
                    hunt_after_ms: 45_000,
                },
                // Doc 51 unit FL.3: the one field no key maps to.
                seed: None,
            }
        );
        assert_eq!(
            typed.match_,
            tacsim::config::MatchConfig {
                startup_ms: 5_000,
                board_timeout_ms: 60_000,
                max_duration_ms: 600_000,
                max_slots_per_side: 4,
                ai_fill: true,
                // 16b cut D.3 (`B-33`): the unattended end's own key.
                unattended_ms: 45_000,
                // 16b cut Y.3 (16c `N4`): the reclaim floor's own key.
                reclaim_min_ms: 2_500,
            }
        );
        // 16b cut Y.2 (doc 16 W8): the span and the rate, mapped straight across.
        assert_eq!(
            typed.command,
            tacsim::config::CommandConfig {
                max_span: 2,
                orders_per_minute: 30,
            }
        );
        assert_eq!(
            typed.sensors,
            tacsim::config::SensorsConfig {
                pass_ms: 750,
                max_signature_factor_permille: 2_250,
                lost_after_passes: 5,
                // 16b cut Q.1: the provisional-designator switch, mapped
                // straight across.
                designate_on_detection: true,
                // 16b cut Q.2: and the three `SCAN` numbers, likewise.
                condition_green_permille: 700,
                condition_yellow_permille: 300,
                condition_reach_permille: 400,
            }
        );
        assert_eq!(
            typed.resolution.paths,
            vec!["content/resolution.json".to_string()],
            "a path is trimmed like [tacsim].corridor is"
        );
        assert_eq!(
            typed.harness,
            tacsim::config::HarnessConfig {
                units: 10,
                fighting: 4,
                engaged_p99_ms: 50,
                max_traces_per_pulse: 100,
                max_path_queries_per_pulse: 8,
                max_share_ops_per_pulse: 12,
                max_ledger_bytes: 2_048,
                // 16b cut U.2: the five bounds, mapped like the rest.
                max_cell_probes_per_pulse: 900,
                max_jam_checks_per_pulse: 70,
                max_rss_growth_kib: 4_096,
                max_frame_bytes: 2_000,
                max_output_events_per_pulse: 30,
                // 16b cut AF.2: mapped like the rest.
                max_snapshot_bytes: 4_096,
                // 16b cut AI.1: mapped like the rest.
                max_path_cells_per_pulse: 5_000,
            }
        );

        // And an unwritten `[tacsim]` maps 16b §9's constants table, so a box
        // that configures none of this runs the design note's numbers.
        let defaults = tacsim_config(&TacsimCfg::default()).expect("the defaults map");
        assert_eq!(defaults.arena, tacsim::config::ArenaConfig::default());
        assert_eq!(defaults.match_, tacsim::config::MatchConfig::default());
        assert_eq!(defaults.command, tacsim::config::CommandConfig::default());
        assert_eq!(defaults.sensors, tacsim::config::SensorsConfig::default());
        assert_eq!(
            defaults.resolution,
            tacsim::config::ResolutionConfig::default()
        );
        assert_eq!(defaults.harness, tacsim::config::HarnessConfig::default());
        assert_eq!(
            defaults.sensors.max_signature_factor_permille, 1_000,
            "the shipped 1.0 is 1000 per mille (16b cut M.4; 1.5 until then)"
        );
    }

    /// **16b cut AE.3: the operator's class caps are laid over the compiled
    /// default, not in place of it** (doc 16 §2 W2).
    ///
    /// `TacsimArenaCfg` is `#[serde(default)]`, so a written table replaces the
    /// parsed map whole; a file that names only `walker` must still leave the
    /// drone at its `1`, or the operator uncapped drones by capping walkers.
    /// Naming the drone is the only way to move it: `24` uncaps it, `0` forbids
    /// it (legal: the class cannot be fielded), and the header spelling maps the
    /// same way as the inline table.
    #[test]
    fn ae3_the_class_caps_merge_over_the_default_and_zero_is_legal() {
        use tacsim::definitions::UnitClass;
        let caps = |text: &str| {
            tacsim_config(&tacsim_cfg(text))
                .expect("the caps map")
                .arena
                .max_units_by_class
        };
        assert_eq!(
            tacsim_config(&TacsimCfg::default())
                .expect("the defaults map")
                .arena
                .max_units_by_class,
            std::collections::BTreeMap::from([(UnitClass::Drone, 1)]),
            "one drone a side when nothing is written"
        );
        assert_eq!(
            caps("[tacsim.arena]\nmax_units_by_class = { walker = 2 }\n"),
            std::collections::BTreeMap::from([(UnitClass::Walker, 2), (UnitClass::Drone, 1)]),
            "walker = 2 leaves the drone at 1"
        );
        assert_eq!(
            caps("[tacsim.arena]\nmax_units_by_class = { drone = 24 }\n"),
            std::collections::BTreeMap::from([(UnitClass::Drone, 24)]),
            "naming the drone moves it: 24 is every unit an arena places"
        );
        assert_eq!(
            caps("[tacsim.arena.max_units_by_class]\ndrone = 0\narmour = 0\n"),
            std::collections::BTreeMap::from([(UnitClass::Armour, 0), (UnitClass::Drone, 0)]),
            "0 is legal and forbids the class; the header spelling maps the same"
        );
    }

    /// **Doc 18 cut IC2** (doc 18 §4.2, D-18-29): `hauler` is a class word the
    /// enum knows and no arena fields, so a cap on it refuses the boot with the
    /// unknown-word sentence, through the real mapper.
    #[test]
    fn ic2_a_hauler_cap_is_refused() {
        let Err(error) = tacsim_config(&tacsim_cfg(
            "[tacsim.arena]\nmax_units_by_class = { hauler = 1 }\n",
        )) else {
            panic!("a hauler cap mapped");
        };
        assert_eq!(
            error.to_string(),
            "[tacsim.arena.max_units_by_class] names a class that is not `armour`, `walker` or \
             `drone`: hauler"
        );
    }

    /// **Doc 20 cut SM.3a** (D-20-6): `vehicle` is the second class word the
    /// enum knows and no arena fields in phase 1, so the mapper refuses a cap on
    /// it with the same sentence as the hauler's.
    #[test]
    fn sm3a_class_caps_refuse_the_vehicle_word() {
        let written = std::collections::BTreeMap::from([("vehicle".to_owned(), 1_u32)]);
        assert_eq!(
            super::class_caps(&written),
            Err(
                "[tacsim.arena.max_units_by_class] names a class that is not `armour`, `walker` or \
                 `drone`: vehicle"
                    .to_owned()
            )
        );
    }

    /// **Doc 18 cut IC2 (lead ruling R2, reviewer F3): the host preflight
    /// verifies the operator's files beside the game's seed sources.**
    ///
    /// With the layer on, an operator seed that declares the lane's own
    /// `(id, version)` refuses the boot at the host, naming the operator's file
    /// as the offender and the built-in lane as the first declarer — the message
    /// `--check-config` prints — instead of passing here and failing later as a
    /// composition error without the file's name. The same layer with no such
    /// file verifies the game sources clean.
    #[test]
    fn ic2_an_operator_seed_claiming_the_lane_refuses_at_the_host() {
        let dir = std::env::temp_dir().join(format!(
            "ic2-lane-{}-{}",
            std::process::id(),
            std::time::SystemTime::now()
                .duration_since(std::time::UNIX_EPOCH)
                .map(|d| d.as_nanos())
                .unwrap_or_default()
        ));
        std::fs::create_dir_all(&dir).expect("a scratch directory");
        let lane = dir.join("lane.json");
        std::fs::write(&lane, tacsim::definitions::content::LANE_JSON).expect("writes");
        let lane = lane.display().to_string();

        let on = TacsimCfg {
            enabled: true,
            ..TacsimCfg::default()
        };
        tacsim_config(&on).expect("the game's seed sources verify on their own");

        let claiming = TacsimCfg {
            enabled: true,
            seed_paths: vec![lane.clone()],
            ..TacsimCfg::default()
        };
        let refused = tacsim_config(&claiming).expect_err("the lane's id is the game's");
        assert!(
            refused.starts_with(&format!(
                "[tacsim] {lane}: declares tacsim.lane.ceres_phobos@{}, which <built-in \
                 tacsim/content/lane/ceres_phobos.json> already declares",
                tacsim::definitions::content::LANE_VERSION
            )),
            "{refused}"
        );

        let _ = std::fs::remove_dir_all(&dir);
    }

    /// **16b cut Q.7: every value rule refuses by name, through the real
    /// mapper.**
    ///
    /// One row per rule. Each writes one nonsense value into an otherwise
    /// default `[tacsim]`, and the assertion is on the *message*: a boot refusal
    /// an operator cannot act on is a refusal that costs them the same afternoon
    /// the missing check did. So the key has to be in it, spelled the way the
    /// file spells it, and so does the number they wrote.
    ///
    /// The cross-key rules (the tempo ladder, yellow under green, fighting under
    /// units) name their block and both values instead, which is the only
    /// sentence that can be true of a rule about a pair.
    #[test]
    fn q7_every_arena_value_rule_refuses_by_name_through_the_mapper() {
        for (block, body, key, value) in [
            (
                "[tacsim.arena.tempo]",
                "engaged_ms = 0\n",
                "[tacsim.arena.tempo].engaged_ms",
                "0",
            ),
            (
                "[tacsim.arena.tempo]",
                "alert_ms = 49\nengaged_ms = 40\n",
                "[tacsim.arena.tempo].alert_ms",
                "49",
            ),
            (
                "[tacsim.arena.tempo]",
                "quiet_ms = 60\n",
                "[tacsim.arena.tempo]",
                "60",
            ),
            (
                "[tacsim.arena.tempo]",
                "substep_max_ms = 10\n",
                "[tacsim.arena.tempo].substep_max_ms",
                "10",
            ),
            // 16b cut I.3: a substep longer than the engaged period, under
            // which a staff tempo floor could stop arena time.
            (
                "[tacsim.arena.tempo]",
                "substep_max_ms = 600\n",
                "[tacsim.arena.tempo]",
                "600",
            ),
            (
                "[tacsim.arena.tempo]",
                "alert_hold_ms = 0\n",
                "[tacsim.arena.tempo].alert_hold_ms",
                "0",
            ),
            (
                "[tacsim.arena.tempo]",
                "engaged_hold_ms = 0\n",
                "[tacsim.arena.tempo].engaged_hold_ms",
                "0",
            ),
            (
                "[tacsim.arena.tempo]",
                "stall_ms = 100\n",
                "[tacsim.arena.tempo].stall_ms",
                "100",
            ),
            (
                "[tacsim.arena]",
                "max_catch_up_steps = 0\n",
                "[tacsim.arena].max_catch_up_steps",
                "0",
            ),
            // 16b cut E.3: 0 is legal (the pre-cut rule), a minute is not.
            (
                "[tacsim.arena]",
                "occupied_stop_ms = 60001\n",
                "[tacsim.arena].occupied_stop_ms",
                "60001",
            ),
            // 16b cut Z.1 (16c N6): a squad of none, and one past sixteen.
            (
                "[tacsim.arena]",
                "squad_size = 0\n",
                "[tacsim.arena].squad_size",
                "0",
            ),
            (
                "[tacsim.arena]",
                "squad_size = 17\n",
                "[tacsim.arena].squad_size",
                "17",
            ),
            // 16b cut AE.3 (doc 16 §2 W2): a word that names no class, refused
            // here where the words are known, and a cap past the arena's own
            // 24-unit bound, refused by `ArenaConfig::validate`.
            (
                "[tacsim.arena]",
                "max_units_by_class = { flier = 2 }\n",
                "[tacsim.arena.max_units_by_class] names a class that is not `armour`, `walker` or \
                 `drone`",
                "flier",
            ),
            (
                "[tacsim.arena]",
                "max_units_by_class = { drone = 25 }\n",
                "[tacsim.arena.max_units_by_class].drone must be 0 to 24",
                "25",
            ),
            // 16b cut AF.1 (16c N16): a cadence under a second, and one past a
            // minute; `0` (off) is legal and is not a row.
            (
                "[tacsim.arena]",
                "snapshot_ms = 7\n",
                "[tacsim.arena].snapshot_ms must be 0 or 1000 to 60000",
                "7",
            ),
            (
                "[tacsim.arena]",
                "snapshot_ms = 60001\n",
                "[tacsim.arena].snapshot_ms must be 0 or 1000 to 60000",
                "60001",
            ),
            (
                "[tacsim.arena.intents]",
                "max_pending_per_unit = 0\n",
                "[tacsim.arena.intents].max_pending_per_unit",
                "0",
            ),
            (
                "[tacsim.arena.ledger]",
                "summary_ms = 999\n",
                "[tacsim.arena.ledger].summary_ms",
                "999",
            ),
            (
                "[tacsim.arena.ledger]",
                "max_bytes = 1024\n",
                "[tacsim.arena.ledger].max_bytes",
                "1024",
            ),
            (
                "[tacsim.arena.ledger]",
                "max_unflushed_chunks = 0\n",
                "[tacsim.arena.ledger].max_unflushed_chunks",
                "0",
            ),
            (
                "[tacsim.arena.reflex]",
                "decide_ms = 20\nrally_ms = 20\n",
                "[tacsim.arena.reflex].decide_ms",
                "20",
            ),
            (
                "[tacsim.arena.reflex]",
                "path_max_cells = 0\n",
                "[tacsim.arena.reflex].path_max_cells",
                "0",
            ),
            (
                "[tacsim.arena.reflex]",
                "max_path_queries = 0\n",
                "[tacsim.arena.reflex].max_path_queries",
                "0",
            ),
            (
                "[tacsim.arena.reflex]",
                "withdraw_permille = 1001\n",
                "[tacsim.arena.reflex].withdraw_permille",
                "1001",
            ),
            (
                "[tacsim.arena.reflex]",
                "engage_band_permille = 0\n",
                "[tacsim.arena.reflex].engage_band_permille",
                "0",
            ),
            (
                "[tacsim.arena.reflex]",
                "rally_ms = 500\n",
                "[tacsim.arena.reflex].rally_ms",
                "500",
            ),
            // 16b cut E.1: the stand floor is per mille like the rest of them…
            (
                "[tacsim.arena.reflex]",
                "stand_min_permille = 1001\n",
                "[tacsim.arena.reflex].stand_min_permille",
                "1001",
            ),
            // …and it has to sit under the threshold that produces a withdrawal
            // at all, or it is a doctrine branch nothing could ever be in. The
            // refusal names both keys and both values; the assertion below only
            // checks the first pair, so the second is checked by name here.
            (
                "[tacsim.arena.reflex]",
                "stand_min_permille = 400\nwithdraw_permille = 350\n",
                "[tacsim.arena.reflex].withdraw_permille (350)",
                "400",
            ),
            (
                "[tacsim.match]",
                "startup_ms = 600001\n",
                "[tacsim.match].startup_ms",
                "600001",
            ),
            (
                "[tacsim.match]",
                "board_timeout_ms = 999\n",
                "[tacsim.match].board_timeout_ms",
                "999",
            ),
            (
                "[tacsim.match]",
                "max_duration_ms = 59999\n",
                "[tacsim.match].max_duration_ms",
                "59999",
            ),
            (
                "[tacsim.match]",
                "max_slots_per_side = 0\n",
                "[tacsim.match].max_slots_per_side",
                "0",
            ),
            (
                "[tacsim.match]",
                "max_slots_per_side = 13\n",
                "[tacsim.match].max_slots_per_side",
                "13",
            ),
            (
                "[tacsim.sensors]",
                "pass_ms = 10\n",
                "[tacsim.sensors].pass_ms",
                "10",
            ),
            (
                "[tacsim.sensors]",
                "lost_after_passes = 0\n",
                "[tacsim.sensors].lost_after_passes",
                "0",
            ),
            (
                "[tacsim.sensors]",
                "condition_green_permille = 0\n",
                "[tacsim.sensors].condition_green_permille",
                "0",
            ),
            (
                "[tacsim.sensors]",
                "condition_yellow_permille = 1001\n",
                "[tacsim.sensors].condition_yellow_permille",
                "1001",
            ),
            (
                "[tacsim.sensors]",
                "condition_yellow_permille = 700\ncondition_green_permille = 700\n",
                "[tacsim.sensors]",
                "700",
            ),
            (
                "[tacsim.sensors]",
                "condition_reach_permille = 0\n",
                "[tacsim.sensors].condition_reach_permille",
                "0",
            ),
            (
                "[tacsim.harness]",
                "units = 10\nfighting = 11\n",
                "[tacsim.harness].fighting",
                "11",
            ),
            // 16b cut U.2: each of the five bounds is at least one.
            (
                "[tacsim.harness]",
                "max_cell_probes_per_pulse = 0\n",
                "[tacsim.harness].max_cell_probes_per_pulse",
                "0",
            ),
            (
                "[tacsim.harness]",
                "max_jam_checks_per_pulse = 0\n",
                "[tacsim.harness].max_jam_checks_per_pulse",
                "0",
            ),
            (
                "[tacsim.harness]",
                "max_rss_growth_kib = 0\n",
                "[tacsim.harness].max_rss_growth_kib",
                "0",
            ),
            (
                "[tacsim.harness]",
                "max_frame_bytes = 0\n",
                "[tacsim.harness].max_frame_bytes",
                "0",
            ),
            (
                "[tacsim.harness]",
                "max_output_events_per_pulse = 0\n",
                "[tacsim.harness].max_output_events_per_pulse",
                "0",
            ),
            // 16b cut AF.2 (16c N16): a snapshot bound of nought fails the
            // 30-second lane on its first snapshot.
            (
                "[tacsim.harness]",
                "max_snapshot_bytes = 0\n",
                "[tacsim.harness].max_snapshot_bytes",
                "0",
            ),
            // 16b cut AI.1 (16c `B-84`): a cell bound of nought fails both
            // cohorts on their first search.
            (
                "[tacsim.harness]",
                "max_path_cells_per_pulse = 0\n",
                "[tacsim.harness].max_path_cells_per_pulse",
                "0",
            ),
            // 16b cut D.3 (`B-33`): off, or a lull and not a hiccup.
            (
                "[tacsim.match]",
                "unattended_ms = 1\n",
                "[tacsim.match].unattended_ms",
                "1",
            ),
            (
                "[tacsim.match]",
                "unattended_ms = 9999\n",
                "[tacsim.match].unattended_ms",
                "9999",
            ),
            // 16b cut Y.3 (16c `N4`): ten minutes is the reclaim floor's ceiling.
            (
                "[tacsim.match]",
                "reclaim_min_ms = 600001\n",
                "[tacsim.match].reclaim_min_ms",
                "600001",
            ),
            // 16b cut E.4 (`B-04`): both new doctrine clocks are off-or-a-band,
            // and a value inside the band that is shorter than one decision is
            // the one an operator actually reaches for.
            (
                "[tacsim.arena.reflex]",
                "search_ms = 500\n",
                "[tacsim.arena.reflex].search_ms",
                "500",
            ),
            (
                "[tacsim.arena.reflex]",
                "search_ms = 600001\n",
                "[tacsim.arena.reflex].search_ms",
                "600001",
            ),
            (
                "[tacsim.arena.reflex]",
                "hunt_after_ms = 500\n",
                "[tacsim.arena.reflex].hunt_after_ms",
                "500",
            ),
            // 16b cut Y.2 (doc 16 W8): a span of nought commands nothing and one
            // past a side's most squads never binds; a rate of nought is no
            // orders and ten a second is no floor.
            (
                "[tacsim.command]",
                "max_span = 0\n",
                "[tacsim.command].max_span",
                "0",
            ),
            (
                "[tacsim.command]",
                "max_span = 33\n",
                "[tacsim.command].max_span",
                "33",
            ),
            (
                "[tacsim.command]",
                "orders_per_minute = 0\n",
                "[tacsim.command].orders_per_minute",
                "0",
            ),
            (
                "[tacsim.command]",
                "orders_per_minute = 601\n",
                "[tacsim.command].orders_per_minute",
                "601",
            ),
            // Doc 17h cut M8f: the procurement defaults' bands, each refused by name.
            (
                "[tacsim.procurement]",
                "budget_minor_per_ic_month = 0\n",
                "[tacsim.procurement].budget_minor_per_ic_month",
                "0",
            ),
            (
                "[tacsim.procurement]",
                "budget_minor_per_ic_month = 100000001\n",
                "[tacsim.procurement].budget_minor_per_ic_month",
                "100000001",
            ),
            (
                "[tacsim.procurement]",
                "cap_permille = 1001\n",
                "[tacsim.procurement].cap_permille",
                "1001",
            ),
            // 17b cut M1b.1 (doc 17 §5, D-UM-17 as amended): the Compact floor
            // is 10 to 950 in steps of 10 (17b cut M3.3 widened it from 100) —
            // nought, a half step and past the card's 95 per cent ceiling are
            // each refused by name.
            (
                "[tacsim.minds]",
                "odds_floor_permille = 0\n",
                "[tacsim.minds].odds_floor_permille",
                "0",
            ),
            (
                "[tacsim.minds]",
                "odds_floor_permille = 15\n",
                "[tacsim.minds].odds_floor_permille",
                "15",
            ),
            (
                "[tacsim.minds]",
                "odds_floor_permille = 960\n",
                "[tacsim.minds].odds_floor_permille",
                "960",
            ),
            // 17b cut M4.3: the fill's class is a class word, by name.
            (
                "[tacsim.minds]",
                "fill_class = \"IV\"\n",
                "[tacsim.minds].fill_class",
                "IV",
            ),
            (
                "[tacsim.minds]",
                "max_class = \"IV\"\n",
                "[tacsim.minds].max_class",
                "IV",
            ),
            // 17b cut M3.5 (doc 17 §9, D-UM-36): the pool's keys are each at
            // least 1, and the floor at most the base, by name.
            (
                "[tacsim.minds]",
                "pool_per_unit_ops_s = 0\n",
                "[tacsim.minds].pool_per_unit_ops_s",
                "0",
            ),
            (
                "[tacsim.minds]",
                "pool_floor_ops_s = 600000\n",
                "[tacsim.minds].pool_floor_ops_s",
                "600000",
            ),
            // 17b cut M4.2 (doc 17 §18): the CPU lens's reference figure is
            // at least 1, by name.
            (
                "[tacsim.minds]",
                "cpu_lens_ms = 0\n",
                "[tacsim.minds].cpu_lens_ms",
                "0",
            ),
            // Doc 44 cut MW.6 (Q-44-41): the Registry's pulse is 10 to 60,000 ms,
            // by name.
            (
                "[tacsim.minds]",
                "registry_pulse_ms = 5\n",
                "[tacsim.minds].registry_pulse_ms",
                "5",
            ),
            (
                "[tacsim.minds]",
                "registry_pulse_ms = 60001\n",
                "[tacsim.minds].registry_pulse_ms",
                "60001",
            ),
        ] {
            let cfg = tacsim_cfg(&format!("{block}\n{body}"));
            let error = tacsim_config(&cfg)
                .err()
                .unwrap_or_else(|| panic!("{block} {body:?} should refuse the boot"));
            assert!(
                error.contains(key) && error.contains(value),
                "{block} {body:?}: the refusal should name {key} and {value}: {error}"
            );
        }
        // And nothing valid is refused: the shipped defaults map and pass, and so
        // do both ends of the unattended key's own band (16b cut D.3).
        assert!(tacsim_config(&TacsimCfg::default()).is_ok());
        // Doc 44 cut MW.6: the file's pulse reaches the layer's config, which the bulk
        // model reads as its maintenance pulse; an absent key is production's second.
        let paced = tacsim_config(&tacsim_cfg("[tacsim.minds]\nregistry_pulse_ms = 50\n"))
            .expect("a dev box's pulse maps");
        assert_eq!(paced.minds.bulk_maintenance_ms, 50);
        let stock = tacsim_config(&TacsimCfg::default()).expect("the defaults map");
        assert_eq!(stock.minds.bulk_maintenance_ms, 1_000);
        for body in ["unattended_ms = 0\n", "unattended_ms = 10000\n"] {
            let cfg = tacsim_cfg(&format!("[tacsim.match]\n{body}"));
            assert!(
                tacsim_config(&cfg).is_ok(),
                "{body:?} should boot: 0 is off and 10000 is the floor"
            );
        }
        // **16b cut Y.3**: and both ends of the reclaim floor's band.
        for body in ["reclaim_min_ms = 0\n", "reclaim_min_ms = 600000\n"] {
            let cfg = tacsim_cfg(&format!("[tacsim.match]\n{body}"));
            assert!(
                tacsim_config(&cfg).is_ok(),
                "{body:?} should boot: 0 and 600000 are the band's two edges"
            );
        }
        // **16b cut E.4**: and both ends of each new clock's own band. `0` is the
        // key turned off — the pre-E.4 machine exactly — and these fragments
        // carry no `decide_ms` of their own, so the floor is its default of
        // 1,000 and 1,000 and 600,000 are the band's two edges.
        for body in [
            "search_ms = 0\n",
            "search_ms = 1000\n",
            "search_ms = 600000\n",
            "hunt_after_ms = 0\n",
            "hunt_after_ms = 1000\n",
        ] {
            let cfg = tacsim_cfg(&format!("[tacsim.arena.reflex]\n{body}"));
            assert!(
                tacsim_config(&cfg).is_ok(),
                "{body:?} should boot: 0 is off and the rest are inside the band"
            );
        }
    }

    /// **16b cut Q.7: every shipped config's arena values pass the validators.**
    ///
    /// The template is read as it ships, with its `__PLACEHOLDER__`s still in it
    /// — so only the blocks that carry none are lifted out, which is all five of
    /// them (16b cut Y.2 added `[tacsim.command]`): the template says in its own
    /// comment that *nothing here is per-instance*, and that is now a checked
    /// claim rather than a remark.
    #[test]
    fn q7_every_shipped_config_passes_the_arena_validators() {
        #[derive(serde::Deserialize)]
        struct Wrap {
            #[serde(default)]
            tacsim: TacsimCfg,
        }
        let root = std::path::Path::new(env!("CARGO_MANIFEST_DIR"))
            .parent()
            .and_then(std::path::Path::parent)
            .map(std::path::Path::to_path_buf)
            .expect("the repository root");
        for relative in ["mushd.toml.example", "deploy/instance/mushd.toml.tmpl"] {
            let path = root.join(relative);
            let text =
                std::fs::read_to_string(&path).unwrap_or_else(|why| panic!("{relative}: {why}"));
            let mut lifted = String::from("[tacsim]\n");
            let mut keeping = false;
            for line in text.lines() {
                let trimmed = line.trim();
                if trimmed.starts_with('[') {
                    keeping = trimmed.starts_with("[tacsim.arena")
                        || trimmed.starts_with("[tacsim.match]")
                        || trimmed.starts_with("[tacsim.command]")
                        || trimmed.starts_with("[tacsim.sensors]")
                        || trimmed.starts_with("[tacsim.harness]");
                }
                if keeping {
                    lifted.push_str(line);
                    lifted.push('\n');
                }
            }
            let wrap: Wrap = toml::from_str(&lifted)
                .unwrap_or_else(|why| panic!("{relative}: the arena blocks do not parse: {why}"));
            tacsim_config(&wrap.tacsim).unwrap_or_else(|why| panic!("{relative}: {why}"));
        }
    }

    /// Cut G: the per-mille conversion, at the edges — and the refusal.
    ///
    /// The conversion is the one thing cut G reads, so it is the one thing cut G
    /// can refuse a boot over; everything else in the five blocks is carried
    /// unvalidated on `[tacsim.time]`'s rule.
    #[test]
    fn cut_g_the_signature_factor_converts_to_per_mille_or_refuses_by_name() {
        // **16b cut M.4** (16c `B-55`): the three sub-1.0 rows this table
        // accepted — `(0.0, 0)`, `(0.001, 1)` and `(0.0004, 0)` — are refusals
        // now, below, with the floor's own sentence.
        for (factor, permille) in [
            (1.0, 1_000_u32),
            (1.5, 1_500),
            (2.25, 2_250),
            // Rounds, never truncates: 1.0005 is 1000.5 per mille.
            (1.0005, 1_001),
            (1.0004, 1_000),
        ] {
            let cfg = tacsim_cfg(&format!(
                "[tacsim.sensors]\nmax_signature_factor = {factor}\n"
            ));
            assert_eq!(
                tacsim_config(&cfg)
                    .expect("a representable factor maps")
                    .sensors
                    .max_signature_factor_permille,
                permille,
                "{factor}"
            );
        }

        // Negative, including the one that ROUNDS to -0.0 and would otherwise be
        // accepted as zero; and too large to be per mille in a u32.
        for factor in ["-1.0", "-0.0001", "1e30", "nan", "inf", "-inf"] {
            let cfg = tacsim_cfg(&format!(
                "[tacsim.sensors]\nmax_signature_factor = {factor}\n"
            ));
            let refused = tacsim_config(&cfg).expect_err(factor);
            assert!(
                refused.contains("[tacsim.sensors].max_signature_factor"),
                "{factor}: the refusal must name the key: {refused}"
            );
        }

        // **16b cut M.4** (16c `B-55`, `T-26`): below 1.0 the candidate cull is
        // shorter than the range test, so a factor under the floor is refused by
        // name, with the value and the reason — including `0.9995`, which rounds
        // to 1000 and is still refused because the floor is read on the input.
        for factor in ["0.9", "0.0", "0.001", "0.0004", "0.9995"] {
            let cfg = tacsim_cfg(&format!(
                "[tacsim.sensors]\nmax_signature_factor = {factor}\n"
            ));
            let refused = tacsim_config(&cfg).expect_err(factor);
            // The value as the host read it: `0.0` is the float `0`.
            let value: f64 = factor.parse().expect("a float");
            assert!(
                refused.contains(&format!("[tacsim.sensors].max_signature_factor {value}")),
                "{factor}: the refusal names the key and the value: {refused}"
            );
            assert!(
                refused.contains(
                    "it must be at least 1.0: the ceiling scales the candidate cull, and a \
                     cull shorter than the range test would drop contacts the sensor can see"
                ),
                "{factor}: the refusal says why: {refused}"
            );
        }
    }

    /// SP1 (D-LBK-7): a bad stanza refuses to start — a 33rd clock, a name that is
    /// not a canonical clock id, an unknown clock word (`manual` included: a manual
    /// clock is stepped by hand), a non-positive period, a catch-up outside the band.
    #[test]
    fn sp1_economy_cadences_refuse_33_clocks_and_a_bad_stanza() {
        let mut many = String::new();
        for i in 0..33 {
            many.push_str(&format!("[economy.cadences.c{i}]\nperiod_secs = 10\n"));
        }
        let refused = economy_config(&economy_cfg(&many)).expect_err("33 clocks");
        assert!(refused.contains("33"), "{refused}");
        let cases: [(&str, &str); 6] = [
            (
                "[economy.cadences.\"Chronicle\"]\nperiod_secs = 10\n",
                "canonical clock id",
            ),
            (
                "[economy.cadences.\"a..b\"]\nperiod_secs = 10\n",
                "canonical clock id",
            ),
            (
                "[economy.cadences.season]\nclock = \"manual\"\nperiod_secs = 10\n",
                "unknown clock",
            ),
            (
                "[economy.cadences.season]\nclock = \"sidereal\"\nperiod_secs = 10\n",
                "unknown clock",
            ),
            (
                "[economy.cadences.season]\nperiod_secs = 0\n",
                "period_secs",
            ),
            (
                "[economy.cadences.season]\nperiod_secs = 10\ncatch_up = 9\n",
                "catch_up",
            ),
        ];
        for (text, needle) in cases {
            let refused = economy_config(&economy_cfg(text)).expect_err(text);
            assert!(refused.contains(needle), "{text}: {refused}");
        }
    }

    /// **17b cut M3.1** (doc 17 §9, D-UM-35): `[tacsim.minds.classes.<class>]`
    /// maps across through the class table's own wire — an absent table, class
    /// or figure is the stock row's — and a figure out of its band, a class
    /// the table orders against, or a word that names no class refuses the
    /// boot by name.
    #[test]
    fn m3_the_class_table_maps_across_and_refuses_by_name() {
        use tacsim::arena::core::{ClassTable, CoreClass};
        let stock = tacsim_config(&TacsimCfg::default()).expect("the defaults boot");
        assert_eq!(stock.minds.classes, ClassTable::STOCK);
        let cfg = tacsim_cfg("[tacsim.minds.classes.II]\nthink_ms = 750\n");
        let typed = tacsim_config(&cfg).expect("one figure boots");
        assert_eq!(typed.minds.classes.row(CoreClass::II).think_ms, 750);
        assert_eq!(typed.minds.classes.row(CoreClass::II).ops, 3_000);
        assert_eq!(
            typed.minds.classes.row(CoreClass::I),
            ClassTable::STOCK.row(CoreClass::I)
        );
        for (body, needles) in [
            (
                "[tacsim.minds.classes.II]\nthink_ms = 1250\n",
                ["[tacsim.minds].classes.II.think_ms", "1250"],
            ),
            (
                "[tacsim.minds.classes.III]\nops = 4501\n",
                ["[tacsim.minds].classes.III.ops", "4501"],
            ),
            (
                "[tacsim.minds.classes.IV]\nops = 100\n",
                ["[tacsim.minds].classes", "IV"],
            ),
            // 17b cut M5.1's rider: a class of one row cannot carry the seat's
            // two (the lock and the order's contact), so the floor is 2.
            (
                "[tacsim.minds.classes.0]\nrows = 1\n",
                ["[tacsim.minds].classes.0.rows", "must be 2 to 32 (it is 1)"],
            ),
        ] {
            let refused = tacsim_config(&tacsim_cfg(body)).expect_err(body);
            for needle in needles {
                assert!(refused.contains(needle), "{body:?}: {refused}");
            }
        }
    }
}

#[cfg(test)]
mod m6_bulk_config_tests {
    use super::*;

    #[test]
    fn operator_bulk_limits_map_and_validate_in_the_production_config_path() {
        let defaults = tacsim_config(&TacsimCfg::default()).expect("stock limits");
        assert_eq!(defaults.minds, tacsim::config::MindsConfig::default());
        let wire: mush_config::config::Config = toml::from_str(
            r#"
[tacsim.minds]
proving_workers = 2
proving_queued = 7
proving_daily_unit_minutes = 600
proving_completed_per_character = 10
proving_bytes_per_character = 33554432
bench_idle_ms = 600000
bench_sessions = 12
bench_state_bytes = 67108864
bench_eval_ops = 400
bench_eval_result_bytes = 1024
"#,
        )
        .expect("operator fields decode");
        let mapped = tacsim_config(&wire.tacsim)
            .expect("bounded overrides")
            .minds;
        assert_eq!(mapped.proving_workers, 2);
        assert_eq!(mapped.proving_queued, 7);
        assert_eq!(mapped.proving_daily_unit_minutes, 600);
        assert_eq!(mapped.proving_completed_per_character, 10);
        assert_eq!(mapped.proving_bytes_per_character, 33554432);
        assert_eq!(mapped.bench_idle_ms, 600000);
        assert_eq!(mapped.bench_sessions, 12);
        assert_eq!(mapped.bench_state_bytes, 67108864);
        assert_eq!(mapped.bench_eval_ops, 400);
        assert_eq!(mapped.bench_eval_result_bytes, 1024);
        for field in [
            "proving_workers",
            "proving_queued",
            "proving_daily_unit_minutes",
            "proving_completed_per_character",
            "proving_bytes_per_character",
            "bench_idle_ms",
            "bench_sessions",
            "bench_state_bytes",
            "bench_eval_ops",
            "bench_eval_result_bytes",
        ] {
            let wire: mush_config::config::Config =
                toml::from_str(&format!("[tacsim.minds]\n{field}=0\n"))
                    .expect("syntactically valid setting");
            assert!(tacsim_config(&wire.tacsim).is_err(), "{field}");
        }
    }
}
