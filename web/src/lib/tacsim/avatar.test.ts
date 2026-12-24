// @vitest-environment jsdom
import { fireEvent, render, screen } from "@testing-library/svelte";
import { describe, expect, it, vi } from "vitest";
import TacsimAvatarModal from "../../components/TacsimAvatarModal.svelte";
import type { GameApp } from "../game.svelte";
import { TacsimPortStore } from "../stores/tacsim.svelte";
import {
  AVATAR_GEAR,
  createDefaultAvatar,
  encodeAvatarSpec,
  loadLocalAvatar,
  parseAvatarSpec,
  saveLocalAvatar,
  switchAvatarArchetype,
  type AvatarArchetype,
} from "./avatar";
import { createArticulatedSuitRig } from "./stage3d";

describe("Wave N: Server-Synced 3D Character Customizer", () => {
  it("parses and canonicalizes all six playable PC archetypes and rejects NPC-only Techwear Girl", () => {
    const cases: Array<[AvatarArchetype, number]> = [
      ["trooper_m", 7],
      ["trooper_f", 2],
      ["cyber_m", 2],
      ["cyber_f", 2],
      ["astra", 3],
      ["celeste", 2],
    ];
    for (const [arch, maxHair] of cases) {
      const raw = `v1:a=${arch};f=1;h=${maxHair};b=0;hc=8;ht=10;e=7;o=5;g=21;p=22AAFF;x=ff55aa`;
      const parsed = parseAvatarSpec(raw);
      expect(parsed).not.toBeNull();
      expect(parsed?.archetype).toBe(arch);
      expect(parsed?.hair).toBe(maxHair);
      expect(parsed?.primaryHex).toBe("22aaff");
      expect(parsed?.accentHex).toBe("ff55aa");
      expect(parseAvatarSpec(encodeAvatarSpec(parsed!))).toEqual(parsed);
    }

    expect(parseAvatarSpec("v1:a=twg")).toBeNull();
    expect(parseAvatarSpec("v1:a=techwear")).toBeNull();
    expect(parseAvatarSpec("v1:a=astra;p=nothex")).toBeNull();
    expect(parseAvatarSpec("v2:a=celeste")).toBeNull();
  });

  it("builds articulated Three.js avatar meshes for headgear-off hair/bangs/ponytail vs helmet-on", () => {
    const astra = createDefaultAvatar("astra");
    astra.hair = 3; // High Ponytail
    astra.bangs = 1;
    astra.gear = AVATAR_GEAR.OuterLayer | AVATAR_GEAR.Accessories; // Hood off, scarf + ornament on
    const rigUnhelmeted = createArticulatedSuitRig(0x365a82, 0x33ddff, astra);
    expect(rigUnhelmeted.root.getObjectByName("avatar_head_skin")).toBeTruthy();
    expect(rigUnhelmeted.root.getObjectByName("avatar_hair_crown")).toBeTruthy();
    expect(rigUnhelmeted.root.getObjectByName("avatar_hair_ponytail")).toBeTruthy();
    expect(rigUnhelmeted.root.getObjectByName("avatar_hair_bangs")).toBeTruthy();
    expect(rigUnhelmeted.root.getObjectByName("avatar_outer_layer")).toBeTruthy();
    expect(rigUnhelmeted.root.getObjectByName("avatar_head_accessory")).toBeTruthy();
    expect(rigUnhelmeted.root.getObjectByName("avatar_helmet")).toBeFalsy();

    const helmeted = { ...createDefaultAvatar("trooper_m"), gear: AVATAR_GEAR.Headgear | AVATAR_GEAR.Visor | AVATAR_GEAR.Backpack };
    const rigHelmet = createArticulatedSuitRig(0x365a82, 0x33ddff, helmeted);
    expect(rigHelmet.root.getObjectByName("avatar_helmet")).toBeTruthy();
    expect(rigHelmet.root.getObjectByName("avatar_visor")).toBeTruthy();
    expect(rigHelmet.root.getObjectByName("avatar_backpack")).toBeTruthy();
    expect(rigHelmet.root.getObjectByName("avatar_hair_crown")).toBeFalsy();
  });

  it("syncs self and remote players via tacsim.avatar keyframes, live deltas, and +avatar commands", () => {
    const sent: string[] = [];
    const store = new TacsimPortStore({
      hasPanel: (f) => f === "tacsim.avatar",
      subscribePanel: () => true,
      sendCommand: (line) => sent.push(line),
      selfCharacterId: () => "#10",
    });

    const astraSpec = encodeAvatarSpec({
      ...createDefaultAvatar("astra"),
      hair: 2,
      hairColor: 8,
      outfit: 2,
    });
    const celesteSpec = encodeAvatarSpec({
      ...createDefaultAvatar("celeste"),
      hair: 1,
      bangs: 1,
      outfit: 5,
      primaryHex: "9c2b34",
    });

    // Keyframe hydrates self and remote occupant
    store.observeAvatarPanel({
      schema_version: 1,
      self_id: "#10",
      self_avatar: astraSpec,
      avatars: { "#10": astraSpec, "#22": celesteSpec },
    });
    expect(store.selfAvatar.archetype).toBe("astra");
    expect(store.selfAvatar.hair).toBe(2);
    expect(store.avatarSyncedWire).toBe(astraSpec);
    expect(store.remoteAvatars["#22"]?.archetype).toBe("celeste");
    expect(store.remoteAvatars["#22"]?.primaryHex).toBe("9c2b34");

    // Live delta updates remote player #22 and clears on reset
    const updatedRemote = encodeAvatarSpec(switchAvatarArchetype(createDefaultAvatar("celeste"), "cyber_m"));
    store.observeAvatarPanel({
      schema_version: 1,
      updates: { "#22": updatedRemote },
    });
    expect(store.remoteAvatars["#22"]?.archetype).toBe("cyber_m");

    store.observeAvatarPanel({
      schema_version: 1,
      updates: { "#22": null },
    });
    expect(store.remoteAvatars["#22"]).toBeUndefined();

    // Saving emits +avatar/set <canonical_wire>
    const custom = { ...createDefaultAvatar("celeste"), hair: 2, hairColor: 10 };
    store.saveSelfAvatar(custom);
    expect(sent[0]).toBe(`+avatar/set ${encodeAvatarSpec(custom)}`);

    store.resetSelfAvatar();
    expect(sent[1]).toBe("+avatar/reset");
  });

  it("drops the look kept here when the server holds none, sends nothing, and leaves an edit alone (B-126)", () => {
    const sent: string[] = [];
    const store = new TacsimPortStore({
      hasPanel: () => true,
      subscribePanel: () => true,
      sendCommand: (line) => sent.push(line),
      selfCharacterId: () => "#31",
    });
    const none = { schema_version: 1, self_id: "#31", self_avatar: null, avatars: {} };

    const astra = createDefaultAvatar("astra");
    saveLocalAvatar(astra, "#32");
    const keyframe = { ...none, self_id: "#32" };
    // The player reset the look on another device, while this browser still held a copy.
    store.observeAvatarPanel(keyframe);
    expect(store.selfAvatar.archetype).toBe("trooper_f");
    expect(loadLocalAvatar("#32").archetype).toBe("trooper_f");

    // A room view brings a keyframe while the player edits.
    store.previewSelfAvatar(createDefaultAvatar("celeste"));
    store.observeAvatarPanel(keyframe);
    expect(store.selfAvatar.archetype).toBe("celeste");
    store.observeAvatarPanel({ ...keyframe, self_avatar: encodeAvatarSpec(astra) });
    expect(store.selfAvatar.archetype).toBe("celeste");
    store.discardAvatarEdits();
    expect(store.selfAvatar.archetype).toBe("astra");

    // The server's own reset clears it.
    store.observeAvatarPanel({ schema_version: 1, self_id: "#32", updates: { "#32": null } });
    expect(store.selfAvatar.archetype).toBe("trooper_f");
    expect(sent).toEqual([]);
  });

  it("renders TacsimAvatarModal with Astra/Celeste options and syncs edits via +avatar/set", async () => {
    const sent: string[] = [];
    const store = new TacsimPortStore({
      hasPanel: () => true,
      subscribePanel: () => true,
      sendCommand: (line) => sent.push(line),
      selfCharacterId: () => "#10",
    });
    const fakeApp = { tacsim: store } as unknown as GameApp;
    const onClose = vi.fn();

    render(TacsimAvatarModal, { props: { app: fakeApp, onClose } });

    // Select Astra archetype, cycle hair, then Save & Sync
    await fireEvent.click(screen.getByRole("button", { name: "Astra" }));
    expect(store.selfAvatar.archetype).toBe("astra");

    await fireEvent.click(screen.getByRole("button", { name: "Next hairstyle" }));
    expect(store.selfAvatar.hair).toBe(1);

    await fireEvent.click(screen.getByRole("button", { name: "Save & Sync Look" }));
    expect(sent.length).toBe(1);
    expect(sent[0]).toMatch(/^\+avatar\/set v1:a=astra;.*;h=1;/);

    // B-342: the look is synced when the feed says so, not when the button is pressed.
    expect(screen.queryByText("Synced with server")).toBeNull();
    store.observeAvatarPanel({ schema_version: 1, updates: { "#10": sent[0]!.slice("+avatar/set ".length) } });
    await screen.findByText("Synced with server");

    // Switch to Celeste
    await fireEvent.click(screen.getByRole("button", { name: "Celeste" }));
    expect(store.selfAvatar.archetype).toBe("celeste");
  });
});
