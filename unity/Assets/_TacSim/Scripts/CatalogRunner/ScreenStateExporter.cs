#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// Exports live in-process HUD, modal, and client-panel state from a <see cref="ScreenStage"/>
    /// into the exact camelCase JSON schema consumed by <c>tacsim-shot</c> (<c>tacsim.hud</c> and
    /// <c>tacsim.panels</c> PNG iTXt chunks). Has zero <c>UnityEditor</c> dependencies so it works
    /// identically in Unity Editor sweeps, headless CI tests, and standalone catalog builds.
    /// </summary>
    internal static class ScreenStateExporter
    {
        private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private const int MaxPortFeedSlots = 256;
        private const int MaxListItems = 256;
        private const int MaxDictItems = 128;

        private static readonly Regex RichTextRegex = new Regex("<[^>]+>", RegexOptions.Compiled);

        private static readonly HashSet<string> TradeStateSkipFields = new HashSet<string>(StringComparer.Ordinal)
        {
            "GoodsCatalog", "<GoodsCatalog>k__BackingField", "_feedStore", "_store", "<Feeds>k__BackingField", "Frame"
        };

        public static JsonNode Export(ScreenStage stage, ScreenPicture picture, int width, int height, bool modelsImported)
        {
            if (stage == null) throw new ArgumentNullException(nameof(stage));
            if (picture == null) throw new ArgumentNullException(nameof(picture));

            string unityVersion = typeof(Application).GetProperty("unityVersion", AnyStatic)?.GetValue(null) as string ?? string.Empty;

            var catalog = JsonNode.NewObject();
            catalog["screenId"] = JsonNode.FromString(picture.Id ?? string.Empty);
            catalog["openAt"] = JsonNode.FromString(stage.Open ?? string.Empty);
            if (!string.IsNullOrEmpty(picture.Room)) catalog["room"] = JsonNode.FromString(picture.Room);
            if (!string.IsNullOrEmpty(picture.Words)) catalog["words"] = JsonNode.FromString(picture.Words);
            catalog["width"] = JsonNode.FromLong(width);
            catalog["height"] = JsonNode.FromLong(height);
            catalog["modelsImported"] = JsonNode.FromBool(modelsImported);
            if (!string.IsNullOrEmpty(unityVersion)) catalog["unityVersion"] = JsonNode.FromString(unityVersion);

            var root = JsonNode.NewObject();
            root["schemaVersion"] = JsonNode.FromLong(1);
            root["catalog"] = catalog;
            root["hud"] = ExportHud(stage);
            root["panels"] = ExportPanels(stage);
            return root;
        }

        private static JsonNode ExportHud(ScreenStage stage)
        {
            var hud = stage.Hud;
            var obj = JsonNode.NewObject();

            string location = CleanUiText(UiText(hud, "_locationText"));
            string contextFocus = CleanUiText(UiText(hud, "_contextFocusStripText"));
            (string stageLabel, string stripRoom) = ParseContextFocusStrip(contextFocus);
            string roomId = ReadRoomId(hud) ?? stripRoom;

            bool loginVisible = GoActive(hud, "_loginPanel");
            string loginSub = null;
            if (loginVisible)
            {
                if (GoActive(hud, "_charSelectGroup")) loginSub = "CharacterSelect";
                else if (GoActive(hud, "_credentialsGroup")) loginSub = "Credentials";
                else loginSub = "Login";
            }

            string roomQuestKey = NullIfBlank(FieldString(hud, "_roomQuestBannerKey"));
            string roomQuestLbl = CleanUiText(UiText(hud, "_roomQuestBannerLabel"));
            bool roomQuestVisible = !string.IsNullOrWhiteSpace(roomQuestKey) && !string.IsNullOrWhiteSpace(roomQuestLbl);
            bool interactVisible = GoActive(hud, "_interactBanner");
            bool helmVisible = GoActive(hud, "_helmFlightBar");
            bool dockingVisible = GoActive(hud, "_dockingPanel");

            SetStr(obj, "locationText", location);
            SetStr(obj, "contextFocusText", contextFocus);
            SetStr(obj, "stageLabel", stageLabel ?? stage.Game?.ActiveStage.ToString());
            SetStr(obj, "roomId", roomId);
            SetStr(obj, "shipAndClockText", CleanUiText(UiText(hud, "_shipAndClockText")));
            SetStr(obj, "netBadgeText", CleanUiText(UiText(hud, "_netBadgeText")));
            SetStr(obj, "activeHullRef", NullIfBlank(FieldString(hud, "_activeHullRef")));
            SetStr(obj, "activePortHint", NullIfBlank(FieldString(hud, "_activePortHint")));
            SetStr(obj, "activeChatTab", hud.ActiveChatTab.ToString());
            obj["isLoginOverlayVisible"] = JsonNode.FromBool(loginVisible);
            SetStr(obj, "loginSubScreen", loginSub);
            obj["isCinematicHudActive"] = JsonNode.FromBool(FieldBool(hud, "_isCinematicHudActive"));
            obj["isArrivalWelcomeVisible"] = JsonNode.FromBool(GoActive(hud, "_arrivalWelcomeCard"));
            SetStr(obj, "arrivalWelcomeNpcId", NullIfBlank(FieldString(hud, "_arrivalWelcomeNpcId")));
            SetStr(obj, "arrivalWelcomeQuestKey", NullIfBlank(FieldString(hud, "_arrivalWelcomeQuestKey")));
            obj["isRoomQuestBannerVisible"] = JsonNode.FromBool(roomQuestVisible);
            if (roomQuestVisible)
            {
                SetStr(obj, "roomQuestBannerText", roomQuestLbl);
                SetStr(obj, "roomQuestBannerNpcId", NullIfBlank(FieldString(hud, "_roomQuestBannerNpcId")));
                SetStr(obj, "roomQuestBannerKey", roomQuestKey);
            }
            obj["isInteractBannerVisible"] = JsonNode.FromBool(interactVisible);
            if (interactVisible)
            {
                SetStr(obj, "interactTitle", CleanUiText(UiText(hud, "_interactTitleText")));
                SetStr(obj, "interactSubtitle", CleanUiText(UiText(hud, "_interactSubText")));
            }
            obj["isHelmFlightBarVisible"] = JsonNode.FromBool(helmVisible);
            if (helmVisible)
            {
                SetStr(obj, "helmStatus", CleanUiText(UiText(hud, "_helmStatusLabel")));
                SetStr(obj, "helmPrimarySummary", CleanUiText(UiText(hud, "_helmPrimarySummaryText")));
            }
            obj["isDockingHudVisible"] = JsonNode.FromBool(dockingVisible);
            if (dockingVisible)
                SetStr(obj, "dockingTelemetry", CleanUiText(UiText(hud, "_dockingTelemetryText")));

            obj["quickActionSlots"] = StringListNode(Field(hud, "_quickSlotLabels") as IEnumerable, 16);
            obj["roomNpcNames"] = StringListNode(Field(hud, "_roomNpcNames") as IEnumerable, 64);
            obj["roomAllActorNames"] = StringListNode(Field(hud, "_roomAllActorNames") as IEnumerable, 64);
            obj["modals"] = ExportModals(stage, loginVisible, loginSub);
            obj["recentChatLog"] = ExportRecentChatLog(hud, 25);

            return obj;
        }

        private static JsonNode ExportModals(ScreenStage stage, bool loginVisible, string loginSub)
        {
            var hud = stage.Hud;
            var arr = JsonNode.NewArray();

            arr.Add(MakeModal("login", "Login & Character Select", loginVisible, activeTab: loginSub));

            bool npcOpen = GoActive(hud, "_modalPanel");
            arr.Add(MakeModal(
                "npc_modal", "NPC & Dialogue Modal", npcOpen,
                title: npcOpen ? CleanUiText(UiText(hud, "_modalHeaderText")) : null,
                bodyPreview: npcOpen ? Truncate(CleanUiText(UiText(hud, "_modalBodyText")), 600) : null));

            bool tradeOpen = GoActive(hud, "_tradePanel");
            string tradeTab = hud.ActiveTradeTab.ToString();
            JsonNode tradeExtra = null;
            if (tradeOpen && hud.EconomyPanels != null)
            {
                var subs = OpenTradeSubPanels(hud.EconomyPanels, tradeTab);
                if (subs.Count > 0)
                {
                    tradeExtra = JsonNode.NewObject();
                    tradeExtra["openSubPanels"] = StringListNode(subs, 16);
                }
            }
            arr.Add(MakeModal(
                "trade_terminal", "Trade & Port Terminal", tradeOpen,
                activeTab: tradeTab,
                title: tradeOpen ? CleanUiText(UiText(hud, "_tradeHeaderText")) : null,
                subtitle: tradeOpen ? CleanUiText(UiText(hud, "_tradeCreditsText")) : null,
                extra: tradeExtra));

            var qj = hud.QuestJournal;
            bool qDlgOpen = qj != null && GoActive(qj, "_questDialogRoot");
            arr.Add(MakeModal(
                "quest_dialog", "Quest Dialog", qDlgOpen,
                title: qDlgOpen ? CleanUiText(UiText(qj, "_dlgTitleText")) : null,
                subtitle: qDlgOpen ? CleanUiText(UiText(qj, "_dlgSubtitleText")) : null));

            bool qjOpen = qj != null && GoActive(qj, "_modalRoot");
            arr.Add(MakeModal(
                "quest_journal", "Quest Journal", qjOpen,
                secondaryHeader: qj != null ? CleanUiText(UiText(qj, "_trackerHeaderText")) : null));

            foreach (var (id, label, panel) in new[] { ("question", "Question Of The Game", hud.QuestionPanel), ("coop_desk", "Co-op Desk", hud.CoopPanel) })
            {
                bool shown = panel != null && panel.IsOpen;
                arr.Add(MakeModal(
                    id, label, shown,
                    title: shown ? CleanUiText(panel.TitleText.text) : null,
                    subtitle: shown ? CleanUiText(panel.LineText.text) : null,
                    bodyPreview: shown ? Truncate(CleanUiText(panel.WordsText.text), 600) : null));
            }

            var cs = hud.CharacterSheet;
            bool csOpen = cs != null && GoActive(cs, "_modalRoot");
            arr.Add(MakeModal(
                "character_sheet", "Character & Vessel Sheet", csOpen,
                activeTab: cs?.ActiveTab.ToString(),
                title: csOpen ? CleanUiText(UiText(cs, "_titleText")) : null,
                subtitle: csOpen ? CleanUiText(UiText(cs, "_subtitleText")) : null));

            var inv = hud.InventoryModal;
            bool invOpen = inv != null && GoActive(inv, "_modalRoot");
            JsonNode invExtra = null;
            if (invOpen)
            {
                invExtra = JsonNode.NewObject();
                SetStr(invExtra, "categoryFilter", Field(inv, "_activeFilter")?.ToString());
                SetStr(invExtra, "sortMode", Field(inv, "_sortMode")?.ToString());
                SetStr(invExtra, "inspectorTitle", CleanUiText(UiText(inv, "_inspectorTitleText")));
                SetStr(invExtra, "inspectorSubtitle", CleanUiText(UiText(inv, "_inspectorSubtitleText")));
            }
            arr.Add(MakeModal(
                "inventory", "Cargo Hold & Inventory", invOpen,
                title: invOpen ? CleanUiText(UiText(inv, "_titleText")) : null,
                extra: invExtra));

            var ops = hud.OpsDirectory;
            bool opsOpen = ops != null && GoActive(ops, "_modalRoot");
            arr.Add(MakeModal(
                "ops_directory", "Nav & Ops Directory", opsOpen,
                activeTab: ops?.ActiveTab.ToString(),
                title: opsOpen ? CleanUiText(UiText(ops, "_modalTitleText")) : null));

            var soc = hud.SocialModal;
            bool socOpen = soc != null && GoActive(soc, "_modalRoot");
            arr.Add(MakeModal(
                "social_mail", "Social & Mail", socOpen,
                activeTab: soc?.ActiveTab.ToString(),
                title: socOpen ? CleanUiText(UiText(soc, "_headerText")) : null,
                secondaryHeader: socOpen ? CleanUiText(UiText(soc, "_activeChanHeaderText")) : null));

            var sc = hud.SceneIntelModal;
            bool scOpen = sc != null && GoActive(sc, "_modalRoot");
            arr.Add(MakeModal(
                "scene_intel", "Scene & Intel", scOpen,
                activeTab: sc?.ActiveTab.ToString(),
                title: scOpen ? CleanUiText(UiText(sc, "_sceneTitleText")) : null));

            var map = hud.SolarMap;
            bool mapOpen = map != null && GoActive(map, "_overlay");
            JsonNode mapExtra = null;
            if (mapOpen)
            {
                mapExtra = JsonNode.NewObject();
                SetStr(mapExtra, "zoneFilter", map.ClusterZoneFilter.ToString());
            }
            arr.Add(MakeModal("solar_map", "Solar System Map", mapOpen, extra: mapExtra));

            var gnd = hud.GroundChart;
            bool gndOpen = gnd != null && GoActive(gnd, "_overlay");
            JsonNode gndExtra = null;
            if (gndOpen)
            {
                gndExtra = JsonNode.NewObject();
                SetStr(gndExtra, "siteFilter", Field(gnd, "_siteFilter")?.ToString());
            }
            arr.Add(MakeModal("ground_chart", "Ground Chart", gndOpen, extra: gndExtra));

            var opt = hud.DisplayOptions;
            bool optOpen = opt != null && GoActive(opt, "_modalOverlay");
            JsonNode optExtra = null;
            if (optOpen)
            {
                optExtra = JsonNode.NewObject();
                SetStr(optExtra, "displayMode", Field(opt, "_selectedMode")?.ToString());
                SetStr(optExtra, "hudDensity", opt.GetType().GetProperty("CurrentHudDensity", AnyStatic)?.GetValue(null)?.ToString());
            }
            arr.Add(MakeModal("display_options", "Display & Options", optOpen, activeTab: opt?.ActiveTab.ToString(), extra: optExtra));

            arr.Add(MakeModal("command_palette", "Command Palette", hud.CommandPalette != null && GoActive(hud.CommandPalette, "_modalRoot")));
            arr.Add(MakeModal("keybind_help", "Keybind Help", hud.KeybindHelp != null && GoActive(hud.KeybindHelp, "_modalRoot")));
            arr.Add(MakeModal("bug_report", "Bug Report", hud.BugReportModal != null && GoActive(hud.BugReportModal, "_modalRoot")));

            var ov = hud.Overlays;
            bool lobbyOpen = ov != null && GoActive(ov, "_arenaLobbyModal");
            arr.Add(MakeModal(
                "arena_lobby", "Arena Simulator Lobby", lobbyOpen,
                title: lobbyOpen ? CleanUiText(UiText(ov, "_arenaLobbyTitleText")) : null));

            var minds = stage.Minds;
            bool mindsOpen = minds != null && minds.IsTerminalOpen;
            arr.Add(MakeModal("mind_terminal", "Minds & Sealing Terminal", mindsOpen, activeTab: minds?.ActiveTab.ToString()));

            var studio = stage.Studio;
            bool studioOpen = studio != null && studio.IsStudioOpen;
            JsonNode studioExtra = null;
            if (studioOpen)
            {
                studioExtra = JsonNode.NewObject();
                studioExtra["showRawJson"] = JsonNode.FromBool(studio.ShowRawJson);
            }
            arr.Add(MakeModal(
                "content_studio", "Content Studio", studioOpen,
                activeTab: studio?.ActiveTab.ToString(),
                title: studioOpen ? CleanUiText(UiText(studio, "_docHeaderText")) : null,
                subtitle: studioOpen ? CleanUiText(UiText(studio, "_inspectorTitleText")) : null,
                extra: studioExtra));

            return arr;
        }

        private static List<string> OpenTradeSubPanels(object econ, string tab)
        {
            var open = new List<string>();
            void AddIfActive(string name, string fieldName)
            {
                if (GoActive(econ, fieldName)) open.Add(name);
            }

            if (tab == "History")
            {
                object front = Field(econ, "_frontDesk");
                var desks = new (string Name, string FieldName)[]
                {
                    ("Vaults", "_vaultsPanel"),
                    ("Assets", "_assetsPanel"),
                    ("TreasuryDesk", "_treasuryDeskPanel"),
                    ("LotInspector", "_lotInspectorPanel"),
                };
                foreach (var desk in desks.OrderByDescending(d => ReferenceEquals(Field(econ, d.FieldName), front)))
                    AddIfActive(desk.Name, desk.FieldName);
                AddIfActive("PostAsk", "_postAskPanel");
                AddIfActive("PostBid", "_postBidPanel");
            }
            else if (tab == "Industry")
            {
                AddIfActive("Operations", "_operationsPanel");
                AddIfActive("Posture", "_posturePanel");
                AddIfActive("CorridorAtlas", "_corridorAtlasPanel");
                AddIfActive("Bench", "_benchPanel");
            }
            return open;
        }

        private static JsonNode ExportRecentChatLog(TacSimHudController hud, int maxEntries)
        {
            var arr = JsonNode.NewArray();
            var comms = hud.CommsLog;
            if (comms == null || comms.Lines == null) return arr;

            int count = comms.Lines.Count;
            int start = Math.Max(0, count - maxEntries);
            for (int i = start; i < count; i++)
            {
                var (entry, line) = comms.Lines[i];
                string clean = CleanUiText(line);
                if (string.IsNullOrEmpty(clean)) continue;
                var row = JsonNode.NewObject();
                row["tab"] = JsonNode.FromString(entry.Tab.ToString());
                row["line"] = JsonNode.FromString(clean);
                arr.Add(row);
            }
            return arr;
        }

        private static JsonNode ExportPanels(ScreenStage stage)
        {
            var panels = JsonNode.NewObject();
            var ws = stage.Server.Client;
            var hud = stage.Hud;

            var advertisedArr = JsonNode.NewArray();
            if (Field(ws, "_advertisedPanels") is IEnumerable<string> adv)
            {
                foreach (string name in adv.OrderBy(k => k, StringComparer.Ordinal))
                    advertisedArr.Add(JsonNode.FromString(name));
            }
            panels["advertisedPanels"] = advertisedArr;

            var feedsObj = JsonNode.NewObject();
            int feedCount = 0;
            if (Field(ws, "_panelFeeds") is IDictionary<string, JsonNode> feeds)
            {
                foreach (var kv in feeds.OrderBy(k => k.Key, StringComparer.Ordinal))
                {
                    feedsObj[kv.Key] = kv.Value != null ? kv.Value.Clone() : JsonNode.Null;
                    feedCount++;
                }
            }
            panels["panelFeeds"] = feedsObj;

            var conn = JsonNode.NewObject();
            SetStr(conn, "connectedServer", NullIfBlank(ws.ConnectedServer) ?? "Recorded");
            SetStr(conn, "baseHttpUrl", NullIfBlank(ws.ActiveBaseHttpUrl));
            SetStr(conn, "state", ws.State.ToString());
            conn["lastSeq"] = JsonNode.FromULong(Field(ws, "_lastSeq") is ulong seq ? seq : 0UL);
            SetStr(conn, "activeCharacterId", NullIfBlank(ws.ActiveCharacter?.Id));
            SetStr(conn, "activeCharacterName", NullIfBlank(ws.ActiveCharacter?.Name));
            conn["panelFeedCount"] = JsonNode.FromLong(feedCount);
            panels["connection"] = conn;

            ExportPortFeeds(ws.PortFeeds, panels);

            if (ws.Offers != null)
            {
                var offersNode = JsonNode.NewObject();
                offersNode["offers"] = SerializeObject(Field(ws.Offers, "_offers"), maxDepth: 5);
                offersNode["dismissed"] = SerializeObject(Field(ws.Offers, "_dismissed"), maxDepth: 3);
                panels["offers"] = offersNode;
            }

            if (hud.OpsDirectory != null)
            {
                object roomView = Field(hud.OpsDirectory, "_lastRoomView");
                if (roomView != null) panels["roomView"] = SerializeObject(roomView, maxDepth: 5);
            }

            if (hud.QuestJournal?.LatestPanel != null)
                panels["questsPanel"] = SerializeObject(hud.QuestJournal.LatestPanel, maxDepth: 5);

            object tradeState = Field(hud, "_boundTradeState");
            if (tradeState != null)
                panels["tradeAndShipState"] = SerializeObject(tradeState, maxDepth: 4, skipFields: TradeStateSkipFields);

            object serverReq = Field(hud, "_activeServerRequest");
            if (serverReq != null)
                panels["serverRequest"] = SerializeObject(serverReq, maxDepth: 5);

            object planDraft = Field(hud, "_planDraft");
            if (planDraft != null)
                panels["planDraft"] = SerializeObject(planDraft, maxDepth: 5);

            if (hud.SocialModal != null)
            {
                var social = JsonNode.NewObject();
                social["who"] = SerializeObject(Field(hud.SocialModal, "_whoEntries"), maxDepth: 4);
                SetStr(social, "mailFolder", FieldString(hud.SocialModal, "_activeMailFolder"));
                SetStr(social, "channel", FieldString(hud.SocialModal, "_selectedChannelName"));
                panels["social"] = social;
            }

            if (stage.Minds != null)
            {
                var mw = JsonNode.NewObject();
                mw["library"] = StringListNode(stage.Minds.LibraryNames, 128);
                SetStr(mw, "loadedMindName", NullIfBlank(stage.Minds.LoadedMindName));
                if (stage.Minds.LoadedDraft != null) mw["loadedDraft"] = stage.Minds.LoadedDraft.Clone();
                SetStr(mw, "statusBanner", NullIfBlank(stage.Minds.StatusBanner));
                mw["diagnostics"] = SerializeObject(stage.Minds.LastDiagnostics, maxDepth: 4);
                mw["reports"] = SerializeObject(stage.Minds.LastReports, maxDepth: 4);
                panels["mindWorkshop"] = mw;
            }

            return panels;
        }

        private static void ExportPortFeeds(PortFeedStore store, JsonNode panels)
        {
            var rowsArr = JsonNode.NewArray();
            var answersObj = JsonNode.NewObject();
            panels["portFeeds"] = rowsArr;
            panels["portFeedAnswers"] = answersObj;

            if (store == null || !(Field(store, "_slots") is IEnumerable rawSlots))
                return;

            var slots = new List<(object Slot, string Feed, string Section, int Shown)>();
            foreach (object slot in rawSlots)
            {
                if (slot == null) continue;
                string feed = FieldString(slot, "Feed") ?? string.Empty;
                string section = NullIfBlank(FieldString(slot, "Section"));
                int shown = Field(slot, "Shown") is int s ? s : 0;
                slots.Add((slot, feed, section, shown));
            }

            var ordered = slots.OrderByDescending(x => x.Shown > 0).Take(MaxPortFeedSlots).ToList();
            var sectionsByFeed = ordered.ToLookup(x => x.Feed, x => x.Section ?? string.Empty);
            var answerKeys = new Dictionary<JsonNode, string>(ReferenceComparer.Instance);

            foreach (var (slot, feed, section, shown) in ordered)
            {
                var row = JsonNode.NewObject();
                row["feed"] = JsonNode.FromString(feed);
                if (!string.IsNullOrEmpty(section)) row["section"] = JsonNode.FromString(section);
                if (Field(slot, "Params") is JsonNode queryParams && queryParams.IsObject && queryParams.AsObject().Count > 0)
                    row["params"] = queryParams.Clone();
                row["shown"] = JsonNode.FromLong(shown);

                if (Field(slot, "View") is PortSectionView view)
                {
                    row["state"] = JsonNode.FromString(view.State.ToString());
                    row["old"] = JsonNode.FromBool(view.Old);
                    SetStr(row, "trouble", NullIfBlank(view.Trouble));
                    if (view.Data != null && !view.Data.IsNull)
                        row["data"] = view.Data.Clone();

                    if (view.Frame != null && !view.Frame.IsNull && !ReferenceEquals(view.Frame, view.Data))
                    {
                        if (!answerKeys.TryGetValue(view.Frame, out string key))
                        {
                            key = $"{feed}#{answerKeys.Count + 1}";
                            answerKeys[view.Frame] = key;
                            answersObj[key] = CloneSkippingKeys(view.Frame, new HashSet<string>(sectionsByFeed[feed], StringComparer.Ordinal));
                        }
                        row["answer"] = JsonNode.FromString(key);
                    }
                }

                rowsArr.Add(row);
            }
        }

        private static JsonNode CloneSkippingKeys(JsonNode frame, HashSet<string> skipKeys)
        {
            if (frame == null || !frame.IsObject) return frame?.Clone() ?? JsonNode.Null;
            var copy = JsonNode.NewObject();
            foreach (var kv in frame.AsObject())
            {
                if (skipKeys.Contains(kv.Key)) continue;
                copy[kv.Key] = kv.Value != null ? kv.Value.Clone() : JsonNode.Null;
            }
            return copy;
        }

        private static JsonNode MakeModal(
            string id,
            string displayName,
            bool isOpen,
            string activeTab = null,
            string title = null,
            string subtitle = null,
            string secondaryHeader = null,
            string bodyPreview = null,
            JsonNode extra = null)
        {
            var m = JsonNode.NewObject();
            m["id"] = JsonNode.FromString(id);
            m["displayName"] = JsonNode.FromString(displayName);
            m["isOpen"] = JsonNode.FromBool(isOpen);
            SetStr(m, "activeTab", activeTab);
            SetStr(m, "title", title);
            SetStr(m, "subtitle", subtitle);
            SetStr(m, "secondaryHeader", secondaryHeader);
            SetStr(m, "bodyPreview", bodyPreview);
            if (extra != null && !extra.IsNull) m["extra"] = extra;
            return m;
        }

        private static string ReadRoomId(TacSimHudController hud)
        {
            if (hud?.OpsDirectory == null) return null;
            object room = Field(hud.OpsDirectory, "_lastRoomView");
            if (room == null) return null;
            object atlas = Field(room, "Atlas");
            string entry = NullIfBlank(FieldString(atlas, "Entry"));
            if (entry != null) return entry;
            object tacsim = Field(room, "TacSim");
            return NullIfBlank(FieldString(tacsim, "RoomTemplateId"));
        }

        private static (string StageLabel, string RoomId) ParseContextFocusStrip(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return (null, null);
            string[] parts = text.Split('|').Select(p => p.Trim()).Where(p => p.Length > 0).ToArray();
            string stage = parts.Length > 0 ? parts[0] : null;
            string room = null;
            foreach (string part in parts.Skip(1))
            {
                if (part.StartsWith("Room:", StringComparison.OrdinalIgnoreCase))
                    room = part.Substring("Room:".Length).Trim();
            }
            return (stage, room);
        }

        private static JsonNode SerializeObject(object obj, int maxDepth, HashSet<string> skipFields = null, HashSet<object> seen = null)
        {
            if (obj == null) return JsonNode.Null;
            if (obj is JsonNode node) return node.Clone();
            if (obj is string s) return JsonNode.FromString(s);
            if (obj is bool b) return JsonNode.FromBool(b);
            if (obj is int i) return JsonNode.FromLong(i);
            if (obj is long l) return JsonNode.FromLong(l);
            if (obj is uint ui) return JsonNode.FromLong(ui);
            if (obj is ulong ul) return JsonNode.FromULong(ul);
            if (obj is short sh) return JsonNode.FromLong(sh);
            if (obj is ushort ush) return JsonNode.FromLong(ush);
            if (obj is byte by) return JsonNode.FromLong(by);
            if (obj is sbyte sb) return JsonNode.FromLong(sb);
            if (obj is float f) return JsonNode.FromDouble(f);
            if (obj is double d) return JsonNode.FromDouble(d);
            if (obj is decimal dec) return JsonNode.FromDouble((double)dec);
            if (obj is Enum e) return JsonNode.FromString(e.ToString());
            if (obj is DateTime dt) return JsonNode.FromString(dt.ToString("O"));
            if (obj is DateTimeOffset dto) return JsonNode.FromString(dto.ToString("O"));
            if (obj is UnityEngine.Object) return JsonNode.Null;

            if (maxDepth <= 0) return JsonNode.FromString("<depth>");

            Type type = obj.GetType();
            seen ??= new HashSet<object>(ReferenceComparer.Instance);
            if (!type.IsValueType)
            {
                if (!seen.Add(obj)) return JsonNode.FromString("<cycle>");
            }

            try
            {
                if (obj is IDictionary dict)
                {
                    var outObj = JsonNode.NewObject();
                    int count = 0;
                    int total = dict.Count;
                    foreach (DictionaryEntry de in dict)
                    {
                        if (count >= MaxDictItems) break;
                        string key = de.Key?.ToString() ?? string.Empty;
                        outObj[key] = SerializeObject(de.Value, maxDepth - 1, skipFields, seen);
                        count++;
                    }
                    if (total > count) outObj["<more>"] = JsonNode.FromLong(total - count);
                    return outObj;
                }

                if (obj is IEnumerable enumerable)
                {
                    var arr = JsonNode.NewArray();
                    int count = 0;
                    int extra = 0;
                    foreach (object item in enumerable)
                    {
                        if (count < MaxListItems)
                        {
                            arr.Add(SerializeObject(item, maxDepth - 1, skipFields, seen));
                            count++;
                        }
                        else
                        {
                            extra++;
                        }
                    }
                    if (extra > 0) arr.Add(JsonNode.FromString($"<+{extra} more>"));
                    return arr;
                }

                var result = JsonNode.NewObject();
                for (Type cur = type; cur != null && cur != typeof(object); cur = cur.BaseType)
                {
                    foreach (var fi in cur.GetFields(AnyInstance | BindingFlags.DeclaredOnly))
                    {
                        if (fi.IsStatic || fi.IsLiteral) continue;
                        if (typeof(Delegate).IsAssignableFrom(fi.FieldType)) continue;
                        if (typeof(UnityEngine.Object).IsAssignableFrom(fi.FieldType)) continue;
                        if (skipFields != null && skipFields.Contains(fi.Name)) continue;

                        string cleanName = CleanFieldName(fi.Name);
                        if (skipFields != null && skipFields.Contains(cleanName)) continue;
                        if (result.ContainsKey(cleanName)) continue;

                        object val;
                        try { val = fi.GetValue(obj); }
                        catch { continue; }

                        if (val == null) continue;
                        result[cleanName] = SerializeObject(val, maxDepth - 1, skipFields, seen);
                    }
                }
                return result;
            }
            finally
            {
                if (!type.IsValueType) seen.Remove(obj);
            }
        }

        private static string CleanFieldName(string raw)
        {
            if (raw.StartsWith("<", StringComparison.Ordinal))
            {
                int close = raw.IndexOf('>');
                if (close > 1) raw = raw.Substring(1, close - 1);
            }
            if (raw.StartsWith("_", StringComparison.Ordinal) && raw.Length > 1)
                raw = raw.Substring(1);
            if (raw.Length > 0 && char.IsUpper(raw[0]))
                raw = char.ToLowerInvariant(raw[0]) + raw.Substring(1);
            return raw;
        }

        private static object Field(object target, string name)
        {
            if (target == null) return null;
            for (Type t = target.GetType(); t != null; t = t.BaseType)
            {
                var fi = t.GetField(name, AnyInstance | BindingFlags.DeclaredOnly);
                if (fi != null) return fi.GetValue(target);
                var pi = t.GetProperty(name, AnyInstance | BindingFlags.DeclaredOnly);
                if (pi != null && pi.GetIndexParameters().Length == 0) return pi.GetValue(target);
            }
            return null;
        }

        private static string FieldString(object target, string name) => Field(target, name) as string;
        private static bool FieldBool(object target, string name) => Field(target, name) is bool b && b;

        private static bool GoActive(object target, string fieldName)
        {
            object val = Field(target, fieldName);
            if (val is GameObject go) return go != null && go.activeSelf;
            if (val is Component comp) return comp != null && comp.gameObject != null && comp.gameObject.activeSelf;
            return false;
        }

        private static string UiText(object target, string fieldName)
        {
            object val = Field(target, fieldName);
            if (val is Text txt && txt != null) return txt.text;
            if (val is InputField inp && inp != null) return inp.text;
            return val as string;
        }

        private static JsonNode StringListNode(IEnumerable items, int maxItems)
        {
            var arr = JsonNode.NewArray();
            if (items == null) return arr;
            int count = 0;
            foreach (object item in items)
            {
                if (count >= maxItems) break;
                string clean = CleanUiText(item?.ToString());
                if (!string.IsNullOrEmpty(clean))
                {
                    arr.Add(JsonNode.FromString(clean));
                    count++;
                }
            }
            return arr;
        }

        private static void SetStr(JsonNode obj, string key, string value)
        {
            if (!string.IsNullOrEmpty(value))
                obj[key] = JsonNode.FromString(value);
        }

        private static string CleanUiText(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            string cleaned = RichTextRegex.Replace(raw, string.Empty).Replace("\r\n", "\n").Trim();
            return cleaned.Length > 0 ? cleaned : null;
        }

        private static string NullIfBlank(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

        private static string Truncate(string s, int maxLen) =>
            string.IsNullOrEmpty(s) || s.Length <= maxLen ? s : s.Substring(0, maxLen) + "…";

        private sealed class ReferenceComparer : IEqualityComparer<object>
        {
            public static readonly ReferenceComparer Instance = new ReferenceComparer();
            public new bool Equals(object x, object y) => ReferenceEquals(x, y);
            public int GetHashCode(object obj) => RuntimeHelpers.GetHashCode(obj);
        }
    }
}
#endif
