using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using Time = TacSim.Time;

namespace TacSim.Tests
{
    /// <summary>A client whose player sits at the quiet helm, with a stand-in page for each board, and what it sends.</summary>
    internal sealed class HelmRig : IDisposable
    {
        internal const string UnderWay = @"{""status"":""under_way"",""destination"":""Stickney Yards"",""origin"":""Ceres Freeport"",""leg"":1,""legs"":2,""eta_real_seconds"":14400,""progress_permille"":300}";
        internal const string Fight = @",""bubble_active"":true,""fire"":{""lock_id"":""raider"",""mounts"":[{""id"":""l1"",""family"":""laser"",""state"":""ready""}]}";
        internal const string Told = @",""hull_pct"":91,""heat_permille"":0,""emcon"":""standard"",""decoys_remaining"":4";

        private readonly GameObject _root = new GameObject("HelmRig");
        internal readonly TacSimGameCoordinator Game;
        internal readonly List<string> Sent = new List<string>();
        internal readonly HelmStandIn Page;
        internal TacSimHudController Hud => Game.Hud;
        internal TacSimQuickBar Bar => (TacSimQuickBar)typeof(TacSimHudController).GetField("_quickBar", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(Hud);

        internal HelmRig()
        {
            Game = _root.AddComponent<TacSimGameCoordinator>();
            Game.EnsureSubsystems();
            Hud.ShowLoginOverlay(false);
            Hud.OnCommandSubmitted += Sent.Add;
            Page = HelmStandIn.On(Hud);
            Game.SimulateServerRoomViewForTests(MushProtocol.ParseRoomView(JsonNode.Parse(@"{""id"":""#201"",""name"":""Salt Moth — Bridge"",""ambient"":{""tacsim"":{""mode"":""interior"",""hull_id"":""#200"",""hull_name"":""Salt Moth"",
                ""unit"":""tacsim.unit.dray"",""class"":""Dray"",""mark"":""FPC-D-0401"",""room"":""bridge"",""docked"":true,""port"":""ceres_port""}}}")));
            Time.unscaledTime += 10f;
        }

        public void Dispose()
        {
            TacSimSecondPress.DropWaiting();
            UnityEngine.Object.DestroyImmediate(_root);
        }

        /// <summary>What `port.trade` has of the ship.</summary>
        internal void Lies(string berth, string voyage = "null", string port = "Ceres Freeport") => Game.TradeState.ApplyPortTradeFeed(JsonNode.Parse($@"{{""enabled"":true,""ship"":{{""hull_id"":""#200"",""hull_name"":""Salt Moth"",
            ""docked"":{(berth == "docked" || berth == "settled" ? "true" : "false")},""berth_state"":""{berth}"",""port"":""ceres_port"",""port_name"":""{port}"",""voyage"":{voyage},
            ""stowage"":{{""cargo_kg"":0,""cargo_limit_kg"":100000,""stores_days"":40,""stores_limit_days"":120,""tank_kg"":70000,""tank_limit_kg"":80000}}}}}}"));

        /// <summary>A frame of `space.cockpit`, and the frame of the client after it.</summary>
        /// <param name="orders">`+helm/emcon`, or `+helm/emcon=why not`, or `+helm/emcon?` for one that nobody can judge.</param>
        internal void Flies(string mode, string more = Told, string bridge = @"{""seat"":""command"",""assigned"":true}", params string[] orders)
        {
            var whys = new List<string>();
            string Row(string order)
            {
                int at = order.IndexOf('=');
                if (order.EndsWith("?")) return $@"{{""order"":""{order.TrimEnd('?')}"",""can_give"":null}}";
                if (at < 0) return $@"{{""order"":""{order}"",""can_give"":true}}";
                whys.Add(order.Substring(at + 1));
                return $@"{{""order"":""{order.Substring(0, at)}"",""can_give"":false,""refusal"":{whys.Count - 1}}}";
            }
            string rows = string.Join(",", orders.Select(Row));
            Game.SpaceStage.ApplyCockpitFeed(JsonNode.Parse($@"{{""mode"":""{mode}"",""bridge"":{bridge}{more},""orders"":[{rows}],""order_refusals"":[{string.Join(",", whys.Select(why => $"\"{why}\""))}]}}"));
            Frame();
        }

        internal static readonly string[] OnAPassage = { "+helm/station", "+helm/emcon", "+helm/decouple", "+helm/dock" };

        internal void Sails(params string[] orders)
        {
            Lies("under_way", UnderWay);
            Flies("passage", orders: orders.Length == 0 ? OnAPassage : orders);
        }

        internal void Docks()
        {
            Lies("docked");
            Flies("docked", orders: new[] { "+helm/station", "+helm/emcon" });
        }

        internal void Frame()
        {
            ScreenStage.AMoment();
            Game.SyncMmorpgHudFramesForTests(TacSimActiveStage.ShipHelmSeated);
            Hud.StepQuickBar();
            Hud.FollowHelm();
        }

        /// <summary>The time that a hand needs to the next press.</summary>
        internal void AMoment() => Time.unscaledTime += TacSimKitDesk.HoldSeconds + 0.1f;

        internal RectTransform Part(string name) => Hud.GetComponentsInChildren<RectTransform>(true).First(one => one.name == name);
        internal bool IsThere(string name) => Part(name).gameObject.activeInHierarchy;
        internal string Entries => string.Join(" | ", Hud.QuickSlots.Select((slot, at) => $"{at + 1} {slot.Mark}{slot.Word}"));

        internal void Press(string name)
        {
            AMoment();
            var button = Part(name).GetComponent<UnityEngine.UI.Button>();
            if (button.interactable) button.onClick.Invoke();
            Hud.FollowHelm();
        }
    }
}
