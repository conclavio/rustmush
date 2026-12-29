//! The rooms that the client draws before the server has sent a layout: Ceres, the simulator hall and a Dray.

use super::*;

/// Canonical Ceres Freeport fallback matching `crates/tacsim/content/atlas/neighborhood.ceres_freeport.json` (`SSH-C-02`).
pub(super) fn builtin_ceres_layout() -> (Vec<RoomGeom>, Vec<PortalGeom>) {
    let rooms = vec![
        RoomGeom {
            entry_id: "room.c01_berth_gallery".into(),
            name: "Visiting Berth Gallery".into(),
            floor: 1,
            min_x: 110.0,
            min_y: 110.0,
            max_x: 210.0,
            max_y: 125.0,
            kind: "berth",
        },
        RoomGeom {
            entry_id: "room.c02_pressure".into(),
            name: "Pressure Lobby".into(),
            floor: 1,
            min_x: 110.0,
            min_y: 125.0,
            max_x: 140.0,
            max_y: 140.0,
            kind: "room",
        },
        RoomGeom {
            entry_id: "room.c03_arrivals".into(),
            name: "Port Watch Arrivals".into(),
            floor: 1,
            min_x: 110.0,
            min_y: 140.0,
            max_x: 140.0,
            max_y: 165.0,
            kind: "desk",
        },
        RoomGeom {
            entry_id: "room.c04_concourse".into(),
            name: "Freeport Concourse".into(),
            floor: 1,
            min_x: 140.0,
            min_y: 140.0,
            max_x: 175.0,
            max_y: 165.0,
            kind: "corridor",
        },
        RoomGeom {
            entry_id: "room.c05_registry".into(),
            name: "Registry & Co-op Desk".into(),
            floor: 1,
            min_x: 110.0,
            min_y: 165.0,
            max_x: 140.0,
            max_y: 190.0,
            kind: "desk",
        },
        RoomGeom {
            entry_id: "room.c06_clearing".into(),
            name: "Ceres Clearing Office".into(),
            floor: 1,
            min_x: 140.0,
            min_y: 165.0,
            max_x: 175.0,
            max_y: 190.0,
            kind: "desk",
        },
        RoomGeom {
            entry_id: "room.c07_exchange".into(),
            name: "Exchange Hall".into(),
            floor: 1,
            min_x: 175.0,
            min_y: 140.0,
            max_x: 210.0,
            max_y: 165.0,
            kind: "desk",
        },
        RoomGeom {
            entry_id: "room.c08_chandlery".into(),
            name: "Co-op Chandlery".into(),
            floor: 1,
            min_x: 175.0,
            min_y: 125.0,
            max_x: 210.0,
            max_y: 140.0,
            kind: "desk",
        },
        RoomGeom {
            entry_id: "room.c09_tycho".into(),
            name: "Tycho Mutual Agency".into(),
            floor: 1,
            min_x: 175.0,
            min_y: 165.0,
            max_x: 210.0,
            max_y: 190.0,
            kind: "desk",
        },
        RoomGeom {
            entry_id: "room.c10_slack_line".into(),
            name: "The Slack Line".into(),
            floor: 1,
            min_x: 140.0,
            min_y: 125.0,
            max_x: 175.0,
            max_y: 140.0,
            kind: "room",
        },
        RoomGeom {
            entry_id: "room.c14_dockmaster".into(),
            name: "Dockmaster's Office".into(),
            floor: 0,
            min_x: 110.0,
            min_y: 140.0,
            max_x: 140.0,
            max_y: 165.0,
            kind: "desk",
        },
    ];

    let mut portals = Vec::new();
    let mut link =
        |a: &str, b: &str, cmd_ab: &str, cmd_ba: &str, x: f64, y: f64, f_a: i64, f_b: i64| {
            let stairs_ab = (f_a != f_b).then_some(f_b);
            let stairs_ba = (f_a != f_b).then_some(f_a);
            if let Some(command) = crate::tui::app::exit_command(cmd_ab) {
                portals.push(PortalGeom {
                    from_room: a.into(),
                    to_room: b.into(),
                    command,
                    x_m: x,
                    y_m: y,
                    floor: f_a,
                    width_m: 2.8,
                    stairs_to: stairs_ab,
                    teleport: false,
                });
            }
            if let Some(command) = crate::tui::app::exit_command(cmd_ba) {
                portals.push(PortalGeom {
                    from_room: b.into(),
                    to_room: a.into(),
                    command,
                    x_m: x,
                    y_m: y,
                    floor: f_b,
                    width_m: 2.8,
                    stairs_to: stairs_ba,
                    teleport: false,
                });
            }
        };

    link(
        "room.c01_berth_gallery",
        "room.c02_pressure",
        "n",
        "s",
        125.0,
        125.0,
        1,
        1,
    );
    link(
        "room.c02_pressure",
        "room.c03_arrivals",
        "n",
        "s",
        125.0,
        140.0,
        1,
        1,
    );
    link(
        "room.c03_arrivals",
        "room.c04_concourse",
        "e",
        "w",
        140.0,
        152.5,
        1,
        1,
    );
    link(
        "room.c03_arrivals",
        "room.c05_registry",
        "n",
        "s",
        125.0,
        165.0,
        1,
        1,
    );
    link(
        "room.c03_arrivals",
        "room.c14_dockmaster",
        "d",
        "u",
        125.0,
        150.0,
        1,
        0,
    );
    link(
        "room.c04_concourse",
        "room.c06_clearing",
        "n",
        "s",
        157.5,
        165.0,
        1,
        1,
    );
    link(
        "room.c04_concourse",
        "room.c07_exchange",
        "x",
        "w",
        175.0,
        152.5,
        1,
        1,
    );
    link(
        "room.c04_concourse",
        "room.c10_slack_line",
        "s",
        "n",
        157.5,
        140.0,
        1,
        1,
    );
    link(
        "room.c07_exchange",
        "room.c08_chandlery",
        "s",
        "n",
        192.5,
        140.0,
        1,
        1,
    );
    link(
        "room.c07_exchange",
        "room.c09_tycho",
        "n",
        "s",
        192.5,
        165.0,
        1,
        1,
    );

    (rooms, portals)
}

/// Canonical OOC Area fallback matching `crates/mush-atlas/content/neighborhood.ooc_area.json` (`SSH-C-02`).
pub(super) fn builtin_ooc_layout() -> (Vec<RoomGeom>, Vec<PortalGeom>) {
    let rooms = vec![
        RoomGeom {
            entry_id: "room.welcome_hall".into(),
            name: "Welcome Hall".into(),
            floor: 0,
            min_x: 30.0,
            min_y: 75.0,
            max_x: 60.0,
            max_y: 100.0,
            kind: "room",
        },
        RoomGeom {
            entry_id: "room.tutorial_moving".into(),
            name: "Tutorial: Moving".into(),
            floor: 0,
            min_x: 60.0,
            min_y: 75.0,
            max_x: 85.0,
            max_y: 100.0,
            kind: "room",
        },
        RoomGeom {
            entry_id: "room.tutorial_talking".into(),
            name: "Tutorial: Talking".into(),
            floor: 0,
            min_x: 85.0,
            min_y: 75.0,
            max_x: 110.0,
            max_y: 100.0,
            kind: "room",
        },
        RoomGeom {
            entry_id: "room.tutorial_building".into(),
            name: "Tutorial: Building".into(),
            floor: 0,
            min_x: 85.0,
            min_y: 50.0,
            max_x: 110.0,
            max_y: 75.0,
            kind: "room",
        },
        RoomGeom {
            entry_id: "room.lounge".into(),
            name: "Lounge".into(),
            floor: 0,
            min_x: 30.0,
            min_y: 50.0,
            max_x: 85.0,
            max_y: 75.0,
            kind: "room",
        },
        RoomGeom {
            entry_id: "room.bus_stop".into(),
            name: "Bus Stop (OOC)".into(),
            floor: 0,
            min_x: 40.0,
            min_y: 25.0,
            max_x: 100.0,
            max_y: 45.0,
            kind: "room",
        },
        RoomGeom {
            entry_id: "room.bus".into(),
            name: "Studio Tour Bus".into(),
            floor: 0,
            min_x: 41.0,
            min_y: 22.0,
            max_x: 53.0,
            max_y: 25.0,
            kind: "room",
        },
        RoomGeom {
            entry_id: "room.simulator_lobby".into(),
            name: "Simulator Lobby".into(),
            floor: 0,
            min_x: 118.0,
            min_y: 60.0,
            max_x: 138.0,
            max_y: 90.0,
            kind: "desk",
        },
        RoomGeom {
            entry_id: "room.sim_red".into(),
            name: "Red Room".into(),
            floor: 0,
            min_x: 118.0,
            min_y: 90.0,
            max_x: 138.0,
            max_y: 108.0,
            kind: "pod",
        },
        RoomGeom {
            entry_id: "room.sim_blue".into(),
            name: "Blue Room".into(),
            floor: 0,
            min_x: 118.0,
            min_y: 32.0,
            max_x: 138.0,
            max_y: 60.0,
            kind: "pod",
        },
    ];

    let mut portals = Vec::new();
    let mut link = |a: &str, b: &str, cmd_ab: &str, cmd_ba: &str, x: f64, y: f64| {
        if let Some(command) = crate::tui::app::exit_command(cmd_ab) {
            portals.push(PortalGeom {
                from_room: a.into(),
                to_room: b.into(),
                command,
                x_m: x,
                y_m: y,
                floor: 0,
                width_m: 2.8,
                stairs_to: None,
                teleport: false,
            });
        }
        if let Some(command) = crate::tui::app::exit_command(cmd_ba) {
            portals.push(PortalGeom {
                from_room: b.into(),
                to_room: a.into(),
                command,
                x_m: x,
                y_m: y,
                floor: 0,
                width_m: 2.8,
                stairs_to: None,
                teleport: false,
            });
        }
    };

    link(
        "room.welcome_hall",
        "room.tutorial_moving",
        "m",
        "w",
        60.0,
        87.5,
    );
    link(
        "room.tutorial_moving",
        "room.tutorial_talking",
        "t",
        "m",
        85.0,
        87.5,
    );
    link(
        "room.tutorial_talking",
        "room.tutorial_building",
        "b",
        "t",
        97.5,
        75.0,
    );
    link(
        "room.tutorial_building",
        "room.lounge",
        "lounge",
        "b",
        85.0,
        62.5,
    );
    link(
        "room.welcome_hall",
        "room.lounge",
        "lounge",
        "w",
        45.0,
        75.0,
    );
    link("room.bus_stop", "room.bus", "bus", "ooc", 47.0, 25.0);
    link(
        "room.simulator_lobby",
        "room.sim_red",
        "r",
        "lobby",
        128.0,
        90.0,
    );
    link(
        "room.simulator_lobby",
        "room.sim_blue",
        "b",
        "lobby",
        128.0,
        60.0,
    );

    // Non-adjacent corridor doorways (lounge <-> bus_stop, welcome_hall <-> simulator_lobby)
    for (from_room, to_room, raw_cmd, x_m, y_m) in [
        ("room.lounge", "room.bus_stop", "bs", 70.0, 51.0),
        ("room.bus_stop", "room.lounge", "lounge", 70.0, 44.0),
        (
            "room.welcome_hall",
            "room.simulator_lobby",
            "simulator",
            59.0,
            82.0,
        ),
        (
            "room.simulator_lobby",
            "room.welcome_hall",
            "w",
            119.0,
            75.0,
        ),
    ] {
        if let Some(command) = crate::tui::app::exit_command(raw_cmd) {
            portals.push(PortalGeom {
                from_room: from_room.into(),
                to_room: to_room.into(),
                command,
                x_m,
                y_m,
                floor: 0,
                width_m: 2.8,
                stairs_to: None,
                teleport: true,
            });
        }
    }

    (rooms, portals)
}

/// Canonical Dray interior fallback matching `crates/tacsim/content/units/dray.json` (`SSH-C-02`):
/// `airlock <-> passage <-> {bridge(u), crew(aft), hold(d) <-> engineering(d)}`, with all stairs
/// separated > 2.2 m from room centers so zero floor ping-pong can occur.
pub(super) fn builtin_dray_layout() -> (Vec<RoomGeom>, Vec<PortalGeom>) {
    let rooms = vec![
        RoomGeom {
            entry_id: "engineering".into(),
            name: "Engineering Access".into(),
            floor: -2,
            min_x: -4.5,
            min_y: -8.0,
            max_x: 4.5,
            max_y: 2.0,
            kind: "eng",
        },
        RoomGeom {
            entry_id: "hold".into(),
            name: "Cargo Hold".into(),
            floor: -1,
            min_x: -5.5,
            min_y: -6.0,
            max_x: 5.5,
            max_y: 6.0,
            kind: "hold",
        },
        RoomGeom {
            entry_id: "airlock".into(),
            name: "Airlock".into(),
            floor: 0,
            min_x: -3.5,
            min_y: 5.0,
            max_x: 3.5,
            max_y: 11.0,
            kind: "room",
        },
        RoomGeom {
            entry_id: "passage".into(),
            name: "Central Passage".into(),
            floor: 0,
            min_x: -4.0,
            min_y: -5.0,
            max_x: 4.0,
            max_y: 5.0,
            kind: "corridor",
        },
        RoomGeom {
            entry_id: "crew".into(),
            name: "Crew Compartment".into(),
            floor: 0,
            min_x: -4.5,
            min_y: -12.0,
            max_x: 4.5,
            max_y: -5.0,
            kind: "room",
        },
        RoomGeom {
            entry_id: "bridge".into(),
            name: "Bridge".into(),
            floor: 1,
            min_x: -4.5,
            min_y: -1.0,
            max_x: 4.5,
            max_y: 9.0,
            kind: "bridge",
        },
    ];

    let mut portals = Vec::new();
    let link_horiz = |portals: &mut Vec<PortalGeom>,
                      a: &str,
                      b: &str,
                      cmd_ab: &str,
                      cmd_ba: &str,
                      x: f64,
                      y: f64,
                      f: i64| {
        if let Some(command) = crate::tui::app::exit_command(cmd_ab) {
            portals.push(PortalGeom {
                from_room: a.into(),
                to_room: b.into(),
                command,
                x_m: x,
                y_m: y,
                floor: f,
                width_m: 2.0,
                stairs_to: None,
                teleport: false,
            });
        }
        if let Some(command) = crate::tui::app::exit_command(cmd_ba) {
            portals.push(PortalGeom {
                from_room: b.into(),
                to_room: a.into(),
                command,
                x_m: x,
                y_m: y,
                floor: f,
                width_m: 2.0,
                stairs_to: None,
                teleport: false,
            });
        }
    };
    #[allow(clippy::too_many_arguments)]
    let link_stair = |portals: &mut Vec<PortalGeom>,
                      a: &str,
                      b: &str,
                      cmd_ab: &str,
                      cmd_ba: &str,
                      ax: f64,
                      ay: f64,
                      f_a: i64,
                      bx: f64,
                      by: f64,
                      f_b: i64| {
        if let Some(command) = crate::tui::app::exit_command(cmd_ab) {
            portals.push(PortalGeom {
                from_room: a.into(),
                to_room: b.into(),
                command,
                x_m: ax,
                y_m: ay,
                floor: f_a,
                width_m: 2.0,
                stairs_to: Some(f_b),
                teleport: false,
            });
        }
        if let Some(command) = crate::tui::app::exit_command(cmd_ba) {
            portals.push(PortalGeom {
                from_room: b.into(),
                to_room: a.into(),
                command,
                x_m: bx,
                y_m: by,
                floor: f_b,
                width_m: 2.0,
                stairs_to: Some(f_a),
                teleport: false,
            });
        }
    };

    link_horiz(
        &mut portals,
        "airlock",
        "passage",
        "inner",
        "airlock",
        0.0,
        5.0,
        0,
    );
    link_horiz(
        &mut portals,
        "passage",
        "crew",
        "crew",
        "passage",
        0.0,
        -5.0,
        0,
    );
    link_stair(
        &mut portals,
        "passage",
        "bridge",
        "bridge",
        "passage",
        0.0,
        2.8,
        0,
        0.0,
        0.5,
        1,
    );
    link_stair(
        &mut portals,
        "passage",
        "hold",
        "hold",
        "passage",
        0.0,
        -2.8,
        0,
        0.0,
        3.8,
        -1,
    );
    link_stair(
        &mut portals,
        "hold",
        "engineering",
        "engineering",
        "hold",
        0.0,
        -3.8,
        -1,
        0.0,
        0.5,
        -2,
    );

    (rooms, portals)
}
