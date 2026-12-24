// @vitest-environment jsdom
// Doc 53 unit CL.15: the build screen fetches a studio when its tab opens, and the work that the
// Content Studio saved in the browser is still found.

import { fireEvent, render, screen } from "@testing-library/svelte";
import { afterEach, describe, expect, it } from "vitest";

// Loaded with the file, so that the test does not wait for its compilation.
import "./ContentStudio.svelte";
import WorldgenPanel from "./WorldgenPanel.svelte";
import type { GameApp } from "$lib/game.svelte";
import { WorldgenStore } from "$lib/stores/worldgen.svelte";

const AUTOSAVE_KEY = "rustmush.content_studio.workspace_autosave.v1";

function makeApp(): GameApp {
  const client = { on: () => () => {}, invoke: () => 1 };
  return { client, session: { character: null }, roomView: null, worldgen: new WorldgenStore() } as unknown as GameApp;
}

afterEach(() => localStorage.clear());

describe("the Content Studio tab", () => {
  it("fetches the studio when it opens, and finds the workspace that an earlier page saved", async () => {
    const doc = { version: 2, npcs: [] };
    const saved = JSON.stringify({
      schema: 1,
      kind: "rustmush_content_workspace_snapshot",
      files: [{ id: "tacsim.crew.ceres", repoPath: "crew/ceres.json", baselineDoc: { version: 1 }, currentDoc: doc }],
    });
    localStorage.setItem(AUTOSAVE_KEY, saved);

    render(WorldgenPanel, { props: { app: makeApp() } });
    await fireEvent.click(screen.getByRole("tab", { name: "Content Studio" }));
    expect(screen.getByRole("status").textContent).toBe("Loading the Content Studio…");
    expect(localStorage.getItem(AUTOSAVE_KEY), "nothing touches it before the studio is here").toBe(saved);
    expect(await screen.findByText(/Restored 1 autosaved staged file/)).toBeTruthy();
  });
});
