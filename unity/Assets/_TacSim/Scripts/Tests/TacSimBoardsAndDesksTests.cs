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

        /// <summary>Two people are aboard, and each passage takes 4.1 days, but for one hour to the sites of Ceres.</summary>
        internal static TacSimSolarChartFrame Chart(string venue)
        {
            var chart = new TacSimSolarChartFrame { Vantage = new SolarChartVantage { Port = Ports[venue].Name, Occupants = 2 } };
            foreach (string to in Ports[venue].Clears)
            {
                bool near = venue == "ceres" && to != "stickney" && to != "luna" && to != "rheasilvia";
                chart.Routes.Add(new SolarChartRoute
                {
                    To = Ports[to].Name,
                    Venue = to,
                    Loaded = new SolarChartPassage { TotalSeconds = near ? 3601 : 356451, BurnTonnes = near ? 1 : 50, CrewDays = near ? 2 : 10 }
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
    /// The boards, the desks and the planners (review 53a, unit TD-3). The words come from the server's own source,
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
            TacSimFeatureSwitches.SetTradeLoopsForTests(false);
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

        private static Button Find(GameObject root, string label) =>
            root.GetComponentsInChildren<Button>(true).FirstOrDefault(b => b.GetComponentInChildren<Text>(true)?.text == label);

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

        /// <summary>The state in a room of a ship docked at `venue`: no venue, no listings, and no quote is of this port.</summary>
        private static TacSimTradeAndShipState Aboard(string venue, string ship = "", string bulletins = "")
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{
                ""enabled"": true, ""venue"": null, ""port_name"": null, ""aboard_docked_port"": ""{ShippedLane.Ports[venue].Name}"",
                ""balance_minor"": 100000000, ""balance_text"": ""1.00cr"", ""listings"": [],
                ""ship"": {{ ""hull_id"": ""#77"", ""docked"": true, ""port"": ""{ShippedLane.Ports[venue].Entry}"", ""stowage"": {{
                    ""vault_id"": 41, ""cargo_kg"": 0, ""cargo_limit_kg"": 100000, ""cargo_l"": 0, ""cargo_limit_l"": 120000,
                    ""items"": [], ""supplies"": [] {ship} }} }},
                ""market_bulletins"": {{ ""published_ic_day"": 0, ""by_good"": {{ {bulletins} }} }}
            }}"));
            return trade;
        }

        private static string Ask(int id, string good, int qty, long price) => $@"{{ ""id"": {id}, ""side"": ""ask"", ""good"": ""{good}"",
            ""good_label"": ""{good}"", ""available_qty"": {qty}, ""unit_price_minor"": {price}, ""funded"": true }}";

        private static string Quote(string venue, string side, long price, int qty) => $@"{{ ""venue"": ""{venue}"", ""port_id"": ""{venue}"",
            ""port_name"": ""{ShippedLane.Ports[venue].Name}"", ""best_{side}_minor"": {price}, ""best_{side}_qty"": {qty}, ""is_current_port"": false }}";

        [Test]
        public void APersonForHireGetsACardWithAPageButton()
        {
            string[] Listing(string name) => new[]
            {
                $"Crew: {Hire}. Pays 10.00cr to open.",
                Take.Replace("{term}", "a daily wage").Replace("{poster}", name)
                    .Replace("{take}", One(Wages, @"BOARD_TAKE: &str = ""([^""]+)""").Replace("{name}", name))
            };
            var lines = Listing("Mara Vale").Concat(Listing("Mara Quint")).ToList();
            var cards = TacSimEconomyParsers.ParseJobBoardLines(lines);
            CollectionAssert.AreEqual(new[] { "PAGE page Mara Vale=", "PAGE page Mara Quint=" }, cards.Select(c => $"{c.PrimaryLabel} {c.PrimaryCommand}"), "B-060");
            Assert.AreEqual(Hire, cards[0].Subject);

            // The server marks no page as its offer. A command that it did not mark still draws no card.
            Assert.IsFalse(TacSimEconomyParsers.IsUnofferedJobLine(lines[1], null), "B-060");
            Assert.IsTrue(TacSimEconomyParsers.IsUnofferedJobLine("  due today; posted by Mara. Take it: +haul/accept 1", null));

            // The button writes the page's first words and sends nothing.
            var sent = new List<string>();
            var hud = Hud(sent, At("ceres"));
            hud.OpenTradeAndSailingModal("CERES EXCHANGE", openSailingTab: false);
            hud.EconomyPanels.IngestTabEchoLines(TradeTerminalTab.Jobs, lines);
            sent.Clear();
            Find(hud.EconomyPanels.JobsTabBody, "PAGE").onClick.Invoke();
            Assert.AreEqual("page Mara Vale=", hud.CurrentChatInputTextForTests);
            Assert.IsEmpty(sent);
            Assert.IsFalse(hud.IsTradePanelOpen, "the terminal stands over the input line");
        }

        [Test]
        public void APortIsKnownByItsWholeName()
        {
            CollectionAssert.AreEquivalent(ShippedLane.Ports.Keys, TacSimTradeAndShipState.Venues.Select(v => v.Id), "B-082");
            foreach (var port in ShippedLane.Ports)
            {
                foreach (string words in new[] { port.Key, port.Value.Name, port.Value.Entry, port.Value.Name.ToUpperInvariant() })
                    Assert.AreEqual(port.Key, TacSimTradeAndShipState.VenueNamed(words, out _), words);
                var ranked = TacSimEconomyParsers.EvaluateAndRankJobCards(
                    TacSimEconomyParsers.ParseJobBoardLines(new[]
                    {
                        $"Haul: carry 10 metal concentrate to {port.Value.Name} (duty 5%). Pays 100.00cr, bond 10.00cr.",
                        "  due today; posted by Station. Take it: +haul/accept 7"
                    }), string.Empty, string.Empty, 0, false, out _);
                Assert.AreEqual((port.Key, port.Value.Name), (ranked[0].Economics.DestinationPortId, ranked[0].Economics.DestinationPortLabel), "B-082");
            }
            foreach (string part in new[] { "freeport", "The Commons", "Vesta", "" })
                Assert.IsEmpty(TacSimTradeAndShipState.VenueNamed(part, out _), part);
            // Two names hold "Freeport", and the job goes to the last one that it names.
            Assert.AreEqual("commons", TacSimTradeAndShipState.LastVenueIn("carry ore from Ceres Freeport to Freeport Commons", out _));
        }

        private static List<string> PlanCommands(TacSimTradeAndShipState trade)
        {
            var landing = TacSimEconomyParsers.BuildLandingTwrAndThrottleOptimizer(trade);
            return new[]
            {
                TacSimEconomyParsers.BuildPortServicesAndReleaseFeeAdvisor(trade).PlanWorkshopPortCommand,
                TacSimEconomyParsers.BuildWorkshopLaborScheduleAdvisor(trade, null).PlanWorkshopCommand,
                TacSimEconomyParsers.BuildCoopDormancyAndReleaseGuard(trade).PlanCeresCommand,
                TacSimEconomyParsers.BuildSurfaceRaiderThreatAdvisor(trade).PlanSafeSiteCommand,
                TacSimEconomyParsers.BuildSpaceInterdictionThreatAdvisor(trade).PlanDirectCommand,
                TacSimEconomyParsers.BuildShipyardHullCommissionScheduler(trade).PlanHeavyYardCommand,
                TacSimEconomyParsers.BuildInterplanetaryCorridorMatrixPlanner(trade).PlanCoreLegCommand,
                TacSimEconomyParsers.BuildOuterSystemArbitragePlanner(trade).PlanTopRunCommand,
                landing.PlanCeresSafeCommand, landing.PlanEcoOrbitalCommand
            }.Where(cmd => !string.IsNullOrEmpty(cmd)).ToList();
        }

        [Test]
        public void APlanButtonNamesOnlyAPortThatThePortHereClearsFor()
        {
            foreach (var port in ShippedLane.Ports)
            {
                // Before the chart of this port is read, no button guesses.
                CollectionAssert.IsEmpty(PlanCommands(At(port.Key)), "B-063");
                foreach (string cmd in PlanCommands(At(port.Key).Charted()))
                    CollectionAssert.Contains(port.Value.Clears, cmd.Split(' ')[1], $"B-063: {port.Key}: {cmd}");
            }
            Assert.AreEqual("+ship/plan ceres", TacSimEconomyParsers.BuildPortServicesAndReleaseFeeAdvisor(At("stickney").Charted()).PlanWorkshopPortCommand);

            // The button is there with its port's name, and it is not there with nothing to plan.
            var hud = Hud(new List<string>(), At("ceres").Charted());
            hud.EconomyPanels.SetProfitAdvisorOpen(true);
            Assert.IsTrue(hud.EconomyPanels.TriggerProfitAdvisorActionForTests("port_svc_plan", string.Empty));
            Assert.IsNotNull(Find(hud.EconomyPanels.IndustryTabBody, "STICKNEY"));
            Object.DestroyImmediate(_root);
            hud = Hud(new List<string>(), At("luna").Charted());
            hud.EconomyPanels.SetProfitAdvisorOpen(true);
            Assert.IsFalse(hud.EconomyPanels.TriggerProfitAdvisorActionForTests("port_svc_plan", string.Empty), "B-063");
            Assert.IsNull(Find(hud.EconomyPanels.IndustryTabBody, "STICKNEY"));
        }

        [Test]
        public void NoButtonOfTheAdvisorPlansToAPortThatThisOneDoesNotClearFor()
        {
            foreach (string at in new[] { "ceres", "stickney", "luna", "occator" })
            {
                var sent = new List<string>();
                var hud = Hud(sent, At(at).Charted());
                hud.EconomyPanels.SetProfitAdvisorOpen(true);
                foreach (var button in hud.EconomyPanels.IndustryTabBody.GetComponentsInChildren<Button>(true).ToList())
                    if (button != null) button.onClick.Invoke();
                foreach (string cmd in sent.Where(line => line.StartsWith("+ship/plan ")))
                    CollectionAssert.Contains(ShippedLane.Ports[at].Clears, cmd.Split(' ')[1], $"B-063: {at}: {cmd}");
                Object.DestroyImmediate(_root);
            }
        }

        [Test]
        public void AStationIsNamedByItsUnitsNumber()
        {
            string commands = ShippedLane.Rust("mush-sim/src/commands.rs"), station = ShippedLane.Rust("mush-sim/src/station.rs");
            string row = One(commands, @"""  (\{\} \(#\{\}\) — `\{station\}` \(\{role\}\)\{mark\})""")
                .Replace("{} (#{})", "Slack Water (#77)").Replace("{station}", "helm").Replace("{role}", "operator").Replace("{mark}", string.Empty);
            string driving = One(station, @"""(You are driving `\{station\}` on \{\} \(#\{\}\)\.)""")
                .Replace("{station}", "helm").Replace("{} (#{})", "Slack Water (#77)");
            var desk = TacSimEconomyParsers.ParseStationLines(new[] { "Your billets:", "  " + row, driving });
            Assert.AreEqual(("+focus #77/helm", "@station/release #77/helm", "@station/cancel #77/helm"),
                (desk.Billets[0].FocusCommand, desk.Billets[0].ReleaseCommand, desk.Billets[0].CancelCommand), "B-080");
            Assert.AreEqual("@station/release #77/helm", TacSimEconomyParsers.FormatStationReleaseCommand(desk.DrivingUnit, desk.DrivingStation), "B-080");
        }

        [Test]
        public void TheNextPortAsksForTheSkyChartAgain()
        {
            _root = new GameObject("ChartRoot");
            var coord = _root.AddComponent<TacSimGameCoordinator>();
            coord.EnsureSubsystems();
            var ws = (TacSim.Net.MushWsClient)typeof(TacSimGameCoordinator)
                .GetField("_ws", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(coord);
            int seq = 0;
            void Panel(string feed, string data)
            {
                ws.InjectSyntheticEnvelope(TacSim.Net.MushProtocol.ParseEnvelope(
                    $@"{{""seq"":{++seq},""ts"":1,""t"":""panel"",""d"":{{""feed"":""{feed}"",""kind"":""keyframe"",""data"":{data}}}}}"));
                ws.PumpMainThread();
            }
            int Asked()
            {
                int asked = 0;
                while (ws.TryDequeueOutbound(out string raw)) if (raw.Contains("\"panel_subscribe\"") && raw.Contains("\"sky.chart\"")) asked++;
                return asked;
            }
            string Docked(string venue) => $@"{{""enabled"":true,""venue"":""{venue}"",""listings"":[],""ship"":{{""hull_id"":""#77"",""docked"":true,""port"":""{ShippedLane.Ports[venue].Entry}""}}}}";
            string ChartOf(string venue) => $@"{{""chart"":{{""bodies"":[],""vantage"":{{""port"":""{ShippedLane.Ports[venue].Name}""}},""routes"":[{string.Join(",",
                ShippedLane.Ports[venue].Clears.Select(to => $@"{{""to"":""{ShippedLane.Ports[to].Name}"",""venue"":""{to}""}}"))}]}}}}";
            ws.InjectSyntheticEnvelope(TacSim.Net.MushProtocol.ParseEnvelope(
                @"{""seq"":0,""ts"":1,""t"":""hello"",""d"":{""proto"":1,""server"":""dev1"",""features"":[""tacsim""],""panels"":[""sky.chart"",""port.trade""]}}"));
            ws.PumpMainThread();
            Panel("sky.chart", ChartOf("ceres"));
            Panel("port.trade", Docked("ceres"));
            Asked();
            Assert.IsTrue(coord.TradeState.ClearsFor("stickney"));
            Panel("port.trade", Docked("luna"));
            Assert.IsFalse(coord.TradeState.ClearsFor("stickney"), "B-063");
            Assert.AreEqual(1, Asked(), "B-063");
            Panel("port.trade", Docked("luna"));
            Assert.AreEqual(0, Asked(), "one question for each port and room");
            // That question was lost. Another room asks again.
            ws.InjectSyntheticEnvelope(TacSim.Net.MushProtocol.ParseEnvelope(
                $@"{{""seq"":{++seq},""ts"":1,""t"":""room"",""d"":{{""id"":""#900"",""name"":""Berth Gallery"",""desc"":"""",""exits"":[],""contents"":[]}}}}"));
            ws.PumpMainThread();
            Asked();
            Panel("port.trade", Docked("luna"));
            Panel("port.trade", Docked("luna"));
            Assert.AreEqual(1, Asked(), "B-063");
            Panel("sky.chart", ChartOf("luna"));
            Assert.IsTrue(coord.TradeState.ClearsFor("titan"), "B-063");

            // The question tells the venue of a history, and the coordinator notes each one that is sent.
            coord.RecordOutboundPendingParsers("+market/history tacsim:metals market=stickney", isSilent: false);
            coord.Hud.EconomyPanels.HistoryReply.Ingest(Heading("metal concentrate"));
            Assert.AreEqual("stickney", coord.Hud.EconomyPanels.HistoryReply.VenueId, "B-097");
        }

        [Test]
        public void TheOreOfAnotherPortIsJudgedByNoCeresBuyer()
        {
            string ore = Quote("ceres", "bid", 7000L, 240) + "," + Quote("stickney", "bid", 6000L, 40);
            var away = TacSimEconomyParsers.BuildVendorOreIntakeSaturationAdvisor(WithHold(At("kerwan", bulletins: $@"""metal_ore"": [{ore}]"), 86));
            Assert.AreEqual(("sold_elsewhere", 0, 0), (away.Status, away.OverflowCount, away.TotalOverflowTonnes), "B-068");
            Assert.AreEqual("86t Metal Ore: Ceres Freeport pays 70cr/t for 240t.", away.AdvisoryNote);
            Assert.AreEqual("+market/depth tacsim:metal_ore market=ceres", away.TopAttentionRow.DepthCommand);
            Assert.AreEqual("86t Metal Ore: no bid is known.",
                TacSimEconomyParsers.BuildVendorOreIntakeSaturationAdvisor(WithHold(At("kerwan"), 86)).AdvisoryNote);
            Assert.AreEqual("overflow_blocked", TacSimEconomyParsers.BuildVendorOreIntakeSaturationAdvisor(WithHold(At("ceres"), 86)).Status);
            // Aboard a ship docked at Ceres their board is not read, so a missing bid says nothing there either.
            var home = TacSimEconomyParsers.BuildVendorOreIntakeSaturationAdvisor(WithHold(Aboard("ceres", bulletins: $@"""metal_ore"": [{ore}]"), 86));
            Assert.AreEqual(("sold_elsewhere", 0, "86t Metal Ore: Ceres Freeport pays 70cr/t for 240t."), (home.Status, home.OverflowCount, home.AdvisoryNote), "B-068");
        }

        private static TacSimTradeAndShipState WithHold(TacSimTradeAndShipState trade, int ore)
        {
            trade.CargoLots.Add(new HoldCargoLot { GoodId = "metal_ore", Label = "metal ore, run-of-mine", Quantity = ore });
            return trade;
        }

        [Test]
        public void NoFuelIsOfferedWhereNobodySellsIt()
        {
            string board = $@"""propellant"": [{Quote("luna", "ask", 3000L, 90)}, {Quote("ceres", "ask", 4000L, 90)}], ""provisions"": [{Quote("ceres", "ask", 1000L, 90)}]";
            string empty = @", ""tank_kg"": 0, ""tank_limit_kg"": 80000, ""stores_days"": 0, ""stores_limit_days"": 120";
            var plan = TacSimEconomyParsers.BuildFuelBunkeringAdvisor(At("ahuna", empty, bulletins: board).Charted());
            Assert.AreEqual(("not_sold_here", "", "", "+ship/plan ceres"),
                (plan.Verdict, plan.BuyFuelCommand, plan.BuyStoresCommand, plan.PlanCheapestFuelPortCommand), "B-075");
            // Ceres is one passage away, and Luna is cheaper but further off.
            Assert.AreEqual("No fuel is sold here. Ceres Freeport asks 40cr/t. No stores are sold here. Ceres Freeport asks 10cr/day.", plan.AdvisoryNote);
            StringAssert.Contains("No bulletin names a port that sells it.", TacSimEconomyParsers.BuildFuelBunkeringAdvisor(At("ahuna", empty)).AdvisoryNote);

            string asks = Ask(1, "propellant", 200, 4000L) + "," + Ask(2, "provisions", 200, 1000L);
            var full = TacSimEconomyParsers.BuildFuelBunkeringAdvisor(At("ceres", empty.Replace(@"""tank_kg"": 0", @"""tank_kg"": 80000"), asks));
            Assert.AreEqual(("stores_short", "", "+market/buy provisions 120"), (full.Verdict, full.BuyFuelCommand, full.BuyStoresCommand), "B-075");
            Assert.AreEqual("The tank is full (80/80t). Stores need 120 crew-days (1,200cr).", full.AdvisoryNote);
            Assert.AreEqual("+market/buy propellant 80", TacSimEconomyParsers.BuildFuelBunkeringAdvisor(At("ceres", empty, asks)).BuyFuelCommand);
        }

        [Test]
        public void AboardTheFuelCardReadsTheDockedPortsOwnBulletin()
        {
            string empty = @", ""tank_kg"": 0, ""tank_limit_kg"": 80000, ""stores_days"": 0, ""stores_limit_days"": 120";
            foreach (string venue in new[] { "ceres", "luna" })
            {
                string board = $@"""propellant"": [{Quote(venue, "ask", 4000L, 90)}, {Quote("stickney", "ask", 4100L, 90)}], ""provisions"": [{Quote(venue, "ask", 1000L, 90)}]";
                var sold = TacSimEconomyParsers.BuildFuelBunkeringAdvisor(Aboard(venue, empty, board).Charted());
                // Buying needs the exchange, and a ship's rooms have none.
                Assert.AreEqual(("bunker_now", "", "", ""),
                    (sold.Verdict, sold.BuyFuelCommand, sold.BuyStoresCommand, sold.PlanCheapestFuelPortCommand), $"B-075: {venue}");
                StringAssert.Contains("Cheap local propellant (40cr/t)", sold.AdvisoryNote, "B-075");
                StringAssert.Contains("The exchange that sells it is ashore.", sold.AdvisoryNote, "B-075");
            }
            var unread = TacSimEconomyParsers.BuildFuelBunkeringAdvisor(Aboard("luna", empty, $@"""propellant"": [{Quote("deimos", "ask", 3000L, 90)}]").Charted());
            Assert.AreEqual(("not_read", "", "The prices here are not read: only a port's exchange shows them."),
                (unread.Verdict, unread.PlanCheapestFuelPortCommand, unread.AdvisoryNote), "B-075");
        }

        [Test]
        public void InstrumentBoardsHaveOnePriceOnEachCard()
        {
            var goods = new TacSimTradeAndShipState().GoodsCatalog;
            long Price(string id) => goods.Find(g => g.Id == id).ReferencePriceCr * 100L;
            long blank = 2L * Price("structural_alloys") + Price("instrument_boards");
            long pair = blank + 2L * Price("instrument_boards");
            Assert.AreEqual(pair, TacSimEconomyParsers.BuildRelayServiceTariffAdvisor(null).PairInputBomMinor, "B-076");
            var relay = TacSimEconomyParsers.BuildRelayManufacturingAdvisor(null);
            Assert.AreEqual((blank, pair), (relay.BlankCraftInputMinor, relay.PairTotalChainInputMinor), "B-076");
            Assert.AreEqual(4L * Price("instrument_boards") + 2L * Price("strategic_ore"),
                TacSimEconomyParsers.BuildGovernedCoreDieChainAdvisor(null).Rows[2].DieChainBomMinor, "B-076");

            // Every reference price is the goods table's own, and a good without one is not priced.
            var trade = At("ceres");
            foreach (var good in goods) trade.CargoLots.Add(new HoldCargoLot { GoodId = good.Id, Label = good.Label, Quantity = 1 });
            var customs = TacSimEconomyParsers.BuildPolityCustomsDutyAdvisor(trade);
            foreach (var row in customs.Rows) Assert.AreEqual(Price(row.GoodSlug), row.CatalogRefUnitMinor, $"B-076: {row.GoodSlug}");
            Assert.AreEqual(goods.Count(g => !g.Id.StartsWith("tacsim.hull_kit.")), customs.Rows.Count);
            StringAssert.Contains("tacsim.hull_kit.dray", customs.AdvisoryNote);
        }

        private static readonly string[] BayWithAPart =
        {
            "Phoenix (#77) stands in a workshop.",
            "  Condition: damaged.",
            "  replace radar                          480.00cr  4h00",
            "    the part                             2500.00cr  from the workshop's stores",
            "  all                                    2980.00cr  4h00"
        };

        [Test]
        public void TheSavingAtAnotherPortCountsLaborAlone()
        {
            var bay = TacSimEconomyParsers.ParseBayLines(BayWithAPart);
            var card = TacSimEconomyParsers.BuildPortServicesAndReleaseFeeAdvisor(At("ceres"), bay);
            Assert.AreEqual((48000L, 40000L, 8000L), (card.LaborQuoteMinor, card.StickneyLaborMinor, card.StickneyLaborSavingsMinor), "B-077");
            Assert.AreEqual("Save 80cr @ Stickney", card.StatusLabel);
            Assert.AreEqual(48000L, TacSimEconomyParsers.BuildWorkshopTariffAuditor(bay, At("ceres"), "#77").ActualQuotedLaborMinor);
            // A site has no workshop of its own, so there is no rate to compare.
            Assert.AreEqual(0L, TacSimEconomyParsers.BuildPortServicesAndReleaseFeeAdvisor(At("kerwan"), bay).StickneyLaborSavingsMinor);
        }

        [Test]
        public void EachShippedGoodIsKnownByItsPrintedName()
        {
            var trade = At("ceres", listings: Ask(5, "metals", 20, 18000L) + "," + Ask(9, "metals", 50, 16000L));
            Assert.Greater(trade.GoodsCatalog.Count, 50);
            foreach (var good in trade.GoodsCatalog) Assert.AreEqual(good.Id, trade.GoodCodeNamed(good.Label), $"B-083: {good.Label}");
            Assert.IsNull(trade.GoodCodeNamed("Slack Water"));
            Assert.IsNull(trade.GoodCodeNamed("water"), "the first word of a name is no name");

            var book = TacSimEconomyParsers.BuildPersonalOrderBookAdvisor(TacSimEconomyParsers.ParsePersonalMarketLines(new[]
            {
                "Your listings:", "#5 metal concentrate — 20 × 180.00cr [ceres]", "#6 Slack Water — 1 × 9,000.00cr [ceres]"
            }), trade);
            var metals = book.Rows.Find(row => row.ListingId == "5");
            Assert.AreEqual(("undercut", "+market/depth tacsim:metals"), (metals.Status, metals.DepthCommand), "B-083");
            Assert.AreEqual("+market/show 6", book.Rows.Find(row => row.ListingId == "6").DepthCommand, "B-083");

            // The list has the player's listings at every port. Another port's is not weighed against the board here.
            var away = TacSimEconomyParsers.BuildPersonalOrderBookAdvisor(TacSimEconomyParsers.ParsePersonalMarketLines(new[]
            {
                "Your listings:", "#5 metal concentrate — 20 × 200.00cr [stickney]"
            }), trade);
            Assert.AreEqual((0, 1), (away.UndercutCount, away.NotComparedCount), "B-083");
            Assert.AreEqual(("Not Compared", (long?)null, "+market/depth tacsim:metals market=stickney"),
                (away.Rows[0].StatusLabel, away.Rows[0].SuggestedPriceMinor, away.Rows[0].DepthCommand), "B-083");
        }

        private static string Heading(string good) => One(History, @"HISTORY_HEAD: &str = ""([^""]+)""").Replace("{good}", good).Replace("{n}", "2");

        private static void Answer(TacSimHudController hud, string command, string good)
        {
            var panels = hud.EconomyPanels;
            string row = One(History, @"HISTORY_ROW: &str = ""([^""]+)""").Replace("{ask}", "200.00cr").Replace("{bid}", "180.00cr");
            panels.HistoryReply.Ask(command, "ceres");
            foreach (string line in new[] { Heading(good), row.Replace("{when}", "this IC week"), row.Replace("{when}", "last IC week") })
                panels.HistoryReply.Ingest(line);
            panels.IngestTabEchoLines(TradeTerminalTab.History, panels.HistoryReply.Lines);
        }

        [Test]
        public void AHistoryIsWeighedAgainstThePricesHereOnlyWhenItIsOfThisPort()
        {
            var trade = At("ceres", listings: Ask(9, "metals", 50, 15000L) + "," + Ask(10, "volatiles", 50, 5000L));
            var hud = Hud(new List<string>(), trade);
            var panels = hud.EconomyPanels;
            panels.SelectHistoryGoodForTests("metals");
            Answer(hud, "+market/history tacsim:metals", "metal concentrate");
            StringAssert.Contains("-25% vs 24w", panels.HistoryLiveSummarySnapshot);
            var signal = TacSimEconomyParsers.BuildHistoryPriceSignalAdvisor(panels.LatestHistory, trade);
            Assert.AreEqual(("buy_dip", "+market/depth tacsim:metals"), (signal.Verdict, signal.DepthCommand), "B-083");

            Answer(hud, "+market/history tacsim:metals market=stickney", "metal concentrate");
            StringAssert.DoesNotContain("vs 24w", panels.HistoryLiveSummarySnapshot, "B-097");
            StringAssert.Contains("metal concentrate at Stickney Yards", panels.HistorySparkSummarySnapshot, "B-097");
            signal = TacSimEconomyParsers.BuildHistoryPriceSignalAdvisor(panels.LatestHistory, trade);
            Assert.AreEqual(("other_port", "", "+market/history tacsim:metals"),
                (signal.Verdict, signal.BuyDipQuoteCommand, signal.RefreshHistoryCommand), "B-097");

            // Another good's average is not this one's.
            Answer(hud, "+market/history tacsim:metals", "metal concentrate");
            panels.SelectHistoryGoodForTests("volatiles");
            StringAssert.Contains("Ask <b>50.00cr</b>", panels.HistoryLiveSummarySnapshot);
            StringAssert.DoesNotContain("vs 24w", panels.HistoryLiveSummarySnapshot, "B-097");

            // A port that keeps no history of a good says so, and that question is not left for the next answer.
            panels.HistoryReply.Ask("+market/history tacsim:metals", "ceres");
            panels.HistoryReply.Ask("+market/history tacsim:metals market=stickney", "ceres");
            panels.HistoryReply.Ingest(One(History, @"HISTORY_NONE: &str = ""([^""]+)""").Replace("{good}", "metal concentrate"));
            panels.HistoryReply.Ingest(Heading("metal concentrate"));
            Assert.AreEqual("stickney", panels.HistoryReply.VenueId, "B-097");
            panels.HistoryReply.Ingest(Heading("water ice"));
            Assert.IsNull(panels.HistoryReply.VenueId, "B-097: an answer to no question names no venue");

            // A player gets another port's bulletin in place of its history, and the next answer is of the port here.
            panels.HistoryReply.Ask("+market/history tacsim:metals market=stickney", "ceres");
            panels.HistoryReply.Ask("+market/history tacsim:metals", "ceres");
            string bulletin = One(Bulletin, @"""(\{\}, from the daily bulletin, [^""]+)""");
            panels.HistoryReply.Ingest(bulletin.Replace("{}, from", "Stickney Yards, from").Replace("{}", "5"));
            panels.HistoryReply.Ingest(Heading("metal concentrate"));
            Assert.AreEqual("ceres", panels.HistoryReply.VenueId, "Q-53-10");
        }

        [Test]
        public void NoHullIsReadyBeforeItsBayReportIsRead()
        {
            string Card() => _root.GetComponentsInChildren<Transform>(true).First(t => t.name == "FleetBayReadinessCard").GetComponentInChildren<Text>(true).text;
            var hud = Hud(new List<string>(), At("ceres"));
            var panels = hud.EconomyPanels;
            panels.SetProfitAdvisorOpen(true);
            StringAssert.Contains("[FLEET Bay Not Inspected]", Card(), "B-098");
            Assert.IsNull(panels.LatestFleetBayReadiness.ReadinessScorePct, "B-098");

            panels.IngestTabEchoLines(TradeTerminalTab.Industry, new[]
            {
                "Phoenix (#77) stands in a workshop.", "  Condition: damaged.", "    hull                         damaged       40/100"
            });
            StringAssert.Contains("Bay Work Needed] Bay read just now", Card(), "B-098");
            // The next command clears the tab's lines. It repairs nothing.
            panels.IngestTabEchoLines(TradeTerminalTab.Industry, new[] { "> +works" });
            StringAssert.Contains("[FLEET 65% · Bay Work Needed]", Card(), "B-098");
            // Nor does the receipt of the order for the repair, which the server prints after `+bay/order`.
            panels.IngestTabEchoLines(TradeTerminalTab.Industry, new[] { "> +bay/order #77=armor", "Order 5 taken in the workshop: repair armor. 480.00cr, in 4h00 IC time." });
            StringAssert.Contains("[FLEET 65% · Bay Work Needed]", Card(), "B-098");
            // Another hull's report says nothing about this one.
            panels.IngestTabEchoLines(TradeTerminalTab.Industry, new[] { "Lark (#80) stands in a workshop.", "  Condition: operational.", "  Nothing needs doing." });
            panels.IngestTabEchoLines(TradeTerminalTab.Industry, new[] { "> +works" });
            StringAssert.Contains("[FLEET Bay Not Inspected]", Card(), "B-098");
            panels.IngestTabEchoLines(TradeTerminalTab.Industry, new[]
            {
                "Phoenix (#77) stands in a workshop.", "  Condition: operational.", "  Nothing needs doing."
            });
            StringAssert.Contains("[FLEET 100% · Fleet Ready]", Card(), "B-098");

            // The asset list comes in either tab, and a frozen asset stays frozen at the next command.
            StringAssert.Contains("Assets not read", Card(), "B-098");
            string[] frozen = { "> @asset/list", "#412 M/V Kestrel — org:house_kestrel [Active] FROZEN" };
            string[] free = { "> @asset/list", "#412 M/V Kestrel — org:house_kestrel [Active]" };
            panels.IngestTabEchoLines(TradeTerminalTab.History, frozen);
            panels.IngestTabEchoLines(TradeTerminalTab.History, new[] { "> +debts" });
            panels.IngestTabEchoLines(TradeTerminalTab.Industry, new[] { "> +works" });
            StringAssert.Contains("Asset Frozen", Card(), "B-098");
            StringAssert.Contains("Assets 1 (1 frz), read just now", Card(), "B-098");
            panels.IngestTabEchoLines(TradeTerminalTab.History, frozen);
            panels.IngestTabEchoLines(TradeTerminalTab.Industry, free);
            StringAssert.Contains("Fleet Ready", Card(), "B-098");
            // The other tab draws its old lines again when it is opened, and they are not the newest.
            panels.IngestTabEchoLines(TradeTerminalTab.Industry, new[] { "> +works" });
            panels.IngestTabEchoLines(TradeTerminalTab.History, frozen);
            panels.IngestTabEchoLines(TradeTerminalTab.Industry, new[] { "> +works" });
            StringAssert.Contains("Assets 1 (0 frz)", Card(), "B-098");
            panels.ResetSessionState();
            panels.SetProfitAdvisorOpen(true);
            StringAssert.Contains("[FLEET Bay Not Inspected]", Card(), "B-098");
        }

        [Test]
        public void TheAdvisorsCardsScrollInAllTheHeightThatIsLeft()
        {
            var hud = Hud(new List<string>(), At("ceres"));
            var panel = (RectTransform)_root.GetComponentsInChildren<Transform>(true).First(t => t.name == "IndustryOrderCardsPanel");
            var replies = (RectTransform)_root.GetComponentsInChildren<Transform>(true).First(t => t.name == "IndustryViewport");
            foreach (var scroll in hud.EconomyPanels.IndustryTabBody.GetComponentsInChildren<ScrollRect>(true))
                Assert.AreEqual(28f, scroll.scrollSensitivity, $"B-099: {scroll.name}");
            foreach (string name in new[] { "IndustryOrderCardsPanel", "IndustryCatalogPanel" })
                Assert.IsTrue(_root.GetComponentsInChildren<Transform>(true).First(t => t.name == name)
                    .GetComponentInChildren<VerticalLayoutGroup>(true).childControlHeight, $"B-099: {name}");

            hud.EconomyPanels.SetProfitAdvisorOpen(true);
            Assert.AreEqual((0f, 1f), (panel.anchorMin.y, panel.anchorMax.y), "B-099");
            Assert.AreEqual((0f, 0f), (replies.anchorMin.y, replies.anchorMax.y), "the server's words keep a strip below");
            Assert.Greater(panel.offsetMin.y, replies.offsetMax.y);
            hud.EconomyPanels.SetProfitAdvisorOpen(false);
            Assert.AreEqual((0f, 1f), (replies.anchorMin.y, replies.anchorMax.y));
        }

        [Test]
        public void AMindIsFiledAtTheRevisionThatTheServerNamed()
        {
            var sent = new List<string>();
            var hud = Hud(sent, At("ceres"));
            var panels = hud.EconomyPanels;
            hud.OpenTradeAndSailingModal("CERES EXCHANGE", openSailingTab: false);
            hud.SwitchTradeTerminalTab(TradeTerminalTab.Industry, autoQuery: false);
            panels.SetJourneyWorkshopOpen(true);
            panels.IngestTabEchoLines(TradeTerminalTab.Industry, new[] { "scout, rook" });
            sent.Clear();
            Assert.IsTrue(panels.TriggerJourneyWorkshopActionForTests("mind_rate"));
            CollectionAssert.IsEmpty(sent, "B-093: no revision is read yet");
            panels.IngestTabEchoLines(TradeTerminalTab.Industry, new[]
            {
                "scout, rook", "scout: 1842 bytes; class II; edit 5; revision 4; 2 named versions."
            });
            Assert.IsTrue(panels.TriggerJourneyWorkshopActionForTests("mind_rate"));
            Assert.IsTrue(panels.TriggerJourneyWorkshopActionForTests("mind_file"));
            Assert.IsTrue(panels.TriggerJourneyWorkshopActionForTests("mind_file"));
            CollectionAssert.AreEqual(new[] { "@mind/rate scout@4", "@mind/file scout@4" }, sent, "B-093");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void NoOldRevisionIsFiledAfterASave(bool byRpc)
        {
            var sent = new List<string>();
            var hud = Hud(sent, At("ceres"));
            var terminal = _root.AddComponent<TacSimMindTerminal>();
            terminal.BuildTerminalUi();
            terminal.BindHud(hud);
            hud.OpenTradeAndSailingModal("CERES EXCHANGE", openSailingTab: false);
            hud.SwitchTradeTerminalTab(TradeTerminalTab.Industry, autoQuery: false);
            hud.EconomyPanels.SetJourneyWorkshopOpen(true);
            hud.AppendModalResponseLine("scout: 1842 bytes; class II; edit 5; revision 4; 2 named versions.", resetPreviousResponses: true);
            sent.Clear();
            Assert.IsTrue(hud.EconomyPanels.TriggerJourneyWorkshopActionForTests("mind_rate"));
            Assert.IsTrue(hud.EconomyPanels.TriggerJourneyWorkshopActionForTests("mind_file"));
            CollectionAssert.AreEqual(new[] { "@mind/rate scout@4" }, sent);
            // The mind terminal opens over the desk and its save has no line. A save from the desk answers with one.
            if (byRpc)
                terminal.HandleInvokeResult(9, "mind", JsonNode.Parse(
                    @"{ ""status"": ""saved"", ""job"": 3, ""revision"": 5, ""digest"": ""9f2c41aa9f2c41aa"", ""base"": { ""edit"": 6, ""revision"": 5 } }"));
            else
                hud.AppendModalResponseLine("Saved revision 5 (9f2c41aa9f2c41aa)");
            sent.Clear();
            // The second press of File sends nothing either.
            Assert.IsTrue(hud.EconomyPanels.TriggerJourneyWorkshopActionForTests("mind_file"));
            Assert.IsTrue(hud.EconomyPanels.TriggerJourneyWorkshopActionForTests("mind_file"));
            Assert.IsTrue(hud.EconomyPanels.TriggerJourneyWorkshopActionForTests("mind_rate"));
            CollectionAssert.IsEmpty(sent, "B-093");
            hud.AppendModalResponseLine("scout: 1850 bytes; class II; edit 6; revision 5; 2 named versions.");
            Assert.IsTrue(hud.EconomyPanels.TriggerJourneyWorkshopActionForTests("mind_rate"));
            CollectionAssert.AreEqual(new[] { "@mind/rate scout@5" }, sent, "B-093");
        }

        private static TacSimTradeAndShipState Boards(string stowage = "") => At("ceres", stowage,
            Ask(1, "industrial_parts", 500, 40000L) + "," + Ask(2, "ammo_ap_30", 500, 1000L),
            $@"""industrial_parts"": [{Quote("stickney", "bid", 52000L, 500)}], ""ammo_ap_30"": [{Quote("stickney", "bid", 1500L, 500)}]");

        [Test]
        public void ALoopPlannerGivesNoFigureOfAPassageThatTheServerHasNotPriced()
        {
            var figures = new Regex("Days|Fuel|Propellant|Provisions|Operating|Net|Stores");
            foreach (var type in new[] { typeof(RoundTripCircuitRow), typeof(TriangleTradeLoopRow), typeof(LoopAutopilotSequencePlan), typeof(CoopBuyoutForecast) })
                CollectionAssert.IsEmpty(type.GetFields().Where(f => figures.IsMatch(f.Name)).Select(f => f.Name), $"B-105: {type.Name}");

            TacSimFeatureSwitches.SetTradeLoopsForTests(true);
            var hud = Hud(new List<string>(), Boards().Charted());
            hud.EconomyPanels.SetProfitAdvisorOpen(true);
            string card = _root.GetComponentsInChildren<Transform>(true).First(t => t.name.StartsWith("RoundTripCircuitCard_")).GetComponentInChildren<Text>(true).text;
            StringAssert.StartsWith("[CARGO +6,240cr]", card);
            StringAssert.Contains(TacSimEconomyParsers.PassageNotKnown, card, "B-105");
            StringAssert.Contains(TacSimEconomyParsers.PassageNotKnown, hud.EconomyPanels.LatestLoopAutopilotSequence.AdvisoryNote, "B-105");
        }

        [Test]
        public void TheCorridorAdvisorRecommendsNoMoreThanTheHoldTakes()
        {
            var rows = TacSimEconomyParsers.RankCorridorTradeOpportunities(Boards());
            // A yard fitting is 2,300 L, so 52 go in the 120,000 L of an empty Dray, not the 100 that its mass allows.
            Assert.AreEqual(("industrial_parts", 52, 624000L), (rows[0].GoodId, rows[0].RecommendedQty, rows[0].TripProfitMinor), "B-106");
            // A round is one kilogram and one liter: 500 of them are no 500 tonnes.
            Assert.AreEqual(500, rows.Find(r => r.GoodId == "ammo_ap_30").RecommendedQty, "B-106");
        }
    }
}
