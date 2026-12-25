// The Build screen: the terrain studio, the drafts of rooms and the Content Studio with its tabs.
import type { Capture, Hand } from "../hand";

const build = (tab: RegExp, family?: RegExp) => async (hand: Hand) => {
  await hand.screen("build");
  await hand.click(hand.page.getByRole("tab", { name: tab }));
  if (family) await hand.click(hand.page.getByRole("tab", { name: family }));
};
const content = (family: RegExp) => build(/^Content Studio/, family);

export const STUDIO: Capture[] = [
  { id: "studio-terrain", go: build(/^Terrain/) },
  { id: "studio-room-drafts", before: () => window.screens.useRoomDraft(), go: build(/^Room Drafts/) },
  { id: "studio-room-drafts-empty", go: build(/^Room Drafts/) },
  { id: "studio-stations", go: content(/^Stations/) },
  { id: "studio-npcs", go: content(/^NPCs/) },
  { id: "studio-quests", go: content(/^Quests/) },
  { id: "studio-units", go: content(/^Ships/) },
  { id: "studio-looks", go: content(/^Looks/) },
  { id: "studio-components", go: content(/^Components/) },
  { id: "studio-corridor", go: content(/^Corridor/) },
  { id: "studio-workspace", go: content(/^Workspace/) },
];
