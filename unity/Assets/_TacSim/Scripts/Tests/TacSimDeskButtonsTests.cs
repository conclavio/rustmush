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

        private static string One(string path, string pattern)
        {
            var found = Regex.Match(ShippedLane.Rust(path), pattern);
            Assert.IsTrue(found.Success, $"the server no longer says {pattern}");
            return found.Groups[1].Value;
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
            _hud.EconomyPanels.IngestTabEchoLines(tab, lines);
            _sent.Clear();
            return _hud.EconomyPanels;
        }

        private Button Find(string label) =>
            _root.GetComponentsInChildren<Button>(true).FirstOrDefault(b => b.GetComponentInChildren<Text>(true)?.text == label);

        private void Press(string label)
        {
            var button = Find(label);
            Assert.IsNotNull(button, $"no button '{label}'");
            Assert.IsTrue(button.interactable, label);
            button.onClick.Invoke();
        }

        private bool Shows(string text) => _root.GetComponentsInChildren<Text>(true).Any(t => t.text.Contains(text));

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
        public void TheTreasuryDesk_SaysThatAListWasCut_AndWhatCameOfAnApproval()
        {
            string cut = One("mush-economy/src/commands.rs", @"info\(ctx, format!\(""(\(\{extra\} more\))""\)\)");
            string needed = One("mush-economy/src/commands.rs", @"""(Approval required: request #\{id\}\. Nothing has moved\.)""").Replace("{id}", "9");
            string approved = One("mush-economy/src/commands.rs", @"""(Approved request #\{id\}\.)""").Replace("{id}", "9");
            const string Account = "#1 Ops cr = 9.00cr [Active]", Hold = "#4 #1 5.00cr [held]";
            var lines = new List<string> { Hold, cut.Replace("{extra}", "3"), Account, cut.Replace("{extra}", "12"), needed };
            var desk = TacSimEconomyParsers.ParseTreasuryGovernanceLines(lines);
            Assert.AreEqual("3", desk.NotShown["holds"]);
            Assert.AreEqual("12", desk.NotShown["accounts"]);

            Open(TradeTerminalTab.History, Trade(), lines.ToArray());
            Assert.IsTrue(Shows("12 more accounts not shown."), "B-246");
            Assert.IsTrue(Shows(needed));

            // The next answer is whole.
            lines.AddRange(new[] { Account, approved });
            desk = TacSimEconomyParsers.ParseTreasuryGovernanceLines(lines);
            CollectionAssert.AreEquivalent(new[] { "holds" }, desk.NotShown.Keys);
            Assert.AreEqual(approved, desk.LatestNotice);
        }

        [Test]
        public void TheMindDesk_KeepsTheLastCheckOnly_AndCancelsOnlyARunThatCanStop()
        {
            string queued = One("tacsim/src/minds/workshop/commands.rs", @"format!\(""(Authoring job \{\} queued\.)""").Replace("{}", "4");
            string Report(string fault) => $"Duel armed: ops 420; fees 0; 2 intents; fault {fault}.";
            var desk = TacSimEconomyParsers.ParseJourneyAndMindWorkshopLines(new[] { queued, Report("line 3"), queued, Report("none") });
            Assert.AreEqual("none", desk.CheckReports.Single().Fault, "B-248");

            string[] Words(string source) => Regex.Matches(source, @"\b[A-Z][A-Za-z]+\b").Cast<Match>().Select(m => m.Value).ToArray();
            string[] all = Words(One("tacsim/src/minds/bulk/model.rs", @"enum Status \{([^}]+)\}"));
            string[] over = Words(One("tacsim/src/minds/bulk/model.rs", @"fn terminal[\s\S]*?matches!\(\s*self,([^)]+)\)"));
            CollectionAssert.IsSubsetOf(new[] { "Interrupted" }, over);
            foreach (string status in all)
            {
                var run = TacSimEconomyParsers.ParseJourneyAndMindWorkshopLines(new[] { $"Run 4: {status}; 32 games; 1.500 unit-minutes." }).ProvingRuns.Single();
                bool stops = !over.Contains(status) && status != "CancelRequested";
                Assert.AreEqual(stops ? "@mind/cancel 4" : string.Empty, run.CancelCommand, $"B-249: {status}");
            }
        }

        [Test]
        public void TheSailingPlan_IsReadAgainAfterASkip_AndKeepsTheOrderBeingCarriedOut()
        {
            string cleared = One("tacsim/src/port/orders.rs", @"pub const CLEARED: &str = ""([^""]+)""");
            string inflight = One("tacsim/src/port/orders.rs", @"pub const CLEARED_INFLIGHT: &str = ""([^""]+)""").Replace("{n}", "1");
            var trade = Trade();
            void Say(string line) => trade.IngestServerLine(line, 1f, out _);
            Open(TradeTerminalTab.Sailing, trade);
            foreach (string line in new[] { "The Lark's sailing plan (DR-01), revision 3: running.", "  1. sell metals all — pending", "  12. stop — pending" }) Say(line);
            _hud.RefreshTradeTerminal();
            _sent.Clear();
            Press("SKIP");
            CollectionAssert.AreEqual(new[] { "+ship/order skip 1", "+ship/orders" }, _sent, "B-250");

            Say(cleared + inflight);
            Assert.AreEqual("1. sell metals all — pending", trade.SailingOrderLines.Single().Trim(), "B-250");
            Say(cleared);
            Assert.AreEqual(0, trade.SailingOrderLines.Count);
        }

        [Test]
        public void ARunOfCollects_GoesOnAfterAnEmptyEscrow()
        {
            string empty = One("tacsim/src/port/works.rs", @"""(Order \{\} is closed; its escrow was empty\.)""").Replace("{}", "5");
            var queue = new TacSimBatchCommandQueue();
            queue.Enqueue(new[] { "+works/collect 5", "+works/collect 6" }, _sent.Add);
            queue.ObserveServerLine(empty);
            CollectionAssert.AreEqual(new[] { "+works/collect 5", "+works/collect 6" }, _sent, "B-260");
        }

        [Test]
        public void TheAdvisor_TakesAnEscortInThePlayersHull_AndFilesASalvageClaim_OnTheSecondPress()
        {
            var panels = Open(TradeTerminalTab.Jobs, Trade(),
                "Escort: escort Slack Water to Stickney Yards. Pays 900.00cr.",
                "  3 IC days; posted by Capt. Take it: +escort/accept 402 with=<hull>",
                "#901 the Prospector Alpha — recovered at Kerwan, in the Phoenix's bay; unfiled; salvor.");
            panels.SetProfitAdvisorOpen(true);
            panels.SetPreflightTargetForTests("stickney");
            string key = panels.LatestJobAndTradeStack.StackedJobs.Single().Key;
            _sent.Clear();
            Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("stacked_job_take", key));
            CollectionAssert.IsEmpty(_sent);
            Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("stacked_job_take", key));
            CollectionAssert.AreEqual(new[] { "+escort/accept 402 with=#77 go" }, _sent, "B-261");

            _sent.Clear();
            Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("salvage_claim_file", "#901"));
            Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("salvage_claim_file", "#901"));
            CollectionAssert.AreEqual(new[] { "+salvage/claim #901", "+salvage/claim #901 go" }, _sent, "B-262");
        }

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
            CollectionAssert.AreEqual(new[] { "+market/jobs haul market=stickney" }, _sent, "B-265");
        }

        [Test]
        public void TheIndustryCards_FollowTheTradeFeed()
        {
            string Asks(int id) => $@"{{ ""id"": {id}, ""side"": ""ask"", ""good"": ""metals"", ""good_label"": ""Metals"", ""available_qty"": 80,
                ""unit_price_minor"": 20000, ""price_text"": ""200.00cr"", ""funded"": true }}";
            var trade = Trade(listings: Asks(1401));
            var panels = Open(TradeTerminalTab.Industry, trade, "The works here: 3 slots, 1 free.");
            int drawn = panels.IndustryDrawCount;
            trade.ApplyPortTradeFeed(Feed("ceres", listings: Asks(1401)));
            Assert.AreEqual(drawn, panels.IndustryDrawCount, "an equal feed changes no card");
            trade.ApplyPortTradeFeed(Feed("ceres", listings: Asks(1402)));
            Assert.AreEqual(drawn + 1, panels.IndustryDrawCount, "B-266");
            _hud.SwitchTradeTerminalTab(TradeTerminalTab.Exchange, autoQuery: false);
            drawn = panels.IndustryDrawCount;
            trade.ApplyPortTradeFeed(Feed("ceres", listings: Asks(1403)));
            Assert.AreEqual(drawn, panels.IndustryDrawCount, "nobody sees the tab");
        }

        /// <summary>B-267: the buttons on the cards that spend or end something (Q-53-7), as the source writes their labels.</summary>
        private static readonly string[] AskAgain =
        {
            @"""DISCHARGE""", @"""REINSTATE""", @"""ATTEST""", @"$""RELEASE #{e}""", @"""FILE CLAIM""", @"""BOOK QUOTED""", @"""TAKE ASK""",
            @"""CANCEL BAY""", @"""REARM""", @"""BAY REARM""", @"""ARMOR""", @"""FULL SVC""", @"""RENEW""", @"$""MILL {qCnt}x""",
            @"$""BUY {sf.RequiredQty} {sf.GoodSlug.ToUpperInvariant()}""", @"""FIT""", @"""FIT PART""", "payLbl", "cpLbl", "c.PrimaryLabel"
        };

        [Test]
        public void ACardThatSpendsOrEnds_AsksAgain()
        {
            string source = File.ReadAllText(TacSimDeadControlTests.RepoPath("unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs"));
            foreach (string label in AskAgain)
            {
                Assert.IsTrue(Regex.IsMatch(source, $@"\bCreateConfirmButton\([\w.]+, {Regex.Escape(label)},"), $"no card has {label}");
                Assert.IsFalse(Regex.IsMatch(source, $@"\bCreateButton\([\w.]+, {Regex.Escape(label)},"), $"{label} acts on one press");
            }
            // The passenger's fare is given back, and only the cancel of a pending station change is plain.
            Assert.IsFalse(Regex.IsMatch(source, @"\bCreateButton\([^;]*cancelCmd\)"));
            foreach (string command in new[] { "+haul/accept 42 go", "+escort/withdraw 7 go", "+sortie/hire #802" })
                Assert.IsTrue(TacSimEconomyParsers.BindsPlayer(command), command);
            foreach (string command in new[] { "+passage/offer Leila", "+sortie/board #802", "page Mara=", "+haul/accept 42" })
                Assert.IsFalse(TacSimEconomyParsers.BindsPlayer(command), command);
        }

        /// <summary>The same for the commands: whatever its label, no card of the bay and the works takes an order on one press.</summary>
        [Test]
        public void NoCardOfTheBayTakesAnOrderOnOnePress()
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(Feed("stickney", items: @"{ ""good"": ""tacsim.part.sensor.thermal_mk1"", ""label"": ""Thermal sight"", ""qty"": 1, ""unit"": ""each"", ""mass_kg"": 1200 }"));
            var panels = Open(TradeTerminalTab.Industry, trade,
                "Lark (#77) stands in a workshop.", "Condition: damaged.", "hull  damaged  120/400", "      thermal_sensor  destroyed",
                "armor hull  500.00cr  1h00", "replace thermal_sensor  900.00cr  2h00", "rearm hull.cannon (4 rounds, 4 shells)  30.00cr  0h30", "all  1,430.00cr  3h30");
            panels.SetProfitAdvisorOpen(true);
            panels.SetBayFitInputsForTests("thermal_sensor", "0123456789abcdef");
            _sent.Clear();
            var cards = Find("FIT PART").transform.parent.parent.GetComponentsInChildren<Button>(true);
            var labels = cards.Select(b => b.GetComponentInChildren<Text>(true)?.text).ToArray();
            CollectionAssert.IsSubsetOf(new[] { "FIT", "FIT PART", "REARM", "ARMOR", "FULL SVC" }, labels);
            foreach (var card in cards)
            {
                TacSimSecondPress.DropWaiting();
                if (card.interactable) card.onClick.Invoke();
            }
            CollectionAssert.IsNotEmpty(_sent);
            CollectionAssert.IsEmpty(_sent.Where(c => Regex.IsMatch(c, @"^\+bay/(order|fit) |^\+(works|yard)/(order|buy) |\sgo$")), "B-267");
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
        public void ADryRunOfALaneRoute_OffersNoDeparture()
        {
            string end = One("mush-sim/src/commands.rs", @"""(Nothing was written\. \{end\})""");
            string why = One("tacsim/src/port/voyage.rs", @"LANE_UNPLANNED: &str =\s*""([^""]+)""").Replace("{route}", "ceres_stickney");
            const string Planned = "Planned journey #0 for Lark on route `staff_hop` — Cruising, leg 0/2.";
            var panels = Open(TradeTerminalTab.Industry, Trade(), Planned, end.Replace("{end}", "@journey/depart #77=staff_hop commits it."));
            Assert.IsNotNull(Find("COMMIT GO"));
            panels.IngestTabEchoLines(TradeTerminalTab.Industry, new[] { Planned.Replace("staff_hop", "ceres_stickney"), end.Replace("{end}", why) });
            Assert.IsTrue(Shows("[PLANNED DRY-RUN] Lark on `ceres_stickney`"));
            Assert.IsNull(Find("COMMIT GO"), "B-242");
            Assert.IsTrue(Shows(why), "the tab says why");
        }

        [Test]
        public void EachContractKeepsTheConditionTypedForIt()
        {
            string[] contracts = { @"#12 ""Tow"" — active (2 parties)", @"#31 ""Lease"" — active (2 parties)" };
            var panels = Open(TradeTerminalTab.History, Trade(), contracts);
            InputField[] Boxes() => _root.GetComponentsInChildren<InputField>(true).Where(i => i.gameObject.name == "Input_Cond #").ToArray();
            Boxes()[0].text = "2";
            panels.IngestTabEchoLines(TradeTerminalTab.History, contracts);
            CollectionAssert.AreEqual(new[] { "2", "" }, Boxes().Select(b => b.text), "B-270");
        }

        [Test]
        public void AnOrderThatEndedGivesItsGoodsBack()
        {
            Open(TradeTerminalTab.Industry, Trade(), "The works here: 3 slots, 1 free.", "  Order 5: smelt_metals x2, cancelled.");
            Press("GET GOODS BACK");
            CollectionAssert.AreEqual(new[] { "+works/collect 5" }, _sent, "B-268");
        }

        [Test]
        public void ANumberBoxIsEmpty_AndEachClaimOnAnAssetHasItsButton()
        {
            Open(TradeTerminalTab.History, Trade(), "asset #412 — title #42 [Active]", "  encumbrances: 2");
            Press("RELEASE #2");
            Press("CONFIRM");
            CollectionAssert.AreEqual(new[] { "@asset/release #412=2" }, _sent, "B-270");
            Assert.IsNull(Find("RELEASE #3"));

            _sent.Clear();
            foreach (string label in new[] { "Pay Debt", "Buy Works Bill", "Buy Yard Bill", "Commission Hull", "Collect Works" })
            {
                Press(label);
                Press(label);
            }
            CollectionAssert.IsEmpty(_sent, "B-270: no number was given");
            _root.GetComponentsInChildren<InputField>(true).Single(i => i.gameObject.name == "Input_Order #").text = "12";
            Press("Collect Works");
            CollectionAssert.AreEqual(new[] { "+works/collect 12" }, _sent);
        }

        [Test]
        public void ADepartureTooFarAway_IsNoDeparture()
        {
            Assert.IsFalse(TacSimEconomyParsers.TryNormalizeDepartAtToken("+99999999999h", out _), "B-274");
            Assert.IsFalse(TacSimEconomyParsers.TryNormalizeDepartUntilToken("+99999999999h", out _), "B-274");
            Assert.IsTrue(TacSimEconomyParsers.TryNormalizeDepartAtToken("+5h", out _));
        }

        [Test]
        public void TheCustomsCard_ReadsTheLicense()
        {
            string words = One("mush-industry/src/commands.rs", @"""(Extraction license in \{\}: \{status:\?\}\.)""").Replace("{}", "cr");
            bool? Read(string status) =>
                TacSimEconomyParsers.BuildPolityCustomsDutyAdvisor(null, words.Replace("{status:?}", status), null).LicenseValid;
            Assert.AreEqual(true, Read("Active"), "B-275");
            Assert.AreEqual(false, Read("Suspended"));

            var trade = Trade();
            string inForce = Regex.Replace(ShippedLane.Rust("tacsim/src/port/licence.rs"), @"\\\s*\n\s*", string.Empty);
            inForce = Regex.Match(inForce, @"LICENCE_IN_FORCE: &str = ""([^""]+)""").Groups[1].Value;
            foreach (var (word, value) in new[] { ("{issuer}", "Freeport Registry"), ("{account}", "9"), ("{until}", "2350-04-01"), ("{days}", "30"), ("{grace}", "7") })
                inForce = inForce.Replace(word, value);
            trade.IngestServerLine(inForce, 1f, out _);
            var standing = TacSimEconomyParsers.ParseAccountStandingLines(trade.AccountStandingLines);
            Assert.IsTrue(standing.HasLicense);
            var panels = Open(TradeTerminalTab.Industry, trade);
            panels.SetProfitAdvisorOpen(true);
            Assert.AreEqual(true, panels.LatestPolityCustomsDuty.LicenseValid, "B-275");
            Assert.AreEqual(true, panels.LatestSurfaceMiningSites.LicenseValid, "B-275");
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

        [Test]
        public void TheRigBay_DropsWhatLeftIt_AtTheNextListOfTheWholeBay()
        {
            string Unlisted(string mark) => One("tacsim/src/port/tv.rs", @"pub const RIG_UNLISTED: &str = ""([^""]+)""").Replace("{mark}", mark);
            string empty = One("tacsim/src/port/tv.rs", @"pub const RIG_EMPTY: &str = ""([^""]+)""").Replace("{n}", "1").Replace("{counter}", "Counter").Replace("{port}", "Ceres");
            StringAssert.Contains("Relay cargo #{}: 5 tonnes, one bay slot;", ShippedLane.Rust("tacsim/src/port/tv.rs"));
            _root = new GameObject("RigBayRoot");
            var coord = _root.AddComponent<TacSimGameCoordinator>();
            coord.EnsureSubsystems();
            coord.Hud.ShowLoginOverlay(false);
            void Answer(string command, params string[] lines)
            {
                coord.ExecutePlayerCommand(command);
                foreach (string line in lines) coord.SimulateServerSystemLineForTests(line);
            }
            string Marks() => string.Join("|", coord.Hud.SceneIntelModal.FieldRigsState.Rigs.Select(r => r.Mark).OrderBy(m => m, StringComparer.Ordinal));

            Answer("+tv", Unlisted("OW-3"), Unlisted("OW-4"), "Relay cargo #501: 5 tonnes, one bay slot; unload with +relaypair/unload #501 at the dock.");
            Assert.AreEqual("OW-3|OW-4|Relay cargo #501", Marks(), "B-348");
            // A question about one slot leaves the others.
            Answer("+tv/1", empty);
            Assert.AreEqual("|OW-3|OW-4|Relay cargo #501", Marks());
            Answer("+tv", empty, Unlisted("OW-4"));
            Assert.AreEqual("|OW-4", Marks(), "B-348");
        }
    }
}
