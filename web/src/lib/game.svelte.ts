// GameApp — the one controller wiring WsClient → stores → components.
//
// Owns: screen state (login → character select → game), credentials
// (token in localStorage, try/catch), event routing (every envelope type),
// Req correlation (reply ids → which store the payload hydrates), the
// hydration pass on `hello`, the resume UX, local /commands, toasts, and
// — since interface cut I4 — the modal shell's actions: the numbered
// screens, the composer's focus and prefill, the command palette, the
// composing signal, and the room's exit keys.

import { login as apiLogin, logout as apiLogout, register as apiRegister } from "./auth";
import type { CharSummary, LoginOk } from "./auth";
import type {
  ClientCaps,
  MarketAction,
  MindMarketRequest,
  MindResponse,
  NarrativeKind,
  ObjRef,
  OutputEvent,
  Query,
  RespondChoice,
  RichText,
  RoomView,
  ViewEnvelope,
} from "./proto";
import {
  channelLine,
  fmtDuration,
  groupsBySpeaker,
  isRollNarration,
  narrativeBody,
  narrativeClasses,
  narrativeLine,
  plainText,
  PLAYER_TEXT_TAG,
  renderRich,
  roomLines,
} from "./render";
import { isOwnRoll } from "./roll";
import {
  ARENA_MAP_FEED,
  COCKPIT_FEED,
  decodeArenaMap,
  isMindSwitchCoolingDown,
  isNoticeSentence,
} from "./cockpit";
import { PEOPLE_FEED, nextRoomsLine, withPeople } from "./people";
import { SKY_CHART_FEED } from "./chart";
import { ChartStore } from "./stores/chart.svelte";
import { PictureStore } from "./stores/picture.svelte";
import {
  SPACE_COCKPIT_FEED,
  SPACE_DOCKING_FEED,
  SPACE_HOLOTANK_FEED,
} from "./picture";
import { BODY_GROUND_FEED, SITE_MAP_FEED, TV_STATUS_FEED, drillOrder, groundParams, oreWanted, parseSiteFrame, rigPrefill, siteParams } from "./quarry";
import { QuarryStore } from "./stores/quarry.svelte";
import { HOLDINGS_FEED, MARKET_FEED, OFFLINE, PENDING, marketActionError } from "./market";
import { MarketStore } from "./stores/market.svelte";
import { OBSERVER_FEED, REPLAY_FEED, decodeReplayGrid } from "./replay";
import type { PixelModule } from "./pixel/wasm";

import { exitCommand, exitKeys, type NavIntent } from "./keys";
import { isFriendlyGroundContact, isNeutralGroundContact } from "./tacsim/groundCombatTactics";
import {
  paletteEntries,
  type PaletteCombatAction,
  type PaletteEntry,
  type PaletteQuestAction,
  type PaletteReplayAction,
} from "./palette";
import {
  buildProgradeSlewCommand,
  buildSalvageTowCommand,
  evaluateDockingTelemetry,
  evaluateSpaceAlphaStrike,
  extractOrbitalHolotankSummary,
  isSpaceDockingActive,
  isSpaceHullDisabled,
  nextSpaceEmconPosture,
} from "./tacsim/space-fire";
import { destinationsOf, type Passage, passageFor, passageShown, nextPort, showPassages } from "./tacsim/passage";
import { portRef } from "./tacsim/reference";
import { estimateDestinationCargoPayout } from "./tacsim/trade";
import { isAwayOrCleared, passageOf, voyageLine } from "./tacsim/voyageStrip";
import { OPERATIONS_FEED } from "./tacsim/worldFeeds";
import { storageDel, storageGet, storageGetJson, storageSet, storageSetJson } from "./storage";
import { ChannelsStore } from "./stores/channels.svelte";
import { CockpitStore, MAP_ASK_MS } from "./stores/cockpit.svelte";
import { CommandsStore } from "./stores/commands.svelte";
import { LegalActionsStore } from "./stores/actions.svelte";
import { GenericViewStore, isViewFeed } from "./stores/genericview.svelte";
import { ReplayStore } from "./stores/replay.svelte";
import { RequestStore } from "./stores/requests.svelte";
import { NotificationStore } from "./stores/notifications.svelte";
import { LlmDashboardStore } from "./stores/llm.svelte";
import { MailStore } from "./stores/mail.svelte";
import { PLAN_FEED, PlanDraftStore } from "./stores/planDraft.svelte";
import { PANEL_CHANGED_FEED, PASSAGE_FEED, PortFeedStore, WHOLE } from "./stores/portFeeds.svelte";
import { PresenceStore } from "./stores/presence.svelte";
import { RollsStore } from "./stores/rolls.svelte";
import {
  CHART_SCREEN,
  MARKET_SCREEN,
  QUARRY_SCREEN,
  ScreensStore,
  type MarketLocal,
  UNIT_SCREEN,
  type GateInput,
} from "./stores/screens.svelte";
import { ScrollbackStore, type SbOlderBlock } from "./stores/scrollback.svelte";
import { SessionStore } from "./stores/session.svelte";
import { SheetStore } from "./stores/sheet.svelte";
import { CONTACTS_FEED, UNIT_RESYNC_MS, UnitStore } from "./stores/unit.svelte";
import { VitalsStore } from "./stores/vitals.svelte";
import { MAP_FEED, MapStore } from "./stores/map.svelte";
import { WhoStore } from "./stores/who.svelte";
import { WorldgenStore } from "./stores/worldgen.svelte";
import {
  applyTheme,
  loadThemeChoice,
  systemPrefersLight,
  toggledTheme,
  type ThemeChoice,
} from "./theme";
import { genAcceptLine, genDiscardLine, genRetryLine } from "./worldgen";
import { MindsStore } from "./stores/minds.svelte";
import { MindRpcClient, MindRpcUnsent } from "./mind-rpc";
import { LegalActionRpcClient } from "./legal-action-rpc";
import { ActionRequestsStore } from "./stores/action-requests.svelte";
import type { LegalAction } from "./stores/actions.svelte";
import { decodeMindTrace, type MindTrace } from "./mind-trace";
import { decodeProvingView } from "./mind-bulk";
import { decodeBenchView } from "./mind-bench";
import { WsClient, type EnvelopeOf, type WebSocketLike } from "./ws";
import { parseResolutionOutcome } from "./view";
import { TacsimPortStore } from "./stores/tacsim.svelte";
import { tacsimAudio } from "./tacsim/audio";
import { readFind } from "./tacsim/lode";
import { actOf } from "./tacsim/acts";
import { AVATAR_FEED } from "./tacsim/avatar";
import { mayGo, SecondPress } from "./tacsim/secondPress.svelte";
import { OFFERS_FEED, type OfferButton, OfferStore } from "./tacsim/offers.svelte";
import { VoidOffer } from "./tacsim/voidOffer.svelte";
import { PORT_TRADE_FEED, TACSIM_CONTENT_FEED } from "./tacsim/trade";
import {
  GUIDED_TOUR_KEYS,
  MARKS_FEED,
  QUESTS_FEED,
  QuestsStore,
  type QuestMilestone,
  departureCheck,
  extractActiveDestinationPort,
  extractActiveSurfaceMiningStatus,
  extractActiveTradeNeed,
  extractQuestSuggestedAction,
  formatQuestHoldReadinessSummary,
  inferStationPortFromRoomEntry,
  needsOriginPortProcurement,
  needsSurfaceExpeditionBoarding,
  questPadStep,
  resolveNextGuidedOfferDestination,
  resolveOriginPortRestockNeed,
  resolveQuestPreflightDestination,
  resolveQuestShipTargetCompartment,
  questRoom,
  tourStep,
} from "./stores/quests.svelte";
import {
  computeNextQuestExitBreadcrumb,
  computeShipQuestBreadcrumb,
  normalizePortVenueTarget,
  resolveLocalStationQuestTarget,
  roomsAway,
} from "./tacsim/spatial";

/** Doc 31 cut UD.3b: the pulled feed of published unit designs' looks. */
export const UNIT_LOOKS_FEED = "unit.looks";

const TOKEN_KEY = "rustmush.token";
const ACCOUNT_KEY = "rustmush.account";
const CHARS_KEY = "rustmush.chars";
const LAST_CHAR_KEY = "rustmush.char";

export type Screen = "login" | "chars" | "game";

export interface Toast {
  id: number;
  text: string;
}

/** What a pending Req id will hydrate when its reply lands. */
type PendingReq =
  | { kind: "who" }
  | { kind: "comsys.state" }
  | { kind: "mail.list" }
  | { kind: "backlog"; channel: string }
  | { kind: "narrative_backlog" }
  | { kind: "sheet" }
  | { kind: "legal.actions" }
  | { kind: "llm_dashboard" }
  | { kind: "commands" }
  | { kind: "vitals"; feed: string }
  | { kind: "view"; feed: string }
  | { kind: "unit"; feed: string }
  | { kind: "contacts" }
  | { kind: "cockpit" }
  | { kind: "arena.map" }
  | { kind: "arena.mind" }
  | { kind: "mind.bulk" }
  | { kind: "arena.replay" }
  | { kind: "arena.observer" }
  | { kind: "scenes" }
  | { kind: "chart" }
  | { kind: "site.map" }
  | { kind: "body.ground" }
  // Doc 31 cut UD.3b: a page of published designs' looks, for the picture module.
  | { kind: "unit.looks" }
  // 17g cut C3c: the market screen's two closed page reads (`requestMarket`), each stamped
  // with the market store's generation: an answer to an ask made before a reset (a
  // character switch on this socket) belongs to the store that was reset, never this one.
  | { kind: "mind.market"; gen: number }
  | { kind: "mind.holdings"; gen: number }
  // Doc 53 unit CL.20a: a request of `portFeeds`, by the store's own number.
  | { kind: "port.feed"; ask: number }
  | { kind: "tacsim.content" }
  | { kind: "tacsim.quests" }
  | { kind: "tacsim.marks" }
  | { kind: "tacsim.avatar" };

const HELP_LINES = [
  "Client commands (handled locally, never sent to the game):",
  "  /clear          — empty the scrollback (and draw a floor under it)",
  "  /history        — load the page of scene history above what you see",
  "  /theme [dark|light|system] — switch theme (no argument: toggle)",
  "  /help           — this card",
  "  /minds          — open the mind workshop (also F10)",
  "  /quests         — open the quest log",
  "Keys while nothing has focus: 1-9 and 0 screens, Enter opens the box,",
  '  " : ; \\ + / open it with that character typed, ? the key help,',
  "  a letter runs the screen's own command (the chips at the bottom),",
  "  n/e/s/w/u/d/o walk the room's exits on the scene screen.",
  "Inside the box: Alt+key is the nav key, Esc leaves keeping the draft,",
  "  Ctrl+K the palette (from anywhere). Everything else is sent as typed.",
];

/** What the composer offers the shell (registered by `Game.svelte`). */
export interface ComposerHandle {
  /** Focus the box, optionally replacing its text; `keep` puts the old text in the history. */
  focus(prefill?: string, keep?: boolean): void;
  blur(): void;
  cycleMode(): void;
  text(): string;
  setText(next: string): void;
}

/**
 * The hydration queries a hello (or a full rehydrate) issues, gated on the
 * manifest: WHO, channels, mail, the sheet, legal actions, the command
 * table, every `.vitals` feed, and the scenes feed (interface plan I4).
 * Pure, so the seam is pinned without a socket.
 */
export function hydrationQueries(
  session: Pick<SessionStore, "hasPanel" | "hasFeature" | "sheetFeed" | "unitFeed" | "panels">,
): Array<{ pending: PendingReq; q: Query }> {
  const out: Array<{ pending: PendingReq; q: Query }> = [{ pending: { kind: "who" }, q: { t: "who" } }];
  if (session.hasPanel("comsys") || session.hasFeature("channels")) {
    out.push({ pending: { kind: "comsys.state" }, q: { t: "panel_subscribe", d: { feed: "comsys" } } });
  }
  if (session.hasPanel("mail") || session.hasFeature("mail")) {
    out.push({ pending: { kind: "mail.list" }, q: { t: "mail_list", d: { folder: null } } });
  }
  if (session.sheetFeed !== null) {
    out.push({ pending: { kind: "sheet" }, q: { t: "sheet" } });
  }
  out.push({ pending: { kind: "commands" }, q: { t: "commands" } });
  for (const feed of session.panels) {
    if (feed.endsWith(".vitals")) {
      out.push({ pending: { kind: "vitals", feed }, q: { t: "panel_subscribe", d: { feed } } });
    } else if (feed.endsWith(".view")) {
      out.push({ pending: { kind: "view", feed }, q: { t: "panel_subscribe", d: { feed } } });
    }
  }
  // Two discrete arms (interface cut I8), deliberately AFTER the suffix loop
  // and BEFORE `scenes`: the loop's order is pinned byte-for-byte, so a
  // `.unit` feed must never interleave into it.
  if (session.unitFeed !== null) {
    out.push({
      pending: { kind: "unit", feed: session.unitFeed },
      q: { t: "panel_subscribe", d: { feed: session.unitFeed } },
    });
  }
  if (session.hasPanel(CONTACTS_FEED)) {
    out.push({
      pending: { kind: "contacts" },
      q: { t: "panel_subscribe", d: { feed: CONTACTS_FEED } },
    });
  }
  // The two arena feeds (16b cut Q.5; doc 16 §5). Both are `panel_subscribe`
  // queries; both answer `seated: false` to anyone who is not in a cockpit, so
  // asking costs a bystander one empty frame and tells them nothing. The map is
  // asked for here because a re-attach holds no terrain — it is pulled and
  // never pushed, so it is never in the resume ring.
  if (session.hasPanel(COCKPIT_FEED)) {
    out.push({
      pending: { kind: "cockpit" },
      q: { t: "panel_subscribe", d: { feed: COCKPIT_FEED } },
    });
  }
  if (session.hasPanel(ARENA_MAP_FEED)) {
    out.push({
      pending: { kind: "arena.map" },
      q: { t: "panel_subscribe", d: { feed: ARENA_MAP_FEED } },
    });
  }
  if (session.hasPanel("scenes")) {
    out.push({ pending: { kind: "scenes" }, q: { t: "panel_subscribe", d: { feed: "scenes" } } });
  }
  // The sky chart (doc 19 cut A.3b), last: pulled, never pushed, and a
  // re-attach holds no chart.
  if (session.hasPanel(SKY_CHART_FEED)) {
    out.push({ pending: { kind: "chart" }, q: { t: "panel_subscribe", d: { feed: SKY_CHART_FEED } } });
  }
  if (session.hasPanel(QUESTS_FEED)) {
    out.push({ pending: { kind: "tacsim.quests" }, q: { t: "panel_subscribe", d: { feed: QUESTS_FEED } } });
  }
  if (session.hasPanel(MARKS_FEED)) {
    out.push({ pending: { kind: "tacsim.marks" }, q: { t: "panel_subscribe", d: { feed: MARKS_FEED } } });
  }
  if (session.hasPanel(AVATAR_FEED)) {
    out.push({ pending: { kind: "tacsim.avatar" }, q: { t: "panel_subscribe", d: { feed: AVATAR_FEED } } });
  }
  return out;
}

/**
 * Construction seams. Production passes nothing (`App.svelte` builds a bare
 * `new GameApp()`); the vitest harness passes a fake socket factory so the
 * controller can be driven without a browser or a server — the transport's
 * own seams are `WsClientOptions`, and every field here is forwarded to it
 * unchanged, including `undefined` (WsClient reads all three with `??`).
 */
export interface GameAppOptions {
  /** WS endpoint override; defaults to same-origin `/ws` (see WsClient). */
  url?: string;
  /** Test seam: WebSocket constructor. Defaults to the DOM `WebSocket`. */
  webSocketFactory?: (url: string, protocols?: string[]) => WebSocketLike;
  /** Test seam: RNG for reconnect backoff jitter. */
  random?: () => number;
}

export class GameApp {
  session = new SessionStore();
  scrollback = new ScrollbackStore();
  channels = new ChannelsStore();
  actions = new LegalActionsStore();
  who = new WhoStore();
  mail = new MailStore();
  sheet = new SheetStore();
  unit = new UnitStore();
  rolls = new RollsStore();
  worldgen = new WorldgenStore();
  llm = new LlmDashboardStore();
  screens = new ScreensStore();
  commands = new CommandsStore();
  vitals = new VitalsStore();
  map = new MapStore();
  cockpit = new CockpitStore();
  /** A finished match open on screen 0 (16b cut I.2). */
  replay = new ReplayStore();
  /** The sky chart (doc 19 cut A.3b): the `sky.chart` keyframe. */
  chart = new ChartStore();
  /** The cockpit's picture (doc 21 cut G.3c): asked for, its look, its last
   * frame. */
  picture = new PictureStore();
  /** The quarry (doc 20 cut SM.9): the `site.map` and `body.ground` keyframes and the
   * screen's view. */
  quarry = new QuarryStore();
  /** The mind market (17g cut C3c): the `mind.market` and `mind.holdings` keyframes, the
   * screen's selection and section, the one open form and the one pending typed request. */
  market = new MarketStore();
  presence = new PresenceStore();
  genericViews = new GenericViewStore();
  requests = new RequestStore(
    () => this.quests.clock.utcMs ?? Date.now(),
    (prompt) => this.#localNotice(`The time is up. The game went on without your answer. It was: ${prompt}`),
  );
  notifications = new NotificationStore();
  minds = new MindsStore((request, progress) => this.#mindRpc!.request(request, progress),
    (run, page) => this.#req({ kind: "mind.bulk" }, { t: "mind_bulk", d: { run, page } }));
  mindTrace = $state<MindTrace | null>(null);
  mindReadoutOpen = $state(false);
  #mindRpc: MindRpcClient | null = null;
  #legalActionRpc: LegalActionRpcClient | null = null;
  actionRequests = new ActionRequestsStore(request => this.#legalActionRpc!.request(request),
    () => this.refreshLegalActions());
  /** Track 4A: 3D Station/Ship Viewport & Diegetic Corridor Port UI store. */
  tacsim = new TacsimPortStore({
    hasPanel: (feed) => this.session.hasPanel(feed),
    subscribePanel: (feed, params) =>
      this.#req(
        {
          kind:
            feed === AVATAR_FEED
              ? "tacsim.avatar"
              : feed === SKY_CHART_FEED
                ? "chart"
                : "tacsim.content",
        },
        {
          t: "panel_subscribe",
          d: params ? { feed, params: params as never } : { feed },
        },
      ),
    refreshFeed: (feed, sections) => this.portFeeds.refresh(feed, sections),
    portFeeds: () => this.portFeeds,
    sendCommand: (line) => this.press(line),
    selfCharacterId: () => this.session.character?.id ?? null,
    notice: (text) => this.#localNotice(text),
  });
  /** The sections of the port feeds that the open windows show (doc 53 unit CL.20a). */
  portFeeds = new PortFeedStore((ask, feed, params) => {
    this.#req({ kind: "port.feed", ask }, { t: "panel_subscribe", d: { feed, params: params as never } });
  });
  /** The run of sailing orders that the player is about to file whole (unit CL.34). */
  planDraft = new PlanDraftStore((command) => this.submit(command));
  /** The void that the server offers after friendly fire, until the next command. */
  voidOffer = new VoidOffer(this.portFeeds);
  /** What is offered to the player, for the buttons near the chat (`panel.offers`). */
  offers = new OfferStore(this.portFeeds);
  /** WoW-style NPC quest markers, dialog, tracker, and completion log (`tacsim.quests`, `tacsim.marks`). */
  quests = new QuestsStore();

  screen = $state<Screen>("login");
  /** The latest `ground.draft.v1` frame answered on `arena.map` (`D-30-8`). */
  groundDraftFrame = $state<Record<string, unknown> | null>(null);
  /** The palette's current rows and highlight. */
  paletteEntries = $state<PaletteEntry[]>([]);
  paletteSelected = $state(0);
  /** The ports whose passages the rows name. */
  palettePorts = $state("");
  #paletteText = "";
  /** The shell's composer; `null` on the channel screen, which has its own
   * box (16b cut B.1), and before the shell mounts. */
  composer: ComposerHandle | null = null;
  /** Login screen notice (e.g. "session expired"). */
  loginNotice = $state<string | null>(null);
  account = $state<string | null>(null);
  characters = $state<CharSummary[]>([]);
  activeCharKey = $state<number | null>(null);
  roomView = $state<RoomView | null>(null);
  /** The last `tacsim.people` frame. */
  #peopleFrame = $state.raw<unknown>(null);
  toasts = $state<Toast[]>([]);
  /** Server-initiated disconnect (boot/QUIT/shutdown) → modal. */
  disconnectReason = $state<string | null>(null);
  theme = $state<ThemeChoice>("dark");

  readonly client: WsClient;
  #token: string | null = null;
  #pending = new Map<number, PendingReq>();
  /** The armed unit-resync coalescer (interface cut I8); see
   * `#scheduleUnitResync`. Cleared on every reset seam — a timer left armed
   * across a disconnect would latch `UnitStore.resyncPending` forever. */
  #unitResyncTimer: ReturnType<typeof setTimeout> | null = null;
  /** The in-flight unit request was armed by the coalescer, not by `r` — so
   * a refusal answering it earns ONE bounded retry. */
  #unitResyncFromDelta = false;
  /** The cockpit's map heal (16b cut B.2, `B-59`); see `#armMapHeal`. Armed
   * only while seated without the ground, and cleared on every reset seam and
   * on a closed client. */
  #mapHealTimer: ReturnType<typeof setInterval> | null = null;
  #nextToast = 1;
  #seenActionCommits = new Set<string>();
  #actionCommitOrder: string[] = [];

  constructor(opts: GameAppOptions = {}) {
    this.client = new WsClient({
      url: opts.url,
      webSocketFactory: opts.webSocketFactory,
      random: opts.random,
      caps: () => this.#caps(),
      onStatus: (s) => {
        this.session.status = s;
        // Ids from a previous socket never resolve. Not on `hello`: a request can go out on the
        // new socket before it, and its answer still comes.
        if (s === "connected") this.#pending.clear();
        if (s !== "connected") this.#clearMinds();
        // The picture is drawn here from the feeds (doc 21 cut G.8), so a
        // reconnect asks the gateway for nothing; the space feeds the old
        // connection carried go with it.
        if (s !== "connected") {
          this.picture.clear();
          this.tacsim.batch.stop("The connection was lost.");
        }
        if (s === "closed") {
          // A clean close never reconnects on its own: nothing will answer
          // the heal's asks, so it stops with the socket (16b cut B.2).
          this.#stopMapHeal();
        }
      },
      onTokenCooloff: () => {
        this.#localNotice("Too many reconnects from this network; retrying in one minute.");
      },
      onRestartReconnectFailed: (reason) => {
        // Doc 33 Q-33-4: the gateway generation that held us closed with a
        // reason; the reconnect it expected of us failed, so the reason is
        // worth a line. The client is still retrying.
        this.#localNotice(reason);
      },
      onFullRehydrate: () => {
        // Resume gap outgrew the ring: the server fell back to a fresh
        // attach; fresh Room output follows and the hello-pass re-requested
        // panel state (vitals and scenes included — the resume seam
        // re-subscribes them, interface plan I4). Keep old scrollback, mark
        // the seam; the mode resets to nav (D-I-17). The fresh attach has a
        // fresh resume ring and seq namespace, so start a new session segment
        // first (interface plan I12): old blocks lose their seqs — never the
        // cursor or de-dup key again — and later pages land at the seam.
        this.scrollback.beginSegment();
        this.scrollback.pushText("ev-sys ev-local", "— Reconnected (some history skipped) —");
        // A revision only means anything within the run of the world that
        // minted it (I1-C4): the world may have restarted inside the gap,
        // so the held watermarks accept the next frame per feed. Frames stay
        // on screen — the strip is stale, not gone.
        this.vitals.resetWatermarks();
        this.composer?.blur();
        this.screens.paletteOpen = false;
        // The unit panel is revision state against a subject that may have
        // changed while we were away: drop the view, the journal ring and
        // any armed resync, and let the hello pass re-subscribe (I8).
        this.#clearUnitResync();
        this.unit.clear();
        // The cockpit too (16b cut B.2, `B-80`): a frame, a ground and a ring
        // from before the gap are not the world's any more, and a tab that
        // resumed into another match would otherwise show the last lines of
        // the one before. The hello pass has already re-asked both arena feeds;
        // `clearForRehydrate` keeps the spent screen switch and that pass's map
        // ask, so a blip neither drags the pilot back nor pulls the ground
        // twice. Unseated now, so the heal stops until the answer re-seats it.
        this.cockpit.clearForRehydrate();
        // And the replay's seq marks (16b cut I.2): they are the old attach's
        // numbers, and this one counts from 1 again, so a dismissal keyed on
        // them would refuse a fresh `SIM REPLAY` of the same match until the
        // new seqs caught up. An open picture stays open; the hello pass has
        // re-asked it.
        this.replay.beginSegment();
        this.#armMapHeal();
        // The questions of the game stay (I10): the gap was this client's, and
        // the server still waits for their answers. Its registry is RAM-only
        // (D-I-22), but each question carries the epoch of its run of the
        // server, so an answer to an old one is dropped there.
        this.tacsim.batch.stop("The session started again.");
        // Channel tabs have the same seam: their cached backlog may now be
        // missing the same messages, but `backlogFetched` would otherwise
        // block ever re-requesting it. Clear it (applyBacklog dedups by seq,
        // so a refetch is safe) and, if a tab is open right now, refetch it
        // immediately — closed tabs refetch on their next openChannelTab.
        this.channels.backlogFetched.clear();
        if (this.channels.active !== null) {
          const meta = this.channels.byName(this.channels.active);
          if (meta) {
            this.openChannelTab(meta.name);
          }
        }
      },
      onSessionExpired: () => {
        this.#clearCreds();
        this.loginNotice = "Your session expired — please sign in again.";
        this.screen = "login";
      },
    });
    this.#mindRpc = new MindRpcClient(this.client);
    this.#legalActionRpc = new LegalActionRpcClient(this.client);
    this.#wire();

    // Boot: restore theme + credentials.
    this.theme = loadThemeChoice();
    applyTheme(this.theme);
    this.#token = storageGet(TOKEN_KEY);
    this.account = storageGet(ACCOUNT_KEY);
    this.characters = storageGetJson<CharSummary[]>(CHARS_KEY) ?? [];
    if (this.#token && this.characters.length > 0) {
      this.screen = "chars";
    }
  }

  // -- auth flow ----------------------------------------------------------

  async login(account: string, password: string): Promise<void> {
    this.#adoptLogin(await apiLogin(account, password));
  }

  async register(account: string, password: string, charName: string): Promise<void> {
    this.#adoptLogin(await apiRegister(account, password, charName));
  }

  #adoptLogin(ok: LoginOk): void {
    this.#token = ok.token;
    this.account = ok.account;
    this.characters = ok.characters;
    this.loginNotice = null;
    storageSet(TOKEN_KEY, ok.token);
    storageSet(ACCOUNT_KEY, ok.account);
    storageSetJson(CHARS_KEY, ok.characters);
    const only = ok.characters.length === 1 ? ok.characters[0] : undefined;
    if (only) {
      this.enterGame(only.key); // single character: straight in
    } else {
      this.screen = "chars";
    }
  }

  /** The last character this browser played, when it is still on the list. */
  /** Who is in the rooms beside this one, or null. */
  get nextRoomsLine(): string | null {
    return nextRoomsLine(this.#peopleFrame, this.roomView?.id);
  }

  get lastCharKey(): number | null {
    const raw = storageGet(LAST_CHAR_KEY);
    const key = raw === null ? NaN : Number(raw);
    return this.characters.some((c) => c.key === key) ? key : null;
  }

  enterGame(charKey: number): void {
    if (!this.#token) {
      this.screen = "login";
      return;
    }
    storageSet(LAST_CHAR_KEY, String(charKey));
    this.activeCharKey = charKey;
    this.#resetGameState();
    this.screen = "game";
    this.client.connect(this.#token, String(charKey));
  }

  /** Back to character select (drops the connection cleanly). */
  toCharSelect(): void {
    this.client.close();
    this.disconnectReason = null;
    this.screen = "chars";
  }

  async logout(): Promise<void> {
    this.client.close();
    if (this.#token) {
      await apiLogout(this.#token);
    }
    this.#clearCreds();
    // 17g cut C3c: a deliberate logout is an account boundary — the market's sticky `LOST`
    // belonged to this account, and whoever signs in next may not be it. (An expired session
    // keeps it: the same player signs in again.)
    this.market.reset(true);
    this.screen = "login";
  }

  #clearCreds(): void {
    this.#token = null;
    this.account = null;
    this.characters = [];
    this.activeCharKey = null;
    storageDel(TOKEN_KEY);
    storageDel(ACCOUNT_KEY);
    storageDel(CHARS_KEY);
  }

  /** The disconnect modal's reconnect button. */
  reconnect(): void {
    if (this.#token !== null && this.activeCharKey !== null) {
      this.disconnectReason = null;
      this.#resetGameState();
      this.client.connect(this.#token, String(this.activeCharKey));
    } else {
      this.screen = "login";
    }
  }

  #resetGameState(): void {
    this.#clearMinds();
    this.#clearUnitResync();
    // A re-attach is a FRESH VIEW, not a `/clear`: `clear()` draws the
    // backlog floor (LB-1) and `beginSegment` lifts it again for the new
    // session's ring, which the gateway primes from the scene the way the
    // TUI's `@notui`/`@tui` does (`docs/help/tui.md` "Scene history").
    this.scrollback.clear();
    this.scrollback.beginSegment();
    this.channels.clear();
    this.actions.clear();
    this.who.clear();
    this.mail.clear();
    this.sheet.clear();
    this.unit.clear();
    this.rolls.clear();
    this.worldgen.clear();
    this.llm.clear();
    this.screens.clear();
    // …and the registered feed screens with it (LB-2): they belong to the
    // manifest of the server this session is leaving, and a `.view` screen
    // still holding digit 6 would silently refuse the next server's unit
    // screen. NOT part of `screens.clear()` — the bare-hello path relies on
    // a re-hello finding its screen already registered.
    this.screens.clearFeedScreens();
    this.commands.clear();
    this.vitals.clear();
    this.cockpit.clear();
    // Doc 20 cut SM.9 (§5, D16): the quarry's frames hold the viewer's own readings, log and
    // best readings — another character's session never shows them, nor asks with their rig,
    // family or view.
    this.quarry.clear();
    this.replay.clear(); // 16b cut I.2: nothing open, nothing dismissed
    this.#armMapHeal(); // unseated: stops the heal (16b cut B.2)
    this.genericViews.clear();
    // The same character on a new connection still has the questions of the game to answer.
    this.requests.playedBy(`${this.account}:${this.activeCharKey}`);
    this.notifications.clear();
    this.presence.clear();
    // Review B-166: Clear session BEFORE tacsim so tacsim.clear() never reloads the prior character's avatar.
    this.session.clear();
    this.tacsim.clear();
    this.portFeeds.clear();
    this.planDraft.forget();
    this.voidOffer.clear();
    this.offers.clear();
    this.#dropEndedOffer();
    this.quests.reset();
    this.paletteEntries = [];
    this.paletteSelected = 0;
    this.roomView = null;
    this.#peopleFrame = null;
    this.disconnectReason = null;
    this.#pending.clear();
  }

  // -- event routing ------------------------------------------------------

  #wire(): void {
    const c = this.client;
    c.onAny((env) => {
      this.quests.clock.hear(env.ts);
      const event = env.t === "reply" ? env.d.event : env;
      if (event.t === "panel") this.quests.clock.readFrame(event.d.data, env.ts);
    });
    c.on("hello", (env) => {
      this.#clearMinds();
      this.session.applyHello(env.d);
      this.tacsim.syncCharacterAvatarScope();
      // A hello comes on EVERY attach, a resumed one too, and so it says nothing
      // of a new run of the server. The questions of the game wait on, and the
      // last answers go out once more: the old socket may have been dead.
      for (const { id, epoch, choice } of this.requests.unheard) {
        c.send({ t: "respond", d: { id, epoch, choice } });
      }
      // The gauges can have been numbered by a run before this one (I1-C4), and
      // nothing here says whether they were. BEFORE `#hydrate`, so the
      // keyframes it asks for are the frames the marks buy.
      this.vitals.resetWatermarks();
      this.#hydrate();
    });
    c.on("resumed", (env) => {
      // The gateway's reconnected seam, replayed half: the gap came back
      // from the resume buffer, so there is no rehydrate. A hello came before
      // this one, as on every attach, and neither says whether the world has
      // restarted meanwhile (I1-C4). The replayed frames arrive in
      // order, so the first re-seeds each feed and the rest compare
      // normally. The `replayed: false` half is `onFullRehydrate`, which
      // runs before this handler and resets there.
      if (env.d.replayed) {
        this.vitals.resetWatermarks();
        // What was asked for on the last socket is never answered on this one.
        this.portFeeds.connected();
      }
    });
    c.on("room", (env) => {
      this.#applyRoom(env.d, env.ts);
    });
    c.on("composing", (env) => {
      this.presence.applyComposing(env.d.actor.name, env.d.active, Date.now());
      this.tacsim.observeComposing(env.d);
    });
    c.on("narrative", (env) => {
      this.tacsim.observeNarrative(env.d);
      const actor = env.d.actor ?? null;
      // Speech and action group under a speaker header (I5); emits, OOC
      // and the one-line roll narration stand alone.
      const roll = env.d.kind === "emit" && isRollNarration(env.d.text);
      const groupable = actor !== null && groupsBySpeaker(env.d.kind);
      this.scrollback.push(
        narrativeClasses(env.d.kind, roll),
        [narrativeLine(env.d.kind, actor, env.d.text)],
        env.ts,
        {
          speaker: actor ? { id: actor.id, name: actor.name } : null,
          body: groupable ? [narrativeBody(env.d.kind, env.d.text)] : null,
          groupable,
          seq: env.seq,
        },
      );
    });
    c.on("sys", (env) => {
      const plain = plainText(env.d);
      this.tacsim.showLine(plain, env.d.some((span) => span.tag === PLAYER_TEXT_TAG));
      this.scrollback.push("ev-sys ev-demoted", [renderRich(env.d)], env.ts);
      // …and, while seated, the cockpit's notices ring too (16b cut B.1): a
      // pilot kept on screen 0 reads `Locking BA.` or a usage line there,
      // where the scrollback is not mounted. Every `Sys` line but one kind —
      // see `CockpitStore.pushReply`: the bridge's copy of a notice the next
      // frame carries is left out, because the ring composes that notice from
      // the frame itself, and ringing both would say it twice (16b cut F.2).
      if (!isNoticeSentence(env.d)) {
        this.cockpit.pushReply(plain);
      }
    });
    c.on("channel", (env) => this.#onChannel(env));
    c.on("who", (env) => {
      this.who.replace(env.d, Date.now());
      if (env.seq > 0) {
        // A typed WHO (session output), not panel hydration: give classic
        // scrollback feedback too.
        const names = env.d.map((e) => e.name).join(", ");
        this.scrollback.pushText(
          // A system line the GAME sent steps back (I5-C14): small mono, less
          // contrast, still there. The only undemoted system lines are the
          // client-local ones, which are italic instead.
          "ev-sys ev-demoted",
          `${env.d.length} player${env.d.length === 1 ? "" : "s"} connected: ${names}`,
          env.ts,
        );
      }
    });
    c.on("mail_notice", (env) => {
      this.mail.notice(env.d.unread);
      // The unified notification surface (I11) shows the arrival — the tray is
      // its home. The old scrollback line and ad-hoc toast are retired; the
      // MailNotice event still carries the unread count for the mail badge (a
      // client-side shim until mail emits a Notice server-side).
      this.notifications.fromMail(env.d.from.name, env.d.subject, env.d.id, env.ts);
      if (this.mail.loaded) {
        this.#req({ kind: "mail.list" }, { t: "mail_list", d: { folder: this.mail.folder } });
      }
    });
    c.on("notice", (env) => {
      // A unified notification (I11): mail, a page, a mention, an escalation,
      // a job update — one surface. Never idle-stamps (it is delivered).
      this.notifications.push(env.d, env.ts);
    });
    c.on("weather", (env) => {
      this.scrollback.push("ev-weather", [renderRich(env.d.text)], env.ts);
    });
    // The envelope seq rides along for `arena.replay` (16b cut I.2): a grid
    // replayed out of the resume ring keeps the seq it was first sent with,
    // which is how a dismissed replay tells it from a fresh `SIM REPLAY`.
    c.on("panel", (env) => this.#routePanel(env.d, null, env.seq));
    c.on("view", (env) => this.#routeView(env.d, null));
    c.on("reply", (env) => {
      const pending = this.#pending.get(env.d.id);
      this.#pending.delete(env.d.id);
      this.#routeReply(env.d.event, pending ?? null, env.ts);
    });
    c.on("session_info", (env) => {
      const charChanged = this.session.character?.id !== env.d.character.id;
      if (charChanged && this.session.character) this.requests.clear();
      if (charChanged) {
        this.#clearMinds();
        this.portFeeds.clear();
        this.planDraft.forget();
        this.voidOffer.clear();
      }
      this.offers.plays(env.d.character.id);
      this.#dropEndedOffer();
      this.session.character = env.d.character;
      this.session.account = env.d.account;
      this.session.connections = env.d.connections;
      if (charChanged) this.tacsim.syncCharacterAvatarScope();
    });
    c.on("request", (env) => {
      // A server-initiated interaction (I10): hold it; RequestModal shows it,
      // or a card for it, and the answer goes back by id.
      this.requests.push(env.d);
      // One that comes again after a long time without a connection can be over already.
      this.requests.expireDue();
    });
    c.on("prompt", (env) => {
      this.session.prompt = env.d;
    });
    c.on("disconnect", (env) => {
      this.disconnectReason = plainText(env.d.reason) || "Disconnected.";
      // Server-side goodbye: do not fight it with auto-reconnects.
      this.client.close();
    });
  }

  #onChannel(env: EnvelopeOf<"channel">): void {
    const fresh = this.channels.live({
      channel: env.d.channel,
      epoch: env.d.epoch,
      seq: env.d.seq,
      actor: env.d.actor,
      title: env.d.title ?? null,
      kind: env.d.kind,
      text: env.d.text,
      ts: env.d.ts,
    });
    if (fresh) {
      // Every channel message also lands in the main scrollback,
      // classic-style; tabs are the channel-only view.
      const meta = this.channels.byName(env.d.channel);
      // An IC channel (I7) reads as prose; OOC chatter is demoted.
      this.scrollback.push(
        meta?.ic ? "ev-channel ev-channel-ic ev-prose" : "ev-channel ev-demoted",
        [
          channelLine(
            {
              channel: env.d.channel,
              actor: env.d.actor,
              title: env.d.title ?? null,
              kind: env.d.kind,
              text: env.d.text,
            },
            meta?.colorHex,
          ),
        ],
        env.ts,
      );
    }
  }

  /** Post-hello hydration (and the full-rehydrate seam): WHO, channel
   * tabs, mail, the sheet, the command table, every vitals feed and the
   * scenes feed — each gated on the hello's panel manifest — plus legal
   * actions through its own resync guard. */
  #hydrate(): void {
    this.portFeeds.connected();
    this.offers.connected();
    this.#dropEndedOffer();
    // Likewise a backlog page requested on a previous socket never arrives
    // (I12): release the in-flight latch on every hello. Same rule for the
    // unit feed's coalesced resync (I8) — a request armed on a previous
    // socket is never answered, and its guard would drop every later delta.
    this.scrollback.fetchingBacklog = false;
    this.unit.resyncPending = false;
    // The tactical unit screen (I8) registers here, ONCE: `registerFeedScreen`
    // has no idempotency guard of its own and `ScreensStore.clear()` keeps
    // `feedScreens`, so a second hello would otherwise be refused with
    // "screen unit declared twice". Registering only where the manifest
    // carries a `.unit` feed keeps digit 6 free for I9's view screens on
    // every other server.
    if (
      this.session.unitFeed !== null &&
      !this.screens.feedScreens.some((f) => f.def.id === UNIT_SCREEN.def.id)
    ) {
      this.#screenRefused(UNIT_SCREEN.def.label, this.screens.registerFeedScreen(UNIT_SCREEN));
    }
    // The sky chart (doc 19 cut A.3b), the same way, on its letter hotkey.
    if (
      this.session.panels.some((p) => p.endsWith(CHART_SCREEN.suffix)) &&
      !this.screens.feedScreens.some((f) => f.def.id === CHART_SCREEN.def.id)
    ) {
      this.#screenRefused(CHART_SCREEN.def.label, this.screens.registerFeedScreen(CHART_SCREEN));
    }
    // The quarry (doc 20 cut SM.9), the same way, on its letter hotkey `q`.
    if (
      this.session.panels.some((p) => p.endsWith(QUARRY_SCREEN.suffix)) &&
      !this.screens.feedScreens.some((f) => f.def.id === QUARRY_SCREEN.def.id)
    ) {
      this.#screenRefused(QUARRY_SCREEN.def.label, this.screens.registerFeedScreen(QUARRY_SCREEN));
    }
    // The mind market (17g cut C3c), the same way, on its letter hotkey `m`: every launch
    // format's manifest carries `mind.market` (17g C3a).
    if (
      this.session.panels.some((p) => p.endsWith(MARKET_SCREEN.suffix)) &&
      !this.screens.feedScreens.some((f) => f.def.id === MARKET_SCREEN.def.id)
    ) {
      this.#screenRefused(MARKET_SCREEN.def.label, this.screens.registerFeedScreen(MARKET_SCREEN));
    }
    let mapAsked = false;
    for (const { pending, q } of hydrationQueries(this.session)) {
      const sent = this.#req(pending, q);
      if (sent && pending.kind === "arena.map") {
        mapAsked = true;
        // The hello pass pulls the arena's ground (16b cut Q.5), and that ask
        // ARMS the cockpit store's latch: the first frame to arrive would
        // otherwise find it unarmed and pull the whole terrain a second time,
        // on the socket that has just reopened.
        this.cockpit.noteMapAsked(Date.now());
      }
    }
    if (this.session.hasPanel("legal.actions")) {
      this.#requestLegalActions();
    }
    // 17g cut C3c: the market's views were dropped with the old connection (`#clearMinds`);
    // a viewer standing on the screen gets its two pages again from this world.
    if (this.screens.active === MARKET_SCREEN.def.id && this.session.hasPanel(MARKET_FEED)) {
      this.enterMarket();
    }
    // **16b cut I.2**: an open replay is re-hydrated here — the world behind
    // this hello may be a new one, so the held document and ground are dropped
    // and asked again, the document ONCE (its `available: false` answer, if
    // the cursor died with the old world, then closes the picture). **16b cut
    // I.4**: a live picture keeps its last picture and re-asks `arena.observer`
    // — its `watching: false`, after a server-half restart, closes it.
    if (this.replay.open) {
      this.replay.clearForRehydrate();
      // The pass's own ground ask above answers an unseated viewer with the
      // replay's ground (the cursor's clause of `arena.map`): it is this ask,
      // and one whole terrain is enough on a socket that has just reopened.
      if (mapAsked) {
        this.replay.noteMapAsked(Date.now());
      }
      this.#askReplay();
    }
  }

  /**
   * Surface a refused screen registration (LB-2). Both registrars return a
   * reason and both call sites used to DISCARD it, so a collision — a
   * `.view` screen already holding digit 6 when the unit screen arrives, or
   * the reverse — was invisible: the screen simply never appeared and
   * nothing said why. A client-local line is the right home; the server
   * never sees this and there is nothing to retry.
   */
  #screenRefused(what: string, reason: string | null): void {
    if (reason === null) {
      return;
    }
    this.scrollback.pushText(
      "ev-sys ev-local",
      `This client could not add the ${what} screen: ${reason}.`,
    );
  }

  /** Send a correlated request. Returns whether the frame actually went out
   * (a closed socket sends nothing), so a caller never latches an in-flight
   * flag on a request that was never made. */
  #req(pending: PendingReq, q: Parameters<WsClient["req"]>[0]): boolean {
    const id = this.client.req(q);
    if (id !== null) {
      this.#pending.set(id, pending);
      return true;
    }
    return false;
  }

  /** A room view, bare or as a `reply` (16b cut B.4, `B-14`): the room band,
   *  the exit keys and the scrollback, one way for both. */
  #applyRoom(view: RoomView, ts: number): void {
    const prevRoomId = this.roomView?.id ?? "";
    this.roomView = view;
    // The room's one-letter exits become nav keys on the scene screen
    // (D-I-19), rebuilt on every Room event.
    this.screens.exits = exitKeys(view);
    this.scrollback.push("ev-room", roomLines(view), ts);
    this.tacsim.observeRoom(view);
    const icTime = view.ambient?.["ic_time"] as { unix?: unknown } | undefined;
    if (typeof icTime?.unix === "number") this.quests.clock.read(icTime.unix, ts);
    this.quests.observeRoom(view);
    const { isAboardShip, ambient } = this.tacsim;
    if (isAboardShip || ambient.atlasEntry) this.quests.observeShip(isAboardShip, ambient);
    if (this.quests.needsPadMap) this.#askPadMap();
    this.#emitQuestMilestones(this.quests.observeStowage(this.#liveQuestStowage()));
    if (prevRoomId && prevRoomId !== view.id) {
      // Whether the ship can leave goes by where her captain stands, and no hint tells of that.
      this.portFeeds.refresh(PASSAGE_FEED, [WHOLE]);
      const amb =
        typeof view.ambient === "object" && view.ambient !== null && !Array.isArray(view.ambient)
          ? (view.ambient as Record<string, unknown>)
          : null;
      const atlas =
        amb && typeof amb["atlas"] === "object" && amb["atlas"] !== null && !Array.isArray(amb["atlas"])
          ? (amb["atlas"] as Record<string, unknown>)
          : null;
      const atlasEntry = typeof atlas?.["entry"] === "string" ? atlas["entry"] : "";
      const tracked = this.quests.trackedQuest;
      const trackedStepIdx = tracked ? GUIDED_TOUR_KEYS.indexOf(tracked.key) : -1;
      const trackedStep = trackedStepIdx >= 0 ? trackedStepIdx + 1 : undefined;
      const liveStowage =
        this.tacsim.ambient?.ownStowage ??
        this.tacsim.ambient?.stowage ??
        (this.tacsim.trade?.hullId ? this.tacsim.trade.stowage : null);
      const needsRigRecovery = tracked
        ? formatQuestHoldReadinessSummary(tracked, liveStowage)?.tag === "[RECOVER RIG FIRST]"
        : false;
      const currentPort =
        inferStationPortFromRoomEntry(atlasEntry) ??
        this.tacsim.ambient?.port ??
        this.tacsim.trade?.hullPort ??
        null;
      // Many rooms can serve the step, and only its own rings the bell.
      const objRoom = questRoom(this.quests.active, this.quests.trackedKey, liveStowage, currentPort, null) ?? "";
      const localTarget = tracked
        ? resolveLocalStationQuestTarget(
            this.tacsim.stationPack,
            objRoom || null,
            needsOriginPortProcurement(this.quests.active, this.quests.trackedKey, liveStowage),
            needsSurfaceExpeditionBoarding(
              this.quests.active,
              this.quests.trackedKey,
              liveStowage,
              currentPort,
            ),
          )
        : null;
      const resolvedRoom = localTarget?.roomEntry || objRoom;
      if (atlasEntry && resolvedRoom && atlasEntry.toLowerCase() === resolvedRoom.toLowerCase()) {
        const isBoarding = Boolean(localTarget?.isBoardingTarget);
        this.notifications.fromQuestArrival(
          view.name,
          Boolean((tracked?.canFinishNow || tracked?.readyToFinish) && !needsRigRecovery),
          ts,
          undefined,
          isBoarding,
          { step: trackedStep, recoverRig: needsRigRecovery && !isBoarding ? this.quests.recoverRigCommand : null },
        );
        tacsimAudio.play("ui_chime");
      } else if (
        !atlasEntry &&
        tracked &&
        this.tacsim.isAboardShip &&
        needsRigRecovery &&
        !this.quests.rigBusy(this.quests.recoverRigCommand) &&
        this.tacsim.serverShipCompartment === "bay"
      ) {
        this.notifications.fromQuestArrival(view.name, false, ts, undefined, false, {
          step: trackedStep,
          recoverRig: this.quests.recoverRigCommand,
        });
        tacsimAudio.play("ui_chime");
      } else if (atlasEntry && !tracked) {
        const nextOffer = this.quests.nextGuidedOffer;
        if (nextOffer && nextOffer.giverRoomEntry.toLowerCase() === atlasEntry.toLowerCase()) {
          this.notifications.fromQuestArrival(view.name, false, ts, {
            step: nextOffer.step,
            giverLabel: nextOffer.giverLabel,
          });
          tacsimAudio.play("ui_chime");
        }
      }
    }
    if (this.session.hasPanel(QUESTS_FEED)) {
      this.refreshQuests();
    }
    if (this.session.hasPanel(AVATAR_FEED)) {
      this.tacsim.refreshAvatars();
    }
  }

  #routeReply(event: OutputEvent, pending: PendingReq | null, ts: number): void {
    if ((pending?.kind === "mind.market" || pending?.kind === "mind.holdings") && pending.gen !== this.market.generation) {
      // 17g cut C3c: a market page asked before the store's last reset (a character switch
      // on this socket): the previous character's quotes and holdings, never painted here.
      return;
    }
    if (pending?.kind === "port.feed") {
      const taken = this.portFeeds.answer(pending.ask, event);
      this.#dropEndedOffer();
      if (taken) {
        this.voidOffer.read();
        this.tacsim.batch.read();
      }
      // Many screens read the ship, the board and the balance from one snapshot, which each answer renews in part.
      if (taken && event.t === "panel" && event.d.feed === PORT_TRADE_FEED) this.#routePanel(event.d, null);
      return;
    }
    if (pending?.kind === "sheet") {
      // ANY reply to a sheet Req releases the I13 resync storm guard before
      // classification — a keyframe re-seeds, and a refusal/odd reply must
      // not leave every later gap delta dropped silently.
      this.sheet.resyncPending = false;
    }
    if (pending?.kind === "unit") {
      // Same rule for the unit feed's coalesced resync (I8): ANY reply
      // releases the guard before classification, so a refusal can never
      // leave every later journal delta dropped silently.
      this.unit.resyncPending = false;
    }
    switch (event.t) {
      case "who":
        this.who.replace(event.d, Date.now());
        return;
      case "room":
        // 16b cut B.4 (`B-14`): the attach look is the core `room` query,
        // answered `reply { id: 0, event: room }` to this one connection so a
        // second tab's attach no longer prints the room on the first. It is
        // applied exactly as a bare `room` is.
        this.#applyRoom(event.d, ts);
        return;
      case "panel":
        this.#routePanel(event.d, pending);
        return;
      case "view":
        this.#routeView(event.d, pending);
        return;
      case "sys":
        // Errors and polite refusals ride Sys inside the reply. Backlog
        // errors mark the channel fetched so tab opens don't loop; a Sheet
        // reply falling back to Sys means the query isn't available yet
        // (see SheetStore.markUnavailable's docs).
        if (pending?.kind === "backlog") {
          this.channels.backlogFetched.set(pending.channel.toLowerCase(), true);
        }
        if (pending?.kind === "sheet" && !this.sheet.loaded) {
          // Only blank the panel when nothing was ever loaded: a transient
          // Sys (a throttle, a commit-pending refusal) must not wipe a live
          // sheet. The resync storm guard was released above regardless.
          this.sheet.markUnavailable();
        }
        if (pending?.kind === "narrative_backlog") {
          // A throttle/refusal reply: clear the in-flight flag so a later
          // scroll-to-top can retry; no scrollback clutter.
          this.scrollback.fetchingBacklog = false;
          return;
        }
        if (pending?.kind === "legal.actions") {
          this.actions.clear();
          return;
        }
        if (pending?.kind === "llm_dashboard") {
          // A Sys reply to this Req is always a refusal (staff-only gate)
          // or "no such panel" — never routed to scrollback (it would just
          // be clutter for the common "you're not staff" case); the panel
          // renders the message itself.
          this.llm.markRefused(plainText(event.d));
          return;
        }
        if (pending?.kind === "unit") {
          // The unit feed is in every viewer's manifest, so a viewer with no
          // station gets the refusal here — it belongs in the panel, not in
          // scrollback (the llm.dashboard precedent above). While a view IS
          // held, a transient Sys is ignored rather than blanking it.
          if (!this.unit.loaded) {
            this.unit.markUnavailable(plainText(event.d));
          }
          // A refusal that answered a COALESCED resync (a throttle at the
          // end of a burst) would otherwise leave the pane behind the
          // journal until the next delta: retry once, further out.
          this.#scheduleUnitRetry();
          return;
        }
        if (pending?.kind === "contacts") {
          // The embedded contacts table renders its own empty state; an
          // unwired propagation layer is not scrollback clutter.
          return;
        }
        if (pending?.kind === "arena.replay") {
          // A refusal or a throttle line answering the document ask (16b cut
          // I.2): the ask is answered, and nothing is printed for asking. It is
          // not re-asked — `p` asks again.
          this.replay.docAsked = false;
          return;
        }
        if (pending?.kind === "arena.observer") {
          // A refusal or a throttle line answering a live picture's re-ask
          // (16b cut I.4): nothing is printed for asking; the next pushed
          // picture, or `p`, is the recovery.
          return;
        }
        if (pending?.kind === "mind.market" || pending?.kind === "mind.holdings") {
          // 17g cut C3c: a page the server would not build (`No such market page.`) paints
          // in its pane and the status, never in the scrollback.
          this.market.refused(pending.kind, plainText(event.d));
          return;
        }
        if (pending?.kind === "arena.mind") { this.mindTrace = null; return; }
        if (pending?.kind === "mind.bulk") { this.minds.proving = null; this.minds.error = plainText(event.d); return; }
        if (pending?.kind === "cockpit" || pending?.kind === "arena.map") {
          // A refusal to either arena feed (16b cut Q.5): the cockpit screen
          // renders `Not in a cockpit.` / `Waiting for the arena map...` on
          // its own, and the map ask repeats on its own latch — a bystander's
          // hello pass must not print a line for asking.
          return;
        }
        if (
          pending?.kind === "tacsim.content" ||
          pending?.kind === "tacsim.quests" ||
          pending?.kind === "tacsim.marks" ||
          pending?.kind === "tacsim.avatar"
        ) {
          return;
        }
        // The generic reply-error line, demoted like every other
        // server-driven system line (I5-C14).
        this.scrollback.push("ev-sys ev-demoted", [renderRich(event.d)], ts);
        return;
      default:
        // Additive evolution: ignore payloads this client predates.
        return;
    }
  }

  #routePanel(
    d: { feed: string; kind: string; data: unknown },
    pending: PendingReq | null,
    seq = 0,
  ): void {
    if (d.feed === UNIT_LOOKS_FEED) {
      // Doc 31 cut UD.3b: published designs' looks, for the picture module.
      if (d.kind === "keyframe") this.#lookModule?.installLooks(d.data);
    } else if (d.feed === "arena.mind") {
      this.mindTrace = decodeMindTrace(d.data);
    } else if (d.feed === "mind.bulk") {
      this.minds.proving = decodeProvingView(d.data);
    } else if (d.feed === "mind.bench") {
      this.minds.bench = decodeBenchView(d.data);
    } else if (d.feed === MARKET_FEED || d.feed === HOLDINGS_FEED) {
      // The mind market's two pages (17g cut C3c): pulled, each a whole keyframe, decoded
      // closed — a bad shape is held as none, so its pane paints `No such market page.`.
      if (d.kind === "keyframe") {
        this.market.apply(d.feed, d.data);
      }
    } else if (d.feed === "narrative") {
      // A narrative backlog page (interface plan I12): older room lines this
      // viewer already saw, from the server's per-viewer resume ring. Render
      // and prepend, deduped by seq against the live scrollback.
      this.#applyNarrativeBacklog(d.data);
    } else if (d.feed === "comsys") {
      if (d.kind === "keyframe") {
        this.channels.applyState(d.data);
        // A rejoin can change the membership while the tab stays open.
        // Refill its cleared cache from this membership's arrived history.
        if (this.channels.active !== null) this.openChannelTab(this.channels.active);
      } else {
        this.channels.applyBacklog(d.data);
      }
    } else if (d.feed === "mail" && d.kind === "keyframe") {
      this.mail.applyList(d.data);
    } else if (d.feed === this.session.sheetFeed) {
      // The `<ruleset>.sheet` feed (interface plan I13): a keyframe replaces
      // whole state and seeds the revision watermark; a delta applies only on
      // a matching base_revision, else self-heals with a fresh keyframe (rule
      // 3), storm-guarded so one gap fires one refresh.
      if (d.kind === "keyframe") {
        this.sheet.applyKeyframe(d.data);
      } else if (this.sheet.applyDelta(d.data) === "resync" && !this.sheet.resyncPending) {
        this.sheet.resyncPending = true;
        this.refreshSheet();
      }
    } else if (d.feed === this.session.unitFeed) {
      // The `<module>.unit` feed (interface cut I8): a keyframe replaces the
      // whole view and seeds the watermark; a journal delta always rings,
      // and asks for a fresh keyframe only when it runs ahead of the
      // watermark — coalesced at UNIT_RESYNC_MS so a damage burst costs ONE
      // request, and storm-guarded so an armed one is never doubled.
      if (d.kind === "keyframe") {
        this.unit.applyKeyframe(d.data);
        // The burst was answered with a frame; there is nothing to retry.
        this.#unitResyncFromDelta = false;
      } else if (this.unit.applyJournal(d.data) === "resync" && !this.unit.resyncPending) {
        this.unit.resyncPending = true;
        this.#scheduleUnitResync();
      }
    } else if (d.feed === CONTACTS_FEED) {
      // An I9-convention list embedded in the unit screen rather than owning
      // a `.view` feed — `GenericViewStore` keys on the feed name, not the
      // suffix, so holding it here claims no screen digit.
      this.genericViews.apply(d.feed, d.data);
    } else if (d.feed.endsWith(".roll")) {
      // The roller's own roll also lands inline as a dice card (I5); the
      // room's one-line narration is what everyone else reads.
      //
      // EVERY `.roll` feed, not just `session.rollFeed` (LB-21): a world
      // with two rulesets loaded publishes two, the tie-break picked one,
      // and the other ruleset's rolls were silently dropped. The TUI has
      // always rendered every `.roll` feed (`panels.rs`).
      const entry = this.rolls.push(d.data);
      if (entry && isOwnRoll(entry.who, this.session.character?.id ?? null)) {
        this.scrollback.pushRoll(entry);
      }
    } else if (d.feed === "worldgen.draft") {
      this.worldgen.applyKeyframe(d.data);
    } else if (d.feed === "llm.dashboard") {
      this.llm.applyKeyframe(d.data);
    } else if (d.feed === "commands.list") {
      this.commands.apply(d.data);
    } else if (d.feed === COCKPIT_FEED) {
      // The cockpit (16b cut Q.5; doc 16 §5). Every frame is a whole-state
      // keyframe — a `VIEW` composite too, which is the same payload with a
      // grid this client does not read — so there is no delta arm.
      if (d.kind === "keyframe") {
        // Doc 21 cut G.3b: and the picture drawn here reads it.
        this.picture.observeCockpit(d.data);
        this.#followTheCockpit(d.data);
      }
    } else if (d.feed === ARENA_MAP_FEED) {
      // The terrain under it: pulled, never pushed, one per match.
      if (d.kind === "keyframe") {
        if (
          typeof d.data === "object" &&
          d.data !== null &&
          (d.data as Record<string, unknown>).schema === "ground.draft.v1"
        ) {
          this.groundDraftFrame = d.data as Record<string, unknown>;
          return;
        }
        this.picture.observeMap(d.data);
        if (this.cockpit.seated && decodeArenaMap(d.data)?.seated === false) {
          // The world answered a map ask `seated: false` while a seated frame
          // is held (16b cut B.2): the seat is gone and nothing said so. A
          // socket that rides a world restart gets no hello and no cleared
          // frame, and its match died with the world, so the held frame would
          // feed the heal an ask every `MAP_ASK_MS` for the rest of the
          // session. Ask for the cockpit once: the cleared answer ends the
          // seat and the heal with it. The map is pulled, never pushed, so
          // this asks at most once per map ask, which the latch bounds.
          this.#req({ kind: "cockpit" }, { t: "panel_subscribe", d: { feed: COCKPIT_FEED } });
        }
        this.cockpit.applyMap(d.data);
        // 16b cut I.2: an open replay's ground (another match's is dropped).
        this.replay.applyMap(d.data);
        // The ground that lands stops the heal; one that is dropped does not.
        this.#armMapHeal();
      }
    } else if (d.feed === SKY_CHART_FEED) {
      // The sky chart (doc 19 cut A.3b): every frame is a whole keyframe.
      if (d.kind === "keyframe") {
        this.chart.applyKeyframe(d.data);
        if (this.chart.frame) this.tacsim.observeSkyChart(this.chart.frame);
      }
    } else if (d.feed === SPACE_HOLOTANK_FEED) {
      if (d.kind === "keyframe") {
        this.picture.observeSpaceHolotank(d.data);
      }
    } else if (d.feed === SPACE_COCKPIT_FEED) {
      if (d.kind === "keyframe") {
        this.picture.observeSpaceCockpit(d.data);
        this.tacsim.observeSpaceCockpit(d.data);
      }
    } else if (d.feed === SPACE_DOCKING_FEED) {
      if (d.kind === "keyframe") {
        this.picture.observeSpaceDocking(d.data);
      }
    } else if (d.feed === SITE_MAP_FEED) {
      // The quarry's site map (doc 20 cut SM.9): pulled, every frame a whole keyframe. Doc 20 cut
      // SM.10 (SM.9's lead round, inherited): a reason frame that cleared the pick is re-asked once
      // while the quarry is the screen, so it is not held until the next push or `r`.
      if (d.kind === "keyframe") {
        const site = parseSiteFrame(d.data)?.site ?? null;
        for (const rig of site?.rigs ?? []) {
          this.#tellLode(this.quarry.news.find(rig.mark, rig.slot, rig.find));
          this.#tellLode(this.quarry.news.prize(rig.mark, rig.slot, rig.contents));
        }
        // The quarry keeps the ore that the player picked: a map of the quest's own is then for the quest alone.
        const forQuest = site !== null && site.family_word === this.quests.padFamily && this.#quarryShowsOther(site.family_word);
        const cleared = !forQuest && this.quarry.applySite(d.data, Date.now());
        this.quests.observeSite(site);
        if (cleared && this.screens.active === QUARRY_SCREEN.def.id) {
          this.refreshQuarrySite();
        }
      }
    } else if (d.feed === BODY_GROUND_FEED) {
      if (d.kind === "keyframe") {
        this.quarry.applyGround(d.data);
      }
    } else if (d.feed === TV_STATUS_FEED) {
      // A rig's projection changed (doc 20 cut SM.9, decision D13): the quarry, when it is
      // the screen, pulls the site map again. The quests read where the rig is and what it does. The next act on a pad goes
      // by the ground, which has not changed while the rig still works.
      if (d.kind === "keyframe") {
        this.quests.observeRigStatus(d.data);
        this.#tellFind(d.data);
        const shown = this.screens.active === QUARRY_SCREEN.def.id;
        if (shown) this.refreshQuarrySite();
        if (this.quests.padStep?.command && (!shown || this.#quarryShowsOther(this.quests.padFamily))) this.#askPadMap();
      }
    } else if (d.feed === REPLAY_FEED) {
      // A finished match (16b cut I.2; 16c N9): the pushed grid opens it, the
      // pulled document fills it, `available: false` closes it.
      if (d.kind === "keyframe") {
        this.#followTheReplay(d.data, seq);
      }
    } else if (d.feed === OBSERVER_FEED) {
      // A running match's staff picture (16b cut I.4; 16c N10): the first
      // pushed picture opens it live, each later one replaces it, `watching:
      // false` closes it.
      if (d.kind === "keyframe") {
        this.#followTheObserver(d.data, seq);
      }
    } else if (d.feed === MAP_FEED) {
      // The tactical map (S4): a keyframe replaces the whole grid; a delta
      // moves the units on it and says what happened.
      if (d.kind === "keyframe") {
        this.map.applyKeyframe(d.data);
      } else {
        this.map.applyDelta(d.data);
      }
    } else if (d.feed.endsWith(".vitals")) {
      this.vitals.apply(d.feed, d.data, Date.now());
    } else if (d.feed === "scenes") {
      this.portFeeds.pushed("scenes", d.data);
    } else if (d.feed === "npc.thinking") {
      this.presence.applyThinking(d.data, Date.now());
    } else if (d.feed === PANEL_CHANGED_FEED) {
      this.portFeeds.changed(d.data);
    } else if (d.feed === OFFERS_FEED) {
      this.offers.observe(d.data);
      this.#dropEndedOffer();
    } else if (d.feed === PLAN_FEED) {
      this.planDraft.observe(d.data);
    } else if (d.feed === PORT_TRADE_FEED) {
      if (d.kind === "keyframe") {
        const { hasCreditBalance, creditsMinor } = this.tacsim.trade;
        this.tacsim.observePortTrade(d.data);
        // Whether the player may buy a license goes by their account too, and no hint of the license tells of that.
        if (hasCreditBalance && this.tacsim.trade.creditsMinor !== creditsMinor) this.portFeeds.refresh(OPERATIONS_FEED, ["license"]);
        if (this.tacsim.isAboardShip) this.quests.observeBerth(this.tacsim.ambient);
        if (this.quests.needsPadMap) this.#askPadMap();
        this.#emitQuestMilestones(this.quests.observeStowage(this.#liveQuestStowage()));
      }
    } else if (d.feed === TACSIM_CONTENT_FEED) {
      if (d.kind === "keyframe") {
        this.tacsim.observeContentFeed(d.data);
      }
    } else if (d.feed === QUESTS_FEED) {
      if (d.kind === "keyframe") {
        this.offers.observeQuests(d.data);
        const milestones = this.quests.applyFrame(d.data, this.#liveQuestStowage());
        this.#emitQuestMilestones(milestones);
        if (this.quests.needsPadMap) this.#askPadMap();
      }
    } else if (d.feed === PEOPLE_FEED) {
      // Kept before the view of its room is there: the frame of a step can come first.
      if (d.kind === "keyframe") this.#peopleFrame = d.data;
      const view = d.kind === "keyframe" ? withPeople(this.roomView, d.data) : null;
      if (view) {
        this.roomView = view;
        const gone = this.tacsim.observePeople(view);
        if (gone) this.scrollback.push("ev-sys ev-demoted", [renderRich([{ text: `${gone} is no longer here.` }])]);
      }
    } else if (d.feed === MARKS_FEED) {
      if (d.kind === "keyframe") this.quests.applyMarks(d.data);
    } else if (d.feed === AVATAR_FEED) {
      this.tacsim.observeAvatarPanel(d.data);
    } else if (isViewFeed(d.feed)) {
      // A `<name>.view` generic view (I9): hold it and make sure a screen
      // exists for it — a module ships a view and gets a screen with no
      // bespoke code.
      if (this.genericViews.apply(d.feed, d.data)) {
        this.#screenRefused(d.feed, this.screens.registerViewScreen(d.feed));
      }
    }
    // Unknown feeds (future modules): ignored — additive evolution.
  }

  #liveQuestStowage() {
    return (
      this.tacsim.ambient?.ownStowage ??
      this.tacsim.ambient?.stowage ??
      (this.tacsim.trade?.hullId ? this.tacsim.trade.stowage : null)
    );
  }

  #emitQuestMilestones(milestones: readonly QuestMilestone[]): void {
    if (milestones.length === 0) return;
    const ts = Date.now();
    for (const m of milestones) {
      this.notifications.fromQuestMilestone(m.kind, m.title, ts, {
        step: m.step,
        detail: m.detail,
        tourAllDone: m.tourAllDone,
        restartable: m.restartable,
        nextStepHint: m.nextStepHint,
        turnInHint: m.turnInHint,
        restartHint: m.restartHint,
      });
      tacsimAudio.play(
        m.kind === "completed" || m.kind === "ready" ? "market_fill" : "ui_chime",
      );
    }
  }

  /**
   * **What one `arena.cockpit` keyframe asks of this client** (16b cut Q.5;
   * doc 16 §5): the terrain it is drawn on, and — once per match — the screen
   * it is drawn on.
   *
   * The store owns both latches (see `CockpitStore`); this is the one place
   * that acts on them, so a frame arriving bare, inside a reply, or replayed
   * out of the resume ring all go the same way. The screen is opened first and
   * the ask goes out after it, so a pilot sees the cockpit while the ground is
   * still on the wire and `Waiting for the arena map...` in its place.
   *
   * The switch is taken on the very frame that owes it, even while the pilot
   * is typing (16b cut B.1, Q5). The command box is the shell's (`Game.svelte`)
   * and a switch between screens that carry it never unmounts it, so the
   * draft, the sticky Say/Pose mode (D-I-8), the history buffer and the focus
   * (D-I-17) all survive it: nothing is taken out from under a half-written
   * line, and there is nothing left to wait for.
   */
  #followTheCockpit(data: unknown): void {
    const previous = this.cockpit.frame;
    const open = this.cockpit.applyFrame(data);
    if (previous?.match !== this.cockpit.frame?.match || previous?.callsign !== this.cockpit.frame?.callsign) {
      this.mindTrace = null;
      this.mindReadoutOpen = false;
    }
    // 16b cut I.2: a seat closes a replay (and dismisses its match) before the
    // cockpit opens — a pilot flying a match is shown the match.
    if (this.cockpit.seated && this.replay.open) {
      this.replay.close();
    }
    if (open) {
      this.screens.switchTo("cockpit", this.gate);
    }
    if (this.cockpit.needsMap(Date.now())) {
      this.#req(
        { kind: "arena.map" },
        { t: "panel_subscribe", d: { feed: ARENA_MAP_FEED } },
      );
    }
    this.#armMapHeal();
  }

  /**
   * **What one `arena.replay` keyframe asks of this client** (16b cut I.2; 16c
   * N9). A `grid` — what `SIM REPLAY` pushes — opens a replay of its match on
   * screen 0, once per match (`ReplayStore.applyGrid`, which also keeps a
   * dismissed match shut against a grid replayed out of the resume ring, by
   * `seq`), unless this viewer is SEATED: a pilot keeps the cockpit and the
   * grid opens nothing. Anything else on the feed is the document or
   * `available: false` (`applyDocument`, which closes the picture on the
   * latter). Then the asks the picture is owed.
   */
  #followTheReplay(data: unknown, seq: number): void {
    if (decodeReplayGrid(data) !== null) {
      if (this.cockpit.seated) {
        return;
      }
      if (this.replay.applyGrid(data, seq)) {
        this.screens.switchTo("cockpit", this.gate);
      }
    } else {
      this.replay.applyDocument(data);
    }
    this.#askReplay();
    this.#armMapHeal();
  }

  /**
   * **What one `arena.observer` keyframe asks of this client** (16b cut I.4;
   * 16c N10). A picture opens a LIVE picture of its match on screen 0 once per
   * match (`ReplayStore.applyObserver`, which closes an open replay and keeps a
   * dismissed match shut against a picture replayed out of the resume ring, by
   * `seq`), unless this viewer is SEATED — a watcher is never a pilot, so that
   * is defensive. `watching: false` closes a live picture. Then the ground.
   */
  #followTheObserver(data: unknown, seq: number): void {
    if (this.cockpit.seated) {
      return;
    }
    if (this.replay.applyObserver(data, seq, Date.now())) {
      this.screens.switchTo("cockpit", this.gate);
    }
    this.#askReplay();
    this.#armMapHeal();
  }

  /** **The asks an open replay is owed** (16b cut I.2): the document ONCE, and
   * the ground under its `MAP_ASK_MS` latch. Both are empty `panel_subscribe`s
   * — no params: the query is keyed on the asker's replay cursor, and a
   * subscribe has nowhere to put a match. **16b cut I.4**: a live picture is
   * asked no document; the hello pass and `p` owe it one `arena.observer`, and
   * so does a picture gone `LIVE_STALE_MS` quiet (the heal below). */
  #askReplay(): void {
    if (this.replay.needsDocument(Date.now())) {
      this.#req({ kind: "arena.replay" }, { t: "panel_subscribe", d: { feed: REPLAY_FEED } });
    }
    if (this.replay.needsObserver(Date.now())) {
      this.#req({ kind: "arena.observer" }, { t: "panel_subscribe", d: { feed: OBSERVER_FEED } });
    }
    if (this.replay.needsMap(Date.now())) {
      this.#req({ kind: "arena.map" }, { t: "panel_subscribe", d: { feed: ARENA_MAP_FEED } });
    }
  }

  /**
   * **The map heal on a timer** (16b cut B.2, `B-59`): while this viewer is
   * seated without the ground of its match, an interval of `MAP_ASK_MS` asks
   * again through `needsMap`; otherwise no interval runs. Called wherever the
   * answer to "seated, and the ground not held?" can change — every cockpit
   * frame, every map keyframe, every reset seam — and idempotent, so one
   * interval runs at most.
   *
   * It exists because `#followTheCockpit` asks only when a frame arrives, and
   * the arena pushes a frame only when one changes (`Frame::same_as`): a pilot
   * sitting still with no contacts whose map answer was dropped kept `Waiting
   * for the arena map...` for the whole match.
   *
   * The LATCH bounds the rate, not an in-flight guard. There is deliberately
   * no check of `#pending` for an open `arena.map` ask: `#pending` is cleared
   * only on a reset or a new socket, never on a timeout, and the bridge drops
   * a throttled query in silence, so one dropped ask would hold the heal shut
   * for the rest of the session — the very case it is here to heal.
   */
  #armMapHeal(): void {
    // 16b cut I.2: an open replay's dark ground is healed on the same timer,
    // through its own store's latch — and ONLY its ground: the document is
    // never asked on a timer.
    const replayDark = this.replay.open && !this.cockpit.seated && !this.replay.holdsTheGround;
    // 16b cut I.4: and a live picture runs it for as long as it is open, ground
    // held or not: a web socket rides a server-half restart with no hello, so
    // the tick is what notices a picture gone `LIVE_STALE_MS` quiet and asks
    // `arena.observer` (`needsObserver` latches it) — whose `watching: false`
    // closes the picture, and the timer with it.
    const liveOpen = this.replay.open && this.replay.live && !this.cockpit.seated;
    if ((this.cockpit.seated && !this.cockpit.holdsTheGround) || replayDark || liveOpen) {
      if (this.#mapHealTimer === null) {
        this.#mapHealTimer = setInterval(() => {
          const now = Date.now();
          if (this.cockpit.needsMap(now) || (!this.cockpit.seated && this.replay.needsMap(now))) {
            this.#req({ kind: "arena.map" }, { t: "panel_subscribe", d: { feed: ARENA_MAP_FEED } });
          }
          if (!this.cockpit.seated && this.replay.needsObserver(now)) {
            this.#req({ kind: "arena.observer" }, { t: "panel_subscribe", d: { feed: OBSERVER_FEED } });
          }
        }, MAP_ASK_MS);
      }
      return;
    }
    this.#stopMapHeal();
  }

  /** Disarm the map heal (a reset seam, a closed client, the ground held). */
  #stopMapHeal(): void {
    if (this.#mapHealTimer !== null) {
      clearInterval(this.#mapHealTimer);
      this.#mapHealTimer = null;
    }
  }

  /** Fetch the next older narrative backlog page (interface plan I12) — the
   * scroll-to-top affordance calls this. One page in flight at a time; stops
   * once the server reports no more history below the buffer. */
  loadOlderNarrative(): void {
    if (this.scrollback.fetchingBacklog || !this.scrollback.moreBacklog) {
      return;
    }
    // Latch only once the frame actually went out: a request never sent (a
    // closed socket) must not wedge every later scroll-to-top.
    this.scrollback.fetchingBacklog = this.#req(
      { kind: "narrative_backlog" },
      {
        t: "narrative_backlog",
        d: { before_seq: this.scrollback.oldestNarrativeSeq, limit: 200 },
      },
    );
  }

  #applyNarrativeBacklog(data: unknown): void {
    this.scrollback.fetchingBacklog = false;
    const bl = (
      data as { backlog?: { more?: boolean; evicted?: boolean; lines?: unknown[] } }
    )?.backlog;
    if (!bl || !Array.isArray(bl.lines)) {
      this.scrollback.moreBacklog = false;
      return;
    }
    // The wire is newest-first; `prependOlder` wants oldest-first at the seam.
    const older = bl.lines
      .slice()
      .reverse()
      .map((l) => this.#renderBacklogLine(l))
      .filter((b): b is SbOlderBlock => b !== null);
    this.scrollback.prependOlder(older, bl.more === true, bl.evicted === true);
  }

  #renderBacklogLine(raw: unknown): SbOlderBlock | null {
    const l = raw as {
      seq?: number;
      ts?: number;
      kind?: NarrativeKind;
      actor?: ObjRef | null;
      text?: RichText;
    };
    if (typeof l?.seq !== "number" || l.kind === undefined || !Array.isArray(l.text)) {
      return null;
    }
    const actor = l.actor ?? null;
    const roll = l.kind === "emit" && isRollNarration(l.text);
    const groupable = actor !== null && groupsBySpeaker(l.kind);
    return {
      seq: l.seq,
      ts: typeof l.ts === "number" ? l.ts : Date.now(),
      cls: narrativeClasses(l.kind, roll),
      lines: [narrativeLine(l.kind, actor, l.text)],
      speaker: actor ? { id: actor.id, name: actor.name } : null,
      body: groupable ? [narrativeBody(l.kind, l.text)] : null,
      groupable,
    };
  }

  #routeView(view: ViewEnvelope, pending: PendingReq | null): void {
    if (view.view === "resolution.outcome") {
      const receipt = parseResolutionOutcome(view);
      if (receipt === null) return;
      if (this.#seenActionCommits.has(receipt.commit)) {
        this.client.ackCommit(receipt.commit);
        return;
      }
      this.#seenActionCommits.add(receipt.commit);
      this.#actionCommitOrder.push(receipt.commit);
      if (this.#actionCommitOrder.length > 1024) {
        const retired = this.#actionCommitOrder.shift();
        if (retired !== undefined) this.#seenActionCommits.delete(retired);
      }
      const summary = receipt.result?.summary ?? "Action committed.";
      this.scrollback.pushText("ev-sys ev-demoted", `${summary} Transaction: ${receipt.status}`);
      this.toast(summary);
      // ACK only after the semantic result has been validated, deduplicated,
      // and accepted into client state. A failed send leaves the gateway copy
      // live, so reconnect re-emits it and this same idempotent path retries.
      this.client.ackCommit(receipt.commit);
      // 17g cut C3c: a committed action may have moved the market's pages (a purchase
      // settling, a licence changing hands). While the market is the screen, ask its two
      // pages ONCE more — never while an ask is already out, and never in a loop: only a
      // fresh receipt reaches here (a replayed one returned above).
      if (this.screens.active === MARKET_SCREEN.def.id && !this.#marketAsksOut()) {
        this.enterMarket();
      }
      return;
    }
    if (view.view !== "legal.actions") {
      return;
    }
    // A reply consumes the outstanding resync attempt before classification.
    // If the replacement is itself malformed/gapped, one new bounded request
    // may be issued rather than leaving the feed permanently wedged.
    if (pending?.kind === "legal.actions") {
      this.actions.resyncPending = false;
    }
    const alreadyPending = this.actions.resyncPending;
    if (this.actions.apply(view) === "resync" && !alreadyPending) {
      this.#req(
        { kind: "legal.actions" },
        { t: "panel_subscribe", d: { feed: "legal.actions" } },
      );
    }
  }

  #requestLegalActions(): void {
    if (!this.actions.requireResync()) {
      return;
    }
    this.#req(
      { kind: "legal.actions" },
      { t: "panel_subscribe", d: { feed: "legal.actions" } },
    );
  }

  /** Submit only an offer still displayed by the current viewer projection. */
  async submitLegalAction(action: LegalAction, values: Record<string, string>): Promise<void> {
    const current = this.actions.actions.find(item => item.offer === action.offer);
    if (!current) { this.actionRequests.notice = "This offer changed. Refresh available actions."; return; }
    await this.actionRequests.submit(current, values);
  }

  /** Explicit refresh of the current legal-actions control surface. */
  refreshLegalActions(): void {
    if (this.session.hasPanel("legal.actions")) {
      this.actions.resyncPending = false;
      this.#requestLegalActions();
    }
  }

  // -- the shell (interface plan I4) -----------------------------------------

  /** What the screen gates read. `cockpitSeated` (16b cut B.3, `T-63`) is the
   * cockpit store's `seatedOnce`: the tab exists from a match's first seated
   * frame to the cleared one, and survives a full rehydrate. */
  get gate(): GateInput {
    return {
      panels: this.session.panels,
      features: this.session.features,
      cockpitSeated: this.cockpit.seatedOnce,
      pictureOpen: this.pictureShown,
      // 16b cut I.4: a live picture's table is the replay's without `,` `.`
      // and `x`.
      pictureLive: this.pictureShown && this.replay.live,
    };
  }

  /** **Whether screen 0 draws the replay** (16b cut I.2): a replay is open and
   * no seat is held. `Game.svelte` mounts `ReplayScreen` on it, and the
   * cockpit's second key table is the one dispatched. */
  get pictureShown(): boolean {
    return this.replay.open && !this.cockpit.seated;
  }

  /** Act on a nav intent from the key model; `true` when it was consumed. */
  act(intent: NavIntent): boolean {
    switch (intent.kind) {
      case "screen":
        return this.#entered(this.screens.switchDigit(intent.digit, this.gate));
      case "screenKey":
        return this.#entered(this.screens.switchHotkey(intent.key, this.gate));
      case "compose":
        this.focusComposer(intent.prefill.length > 0 ? intent.prefill : undefined);
        return true;
      case "palette":
        if (this.screens.paletteOpen) {
          this.screens.paletteOpen = false;
        } else if (this.composer === null && this.screens.active !== "channels") {
          // No shell box is mounted at all (the shell has not mounted yet):
          // an open flag would only surface later, behind a box that never
          // had focus. The channel screen is not this case — `focusComposer`
          // takes the palette to the scene screen from there (16b cut B.1).
          return false;
        } else {
          const text = this.composer?.text() ?? "";
          this.focusComposer(text.length === 0 ? "/" : undefined);
          queueMicrotask(() => this.openPalette());
        }
        return true;
      case "help":
        this.screens.helpOpen = !this.screens.helpOpen;
        return true;
      case "exit": {
        const cmd = exitCommand(intent.name);
        if (cmd === null) {
          return false;
        }
        this.submit(cmd);
        return true;
      }
      case "binding":
        return this.runBinding(intent.key);
      case "pane":
      case "scroll":
      case "jump":
        // The browser scrolls and tabs on its own here.
        return false;
      default:
        return false;
    }
  }

  /**
   * Focus the composer, optionally replacing its text with `prefill`. The box
   * lives in the shell under the active screen (16b cut B.1), so this does not
   * switch screens: a prefill leaves the player where they are with the line
   * ready.
   *
   * The one exception is the channel screen, which has its own box, addressed
   * to the channel, and no shell box (`app.composer` is `null` there). A game
   * command must not land in the channel's box, and a control that silently
   * does nothing is worse than a switch — a tray action's `Reply`, the `Enter
   * type` chip, `"` `:` `;`, the palette — so from that screen alone this
   * switches to the scene screen, as every prefill did before cut B.1. The
   * box is mounted by the time the microtask runs: the switch's render is
   * queued ahead of it.
   */
  focusComposer(prefill?: string): void {
    if (this.composer === null && this.screens.active === "channels") {
      this.screens.switchTo("scene", this.gate);
    }
    queueMicrotask(() => this.composer?.focus(prefill));
  }

  /** Put the first words of a command in the box and send nothing. What was typed there goes
   * to the history. A hidden prompt keeps its box: its text must not reach the history. */
  fillComposer(command: string): void {
    if (this.session.masked) {
      this.#localNotice("Answer the prompt first.");
      this.focusComposer();
      return;
    }
    queueMicrotask(() => this.composer?.focus(command, true));
  }

  /** **Switch to the screen `id`** (a tab's click), pulling what it reads where it pulls on
   * entry (doc 20 cut SM.9: the quarry asks for both frames). */
  switchScreen(id: string): boolean {
    return this.#entered(this.screens.switchTo(id, this.gate));
  }

  /** A switch that landed on the quarry pulls its frames (doc 20 cut SM.9); one that landed
   * on the market asks its two pages (17g cut C3c). */
  #entered(switched: boolean): boolean {
    if (switched && this.screens.active === "cockpit") {
      this.composer?.blur();
    }
    if (switched && this.screens.active === QUARRY_SCREEN.def.id) {
      this.refreshQuarry();
    }
    if (switched && this.screens.active === MARKET_SCREEN.def.id) {
      this.enterMarket();
    }
    return switched;
  }

  /** Run the active screen's binding for `key` (D-I-18): a prefill opens
   * the box with the line ready, a run sends a read-only verb, a local
   * action refreshes or clears. */
  runBinding(key: string): boolean {
    const b = this.screens.binding(key, this.gate);
    if (!b) {
      return false;
    }
    switch (b.action.kind) {
      case "prefill":
        this.focusComposer(b.action.line);
        return true;
      case "prefillRig":
        // Doc 20 cut SM.9 (lead ruling 6): the act's line for the quarry's rig; nothing is
        // sent until the pilot adds the target and `go`.
        this.#orderRig(
          b.action.act === "mine" && this.quarry.site?.site?.echoes
            ? drillOrder(this.quarry.site.site, this.quarry.selectedRig, oreWanted(this.quests.surfaceMiningStatus))
            : rigPrefill(this.quarry.selectedRig, b.action.act),
        );
        return true;
      case "run":
        this.submit(b.action.cmd);
        return true;
      case "local":
        this.localAction(b.action.action);
        return true;
      default:
        return false;
    }
  }

  /** What a rig brought up that is news, with a sound. */
  #tellLode(news: string | null): void {
    if (!news) return;
    this.toast(news);
    tacsimAudio.playMarketFillChime();
  }

  /** The find in a `tv.status`, which comes on every screen. */
  #tellFind(data: unknown): void {
    const rig = (data as { rig?: { tv?: unknown; slot?: unknown; find?: unknown } } | null)?.rig;
    if (typeof rig?.tv === "number" && typeof rig.slot === "number") {
      this.#tellLode(this.quarry.news.find(`#${rig.tv}`, rig.slot, readFind(rig.find)));
    }
  }

  /** The first words of an order for a rig go to the box, or a line says what the rig does instead. */
  #orderRig(line: string): void {
    const busy = this.quests.rigBusyLine(line);
    if (busy) this.toast(busy);
    else this.focusComposer(line);
  }

  /** A screen's local action. */
  localAction(
    action:
      | "refresh"
      | "clear"
      | "who"
      | "toggle"
      | "picturePrev"
      | "pictureNext"
      | "pictureFocus"
      | "pictureClose"
      | "quarryRig"
      | "quarryZoom"
      | "quarryLayer"
      | MarketLocal,
  ): void {
    switch (action) {
      // 17g cut C3c: the market's keys — a form opens over the selected row, a section or a
      // page is asked for, or the status says why not. Nothing here sends a typed request or
      // a line: only Submit inside a form does (`submitMarket`).
      case "marketBuy":
        this.market.openBuy();
        return;
      case "marketRenew":
        this.market.openRenew();
        return;
      case "marketOffer":
        this.market.openOffer();
        return;
      case "marketAccept":
        this.market.openAccept();
        return;
      case "marketPublish":
        this.market.openPublish();
        return;
      case "marketWithdraw":
        this.market.openWithdraw();
        return;
      case "marketFork":
        this.market.openFork();
        return;
      case "marketOrganization":
        this.market.openOrganization();
        return;
      case "marketSection":
        this.requestMarket(this.market.flipSection());
        return;
      case "marketPageNext": {
        const ask = this.market.pageNext();
        if (ask !== null) {
          this.requestMarket(ask);
        }
        return;
      }
      case "marketPageFirst":
        this.requestMarket(this.market.pageFirst());
        return;
      // Doc 20 cut SM.9: the quarry's view keys — client steps over the held frames, then both
      // frames asked again with the new parameters. Nothing here submits a `+tv` line.
      case "quarryRig":
        this.quarry.stepRig();
        this.refreshQuarry();
        return;
      case "quarryZoom":
        this.quarry.stepMode();
        this.refreshQuarry();
        return;
      case "quarryLayer":
        this.quarry.stepFamily();
        this.refreshQuarry();
        return;
      // 16b cut I.2: the picture's four keys, over the document the client
      // holds — nothing is sent.
      case "picturePrev":
        this.replay.stepKeyframe(-1);
        return;
      case "pictureNext":
        this.replay.stepKeyframe(1);
        return;
      case "pictureFocus":
        this.replay.nextFocus();
        return;
      case "pictureClose":
        // 16b cut I.4: only the server closes a live picture (the live table
        // does not bind `x`; this guards a caller that dispatches it anyway).
        if (this.replay.live) {
          return;
        }
        this.replay.close();
        this.#armMapHeal();
        return;
      case "clear":
        this.scrollback.clear();
        return;
      case "who":
        this.refreshWho();
        return;
      case "toggle":
        // The unit screen hosts two layouts on one digit (D-I8-4). This
        // needs its own arm: the `refresh` switch below falls through to
        // `refreshWho()` for anything it does not name.
        this.unit.toggleLayout();
        return;
      case "refresh": {
        // A generic-view screen (I9) has no bespoke arm below, and the
        // `default:` is `refreshWho()` — so `r` on a module's own view used
        // to refresh WHO (LB-3). Its feed IS its refresh, and the screen
        // definition already carries it, so this stays data-driven the way
        // the TUI's `screen_queries()` is.
        const viewFeed = this.screens.activeDef(this.gate).viewFeed;
        if (viewFeed !== undefined) {
          this.#req(
            { kind: "view", feed: viewFeed },
            { t: "panel_subscribe", d: { feed: viewFeed } },
          );
          return;
        }
        if (this.screens.active === "cockpit" && this.pictureShown) {
          // `p` on the replay (16b cut I.2): the document again — never while
          // an ask is still outstanding (`REPLAY_ASK_MS`) — and the ground
          // while it is dark, under its latch. 16b cut I.4: on a live picture,
          // `arena.observer` again.
          this.replay.pull(Date.now());
          this.#askReplay();
          return;
        }
        switch (this.screens.active) {
          case "cockpit":
            // `p`, pull (16b cut B.2, `B-59`): the frame again always, and
            // the ground only when it has gone dark — a held map is the right
            // map (the ground does not move), and it costs up to 256 KiB and a
            // flood token. The ask arms the latch, so the next frame and the
            // heal count it rather than asking a second time.
            this.#req({ kind: "cockpit" }, { t: "panel_subscribe", d: { feed: COCKPIT_FEED } });
            if (!this.cockpit.holdsTheGround) {
              this.#req({ kind: "arena.map" }, { t: "panel_subscribe", d: { feed: ARENA_MAP_FEED } });
              this.cockpit.noteMapAsked(Date.now());
            }
            return;
          case "mail":
            this.#req({ kind: "mail.list" }, { t: "mail_list", d: { folder: this.mail.folder } });
            return;
          case "sheet":
            this.refreshSheet();
            return;
          case "channels":
            this.#req({ kind: "comsys.state" }, { t: "panel_subscribe", d: { feed: "comsys" } });
            return;
          case "actions":
            this.refreshLegalActions();
            return;
          case "llm":
            this.refreshLlm();
            return;
          case "rolls":
            this.refreshVitals();
            return;
          case "unit":
            this.refreshUnit();
            this.refreshContacts();
            return;
          case "chart":
            this.refreshChart();
            return;
          case "quarry":
            this.refreshQuarry();
            return;
          case "market":
            // 17g cut C3c: `r` asks the two pages the screen is on again.
            this.enterMarket();
            return;
          default:
            this.refreshWho();
        }
      }
    }
  }

  // -- the mind market (17g cut C3c; the C3 plan §2.5) ---------------------------

  /** **Ask one market page**: `{t:"mind_market", d: req}`, correlated so its keyframe (or its
   * `No such market page.` refusal) reaches the store, and the cursor it names remembered.
   * Returns whether the frame went out. */
  requestMarket(req: MindMarketRequest): boolean {
    const gen = this.market.generation;
    const pending: PendingReq =
      req.kind === "listings" ? { kind: "mind.market", gen } : { kind: "mind.holdings", gen };
    const sent = this.#req(pending, { t: "mind_market", d: req });
    if (sent) {
      this.market.noteAsk(req);
    }
    return sent;
  }

  /** **The market screen's two entry asks**: the listings page and the holdings section the
   * screen is on (on entry, on `r`, once after a staged action, once on a fresh receipt). */
  enterMarket(): void {
    this.requestMarket(this.market.listingsAsk());
    this.requestMarket(this.market.holdingsAsk());
  }

  /** Whether a market page ask of this store's generation is still unanswered (an ask from
   * before a reset is dropped on arrival, so it never holds a refresh back). */
  #marketAsksOut(): boolean {
    for (const p of this.#pending.values()) {
      if ((p.kind === "mind.market" || p.kind === "mind.holdings") && p.gen === this.market.generation) {
        return true;
      }
    }
    return false;
  }

  /**
   * **Send one typed market action** (17g cut C3c): `MindRequest::Market { action }` over the
   * mind invoke family (`MindRpcClient`), never a line. One at a time. `staged`: the status is
   * the server's request line, the form closes and the two pages are asked ONCE; `shown`: the
   * lines paint in the open form; `error`: the status is the server's message. A reply never
   * seen (a timeout, a dropped connection) closes the form with C2's "not a refusal" sentence,
   * and nothing is retried — a retry would be a new request (17g C3a). A request that never
   * LEFT (no socket, or the mind requests' pending cap full: `MindRpcUnsent`) is no `LOST`:
   * the status says it was not sent and the form stays open.
   */
  async submitMarket(action: MarketAction): Promise<void> {
    const market = this.market;
    if (market.pending) {
      market.notice = PENDING;
      return;
    }
    const error = marketActionError(action);
    if (error !== null) {
      market.notice = `Request refused: ${error}`;
      return;
    }
    const generation = market.begin(action);
    let response: MindResponse;
    try {
      response = await this.#mindRpc!.request({ op: "market", action });
    } catch (e) {
      if (market.generation !== generation) {
        return;
      }
      if (e instanceof MindRpcUnsent) {
        market.unsent(e.reason === "offline" ? OFFLINE : PENDING);
      } else {
        market.lost();
      }
      return;
    }
    if (market.generation !== generation) {
      return;
    }
    if (market.reply(response) === "staged") {
      this.enterMarket();
    }
  }

  /** Ask for the sky chart again (doc 19 cut A.3b, the chart screen's `r`). */
  refreshChart(): void {
    this.#req({ kind: "chart" }, { t: "panel_subscribe", d: { feed: SKY_CHART_FEED } });
  }

  /** **Ask for the quarry's frames** (doc 20 cut SM.9): the site map with the screen's view,
   * rig and family, and the ground chart with its family — the ground chart only where the
   * hello's manifest carries it. */
  refreshQuarry(): void {
    this.refreshQuarrySite();
    if (this.session.hasPanel(BODY_GROUND_FEED)) {
      this.#req(
        { kind: "body.ground" },
        { t: "panel_subscribe", d: { feed: BODY_GROUND_FEED, params: groundParams(this.quarry.family) } },
      );
    }
  }

  /** The player has picked an ore for the quarry, and it is not `family`. */
  #quarryShowsOther(family: string | null): boolean {
    return this.quarry.family !== null && this.quarry.family !== family;
  }

  /** On a pad the next act of the mining quest goes by the ground, so its map is read also while the quarry is not the
   * screen. The quarry then opens on the ore of the quest, unless the player has picked another one. */
  #askPadMap(): void {
    const family = this.quests.padFamily;
    if (family === null || !this.session.hasPanel(SITE_MAP_FEED)) return;
    this.quarry.family ??= family;
    this.#req({ kind: "site.map" }, { t: "panel_subscribe", d: { feed: SITE_MAP_FEED, params: siteParams("drive", null, family) } });
  }

  /** The site map alone (a pushed `tv.status` asks no ground chart: no act moves it). */
  refreshQuarrySite(): void {
    this.#req(
      { kind: "site.map" },
      {
        t: "panel_subscribe",
        d: {
          feed: SITE_MAP_FEED,
          params: siteParams(this.quarry.mode, this.quarry.rig, this.quarry.family),
        },
      },
    );
  }

  /** The picture module the `unit.looks` answers go to (doc 31 cut UD.3b). */
  #lookModule: PixelModule | null = null;

  /** **Bind the page's picture module** (doc 31 cut UD.3b, D-31-16): the
   * looks it asks for go out as `unit.looks` queries — where the hello's
   * manifest carries the feed — and the answers come back to it. */
  bindPixelModule(m: PixelModule): void {
    if (this.#lookModule === m) return;
    this.#lookModule = m;
    m.askLooksWith((types) => {
      if (!this.session.hasPanel(UNIT_LOOKS_FEED)) return;
      this.#req({ kind: "unit.looks" }, { t: "panel_subscribe", d: { feed: UNIT_LOOKS_FEED, params: { types } } });
    });
  }

  /** Pull a `ground.draft.v1` document from `arena.map` for the Terrain Studio (`D-30-8`). */
  requestGroundDraft(id = "proving_ground"): boolean {
    return this.#req(
      { kind: "arena.map" },
      {
        t: "panel_subscribe",
        d: { feed: ARENA_MAP_FEED, params: { draft: id } },
      },
    );
  }

  /**
   * Stage (and optionally apply) a `ground.draft.v1` JSON document into the live world
   * via `@ground/stage` (`Q-30-5`). Automatically streams multi-chunk buffers when the
   * payload exceeds 6,000 chars so full 256×256 drafts stay under the gateway 8 KiB line cap.
   */
  stageGroundDraft(draftJson: string, apply = true): boolean {
    const compact = draftJson.replace(/\r?\n/g, " ").trim();
    const MAX_CHUNK = 6000;
    if (compact.length <= MAX_CHUNK) {
      const verb = apply ? "@ground/stage/apply" : "@ground/stage";
      const ok = this.#sendLine(`${verb} ${compact}`);
      if (!ok) {
        this.#localNotice("Not connected — ground stage command dropped.");
      }
      return ok;
    }
    if (!this.#sendLine("@ground/stage/begin")) {
      this.#localNotice("Not connected — ground stage command dropped.");
      return false;
    }
    for (let i = 0; i < compact.length; i += MAX_CHUNK) {
      const slice = compact.slice(i, i + MAX_CHUNK);
      if (!this.#sendLine(`@ground/stage/chunk ${slice}`)) {
        this.#localNotice("Connection lost while streaming ground draft chunks.");
        return false;
      }
    }
    const endVerb = apply ? "@ground/stage/end/apply" : "@ground/stage/end";
    return this.#sendLine(endVerb);
  }

  /** Re-subscribe every `.vitals` feed (the rolls screen's board, I6). A
   * lower revision in the answer is ignored by the store. */
  refreshVitals(): void {
    for (const feed of this.session.panels) {
      if (feed.endsWith(".vitals")) {
        this.#req({ kind: "vitals", feed }, { t: "panel_subscribe", d: { feed } });
      }
    }
  }

  /** Send a composing hint (D-I-11); dropped silently when offline. */
  sendComposing(active: boolean): void {
    this.client.send({ t: "composing", d: { active } });
  }

  /** Echo the request identity and choice. Retire it only when the transport
   * accepts the frame; the server still owns the effect. */
  respond(id: number, choice: RespondChoice): boolean {
    this.requests.expireDue();
    const req = this.requests.pending.find((r) => r.id === id);
    if (!req || !this.client.send({ t: "respond", d: { id, epoch: req.epoch, choice } })) {
      return false;
    }
    this.requests.answered(id, choice);
    return true;
  }

  /** Open the palette behind the composer's caret. */
  openPalette(): void {
    this.screens.paletteOpen = true;
    this.paletteQuery(this.composer?.text() ?? "");
  }

  /** Refilter the palette on the box's text (the part after the slash). */
  paletteQuery(text: string): void {
    this.#paletteText = text;
    const q = text.startsWith("/") ? text.slice(1) : text;
    const questItems: PaletteQuestAction[] = [];
    const tracked = this.quests.trackedQuest;
    const liveStowage =
      this.tacsim.ambient?.ownStowage ??
      this.tacsim.ambient?.stowage ??
      (this.tacsim.trade?.hullId ? this.tacsim.trade.stowage : null);

    const questNeedsRigRecovery = (aq: typeof tracked): boolean => {
      if (!aq || !liveStowage) return false;
      return formatQuestHoldReadinessSummary(aq, liveStowage)?.tag === "[RECOVER RIG FIRST]";
    };

    const paletteCurrentPort =
      inferStationPortFromRoomEntry(
        (this.tacsim.view3dOpen ? this.tacsim.physicalLocationKey : null) ??
          this.tacsim.serverStationRoomEntry,
      ) ??
      this.tacsim.ambient?.port ??
      this.tacsim.trade?.hullPort ??
      this.tacsim.trade?.venueId ??
      null;
    const paletteSettledPad = Boolean(this.tacsim.ambient?.settledPad);

    // The palette asks for the voyages that its rows name, and draws them again when the answers come.
    const ports = new Set<string>();
    const atBerth = Boolean(liveStowage) && !this.tacsim.trade?.voyage;
    const askPassage = (dest: { portId: string } | null): Passage => {
      if (atBerth && dest) ports.add(dest.portId);
      return passageFor(this.portFeeds, atBerth && dest ? { to: dest.portId } : null);
    };

    const questReadinessTag = (aq: typeof tracked): string => {
      if (!aq || !liveStowage) return "";
      const hold = formatQuestHoldReadinessSummary(aq, liveStowage);
      if (hold && hold.tag === "[RECOVER RIG FIRST]") {
        return hold.tag;
      }
      if (aq.canFinishNow) return "";
      if (hold && hold.tag === "[ORE HOLD READY]") {
        return hold.tag;
      }
      const dest = resolveQuestPreflightDestination(aq, paletteCurrentPort, paletteSettledPad);
      if (dest) {
        const pf = departureCheck(dest, extractActiveTradeNeed([aq], aq.key), liveStowage, askPassage(dest), this.quests.rigs);
        // Before the answer has come there is nothing to say of her.
        if (pf) return pf.tag === "[UNKNOWN]" ? "" : pf.tag;
      }
      return hold ? hold.tag : "";
    };

    const toneFromTag = (
      tag: string,
      ready?: boolean,
    ): "quest" | "ready" | "warn" | "recover" => {
      if (tag === "[RECOVER RIG FIRST]") return "recover";
      if (/(SHORT|MISSING|NOT READY|NO PASSAGE)\]$/.test(tag) || tag === "[REFIT CHECK]" || tag === "[CLEAR HOLD FIRST]") {
        return "warn";
      }
      if (ready || tag === "[ORE HOLD READY]" || tag === "[READY]" || tag === "[HOLD READY]") {
        return "ready";
      }
      return "quest";
    };

    const stepSuffix = (key: string): string => {
      const idx = (GUIDED_TOUR_KEYS as readonly string[]).indexOf(key);
      return idx >= 0 ? ` [Step ${tourStep(idx + 1)}]` : "";
    };
    const isGuidedQuest = (key: string, category: string): boolean =>
      category.toLowerCase() === "guided" || (GUIDED_TOUR_KEYS as readonly string[]).includes(key);

    // 1. Surface immediate 1-click Complete / Verify actions across ALL active quests (turn-in first),
    // so ready-to-finish secondary quests are never hidden behind whichever quest is currently tracked.
    // Guard Step 4 when mined ore is still unrecovered (0t stowed) -> surface the recover command instead.
    const orderedActives = [...this.quests.active].sort((a, b) => {
      const aRec = questNeedsRigRecovery(a);
      const bRec = questNeedsRigRecovery(b);
      const aFinish = aRec ? 0 : a.canFinishNow ? 0 : a.readyToFinish ? 1 : a.canCheckNow ? 2 : 3;
      const bFinish = bRec ? 0 : b.canFinishNow ? 0 : b.readyToFinish ? 1 : b.canCheckNow ? 2 : 3;
      if (aFinish !== bFinish) return aFinish - bFinish;
      const aTracked = tracked && a.key === tracked.key ? 0 : 1;
      const bTracked = tracked && b.key === tracked.key ? 0 : 1;
      return aTracked - bTracked;
    });
    let pushedRecoverRigCmd = false;
    for (const aq of orderedActives) {
      const sfx = stepSuffix(aq.key);
      if (questNeedsRigRecovery(aq)) {
        // While the rig works there is nothing to order.
        if (!pushedRecoverRigCmd && questPadStep(aq)?.command !== null) {
          pushedRecoverRigCmd = true;
          const m = extractActiveSurfaceMiningStatus([aq], aq.key);
          const oreLabel = (m?.targetOreSlug ?? "carbon_ore").replaceAll("_", " ");
          questItems.push({
            kind: "step",
            key: aq.key,
            command: this.quests.recoverRigCommand,
            title: `Recover Rig First [RECOVER RIG FIRST]${sfx}`,
            detail: `${this.quests.recoverRigCommand} — Stow mined ${oreLabel} in ship hold before turning in`,
            tone: "recover",
          });
        }
      } else if (aq.canFinishNow && aq.finishCmd) {
        questItems.push({
          kind: "step",
          key: aq.key,
          command: aq.finishCmd,
          title: `Complete: ${aq.title}${sfx}`,
          detail: aq.finishCmd,
          ready: true,
          tone: "ready",
        });
      } else if (aq.canCheckNow && aq.checkCmd) {
        questItems.push({
          kind: "step",
          key: aq.key,
          command: aq.checkCmd,
          title: `Verify Step: ${aq.title}${sfx}`,
          detail: aq.checkCmd,
          ready: true,
          tone: "ready",
        });
      }
    }

    const paletteSpaceHullWrecked = isSpaceHullDisabled(this.tacsim.spaceFire);
    const paletteDockingActive = isSpaceDockingActive(
      this.picture.spaceMode,
      this.picture.spaceDockingData,
    );
    const paletteActiveVoyage = Boolean(this.tacsim.trade?.voyage);
    const palettePlanBlocked = paletteSpaceHullWrecked || paletteDockingActive;
    const paletteAshoreBlocked =
      Boolean(this.tacsim.isAboardShip) &&
      (paletteSettledPad || paletteSpaceHullWrecked || paletteDockingActive || paletteActiveVoyage);
    const isBlockedPaletteShipCmd = (rawCmd: string | null | undefined): boolean => {
      if (!rawCmd) return false;
      const c = rawCmd.trim().toLowerCase();
      if (
        palettePlanBlocked &&
        (c.startsWith("+ship/plan") ||
          c.startsWith("+ship/undock") ||
          c.startsWith("+ship/order depart"))
      ) {
        return true;
      }
      if (
        paletteAshoreBlocked &&
        (c === "+ship/leave" || c.startsWith("+ship/leave ") || c.startsWith("+market/"))
      ) {
        return true;
      }
      if (
        this.tacsim.isAboardShip &&
        (paletteSpaceHullWrecked || paletteDockingActive) &&
        (c.startsWith("+tv/bay") || c === "sim" || c.startsWith("sim "))
      ) {
        return true;
      }
      return false;
    };

    if (tracked) {
      let routeCrumb = null;
      let palettePort: string | null =
        this.tacsim.ambient?.port ?? this.tacsim.trade?.hullPort ?? null;
      if (this.tacsim.isAboardShip) {
        if (!paletteSpaceHullWrecked && !paletteDockingActive) {
          const settledPad = Boolean(this.tacsim.ambient?.settledPad);
          const dockedPortId =
            this.tacsim.ambient?.docked && !settledPad
              ? normalizePortVenueTarget(this.tacsim.ambient?.port ?? this.tacsim.trade?.hullPort)
              : null;
          const targetComp = resolveQuestShipTargetCompartment(
            this.quests.active,
            this.quests.trackedKey,
            dockedPortId,
            settledPad,
            null,
            liveStowage,
          );
          const currentComp =
            (this.tacsim.view3dOpen ? this.tacsim.physicalLocationKey : null) ??
            this.tacsim.serverShipCompartment;
          // From the helm only the way out is shown.
          if (targetComp === "airlock" || !this.tacsim.seatedAtBridgeHelm) {
            routeCrumb = computeShipQuestBreadcrumb(this.tacsim.shipTemplate, currentComp, targetComp);
          }
        }
      } else {
        const currentEntry =
          (this.tacsim.view3dOpen ? this.tacsim.physicalLocationKey : null) ??
          this.tacsim.serverStationRoomEntry;
        palettePort = inferStationPortFromRoomEntry(currentEntry) ?? palettePort;
        const here = { entry: currentEntry, id: this.quests.roomId };
        const targetEntry = questRoom(this.quests.active, this.quests.trackedKey, liveStowage, palettePort, here);
        const needsOriginExchange = needsOriginPortProcurement(
          this.quests.active,
          this.quests.trackedKey,
          liveStowage,
        );
        const needsShipExpedition = needsSurfaceExpeditionBoarding(
          this.quests.active,
          this.quests.trackedKey,
          liveStowage,
          palettePort,
        );
        routeCrumb = computeNextQuestExitBreadcrumb(
          this.tacsim.stationPack,
          currentEntry,
          targetEntry,
          needsOriginExchange,
          needsShipExpedition,
        );
      }

      let pushedSuggestedCmd = "";
      let routeCmdLower = "";
      const trackedReadyTag = questReadinessTag(tracked);
      const trackedStepSfx = stepSuffix(tracked.key);
      const tagPrefix = trackedReadyTag ? `${trackedReadyTag} ` : "";
      if (routeCrumb && !isBlockedPaletteShipCmd(routeCrumb.nextExitCommand)) {
        routeCmdLower = routeCrumb.nextExitCommand.trim().toLowerCase();
        const routeBase =
          routeCrumb.nextExitCommand === "+ship/board"
            ? "Board Ship"
            : routeCrumb.nextExitCommand === "+ship/leave"
              ? "Cycle Ashore"
              : routeCrumb.nextExitCommand === "+tv/bay in" || routeCrumb.nextExitCommand === "+tv/bay"
                ? "Enter Vehicle Bay"
                : `Walk → ${routeCrumb.nextRoomName} (${roomsAway(routeCrumb.hops)})`;
        questItems.push({
          kind: "route",
          key: tracked.key,
          command: routeCrumb.nextExitCommand,
          title: `${routeBase}${trackedStepSfx}`,
          detail: `${tagPrefix}${routeCrumb.hops} ${routeCrumb.hops === 1 ? "hop" : "hops"} to ${routeCrumb.targetRoomName} · ${routeCrumb.nextExitCommand}`,
          tone: toneFromTag(trackedReadyTag),
        });
      }
      const suggested = extractQuestSuggestedAction(tracked, liveStowage, palettePort, this.tacsim.trade);
      if (suggested && !isBlockedPaletteShipCmd(suggested.command)) {
        const sugLower = suggested.command.trim().toLowerCase();
        const dupFinish =
          tracked.canFinishNow &&
          !questNeedsRigRecovery(tracked) &&
          tracked.finishCmd.trim().toLowerCase() === sugLower;
        const dupCheck = tracked.canCheckNow && tracked.checkCmd.trim().toLowerCase() === sugLower;
        const dupRecover = pushedRecoverRigCmd && sugLower === this.quests.recoverRigCommand;
        if (sugLower !== routeCmdLower && !dupFinish && !dupCheck && !dupRecover) {
          pushedSuggestedCmd = sugLower;
          questItems.push({
            kind: "step",
            key: tracked.key,
            command: suggested.command,
            title: `Next: ${suggested.label}${trackedStepSfx}`,
            detail: tracked.nextStep
              ? `${tagPrefix}${suggested.command} — ${tracked.nextStep}`
              : `${tagPrefix}${suggested.command}`,
            tone: toneFromTag(trackedReadyTag),
          });
        }
      }

      const mining = extractActiveSurfaceMiningStatus([tracked], tracked.key);
      if (mining) {
        if (!mining.mineDone) {
          if (!mining.onPad) {
            const oreLabel = mining.targetOreSlug.replaceAll("_", " ");
            questItems.push({
              kind: "step",
              key: tracked.key,
              command: "+chart/ground",
              title: `Ground Chart: ${oreLabel} (${mining.recommendedFamily})`,
              detail: "+chart/ground — The landing sites of Ceres",
            });
          }
        } else {
          const miningHold = formatQuestHoldReadinessSummary(tracked, liveStowage);
          if (miningHold?.tag === "[RECOVER RIG FIRST]") {
            if (!pushedRecoverRigCmd && questPadStep(tracked)?.command !== null && pushedSuggestedCmd !== this.quests.recoverRigCommand) {
              pushedRecoverRigCmd = true;
              const oreLabel = mining.targetOreSlug.replaceAll("_", " ");
              questItems.push({
                kind: "step",
                key: tracked.key,
                command: this.quests.recoverRigCommand,
                title: `Recover Rig First [RECOVER RIG FIRST]${trackedStepSfx}`,
                detail: `${this.quests.recoverRigCommand} — Stow mined ${oreLabel} in ship hold before returning to port`,
                tone: "recover",
              });
            }
          } else if (!tracked.canFinishNow && !tracked.turnInHere && !this.quests.settling) {
            let returnDest = extractActiveDestinationPort([tracked], tracked.key);
            if (!returnDest) {
              const turnInRoom =
                tracked.nextRoomEntry ||
                tracked.checkpoints[tracked.checkpoints.length - 1]?.roomEntry ||
                null;
              const slug = inferStationPortFromRoomEntry(turnInRoom);
              if (slug) {
                const label =
                  slug === "ceres"
                    ? "Ceres Freeport"
                    : slug === "stickney"
                      ? "Stickney Yards"
                      : slug;
                returnDest = { questTitle: tracked.title, portId: slug, portLabel: label };
              }
            }
            if (returnDest && !palettePlanBlocked) {
              const planCmd = `+ship/plan ${returnDest.portId}`;
              if (pushedSuggestedCmd !== planCmd.toLowerCase()) {
                const oreBadge = miningHold?.tag === "[ORE HOLD READY]" ? " [ORE HOLD READY]" : "";
                questItems.push({
                  kind: "step",
                  key: tracked.key,
                  command: planCmd,
                  title: `Return → ${returnDest.portLabel}${oreBadge}`,
                  detail: `${planCmd} — Return to ${tracked.turnInName || returnDest.portLabel} with mined ore`,
                  tone: oreBadge ? "ready" : "quest",
                });
              }
            }
          }
        }
      }

      const keys = this.quests.trackable;
      if (keys.length > 1) {
        const idx = Math.max(0, keys.indexOf(tracked.key));
        const nextQuest = this.quests.active.find((item) => item.key === keys[(idx + 1) % keys.length]);
        questItems.push({
          kind: "cycle",
          key: tracked.key,
          title: `Cycle Tracked Quest (${idx + 1}/${keys.length})`,
          detail: `Switch tracker to ${nextQuest?.title ?? "the next step of the tour"}`,
        });
      }
    } else if (this.quests.nextGuidedOffer) {
      const nextGuided = this.quests.nextGuidedOffer;
      let routeCrumb = null;
      const settledPad = Boolean(this.tacsim.ambient?.settledPad);
      const dockedPortId =
        this.tacsim.ambient?.docked && !settledPad
          ? normalizePortVenueTarget(this.tacsim.ambient?.port ?? this.tacsim.trade?.hullPort)
          : null;
      const curPort =
        this.chart.frame?.chart?.vantage.port ||
        this.chart.frame?.chart?.vantage.body ||
        this.tacsim.ambient?.port ||
        this.tacsim.trade?.hullPort ||
        inferStationPortFromRoomEntry(
          (this.tacsim.view3dOpen ? this.tacsim.physicalLocationKey : null) ??
            this.tacsim.serverStationRoomEntry,
        ) ||
        null;
      const nextDest = resolveNextGuidedOfferDestination(nextGuided, curPort);
      const nextPreflight =
        nextDest && liveStowage && !settledPad
          ? departureCheck(nextDest, null, liveStowage, askPassage(nextDest))
          : null;
      const nextRestock =
        nextPreflight && !nextPreflight.stocked && !paletteAshoreBlocked
          ? resolveOriginPortRestockNeed([], null, liveStowage, curPort, nextGuided, nextPreflight.passage)
          : null;
      if (this.tacsim.isAboardShip) {
        if (!paletteSpaceHullWrecked && !paletteDockingActive) {
          const targetComp = resolveQuestShipTargetCompartment(
            this.quests.active,
            this.quests.trackedKey,
            dockedPortId,
            settledPad,
            nextGuided,
            liveStowage,
          );
          const currentComp =
            (this.tacsim.view3dOpen ? this.tacsim.physicalLocationKey : null) ??
            this.tacsim.serverShipCompartment;
          // From the helm only the way out is shown.
          if (targetComp === "airlock" || !this.tacsim.seatedAtBridgeHelm) {
            routeCrumb = computeShipQuestBreadcrumb(this.tacsim.shipTemplate, currentComp, targetComp);
          }
        }
      } else {
        const currentEntry =
          (this.tacsim.view3dOpen ? this.tacsim.physicalLocationKey : null) ??
          this.tacsim.serverStationRoomEntry;
        routeCrumb = computeNextQuestExitBreadcrumb(
          this.tacsim.stationPack,
          currentEntry,
          nextRestock?.roomEntry ?? nextGuided.giverRoomEntry,
          false,
          false,
        );
      }

      if (routeCrumb && !isBlockedPaletteShipCmd(routeCrumb.nextExitCommand)) {
        const routeTitle =
          routeCrumb.nextExitCommand === "+ship/board"
            ? "Board Ship"
            : routeCrumb.nextExitCommand === "+ship/leave"
              ? "Cycle Ashore"
              : routeCrumb.nextExitCommand === "+tv/bay in" || routeCrumb.nextExitCommand === "+tv/bay"
                ? "Enter Vehicle Bay"
                : `Walk → ${routeCrumb.nextRoomName} (${roomsAway(routeCrumb.hops)})`;
        questItems.push({
          kind: "route",
          key: nextGuided.key,
          command: routeCrumb.nextExitCommand,
          title: `${routeTitle} [Step ${tourStep(nextGuided.step)}]`,
          detail: `${routeCrumb.hops} ${routeCrumb.hops === 1 ? "hop" : "hops"} to ${nextRestock ? nextRestock.roomName : nextGuided.giverRoomName} · ${routeCrumb.nextExitCommand}`,
          tone: nextRestock ? "warn" : undefined,
        });
      }
      if (nextDest && !palettePlanBlocked) {
        const restock = nextRestock
          ? this.tacsim.isAboardShip && !settledPad
            ? ` Step ashore (+ship/leave) → ${nextRestock.roomName} ·`
            : ` Restock ${nextRestock.commoditySlug} at ${nextRestock.roomName} ·`
          : "";
        const known = nextPreflight && nextPreflight.tag !== "[UNKNOWN]" ? nextPreflight.tag : "";
        const pfPrefix = `${known}${restock}`.trimStart() + (known || restock ? " " : "");
        questItems.push({
          kind: "step",
          key: nextGuided.key,
          command: `+ship/plan ${nextDest.portId}`,
          title: `Sail → ${nextDest.portLabel} [Step ${tourStep(nextGuided.step)}]`,
          detail: `${pfPrefix}+ship/plan ${nextDest.portId} — ${nextDest.questTitle}`,
          tone: nextPreflight && !nextPreflight.stocked ? "warn" : undefined,
        });
      }

      questItems.push({
        kind: "nextGuided",
        key: nextGuided.key,
        title: `Next Guided (${tourStep(nextGuided.step)}): ${nextGuided.shortLabel}`,
        detail: `Speak with ${nextGuided.giverLabel} (${nextGuided.giverRoomName})`,
      });
    } else if (this.quests.available.length === 0 && this.quests.guidedTourProgress?.allDone) {
      const tour = this.quests.guidedTourProgress;
      questItems.push({
        kind: "step",
        key: "guided_tour_mastery",
        command: "+market/jobs",
        title: `★ Corridor Captain (${tour.completed}/${tour.total}) — Jobs Board`,
        detail: "+market/jobs — Browse corridor freight & mining contracts",
      });
    }

    for (const aq of orderedActives) {
      const rTag = questReadinessTag(aq);
      const needsRec = questNeedsRigRecovery(aq);
      const isReady = (aq.readyToFinish || aq.canFinishNow) && !needsRec;
      const baseDetail = aq.nextStep || `Turn in to ${aq.turnInName}`;
      questItems.push({
        kind: "active",
        key: aq.key,
        title: `${aq.title}${stepSuffix(aq.key)}`,
        detail: rTag ? `${rTag} ${baseDetail}` : baseDetail,
        ready: isReady,
        tone: toneFromTag(rTag, isReady),
      });
    }
    const orderedAvailable = [...this.quests.available].sort((a, b) => {
      const ag = isGuidedQuest(a.key, a.category) ? 0 : 1;
      const bg = isGuidedQuest(b.key, b.category) ? 0 : 1;
      return ag - bg;
    });
    for (const av of orderedAvailable) {
      const sfx = stepSuffix(av.key);
      questItems.push({
        kind: "available",
        key: av.key,
        npcId: av.giverId,
        title: `${av.title}${sfx}`,
        detail: `Offered by ${av.giverName}`,
      });
      if (av.acceptCmd) {
        questItems.push({
          kind: "step",
          key: av.key,
          npcId: av.giverId,
          command: av.acceptCmd,
          title: `Accept: ${av.title}${sfx}`,
          detail: `${av.acceptCmd} — ${av.giverName}`,
          offer: true,
        });
      }
    }

    // Wave 190: Live Commercial, Supply & Corridor Smart Actions (even without an active quest)
    const hasShipHull = Boolean(
      this.tacsim.trade?.hullId ||
        this.tacsim.ambient?.ownHullName ||
        this.tacsim.ambient?.hullName,
    );
    if (liveStowage && hasShipHull) {
      const hasQuestCmd = (c: string): boolean =>
        questItems.some((item) => item.command?.trim().toLowerCase() === c.toLowerCase());
      // Without a bulletin the payouts below are at reference prices, and no bid was read.
      const bulletins = this.tacsim.trade?.marketBulletins;
      const bidsRead = Object.keys(bulletins?.byGood ?? {}).length > 0;
      if (isAwayOrCleared(this.tacsim.trade)) {
        const bound = passageOf(this.tacsim.trade)?.destination ?? "";
        const haulPay = bound ? estimateDestinationCargoPayout(bound, liveStowage, bulletins) : null;
        const haulPart = haulPay
          ? `Hauling ${haulPay.itemSummary} (~${Math.round(haulPay.estGrossMinor / 100)}cr) · `
          : "";
        questItems.push({
          kind: "step",
          key: "corridor.voyage",
          command: "+ship/orders",
          title: voyageLine(this.tacsim.trade, Date.now()),
          detail: `${haulPart}+ship/orders`,
          tone: "quest",
          keywords: `voyage transit eta orders cargo ${bound}`,
        });
      } else if (!paletteSettledPad) {
        const curPortRaw = (
          this.tacsim.isAboardShip
            ? this.tacsim.ambient?.port ||
              this.tacsim.trade?.hullPort ||
              this.tacsim.trade?.venueId ||
              paletteCurrentPort ||
              ""
            : paletteCurrentPort ||
              this.tacsim.trade?.venueId ||
              this.tacsim.trade?.hullPort ||
              ""
        )
          .trim()
          .toLowerCase();
        const curPort =
          curPortRaw.includes("stickney") || curPortRaw === "phobos"
            ? "stickney"
            : curPortRaw.includes("ceres") || curPortRaw.includes("freeport")
              ? "ceres"
              : curPortRaw;
        const localPay = curPort ? estimateDestinationCargoPayout(curPort, liveStowage, bulletins) : null;
        if (localPay && localPay.estGrossMinor > 0) {
          const cr = Math.round(localPay.estGrossMinor / 100);
          if (this.tacsim.isAboardShip) {
            if (!paletteAshoreBlocked && !hasQuestCmd("+ship/leave")) {
              questItems.push({
                kind: "step",
                key: "corridor.sell_ashore",
                command: "+ship/leave",
                title: `Step Ashore — Sell ~${cr}cr`,
                detail: `${localPay.itemSummary} at ${localPay.destLabel} Exchange (+ship/leave)`,
                ready: true,
                tone: "ready",
                keywords: `sell cargo payday ashore exchange ${localPay.destLabel} ${localPay.itemSummary}`,
              });
            }
          } else {
            questItems.push({
              kind: "step",
              key: "corridor.sell_local",
              modal: "trade",
              title: `Sell Cargo (~${cr}cr) at Exchange`,
              detail: bidsRead
                ? `${localPay.itemSummary} — Funded bids in the daily bulletin at ${localPay.destLabel} Exchange`
                : `${localPay.itemSummary} — Reference prices at ${localPay.destLabel} Exchange, no bid was read`,
              ready: true,
              tone: "ready",
              keywords: `sell cargo payday exchange market ${localPay.destLabel} ${localPay.itemSummary}`,
            });
          }
        }

        const destCode = nextPort(destinationsOf(this.portFeeds), this.tacsim.selectedDestination);
        if (destCode) {
          const passage = askPassage({ portId: destCode });
          const destLabel = passage.toName || portRef(destCode)?.name || destCode;
          const eta = passage.time ? ` (${passage.time})` : "";
          const short = [
            ...(passage.tankShortT ? [`+${passage.tankShortT} t fuel`] : []),
            ...(passage.storesShortDays ? [`+${passage.storesShortDays} days of provisions`] : []),
          ].join(", ");
          if (short) {
            const detail = `${passage.supplies} for ${destLabel}${eta}`;
            const keywords = `fuel refuel stores provisions resupply supply exchange market ashore ${destLabel}`;
            if (!this.tacsim.isAboardShip) {
              questItems.push({
                kind: "step",
                key: "corridor.resupply_exchange",
                modal: "trade",
                title: `Top Up Supplies (${short}) at Exchange`,
                detail,
                tone: "warn",
                keywords,
              });
            } else if (!paletteAshoreBlocked && !hasQuestCmd("+ship/leave")) {
              questItems.push({
                kind: "step",
                key: "corridor.resupply_ashore",
                command: "+ship/leave",
                title: `Step Ashore — Resupply (${short})`,
                detail: `${detail} · +ship/leave`,
                tone: "warn",
                keywords,
              });
            }
          } else if (!palettePlanBlocked && !hasQuestCmd(`+ship/plan ${destCode}`)) {
            const destPay = estimateDestinationCargoPayout(destCode, liveStowage, bulletins);
            const payPart = destPay ? ` · Cargo ~${Math.round(destPay.estGrossMinor / 100)}cr (${destPay.itemSummary})` : "";
            questItems.push({
              kind: "step",
              key: `corridor.sail.${destCode}`,
              command: `+ship/plan ${destCode}`,
              title: `Sail → ${destLabel}${eta}`,
              detail: [passage.tag, passage.supplies].filter(Boolean).join(" ") + `${payPart} · +ship/plan ${destCode}`,
              keywords: `sail plan depart corridor route eta ${destCode} ${destLabel}`,
            });
          }
        }
      }
    }

    let combatItems: PaletteCombatAction[] = [];
    const groundFrame = this.cockpit.frame;
    if (groundFrame !== null) {
      const wrecked = Boolean(groundFrame.wreck);
      const immobile = Boolean(groundFrame.immobile);
      const unarmedHull = groundFrame.armed === false;
      const allWeaponsDry =
        groundFrame.weapons.length > 0 &&
        groundFrame.weapons.every((w) => w.rounds_max > 0 && w.rounds <= 0);
      if (!wrecked) {
        const pwrLow = (groundFrame.power ?? "").trim().toLowerCase();
        const powerNotOnline = pwrLow === "off" || pwrLow === "offline" || pwrLow === "starting";
        if (pwrLow === "off" || pwrLow === "offline") {
          combatItems.push({
            command: "startup",
            label: "Power Up Reactor",
            detail: "startup",
            keywords: "arena power cold reactor startup online",
          });
        }
        const lockedGroundContact = groundFrame.lock_designator
          ? groundFrame.contacts.find(
              (c) => c.designator.toLowerCase() === groundFrame.lock_designator!.toLowerCase(),
            ) ?? null
          : null;
        const lockedGroundNonFireable =
          lockedGroundContact !== null &&
          (lockedGroundContact.reads_dead === true ||
            isFriendlyGroundContact(lockedGroundContact));
        for (const ct of groundFrame.contacts) {
          if (isFriendlyGroundContact(ct) || isNeutralGroundContact(ct) || ct.reads_dead || !ct.designator) continue;
          combatItems.push({
            command: `lock ${ct.designator}`,
            label: `Lock ${ct.designator}`,
            detail: `${ct.class} · ${Math.round(ct.range_m)}m`,
            keywords: `arena combat target lock ${ct.designator} ${ct.class}`,
          });
          combatItems.push({
            command: `scan ${ct.designator}`,
            label: `Scan ${ct.designator}`,
            detail: `Inspect ${ct.class} hull damage`,
            keywords: `arena combat scan inspect ${ct.designator} ${ct.class}`,
          });
        }
        if (!unarmedHull && !allWeaponsDry && !lockedGroundNonFireable && !powerNotOnline) {
          combatItems.push(
            {
              command: "fire",
              label: "Fire Main Weapon",
              detail: "fire",
              keywords: "arena combat fire gun cannon shoot",
            },
            {
              command: "fire all",
              label: "Volley All Weapons",
              detail: "fire all",
              keywords: "arena combat volley salvo shoot",
            },
          );
        }
        if (!unarmedHull && !allWeaponsDry && !powerNotOnline) {
          combatItems.push({
            command: groundFrame.weapons_free ? "fire hold" : "fire free",
            label: groundFrame.weapons_free ? "Set Weapons Hold" : "Set Weapons Free",
            detail: groundFrame.weapons_free ? "fire hold" : "fire free",
            keywords: "arena combat weapons hold free gate",
          });
        }
        combatItems.push({
          command: "scan",
          label: "Active Sensor Sweep",
          detail: "scan",
          keywords: "arena combat radar ping scan",
        });
        if (!immobile && !powerNotOnline) {
          combatItems.push({
            command: "speed 0",
            label: "All Stop",
            detail: "speed 0",
            keywords: "arena helm halt brake stop",
          });
        }
        const arenaSpots = this.cockpit.map?.spots ?? [];
        const squadOrderPrefix =
          groundFrame.detachment?.all_order_prefill && groundFrame.detachment.all_order_prefill.trim().length > 0
            ? groundFrame.detachment.all_order_prefill
            : "order all ";
        for (const sp of arenaSpots) {
          if (!sp.letter) continue;
          if (!immobile && !powerNotOnline) {
            combatItems.push({
              command: `drive ${sp.letter}`,
              label: `Drive to [${sp.letter}] ${sp.name}`,
              detail: `drive ${sp.letter}`,
              keywords: `arena drive waypoint autopilot spot ${sp.letter} ${sp.name}`,
            });
          }
          combatItems.push({
            command: `${squadOrderPrefix}advance ${sp.letter}`,
            label: `Squad Advance [${sp.letter}] ${sp.name}`,
            detail: `${squadOrderPrefix}advance ${sp.letter}`,
            keywords: `arena squad order advance keyspot ${sp.letter} ${sp.name}`,
          });
        }
        const mindIsRom =
          groundFrame.mind != null &&
          (groundFrame.mind.off === true || (groundFrame.mind.class ?? "").trim() === "0");
        const mindSwitchCooling = isMindSwitchCoolingDown(groundFrame.mind, groundFrame.t_ms);
        if (groundFrame.mind?.profiles && !mindIsRom && !mindSwitchCooling) {
          for (let pi = 0; pi < groundFrame.mind.profiles.length; pi++) {
            if (pi === groundFrame.mind.active) continue;
            const prof = groundFrame.mind.profiles[pi];
            if (!prof) continue;
            combatItems.push({
              command: `MIND PROFILE ${prof}`,
              label: `Switch Mind Profile: ${prof}`,
              detail: `MIND PROFILE ${prof}`,
              keywords: `arena mind profile doctrine preset ${prof}`,
            });
          }
        }
        const currentPosture = (groundFrame.posture ?? "").toLowerCase();
        for (const pw of ["return", "guard", "hold"] as const) {
          if (currentPosture === pw) continue;
          const cap = pw.charAt(0).toUpperCase() + pw.slice(1);
          combatItems.push({
            command: `MIND POSTURE ${pw}`,
            label: `Set Hull Posture: ${cap}`,
            detail: `MIND POSTURE ${pw}`,
            keywords: `arena mind posture roe ${pw}`,
          });
        }
        const supportTarget =
          lockedGroundContact !== null &&
          !lockedGroundContact.reads_dead &&
          isFriendlyGroundContact(lockedGroundContact)
            ? lockedGroundContact.designator
            : groundFrame.callsign;
        combatItems.push(
          {
            command: `${squadOrderPrefix}engage`,
            label: "Squad Engage All",
            detail: `${squadOrderPrefix}engage`,
            keywords: "arena squad attack engage all",
          },
          {
            command: `${squadOrderPrefix}hold`,
            label: "Squad Hold Position",
            detail: `${squadOrderPrefix}hold`,
            keywords: "arena squad defend hold position",
          },
          {
            command: `${squadOrderPrefix}withdraw`,
            label: "Squad Withdraw",
            detail: `${squadOrderPrefix}withdraw`,
            keywords: "arena squad retreat withdraw fall back",
          },
          ...(supportTarget
            ? [
                {
                  command: `${squadOrderPrefix}support ${supportTarget}`,
                  label: `Squad Support (${supportTarget})`,
                  detail: `${squadOrderPrefix}support ${supportTarget}`,
                  keywords: `arena squad escort support protect ${supportTarget}`,
                },
              ]
            : []),
          {
            command: `${squadOrderPrefix}release`,
            label: "Squad Release Orders",
            detail: `${squadOrderPrefix}release`,
            keywords: "arena squad release clear orders",
          },
        );
        const lockRule = Array.isArray(groundFrame.rules)
          ? groundFrame.rules.find((r) => r.action === "lock") ?? null
          : null;
        if (lockRule === null) {
          combatItems.push({
            command: "LOCK nearest WHEN nolock",
            label: "Arm Auto-Lock Nearest",
            detail: "LOCK nearest WHEN nolock",
            keywords: "arena auto lock standing rule nearest",
          });
        } else {
          combatItems.push({
            command: `MIND RULE ${lockRule.slot} OFF`,
            label: "Disarm Auto-Lock Nearest",
            detail: `MIND RULE ${lockRule.slot} OFF`,
            keywords: "arena auto lock standing rule disarm off",
          });
        }
        if (groundFrame.detachment?.my_order) {
          const resp = (groundFrame.detachment.my_order.response ?? "").trim().toLowerCase();
          if (resp !== "wilco" && groundFrame.detachment.wilco_command) {
            combatItems.push({
              command: groundFrame.detachment.wilco_command,
              label: `Acknowledge Order (Wilco): ${groundFrame.detachment.my_order.objective}`,
              detail: groundFrame.detachment.wilco_command,
              keywords: "arena detachment order wilco acknowledge confirm",
            });
          }
          if (resp !== "negative" && groundFrame.detachment.negative_command) {
            combatItems.push({
              command: groundFrame.detachment.negative_command,
              label: `Decline Order (Negative): ${groundFrame.detachment.my_order.objective}`,
              detail: groundFrame.detachment.negative_command,
              keywords: "arena detachment order negative decline refuse",
            });
          }
        }
        if (groundFrame.ecm === "on" || groundFrame.ecm === "off") {
          const nextEcm = groundFrame.ecm === "on" ? "off" : "on";
          combatItems.push({
            command: `EMCON ${nextEcm}`,
            label: groundFrame.ecm === "on" ? "Silence EMCON Jammer" : "Activate EMCON Jammer",
            detail: `EMCON ${nextEcm}`,
            keywords: "arena emcon ecm radar jammer stealth",
          });
        }
      }
      combatItems.push({
        command: "exit",
        label: "Exit Simulator Pod",
        detail: "exit",
        keywords: "arena leave exit pod",
      });
    } else if (isSpaceDockingActive(this.picture.spaceMode, this.picture.spaceDockingData)) {
      const dockHud = evaluateDockingTelemetry(this.picture.spaceDockingData);
      combatItems.push({
        command: "+helm/dock DOCK CLOSURE REVERSE",
        label: dockHud?.closureDanger ? "Emergency Closure Brake (F)" : "Docking Closure Brake (F)",
        detail: dockHud?.closureDanger
          ? `Over-speed (${dockHud.vzMmps} mm/s) — +helm/dock DOCK CLOSURE REVERSE`
          : "+helm/dock DOCK CLOSURE REVERSE",
        keywords: "dock docking brake emergency overspeed closure reverse slow",
      });
      combatItems.push({
        command: "+helm/dock DOCK DAMPENERS TOGGLE",
        label: "Toggle Docking Dampeners (X)",
        detail: dockHud
          ? dockHud.dampenersOn
            ? "Currently Coupled · +helm/dock DOCK DAMPENERS TOGGLE"
            : "Currently Free · +helm/dock DOCK DAMPENERS TOGGLE"
          : "+helm/dock DOCK DAMPENERS TOGGLE",
        keywords: "dock docking dampeners rcs stabilize",
      });
      combatItems.push({
        command: "+helm/dock abort",
        label: "Abort 6-DOF Docking",
        detail: "+helm/dock abort",
        keywords: "dock docking abort cancel exit",
      });
    } else if (
      this.tacsim.seatedAtBridgeHelm &&
      !this.tacsim.ambient.docked &&
      !this.tacsim.ambient.settledPad
    ) {
      const sf = this.tacsim.spaceFire;
      const push = (command: string, label: string, keywords: string, detail = command) =>
        combatItems.push({ command, label, detail, keywords });
      const holo = extractOrbitalHolotankSummary(this.picture.spaceHolotankData);
      for (const ct of holo.contacts.slice(0, 10)) {
        const tag = ct.isRock
          ? "asteroid"
          : ct.isDerelict
            ? "derelict"
            : ct.isHostile
              ? "hostile"
              : ct.isFriendly
                ? "ally"
                : "ship";
        const detail = ct.rangeKm !== null ? `${ct.rangeKm} km · ${tag}` : tag;
        if (ct.isRock) {
          push(`+helm/approach ${ct.id}`, `Approach ${ct.label}`, `space rock mining approach ${ct.id} ${ct.label}`, detail);
        } else {
          push(`+tac/lock ${ct.id}`, `Lock ${ct.label}`, `space combat target lock ${tag} ${ct.id} ${ct.label}`, detail);
        }
      }
      const lockId = sf.lock?.id ?? sf.lockId ?? null;
      if (lockId) {
        const lockLabel = sf.lock?.label ?? lockId;
        push("+tac/lock off", `Clear Target Lock (${lockLabel})`, `space combat target lock clear unlock off ${lockLabel} ${lockId}`);
        const alpha = evaluateSpaceAlphaStrike(sf.mounts, lockId, 1);
        if (alpha.commands.length >= 2) {
          const damage = alpha.totalDamage > 0 ? ` · ${alpha.totalDamage} dmg` : "";
          combatItems.push({
            command: alpha.commands[0]!,
            commands: alpha.commands,
            label: `Alpha Strike (${lockLabel} · ${alpha.readyOffensiveCount} wpn${damage})`,
            detail: alpha.commands.join(" + "),
            keywords: `space weapons alpha strike volley salvo all fire ${lockLabel}`,
          });
        }
        push(`+tac/beam ${lockId}`, `Fire Lasers (${lockLabel})`, `space weapons beam laser fire ${lockLabel}`);
        push(`+tac/railgun ${lockId}`, `Fire Spinal Railgun (${lockLabel})`, `space weapons railgun spinal slug ${lockLabel}`);
        push(`+tac/torp ${lockId}`, `Launch Torpedo Salvo (${lockLabel})`, `space weapons torpedo salvo launch ${lockLabel}`);
        push(`+tac/hail ${lockId}`, `Hail ${lockLabel}`, `space comms hail friendly ally radio ${lockLabel}`);
        push(`+helm/approach ${lockId}`, `Approach Lock (${lockLabel})`, `space helm approach ${lockLabel}`);
        push(`+helm/dock ${lockId}`, `Dock with ${lockLabel}`, `space helm dock capture ${lockLabel}`);
        // The tow row is about the derelict in the collar, and the line takes no other.
        if (this.tacsim.spaceClampedDerelict === lockId) {
          push(buildSalvageTowCommand(lockId), `Attach Salvage Tow (${lockLabel})`, `space salvage tow grapple derelict ${lockLabel}`);
        }
      }
      push(
        buildSalvageTowCommand(null, true),
        `Release Salvage Tow${this.tacsim.spaceTowTarget ? ` (${this.tacsim.spaceTowTarget})` : ""}`,
        "space salvage tow release off",
      );
      const proCmd = buildProgradeSlewCommand(sf, false);
      if (proCmd) push(proCmd, "Align Prograde (O)", "space helm prograde align attitude slew");
      const retroCmd = buildProgradeSlewCommand(sf, true);
      if (retroCmd) push(retroCmd, "Flip Retrograde (B)", "space helm retrograde flip brake attitude slew");
      push("+helm/decouple", "Decouple Inertial Flight (U)", "space helm decouple newtonian drift");
      push("+tac/scan", "Tactical Sensor Scan", "space scan radar contacts");
      if (sf.mounts.length === 0 || sf.mounts.some((m) => m.family === "laser")) {
        push("+tac/pdc offense", "Laser Offense Mode", "space pdc laser offense attack fire mode");
      }
      push("+tac/pdc auto", "Point Defense Auto", "space pdc auto defense");
      push("+tac/pdc manual", "Point Defense Manual", "space pdc manual defense control");
      push("+tac/pdc point", "All Lasers Point Defense", "space pdc point defense intercept");
      const nextEmcon = nextSpaceEmconPosture(sf.emcon);
      push(`+helm/emcon ${nextEmcon}`, `Cycle Emcon (${nextEmcon})`, `space emcon stealth radar ${nextEmcon}`);
      push("+helm/resume", "Go on with the voyage", "space helm resume go on voyage wait approach derelict");
      if ((sf.thrustPermille ?? 0) > 0 || this.tacsim.spaceLockGuided || this.tacsim.spaceApproachFlies) {
        push("+helm/thrust 0", "Cut Torch Thrust (0%)", "space helm cut thrust stop brake");
      }
      const curBridgeSeat = (this.tacsim.spaceBridgeSeat ?? "").trim().toLowerCase();
      const seatChoices: ReadonlyArray<{ token: string; title: string }> = [
        { token: "command", title: "Command" },
        { token: "helm", title: "Helm" },
        { token: "tactical", title: "Tactical" },
        { token: "ew", title: "EW / Sensors" },
        { token: "engineering", title: "Engineering" },
        { token: "flight_ops", title: "Flight Ops" },
      ];
      for (const seat of seatChoices) {
        if (seat.token === curBridgeSeat) continue;
        push(
          `+helm/station ${seat.token}`,
          `Claim Bridge Station (${seat.title})`,
          `space bridge station seat claim ${seat.token} ${seat.title.toLowerCase()}`,
        );
      }
      push("+helm/station off", "Vacate Bridge Station", `space bridge station seat vacate leave off ${curBridgeSeat}`);
    }
    // The palette lists the orders of the bridge that are on (Q-53-1).
    combatItems = combatItems.filter((item) => {
      const orders = (item.commands ?? [item.command]).filter((line) => /^\+(helm|tac)\//.test(line));
      return orders.every((line) => !this.tacsim.spaceOrder(line).disabled);
    });

    const replayItems: PaletteReplayAction[] = [];
    if (groundFrame === null && this.replay.live && this.replay.observer !== null) {
      for (let i = 0; i < this.replay.observer.units.length; i++) {
        const unit = this.replay.observer.units[i]!;
        replayItems.push({
          kind: "follow",
          rosterIndex: i,
          label: `Follow Unit ${unit.callsign}`,
          detail: `Focus live observer on ${unit.callsign} (${unit.team})`,
          keywords: `observer watch replay camera follow ${unit.callsign} follow unit ${unit.callsign} ${unit.team}`,
        });
      }
      combatItems.push({
        command: "@arena/watch off",
        label: "Stop Live Match Watch",
        detail: "@arena/watch off",
        keywords: "observer watch stop leave exit",
      });
    } else if (groundFrame === null && this.replay.doc !== null && !this.replay.live) {
      for (let i = 0; i < this.replay.doc.roster.length; i++) {
        const unit = this.replay.doc.roster[i]!;
        replayItems.push({
          kind: "follow",
          rosterIndex: i,
          label: `Follow Unit ${unit.callsign}`,
          detail: `Focus replay camera on ${unit.callsign} (${unit.team})`,
          keywords: `replay camera follow ${unit.callsign} follow unit ${unit.callsign} ${unit.team}`,
        });
      }
      const replayEndMs = this.replay.doc.end_ms;
      const hasReplayHighlights =
        this.replay.doc.shots.length > 0 || this.replay.doc.destroyed.length > 0;
      const hasReplayWrecks = this.replay.doc.destroyed.length > 0;
      if (replayEndMs > 0) {
        replayItems.push(
          {
            kind: "togglePlay",
            label: this.replay.playing ? "Pause Replay [Space]" : "Play Replay [Space]",
            detail: "Toggle replay playback",
            keywords: "replay play pause toggle space",
          },
          {
            kind: "restart",
            label: "Restart Replay (0:00) [R]",
            detail: "Rewind replay cursor to start",
            keywords: "replay restart rewind beginning",
          },
        );
      }
      if (replayEndMs > 0 && hasReplayHighlights) {
        replayItems.push(
          {
            kind: "nextHit",
            label: "Next Combat Highlight []]",
            detail: "Jump to next hit or wreck",
            keywords: "replay highlight shot hit next",
          },
          {
            kind: "prevHit",
            label: "Previous Combat Highlight [[]",
            detail: "Jump to previous hit or wreck",
            keywords: "replay highlight shot hit previous",
          },
        );
      }
      if (replayEndMs > 0 && hasReplayWrecks) {
        replayItems.push(
          {
            kind: "nextWreck",
            label: "Next Wreck [w]",
            detail: "Jump to next destroyed unit",
            keywords: "replay wreck kill destroyed next",
          },
          {
            kind: "prevWreck",
            label: "Previous Wreck [W]",
            detail: "Jump to previous destroyed unit",
            keywords: "replay wreck kill destroyed previous",
          },
        );
      }
    }

    this.paletteEntries = paletteEntries(q, {
      commands: this.commands.entries,
      aliases: this.channels.list.map((c) => c.alias).filter((a) => a.length > 0),
      exits: this.roomView?.exits.map((e) => e.name) ?? [],
      quests: questItems,
      combat: combatItems,
      replay: replayItems,
    });
    this.paletteSelected = 0;
    this.palettePorts = [...ports].sort().join(" ");
  }

  /** What the open palette asks for: the ports that she can clear for, and the voyages that its rows name. */
  showPalettePassages(): () => void {
    const closes = [this.portFeeds.show(...passageShown()), showPassages(this.portFeeds, this.palettePorts.split(" "))];
    return () => closes.forEach((close) => close());
  }

  /** The same text again, with the answers that have come since. The highlight stays where it is. */
  refreshPalette(): void {
    const selected = this.paletteSelected;
    this.paletteQuery(this.#paletteText);
    this.paletteSelected = Math.min(selected, Math.max(0, this.paletteEntries.length - 1));
  }

  paletteMove(delta: number): void {
    const n = this.paletteEntries.length;
    if (n === 0) {
      return;
    }
    this.paletteSelected = Math.max(0, Math.min(n - 1, this.paletteSelected + delta));
  }

  /** Put the highlighted entry in the box (Enter), or run it (Ctrl+Enter);
   * a client-local command keeps its slash and always goes to the box. */
  palettePick(run = false): void {
    const entry = this.paletteEntries[this.paletteSelected];
    this.screens.paletteOpen = false;
    if (!entry) {
      return;
    }
    if (entry.replayAction) {
      switch (entry.replayAction.kind) {
        case "follow":
          if (typeof entry.replayAction.rosterIndex === "number") {
            this.replay.focus = entry.replayAction.rosterIndex;
          }
          break;
        case "togglePlay":
          if (this.replay.endMs > 0) {
            this.replay.playing = !this.replay.playing;
          }
          break;
        case "restart":
          this.replay.seek(0);
          break;
        case "nextHit":
          this.replay.stepHighlight(1);
          break;
        case "prevHit":
          this.replay.stepHighlight(-1);
          break;
        case "nextWreck":
          this.replay.stepWreck(1);
          break;
        case "prevWreck":
          this.replay.stepWreck(-1);
          break;
      }
      return;
    }
    if (entry.questAction) {
      if (entry.questAction.modal) {
        // The palette names no shop.
        this.tacsim.wantsShop = null;
        this.tacsim.activeModal = entry.questAction.modal;
        return;
      }
      if (entry.questAction.kind === "cycle") {
        this.quests.cycleTracked();
        return;
      }
      if (entry.questAction.kind === "nextGuided") {
        this.quests.openLog("active");
        return;
      }
      if (entry.questAction.kind === "route" || entry.questAction.kind === "step") {
        const cmd = entry.questAction.command?.trim() ?? "";
        if (!cmd) {
          return;
        }
        if (run) {
          this.composer?.setText("");
          this.press(cmd);
          return;
        }
        this.composer?.focus(cmd);
        return;
      }
      if (entry.questAction.kind === "available" && entry.questAction.npcId) {
        this.quests.openNpcDialog(entry.questAction.npcId);
      } else {
        this.quests.openQuestDialog(entry.questAction.key);
      }
      return;
    }
    if (entry.detail === "exit") {
      const safe = entry.insert.startsWith("goto ")
        ? exitCommand(entry.insert.slice(5))
        : exitCommand(entry.insert);
      if (safe === null) {
        return;
      }
      if (run) {
        this.composer?.setText("");
        this.submit(safe);
        return;
      }
      this.composer?.focus(safe);
      return;
    }
    if (run && !entry.local) {
      this.composer?.setText("");
      const held = /^fire( all)?$/.test(entry.insert) ? this.cockpit.fireHeldBack() : null;
      if (held !== null) {
        this.#localNotice(held);
        return;
      }
      if (entry.combatCommands && entry.combatCommands.length > 0) {
        for (const cmd of entry.combatCommands) {
          this.press(cmd);
        }
        return;
      }
      this.press(entry.insert);
      return;
    }
    this.composer?.focus(entry.insert);
  }

  /**
   * `?` on the highlighted palette row: ask for that command's help page
   * (I4-C23). The palette closes and the answer lands in scrollback.
   *
   * `help <verb>` reads state and nothing else, so this is a bare key
   * sending a read-only verb exactly as D-I-18 allows — `help` is already on
   * `RUN_ALLOWLIST`. A client-local row has no server help page (`/help` is
   * its card), so it gets that instead.
   */
  paletteHelp(): void {
    const entry = this.paletteEntries[this.paletteSelected];
    this.screens.paletteOpen = false;
    if (!entry) {
      return;
    }
    if (entry.local) {
      this.submit("/help");
      return;
    }
    if (entry.detail === "exit") {
      this.submit("help goto");
      return;
    }
    const verb = entry.insert.trim().split(/\s+/)[0] ?? "";
    if (verb.length > 0) {
      this.submit(`help ${verb}`);
    }
  }

  // -- input --------------------------------------------------------------

  /** An order from the picture's keys (doc 21 cuts G.3c, G.12c): the
   * `HEADING` of a turn, and the `SPEED`, `FIRE` and `LOCK` lines of §7.3's
   * keys, each sent as a typed one, without the echo. */
  helm(line: string): void {
    if (!this.#sendLine(line)) {
      this.#localNotice("Not connected — command dropped.");
    }
  }

  /** Whether an order of the bridge is on. When it is off it says why, in the server's words (Q-53-1). */
  mayOrder(line: string): boolean {
    const gate = this.tacsim.spaceOrder(line);
    if (gate.disabled) this.toast(gate.reason ?? "You cannot do this now.");
    return !gate.disabled;
  }

  /** What waits for its second press and has no words of its own: `Game.svelte` shows it over every window. */
  readonly twice = new SecondPress();

  /**
   * **Sends the line of a button, a chip, a card or a row of the palette.** One that spends or ends something, by the
   * server's list, goes out on a second press (Q-53-7). A desk that has asked already with its own figures is not asked
   * again. A line that the player typed goes to `submit`. A button that knows more than the list gives its own
   * `names`, and then it always asks.
   */
  press(line: string, names = actOf(line)?.says): void {
    const asked = actOf(line) !== null && mayGo(line);
    if (names !== undefined && !asked && !(this.twice.press(line, names) && mayGo(line))) return;
    this.quests.chainTurnIn(line);
    for (const step of this.tacsim.wayOut(line)) this.submit(step);
  }

  /** The offer near the chat that was pressed last. */
  #pressedOffer: OfferButton | null = null;

  /** Takes up an offer near the chat. One that costs money names it and asks again. */
  takeOffer(offer: OfferButton): void {
    // The line would be the answer to a hidden prompt.
    if (this.session.masked) return this.#localNotice("Answer the prompt first. The offer stays.");
    this.#pressedOffer = offer;
    this.press(offer.command, offer.twice ? offer.names : undefined);
  }

  /** The first press of an offer is over with the offer, and when it has other terms: the command can be the same. */
  #dropEndedOffer(): void {
    const offer = this.#pressedOffer;
    if (offer && this.twice.armed(offer.command, offer.names) && !this.offers.has(offer)) this.twice.disarm();
  }

  /** Submit a line from the main input. Handles client-local /commands. */
  submit(line: string): void {
    const trimmed = line.trim();
    if (trimmed.length === 0) {
      return;
    }
    if (trimmed.startsWith("/")) {
      this.#localCommand(trimmed);
      return;
    }
    this.tacsim.recordOutboundCommand(trimmed);
    if (!this.session.masked) {
      this.scrollback.pushText("ev-echo", `> ${line}`);
    }
    if (!this.#sendLine(line)) {
      this.#localNotice("Not connected — command dropped.");
      return;
    }
  }

  /**
   * A client-local line about the connection itself: the scrollback's, and
   * while seated the cockpit's notices ring's too. On screen 0 the ring is the
   * only reply surface (16b cut B.1) — the scrollback is not mounted there — so
   * a pilot whose socket is cooling off, or whose typed order was dropped, is
   * told so where they are looking. `pushReply` does nothing unless seated.
   */
  #localNotice(text: string): void {
    this.scrollback.pushText("ev-sys ev-local", text);
    this.cockpit.pushReply(text);
  }

  #clearMinds(): void {
    // 17g cut C3c: BEFORE the RPC clear, so the market's pending request is forgotten (its
    // `LOST` sentence left behind) and the rejection that clear delivers is ignored.
    this.market.reset();
    this.#mindRpc?.clear();
    this.#legalActionRpc?.clear();
    this.actionRequests.clear();
    this.minds.clear();
    this.mindTrace = null;
    this.mindReadoutOpen = false;
  }

  refreshMindTrace(): void {
    this.#req({ kind: "arena.mind" }, { t: "panel_subscribe", d: { feed: "arena.mind" } });
  }

  refreshQuests(): void {
    if (!this.session.hasPanel(QUESTS_FEED)) {
      return;
    }
    this.#req({ kind: "tacsim.quests" }, { t: "panel_subscribe", d: { feed: QUESTS_FEED } });
  }

  #localCommand(cmd: string): void {
    const [name, ...rest] = cmd.slice(1).split(/\s+/);
    const arg = rest.join(" ");
    switch ((name ?? "").toLowerCase()) {
      case "clear":
        this.scrollback.clear();
        return;
      case "minds":
        void this.minds.show();
        return;
      case "quests":
        this.refreshQuests();
        this.quests.openLog();
        return;
      case "history":
        // The same verb the TUI and line mode have had since I12 (LB-20).
        // Below a `/clear` floor, or once the server's ring is exhausted,
        // there is nothing to ask for — say so rather than doing nothing
        // visible, which reads as a broken command.
        if (this.scrollback.moreBacklog) {
          this.loadOlderNarrative();
        } else {
          this.scrollback.pushText(
            "ev-sys ev-local",
            this.scrollback.backlogEvicted
              ? "Older history has rolled off the server's buffer."
              : "No older history in this view.",
          );
        }
        return;
      case "theme": {
        const choice =
          arg === "dark" || arg === "light" || arg === "system"
            ? arg
            : toggledTheme(this.theme, systemPrefersLight());
        this.setTheme(choice);
        this.scrollback.pushText("ev-sys ev-local", `Theme: ${choice}.`);
        return;
      }
      case "help":
        for (const l of HELP_LINES) {
          this.scrollback.pushText("ev-sys ev-local", l);
        }
        return;
      default:
        this.scrollback.pushText(
          "ev-sys ev-local",
          `Unknown client command ${cmd.split(/\s/)[0]} — /help lists them. ` +
            "(Game commands never start with /.)",
        );
    }
  }

  setTheme(choice: ThemeChoice): void {
    this.theme = choice;
    applyTheme(choice);
  }

  /** Speak on a channel tab: wraps the member's alias verb. */
  channelSend(channel: string, text: string): void {
    const trimmed = text.trim();
    if (trimmed.length === 0) {
      return;
    }
    const meta = this.channels.byName(channel);
    const verb = meta?.alias || channel;
    if (!this.#sendLine(`${verb} ${trimmed}`)) {
      this.scrollback.pushText("ev-sys ev-local", "Not connected — message dropped.");
    }
    // No local echo: the server delivers the channel line back to us.
  }

  /** First open of a channel tab: fetch its backlog (LOGGED channels only). */
  openChannelTab(channel: string): void {
    this.channels.activate(channel);
    const meta = this.channels.byName(channel);
    const key = channel.toLowerCase();
    if (meta?.logged && !this.channels.backlogFetched.get(key)) {
      this.channels.backlogFetched.set(key, true); // one request per session
      this.#req(
        { kind: "backlog", channel },
        { t: "channel_backlog", d: { channel, before_seq: null, limit: 100 } },
      );
    }
  }

  /** Page older messages in a channel tab. */
  loadOlderChannel(channel: string): void {
    const oldest = this.channels.messagesOf(channel)[0];
    this.#req(
      { kind: "backlog", channel },
      {
        t: "channel_backlog",
        d: { channel, before_seq: oldest ? oldest.seq : null, limit: 100 },
      },
    );
  }

  // -- mail ---------------------------------------------------------------

  /** Sends a command. The server drops an open void offer at any, so the offer closes here with it. */
  #sendLine(line: string): boolean {
    const sent = this.client.sendLine(line);
    if (sent) this.voidOffer.commandSent();
    return sent;
  }

  /** Switch the panel (and the server-side current folder, which a typed `@mail <n>` counts in) to `name`. */
  mailSwitchFolder(name: string): void {
    this.#sendLine(`@mail/folder ${name}`);
    this.#req({ kind: "mail.list" }, { t: "mail_list", d: { folder: name } });
  }

  /** Open one message by its id, which holds whatever folder the server has selected: the body
   * renders in scrollback (classic), then the panel refreshes so the read-marker shows. */
  mailOpen(id: number): void {
    const line = `@mail id:${id}`;
    this.scrollback.pushText("ev-echo", `> ${line}`);
    this.#sendLine(line);
    setTimeout(() => {
      this.#req({ kind: "mail.list" }, { t: "mail_list", d: { folder: this.mail.folder } });
    }, 400);
  }

  /** One-shot send (`@mail/quick`); multi-line compose stays a terminal
   * flow (the input-context wizard) — documented in web/README.md. */
  mailQuickSend(to: string, subject: string, body: string): void {
    const clean = (s: string) => s.replace(/[\r\n]+/g, " ").trim();
    const line = `@mail/quick ${clean(to)}=${clean(subject)}/${clean(body)}`;
    this.scrollback.pushText("ev-echo", `> ${line}`);
    this.#sendLine(line);
    setTimeout(() => {
      this.#req({ kind: "mail.list" }, { t: "mail_list", d: { folder: this.mail.folder } });
    }, 400);
  }

  refreshWho(): void {
    this.#req({ kind: "who" }, { t: "who" });
  }

  // -- sheet ----------------------------------------------------------------

  /** Re-request the viewer's sheet (the panel's Refresh button, the sheet
   * screen's `r`, and the I13 self-heal after a delta base gap). Since
   * interface cut I1 every command-side sheet write republishes — as a
   * keyframe then, an incremental delta since I13 — so this is a manual
   * nudge and the rule-3 recovery path, not a liveness mechanism. No-op
   * before a sheet feed is known. */
  refreshSheet(): void {
    if (this.session.sheetFeed === null) {
      return;
    }
    this.#req({ kind: "sheet" }, { t: "sheet" });
  }

  // -- tactical unit (interface cut I8) ---------------------------------------

  /**
   * Coalesce a burst of journal deltas into ONE keyframe request. The
   * boolean guard on the store stops a second arming; this timer turns the
   * whole burst into a single `panel_subscribe` UNIT_RESYNC_MS after the
   * first delta of it. A `@unit/damage` plan can publish many deltas in a
   * row, and every one of them would otherwise cost a round trip.
   */
  #scheduleUnitResync(): void {
    if (this.#unitResyncTimer !== null) {
      return;
    }
    // The request the timer sends answers a BURST, so a refusal to it earns
    // one bounded retry (`#scheduleUnitRetry`) rather than leaving the pane
    // behind its own journal until the next delta.
    this.#unitResyncTimer = setTimeout(() => {
      this.#unitResyncTimer = null;
      this.#unitResyncFromDelta = true;
      this.refreshUnit();
    }, UNIT_RESYNC_MS);
  }

  /** Retry ONCE, further out, when a delta-driven resync came back a Sys
   * (a throttle). Bounded to a single retry per burst: the flag is set only
   * by the coalescer's own callback and cleared as soon as it is read. */
  #scheduleUnitRetry(): void {
    if (!this.#unitResyncFromDelta) {
      return;
    }
    this.#unitResyncFromDelta = false;
    if (this.#unitResyncTimer !== null) {
      return;
    }
    this.#unitResyncTimer = setTimeout(() => {
      this.#unitResyncTimer = null;
      this.refreshUnit();
    }, 4 * UNIT_RESYNC_MS);
  }

  /** Disarm the coalescer (every reset seam). */
  #clearUnitResync(): void {
    this.#unitResyncFromDelta = false;
    if (this.#unitResyncTimer !== null) {
      clearTimeout(this.#unitResyncTimer);
      this.#unitResyncTimer = null;
    }
  }

  /** Re-request the unit keyframe: the screen's `r`, and the self-heal
   * after a journal delta ran ahead of the watermark. `panel_subscribe`
   * carries only a feed, so this is always the viewer's DEFAULT subject —
   * a browser can never name one. No-op before a unit feed is known. */
  refreshUnit(): void {
    const feed = this.session.unitFeed;
    if (feed === null) {
      return;
    }
    if (!this.#req({ kind: "unit", feed }, { t: "panel_subscribe", d: { feed } })) {
      // Nothing went out (a closed socket), so nothing will answer and
      // release the guard — drop it here or every later delta is discarded
      // by the `!resyncPending` test with no request in flight.
      this.unit.resyncPending = false;
    }
  }

  /** Re-request the contacts list the unit screen embeds. No-op when the
   * manifest does not carry it (the pane shows its placeholder instead). */
  refreshContacts(): void {
    if (!this.session.hasPanel(CONTACTS_FEED)) {
      return;
    }
    this.#req({ kind: "contacts" }, { t: "panel_subscribe", d: { feed: CONTACTS_FEED } });
  }

  // -- llm dashboard ----------------------------------------------------------

  /** Re-request the staff LLM cost dashboard — the panel's mount effect,
   * its Refresh button, and its light visibility poll. No-op before the
   * `llm.dashboard` panel is known (nothing to ask for). A non-staff
   * viewer's request comes back as a polite refusal, not an error (see
   * `LlmDashboardStore.markRefused`). */
  refreshLlm(): void {
    if (!this.session.llmDashboardAvailable) {
      return;
    }
    this.llm.markRequested();
    this.#req({ kind: "llm_dashboard" }, { t: "panel_subscribe", d: { feed: "llm.dashboard" } });
  }

  // -- worldgen -------------------------------------------------------------

  /** `@gen/accept` — the panel's Accept button. Writes every field of the
   * current draft through the normal attribute path and clears the draft.
   * The server has no "cleared" push (see `WorldgenStore`'s docs), so the
   * panel clears optimistically the moment the Line is sent. */
  worldgenAccept(): void {
    this.#sendGenLine(genAcceptLine());
    this.worldgen.clear();
  }

  /** `@gen/discard` — the panel's Discard button. */
  worldgenDiscard(): void {
    this.#sendGenLine(genDiscardLine());
    this.worldgen.clear();
  }

  /** `@gen/retry [guidance]` — the panel's Retry button (with the small
   * guidance input, or none). Keeps the draft on screen, marked pending,
   * until the regenerated one arrives (an off-loop LLM call — can take a
   * few seconds). */
  worldgenRetry(guidance: string): void {
    this.#sendGenLine(genRetryLine(guidance));
    this.worldgen.markPending();
  }

  #sendGenLine(line: string): void {
    this.scrollback.pushText("ev-echo", `> ${line}`);
    if (!this.#sendLine(line)) {
      this.scrollback.pushText("ev-sys ev-local", "Not connected — command dropped.");
    }
  }

  // -- misc ---------------------------------------------------------------

  toast(text: string): void {
    const id = this.#nextToast++;
    this.toasts.push({ id, text });
    setTimeout(() => {
      this.toasts = this.toasts.filter((t) => t.id !== id);
    }, 6000);
  }

  #caps(): ClientCaps {
    const w = globalThis.innerWidth ?? 1024;
    const h = globalThis.innerHeight ?? 768;
    return {
      kind: "web",
      color: "true_color",
      // Approximate cols/rows for parity with SSH caps (the web renders
      // its own layout; the server currently ignores these).
      width: Math.max(20, Math.floor(w / 8)),
      height: Math.max(10, Math.floor(h / 18)),
      utf8: true,
      structured: true,
    };
  }

  /** Header helper: connected time formatting for the session pill. */
  fmtConn(seconds: number): string {
    return fmtDuration(seconds);
  }
}
