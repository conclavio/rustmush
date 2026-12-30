// Read-only state snapshot exporter for TacSim Shot Studio (both Web Catalog captures and
// live Microsoft Edge bookmarklet captures). Never exports session tokens or credentials.

import { untrack } from "svelte";
import type { GameApp } from "./game.svelte";

function isSensitiveKey(key: string): boolean {
  const lower = key.toLowerCase();
  return lower.includes("token") || lower.includes("password") || lower.includes("secret");
}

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
      if (isSensitiveKey(k)) {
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
  return untrack(() => {
    const room = app.roomView as unknown as Record<string, unknown> | null;
    const roomName = typeof room?.name === "string" ? room.name : null;
    const roomId = typeof room?.id === "string" ? room.id : null;
    const activeScreenId =
      app.screen === "game"
        ? String(app.screens?.active ?? "scene")
        : app.screen;

    const modals: Array<Record<string, unknown>> = [];
    if (app.screen === "login" || app.screen === "chars") {
      modals.push({
        id: "login",
        displayName: "Login & Character Select",
        isOpen: true,
        activeTab: app.screen === "chars" ? "CharacterSelect" : "Credentials",
      });
    } else {
      if (activeScreenId && activeScreenId !== "scene" && activeScreenId !== "main" && activeScreenId !== "log") {
        modals.push({
          id: activeScreenId,
          displayName: activeScreenId,
          isOpen: true,
        });
      }
      if (app.quests?.logOpen) {
        modals.push({
          id: "quests",
          displayName: "Quests",
          isOpen: true,
          activeTab: app.quests.logTab,
        });
      }
      if (app.quests?.dialogOpen) {
        modals.push({
          id: "quest_dialog",
          displayName: "Quest Dialog",
          isOpen: true,
        });
      }
      if (app.screens?.paletteOpen) {
        modals.push({
          id: "palette",
          displayName: "Command Palette",
          isOpen: true,
        });
      }
      if (app.screens?.helpOpen) {
        modals.push({
          id: "help",
          displayName: "Key Help",
          isOpen: true,
        });
      }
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
            if (!skip.has(k) && !isSensitiveKey(k)) header[k] = safeClone(v, 4);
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

    // Explicitly project Svelte 5 $state / #private / SvelteMap stores into plain
    // objects so Object.entries captures reactive state instead of empty shells.
    const panelFeeds: Record<string, unknown> = {};
    if (app.quests && typeof app.quests === "object") {
      panelFeeds["tacsim.quests"] = safeClone(
        {
          loaded: app.quests.loaded,
          roomId: app.quests.roomId,
          roomName: app.quests.roomName,
          roomMarkers: app.quests.roomMarkers,
          active: app.quests.active,
          available: app.quests.available,
          completed: app.quests.completed,
          trackedKey: app.quests.trackedKey,
          trackerCollapsed: app.quests.trackerCollapsed,
          logOpen: app.quests.logOpen,
          logTab: app.quests.logTab,
          dialogOpen: app.quests.dialogOpen,
        },
        4,
      );
    }
    if (app.sheet && typeof app.sheet === "object") {
      panelFeeds["tacsim.sheet"] = safeClone(
        {
          loaded: app.sheet.loaded,
          unavailable: app.sheet.unavailable,
          revision: app.sheet.revision,
          target: app.sheet.target,
          schema: app.sheet.schema,
          data: app.sheet.data,
          approval: app.sheet.approval,
        },
        4,
      );
    }

    const recentChatLog: Array<{ tab: string; line: string }> = [];
    const rawBlocks = app.scrollback?.entries;
    if (Array.isArray(rawBlocks)) {
      for (const block of rawBlocks.slice(-25)) {
        const text = Array.isArray(block?.lines)
          ? block.lines
              .map((rline) =>
                Array.isArray(rline) ? rline.map((span) => span?.text ?? "").join("") : "",
              )
              .join("\n")
              .trim()
          : "";
        if (text) recentChatLog.push({ tab: String(block?.cls || "All"), line: text });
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
        offers: app.offers ? safeClone(app.offers.buttons, 4) : [],
        planDraft: app.planDraft
          ? safeClone(
              {
                open: app.planDraft.open,
                state: app.planDraft.state,
                label: app.planDraft.label,
                orders: app.planDraft.orders,
                answer: app.planDraft.answer,
                words: app.planDraft.words,
              },
              4,
            )
          : null,
        social: {
          who: app.who ? safeClone({ entries: app.who.entries, fetchedAt: app.who.fetchedAt }, 3) : null,
          mail: app.mail
            ? safeClone(
                {
                  loaded: app.mail.loaded,
                  folder: app.mail.folder,
                  unread: app.mail.unread,
                  quota: app.mail.quota,
                  folders: app.mail.folders,
                  entries: app.mail.entries,
                },
                3,
              )
            : null,
          channels: app.channels
            ? safeClone(
                {
                  active: app.channels.active,
                  list: app.channels.list,
                  totalUnread: app.channels.totalUnread,
                },
                3,
              )
            : null,
        },
      },
    };
  });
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
