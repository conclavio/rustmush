// @vitest-environment jsdom
import { fireEvent, render, screen } from "@testing-library/svelte";
import { tick } from "svelte";
import { describe, expect, it, vi } from "vitest";
import RoomBand from "../../components/RoomBand.svelte";
import { RecordedServer, sample } from "../fixtures/recordedServer";
import { hydrationQueries } from "../game.svelte";
import { MARKS_FEED } from "./quests.svelte";

/** The bar at Ceres, as the server sends it. Its test and those of Unity and the terminal hold the same file. */
const MARKS = sample("tacsim_marks.json") as {
  room_id: string;
  marks: { npc_id: string; npc_name: string; marker: string; command: string }[];
};
const room = (id: string) => ({ room: { id, name: "A room" }, id, name: "A room", desc: "", contents: [], exits: [], ambient: {} });

describe("the marks over people (tacsim.marks, CL.14b)", () => {
  it("asks for them once, when the server has them", () => {
    const session = { hasPanel: (f: string) => f === MARKS_FEED, hasFeature: () => false, sheetFeed: null, unitFeed: null, panels: [MARKS_FEED] };
    const asked = hydrationQueries(session).map((one) => one.q);
    expect(asked).toContainEqual({ t: "panel_subscribe", d: { feed: MARKS_FEED } });
  });

  it("draws each person's mark, and a press sends the command that the mark leads to", async () => {
    const server = new RecordedServer();
    const { app } = server;
    const push = () => server.deliver("panel", { feed: MARKS_FEED, kind: "keyframe", data: MARKS });
    server.deliver("room", room("#7"));
    server.deliver("room", room(MARKS.room_id));
    push();
    expect(app.quests.roomMarkers.map((m) => [m.npcId, m.marker, m.command])).toEqual(
      MARKS.marks.map((m) => [m.npc_id, m.marker, m.command]),
    );
    // A quest frame says nothing of marks and takes none away.
    server.deliver("panel", { feed: "tacsim.quests", kind: "keyframe", data: { schema: 1, room_id: MARKS.room_id } });
    expect(app.quests.roomMarkers).toHaveLength(MARKS.marks.length);

    const onCmd = vi.fn();
    render(RoomBand, { props: { app, onCmd } });
    // First the quest, then the passenger, then the people for hire.
    const drawn = [...document.querySelectorAll(".qmarker .qsym")].map((one) => one.textContent);
    expect(drawn).toEqual(["!", "$", "#", "#", "#"]);
    for (const mark of MARKS.marks.filter((m) => m.marker !== "available")) {
      await fireEvent.click(screen.getByText(mark.npc_name));
      expect(onCmd).toHaveBeenLastCalledWith(mark.command);
    }

    // The marks of one room never go with another, whichever frame comes first.
    server.deliver("room", room("#7"));
    await tick();
    expect(document.querySelectorAll(".qmarker .qsym")).toHaveLength(0);
    // Back here they are drawn again, and the server sends no new frame.
    server.deliver("room", room(MARKS.room_id));
    await tick();
    expect(document.querySelectorAll(".qmarker .qsym")).toHaveLength(MARKS.marks.length);
    server.deliver("room", room("#7"));
    push();
    expect(app.quests.roomMarkers).toHaveLength(0);
  });
});
