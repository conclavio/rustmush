#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace TacSim.Tests
{
    /// <summary>One picture of the client (`docs/interface/09-screens.md`). Its id is in `docs/interface/screens.json`.</summary>
    internal sealed class ScreenPicture
    {
        public string Id;
        /// <summary>Where the player stands: a room of `web/screens/parts.json`, or null before the sign-in.</summary>
        public string Room = "exchange";
        /// <summary>What the recorded server is to answer. It runs before the client starts.</summary>
        public Action<ScreenStage> Before;
        /// <summary>The ways of the player to the screen, one after another. The answers come in after each.</summary>
        public Action<ScreenStage>[] Go = Array.Empty<Action<ScreenStage>>();
        /// <summary>Words that go to the top of their pane in the end, where the pane is longer than the window.</summary>
        public string Top;
        /// <summary>The window that is open then, and its tab, as <see cref="ScreenStage.Open"/> says it.</summary>
        public string At;
        /// <summary>Words that the last way brings: they are on the screen after it, and were not there before it.</summary>
        public string Words;
        /// <summary>The frames in which the answers to the last way come in. Fewer for a screen that goes away by itself.</summary>
        public int Settle = 60;

        public override string ToString() => Id;
    }

    /// <summary>
    /// A whole client that plays against the recorded server, for the pictures of its screens. The tests go through all of
    /// them on it, and `ScreenRun` takes the pictures in the editor.
    /// </summary>
    internal sealed class ScreenStage : IDisposable
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        /// <summary>What no recorded sample has, such as the mail or who is on. The web and the terminal show it too.</summary>
        public readonly JsonNode Parts = RecordedPortServer.InRepository("web/screens/parts.json");
        public readonly RecordedPortServer Server = new RecordedPortServer { NumbersInHeader = true };
        public readonly TacSimGameCoordinator Game;
        public readonly TacSimMindTerminal Minds;
        public readonly TacSimContentStudioModal Studio;
        private readonly StudioDocuments _documents = new StudioDocuments();

        public TacSimHudController Hud => Game.Hud;

        /// <summary>CI's stand-in for the engine then treats what was destroyed as the engine does.</summary>
        internal static void GoneIsNull(bool on) => typeof(Object).GetField("GoneIsNull")?.SetValue(null, on);

        /// <summary>
        /// The time that a player needs before the next press. In the engine the frames between two ways are that time, and CI's
        /// stand-in draws none.
        /// </summary>
        internal static void AMoment() =>
            typeof(UnityEngine.Time).GetProperty(nameof(UnityEngine.Time.frameCount))?.GetSetMethod(true)?.Invoke(null, new object[] { UnityEngine.Time.frameCount + 60 });

        /// <summary>The recorded server never loses a client, so the client is told that it did.</summary>
        internal void SetConnection(MushWsConnectionState state, double nextTryIn)
        {
            var ws = Server.Client;
            typeof(MushWsClient).GetProperty("State").SetValue(ws, state);
            typeof(MushWsClient).GetField("_isConnected", Hidden).SetValue(ws, state == MushWsConnectionState.Online);
            typeof(MushWsClient).GetField("_hasAttemptedConnect", Hidden).SetValue(ws, true);
            var clock = (double)typeof(MushWsClient).GetMethod("MonotonicSeconds", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null);
            typeof(MushWsClient).GetField("_nextReconnectAtMonotonicSec", Hidden).SetValue(ws, nextTryIn > 0.0 ? clock + nextTryIn : 0.0);
        }

        public ScreenStage(ScreenPicture picture)
        {
            GoneIsNull(true);
            TacSim.Time.StartPicture(DateTimeOffset.FromUnixTimeSeconds(Server.StartedUtc).LocalDateTime);
            // The client starts these two by itself, once, and they would go on with the client of the last picture.
            if (TacSimMindTerminal.ActiveInstance != null) Object.DestroyImmediate(TacSimMindTerminal.ActiveInstance.gameObject);
            if (TacSimContentStudioModal.ActiveInstance != null) Object.DestroyImmediate(TacSimContentStudioModal.ActiveInstance.gameObject);

            Server.Other = Answer;
            foreach (var feed in Parts["feeds"].AsObject()) Server.Frames[feed.Key] = feed.Value;
            foreach (string name in new[] { "scenes", "intel" }) Server.Frames[name] = RecordedPortServer.Sample($"{name}.json");
            Server.Frames["tactics.contacts"] = RecordedPortServer.Sample("tactics_contacts.json");
            Server.Frames["tacsim.marks"] = RecordedPortServer.Sample("tacsim_marks.json");
            Server.Frames["tacsim.avatar"] = JsonNode.Parse(@"{""self_id"":""#7"",""self_avatar"":null,""self_line"":null,""self_description"":null,""avatars"":{}}");
            Server.Frames["port.network faction"] = RecordedPortServer.Sample("port_network_faction.json");
            Server.Frames["port.operations ticket_id"] = RecordedPortServer.Sample("port_operations_ticket.json");
            Server.Frames["build proposal_id"] = RecordedPortServer.Sample("build.json");
            Server.Frames["build"] = RecordedPortServer.ListOfProposals();
            Server.Frames["sky.chart"] = Fixture("chart/sky_chart.json");
            Server.Frames["mind.market"] = Fixture("market/market_page.json");
            Server.Frames["mind.holdings"] = Fixture("market/owner_page.json");
            OnSite(AroundTheRig("site/site_map.json"), Fixture("site/site_map.json"));
            Server.Frames["body.ground"] = Fixture("site/body_ground.json");
            Server.Frames["mind.bulk run"] = Parts["proving"];
            Server.Frames["mind.bulk"] = Parts["proving"].Clone();
            Server.Frames["mind.bulk"]["report"] = JsonNode.Null;
            picture.Before?.Invoke(this);
            Server.Client.ConnectToRecordedServer();

            Game = new GameObject("TacSimGameCoordinator").AddComponent<TacSimGameCoordinator>();
            typeof(TacSimGameCoordinator).GetField("_ws", Hidden).SetValue(Game, Server.Client);
            Game.EnsureSubsystems();
            // The last picture may have hidden it.
            Hud.DisplayOptions.SetHudDensityPreset(TacSimHudDensityPreset.Standard, save: false);
            Minds = new GameObject("TacSimMindTerminal").AddComponent<TacSimMindTerminal>();
            Minds.BuildTerminalUi();
            Minds.BindClient(Server.Client);
            Minds.BindHud(Hud);
            Studio = new GameObject("TacSimContentStudioModal").AddComponent<TacSimContentStudioModal>();
            Studio.BuildStudioUi();
            Studio.BindClient(Server.Client);
            Studio.BindHud(Hud);
            Hud.SceneIntelModal.NowUtc = () => Server.StartedUtc;
            if (picture.Room != null) Enter(picture.Room);
        }

        public void Dispose()
        {
            // A button that waits for its second press is drawn again when another one is pressed, and this one is gone then.
            TacSimSecondPress.DropWaiting();
            Object.DestroyImmediate(Studio.gameObject);
            Object.DestroyImmediate(Minds.gameObject);
            Object.DestroyImmediate(Hud.gameObject);
            Object.DestroyImmediate(Game.gameObject);
            Server.Dispose();
            TacSim.Time.EndPicture();
            GoneIsNull(false);
        }

        /// <summary>Signs in to the game, in a room where some things were said.</summary>
        private void Enter(string room)
        {
            Game.ResetSessionState();
            Hud.ShowLoginOverlay(false);
            var hello = JsonNode.Parse(@"{""proto"":1,""server"":""Recorded"",""features"":[""mail"",""channels"",""worldgen""]}");
            hello["panels"] = Parts["panels"];
            Tell("hello", hello);
            Server.Take("#7");
            Tell("room", Real(Parts["rooms"][room]));
            foreach (var said in Parts["log"].AsArray()) Tell(said.Str("t"), said["d"]);
        }

        /// <summary>When it is in the game: 09:20 in the morning, as in most of the samples of the feeds.</summary>
        private const string GameTime = @"{""unix"":292800,""hour"":9,""minute"":20,""season"":""winter"",""time_of_day"":""morning""}";

        /// <summary>
        /// A room of the parts with what the server says beside it: the time of the game, and the deck of a port or the mark of a ship. The
        /// web and the terminal are drawn without that, so it is not in the file.
        /// </summary>
        private JsonNode Real(JsonNode room)
        {
            var real = room.Clone();
            real["ambient"]["ic_time"] = JsonNode.Parse(GameTime);
            var atlas = real["ambient"]["atlas"];
            if (atlas.IsObject)
            {
                atlas["surface"] = JsonNode.FromString("floor 1");
                atlas["neighborhood_pack"] = atlas["pack"];
                atlas["neighborhood_entry"] = atlas["entry"];
            }
            var ship = real["ambient"]["tacsim"];
            if (ship.IsObject) ship["mark"] = Server.Frames["port.trade"]["ship"]["mark"];
            return real;
        }

        /// <summary>The player walks into this room of a port, and nobody else is there.</summary>
        public void StandIn(string pack, string entry)
        {
            var room = TacSimContentLoader.LoadNeighborhoodPackById(pack).Rooms[entry];
            Tell("room", Real(RecordedPortServer.Object(
                ("id", JsonNode.FromString("#114")), ("name", JsonNode.FromString(room.Name)),
                ("desc", JsonNode.Parse($@"[{{""text"":{JsonNode.FromString(room.Desc).ToJson()}}}]")),
                ("contents", JsonNode.NewArray()), ("exits", JsonNode.NewArray()),
                ("ambient", RecordedPortServer.Object(("atlas", RecordedPortServer.Object(("pack", JsonNode.FromString(pack)), ("entry", JsonNode.FromString(entry)))))))));
        }

        /// <summary>The client runs for this long. In the editor its own frames do the rest.</summary>
        public void Pass(double ms)
        {
            const int frames = 10;
            for (int frame = 0; frame < frames; frame++)
            {
                if (!Application.isPlaying)
                {
                    typeof(TacSimGameCoordinator).GetMethod("Update", Hidden).Invoke(Game, null);
                    Minds.SyncPresentationLayer();
                    Hud.FollowHelm();
                    Hud.FollowGround();
                }
                Server.Pass(ms / frames);
            }
        }

        // ---- What the server says ---------------------------------------------------------------------------

        public static JsonNode Fixture(string file) => RecordedPortServer.InRepository($"web/src/lib/fixtures/{file}");

        /// <summary>
        /// A sample of the whole site as if it were the map around the rig: the same cells, which are wide then. The client tells the two apart by `view`, and
        /// takes no rig and no reading from the first.
        /// </summary>
        public static JsonNode AroundTheRig(string file)
        {
            var frame = Fixture(file);
            var site = frame["site"];
            if (site.Str("view") != "site") return frame;
            site["view"] = JsonNode.FromString("drive");
            int side = frame["extent"][0].AsInt() * site["grid"].Int("span", 1);
            frame["extent"] = JsonNode.Parse($"[{side}, {side}]");
            return frame;
        }

        /// <summary>What the server answers about the ground: around the rig, and of the whole site.</summary>
        public void OnSite(JsonNode near, JsonNode whole)
        {
            Server.Frames["site.map"] = near;
            Server.FramesBy["site.map"] = query => query.Str("view") == "site" ? whole : null;
        }

        public void Tell(string type, JsonNode data) => Server.Deliver(type, data.ToJson());

        public void Push(string feed, JsonNode data) => Server.Panel(feed, "keyframe", data);

        /// <summary>Puts sections of another sample into what a feed answers with.</summary>
        public void Take(string feed, string file, params string[] sections)
        {
            var other = RecordedPortServer.Sample(file);
            foreach (string key in sections.Concat(new[] { "now_ic", "now_utc" }))
                if (other.ContainsKey(key)) Server.Frames[feed][key] = other[key];
        }

        /// <summary>The ship of a sample of `port.fleet` is the player's, and lies at no port. The other feeds say so too.</summary>
        public void AtSea(string file, string refused)
        {
            var hulls = JsonNode.Parse(RecordedPortServer.Sample(file)["hulls"].ToJson().Replace("Passenger Moth", "Salt Moth").Replace("#449", "#200"));
            Server.Frames["port.fleet"]["hulls"] = hulls;
            var hull = hulls["rows"][0];
            var on = hull["voyage"]["passage"];
            var trade = Server.Frames["port.trade"];
            var ship = trade["ship"];
            foreach (string key in new[] { "hull_id", "hull_name", "berth_state" }) ship[key] = hull[key];
            ship["docked"] = JsonNode.FromBool(false);
            ship["port"] = ship["port_name"] = ship["voyage"] = JsonNode.Null;
            if (on.IsObject)
            {
                var told = on.Clone();
                foreach (var (key, from) in new[] { ("origin", "from_port_name"), ("destination", "to_port_name"), ("eta_ic_days", "eta_ic_days_text"), ("eta_real_seconds", "remaining_utc_secs"), ("eta_utc", "eta_text") })
                    told[key] = on[from];
                ship["voyage"] = told;
                // Aboard, the player stands in no market. The captain of a ship that was stopped is still in port.
                foreach (string key in new[] { "venue", "port_name", "locker", "berth" }) trade[key] = JsonNode.Null;
                trade["listings"] = JsonNode.NewArray();
            }
            var passage = Server.Frames[PortFeedStore.PassageFeed];
            passage["hull_id"] = hull["hull_id"];
            passage["hull_name"] = hull["hull_name"];
            passage["aboard_docked_port_name"] = passage["passage"] = JsonNode.Null;
            passage["from"] = JsonNode.Parse(@"{""port"":null,""port_name"":null,""venue"":null}");
            passage["destinations"] = JsonNode.NewArray();
            passage["refused_text"] = JsonNode.FromString(refused);
        }

        private const double MinutesToAnswer = 15.0;
        /// <summary>The clock of the recorded server begins at nothing, and no question can come from before that.</summary>
        internal const double FirstAsk = MinutesToAnswer * 60.0 + 1.0;

        /// <summary>The game asks the player something, and has waited since for a part of the 15 minutes that it gives.</summary>
        /// <param name="options">The id and the label of each.</param>
        public void Ask(string kind, string words, ulong id = 1, double minutesLeft = 12.6, params (string Id, string Label)[] options)
        {
            // The client finds its server by itself, but not without an engine.
            Hud.BindWsClient(Server.Client);
            double now = Math.Max(Server.Client.ServerNow ?? 0.0, FirstAsk);
            At(now);
            var list = JsonNode.NewArray();
            foreach (var (key, label) in options) list.Add(RecordedPortServer.Object(("id", JsonNode.FromString(key)), ("label", Span(label))));
            Server.Deliver("request", RecordedPortServer.Object(
                ("epoch", JsonNode.FromString("recorded")), ("id", JsonNode.FromULong(id)), ("kind", JsonNode.FromString(kind)), ("prompt", Span(words)), ("options", list),
                ("deadline_ms", JsonNode.FromLong((long)((now + minutesLeft * 60.0) * 1000.0)))).ToJson(), (long)((now - (MinutesToAnswer - minutesLeft) * 60.0) * 1000.0));
        }

        /// <summary>It is this time for the server now, in seconds since 1970. Its clock goes by the frames that it sends, and this one says nothing else.</summary>
        internal void At(double utc) => Server.Deliver("composing", "{}", (long)(utc * 1000.0));

        private static JsonNode Span(string words)
        {
            var spans = JsonNode.NewArray();
            spans.Add(RecordedPortServer.Object(("text", JsonNode.FromString(words))));
            return spans;
        }

        private static JsonNode Event(string type, JsonNode data) => RecordedPortServer.Object(("t", JsonNode.FromString(type)), ("d", data));

        private IEnumerable<JsonNode> Answer(JsonNode sent)
        {
            if (sent.Str("t") == "line")
            {
                // The title is one line, and the rest of the file is one more.
                if (sent.Str("d") == "help trade")
                    return RecordedPortServer.TextInRepository("docs/help/trade.md").Replace("\r", string.Empty).Substring(2).Split(new[] { '\n' }, 2)
                        .Select(part => Event("sys", JsonNode.Parse($@"[{{""text"":{JsonNode.FromString(part.Trim()).ToJson()}}}]")));
                return null;
            }
            var id = sent["d"]["id"];
            if (sent.Str("t") == "invoke")
            {
                var payload = sent["d"]["payload"].IsNull ? sent["d"]["request"] : sent["d"]["payload"];
                string service = payload.Str("service");
                var result = service == "mind" ? Mind(payload["request"]) : service == "content_studio" ? _documents.Answer(payload["request"]) : null;
                return result == null ? null : new[] { Event("invoke_result", RecordedPortServer.Object(
                    ("id", id), ("result", RecordedPortServer.Object(("service", JsonNode.FromString(service)), ("result", result))))) };
            }
            var query = sent["d"]["q"];
            var inner = Reply(query.Str("t"), query["d"]);
            return inner == null ? null : new[] { Event("reply", RecordedPortServer.Object(("id", id), ("event", inner))) };
        }

        private JsonNode Mind(JsonNode request)
        {
            if (request.Str("op") == "list") return RecordedPortServer.Object(("status", JsonNode.FromString("library")), ("names", Parts["minds"]));
            return request.Str("op") == "read" ? Parts["mind"] : null;
        }

        private JsonNode Reply(string query, JsonNode data)
        {
            JsonNode Panel(string feed, JsonNode frame, string kind = "keyframe") => Event("panel", RecordedPortServer.Object(
                ("feed", JsonNode.FromString(feed)), ("kind", JsonNode.FromString(kind)), ("data", frame)));
            switch (query)
            {
                case "who": return Event("who", Parts["who"]);
                case "mail_list": return Panel("mail", data.Str("folder") == "sent" ? RecordedPortServer.Sample("mail_letter.json") : Parts["mail"]);
                case "sheet": return Panel("tacsim.sheet", Parts["sheet"]);
                case "commands": return Panel("commands.list", Parts["commands"]);
                case "channel_backlog": return Panel("comsys", Parts["backlog"], "delta");
                case "mind_market":
                    string market = data.Str("kind") == "listings" ? "mind.market" : "mind.holdings";
                    return Panel(market, Server.Frames[market]);
                // The client has the packs of its own computer.
                case "panel_subscribe" when data.Str("feed") == "tacsim.content":
                    return Panel("tacsim.content", JsonNode.Parse(@"{""op"":""manifest"",""packs"":[]}"));
                default: return null;
            }
        }

        // ---- What the player does ---------------------------------------------------------------------------

        /// <summary>Presses the button on the screen with this label, or else the first whose label starts so.</summary>
        public void Press(string label)
        {
            // The button that the key Q presses has the key before its label, and that is not always the same one.
            var buttons = OnScreen<Button>().Select(one => (one, says: Regex.Replace(Plain(one.GetComponentInChildren<Text>()?.text), @"^\[Q\] ", string.Empty))).ToList();
            var button = buttons.Find(one => one.says == label).one ?? buttons.Find(one => one.says.StartsWith(label, StringComparison.Ordinal)).one;
            if (button == null) throw new InvalidOperationException($"no button on the screen starts with \"{label}\"");
            if (!button.interactable) throw new InvalidOperationException($"the button \"{label}\" is off");
            button.onClick.Invoke();
        }

        /// <summary>Presses the button with this name in the scene, such as `Nav_Sheet` in the panel bar. Its words can change.</summary>
        public void PressNamed(string name)
        {
            var button = OnScreen<Button>().FirstOrDefault(one => one.name == name);
            if (button == null) throw new InvalidOperationException($"no button on the screen has the name \"{name}\"");
            if (!button.interactable) throw new InvalidOperationException($"the button \"{name}\" is off");
            button.onClick.Invoke();
        }

        /// <summary>Presses the button of the kit whose act has this id, such as an arrow in a row, which has no words.</summary>
        public void PressAct(string id)
        {
            var button = OnScreen<TacSimKitTouch>().Select(one => one.On).FirstOrDefault(one => one?.Id == id);
            if (button == null) throw new InvalidOperationException($"no button on the screen is for the act \"{id}\"");
            if (!button.Button.interactable) throw new InvalidOperationException($"the button of the act \"{id}\" is off");
            button.Button.onClick.Invoke();
        }

        /// <summary>Uses a thing or a person of the room, as the key E does.</summary>
        public void Use(InteractableKind kind, string name = "")
        {
            var found = Game.StationWorld.GetActiveRoomTargetables().Find(one => one.kind == kind && (kind == InteractableKind.NpcActor ? TacSimNearby.NameOf(one) : one.promptTitle).Contains(name));
            if (found == null) throw new InvalidOperationException($"the room has no {kind} \"{name}\"");
            Game.TriggerWorldInteractableForTests(found);
        }

        /// <summary>Types into the field on the screen whose empty text starts so.</summary>
        public void Type(string label, string words)
        {
            var field = OnScreen<InputField>().FirstOrDefault(one => one.placeholder is Text empty && empty.text.StartsWith(label, StringComparison.Ordinal));
            if (field == null) throw new InvalidOperationException($"no field on the screen says \"{label}\"");
            field.text = words;
        }

        /// <summary>Scrolls the pane that has these words until they are at its top.</summary>
        public void Show(string words)
        {
            var text = OnScreen<Text>().FirstOrDefault(t => Plain(t.text).Contains(words));
            if (text == null) throw new InvalidOperationException($"\"{words}\" is not on the screen");
            Canvas.ForceUpdateCanvases();
            for (var above = text.transform.parent; above != null; above = above.parent)
            {
                var pane = above.GetComponent<ScrollRect>();
                if (pane == null || !pane.vertical || pane.content == null) continue;
                var view = pane.viewport != null ? pane.viewport : (RectTransform)pane.transform;
                float hidden = pane.content.rect.height - view.rect.height;
                if (hidden <= 0f) continue;
                // From the top of the content down to the top of the text.
                float down = pane.content.rect.yMax - pane.content.InverseTransformPoint(text.rectTransform.position).y - text.rectTransform.rect.yMax;
                pane.verticalNormalizedPosition = 1f - Mathf.Clamp01((down - 8f) / hidden);
                return;
            }
        }

        /// <summary>A field that waits for typing shows its caret all the time, and it does not blink.</summary>
        public void HoldCarets()
        {
            foreach (var field in OnScreen<InputField>()) field.caretBlinkRate = 0f;
        }

        // ---- What is on the screen --------------------------------------------------------------------------

        private IEnumerable<T> OnScreen<T>() where T : Component =>
            new Component[] { Hud, Minds, Studio }.SelectMany(root => root.GetComponentsInChildren<T>(true)).Where(one => one.gameObject.activeInHierarchy);

        private static string Plain(string markup) => Regex.Replace(markup ?? string.Empty, "<[^<>]*>", string.Empty);

        /// <summary>How long the answers take to come in, and the windows to draw them.</summary>
        public const double SettleMs = 1000;

        /// <summary>Every text on the screen, a line each, and what is typed into the fields.</summary>
        public string Words => string.Join("\n", OnScreen<Text>().Where(text => text.color.a > 0f).Select(text => Plain(text.text))
            .Concat(OnScreen<InputField>().Select(field => field.text)));

        /// <summary>Throws when the player did not get to the screen of the picture.</summary>
        public void CheckPlace(ScreenPicture picture)
        {
            if (Open != picture.At) throw new InvalidOperationException($"the player is at \"{Open}\", not at \"{picture.At}\"");
            if (!Words.Contains(picture.Words)) throw new InvalidOperationException($"the screen does not say \"{picture.Words}\"");
        }

        /// <summary>The windows that are open, with the tab of each. Without one it is the place where the player is.</summary>
        public string Open
        {
            get
            {
                if (Hud.IsLoginOverlayVisible) return Hud.DisplayOptions.IsOpen ? "options" : "login";
                var open = new List<string>();
                void Is(bool shown, string name) { if (shown) open.Add(name); }
                Is(Hud.IsTradePanelOpen, $"trade {Hud.ActiveTradeTab}");
                Is(Hud.IsDossierOpen, $"sheet {(Hud.Dossier.Stands ? Hud.Dossier.Page.ToString() : Hud.CharacterSheet.ActiveTab.ToString())}");
                Is(Hud.Cargo.IsOpen, "hold");
                Is(Hud.OpsDirectory.IsOpen, $"directory {Hud.OpsDirectory.ActiveTab}");
                Is(Hud.CommandPalette.IsOpen, "palette");
                Is(Hud.KeybindHelp.IsOpen, "keys");
                Is(Hud.SocialModal.IsOpen, $"squad {Hud.SocialModal.ActiveTab}");
                Is(Hud.SceneIntelModal.IsOpen, $"world {Hud.SceneIntelModal.ActiveTab}");
                Is(Hud.QuestJournal.IsOpen, "quests");
                Is(Hud.QuestJournal.IsQuestDialogOpen, "quest");
                Is(Hud.DisplayOptions.IsOpen, $"options {Hud.DisplayOptions.ActiveTab}");
                Is(Hud.BugReportModal.IsOpen, "report");
                Is(Hud.Overlays.IsLobbyModalOpen, "simulator");
                Is(Hud.SolarMap.IsOpen, "chart");
                Is(Hud.GroundChart.IsOpen, "ground");
                Is(Hud.IsDetailModalOpen, "detail");
                Is(Hud.QuestionPanel.IsOpen, "question");
                Is(Hud.CoopPanel.IsOpen, "coop");
                Is(Minds.IsTerminalOpen, $"minds {Minds.ActiveTab}");
                Is(Studio.IsStudioOpen, $"studio {Studio.ActiveTab}");
                Is(Hud.ReplayHud.IsVisible, "replay");
                Is(Hud.IsDockingHudVisible, "docking");
                Is(Hud.PanelBar.Menu.IsOpen, "menu");
                return open.Count > 0 ? string.Join(" + ", open) : Game.ActiveStage.ToString();
            }
        }
    }
}
#endif
