using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Space;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;
using static TacSim.Tests.TacSimSpreadsTests;

namespace TacSim.Tests
{
    /// <summary>
    /// The page Tonight with a ship at Ceres whose captain is aboard, and the hand of the player on it. It is 03:29 for the player, 10:29 in UTC. With
    /// what is aboard the ship flies to Stickney Yards in 4 h 10 min, and with a full hold in 5 h 21 min.
    /// </summary>
    internal sealed class NightRig : IDisposable
    {
        internal const string IceToStickney = "volatiles:ceres:stickney", MetalsToStickney = "metals:ceres:stickney", IceToLuna = "volatiles:ceres:luna";
        internal const long Now = 20_000L * 86_400L + 10L * 3_600L + 29L * 60L;
        private const long Rate = 24L;

        private readonly GameObject _root = new GameObject("NightRoot");
        internal readonly TacSimHudController Hud;
        internal readonly TacSimTradeAndShipState Trade = new TacSimTradeAndShipState();
        internal readonly List<string> Sent = new List<string>();
        internal int Charts;

        internal NightRig(JsonNode frame = null, bool isAboard = true, bool planned = true, bool charted = true, bool isOwnLoad = true)
        {
            (TacSimOwnTime.NowForTests, TacSimOwnTime.ZoneMinutesForTests) = (Now, -420);
            Hud = _root.AddComponent<TacSimHudController>();
            Hud.BuildHud();
            Hud.ShowLoginOverlay(false);
            Hud.BindTradeState(Trade);
            Hud.OnCommandSubmitted += Sent.Add;
            Hud.OnSkyChartWanted += () => Charts++;
            Trade.ApplyPortTradeFeed(frame ?? (isAboard ? Frame(Ship(), venue: null, aboardAt: "ceres") : Frame(Ship())));
            if (isAboard) Trade.StandAboard("#99", docked: true, settledPad: false, port: "ceres");
            if (charted) Chart(isOwnLoad);
            if (planned) Hud.ReadHulls(HullsFeed.With());
            Hud.OpenTonight();
            Sent.Clear();
            Wait();
        }

        internal TacSimNightView Page => Hud.NightPage;
        internal TacSimNight Night => Page.Night;
        internal TacSimNightLook Look => Night.LookAt(Hud, TacSimOwnTime.Now);
        /// <summary>All words on the page in one line.</summary>
        internal string Words => Page.Words.Replace('\n', ' ');

        internal static void Wait() => Time.unscaledTime += TacSimKitDesk.HoldSeconds + 0.1f;

        /// <summary>The recorded flights with a full hold, and those with what is aboard, an hour and eleven minutes shorter.</summary>
        internal void Chart(bool isOwnLoad = true)
        {
            string Passage(long secs, int burn) => $@"{{""total_s"":{secs},""burn_t"":{burn},""crew_days"":6}}";
            long less = (71L * 60L + 5L) * Rate;
            string Route(string venue, string body, long secs, int burn) => $@"{{""to"":""{TacSimReference.PortName(venue)}"",""venue"":""{venue}"",""body"":""{body}"",""loaded"":{(isOwnLoad ? Passage(secs - less, burn - 20) : Passage(secs, burn))},""full"":{Passage(secs, burn)}}}";
            var chart = TacSimSolarChartFrame.FromJson(JsonNode.Parse($@"{{""vantage"":{{""port"":""Ceres Freeport"",""body"":""ceres"",""hull"":""Dray"",""load"":""{(isOwnLoad ? "aboard" : "full")}""}},""bodies"":[],
                ""routes"":[{Route("stickney", "phobos", 462_258L, 56)},{Route("luna", "luna", 396_000L, 49)}]}}"));
            Hud.SolarMap.ApplyChartFrame(chart);
            Trade.ObserveSkyChart(chart);
        }

        internal void Feed(JsonNode frame)
        {
            Trade.ApplyPortTradeFeed(frame);
            Hud.DrawTerminal();
        }

        /// <summary>The plan of the ship with these orders filed.</summary>
        internal void Files(string state, params JsonNode[] steps)
        {
            var plan = HullsFeed.Plan(state, 0, steps);
            plan["next_step_id"] = JsonNode.FromLong(steps.Length + 1);
            Hud.ReadHulls(HullsFeed.With(plan));
            Hud.DrawTerminal();
        }

        /// <summary>The time goes on, and the page looks at the clock.</summary>
        internal void At(long utc)
        {
            TacSimOwnTime.NowForTests = utc;
            Time.unscaledTime += 2f;
            Page.Follow();
        }

        /// <summary>A run for the night, and the hour when the player is back.</summary>
        internal NightRig Picks(string run = IceToStickney, string hour = null)
        {
            if (hour != null) Type(Page.HourField, hour);
            Page.Pick(run);
            return this;
        }

        internal static void Type(TacSimKitField field, string words) => field.Input.onValueChanged.Invoke(words);
        internal T Part<T>(string name) where T : Component => Hud.GetComponentsInChildren<T>(true).First(one => one.name == name);
        internal void Press(string name) => Part<Button>(name).onClick.Invoke();
        internal void Arrives(string arrival) => Press($"NightArrive_{arrival}");
        internal bool IsOn(string arrival) => Part<Button>($"NightArrive_{arrival}").interactable;
        internal string ArrivalWord(string arrival) => Part<Button>($"NightArrive_{arrival}").GetComponentInChildren<Text>().text;
        internal bool CanAdd => Page.Add.Button.interactable;

        internal void AddIt()
        {
            Wait();
            Assert.IsTrue(CanAdd, $"the button is off: {Page.Words}");
            Page.Add.Button.onClick.Invoke();
        }

        /// <summary>The orders of the page, as single commands would file them now.</summary>
        internal string[] Lines => Look.Orders.Select(order => order.Typed).ToArray();

        public void Dispose()
        {
            TacSimSecondPress.DropWaiting();
            UnityEngine.Object.DestroyImmediate(_root);
        }
    }
}
