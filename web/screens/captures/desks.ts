// The other windows over the scene: the World and Squad windows, the simulator, the vehicle bay, people and the avatar.
import type { Capture, Hand } from "../hand";

const world = (tab: RegExp) => (hand: Hand) => hand.window("world", tab);
const squad = (tab: RegExp) => (hand: Hand) => hand.window("squad", tab);

export const DESKS: Capture[] = [
  { id: "world-factions", go: (hand) => hand.window("world") },
  { id: "world-factions-dossier", go: (hand) => hand.window("world", /^Dock Guild/) },
  { id: "world-territory", go: world(/^Territory/) },
  { id: "world-isidis", before: () => window.screens.take("port.network", "port_network_isidis.json", "isidis_operation"), go: world(/^Territory/) },
  { id: "world-reading", go: async (hand) => {
    await hand.window("world", /^Clocks/, "Read Chronicle");
    await hand.show(hand.region("terminal output").getByText("Previously, in the chronicle:"));
  } },
  { id: "world-compliance", before: () => window.screens.take("port.operations", "port_operations_end_user.json", "end_user"), go: world(/^Record/) },
  { id: "world-scene", go: world(/^Scene/) },
  { id: "world-intel", go: world(/^Intel/) },
  { id: "world-site-builder", go: world(/^Site Builder/) },
  { id: "world-site-proposal", go: (hand) => hand.window("world", /^Site Builder/, /^Proposal #4/) },
  { id: "world-ticket", go: (hand) => hand.window("world", /^Record/, /Rig lamp/) },
  { id: "squad-party", go: (hand) => hand.window("squad") },
  { id: "squad-party-confirm", soon: true, go: (hand) => hand.window("squad", "Disband") },
  { id: "squad-party-empty", before: () => {
    const none = { rows: [], total: 0, truncated: false };
    Object.assign(window.screens.frames["party"]!, { parties: none, invitations: none });
  }, go: (hand) => hand.window("squad") },
  { id: "squad-quarters", go: squad(/^Quarters/) },
  { id: "squad-billets", before: () => window.screens.take("port.operations", "port_operations_cab.json", "stations"), go: squad(/^Billets/) },
  { id: "squad-relay", go: squad(/^Relay Net/) },
  { id: "squad-foundry", before: () => window.screens.take("port.network", "port_network_foundry.json", "relay_foundry", "relay_fleet"), go: async (hand) => {
    await hand.window("squad", /^Relay Net/);
    await hand.show(hand.page.getByText("Lunar Relay Foundry"));
  } },
  { id: "squad-travel", go: squad(/^Travel/) },
  { id: "squad-seats", go: squad(/^Seats/) },
  { id: "squad-field", before: () => window.screens.take("port.operations", "port_operations_field.json", "rigs", "active_fields", "claims"), go: squad(/^Field/) },
  { id: "squad-black-box", room: "bridge", go: squad(/^Hull Black Box/) },
  { id: "squad-law", before: () => window.screens.take("port.network", "port_network_law.json", "law_receipts"), go: squad(/^Customs/) },
  { id: "squad-notes", go: squad(/^Captain/) },
  { id: "simulator-lobby", room: "simulator", go: (hand) => hand.window("sim") },
  { id: "simulator-matches", room: "simulator", go: async (hand) => {
    await hand.window("sim");
    await hand.show(hand.region("last simulator matches"));
  } },
  { id: "vehicle-bay", room: "bridge", go: (hand) => hand.window("rig") },
  { id: "person-vendor", go: async (hand) => {
    await hand.page.evaluate(() => window.screens.app.tacsim.openNpcModal({
      id: "#325", name: 'Yusra "Ma" Petrossian', isNpc: true,
      bio: "She runs the counter and knows who owes whom. Her sleeves are always rolled up.",
    }));
    await hand.settle();
  } },
  { id: "detail-note", go: async (hand) => {
    await hand.page.evaluate(() => window.screens.app.tacsim.openShipHoldManifestModal());
    await hand.settle();
  } },
  { id: "avatar-hair", go: (hand) => hand.window("avatar") },
  { id: "avatar-gear", go: (hand) => gear(hand, /Gear/) },
  { id: "avatar-colors", go: (hand) => gear(hand, /Color/) },
];

async function gear(hand: Hand, tab: RegExp): Promise<void> {
  await hand.window("avatar");
  await hand.click(hand.page.getByRole("tab", { name: tab }));
}
