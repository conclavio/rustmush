// Three.js 3D Station & Ship Interior Renderer (`web/src/lib/tacsim/stage3d.ts`).
// Builds multi-deck stations (`ceres_freeport`, `stickney_yards`, `aitken_highport`,
// `ooc_area`) and walkable 3-deck ship interiors (`dray`, `dray_p`, `corvette`)
// with procedural PBR + normal maps, persistent actor pooling, and 1-in-flight BFS sync.

import * as THREE from "three";
import { isTextField } from "../keys";
import { GUIDED_TOUR_KEYS, guidedStepNumber, recoverRigCommand } from "../stores/quests.svelte";
import { tacsimAudio } from "./audio";
import {
  AVATAR_GEAR,
  avatarAccessories,
  avatarBangsShow,
  avatarHairShape,
  avatarHeadCover,
  encodeAvatarSpec,
  resolveAvatarAccentHex,
  resolveAvatarEyeHex,
  resolveAvatarHairHex,
  resolveAvatarHairTipHex,
  resolveAvatarSkinHex,
  resolveAvatarSuitHex,
  resolveAvatarTrimHex,
  type AvatarProfile,
} from "./avatar";
import { classifyFlipBurnPhase, type FlightPhase, type OrbitalFlipBurnPhase } from "./trade";
import { sealedLock } from "./pad";
import { portRef } from "./reference";
import {
  AMBER_RIG_RAMP,
  BLUE_TEAM_RAMP,
  createAsyncMupkUnitGroup,
  RED_TEAM_RAMP,
} from "./mupk-mesh";
import {
  areRoomsConnectedWithinHops,
  atlasToWorldPos,
  BRIDGE_STAIRWELL_XZ,
  computeDoorwaysAndStairs,
  computeInterFloorStairPlacement,
  computePackGeometrySignature,
  computeRightHandedMoveDelta,
  computeShipTemplateSignature,
  findShipExitPath,
  findStationExitPath,
  getDefaultSpawnRoomEntry,
  getFloorElevationY,
  getFloorHeight,
  getPackBoundsCenter2D,
  HOLD_STAIRWELL_XZ,
  resolveCompartmentDef,
  RoomBoundNavWalker,
  tryFindContainingCompartment,
  tryFindContainingRoomWithHysteresis,
  windowsOfRoom,
  worldToAtlas2D,
  type AtlasExitDef,
  type AtlasNeighborhoodPack,
  type AtlasRoomDef,
  type DecodedRoomAmbient,
  type DockedHullSummary,
  type HorizontalDoorDef,
  type RectXZ,
  type RoomWindow,
  type ShipCompartmentDef,
  type ShipUnitTemplate,
  type VerticalDoorDef,
  type VisibleRoomActor,
  normalizePortVenueTarget,
} from "./spatial";
import { roomDesks } from "./shops";

const LEAVE_SUBTITLE = "Step out into the Berth Gallery (+ship/leave)";

export type InteractableKind3D =
  | "desk"
  | "npc"
  | "plaque"
  | "airlock_board"
  | "airlock_leave"
  | "helm_seat"
  | "sim_pod"
  | "vehicle_rig";

export interface StageQuestMarker {
  npcId: string;
  npcName?: string;
  marker: "turn_in" | "available" | "in_progress" | "recover" | "passenger" | "crew_hire";
  symbol: "!" | "?" | "$" | "#";
  questKey?: string;
  questTitle?: string;
  /** Brings home the rig that a `recover` marker waits for. */
  recoverCommand?: string;
}

export function questMarkerPriority(marker: StageQuestMarker["marker"]): number {
  if (marker === "turn_in" || marker === "recover") return 0;
  if (marker === "available") return 1;
  if (marker === "in_progress") return 2;
  if (marker === "passenger") return 3;
  return 4;
}

export function formatActorInteractPrompt(
  name: string,
  isNpc: boolean,
  shortDesc: string,
  questMarker: StageQuestMarker | null,
  extraQuestCount = 0,
): { title: string; subtitle: string } {
  const moreSuffix = extraQuestCount > 0 ? ` (+${extraQuestCount} more)` : "";
  if (questMarker) {
    const stepNo = questMarker.questKey ? guidedStepNumber(questMarker.questKey) : null;
    const stepSuffix = stepNo !== null ? ` [Step ${stepNo}/${GUIDED_TOUR_KEYS.length}]` : "";
    if (questMarker.marker === "recover") {
      const recover = questMarker.recoverCommand ?? recoverRigCommand(null);
      return {
        title: `[!] ${name} — Recover Rig First${stepSuffix}`,
        subtitle:
          (questMarker.questTitle
            ? `Recover rig (${recover}) before turning in: ${questMarker.questTitle}`
            : `Recover rig (${recover}) before turn-in`) + moreSuffix,
      };
    }
    if (questMarker.marker === "turn_in") {
      return {
        title: `[?] ${name} — Turn In Quest${stepSuffix}`,
        subtitle:
          (questMarker.questTitle
            ? `Complete: ${questMarker.questTitle}`
            : "Ready to turn in quest") + moreSuffix,
      };
    }
    if (questMarker.marker === "available") {
      return {
        title: `[!] ${name} — Quest Available${stepSuffix}`,
        subtitle:
          (questMarker.questTitle
            ? `Offer: ${questMarker.questTitle}`
            : "Optional quest available") + moreSuffix,
      };
    }
    if (questMarker.marker === "passenger") {
      return {
        title: `[$] ${name} — Seeking Passage`,
        subtitle: questMarker.questTitle || "Wants to pay for passage — talk to negotiate",
      };
    }
    if (questMarker.marker === "crew_hire") {
      return {
        title: `[#] ${name} — Crew for Hire`,
        subtitle: questMarker.questTitle || "Available for crew hire (+sortie/crew)",
      };
    }
    return {
      title: `[?] Talk to ${name}${stepSuffix}`,
      subtitle:
        (questMarker.questTitle
          ? `Active quest: ${questMarker.questTitle}`
          : shortDesc || "Speak with station cast") + moreSuffix,
    };
  }
  return {
    title: isNpc ? `Talk to ${name}` : `Greet ${name}`,
    subtitle: isNpc ? shortDesc || "Speak with station cast" : "Greet pilot",
  };
}

export interface WorldInteractable3D {
  id: string;
  kind: InteractableKind3D;
  title: string;
  subtitle: string;
  actionOrKey: string;
  detailBody?: string;
  npcMeta?: {
    id: string;
    name: string;
    bio: string;
    isNpc: boolean;
    questMarker?: StageQuestMarker;
  };
  worldPos: THREE.Vector3;
  maxDistance: number;
  meshTargets: THREE.Object3D[];
}

/**
 * Compute a safe walkable spawn offset relative to `shipOrigin` for any ship compartment.
 * On the Bridge, places the player cleanly in the aft port walkway aisle clear of the
 * central holotank pedestal (`X ∈ [-0.85, +0.85], Z ∈ [cz - 0.45, cz + 1.25]`) and helm couch.
 */
export function computeShipCompartmentSpawnOffset(comp: ShipCompartmentDef): {
  x: number;
  y: number;
  z: number;
} {
  const floorY = comp.localCenter.y - comp.localSize.y * 0.5;
  if (comp.id === "bridge") {
    const safeX = -Math.min(1.65, Math.max(1.25, comp.localSize.x * 0.5 - 0.95));
    const safeZ = comp.localCenter.z - Math.min(2.15, Math.max(1.35, comp.localSize.z * 0.32));
    return { x: comp.localCenter.x + safeX, y: floorY, z: safeZ };
  }
  return { x: comp.localCenter.x, y: floorY, z: comp.localCenter.z };
}

export interface Stage3DCallbacks {
  onSendCommand: (cmd: string) => void;
  onInteractableTriggered: (wi: WorldInteractable3D) => void;
  onFocusedPromptChanged: (prompt: { title: string; subtitle: string } | null) => void;
  onPhysicalLocationChanged: (locKey: string | null) => void;
  isUiBlockingInput: () => boolean;
  /** Optional renderer factory seam for testing WebGL success/failure paths. */
  createRenderer?: (canvas: HTMLCanvasElement) => Pick<
    THREE.WebGLRenderer,
    "setPixelRatio" | "setSize" | "render" | "dispose" | "toneMapping" | "toneMappingExposure"
  >;
}

export interface ArticulatedSuitRig {
  root: THREE.Group;
  hips: THREE.Group;
  torso: THREE.Group;
  head: THREE.Group;
  leftLeg: THREE.Group;
  leftKnee: THREE.Group;
  rightLeg: THREE.Group;
  rightKnee: THREE.Group;
  leftArm: THREE.Group;
  leftElbow: THREE.Group;
  rightArm: THREE.Group;
  rightElbow: THREE.Group;
  hipsRestY: number;
}

export type AvatarEmoteKind = "none" | "wave" | "talk" | "interact" | "salute" | "think" | "handoff";
export type AvatarIdleFidgetKind = "none" | "scan" | "wrist_slate" | "weight_shift";

/** Wave 198: Infers a procedural upper-body avatar gesture from a player chat/pose/terminal command. */
export function inferAvatarEmoteFromCommand(cmd: string): AvatarEmoteKind {
  const t = cmd.trim();
  if (!t) return "none";
  const lower = t.toLowerCase();
  if (lower.startsWith("say ") || t.startsWith('"')) {
    if (
      lower.includes("hello") ||
      lower.includes(" hi") ||
      lower.includes('"hi') ||
      lower.includes("hey") ||
      lower.includes("wave") ||
      lower.includes("o7")
    ) {
      return "wave";
    }
    return "talk";
  }
  if (lower.startsWith("pose ") || t.startsWith(":") || t.startsWith(";")) {
    if (lower.includes("salut") || lower.includes("o7")) return "salute";
    if (lower.includes("wav") || lower.includes("greets") || lower.includes("beckon")) return "wave";
    if (lower.includes("nod") || lower.includes("talk") || lower.includes("speak") || lower.includes("point")) {
      return "talk";
    }
    return "interact";
  }
  if (
    lower.startsWith("+market/") ||
    lower.startsWith("+coop/") ||
    lower.startsWith("+ship/") ||
    lower.startsWith("sim ")
  ) {
    return "interact";
  }
  return "none";
}

export interface FluidLocomotionState {
  walkPhase: number;
  idlePhase: number;
  locoBlend: number;
  sprintBlend: number;
  turnRateRadPerSec: number;
  forwardAccelMps2: number;
  headLookYawRad?: number;
  /** Wave 206: Vertical attention pitch toward focused target in radians. */
  headLookPitchRad?: number;
  seated?: boolean;
  seatedConsolePhase?: number;
  emote?: AvatarEmoteKind;
  emoteBlend?: number;
  emotePhase?: number;
  /** Wave 202: Smoothed stair incline grade in [-1 (descending), +1 (climbing)]. */
  stairGradeBlend?: number;
  /** Wave 206: Knee-compression absorption recoil in [0, 1] from landings or sprint braking. */
  landingRecoilBlend?: number;
  /** Wave 206: Contextual living idle fidget layered softly when standing still. */
  idleFidget?: AvatarIdleFidgetKind;
  idleFidgetBlend?: number;
  idleFidgetPhase?: number;
}

/** Smooth shortest-arc angular interpolation in radians (prevents 180-degree snap turns). */
export function lerpAngleShortestRad(current: number, target: number, alpha: number): number {
  let delta = (target - current) % (Math.PI * 2);
  if (delta > Math.PI) delta -= Math.PI * 2;
  if (delta < -Math.PI) delta += Math.PI * 2;
  return current + delta * Math.max(0, Math.min(1, alpha));
}

/**
 * Builds a 2-segment articulated flight-suit rig (`hips -> torso -> head`, thigh -> knee/boot,
 * upper-arm -> elbow/glove) so player & NPC locomotion bends fluidly across every joint.
 */
export function createArticulatedSuitRig(
  suitHex: number,
  visorHex: number,
  avatar?: AvatarProfile | null,
): ArticulatedSuitRig {
  const effectiveSuitHex = avatar ? resolveAvatarSuitHex(avatar) : suitHex;
  const effectiveVisorHex = avatar ? resolveAvatarAccentHex(avatar) : visorHex;
  const headCover = avatar ? avatarHeadCover(avatar) : "helmet";
  const visorOn = avatar ? (avatar.gear & AVATAR_GEAR.Visor) !== 0 : true;
  const backpackOn = avatar ? (avatar.gear & AVATAR_GEAR.Backpack) !== 0 : true;
  const outerLayerOn = avatar ? (avatar.gear & AVATAR_GEAR.OuterLayer) !== 0 : false;
  const accessories = avatar ? avatarAccessories(avatar) : [];
  const weathered = avatar ? (avatar.gear & AVATAR_GEAR.Weathered) !== 0 : false;
  const sleekFrame =
    avatar?.archetype === "astra" ||
    avatar?.archetype === "celeste" ||
    avatar?.archetype === "trooper_f" ||
    avatar?.archetype === "cyber_f";

  const root = new THREE.Group();
  const suitMat = new THREE.MeshStandardMaterial({
    color: effectiveSuitHex,
    emissive: effectiveSuitHex,
    emissiveIntensity: weathered ? 0.04 : 0.14,
    roughness: weathered ? 0.95 : 0.42,
    metalness: 0.32,
  });
  const trimMat = new THREE.MeshStandardMaterial({
    color: avatar ? resolveAvatarTrimHex(avatar) : 0xb6cadc,
    roughness: 0.38,
    metalness: 0.55,
  });
  const darkMat = new THREE.MeshStandardMaterial({ color: 0x242c38, roughness: 0.55, metalness: 0.45 });
  const visorMat = new THREE.MeshStandardMaterial({
    color: effectiveVisorHex,
    emissive: effectiveVisorHex,
    emissiveIntensity: 1.8,
    roughness: 0.18,
  });

  // Subtle grounded locator ring
  const footRing = new THREE.Mesh(
    new THREE.RingGeometry(0.24, 0.34, 18),
    new THREE.MeshBasicMaterial({ color: effectiveVisorHex, transparent: true, opacity: 0.28, side: THREE.DoubleSide }),
  );
  footRing.rotation.x = -Math.PI * 0.5;
  footRing.position.set(0, 0.02, 0);
  root.add(footRing);

  const hipsRestY = 0.86;
  const hips = new THREE.Group();
  hips.position.set(0, hipsRestY, 0);
  root.add(hips);

  const pelvisMesh = new THREE.Mesh(new THREE.BoxGeometry(sleekFrame ? 0.32 : 0.36, 0.14, 0.22), darkMat);
  pelvisMesh.position.set(0, 0.03, 0);
  hips.add(pelvisMesh);

  const torso = new THREE.Group();
  torso.position.set(0, 0.08, 0);
  hips.add(torso);

  const torsoW = sleekFrame ? 0.38 : 0.46;
  const torsoMesh = new THREE.Mesh(new THREE.BoxGeometry(torsoW, 0.52, sleekFrame ? 0.24 : 0.28), suitMat);
  torsoMesh.position.set(0, 0.26, 0);
  torso.add(torsoMesh);

  const chestPlate = new THREE.Mesh(new THREE.BoxGeometry(torsoW * 0.78, 0.24, sleekFrame ? 0.27 : 0.31), trimMat);
  chestPlate.position.set(0, 0.33, 0.01);
  torso.add(chestPlate);

  const pauldronX = sleekFrame ? 0.24 : 0.29;
  const leftPauldron = new THREE.Mesh(new THREE.BoxGeometry(sleekFrame ? 0.12 : 0.16, 0.13, 0.22), trimMat);
  leftPauldron.position.set(-pauldronX, 0.49, 0);
  torso.add(leftPauldron);
  const rightPauldron = new THREE.Mesh(new THREE.BoxGeometry(sleekFrame ? 0.12 : 0.16, 0.13, 0.22), trimMat);
  rightPauldron.position.set(pauldronX, 0.49, 0);
  torso.add(rightPauldron);

  if (accessories.includes("belts")) {
    const belts = new THREE.Mesh(new THREE.BoxGeometry(torsoW + 0.02, 0.07, sleekFrame ? 0.27 : 0.31), trimMat);
    belts.name = "avatar_belts";
    belts.position.set(0, 0.04, 0);
    torso.add(belts);
  }

  if (backpackOn) {
    const pack = new THREE.Mesh(new THREE.BoxGeometry(0.30, 0.36, 0.14), darkMat);
    pack.name = "avatar_backpack";
    pack.position.set(0, 0.27, -0.18);
    torso.add(pack);
  }

  if (avatar && outerLayerOn) {
    const outerMat = new THREE.MeshStandardMaterial({
      color: avatar.archetype === "astra" ? effectiveVisorHex : darkMat.color.getHex(),
      roughness: 0.45,
      metalness: 0.25,
    });
    if (avatar.archetype === "astra") {
      // Flowing scarf collar around shoulders
      const scarf = new THREE.Mesh(new THREE.BoxGeometry(0.42, 0.11, 0.28), outerMat);
      scarf.name = "avatar_outer_layer";
      scarf.position.set(0, 0.51, 0);
      torso.add(scarf);
    } else if (avatar.archetype === "celeste") {
      // Draped over-cloak mantle
      const cloak = new THREE.Mesh(new THREE.BoxGeometry(0.44, 0.48, 0.07), outerMat);
      cloak.name = "avatar_outer_layer";
      cloak.position.set(0, 0.24, -0.16);
      torso.add(cloak);
    } else {
      // Cyberpunk Street Fighter high-collar jacket shell
      const collar = new THREE.Mesh(new THREE.BoxGeometry(torsoW + 0.05, 0.14, 0.30), outerMat);
      collar.name = "avatar_outer_layer";
      collar.position.set(0, 0.50, -0.02);
      torso.add(collar);
    }
  }

  const head = new THREE.Group();
  head.position.set(0, 0.56, 0);
  torso.add(head);

  // The top of the head: hair, or a hood. It is tilted back, so that the face shows under its edge.
  const crownOver = (radius: number, mat: THREE.Material, name: string): void => {
    const crown = new THREE.Mesh(new THREE.SphereGeometry(radius, 14, 10, 0, Math.PI * 2, 0, Math.PI * 0.62), mat);
    crown.name = name;
    crown.position.set(0, 0.135, -0.008);
    crown.rotation.x = -0.75;
    head.add(crown);
  };

  if (!avatar || headCover === "helmet") {
    const headMesh = new THREE.Mesh(new THREE.SphereGeometry(0.16, 16, 12), suitMat);
    headMesh.name = "avatar_helmet";
    headMesh.position.set(0, 0.12, 0);
    head.add(headMesh);

    if (visorOn) {
      const visor = new THREE.Mesh(new THREE.BoxGeometry(0.22, 0.09, 0.11), visorMat);
      visor.name = "avatar_visor";
      visor.position.set(0, 0.13, 0.11);
      head.add(visor);
    }
  } else {
    // Customized face, eyes, and stylized 3D hair silhouette, under a mask or a hood if one is worn
    const circuits = avatar.archetype === "astra" && avatar.face === 1;
    const skinMat = new THREE.MeshStandardMaterial({
      color: resolveAvatarSkinHex(avatar),
      emissive: circuits ? effectiveVisorHex : 0,
      emissiveIntensity: circuits ? 0.35 : 0,
      roughness: 0.52,
      metalness: 0.04,
    });
    const eyeMat = new THREE.MeshStandardMaterial({
      color: resolveAvatarEyeHex(avatar),
      emissive: resolveAvatarEyeHex(avatar),
      emissiveIntensity: 0.45,
      roughness: 0.2,
    });
    const hairMat = new THREE.MeshStandardMaterial({
      color: resolveAvatarHairHex(avatar),
      roughness: 0.62,
      metalness: 0.08,
    });
    const hairTipMat = new THREE.MeshStandardMaterial({
      color: resolveAvatarHairTipHex(avatar),
      roughness: 0.58,
      metalness: 0.08,
    });

    const faceSphere = new THREE.Mesh(new THREE.SphereGeometry(0.145, 16, 12), skinMat);
    faceSphere.name = "avatar_head_skin";
    faceSphere.position.set(0, 0.12, 0);
    head.add(faceSphere);

    if (headCover === "mask") {
      const mask = new THREE.Mesh(new THREE.BoxGeometry(0.21, 0.17, 0.09), darkMat);
      mask.name = "avatar_mask";
      mask.position.set(0, 0.1, 0.115);
      head.add(mask);
      if (visorOn) {
        const glass = new THREE.Mesh(new THREE.BoxGeometry(0.18, 0.05, 0.02), visorMat);
        glass.name = "avatar_visor";
        glass.position.set(0, 0.13, 0.165);
        head.add(glass);
      }
    } else {
      for (const x of [-0.048, 0.048]) {
        const eye = new THREE.Mesh(new THREE.BoxGeometry(0.036, 0.022, 0.02), eyeMat);
        eye.name = "avatar_eye";
        eye.position.set(x, 0.13, 0.142);
        head.add(eye);
      }
    }

    if (headCover === "hood") crownOver(0.17, suitMat, "avatar_hood");
    else crownOver(0.156, hairMat, "avatar_hair_crown");

    const hairShape = headCover === "hood" ? "short" : avatarHairShape(avatar);
    if (hairShape === "ponytail") {
      const tail = new THREE.Mesh(new THREE.ConeGeometry(0.065, 0.34, 8), hairTipMat);
      tail.name = "avatar_hair_ponytail";
      tail.position.set(0, 0.07, -0.18);
      tail.rotation.x = 0.45;
      head.add(tail);
    } else if (hairShape !== "short") {
      const lengthY = hairShape === "long" ? 0.38 : 0.24;
      const backHair = new THREE.Mesh(new THREE.BoxGeometry(0.24, lengthY, 0.10), hairTipMat);
      backHair.name = "avatar_hair_back";
      backHair.position.set(0, 0.10 - lengthY * 0.45, -0.11);
      head.add(backHair);
    }

    if (avatarBangsShow(avatar)) {
      const bangs = new THREE.Mesh(new THREE.BoxGeometry(0.19, 0.06, 0.06), hairTipMat);
      bangs.name = "avatar_hair_bangs";
      bangs.position.set(0, 0.19, 0.125);
      head.add(bangs);
    }

    if (accessories.includes("earrings")) {
      for (const x of [-0.15, 0.15]) {
        const earring = new THREE.Mesh(new THREE.SphereGeometry(0.02, 8, 6), trimMat);
        earring.name = "avatar_earring";
        earring.position.set(x, 0.05, 0.03);
        head.add(earring);
      }
    }

    if (accessories.includes("head ornament")) {
      const ornament = new THREE.Mesh(new THREE.BoxGeometry(0.22, 0.04, 0.04), visorMat);
      ornament.name = "avatar_head_accessory";
      ornament.position.set(0, 0.26, 0.09);
      head.add(ornament);
    }
  }

  const makeTwoSegmentLeg = (hx: number): { hip: THREE.Group; knee: THREE.Group } => {
    const hip = new THREE.Group();
    hip.position.set(hx, -0.02, 0);
    const thigh = new THREE.Mesh(new THREE.BoxGeometry(0.15, 0.43, 0.16), darkMat);
    thigh.position.set(0, -0.215, 0);
    hip.add(thigh);

    const knee = new THREE.Group();
    knee.position.set(0, -0.43, 0);
    const shin = new THREE.Mesh(new THREE.BoxGeometry(0.13, 0.38, 0.14), suitMat);
    shin.position.set(0, -0.19, 0);
    knee.add(shin);
    const boot = new THREE.Mesh(new THREE.BoxGeometry(0.14, 0.09, 0.22), darkMat);
    boot.position.set(0, -0.37, 0.04);
    knee.add(boot);

    hip.add(knee);
    hips.add(hip);
    return { hip, knee };
  };

  const makeTwoSegmentArm = (sx: number): { shoulder: THREE.Group; elbow: THREE.Group } => {
    const shoulder = new THREE.Group();
    shoulder.position.set(sx, 0.46, 0);
    const upper = new THREE.Mesh(new THREE.BoxGeometry(0.12, 0.31, 0.12), suitMat);
    upper.position.set(0, -0.155, 0);
    shoulder.add(upper);

    const elbow = new THREE.Group();
    elbow.position.set(0, -0.31, 0);
    const forearm = new THREE.Mesh(new THREE.BoxGeometry(0.105, 0.29, 0.105), darkMat);
    forearm.position.set(0, -0.145, 0);
    elbow.add(forearm);
    if (accessories.includes("bracers")) {
      const bracer = new THREE.Mesh(new THREE.BoxGeometry(0.125, 0.13, 0.125), trimMat);
      bracer.name = "avatar_bracer";
      bracer.position.set(0, -0.19, 0);
      elbow.add(bracer);
    }

    shoulder.add(elbow);
    torso.add(shoulder);
    return { shoulder, elbow };
  };

  const lLeg = makeTwoSegmentLeg(-0.12);
  const rLeg = makeTwoSegmentLeg(0.12);
  const lArm = makeTwoSegmentArm(-0.30);
  const rArm = makeTwoSegmentArm(0.30);

  return {
    root,
    hips,
    torso,
    head,
    leftLeg: lLeg.hip,
    leftKnee: lLeg.knee,
    rightLeg: rLeg.hip,
    rightKnee: rLeg.knee,
    leftArm: lArm.shoulder,
    leftElbow: lArm.elbow,
    rightArm: rArm.shoulder,
    rightElbow: rArm.elbow,
    hipsRestY,
  };
}

/**
 * Wave 193: Applies fluid biomechanical locomotion & idle breathing across every articulated joint
 * (double-frequency pelvis bob + lateral weight shift + pelvic yaw/roll + opposing chest counter-twist
 * + knee swing flexion + phase-lagged elbow pendulum + turn banking + head counter-stabilization).
 */
export function applyFluidLocomotionPose(rig: ArticulatedSuitRig, st: FluidLocomotionState): void {
  const breath = Math.sin(st.idlePhase);
  const emote: AvatarEmoteKind = st.emote ?? "none";
  const eb = emote === "none" ? 0 : Math.max(0, Math.min(1, st.emoteBlend ?? 0));
  const ep = st.emotePhase ?? 0;

  let emoteRightArmX = 0;
  let emoteRightArmZ = 0;
  let emoteRightElbowX = 0;
  let emoteLeftArmX = 0;
  let emoteLeftElbowX = 0;
  let emoteHeadX = 0;
  let emoteHeadZ = 0;

  if (eb > 0.001) {
    if (emote === "wave") {
      emoteRightArmX = (-2.05 + Math.sin(ep * 7.5) * 0.14) * eb;
      emoteRightArmZ = (-0.48 + Math.sin(ep * 7.5) * 0.28) * eb;
      emoteRightElbowX = -(0.72 + Math.sin(ep * 7.5 - 0.5) * 0.30) * eb;
      emoteHeadX = -0.07 * eb;
      emoteHeadZ = 0.10 * eb;
    } else if (emote === "talk") {
      emoteRightArmX = (-0.58 + Math.sin(ep * 5.2) * 0.24) * eb;
      emoteRightArmZ = -0.14 * eb;
      emoteRightElbowX = -(0.80 + Math.cos(ep * 5.2) * 0.28) * eb;
      emoteLeftArmX = (-0.48 + Math.cos(ep * 4.4) * 0.20) * eb;
      emoteLeftElbowX = -(0.70 + Math.sin(ep * 4.4) * 0.24) * eb;
      emoteHeadX = Math.sin(ep * 3.8) * 0.11 * eb;
      emoteHeadZ = Math.sin(ep * 2.1) * 0.08 * eb;
    } else if (emote === "interact") {
      emoteRightArmX = (-0.94 + Math.sin(ep * 6.0) * 0.12) * eb;
      emoteRightArmZ = 0.10 * eb;
      emoteRightElbowX = -(0.56 + Math.cos(ep * 6.0) * 0.18) * eb;
      emoteLeftArmX = -0.32 * eb;
      emoteLeftElbowX = -0.38 * eb;
      emoteHeadX = 0.13 * eb;
    } else if (emote === "salute") {
      emoteRightArmX = -1.96 * eb;
      emoteRightArmZ = -0.38 * eb;
      emoteRightElbowX = -1.72 * eb;
      emoteHeadX = -0.05 * eb;
    } else if (emote === "think") {
      // Wave 214: Contemplative chin-rest posture with subtle head tilt while npc.thinking is active
      emoteRightArmX = (-1.43 + Math.sin(ep * 1.9) * 0.06) * eb;
      emoteRightArmZ = 0.24 * eb;
      emoteRightElbowX = -(1.82 + Math.cos(ep * 1.9) * 0.08) * eb;
      emoteLeftArmX = -0.17 * eb;
      emoteLeftElbowX = -0.31 * eb;
      emoteHeadX = (-0.08 + Math.sin(ep * 1.3) * 0.04) * eb;
      emoteHeadZ = (0.13 + Math.sin(ep * 0.9) * 0.035) * eb;
    } else if (emote === "handoff") {
      // Wave 214: Open-palm directional presentation gesture when referring a player to a colleague
      emoteRightArmX = (-0.84 + Math.sin(ep * 3.6) * 0.14) * eb;
      emoteRightArmZ = (-0.59 + Math.sin(ep * 2.8) * 0.12) * eb;
      emoteRightElbowX = -(0.42 + Math.cos(ep * 3.6) * 0.16) * eb;
      emoteLeftArmX = (-0.38 + Math.cos(ep * 3.2) * 0.10) * eb;
      emoteLeftElbowX = -0.56 * eb;
      emoteHeadX = Math.sin(ep * 3.2) * 0.08 * eb;
      emoteHeadZ = -0.08 * eb;
    }
  }

  // Wave 198: Active seated helm posture (console hand micro-motion + bridge instrument scan)
  if (st.seated) {
    const cp = st.seatedConsolePhase ?? st.idlePhase * 1.2;
    const helmSweep = Math.sin(cp * 0.45) * 0.16;
    const leftTap = Math.sin(cp * 1.9) * 0.08;
    const rightTap = Math.cos(cp * 2.3) * 0.08;
    rig.hips.position.set(0, rig.hipsRestY - 0.28, 0);
    rig.hips.rotation.set(0, 0, 0);
    rig.torso.rotation.set(0.09 + breath * 0.02, helmSweep * 0.25, 0);
    rig.head.rotation.set(0.04 + emoteHeadX, (st.headLookYawRad ?? 0) + helmSweep, emoteHeadZ);
    rig.leftLeg.rotation.set(-1.35, 0, 0);
    rig.rightLeg.rotation.set(-1.35, 0, 0);
    rig.leftKnee.rotation.set(1.35, 0, 0);
    rig.rightKnee.rotation.set(1.35, 0, 0);
    rig.leftArm.rotation.set(-0.58 + leftTap + emoteLeftArmX, 0, 0.07);
    rig.rightArm.rotation.set(-0.58 + rightTap + emoteRightArmX, 0, -0.07 + emoteRightArmZ);
    rig.leftElbow.rotation.set(-0.66 - leftTap * 1.4 + emoteLeftElbowX, 0, 0);
    rig.rightElbow.rotation.set(-0.66 - rightTap * 1.4 + emoteRightElbowX, 0, 0);
    return;
  }

  const b = Math.max(0, Math.min(1, st.locoBlend));
  const sp = Math.max(0, Math.min(1, st.sprintBlend));
  const s = Math.sin(st.walkPhase);
  const c = Math.cos(st.walkPhase);
  const armLag = Math.sin(st.walkPhase - 0.38);
  const idleSway = Math.sin(st.idlePhase * 0.5) * (1 - b);

  const stairGrade = Math.max(-1, Math.min(1, st.stairGradeBlend ?? 0));
  const climbGrade = Math.max(0, stairGrade);
  const descendGrade = Math.max(0, -stairGrade);
  const recoil = Math.max(0, Math.min(1, st.landingRecoilBlend ?? 0));
  const idleRelax = 1 - b;

  // Wave 206: Contextual living idle fidget channels (fade out cleanly as locoBlend increases)
  const fidgetKind: AvatarIdleFidgetKind = st.idleFidget ?? "none";
  const fb = fidgetKind === "none" ? 0 : Math.max(0, Math.min(1, st.idleFidgetBlend ?? 0)) * idleRelax;
  const fp = st.idleFidgetPhase ?? 0;
  let fidgetLeftArmX = 0;
  let fidgetLeftElbowX = 0;
  let fidgetHeadYaw = 0;
  let fidgetHeadPitch = 0;
  let fidgetHipRoll = 0;
  if (fb > 0.001) {
    if (fidgetKind === "scan") {
      fidgetHeadYaw = Math.sin(fp * 2.1) * 0.31 * fb;
      fidgetHeadPitch = -0.044 * fb;
      fidgetHipRoll = Math.sin(fp * 1.05) * 0.038 * fb;
    } else if (fidgetKind === "wrist_slate") {
      fidgetLeftArmX = -0.80 * fb;
      fidgetLeftElbowX = -1.18 * fb;
      fidgetHeadYaw = -0.21 * fb;
      fidgetHeadPitch = 0.24 * fb;
      fidgetHipRoll = -0.035 * fb;
    } else if (fidgetKind === "weight_shift") {
      fidgetLeftArmX = -0.10 * fb;
      fidgetLeftElbowX = -0.17 * fb;
      fidgetHeadYaw = Math.sin(fp * 1.4) * 0.10 * fb;
      fidgetHeadPitch = 0.026 * fb;
      fidgetHipRoll = 0.084 * fb;
    }
  }

  const hipAmp = (0.40 + 0.26 * sp + 0.14 * climbGrade - 0.10 * descendGrade) * b;
  const kneeAmp = (0.58 + 0.34 * sp + 0.42 * climbGrade - 0.10 * descendGrade) * b;
  const armAmp = (0.34 + 0.28 * sp + 0.12 * climbGrade) * b;
  const elbowBase = (0.24 + 0.36 * sp) * b;
  const elbowSwing = (0.24 + 0.18 * sp) * b;

  const pelvisYaw = s * (0.10 + 0.065 * sp) * b;
  const pelvisRoll = -s * (0.055 + 0.035 * sp) * b;
  const chestCounterTwist = -pelvisYaw * 1.25;

  const bankScale = (0.042 + 0.032 * sp) * Math.max(0.25, b);
  const turnBank = Math.max(-0.18, Math.min(0.18, -st.turnRateRadPerSec * bankScale));
  const accelPitch = Math.max(-0.10, Math.min(0.12, st.forwardAccelMps2 * 0.008));
  const stairTorsoPitch = (0.19 * climbGrade - 0.11 * descendGrade) * b;
  const spineLean = (0.06 + 0.10 * sp) * b + accelPitch + stairTorsoPitch + recoil * 0.11;
  const turnGlance = Math.max(-0.26, Math.min(0.26, st.turnRateRadPerSec * 0.09));
  const headLook = Math.max(-0.48, Math.min(0.48, (st.headLookYawRad ?? 0) + turnGlance));
  const headPitch = Math.max(-0.28, Math.min(0.25, st.headLookPitchRad ?? 0));
  const headStabilizeYaw = -(pelvisYaw + chestCounterTwist) + headLook + fidgetHeadYaw;

  // Double-frequency vertical bob + lateral stance weight shift + Wave 206 landing cushion & contrapposto
  const bobAmp = 0.028 + 0.02 * sp;
  const vertBob = (-Math.abs(c) * bobAmp + bobAmp * 0.45) * b + breath * 0.006 * idleRelax - recoil * 0.085;
  const latShift = s * 0.024 * b + idleSway * 0.008 + fidgetHipRoll * 0.25;

  rig.hips.position.set(latShift, rig.hipsRestY + vertBob, 0);
  rig.hips.rotation.set(recoil * 0.07, pelvisYaw, pelvisRoll + turnBank * 0.55 + fidgetHipRoll);

  const breathPitch = -breath * 0.02 * idleRelax;
  rig.torso.rotation.set(
    spineLean + breathPitch,
    chestCounterTwist + fidgetHeadYaw * 0.22,
    turnBank * 0.45 + idleSway * 0.02 - fidgetHipRoll * 0.55,
  );
  rig.head.rotation.set(
    -spineLean * 0.35 + breath * 0.01 * idleRelax + headPitch + emoteHeadX + fidgetHeadPitch,
    headStabilizeYaw,
    -turnBank * 0.35 + emoteHeadZ,
  );

  // Articulated 2-segment legs (hip swing + forward-swing knee flexion + stance cushion + Wave 202 stair bend + Wave 206 landing cushion & contrapposto)
  const stanceCushion = (0.07 + 0.05 * sp + 0.20 * descendGrade) * b;
  const stairBaseBend = (0.14 * climbGrade + 0.16 * descendGrade) * b;
  const recoilKnee = recoil * 0.42;
  const contrappostoKnee = (0.06 + Math.max(0, fidgetHipRoll) * 1.1) * idleRelax;
  rig.leftLeg.rotation.set(-s * hipAmp - recoil * 0.21, 0, 0);
  rig.rightLeg.rotation.set(s * hipAmp - recoil * 0.21 - contrappostoKnee * 0.5, 0, 0);
  rig.leftKnee.rotation.set(Math.max(0, c) * kneeAmp + Math.max(0, -s) * stanceCushion + 0.03 * b + stairBaseBend + recoilKnee, 0, 0);
  rig.rightKnee.rotation.set(Math.max(0, -c) * kneeAmp + Math.max(0, s) * stanceCushion + 0.03 * b + stairBaseBend + recoilKnee + contrappostoKnee, 0, 0);

  // Articulated 2-segment arms (outward clearance + counter-swing + phase-lagged elbows + expressive emote & idle fidget blend)
  const armClear = 0.06 + 0.04 * b + recoil * 0.15;
  const eKeep = 1 - eb * 0.85;
  rig.leftArm.rotation.set(s * armAmp * eKeep + emoteLeftArmX + fidgetLeftArmX, 0, armClear);
  rig.rightArm.rotation.set(-s * armAmp * eKeep + emoteRightArmX, 0, -armClear + emoteRightArmZ);
  rig.leftElbow.rotation.set(-(elbowBase + Math.max(0, -armLag) * elbowSwing) * eKeep - 0.07 * idleRelax + emoteLeftElbowX + fidgetLeftElbowX, 0, 0);
  rig.rightElbow.rotation.set(-(elbowBase + Math.max(0, armLag) * elbowSwing) * eKeep - 0.07 * idleRelax + emoteRightElbowX, 0, 0);
}

/**
 * Wave 214: Detects when an actor's spoken line begins with another present actor's full or given
 * name followed by `,` or `:` (colleague handoff), returning that colleague's id so the speaker
 * plays an open-palm `handoff` gesture and aims their conversational glance toward them.
 */
export function detectAddressedColleagueId(
  speakerId: string,
  speechText: string,
  actors: readonly { id: string; name: string }[],
): string | null {
  if (!speechText || actors.length < 2) return null;
  let trimmed = speechText.trimStart();
  if (/^hey\s+/i.test(trimmed)) trimmed = trimmed.replace(/^hey\s+/i, "");
  else if (/^hi\s+/i.test(trimmed)) trimmed = trimmed.replace(/^hi\s+/i, "");
  const sep = trimmed.search(/[,:]/);
  if (sep <= 0 || sep > 48) return null;
  const lead = trimmed.slice(0, sep).trim().replace(/^@+/, "").toLowerCase();
  if (lead.length < 2) return null;

  for (const act of actors) {
    if (!act || act.id === speakerId || !act.name) continue;
    const full = act.name.trim().toLowerCase();
    if (full === lead) return act.id;
    const space = full.indexOf(" ");
    if (space >= 2) {
      const first = full.slice(0, space).replace(/^["']+|["']+$/g, "");
      if (first === lead) return act.id;
    }
  }
  return null;
}

/**
 * Wave 211: Pure conversational attention & body-turn solver shared across station NPCs
 * and ship crewmates. Within 4.2m (or while speaking within 7.5m) the actor smoothly pivots
 * their body stance toward the listener; at silent mid-range (4.2m..7.5m) they glance with
 * their head only without breaking their counter posture.
 */
export function computeConversationalActorAttention(
  currentYawRad: number,
  actorPos: { x: number; y: number; z: number },
  listenerPos: { x: number; y: number; z: number },
  isSpeaking: boolean,
  dt: number,
): { nextBodyYawRad: number; headLookYawRad: number; headLookPitchRad: number } {
  const dx = listenerPos.x - actorPos.x;
  const dy = listenerPos.y - actorPos.y;
  const dz = listenerPos.z - actorPos.z;
  const flatSq = dx * dx + dz * dz;
  if (flatSq <= 0.1225 || flatSq >= 56.25) {
    return { nextBodyYawRad: currentYawRad, headLookYawRad: 0, headLookPitchRad: 0 };
  }
  const flatDist = Math.sqrt(flatSq);
  const bearing = Math.atan2(dx, dz);
  const wrapRad = (a: number): number => {
    let r = a % (Math.PI * 2);
    if (r > Math.PI) r -= Math.PI * 2;
    if (r < -Math.PI) r += Math.PI * 2;
    return r;
  };
  const rel = wrapRad(bearing - currentYawRad);
  const safeDt = Math.max(0.001, dt);

  if (isSpeaking || flatDist <= 4.2) {
    const maxStep = ((isSpeaking ? 135 : 68) * Math.PI) / 180 * safeDt;
    const step = Math.max(-maxStep, Math.min(maxStep, rel));
    const nextBodyYawRad = wrapRad(currentYawRad + step);
    const residual = wrapRad(bearing - nextBodyYawRad);
    const headLookYawRad = Math.max(-0.52, Math.min(0.52, residual * 0.72));
    const headLookPitchRad = Math.max(
      -0.24,
      Math.min(0.24, -Math.atan2(dy, Math.max(0.8, flatDist)) * 0.55),
    );
    return { nextBodyYawRad, headLookYawRad, headLookPitchRad };
  }

  if (Math.abs(rel) < 1.43) {
    return {
      nextBodyYawRad: currentYawRad,
      headLookYawRad: Math.max(-0.45, Math.min(0.45, rel * 0.55)),
      headLookPitchRad: Math.max(
        -0.21,
        Math.min(0.21, -Math.atan2(dy, Math.max(0.8, flatDist)) * 0.45),
      ),
    };
  }
  return { nextBodyYawRad: currentYawRad, headLookYawRad: 0, headLookPitchRad: 0 };
}

interface SpawnedActorRecord {
  id: string;
  name: string;
  isNpc: boolean;
  actor: VisibleRoomActor;
  group: THREE.Group;
  rig: ArticulatedSuitRig;
  targetPos: THREE.Vector3;
  walkPhase: number;
  idlePhase: number;
  locoBlend: number;
  turnRateRadPerSec: number;
  idleFidget: AvatarIdleFidgetKind;
  idleFidgetCooldown: number;
  idleFidgetElapsed: number;
  idleFidgetDuration: number;
  idleFidgetBlend: number;
  nextIdleFidgetIdx: number;
  billboardSprite: THREE.Sprite;
  billboardTex: THREE.CanvasTexture;
  billboardCanvas: HTMLCanvasElement;
  lastRenderedLabel: string;
  speechExpiresAt: number;
  lastIsTyping: boolean;
  questMarker: StageQuestMarker | null;
  interactable: WorldInteractable3D;
  safeBounds: { minX: number; maxX: number; minZ: number; maxZ: number; margin: number };
  avatarSig?: string;
}

interface StairSpan {
  minX: number;
  maxX: number;
  minZ: number;
  maxZ: number;
  pA: THREE.Vector3;
  pB: THREE.Vector3;
}

interface SharedPbrTextures {
  bulkheadMap: THREE.DataTexture;
  bulkheadNormal: THREE.DataTexture;
  deckMap: THREE.DataTexture;
  deckNormal: THREE.DataTexture;
  ceilingMap: THREE.DataTexture;
  rockMap: THREE.DataTexture;
}

let cachedTextures: SharedPbrTextures | null = null;
const sharedBaseTextures = new Set<THREE.Texture>();

/** Mars for the windows of a station: rust, dark plains and two white caps, without a seam. */
function buildMarsMap(): THREE.DataTexture {
  const W = 256;
  const H = 128;
  const px = new Uint8Array(W * H * 4);
  for (let y = 0; y < H; y++) {
    const lat = Math.abs(y / (H - 1) - 0.5) * 2;
    for (let x = 0; x < W; x++) {
      const u = (x / W) * Math.PI * 2;
      const v = (y / H) * Math.PI;
      const wave = Math.sin(3 * u + 4 * Math.sin(2 * v)) + 0.7 * Math.sin(5 * u - 7 * v) + 0.5 * Math.sin(11 * u + 9 * v) + 0.3 * Math.sin(23 * u - 17 * v);
      const dark = Math.max(0, wave - 0.5) * 0.24 * (1 - lat);
      const cap = lat > 0.9 + 0.02 * wave ? 1 : 0;
      const shade = 1 + 0.05 * wave - dark;
      const i = (y * W + x) * 4;
      px[i] = cap ? 236 : Math.min(255, 186 * shade);
      px[i + 1] = cap ? 230 : Math.min(255, 98 * shade);
      px[i + 2] = cap ? 224 : Math.min(255, 60 * shade);
      px[i + 3] = 255;
    }
  }
  const tex = new THREE.DataTexture(px, W, H, THREE.RGBAFormat);
  tex.wrapS = THREE.RepeatWrapping;
  tex.magFilter = THREE.LinearFilter;
  tex.minFilter = THREE.LinearFilter;
  tex.colorSpace = THREE.SRGBColorSpace;
  tex.needsUpdate = true;
  return tex;
}

function getOrBuildProceduralTextures(): SharedPbrTextures {
  if (cachedTextures) return cachedTextures;

  const S = 128;
  const makeTex = (data: Uint8Array, linear = false): THREE.DataTexture => {
    const tex = new THREE.DataTexture(data, S, S, THREE.RGBAFormat);
    tex.wrapS = THREE.RepeatWrapping;
    tex.wrapT = THREE.RepeatWrapping;
    tex.colorSpace = linear ? THREE.NoColorSpace : THREE.SRGBColorSpace;
    tex.needsUpdate = true;
    return tex;
  };

  const buildNormalFromHeight = (h: Float32Array, strength: number): THREE.DataTexture => {
    const nData = new Uint8Array(S * S * 4);
    for (let y = 0; y < S; y++) {
      const ym = (y - 1 + S) % S;
      const yp = (y + 1) % S;
      for (let x = 0; x < S; x++) {
        const xm = (x - 1 + S) % S;
        const xp = (x + 1) % S;
        const dx = (h[y * S + xp]! - h[y * S + xm]!) * strength;
        const dy = (h[yp * S + x]! - h[ym * S + x]!) * strength;
        const inv = 1 / Math.sqrt(dx * dx + dy * dy + 1);
        const idx = (y * S + x) * 4;
        nData[idx] = Math.round((-dx * inv * 0.5 + 0.5) * 255);
        nData[idx + 1] = Math.round((-dy * inv * 0.5 + 0.5) * 255);
        nData[idx + 2] = Math.round((inv * 0.5 + 0.5) * 255);
        nData[idx + 3] = 255;
      }
    }
    return makeTex(nData, true);
  };

  // 1. Ribbed Bulkhead
  const bhPx = new Uint8Array(S * S * 4);
  const bhH = new Float32Array(S * S);
  for (let y = 0; y < S; y++) {
    for (let x = 0; x < S; x++) {
      const bx = x % 64;
      const edgeX = Math.min(bx, 63 - bx);
      const kick = y < 18;
      const rail = y >= 18 && y <= 22;
      const seam = edgeX < 2 || y > S - 4;
      const recess = bx >= 8 && bx <= 55 && y >= 28 && y <= 108;
      let v = 132;
      let ht = 0.5;
      if (kick) { v = 86; ht = 0.65; }
      else if (rail) { v = 158; ht = 0.85; }
      else if (seam) { v = 78; ht = 0.15; }
      else if (recess) { v = 116 + ((y % 8 < 2) ? -6 : 4); ht = 0.32; }
      bhH[y * S + x] = ht;
      const idx = (y * S + x) * 4;
      bhPx[idx] = Math.round(v * 0.88);
      bhPx[idx + 1] = Math.round(v * 0.95);
      bhPx[idx + 2] = Math.min(255, Math.round(v * 1.06));
      bhPx[idx + 3] = 255;
    }
  }

  // 2. Nonskid Deck Tiles
  const dkPx = new Uint8Array(S * S * 4);
  const dkH = new Float32Array(S * S);
  for (let y = 0; y < S; y++) {
    for (let x = 0; x < S; x++) {
      const tx = x % 64;
      const ty = y % 64;
      const seam = tx < 2 || ty < 2 || tx > 61 || ty > 61;
      const tread = !seam && ((tx + ty) % 12 < 2 || (tx - ty + 128) % 12 < 2);
      let v = seam ? 74 : tread ? 128 : 112;
      dkH[y * S + x] = seam ? 0.15 : tread ? 0.68 : 0.45;
      const idx = (y * S + x) * 4;
      dkPx[idx] = Math.round(v * 0.86);
      dkPx[idx + 1] = Math.round(v * 0.94);
      dkPx[idx + 2] = Math.round(v * 1.05);
      dkPx[idx + 3] = 255;
    }
  }

  // 3. Matte Coffered Ceiling
  const clPx = new Uint8Array(S * S * 4);
  for (let y = 0; y < S; y++) {
    for (let x = 0; x < S; x++) {
      const tx = x % 64;
      const ty = y % 64;
      const rib = tx < 4 || ty < 4 || tx > 59 || ty > 59;
      const v = rib ? 105 : 82;
      const idx = (y * S + x) * 4;
      clPx[idx] = Math.round(v * 0.90);
      clPx[idx + 1] = Math.round(v * 0.96);
      clPx[idx + 2] = Math.round(v * 1.06);
      clPx[idx + 3] = 255;
    }
  }

  // 4. Stickney Basalt Rock-Cut Wall
  const rkPx = new Uint8Array(S * S * 4);
  for (let y = 0; y < S; y++) {
    for (let x = 0; x < S; x++) {
      const n = Math.sin(x * 0.21 + Math.cos(y * 0.17) * 2.4) * 18 + Math.cos(y * 0.31 - x * 0.11) * 12;
      const v = Math.max(55, Math.min(145, Math.round(96 + n)));
      const idx = (y * S + x) * 4;
      rkPx[idx] = Math.round(v * 0.96);
      rkPx[idx + 1] = Math.round(v * 0.88);
      rkPx[idx + 2] = Math.round(v * 0.82);
      rkPx[idx + 3] = 255;
    }
  }

  cachedTextures = {
    bulkheadMap: makeTex(bhPx),
    bulkheadNormal: buildNormalFromHeight(bhH, 2.2),
    deckMap: makeTex(dkPx),
    deckNormal: buildNormalFromHeight(dkH, 1.8),
    ceilingMap: makeTex(clPx),
    rockMap: makeTex(rkPx),
  };
  sharedBaseTextures.add(cachedTextures.bulkheadMap);
  sharedBaseTextures.add(cachedTextures.bulkheadNormal);
  sharedBaseTextures.add(cachedTextures.deckMap);
  sharedBaseTextures.add(cachedTextures.deckNormal);
  sharedBaseTextures.add(cachedTextures.ceilingMap);
  sharedBaseTextures.add(cachedTextures.rockMap);
  return cachedTextures;
}

/** White at v = 0, black at v = 1. */
function buildPlumeFadeTexture(): THREE.DataTexture {
  const steps = 64;
  const data = new Uint8Array(steps * 4);
  for (let i = 0; i < steps; i++) {
    const lum = Math.round(255 * (1 - i / (steps - 1)));
    data.set([lum, lum, lum, 255], i * 4);
  }
  const tex = new THREE.DataTexture(data, 1, steps, THREE.RGBAFormat);
  tex.colorSpace = THREE.SRGBColorSpace;
  tex.magFilter = THREE.LinearFilter;
  tex.needsUpdate = true;
  return tex;
}

function cloneRepeatTex(base: THREE.DataTexture, rx: number, ry: number): THREE.DataTexture {
  const c = base.clone();
  c.wrapS = THREE.RepeatWrapping;
  c.wrapT = THREE.RepeatWrapping;
  c.repeat.set(Math.max(1, Math.round(rx)), Math.max(1, Math.round(ry)));
  c.needsUpdate = true;
  return c;
}

export interface QuestWayfinderPath3D {
  targetRoomEntry: string;
  targetRoomName: string;
  hopCount: number;
  points: THREE.Vector3[];
}

/**
 * Pure helper computing a 3D world-space floor ribbon polyline from `fromRoomEntry`
 * to `toRoomEntry` along authoritative neighborhood BFS exits.
 */
export function computeQuestWayfinderPoints(
  pack: AtlasNeighborhoodPack,
  fromRoomEntry: string | null,
  toRoomEntry: string | null,
  originOffsetX: number,
  originOffsetZ: number,
  floorLiftM = 0.28,
): QuestWayfinderPath3D | null {
  if (!fromRoomEntry || !toRoomEntry || fromRoomEntry === toRoomEntry) return null;
  const fromRoom = pack.rooms.get(fromRoomEntry);
  const destRoom = pack.rooms.get(toRoomEntry);
  if (!fromRoom || !destRoom) return null;
  const hops = findStationExitPath(pack, fromRoomEntry, toRoomEntry);
  if (hops.length === 0) return null;

  const points: THREE.Vector3[] = [];
  const pushRoomCenter = (room: AtlasRoomDef): void => {
    const cx = (room.minX + room.maxX) * 0.5;
    const cy = (room.minY + room.maxY) * 0.5;
    const y = getFloorElevationY(pack, room.floorIndex) + floorLiftM;
    const raw = atlasToWorldPos(cx, y, cy, originOffsetX, originOffsetZ);
    const wp = new THREE.Vector3(raw.x, raw.y, raw.z);
    const prev = points[points.length - 1];
    if (!prev || prev.distanceTo(wp) > 0.2) {
      points.push(wp);
    }
  };

  pushRoomCenter(fromRoom);
  for (const hop of hops) {
    const r = pack.rooms.get(hop.targetRoom);
    if (r) pushRoomCenter(r);
  }
  if (points.length < 2) return null;

  return {
    targetRoomEntry: toRoomEntry,
    targetRoomName: destRoom.name || toRoomEntry,
    hopCount: hops.length,
    points,
  };
}

/**
 * Pure helper computing a 3D world-space floor ribbon polyline between ship interior
 * compartments along authoritative `ShipUnitTemplate` hatches.
 */
export function computeShipQuestWayfinderPoints(
  template: ShipUnitTemplate,
  fromCompId: string | null,
  toCompId: string | null,
  shipOrigin: THREE.Vector3,
  floorLiftM = 0.28,
): QuestWayfinderPath3D | null {
  if (!fromCompId || !toCompId) return null;
  const fromComp = resolveCompartmentDef(template, fromCompId);
  const resolvedToId = template.compartments.has(toCompId)
    ? toCompId
    : toCompId === "bay" && template.compartments.has("hold")
      ? "hold"
      : toCompId;
  const destComp = resolveCompartmentDef(template, resolvedToId);
  if (!fromComp || !destComp || fromComp.id === destComp.id) return null;
  const hops = findShipExitPath(template, fromComp.id, destComp.id);
  if (hops.length === 0) return null;

  const points: THREE.Vector3[] = [];
  const pushCompCenter = (comp: ShipCompartmentDef): void => {
    const wp = new THREE.Vector3(
      shipOrigin.x + comp.localCenter.x,
      shipOrigin.y + comp.localCenter.y - comp.localSize.y * 0.5 + floorLiftM,
      shipOrigin.z + comp.localCenter.z,
    );
    const prev = points[points.length - 1];
    if (!prev || prev.distanceTo(wp) > 0.2) {
      points.push(wp);
    }
  };

  pushCompCenter(fromComp);
  for (const hop of hops) {
    const c = resolveCompartmentDef(template, hop.targetCompartment);
    if (c) pushCompCenter(c);
  }
  if (points.length < 2) return null;

  return {
    targetRoomEntry: destComp.id,
    targetRoomName: destComp.name || destComp.id,
    hopCount: hops.length,
    points,
  };
}

export class TacsimStage3D {
  readonly supported: boolean;
  private readonly headlessDom: boolean;
  private readonly cb: Stage3DCallbacks;
  private readonly canvas: HTMLCanvasElement;
  private renderer: THREE.WebGLRenderer | null = null;
  private readonly scene = new THREE.Scene();
  private readonly camera = new THREE.PerspectiveCamera(58, 16 / 9, 0.15, 450);

  private readonly stationRoot = new THREE.Group();
  private readonly shipRoot = new THREE.Group();
  private readonly orbitalRoot = new THREE.Group();
  private readonly actorsRoot = new THREE.Group();
  private readonly questWayfinderRoot = new THREE.Group();
  private questWayfinderSig = "";
  private questWayfinderTargetRoom: string | null = null;
  private questWayfinderHopCount = 0;
  private readonly shipOrigin = new THREE.Vector3(0, 160, 0);
  private readonly orbitalOrigin = new THREE.Vector3(0, 340, 0);
  private orbitalStageBuilt = false;
  private orbitalModeActive = false;
  private orbitalDepartureStartedAtMs: number | null = null;
  private orbitalProgress01 = 0;
  private orbitalPhases: readonly FlightPhase[] | null = null;
  private orbitalBurning = false;
  private orbitalTransitPhaseState: OrbitalFlipBurnPhase = "accel";
  private orbitalShipYawDegState = 0;
  private orbitalShipGroup: THREE.Group | null = null;
  private orbitalPlumeMesh: THREE.Mesh | null = null;
  private orbitalWeaponBeamMesh: THREE.Mesh | null = null;
  private orbitalPdcRingMesh: THREE.Mesh | null = null;
  private orbitalImpactBurstMesh: THREE.Mesh | null = null;
  private orbitalWeaponPulseRemainingSec = 0;
  private orbitalPdcPulseRemainingSec = 0;
  private orbitalImpactPulseRemainingSec = 0;
  private orbitalImpactPulseIsKill = false;
  private orbitalStationGroup: THREE.Group | null = null;
  private orbitalStationRing: THREE.Group | null = null;
  private orbitalApproachStationGroup: THREE.Group | null = null;
  private orbitalApproachStationRing: THREE.Group | null = null;
  private orbitalGlobe: THREE.Mesh | null = null;
  private readonly orbitalRocks: THREE.Mesh[] = [];
  private orbitalCamYawRad = 0.72;
  private orbitalCamPitchRad = 0.28;
  private orbitalCamDist = 26;
  private orbitalClockSec = 0;
  private readonly interiorFog = new THREE.FogExp2(0x070b13, 0.0055);

  private readonly playerGroup = new THREE.Group();
  private playerRig!: ArticulatedSuitRig;
  private appliedSelfAvatarSig = "";
  private playerWalkPhase = 0;
  private playerIdlePhase = 0;
  private playerCurrentSpeed = 0;
  private playerLocoBlend = 0;
  private playerSprintBlend = 0;
  private playerTurnRateRadPerSec = 0;
  private playerForwardAccelMps2 = 0;
  private playerStairGradeBlend = 0;
  private playerLastStrideHalfStep = -1;
  private playerFootstepCount = 0;
  private playerLastDirX = 0;
  private playerLastDirZ = 1;
  private seatedAtHelm = false;
  private playerEmote: AvatarEmoteKind = "none";
  private playerEmoteElapsed = 0;
  private playerEmoteDuration = 0;
  private playerEmoteBlend = 0;
  private playerSeatedConsolePhase = 0;
  private playerPrevVertMps = 0;
  private playerLandingRecoilBlend = 0;
  private playerIdleStillSec = 0;
  private playerIdleFidget: AvatarIdleFidgetKind = "none";
  private playerIdleFidgetIdx = 0;
  private playerIdleFidgetElapsed = 0;
  private playerIdleFidgetDuration = 0;
  private playerIdleFidgetBlend = 0;
  private playerHeadLookYawRad = 0;
  private playerHeadLookPitchRad = 0;

  /** Wave 198: Updates whether the 3D player avatar is seated at the Bridge Helm console. */
  setSeatedAtHelm(seated: boolean): void {
    this.seatedAtHelm = seated;
  }

  /** Wave 198: Triggers an expressive upper-body emote on the player's 3D flight-suit avatar. */
  triggerPlayerEmote(kind: AvatarEmoteKind, durationSec = 2.0): void {
    if (kind === "none") {
      this.playerEmote = "none";
      this.playerEmoteElapsed = 0;
      this.playerEmoteDuration = 0;
      return;
    }
    this.playerEmote = kind;
    this.playerEmoteElapsed = 0;
    this.playerEmoteDuration = Math.max(0.45, Math.min(5.0, durationSec));
  }

  private camYawRad = 0;
  private camPitchRad = 0.34;
  private camDist = 5.4;
  private rmbOrbiting = false;
  private lastPointerX = 0;
  private lastPointerY = 0;

  private readonly keysDown = new Set<string>();
  private readonly roomLights = new Map<string, THREE.PointLight>();
  private readonly wallObstacles: THREE.Box3[] = [];
  private readonly shipWallObstacles: THREE.Box3[] = [];
  private readonly stationStairs: StairSpan[] = [];
  private readonly shipStairs: StairSpan[] = [];
  private readonly interactables: WorldInteractable3D[] = [];
  private readonly shipInteractables: WorldInteractable3D[] = [];
  private focusedInteractable: WorldInteractable3D | null = null;

  private static readonly HOLO_UNSET = Symbol("holo-unset");

  private holotankContactsGroup: THREE.Group | null = null;
  private holotankRangeRingsGroup: THREE.Group | null = null;
  private holotankCombatVfxGroup: THREE.Group | null = null;
  private holotankBeamMesh: THREE.Mesh | null = null;
  private holotankPdcRingMesh: THREE.Mesh | null = null;
  private holotankImpactBurstMesh: THREE.Mesh | null = null;
  private holotankWeaponPulseRemainingSec = 0;
  private holotankWeaponPulseDurationSec = 1.0;
  private holotankPdcPulseRemainingSec = 0;
  private holotankImpactPulseRemainingSec = 0;
  private holotankImpactPulseIsKill = false;
  private holotankLockedPos: THREE.Vector3 | null = null;
  private bridgeHoloZoomLevel: 0 | 1 | 2 = 0;
  private holotankStatusBanner: {
    sprite: THREE.Sprite;
    canvas: HTMLCanvasElement;
    tex: THREE.CanvasTexture;
    lastText: string;
  } | null = null;
  private cargoPalletsGroup: THREE.Group | null = null;
  private readonly cargoCrateGeo = new THREE.BoxGeometry(1.4, 1.15, 1.4);
  private readonly cargoCrateMat = new THREE.MeshStandardMaterial({
    color: 0x4f6882,
    roughness: 0.6,
    metalness: 0.35,
  });
  private readonly holoBlipGeo = new THREE.SphereGeometry(1, 10, 8);
  private readonly holoTetherGeo = new THREE.CylinderGeometry(0.008, 0.008, 1, 6);
  private readonly holoPdcRingGeo = new THREE.RingGeometry(0.94, 1.0, 32);
  private readonly holoBlipMats = new Map<number, THREE.MeshBasicMaterial>();
  private readonly sharedPoolGeos = new Set<THREE.BufferGeometry>();
  private readonly sharedPoolMats = new Set<THREE.Material>();
  private lastCargoStacks = -1;
  private lastHolotankFeed: unknown = TacsimStage3D.HOLO_UNSET;
  private lastHolotankTransitKey = "";
  private lastHolotankHullWrecked = false;
  private lastHolotankDockingActive = false;
  private holoTransitShipMesh: THREE.Mesh | null = null;

  private cradleSignSprites: Array<{ sprite: THREE.Sprite; canvas: HTMLCanvasElement; tex: THREE.CanvasTexture }> = [];
  private cradleHullGroups: THREE.Group[] = [];
  /** The planets outside the windows of the station. */
  private viewPlanets: THREE.Mesh[] = [];
  private airlockBoardWi: WorldInteractable3D | null = null;
  private airlockLeaveWi: WorldInteractable3D | null = null;

  private readonly spawnedActors = new Map<string, SpawnedActorRecord>();
  private spawnedActorsScopeKey = "";

  private builtStationSig = "";
  private builtShipSig = "";
  private activeStationPack: AtlasNeighborhoodPack | null = null;
  private activeShipTemplate: ShipUnitTemplate | null = null;
  private originOffsetX = -160;
  private originOffsetZ = -150;

  private isAboardShip = false;
  private activeStationRoomEntry = "room.c03_arrivals";
  private serverStationRoomEntry: string | null = null;
  private activeShipCompartment = "airlock";
  private serverShipCompartment: string | null = null;
  private lastSyncedRoomRevision = -1;
  private awaitingInitialRoomSync = true;
  private readonly navWalker = new RoomBoundNavWalker();
  private nextMoveStepAllowedAtMs = 0;

  private get pendingMoveTarget(): string | null {
    return this.navWalker.inFlightTarget;
  }

  private set pendingMoveTarget(target: string | null) {
    const scope = this.isAboardShip ? "ship" : "station";
    const fromRoom =
      (this.isAboardShip ? this.serverShipCompartment : this.serverStationRoomEntry) ?? "";
    this.navWalker.setExternalInFlightTarget(scope, fromRoom, target, performance.now());
  }

  private get pendingMoveSentAtMs(): number {
    return this.navWalker.inFlightSentAtMs;
  }

  private set pendingMoveSentAtMs(sentAtMs: number) {
    this.navWalker.setExternalInFlightSentAtMs(sentAtMs);
  }

  // Reusable scratch objects for hot frame-loop math (eliminates per-frame GC allocations)
  private readonly tmpProbeBox = new THREE.Box3();
  private readonly tmpVecA = new THREE.Vector3();
  private readonly tmpVecB = new THREE.Vector3();
  private readonly tmpVecC = new THREE.Vector3();

  private rafId = 0;
  private lastFrameMs = 0;
  private eventsBound = false;
  private contextLost = false;
  private disposed = false;

  constructor(canvas: HTMLCanvasElement, callbacks: Stage3DCallbacks) {
    this.canvas = canvas;
    this.cb = callbacks;
    this.headlessDom = typeof navigator !== "undefined" && /jsdom/i.test(navigator.userAgent);

    this.sharedPoolGeos.add(this.cargoCrateGeo);
    this.sharedPoolGeos.add(this.holoBlipGeo);
    this.sharedPoolGeos.add(this.holoTetherGeo);
    this.sharedPoolGeos.add(this.holoPdcRingGeo);
    this.sharedPoolMats.add(this.cargoCrateMat);

    this.scene.background = new THREE.Color(0x06090f);
    this.scene.fog = this.interiorFog;

    const amb = new THREE.AmbientLight(0x8aa4c4, 1.05);
    this.scene.add(amb);
    const hemi = new THREE.HemisphereLight(0xb8d4f4, 0x1e2634, 0.85);
    this.scene.add(hemi);

    this.stationRoot.name = "StationWorld";
    this.shipRoot.name = "ShipInterior";
    this.orbitalRoot.name = "OrbitalTransitStage";
    this.questWayfinderRoot.name = "QuestWayfinder3D";
    this.shipRoot.position.copy(this.shipOrigin);
    this.shipRoot.visible = false;
    this.orbitalRoot.position.copy(this.orbitalOrigin);
    this.orbitalRoot.visible = false;
    this.scene.add(this.stationRoot);
    this.scene.add(this.shipRoot);
    this.scene.add(this.orbitalRoot);
    this.scene.add(this.actorsRoot);
    this.scene.add(this.questWayfinderRoot);

    this.buildPlayerAvatar();
    this.scene.add(this.playerGroup);

    let glOk = false;
    if (callbacks.createRenderer || !this.headlessDom) {
      try {
        this.renderer = callbacks.createRenderer
          ? (callbacks.createRenderer(this.canvas) as THREE.WebGLRenderer)
          : new THREE.WebGLRenderer({
              canvas: this.canvas,
              antialias: true,
              powerPreference: "high-performance",
            });
        this.renderer.setPixelRatio(Math.min(window.devicePixelRatio || 1, 2));
        this.renderer.toneMapping = THREE.ACESFilmicToneMapping;
        this.renderer.toneMappingExposure = 1.12;
        glOk = true;
      } catch {
        this.renderer = null;
        glOk = false;
      }
    }
    this.supported = glOk;

    if (this.supported) {
      this.bindDomEvents();
      this.lastFrameMs = performance.now();
      this.rafId = requestAnimationFrame(this.onFrame);
    }
  }

  dispose(): void {
    this.disposed = true;
    if (this.rafId) {
      cancelAnimationFrame(this.rafId);
      this.rafId = 0;
    }
    if (this.eventsBound) {
      this.unbindDomEvents();
    }
    this.clearAllActors();
    this.clearAndDisposeGroup(this.questWayfinderRoot);
    this.clearAndDisposeGroup(this.stationRoot);
    this.clearAndDisposeGroup(this.shipRoot);
    this.clearAndDisposeGroup(this.orbitalRoot);
    this.clearAndDisposeGroup(this.playerGroup);
    this.cargoCrateGeo.dispose();
    this.cargoCrateMat.dispose();
    this.holoBlipGeo.dispose();
    this.holoTetherGeo.dispose();
    this.holoPdcRingGeo.dispose();
    for (const mat of this.holoBlipMats.values()) {
      mat.dispose();
    }
    this.holoBlipMats.clear();
    this.sharedPoolGeos.clear();
    this.sharedPoolMats.clear();
    this.renderer?.dispose();
    this.renderer = null;
  }

  private disposeSubtree(root: THREE.Object3D): void {
    const geos = new Set<THREE.BufferGeometry>();
    const mats = new Set<THREE.Material>();
    const texs = new Set<THREE.Texture>();

    const collectMaterialTextures = (mat: THREE.Material): void => {
      const m = mat as unknown as Record<string, unknown>;
      for (const prop of [
        "map",
        "normalMap",
        "roughnessMap",
        "metalnessMap",
        "emissiveMap",
        "alphaMap",
        "aoMap",
        "bumpMap",
      ]) {
        const val = m[prop];
        if (val && typeof (val as THREE.Texture).dispose === "function") {
          const t = val as THREE.Texture;
          if (!sharedBaseTextures.has(t)) texs.add(t);
        }
      }
    };

    root.traverse((obj) => {
      obj.userData["disposed"] = true;
      const mesh = obj as THREE.Mesh;
      if (
        mesh.geometry &&
        typeof mesh.geometry.dispose === "function" &&
        !this.sharedPoolGeos.has(mesh.geometry)
      ) {
        geos.add(mesh.geometry);
      }
      const mat = mesh.material;
      if (Array.isArray(mat)) {
        for (const m of mat) {
          if (m && typeof m.dispose === "function" && !this.sharedPoolMats.has(m)) {
            mats.add(m);
            collectMaterialTextures(m);
          }
        }
      } else if (mat && typeof mat.dispose === "function" && !this.sharedPoolMats.has(mat)) {
        mats.add(mat);
        collectMaterialTextures(mat);
      }
    });

    for (const t of texs) t.dispose();
    for (const g of geos) g.dispose();
    for (const m of mats) m.dispose();
  }

  private clearAndDisposeGroup(group: THREE.Group): void {
    while (group.children.length > 0) {
      const child = group.children[0]!;
      group.remove(child);
      this.disposeSubtree(child);
    }
  }

  resize(widthPx: number, heightPx: number): void {
    const w = Math.max(160, Math.floor(widthPx));
    const h = Math.max(140, Math.floor(heightPx));
    this.camera.aspect = w / h;
    this.camera.updateProjectionMatrix();
    this.renderer?.setSize(w, h, false);
  }

  notifyExplicitCommandSent(): void {
    // Cancel any in-flight and queued room hops so an unrelated explicit command
    // never fires stale queued hops and a typed exit teleports the stationary avatar cleanly.
    this.navWalker.cancel();
  }

  flushPendingMovesBeforeAction(nowMs = performance.now()): void {
    if (this.awaitingInitialRoomSync) return;
    this.navWalker.expireIfStale(nowMs);

    if (this.isAboardShip && this.activeShipTemplate) {
      const serverComp = this.serverShipCompartment;
      if (!serverComp) return;
      const lp = this.playerGroup.position.clone().sub(this.shipOrigin);
      const startHint = this.navWalker.inFlightTarget ?? serverComp;
      const phys = tryFindContainingCompartment(this.activeShipTemplate, lp, startHint, 0.1);
      if (!phys) return;

      if (this.navWalker.hasInFlight(nowMs)) {
        const inFlightTarget = this.navWalker.inFlightTarget;
        if (inFlightTarget && phys !== inFlightTarget) {
          const tail = findShipExitPath(this.activeShipTemplate, inFlightTarget, phys).map((h) => ({
            command: h.command,
            targetRoom: h.targetCompartment,
          }));
          this.navWalker.replaceQueuedTailWhileInFlight("ship", tail, nowMs);
        }
        return;
      }

      if (phys !== serverComp) {
        const hops = findShipExitPath(this.activeShipTemplate, serverComp, phys).map((h) => ({
          command: h.command,
          targetRoom: h.targetCompartment,
        }));
        const first = this.navWalker.planAndDispatchOne("ship", serverComp, hops, nowMs);
        if (first) {
          this.nextMoveStepAllowedAtMs = nowMs + 600;
          this.cb.onSendCommand(first.command);
        }
      }
    } else if (!this.isAboardShip && this.activeStationPack) {
      const serverRoom = this.serverStationRoomEntry;
      if (!serverRoom) return;
      const startHint = this.navWalker.inFlightTarget ?? serverRoom;
      const phys = tryFindContainingRoomWithHysteresis(
        this.activeStationPack,
        this.playerGroup.position,
        this.originOffsetX,
        this.originOffsetZ,
        startHint,
        0.1,
      );
      if (!phys) return;

      if (this.navWalker.hasInFlight(nowMs)) {
        const inFlightTarget = this.navWalker.inFlightTarget;
        if (inFlightTarget && phys !== inFlightTarget) {
          const tail = findStationExitPath(this.activeStationPack, inFlightTarget, phys);
          this.navWalker.replaceQueuedTailWhileInFlight("station", tail, nowMs);
        }
        return;
      }

      if (phys !== serverRoom) {
        const hops = findStationExitPath(this.activeStationPack, serverRoom, phys);
        const first = this.navWalker.planAndDispatchOne("station", serverRoom, hops, nowMs);
        if (first) {
          this.nextMoveStepAllowedAtMs = nowMs + 600;
          this.cb.onSendCommand(first.command);
        }
      }
    }
  }

  syncWorldState(params: {
    stationPack: AtlasNeighborhoodPack;
    shipTemplate: ShipUnitTemplate;
    isAboardShip: boolean;
    serverStationRoomEntry: string | null;
    serverShipCompartment: string | null;
    roomRevision?: number;
    ambient: DecodedRoomAmbient;
    berthDockedHulls?: ReadonlyArray<DockedHullSummary>;
    berthOwnHullName?: string | null;
    berthOwnHullDockedHere?: boolean;
    visibleActors: VisibleRoomActor[];
    actorSpeech: Record<string, { text: string; expiresAt: number }>;
    actorComposing: Record<string, boolean>;
    selfAvatar?: AvatarProfile | null;
    remoteAvatars?: Record<string, AvatarProfile>;
    roomMarkers?: ReadonlyArray<StageQuestMarker>;
    questRoomEntry?: string | null;
    questShipCompartment?: string | null;
    stowageCargoKg: number;
    holotankData: unknown;
    holotankLockSolution?: string | null;
    holotankLeadFlightMs?: number | null;
    holotankHullWrecked?: boolean;
    holotankDockingActive?: boolean;
    voyageTransit?: {
      origin: string | null;
      destination: string;
      progress01: number;
    } | null;
    orbitalMode?: {
      active: boolean;
      departureStartedAtMs: number | null;
      destination: string | null;
      progress01?: number;
      phases?: readonly FlightPhase[] | null;
      /** Whether her drive burns, on her passage or by the throttle. A departure burns by itself. */
      burning: boolean;
    };
  }): void {
    const {
      stationPack,
      shipTemplate,
      isAboardShip,
      serverStationRoomEntry,
      serverShipCompartment,
      roomRevision,
      ambient,
      berthDockedHulls,
      berthOwnHullName,
      berthOwnHullDockedHere,
      visibleActors,
      actorSpeech,
      actorComposing,
      selfAvatar,
      remoteAvatars,
      roomMarkers,
      questRoomEntry,
      questShipCompartment,
      stowageCargoKg,
      holotankData,
      holotankLockSolution,
      holotankLeadFlightMs,
      holotankHullWrecked,
      holotankDockingActive,
      voyageTransit,
      orbitalMode,
    } = params;

    const prevPackId = this.activeStationPack?.packId ?? null;
    const prevUnitId = this.activeShipTemplate?.unitId ?? null;
    const prevServerRoom = this.serverStationRoomEntry;
    const prevServerComp = this.serverShipCompartment;
    const wasAboard = this.isAboardShip;
    const firstSync = this.awaitingInitialRoomSync;
    const packSwitched = prevPackId !== null && prevPackId !== stationPack.packId;
    const unitChanged = prevUnitId !== null && prevUnitId !== shipTemplate.unitId;
    const modeChanged = wasAboard !== isAboardShip;

    const newSig = computePackGeometrySignature(stationPack);
    if (newSig !== this.builtStationSig) {
      // Preserve player's atlas position when live content pack geometry streams in for the same station
      const preserveAtlasPos =
        !firstSync && !wasAboard && !isAboardShip && !packSwitched && this.activeStationPack !== null;
      const savedAtlas = preserveAtlasPos
        ? worldToAtlas2D(
            this.playerGroup.position.x,
            this.playerGroup.position.z,
            this.originOffsetX,
            this.originOffsetZ,
          )
        : null;
      const savedY = this.playerGroup.position.y;
      this.buildStationWorld(stationPack, newSig);
      if (savedAtlas) {
        const remapped = this.atlasToWorld(savedAtlas.x, savedY, savedAtlas.y);
        this.playerGroup.position.copy(remapped);
      }
    } else {
      this.activeStationPack = stationPack;
    }

    const newShipSig = computeShipTemplateSignature(shipTemplate);
    const shipRebuilt = newShipSig !== this.builtShipSig;
    if (shipRebuilt) {
      this.buildShipInterior(shipTemplate, newShipSig);
    } else {
      this.activeShipTemplate = shipTemplate;
    }

    const wantOrbital = Boolean(isAboardShip && orbitalMode?.active);
    const orbitalChanged = wantOrbital !== this.orbitalModeActive;
    this.orbitalModeActive = wantOrbital;
    this.orbitalDepartureStartedAtMs = orbitalMode?.departureStartedAtMs ?? null;
    this.orbitalProgress01 = Math.max(0, Math.min(1, orbitalMode?.progress01 ?? 0));
    this.orbitalPhases = orbitalMode?.phases ?? null;
    this.orbitalBurning = orbitalMode?.burning ?? false;
    if (wantOrbital && !this.orbitalStageBuilt) {
      this.buildOrbitalTransitStage();
    }
    if (wantOrbital) {
      const elapsedDepSec =
        this.orbitalDepartureStartedAtMs !== null
          ? Math.max(0, (Date.now() - this.orbitalDepartureStartedAtMs) / 1000)
          : 999;
      const isDepartingNow = this.orbitalDepartureStartedAtMs !== null && elapsedDepSec < 10.5;
      const flip = classifyFlipBurnPhase(isDepartingNow, this.orbitalProgress01, this.orbitalPhases);
      this.orbitalTransitPhaseState = flip.phase;
      this.orbitalShipYawDegState = flip.yawDeg;
      if (this.orbitalShipGroup) {
        this.orbitalShipGroup.rotation.y = (flip.yawDeg * Math.PI) / 180;
      }
    }
    if (orbitalChanged) {
      this.scene.fog = wantOrbital ? null : this.interiorFog;
      this.camera.far = wantOrbital ? 1400 : 450;
      this.camera.updateProjectionMatrix();
      if (wantOrbital) {
        this.orbitalCamYawRad = 0.72;
        this.orbitalCamPitchRad = 0.26;
        this.orbitalCamDist = 26;
        if (this.focusedInteractable) {
          this.focusedInteractable = null;
          this.cb.onFocusedPromptChanged(null);
        }
      }
    }

    this.isAboardShip = isAboardShip;
    this.orbitalRoot.visible = wantOrbital;
    this.stationRoot.visible = !wantOrbital && !isAboardShip;
    this.shipRoot.visible = !wantOrbital && isAboardShip;
    this.actorsRoot.visible = !wantOrbital;
    this.playerGroup.visible = !wantOrbital;
    this.questWayfinderRoot.visible = !wantOrbital;

    const nowMs = performance.now();
    const roomEventArrived =
      roomRevision !== undefined
        ? roomRevision !== this.lastSyncedRoomRevision
        : serverStationRoomEntry !== prevServerRoom || serverShipCompartment !== prevServerComp;
    if (roomRevision !== undefined) {
      this.lastSyncedRoomRevision = roomRevision;
    }

    if (isAboardShip && serverShipCompartment) {
      const serverCompChanged = serverShipCompartment !== prevServerComp;
      const authoritativeEvent = firstSync || modeChanged || unitChanged || serverCompChanged || roomEventArrived;
      const shouldReconcile = authoritativeEvent || shipRebuilt;

      if (shouldReconcile) {
        const lp = this.tmpVecA.copy(this.playerGroup.position).sub(this.shipOrigin);
        const physComp = tryFindContainingCompartment(
          shipTemplate,
          lp,
          this.activeShipCompartment,
          0.55,
        );

        let ackTarget: string | null = null;
        let nextHopCmd: string | null = null;
        if (modeChanged || unitChanged) {
          this.navWalker.cancel();
        } else if (authoritativeEvent) {
          const allowAdvance = !firstSync && physComp !== null && physComp !== serverShipCompartment;
          const navRes = this.navWalker.onAuthoritativeRoomUpdate(
            "ship",
            serverShipCompartment,
            nowMs,
            allowAdvance,
          );
          ackTarget = navRes.acknowledgedTarget;
          nextHopCmd = navRes.nextHopToSend?.command ?? null;
        }

        this.awaitingInitialRoomSync = false;
        this.nextMoveStepAllowedAtMs = nowMs + 220;
        this.serverShipCompartment = serverShipCompartment;
        this.serverStationRoomEntry = null;

        const alreadyInComp =
          wasAboard && !firstSync && !unitChanged && physComp === serverShipCompartment;
        const walkedAhead =
          wasAboard &&
          !firstSync &&
          !unitChanged &&
          ackTarget === serverShipCompartment &&
          physComp !== null &&
          findShipExitPath(shipTemplate, serverShipCompartment, physComp).length > 0;

        this.activeShipCompartment = walkedAhead && physComp ? physComp : serverShipCompartment;
        if (!alreadyInComp && !walkedAhead) {
          const spawnYaw = serverShipCompartment === "bridge" ? 0 : Math.PI;
          this.teleportPlayer(this.getShipCompartmentSpawn(serverShipCompartment), spawnYaw);
        }
        this.cb.onPhysicalLocationChanged(this.activeShipCompartment);

        if (nextHopCmd) {
          this.nextMoveStepAllowedAtMs = nowMs + 350;
          this.cb.onSendCommand(nextHopCmd);
        }
      }
      if (this.airlockLeaveWi) {
        const wi = this.airlockLeaveWi;
        // On a pad nobody steps out, so the lock leads to the bay, or to the bridge of a ship with none.
        const lock = ambient.settledPad
          ? sealedLock(portRef(normalizePortVenueTarget(ambient.port) ?? "")?.name ?? "the site", shipTemplate.compartments.has("bay"))
          : null;
        wi.title = lock?.title ?? (ambient.docked ? `Disembark ${ambient.hullName ?? "Ship"} Ashore` : "Outer Airlock Sealed (Under Way)");
        wi.subtitle = lock ? `${lock.line} ${lock.ways[0]!.label}.` : LEAVE_SUBTITLE;
        wi.actionOrKey = lock?.ways[0]!.action ?? "+ship/leave";
      }
      this.updateCargoFill(Math.round(stowageCargoKg / 1000));
      this.updateHolotank(
        holotankData,
        voyageTransit ?? null,
        holotankLockSolution ?? null,
        holotankLeadFlightMs ?? null,
        holotankHullWrecked === true,
        holotankDockingActive === true,
      );
    } else if (!isAboardShip && serverStationRoomEntry) {
      this.bridgeHoloZoomLevel = 0;
      const serverRoomChanged = serverStationRoomEntry !== prevServerRoom;
      const shouldReconcile =
        firstSync || modeChanged || packSwitched || serverRoomChanged || roomEventArrived;

      if (shouldReconcile) {
        const physRoom = tryFindContainingRoomWithHysteresis(
          stationPack,
          this.playerGroup.position,
          this.originOffsetX,
          this.originOffsetZ,
          this.activeStationRoomEntry,
        );

        let ackTarget: string | null = null;
        let nextHopCmd: string | null = null;
        if (modeChanged || packSwitched) {
          this.navWalker.cancel();
        } else {
          const allowAdvance = !firstSync && physRoom !== null && physRoom !== serverStationRoomEntry;
          const navRes = this.navWalker.onAuthoritativeRoomUpdate(
            "station",
            serverStationRoomEntry,
            nowMs,
            allowAdvance,
          );
          ackTarget = navRes.acknowledgedTarget;
          nextHopCmd = navRes.nextHopToSend?.command ?? null;
        }

        this.awaitingInitialRoomSync = false;
        this.nextMoveStepAllowedAtMs = nowMs + 220;
        this.serverStationRoomEntry = serverStationRoomEntry;
        this.serverShipCompartment = null;

        const alreadyInRoom =
          !wasAboard && !firstSync && !packSwitched && physRoom === serverStationRoomEntry;
        const walkedAhead =
          !wasAboard &&
          !firstSync &&
          !packSwitched &&
          ackTarget === serverStationRoomEntry &&
          physRoom !== null &&
          areRoomsConnectedWithinHops(stationPack, serverStationRoomEntry, physRoom, 3);

        const activeRoom = walkedAhead && physRoom ? physRoom : serverStationRoomEntry;
        this.highlightStationRoom(activeRoom);
        if (!alreadyInRoom && !walkedAhead) {
          // Face North (`-Z`, `yaw = Math.PI`) in right-handed station coordinates
          this.teleportPlayer(this.getStationRoomSpawn(serverStationRoomEntry), Math.PI);
        }
        this.cb.onPhysicalLocationChanged(activeRoom);

        if (nextHopCmd) {
          this.nextMoveStepAllowedAtMs = nowMs + 350;
          this.cb.onSendCommand(nextHopCmd);
        }
      }
      this.updateBerthGalleryCradles(
        ambient,
        berthDockedHulls,
        berthOwnHullName,
        berthOwnHullDockedHere,
      );
    } else if (roomEventArrived || modeChanged || packSwitched || unitChanged) {
      this.navWalker.cancel();
    }

    const scopeKey = isAboardShip
      ? `ship:${shipTemplate.unitId}:${serverShipCompartment ?? "airlock"}`
      : `station:${stationPack.packId}:${serverStationRoomEntry ?? this.activeStationRoomEntry}`;
    if (selfAvatar) {
      this.syncPlayerAvatar(selfAvatar);
    }
    this.syncOccupants(
      scopeKey,
      visibleActors,
      actorSpeech,
      actorComposing,
      roomMarkers ?? [],
      remoteAvatars ?? {},
    );
    this.syncQuestWayfinder(
      isAboardShip,
      questRoomEntry ?? null,
      questShipCompartment ?? null,
    );
  }

  private syncQuestWayfinder(
    isAboardShip: boolean,
    targetRoomEntry: string | null,
    targetShipComp: string | null,
  ): void {
    const pack = this.activeStationPack;
    const shipTpl = this.activeShipTemplate;
    const fromRoom = this.activeStationRoomEntry ?? this.serverStationRoomEntry;
    const fromComp = this.activeShipCompartment ?? this.serverShipCompartment;
    const sig = isAboardShip
      ? shipTpl && targetShipComp && fromComp
        ? `ship:${shipTpl.unitId}:${fromComp}:${targetShipComp}`
        : ""
      : pack && targetRoomEntry && fromRoom
        ? `station:${pack.packId}:${fromRoom}:${targetRoomEntry}`
        : "";
    if (sig === this.questWayfinderSig) return;
    this.questWayfinderSig = sig;
    this.clearAndDisposeGroup(this.questWayfinderRoot);
    this.questWayfinderTargetRoom = null;
    this.questWayfinderHopCount = 0;

    let route: QuestWayfinderPath3D | null = null;
    if (isAboardShip) {
      if (shipTpl && targetShipComp && fromComp) {
        route = computeShipQuestWayfinderPoints(
          shipTpl,
          fromComp,
          targetShipComp,
          this.shipOrigin,
        );
      }
    } else if (pack && targetRoomEntry && fromRoom) {
      route = computeQuestWayfinderPoints(
        pack,
        fromRoom,
        targetRoomEntry,
        this.originOffsetX,
        this.originOffsetZ,
      );
    }
    if (!route) return;

    const lineGeo = new THREE.BufferGeometry().setFromPoints(route.points);
    const lineMat = new THREE.LineBasicMaterial({ color: 0xffd84d });
    const ribbon = new THREE.Line(lineGeo, lineMat);
    ribbon.name = "QuestWayfinderRibbon";
    this.questWayfinderRoot.add(ribbon);

    const dest = route.points[route.points.length - 1];
    if (dest) {
      const pillarGeo = new THREE.CylinderGeometry(0.18, 0.28, 3.2, 12);
      const pillarMat = new THREE.MeshBasicMaterial({
        color: 0xffd84d,
        transparent: true,
        opacity: 0.42,
      });
      const pillar = new THREE.Mesh(pillarGeo, pillarMat);
      pillar.name = "QuestWayfinderPillar";
      pillar.position.set(dest.x, dest.y + 1.5, dest.z);
      this.questWayfinderRoot.add(pillar);

      const ringGeo = new THREE.RingGeometry(0.75, 1.15, 24);
      const ringMat = new THREE.MeshBasicMaterial({
        color: 0xffe875,
        side: THREE.DoubleSide,
        transparent: true,
        opacity: 0.72,
      });
      const ring = new THREE.Mesh(ringGeo, ringMat);
      ring.name = "QuestWayfinderRing";
      ring.rotation.x = -Math.PI / 2;
      ring.position.set(dest.x, dest.y + 0.04, dest.z);
      this.questWayfinderRoot.add(ring);
    }

    this.questWayfinderTargetRoom = route.targetRoomEntry;
    this.questWayfinderHopCount = route.hopCount;
  }

  /** Read-only test inspection helper for the 3D golden quest wayfinder trail. */
  getQuestWayfinderForTest(): { targetRoom: string | null; hopCount: number; childCount: number } {
    return {
      targetRoom: this.questWayfinderTargetRoom,
      hopCount: this.questWayfinderHopCount,
      childCount: this.questWayfinderRoot.children.length,
    };
  }

  /** Read-only test inspection helper for a spawned actor's active quest marker. */
  getSpawnedActorQuestMarkerForTest(actorId: string): StageQuestMarker | null {
    return this.spawnedActors.get(actorId)?.questMarker ?? null;
  }

  /** Read-only test inspection helper for a spawned actor's interactable prompt. */
  getSpawnedActorInteractableForTest(actorId: string): WorldInteractable3D | null {
    return this.spawnedActors.get(actorId)?.interactable ?? null;
  }

  /** Read-only test inspection helper for ship-interior interactive consoles and props. */
  getShipInteractablesForTest(): ReadonlyArray<WorldInteractable3D> {
    return this.shipInteractables;
  }

  // -- Avatar & Occupants ---------------------------------------------------

  private buildPlayerAvatar(avatar?: AvatarProfile | null): void {
    const suit = createArticulatedSuitRig(0x365a82, 0x33ddff, avatar);
    this.playerGroup.add(suit.root);
    this.playerRig = suit;
    this.appliedSelfAvatarSig = avatar ? encodeAvatarSpec(avatar) : "";
  }

  private syncPlayerAvatar(avatar: AvatarProfile): void {
    const nextSig = encodeAvatarSpec(avatar);
    if (nextSig === this.appliedSelfAvatarSig) return;
    if (this.playerRig) {
      this.playerGroup.remove(this.playerRig.root);
      this.disposeSubtree(this.playerRig.root);
    }
    this.buildPlayerAvatar(avatar);
  }

  private createArticulatedSuit(
    suitHex: number,
    visorHex: number,
    avatar?: AvatarProfile | null,
  ): ArticulatedSuitRig {
    return createArticulatedSuitRig(suitHex, visorHex, avatar);
  }

  private pruneActorInteractable(actorId: string): void {
    const targetId = `actor:${actorId}`;
    for (const list of [this.interactables, this.shipInteractables]) {
      for (let i = list.length - 1; i >= 0; i--) {
        if (list[i]?.id === targetId) {
          list.splice(i, 1);
        }
      }
    }
    if (this.focusedInteractable?.id === targetId) {
      this.focusedInteractable = null;
      this.cb.onFocusedPromptChanged(null);
    }
  }

  private removeAndDisposeActor(rec: SpawnedActorRecord): void {
    this.actorsRoot.remove(rec.group);
    this.disposeSubtree(rec.group);
    this.actorsRoot.remove(rec.billboardSprite);
    this.disposeSubtree(rec.billboardSprite);
    rec.billboardTex.dispose();
    this.pruneActorInteractable(rec.id);
  }

  private clearAllActors(): void {
    for (const rec of this.spawnedActors.values()) {
      this.removeAndDisposeActor(rec);
    }
    this.spawnedActors.clear();
  }

  private syncOccupants(
    scopeKey: string,
    actors: VisibleRoomActor[],
    actorSpeech: Record<string, { text: string; expiresAt: number }>,
    actorComposing: Record<string, boolean>,
    roomMarkers: ReadonlyArray<StageQuestMarker>,
    remoteAvatars: Record<string, AvatarProfile> = {},
  ): void {
    if (scopeKey !== this.spawnedActorsScopeKey) {
      this.clearAllActors();
      this.spawnedActorsScopeKey = scopeKey;
    }

    const markerById = new Map<string, StageQuestMarker>();
    const markerByName = new Map<string, StageQuestMarker>();
    const keysById = new Map<string, Set<string>>();
    const keysByName = new Map<string, Set<string>>();
    for (const m of roomMarkers) {
      const qKey = m.questKey || `${m.marker}:${m.questTitle ?? ""}`;
      if (m.npcId) {
        const cur = markerById.get(m.npcId);
        if (!cur || questMarkerPriority(m.marker) < questMarkerPriority(cur.marker)) {
          markerById.set(m.npcId, m);
        }
        let set = keysById.get(m.npcId);
        if (!set) {
          set = new Set<string>();
          keysById.set(m.npcId, set);
        }
        set.add(qKey);
      }
      if (m.npcName) {
        const nameKey = m.npcName.toLowerCase();
        const cur = markerByName.get(nameKey);
        if (!cur || questMarkerPriority(m.marker) < questMarkerPriority(cur.marker)) {
          markerByName.set(nameKey, m);
        }
        let set = keysByName.get(nameKey);
        if (!set) {
          set = new Set<string>();
          keysByName.set(nameKey, set);
        }
        set.add(qKey);
      }
    }

    const seenIds = new Set<string>();
    const now = Date.now();

    actors.forEach((act, idx) => {
      seenIds.add(act.id);
      const spot = this.computeActorStandSpot(idx);
      const safeBounds = this.computeCurrentRoomSafeBounds();
      const actNameLow = act.name.toLowerCase();
      const byId = markerById.get(act.id) ?? null;
      const byName = markerByName.get(actNameLow) ?? null;
      const qMarker =
        byId && byName
          ? questMarkerPriority(byName.marker) < questMarkerPriority(byId.marker)
            ? byName
            : byId
          : (byId ?? byName);
      const distinctKeys = new Set<string>([
        ...(keysById.get(act.id) ?? []),
        ...(keysByName.get(actNameLow) ?? []),
      ]);
      const extraQuestCount = Math.max(0, distinctKeys.size - 1);
      const prompt = formatActorInteractPrompt(
        act.name,
        act.isNpc,
        act.shortDesc,
        qMarker,
        extraQuestCount,
      );

      const remoteAvatar = !act.isNpc ? (remoteAvatars[act.id] ?? null) : null;
      const desiredAvatarSig = remoteAvatar ? encodeAvatarSpec(remoteAvatar) : "";

      const existing = this.spawnedActors.get(act.id);
      if (existing) {
        existing.actor = act;
        existing.targetPos.copy(spot);
        existing.safeBounds = safeBounds;
        existing.questMarker = qMarker;
        if (!act.isNpc && (existing.avatarSig ?? "") !== desiredAvatarSig) {
          const prevPos = existing.group.position.clone();
          const prevYaw = existing.group.rotation.y;
          this.actorsRoot.remove(existing.group);
          this.disposeSubtree(existing.group);
          let rHash = 2166136261;
          for (let ci = 0; ci < act.name.length; ci++) {
            rHash = Math.imul(rHash ^ act.name.charCodeAt(ci), 16777619) >>> 0;
          }
          const rSuitCol = new THREE.Color().setHSL((rHash % 360) / 360, 0.42, 0.42).getHex();
          const nextSuit = this.createArticulatedSuit(rSuitCol, 0x55ff99, remoteAvatar);
          nextSuit.root.position.copy(prevPos);
          nextSuit.root.rotation.y = prevYaw;
          this.actorsRoot.add(nextSuit.root);
          existing.group = nextSuit.root;
          existing.rig = nextSuit;
          existing.interactable.meshTargets = [nextSuit.root];
          existing.avatarSig = desiredAvatarSig;
        }
        const promptChanged =
          existing.interactable.title !== prompt.title ||
          existing.interactable.subtitle !== prompt.subtitle;
        existing.interactable.title = prompt.title;
        existing.interactable.subtitle = prompt.subtitle;
        if (existing.interactable.npcMeta) {
          existing.interactable.npcMeta.questMarker = qMarker ?? undefined;
        }
        if (promptChanged && this.focusedInteractable?.id === existing.interactable.id) {
          this.cb.onFocusedPromptChanged({
            title: `[E] ${existing.interactable.title}`,
            subtitle: existing.interactable.subtitle,
          });
        }
        this.refreshActorBillboard(existing, act, actorSpeech, actorComposing, now);
        return;
      }

      let hash = 2166136261;
      for (let i = 0; i < act.name.length; i++) {
        hash = Math.imul(hash ^ act.name.charCodeAt(i), 16777619) >>> 0;
      }
      const hue = (hash % 360) / 360;
      const suitCol = new THREE.Color().setHSL(hue, 0.42, 0.42).getHex();
      const visorCol = act.isNpc ? 0xffb844 : 0x55ff99;
      const suit = this.createArticulatedSuit(suitCol, visorCol, remoteAvatar);
      suit.root.position.copy(spot);
      suit.root.rotation.y = Math.PI;

      const canvas = document.createElement("canvas");
      canvas.width = 384;
      canvas.height = 224;
      const tex = new THREE.CanvasTexture(canvas);
      tex.colorSpace = THREE.SRGBColorSpace;
      const spriteMat = new THREE.SpriteMaterial({ map: tex, transparent: true, depthTest: true });
      const sprite = new THREE.Sprite(spriteMat);
      sprite.scale.set(2.9, 1.69, 1);
      sprite.position.set(spot.x, spot.y + 2.45, spot.z);

      // Add `suit.root` directly to `actorsRoot` so `actorsRoot.remove(rec.group)` always removes it cleanly (`W3D-C1`).
      this.actorsRoot.add(suit.root);
      this.actorsRoot.add(sprite);

      // Register click/[E] interactable on actor mesh
      const actorWi: WorldInteractable3D = {
        id: `actor:${act.id}`,
        kind: "npc",
        title: prompt.title,
        subtitle: prompt.subtitle,
        actionOrKey: act.name,
        npcMeta: {
          id: act.id,
          name: act.name,
          bio: act.shortDesc,
          isNpc: act.isNpc,
          questMarker: qMarker ?? undefined,
        },
        worldPos: spot.clone(),
        maxDistance: 4.2,
        meshTargets: [suit.root],
      };
      if (this.isAboardShip) this.shipInteractables.push(actorWi);
      else this.interactables.push(actorWi);

      let actorSeed = 2166136261;
      const seedStr = `${act.id}:${act.name}`;
      for (let ci = 0; ci < seedStr.length; ci++) {
        actorSeed = Math.imul(actorSeed ^ seedStr.charCodeAt(ci), 16777619) >>> 0;
      }
      const rec: SpawnedActorRecord = {
        id: act.id,
        name: act.name,
        isNpc: act.isNpc,
        actor: act,
        group: suit.root,
        rig: suit,
        targetPos: spot.clone(),
        walkPhase: 0,
        idlePhase: (actorSeed % 628) * 0.01,
        locoBlend: 0,
        turnRateRadPerSec: 0,
        idleFidget: "none",
        idleFidgetCooldown: 2.2 + (actorSeed % 35) * 0.14,
        idleFidgetElapsed: 0,
        idleFidgetDuration: 0,
        idleFidgetBlend: 0,
        nextIdleFidgetIdx: actorSeed % 3,
        billboardSprite: sprite,
        billboardTex: tex,
        billboardCanvas: canvas,
        lastRenderedLabel: "",
        speechExpiresAt: 0,
        lastIsTyping: false,
        questMarker: qMarker,
        interactable: actorWi,
        safeBounds,
        avatarSig: desiredAvatarSig,
      };
      this.spawnedActors.set(act.id, rec);
      this.refreshActorBillboard(rec, act, actorSpeech, actorComposing, now);
    });

    for (const [id, rec] of [...this.spawnedActors.entries()]) {
      if (!seenIds.has(id)) {
        this.removeAndDisposeActor(rec);
        this.spawnedActors.delete(id);
      }
    }
  }

  private refreshActorBillboard(
    rec: SpawnedActorRecord,
    act: VisibleRoomActor,
    actorSpeech: Record<string, { text: string; expiresAt: number }>,
    actorComposing: Record<string, boolean>,
    nowMs: number,
  ): void {
    const lowerName = act.name.toLowerCase();
    const sp = Object.hasOwn(actorSpeech, act.id)
      ? actorSpeech[act.id]
      : Object.hasOwn(actorSpeech, lowerName)
        ? actorSpeech[lowerName]
        : undefined;
    const activeSpeech = sp && sp.expiresAt > nowMs ? sp.text : "";
    const isTyping = Boolean(
      (Object.hasOwn(actorComposing, act.id) && actorComposing[act.id]) ||
        (Object.hasOwn(actorComposing, lowerName) && actorComposing[lowerName]),
    );
    rec.speechExpiresAt = activeSpeech && sp ? sp.expiresAt : 0;
    rec.lastIsTyping = isTyping;
    this.renderActorBillboard(rec, act, activeSpeech, isTyping);
  }

  private renderActorBillboard(
    rec: SpawnedActorRecord,
    act: VisibleRoomActor,
    activeSpeech: string,
    isTyping: boolean,
  ): void {
    const bubble = activeSpeech || (isTyping ? "..." : "");
    const qm = rec.questMarker;
    const qSig = qm ? `${qm.marker}:${qm.symbol}` : "";
    const sig = `${act.name}|${act.isNpc ? "N" : "P"}|${qSig}|${bubble}`;
    if (sig === rec.lastRenderedLabel) return;
    rec.lastRenderedLabel = sig;
    if (this.headlessDom) return;

    const ctx = rec.billboardCanvas.getContext("2d");
    if (!ctx) return;
    const W = rec.billboardCanvas.width;
    const H = rec.billboardCanvas.height;
    ctx.clearRect(0, 0, W, H);

    // WoW-style overhead glowing NPC Marker emblem (`!` gold, `?` gold turn-in, `!` coral recover-rig, `?` silver in-progress, `$` emerald passenger, `#` cyan crew)
    if (qm) {
      const recover = qm.marker === "recover";
      const gold = qm.marker === "available" || qm.marker === "turn_in";
      const passenger = qm.marker === "passenger";
      const crewHire = qm.marker === "crew_hire";
      const cx = bubble ? W - 36 : W * 0.5;
      const cy = bubble ? 30 : 72;
      const rad = bubble ? 22 : 30;

      // Soft outer halo
      ctx.save();
      ctx.beginPath();
      ctx.arc(cx, cy, rad + 10, 0, Math.PI * 2);
      ctx.fillStyle = recover
        ? "rgba(248, 113, 113, 0.34)"
        : gold
          ? "rgba(255, 214, 48, 0.30)"
          : passenger
            ? "rgba(52, 211, 153, 0.30)"
            : crewHire
              ? "rgba(56, 189, 248, 0.30)"
              : "rgba(160, 186, 212, 0.22)";
      ctx.fill();

      // Core crest disc
      ctx.beginPath();
      ctx.arc(cx, cy, rad, 0, Math.PI * 2);
      ctx.fillStyle = recover
        ? "#f87171"
        : gold
          ? "#ffd633"
          : passenger
            ? "#34d399"
            : crewHire
              ? "#38bdf8"
              : "#8fa2b8";
      ctx.fill();
      ctx.lineWidth = 3;
      ctx.strokeStyle = recover
        ? "#fecaca"
        : gold
          ? "#fff5bd"
          : passenger
            ? "#d1fae5"
            : crewHire
              ? "#e0f2fe"
              : "#d8e4f0";
      ctx.stroke();

      // Bold `!`, `?`, `$`, or `#` symbol
      ctx.fillStyle = recover
        ? "#450a0a"
        : gold
          ? "#2b1900"
          : passenger
            ? "#052e16"
            : crewHire
              ? "#082f49"
              : "#121a24";
      ctx.font = `900 ${bubble ? 28 : 40}px ui-sans-serif, system-ui, sans-serif`;
      ctx.textAlign = "center";
      ctx.textBaseline = "middle";
      ctx.fillText(qm.symbol, cx, cy + 2);
      ctx.restore();
    }

    if (bubble) {
      const clipped = bubble.length > 92 ? `${bubble.slice(0, 89)}…` : bubble;
      const rightPad = qm ? 68 : 14;
      ctx.fillStyle = "rgba(10, 18, 30, 0.88)";
      ctx.strokeStyle = "rgba(255, 226, 130, 0.75)";
      ctx.lineWidth = 2;
      ctx.beginPath();
      ctx.roundRect(14, 38, W - 14 - rightPad, 96, 10);
      ctx.fill();
      ctx.stroke();

      ctx.fillStyle = "#fff2a8";
      ctx.font = "16px ui-sans-serif, system-ui, sans-serif";
      ctx.textAlign = "center";
      const words = clipped.split(/\s+/);
      const lines: string[] = [];
      let cur = "";
      for (const w of words) {
        const test = cur ? `${cur} ${w}` : w;
        if (test.length > 32 && cur) {
          lines.push(cur);
          cur = w;
        } else {
          cur = test;
        }
      }
      if (cur) lines.push(cur);
      const bx = 14 + (W - 14 - rightPad) * 0.5;
      lines.slice(0, 3).forEach((ln, idx) => {
        ctx.fillText(ln, bx, 66 + idx * 22);
      });
    }

    // Nameplate pill at bottom
    ctx.fillStyle = "rgba(8, 14, 24, 0.84)";
    ctx.beginPath();
    ctx.roundRect(44, 150, W - 88, 58, 8);
    ctx.fill();
    if (qm && (qm.marker === "available" || qm.marker === "turn_in" || qm.marker === "recover")) {
      ctx.strokeStyle =
        qm.marker === "recover" ? "rgba(248, 113, 113, 0.88)" : "rgba(255, 214, 64, 0.82)";
      ctx.lineWidth = 2;
      ctx.stroke();
    }

    ctx.fillStyle = "#ffffff";
    ctx.font = "bold 20px ui-sans-serif, system-ui, sans-serif";
    ctx.textAlign = "center";
    ctx.fillText(act.name, W * 0.5, 176);

    ctx.fillStyle = qm
      ? qm.marker === "recover"
        ? "#fca5a5"
        : qm.marker === "in_progress"
          ? "#b8cde0"
          : "#ffdd55"
      : act.isNpc
        ? "#88ccff"
        : "#66eeaa";
    ctx.font = "bold 14px ui-monospace, monospace";
    const subTag = qm
      ? qm.marker === "recover"
        ? "[!] RECOVER RIG FIRST"
        : qm.marker === "turn_in"
          ? "[?] TURN IN QUEST"
          : qm.marker === "available"
            ? "[!] QUEST AVAILABLE"
            : "[?] QUEST IN PROGRESS"
      : act.isNpc
        ? "[NPC]"
        : "[CREW / PILOT]";
    ctx.fillText(subTag, W * 0.5, 198);

    rec.billboardTex.needsUpdate = true;
  }

  private computeActorStandSpot(idx: number): THREE.Vector3 {
    if (this.isAboardShip && this.activeShipTemplate) {
      const comp =
        resolveCompartmentDef(this.activeShipTemplate, this.serverShipCompartment) ??
        this.activeShipTemplate.compartments.get("airlock")!;
      const floorY = comp.localCenter.y - comp.localSize.y * 0.5;
      const maxX = Math.max(0.85, comp.localSize.x * 0.5 - 0.95);
      const maxZ = Math.max(0.85, comp.localSize.z * 0.5 - 1.1);
      const side = idx % 2 === 0 ? 1 : -1;
      // Keep Bridge crew strictly in the wide side aisles clear of the central holotank pedestal & helm couch
      const minBridgeX = comp.id === "bridge" ? Math.min(maxX, 1.65) : 1.35;
      const xOff = Math.max(-maxX, Math.min(maxX, side * (minBridgeX + Math.floor(idx / 2) * 0.45)));
      const zOff =
        comp.id === "bridge"
          ? Math.max(-maxZ, Math.min(maxZ, -1.35 + (idx % 3) * 1.15))
          : Math.max(-maxZ, Math.min(maxZ, ((idx % 3) - 1) * 1.15));
      return new THREE.Vector3(
        this.shipOrigin.x + comp.localCenter.x + xOff,
        this.shipOrigin.y + floorY,
        this.shipOrigin.z + comp.localCenter.z + zOff,
      );
    }

    const pack = this.activeStationPack;
    const room =
      pack?.rooms.get(this.serverStationRoomEntry ?? this.activeStationRoomEntry) ??
      pack?.rooms.values().next().value;
    if (!pack || !room) return new THREE.Vector3(0, 6, 0);

    const elev = getFloorElevationY(pack, room.floorIndex);
    const centerPos = this.atlasToWorld(
      (room.minX + room.maxX) * 0.5,
      elev,
      (room.minY + room.maxY) * 0.5,
    );
    const halfW = Math.max(1.5, (room.maxX - room.minX) * 0.5 - 2.2);
    const halfD = Math.max(1.5, (room.maxY - room.minY) * 0.5 - 2.2);
    const angle = idx * 1.35 + 0.6;
    const rad = Math.min(halfW, halfD, 2.8 + (idx % 3) * 1.1);
    return new THREE.Vector3(
      centerPos.x + Math.cos(angle) * rad,
      elev,
      centerPos.z + Math.sin(angle) * rad,
    );
  }

  private computeCurrentRoomSafeBounds(): SpawnedActorRecord["safeBounds"] {
    if (this.isAboardShip && this.activeShipTemplate) {
      const comp =
        resolveCompartmentDef(this.activeShipTemplate, this.serverShipCompartment) ??
        this.activeShipTemplate.compartments.get("airlock")!;
      return {
        minX: this.shipOrigin.x + comp.localCenter.x - comp.localSize.x * 0.5,
        maxX: this.shipOrigin.x + comp.localCenter.x + comp.localSize.x * 0.5,
        minZ: this.shipOrigin.z + comp.localCenter.z - comp.localSize.z * 0.5,
        maxZ: this.shipOrigin.z + comp.localCenter.z + comp.localSize.z * 0.5,
        margin: 1.05,
      };
    }
    const pack = this.activeStationPack;
    const room = pack?.rooms.get(this.serverStationRoomEntry ?? this.activeStationRoomEntry);
    if (!pack || !room) {
      return { minX: -100, maxX: 100, minZ: -100, maxZ: 100, margin: 1.4 };
    }
    return {
      minX: room.minX + this.originOffsetX,
      maxX: room.maxX + this.originOffsetX,
      minZ: this.atlasZ(room.maxY),
      maxZ: this.atlasZ(room.minY),
      margin: 1.5,
    };
  }

  // -- Station World Builder ------------------------------------------------

  private buildStationWorld(pack: AtlasNeighborhoodPack, sig: string): void {
    this.activeStationPack = pack;
    this.builtStationSig = sig;

    this.clearAndDisposeGroup(this.stationRoot);
    this.roomLights.clear();
    this.wallObstacles.length = 0;
    this.stationStairs.length = 0;
    // Preserve live actor interactables? Rebuilding station clears station fixtures, re-keep spawned actors in syncOccupants.
    for (let i = this.interactables.length - 1; i >= 0; i--) {
      if (!this.interactables[i]?.id.startsWith("actor:")) {
        this.interactables.splice(i, 1);
      }
    }
    this.cradleSignSprites = [];
    this.cradleHullGroups = [];
    this.viewPlanets = [];
    this.airlockBoardWi = null;

    const center = getPackBoundsCenter2D(pack);
    this.originOffsetX = -center.x;
    this.originOffsetZ = -center.y;
    this.activeStationRoomEntry = getDefaultSpawnRoomEntry(pack);

    const tex = getOrBuildProceduralTextures();
    const isRock =
      pack.packId.includes("stickney") ||
      pack.packId.includes("kirkwood") ||
      pack.packId.includes("voltaire");

    const { horizontalDoors, verticalDoors, interFloorExits } = computeDoorwaysAndStairs(pack);

    let maxFloorIdx = 0;
    for (const r of pack.rooms.values()) {
      if (r.floorIndex > maxFloorIdx) maxFloorIdx = r.floorIndex;
    }

    for (const room of pack.rooms.values()) {
      this.buildStationRoom(
        room,
        pack,
        tex,
        isRock,
        maxFloorIdx,
        horizontalDoors,
        verticalDoors,
        interFloorExits,
      );
    }

    this.buildStationStairs(pack, interFloorExits, tex);
    this.buildStationDesksAndPods(pack);
    if (pack.packId !== "neighborhood.ooc_area") {
      this.buildExteriorBerthCradles(pack);
    }
  }

  private atlasZ(ay: number): number {
    return -(ay + this.originOffsetZ);
  }

  private atlasToWorld(ax: number, elevY: number, ay: number): THREE.Vector3 {
    const p = atlasToWorldPos(ax, elevY, ay, this.originOffsetX, this.originOffsetZ);
    return new THREE.Vector3(p.x, p.y, p.z);
  }

  private buildStationRoom(
    room: AtlasRoomDef,
    pack: AtlasNeighborhoodPack,
    tex: SharedPbrTextures,
    isRock: boolean,
    maxFloorIdx: number,
    hDoors: HorizontalDoorDef[],
    vDoors: VerticalDoorDef[],
    interFloorExits: AtlasExitDef[],
  ): void {
    const elev = getFloorElevationY(pack, room.floorIndex);
    const height = getFloorHeight(pack, room.floorIndex);
    const w = room.maxX - room.minX;
    const d = room.maxY - room.minY;
    const roomMinX = room.minX + this.originOffsetX;
    const roomMaxX = room.maxX + this.originOffsetX;
    const roomMinZ = this.atlasZ(room.maxY);
    const roomMaxZ = this.atlasZ(room.minY);
    const cx = (roomMinX + roomMaxX) * 0.5;
    const cz = (roomMinZ + roomMaxZ) * 0.5;
    const isGallery = room.entryId.includes("berth_gallery");

    const floorMat = new THREE.MeshStandardMaterial({
      color: isRock ? 0x6f6860 : 0x6c7a8c,
      map: cloneRepeatTex(tex.deckMap, w / 3.2, d / 3.2),
      normalMap: cloneRepeatTex(tex.deckNormal, w / 3.2, d / 3.2),
      roughness: 0.62,
      metalness: 0.38,
    });

    // Cut stairwell opening ONLY when this room is the UPPER end of an inter-floor exit (`W3D-H3`),
    // using the exact authored `portal.at` placement clamped inside upper ∩ lower footprints.
    let stairCut: RectXZ | null = null;
    for (const ex of interFloorExits) {
      const placement = computeInterFloorStairPlacement(pack, ex);
      if (placement && placement.upperRoomId === room.entryId) {
        stairCut = {
          minX: placement.cutMinAx + this.originOffsetX,
          maxX: placement.cutMaxAx + this.originOffsetX,
          minZ: this.atlasZ(placement.cutMaxAy),
          maxZ: this.atlasZ(placement.cutMinAy),
        };
        break;
      }
    }
    this.addSlabWithCutout(
      this.stationRoot,
      elev - 0.14,
      0.28,
      roomMinX,
      roomMaxX,
      roomMinZ,
      roomMaxZ,
      stairCut,
      floorMat,
    );

    const ceilMat = new THREE.MeshStandardMaterial({
      color: 0x4f5a68,
      map: cloneRepeatTex(tex.ceilingMap, w / 4.0, d / 4.0),
      roughness: 0.88,
      metalness: 0.16,
    });
    if (elev > 0.5) {
      this.addSlabWithCutout(
        this.stationRoot,
        elev - 0.30,
        0.05,
        roomMinX,
        roomMaxX,
        roomMinZ,
        roomMaxZ,
        stairCut,
        ceilMat,
      );
    }
    if (room.floorIndex >= maxFloorIdx || isGallery) {
      this.addBox(this.stationRoot, new THREE.Vector3(cx, elev + height + 0.08, cz), new THREE.Vector3(w, 0.16, d), ceilMat, false);
    }

    const wallMat = new THREE.MeshStandardMaterial({
      color: isRock ? 0x7d7268 : 0x748294,
      map: cloneRepeatTex(isRock ? tex.rockMap : tex.bulkheadMap, Math.max(1, w / 4.2), 1),
      normalMap: isRock ? null : cloneRepeatTex(tex.bulkheadNormal, Math.max(1, w / 4.2), 1),
      roughness: 0.68,
      metalness: 0.32,
    });

    // The walls end 5 cm inside the slab of a floor above: level with its top they would flicker through it.
    const floorAbove = [...pack.rooms.values()].some(
      (o) =>
        o.floorIndex === room.floorIndex + 1 &&
        (room.minX + room.maxX) * 0.5 >= o.minX &&
        (room.minX + room.maxX) * 0.5 <= o.maxX &&
        (room.minY + room.maxY) * 0.5 >= o.minY &&
        (room.minY + room.maxY) * 0.5 <= o.maxY,
    );
    const wallTop = floorAbove ? height - 0.05 : height;

    // The berth gallery of any port has one window along its whole south wall. Every other room has those of its pack.
    const viewWindows = windowsOfRoom(pack, room, wallTop);
    const windows = [...viewWindows];
    if (isGallery) {
      windows.push({
        alongX: true, wall: room.minY, inward: 1, from: room.minX, to: room.maxX, bottom: 0.84, top: height - 0.64,
      });
      this.buildGalleryAirlock(room, elev);
    }
    for (const win of windows) this.buildWindow(win, elev, wallTop);
    // One view behind each wall that has a window.
    for (const side of ["n", "s", "w", "e"]) {
      const wall = viewWindows.filter((w) => (w.alongX ? (w.inward < 0 ? "n" : "s") : w.inward < 0 ? "e" : "w") === side);
      if (wall.length > 0) this.buildWindowView(wall, elev, pack.packId);
    }

    // North wall (maxY -> roomMinZ) & South wall (minY -> roomMaxZ)
    this.buildHorizontalWall(room, room.maxY, elev, wallTop, wallMat, hDoors, windows);
    this.buildHorizontalWall(room, room.minY, elev, wallTop, wallMat, hDoors, windows);

    // West wall (minX) & East wall (maxX)
    this.buildVerticalWall(room, room.minX, elev, wallTop, wallMat, vDoors, windows);
    this.buildVerticalWall(room, room.maxX, elev, wallTop, wallMat, vDoors, windows);

    // Recessed ceiling luminaire + room point light
    const lightHex = room.lighting === "warm" ? 0xffd2a0 : isGallery ? 0xaad8ff : 0xdbeeff;
    const housingMat = new THREE.MeshStandardMaterial({ color: 0x1a2028, roughness: 0.6, metalness: 0.5 });
    const diffMat = new THREE.MeshStandardMaterial({ color: lightHex, emissive: lightHex, emissiveIntensity: 1.8 });
    this.addBox(this.stationRoot, new THREE.Vector3(cx, elev + height - 0.05, cz), new THREE.Vector3(0.85, 0.08, 2.4), housingMat, false);
    this.addBox(this.stationRoot, new THREE.Vector3(cx, elev + height - 0.09, cz), new THREE.Vector3(0.55, 0.04, 2.1), diffMat, false);

    const pt = new THREE.PointLight(lightHex, 2.2, Math.max(w, d) * 1.15, 1.3);
    pt.position.set(cx, elev + height - 0.55, cz);
    this.stationRoot.add(pt);
    this.roomLights.set(room.entryId, pt);

    // Diegetic Room Status Board on North wall (roomMinZ), facing South (+Z, yaw=0) into the room. Where the north
    // wall is glass it hangs on the south wall and faces north.
    const boardX = cx;
    const northIsGlass = viewWindows.some((w) => w.alongX && w.inward < 0);
    const boardWallY = northIsGlass ? room.minY : room.maxY;
    const hasBoardDoorCenter = hDoors.some(
      (hd) => hd.floor === room.floorIndex && Math.abs(hd.yWall - boardWallY) < 0.3 && Math.abs(hd.centerX + this.originOffsetX - boardX) < 3.5,
    );
    const placedBoardX = hasBoardDoorCenter ? cx - Math.min(6, w * 0.28) : cx;
    this.buildDiegeticWallSign(
      this.stationRoot,
      `${room.name.toUpperCase()}\n${room.shortDesc}`,
      new THREE.Vector3(placedBoardX, elev + 2.35, northIsGlass ? roomMaxZ - 0.16 : roomMinZ + 0.16),
      northIsGlass ? Math.PI : 0,
      3.8,
      1.35,
    );

    // The details of a room with a view are what can be seen through its windows: a label at the glass for each.
    const detailKeys = Object.keys(room.details);
    if (viewWindows.length > 0) {
      const glass = viewWindows.reduce((sum, w) => sum + w.to - w.from, 0);
      detailKeys.forEach((kw, idx) => {
        let left = (glass * (idx + 0.5)) / detailKeys.length;
        const w = viewWindows.find((o) => {
          if (left <= o.to - o.from) return true;
          left -= o.to - o.from;
          return false;
        });
        if (!w) return;
        this.buildObservationPlaque(this.stationRoot, kw, room.details[kw] ?? "", this.atWindow(w, w.from + left, elev, 0.45), false, true);
      });
      return;
    }

    // Detail plaques (>= 3.6m spacing)
    detailKeys.slice(0, 4).forEach((kw, idx) => {
      const px = room.minX + 3.2 + idx * 4.0;
      if (px > room.maxX - 2.5) return;
      const worldPos = this.atlasToWorld(px, elev, room.maxY - 1.25);
      this.buildObservationPlaque(this.stationRoot, kw, room.details[kw] ?? "", worldPos, false);
    });
  }

  private buildHorizontalWall(
    room: AtlasRoomDef,
    yAtlas: number,
    elev: number,
    height: number,
    mat: THREE.Material,
    hDoors: HorizontalDoorDef[],
    windows: RoomWindow[],
  ): void {
    const doorHalfW = 1.65;
    const doors = hDoors
      .filter(
        (d) =>
          d.floor === room.floorIndex &&
          Math.abs(d.yWall - yAtlas) < 0.3 &&
          d.centerX > room.minX + 1 &&
          d.centerX < room.maxX - 1,
      )
      .map((d) => ({ from: d.centerX - doorHalfW, to: d.centerX + doorHalfW, door: true }));
    const openings = [...doors, ...windows.filter((w) => w.alongX && w.wall === yAtlas).map((w) => ({ ...w, door: false }))]
      .sort((a, b) => a.from - b.from);

    const doorH = Math.min(2.9, height - 0.4);
    const wz = this.atlasZ(yAtlas);
    let curX = room.minX;

    for (const gap of openings) {
      const segEnd = gap.from;
      if (segEnd - curX > 0.2) {
        const sw = segEnd - curX;
        const scx = (curX + segEnd) * 0.5 + this.originOffsetX;
        this.addBox(this.stationRoot, new THREE.Vector3(scx, elev + height * 0.5, wz), new THREE.Vector3(sw, height, 0.26), mat, true);
      }
      if (gap.door && height - doorH > 0.2) {
        const lh = height - doorH;
        this.addBox(
          this.stationRoot,
          new THREE.Vector3((gap.from + gap.to) * 0.5 + this.originOffsetX, elev + doorH + lh * 0.5, wz),
          new THREE.Vector3(doorHalfW * 2, lh, 0.26),
          mat,
          false,
        );
      }
      curX = gap.to;
    }

    if (room.maxX - curX > 0.2) {
      const sw = room.maxX - curX;
      const scx = (curX + room.maxX) * 0.5 + this.originOffsetX;
      this.addBox(this.stationRoot, new THREE.Vector3(scx, elev + height * 0.5, wz), new THREE.Vector3(sw, height, 0.26), mat, true);
    }
  }

  private buildVerticalWall(
    room: AtlasRoomDef,
    xAtlas: number,
    elev: number,
    height: number,
    mat: THREE.Material,
    vDoors: VerticalDoorDef[],
    windows: RoomWindow[],
  ): void {
    const doorHalfW = 1.65;
    const doors = vDoors
      .filter(
        (d) =>
          d.floor === room.floorIndex &&
          Math.abs(d.xWall - xAtlas) < 0.3 &&
          d.centerY > room.minY + 1 &&
          d.centerY < room.maxY - 1,
      )
      .map((d) => ({ from: d.centerY - doorHalfW, to: d.centerY + doorHalfW, door: true }));
    const openings = [...doors, ...windows.filter((w) => !w.alongX && w.wall === xAtlas).map((w) => ({ ...w, door: false }))]
      .sort((a, b) => a.from - b.from);

    const doorH = Math.min(2.9, height - 0.4);
    const wx = xAtlas + this.originOffsetX;
    let curY = room.minY;

    for (const gap of openings) {
      const segEnd = gap.from;
      if (segEnd - curY > 0.2) {
        const sd = segEnd - curY;
        const scz = this.atlasZ((curY + segEnd) * 0.5);
        this.addBox(this.stationRoot, new THREE.Vector3(wx, elev + height * 0.5, scz), new THREE.Vector3(0.26, height, sd), mat, true);
      }
      if (gap.door && height - doorH > 0.2) {
        const lh = height - doorH;
        this.addBox(
          this.stationRoot,
          new THREE.Vector3(wx, elev + doorH + lh * 0.5, this.atlasZ((gap.from + gap.to) * 0.5)),
          new THREE.Vector3(0.26, lh, doorHalfW * 2),
          mat,
          false,
        );
      }
      curY = gap.to;
    }

    if (room.maxY - curY > 0.2) {
      const sd = room.maxY - curY;
      const scz = this.atlasZ((curY + room.maxY) * 0.5);
      this.addBox(this.stationRoot, new THREE.Vector3(wx, elev + height * 0.5, scz), new THREE.Vector3(0.26, height, sd), mat, true);
    }
  }

  /** A point `inM` metres into the room from the wall of the window, or outside it if negative. */
  private atWindow(w: RoomWindow, along: number, y: number, inM: number): THREE.Vector3 {
    const across = w.wall + w.inward * inM;
    return w.alongX ? this.atlasToWorld(along, y, across) : this.atlasToWorld(across, y, along);
  }

  /** Framed glass with its sill, lintel and the guardrail inside. */
  private buildWindow(w: RoomWindow, elev: number, wallTop: number): void {
    const span = w.to - w.from;
    const mid = (w.from + w.to) * 0.5;
    const size = (length: number, height: number, depth: number) =>
      w.alongX ? new THREE.Vector3(length, height, depth) : new THREE.Vector3(depth, height, length);
    const frameMat = new THREE.MeshStandardMaterial({ color: 0x2c3644, roughness: 0.45, metalness: 0.65 });
    const railMat = new THREE.MeshStandardMaterial({ color: 0x8090a4, roughness: 0.35, metalness: 0.78 });
    const glassMat = new THREE.MeshPhysicalMaterial({
      color: 0x88c8ff,
      transparent: true,
      opacity: 0.14,
      roughness: 0.15,
      metalness: 0.05,
    });

    if (w.bottom > 0.05) {
      this.addBox(this.stationRoot, this.atWindow(w, mid, elev + w.bottom * 0.5, 0), size(span, w.bottom, 0.28), frameMat, true);
    }
    if (wallTop - w.top > 0.05) {
      this.addBox(this.stationRoot, this.atWindow(w, mid, elev + (w.top + wallTop) * 0.5, 0), size(span, wallTop - w.top, 0.28), frameMat, false);
    }
    this.addBox(this.stationRoot, this.atWindow(w, mid, elev + (w.bottom + w.top) * 0.5, 0), size(span, w.top - w.bottom, 0.08), glassMat, true);

    // Brushed-steel stanchion handrail inside the room
    this.addBox(this.stationRoot, this.atWindow(w, mid, elev + 1.02, 0.85), size(Math.max(0.5, span - 2.0), 0.06, 0.06), railMat, false);
    const stanchions = Math.max(4, Math.floor(span / 6));
    for (let i = 0; i <= stanchions; i++) {
      const at = w.from + 1.0 + (Math.max(0.5, span - 2.0) * i) / stanchions;
      this.addBox(this.stationRoot, this.atWindow(w, at, elev + 0.51, 0.85), size(0.05, 1.02, 0.05), railMat, false);
    }
  }

  /**
   * What lies outside the windows of one wall: the crater floor, four cradles in two rows, the stars and the planet of the
   * port. The planet fills 42 degrees, as Mars does from Phobos.
   */
  private buildWindowView(wall: RoomWindow[], elev: number, packId: string): void {
    const w = wall[0]!;
    const mid = wall.reduce((sum, o) => sum + (o.from + o.to) * 0.5, 0) / wall.length;
    const view = new THREE.Group();
    view.name = "WindowView";
    this.stationRoot.add(view);

    const ground = elev - 7.5;
    const flat = (color: number) => new THREE.MeshStandardMaterial({ color, roughness: 0.95, metalness: 0.05, fog: false });
    const gantryMat = flat(0x46505c);
    const lampMat = new THREE.MeshBasicMaterial({ color: 0xffdca0, fog: false });
    this.addBox(
      view,
      this.atWindow(w, mid, ground - 0.5, -61),
      w.alongX ? new THREE.Vector3(240, 1, 120) : new THREE.Vector3(120, 1, 240),
      flat(0x3a342e),
      false,
    );
    for (let i = 0; i < 4; i++) {
      const outM = i < 2 ? 32 : 66;
      const at = mid + (i % 2 === 0 ? -1 : 1) * outM * 0.55;
      const gantry = this.buildCradleGantry(gantryMat);
      gantry.position.copy(this.atWindow(w, at, ground + 2.9, -outM));
      if (!w.alongX) gantry.rotation.y = Math.PI * 0.5;
      view.add(gantry);
      this.addBox(view, this.atWindow(w, at, ground + 8, -outM + 8), new THREE.Vector3(0.5, 0.5, 0.5), lampMat, false);
    }
    view.add(
      this.buildStars(1.2, false, (i) =>
        this.atWindow(w, mid - 300 + ((i * 53) % 180) * 3.34, elev - 40 + ((i * 29) % 52) * 4.4, -290 - ((i * 41) % 40)),
      ),
    );

    // The same worlds as the bridge of the Unity client: Mars over its two moons, gray rock elsewhere.
    const isMars = /stickney|phobos|deimos|voltaire|mars/.test(packId);
    const map = isMars ? buildMarsMap() : null;
    const color = isMars ? 0xffffff : 0x5c5852;
    // The lamps of the station do not light it, so most of its light is its own.
    const planet = new THREE.Mesh(
      new THREE.SphereGeometry(75, 48, 32),
      new THREE.MeshStandardMaterial({
        color,
        map,
        emissive: color,
        emissiveMap: map,
        emissiveIntensity: 0.6,
        roughness: 0.95,
        metalness: 0,
        fog: false,
      }),
    );
    planet.name = "WindowViewPlanet";
    planet.position.copy(this.atWindow(w, mid, elev + 32, -200));
    view.add(planet);
    this.viewPlanets.push(planet);
  }

  private buildGalleryAirlock(room: AtlasRoomDef, elev: number): void {
    // Berth Gallery Airlock Boarding Hatch (`+ship/board`), inside the gallery
    const airlockPos = new THREE.Vector3(room.minX + 8 + this.originOffsetX, elev + 1.35, this.atlasZ(room.minY + 0.25));
    const hatchMat = new THREE.MeshStandardMaterial({ color: 0x22553a, emissive: 0x22cc66, emissiveIntensity: 0.8 });
    const hatch = this.addBox(this.stationRoot, airlockPos, new THREE.Vector3(2.3, 2.7, 0.32), hatchMat, false);
    this.airlockBoardWi = {
      id: "station:airlock_board",
      kind: "airlock_board",
      title: "Board Chartered Ship",
      subtitle: "Cycle berth airlock (+ship/board)",
      actionOrKey: "+ship/board",
      worldPos: airlockPos.clone(),
      maxDistance: 4.2,
      meshTargets: [hatch],
    };
    this.interactables.push(this.airlockBoardWi);
  }

  private buildExteriorBerthCradles(pack: AtlasNeighborhoodPack): void {
    let gallery: AtlasRoomDef | undefined;
    for (const r of pack.rooms.values()) {
      if (r.entryId.includes("berth_gallery")) {
        gallery = r;
        break;
      }
    }
    if (!gallery) return;

    const elev = getFloorElevationY(pack, gallery.floorIndex);
    const wz = this.atlasZ(gallery.minY);
    const gantryMat = new THREE.MeshStandardMaterial({ color: 0x28323e, roughness: 0.55, metalness: 0.68 });
    const hullMat = new THREE.MeshStandardMaterial({ color: 0x5c6a7a, roughness: 0.48, metalness: 0.52 });
    const trimMat = new THREE.MeshStandardMaterial({ color: 0x3b4858, roughness: 0.42, metalness: 0.62 });

    // Exterior starfield outside the South gallery viewport (+Z)
    this.stationRoot.add(
      this.buildStars(0.35, true, (i) => new THREE.Vector3(((i * 53) % 180) - 90, elev - 18 + ((i * 29) % 52), wz + 26 + ((i * 41) % 95))),
    );

    const cradleCount = 4;
    const span = gallery.maxX - gallery.minX;
    for (let c = 0; c < cradleCount; c++) {
      const cx = gallery.minX + span * ((c + 0.5) / cradleCount) + this.originOffsetX;
      const cz = wz + 17;

      // Shipyard Cradle Gantry & Docking Boom (South of gallery viewport, +Z)
      const gantry = this.buildCradleGantry(gantryMat);
      gantry.position.set(cx, elev, cz);
      this.stationRoot.add(gantry);
      this.addBox(this.stationRoot, new THREE.Vector3(cx, elev + 1.5, wz + 6.5), new THREE.Vector3(1.1, 1.1, 12.5), trimMat, false);

      const spot = new THREE.PointLight(0x99ccff, 2.4, 28, 1.2);
      spot.position.set(cx, elev + 4.4, cz - 4);
      this.stationRoot.add(spot);

      const hull = this.buildSculptedDrayHull(hullMat, trimMat);
      hull.position.set(cx, elev - 0.1, cz);
      hull.rotation.y = Math.PI; // Nose points -Z toward gallery docking boom
      hull.visible = false;
      this.stationRoot.add(hull);
      this.cradleHullGroups.push(hull);

      const sign = this.createFloatingBannerSprite(`Cradle 0${c + 1} — Clear Berth`);
      sign.sprite.position.set(cx, elev + 3.6, cz - 7.5);
      this.stationRoot.add(sign.sprite);
      this.cradleSignSprites.push(sign);
    }
  }

  private buildStars(size: number, fog: boolean, place: (i: number) => THREE.Vector3): THREE.Points {
    const geo = new THREE.BufferGeometry().setFromPoints(Array.from({ length: 180 }, (_, i) => place(i)));
    return new THREE.Points(geo, new THREE.PointsMaterial({ color: 0xd8ecff, size, fog }));
  }

  private buildCradleGantry(mat: THREE.Material): THREE.Group {
    const g = new THREE.Group();
    this.addBox(g, new THREE.Vector3(0, -2.6, 0), new THREE.Vector3(10.5, 0.55, 22), mat, false);
    this.addBox(g, new THREE.Vector3(-5.1, 1.2, 0), new THREE.Vector3(0.45, 7.6, 0.45), mat, false);
    this.addBox(g, new THREE.Vector3(5.1, 1.2, 0), new THREE.Vector3(0.45, 7.6, 0.45), mat, false);
    this.addBox(g, new THREE.Vector3(0, 4.9, 0), new THREE.Vector3(10.6, 0.45, 0.45), mat, false);
    return g;
  }

  private buildSculptedDrayHull(hullMat: THREE.Material, trimMat: THREE.Material): THREE.Group {
    const g = new THREE.Group();
    this.addBox(g, new THREE.Vector3(0, 0, 0), new THREE.Vector3(5.2, 4.2, 17.5), hullMat, false);
    this.addBox(g, new THREE.Vector3(0, 0.2, 9.6), new THREE.Vector3(3.2, 3.1, 2.2), trimMat, false);
    this.addBox(g, new THREE.Vector3(-3.8, -0.2, -0.8), new THREE.Vector3(2.4, 3.4, 11.2), hullMat, false);
    this.addBox(g, new THREE.Vector3(3.8, -0.2, -0.8), new THREE.Vector3(2.4, 3.4, 11.2), hullMat, false);
    this.addBox(g, new THREE.Vector3(0, 2.8, 4.4), new THREE.Vector3(3.8, 1.6, 4.8), trimMat, false);
    return g;
  }

  private updateBerthGalleryCradles(
    ambient: DecodedRoomAmbient,
    berthDockedHulls?: ReadonlyArray<DockedHullSummary>,
    berthOwnHullName?: string | null,
    berthOwnHullDockedHere?: boolean,
  ): void {
    const ownName = berthOwnHullName ?? ambient.ownHullName;
    const ownDockedHere = berthOwnHullDockedHere ?? ambient.ownHullDockedHere;
    const dockedList = berthDockedHulls ?? ambient.dockedHulls;

    if (this.airlockBoardWi && ownName) {
      this.airlockBoardWi.title = ownDockedHere
        ? `Board ${ownName}`
        : `${ownName} (Not Cradled Here)`;
    }

    const labels: string[] = [];
    if (ownDockedHere && ownName) {
      labels.push(`Cradle 01 — ${ownName} [Your Hull]`);
    }
    for (const dh of dockedList) {
      if (!dh.name) continue;
      const upper = dh.name.toUpperCase();
      if (labels.some((l) => l.toUpperCase().includes(upper))) continue;
      const suffix = dh.mark ? ` (${dh.mark})` : "";
      labels.push(`Cradle 0${labels.length + 1} — ${dh.name}${suffix}`);
    }

    this.cradleSignSprites.forEach((entry, idx) => {
      const lbl = labels[idx] ?? `Cradle 0${idx + 1} — Clear Berth`;
      this.drawBannerCanvas(entry.canvas, entry.tex, lbl);
      const hull = this.cradleHullGroups[idx];
      // Show 3D hull strictly when a ship occupies this cradle (`W3D-L3`: no ghost hull in empty Cradle 01)
      if (hull) hull.visible = idx < labels.length;
    });
  }

  private buildStationStairs(
    pack: AtlasNeighborhoodPack,
    interFloorExits: AtlasExitDef[],
    tex: SharedPbrTextures,
  ): void {
    const stepMat = new THREE.MeshStandardMaterial({
      color: 0x627082,
      map: cloneRepeatTex(tex.deckMap, 2, 2),
      roughness: 0.55,
      metalness: 0.48,
    });
    const railMat = new THREE.MeshStandardMaterial({ color: 0x8596aa, roughness: 0.4, metalness: 0.72 });

    for (const ex of interFloorExits) {
      const st = computeInterFloorStairPlacement(pack, ex);
      if (!st) continue;
      const upper = pack.rooms.get(st.upperRoomId);
      const lower = pack.rooms.get(st.lowerRoomId);
      if (!upper || !lower) continue;

      const yTop = getFloorElevationY(pack, upper.floorIndex);
      const yBot = getFloorElevationY(pack, lower.floorIndex);

      const pBot =
        st.axis === "x"
          ? this.atlasToWorld(st.centerAx - st.halfRun, yBot, st.centerAy)
          : this.atlasToWorld(st.centerAx, yBot, st.centerAy - st.halfRun);
      const pTop =
        st.axis === "x"
          ? this.atlasToWorld(st.centerAx + st.halfRun, yTop, st.centerAy)
          : this.atlasToWorld(st.centerAx, yTop, st.centerAy + st.halfRun);

      const steps = 14;
      const treadW = st.halfWidth * 1.8;
      const treadD = Math.max(0.36, (st.halfRun * 2) / steps + 0.12);
      const stepSize =
        st.axis === "x"
          ? new THREE.Vector3(treadD, 0.28, treadW)
          : new THREE.Vector3(treadW, 0.28, treadD);

      for (let i = 0; i < steps; i++) {
        const t = (i + 0.5) / steps;
        const pos = new THREE.Vector3().lerpVectors(pBot, pTop, t);
        this.addBox(this.stationRoot, pos, stepSize, stepMat, false);
      }

      // Brushed-steel stair handrails
      const railOff = st.halfWidth * 0.92;
      for (const side of [-railOff, railOff]) {
        const offsetVec =
          st.axis === "x"
            ? new THREE.Vector3(0, 0.95, side)
            : new THREE.Vector3(side, 0.95, 0);
        const rBot = pBot.clone().add(offsetVec);
        const rTop = pTop.clone().add(offsetVec);
        const mid = rBot.clone().add(rTop).multiplyScalar(0.5);
        const len = rBot.distanceTo(rTop);
        const rail = this.addBox(this.stationRoot, mid, new THREE.Vector3(0.05, 0.05, len), railMat, false);
        rail.lookAt(rTop);
      }

      const cx = st.centerAx + this.originOffsetX;
      const cz = this.atlasZ(st.centerAy);
      this.stationStairs.push({
        minX: st.axis === "x" ? Math.min(pBot.x, pTop.x) - 0.3 : cx - st.halfWidth,
        maxX: st.axis === "x" ? Math.max(pBot.x, pTop.x) + 0.3 : cx + st.halfWidth,
        minZ: st.axis === "x" ? cz - st.halfWidth : Math.min(pBot.z, pTop.z) - 0.3,
        maxZ: st.axis === "x" ? cz + st.halfWidth : Math.max(pBot.z, pTop.z) + 0.3,
        pA: pBot,
        pB: pTop,
      });
    }
  }

  private buildStationDesksAndPods(pack: AtlasNeighborhoodPack): void {
    const deskMat = new THREE.MeshStandardMaterial({ color: 0x243244, roughness: 0.42, metalness: 0.58 });
    const screenMat = new THREE.MeshStandardMaterial({ color: 0x164466, emissive: 0x2299dd, emissiveIntensity: 1.1 });

    const placeServiceDesk = (
      roomId: string,
      deskKey: string,
      title: string,
      subtitle: string,
      /** How far beside the middle of the room, and how wide. */
      beside = 0,
      width = 3.2,
    ): void => {
      const room = pack.rooms.get(roomId);
      if (!room) return;
      const elev = getFloorElevationY(pack, room.floorIndex);
      const pos = this.atlasToWorld((room.minX + room.maxX) * 0.5 + beside, elev, (room.minY + room.maxY) * 0.5 - 2.2);
      const base = this.addBox(this.stationRoot, pos.clone().add(new THREE.Vector3(0, 0.52, 0)), new THREE.Vector3(width, 1.04, 1.1), deskMat, true);
      const mon = this.addBox(this.stationRoot, pos.clone().add(new THREE.Vector3(0, 1.28, -0.15)), new THREE.Vector3(width * 0.5, 0.55, 0.08), screenMat, false);
      const sign = this.createFloatingBannerSprite(title.toUpperCase());
      sign.sprite.position.set(pos.x, elev + 2.05, pos.z);
      sign.sprite.scale.set(width * 0.875, width * 0.225, 1);
      this.stationRoot.add(sign.sprite);

      this.interactables.push({
        id: `desk:${roomId}:${deskKey}`,
        kind: "desk",
        title,
        subtitle,
        actionOrKey: deskKey,
        worldPos: pos,
        maxDistance: 4.2,
        meshTargets: [base, mon],
      });
    };

    for (const r of pack.rooms.values()) {
      const desks = roomDesks(pack.packId, r);
      if (desks.length > 0) {
        // Side by side, end to end.
        const width = Math.min(3.2, (r.maxX - r.minX - 1) / desks.length);
        desks.forEach((desk, at) =>
          placeServiceDesk(r.entryId, desk.deskKey, desk.title, desk.subtitle, (at - (desks.length - 1) / 2) * width, width),
        );
        continue;
      }
      const low = `${r.entryId} ${r.name}`.toLowerCase();
      if (low.includes("sim_red") || low.includes("sim_blue")) {
        const isRed = low.includes("sim_red");
        const teamRamp = isRed ? RED_TEAM_RAMP : BLUE_TEAM_RAMP;
        const simModels = ["vf.mech.brawler_med", "vf.mech.assault_hvy", "vf.mech.recon_lt"];
        const podCol = isRed ? 0x5c2222 : 0x203e66;
        const podMat = new THREE.MeshStandardMaterial({ color: podCol, roughness: 0.45, metalness: 0.62 });
        const elev = getFloorElevationY(pack, r.floorIndex);
        for (let p = 0; p < 6; p++) {
          const row = Math.floor(p / 3);
          const col = p % 3;
          const px = r.minX + 6 + col * 7.5;
          const py = r.minY + 5.5 + row * 8.5;
          const wPos = this.atlasToWorld(px, elev, py);
          const plinth = this.addBox(
            this.stationRoot,
            wPos.clone().add(new THREE.Vector3(0, 0.14, 0)),
            new THREE.Vector3(2.3, 0.28, 2.3),
            podMat,
            true,
          );
          const mupkUnit = createAsyncMupkUnitGroup(
            simModels[p % simModels.length]!,
            "sim_mech",
            teamRamp,
            2.25,
          );
          mupkUnit.group.position.copy(wPos).add(new THREE.Vector3(0, 0.28, 0));
          mupkUnit.group.rotation.y = row === 0 ? 0 : Math.PI;
          this.stationRoot.add(mupkUnit.group);
          this.interactables.push({
            id: `pod:${r.entryId}:${p + 1}`,
            kind: "sim_pod",
            title: `Board ${isRed ? "Red" : "Blue"} Pod ${p + 1}`,
            subtitle: "Climb into armored simulator cockpit (board)",
            actionOrKey: "board",
            worldPos: wPos,
            maxDistance: 3.8,
            meshTargets: [plinth, mupkUnit.hitTarget, mupkUnit.group],
          });
        }
      }
    }
  }

  // -- Ship Interior Builder ------------------------------------------------

  private buildShipInterior(tpl: ShipUnitTemplate, sig = computeShipTemplateSignature(tpl)): void {
    this.activeShipTemplate = tpl;
    this.builtShipSig = sig;

    this.clearAndDisposeGroup(this.shipRoot);
    this.shipWallObstacles.length = 0;
    this.shipStairs.length = 0;
    for (let i = this.shipInteractables.length - 1; i >= 0; i--) {
      if (!this.shipInteractables[i]?.id.startsWith("actor:")) {
        this.shipInteractables.splice(i, 1);
      }
    }
    this.holotankContactsGroup = null;
    this.holotankRangeRingsGroup = null;
    this.holotankCombatVfxGroup = null;
    this.holotankBeamMesh = null;
    this.holotankPdcRingMesh = null;
    this.holotankImpactBurstMesh = null;
    this.holotankWeaponPulseRemainingSec = 0;
    this.holotankPdcPulseRemainingSec = 0;
    this.holotankImpactPulseRemainingSec = 0;
    this.holotankImpactPulseIsKill = false;
    this.holotankLockedPos = null;
    this.holotankStatusBanner = null;
    this.cargoPalletsGroup = null;
    this.lastCargoStacks = -1;
    this.lastHolotankFeed = TacsimStage3D.HOLO_UNSET;
    this.lastHolotankTransitKey = "";
    this.holoTransitShipMesh = null;
    this.airlockLeaveWi = null;

    const tex = getOrBuildProceduralTextures();
    const frameMat = new THREE.MeshStandardMaterial({ color: 0x566577, roughness: 0.42, metalness: 0.68 });

    for (const comp of tpl.compartments.values()) {
      const floorY = comp.localCenter.y - comp.localSize.y * 0.5;
      const ceilY = comp.localCenter.y + comp.localSize.y * 0.5;
      const minX = comp.localCenter.x - comp.localSize.x * 0.5;
      const maxX = comp.localCenter.x + comp.localSize.x * 0.5;
      const minZ = comp.localCenter.z - comp.localSize.z * 0.5;
      const maxZ = comp.localCenter.z + comp.localSize.z * 0.5;

      const deckMat = new THREE.MeshStandardMaterial({
        color: comp.id === "hold" || comp.id === "bay" ? 0x48586e : 0x5c6b7d,
        map: cloneRepeatTex(tex.deckMap, comp.localSize.x / 2.6, comp.localSize.z / 2.6),
        normalMap: cloneRepeatTex(tex.deckNormal, comp.localSize.x / 2.6, comp.localSize.z / 2.6),
        roughness: 0.58,
        metalness: 0.48,
      });
      const sideMat = new THREE.MeshStandardMaterial({
        color: 0x6e7d8f,
        map: cloneRepeatTex(tex.bulkheadMap, comp.localSize.z / 3.8, 1),
        normalMap: cloneRepeatTex(tex.bulkheadNormal, comp.localSize.z / 3.8, 1),
        roughness: 0.64,
        metalness: 0.38,
      });
      const ceilMat = new THREE.MeshStandardMaterial({
        color: 0x4d5866,
        map: cloneRepeatTex(tex.ceilingMap, comp.localSize.x / 3.2, comp.localSize.z / 3.2),
        roughness: 0.88,
        metalness: 0.18,
      });

      let floorCut: RectXZ | null = null;
      if (comp.id === "passage" || comp.id === "corridor") {
        floorCut = { ...HOLD_STAIRWELL_XZ, maxZ: HOLD_STAIRWELL_XZ.maxZ - 0.06 };
      } else if (comp.id === "bridge") {
        floorCut = { minX: BRIDGE_STAIRWELL_XZ.minX, maxX: BRIDGE_STAIRWELL_XZ.maxX, minZ, maxZ: BRIDGE_STAIRWELL_XZ.maxZ - 0.06 };
      }
      this.addSlabWithCutout(this.shipRoot, floorY - 0.12, 0.24, minX, maxX, minZ, maxZ, floorCut, deckMat);

      let ceilCut: RectXZ | null = null;
      if (comp.id === "passage" || comp.id === "corridor") ceilCut = BRIDGE_STAIRWELL_XZ;
      else if (comp.id === "hold") ceilCut = HOLD_STAIRWELL_XZ;
      this.addSlabWithCutout(this.shipRoot, ceilY + 0.06, 0.12, minX, maxX, minZ, maxZ, ceilCut, ceilMat);

      // Port & Starboard bulkheads
      this.addShipBox(new THREE.Vector3(minX, comp.localCenter.y, comp.localCenter.z), new THREE.Vector3(0.22, comp.localSize.y, comp.localSize.z), sideMat, true);
      this.addShipBox(new THREE.Vector3(maxX, comp.localCenter.y, comp.localCenter.z), new THREE.Vector3(0.22, comp.localSize.y, comp.localSize.z), sideMat, true);

      if (comp.id === "airlock" || comp.id === "hold" || comp.id === "bay") {
        this.addShipBox(new THREE.Vector3(comp.localCenter.x, comp.localCenter.y, maxZ), new THREE.Vector3(comp.localSize.x, comp.localSize.y, 0.24), sideMat, true);
      } else if (comp.id === "bridge") {
        this.buildBridgeCanopy(comp, floorY, ceilY, maxZ, sideMat, frameMat);
        // Framed aft bulkhead around `BRIDGE_STAIRWELL_XZ` with solid side panels (`W3D-M5`)
        const openMinX = Math.max(minX, BRIDGE_STAIRWELL_XZ.minX);
        const openMaxX = Math.min(maxX, BRIDGE_STAIRWELL_XZ.maxX);
        if (openMinX - minX > 0.1) {
          this.addShipBox(
            new THREE.Vector3((minX + openMinX) * 0.5, comp.localCenter.y, minZ),
            new THREE.Vector3(openMinX - minX, comp.localSize.y, 0.22),
            sideMat,
            true,
          );
        }
        if (maxX - openMaxX > 0.1) {
          this.addShipBox(
            new THREE.Vector3((openMaxX + maxX) * 0.5, comp.localCenter.y, minZ),
            new THREE.Vector3(maxX - openMaxX, comp.localSize.y, 0.22),
            sideMat,
            true,
          );
        }
        if (openMaxX - openMinX > 0.2) {
          const lintelH = 0.36;
          this.addShipBox(
            new THREE.Vector3((openMinX + openMaxX) * 0.5, ceilY - lintelH * 0.5, minZ),
            new THREE.Vector3(openMaxX - openMinX, lintelH, 0.22),
            frameMat,
            false,
          );
        }
      }

      // Always seal `crew`, `engineering`, and `bay` aft bulkheads (`W3D-M5`: prevents walking across
      // the 0.5 m gap between `engineering` and `bay`, since `bay` is accessed via `+tv/bay in` from `hold`).
      if (comp.id === "crew" || comp.id === "engineering" || comp.id === "bay") {
        this.addShipBox(new THREE.Vector3(comp.localCenter.x, comp.localCenter.y, minZ), new THREE.Vector3(comp.localSize.x, comp.localSize.y, 0.24), sideMat, true);
      }

      // Recessed luminaire & compartment point light
      const lCol = comp.id === "hold" ? 0x72b8ff : comp.id === "crew" || comp.id === "engineering" ? 0xffc888 : 0xd8f0ff;
      const diffMat = new THREE.MeshStandardMaterial({ color: lCol, emissive: lCol, emissiveIntensity: 1.9 });
      this.addShipBox(new THREE.Vector3(comp.localCenter.x, ceilY - 0.05, comp.localCenter.z), new THREE.Vector3(0.5, 0.05, 1.8), diffMat, false);
      const pt = new THREE.PointLight(lCol, 2.3, 14, 1.3);
      pt.position.set(comp.localCenter.x, ceilY - 0.38, comp.localCenter.z);
      this.shipRoot.add(pt);

      // Uniform-scale compartment Gauge Slate
      this.buildDiegeticWallSign(
        this.shipRoot,
        `${comp.name.toUpperCase()}\n${comp.shortDesc}`,
        new THREE.Vector3(minX + 0.16, floorY + 1.65, comp.localCenter.z),
        Math.PI * 0.5,
        2.35,
        0.95,
      );

      this.dressShipCompartment(comp, floorY);
    }

    // Companionway ramps + handrails
    this.buildShipRamp(new THREE.Vector3(-1.6, -1.6, 2.5), new THREE.Vector3(-1.6, 1.8, 6.2), 1.6, frameMat);
    this.buildShipRamp(new THREE.Vector3(1.6, -1.6, 3.5), new THREE.Vector3(1.6, -5.3, 0.2), 1.6, frameMat);

    // Airlock outer hatch (`+ship/leave`)
    const airlock = tpl.compartments.get("airlock");
    if (airlock) {
      const fy = airlock.localCenter.y - airlock.localSize.y * 0.5;
      const localPos = new THREE.Vector3(0, fy + 1.4, airlock.localCenter.z + airlock.localSize.z * 0.5 - 0.2);
      const hatchMat = new THREE.MeshStandardMaterial({ color: 0x22553a, emissive: 0x28dd77, emissiveIntensity: 0.9 });
      const hatch = this.addShipBox(localPos, new THREE.Vector3(2.1, 2.5, 0.3), hatchMat, false);
      this.airlockLeaveWi = {
        id: "ship:airlock_leave",
        kind: "airlock_leave",
        title: "Cycle Outer Airlock Ashore",
        subtitle: LEAVE_SUBTITLE,
        actionOrKey: "+ship/leave",
        worldPos: localPos.clone().add(this.shipOrigin),
        maxDistance: 3.8,
        meshTargets: [hatch],
      };
      this.shipInteractables.push(this.airlockLeaveWi);
    }

    // Bridge Holo-Tank & Helm Couch (`seat:helm`)
    const bridge = tpl.compartments.get("bridge");
    if (bridge) {
      const fy = bridge.localCenter.y - bridge.localSize.y * 0.5;
      const pedMat = new THREE.MeshStandardMaterial({ color: 0x1e2938, roughness: 0.45, metalness: 0.62 });
      this.addShipBox(new THREE.Vector3(0, fy + 0.52, bridge.localCenter.z + 0.4), new THREE.Vector3(1.7, 1.04, 1.7), pedMat, true);
      const disc = new THREE.Mesh(
        new THREE.CylinderGeometry(0.75, 0.75, 0.05, 24),
        new THREE.MeshBasicMaterial({ color: 0x28b8ff, transparent: true, opacity: 0.38 }),
      );
      disc.position.set(0, fy + 1.08, bridge.localCenter.z + 0.4);
      this.shipRoot.add(disc);

      // Wave 201: Concentric tactical holographic range rings above emitter disc
      this.holotankRangeRingsGroup = new THREE.Group();
      this.holotankRangeRingsGroup.position.set(0, fy + 1.12, bridge.localCenter.z + 0.4);
      const ringSpecs: ReadonlyArray<[number, number, number]> = [
        [0.24, 0.265, 0.56],
        [0.46, 0.485, 0.44],
        [0.69, 0.72, 0.34],
      ];
      for (const [rIn, rOut, op] of ringSpecs) {
        const ring = new THREE.Mesh(
          new THREE.RingGeometry(rIn, rOut, 32),
          new THREE.MeshBasicMaterial({
            color: 0x44d8ff,
            transparent: true,
            opacity: op,
            side: THREE.DoubleSide,
          }),
        );
        ring.rotation.x = -Math.PI * 0.5;
        ring.userData["holoKind"] = "holo_ring";
        this.holotankRangeRingsGroup.add(ring);
      }
      this.shipRoot.add(this.holotankRangeRingsGroup);

      this.holotankContactsGroup = new THREE.Group();
      this.holotankContactsGroup.position.set(0, fy + 1.45, bridge.localCenter.z + 0.4);
      this.shipRoot.add(this.holotankContactsGroup);

      // Wave GM: Sibling Bridge Holo-Tank combat VFX group (never alters holotankContactsGroup children)
      this.holotankCombatVfxGroup = new THREE.Group();
      this.holotankCombatVfxGroup.position.set(0, fy + 1.45, bridge.localCenter.z + 0.4);
      const holoBeamMat = new THREE.MeshBasicMaterial({
        color: 0xff3b52,
        transparent: true,
        opacity: 0.92,
      });
      const holoBeam = new THREE.Mesh(new THREE.CylinderGeometry(0.011, 0.011, 1, 8), holoBeamMat);
      holoBeam.visible = false;
      this.holotankCombatVfxGroup.add(holoBeam);
      this.holotankBeamMesh = holoBeam;

      const holoPdcMat = new THREE.MeshBasicMaterial({
        color: 0x45f0dc,
        transparent: true,
        opacity: 0.85,
        side: THREE.DoubleSide,
      });
      const holoPdc = new THREE.Mesh(new THREE.RingGeometry(0.11, 0.145, 32), holoPdcMat);
      holoPdc.rotation.x = -Math.PI * 0.5;
      holoPdc.visible = false;
      this.holotankCombatVfxGroup.add(holoPdc);
      this.holotankPdcRingMesh = holoPdc;

      const holoImpactMat = new THREE.MeshBasicMaterial({
        color: 0xff7a22,
        transparent: true,
        opacity: 0.95,
      });
      const holoImpact = new THREE.Mesh(new THREE.SphereGeometry(0.065, 14, 10), holoImpactMat);
      holoImpact.visible = false;
      this.holotankCombatVfxGroup.add(holoImpact);
      this.holotankImpactBurstMesh = holoImpact;
      this.shipRoot.add(this.holotankCombatVfxGroup);
      const statusBanner = this.createFloatingBannerSprite("HOLOTANK STANDBY — NO TELEMETRY");
      statusBanner.sprite.position.set(0, fy + 2.02, bridge.localCenter.z + 0.4);
      statusBanner.sprite.scale.set(2.2, 0.42, 1);
      this.shipRoot.add(statusBanner.sprite);
      this.holotankStatusBanner = {
        ...statusBanner,
        lastText: "HOLOTANK STANDBY — NO TELEMETRY",
      };
      this.updateHolotank(null);

      const couchPos = new THREE.Vector3(0, fy + 0.45, bridge.localCenter.z + 2.5);
      const couchMat = new THREE.MeshStandardMaterial({ color: 0x2e4562, emissive: 0x1e78c8, emissiveIntensity: 0.5 });
      const couch = this.addShipBox(couchPos, new THREE.Vector3(1.15, 0.88, 1.15), couchMat, true);
      this.shipInteractables.push({
        id: "ship:helm_seat",
        kind: "helm_seat",
        title: "Take Bridge Helm & Flight Visor",
        subtitle: "Open orbital flight & 60 Hz docking controls (+helm/station command)",
        actionOrKey: "seat:helm",
        worldPos: couchPos.clone().add(this.shipOrigin),
        maxDistance: 3.8,
        meshTargets: [couch],
      });
    }
  }

  private buildBridgeCanopy(
    comp: ShipCompartmentDef,
    floorY: number,
    ceilY: number,
    maxZ: number,
    bulkheadMat: THREE.Material,
    frameMat: THREE.Material,
  ): void {
    const w = comp.localSize.x;
    const h = comp.localSize.y;
    const kneeH = 0.92;
    const headH = 0.48;
    const glassH = Math.max(1.0, h - kneeH - headH);
    const glassY = floorY + kneeH + glassH * 0.5;

    this.addShipBox(new THREE.Vector3(comp.localCenter.x, floorY + kneeH * 0.5, maxZ), new THREE.Vector3(w, kneeH, 0.24), bulkheadMat, false);
    this.addShipBox(new THREE.Vector3(comp.localCenter.x, ceilY - headH * 0.5, maxZ), new THREE.Vector3(w, headH, 0.24), bulkheadMat, false);

    const glassMat = new THREE.MeshPhysicalMaterial({ color: 0x88ccff, transparent: true, opacity: 0.14, roughness: 0.15 });
    this.addShipBox(new THREE.Vector3(comp.localCenter.x, glassY, maxZ), new THREE.Vector3(w - 0.3, glassH, 0.10), glassMat, true);

    for (const mx of [-w * 0.48, -w * 0.18, w * 0.18, w * 0.48]) {
      this.addShipBox(new THREE.Vector3(comp.localCenter.x + mx, glassY, maxZ - 0.02), new THREE.Vector3(0.14, glassH + 0.06, 0.2), frameMat, false);
    }

    const starGeo = new THREE.BufferGeometry();
    const pts = new Float32Array(42 * 3);
    for (let i = 0; i < 42; i++) {
      pts[i * 3] = ((i * 37) % 44) - 22;
      pts[i * 3 + 1] = floorY - 2 + ((i * 19) % 18) * 0.85;
      pts[i * 3 + 2] = maxZ + 16 + ((i * 29) % 34);
    }
    starGeo.setAttribute("position", new THREE.BufferAttribute(pts, 3));
    this.shipRoot.add(new THREE.Points(starGeo, new THREE.PointsMaterial({ color: 0xe6f2ff, size: 0.25 })));
  }

  private dressShipCompartment(comp: ShipCompartmentDef, floorY: number): void {
    const consoleBodyMat = new THREE.MeshStandardMaterial({ color: 0x1e2836, roughness: 0.48, metalness: 0.58 });
    if (comp.id === "hold") {
      this.cargoPalletsGroup = new THREE.Group();
      this.shipRoot.add(this.cargoPalletsGroup);
      this.updateCargoFill(20);
      // Wave 199: Interactive Cargo Hold Manifest Console
      const holdConsolePos = new THREE.Vector3(comp.localCenter.x - 1.95, floorY + 0.52, comp.localCenter.z + 2.35);
      const ped = this.addShipBox(holdConsolePos, new THREE.Vector3(0.76, 1.04, 0.48), consoleBodyMat, true);
      const screenMat = new THREE.MeshStandardMaterial({ color: 0xe69f28, emissive: 0xffb338, emissiveIntensity: 1.15 });
      const scr = this.addShipBox(
        new THREE.Vector3(holdConsolePos.x, floorY + 1.18, holdConsolePos.z + 0.12),
        new THREE.Vector3(0.68, 0.42, 0.08),
        screenMat,
        false,
      );
      this.shipInteractables.push({
        id: "ship:hold_manifest",
        kind: "desk",
        title: "Cargo Hold Manifest Console",
        subtitle: "Inspect stowed lots, hold mass/volume & reaction tank (+ship/hold)",
        actionOrKey: "ui:open_ship_hold",
        worldPos: holdConsolePos.clone().add(this.shipOrigin),
        maxDistance: 3.8,
        meshTargets: [ped, scr],
      });
    } else if (comp.id === "crew") {
      const bunkMat = new THREE.MeshStandardMaterial({ color: 0x38485c, roughness: 0.65 });
      this.addShipBox(new THREE.Vector3(comp.localCenter.x + 2.4, floorY + 0.45, comp.localCenter.z - 1.2), new THREE.Vector3(1.4, 0.42, 2.3), bunkMat, true);
      this.addShipBox(new THREE.Vector3(comp.localCenter.x + 2.4, floorY + 1.50, comp.localCenter.z - 1.2), new THREE.Vector3(1.4, 0.28, 2.3), bunkMat, false);
      // Wave 199: Interactive Crew Quarters Ship Log & Async Tournament Desk
      const logPos = new THREE.Vector3(comp.localCenter.x - 2.35, floorY + 0.52, comp.localCenter.z - 0.55);
      const ped = this.addShipBox(logPos, new THREE.Vector3(0.76, 1.04, 0.48), consoleBodyMat, true);
      const screenMat = new THREE.MeshStandardMaterial({ color: 0x28b8e6, emissive: 0x45dcff, emissiveIntensity: 1.2 });
      const scr = this.addShipBox(
        new THREE.Vector3(logPos.x + 0.12, floorY + 1.18, logPos.z),
        new THREE.Vector3(0.08, 0.42, 0.68),
        screenMat,
        false,
      );
      this.shipInteractables.push({
        id: "ship:crew_log",
        kind: "desk",
        title: "Crew Quarters Ship Log & Tournament Desk",
        subtitle: "Review voyage orders, hull status & Co-op Async Sim Tournament records",
        actionOrKey: "ui:open_ship_log",
        worldPos: logPos.clone().add(this.shipOrigin),
        maxDistance: 3.8,
        meshTargets: [ped, scr],
      });
    } else if (comp.id === "engineering") {
      // Engineering hull-isolated Combat Simulator Bay & Async Tournament Console
      const visorMat = new THREE.MeshStandardMaterial({ color: 0x1ea8d8, emissive: 0x38d8ff, emissiveIntensity: 1.35 });
      const beaconMat = new THREE.MeshStandardMaterial({ color: 0xe68a1c, emissive: 0xffb838, emissiveIntensity: 1.25 });
      const podMeshes: THREE.Object3D[] = [];
      for (const sx of [-2.35, 2.35]) {
        const podPos = new THREE.Vector3(comp.localCenter.x + sx, floorY + 0.72, comp.localCenter.z + 1.45);
        podMeshes.push(this.addShipBox(podPos, new THREE.Vector3(1.18, 1.44, 1.52), consoleBodyMat, true));
        podMeshes.push(
          this.addShipBox(
            new THREE.Vector3(podPos.x, floorY + 1.28, podPos.z + 0.42),
            new THREE.Vector3(0.92, 0.42, 0.08),
            visorMat,
            false,
          ),
        );
      }
      const simPos = new THREE.Vector3(comp.localCenter.x + 2.45, floorY + 0.56, comp.localCenter.z - 0.35);
      const ped = this.addShipBox(simPos, new THREE.Vector3(0.68, 1.12, 1.32), consoleBodyMat, true);
      const scr = this.addShipBox(new THREE.Vector3(simPos.x - 0.14, floorY + 1.26, simPos.z), new THREE.Vector3(0.08, 0.52, 1.18), visorMat, false);
      const hdr = this.addShipBox(new THREE.Vector3(simPos.x - 0.14, floorY + 1.58, simPos.z), new THREE.Vector3(0.10, 0.08, 1.18), beaconMat, false);
      this.shipInteractables.push({
        id: "ship:sim_bay",
        kind: "sim_pod",
        title: "Engineering Combat Simulator & Async Tournament Bay",
        subtitle: "Hull-isolated combat drills & Co-op Async Tournament Leaderboard [E]",
        actionOrKey: "ui:open_sim",
        worldPos: simPos.clone().add(this.shipOrigin),
        maxDistance: 4.0,
        meshTargets: [ped, scr, hdr, ...podMeshes],
      });
    } else if (comp.id === "bay") {
      const cradleMat = new THREE.MeshStandardMaterial({ color: 0x222830, roughness: 0.72, metalness: 0.4 });
      for (const slot of [1, 2]) {
        const rx = slot === 1 ? -2.25 : 2.25;
        const rz = comp.localCenter.z - 0.6;
        const cradle = this.addShipBox(new THREE.Vector3(rx, floorY + 0.12, rz), new THREE.Vector3(2.4, 0.24, 4.2), cradleMat, true);
        const rigUnit = createAsyncMupkUnitGroup(
          slot === 1 ? "mc.vh.bug_rover" : "mc.vh.bug_truck",
          "prospector_rover",
          AMBER_RIG_RAMP,
          1.72,
        );
        rigUnit.group.position.set(rx, floorY + 0.24, rz);
        this.shipRoot.add(rigUnit.group);
        this.shipInteractables.push({
          id: `ship:rig:${slot}`,
          kind: "vehicle_rig",
          title: `Operate Prospector Rig ${slot}`,
          subtitle: "Launch down stern ramp or lease rig (+tv)",
          actionOrKey: "ui:open_rig",
          worldPos: new THREE.Vector3(rx, floorY + 0.85, rz).add(this.shipOrigin),
          maxDistance: 4.4,
          meshTargets: [cradle, rigUnit.hitTarget, rigUnit.group],
        });
      }
    }
  }

  private buildShipRamp(pBot: THREE.Vector3, pTop: THREE.Vector3, width: number, railMat: THREE.Material): void {
    const stepMat = new THREE.MeshStandardMaterial({ color: 0x526072, roughness: 0.52, metalness: 0.55 });
    const steps = 12;
    for (let i = 0; i < steps; i++) {
      const t = (i + 0.5) / steps;
      const p = new THREE.Vector3().lerpVectors(pBot, pTop, t);
      this.addShipBox(p, new THREE.Vector3(width, 0.24, 0.54), stepMat, false);
    }
    for (const side of [-width * 0.5 - 0.04, width * 0.5 + 0.04]) {
      const rA = pBot.clone().add(new THREE.Vector3(side, 0.94, 0));
      const rB = pTop.clone().add(new THREE.Vector3(side, 0.94, 0));
      const mid = rA.clone().add(rB).multiplyScalar(0.5);
      const rail = this.addShipBox(mid, new THREE.Vector3(0.05, 0.05, rA.distanceTo(rB)), railMat, false);
      rail.lookAt(rB.clone().add(this.shipOrigin));
    }
    this.shipStairs.push({
      minX: Math.min(pBot.x, pTop.x) - width * 0.55,
      maxX: Math.max(pBot.x, pTop.x) + width * 0.55,
      minZ: Math.min(pBot.z, pTop.z) - 0.35,
      maxZ: Math.max(pBot.z, pTop.z) + 0.35,
      pA: pBot.clone().add(this.shipOrigin),
      pB: pTop.clone().add(this.shipOrigin),
    });
  }

  private getOrCreateHoloMat(hex: number): THREE.MeshBasicMaterial {
    let mat = this.holoBlipMats.get(hex);
    if (!mat) {
      mat = new THREE.MeshBasicMaterial({ color: hex });
      this.holoBlipMats.set(hex, mat);
      this.sharedPoolMats.add(mat);
    }
    return mat;
  }

  private updateCargoFill(loadedTonnes: number): void {
    if (!this.cargoPalletsGroup || !this.activeShipTemplate) return;
    const hold = this.activeShipTemplate.compartments.get("hold");
    if (!hold) return;
    const stacks = Math.max(0, Math.min(8, Math.floor((loadedTonnes + 11) / 12)));
    if (stacks === this.lastCargoStacks && this.cargoPalletsGroup.children.length === stacks) {
      return;
    }
    this.lastCargoStacks = stacks;
    while (this.cargoPalletsGroup.children.length > 0) {
      this.cargoPalletsGroup.remove(this.cargoPalletsGroup.children[0]!);
    }
    const floorY = hold.localCenter.y - hold.localSize.y * 0.5;
    for (let i = 0; i < stacks; i++) {
      const sx = i % 2 === 0 ? -2.8 : 2.8;
      const sz = hold.localCenter.z - 3.6 + Math.floor(i / 2) * 2.4;
      const mesh = new THREE.Mesh(this.cargoCrateGeo, this.cargoCrateMat);
      mesh.position.set(sx, floorY + 0.58, sz);
      this.cargoPalletsGroup.add(mesh);
    }
  }

  private setHolotankStatus(text: string): void {
    const banner = this.holotankStatusBanner;
    if (!banner || banner.lastText === text) return;
    banner.lastText = text;
    this.drawBannerCanvas(banner.canvas, banner.tex, text);
  }

  private updateHolotank(
    holoFeed: unknown,
    voyageTransit: { origin: string | null; destination: string; progress01: number } | null = null,
    lockSolutionKind: string | null = null,
    leadFlightMs: number | null = null,
    hullWrecked = false,
    dockingActive = false,
  ): void {
    this.lastHolotankHullWrecked = hullWrecked;
    this.lastHolotankDockingActive = dockingActive;
    if (hullWrecked || dockingActive) {
      if (this.orbitalPlumeMesh) {
        this.orbitalPlumeMesh.visible = false;
      }
      this.orbitalWeaponPulseRemainingSec = 0;
      this.holotankWeaponPulseRemainingSec = 0;
      this.orbitalPdcPulseRemainingSec = 0;
      this.holotankPdcPulseRemainingSec = 0;
      if (this.orbitalWeaponBeamMesh) this.orbitalWeaponBeamMesh.visible = false;
      if (this.holotankBeamMesh) this.holotankBeamMesh.visible = false;
      if (this.orbitalPdcRingMesh) this.orbitalPdcRingMesh.visible = false;
      if (this.holotankPdcRingMesh) this.holotankPdcRingMesh.visible = false;
    }
    if (!this.holotankContactsGroup) return;
    const clampedProg = voyageTransit
      ? Math.max(0, Math.min(1, Number.isFinite(voyageTransit.progress01) ? voyageTransit.progress01 : 0))
      : 0;
    const transitKey = `${voyageTransit ? `${voyageTransit.origin ?? ""}|${voyageTransit.destination}|${Math.round(clampedProg * 100)}` : ""}|${lockSolutionKind ?? ""}|${leadFlightMs ?? ""}|${hullWrecked ? "W" : ""}${dockingActive ? "D" : ""}`;
    if (holoFeed === this.lastHolotankFeed && transitKey === this.lastHolotankTransitKey) {
      return;
    }
    this.lastHolotankFeed = holoFeed;
    this.lastHolotankTransitKey = transitKey;
    this.holoTransitShipMesh = null;
    this.holotankLockedPos = null;
    while (this.holotankContactsGroup.children.length > 0) {
      this.holotankContactsGroup.remove(this.holotankContactsGroup.children[0]!);
    }

    const addBlip = (
      x: number,
      y: number,
      z: number,
      r: number,
      hex: number,
      kind:
        | "self"
        | "contact"
        | "torpedo"
        | "ballistic_lead_pip"
        | "transit_origin"
        | "transit_dest"
        | "transit_arc"
        | "transit_flip"
        | "transit_self",
    ): THREE.Mesh => {
      const m = new THREE.Mesh(this.holoBlipGeo, this.getOrCreateHoloMat(hex));
      m.scale.setScalar(r);
      m.position.set(x, y, z);
      m.userData["holoKind"] = kind;
      this.holotankContactsGroup!.add(m);
      return m;
    };

    const addDropStem = (parent: THREE.Mesh, r: number, y: number, hex: number): void => {
      if (Math.abs(y) <= 0.025 || r <= 0) return;
      const stem = new THREE.Mesh(this.holoTetherGeo, this.getOrCreateHoloMat(hex));
      stem.scale.set(0.42 / r, Math.abs(y) / r, 0.42 / r);
      stem.position.set(0, (-y * 0.5) / r, 0);
      stem.userData["holoKind"] = "ecliptic_drop_stem";
      parent.add(stem);
    };

    const renderCorridorTransitArc = (): void => {
      if (!voyageTransit) return;
      const pct = Math.round(clampedProg * 100);
      const tShip = Math.max(0.04, Math.min(0.96, clampedProg));
      const evalArc = (t: number): [number, number, number] => [
        -0.48 + 0.96 * t,
        0.04 + 4 * t * (1 - t) * 0.22,
        0,
      ];
      addBlip(-0.48, 0.04, 0, 0.055, 0x44ccff, "transit_origin");
      addBlip(0.48, 0.04, 0, 0.068, 0xffc844, "transit_dest");
      const arcSteps = 10;
      for (let i = 1; i < arcSteps; i++) {
        const t = i / arcSteps;
        const [ax, ay, az] = evalArc(t);
        const traversed = t <= tShip;
        addBlip(ax, ay, az, traversed ? 0.022 : 0.016, traversed ? 0x44ffaa : 0x3f88b8, "transit_arc");
      }
      // Wave 201: Glowing amber Flip-Burn Midpoint turnover marker at 50% apex
      const [fx, fyMid, fz] = evalArc(0.5);
      addBlip(fx, fyMid + 0.016, fz, 0.046, 0xffb347, "transit_flip");
      const [sx, sy, sz] = evalArc(tShip);
      this.holoTransitShipMesh = addBlip(sx, sy, sz, 0.068, 0x44ffaa, "transit_self");
      const origLbl = (voyageTransit.origin || "ORIGIN").trim().toUpperCase();
      const destLbl = (voyageTransit.destination || "CORRIDOR").trim().toUpperCase();
      this.setHolotankStatus(`HOLOTANK TRANSIT — ${origLbl} → ${destLbl} (${pct}%)`);
    };

    const obj =
      typeof holoFeed === "object" && holoFeed !== null && !Array.isArray(holoFeed)
        ? (holoFeed as Record<string, unknown>)
        : null;
    const contacts = obj && Array.isArray(obj["contacts"]) ? obj["contacts"] : null;
    if (!obj || obj["refused"] === true || obj["closed"] === true || !contacts) {
      if (hullWrecked) {
        this.setHolotankStatus("Holotank Offline — Hull Wrecked");
        return;
      }
      if (voyageTransit) {
        renderCorridorTransitArc();
        return;
      }
      this.setHolotankStatus("HOLOTANK STANDBY — NO TELEMETRY");
      return;
    }

    // Resolve observer position in bubble-absolute coordinates so all contacts plot in
    // the same observer-centered frame as the own-ship center marker.
    let obsX = 0;
    let obsY = 0;
    let obsZ = 0;
    let obsVx = 0;
    let obsVy = 0;
    let obsVz = 0;
    let obsAx = 0;
    let obsAy = 0;
    let obsAz = 0;
    for (const c of contacts) {
      if (typeof c !== "object" || c === null) continue;
      const rec = c as Record<string, unknown>;
      if (rec["you"] === true) {
        obsX = typeof rec["x_km"] === "number" && Number.isFinite(rec["x_km"]) ? rec["x_km"] : 0;
        obsY = typeof rec["y_km"] === "number" && Number.isFinite(rec["y_km"]) ? rec["y_km"] : 0;
        obsZ = typeof rec["z_km"] === "number" && Number.isFinite(rec["z_km"]) ? rec["z_km"] : 0;
        obsVx = typeof rec["vx_kms"] === "number" && Number.isFinite(rec["vx_kms"]) ? rec["vx_kms"] : 0;
        obsVy = typeof rec["vy_kms"] === "number" && Number.isFinite(rec["vy_kms"]) ? rec["vy_kms"] : 0;
        obsVz = typeof rec["vz_kms"] === "number" && Number.isFinite(rec["vz_kms"]) ? rec["vz_kms"] : 0;
        obsAx = typeof rec["ax_mps2"] === "number" && Number.isFinite(rec["ax_mps2"]) ? rec["ax_mps2"] : 0;
        obsAy = typeof rec["ay_mps2"] === "number" && Number.isFinite(rec["ay_mps2"]) ? rec["ay_mps2"] : 0;
        obsAz = typeof rec["az_mps2"] === "number" && Number.isFinite(rec["az_mps2"]) ? rec["az_mps2"] : 0;
        break;
      }
    }

    addBlip(0, 0, 0, 0.06, 0x44ffaa, "self");
    const obsSpeedKms = Math.hypot(obsVx, obsVz, obsVy);
    if (obsSpeedKms > 0.005) {
      const ownLen = Math.min(0.28, Math.max(0.08, Math.log10(1 + obsSpeedKms * 20) * 0.16));
      const ux = obsVx / obsSpeedKms;
      const uy = obsVz / obsSpeedKms;
      const uz = obsVy / obsSpeedKms;
      const ownVelMesh = new THREE.Mesh(this.holoTetherGeo, this.getOrCreateHoloMat(0x44ffaa));
      ownVelMesh.scale.set(0.75, ownLen, 0.75);
      ownVelMesh.position.set(ux * ownLen * 0.5, uy * ownLen * 0.5, uz * ownLen * 0.5);
      ownVelMesh.quaternion.setFromUnitVectors(
        new THREE.Vector3(0, 1, 0),
        new THREE.Vector3(ux, uy, uz),
      );
      ownVelMesh.userData["holoKind"] = "self_velocity_vector";
      this.holotankContactsGroup.add(ownVelMesh);
    }

    const obsAccelMps2 = Math.hypot(obsAx, obsAz, obsAy);
    if (obsAccelMps2 >= 0.5) {
      const burnLen = Math.min(0.28, Math.max(0.08, Math.log10(1 + obsAccelMps2) * 0.14));
      const ax = obsAx / obsAccelMps2;
      const ay = obsAz / obsAccelMps2;
      const az = obsAy / obsAccelMps2;
      const ownBurnMesh = new THREE.Mesh(this.holoTetherGeo, this.getOrCreateHoloMat(0xfb923c));
      ownBurnMesh.scale.set(0.85, burnLen, 0.85);
      ownBurnMesh.position.set(ax * burnLen * 0.5, ay * burnLen * 0.5, az * burnLen * 0.5);
      ownBurnMesh.quaternion.setFromUnitVectors(
        new THREE.Vector3(0, 1, 0),
        new THREE.Vector3(ax, ay, az),
      );
      ownBurnMesh.userData["holoKind"] = "self_burn_vector";
      this.holotankContactsGroup.add(ownBurnMesh);
    }

    const rawRange = typeof obj["range_km"] === "number" && Number.isFinite(obj["range_km"]) ? obj["range_km"] : 1000;
    const rangeKm = Math.max(1, rawRange);
    const pdcRangeKm =
      typeof obj["pdc_range_km"] === "number" && Number.isFinite(obj["pdc_range_km"])
        ? obj["pdc_range_km"]
        : 0;
    let pdcRingMesh: THREE.Mesh | null = null;
    let pdcIntrusion = false;
    if (pdcRangeKm > 0) {
      const pdcRadius = Math.max(0.09, Math.min(0.72, (pdcRangeKm / rangeKm) * 0.65));
      pdcRingMesh = new THREE.Mesh(this.holoPdcRingGeo, this.getOrCreateHoloMat(0x38bdf8));
      pdcRingMesh.rotation.x = -Math.PI / 2;
      pdcRingMesh.scale.setScalar(pdcRadius);
      pdcRingMesh.userData["holoKind"] = "pdc_envelope";
      pdcRingMesh.userData["pdcAlert"] = false;
      this.holotankContactsGroup.add(pdcRingMesh);
    }
    const lockedIdRaw =
      typeof obj["lock"] === "string"
        ? obj["lock"].trim().toLowerCase()
        : typeof obj["locked_id"] === "string"
          ? obj["locked_id"].trim().toLowerCase()
          : "";
    let plottedContacts = 0;
    let plottedHostiles = 0;
    let plottedDerelicts = 0;
    let plottedTorpedoes = 0;
    let plottedInboundTorps = 0;
    let plottedOutboundTorps = 0;
    let minInboundTtiS: number | null = null;
    const seenTorpIds = new Set<string>();
    let lockedContactLabel = "";
    let lockedContactRole: "derelict" | "friendly" | "neutral" | "rock" | null = null;
    let lockedContactInPdc = false;
    for (const c of contacts) {
      if (typeof c !== "object" || c === null) continue;
      const rec = c as Record<string, unknown>;
      if (rec["you"] === true) continue;
      const cx = typeof rec["x_km"] === "number" && Number.isFinite(rec["x_km"]) ? rec["x_km"] : 0;
      const cy = typeof rec["y_km"] === "number" && Number.isFinite(rec["y_km"]) ? rec["y_km"] : 0;
      const cz = typeof rec["z_km"] === "number" && Number.isFinite(rec["z_km"]) ? rec["z_km"] : 0;
      let x = ((cx - obsX) / rangeKm) * 0.65;
      let z = ((cy - obsY) / rangeKm) * 0.65;
      let y = ((cz - obsZ) / rangeKm) * 0.45;
      const horizR = Math.hypot(x, z);
      if (horizR > 0.72) {
        const s = 0.72 / horizR;
        x *= s;
        z *= s;
      }
      y = Math.max(-0.45, Math.min(0.45, y));
      const rel =
        typeof rec["relation"] === "string" && rec["relation"].trim().length > 0
          ? rec["relation"].trim()
          : typeof rec["iff"] === "string" && rec["iff"].trim().length > 0
            ? rec["iff"].trim()
            : "neutral";
      const relLow = rel.toLowerCase();
      const isHostileRec = rec["hostile"] === true || relLow === "hostile" || relLow === "enemy";
      const isFriendlyRec =
        !isHostileRec &&
        (rec["friendly"] === true ||
          relLow === "friend" ||
          relLow === "friendly" ||
          relLow === "ally" ||
          relLow === "own");
      const kind = typeof rec["kind"] === "string" ? rec["kind"].toLowerCase() : "ship";
      const isDerelictRec =
        kind === "derelict" || rec["derelict"] === true || rec["disabled"] === true;
      const cid =
        typeof rec["id"] === "string"
          ? rec["id"].trim().toLowerCase()
          : typeof rec["designator"] === "string"
            ? rec["designator"].trim().toLowerCase()
            : "";
      const isLocked = lockedIdRaw.length > 0 ? cid === lockedIdRaw : rec["locked"] === true;
      const isTorpEntry = rec["torpedo"] === true || kind === "torpedo" || kind === "missile";
      if (isLocked && !isTorpEntry) {
        this.holotankLockedPos = new THREE.Vector3(x, y, z);
      }
      if (isLocked && !isTorpEntry && !lockedContactLabel) {
        const rawLbl =
          typeof rec["label"] === "string" && rec["label"].trim().length > 0
            ? rec["label"].trim()
            : typeof rec["name"] === "string" && rec["name"].trim().length > 0
              ? rec["name"].trim()
              : typeof rec["id"] === "string"
                ? rec["id"].trim()
                : "";
        if (rawLbl.length > 0) lockedContactLabel = rawLbl;
        const isRockKind = kind === "asteroid" || kind === "rock";
        const isNeutralShip = !isDerelictRec && !isRockKind && !isFriendlyRec && !isHostileRec;
        if (isDerelictRec) lockedContactRole = "derelict";
        else if (isRockKind) lockedContactRole = "rock";
        else if (isFriendlyRec) lockedContactRole = "friendly";
        else if (isNeutralShip) lockedContactRole = "neutral";
        const isNonThreat = isDerelictRec || isRockKind || isFriendlyRec || isNeutralShip;
        if (!isNonThreat && pdcRangeKm > 0 && Math.hypot(cx - obsX, cy - obsY, cz - obsZ) <= pdcRangeKm) {
          lockedContactInPdc = true;
        }
      }
      if (rec["torpedo"] === true || kind === "torpedo" || kind === "missile") {
        if (cid.length > 0) {
          if (seenTorpIds.has(cid)) continue;
          seenTorpIds.add(cid);
        }
        const hasInlineTgt =
          typeof rec["target_x_km"] === "number" &&
          typeof rec["target_y_km"] === "number" &&
          Number.isFinite(rec["target_x_km"]) &&
          Number.isFinite(rec["target_y_km"]);
        const inlineTtz =
          typeof rec["target_z_km"] === "number" && Number.isFinite(rec["target_z_km"])
            ? rec["target_z_km"]
            : obsZ;
        // Review B-170 / B-12: Honor explicit `relation`/`iff`/`friendly` first; never misclassify
        // hostile/undetected torpedoes (`target_pos == torp.pos` or aimed at wingmen) as outbound.
        const hasExplicitInlineRel =
          typeof rec["friendly"] === "boolean" ||
          typeof rec["hostile"] === "boolean" ||
          (typeof rec["relation"] === "string" && rec["relation"].trim().length > 0) ||
          (typeof rec["iff"] === "string" && rec["iff"].trim().length > 0);
        const inlineTgtDiffersFromPos =
          hasInlineTgt &&
          Math.hypot(
            (rec["target_x_km"] as number) - cx,
            (rec["target_y_km"] as number) - cy,
            inlineTtz - cz,
          ) > 0.05;
        const isFriendlyTorp = hasExplicitInlineRel
          ? isFriendlyRec
          : inlineTgtDiffersFromPos &&
            Math.hypot(
              (rec["target_x_km"] as number) - obsX,
              (rec["target_y_km"] as number) - obsY,
              inlineTtz - obsZ,
            ) > 1.0;
        const torpHex = isFriendlyTorp ? 0x38bdf8 : 0xff6622;
        const tMesh = addBlip(x, y, z, 0.036, torpHex, "torpedo");
        addDropStem(tMesh, 0.036, y, torpHex);
        if (!isFriendlyTorp && pdcRangeKm > 0 && Math.hypot(cx - obsX, cy - obsY, cz - obsZ) <= pdcRangeKm) {
          pdcIntrusion = true;
        }
        if (isFriendlyTorp) {
          plottedOutboundTorps += 1;
        } else {
          plottedInboundTorps += 1;
          const ttiRaw =
            typeof rec["tti_s"] === "number" && Number.isFinite(rec["tti_s"]) && rec["tti_s"] > 0
              ? rec["tti_s"]
              : null;
          if (ttiRaw !== null && (minInboundTtiS === null || ttiRaw < minInboundTtiS)) {
            minInboundTtiS = ttiRaw;
          }
        }
        plottedTorpedoes += 1;
      } else {
        const isFriendlyShip = isFriendlyRec;
        const isNeutralShip = !isDerelictRec && kind !== "asteroid" && kind !== "rock" && !isFriendlyShip && !isHostileRec;
        const col =
          isDerelictRec
            ? 0x34d399
            : kind === "asteroid" || kind === "rock"
              ? 0xffc844
              : isFriendlyShip
                ? 0x38bdf8
                : isNeutralShip
                  ? 0x94a3b8
                  : isLocked
                    ? 0xff3344
                    : isHostileRec
                      ? 0xff5544
                      : 0x55ccff;
        const blipR = isLocked ? 0.058 : 0.045;
        const cMesh = addBlip(x, y, z, blipR, col, "contact");
        cMesh.userData["holoColorHex"] = col;
        addDropStem(cMesh, blipR, y, col);
        if (kind !== "asteroid" && kind !== "rock") {
          const cvx =
            typeof rec["vx_kms"] === "number" && Number.isFinite(rec["vx_kms"]) ? rec["vx_kms"] : 0;
          const cvy =
            typeof rec["vy_kms"] === "number" && Number.isFinite(rec["vy_kms"]) ? rec["vy_kms"] : 0;
          const cvz =
            typeof rec["vz_kms"] === "number" && Number.isFinite(rec["vz_kms"]) ? rec["vz_kms"] : 0;
          const rvx = cvx - obsVx;
          const rvy = cvz - obsVz;
          const rvz = cvy - obsVy;
          const relSpeedKms = Math.hypot(rvx, rvy, rvz);
          if (relSpeedKms > 0.005) {
            const vecLen = Math.min(0.24, Math.max(0.06, Math.log10(1 + relSpeedKms * 20) * 0.14));
            const ux = rvx / relSpeedKms;
            const uy = rvy / relSpeedKms;
            const uz = rvz / relSpeedKms;
            const velMesh = new THREE.Mesh(this.holoTetherGeo, this.getOrCreateHoloMat(col));
            velMesh.scale.set(0.55, vecLen, 0.55);
            velMesh.position.set(
              x + ux * vecLen * 0.5,
              y + uy * vecLen * 0.5,
              z + uz * vecLen * 0.5,
            );
            velMesh.quaternion.setFromUnitVectors(
              new THREE.Vector3(0, 1, 0),
              new THREE.Vector3(ux, uy, uz),
            );
            velMesh.userData["holoKind"] = "velocity_vector";
            this.holotankContactsGroup!.add(velMesh);
          }
          const leadNonThreat = isDerelictRec || isFriendlyRec || !isHostileRec;
          if (
            isLocked &&
            !leadNonThreat &&
            typeof leadFlightMs === "number" &&
            Number.isFinite(leadFlightMs) &&
            leadFlightMs > 0
          ) {
            const tSec = Math.max(0.1, Math.min(60, leadFlightMs / 1000));
            const sdx = rvx * tSec;
            const sdy = rvy * tSec;
            const sdz = rvz * tSec;
            if (Math.hypot(sdx, sdy, sdz) >= 0.3) {
              let lx = ((cx - obsX + sdx) / rangeKm) * 0.65;
              let lz = ((cy - obsY + sdz) / rangeKm) * 0.65;
              let ly = ((cz - obsZ + sdy) / rangeKm) * 0.45;
              const lHorizR = Math.hypot(lx, lz);
              if (lHorizR > 0.72) {
                const ls = 0.72 / lHorizR;
                lx *= ls;
                lz *= ls;
              }
              ly = Math.max(-0.45, Math.min(0.45, ly));
              addBlip(lx, ly, lz, 0.036, 0xfde047, "ballistic_lead_pip");
              const ldx = lx - x;
              const ldy = ly - y;
              const ldz = lz - z;
              const lDist = Math.hypot(ldx, ldy, ldz);
              if (lDist > 0.01) {
                const leadLine = new THREE.Mesh(this.holoTetherGeo, this.getOrCreateHoloMat(0x6ee7b7));
                leadLine.scale.set(0.5, lDist, 0.5);
                leadLine.position.set(x + ldx * 0.5, y + ldy * 0.5, z + ldz * 0.5);
                leadLine.quaternion.setFromUnitVectors(
                  new THREE.Vector3(0, 1, 0),
                  new THREE.Vector3(ldx / lDist, ldy / lDist, ldz / lDist),
                );
                leadLine.userData["holoKind"] = "ballistic_lead_line";
                this.holotankContactsGroup!.add(leadLine);
              }
            }
          }
          const cax =
            typeof rec["ax_mps2"] === "number" && Number.isFinite(rec["ax_mps2"]) ? rec["ax_mps2"] : 0;
          const cay =
            typeof rec["ay_mps2"] === "number" && Number.isFinite(rec["ay_mps2"]) ? rec["ay_mps2"] : 0;
          const caz =
            typeof rec["az_mps2"] === "number" && Number.isFinite(rec["az_mps2"]) ? rec["az_mps2"] : 0;
          const burnMag = Math.hypot(cax, caz, cay);
          if (burnMag >= 0.5) {
            const burnLen = Math.min(0.18, Math.max(0.05, Math.log10(1 + burnMag * 0.5) * 0.12));
            const bux = cax / burnMag;
            const buy = caz / burnMag;
            const buz = cay / burnMag;
            const burnMesh = new THREE.Mesh(this.holoTetherGeo, this.getOrCreateHoloMat(0xffaa22));
            burnMesh.scale.set(0.85, burnLen, 0.85);
            burnMesh.position.set(
              x + bux * burnLen * 0.5,
              y + buy * burnLen * 0.5,
              z + buz * burnLen * 0.5,
            );
            burnMesh.quaternion.setFromUnitVectors(
              new THREE.Vector3(0, 1, 0),
              new THREE.Vector3(bux, buy, buz),
            );
            burnMesh.userData["holoKind"] = "burn_vector";
            this.holotankContactsGroup!.add(burnMesh);
          }
        }
        if (isLocked) {
          const dist = Math.hypot(x, y, z);
          if (dist > 0.01) {
            let tetherHex = 0xff4455;
            let tetherState = "locked";
            if (isDerelictRec) {
              tetherHex = 0x34d399;
              tetherState = "derelict";
            } else if (kind === "asteroid" || kind === "rock") {
              tetherHex = 0xffc844;
              tetherState = "rock";
            } else if (isFriendlyShip) {
              tetherHex = 0x38bdf8;
              tetherState = "friendly";
            } else if (!isHostileRec) {
              tetherHex = 0x94a3b8;
              tetherState = "neutral";
            } else if (lockSolutionKind === "weapons_hot") {
              tetherHex = 0x4ade80;
              tetherState = "weapons_hot";
            } else if (
              lockSolutionKind === "cycling" ||
              lockSolutionKind === "past_reach" ||
              lockSolutionKind === "thermal_hold" ||
              lockSolutionKind === "defense_only"
            ) {
              tetherHex = 0xfbbf24;
              tetherState = "caution";
            }
            const tether = new THREE.Mesh(this.holoTetherGeo, this.getOrCreateHoloMat(tetherHex));
            tether.scale.set(1, dist, 1);
            tether.position.set(x * 0.5, y * 0.5, z * 0.5);
            tether.quaternion.setFromUnitVectors(
              new THREE.Vector3(0, 1, 0),
              new THREE.Vector3(x / dist, y / dist, z / dist),
            );
            tether.visible = !hullWrecked && !dockingActive;
            tether.userData["holoKind"] = "lock_tether";
            tether.userData["tetherState"] = tetherState;
            this.holotankContactsGroup!.add(tether);
          }
        }
        if (isDerelictRec) {
          plottedDerelicts += 1;
        } else if (isHostileRec && kind !== "asteroid" && kind !== "rock") {
          plottedHostiles += 1;
        }
        plottedContacts += 1;
      }
    }

    const torpedoes = Array.isArray(obj["torpedoes"]) ? obj["torpedoes"] : [];
    for (const t of torpedoes) {
      if (typeof t !== "object" || t === null) continue;
      const rec = t as Record<string, unknown>;
      const tid =
        typeof rec["id"] === "string"
          ? rec["id"].trim().toLowerCase()
          : typeof rec["designator"] === "string"
            ? rec["designator"].trim().toLowerCase()
            : "";
      if (tid.length > 0) {
        if (seenTorpIds.has(tid)) continue;
        seenTorpIds.add(tid);
      }
      const tx = typeof rec["x_km"] === "number" && Number.isFinite(rec["x_km"]) ? rec["x_km"] : 0;
      const ty = typeof rec["y_km"] === "number" && Number.isFinite(rec["y_km"]) ? rec["y_km"] : 0;
      const tz = typeof rec["z_km"] === "number" && Number.isFinite(rec["z_km"]) ? rec["z_km"] : 0;
      let x = ((tx - obsX) / rangeKm) * 0.65;
      let z = ((ty - obsY) / rangeKm) * 0.65;
      let y = ((tz - obsZ) / rangeKm) * 0.45;
      const horizR = Math.hypot(x, z);
      if (horizR > 0.72) {
        const s = 0.72 / horizR;
        x *= s;
        z *= s;
      }
      y = Math.max(-0.45, Math.min(0.45, y));
      const hasTorpTarget =
        typeof rec["target_x_km"] === "number" &&
        typeof rec["target_y_km"] === "number" &&
        Number.isFinite(rec["target_x_km"]) &&
        Number.isFinite(rec["target_y_km"]);
      const ttz =
        typeof rec["target_z_km"] === "number" && Number.isFinite(rec["target_z_km"])
          ? rec["target_z_km"]
          : obsZ;
      const tRel =
        typeof rec["relation"] === "string" && rec["relation"].trim().length > 0
          ? rec["relation"].trim().toLowerCase()
          : typeof rec["iff"] === "string" && rec["iff"].trim().length > 0
            ? rec["iff"].trim().toLowerCase()
            : "";
      const isFriendlyTorpRel =
        rec["friendly"] === true ||
        tRel === "friend" ||
        tRel === "friendly" ||
        tRel === "own" ||
        tRel === "ally";
      const hasExplicitTorpRel = typeof rec["friendly"] === "boolean" || tRel.length > 0;
      const torpTargetDiffersFromPos =
        hasTorpTarget &&
        Math.hypot(
          (rec["target_x_km"] as number) - tx,
          (rec["target_y_km"] as number) - ty,
          ttz - tz,
        ) > 0.05;
      const isOutboundTorp = hasExplicitTorpRel
        ? isFriendlyTorpRel
        : torpTargetDiffersFromPos &&
          Math.hypot(
            (rec["target_x_km"] as number) - obsX,
            (rec["target_y_km"] as number) - obsY,
            ttz - obsZ,
          ) > 1.0;
      const torpHex = isOutboundTorp ? 0x38bdf8 : 0xff6622;
      const tMesh = addBlip(x, y, z, 0.036, torpHex, "torpedo");
      addDropStem(tMesh, 0.036, y, torpHex);
      if (!isOutboundTorp && pdcRangeKm > 0 && Math.hypot(tx - obsX, ty - obsY, tz - obsZ) <= pdcRangeKm) {
        pdcIntrusion = true;
      }
      if (hasTorpTarget) {
        let gx = (((rec["target_x_km"] as number) - obsX) / rangeKm) * 0.65;
        let gz = (((rec["target_y_km"] as number) - obsY) / rangeKm) * 0.65;
        let gy = Math.max(-0.45, Math.min(0.45, ((ttz - obsZ) / rangeKm) * 0.45));
        const gHoriz = Math.hypot(gx, gz);
        if (gHoriz > 0.72) {
          const s = 0.72 / gHoriz;
          gx *= s;
          gz *= s;
        }
        const dx = gx - x;
        const dy = gy - y;
        const dz = gz - z;
        const segLen = Math.hypot(dx, dy, dz);
        if (segLen > 0.015) {
          const vecMesh = new THREE.Mesh(
            this.holoTetherGeo,
            this.getOrCreateHoloMat(isOutboundTorp ? 0x38bdf8 : 0xff9933),
          );
          vecMesh.scale.set(0.75, segLen, 0.75);
          vecMesh.position.set(x + dx * 0.5, y + dy * 0.5, z + dz * 0.5);
          vecMesh.quaternion.setFromUnitVectors(
            new THREE.Vector3(0, 1, 0),
            new THREE.Vector3(dx / segLen, dy / segLen, dz / segLen),
          );
          vecMesh.userData["holoKind"] = isOutboundTorp ? "outbound_torpedo_vector" : "torpedo_vector";
          this.holotankContactsGroup!.add(vecMesh);
        }
      }
      if (isOutboundTorp) {
        plottedOutboundTorps += 1;
      } else {
        plottedInboundTorps += 1;
        const ttiRaw =
          typeof rec["tti_s"] === "number" && Number.isFinite(rec["tti_s"]) && rec["tti_s"] > 0
            ? rec["tti_s"]
            : null;
        if (ttiRaw !== null && (minInboundTtiS === null || ttiRaw < minInboundTtiS)) {
          minInboundTtiS = ttiRaw;
        }
      }
      plottedTorpedoes += 1;
    }

    const effectivePdcIntrusion = !hullWrecked && !dockingActive && pdcIntrusion;
    if (pdcRingMesh !== null && effectivePdcIntrusion) {
      pdcRingMesh.material = this.getOrCreateHoloMat(0xff4444);
      pdcRingMesh.userData["pdcAlert"] = true;
    }

    if (plottedContacts === 0 && plottedTorpedoes === 0 && voyageTransit) {
      while (this.holotankContactsGroup.children.length > 0) {
        this.holotankContactsGroup.remove(this.holotankContactsGroup.children[0]!);
      }
      renderCorridorTransitArc();
      return;
    }

    const foeTag = plottedHostiles > 0 ? ` (${plottedHostiles} ${plottedHostiles === 1 ? "Foe" : "Foes"})` : "";
    const hulkTag = plottedDerelicts > 0 ? ` · ${plottedDerelicts} ${plottedDerelicts === 1 ? "Hulk" : "Hulks"}` : "";
    const lockRoleSuffix =
      lockedContactRole === "derelict"
        ? " [Hulk]"
        : lockedContactRole === "friendly"
          ? " [Ally]"
          : lockedContactRole === "neutral"
            ? " [Neutral]"
            : lockedContactRole === "rock"
              ? " [Rock]"
              : !hullWrecked && !dockingActive && lockedContactInPdc
                ? " [In PDC]"
                : "";
    const lockTag = lockedContactLabel ? ` · Lock ${lockedContactLabel}${lockRoleSuffix}` : "";
    const torpSplit =
      plottedInboundTorps > 0 && plottedOutboundTorps > 0
        ? ` (${plottedInboundTorps} In/${plottedOutboundTorps} Out)`
        : "";
    const torpTti = minInboundTtiS !== null ? ` · T-${Math.round(minInboundTtiS)}s` : "";
    const torpTag =
      plottedTorpedoes > 0
        ? ` · ${plottedTorpedoes} Torp${plottedTorpedoes === 1 ? "" : "s"}${torpSplit}${torpTti}`
        : "";
    const wreckTag = hullWrecked ? " [Hull Wrecked]" : "";
    const dockTag = dockingActive ? " [Docking]" : "";
    const pdcTag = effectivePdcIntrusion ? " [PDC Alert]" : "";
    this.setHolotankStatus(
      plottedContacts === 0 && plottedTorpedoes === 0
        ? hullWrecked
          ? "Holotank Offline — Hull Wrecked"
          : "HOLOTANK CLEAR — 0 CONTACTS"
        : `HOLOTANK LIVE — ${plottedContacts} CONTACT${plottedContacts === 1 ? "" : "S"}${foeTag}${hulkTag}${lockTag}${torpTag}${wreckTag}${dockTag}${pdcTag}`,
    );
  }

  // -- Primitives & Plaques -------------------------------------------------

  private addSlabWithCutout(
    parent: THREE.Group,
    yCenter: number,
    thickness: number,
    minX: number,
    maxX: number,
    minZ: number,
    maxZ: number,
    cut: RectXZ | null,
    mat: THREE.Material,
  ): void {
    const mk = (x0: number, x1: number, z0: number, z1: number): void => {
      if (x1 - x0 < 0.05 || z1 - z0 < 0.05) return;
      const mesh = new THREE.Mesh(new THREE.BoxGeometry(x1 - x0, thickness, z1 - z0), mat);
      mesh.position.set((x0 + x1) * 0.5, yCenter, (z0 + z1) * 0.5);
      parent.add(mesh);
    };
    if (!cut) {
      mk(minX, maxX, minZ, maxZ);
      return;
    }
    const cMinX = Math.max(minX, Math.min(maxX, cut.minX));
    const cMaxX = Math.max(minX, Math.min(maxX, cut.maxX));
    const cMinZ = Math.max(minZ, Math.min(maxZ, cut.minZ));
    const cMaxZ = Math.max(minZ, Math.min(maxZ, cut.maxZ));
    if (cMaxX - cMinX < 0.05 || cMaxZ - cMinZ < 0.05) {
      mk(minX, maxX, minZ, maxZ);
      return;
    }
    mk(minX, maxX, minZ, cMinZ);
    mk(minX, maxX, cMaxZ, maxZ);
    mk(minX, cMinX, cMinZ, cMaxZ);
    mk(cMaxX, maxX, cMinZ, cMaxZ);
  }

  private addBox(
    parent: THREE.Group,
    pos: THREE.Vector3,
    size: THREE.Vector3,
    mat: THREE.Material,
    isObstacle: boolean,
  ): THREE.Mesh {
    const mesh = new THREE.Mesh(new THREE.BoxGeometry(size.x, size.y, size.z), mat);
    mesh.position.copy(pos);
    parent.add(mesh);
    if (isObstacle) {
      const half = size.clone().multiplyScalar(0.5);
      this.wallObstacles.push(new THREE.Box3(pos.clone().sub(half), pos.clone().add(half)));
    }
    return mesh;
  }

  private addShipBox(
    localPos: THREE.Vector3,
    size: THREE.Vector3,
    mat: THREE.Material,
    isObstacle: boolean,
  ): THREE.Mesh {
    const mesh = new THREE.Mesh(new THREE.BoxGeometry(size.x, size.y, size.z), mat);
    mesh.position.copy(localPos);
    this.shipRoot.add(mesh);
    if (isObstacle) {
      const worldCenter = localPos.clone().add(this.shipOrigin);
      const half = size.clone().multiplyScalar(0.5);
      this.shipWallObstacles.push(new THREE.Box3(worldCenter.clone().sub(half), worldCenter.clone().add(half)));
    }
    return mesh;
  }

  private buildObservationPlaque(
    parent: THREE.Group,
    keyword: string,
    bodyText: string,
    floorPos: THREE.Vector3,
    isShip: boolean,
    atGlass = false,
  ): void {
    const stand: THREE.Object3D[] = [];
    if (!atGlass) {
      const postMat = new THREE.MeshStandardMaterial({ color: 0x263240, roughness: 0.5, metalness: 0.62 });
      const scrMat = new THREE.MeshStandardMaterial({ color: 0x164a68, emissive: 0x2899cc, emissiveIntensity: 0.9 });
      stand.push(
        this.addBox(parent, floorPos.clone().add(new THREE.Vector3(0, 0.48, 0)), new THREE.Vector3(0.24, 0.96, 0.24), postMat, false),
        this.addBox(parent, floorPos.clone().add(new THREE.Vector3(0, 1.0, 0)), new THREE.Vector3(0.68, 0.12, 0.44), scrMat, false),
      );
    }

    const sign = this.createFloatingBannerSprite(`[${keyword.toUpperCase()}]`);
    sign.sprite.position.set(floorPos.x, floorPos.y + 1.48, floorPos.z);
    sign.sprite.scale.set(1.9, 0.48, 1);
    parent.add(sign.sprite);

    const wi: WorldInteractable3D = {
      id: `plaque:${keyword}:${floorPos.x.toFixed(1)}`,
      kind: "plaque",
      title: `Inspect ${keyword}`,
      subtitle: `look ${keyword}`,
      actionOrKey: `look ${keyword}`,
      detailBody: bodyText,
      worldPos: floorPos.clone(),
      maxDistance: 3.6,
      meshTargets: atGlass ? [sign.sprite] : stand,
    };
    if (isShip) this.shipInteractables.push(wi);
    else this.interactables.push(wi);
  }

  private buildDiegeticWallSign(
    parent: THREE.Group,
    text: string,
    pos: THREE.Vector3,
    yawRad: number,
    widthM: number,
    heightM: number,
  ): void {
    const canvas = document.createElement("canvas");
    canvas.width = 512;
    canvas.height = 192;
    const ctx = this.headlessDom ? null : canvas.getContext("2d");
    if (ctx) {
      ctx.fillStyle = "#0b1420";
      ctx.fillRect(0, 0, 512, 192);
      ctx.strokeStyle = "#2c5a84";
      ctx.lineWidth = 4;
      ctx.strokeRect(4, 4, 504, 184);
      const lines = text.split("\n");
      ctx.fillStyle = "#88ddff";
      ctx.font = "bold 28px ui-monospace, monospace";
      ctx.fillText((lines[0] ?? "").slice(0, 32), 20, 46);
      ctx.fillStyle = "#cde6ff";
      ctx.font = "20px ui-sans-serif, system-ui, sans-serif";
      const sub = lines.slice(1).join(" ");
      ctx.fillText(sub.slice(0, 48), 20, 92);
      if (sub.length > 48) ctx.fillText(sub.slice(48, 96), 20, 122);
    }
    const tex = new THREE.CanvasTexture(canvas);
    tex.colorSpace = THREE.SRGBColorSpace;
    const mesh = new THREE.Mesh(
      new THREE.PlaneGeometry(widthM, heightM),
      new THREE.MeshBasicMaterial({ map: tex }),
    );
    mesh.position.copy(pos);
    mesh.rotation.y = yawRad;
    parent.add(mesh);
  }

  private createFloatingBannerSprite(text: string): {
    sprite: THREE.Sprite;
    canvas: HTMLCanvasElement;
    tex: THREE.CanvasTexture;
  } {
    const canvas = document.createElement("canvas");
    canvas.width = 512;
    canvas.height = 96;
    const tex = new THREE.CanvasTexture(canvas);
    tex.colorSpace = THREE.SRGBColorSpace;
    this.drawBannerCanvas(canvas, tex, text);
    const sprite = new THREE.Sprite(new THREE.SpriteMaterial({ map: tex, transparent: true }));
    sprite.scale.set(4.8, 0.9, 1);
    return { sprite, canvas, tex };
  }

  private drawBannerCanvas(canvas: HTMLCanvasElement, tex: THREE.CanvasTexture, text: string): void {
    if (this.headlessDom) return;
    const ctx = canvas.getContext("2d");
    if (!ctx) return;
    ctx.clearRect(0, 0, canvas.width, canvas.height);
    ctx.fillStyle = "rgba(8, 16, 28, 0.82)";
    ctx.beginPath();
    ctx.roundRect(8, 12, canvas.width - 16, canvas.height - 24, 10);
    ctx.fill();
    ctx.fillStyle = "#9ad8ff";
    ctx.font = "bold 24px ui-monospace, monospace";
    ctx.textAlign = "center";
    ctx.fillText(text.toUpperCase().slice(0, 42), canvas.width * 0.5, 58);
    tex.needsUpdate = true;
  }

  // -- Spawns & Room Highlights ---------------------------------------------

  private getStationRoomSpawn(entryId: string): THREE.Vector3 {
    const pack = this.activeStationPack;
    const room = pack?.rooms.get(entryId);
    if (!pack || !room) return new THREE.Vector3(0, 6, 0);
    const elev = getFloorElevationY(pack, room.floorIndex);
    const cx = (room.minX + room.maxX) * 0.5;
    const cy = (room.minY + room.maxY) * 0.5;
    if (entryId === "room.c03_arrivals") return this.atlasToWorld(cx + 3, elev, cy + 2);
    return this.atlasToWorld(cx, elev, cy);
  }

  private getShipCompartmentSpawn(compId: string): THREE.Vector3 {
    const tpl = this.activeShipTemplate;
    const comp = tpl ? resolveCompartmentDef(tpl, compId) : null;
    if (!comp) return this.shipOrigin.clone().add(new THREE.Vector3(0, -1.6, 13));
    const offset = computeShipCompartmentSpawnOffset(comp);
    return this.shipOrigin.clone().add(new THREE.Vector3(offset.x, offset.y, offset.z));
  }

  private highlightStationRoom(entryId: string): void {
    this.activeStationRoomEntry = entryId;
    for (const [id, lt] of this.roomLights) {
      lt.intensity = id === entryId ? 3.4 : 1.35;
    }
  }

  private teleportPlayer(worldPos: THREE.Vector3, yawRad: number): void {
    this.playerGroup.position.copy(worldPos);
    this.playerGroup.rotation.y = yawRad;
    this.camYawRad = yawRad;
  }

  // -- Frame Loop, Movement, Collision & Sync -------------------------------

  private buildOrbitalTransitStage(): void {
    this.orbitalStageBuilt = true;
    this.orbitalRocks.length = 0;

    // 1. Directional starlight for crisp exterior ship shading
    const sun = new THREE.DirectionalLight(0xfff4e0, 2.1);
    sun.position.set(140, 80, -110);
    this.orbitalRoot.add(sun);

    // 2. Sculpted Dray freighter exterior hull + glowing cyan fusion plume
    const ship = new THREE.Group();
    ship.name = "OrbitalPlayerShip";
    const hullMat = new THREE.MeshStandardMaterial({ color: 0x7b8590, roughness: 0.48, metalness: 0.56 });
    const trimMat = new THREE.MeshStandardMaterial({ color: 0x35404d, roughness: 0.52, metalness: 0.64 });
    const accentMat = new THREE.MeshStandardMaterial({
      color: 0xd98a2b,
      emissive: 0x5c3008,
      roughness: 0.42,
      metalness: 0.35,
    });
    const navCyanMat = new THREE.MeshBasicMaterial({ color: 0x52e0ff });
    const navRedMat = new THREE.MeshBasicMaterial({ color: 0xff5a52 });

    const spine = new THREE.Mesh(new THREE.BoxGeometry(3.4, 2.8, 16.5), hullMat);
    ship.add(spine);
    const bow = new THREE.Mesh(new THREE.BoxGeometry(2.4, 2.0, 4.2), trimMat);
    bow.position.set(0, -0.1, 9.8);
    ship.add(bow);
    const bridgeDome = new THREE.Mesh(new THREE.BoxGeometry(2.6, 1.35, 3.8), trimMat);
    bridgeDome.position.set(0, 1.85, 5.2);
    ship.add(bridgeDome);
    const visorGlow = new THREE.Mesh(new THREE.BoxGeometry(2.2, 0.38, 0.35), navCyanMat);
    visorGlow.position.set(0, 2.02, 7.12);
    ship.add(visorGlow);

    // 4 flank cargo pods
    for (const sx of [-2.45, 2.45]) {
      for (const sz of [-2.2, 2.8]) {
        const pod = new THREE.Mesh(new THREE.BoxGeometry(1.75, 2.1, 4.1), accentMat);
        pod.position.set(sx, -0.15, sz);
        ship.add(pod);
      }
    }
    // Engine housing + bell
    const engBlock = new THREE.Mesh(new THREE.BoxGeometry(3.1, 2.7, 3.2), trimMat);
    engBlock.position.set(0, 0, -9.2);
    ship.add(engBlock);
    const bell = new THREE.Mesh(new THREE.CylinderGeometry(1.05, 1.45, 2.1, 14), trimMat);
    bell.rotation.x = Math.PI * 0.5;
    bell.position.set(0, 0, -11.4);
    ship.add(bell);

    // Wingtip nav strobes
    const portLight = new THREE.Mesh(new THREE.SphereGeometry(0.24, 8, 8), navRedMat);
    portLight.position.set(-3.45, 0.5, 4.5);
    ship.add(portLight);
    const stbdLight = new THREE.Mesh(new THREE.SphereGeometry(0.24, 8, 8), navCyanMat);
    stbdLight.position.set(3.45, 0.5, 4.5);
    ship.add(stbdLight);

    // Animated fusion drive plume: it adds light, and its map runs from white at the nozzle to black at the tip,
    // so it fades out. The Unity client does the same.
    const plumeGeo = new THREE.ConeGeometry(1.35, 8.6, 14, 1, true);
    const plumeMat = new THREE.MeshBasicMaterial({
      color: 0x48ccff,
      transparent: true,
      opacity: 0.72,
      map: buildPlumeFadeTexture(),
      blending: THREE.AdditiveBlending,
      side: THREE.DoubleSide,
      depthWrite: false,
    });
    const plume = new THREE.Mesh(plumeGeo, plumeMat);
    plume.rotation.x = -Math.PI * 0.5;
    plume.position.set(0, 0, -16.6);
    ship.add(plume);
    this.orbitalPlumeMesh = plume;

    const weaponBeamMat = new THREE.MeshBasicMaterial({
      color: 0xff4455,
      transparent: true,
      opacity: 0.9,
    });
    const weaponBeam = new THREE.Mesh(new THREE.CylinderGeometry(0.18, 0.12, 34, 8), weaponBeamMat);
    weaponBeam.rotation.x = Math.PI / 2;
    weaponBeam.position.set(0, 0.4, 24);
    weaponBeam.visible = false;
    ship.add(weaponBeam);
    this.orbitalWeaponBeamMesh = weaponBeam;

    const pdcRingMat = new THREE.MeshBasicMaterial({
      color: 0x38d9ff,
      transparent: true,
      opacity: 0.55,
    });
    const pdcRing = new THREE.Mesh(new THREE.TorusGeometry(9.5, 0.14, 8, 36), pdcRingMat);
    pdcRing.rotation.x = Math.PI / 2;
    pdcRing.visible = false;
    ship.add(pdcRing);
    this.orbitalPdcRingMesh = pdcRing;

    const impactBurstMat = new THREE.MeshBasicMaterial({
      color: 0xff8a2a,
      transparent: true,
      opacity: 0.9,
    });
    const impactBurst = new THREE.Mesh(new THREE.SphereGeometry(2.6, 16, 12), impactBurstMat);
    impactBurst.position.set(0, 0.4, 42);
    impactBurst.visible = false;
    ship.add(impactBurst);
    this.orbitalImpactBurstMesh = impactBurst;

    this.orbitalShipGroup = ship;
    this.orbitalRoot.add(ship);

    // 3. Receding Departure Station Berth & Centrifugal Ring
    const station = new THREE.Group();
    station.name = "DepartureStationComplex";
    const stHull = new THREE.MeshStandardMaterial({ color: 0x435061, roughness: 0.55, metalness: 0.52 });
    const stTruss = new THREE.MeshStandardMaterial({ color: 0x2a3340, roughness: 0.6, metalness: 0.6 });
    const stAmber = new THREE.MeshBasicMaterial({ color: 0xffb338 });
    const stCyan = new THREE.MeshBasicMaterial({ color: 0x45d6ff });

    const hub = new THREE.Mesh(new THREE.BoxGeometry(9.5, 9.5, 28), stHull);
    station.add(hub);
    const arm = new THREE.Mesh(new THREE.BoxGeometry(9.5, 2.2, 3.2), stTruss);
    arm.position.set(8.0, 0.8, 4.0);
    station.add(arm);
    const collar = new THREE.Mesh(new THREE.BoxGeometry(1.5, 3.4, 3.8), stCyan);
    collar.position.set(13.0, 0.8, 4.0);
    station.add(collar);
    const beacon = new THREE.Mesh(new THREE.BoxGeometry(0.8, 0.8, 0.8), stAmber);
    beacon.position.set(13.4, 2.9, 4.0);
    station.add(beacon);

    const ring = new THREE.Group();
    ring.position.set(0, 0, -6.5);
    const ringRadius = 17.5;
    for (let i = 0; i < 8; i++) {
      const ang = (i / 8) * Math.PI * 2;
      const seg = new THREE.Mesh(new THREE.BoxGeometry(4.8, 13.5, 5.8), stHull);
      seg.position.set(Math.cos(ang) * ringRadius, Math.sin(ang) * ringRadius, 0);
      seg.rotation.z = ang;
      ring.add(seg);
      if (i % 2 === 0) {
        const spoke = new THREE.Mesh(new THREE.BoxGeometry(ringRadius - 3.5, 1.5, 1.8), stTruss);
        spoke.position.set(Math.cos(ang) * ringRadius * 0.5, Math.sin(ang) * ringRadius * 0.5, 0);
        spoke.rotation.z = ang;
        ring.add(spoke);
      }
    }
    station.add(ring);
    station.position.set(-18, -2.5, -10);
    station.visible = false;
    this.orbitalStationGroup = station;
    this.orbitalStationRing = ring;
    this.orbitalRoot.add(station);

    // 3b. Approaching Destination Station Complex ahead along +Z (visible at progress >= 0.90)
    const appStation = new THREE.Group();
    appStation.name = "DestinationStationComplex";
    const appGreen = new THREE.MeshBasicMaterial({ color: 0x3cf29e });
    const appHub = new THREE.Mesh(new THREE.BoxGeometry(9.5, 9.5, 28), stHull);
    appStation.add(appHub);
    const appArm = new THREE.Mesh(new THREE.BoxGeometry(9.5, 2.2, 3.2), stTruss);
    appArm.position.set(-8.0, 0.8, -4.0);
    appStation.add(appArm);
    const appCollar = new THREE.Mesh(new THREE.BoxGeometry(1.5, 3.4, 3.8), appGreen);
    appCollar.position.set(-13.0, 0.8, -4.0);
    appStation.add(appCollar);
    const appBeacon = new THREE.Mesh(new THREE.BoxGeometry(0.8, 0.8, 0.8), stAmber);
    appBeacon.position.set(-13.4, 2.9, -4.0);
    appStation.add(appBeacon);

    const appRing = new THREE.Group();
    appRing.position.set(0, 0, 6.5);
    for (let i = 0; i < 8; i++) {
      const ang = (i / 8) * Math.PI * 2;
      const seg = new THREE.Mesh(new THREE.BoxGeometry(4.8, 13.5, 5.8), stHull);
      seg.position.set(Math.cos(ang) * ringRadius, Math.sin(ang) * ringRadius, 0);
      seg.rotation.z = ang;
      appRing.add(seg);
      if (i % 2 === 0) {
        const spoke = new THREE.Mesh(new THREE.BoxGeometry(ringRadius - 3.5, 1.5, 1.8), stTruss);
        spoke.position.set(Math.cos(ang) * ringRadius * 0.5, Math.sin(ang) * ringRadius * 0.5, 0);
        spoke.rotation.z = ang;
        appRing.add(spoke);
      }
    }
    appStation.add(appRing);
    appStation.position.set(38, 12, 260);
    appStation.visible = false;
    this.orbitalApproachStationGroup = appStation;
    this.orbitalApproachStationRing = appRing;
    this.orbitalRoot.add(appStation);

    // 4. Distant Planet Globe + Starfield + Drifting Belt Rocks
    const globe = new THREE.Mesh(
      new THREE.SphereGeometry(72, 24, 18),
      new THREE.MeshStandardMaterial({ color: 0x5c5852, roughness: 0.88, metalness: 0.08 }),
    );
    globe.position.set(130, -45, 290);
    this.orbitalGlobe = globe;
    this.orbitalRoot.add(globe);

    const starCount = 320;
    const starPos = new Float32Array(starCount * 3);
    for (let i = 0; i < starCount; i++) {
      const theta = ((i * 73.13) % 360) * (Math.PI / 180);
      const phi = Math.acos(1 - 2 * (((i * 29.37) % 100) / 100));
      const r = 460 + (i % 5) * 35;
      starPos[i * 3] = r * Math.sin(phi) * Math.cos(theta);
      starPos[i * 3 + 1] = r * Math.cos(phi);
      starPos[i * 3 + 2] = r * Math.sin(phi) * Math.sin(theta);
    }
    const starGeo = new THREE.BufferGeometry();
    starGeo.setAttribute("position", new THREE.BufferAttribute(starPos, 3));
    const stars = new THREE.Points(
      starGeo,
      new THREE.PointsMaterial({ color: 0xdbeeff, size: 1.8, sizeAttenuation: true }),
    );
    this.orbitalRoot.add(stars);

    const rockMat = new THREE.MeshStandardMaterial({ color: 0x4b4640, roughness: 0.9, metalness: 0.1 });
    for (let i = 0; i < 8; i++) {
      const ang = i * 0.785;
      const dist = 78 + (i % 3) * 32;
      const rock = new THREE.Mesh(new THREE.DodecahedronGeometry(2.6 + (i % 4) * 1.1, 0), rockMat);
      rock.position.set(Math.cos(ang) * dist, ((i % 5) - 2) * 11, ((i * 55) % 280) - 120);
      this.orbitalRoot.add(rock);
      this.orbitalRocks.push(rock);
    }
  }

  /** Current brachistochrone flip-and-burn phase while orbital transit mode is active (Wave 169). */
  get orbitalTransitPhase(): OrbitalFlipBurnPhase {
    return this.orbitalTransitPhaseState;
  }

  /** Current orbital exterior hull yaw in degrees (0 = accel burn prograde, 180 = braking burn retrograde). */
  get orbitalShipYawDeg(): number {
    return this.orbitalShipYawDegState;
  }

  private stepOrbitalTransit(dt: number): void {
    this.orbitalClockSec += dt;

    const depStart = this.orbitalDepartureStartedAtMs;
    const elapsedDepSec = depStart !== null ? Math.max(0, (Date.now() - depStart) / 1000) : 999;
    const isDeparting = depStart !== null && elapsedDepSec < 10.5;
    const depProg = isDeparting ? Math.min(1, elapsedDepSec / 10.5) : 1;
    const flip = classifyFlipBurnPhase(isDeparting, this.orbitalProgress01, this.orbitalPhases);
    this.orbitalTransitPhaseState = flip.phase;
    this.orbitalShipYawDegState = flip.yawDeg;
    const isFinalApproach = flip.phase === "approach";

    if (this.orbitalStationGroup) {
      if (isDeparting) {
        const ease = depProg * depProg * (1.25 - 0.25 * depProg);
        this.orbitalStationGroup.visible = true;
        this.orbitalStationGroup.position.set(
          -18 + (-72) * ease,
          -2.5 + (-18) * ease,
          -10 + (-300) * ease,
        );
        if (this.orbitalStationRing) {
          this.orbitalStationRing.rotation.z += dt * 0.24;
        }
      } else {
        this.orbitalStationGroup.visible = false;
      }
    }

    if (this.orbitalApproachStationGroup) {
      if (isFinalApproach) {
        const t = Math.max(0, Math.min(1, (this.orbitalProgress01 - 0.9) / 0.1));
        const ease = 1 - (1 - t) * (1 - t);
        this.orbitalApproachStationGroup.visible = true;
        this.orbitalApproachStationGroup.position.set(
          38 + (15 - 38) * ease,
          12 + (2 - 12) * ease,
          260 + (32 - 260) * ease,
        );
        if (this.orbitalApproachStationRing) {
          this.orbitalApproachStationRing.rotation.z -= dt * 0.22;
        }
      } else {
        this.orbitalApproachStationGroup.visible = false;
      }
    }

    if (this.orbitalShipGroup) {
      this.orbitalShipGroup.rotation.y = (flip.yawDeg * Math.PI) / 180;
      if (isDeparting) {
        const vib = (1 - depProg * 0.65) * 0.06;
        this.orbitalShipGroup.position.set(
          Math.sin(this.orbitalClockSec * 22) * vib,
          Math.cos(this.orbitalClockSec * 18) * vib,
          0,
        );
      } else {
        const amp = isFinalApproach ? 0.12 : flip.phase === "flip" ? 0.16 : 0.24;
        this.orbitalShipGroup.position.set(0, Math.sin(this.orbitalClockSec * 0.65) * amp, 0);
      }
    }

    if (this.orbitalPlumeMesh) {
      const plumeAllowed =
        (isDeparting || this.orbitalBurning) && flip.phase !== "coast" && !this.lastHolotankHullWrecked && !this.lastHolotankDockingActive;
      this.orbitalPlumeMesh.visible = plumeAllowed;
      if (plumeAllowed) {
        const baseScale = isDeparting ? 1.28 + depProg * 0.22 : flip.plumeScale;
        const pulseAmp = flip.phase === "flip" ? 0.03 : 0.09;
        const pulse = Math.max(
          0.12,
          baseScale + Math.sin(this.orbitalClockSec * (isDeparting ? 16 : 5)) * pulseAmp,
        );
        this.orbitalPlumeMesh.scale.set(pulse, pulse * (isDeparting ? 1.35 : 1.0), pulse);
      }
    }

    if (this.orbitalWeaponPulseRemainingSec > 0) {
      this.orbitalWeaponPulseRemainingSec = Math.max(0, this.orbitalWeaponPulseRemainingSec - dt);
      if (this.orbitalWeaponBeamMesh) {
        this.orbitalWeaponBeamMesh.visible =
          !this.lastHolotankHullWrecked &&
          !this.lastHolotankDockingActive &&
          this.orbitalWeaponPulseRemainingSec > 0;
        const mat = this.orbitalWeaponBeamMesh.material as THREE.MeshBasicMaterial;
        mat.opacity = Math.min(0.95, this.orbitalWeaponPulseRemainingSec * 1.4);
      }
    }
    if (this.orbitalPdcPulseRemainingSec > 0) {
      this.orbitalPdcPulseRemainingSec = Math.max(0, this.orbitalPdcPulseRemainingSec - dt);
      if (this.orbitalPdcRingMesh) {
        this.orbitalPdcRingMesh.visible =
          !this.lastHolotankHullWrecked &&
          !this.lastHolotankDockingActive &&
          this.orbitalPdcPulseRemainingSec > 0;
        this.orbitalPdcRingMesh.rotation.z += dt * 2.4;
        const mat = this.orbitalPdcRingMesh.material as THREE.MeshBasicMaterial;
        mat.opacity = Math.min(0.75, this.orbitalPdcPulseRemainingSec * 0.7);
      }
    }
    if (this.orbitalImpactPulseRemainingSec > 0) {
      this.orbitalImpactPulseRemainingSec = Math.max(0, this.orbitalImpactPulseRemainingSec - dt);
      if (this.orbitalImpactBurstMesh) {
        this.orbitalImpactBurstMesh.visible = this.orbitalImpactPulseRemainingSec > 0;
        const dur = this.orbitalImpactPulseIsKill ? 1.4 : 0.85;
        const remain = Math.max(0, Math.min(1, this.orbitalImpactPulseRemainingSec / dur));
        const baseScale = this.orbitalImpactPulseIsKill ? 1.45 : 1.0;
        this.orbitalImpactBurstMesh.scale.setScalar(baseScale * (1.0 + (1.0 - remain) * 1.8));
        const mat = this.orbitalImpactBurstMesh.material as THREE.MeshBasicMaterial;
        mat.opacity = Math.min(0.95, remain * 1.15);
      }
    }

    if (this.orbitalGlobe) {
      this.orbitalGlobe.rotation.y += dt * 0.025;
    }

    const rockSpeedMul = isFinalApproach ? 0.35 : 1.0;
    for (let i = 0; i < this.orbitalRocks.length; i++) {
      const rk = this.orbitalRocks[i]!;
      rk.position.z -= dt * (11 + (i % 3) * 4) * rockSpeedMul;
      if (rk.position.z < -160) rk.position.z = 180;
      rk.rotation.y += dt * (0.25 + (i % 3) * 0.12);
    }

    // Gentle auto-orbit camera around ship (immediately yields when player drags)
    if (!this.rmbOrbiting) {
      this.orbitalCamYawRad = (this.orbitalCamYawRad + dt * 0.065) % (Math.PI * 2);
    }
    const target = this.tmpVecA.copy(this.orbitalOrigin);
    if (this.orbitalShipGroup) {
      target.add(this.orbitalShipGroup.position);
    }
    const hDist = Math.cos(this.orbitalCamPitchRad) * this.orbitalCamDist;
    const vDist = Math.sin(this.orbitalCamPitchRad) * this.orbitalCamDist;
    this.camera.position.set(
      target.x + Math.sin(this.orbitalCamYawRad) * hDist,
      target.y + vDist + 1.8,
      target.z - Math.cos(this.orbitalCamYawRad) * hDist,
    );
    this.camera.lookAt(target);
  }

  private readonly onFrame = (nowMs: number): void => {
    if (this.disposed || this.contextLost) {
      this.rafId = 0;
      return;
    }
    this.rafId = requestAnimationFrame(this.onFrame);
    const dt = Math.min(0.08, Math.max(0.001, (nowMs - this.lastFrameMs) / 1000));
    this.lastFrameMs = nowMs;

    if (this.orbitalModeActive) {
      this.stepOrbitalTransit(dt);
    } else {
      this.stepPlayerLocomotion(dt);
      this.stepActors(dt);
      // Seen from Phobos, Mars turns once in 11 hours of the game: 0.22 degrees a second at the live clock of 24 to 1.
      for (const planet of this.viewPlanets) planet.rotation.y += dt * 0.0038;
      if (this.holotankContactsGroup) {
        this.holotankContactsGroup.rotation.y += dt * 0.28;
        if (this.holotankCombatVfxGroup) {
          this.holotankCombatVfxGroup.rotation.y = this.holotankContactsGroup.rotation.y;
        }
      }
      this.stepHolotankCombatVfx(dt);
      if (this.holoTransitShipMesh) {
        this.holoTransitShipMesh.scale.setScalar(0.068 * (1 + 0.18 * Math.sin(nowMs * 0.005)));
      }
      this.updateCameraTransform();
      this.updateFocusedInteractable();
      this.sync3DPositionWithServer(nowMs);
    }

    if (this.renderer) {
      this.renderer.render(this.scene, this.camera);
    }
  };

  private stepPlayerLocomotion(dt: number): void {
    const blocked =
      this.cb.isUiBlockingInput() ||
      (typeof document !== "undefined" && isTextField(document.activeElement));

    let fwdIn = 0;
    let rightIn = 0;
    let sprint = false;
    if (!blocked) {
      if (this.keysDown.has("KeyW") || this.keysDown.has("ArrowUp")) fwdIn += 1;
      if (this.keysDown.has("KeyS") || this.keysDown.has("ArrowDown")) fwdIn -= 1;
      if (this.keysDown.has("KeyD") || this.keysDown.has("ArrowRight")) rightIn += 1;
      if (this.keysDown.has("KeyA") || this.keysDown.has("ArrowLeft")) rightIn -= 1;
      sprint = this.keysDown.has("ShiftLeft") || this.keysDown.has("ShiftRight");
    }

    const safeDt = Math.max(0.001, dt);
    const maxSpeed = sprint ? 6.8 : 4.3;
    const { dx: rawDx, dz: rawDz } = computeRightHandedMoveDelta(
      this.camYawRad,
      fwdIn,
      rightIn,
      maxSpeed,
      safeDt,
    );
    const desiredMag = Math.hypot(rawDx, rawDz);
    const hasMoveInput = desiredMag > 1e-6;
    const targetSpeed = hasMoveInput ? maxSpeed : 0;
    const prevSpeed = this.playerCurrentSpeed;
    const speedRate = targetSpeed >= this.playerCurrentSpeed ? 20 : 26;
    const speedStep = speedRate * safeDt;
    if (Math.abs(targetSpeed - this.playerCurrentSpeed) <= speedStep) {
      this.playerCurrentSpeed = targetSpeed;
    } else {
      this.playerCurrentSpeed += Math.sign(targetSpeed - this.playerCurrentSpeed) * speedStep;
    }
    const rawAccel = (this.playerCurrentSpeed - prevSpeed) / safeDt;
    const accelDamp = 1 - Math.exp(-10 * safeDt);
    this.playerForwardAccelMps2 +=
      (Math.max(-18, Math.min(18, rawAccel)) - this.playerForwardAccelMps2) * accelDamp;

    let rawTurnRate = 0;
    if (hasMoveInput) {
      this.playerLastDirX = rawDx / desiredMag;
      this.playerLastDirZ = rawDz / desiredMag;
      const targetYaw = Math.atan2(this.playerLastDirX, this.playerLastDirZ);
      const prevYaw = this.playerGroup.rotation.y;
      const nextYaw = lerpAngleShortestRad(prevYaw, targetYaw, 1 - Math.exp(-13 * safeDt));
      let dYaw = (nextYaw - prevYaw) % (Math.PI * 2);
      if (dYaw > Math.PI) dYaw -= Math.PI * 2;
      if (dYaw < -Math.PI) dYaw += Math.PI * 2;
      rawTurnRate = dYaw / safeDt;
      this.playerGroup.rotation.y = nextYaw;
    }
    const turnDamp = 1 - Math.exp(-12 * safeDt);
    this.playerTurnRateRadPerSec +=
      (Math.max(-6, Math.min(6, rawTurnRate)) - this.playerTurnRateRadPerSec) * turnDamp;

    const prevPlayerY = this.playerGroup.position.y;
    if (this.playerCurrentSpeed > 0.04) {
      const moveDist = this.playerCurrentSpeed * safeDt;
      this.tryMovePlayerAxis(this.playerLastDirX * moveDist, 0);
      this.tryMovePlayerAxis(0, this.playerLastDirZ * moveDist);
      this.snapPlayerToDeckOrStair();
    }
    const rawVertMps =
      !this.seatedAtHelm && this.playerCurrentSpeed > 0.15
        ? Math.max(-4.5, Math.min(4.5, (this.playerGroup.position.y - prevPlayerY) / safeDt))
        : 0;
    const targetStairGrade =
      Math.abs(rawVertMps) > 0.14 ? Math.max(-1, Math.min(1, rawVertMps / 1.4)) : 0;
    this.playerStairGradeBlend +=
      (targetStairGrade - this.playerStairGradeBlend) * (1 - Math.exp(-9 * safeDt));

    const targetLoco = Math.min(1, this.playerCurrentSpeed / 4.2);
    const targetSprint = sprint && this.playerCurrentSpeed > 4.8 ? 1 : 0;
    this.playerLocoBlend += (targetLoco - this.playerLocoBlend) * Math.min(1, safeDt * 9);
    this.playerSprintBlend += (targetSprint - this.playerSprintBlend) * Math.min(1, safeDt * 7);
    this.playerIdlePhase = (this.playerIdlePhase + safeDt * 2.15) % (Math.PI * 200);
    if (!this.seatedAtHelm && this.playerCurrentSpeed > 0.08) {
      const stairBoost = 1 + Math.abs(this.playerStairGradeBlend) * 0.14;
      const cadence =
        (7.4 + 4.2 * this.playerSprintBlend) *
        Math.max(0.5, Math.min(1.35, this.playerCurrentSpeed / 4.3)) *
        stairBoost;
      this.playerWalkPhase += safeDt * cadence;
      const halfStep = Math.floor(this.playerWalkPhase / Math.PI);
      if (halfStep !== this.playerLastStrideHalfStep && this.playerLocoBlend > 0.2) {
        this.playerLastStrideHalfStep = halfStep;
        this.playerFootstepCount += 1;
        tacsimAudio.playFootstep(
          this.isAboardShip,
          this.playerSprintBlend > 0.35,
          Math.abs(this.playerStairGradeBlend) > 0.25,
        );
      }
      if (this.playerWalkPhase > Math.PI * 200) {
        this.playerWalkPhase -= Math.PI * 200;
        this.playerLastStrideHalfStep = Math.floor(this.playerWalkPhase / Math.PI);
      }
    } else if (this.seatedAtHelm || this.playerLocoBlend < 0.05) {
      this.playerLastStrideHalfStep = -1;
    }

    if (this.playerEmote !== "none") {
      if (this.playerSprintBlend > 0.35) {
        this.playerEmote = "none";
        this.playerEmoteElapsed = 0;
        this.playerEmoteDuration = 0;
      } else {
        this.playerEmoteElapsed += safeDt;
        if (this.playerEmoteElapsed >= this.playerEmoteDuration) {
          this.playerEmote = "none";
          this.playerEmoteElapsed = 0;
          this.playerEmoteDuration = 0;
        }
      }
    }
    const targetEmoteBlend =
      this.playerEmote !== "none" && this.playerEmoteDuration > 0.01
        ? Math.min(
            Math.min(1, this.playerEmoteElapsed / 0.22),
            Math.min(1, (this.playerEmoteDuration - this.playerEmoteElapsed) / 0.30),
          )
        : 0;
    this.playerEmoteBlend += (targetEmoteBlend - this.playerEmoteBlend) * Math.min(1, safeDt * 10);
    if (this.seatedAtHelm) {
      this.playerSeatedConsolePhase = (this.playerSeatedConsolePhase + safeDt * 2.6) % (Math.PI * 200);
    }

    if (!this.seatedAtHelm) {
      if (this.playerPrevVertMps < -1.1 && rawVertMps > -0.25) {
        const dropInt = Math.max(0.55, Math.min(1, (-this.playerPrevVertMps - 0.8) / 2.2));
        this.playerLandingRecoilBlend = Math.max(this.playerLandingRecoilBlend, dropInt);
      } else if (this.playerForwardAccelMps2 < -4.2 && this.playerCurrentSpeed > 1.2) {
        const brakeInt = Math.max(0.35, Math.min(0.75, ((-this.playerForwardAccelMps2 - 3.6) / 6.0) * 0.75));
        this.playerLandingRecoilBlend = Math.max(this.playerLandingRecoilBlend, brakeInt);
      }
    } else {
      this.playerLandingRecoilBlend = 0;
    }
    this.playerPrevVertMps = rawVertMps;
    this.playerLandingRecoilBlend = Math.max(0, this.playerLandingRecoilBlend - safeDt * 2.8);

    const canIdleFidget =
      !this.seatedAtHelm &&
      this.playerLocoBlend < 0.08 &&
      this.playerEmote === "none" &&
      this.playerLandingRecoilBlend < 0.15;
    if (!canIdleFidget) {
      this.playerIdleStillSec = 0;
      this.playerIdleFidget = "none";
      this.playerIdleFidgetElapsed = 0;
      this.playerIdleFidgetDuration = 0;
    } else if (this.playerIdleFidget !== "none") {
      this.playerIdleFidgetElapsed += safeDt;
      if (this.playerIdleFidgetElapsed >= this.playerIdleFidgetDuration) {
        this.playerIdleFidget = "none";
        this.playerIdleFidgetElapsed = 0;
        this.playerIdleFidgetDuration = 0;
        this.playerIdleStillSec = 0;
      }
    } else {
      this.playerIdleStillSec += safeDt;
      if (this.playerIdleStillSec >= 3.5) {
        this.playerIdleStillSec = 0;
        const seq: readonly AvatarIdleFidgetKind[] = ["scan", "wrist_slate", "weight_shift"];
        this.playerIdleFidget = seq[this.playerIdleFidgetIdx % seq.length] ?? "scan";
        this.playerIdleFidgetIdx = (this.playerIdleFidgetIdx + 1) % seq.length;
        this.playerIdleFidgetElapsed = 0;
        this.playerIdleFidgetDuration = this.playerIdleFidget === "wrist_slate" ? 2.4 : 2.7;
      }
    }
    const targetFidgetBlend =
      canIdleFidget && this.playerIdleFidget !== "none" && this.playerIdleFidgetDuration > 0.01
        ? Math.min(
            Math.min(1, this.playerIdleFidgetElapsed / 0.35),
            Math.min(1, (this.playerIdleFidgetDuration - this.playerIdleFidgetElapsed) / 0.40),
          )
        : 0;
    this.playerIdleFidgetBlend +=
      (targetFidgetBlend - this.playerIdleFidgetBlend) * Math.min(1, safeDt * 6);

    let targetYaw = 0;
    let targetPitch = 0;
    if (this.focusedInteractable) {
      const dx = this.focusedInteractable.worldPos.x - this.playerGroup.position.x;
      const dy = this.focusedInteractable.worldPos.y + 1.35 - (this.playerGroup.position.y + 1.55);
      const dz = this.focusedInteractable.worldPos.z - this.playerGroup.position.z;
      const planarSq = dx * dx + dz * dz;
      if (planarSq > 0.09 && planarSq < 100) {
        const bearing = Math.atan2(dx, dz);
        let rel = (bearing - this.playerGroup.rotation.y) % (Math.PI * 2);
        if (rel > Math.PI) rel -= Math.PI * 2;
        if (rel < -Math.PI) rel += Math.PI * 2;
        if (Math.abs(rel) < 1.3) {
          targetYaw = Math.max(-0.45, Math.min(0.45, rel * 0.45));
          targetPitch = Math.max(
            -0.28,
            Math.min(0.25, -Math.atan2(dy, Math.max(0.5, Math.sqrt(planarSq))) * 0.65),
          );
        }
      }
    }
    const headAlpha = 1 - Math.exp(-8 * safeDt);
    this.playerHeadLookYawRad += (targetYaw - this.playerHeadLookYawRad) * headAlpha;
    this.playerHeadLookPitchRad += (targetPitch - this.playerHeadLookPitchRad) * headAlpha;

    applyFluidLocomotionPose(this.playerRig, {
      walkPhase: this.playerWalkPhase,
      idlePhase: this.playerIdlePhase,
      locoBlend: this.playerLocoBlend,
      sprintBlend: this.playerSprintBlend,
      turnRateRadPerSec: this.playerTurnRateRadPerSec,
      forwardAccelMps2: this.playerForwardAccelMps2,
      headLookYawRad: this.playerHeadLookYawRad,
      headLookPitchRad: this.playerHeadLookPitchRad,
      seated: this.seatedAtHelm,
      seatedConsolePhase: this.playerSeatedConsolePhase,
      emote: this.playerEmote,
      emoteBlend: this.playerEmoteBlend,
      emotePhase: this.playerEmoteElapsed,
      stairGradeBlend: this.playerStairGradeBlend,
      landingRecoilBlend: this.playerLandingRecoilBlend,
      idleFidget: this.playerIdleFidget,
      idleFidgetBlend: this.playerIdleFidgetBlend,
      idleFidgetPhase: this.playerIdleFidgetElapsed,
    });
  }

  private tryMovePlayerAxis(dx: number, dz: number): void {
    const curX = this.playerGroup.position.x;
    const curZ = this.playerGroup.position.z;
    const nextX = curX + dx;
    const nextZ = curZ + dz;
    const y = this.playerGroup.position.y;
    const r = 0.36;
    this.tmpVecA.set(nextX - r, y + 0.35, nextZ - r);
    this.tmpVecB.set(nextX + r, y + 1.65, nextZ + r);
    this.tmpProbeBox.set(this.tmpVecA, this.tmpVecB);
    const list = this.isAboardShip ? this.shipWallObstacles : this.wallObstacles;
    for (const box of list) {
      if (!this.tmpProbeBox.intersectsBox(box)) continue;
      // Unstuck escape: if the player is already intersecting this collider before moving,
      // allow steps that strictly move away from the collider's XZ center so they can never be trapped.
      const alreadyInside =
        curX + r > box.min.x &&
        curX - r < box.max.x &&
        curZ + r > box.min.z &&
        curZ - r < box.max.z &&
        y + 1.65 > box.min.y &&
        y + 0.35 < box.max.y;
      if (alreadyInside) {
        const bx = (box.min.x + box.max.x) * 0.5;
        const bz = (box.min.z + box.max.z) * 0.5;
        const curDistSq = (curX - bx) * (curX - bx) + (curZ - bz) * (curZ - bz);
        const nextDistSq = (nextX - bx) * (nextX - bx) + (nextZ - bz) * (nextZ - bz);
        if (nextDistSq > curDistSq) continue;
      }
      return;
    }
    this.playerGroup.position.x = nextX;
    this.playerGroup.position.z = nextZ;
  }

  private snapPlayerToDeckOrStair(): void {
    const pos = this.playerGroup.position;
    const stairs = this.isAboardShip ? this.shipStairs : this.stationStairs;
    for (const st of stairs) {
      if (pos.x >= st.minX && pos.x <= st.maxX && pos.z >= st.minZ && pos.z <= st.maxZ) {
        const dx = st.pB.x - st.pA.x;
        const dz = st.pB.z - st.pA.z;
        const denom = dx * dx + dz * dz;
        const rawT =
          denom > 0.0001 ? ((pos.x - st.pA.x) * dx + (pos.z - st.pA.z) * dz) / denom : 0.5;
        const t = Math.max(0, Math.min(1, rawT));
        const stairY = st.pA.y + (st.pB.y - st.pA.y) * t;
        if (Math.abs(pos.y - stairY) < 2.2) {
          pos.y = stairY;
          return;
        }
      }
    }

    if (this.isAboardShip && this.activeShipTemplate) {
      const lp = this.tmpVecA.copy(pos).sub(this.shipOrigin);
      const compId = tryFindContainingCompartment(this.activeShipTemplate, lp, this.activeShipCompartment, 0.55);
      const comp = compId ? resolveCompartmentDef(this.activeShipTemplate, compId) : null;
      if (comp) {
        pos.y = this.shipOrigin.y + comp.localCenter.y - comp.localSize.y * 0.5;
      }
    } else if (!this.isAboardShip && this.activeStationPack) {
      const rId = tryFindContainingRoomWithHysteresis(
        this.activeStationPack,
        pos,
        this.originOffsetX,
        this.originOffsetZ,
        this.activeStationRoomEntry,
      );
      const room = rId ? this.activeStationPack.rooms.get(rId) : null;
      if (room) {
        pos.y = getFloorElevationY(this.activeStationPack, room.floorIndex);
      }
    }
  }

  private stepActors(dt: number): void {
    const nowWallMs = Date.now();
    const safeDt = Math.max(0.001, dt);
    for (const rec of this.spawnedActors.values()) {
      const cur = rec.group.position;
      const dist = cur.distanceTo(rec.targetPos);
      rec.idlePhase = (rec.idlePhase + safeDt * 2.05) % (Math.PI * 200);
      let rawTurnRate = 0;
      if (dist > 0.02) {
        const step = Math.min(dist, 3.2 * safeDt);
        const dir = this.tmpVecA.copy(rec.targetPos).sub(cur).normalize();
        cur.addScaledVector(dir, step);
        const targetYaw = Math.atan2(dir.x, dir.z);
        const prevYaw = rec.group.rotation.y;
        const nextYaw = lerpAngleShortestRad(prevYaw, targetYaw, 1 - Math.exp(-11 * safeDt));
        let dYaw = (nextYaw - prevYaw) % (Math.PI * 2);
        if (dYaw > Math.PI) dYaw -= Math.PI * 2;
        if (dYaw < -Math.PI) dYaw += Math.PI * 2;
        rawTurnRate = dYaw / safeDt;
        rec.group.rotation.y = nextYaw;
        rec.walkPhase = (rec.walkPhase + safeDt * 7.8) % (Math.PI * 200);
        rec.locoBlend += (1 - rec.locoBlend) * Math.min(1, safeDt * 8);
      } else {
        rec.locoBlend += (0 - rec.locoBlend) * Math.min(1, safeDt * 9);
      }
      rec.turnRateRadPerSec +=
        (Math.max(-5, Math.min(5, rawTurnRate)) - rec.turnRateRadPerSec) * (1 - Math.exp(-10 * safeDt));
      // Wave 198 + 211 + 214: Conversational turn-toward-speaker/colleague, thinking chin-rest pose,
      // open-palm colleague handoff gesture, and staggered living idle fidgets
      const speaking = rec.speechExpiresAt > nowWallMs;
      const thinking = !speaking && rec.lastIsTyping && rec.isNpc;
      let handoffColleague: SpawnedActorRecord | null = null;
      if (speaking && rec.lastRenderedLabel) {
        const allActorRefs: { id: string; name: string }[] = [];
        for (const other of this.spawnedActors.values()) {
          allActorRefs.push({ id: other.id, name: other.name });
        }
        const colleagueId = detectAddressedColleagueId(rec.id, rec.lastRenderedLabel, allActorRefs);
        if (colleagueId) {
          handoffColleague = this.spawnedActors.get(colleagueId) ?? null;
        }
      }
      let actorHeadLookRad = 0;
      let actorHeadPitchRad = 0;
      if (dist <= 0.05) {
        const focusTargetPos = handoffColleague ? handoffColleague.group.position : this.playerGroup.position;
        const attn = computeConversationalActorAttention(
          rec.group.rotation.y,
          cur,
          focusTargetPos,
          speaking || thinking,
          safeDt,
        );
        rec.group.rotation.y = attn.nextBodyYawRad;
        actorHeadLookRad = attn.headLookYawRad;
        actorHeadPitchRad = attn.headLookPitchRad;
      }

      const canFidget = dist <= 0.05 && rec.locoBlend < 0.08 && !speaking && !thinking;
      if (canFidget) {
        if (rec.idleFidget === "none") {
          rec.idleFidgetCooldown -= safeDt;
          if (rec.idleFidgetCooldown <= 0) {
            const cycle: readonly AvatarIdleFidgetKind[] = ["scan", "wrist_slate", "weight_shift"];
            rec.idleFidget = cycle[rec.nextIdleFidgetIdx % cycle.length] ?? "scan";
            rec.nextIdleFidgetIdx = (rec.nextIdleFidgetIdx + 1) % cycle.length;
            rec.idleFidgetElapsed = 0;
            rec.idleFidgetDuration = rec.idleFidget === "wrist_slate" ? 2.5 : 2.9;
            rec.idleFidgetCooldown = 5.4;
          }
        } else {
          rec.idleFidgetElapsed += safeDt;
          if (rec.idleFidgetElapsed >= rec.idleFidgetDuration) {
            rec.idleFidget = "none";
            rec.idleFidgetElapsed = 0;
            rec.idleFidgetDuration = 0;
          }
        }
      } else {
        rec.idleFidget = "none";
        rec.idleFidgetElapsed = 0;
        rec.idleFidgetDuration = 0;
      }
      const targetFidgetBlend =
        rec.idleFidget !== "none" && rec.idleFidgetDuration > 0.01
          ? Math.min(
              1,
              Math.min(rec.idleFidgetElapsed / 0.4, (rec.idleFidgetDuration - rec.idleFidgetElapsed) / 0.45),
            )
          : 0;
      rec.idleFidgetBlend +=
        (Math.max(0, targetFidgetBlend) - rec.idleFidgetBlend) * Math.min(1, safeDt * 7);

      const actorEmote: AvatarEmoteKind = speaking
        ? handoffColleague
          ? "handoff"
          : "talk"
        : thinking
          ? "think"
          : "none";
      const actorEmoteBlend = speaking ? 0.85 : thinking ? 0.78 : 0;

      applyFluidLocomotionPose(rec.rig, {
        walkPhase: rec.walkPhase,
        idlePhase: rec.idlePhase,
        locoBlend: rec.locoBlend,
        sprintBlend: 0,
        turnRateRadPerSec: rec.turnRateRadPerSec,
        forwardAccelMps2: 0,
        headLookYawRad: actorHeadLookRad,
        headLookPitchRad: actorHeadPitchRad,
        emote: actorEmote,
        emoteBlend: actorEmoteBlend,
        emotePhase: rec.idlePhase * 1.4,
        idleFidget: rec.idleFidget,
        idleFidgetBlend: rec.idleFidgetBlend,
        idleFidgetPhase: rec.idleFidgetElapsed,
      });

      // Keep actor interactable position synced with live avatar movement
      rec.interactable.worldPos.copy(cur);

      // Automatically clear expired speech bubbles without waiting for reactive events (`W3D-L2`)
      if (rec.speechExpiresAt > 0 && nowWallMs >= rec.speechExpiresAt) {
        rec.speechExpiresAt = 0;
        this.renderActorBillboard(rec, rec.actor, "", rec.lastIsTyping);
      }

      // Clamp billboard inside safe room bounds so speech bubbles never clip into walls
      const sb = rec.safeBounds;
      const minX = sb.minX + sb.margin;
      const maxX = sb.maxX - sb.margin;
      const minZ = sb.minZ + sb.margin;
      const maxZ = sb.maxZ - sb.margin;
      const bx = minX < maxX ? Math.max(minX, Math.min(maxX, cur.x)) : (sb.minX + sb.maxX) * 0.5;
      const bz = minZ < maxZ ? Math.max(minZ, Math.min(maxZ, cur.z)) : (sb.minZ + sb.maxZ) * 0.5;
      const questBob =
        rec.questMarker && rec.questMarker.marker !== "in_progress"
          ? Math.sin(nowWallMs * 0.0045) * 0.08
          : 0;
      rec.billboardSprite.position.set(bx, cur.y + 2.45 + questBob, bz);
    }
  }

  /** Wave 201: Cycle Bridge Holo-Tank 3D inspection magnification (0 = normal 1×, 1 = 1.8×, 2 = 2.8×). */
  public setBridgeHoloZoomLevel(level: 0 | 1 | 2): void {
    const clamped: 0 | 1 | 2 = level === 2 ? 2 : level === 1 ? 1 : 0;
    if (this.bridgeHoloZoomLevel === clamped) return;
    this.bridgeHoloZoomLevel = clamped;
    this.updateCameraTransform();
  }

  public getBridgeHoloZoomLevel(): 0 | 1 | 2 {
    return this.bridgeHoloZoomLevel;
  }

  public getHolotankRangeRingCountForTest(): number {
    return this.holotankRangeRingsGroup?.children.length ?? 0;
  }

  public getHolotankLockTetherCountForTest(): number {
    if (!this.holotankContactsGroup) return 0;
    return this.holotankContactsGroup.children.filter(
      (ch) => ch.userData["holoKind"] === "lock_tether",
    ).length;
  }

  public getHolotankCombatVfxStateForTest(): {
    beamVisible: boolean;
    pdcVisible: boolean;
    impactVisible: boolean;
    impactIsKill: boolean;
    lockedPosTracked: boolean;
    contactsChildCount: number;
  } {
    return {
      beamVisible: this.holotankBeamMesh?.visible === true && this.holotankWeaponPulseRemainingSec > 0,
      pdcVisible: this.holotankPdcRingMesh?.visible === true && this.holotankPdcPulseRemainingSec > 0,
      impactVisible:
        this.holotankImpactBurstMesh?.visible === true && this.holotankImpactPulseRemainingSec > 0,
      impactIsKill: this.holotankImpactPulseIsKill,
      lockedPosTracked: this.holotankLockedPos !== null,
      contactsChildCount: this.holotankContactsGroup?.children.length ?? 0,
    };
  }

  public stepHolotankCombatVfxForTest(dt: number): void {
    this.stepHolotankCombatVfx(dt);
  }

  private stepHolotankCombatVfx(dt: number): void {
    if (dt <= 0) return;
    if (this.holotankWeaponPulseRemainingSec > 0) {
      this.holotankWeaponPulseRemainingSec = Math.max(0, this.holotankWeaponPulseRemainingSec - dt);
      if (this.holotankBeamMesh) {
        const alive =
          !this.lastHolotankHullWrecked &&
          !this.lastHolotankDockingActive &&
          this.holotankWeaponPulseRemainingSec > 0;
        this.holotankBeamMesh.visible = alive;
        if (alive) {
          const remain = Math.max(
            0,
            Math.min(1, this.holotankWeaponPulseRemainingSec / Math.max(0.1, this.holotankWeaponPulseDurationSec)),
          );
          const mat = this.holotankBeamMesh.material as THREE.MeshBasicMaterial;
          mat.opacity = Math.min(0.95, remain * 1.15);
        }
      }
    }
    if (this.holotankPdcPulseRemainingSec > 0) {
      this.holotankPdcPulseRemainingSec = Math.max(0, this.holotankPdcPulseRemainingSec - dt);
      if (this.holotankPdcRingMesh) {
        const alive =
          !this.lastHolotankHullWrecked &&
          !this.lastHolotankDockingActive &&
          this.holotankPdcPulseRemainingSec > 0;
        this.holotankPdcRingMesh.visible = alive;
        if (alive) {
          const remain = Math.max(0, Math.min(1, this.holotankPdcPulseRemainingSec / 1.2));
          const progress = 1 - remain;
          this.holotankPdcRingMesh.scale.setScalar(1 + progress * 2.2);
          const mat = this.holotankPdcRingMesh.material as THREE.MeshBasicMaterial;
          mat.opacity = Math.min(0.9, remain * 1.1);
        }
      }
    }
    if (this.holotankImpactPulseRemainingSec > 0) {
      this.holotankImpactPulseRemainingSec = Math.max(0, this.holotankImpactPulseRemainingSec - dt);
      if (this.holotankImpactBurstMesh) {
        const alive = this.holotankImpactPulseRemainingSec > 0;
        this.holotankImpactBurstMesh.visible = alive;
        if (alive) {
          const dur = this.holotankImpactPulseIsKill ? 1.35 : 0.85;
          const remain = Math.max(0, Math.min(1, this.holotankImpactPulseRemainingSec / dur));
          const baseScale = this.holotankImpactPulseIsKill ? 1.55 : 1.0;
          this.holotankImpactBurstMesh.scale.setScalar(baseScale * (1 + (1 - remain) * 1.7));
          const mat = this.holotankImpactBurstMesh.material as THREE.MeshBasicMaterial;
          mat.opacity = Math.min(0.96, remain * 1.2);
        }
      }
    }
  }

  public getHolotankVelocityVectorCountForTest(): number {
    if (!this.holotankContactsGroup) return 0;
    return this.holotankContactsGroup.children.filter(
      (ch) => ch.userData["holoKind"] === "velocity_vector",
    ).length;
  }

  public getCameraDistanceToHolotankForTest(): number | null {
    if (!this.holotankContactsGroup) return null;
    const worldTarget = this.holotankContactsGroup.position.clone().add(this.shipOrigin);
    return this.camera.position.distanceTo(worldTarget);
  }

  private updateCameraTransform(): void {
    if (this.isAboardShip && this.bridgeHoloZoomLevel > 0 && this.holotankContactsGroup) {
      const target = this.tmpVecA.copy(this.holotankContactsGroup.position).add(this.shipOrigin);
      const zoomDist = this.bridgeHoloZoomLevel === 2 ? 1.12 : 1.95;
      const zoomPitch = Math.max(0.42, Math.min(1.12, this.camPitchRad + 0.22));
      const hDist = Math.cos(zoomPitch) * zoomDist;
      const vDist = Math.sin(zoomPitch) * zoomDist;
      this.tmpVecB.set(
        -Math.sin(this.camYawRad) * hDist,
        vDist,
        -Math.cos(this.camYawRad) * hDist,
      );
      this.camera.position.copy(target).add(this.tmpVecB);
      this.camera.lookAt(target);
      return;
    }
    const target = this.tmpVecA.copy(this.playerGroup.position);
    target.y += 1.55;
    const hDist = Math.cos(this.camPitchRad) * this.camDist;
    const vDist = Math.sin(this.camPitchRad) * this.camDist;
    this.tmpVecB.set(
      -Math.sin(this.camYawRad) * hDist,
      vDist,
      -Math.cos(this.camYawRad) * hDist,
    );
    this.camera.position.copy(target).add(this.tmpVecB);
    this.camera.lookAt(target);
  }

  private updateFocusedInteractable(): void {
    const list = this.isAboardShip ? this.shipInteractables : this.interactables;
    const pPos = this.playerGroup.position;
    let best: WorldInteractable3D | null = null;
    let bestScore = Infinity;

    for (const wi of list) {
      const d = pPos.distanceTo(wi.worldPos);
      if (d <= wi.maxDistance && d < bestScore) {
        bestScore = d;
        best = wi;
      }
    }

    if (best !== this.focusedInteractable) {
      this.focusedInteractable = best;
      this.cb.onFocusedPromptChanged(
        best ? { title: `[E] ${best.title}`, subtitle: best.subtitle } : null,
      );
    }
  }

  private sync3DPositionWithServer(nowMs: number): void {
    if (this.awaitingInitialRoomSync) return;
    this.navWalker.expireIfStale(nowMs);
    const moveInFlight = this.navWalker.hasInFlight(nowMs);

    if (this.isAboardShip && this.activeShipTemplate && this.serverShipCompartment) {
      const lp = this.playerGroup.position.clone().sub(this.shipOrigin);
      const phys = tryFindContainingCompartment(
        this.activeShipTemplate,
        lp,
        this.activeShipCompartment,
        0.55,
      );
      if (!phys) return;
      if (phys !== this.activeShipCompartment) {
        this.activeShipCompartment = phys;
        this.cb.onPhysicalLocationChanged(phys);
      }
      if (phys === this.serverShipCompartment || moveInFlight || nowMs < this.nextMoveStepAllowedAtMs) {
        return;
      }
      const path = findShipExitPath(this.activeShipTemplate, this.serverShipCompartment, phys).map(
        (h) => ({ command: h.command, targetRoom: h.targetCompartment }),
      );
      const first = this.navWalker.planAndDispatchOne("ship", this.serverShipCompartment, path, nowMs);
      if (first) {
        this.nextMoveStepAllowedAtMs = nowMs + 350;
        this.cb.onSendCommand(first.command);
      }
    } else if (!this.isAboardShip && this.activeStationPack && this.serverStationRoomEntry) {
      const phys = tryFindContainingRoomWithHysteresis(
        this.activeStationPack,
        this.playerGroup.position,
        this.originOffsetX,
        this.originOffsetZ,
        this.activeStationRoomEntry,
      );
      if (!phys) return;
      if (phys !== this.activeStationRoomEntry) {
        this.highlightStationRoom(phys);
        this.cb.onPhysicalLocationChanged(phys);
      }
      if (phys === this.serverStationRoomEntry || moveInFlight || nowMs < this.nextMoveStepAllowedAtMs) {
        return;
      }
      const path = findStationExitPath(this.activeStationPack, this.serverStationRoomEntry, phys);
      const first = this.navWalker.planAndDispatchOne(
        "station",
        this.serverStationRoomEntry,
        path,
        nowMs,
      );
      if (first) {
        this.nextMoveStepAllowedAtMs = nowMs + 350;
        this.cb.onSendCommand(first.command);
      }
    }
  }

  // -- Input Events ---------------------------------------------------------

  private readonly onKeyDown = (ev: KeyboardEvent): void => {
    if (!this.supported || this.contextLost) return;
    if (ev.altKey || ev.ctrlKey || ev.metaKey) return;
    if (this.cb.isUiBlockingInput() || isTextField(ev.target)) return;
    // Nobody walks in the view of the ship from outside. There these two are the throttle.
    if (this.orbitalModeActive && (ev.code === "KeyW" || ev.code === "KeyS")) return;

    if (
      ev.code === "KeyW" ||
      ev.code === "KeyA" ||
      ev.code === "KeyS" ||
      ev.code === "KeyD" ||
      ev.code === "ShiftLeft" ||
      ev.code === "ShiftRight" ||
      ev.code === "ArrowUp" ||
      ev.code === "ArrowDown" ||
      ev.code === "ArrowLeft" ||
      ev.code === "ArrowRight"
    ) {
      // Capture WASD / arrows for smooth 3D locomotion before the global exit-key listener fires
      ev.preventDefault();
      ev.stopPropagation();
      this.keysDown.add(ev.code);
      return;
    }

    if (ev.code === "KeyE" && this.focusedInteractable) {
      ev.preventDefault();
      ev.stopPropagation();
      this.triggerInteractableWithAudio(this.focusedInteractable);
    }
  };

  private triggerInteractableWithAudio(wi: WorldInteractable3D): void {
    if (wi.kind === "airlock_board" || wi.kind === "airlock_leave") {
      tacsimAudio.playAirlockCycle();
    } else {
      tacsimAudio.playUiChime();
    }
    this.flushPendingMovesBeforeAction();
    this.cb.onInteractableTriggered(wi);
  }

  private readonly onKeyUp = (ev: KeyboardEvent): void => {
    this.keysDown.delete(ev.code);
  };

  private readonly onBlur = (): void => {
    this.keysDown.clear();
    this.rmbOrbiting = false;
  };

  private readonly onPointerDown = (ev: PointerEvent): void => {
    if (!this.supported || this.contextLost || this.cb.isUiBlockingInput()) return;
    if (ev.button === 2 || ev.button === 1 || (ev.button === 0 && ev.shiftKey)) {
      ev.preventDefault();
      this.rmbOrbiting = true;
      this.lastPointerX = ev.clientX;
      this.lastPointerY = ev.clientY;
      this.canvas.setPointerCapture?.(ev.pointerId);
      return;
    }
    if (ev.button === 0) {
      if (this.orbitalModeActive) {
        this.rmbOrbiting = true;
        this.lastPointerX = ev.clientX;
        this.lastPointerY = ev.clientY;
        this.canvas.setPointerCapture?.(ev.pointerId);
        return;
      }
      const rect = this.canvas.getBoundingClientRect();
      if (rect.width <= 0 || rect.height <= 0) return;
      const ndc = new THREE.Vector2(
        ((ev.clientX - rect.left) / rect.width) * 2 - 1,
        -(((ev.clientY - rect.top) / rect.height) * 2 - 1),
      );
      const raycaster = new THREE.Raycaster();
      raycaster.setFromCamera(ndc, this.camera);
      const list = this.isAboardShip ? this.shipInteractables : this.interactables;
      // Pick closest raycast hit by distance (`W3D-M7`), never array-order first hit.
      let closestWi: WorldInteractable3D | null = null;
      let closestDist = Infinity;
      for (const wi of list) {
        if (this.playerGroup.position.distanceTo(wi.worldPos) > wi.maxDistance + 2.5) continue;
        const hits = raycaster.intersectObjects(wi.meshTargets, true);
        const hitDist = hits[0]?.distance;
        if (hitDist !== undefined && hitDist < closestDist) {
          closestDist = hitDist;
          closestWi = wi;
        }
      }
      if (closestWi) {
        this.triggerInteractableWithAudio(closestWi);
        return;
      }
      // Left-drag also orbits smoothly when not clicking an interactable
      this.rmbOrbiting = true;
      this.lastPointerX = ev.clientX;
      this.lastPointerY = ev.clientY;
      this.canvas.setPointerCapture?.(ev.pointerId);
    }
  };

  private readonly onPointerMove = (ev: PointerEvent): void => {
    if (!this.rmbOrbiting) return;
    const dx = ev.clientX - this.lastPointerX;
    const dy = ev.clientY - this.lastPointerY;
    this.lastPointerX = ev.clientX;
    this.lastPointerY = ev.clientY;
    if (this.orbitalModeActive) {
      this.orbitalCamYawRad += dx * 0.0065;
      this.orbitalCamPitchRad = Math.max(-0.85, Math.min(1.15, this.orbitalCamPitchRad + dy * 0.0055));
    } else {
      this.camYawRad -= dx * 0.0065;
      this.camPitchRad = Math.max(0.08, Math.min(1.18, this.camPitchRad + dy * 0.0055));
    }
  };

  private readonly onPointerUp = (ev: PointerEvent): void => {
    if (this.rmbOrbiting) {
      this.rmbOrbiting = false;
      this.canvas.releasePointerCapture?.(ev.pointerId);
    }
  };

  private readonly onWheel = (ev: WheelEvent): void => {
    if (!this.supported || this.contextLost || this.cb.isUiBlockingInput()) return;
    ev.preventDefault();
    if (this.orbitalModeActive) {
      this.orbitalCamDist = Math.max(12, Math.min(72, this.orbitalCamDist + Math.sign(ev.deltaY) * 2.2));
    } else {
      this.camDist = Math.max(2.4, Math.min(11.5, this.camDist + Math.sign(ev.deltaY) * 0.55));
    }
  };

  private readonly onContextMenu = (ev: MouseEvent): void => {
    ev.preventDefault();
  };

  private readonly onContextLost = (ev: Event): void => {
    ev.preventDefault();
    this.contextLost = true;
    if (this.rafId) {
      cancelAnimationFrame(this.rafId);
      this.rafId = 0;
    }
  };

  private readonly onContextRestored = (): void => {
    this.contextLost = false;
    if (this.disposed || !this.supported) return;
    for (const tex of sharedBaseTextures) {
      tex.needsUpdate = true;
    }
    for (const rec of this.spawnedActors.values()) {
      rec.billboardTex.needsUpdate = true;
    }
    this.builtStationSig = "";
    this.builtShipSig = "";
    if (this.activeStationPack) {
      this.buildStationWorld(
        this.activeStationPack,
        computePackGeometrySignature(this.activeStationPack),
      );
    }
    if (this.activeShipTemplate) {
      this.buildShipInterior(
        this.activeShipTemplate,
        computeShipTemplateSignature(this.activeShipTemplate),
      );
    }
    this.lastFrameMs = performance.now();
    if (!this.rafId) {
      this.rafId = requestAnimationFrame(this.onFrame);
    }
  };

  /** Triggers a brief 3D weapon beam, railgun streak, torpedo flare, PDC shield ring, or impact plasma burst on the orbital stage and Bridge 3D Holo-Tank. */
  triggerOrbitalWeaponPulse(kind: "beam" | "railgun" | "torpedo" | "pdc" | "impact", isKill = false): void {
    if (kind !== "impact" && (this.lastHolotankHullWrecked || this.lastHolotankDockingActive)) {
      return;
    }
    const holoTarget =
      this.holotankLockedPos && this.holotankLockedPos.length() > 0.015
        ? this.holotankLockedPos
        : new THREE.Vector3(0, 0.04, 0.56);

    if (kind === "pdc") {
      this.orbitalPdcPulseRemainingSec = 1.4;
      if (this.orbitalPdcRingMesh) {
        this.orbitalPdcRingMesh.visible = true;
      }
      this.holotankPdcPulseRemainingSec = 1.2;
      if (this.holotankPdcRingMesh) {
        this.holotankPdcRingMesh.scale.setScalar(1.0);
        const hMat = this.holotankPdcRingMesh.material as THREE.MeshBasicMaterial;
        hMat.opacity = 0.88;
        this.holotankPdcRingMesh.visible = true;
      }
      return;
    }
    if (kind === "impact") {
      this.orbitalImpactPulseIsKill = isKill;
      this.orbitalImpactPulseRemainingSec = isKill ? 1.4 : 0.85;
      if (this.orbitalImpactBurstMesh) {
        const mat = this.orbitalImpactBurstMesh.material as THREE.MeshBasicMaterial;
        mat.color.setHex(isKill ? 0xffdf5a : 0xff7a22);
        mat.opacity = 0.95;
        this.orbitalImpactBurstMesh.scale.setScalar(isKill ? 1.45 : 1.0);
        this.orbitalImpactBurstMesh.visible = true;
      }
      this.holotankImpactPulseIsKill = isKill;
      this.holotankImpactPulseRemainingSec = isKill ? 1.35 : 0.85;
      if (this.holotankImpactBurstMesh) {
        const hMat = this.holotankImpactBurstMesh.material as THREE.MeshBasicMaterial;
        hMat.color.setHex(isKill ? 0xffdf5a : 0xff7a22);
        hMat.opacity = 0.96;
        this.holotankImpactBurstMesh.position.copy(holoTarget);
        this.holotankImpactBurstMesh.scale.setScalar(isKill ? 1.55 : 1.0);
        this.holotankImpactBurstMesh.visible = true;
      }
      return;
    }
    const dur = kind === "railgun" ? 0.55 : 1.1;
    this.orbitalWeaponPulseRemainingSec = dur;
    if (this.orbitalWeaponBeamMesh) {
      const mat = this.orbitalWeaponBeamMesh.material as THREE.MeshBasicMaterial;
      if (kind === "railgun") {
        mat.color.setHex(0x66ddff);
        this.orbitalWeaponBeamMesh.scale.set(0.65, 1.25, 0.65);
      } else if (kind === "torpedo") {
        mat.color.setHex(0xff8833);
        this.orbitalWeaponBeamMesh.scale.set(1.3, 0.85, 1.3);
      } else {
        mat.color.setHex(0xff3b52);
        this.orbitalWeaponBeamMesh.scale.set(1.0, 1.0, 1.0);
      }
      this.orbitalWeaponBeamMesh.visible = true;
    }
    this.holotankWeaponPulseDurationSec = dur;
    this.holotankWeaponPulseRemainingSec = dur;
    if (this.holotankBeamMesh) {
      const hMat = this.holotankBeamMesh.material as THREE.MeshBasicMaterial;
      hMat.color.setHex(kind === "railgun" ? 0x66ddff : kind === "torpedo" ? 0xff8833 : 0xff3b52);
      hMat.opacity = 0.95;
      const len = Math.max(0.05, holoTarget.length());
      const dir = holoTarget.clone().normalize();
      this.holotankBeamMesh.position.copy(holoTarget).multiplyScalar(0.5);
      this.holotankBeamMesh.quaternion.setFromUnitVectors(new THREE.Vector3(0, 1, 0), dir);
      const radiusScale = kind === "torpedo" ? 1.25 : kind === "railgun" ? 0.8 : 1.0;
      this.holotankBeamMesh.scale.set(radiusScale, len, radiusScale);
      this.holotankBeamMesh.visible = true;
    }
  }

  private bindDomEvents(): void {
    if (typeof window === "undefined" || this.eventsBound) return;
    this.eventsBound = true;
    window.addEventListener("keydown", this.onKeyDown, true);
    window.addEventListener("keyup", this.onKeyUp, true);
    window.addEventListener("blur", this.onBlur);
    this.canvas.addEventListener("pointerdown", this.onPointerDown);
    this.canvas.addEventListener("pointermove", this.onPointerMove);
    this.canvas.addEventListener("pointerup", this.onPointerUp);
    this.canvas.addEventListener("wheel", this.onWheel, { passive: false });
    this.canvas.addEventListener("contextmenu", this.onContextMenu);
    this.canvas.addEventListener("webglcontextlost", this.onContextLost);
    this.canvas.addEventListener("webglcontextrestored", this.onContextRestored);
  }

  private unbindDomEvents(): void {
    if (typeof window === "undefined" || !this.eventsBound) return;
    this.eventsBound = false;
    window.removeEventListener("keydown", this.onKeyDown, true);
    window.removeEventListener("keyup", this.onKeyUp, true);
    window.removeEventListener("blur", this.onBlur);
    this.canvas.removeEventListener("pointerdown", this.onPointerDown);
    this.canvas.removeEventListener("pointermove", this.onPointerMove);
    this.canvas.removeEventListener("pointerup", this.onPointerUp);
    this.canvas.removeEventListener("wheel", this.onWheel);
    this.canvas.removeEventListener("contextmenu", this.onContextMenu);
    this.canvas.removeEventListener("webglcontextlost", this.onContextLost);
    this.canvas.removeEventListener("webglcontextrestored", this.onContextRestored);
  }
}
