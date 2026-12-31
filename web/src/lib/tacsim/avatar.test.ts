// @vitest-environment jsdom
import { fireEvent, render, screen } from "@testing-library/svelte";
import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import * as THREE from "three";
import { describe, expect, it, vi } from "vitest";
import SheetPanel from "../../components/SheetPanel.svelte";
import TacsimAvatarModal from "../../components/TacsimAvatarModal.svelte";
import type { GameApp } from "../game.svelte";
import { TacsimPortStore } from "../stores/tacsim.svelte";
import {
  ACCENT_SWATCHES,
  AVATAR_ARCHETYPES,
  AVATAR_GEAR,
  avatarBangsShow,
  createDefaultAvatar,
  encodeAvatarSpec,
  EYE_HEX_PALETTE,
  EYE_NAMES,
  gearToggleLabel,
  HAIR_SWATCHES,
  loadLocalAvatar,
  maxBangsForArchetype,
  maxFaceForArchetype,
  maxHairForArchetype,
  OUTFIT_BASE_HEX,
  OUTFIT_NAMES,
  parseAvatarSpec,
  PRIMARY_SWATCHES,
  resolveAvatarEyeHex,
  resolveAvatarHairHex,
  resolveAvatarHairTipHex,
  resolveAvatarSkinHex,
  resolveAvatarSuitHex,
  resolveAvatarTrimHex,
  saveLocalAvatar,
  switchAvatarArchetype,
  type AvatarArchetype,
} from "./avatar";
import { createArticulatedSuitRig } from "./stage3d";

interface Named {
  name: string;
  hex: string | null;
}
interface Picture {
  suit: string;
  trim: string;
  hair: string;
  tips: string;
  skin: string;
  eyes: string;
  bangs: boolean;
  gear: string[];
}
/** The one sample of looks. The server's test, the terminal's and Unity's read the same file. */
const LOOKS = JSON.parse(readFileSync(resolve(__dirname, "../fixtures/looks.json"), "utf8")) as {
  bodies: { id: AvatarArchetype; max_face: number; max_hair: number; max_bangs: number; tips: boolean; first_hair: number; first_gear: number; gear: Record<string, string> }[];
  hair: Named[];
  eyes: Named[];
  outfits: Named[];
  suit_colors: Named[];
  trim_colors: Named[];
  looks: { typed: string; saved: string; line: string; picture: Picture }[];
  refused: string[];
};
const hex6 = (color: number): string => color.toString(16).padStart(6, "0");

describe("the sample of looks (CL.14a)", () => {
  it("offers the bodies, the limits, the gear and the colors of the sample, and no other", () => {
    expect(AVATAR_ARCHETYPES.map((a) => a.id)).toEqual(LOOKS.bodies.map((b) => b.id));
    for (const body of LOOKS.bodies) {
      const first = createDefaultAvatar(body.id);
      expect([maxFaceForArchetype(body.id), maxHairForArchetype(body.id), maxBangsForArchetype(body.id)]).toEqual([body.max_face, body.max_hair, body.max_bangs]);
      expect([first.hair, first.gear]).toEqual([body.first_hair, body.first_gear]);
      const gear = Object.values(AVATAR_GEAR).flatMap((bit) => {
        const label = gearToggleLabel(body.id, bit);
        return label ? [[String(bit), label]] : [];
      });
      expect(Object.fromEntries(gear)).toEqual(body.gear);
    }
    const named = (rows: Named[]) => rows.map(({ name, hex }) => ({ name, hex }));
    expect(HAIR_SWATCHES).toEqual(named(LOOKS.hair));
    expect(EYE_NAMES.map((name, i) => ({ name, hex: EYE_HEX_PALETTE[i] }))).toEqual(named(LOOKS.eyes));
    expect(OUTFIT_NAMES.map((name, i) => ({ name, hex: OUTFIT_BASE_HEX[i] ?? null }))).toEqual(named(LOOKS.outfits));
    expect(PRIMARY_SWATCHES).toEqual(named(LOOKS.suit_colors));
    expect(ACCENT_SWATCHES).toEqual(named(LOOKS.trim_colors));
  });

  it("reads, saves and draws each look of the sample, and refuses what the server refuses", () => {
    for (const look of LOOKS.looks) {
      const profile = parseAvatarSpec(look.typed);
      expect(profile, look.typed).not.toBeNull();
      if (!profile) continue;
      expect(encodeAvatarSpec(profile)).toBe(look.saved);
      const picture: Picture = {
        suit: hex6(resolveAvatarSuitHex(profile)),
        trim: hex6(resolveAvatarTrimHex(profile)),
        hair: hex6(resolveAvatarHairHex(profile)),
        tips: hex6(resolveAvatarHairTipHex(profile)),
        skin: hex6(resolveAvatarSkinHex(profile)),
        eyes: hex6(resolveAvatarEyeHex(profile)),
        bangs: avatarBangsShow(profile),
        gear: Object.values(AVATAR_GEAR).flatMap((bit) => ((profile.gear & bit) !== 0 ? [gearToggleLabel(profile.archetype, bit) ?? "?"] : [])),
      };
      expect(picture, look.typed).toEqual(look.picture);
    }
    for (const typed of LOOKS.refused) expect(parseAvatarSpec(typed), typed).toBeNull();
  });

  // What the line tells of a head is what one sees of it: rays from the front and from above say what
  // is there first.
  it("shows of each head in 3D what the game's line tells of it", () => {
    for (const { typed, line } of LOOKS.looks) {
      const { root } = createArticulatedSuitRig(0, 0, parseAvatarSpec(typed));
      root.updateMatrixWorld(true);
      const head = root.getObjectByName("avatar_head_skin") ?? root.getObjectByName("avatar_helmet");
      const at = head!.getWorldPosition(new THREE.Vector3());
      const first = (from: THREE.Vector3): string => {
        const ray = new THREE.Raycaster(from, new THREE.Vector3().copy(at).sub(from).setX(0).normalize());
        return ray.intersectObject(root, true)[0]?.object.name ?? "nothing";
      };
      const eyes = first(new THREE.Vector3(at.x + 0.048, at.y + 0.01, at.z + 2));
      const face = first(new THREE.Vector3(at.x, at.y, at.z + 2));
      const top = first(new THREE.Vector3(at.x, at.y + 2, at.z));
      expect(eyes === "avatar_eye", `${typed}: ${eyes}`).toBe(line.includes(" eyes"));
      expect(face === "avatar_head_skin", `${typed}: ${face}`).toBe(line.includes(" eyes"));
      expect(top === "avatar_hair_crown", `${typed}: ${top}`).toBe(line.includes(" hair"));
      expect(top === "avatar_hood", typed).toBe(line.includes("hood"));
      expect(top === "avatar_helmet", typed).toBe(line.includes("helmet"));
      expect(root.getObjectByName("avatar_mask") !== undefined, typed).toBe(line.includes("a mask"));
      expect(root.getObjectByName("avatar_hair_ponytail") !== undefined, typed).toBe(line.includes("ponytail"));
      expect(root.getObjectByName("avatar_hair_bangs") !== undefined, typed).toBe(line.includes("bangs"));
    }
  });

  it("shows each small piece that the game's line names, and no other, in 3D and in the preview", () => {
    const store = new TacsimPortStore({ hasPanel: () => true, subscribePanel: () => true, sendCommand: () => {}, selfCharacterId: () => "#10" });
    const app = { tacsim: store } as unknown as GameApp;
    for (const { typed, line } of LOOKS.looks) {
      const look = parseAvatarSpec(typed)!;
      const { root } = createArticulatedSuitRig(0, 0, look);
      root.updateMatrixWorld(true);
      store.selfAvatar = look;
      const { container, unmount } = render(TacsimAvatarModal, { props: { app, onClose: vi.fn() } });
      for (const [words, mesh, shape] of [
        ["belts", "avatar_belts", ".av-belts"],
        ["bracers", "avatar_bracer", ".av-bracer"],
        ["earrings", "avatar_earring", ".av-earring"],
        ["a head ornament", "avatar_head_accessory", ".av-ornament"],
      ] as const) {
        const named = line.includes(words);
        const piece = root.getObjectByName(mesh);
        expect(piece !== undefined, `${typed}: ${words}`).toBe(named);
        expect(container.querySelector(shape) !== null, `${typed}: ${words}`).toBe(named);
        if (!piece) continue;
        // Nothing is before it, for who stands in front.
        const at = piece.getWorldPosition(new THREE.Vector3());
        const ray = new THREE.Raycaster(new THREE.Vector3(at.x, at.y, at.z + 2), new THREE.Vector3(0, 0, -1));
        expect(ray.intersectObject(root, true)[0]?.object.name, typed).toBe(mesh);
      }
      unmount();
    }
  });

  it("offers a color for the tips where the body's hair can have one, and nowhere else", () => {
    const store = new TacsimPortStore({ hasPanel: () => true, subscribePanel: () => true, sendCommand: () => {}, selfCharacterId: () => "#10" });
    const app = { tacsim: store } as unknown as GameApp;
    for (const body of LOOKS.bodies) {
      store.selfAvatar = createDefaultAvatar(body.id);
      const { unmount } = render(TacsimAvatarModal, { props: { app, onClose: vi.fn() } });
      expect(screen.queryAllByRole("button", { name: /^Hair tip / }).length, body.id).toBe(body.tips ? HAIR_SWATCHES.length : 0);
      unmount();
    }
  });

  it("shows both parts of what people read, in the window and on the sheet, and saves only the player's own", async () => {
    const sent: string[] = [];
    const store = new TacsimPortStore({
      hasPanel: () => true,
      subscribePanel: () => true,
      sendCommand: (line) => sent.push(line),
      selfCharacterId: () => "#10",
    });
    const app = { tacsim: store, sheet: { loaded: true, schema: { sections: [] }, data: {} } } as unknown as GameApp;
    const sheet = render(SheetPanel, { props: { app } });
    // Nothing is said of a part before the server has sent it.
    expect(screen.queryByText(/What people read/)).toBeNull();

    const { saved, line } = LOOKS.looks[0]!;
    const frame = { schema_version: 1, self_id: "#10", self_avatar: saved, avatars: {} };
    store.observeAvatarPanel({ ...frame, self_line: line, self_description: null });
    await screen.findByText(line);
    screen.getByText("You have written none.");
    // A change brings one part and leaves the other.
    store.observeAvatarPanel({ schema_version: 1, self_description: "A scar." });
    await screen.findByText("A scar.");
    screen.getByText(line);
    sheet.unmount();

    render(TacsimAvatarModal, { props: { app, onClose: vi.fn() } });
    screen.getByText(line);
    const box = screen.getByRole<HTMLTextAreaElement>("textbox", { name: "Below it, your own description" });
    expect(box.value).toBe("A scar.");
    const save = screen.getByRole<HTMLButtonElement>("button", { name: "Save description" });
    expect(save.disabled).toBe(true);
    await fireEvent.input(box, { target: { value: " Two scars.\n\nA limp. " } });
    await fireEvent.click(save);
    expect(sent).toEqual(["@desc me=Two scars. A limp."]);
    // It is saved when the server says so.
    screen.getByText("Not saved yet");
    store.observeAvatarPanel({ schema_version: 1, self_description: "Two scars. A limp." });
    await vi.waitFor(() => expect(screen.queryByText("Not saved yet")).toBeNull());

    // The next character on this connection starts with neither part.
    store.observeAvatarPanel({ schema_version: 1, updates: { "#10": null }, self_line: null });
    await screen.findByText("None, as you have no saved look.");
    store.observeAvatarPanel({ ...frame, self_id: "#11" });
    expect(store.lookParts).toBeNull();
  });
});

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
