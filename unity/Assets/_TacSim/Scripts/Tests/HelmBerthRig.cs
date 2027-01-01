using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using Object = UnityEngine.Object;
using Time = TacSim.Time;

namespace TacSim.Tests
{
    /// <summary>The whole client with the player at the controls of a ship that lies at a berth or on a pad, and the answers of the server about its flights.</summary>
    internal sealed class HelmBerthRig : IDisposable
    {
        private readonly GameObject _root = new GameObject("HelmBerthRig");
        internal readonly TacSimGameCoordinator Game;
        internal readonly List<string> Sent = new List<string>();
        /// <summary>The ports whose passage was asked for, in their order.</summary>
        internal readonly List<string> Asked = new List<string>();
        /// <summary>What the server answers about a passage.</summary>
        internal readonly JsonNode Frame = RecordedPortServer.Sample("port_passage_coast.json");
        internal bool IsSilent;

        // What the next frame of the port says.
        internal string Port = "ceres", Name = "Ceres Freeport", Berth = "docked", Items = string.Empty, Voyage = "null";
        internal int Cargo, Tank = 80, Stores = 60;
        internal bool KnowsHold = true;

        internal TacSimHudController Hud => Game.Hud;
        internal TacSimTradeAndShipState Trade => Game.TradeState;
        internal JsonNode Passage => Frame["passage"];
        internal string Says => Hud.Helm.Words;

        internal HelmBerthRig(string berth = "docked", string port = "ceres", string name = "Ceres Freeport")
        {
            (Berth, Port, Name) = (berth, port, name);
            TacSimOwnTime.ZoneMinutesForTests = -420;
            TacSimOwnTime.NowForTests = DepartureRig.Now;
            Frame["now_utc"] = JsonNode.FromLong(DepartureRig.Now);
            // No fuel is sold on a pad, so a ship leaves it with the fuel of its trip alone.
            if (berth == "settled") Passage["maneuver_t"] = JsonNode.FromLong(0);
            DepartureRig.TakeRow(Passage, 0);
            Fits();
            TacSimPassages.AnswersForTests = (_, query) =>
            {
                string to = query.Str("to");
                if (to != null) Asked.Add(to);
                if (IsSilent) return null;
                var answer = Frame.Clone();
                answer["params"] = query;
                if (to == null) answer["passage"] = JsonNode.Null;
                return answer;
            };
            Game = _root.AddComponent<TacSimGameCoordinator>();
            Game.EnsureSubsystems();
            Hud.ShowLoginOverlay(false);
            Hud.OnCommandSubmitted += Sent.Add;
            Hud.ShipHasBay = () => true;
            Hud.ReadHulls(HullsFeed.With());
            Sit();
        }

        /// <summary>The server lets the ship go, and the tank holds what it takes.</summary>
        internal void Fits()
        {
            (Passage["can_depart"], Passage["depart_blocked_text"], Passage["tank_t"], Passage["tank_short_t"]) = (JsonNode.FromBool(true), JsonNode.Null, JsonNode.FromLong(80), JsonNode.FromLong(0));
            foreach (var row in Passage["arrivals"].AsArray()) row["tank_short_t"] = JsonNode.FromLong(0);
        }

        internal void Blocked(string says) => (Passage["can_depart"], Passage["depart_blocked_text"]) = (JsonNode.FromBool(false), JsonNode.FromString(says));

        internal void Short(int tank, int fuel, int stores = 0, string says = "18 t of fuel and 2 crew-days of provisions short.")
        {
            Blocked(says);
            (Passage["tank_t"], Passage["tank_short_t"], Passage["stores_short_crew_days"]) = (JsonNode.FromLong(tank), JsonNode.FromLong(fuel), JsonNode.FromLong(stores));
        }

        /// <summary>What the port says of the ship now, and then the player sits at the controls.</summary>
        internal void Sit()
        {
            string stowage = !KnowsHold ? "null" : $@"{{""cargo_kg"":{Cargo * 1000},""cargo_limit_kg"":86000,""cargo_l"":0,""cargo_limit_l"":120000,
                ""tank_kg"":{Tank * 1000},""tank_limit_kg"":80000,""stores_days"":{Stores},""stores_limit_days"":120,""items"":[{Items}],""supplies"":[]}}";
            Trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{""enabled"":true,""venue"":null,""aboard_docked_port"":{(Berth == "docked" ? $"\"{Port}\"" : "null")},""listings"":[],""ship"":{{""hull_id"":""#200"",""hull_name"":""Salt Moth"",
                ""unit"":""tacsim.unit.dray_p"",""docked"":true,""berth_state"":""{Berth}"",""port"":""{Port}_port"",""port_name"":""{Name}"",""voyage"":{Voyage},""stowage"":{stowage}}}}}"));
            Trade.StandAboard("#200", docked: Berth == "docked", settledPad: Berth == "settled", port: $"{Port}_port");
            Game.SpaceStage.ApplyCockpitWithOrders(JsonNode.Parse(@"{""mode"":""docked"",""bridge"":{""seat"":""command"",""assigned"":true},""hull_pct"":91}"));
            Game.SyncMmorpgHudFramesForTests(TacSimActiveStage.ShipHelmSeated);
            Draw();
        }

        internal void Draw()
        {
            Hud.FollowHelm();
            Hud.ShowHelm();
            Hud.Helm.Draw();
            Moment();
        }

        internal static void Moment() => Time.unscaledTime += TacSimKitDesk.HoldSeconds + 0.1f;

        /// <summary>The ship has come in, and the player has not stepped ashore since.</summary>
        internal void Arrives()
        {
            (string berth, string voyage) = (Berth, Voyage);
            Trade.ApplyPortTradeFeed(JsonNode.Parse(@"{""enabled"":true,""venue"":null,""aboard_docked_port"":null,""listings"":[],""ship"":{""hull_id"":""#200"",""hull_name"":""Salt Moth"",""docked"":false,""berth_state"":""under_way"",""port"":null,
                ""voyage"":{""status"":""under_way"",""destination"":""Stickney Yards"",""eta_real_seconds"":60}}}"));
            (Berth, Voyage) = (berth, voyage);
            Sit();
        }

        internal void Quests(params JsonNode[] active)
        {
            Hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(QuestFrames.Frame(active)));
            Draw();
        }

        internal void Rigs(params (int Slot, string State)[] rigs)
        {
            Hud.QuestJournal.ObserveRoomRigs(rigs, "#200");
            Draw();
        }

        internal void Status(int slot, string state, string doing = "null", string more = "") =>
            Hud.QuestJournal.ObserveRigStatus(JsonNode.Parse($@"{{""rig"":{{""slot"":{slot},""hull"":200,""state"":""{state}"",""run"":null,""plan"":null,""doing"":{doing}{more}}}}}"));

        /// <summary>A map of the site, at this hour of the game.</summary>
        internal void Map(double nowIc, params string[] rigs) => Hud.QuestJournal.ObserveSiteRigs(
            JsonNode.Parse($@"{{""site"":{{""clock"":{{""now_ic"":{nowIc.ToString(CultureInfo.InvariantCulture)},""rate"":24}},""rigs"":[{string.Join(",", rigs)}]}}}}"), 0);

        private TacSimHelmTripPage Page => (TacSimHelmTripPage)Hud.Helm.PageOf(Hud.HelmState.Board);
        internal TacSimKitButton Act(string id) => Page.Pen.ButtonOf(id);

        internal void Press(string id)
        {
            Moment();
            Assert.IsTrue(Act(id) is { } button && button.Button.interactable, $"{id} is off in\n{Says}");
            Act(id).Button.onClick.Invoke();
            Hud.FollowHelm();
        }

        internal void OpenLink()
        {
            var link = Panel.GetComponentsInChildren<RectTransform>().Single(one => one.name == TacSimPagePen.LinkName && one.gameObject.activeInHierarchy);
            link.GetComponent<UnityEngine.UI.Button>().onClick.Invoke();
        }

        internal RectTransform Panel => Hud.Helm.Into;

        /// <summary>How many acts are amber or have the diamond of the quest: in the panel, in the bar and on the card of the quest.</summary>
        internal int QuestMarks => InThePanel + InTheBar + (OnTheCard ? 1 : 0);
        internal int InThePanel => Panel.GetComponentsInChildren<RectTransform>().Count(one => one.name == TacSimKitButton.DiamondName && one.gameObject.activeInHierarchy);
        internal int InTheBar => Hud.QuickSlots.Count(slot => slot.IsQuest);
        internal bool OnTheCard => Hud.QuestJournal.ShownCard?.Main is { Kind: TacSimKitKind.Quest or TacSimKitKind.Way };

        /// <summary>No words of the client here take the ship for a person, and none says what is best.</summary>
        internal void KeepsTheRules(params string[] ofTheServer)
        {
            string says = ofTheServer.Aggregate(Says, (words, line) => words.Replace(line, string.Empty)).Replace("takes her out now, and nobody can call her back", string.Empty);
            var found = Regex.Match(says, @"\b(he|she|her|hers|his|him|best|weapon|spent)\b|\[|<", RegexOptions.IgnoreCase);
            Assert.IsFalse(found.Success, $"\"{found.Value}\" in\n{says}");
        }

        public void Dispose()
        {
            TacSimSecondPress.DropWaiting();
            Hud.QuestJournal.ObserveRoomRigs(null);
            TacSimRecoverRig.Slot = null;
            Object.DestroyImmediate(_root);
        }
    }
}
