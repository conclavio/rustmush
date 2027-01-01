using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Space;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>The shipped lane, for tests of what a port clears a ship for.</summary>
    internal static class ShippedLane
    {
        internal static string Rust(string path) => File.ReadAllText(TacSimDeadControlTests.RepoPath("crates/" + path));

        /// <summary>Each port's entry, its name, and the venue words of the ports that it clears for.</summary>
        internal static readonly Dictionary<string, (string Entry, string Name, List<string> Clears)> Ports = Read();

        private static Dictionary<string, (string, string, List<string>)> Read()
        {
            JsonNode entries = JsonNode.Parse(Rust("tacsim/content/lane/ceres_phobos.json"))["entries"];
            var ports = new Dictionary<string, (string, string, List<string>)>();
            foreach (var entry in entries.AsObject())
            {
                if (entry.Value.Str("kind", string.Empty) != "port") continue;
                JsonNode def = entry.Value["def"];
                string name = entries[def.Str("location", string.Empty)]["def"].Str("label", string.Empty);
                ports[def.Str("venue", string.Empty)] = (entry.Key, name, def["routes"].AsObject().Select(route => route.Key).ToList());
            }
            return ports;
        }

        /// <summary>With a full hold, each passage takes 4.1 days, but for one hour to the sites of Ceres. Two people are aboard her now.</summary>
        internal static TacSimSolarChartFrame Chart(string venue)
        {
            var chart = new TacSimSolarChartFrame { Vantage = new SolarChartVantage { Port = Ports[venue].Name, IsAboard = true } };
            foreach (string to in Ports[venue].Clears)
            {
                bool near = venue == "ceres" && to != "stickney" && to != "luna" && to != "rheasilvia";
                chart.Routes.Add(new SolarChartRoute
                {
                    To = Ports[to].Name,
                    Venue = to,
                    Loaded = new SolarChartPassage { TotalSeconds = near ? 3000 : 300000, BurnTonnes = near ? 1 : 40, CrewDays = near ? 2 : 8 },
                    Full = new SolarChartPassage { TotalSeconds = near ? 3601 : 356451, BurnTonnes = near ? 1 : 50, CrewDays = near ? 1 : 5 }
                });
            }
            return chart;
        }

        /// <summary>The state with the sky chart of the port where its ship is docked, or of the port it is at.</summary>
        internal static TacSimTradeAndShipState Charted(this TacSimTradeAndShipState trade)
        {
            string at = TacSimTradeAndShipState.VenueNamed(
                !string.IsNullOrEmpty(trade.ShipDockedPort) ? trade.ShipDockedPort : trade.ActiveVenue, out _);
            if (at.Length > 0) trade.ObserveSkyChart(Chart(at));
            return trade;
        }
    }

    /// <summary>
    /// The boards and the desks (review 53a, unit TD-3). The words come from the server's own source,
    /// so a sentence that changes there fails here. The web's twin is `web/src/lib/tacsim/boardsAndDesks.test.ts`.
    /// </summary>
    public sealed class TacSimBoardsAndDesksTests
    {
        private static readonly string Services = ShippedLane.Rust("mush-market/src/services.rs");
        private static readonly string Wages = ShippedLane.Rust("tacsim/src/detachment/crew/wages.rs");
        private static readonly string History = ShippedLane.Rust("mush-market/src/history.rs");
        private static readonly string Bulletin = ShippedLane.Rust("tacsim/src/port/bulletin.rs");
        private static readonly string Take = One(Services, @"JOB_TAKE: &str = ""([^""]+)""");
        private static readonly string Hire =
            One(Wages, @"BOARD_SUBJECT: &str = ""([^""]+)""").Replace("{rank}", "rating").Replace("{duties}", "mining, technician");
        private GameObject _root;

        [TearDown]
        public void TearDown()
        {
            if (_root != null) Object.DestroyImmediate(_root);
        }

        private static string One(string source, string pattern)
        {
            var found = Regex.Match(source, pattern);
            Assert.IsTrue(found.Success, $"the server no longer says {pattern}");
            return found.Groups[1].Value;
        }

        private TacSimHudController Hud(List<string> sent, TacSimTradeAndShipState trade)
        {
            _root = new GameObject("BoardsAndDesksRoot");
            var hud = _root.AddComponent<TacSimHudController>();
            hud.BuildHud();
            hud.OnCommandSubmitted += sent.Add;
            hud.BindTradeState(trade);
            return hud;
        }

        private static TacSimTradeAndShipState At(string venue, string ship = "", string listings = "", string bulletins = "", long credits = 100000000L)
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{
                ""enabled"": true, ""venue"": ""{venue}"", ""port_name"": ""{ShippedLane.Ports[venue].Name}"",
                ""balance_minor"": {credits}, ""balance_text"": ""1.00cr"", ""credits_minor"": {credits},
                ""listings"": [{listings}],
                ""ship"": {{ ""hull_id"": ""#77"", ""docked"": true, ""port"": ""{ShippedLane.Ports[venue].Entry}"", ""stowage"": {{
                    ""vault_id"": 41, ""cargo_kg"": 0, ""cargo_limit_kg"": 100000, ""cargo_l"": 0, ""cargo_limit_l"": 120000,
                    ""items"": [], ""supplies"": [] {ship} }} }},
                ""market_bulletins"": {{ ""published_ic_day"": 0, ""by_good"": {{ {bulletins} }} }}
            }}"));
            return trade;
        }

        private static string Ask(int id, string good, int qty, long price) => $@"{{ ""id"": {id}, ""side"": ""ask"", ""good"": ""{good}"",
            ""good_label"": ""{good}"", ""available_qty"": {qty}, ""unit_price_minor"": {price}, ""funded"": true }}";

        [Test]
        public void APortIsKnownByItsWholeName()
        {
            CollectionAssert.AreEquivalent(ShippedLane.Ports.Keys, TacSimTradeAndShipState.Venues.Select(v => v.Id), "B-082");
            foreach (var port in ShippedLane.Ports)
            {
                foreach (string words in new[] { port.Key, port.Value.Name, port.Value.Entry, port.Value.Name.ToUpperInvariant() })
                    Assert.AreEqual(port.Key, TacSimTradeAndShipState.VenueNamed(words, out _), words);
            }
            foreach (string part in new[] { "freeport", "The Commons", "Vesta", "" })
                Assert.IsEmpty(TacSimTradeAndShipState.VenueNamed(part, out _), part);
        }

        [Test]
        public void AHistoryIsWeighedAgainstThePricesHereOnlyWhenItIsOfThisPort()
        {
            var trade = At("ceres", listings: Ask(9, "metals", 50, 15000L) + "," + Ask(10, "volatiles", 50, 5000L));
            var hud = Hud(new List<string>(), trade);
            var panels = hud.EconomyPanels;
            panels.SelectHistoryGoodForTests("metals");
            var metals = BookFeed.List(BookFeed.Weeks("metals", "metal concentrate", 15000, null, (20000, 18000), (20000, 18000)));
            BookFeed.Give(panels, TradeTerminalTab.History, ("market_history", metals));
            StringAssert.Contains("-25% vs 24w", panels.HistoryLiveSummarySnapshot);
            StringAssert.Contains("metal concentrate at Ceres Freeport", panels.HistorySparkSummarySnapshot);

            // Another good's average is not this one's.
            panels.SelectHistoryGoodForTests("volatiles");
            StringAssert.Contains("Ask <b>50.00cr</b>", panels.HistoryLiveSummarySnapshot);
            StringAssert.DoesNotContain("vs 24w", panels.HistoryLiveSummarySnapshot, "B-097");
        }

        [Test]
        public void TheListsOfTheWorksScrollInAllTheHeightThatIsLeft()
        {
            var hud = Hud(new List<string>(), At("ceres"));
            var panel = (RectTransform)_root.GetComponentsInChildren<Transform>(true).First(t => t.name == "IndustryOrderCardsPanel");
            var replies = (RectTransform)_root.GetComponentsInChildren<Transform>(true).First(t => t.name == "IndustryViewport");
            foreach (var scroll in hud.EconomyPanels.IndustryTabBody.GetComponentsInChildren<ScrollRect>(true))
                Assert.AreEqual(28f, scroll.scrollSensitivity, $"B-099: {scroll.name}");
            foreach (string name in new[] { "IndustryOrderCardsPanel", "IndustryCatalogPanel" })
                Assert.IsTrue(_root.GetComponentsInChildren<Transform>(true).First(t => t.name == name)
                    .GetComponentInChildren<VerticalLayoutGroup>(true).childControlHeight, $"B-099: {name}");

            var catalog = (RectTransform)panel.parent.Find("IndustryCatalogPanel");
            void TheLowerListHasTheHeight()
            {
                Assert.AreEqual((0f, 1f), (catalog.anchorMin.y, catalog.anchorMax.y), "B-099");
                Assert.AreEqual((0f, 0f), (replies.anchorMin.y, replies.anchorMax.y), "the server's words keep a strip below");
                Assert.Greater(catalog.offsetMin.y, replies.offsetMax.y);
            }
            hud.EconomyPanels.SetBenchOpen(true);
            hud.EconomyPanels.ShowWorks();
            Assert.IsTrue(catalog.gameObject.activeSelf && panel.gameObject.activeSelf);
            Assert.AreEqual((1f, 1f), (panel.anchorMin.y, panel.anchorMax.y), "the desks hang from the top");
            Assert.Greater(panel.offsetMin.y, catalog.offsetMax.y, "the desks stand over the catalog");
            TheLowerListHasTheHeight();
            hud.EconomyPanels.SetBenchOpen(false);
            hud.EconomyPanels.ShowWorks();
            Assert.IsTrue(catalog.gameObject.activeSelf && !panel.gameObject.activeSelf);
            TheLowerListHasTheHeight();
        }

    }
}
