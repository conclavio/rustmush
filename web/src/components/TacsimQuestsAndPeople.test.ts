// @vitest-environment jsdom
// Quests and people, from the reports of players (review 53a, section 11). Unity's twin is
// `TacSimQuestsAndPeopleTests.cs`.

import { cleanup, fireEvent, render, screen } from "@testing-library/svelte";
import { flushSync } from "svelte";
import { afterEach, describe, expect, it, vi } from "vitest";

import RoomBand from "./RoomBand.svelte";
import TacsimPortModals from "./TacsimPortModals.svelte";
import { GameApp } from "$lib/game.svelte";
import type { RoomView } from "$lib/proto";

afterEach(cleanup);

describe("a traveler with a passage mark is asked for a fare with the id of the mark (B-566)", () => {
  function port() {
    const app = new GameApp();
    app.quests.applyMarks({
      room_id: "#2",
      marks: [
        { npc_id: "#805", npc_name: "Nadia Okafor-Sato", marker: "passenger", title: "Seeking paid passage", command: "+passage/offer #805" },
        { npc_id: "#806", npc_name: "Tomas Lindholm", marker: "crew_hire", title: "Available for crew", command: "+sortie/crew" },
      ],
    });
    return { app, onCmd: vi.fn() };
  }

  it("in the talk window", async () => {
    const { app, onCmd } = port();
    const talk = (id: string, name: string): void => {
      app.tacsim.openNpcModal({ id, name, bio: "", isNpc: true });
      flushSync();
    };
    render(TacsimPortModals, { props: { app, onCmd } });
    talk("#806", "Tomas Lindholm");
    expect(screen.queryByRole("button", { name: "[$] Ask for a fare" })).toBeNull();
    talk("#805", "Nadia Okafor-Sato");
    await fireEvent.click(screen.getByRole("button", { name: "[$] Ask for a fare" }));
    expect(onCmd.mock.calls).toEqual([["+passage/offer #805"]]);
  });

  it("and neither a traveler nor a hand for hire has a quest in their window (B-569)", async () => {
    const { app, onCmd } = port();
    render(TacsimPortModals, { props: { app, onCmd } });
    for (const [id, name, line, act] of [
      ["#805", "Nadia Okafor-Sato", "[$] Seeking paid passage", "[$] Ask for a fare"],
      ["#806", "Tomas Lindholm", "[#] Available for crew", "[#] Crew terms"],
    ] as const) {
      app.tacsim.openNpcModal({ id, name, bio: "", isNpc: true });
      flushSync();
      expect(screen.getByText(line)).toBeTruthy();
      expect(screen.queryByRole("button", { name: /Quest/ })).toBeNull();
      await fireEvent.click(screen.getByRole("button", { name: act }));
    }
    expect(onCmd.mock.calls).toEqual([["+passage/offer #805"], ["+sortie/crew"]]);
  });

  it("on the chip of the room band", async () => {
    const { app, onCmd } = port();
    app.roomView = { name: "The Slack Line", id: "#2", desc: [], contents: [], exits: [], zone: null } as RoomView;
    render(RoomBand, { props: { app, onCmd } });
    await fireEvent.click(screen.getByRole("button", { name: /Nadia Okafor-Sato/ }));
    expect(onCmd.mock.calls).toEqual([["+passage/offer #805"]]);
  });
});

it("a window that opened with a thing's text does not add the same answer below it (B-571)", () => {
  const app = new GameApp();
  const mars = "A quarter of the sky, the terminator a soft line. It never sets.";
  app.tacsim.openDetailModal("INSPECT MARS", mars, "look Mars");
  app.tacsim.observeSys(mars, false, [], "whole");
  expect(app.tacsim.modalLog).toEqual([]);
  app.tacsim.observeSys("Phobos turns.", false, [], "whole");
  expect(app.tacsim.modalLog).toEqual(["Phobos turns."]);
});
