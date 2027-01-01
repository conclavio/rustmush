using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.Space;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;
using static TacSim.Tests.TacSimBeltsTests;
using static TacSim.Tests.TacSimChartDataTests;

namespace TacSim.Tests
{
    /// <summary>The side `Belts` of the solar chart: its table, the card of a belt, and the acts that go there.</summary>
    [TestFixture]
    internal sealed class TacSimChartBeltsTests
    {
        private const string Ready = @"{""can_depart"":true,""burn_t"":1,""crew_days"":1,""total_ic_secs"":60,""tank_t"":60,""tank_needed_t"":1,""tank_short_t"":0,
            ""stores_crew_days"":60,""stores_needed_crew_days"":1,""stores_short_crew_days"":0,""home_leg"":null,""throttle_permille"":1000,""depart_blocked_text"":null,""plan_blocked_text"":null}";
        private const string Ashore = "You undock from aboard the Salt Moth.";
        private const string HaloRow = "Ceres Halo | near Ceres, here | Core | Patrolled Commons | C, S, C | metal ore | 70 cr at Ceres Freeport";
        private const string PallasRow = "Pallas Inclined Belt | near Pallas · 0.83 AU | Frontier | Syndicate + Open | S, M, S | strategic ore | 700 cr at Stickney Yards";

        private GameObject _root;
        private readonly List<string> _sent = new List<string>(), _asked = new List<string>();
        private TacSimTradeAndShipState _trade;
        private TacSimSolarSystemMap _map;
        /// <summary>What the server says of a flight, or null while it says nothing.</summary>
        private JsonNode _passage;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("ChartBelts");
            _sent.Clear();
            _asked.Clear();
            _passage = Passage(Ready);
            TacSimPassages.AnswersForTests = (_, query) =>
            {
                string to = query.Str("to");
                if (to != null) _asked.Add(query.ToJson());
                if (to == null) return JsonNode.Parse(@"{""from"":{""venue"":""ceres""},""destinations"":[],""refused_text"":null,""passage"":null}");
                return _passage;
            };
        }

        [TearDown]
        public void TearDown()
        {
            TacSimSecondPress.DropWaiting();
            UnityEngine.Object.DestroyImmediate(_root);
        }

        private static JsonNode Passage(string row, params string[] changes)
        {
            var passage = JsonNode.Parse(row);
            foreach (string change in changes) passage.MergeObjectDelta(JsonNode.Parse(change));
            var frame = JsonNode.Parse(@"{""refused_text"":null,""destinations"":[],""from"":{""venue"":""ceres""},""now_utc"":1000}");
            frame["passage"] = passage;
            return frame;
        }

        private static JsonNode Blocked(string line, params string[] changes) => Passage(Ready, changes.Append($@"{{""can_depart"":false,""depart_blocked_text"":{JsonNode.FromString(line).ToJson()}}}").ToArray());

        /// <summary>The chart, open at its belts, with this trade feed. The player is aboard unless a test says otherwise.</summary>
        private TacSimChartBelts Open(JsonNode feed = null, TacSimSolarChartFrame frame = null, bool isAboard = true, string pick = "ceres_halo", bool hasChart = true)
        {
            var hud = _root.GetComponent<TacSimHudController>();
            if (hud == null)
            {
                hud = _root.AddComponent<TacSimHudController>();
                hud.BuildHud();
                hud.ShowLoginOverlay(false);
                hud.SolarMap.OnCommandRequested += _sent.Add;
            }
            _map = hud.SolarMap;
            hud.BindTradeState(_trade = new TacSimTradeAndShipState());
            _trade.ApplyPortTradeFeed(feed ?? Feed());
            if (isAboard) _trade.StandAboard(_trade.ShipHullId, _trade.AtBerth, false, _trade.AtBerth ? "ceres_port" : null);
            _map.SetOpen(true);
            if (hasChart) _map.ApplyChartFrame(frame ?? Recorded());
            if (pick != null) _map.SelectOrbitalCluster(pick);
            else _map.Show(TacSimChartTab.Belts);
            Wait();
            return _map.Belts;
        }

        private static void Wait() => Time.unscaledTime += TacSimKitDesk.HoldSeconds + 0.1f;
        private T Part<T>(string name) where T : Component => _map.Chart.Right.Find("ChartBeltsSide").GetComponentsInChildren<T>(true).First(one => one.name == name);
        private static float Top(RectTransform part) => -part.offsetMax.y;
        private TacSimKitButton Act(string id) => _map.Belts.Card.ButtonOf(id);
        private string Card => _map.Belts.Card.Shown;

        // ---- The table --------------------------------------------------------------------------------------

        [Test]
        public void TheTableHasEachBeltWithTheHighestPrice_AndMarksNone()
        {
            var belts = Open(pick: null);
            CollectionAssert.AreEqual(new[]
            {
                HaloRow, "Kirkwood 3:1 Gap | near Ceres, here | Frontier | Open Claims | S, M, C | strategic ore | 700 cr at Stickney Yards", PallasRow,
                "Saturn B-Ring Edge | near Titan · 9.90 AU | Frontier | Open Claims | C, C, S | metal ore | 70 cr at Ceres Freeport",
            }, belts.Rows);
            CollectionAssert.AreEqual(new[] { "Belt, by distance", "Zone", "Rocks", "Highest price", null }, belts.List.Table.Columns.Select(column => column.Head));
            // All rows have the same inks, and the state stands in their words.
            var inks = Part<RectTransform>("ListRows").GetComponentsInChildren<Text>().Where(text => text.text.Length > 0).Select(text => text.color).Distinct().ToList();
            CollectionAssert.AreEquivalent(new[] { TacSimPalette.Text, TacSimPalette.TextMuted }, inks);
        }

        [Test]
        public void TheRowsAndTheCardStandWhereTheBoardHasThem()
        {
            var belts = Open();
            var filter = Part<RectTransform>("ChartBelts");
            Assert.AreEqual((482f, 0f), (filter.anchoredPosition.x + filter.sizeDelta.x, filter.anchoredPosition.y));
            RectTransform table = Part<RectTransform>(TacSimChartBelts.TableName), card = belts.Card.Root;
            // Every letter is 8 wide here, so a price takes two lines, which it does not in the game.
            float high = table.sizeDelta.y;
            Assert.AreEqual(TacSimKitTable.HeadHeight + belts.List.ContentHeight, belts.List.Needs);
            Assert.AreEqual((46f, TacSimChartCard.Share(611f, 28f + belts.List.ContentHeight).Table), (Top(table), high));
            Assert.AreEqual((46f + high + 10f, 657f), (Top(card), Top(card) + card.sizeDelta.y));
            // A pick moves no row and no card.
            _map.SelectOrbitalCluster("pallas_inclined_belt");
            Assert.AreEqual((high, 46f + high + 10f), (table.sizeDelta.y, Top(card)));
            // The name keeps what the longest one needs in the letters of the game.
            var widths = TacSimKitTable.Widths(belts.List.Table.Columns, new[] { 135f, 121f, 63f, 150f, 0f }, 482f);
            Assert.AreEqual(138f, widths[0]);
        }

        /// <summary>In the letters of the game, which CI does not draw: no cell of a row wraps, and the longest figures have their room.</summary>
        [Test]
        public void TheWordsFitInTheSmallestWindow()
        {
            FontFile strong = new FontFile("IBMPlexSans-SemiBold"), body = new FontFile("IBMPlexSans-Regular"), mono = new FontFile("IBMPlexMono-Regular");
            foreach (var belt in TacSimBelts.Of(Trade(Feed()), Recorded()))
            {
                Assert.LessOrEqual(strong.Width(belt.Label, 13), 138 - 2, belt.Label);
                Assert.LessOrEqual(body.Width($"near {belt.AnchorName} · {TacSimChartWords.Far(belt.FarAu.Value)}", 12), 122, belt.Label);
                Assert.LessOrEqual(body.Width(belt.Ground, 12), 122 - 16, belt.Label);
                foreach (var ore in belt.Ores)
                {
                    Assert.LessOrEqual(body.Width($"{ore.BidMinor / 100} cr at {ore.PortName}", 12), 150 - 16, ore.Name);
                    Assert.LessOrEqual(body.Width($"{ore.Name}: {ore.BidMinor / 100} cr a tonne at {ore.PortName}, which takes {ore.Takes} t.", 13), 452, ore.Name);
                }
            }
            Assert.LessOrEqual(body.Width("Flight from here", 13) + 9 + mono.Width("19 h 16 min · 171 t of fuel · 20 crew-days", 13), 441);
            Assert.LessOrEqual(body.Width("Prospecting license", 13) + 9 + mono.Width("in force", 13) + 9 + mono.Width("6 d 23 h left (167 game days)", 13), 441);
        }

        [Test]
        public void ARowPicksItsBelt_AndTheFilterKeepsThePick()
        {
            var belts = Open(pick: null);
            belts.List.Table.OpenOf("pallas_inclined_belt").onClick.Invoke();
            Assert.AreEqual("pallas_inclined_belt", _map.SelectedClusterId);
            Assert.AreEqual("pallas", _map.Picked.RingBody);
            Part<Button>("ChartBelts_Core").onClick.Invoke();
            Assert.AreEqual(TacSimSolarSystemMap.OrbitalClusterZoneFilter.Core, _map.ClusterZoneFilter);
            CollectionAssert.AreEqual(new[] { HaloRow }, belts.Rows);
            StringAssert.Contains("\nPallas Inclined Belt\n", Card);
            Part<Button>("ChartBelts_Frontier").onClick.Invoke();
            Assert.AreEqual(3, belts.Rows.Count);
            Part<Button>("ChartBelts_All").onClick.Invoke();
            Assert.AreEqual(4, belts.Rows.Count);
            CollectionAssert.IsEmpty(_sent);
        }

        [Test]
        public void WithoutAChartTheBeltsStandByName_AndOneLineSaysWhy()
        {
            var belts = Open(hasChart: false);
            Assert.AreEqual("Ceres Halo | near Ceres | Core | Patrolled Commons | C, S, C | metal ore | 70 cr at Ceres Freeport", belts.Rows[0]);
            Assert.AreEqual("Belt, by name", belts.List.Table.Columns[0].Head);
            StringAssert.Contains("The distances come with the chart.", belts.Words);
            _map.Tell(PortSectionState.Refused, "No chart is kept here.");
            StringAssert.Contains("No chart, and so no distances. No chart is kept here.", _map.DossierSnapshot);
            Assert.AreEqual(1, Regex.Matches(_map.DossierSnapshot, "No chart is kept here").Count);
            Assert.IsTrue(_map.IsClusterAutopilotInteractable, "a flight needs no chart");
            // The line stands between the two.
            var line = Part<RectTransform>("ChartBeltsSide").Find("KitLine") as RectTransform;
            float foot = 46f + Part<RectTransform>(TacSimChartBelts.TableName).sizeDelta.y;
            Assert.AreEqual((foot + 10f, foot + 10f + 17f + 10f), (-line.anchoredPosition.y, Top(belts.Card.Root)));
            _map.ApplyChartFrame(Recorded());
            Assert.AreEqual(HaloRow, belts.Rows[0]);
            StringAssert.DoesNotContain("No chart", _map.DossierSnapshot);
        }

        [Test]
        public void ABeltHasNoPriceThatTheBulletinDoesNotSay()
        {
            var none = Feed();
            none["market_bulletins"] = JsonNode.Null;
            StringAssert.EndsWith("| C, S, C | no prices yet", Open(none).Rows[0]);
            StringAssert.Contains("Metal ore: no prices yet.", Card);
            StringAssert.Contains("Your free hold would bring no prices yet", Card);
            var noBids = Feed();
            noBids["market_bulletins"]["by_good"] = JsonNode.NewObject();
            StringAssert.EndsWith("| C, S, C | no bid now", Open(noBids).Rows[0]);
        }

        // ---- The question -----------------------------------------------------------------------------------

        [Test]
        public void OnlyThePickedBeltIsAskedFor_ByItsWholeId()
        {
            Open(pick: null);
            CollectionAssert.IsEmpty(_asked);
            _map.SelectOrbitalCluster("saturn_b_ring_edge");
            Assert.AreEqual(@"{""to"":""saturn_b_ring_edge""}", _asked.Distinct().Single());
            _asked.Clear();
            _map.SelectOrbitalCluster("ceres_halo");
            Assert.AreEqual(@"{""to"":""ceres_halo""}", _asked.Distinct().Single());
        }

        [Test]
        public void WithoutAPickThereIsNoAct()
        {
            var belts = Open(pick: null);
            CharterFeed.Give(_trade);
            _map.ReadLicense();
            Assert.AreEqual("Rocks to mine from space\nNo belt picked\nPick a belt to see the flight and what its ore brings.", Card);
            foreach (string id in new[] { TacSimChartBelts.UndockId, TacSimChartBelts.AutopilotId, TacSimChartBelts.LicenseId, TacSimChartBelts.NearId }) Assert.IsNull(belts.Card.ButtonOf(id));
        }

        // ---- The card ---------------------------------------------------------------------------------------

        [Test]
        public void TheCardOfTheHaloSaysAllOfIt()
        {
            Open();
            CharterFeed.Give(_trade);
            _map.ReadLicense();
            Assert.AreEqual(string.Join("\n", "Core · Patrolled Commons · near Ceres", "Ceres Halo", "Flight from here 1 min · 1 t of fuel · 1 crew-day", "Fuel left on arrival 59 of 60 t", "What the rocks have",
                "Ice ore: 35 cr a tonne at Ceres Freeport, which takes 240 t.", "Carbon ore: 60 cr a tonne at Stickney Yards, which takes 20 t.", "Metal ore: 70 cr a tonne at Ceres Freeport, which takes 240 t.",
                "Your free hold would bring about 6,020 cr", "for 86 t of metal ore", "Prospecting license in force 6 d 23 h left (167 game days)", "C: ice and carbon. S: metal.", TacSimChartBelts.NoPort,
                "Undock for Ceres Halo", "Extend license 2,500 cr"), Card);
        }

        [Test]
        public void TheCardOfPallasSaysWhoHoldsIt_AndWhatTheBuyerTakes()
        {
            _passage = Passage(Ready, @"{""burn_t"":31,""crew_days"":10,""total_ic_secs"":800000,""tank_needed_t"":31,""throttle_permille"":250}");
            Open(pick: "pallas_inclined_belt");
            CharterFeed.Give(_trade, license: @"{""status"":""unlicensed"",""authorized"":false,""remaining_ic_secs"":null}");
            _map.ReadLicense();
            foreach (string line in new[]
            {
                "Flight from here 9 h 16 min · 31 t of fuel · 10 crew-days", "Fuel left on arrival 29 of 60 t", "Throttle 250 of 1000\nthe server's choice", "for 12 t of strategic ore, all that the buyer takes\n",
                "Prospecting license none\n" + TacSimChartBelts.NoLicense, "The Syndicate holds rocks A and B of this belt.", "Buy license 2,500 cr",
            }) StringAssert.Contains("\n" + line, Card);
            var rules = Part<RectTransform>("CardContent").GetComponentsInChildren<Image>().Where(image => image.color.Equals(TacSimPalette.Red)).ToList();
            Assert.AreEqual(1, rules.Count, "who holds it has a red rule, and nothing is short");
            // From a day of the game on the deed has that too.
            Wait();
            Act(TacSimChartBelts.UndockId).Button.onClick.Invoke();
            StringAssert.Contains(" 9 h 16 min (9.3 game days), there about ", Card);
        }

        [Test]
        public void TheRowOfTheHoldSaysWhatNobodyCanSay()
        {
            string Hold(JsonNode feed)
            {
                Open(feed);
                var lines = Card.Split('\n').ToList();
                int at = lines.FindIndex(line => line.StartsWith("Your free hold would bring", StringComparison.Ordinal));
                return at < 0 ? null : string.Join(" / ", lines.Skip(at).Take(2)).Substring("Your free hold would bring ".Length);
            }
            Assert.AreEqual("nothing / This hull takes no ore.", Hold(Feed(Dray)));
            StringAssert.StartsWith("0 t free / ", Hold(Feed(hold: (86, 40))));
            StringAssert.StartsWith("unknown / ", Hold(Feed(isHoldTold: false)));
            Assert.AreEqual("about 5,267 cr / for 86 t of metal ore, after the share of the Co-op", Hold(Feed(isChartered: true)));
            var noShip = Feed();
            noShip["ship"] = JsonNode.Null;
            Open(noShip, isAboard: false);
            StringAssert.DoesNotContain("Your free hold", Card);
            StringAssert.Contains("Flight from here not known without a ship", Card);
            Assert.IsNull(_map.Belts.WayThere);
        }

        // ---- Undocking --------------------------------------------------------------------------------------

        [Test]
        public void UndockingAsksOnce_AndSendsTheBeltByItsId()
        {
            Open();
            var undock = Act(TacSimChartBelts.UndockId);
            Assert.AreEqual(("Undock for Ceres Halo", TacSimKitState.Rest), (undock.Says, undock.State));
            undock.Button.onClick.Invoke();
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains("\nPress again to send: undocks for Ceres Halo now, and nothing is held back for the way home. 1 min, there about ", Card);
            StringAssert.Contains(" UTC today. Takes 1 of 60 t of fuel, and 59 t are left on arrival.\n", Card);
            undock.Button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+ship/undock ceres_halo" }, _sent);
            Assert.IsTrue(TacSimSecondPress.MayGo(_sent[0]), "the gate behind the window asks no second time");
            Assert.AreEqual(TacSimKitState.Sent, undock.State);
            undock.Button.onClick.Invoke();
            Assert.AreEqual(1, _sent.Count);
        }

        [Test]
        public void FiguresThatMoveKeepTheFirstPress_AndAnotherBeltDropsIt()
        {
            Open();
            Act(TacSimChartBelts.UndockId).Button.onClick.Invoke();
            _passage = Passage(Ready, @"{""burn_t"":2,""maneuver_t"":1,""tank_needed_t"":3,""total_ic_secs"":9000}");
            _trade.ApplyPortTradeFeed(Feed());
            _map.Belts.Draw(StateOf(), new Vector2(482f, 657f));
            Assert.AreEqual(TacSimKitState.Armed, Act(TacSimChartBelts.UndockId).State);
            StringAssert.Contains("Takes 2 of 60 t of fuel, and 58 t are left on arrival. 1 t of fuel stays aboard for maneuvers.", Card);
            _map.SelectOrbitalCluster("kirkwood_gap_3_1");
            Assert.AreEqual(TacSimKitState.Rest, Act(TacSimChartBelts.UndockId).State);
            StringAssert.DoesNotContain("Press again", Card);
        }

        private TacSimChartState StateOf() => new TacSimChartState { View = new PortSectionView(PortSectionState.Data, JsonNode.NewObject(), JsonNode.NewObject()), Frame = _map.CurrentFrame, Pick = _map.Picked, Desk = _map.Desk, Trade = _trade, Space = _map.Space };

        [Test]
        public void AboardTheReasonOfTheServerIsRed_AndWholeOverTheButtonThatIsOff()
        {
            const string first = "The plan for Pallas Inclined Belt burns 86 t of reaction mass; the tank holds 60 t.", second = "Buy 26 t of reaction mass. Nothing was burned.";
            _passage = Blocked($"{first}\n{second}", @"{""burn_t"":86,""total_ic_secs"":800000,""tank_needed_t"":86,""tank_short_t"":26,""stores_needed_crew_days"":66,""stores_short_crew_days"":6}");
            Open(pick: "pallas_inclined_belt");
            StringAssert.Contains("\nFuel left on arrival 26 t short\nProvisions 60 of 66 crew-days · 6 short\n", Card);
            StringAssert.Contains($"\n{first}\n{second}\nUndock for Pallas Inclined Belt", Card);
            var undock = Act(TacSimChartBelts.UndockId);
            Assert.AreEqual((TacSimKitState.Off, false), (undock.State, undock.Button.interactable));
            undock.Button.onClick.Invoke();
            CollectionAssert.IsEmpty(_sent);
            Assert.AreEqual(2, Rules("CardFoot", TacSimPalette.Red) + Rules("CardContent", TacSimPalette.Red) - 3, "two lines of the server, two that are short, and the one of the Syndicate");
        }

        private int Rules(string part, Color ink) => Part<RectTransform>(part).GetComponentsInChildren<Image>().Count(image => image.gameObject.activeInHierarchy && image.color.Equals(ink));

        [Test]
        public void AshoreItsOneReasonIsNoFault()
        {
            _passage = Blocked(Ashore);
            Open(isAboard: false);
            StringAssert.Contains($"\n{Ashore}\nUndock for Ceres Halo", Card);
            StringAssert.Contains("Flight from here 1 min · 1 t of fuel · 1 crew-day", Card);
            Assert.AreEqual(TacSimKitState.Off, Act(TacSimChartBelts.UndockId).State);
            Assert.AreEqual((0, 1), (Rules("CardFoot", TacSimPalette.Red), Rules("CardFoot", TacSimPalette.QuietRule)));
        }

        [Test]
        public void AFlightThatNobodyCanPlanHasNoFigures_AndSaysWhyOnce()
        {
            _passage = JsonNode.Parse(@"{""refused_text"":""A rig is out on the ground."",""destinations"":[],""from"":{""venue"":""ceres""},""passage"":null}");
            Open();
            StringAssert.Contains("\nFlight from here not known\nWhat the rocks have\n", Card);
            Assert.AreEqual(1, Regex.Matches(Card, "A rig is out on the ground.").Count);
            Assert.AreEqual(TacSimKitState.Unknown, Act(TacSimChartBelts.UndockId).State);
            Assert.AreEqual(1, Rules("CardFoot", TacSimPalette.Red), "aboard it is a refusal, as at a port");
            // Nobody has answered yet.
            _passage = null;
            _map.SelectOrbitalCluster("kirkwood_gap_3_1");
            StringAssert.Contains("\nThe server was asked for the passage.\nUndock for Kirkwood 3:1 Gap", Card);
            Assert.AreEqual(0, Rules("CardFoot", TacSimPalette.Red), "and this is none");
        }

        [TestCase(@"{""berth_state"":""under_way"",""docked"":false,""voyage"":{""status"":""under_way"",""destination"":""stickney""}}", "Under way")]
        [TestCase(@"{""voyage"":{""status"":""departing"",""destination"":""stickney""}}", "Cleared to leave")]
        public void AShipThatIsUnderWaySaysSoOnTheButton_AndAsksNothing(string ship, string says)
        {
            Open(Feed(ship: ship));
            Assert.AreEqual((says, TacSimKitState.Off), (Act(TacSimChartBelts.UndockId).Says, Act(TacSimChartBelts.UndockId).State));
            StringAssert.Contains("Flight from here not known until the next berth", Card);
            CollectionAssert.IsEmpty(_asked);
            StringAssert.StartsWith("Ceres Halo | near Ceres |", _map.Belts.Rows[0], "the chart is still that of the port, and the ship is not there");
        }

        [Test]
        public void AWreckAndADockingStandOnTheButton()
        {
            Open();
            var space = _root.GetComponent<TacSimHudController>().BindOpenSpaceStage(_root);
            space.ApplyCockpitWithOrders(JsonNode.Parse(@"{""seated"":true,""hull_pct"":0}"));
            _map.AskToDraw();
            Assert.AreEqual(("Hull wrecked", TacSimKitState.Off), (Act(TacSimChartBelts.UndockId).Says, Act(TacSimChartBelts.UndockId).State));
        }

        // ---- Free flight ------------------------------------------------------------------------------------

        private const string Adrift = @"{""berth_state"":""free_flight"",""docked"":false,""port"":null,""voyage"":{""status"":""under_way"",""destination"":""stickney""}}";

        [Test]
        public void InFreeFlightTheAutopilotGoes_AndNobodyIsAskedForAPassage()
        {
            Open(Feed(ship: Adrift));
            Assert.AreEqual(TacSimKitState.Unknown, Act(TacSimChartBelts.AutopilotId).State, "the bridge has not said yet");
            var space = _root.GetComponent<TacSimHudController>().BindOpenSpaceStage(_root);
            _map.AskToDraw();
            Wait();
            StringAssert.Contains("Flight from here not known before the press", Card);
            Assert.IsNull(Act(TacSimChartBelts.UndockId));
            var pilot = Act(TacSimChartBelts.AutopilotId);
            Assert.AreEqual(("Autopilot to Ceres Halo", TacSimKitState.Rest), (pilot.Says, pilot.State));
            pilot.Button.onClick.Invoke();
            StringAssert.Contains("\nPress again to send: sets out for Ceres Halo, and takes fuel and stores now. Nobody can say beforehand how much\n", Card);
            pilot.Button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+helm/autopilot ceres_halo" }, _sent);
            CollectionAssert.IsEmpty(_asked);

            // Off with the words of the bridge.
            Time.unscaledTime += TacSimKitDesk.SentSeconds + 0.1f;
            space.ApplyCockpitFeed(JsonNode.Parse(@"{""seated"":true,""hull_pct"":100}").WithNoOrders("The drive is locked."));
            _map.AskToDraw();
            Assert.AreEqual(TacSimKitState.Off, Act(TacSimChartBelts.AutopilotId).State);
            StringAssert.Contains("\nThe drive is locked.\nAutopilot to Ceres Halo", Card);
        }

        /// <summary>Stopped on the way, at no port and off no lane. Both sides and the sky go by one rule.</summary>
        [Test]
        public void AShipThatStoppedAtNoPortIsNowhereHere_AndTheAutopilotTakesItOn()
        {
            var feed = Feed(ship: @"{""berth_state"":""elsewhere"",""docked"":false,""port"":null,""voyage"":null}");
            // Aboard the player stands in no port.
            feed["venue"] = JsonNode.Null;
            Open(feed);
            _root.GetComponent<TacSimHudController>().BindOpenSpaceStage(_root);
            _map.AskToDraw();
            Wait();
            StringAssert.StartsWith("Ceres Halo | near Ceres |", _map.Belts.Rows[0]);
            StringAssert.Contains("Flight from here not known before the press", Card);
            Assert.IsNull(Act(TacSimChartBelts.UndockId));
            Assert.AreEqual(("Autopilot to Ceres Halo", TacSimKitState.Rest), (Act(TacSimChartBelts.AutopilotId).Says, Act(TacSimChartBelts.AutopilotId).State));
            _map.Pick(pick => pick.PickPort("stickney"));
            Assert.AreEqual("Not at a berth", _map.DepartButtonLabelSnapshot);
            Assert.AreEqual("The chart starts here", ((TacSimChartSky)_map.SkyView).Names.First(name => name.Mark.Key == "ceres").Mark.Second);
            _map.Pick(pick => pick.PickHere());
            StringAssert.StartsWith("The chart starts here · Belt trading port, Ceres\n", _map.Places.Card.Shown);
            CollectionAssert.IsEmpty(_asked);
        }

        [Test]
        public void OneTonneThatIsLeftIsOne()
        {
            _passage = Passage(Ready, @"{""burn_t"":59,""tank_needed_t"":59}");
            Open();
            Act(TacSimChartBelts.UndockId).Button.onClick.Invoke();
            StringAssert.Contains(" Takes 59 of 60 t of fuel, and 1 t is left on arrival.\n", Card);
        }

        [Test]
        public void AtABeltItHasNoActThatGoesThere()
        {
            Open(Feed(ship: Adrift), pick: "pallas_inclined_belt");
            var space = _root.GetComponent<TacSimHudController>().BindOpenSpaceStage(_root);
            space.ApplyCockpitWithOrders(ScreenStage.Fixture("space/space_cluster_cockpit.json"));
            _map.AskToDraw();
            StringAssert.Contains("\nThe ship is at this belt.\n", Card);
            Assert.IsNull(_map.Belts.WayThere);
            _map.SelectOrbitalCluster("ceres_halo");
            Assert.IsNotNull(Act(TacSimChartBelts.AutopilotId));
        }

        // ---- The other acts ---------------------------------------------------------------------------------

        [Test]
        public void ThePortNearIt_IsShownWhereAFlightGoesToOne_AndNothingIsSent()
        {
            Open();
            Assert.IsNull(Act(TacSimChartBelts.NearId), "the ship lies there");
            _map.SelectOrbitalCluster("pallas_inclined_belt");
            Assert.IsNull(Act(TacSimChartBelts.NearId), "Pallas has none");
            _map.SelectOrbitalCluster("saturn_b_ring_edge");
            Assert.IsNull(Act(TacSimChartBelts.NearId), "no flight goes to the one of Titan from here");

            Open(frame: TacSimChartPickTests.From("stickney", "ceres", "ahuna"));
            Act(TacSimChartBelts.NearId).Button.onClick.Invoke();
            Assert.AreEqual((TacSimChartTab.Places, "ceres"), (_map.Tab, _map.SelectedPortId));
            CollectionAssert.IsEmpty(_sent);
        }

        [Test]
        public void TheLicenseIsBoughtOnTheSecondPress_AndExtendedWhileItHolds()
        {
            Open();
            Assert.IsNull(Act(TacSimChartBelts.LicenseId), "nobody has read it");
            StringAssert.Contains("Prospecting license not read yet", Card);
            CharterFeed.Give(_trade);
            _map.ReadLicense();
            Wait();
            var license = Act(TacSimChartBelts.LicenseId);
            Assert.AreEqual("Extend license 2,500 cr", license.Says);
            var figure = Part<RectTransform>("CardContent").GetComponentsInChildren<Text>().Single(text => text.text == "in force");
            Assert.AreEqual(TacSimPalette.Green, figure.color);
            license.Button.onClick.Invoke();
            StringAssert.Contains("Press again to send: pays 2,500 cr for 7 days (168 game days) of the prospecting license", Card);
            license.Button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+license/buy go" }, _sent);
        }

        [Test]
        public void TheButtonsFitAtTheSmallestWindow_AndTheMiddleKeepsItsLeast()
        {
            _passage = Blocked("The plan for Saturn B-Ring Edge burns 171 t of reaction mass; the tank holds 60 t. The tank takes 80 t at most. Nothing was burned.", @"{""tank_needed_t"":171,""tank_short_t"":111}");
            Open(frame: TacSimChartPickTests.From("stickney", "ceres", "titan"), pick: "saturn_b_ring_edge");
            CharterFeed.Give(_trade);
            _map.ReadLicense();
            foreach (string id in new[] { TacSimChartBelts.UndockId, TacSimChartBelts.NearId, TacSimChartBelts.LicenseId })
            {
                var root = Act(id).Root;
                Assert.IsTrue(root.anchoredPosition.x >= 15f && root.anchoredPosition.x + root.sizeDelta.x <= 482f - 15f, id);
                Assert.AreEqual(TacSimKitButton.InCard, ((RectTransform)Act(id).Button.transform).sizeDelta.y);
            }
            Assert.GreaterOrEqual(_map.Belts.Card.MiddleRoom, TacSimChartCard.LeastMiddle);
        }

        [Test]
        public void NoWordCallsABeltTheBest_AndTheShipIsNoPerson()
        {
            foreach (var feed in new[] { Feed(), Feed(Dray), Feed(ship: Adrift), Feed(isChartered: true) })
                foreach (string id in new[] { "ceres_halo", "kirkwood_gap_3_1", "pallas_inclined_belt", "saturn_b_ring_edge" })
                {
                    Open(feed, pick: id);
                    Assert.IsFalse(Regex.IsMatch(_map.DossierSnapshot, @"\b(best|her|she|he|his|weapon|IC)\b", RegexOptions.IgnoreCase), _map.DossierSnapshot);
                    Assert.IsFalse(_map.DossierSnapshot.Contains("<color"));
                }
        }
    }
}
