//! The marks over people (`tacsim.marks`, doc 53 unit CL.14b) as the terminal takes them in.

use serde_json::Value;

use super::TuiApp;
use crate::tui::pixel::PictureKind;
use crate::tui::quests::{marker_badge_with_count_for_npc_guarded, parse_marks_frame};

impl TuiApp {
    /// A `tacsim.marks` keyframe. The view of a room comes before its marks, so on arrival they get
    /// a line of their own; a later `look` has them on its `Here` row.
    pub(super) fn apply_marks(&mut self, data: &Value) {
        let (room, marks) = parse_marks_frame(data);
        let arrived =
            room != self.marks.0 && self.room.as_ref().is_some_and(|shown| shown.id == room);
        if arrived && !marks.is_empty() {
            let blocked = self.port_walk.quest_mining_ore_stowed() == Some(false);
            let people = marks
                .iter()
                .filter_map(|mark| {
                    let (badge, _) =
                        marker_badge_with_count_for_npc_guarded(&marks, &mark.npc_id, blocked)?;
                    Some(format!("{}{badge}", mark.npc_name))
                })
                .collect::<Vec<_>>();
            self.push_local_line(&format!("Here for you: {}", people.join(", ")));
        }
        self.marks = (room, marks);
        self.show_marks();
        if self.pixel.kind() == PictureKind::StationWalk {
            self.pixel.invalidate_last_sent();
        }
    }

    /// Show the marks of the last frame while its room is the one shown, and none otherwise. The
    /// server does not send them again after a look at another room.
    pub(super) fn show_marks(&mut self) {
        let (room, marks) = &self.marks;
        let here = self.room.as_ref().is_none_or(|shown| shown.id == *room);
        self.quests_snap.room_markers = if here { marks.clone() } else { Vec::new() };
        self.port_walk
            .observe_quest_markers(&self.quests_snap.room_markers);
    }
}

#[cfg(test)]
mod tests {
    use mush_proto::{ObjRef, OutputEvent, PanelFrameKind, RichText, RoomView, SmolStr};
    use serde_json::Value;

    use super::super::TuiApp;
    use super::super::tests::app;
    use crate::tui::quests::MARKS_FEED;

    /// The bar at Ceres, as the server sends it (CL.14b). The web's and Unity's tests hold the same
    /// file.
    const MARKS: &str = include_str!("../../../../../web/src/lib/fixtures/port/tacsim_marks.json");

    #[test]
    fn the_marks_of_a_room_have_a_line_on_arrival_and_stand_on_the_here_row_of_a_look() {
        let mut app = app();
        app.manifest.panels.push(MARKS_FEED.into());
        assert!(
            app.entry_queries()
                .iter()
                .any(|(feed, _)| feed == MARKS_FEED)
        );
        let sample: Value = serde_json::from_str(MARKS).expect("the sample is JSON");
        let people = sample["marks"].as_array().expect("marks");
        let view = |id: &str| {
            OutputEvent::Room(RoomView {
                id: id.into(),
                name: "The Slack Line".into(),
                desc: RichText::default(),
                contents: people
                    .iter()
                    .map(|mark| ObjRef {
                        id: mark["npc_id"].as_str().expect("an id").into(),
                        name: mark["npc_name"].as_str().expect("a name").into(),
                    })
                    .collect(),
                exits: Vec::new(),
                zone: None,
                ambient: std::collections::BTreeMap::new(),
            })
        };
        let said = |app: &TuiApp, from: usize| -> String {
            app.scrollback
                .iter()
                .skip(from)
                .flat_map(|entry| entry.body.iter().map(|span| span.content.as_ref()))
                .collect()
        };
        let room = sample["room_id"].as_str().expect("a room");
        let marks = OutputEvent::Panel {
            feed: SmolStr::new_static(MARKS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: sample.clone(),
        };
        app.apply_event(&view(room));
        let before = app.scrollback.len();
        app.apply_event(&marks);
        let line = said(&app, before);
        assert!(line.starts_with("Here for you: Yusra"), "{line}");
        for person in ["Petrossian [!]", "Ilya Mendes [#]", "Nadia Okafor-Sato [$]"] {
            assert!(line.contains(person), "{person}: {line}");
        }

        // The same marks again have no second line, and a look has them on its own row.
        let before = app.scrollback.len();
        app.apply_event(&marks);
        assert_eq!(app.scrollback.len(), before);
        app.apply_event(&view(room));
        assert!(said(&app, before).contains("Nadia Okafor-Sato [$]"));

        // Another room has none of them. Back here a look has them again, with no new frame.
        let before = app.scrollback.len();
        app.apply_event(&view("#7"));
        assert!(!said(&app, before).contains("[$]"));
        assert!(app.quests_snap.room_markers.is_empty());
        let before = app.scrollback.len();
        app.apply_event(&view(room));
        assert!(said(&app, before).contains("Nadia Okafor-Sato [$]"));
    }
}
