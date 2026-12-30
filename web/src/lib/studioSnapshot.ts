// Read-only state snapshot exporter for TacSim Shot Studio (both Web Catalog captures and
// live Microsoft Edge bookmarklet captures). Never exports session tokens or credentials.

import type { GameApp } from "./game.svelte";

function safeClone(value: unknown, depth = 5, seen = new WeakSet<object>()): unknown {
  if (value === null || value === undefined) return null;
  if (typeof value === "string" || typeof value === "number" || typeof value === "boolean") return value;
  if (typeof value !== "object") return undefined;
  if (depth <= 0) return "<depth>";
  if (seen.has(value)) return "<cycle>";
  seen.add(value);
  try {
    if (Array.isArray(value)) {
      const limit = 128;
      const out = value.slice(0, limit).map((item) => safeClone(item, depth - 1, seen));
      if (value.length > limit) out.push(`<+${value.length - limit} more>`);
      return out;
    }
    const obj: Record<string, unknown> = {};
    let count = 0;
    for (const [k, v] of Object.entries(value as Record<string, unknown>)) {
      if (k.toLowerCase().includes("token") || k.toLowerCase().includes("password") || k.toLowerCase().includes("secret")) {
        continue;
      }
      if (count >= 128) {
        obj["<more>"] = Object.keys(value as Record<string, unknown>).length - count;
        break;
      }
      const cloned = safeClone(v, depth - 1, seen);
      if (cloned !== undefined) {
        obj[k] = cloned;
        count++;
      }
    }
    return obj;
  } finally {
    seen.delete(value);
  }
}

/** Captures the live web client's HUD & panel state in TacSim Shot Studio's `tacsim.hud` / `tacsim.panels` schema. */
export function exportWebStudioSnapshot(app: GameApp, catalogId?: string): Record<string, unknown> {
  const room = app.roomView as unknown as Record<string, unknown> | null;
  const roomName = typeof room?.name === "string" ? room.name : null;
  const roomId = typeof room?.id === "string" ? room.id : null;
  const activeScreenId =
    app.screen === "game"
      ? String((app.screens as unknown as { active?: string })?.active ?? "main")
      : app.screen;

  const modals: Array<Record<string, unknown>> = [];
  if (app.screen === "login" || app.screen === "chars") {
    modals.push({
      id: "login",
      displayName: "Login & Character Select",
      isOpen: true,
      activeTab: app.screen === "chars" ? "CharacterSelect" : "Credentials",
    });
  } else if (activeScreenId && activeScreenId !== "main" && activeScreenId !== "log") {
    modals.push({
      id: activeScreenId,
      displayName: activeScreenId,
      isOpen: true,
    });
  }

  // Extract open port-feed sections + deduplicated headers (same schema as PanelsChunk.PortFeeds)
  const rawPortSlots = app.portFeeds.snapshot();
  const portFeedAnswers: Record<string, unknown> = {};
  const frameKeys = new WeakMap<object, string>();
  let answerIndex = 0;
  const sectionsByFeed = new Map<string, Set<string>>();
  for (const s of rawPortSlots) {
    let set = sectionsByFeed.get(s.feed);
    if (!set) {
      set = new Set<string>();
      sectionsByFeed.set(s.feed, set);
    }
    if (s.section) set.add(s.section);
  }

  const portFeeds = rawPortSlots.slice(0, 256).map((slot) => {
    let answerKey: string | undefined;
    if (slot.frame && typeof slot.frame === "object" && slot.frame !== slot.data) {
      answerKey = frameKeys.get(slot.frame as object);
      if (!answerKey) {
        answerIndex += 1;
        answerKey = `${slot.feed}#${answerIndex}`;
        frameKeys.set(slot.frame as object, answerKey);
        const skip = sectionsByFeed.get(slot.feed) ?? new Set<string>();
        const header: Record<string, unknown> = {};
        for (const [k, v] of Object.entries(slot.frame as Record<string, unknown>)) {
          if (!skip.has(k)) header[k] = safeClone(v, 4);
        }
        portFeedAnswers[answerKey] = header;
      }
    }
    return {
      feed: slot.feed,
      section: slot.section,
      params: slot.params ? safeClone(slot.params, 3) : undefined,
      shown: slot.shown,
      state: slot.state,
      old: slot.old,
      trouble: slot.trouble,
      data: slot.data !== undefined ? safeClone(slot.data, 5) : undefined,
      answer: answerKey,
    };
  });

  const panelFeeds: Record<string, unknown> = {};
  if (app.quests && typeof app.quests === "object") {
    panelFeeds["tacsim.quests"] = safeClone(app.quests, 4);
  }
  if (app.sheet && typeof app.sheet === "object") {
    panelFeeds["tacsim.sheet"] = safeClone(app.sheet, 4);
  }

  const recentChatLog: Array<{ tab: string; line: string }> = [];
  const rawLines = (app.scrollback as unknown as { entries?: Array<{ text?: string; kind?: string }> })?.entries;
  if (Array.isArray(rawLines)) {
    for (const entry of rawLines.slice(-25)) {
      const text = typeof entry?.text === "string" ? entry.text.trim() : "";
      if (text) recentChatLog.push({ tab: String(entry?.kind ?? "All"), line: text });
    }
  }

  const locationText =
    roomName ??
    (typeof document !== "undefined" ? document.title : null) ??
    "RustMUSH Web";

  return {
    schemaVersion: 1,
    catalog: {
      screenId: catalogId ?? activeScreenId,
      openAt: activeScreenId,
      room: roomId ?? undefined,
      pageUrl: typeof window !== "undefined" ? window.location.href : undefined,
      pageTitle: typeof document !== "undefined" ? document.title : undefined,
      width: typeof window !== "undefined" ? window.innerWidth : 0,
      height: typeof window !== "undefined" ? window.innerHeight : 0,
    },
    hud: {
      locationText,
      stageLabel: app.screen === "game" ? `Web (${activeScreenId})` : `Web (${app.screen})`,
      roomId,
      netBadgeText: String(app.session.status ?? "idle"),
      isLoginOverlayVisible: app.screen === "login" || app.screen === "chars",
      loginSubScreen: app.screen === "chars" ? "CharacterSelect" : app.screen === "login" ? "Credentials" : null,
      modals,
      recentChatLog,
    },
    panels: {
      connection: {
        connectedServer: app.session.serverName || "Web",
        baseHttpUrl: typeof window !== "undefined" ? window.location.origin : null,
        state: String(app.session.status ?? "idle"),
        lastSeq: 0,
        activeCharacterId: app.session.character?.id ?? null,
        activeCharacterName: app.session.character?.name ?? null,
        panelFeedCount: Object.keys(panelFeeds).length,
      },
      advertisedPanels: [...app.session.panels].sort(),
      panelFeeds,
      portFeeds,
      portFeedAnswers,
      roomView: room ? safeClone(room, 4) : null,
      offers: safeClone(app.offers, 4),
      planDraft: safeClone(app.planDraft, 4),
      social: {
        who: safeClone(app.who, 3),
        mail: safeClone(app.mail, 3),
        channels: safeClone(app.channels, 3),
      },
    },
  };
}

declare global {
  interface Window {
    __tacsimShotSnapshot?: (catalogId?: string) => Record<string, unknown>;
  }
}

export function attachWebStudioHook(app: GameApp): void {
  if (typeof window !== "undefined") {
    window.__tacsimShotSnapshot = (catalogId?: string) => exportWebStudioSnapshot(app, catalogId);
  }
}
