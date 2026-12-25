// @vitest-environment jsdom
import { render } from "@testing-library/svelte";
import { tick } from "svelte";
import { describe, expect, it, vi } from "vitest";
import RoomBand from "../components/RoomBand.svelte";
import { RecordedServer, sample } from "./fixtures/recordedServer";
import { PEOPLE_FEED } from "./people";

type Frame = { rooms: { room_id: string; contents: { id: string; name: string }[] }[] };
/** The bar at Ceres, as the server sends it. Its test and those of Unity and the terminal hold the same file. */
const PEOPLE = sample("tacsim_people.json") as unknown as Frame;
const BAR = PEOPLE.rooms[0]!;
const NADIA = BAR.contents.find((one) => one.name === "Nadia Okafor-Sato")!;
/** The band has room for four chips, and hers is the last. */
const SANA = BAR.contents.find((one) => one.name === "Sana Okonkwo")!;

/** The sample without one person. */
const without = (id: string): Frame => ({
  ...PEOPLE,
  rooms: [{ ...BAR, contents: BAR.contents.filter((one) => one.id !== id) }],
});

describe("the people of the room (tacsim.people)", () => {
  function bar() {
    const server = new RecordedServer();
    const ambient = { weather: { line: "Still air." } };
    server.deliver("room", { id: BAR.room_id, name: "The Slack Line", desc: [], contents: [], exits: [], ambient });
    const push = (data: Frame) => server.deliver("panel", { feed: PEOPLE_FEED, kind: "keyframe", data });
    const figures = () => server.app.tacsim.visibleActors.map((one) => one.name);
    return { app: server.app, push, figures };
  }

  it("a figure and a chip come and go with the person, and nothing is printed", async () => {
    const { app, push, figures } = bar();
    render(RoomBand, { props: { app, onCmd: vi.fn() } });
    const lines = app.scrollback.entries.length;
    const revision = app.tacsim.roomRevision;
    push(PEOPLE);
    await tick();
    expect(figures()).toEqual(BAR.contents.map((one) => one.name));
    expect(document.body.textContent).toContain("Sana");
    push(without(SANA.id));
    await tick();
    expect(figures()).not.toContain(SANA.name);
    expect(document.body.textContent).not.toContain("Sana");
    expect(app.roomView?.ambient?.["weather"]).toEqual({ line: "Still air." });
    expect(app.scrollback.entries).toHaveLength(lines);
    // The player stands where they stood: the 3D stage takes it for no arrival.
    expect(app.tacsim.roomRevision).toBe(revision);
  });

  it("a frame for another room changes nothing", () => {
    const { push, figures } = bar();
    push(PEOPLE);
    push({ rooms: [{ ...BAR, room_id: "#7", contents: [] }] });
    expect(figures()).toContain(NADIA.name);
  });

  it("the talk window closes when its person leaves, and only then", () => {
    const { app, push } = bar();
    push(PEOPLE);
    app.tacsim.openNpcModal({ ...NADIA, bio: "", isNpc: true });
    push(without(BAR.contents.at(-1)!.id));
    expect(app.tacsim.activeModal).toBe("npc");
    push(without(NADIA.id));
    expect(app.tacsim.activeModal).toBeNull();
    expect(JSON.stringify(app.scrollback.entries.at(-1)?.lines)).toContain("Nadia Okafor-Sato is no longer here.");
  });
});
