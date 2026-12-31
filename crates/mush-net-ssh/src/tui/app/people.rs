//! Who is in the room (`tacsim.people`): the server sends it when somebody comes or goes.

use mush_proto::{ObjRef, RoomView};
use serde_json::Value;

use super::TuiApp;
use crate::tui::pixel::PictureKind;

/// The pushed feed with the people of the reader's room.
pub(crate) const PEOPLE_FEED: &str = "tacsim.people";

/// `view` with the people that a [`PEOPLE_FEED`] frame has for its room, or `None` when the frame has
/// nothing for it, as after a look at a room elsewhere.
pub(crate) fn with_people(view: &RoomView, data: &Value) -> Option<RoomView> {
    let row = data["rooms"]
        .as_array()?
        .iter()
        .find(|row| row["room_id"] == view.id.as_str())?;
    let contents: Vec<ObjRef> = serde_json::from_value(row["contents"].clone()).ok()?;
    let mut view = view.clone();
    view.contents = contents;
    view.ambient
        .insert("occupants".into(), row["occupants"].clone());
    Some(view)
}

impl TuiApp {
    /// A [`PEOPLE_FEED`] keyframe. It prints nothing, but that somebody left whom the player talked to.
    pub(super) fn apply_people(&mut self, data: &Value) {
        let Some(view) = self.room.as_ref().and_then(|room| with_people(room, data)) else {
            return;
        };
        if let Some(name) = self.port_walk.observe_people(&view) {
            self.push_local_line(&format!("{name} is no longer here."));
        }
        self.room = Some(view);
        if self.pixel.kind() == PictureKind::StationWalk {
            self.pixel.invalidate_last_sent();
        }
    }
}

#[cfg(test)]
mod tests {
    use mush_proto::{OutputEvent, PanelFrameKind, RichText};
    use serde_json::json;

    use super::super::tests::app;
    use super::*;

    /// The bar at Ceres, as the server sends it. The web's and Unity's tests hold the same file.
    const PEOPLE: &str =
        include_str!("../../../../../web/src/lib/fixtures/port/tacsim_people.json");

    fn frame(data: Value) -> OutputEvent {
        OutputEvent::Panel {
            feed: PEOPLE_FEED.into(),
            kind: PanelFrameKind::Keyframe,
            data,
        }
    }

    /// The sample without the person called `name`.
    fn without(sample: &Value, name: &str) -> Value {
        let mut left = sample.clone();
        let contents = left["rooms"][0]["contents"].as_array_mut().unwrap();
        contents.retain(|one| one["name"] != name);
        left
    }

    #[test]
    fn who_comes_is_there_and_who_goes_is_not_and_the_talk_with_them_ends() {
        const NADIA: &str = "Nadia Okafor-Sato";
        let sample: Value = serde_json::from_str(PEOPLE).expect("the sample is JSON");
        let mut app = app();
        let _ = app.apply_event(&OutputEvent::Room(RoomView {
            id: sample["rooms"][0]["room_id"].as_str().unwrap().into(),
            name: "The Slack Line".into(),
            desc: RichText::default(),
            contents: Vec::new(),
            exits: Vec::new(),
            zone: None,
            ambient: [("weather".into(), json!({ "line": "Still air." }))].into(),
        }));
        let before = app.scrollback.len();
        let _ = app.apply_event(&frame(sample.clone()));
        assert!(app.port_walk.has_person(NADIA));
        assert!(app.port_walk.has_person("Guest"));
        let room = app.room.as_ref().unwrap();
        assert!(room.ambient.contains_key("weather"), "the rest stays");
        assert_eq!(app.scrollback.len(), before, "nothing is printed");

        // A frame for another room is not for this one.
        let mut other = without(&sample, NADIA);
        other["rooms"][0]["room_id"] = json!("#7");
        let _ = app.apply_event(&frame(other));
        assert!(app.port_walk.has_person(NADIA));

        app.port_walk.talk_to(NADIA);
        let _ = app.apply_event(&frame(without(&sample, "Guest")));
        assert!(app.port_walk.drawer_open());
        let _ = app.apply_event(&frame(without(&sample, NADIA)));
        assert!(!app.port_walk.has_person(NADIA));
        assert!(!app.port_walk.drawer_open());
        let said: String = app.scrollback.back().unwrap().body[0].content.to_string();
        assert_eq!(said, "Nadia Okafor-Sato is no longer here.");
    }
}
