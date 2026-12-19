using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimWaveOASalvageDeskTests
    {
        private GameObject _root;
        private TacSimHudController _hud;
        private TacSimEconomyPanels _panels;
        private TacSimTradeAndShipState _trade;
        private readonly List<string> _dispatched = new List<string>();

        [SetUp]
        public void SetUp()
        {
            _dispatched.Clear();
            _root = new GameObject("WaveOATestRoot");
            _trade = new TacSimTradeAndShipState();
            _trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""port_name"": ""Ceres Freeport"",
                ""credits_minor"": 3000000,
                ""balance_text"": ""30,000.00cr"",
                ""ship"": { ""hull_id"": ""#42"", ""name"": ""Slack Water"", ""hull_class"": ""Dray"", ""docked"": true }
            }"));

            _hud = _root.AddComponent<TacSimHudController>();
            _hud.OnCommandSubmitted += cmd => _dispatched.Add(cmd);
            _hud.BuildHud();
            _hud.BindTradeState(_trade);
            _hud.SwitchTradeTerminalTab(TradeTerminalTab.Jobs, autoQuery: false);
            _panels = _hud.EconomyPanels;
        }

        [TearDown]
        public void TearDown()
        {
            if (_root != null) Object.DestroyImmediate(_root);
        }

        [Test]
        public void Formatters_AndSanitizer_SupportAllWaveOASalvageVerbs()
        {
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+salvage"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+salvage/forsale"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+salvage/inspect #801"));

            Assert.AreEqual("+salvage/claim #801", TacSimEconomyParsers.FormatSalvageClaimCommand("801", false));
            Assert.AreEqual("+salvage/claim #801 go", TacSimEconomyParsers.FormatSalvageClaimCommand("#801", true));
            Assert.AreEqual("+salvage/contest #801", TacSimEconomyParsers.FormatSalvageContestCommand("801", "", false));
            Assert.AreEqual("+salvage/contest #801=procedure go", TacSimEconomyParsers.FormatSalvageContestCommand("801", "procedure", true));
            Assert.AreEqual("+salvage/contest #801=right", TacSimEconomyParsers.FormatSalvageContestCommand("#801", "right", false));
            Assert.AreEqual("+salvage/inspect #801", TacSimEconomyParsers.FormatSalvageInspectCommand("801"));
            Assert.AreEqual("+salvage/report #801=Maren go", TacSimEconomyParsers.FormatSalvageReportCommand("#801", "Maren", true));
            Assert.AreEqual("+salvage/report occator=#801 registry", TacSimEconomyParsers.FormatSalvageRegistryLogCommand("occator", "#801"));
            Assert.AreEqual("+salvage/authorize #801=Maren until=1800000000 go", TacSimEconomyParsers.FormatSalvageAuthorizeCommand("801", "Maren", 1800000000L, true));
            Assert.AreEqual("+salvage/authorize occator/A1=Maren", TacSimEconomyParsers.FormatSalvageAuthorizeCommand("occator/A1", "Maren", null, false));
            Assert.AreEqual("+salvage/ask occator/A1 go", TacSimEconomyParsers.FormatSalvageAskConsentCommand("occator/A1", true));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatSalvageAskConsentCommand("invalid", true));
            Assert.AreEqual("+salvage/refuse occator/A1=Vex go", TacSimEconomyParsers.FormatSalvageRefuseConsentCommand("occator/A1", "Vex", true));
            Assert.AreEqual("+salvage/retrieve #801=ceres fee=450 go", TacSimEconomyParsers.FormatSalvageRetrieveCommand("801", "ceres", 450, true));
            Assert.AreEqual("+salvage/buy #904", TacSimEconomyParsers.FormatSalvageBuyCommand("904", false));
            Assert.AreEqual("+salvage/buy #904 go", TacSimEconomyParsers.FormatSalvageBuyCommand("#904", true));
        }

        [Test]
        public void JobsTab_ParsesAndRendersSalvageClaimsUsedHullsAndDispatchesCommands()
        {
            var lines = new List<string>
            {
                "#801 the Dust Devil — recovered at Occator Crater, in the Slack Water's bay; a claim owed; custodian, you hold evidence.",
                "#802 the Iron Moth — recovered at Ceres Halo, in the Red Kite's bay; filed as contract #44, its window closing in 12 days, 1 contest(s); answers for the title.",
                "Hulls for sale by the recovery houses:",
                "  #904  Dray-P, restored by Tycho Mutual at Ceres Freeport: 18500.00cr.",
                "You read the Dust Devil's black box: 04-12 08:15 disabled by overload. What you read is your evidence of its recovery.",
                "Tycho Mutual sells the Dray-P, berthed in its workshop at Ceres Freeport, for 18500.00cr. Her title passes to you at the next settlement; she stays berthed until you stow her. Add go to buy her."
            };
            _panels.IngestTabEchoLines(TradeTerminalTab.Jobs, lines);

            var desk = _panels.LatestSalvageDesk;
            Assert.IsTrue(desk.HasData);
            Assert.AreEqual(2, desk.Claims.Count);
            Assert.IsFalse(desk.Claims[0].IsFiled);
            Assert.IsTrue(desk.Claims[0].IsCustodian);
            Assert.IsTrue(desk.Claims[0].HoldsEvidence);
            Assert.IsTrue(desk.Claims[1].IsFiled);
            Assert.AreEqual("44", desk.Claims[1].ContractId);
            Assert.AreEqual(1, desk.Claims[1].ContestCount);
            Assert.AreEqual(1, desk.ForSaleHulls.Count);
            Assert.AreEqual("904", desk.ForSaleHulls[0].HullId);
            Assert.AreEqual("18500.00cr", desk.ForSaleHulls[0].PriceText);
            Assert.AreEqual("Dust Devil", desk.BlackBoxHullName);
            StringAssert.Contains("[USED HULL", _panels.SalvageDeskSummarySnapshot.Replace("Used ", "[USED HULL "));
            StringAssert.Contains("Claim #801", _panels.SalvageDeskSummarySnapshot);

            Assert.IsTrue(_panels.TriggerSalvageBuyForTests("904", confirm: true));
            Assert.IsTrue(_panels.TriggerSalvageClaimForTests("801", confirm: true));
            Assert.IsTrue(_panels.TriggerSalvageContestForTests("802", "procedure", confirm: true));
            Assert.IsTrue(_panels.TriggerSalvageRetrieveForTests("801", "ceres", 450, confirm: true));
            Assert.IsTrue(_panels.TriggerSalvageAuthorizeForTests("occator/A1", "Maren", null, confirm: true));
            Assert.IsTrue(_panels.TriggerSalvageConsentForTests("occator/A1", "", confirm: true));
            Assert.IsTrue(_panels.TriggerSalvageConsentForTests("occator/A1", "Vex", confirm: true));
            Assert.IsTrue(_panels.TriggerSalvageReportForTests("801", "Maren", confirm: true));

            CollectionAssert.AreEqual(new[]
            {
                "+salvage/buy #904 go",
                "+salvage/claim #801 go",
                "+salvage/contest #802=procedure go",
                "+salvage/retrieve #801=ceres fee=450 go",
                "+salvage/authorize occator/A1=Maren go",
                "+salvage/ask occator/A1 go",
                "+salvage/refuse occator/A1=Vex go",
                "+salvage/report #801=Maren go"
            }, _dispatched);
        }
    }
}
