using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace TacSim.Tests
{
    /// <summary>
    /// The buttons and lists of the trade desks (review 53a, unit T-2). The words come from the server's own source,
    /// so a sentence that changes there fails here. The web's twins are in `web/src/lib/tacsim/boardsAndDesks.test.ts`
    /// and `web/src/components/TacsimPortModals.test.ts`.
    /// </summary>
    public sealed class TacSimDeskButtonsTests
    {
        private GameObject _root;
        private readonly List<string> _sent = new List<string>();
        private TacSimHudController _hud;

        [SetUp]
        public void Rest()
        {
            TacSimSecondPress.DropWaiting();
            _sent.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            TacSimSecondPress.DropWaiting();
            if (_root != null) Object.DestroyImmediate(_root);
        }

        private TacSimEconomyPanels Open(TradeTerminalTab tab, TacSimTradeAndShipState trade, params string[] lines)
        {
            _root = new GameObject("DeskButtonsRoot");
            _hud = _root.AddComponent<TacSimHudController>();
            _hud.BuildHud();
            _hud.ShowLoginOverlay(false);
            _hud.OnCommandSubmitted += _sent.Add;
            _hud.BindTradeState(trade);
            _hud.OpenTradeAndSailingModal("EXCHANGE", openSailingTab: false);
            _hud.SwitchTradeTerminalTab(tab, autoQuery: false);
            _hud.EconomyPanels.ShowTabLog(tab, lines);
            _sent.Clear();
            return _hud.EconomyPanels;
        }

        private static TacSimTradeAndShipState Trade(string venue = "ceres", string more = "", string listings = "")
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(Feed(venue, more, listings));
            return trade;
        }

        private static JsonNode Feed(string venue, string more = "", string listings = "", string items = "") => JsonNode.Parse($@"{{
            ""enabled"": true, ""venue"": ""{venue}"", ""credits_minor"": 10000000, ""balance_text"": ""100,000.00cr"" {more},
            ""listings"": [{listings}],
            ""ship"": {{ ""hull_id"": ""#77"", ""hull_name"": ""Lark"", ""docked"": true, ""port"": ""{ShippedLane.Ports[venue].Entry}"",
                ""stowage"": {{ ""cargo_kg"": 0, ""cargo_limit_kg"": 100000, ""cargo_l"": 0, ""cargo_limit_l"": 120000, ""items"": [{items}] }} }}
        }}");

        [Test]
        public void TheQuestFilter_AsksTheChosenBoard()
        {
            var panels = Open(TradeTerminalTab.Jobs, Trade());
            string done = string.Join(",", new[]
            {
                "guide_01_coop_enroll", "guide_02_provisions_fuel", "guide_03_metals_delivery", "guide_04_return_haul",
                "guide_05_refit_prospector", "guide_06_surface_mining", "guide_07_sell_mined_ore"
            }.Select(q => $@"{{ ""key"": ""tacsim.quests.guided_onboarding/quest.{q}"", ""title"": ""S"" }}"));
            _hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(
                $@"{{ ""schema"": 1, ""active"": [], ""available"": [], ""completed"": [{done}] }}")));
            Assert.IsTrue(panels.SetJobsVenueForTests("stickney"));
            _sent.Clear();
            Assert.IsTrue(panels.TriggerJobsQuestFilterForTests());
            Assert.AreEqual(@"{""venue"":""stickney"",""kind"":""haul""}", panels.BoardAskedForTests, "B-265");
            CollectionAssert.IsEmpty(_sent);
        }

        [Test]
        public void AVolumeAndADayCount_HaveTheirDecimal()
        {
            // A digit from 1 to 9 in a format is printed as it stands: 32.4 days read 321d.
            string runtime = Path.Combine(Path.GetDirectoryName(TacSimDeadControlTests.RepoPath("unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimUnitDesignerView.cs")), "..");
            foreach (string file in Directory.GetFiles(runtime, "*.cs", SearchOption.AllDirectories))
                Assert.IsFalse(Regex.IsMatch(File.ReadAllText(file), @":[#0,]*\.[#0]*[1-9]\d*\}"), $"B-269: {Path.GetFileName(file)}");
        }

        [Test]
        public void ADepartureTooFarAway_IsNoDeparture()
        {
            Assert.IsFalse(TacSimEconomyParsers.TryNormalizeDepartAtToken("+99999999999h", out _), "B-274");
            Assert.IsFalse(TacSimEconomyParsers.TryNormalizeDepartUntilToken("+99999999999h", out _), "B-274");
            Assert.IsTrue(TacSimEconomyParsers.TryNormalizeDepartAtToken("+5h", out _));
        }

        [Test]
        public void ACardNamesThePortHere()
        {
            Assert.AreEqual("Ceres Freeport", Trade(more: @", ""port_name"": ""Ceres Freeport""").PortHereName, "B-277");
            Assert.AreEqual("Occator Pad", Trade(more: @", ""port_name"": ""Occator Pad""").PortHereName, "the server's own name comes first");
            Assert.AreEqual("Ceres Freeport", Trade().PortHereName, "an older server names no port");
            string source = File.ReadAllText(TacSimDeadControlTests.RepoPath("unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs"));
            Assert.IsFalse(Regex.IsMatch(source, @"\b(?:origin|local)Port(?:Name)? = [^;]*\b(?:ActiveVenue|ShipDockedPort)\b"), "a card shows the port's id");
        }

        [Test]
        public void NumbersHaveADecimalPoint_OnAGermanComputer()
        {
            var own = CultureInfo.CurrentCulture;
            var ofThreads = CultureInfo.DefaultThreadCurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("de-DE");
                Assert.AreEqual("1,2x Yard", $"{1.2:0.##}x Yard");
                typeof(TacSimGameCoordinator).GetMethod("WriteNumbersOneWay", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null);
                Assert.AreEqual("1.2x Yard", $"{1.2:0.##}x Yard", "B-278");
                Assert.AreSame(CultureInfo.InvariantCulture, CultureInfo.DefaultThreadCurrentCulture);
            }
            finally
            {
                CultureInfo.CurrentCulture = own;
                CultureInfo.DefaultThreadCurrentCulture = ofThreads;
            }
        }
    }
}
